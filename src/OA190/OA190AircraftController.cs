// OA190AircraftController: the per-aircraft owner of all OA-190 runtime state. Added at runtime (never serialized in the
// bundle) to every owned OA-190 the first time Aircraft.SetComplexPhysics / SetSimplePhysics runs for it.
//
// Execution order: [DefaultExecutionOrder(1000)] runs this FixedUpdate after the native MonoBehaviour FixedUpdates of the
// same step (ConstantSpeedProp thrust, LandingGear compression, Transmission). The AI pilot writes its control inputs earlier
// in the step (JobManager runs Pilot.FixedUpdateState from a UniTask at PlayerLoopTiming.FixedUpdate, before scripts), so this
// controller is the last writer of ControlInputs.customAxis1 before the network snapshot is taken (fixes MC-260 B8).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace OA190Runtime
{
    /// <summary>How this peer simulates the aircraft.</summary>
    public enum OA190SimMode
    {
        /// <summary>Not yet determined.</summary>
        None,
        /// <summary>Spawn-menu / encyclopedia preview (Unit.networked == false). Everything stays native.</summary>
        Preview,
        /// <summary>This peer simulates the aircraft (Unit.LocalSim) in complex physics: forces, contacts, aero apply here.</summary>
        Local,
        /// <summary>Remote copy (simple physics, network-driven): state and visuals only.</summary>
        Remote,
    }

    /// <summary>Base class for one runtime feature of one aircraft. Any exception disables the feature for that aircraft,
    /// restores its native behaviour and logs once.</summary>
    public abstract class OA190Feature
    {
        protected readonly OA190AircraftController owner;
        public string Name { get; }
        public bool Failed { get; private set; }

        protected OA190Feature(OA190AircraftController owner, string name) { this.owner = owner; Name = name; }

        protected Aircraft Aircraft => owner.Aircraft;

        /// <summary>True when this feature does work this step (switch on, not failed, mode accepted).</summary>
        public abstract bool Enabled { get; }

        protected virtual void FixedStep(float dt) { }
        protected virtual void FrameStep(float dt) { }
        /// <summary>Physics mode changed (also called once after creation).</summary>
        protected internal virtual void OnModeChanged(OA190SimMode previous, OA190SimMode current) { }
        /// <summary>Return every native object this feature touched to its native state.</summary>
        protected virtual void RestoreNative() { }

        internal void RunFixed(float dt)
        {
            if (Failed || !Enabled) return;
            try { FixedStep(dt); }
            catch (Exception e) { Fail(e); }
        }

        internal void RunFrame(float dt)
        {
            if (Failed || !Enabled) return;
            try { FrameStep(dt); }
            catch (Exception e) { Fail(e); }
        }

        internal void RunModeChanged(OA190SimMode previous, OA190SimMode current)
        {
            if (Failed) return;
            try { OnModeChanged(previous, current); }
            catch (Exception e) { Fail(e); }
        }

        public void Fail(Exception e)
        {
            if (Failed) return;
            Failed = true;
            OA190Log.WarnOnce("feature-fail:" + Name + ":" + e.GetType().Name,
                $"{Name} disabled on {owner.DisplayName} and returned to native behaviour: {e}");
            try { RestoreNative(); } catch (Exception r) { WarnFull("feature-restore:" + Name, $"{Name} restore failed", r); }
        }

        /// <summary>
        /// restore = true: return the native objects to native behaviour (plugin unload / switch off). restore = false: the aircraft is being
        /// destroyed (mission unload, unit destroyed, application quit): its parts are torn down in any order, so writing native state back is
        /// pointless and can throw on half-destroyed objects (QA r1 R-1: "PoweredLift dispose failed: " with an empty message at mission
        /// unload; a Unity player raises a message-less NullReferenceException when native code is called on a destroyed object); only
        /// <see cref="ReleaseOnTeardown"/> runs. The controller downgrades restore to teardown while the application quits or once the
        /// aircraft itself is destroyed (OA190AircraftController.DisposeAll).
        /// </summary>
        internal void Dispose(bool restore)
        {
            if (restore)
            {
                try { RestoreNative(); } catch (Exception r) { WarnFull("feature-dispose:" + Name, $"{Name} dispose failed", r); }
                return;
            }
            try { ReleaseOnTeardown(); } catch (Exception r) { WarnFull("feature-teardown:" + Name, $"{Name} teardown failed", r); }
        }

        /// <summary>One-time warning with the one-line description and the full exception text (type, message, whole stack), so an
        /// empty-message exception still names its source (R-1).</summary>
        internal static void WarnFull(string key, string what, Exception e) =>
            OA190Log.WarnOnce(key, what + ": " + Describe(e) + (e != null ? "\n" + e : string.Empty));

        /// <summary>Aircraft teardown: release anything that outlives the aircraft (static subscriptions, shared state). Default: nothing.</summary>
        protected virtual void ReleaseOnTeardown() { }

        /// <summary>Exception text for one-line warnings: type, message (may be empty) and the first stack frame.</summary>
        internal static string Describe(Exception e)
        {
            if (e == null) return "(null)";
            string frame = null;
            if (!string.IsNullOrEmpty(e.StackTrace))
            {
                var lines = e.StackTrace.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length > 0) frame = lines[0].Trim();
            }
            return e.GetType().Name + (string.IsNullOrEmpty(e.Message) ? " (no message)" : ": " + e.Message) + (frame != null ? " @ " + frame : "");
        }
    }

    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1000)]
    public sealed class OA190AircraftController : MonoBehaviour
    {
        static readonly Dictionary<Aircraft, OA190AircraftController> registry = new Dictionary<Aircraft, OA190AircraftController>();
        static readonly List<OA190AircraftController> all = new List<OA190AircraftController>();

        /// <summary>Every live controller (read-only view; do not cache across frames).</summary>
        public static IReadOnlyList<OA190AircraftController> All => all;

        /// <summary>Raised once per aircraft after the controller and its features exist (any mode, including Preview).</summary>
        public static event Action<OA190AircraftController> OnSpawn;
        /// <summary>Raised when the controller is destroyed (aircraft destroyed or plugin unloaded).</summary>
        public static event Action<OA190AircraftController> OnDespawn;
        /// <summary>Raised when an aircraft's OA190SimMode changes (after the features have switched).</summary>
        public static event Action<OA190AircraftController> OnModeChanged;
        /// <summary>Raised after WeaponManager.OnWeaponsLoaded or Unit.OnRearmUnit for this aircraft (stations re-indexed).</summary>
        public event Action<OA190AircraftController> LoadoutChanged;

        public Aircraft Aircraft { get; private set; }
        public OA190SimMode Mode { get; private set; } = OA190SimMode.None;
        public float SpawnTime { get; private set; }
        public string DisplayName { get; private set; } = OA190Names.DisplayName;

        public OA190PartMap Parts { get; private set; }
        public OA190Contacts Contacts { get; private set; }
        /// <summary>Air-spawn governed-prop preset (L65 speed law, design propulsion.spawnPreset) and FBW spawn trim (flightControls.spawnTrim).</summary>
        public OA190PropSpawnPreset SpawnPreset { get; private set; }
        public OA190Stations Stations { get; private set; }
        /// <summary>L31 joint-load probe (read-only; switch [Features] JointLoadProbe, default off).</summary>
        public OA190JointLoadProbe JointLoad { get; private set; }
        /// <summary>D25 ground pitch clamp (applied from the Aircraft.FilterInputs postfix).</summary>
        public OA190GroundPitchClamp GroundClamp { get; private set; }
        /// <summary>L55 explicit root inertia tensor (written from the SetComplexPhysics / ModifyMass postfixes; per-step backstop + logs).</summary>
        public OA190RootInertiaFeature RootInertia { get; private set; }
        /// <summary>L64 prop force point (in-plane prop blade force at the aircraft CoM; ConstantSpeedProp.FixedUpdate postfix).</summary>
        public OA190PropForcePointFeature PropForcePoint { get; private set; }
        /// <summary>L70 AI take-off assist (applied from the Aircraft.FilterInputs postfix; AI in AIPilotTakeoffState only).</summary>
        public OA190AiTakeoffAssist AiTakeoffAssist { get; private set; }
        /// <summary>L71 one-time rigid-body read-back (root and spinner tensor, maxAngularVelocity, fixedDeltaTime, prop torque cap).</summary>
        public OA190PhysicsReadback Readback { get; private set; }
        /// <summary>L79 prop torque trim (captured in the ConstantSpeedProp.FixedUpdate postfix, applied from the Aircraft.FilterInputs postfix
        /// before the L70 assist; player and AI).</summary>
        public OA190PropTorqueTrim PropTorqueTrim { get; private set; }
        /// <summary>0.1.5 AI landing assist (flare, touchdown transition, anti-bounce pitch, progressive braking, rollout damping; AI only).</summary>
        public OA190AiLandingAssist AiLandingAssist { get; private set; }
        /// <summary>0.1.9 functional cockpit dials (all 7 gauges / 11 articulated needles driven from live telemetry).</summary>
        public OA190Instruments Instruments { get; private set; }
        public OA190RudderPedals RudderPedals { get; private set; }

        OA190Feature[] features = Array.Empty<OA190Feature>();
        WeaponManager subscribedWeaponManager;
        bool disposed;

        // ---- queries --------------------------------------------------------------------------------------------------
        public bool IsLocalSim => Mode == OA190SimMode.Local;
        public bool IsPreview => Mode == OA190SimMode.Preview;
        public bool IsServer => Aircraft != null && Aircraft.IsServer;
        /// <summary>No player owns the aircraft (AI pilot, or unoccupied).</summary>
        public bool IsAI => Aircraft != null && Aircraft.Player == null;
        /// <summary>The local player flies this aircraft.</summary>
        public bool IsLocalPlayer => Aircraft != null && GameManager.IsLocalAircraft(Aircraft);

        /// <summary>The controller of an owned OA-190, or null (not OA-190, prefab, or not yet spawned).</summary>
        public static OA190AircraftController Get(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            if (registry.TryGetValue(aircraft, out var c) && c != null && !c.disposed) return c;
            return null;
        }

        public static OA190AircraftController Get(Unit unit) => unit is Aircraft a ? Get(a) : null;

        public static bool TryGet(Aircraft aircraft, out OA190AircraftController controller)
        {
            controller = Get(aircraft);
            return controller != null;
        }

        // ---- lifecycle --------------------------------------------------------------------------------------------------
        internal static void NotifyPhysicsMode(Aircraft aircraft)
        {
            var c = Get(aircraft);
            if (c == null)
            {
                c = aircraft.gameObject.GetComponent<OA190AircraftController>() ?? aircraft.gameObject.AddComponent<OA190AircraftController>();
                c.Initialize(aircraft);
            }
            c.RefreshMode();
        }

        void Initialize(Aircraft aircraft)
        {
            Aircraft = aircraft;
            SpawnTime = Time.time;
            DisplayName = OA190Names.DisplayName + " #" + aircraft.GetInstanceID();
            registry[aircraft] = this;
            if (!all.Contains(this)) all.Add(this);

            Parts = new OA190PartMap(aircraft);
            Stations = new OA190Stations(this);
            Contacts = new OA190Contacts(this);
            // the spawn preset subscribes Aircraft.onSpawnedInPosition here: native OnStartClient raises it after SetLocalSim ->
            // SetComplexPhysics (this attach) and before the props' first FixedUpdate
            SpawnPreset = new OA190PropSpawnPreset(this);
            // r1 lane L: MC-36 PoweredLift (blown flaps) and HatchStruts (upper hatch) dropped; lasers bind per mount (OA190Lasers.cs)
            JointLoad = new OA190JointLoadProbe(this);
            GroundClamp = new OA190GroundPitchClamp(this);
            // b2 (L55): created here, before the first SetComplexPhysics returns (this attach runs in the Priority.Low lifecycle postfix;
            // the RootInertia postfix runs at Priority.VeryLow after it and finds this feature)
            RootInertia = new OA190RootInertiaFeature(this);
            // b3 (L64): registers the OA190_spinner ConstantSpeedProp for the FixedUpdate postfix (in-plane force to the CoM)
            PropForcePoint = new OA190PropForcePointFeature(this);
            // b4 (L70): the AI take-off assist acts from the Aircraft.FilterInputs postfix (same registration as GroundClamp); (L71) read-back log
            AiTakeoffAssist = new OA190AiTakeoffAssist(this);
            Readback = new OA190PhysicsReadback(this);
            // b5 (L79): registers the OA190_spinner ConstantSpeedProp for the shared FixedUpdate postfix (torque capture) and acts from the
            // Aircraft.FilterInputs postfix at Priority.HigherThanNormal (before the L70 assist)
            PropTorqueTrim = new OA190PropTorqueTrim(this);
            AiLandingAssist = new OA190AiLandingAssist(this);
            Instruments = new OA190Instruments(this);
            RudderPedals = new OA190RudderPedals(this);
            features = new OA190Feature[] { Contacts, SpawnPreset, JointLoad, GroundClamp, RootInertia, PropForcePoint, AiTakeoffAssist, Readback, PropTorqueTrim, AiLandingAssist, Instruments, RudderPedals, new OA190CowlEffects(this) };

            try
            {
                subscribedWeaponManager = aircraft.weaponManager;
                if (subscribedWeaponManager != null) subscribedWeaponManager.OnWeaponsLoaded += HandleWeaponsLoaded;
                aircraft.OnRearmUnit += HandleRearm;
            }
            catch (Exception e) { OA190Log.WarnOnce("ctrl:subscribe", "loadout events not subscribed: " + e.Message); }

            OA190Log.Verbose($"controller attached to {aircraft.name} (networked {aircraft.networked}, LocalSim {aircraft.LocalSim}, simple {aircraft.simplePhysics}).");
            try { OnSpawn?.Invoke(this); }
            catch (Exception e) { OA190Log.WarnOnce("ctrl:onspawn", "an OnSpawn subscriber threw: " + e); }
        }

        static OA190SimMode ComputeMode(Aircraft a)
        {
            if (!a.networked) return OA190SimMode.Preview;
            if (a.LocalSim && !a.simplePhysics) return OA190SimMode.Local;
            return OA190SimMode.Remote;
        }

        void RefreshMode()
        {
            if (Aircraft == null || disposed) return;
            var next = ComputeMode(Aircraft);
            if (next == Mode) return;
            var previous = Mode;
            Mode = next;
            for (int i = 0; i < features.Length; i++) features[i].RunModeChanged(previous, next);
            OA190Log.Verbose($"{DisplayName} mode {previous} -> {next}.");
            // OA-190 lean fork: PB-264 AI fallback guard owner check dropped (no bomb bay sets to protect)
            try { OnModeChanged?.Invoke(this); }
            catch (Exception e) { OA190Log.WarnOnce("ctrl:onmode", "an OnModeChanged subscriber threw: " + e); }
        }

        void FixedUpdate()
        {
            if (disposed) return;
            if (Aircraft == null) { Destroy(this); return; }
            // cheap per-step mode check (two bool reads) so an authority change is picked up even without a physics hook
            if ((Aircraft.LocalSim && !Aircraft.simplePhysics) != (Mode == OA190SimMode.Local) && Mode != OA190SimMode.Preview) RefreshMode();
            float dt = Time.fixedDeltaTime;
            for (int i = 0; i < features.Length; i++) features[i].RunFixed(dt);
        }

        void LateUpdate()
        {
            if (disposed || Aircraft == null) return;
            float dt = Time.deltaTime;
            for (int i = 0; i < features.Length; i++) features[i].RunFrame(dt);
        }

        void HandleWeaponsLoaded()
        {
            try
            {
                Stations?.Invalidate();
                Contacts?.MarkDirty("weapons loaded");
                JointLoad?.MarkDirty();
                LoadoutChanged?.Invoke(this);
            }
            catch (Exception e) { OA190Log.WarnOnce("ctrl:loadout", "loadout handler failed: " + e.Message); }
        }

        void HandleRearm()
        {
            try
            {
                Stations?.Invalidate();
                Contacts?.MarkDirty("rearm");
                JointLoad?.MarkDirty();
                LoadoutChanged?.Invoke(this);
            }
            catch (Exception e) { OA190Log.WarnOnce("ctrl:rearm", "rearm handler failed: " + e.Message); }
        }

        // the controller lives on the aircraft GameObject: OnDestroy = the aircraft is being destroyed (no native restore; R-1)
        void OnDestroy() => DisposeInternal(restore: false);

        void DisposeInternal(bool restore)
        {
            if (disposed) return;
            disposed = true;
            for (int i = 0; i < features.Length; i++) features[i].Dispose(restore);
            try
            {
                if (subscribedWeaponManager != null) subscribedWeaponManager.OnWeaponsLoaded -= HandleWeaponsLoaded;
                if (Aircraft != null) Aircraft.OnRearmUnit -= HandleRearm;
            }
            catch { /* aircraft already torn down */ }
            if (Aircraft != null) registry.Remove(Aircraft);
            else PruneRegistry();
            all.Remove(this);
            try { OnDespawn?.Invoke(this); }
            catch (Exception e) { OA190Log.WarnOnce("ctrl:ondespawn", "an OnDespawn subscriber threw: " + e); }
        }

        static readonly List<Aircraft> pruneScratch = new List<Aircraft>();
        static void PruneRegistry()
        {
            pruneScratch.Clear();
            foreach (var kv in registry) if (kv.Key == null || kv.Value == null || kv.Value.disposed) pruneScratch.Add(kv.Key);
            for (int i = 0; i < pruneScratch.Count; i++) registry.Remove(pruneScratch[i]);
            pruneScratch.Clear();
        }

        /// <summary>Plugin unload: return every aircraft to native behaviour. While the application quits (BepInEx destroys the
        /// plugin with every scene object) or when the aircraft is already destroyed, nothing is written back (teardown only, R-1).</summary>
        internal static void DisposeAll()
        {
            for (int i = all.Count - 1; i >= 0; i--)
            {
                var c = all[i];
                if (c == null) continue;
                c.DisposeInternal(restore: !OA190Plugin.Quitting && c.Aircraft != null);
                Destroy(c);
            }
            all.Clear();
            registry.Clear();
        }
    }

    /// <summary>Name -> part lookup over aircraft.partLookup (works in simple and complex physics; after complex physics the
    /// parts are scene roots, so GetComponentsInChildren on the aircraft no longer finds them).</summary>
    public sealed class OA190PartMap
    {
        readonly Dictionary<string, UnitPart> byName = new Dictionary<string, UnitPart>(StringComparer.Ordinal);
        readonly HashSet<string> duplicates = new HashSet<string>(StringComparer.Ordinal);
        readonly Aircraft aircraft;

        public OA190PartMap(Aircraft aircraft)
        {
            this.aircraft = aircraft;
            if (aircraft.partLookup != null)
            {
                foreach (var p in aircraft.partLookup)
                {
                    if (p == null || p.parentUnit != aircraft) continue;
                    string n = p.gameObject.name;
                    if (byName.ContainsKey(n)) duplicates.Add(n);
                    else byName.Add(n, p);
                }
            }
            var missing = new List<string>();
            foreach (var n in OA190Names.RequiredByCore) if (!byName.ContainsKey(n)) missing.Add(n);
            if (missing.Count > 0)
                OA190Log.WarnOnce("names:missing", "bundle part names missing (features using them stay native): " + string.Join(", ", missing) +
                    ". Update OA190Names.cs together with the bundle.");
            if (duplicates.Count > 0)
                OA190Log.WarnOnce("names:duplicate", "duplicate bundle part names (first one used): " + string.Join(", ", duplicates));
        }

        public int Count => byName.Count;

        /// <summary>Part by GameObject name (OA190Names), or null when missing.</summary>
        public UnitPart Find(string goName)
        {
            if (goName == null) return null;
            return byName.TryGetValue(goName, out var p) && p != null ? p : null;
        }

        public AeroPart FindAero(string goName) => Find(goName) as AeroPart;

        public bool IsDuplicate(string goName) => duplicates.Contains(goName);

        /// <summary>First component T on the named part's GameObject, else in its children (including inactive).</summary>
        public T FindComponent<T>(string partName) where T : Component
        {
            var p = Find(partName);
            if (p == null) return null;
            var c = p.GetComponent<T>();
            return c != null ? c : p.GetComponentInChildren<T>(true);
        }

        /// <summary>Owned, attached parts (iterate without allocation: <c>foreach (var p in map.Aircraft.partLookup)</c>).</summary>
        public Aircraft Aircraft => aircraft;
    }
}
