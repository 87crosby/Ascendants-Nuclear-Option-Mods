// SU34AircraftController: the per-aircraft owner of all Su-34 runtime state. Added at runtime (never serialized in the
// bundle) to every owned Su-34 the first time Aircraft.SetComplexPhysics / SetSimplePhysics runs for it.
//
// Execution order: [DefaultExecutionOrder(1000)] runs this FixedUpdate after the native MonoBehaviour FixedUpdates of the
// same step (engine thrust, LandingGear compression). The AI pilot writes its control inputs earlier
// in the step (JobManager runs Pilot.FixedUpdateState from a UniTask at PlayerLoopTiming.FixedUpdate, before scripts).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SU34Runtime
{
    /// <summary>How this peer simulates the aircraft.</summary>
    public enum SU34SimMode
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
    public abstract class SU34Feature
    {
        protected readonly SU34AircraftController owner;
        public string Name { get; }
        public bool Failed { get; private set; }

        protected SU34Feature(SU34AircraftController owner, string name) { this.owner = owner; Name = name; }

        protected Aircraft Aircraft => owner.Aircraft;

        /// <summary>True when this feature does work this step (switch on, not failed, mode accepted).</summary>
        public abstract bool Enabled { get; }

        protected virtual void FixedStep(float dt) { }
        protected virtual void FrameStep(float dt) { }
        /// <summary>Physics mode changed (also called once after creation).</summary>
        protected internal virtual void OnModeChanged(SU34SimMode previous, SU34SimMode current) { }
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

        internal void RunModeChanged(SU34SimMode previous, SU34SimMode current)
        {
            if (Failed) return;
            try { OnModeChanged(previous, current); }
            catch (Exception e) { Fail(e); }
        }

        public void Fail(Exception e)
        {
            if (Failed) return;
            Failed = true;
            SU34Log.WarnOnce("feature-fail:" + Name + ":" + e.GetType().Name,
                $"{Name} disabled on {owner.DisplayName} and returned to native behaviour: {e}");
            try { RestoreNative(); } catch (Exception r) { WarnFull("feature-restore:" + Name, $"{Name} restore failed", r); }
        }

        /// <summary>
        /// restore = true: return the native objects to native behaviour (plugin unload / switch off). restore = false: the aircraft is being
        /// destroyed (mission unload, unit destroyed, application quit): its parts are torn down in any order, so writing native state back is
        /// pointless and can throw on half-destroyed objects (QA r1 R-1: "PoweredLift dispose failed: " with an empty message at mission
        /// unload; a Unity player raises a message-less NullReferenceException when native code is called on a destroyed object); only
        /// <see cref="ReleaseOnTeardown"/> runs. The controller downgrades restore to teardown while the application quits or once the
        /// aircraft itself is destroyed (SU34AircraftController.DisposeAll).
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
            SU34Log.WarnOnce(key, what + ": " + Describe(e) + (e != null ? "\n" + e : string.Empty));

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
    public sealed class SU34AircraftController : MonoBehaviour
    {
        static readonly Dictionary<Aircraft, SU34AircraftController> registry = new Dictionary<Aircraft, SU34AircraftController>();
        static readonly List<SU34AircraftController> all = new List<SU34AircraftController>();

        /// <summary>Every live controller (read-only view; do not cache across frames).</summary>
        public static IReadOnlyList<SU34AircraftController> All => all;

        /// <summary>Raised once per aircraft after the controller and its features exist (any mode, including Preview).</summary>
        public static event Action<SU34AircraftController> OnSpawn;
        /// <summary>Raised when the controller is destroyed (aircraft destroyed or plugin unloaded).</summary>
        public static event Action<SU34AircraftController> OnDespawn;
        /// <summary>Raised when an aircraft's SU34SimMode changes (after the features have switched).</summary>
        public static event Action<SU34AircraftController> OnModeChanged;
        /// <summary>Raised after WeaponManager.OnWeaponsLoaded or Unit.OnRearmUnit for this aircraft (stations re-indexed).</summary>
        public event Action<SU34AircraftController> LoadoutChanged;

        public Aircraft Aircraft { get; private set; }
        public SU34SimMode Mode { get; private set; } = SU34SimMode.None;
        public float SpawnTime { get; private set; }
        public string DisplayName { get; private set; } = SU34Names.DisplayName;

        public SU34PartMap Parts { get; private set; }
        public SU34Contacts Contacts { get; private set; }
        public SU34Stations Stations { get; private set; }
        /// <summary>Joint-load probe (read-only; [JointLoadProbe] Enabled, default off).</summary>
        public SU34JointLoadProbe JointLoad { get; private set; }
        /// <summary>Explicit root inertia tensor (SetComplexPhysics / ModifyMass postfixes; per-step backstop + logs).</summary>
        public SU34RootInertiaFeature RootInertia { get; private set; }
        /// <summary>One-time root rigid-body read-back (mass, tensor, CoM, solver).</summary>
        public SU34PhysicsReadback Readback { get; private set; }
        /// <summary>AI-only takeoff and landing flight assist (0.1.4; LocalSim AI only, never touches player aircraft).</summary>
        public SU34AiFlightAssist AiFlight { get; private set; }
        /// <summary>Player takeoff &amp; ground-roll anti-flip stability guard (0.1.5; gear deployed below 14 m AGL only).</summary>
        public SU34TakeoffStability TakeoffStability { get; private set; }
        internal SU34EngineFans EngineFans { get; private set; }
        /// <summary>Per-step cost of this controller's features (3,000-step mean, [Debug] VerboseLogging).</summary>
        public SU34StepCost StepCost { get; } = new SU34StepCost();

        SU34Feature[] features = Array.Empty<SU34Feature>();
        WeaponManager subscribedWeaponManager;
        bool disposed;

        // ---- queries --------------------------------------------------------------------------------------------------
        public bool IsLocalSim => Mode == SU34SimMode.Local;
        public bool IsPreview => Mode == SU34SimMode.Preview;
        public bool IsServer => Aircraft != null && Aircraft.IsServer;
        /// <summary>No player owns the aircraft (AI pilot, or unoccupied).</summary>
        public bool IsAI => Aircraft != null && Aircraft.Player == null;
        /// <summary>The local player flies this aircraft.</summary>
        public bool IsLocalPlayer => Aircraft != null && GameManager.IsLocalAircraft(Aircraft);

        /// <summary>The controller of an owned Su-34, or null (not Su-34, prefab, or not yet spawned).</summary>
        public static SU34AircraftController Get(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            if (registry.TryGetValue(aircraft, out var c) && c != null && !c.disposed) return c;
            return null;
        }

        public static SU34AircraftController Get(Unit unit) => unit is Aircraft a ? Get(a) : null;

        public static bool TryGet(Aircraft aircraft, out SU34AircraftController controller)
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
                c = aircraft.gameObject.GetComponent<SU34AircraftController>() ?? aircraft.gameObject.AddComponent<SU34AircraftController>();
                c.Initialize(aircraft);
            }
            c.RefreshMode();
        }

        void Initialize(Aircraft aircraft)
        {
            Aircraft = aircraft;
            SpawnTime = Time.time;
            DisplayName = SU34Names.DisplayName + " #" + aircraft.GetInstanceID();
            registry[aircraft] = this;
            if (!all.Contains(this)) all.Add(this);

            Parts = new SU34PartMap(aircraft);
            Stations = new SU34Stations(this);
            Contacts = new SU34Contacts(this);
            JointLoad = new SU34JointLoadProbe(this);
            // created before the first SetComplexPhysics returns (this attach runs in the Priority.Low lifecycle postfix; the
            // RootInertia postfix runs at Priority.VeryLow after it and finds this feature)
            RootInertia = new SU34RootInertiaFeature(this);
            Readback = new SU34PhysicsReadback(this);
            AiFlight = new SU34AiFlightAssist(this);
            TakeoffStability = new SU34TakeoffStability(this);
            EngineFans = new SU34EngineFans(this);
            features = new SU34Feature[] { Contacts, JointLoad, RootInertia, Readback, AiFlight, TakeoffStability, EngineFans };

            try
            {
                subscribedWeaponManager = aircraft.weaponManager;
                if (subscribedWeaponManager != null) subscribedWeaponManager.OnWeaponsLoaded += HandleWeaponsLoaded;
                aircraft.OnRearmUnit += HandleRearm;
            }
            catch (Exception e) { SU34Log.WarnOnce("ctrl:subscribe", "loadout events not subscribed: " + e.Message); }

            SU34Log.Verbose($"controller attached to {aircraft.name} (networked {aircraft.networked}, LocalSim {aircraft.LocalSim}, simple {aircraft.simplePhysics}).");
            try { OnSpawn?.Invoke(this); }
            catch (Exception e) { SU34Log.WarnOnce("ctrl:onspawn", "an OnSpawn subscriber threw: " + e); }
        }

        static SU34SimMode ComputeMode(Aircraft a)
        {
            if (!a.networked) return SU34SimMode.Preview;
            if (a.LocalSim && !a.simplePhysics) return SU34SimMode.Local;
            return SU34SimMode.Remote;
        }

        void RefreshMode()
        {
            if (Aircraft == null || disposed) return;
            var next = ComputeMode(Aircraft);
            if (next == Mode) return;
            var previous = Mode;
            Mode = next;
            for (int i = 0; i < features.Length; i++) features[i].RunModeChanged(previous, next);
            SU34Log.Verbose($"{DisplayName} mode {previous} -> {next}.");
            try { OnModeChanged?.Invoke(this); }
            catch (Exception e) { SU34Log.WarnOnce("ctrl:onmode", "an OnModeChanged subscriber threw: " + e); }
        }

        void FixedUpdate()
        {
            if (disposed) return;
            if (Aircraft == null) { Destroy(this); return; }
            // cheap per-step mode check (two bool reads) so an authority change is picked up even without a physics hook
            if ((Aircraft.LocalSim && !Aircraft.simplePhysics) != (Mode == SU34SimMode.Local) && Mode != SU34SimMode.Preview) RefreshMode();
            float dt = Time.fixedDeltaTime;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < features.Length; i++) features[i].RunFixed(dt);
            if (Mode == SU34SimMode.Local && StepCost.Add(System.Diagnostics.Stopwatch.GetTimestamp() - t0) && SU34Plugin.VerboseLogging != null && SU34Plugin.VerboseLogging.Value)
                SU34Log.Info($"{DisplayName}: runtime cost {StepCost.LastMeanMs:F4} ms per physics step (mean of {SU34StepCost.Window} steps, max {StepCost.LastMaxMs:F3} ms).");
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
            catch (Exception e) { SU34Log.WarnOnce("ctrl:loadout", "loadout handler failed: " + e.Message); }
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
            catch (Exception e) { SU34Log.WarnOnce("ctrl:rearm", "rearm handler failed: " + e.Message); }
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
            catch (Exception e) { SU34Log.WarnOnce("ctrl:ondespawn", "an OnDespawn subscriber threw: " + e); }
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
                c.DisposeInternal(restore: !SU34Plugin.Quitting && c.Aircraft != null);
                Destroy(c);
            }
            all.Clear();
            registry.Clear();
        }
    }

    /// <summary>Name -> part lookup over aircraft.partLookup (works in simple and complex physics; after complex physics the
    /// parts are scene roots, so GetComponentsInChildren on the aircraft no longer finds them).</summary>
    public sealed class SU34PartMap
    {
        readonly Dictionary<string, UnitPart> byName = new Dictionary<string, UnitPart>(StringComparer.Ordinal);
        readonly HashSet<string> duplicates = new HashSet<string>(StringComparer.Ordinal);
        readonly Aircraft aircraft;

        public SU34PartMap(Aircraft aircraft)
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
            if (duplicates.Count > 0)
                SU34Log.WarnOnce("names:duplicate", "duplicate bundle part names (first one used): " + string.Join(", ", duplicates));
        }

        public int Count => byName.Count;

        /// <summary>Part by GameObject name (QA / tools only; the runtime features never look a part up by a literal name), or null.</summary>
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
