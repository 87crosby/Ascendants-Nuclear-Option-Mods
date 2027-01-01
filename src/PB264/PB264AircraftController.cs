// PB264AircraftController: the per-aircraft owner of all PB-264 runtime state. Added at runtime (never serialized in the
// bundle) to every owned PB-264 the first time Aircraft.SetComplexPhysics / SetSimplePhysics runs for it.
//
// Execution order: [DefaultExecutionOrder(1000)] runs this FixedUpdate after the native MonoBehaviour FixedUpdates of the
// same step (ConstantSpeedProp thrust, LandingGear compression, Transmission). The AI pilot writes its control inputs earlier
// in the step (JobManager runs Pilot.FixedUpdateState from a UniTask at PlayerLoopTiming.FixedUpdate, before scripts), so this
// controller is the last writer of ControlInputs.customAxis1 before the network snapshot is taken (fixes MC-260 B8).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PB264Runtime
{
    /// <summary>How this peer simulates the aircraft.</summary>
    public enum PB264SimMode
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
    public abstract class PB264Feature
    {
        protected readonly PB264AircraftController owner;
        public string Name { get; }
        public bool Failed { get; private set; }

        protected PB264Feature(PB264AircraftController owner, string name) { this.owner = owner; Name = name; }

        protected Aircraft Aircraft => owner.Aircraft;

        /// <summary>True when this feature does work this step (switch on, not failed, mode accepted).</summary>
        public abstract bool Enabled { get; }

        protected virtual void FixedStep(float dt) { }
        protected virtual void FrameStep(float dt) { }
        /// <summary>Physics mode changed (also called once after creation).</summary>
        protected internal virtual void OnModeChanged(PB264SimMode previous, PB264SimMode current) { }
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

        internal void RunModeChanged(PB264SimMode previous, PB264SimMode current)
        {
            if (Failed) return;
            try { OnModeChanged(previous, current); }
            catch (Exception e) { Fail(e); }
        }

        public void Fail(Exception e)
        {
            if (Failed) return;
            Failed = true;
            PB264Log.WarnOnce("feature-fail:" + Name + ":" + e.GetType().Name,
                $"{Name} disabled on {owner.DisplayName} and returned to native behaviour: {e}");
            try { RestoreNative(); } catch (Exception r) { WarnFull("feature-restore:" + Name, $"{Name} restore failed", r); }
        }

        /// <summary>
        /// restore = true: return the native objects to native behaviour (plugin unload / switch off). restore = false: the aircraft is being
        /// destroyed (mission unload, unit destroyed, application quit): its parts are torn down in any order, so writing native state back is
        /// pointless and can throw on half-destroyed objects (QA r1 R-1: "PoweredLift dispose failed: " with an empty message at mission
        /// unload; a Unity player raises a message-less NullReferenceException when native code is called on a destroyed object); only
        /// <see cref="ReleaseOnTeardown"/> runs. The controller downgrades restore to teardown while the application quits or once the
        /// aircraft itself is destroyed (PB264AircraftController.DisposeAll).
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
            PB264Log.WarnOnce(key, what + ": " + Describe(e) + (e != null ? "\n" + e : string.Empty));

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
    public sealed class PB264AircraftController : MonoBehaviour
    {
        static readonly Dictionary<Aircraft, PB264AircraftController> registry = new Dictionary<Aircraft, PB264AircraftController>();
        static readonly List<PB264AircraftController> all = new List<PB264AircraftController>();

        /// <summary>Every live controller (read-only view; do not cache across frames).</summary>
        public static IReadOnlyList<PB264AircraftController> All => all;

        /// <summary>Raised once per aircraft after the controller and its features exist (any mode, including Preview).</summary>
        public static event Action<PB264AircraftController> OnSpawn;
        /// <summary>Raised when the controller is destroyed (aircraft destroyed or plugin unloaded).</summary>
        public static event Action<PB264AircraftController> OnDespawn;
        /// <summary>Raised when an aircraft's PB264SimMode changes (after the features have switched).</summary>
        public static event Action<PB264AircraftController> OnModeChanged;
        /// <summary>Raised after WeaponManager.OnWeaponsLoaded or Unit.OnRearmUnit for this aircraft (stations re-indexed).</summary>
        public event Action<PB264AircraftController> LoadoutChanged;

        public Aircraft Aircraft { get; private set; }
        public PB264SimMode Mode { get; private set; } = PB264SimMode.None;
        public float SpawnTime { get; private set; }
        public string DisplayName { get; private set; } = "PB-264";

        public PB264PartMap Parts { get; private set; }
        public PB264Contacts Contacts { get; private set; }
        public PB264Propulsion Propulsion { get; private set; }
        /// <summary>Air-spawn governed-prop preset (D-PROP, design runtime.components.PB264PropSpawnPreset).</summary>
        public PB264PropSpawnPreset SpawnPreset { get; private set; }
        public PB264Stations Stations { get; private set; }
        /// <summary>L31 joint-load probe (read-only; switch [Features] JointLoadProbe, default off).</summary>
        public PB264JointLoadProbe JointLoad { get; private set; }
        /// <summary>PB-264 AI flight stability, terrain avoidance, landing and hangar-exit guard (0.6.2).</summary>
        public PB264AiFlightGuard AiFlight { get; private set; }
        /// <summary>Closed-bay store culling (forceRenderingOff) and legacy BayRacks hide/restore for packed cassettes (0.7.3).</summary>
        public PB264BayController Bay { get; private set; }
        /// <summary>Live cockpit dials, 3D ADI ball, rotating RMI card, pedals, condition levers & trim wheels (0.6.5).</summary>

        PB264Feature[] features = Array.Empty<PB264Feature>();
        WeaponManager subscribedWeaponManager;
        bool disposed;

        // ---- queries --------------------------------------------------------------------------------------------------
        public bool IsLocalSim => Mode == PB264SimMode.Local;
        public bool IsPreview => Mode == PB264SimMode.Preview;
        public bool IsServer => Aircraft != null && Aircraft.IsServer;
        /// <summary>No player owns the aircraft (AI pilot, or unoccupied).</summary>
        public bool IsAI => Aircraft != null && Aircraft.Player == null;
        /// <summary>The local player flies this aircraft.</summary>
        public bool IsLocalPlayer => Aircraft != null && GameManager.IsLocalAircraft(Aircraft);

        /// <summary>The controller of an owned PB-264, or null (not PB-264, prefab, or not yet spawned).</summary>
        public static PB264AircraftController Get(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            if (registry.TryGetValue(aircraft, out var c) && c != null && !c.disposed) return c;
            return null;
        }

        public static PB264AircraftController Get(Unit unit) => unit is Aircraft a ? Get(a) : null;

        public static bool TryGet(Aircraft aircraft, out PB264AircraftController controller)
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
                c = aircraft.gameObject.GetComponent<PB264AircraftController>() ?? aircraft.gameObject.AddComponent<PB264AircraftController>();
                c.Initialize(aircraft);
            }
            c.RefreshMode();
        }

        void Initialize(Aircraft aircraft)
        {
            Aircraft = aircraft;
            SpawnTime = Time.time;
            DisplayName = "PB-264 #" + aircraft.GetInstanceID();
            registry[aircraft] = this;
            if (!all.Contains(this)) all.Add(this);

            Parts = new PB264PartMap(aircraft);
            Stations = new PB264Stations(this);
            Contacts = new PB264Contacts(this);
            Propulsion = new PB264Propulsion(this);
            // the spawn preset subscribes Aircraft.onSpawnedInPosition here: native OnStartClient raises it after SetLocalSim ->
            // SetComplexPhysics (this attach) and before the props' first FixedUpdate
            SpawnPreset = new PB264PropSpawnPreset(this);
            // r1 lane L: MC-36 PoweredLift (blown flaps) and HatchStruts (upper hatch) dropped; lasers bind per mount (PB264Lasers.cs)
            JointLoad = new PB264JointLoadProbe(this);
            AiFlight = new PB264AiFlightGuard(this);
            Bay = new PB264BayController(this);
            features = new PB264Feature[] { Contacts, Propulsion, SpawnPreset, JointLoad, AiFlight, Bay };

            try
            {
                subscribedWeaponManager = aircraft.weaponManager;
                if (subscribedWeaponManager != null) subscribedWeaponManager.OnWeaponsLoaded += HandleWeaponsLoaded;
                aircraft.OnRearmUnit += HandleRearm;
            }
            catch (Exception e) { PB264Log.WarnOnce("ctrl:subscribe", "loadout events not subscribed: " + e.Message); }

            PB264Log.Verbose($"controller attached to {aircraft.name} (networked {aircraft.networked}, LocalSim {aircraft.LocalSim}, simple {aircraft.simplePhysics}).");
            try { OnSpawn?.Invoke(this); }
            catch (Exception e) { PB264Log.WarnOnce("ctrl:onspawn", "an OnSpawn subscriber threw: " + e); }
        }

        static PB264SimMode ComputeMode(Aircraft a)
        {
            if (!a.networked) return PB264SimMode.Preview;
            if (a.LocalSim && !a.simplePhysics) return PB264SimMode.Local;
            return PB264SimMode.Remote;
        }

        void RefreshMode()
        {
            if (Aircraft == null || disposed) return;
            var next = ComputeMode(Aircraft);
            if (next == Mode) return;
            var previous = Mode;
            Mode = next;
            for (int i = 0; i < features.Length; i++) features[i].RunModeChanged(previous, next);
            PB264Log.Verbose($"{DisplayName} mode {previous} -> {next}.");
            try { PB264AIFallbackGuard.LogOwnerCheck(this); }    // r6 diagnostics, VerboseLogging only
            catch (Exception e) { PB264Log.WarnOnce("ctrl:ownercheck", "AI fallback guard owner check failed: " + e.Message); }
            try { OnModeChanged?.Invoke(this); }
            catch (Exception e) { PB264Log.WarnOnce("ctrl:onmode", "an OnModeChanged subscriber threw: " + e); }
        }

        void FixedUpdate()
        {
            if (disposed) return;
            if (Aircraft == null) { Destroy(this); return; }
            // cheap per-step mode check (two bool reads) so an authority change is picked up even without a physics hook
            if ((Aircraft.LocalSim && !Aircraft.simplePhysics) != (Mode == PB264SimMode.Local) && Mode != PB264SimMode.Preview) RefreshMode();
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
                Bay?.MarkDirty();
                LoadoutChanged?.Invoke(this);
            }
            catch (Exception e) { PB264Log.WarnOnce("ctrl:loadout", "loadout handler failed: " + e.Message); }
        }

        void HandleRearm()
        {
            try
            {
                Stations?.Invalidate();
                Contacts?.MarkDirty("rearm");
                JointLoad?.MarkDirty();
                Bay?.MarkDirty();
                LoadoutChanged?.Invoke(this);
            }
            catch (Exception e) { PB264Log.WarnOnce("ctrl:rearm", "rearm handler failed: " + e.Message); }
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
            catch (Exception e) { PB264Log.WarnOnce("ctrl:ondespawn", "an OnDespawn subscriber threw: " + e); }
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
                c.DisposeInternal(restore: !PB264Plugin.Quitting && c.Aircraft != null);
                Destroy(c);
            }
            all.Clear();
            registry.Clear();
        }
    }

    /// <summary>Name -> part lookup over aircraft.partLookup (works in simple and complex physics; after complex physics the
    /// parts are scene roots, so GetComponentsInChildren on the aircraft no longer finds them).</summary>
    public sealed class PB264PartMap
    {
        readonly Dictionary<string, UnitPart> byName = new Dictionary<string, UnitPart>(StringComparer.Ordinal);
        readonly HashSet<string> duplicates = new HashSet<string>(StringComparer.Ordinal);
        readonly Aircraft aircraft;

        public PB264PartMap(Aircraft aircraft)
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
            foreach (var n in PB264Names.RequiredByCore) if (!byName.ContainsKey(n)) missing.Add(n);
            if (missing.Count > 0)
                PB264Log.WarnOnce("names:missing", "bundle part names missing (features using them stay native): " + string.Join(", ", missing) +
                    ". Update PB264Names.cs together with the bundle.");
            if (duplicates.Count > 0)
                PB264Log.WarnOnce("names:duplicate", "duplicate bundle part names (first one used): " + string.Join(", ", duplicates));
        }

        public int Count => byName.Count;

        /// <summary>Part by GameObject name (PB264Names), or null when missing.</summary>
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
