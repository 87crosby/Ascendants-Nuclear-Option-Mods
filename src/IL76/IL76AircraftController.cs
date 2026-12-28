// IL76AircraftController: the per-aircraft owner of the Il-76 runtime's per-aircraft state (contact exclusion, root inertia backstop,
// joint-load probe). Added at runtime (never serialized in the bundle) to every owned Il-76 the first time Aircraft.SetComplexPhysics /
// SetSimplePhysics runs for it. Mass centres, wing mechanization, vapour points and the map icon are static, patch-driven features.
// Per-step cost: the features' RunFixed only (contacts: census every 2 s, a 256-pair backstop and 32 release checks; root inertia: one
// tensor compare; joint-load probe: off by default).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace IL76Runtime
{
    /// <summary>How this peer simulates the aircraft.</summary>
    public enum IL76SimMode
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
    public abstract class IL76Feature
    {
        protected readonly IL76AircraftController owner;
        public string Name { get; }
        public bool Failed { get; private set; }

        protected IL76Feature(IL76AircraftController owner, string name) { this.owner = owner; Name = name; }

        protected Aircraft Aircraft => owner.Aircraft;

        /// <summary>True when this feature does work this step (switch on, not failed, mode accepted).</summary>
        public abstract bool Enabled { get; }

        protected virtual void FixedStep(float dt) { }
        protected virtual void FrameStep(float dt) { }
        /// <summary>Physics mode changed (also called once after creation).</summary>
        protected internal virtual void OnModeChanged(IL76SimMode previous, IL76SimMode current) { }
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

        internal void RunModeChanged(IL76SimMode previous, IL76SimMode current)
        {
            if (Failed) return;
            try { OnModeChanged(previous, current); }
            catch (Exception e) { Fail(e); }
        }

        public void Fail(Exception e)
        {
            if (Failed) return;
            Failed = true;
            IL76Log.WarnOnce("feature-fail:" + Name + ":" + e.GetType().Name,
                $"{Name} disabled on {owner.DisplayName} and returned to native behaviour: {e}");
            try { RestoreNative(); } catch (Exception r) { WarnFull("feature-restore:" + Name, $"{Name} restore failed", r); }
        }

        /// <summary>
        /// restore = true: return the native objects to native behaviour (plugin unload / switch off). restore = false: the aircraft is being
        /// destroyed (mission unload, unit destroyed, application quit): its parts are torn down in any order, so writing native state back is
        /// pointless and can throw on half-destroyed objects (QA r1 R-1: "PoweredLift dispose failed: " with an empty message at mission
        /// unload; a Unity player raises a message-less NullReferenceException when native code is called on a destroyed object); only
        /// <see cref="ReleaseOnTeardown"/> runs. The controller downgrades restore to teardown while the application quits or once the
        /// aircraft itself is destroyed (IL76AircraftController.DisposeAll).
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
            IL76Log.WarnOnce(key, what + ": " + Describe(e) + (e != null ? "\n" + e : string.Empty));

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
    public sealed class IL76AircraftController : MonoBehaviour
    {
        static readonly Dictionary<Aircraft, IL76AircraftController> registry = new Dictionary<Aircraft, IL76AircraftController>();
        static readonly List<IL76AircraftController> all = new List<IL76AircraftController>();

        /// <summary>Every live controller (read-only view; do not cache across frames).</summary>
        public static IReadOnlyList<IL76AircraftController> All => all;

        /// <summary>Raised once per aircraft after the controller and its features exist (any mode, including Preview).</summary>
        public static event Action<IL76AircraftController> OnSpawn;
        /// <summary>Raised when the controller is destroyed (aircraft destroyed or plugin unloaded).</summary>
        public static event Action<IL76AircraftController> OnDespawn;
        /// <summary>Raised when an aircraft's IL76SimMode changes (after the features have switched).</summary>
        public static event Action<IL76AircraftController> OnModeChanged;
        /// <summary>Raised after WeaponManager.OnWeaponsLoaded or Unit.OnRearmUnit for this aircraft (stations re-indexed).</summary>
        public event Action<IL76AircraftController> LoadoutChanged;

        public Aircraft Aircraft { get; private set; }
        public IL76SimMode Mode { get; private set; } = IL76SimMode.None;
        public float SpawnTime { get; private set; }
        public string DisplayName { get; private set; } = IL76Names.DisplayName;

        public IL76PartMap Parts { get; private set; }
        public IL76Contacts Contacts { get; private set; }
        /// <summary>Joint-load probe (read-only telemetry; switch [Features] JointLoadProbe, default off).</summary>
        public IL76JointLoadProbe JointLoad { get; private set; }
        /// <summary>Explicit root inertia tensor (written from the SetComplexPhysics / ModifyMass postfixes; per-step backstop + logs).</summary>
        public IL76RootInertiaFeature RootInertia { get; private set; }
        /// <summary>R0b: four turbofans (Turbofan + JetNozzle), weight on wheels, fan spin (HC-74 / HC-77 port).</summary>
        public IL76Propulsion Propulsion { get; private set; }
        /// <summary>R0b: ground-only thrust reverse on the fitted (outboard) engines (HC-74 port).</summary>
        public IL76ThrustReverser ThrustReverser { get; private set; }
        /// <summary>R0b: rear cargo doors, air-drop guard, ground-unload fix (HC-74 / HC-77 port).</summary>
        public IL76DoorController Doors { get; private set; }
        /// <summary>fix013: rear leaf hulls off while their doors are open (independent of [Features] DoorController).</summary>
        public IL76LeafColliderGate LeafGate { get; private set; }
        /// <summary>QA mass probe + mass levers (R1a m7; switch [QA] MassProbe, default off).</summary>
        public IL76MassProbe MassProbe { get; private set; }
        /// <summary>CI-109 L70 AI take-off wings-level assist (R1a port).</summary>
        public IL76AiTakeoffAssist AiTakeoffAssist { get; private set; }
        /// <summary>D74 AI landing assist (bank cap, early gear, flare cushion, rollout wings-level; R0b: rear-gun guard removed).</summary>
        public IL76AiLandingAssist AiLandingAssist { get; private set; }
        /// <summary>r6 gear-linked high-lift configuration (flap camber + trimmable stabilizer; IL76HighLift.cs).</summary>
        public IL76HighLift HighLift { get; private set; }

        IL76Feature[] features = Array.Empty<IL76Feature>();
        WeaponManager subscribedWeaponManager;
        bool disposed;

        // ---- queries --------------------------------------------------------------------------------------------------
        public bool IsLocalSim => Mode == IL76SimMode.Local;
        public bool IsPreview => Mode == IL76SimMode.Preview;
        public bool IsServer => Aircraft != null && Aircraft.IsServer;
        /// <summary>No player owns the aircraft (AI pilot, or unoccupied).</summary>
        public bool IsAI => Aircraft != null && Aircraft.Player == null;
        /// <summary>The local player flies this aircraft.</summary>
        public bool IsLocalPlayer => Aircraft != null && GameManager.IsLocalAircraft(Aircraft);

        // ---- owner-side toast (R1a RV9, HC-74 0.6.0 HC74AircraftController.Toast port) ----------------------------------------------
        readonly Dictionary<string, float> toastTimes = new Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>Show a toast in the aircraft actions report (AircraftActionsReport.ReportText(string, float), AircraftActionsReport.cs:19)
        /// for the local player's aircraft only; the same text at most once per 1.5 s.</summary>
        internal void Toast(string text)
        {
            if (string.IsNullOrEmpty(text) || Aircraft == null) return;
            try
            {
                if (!GameManager.IsLocalAircraft(Aircraft)) return;
                float now = Time.unscaledTime;
                if (toastTimes.TryGetValue(text, out float last) && now - last < 1.5f) return;
                toastTimes[text] = now;
                var report = SceneSingleton<AircraftActionsReport>.i;
                if (report != null) report.ReportText(text, 3f);
            }
            catch (Exception e) { IL76Log.WarnOnce("toast", "toast failed: " + e.Message); }
        }

        /// <summary>The controller of an owned Il-76, or null (not Il-76, prefab, or not yet spawned).</summary>
        public static IL76AircraftController Get(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            if (registry.TryGetValue(aircraft, out var c) && c != null && !c.disposed) return c;
            return null;
        }

        public static IL76AircraftController Get(Unit unit) => unit is Aircraft a ? Get(a) : null;

        public static bool TryGet(Aircraft aircraft, out IL76AircraftController controller)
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
                c = aircraft.gameObject.GetComponent<IL76AircraftController>() ?? aircraft.gameObject.AddComponent<IL76AircraftController>();
                c.Initialize(aircraft);
            }
            c.RefreshMode();
        }

        void Initialize(Aircraft aircraft)
        {
            Aircraft = aircraft;
            SpawnTime = Time.time;
            DisplayName = IL76Names.DisplayName + " #" + aircraft.GetInstanceID();
            registry[aircraft] = this;
            if (!all.Contains(this)) all.Add(this);

            Parts = new IL76PartMap(aircraft);
            Contacts = new IL76Contacts(this);
            JointLoad = new IL76JointLoadProbe(this);
            // created here, before the first SetComplexPhysics returns (this attach runs in the Priority.Low lifecycle postfix; the
            // RootInertia postfix runs at Priority.VeryLow after it and finds this feature)
            RootInertia = new IL76RootInertiaFeature(this);
            Propulsion = new IL76Propulsion(this);
            ThrustReverser = new IL76ThrustReverser(this);
            Doors = new IL76DoorController(this);
            LeafGate = new IL76LeafColliderGate(this);
            MassProbe = new IL76MassProbe(this);
            AiTakeoffAssist = new IL76AiTakeoffAssist(this);
            AiLandingAssist = new IL76AiLandingAssist(this);
            HighLift = new IL76HighLift(this);
            // Propulsion steps before ThrustReverser (it reads WeightOnWheels and owns the reverse reset); LeafGate after Doors (fix013)
            features = new IL76Feature[] { Contacts, JointLoad, RootInertia, Propulsion, ThrustReverser, Doors, LeafGate, MassProbe, AiTakeoffAssist, AiLandingAssist, HighLift, new IL76GearVisuals(this) };

            try
            {
                subscribedWeaponManager = aircraft.weaponManager;
                if (subscribedWeaponManager != null) subscribedWeaponManager.OnWeaponsLoaded += HandleWeaponsLoaded;
                aircraft.OnRearmUnit += HandleRearm;
            }
            catch (Exception e) { IL76Log.WarnOnce("ctrl:subscribe", "loadout events not subscribed: " + e.Message); }

            IL76Log.Verbose($"controller attached to {aircraft.name} (networked {aircraft.networked}, LocalSim {aircraft.LocalSim}, simple {aircraft.simplePhysics}).");
            try { IL76WingVisuals.Attach(aircraft); }
            catch (Exception e) { IL76Log.WarnOnce("ctrl:wing", "Il-76 wing finish unavailable: "+e); }
            try { OnSpawn?.Invoke(this); }
            catch (Exception e) { IL76Log.WarnOnce("ctrl:onspawn", "an OnSpawn subscriber threw: " + e); }
        }

        static IL76SimMode ComputeMode(Aircraft a)
        {
            if (!a.networked) return IL76SimMode.Preview;
            if (a.LocalSim && !a.simplePhysics) return IL76SimMode.Local;
            return IL76SimMode.Remote;
        }

        void RefreshMode()
        {
            if (Aircraft == null || disposed) return;
            var next = ComputeMode(Aircraft);
            if (next == Mode) return;
            var previous = Mode;
            Mode = next;
            for (int i = 0; i < features.Length; i++) features[i].RunModeChanged(previous, next);
            IL76Log.Verbose($"{DisplayName} mode {previous} -> {next}.");
            try { OnModeChanged?.Invoke(this); }
            catch (Exception e) { IL76Log.WarnOnce("ctrl:onmode", "an OnModeChanged subscriber threw: " + e); }
        }

        void FixedUpdate()
        {
            if (disposed) return;
            if (Aircraft == null) { Destroy(this); return; }
            // cheap per-step mode check (two bool reads) so an authority change is picked up even without a physics hook
            if ((Aircraft.LocalSim && !Aircraft.simplePhysics) != (Mode == IL76SimMode.Local) && Mode != IL76SimMode.Preview) RefreshMode();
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
                Contacts?.MarkDirty("weapons loaded");
                JointLoad?.MarkDirty();
                LoadoutChanged?.Invoke(this);
            }
            catch (Exception e) { IL76Log.WarnOnce("ctrl:loadout", "loadout handler failed: " + e.Message); }
        }

        void HandleRearm()
        {
            try
            {
                Contacts?.MarkDirty("rearm");
                JointLoad?.MarkDirty();
                LoadoutChanged?.Invoke(this);
            }
            catch (Exception e) { IL76Log.WarnOnce("ctrl:rearm", "rearm handler failed: " + e.Message); }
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
            catch (Exception e) { IL76Log.WarnOnce("ctrl:ondespawn", "an OnDespawn subscriber threw: " + e); }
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
                c.DisposeInternal(restore: !IL76Plugin.Quitting && c.Aircraft != null);
                Destroy(c);
            }
            all.Clear();
            registry.Clear();
        }
    }

    /// <summary>Part-KEY -> part lookup over aircraft.partLookup (works in simple and complex physics; after complex physics the
    /// parts are scene roots, so GetComponentsInChildren on the aircraft no longer finds them). Keys come from IL76Names.KeyOf; no
    /// part list or count is assumed: parts without a key (donor objects) are counted only.</summary>
    public sealed class IL76PartMap
    {
        readonly Dictionary<string, UnitPart> byKey = new Dictionary<string, UnitPart>(StringComparer.Ordinal);
        readonly HashSet<string> duplicates = new HashSet<string>(StringComparer.Ordinal);
        readonly Aircraft aircraft;

        public IL76PartMap(Aircraft aircraft)
        {
            this.aircraft = aircraft;
            if (aircraft.partLookup != null)
            {
                foreach (var p in aircraft.partLookup)
                {
                    if (p == null || p.parentUnit != aircraft) continue;
                    var k = IL76Names.KeyOf(p.gameObject.name);
                    if (k == null) { Unkeyed++; continue; }
                    if (byKey.ContainsKey(k)) duplicates.Add(k);
                    else byKey.Add(k, p);
                }
            }
            if (duplicates.Count > 0)
                IL76Log.WarnOnce("names:duplicate", "duplicate part keys (first one used; key-bound features may stay native): " + string.Join(", ", duplicates));
        }

        public int Count => byKey.Count;
        /// <summary>Own parts whose GameObject name gives no key (not IL76_*, not the root, not an engine alias).</summary>
        public int Unkeyed { get; private set; }

        /// <summary>Part by key (IL76Names.KeyOf), or null when missing or duplicated.</summary>
        public UnitPart Find(string key)
        {
            if (key == null || duplicates.Contains(key)) return null;
            return byKey.TryGetValue(key, out var p) && p != null ? p : null;
        }

        public bool IsDuplicate(string key) => duplicates.Contains(key);

        /// <summary>First component T on the part with this key (children included), or null.</summary>
        public T FindComponent<T>(string key) where T : Component
        {
            var p = Find(key);
            return p != null ? p.GetComponentInChildren<T>(true) : null;
        }

        /// <summary>Every component T on the part with this key (children included; route B: both discs), never null.</summary>
        public T[] FindComponents<T>(string key) where T : Component
        {
            var p = Find(key);
            return p != null ? p.GetComponentsInChildren<T>(true) : Array.Empty<T>();
        }

        /// <summary>Owned, attached parts (iterate without allocation: <c>foreach (var p in map.Aircraft.partLookup)</c>).</summary>
        public Aircraft Aircraft => aircraft;
    }
}
