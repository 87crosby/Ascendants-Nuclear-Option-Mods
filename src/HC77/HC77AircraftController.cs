// HC77AircraftController: the per-aircraft owner of all HC-77 runtime state. Added at runtime (never serialized in the
// bundle) to every owned HC-77 the first time Aircraft.SetComplexPhysics / SetSimplePhysics runs for it.
//
// Execution order: [DefaultExecutionOrder(1000)] runs this FixedUpdate after the native MonoBehaviour FixedUpdates of the
// same step (ConstantSpeedProp thrust, LandingGear compression, Transmission). The AI pilot writes its control inputs earlier
// in the step (JobManager runs Pilot.FixedUpdateState from a UniTask at PlayerLoopTiming.FixedUpdate, before scripts), so this
// controller is the last writer of ControlInputs.customAxis1 before the network snapshot is taken (fixes MC-260 B8).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HC77Runtime
{
    /// <summary>How this peer simulates the aircraft.</summary>
    public enum HC77SimMode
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
    public abstract class HC77Feature
    {
        protected readonly HC77AircraftController owner;
        public string Name { get; }
        public bool Failed { get; private set; }

        protected HC77Feature(HC77AircraftController owner, string name) { this.owner = owner; Name = name; }

        protected Aircraft Aircraft => owner.Aircraft;

        /// <summary>True when this feature does work this step (switch on, not failed, mode accepted).</summary>
        public abstract bool Enabled { get; }

        protected virtual void FixedStep(float dt) { }
        protected virtual void FrameStep(float dt) { }
        /// <summary>Physics mode changed (also called once after creation).</summary>
        protected internal virtual void OnModeChanged(HC77SimMode previous, HC77SimMode current) { }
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

        internal void RunModeChanged(HC77SimMode previous, HC77SimMode current)
        {
            if (Failed) return;
            try { OnModeChanged(previous, current); }
            catch (Exception e) { Fail(e); }
        }

        public void Fail(Exception e)
        {
            if (Failed) return;
            Failed = true;
            HC77Log.WarnOnce("feature-fail:" + Name + ":" + e.GetType().Name,
                $"{Name} disabled on {owner.DisplayName} and returned to native behaviour: {e}");
            try { RestoreNative(); } catch (Exception r) { WarnFull("feature-restore:" + Name, $"{Name} restore failed", r); }
        }

        /// <summary>
        /// restore = true: return the native objects to native behaviour (plugin unload / switch off). restore = false: the aircraft is being
        /// destroyed (mission unload, unit destroyed, application quit): its parts are torn down in any order, so writing native state back is
        /// pointless and can throw on half-destroyed objects (QA r1 R-1: "PoweredLift dispose failed: " with an empty message at mission
        /// unload; a Unity player raises a message-less NullReferenceException when native code is called on a destroyed object); only
        /// <see cref="ReleaseOnTeardown"/> runs. The controller downgrades restore to teardown while the application quits or once the
        /// aircraft itself is destroyed (HC77AircraftController.DisposeAll).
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
            HC77Log.WarnOnce(key, what + ": " + Describe(e) + (e != null ? "\n" + e : string.Empty));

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
    public sealed partial class HC77AircraftController : MonoBehaviour
    {
        static readonly Dictionary<Aircraft, HC77AircraftController> registry = new Dictionary<Aircraft, HC77AircraftController>();

        // R3 seam S1 hooks (R3-rt-interfaces (a)): lanes add their features in their own partial file.
        partial void AddLaneA1Features(List<HC77Feature> features);
        partial void AddLaneA2Features(List<HC77Feature> features);
        partial void AddLaneB1Features(List<HC77Feature> features);
        partial void AddLaneB2Features(List<HC77Feature> features);
        static readonly List<HC77AircraftController> all = new List<HC77AircraftController>();

        /// <summary>Every live controller (read-only view; do not cache across frames).</summary>
        public static IReadOnlyList<HC77AircraftController> All => all;

        /// <summary>Raised once per aircraft after the controller and its features exist (any mode, including Preview).</summary>
        public static event Action<HC77AircraftController> OnSpawn;
        /// <summary>Raised when the controller is destroyed (aircraft destroyed or plugin unloaded).</summary>
        public static event Action<HC77AircraftController> OnDespawn;
        /// <summary>Raised when an aircraft's HC77SimMode changes (after the features have switched).</summary>
        public static event Action<HC77AircraftController> OnModeChanged;
        /// <summary>Raised after WeaponManager.OnWeaponsLoaded or Unit.OnRearmUnit for this aircraft (stations re-indexed).</summary>
        public event Action<HC77AircraftController> LoadoutChanged;

        public Aircraft Aircraft { get; private set; }
        public HC77SimMode Mode { get; private set; } = HC77SimMode.None;
        public float SpawnTime { get; private set; }
        public string DisplayName { get; private set; } = "HC-77";

        public HC77PartMap Parts { get; private set; }
        public HC77Contacts Contacts { get; private set; }
        public HC77Propulsion Propulsion { get; private set; }
        /// <summary>The data config instance this aircraft was gated by (HC77Plugin.ConfigFor; HC77 or a copy key).</summary>
        public HC77RuntimeConfig Config { get; private set; }
        /// <summary>Upper-hatch actuator visuals (I-09, design cargo.ramp_hatch.upper_hatch.actuators).</summary>
        public HC77HatchStruts HatchStruts { get; private set; }
        public HC77Stations Stations { get; private set; }

        HC77Feature[] features = Array.Empty<HC77Feature>();
        WeaponManager subscribedWeaponManager;
        bool disposed;

        // ---- queries --------------------------------------------------------------------------------------------------
        public bool IsLocalSim => Mode == HC77SimMode.Local;
        public bool IsPreview => Mode == HC77SimMode.Preview;
        public bool IsServer => Aircraft != null && Aircraft.IsServer;
        /// <summary>No player owns the aircraft (AI pilot, or unoccupied).</summary>
        public bool IsAI => Aircraft != null && Aircraft.Player == null;
        /// <summary>The local player flies this aircraft.</summary>
        public bool IsLocalPlayer => Aircraft != null && GameManager.IsLocalAircraft(Aircraft);

        /// <summary>The controller of an owned HC-77, or null (not HC-77, prefab, or not yet spawned).</summary>
        public static HC77AircraftController Get(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            if (registry.TryGetValue(aircraft, out var c) && c != null && !c.disposed) return c;
            return null;
        }

        public static HC77AircraftController Get(Unit unit) => unit is Aircraft a ? Get(a) : null;

        public static bool TryGet(Aircraft aircraft, out HC77AircraftController controller)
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
                c = aircraft.gameObject.GetComponent<HC77AircraftController>() ?? aircraft.gameObject.AddComponent<HC77AircraftController>();
                c.Initialize(aircraft);
            }
            c.RefreshMode();
        }

        void Initialize(Aircraft aircraft)
        {
            Aircraft = aircraft;
            Config = HC77Plugin.ConfigFor(aircraft);
            SpawnTime = Time.time;
            DisplayName = (Config?.AircraftKey ?? HC77Names.DisplayName) + " #" + aircraft.GetInstanceID();
            registry[aircraft] = this;
            if (!all.Contains(this)) all.Add(this);

            Parts = new HC77PartMap(aircraft);
            Stations = new HC77Stations(this);
            Contacts = new HC77Contacts(this);
            Propulsion = new HC77Propulsion(this);
            // the spawn preset subscribes Aircraft.onSpawnedInPosition here: native OnStartClient raises it after SetLocalSim ->
            // SetComplexPhysics (this attach) and before the props' first FixedUpdate
            HatchStruts = new HC77HatchStruts(this);
            // R2 skeleton: contacts (copy) + propulsion binding. HC77HatchStruts is an MC-36 feature with no HC-77 marker
            // (the HC-77 RampStrut pair is an R3 door feature): constructed for the API, not stepped.
            // R3 seam S1: lane features join through the partial hooks (A1 then A2; B1 / B2 are R4), each in its own
            // HC77AircraftController.<lane>.cs; an unimplemented hook compiles away.
            var list = new List<HC77Feature> { Contacts, Propulsion };
            AddLaneA1Features(list);
            AddLaneA2Features(list);
            AddLaneB1Features(list);
            AddLaneB2Features(list);
            features = list.ToArray();

            try
            {
                subscribedWeaponManager = aircraft.weaponManager;
                if (subscribedWeaponManager != null) subscribedWeaponManager.OnWeaponsLoaded += HandleWeaponsLoaded;
                aircraft.OnRearmUnit += HandleRearm;
            }
            catch (Exception e) { HC77Log.WarnOnce("ctrl:subscribe", "loadout events not subscribed: " + e.Message); }

            HC77Log.Verbose($"controller attached to {aircraft.name} (networked {aircraft.networked}, LocalSim {aircraft.LocalSim}, simple {aircraft.simplePhysics}).");
            try { OnSpawn?.Invoke(this); }
            catch (Exception e) { HC77Log.WarnOnce("ctrl:onspawn", "an OnSpawn subscriber threw: " + e); }
        }

        static HC77SimMode ComputeMode(Aircraft a)
        {
            if (!a.networked) return HC77SimMode.Preview;
            if (a.LocalSim && !a.simplePhysics) return HC77SimMode.Local;
            return HC77SimMode.Remote;
        }

        void RefreshMode()
        {
            if (Aircraft == null || disposed) return;
            var next = ComputeMode(Aircraft);
            if (next == Mode) return;
            var previous = Mode;
            Mode = next;
            for (int i = 0; i < features.Length; i++) features[i].RunModeChanged(previous, next);
            HC77Log.Verbose($"{DisplayName} mode {previous} -> {next}.");
            try { OnModeChanged?.Invoke(this); }
            catch (Exception e) { HC77Log.WarnOnce("ctrl:onmode", "an OnModeChanged subscriber threw: " + e); }
        }

        void FixedUpdate()
        {
            if (disposed) return;
            if (Aircraft == null) { Destroy(this); return; }
            // cheap per-step mode check (two bool reads) so an authority change is picked up even without a physics hook
            if ((Aircraft.LocalSim && !Aircraft.simplePhysics) != (Mode == HC77SimMode.Local) && Mode != HC77SimMode.Preview) RefreshMode();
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
                LoadoutChanged?.Invoke(this);
            }
            catch (Exception e) { HC77Log.WarnOnce("ctrl:loadout", "loadout handler failed: " + e.Message); }
        }

        void HandleRearm()
        {
            try
            {
                Stations?.Invalidate();
                Contacts?.MarkDirty("rearm");
                LoadoutChanged?.Invoke(this);
            }
            catch (Exception e) { HC77Log.WarnOnce("ctrl:rearm", "rearm handler failed: " + e.Message); }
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
            catch (Exception e) { HC77Log.WarnOnce("ctrl:ondespawn", "an OnDespawn subscriber threw: " + e); }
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
                c.DisposeInternal(restore: !HC77Plugin.Quitting && c.Aircraft != null);
                Destroy(c);
            }
            all.Clear();
            registry.Clear();
        }
    }

    /// <summary>Name -> part lookup over aircraft.partLookup (works in simple and complex physics; after complex physics the
    /// parts are scene roots, so GetComponentsInChildren on the aircraft no longer finds them).</summary>
    public sealed class HC77PartMap
    {
        readonly Dictionary<string, UnitPart> byName = new Dictionary<string, UnitPart>(StringComparer.Ordinal);
        readonly HashSet<string> duplicates = new HashSet<string>(StringComparer.Ordinal);
        readonly Aircraft aircraft;

        public HC77PartMap(Aircraft aircraft)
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
            foreach (var n in HC77Names.RequiredByCore) if (!byName.ContainsKey(n)) missing.Add(n);
            if (missing.Count > 0)
                HC77Log.WarnOnce("names:missing", "bundle part names missing (features using them stay native): " + string.Join(", ", missing) +
                    ". Update HC77Names.cs together with the bundle.");
            if (duplicates.Count > 0)
                HC77Log.WarnOnce("names:duplicate", "duplicate bundle part names (first one used): " + string.Join(", ", duplicates));
        }

        public int Count => byName.Count;

        /// <summary>Part by GameObject name (HC77Names), or null when missing.</summary>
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
