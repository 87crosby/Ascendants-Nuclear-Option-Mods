// IL76DoorController (R0b, rear-only port of HC-74 0.6.0 HC74DoorController + HC-77 0.3.3 ground-unload fix): the Il-76 cargo
// doors = native CargoRamp on part CargoRamp + one native BayDoor on each of Clamshell_L, Clamshell_R, CentreDoor (IL76Keys).
//   * key [Doors] RearKey (default RightBracket, local player aircraft only): toggle; gates IL76DoorLogic (ground <= 20 m/s, air =
//     air-drop envelope IAS / radarAlt / AoA); auto-close above the envelope / on the ground above 20 m/s; never closes on a unit.
//   * 0.5.11 flush latch: fuselageLatch re-posed to -0.08 deg along the closing arc so Closing() latches flush at 0.00 deg
//     (IL76RampFlushLogic), restored on RestoreNative.
//   * HC-77 ground-unload fix: a released ground vehicle (tracked from the MountedCargo.PushCargoOut prefix) that sits inside the hold /
//     ramp volume while the ramp is open or unlatched gets private GroundVehicle.resetStationary = true every FixedUpdate (native
//     TryAttachToSurface cannot snap it through the ramp collider); the doors never close on it.
//   * air-drop guard: MountedCargo.Fire prefix refuses a rear-cargo release outside IL76DoorLogic.ReleaseAllowed (ramp open + envelope);
//     Prefix + Finalizer (L30), IL76 key-gated, the native call runs untouched for every other aircraft.
// Native facts (BABDD626): CargoRamp.OpenDoor(float) CargoRamp.cs:174 (DisableLatch, openTimer, opening); rampState private enum
// (Opening 0 / Open 1 / Closing 2); Closing latches at the fuselageLatch and disables the component; BayDoor.OpenDoor(float)
// BayDoor.cs:37, close = openTimer 0; GroundVehicle.resetStationary private bool (GroundVehicle.cs:241, consumed :1119).
// Simulating peer only (Mode Local); MP door sync is native (CargoRamp / BayDoor) where it exists, else an open item.
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace IL76Runtime
{
    internal static class IL76DoorNative
    {
        public const int StateOpening = 0, StateOpen = 1, StateClosing = 2;
        public static readonly AccessTools.FieldRef<BayDoor, float> OpenTimer = IL76Reflect.Field<BayDoor, float>("openTimer");
        public static readonly AccessTools.FieldRef<BayDoor, float> OpenAmount = IL76Reflect.Field<BayDoor, float>("openAmount");
        public static readonly AccessTools.FieldRef<CargoRamp, float> CurrentAngle = IL76Reflect.Field<CargoRamp, float>("currentAngle");
        public static readonly AccessTools.FieldRef<CargoRamp, Transform> RampLatch = IL76Reflect.Field<CargoRamp, Transform>("rampLatch");
        public static readonly AccessTools.FieldRef<CargoRamp, Transform> FuselageLatch = IL76Reflect.Field<CargoRamp, Transform>("fuselageLatch");
        public static readonly AccessTools.FieldRef<GroundVehicle, bool> ResetStationary = IL76Reflect.Field<GroundVehicle, bool>("resetStationary");
        static readonly FieldInfo RampStateField = IL76Reflect.FieldInfo(typeof(CargoRamp), "rampState");

        public static bool Ready => OpenTimer != null && OpenAmount != null && RampStateField != null;
        public static int GetState(CargoRamp r) => r == null || RampStateField == null ? -1 : Convert.ToInt32(RampStateField.GetValue(r));
        static void SetState(CargoRamp r, int s) { if (r != null && RampStateField != null) RampStateField.SetValue(r, Enum.ToObject(RampStateField.FieldType, s)); }
        public static bool RampOpenOrOpening(CargoRamp r) => r != null && r.enabled && GetState(r) != StateClosing;
        public static bool RampLatched(CargoRamp r) => r != null && !r.enabled && GetState(r) == StateClosing;
        public static void CloseRamp(CargoRamp r) { if (r != null && r.enabled && GetState(r) != StateClosing) SetState(r, StateClosing); }
        public static void CloseBayDoor(BayDoor d) { if (d != null && OpenTimer != null && OpenTimer(d) > 0f) OpenTimer(d) = 0f; }
    }

    public sealed class IL76DoorController : IL76Feature
    {
        public static ConfigEntry<bool> Switch;
        public static ConfigEntry<KeyboardShortcut> RearKey;
        public static ConfigEntry<bool> AirdropGuard;
        static bool initialized;
        /// <summary>Hold-open duration passed to OpenDoor (s): the doors stay open until the runtime closes them.</summary>
        const float HoldOpenSeconds = 1e6f;

        sealed class Tracked { public Rigidbody Rb; public Unit Unit; public float Radius; public bool KeepingAwake; public string Name; }

        readonly IL76DoorSettings settings = new IL76DoorSettings();
        readonly List<Tracked> tracked = new List<Tracked>();
        internal CargoRamp Ramp;
        BayDoor[] leaves = Array.Empty<BayDoor>();
        Transform rampTf, fusLatch;
        Vector3 hingeLocal, fusLatchPos; Quaternion fusLatchRot;
        bool setupDone, flushReady;
        public IL76DoorInputs LastInputs { get; private set; }
        public string LastRefusal { get; private set; } = "";
        /// <summary>Refused / deferred door-key presses that raised a toast (QA reads it by reflection, run 22 refusal_toast).</summary>
        public int RefusalToasts { get; private set; }
        public bool UnitInside { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = IL76Plugin.BindSwitch("Features", "DoorController", true,
                "Rear cargo doors (ramp + clamshells + centre door): door key, ground / air-drop gates, auto-close, flush latch, ground-unload fix. Off = native.");
            RearKey = IL76Plugin.Instance != null ? IL76Plugin.Instance.Config.Bind("Doors", "RearKey", new KeyboardShortcut(KeyCode.RightBracket),
                "Toggle the rear cargo doors (player's own Il-76; ground <= " + IL76Names.DoorGroundMaxMs + " m/s or inside the air-drop envelope).") : null;
            AirdropGuard = IL76Plugin.BindSwitch("Features", "AirdropGuard", true,
                "Refuse a rear cargo release unless the ramp is open and (on the ground <= " + IL76Names.DoorGroundMaxMs + " m/s, or in flight inside the [Airdrop] envelope).");
        }

        public IL76DoorController(IL76AircraftController owner) : base(owner, "DoorController")
        {
            EnsureInitialized();
            settings.AirdropMinIas = Bind("AirdropMinIas", settings.AirdropMinIas, "Lowest IAS (m/s) for opening the doors / releasing cargo in flight.");
            settings.AirdropMaxIas = Bind("AirdropMaxIas", settings.AirdropMaxIas, "Highest IAS (m/s) (Il-76 drop speeds 260-400 km/h).");
            settings.AirdropMinRadarAlt = Bind("AirdropMinRadarAlt", settings.AirdropMinRadarAlt, "Lowest radar altitude (m) for an air drop.");
            settings.AirdropMaxAoa = Bind("AirdropMaxAoa", settings.AirdropMaxAoa, "Highest |AoA| (deg) for an air drop.");
            settings.AutoCloseIas = Bind("AutoCloseIas", settings.AutoCloseIas, "Open rear doors close by themselves above this IAS (m/s; design runtime.doors.auto_close_ms).");
            // a config that breaks min < max < auto-close falls back to the design gates (D34)
            if (!(settings.AirdropMinIas < settings.AirdropMaxIas && settings.AirdropMaxIas < settings.AutoCloseIas))
            {
                IL76Log.WarnOnce("doors:gates", "[Airdrop] gates out of order; design gates used (" + IL76Names.DoorAirOpenMinMs + " / " + IL76Names.DoorAirOpenMaxMs + " / " + IL76Names.DoorAutoCloseMs + " m/s).");
                settings.AirdropMinIas = IL76Names.DoorAirOpenMinMs; settings.AirdropMaxIas = IL76Names.DoorAirOpenMaxMs; settings.AutoCloseIas = IL76Names.DoorAutoCloseMs;
            }
        }

        static float Bind(string key, float def, string desc)
        {
            var e = IL76Plugin.BindFloat("Airdrop", key, def, desc);
            float v = e != null ? e.Value : def;
            return float.IsNaN(v) || float.IsInfinity(v) ? def : v;
        }

        public override bool Enabled => owner.Mode == IL76SimMode.Local && IL76Plugin.On(Switch) && IL76DoorNative.Ready;
        public IL76DoorSettings Settings => settings;
        public bool RampOpen => Ramp != null && IL76DoorNative.RampOpenOrOpening(Ramp);
        public string StatusText => Ramp == null ? "N/A" : !Ramp.enabled ? "SHUT" : IL76DoorNative.GetState(Ramp) == IL76DoorNative.StateOpen ? "OPEN"
            : IL76DoorNative.GetState(Ramp) == IL76DoorNative.StateOpening ? "OPNG" : "CLSG";

        internal void EnsureSetup() { if (!setupDone && Aircraft != null) Setup(); }

        void Setup()
        {
            setupDone = true;
            var parts = owner.Parts;
            Ramp = parts.FindComponent<CargoRamp>(IL76Keys.CargoRamp);
            var rp = parts.Find(IL76Keys.CargoRamp);
            rampTf = rp != null ? rp.transform : Ramp != null ? Ramp.transform : null;
            if (rampTf != null) hingeLocal = Aircraft.transform.InverseTransformPoint(rampTf.position);
            var list = new List<BayDoor>();
            foreach (var k in IL76Keys.RearLeafKeys)
            {
                var d = parts.FindComponent<BayDoor>(k);
                if (d != null && !(d is CargoRamp)) list.Add(d);
            }
            leaves = list.ToArray();
            EnsureFlushLatch();
            if (Ramp == null || leaves.Length != IL76Keys.RearLeafKeys.Length)
                IL76Log.WarnOnce("doors:missing:" + owner.DisplayName, $"door controller on {owner.DisplayName}: CargoRamp {(Ramp != null)}, leaves " +
                    $"{leaves.Length}/{IL76Keys.RearLeafKeys.Length} (Clamshell_L/R, CentreDoor BayDoors); missing doors stay native.");
        }

        void EnsureFlushLatch()
        {
            if (flushReady || Ramp == null || rampTf == null || IL76DoorNative.RampLatch == null || IL76DoorNative.FuselageLatch == null) return;
            var rl = IL76DoorNative.RampLatch(Ramp); var fl = IL76DoorNative.FuselageLatch(Ramp);
            if (rl == null || fl == null) return;
            float cur = IL76DoorNative.CurrentAngle != null ? IL76DoorNative.CurrentAngle(Ramp) : 0f;
            if (!IL76RampFlushLogic.ComputeFlushLatchPose(rampTf.position, rampTf.right, rl.position, cur, IL76RampFlushLogic.FlushLatchAngleDeg,
                    out Vector3 pos, out Vector3 fwd)) return;
            fusLatch = fl; fusLatchPos = fl.localPosition; fusLatchRot = fl.localRotation;
            Vector3 up = Vector3.Cross(fwd, rampTf.right);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.up;
            fl.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, up.normalized));
            flushReady = true;
        }

        IL76DoorInputs Gather(Aircraft a)
        {
            var rb = a.rb;
            Vector3 v = rb != null ? rb.linearVelocity : Vector3.zero;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 air = v - (level != null ? level.GetWind(a.transform.GlobalPosition()) : Vector3.zero);
            Vector3 lv = a.transform.InverseTransformDirection(air);
            float aoa = lv.z > 1f ? Mathf.Atan2(-lv.y, lv.z) * Mathf.Rad2Deg : 0f;
            var p = owner.Propulsion;
            return new IL76DoorInputs { WeightOnWheels = p != null && p.WeightOnWheels, RadarAlt = a.radarAlt, Speed = a.speed, Ias = air.magnitude,
                AoaDeg = aoa, UnitInside = UnitInside };
        }

        public IL76DoorInputs CurrentInputs() => Aircraft != null ? Gather(Aircraft) : default;

        void Open()
        {
            if (Ramp != null) Ramp.OpenDoor(HoldOpenSeconds);
            for (int i = 0; i < leaves.Length; i++) if (leaves[i] != null) leaves[i].OpenDoor(HoldOpenSeconds);
        }

        void Close()
        {
            IL76DoorNative.CloseRamp(Ramp);
            for (int i = 0; i < leaves.Length; i++) IL76DoorNative.CloseBayDoor(leaves[i]);
        }

        protected override void FixedStep(float dt)
        {
            if (!setupDone) Setup();
            var a = Aircraft;
            if (a == null || Ramp == null) return;
            // HC-77 ground-unload fix: keep tracked ground vehicles awake while they occupy the open / unlatched ramp
            bool rampActive = Ramp.enabled;
            bool any = false;
            for (int k = tracked.Count - 1; k >= 0; k--)
            {
                var u = tracked[k];
                if (u.Rb == null || u.Unit == null || u.Unit.disabled) { tracked.RemoveAt(k); continue; }
                Vector3 p = a.transform.InverseTransformPoint(u.Rb.worldCenterOfMass);
                bool inside = IL76DoorLogic.InsideHold(p.x, p.y, p.z, u.Radius, IL76Config.Hold.HalfWidthM, hingeLocal.y, IL76Config.Hold.HeightM,
                    hingeLocal.z - IL76Config.Hold.RampLengthM, hingeLocal.z + IL76Config.Hold.FloorLengthM, 1f);
                if (inside) any = true;
                else if (!rampActive) { tracked.RemoveAt(k); continue; }
                if (u.Unit is GroundVehicle gv && IL76DoorLogic.ShouldKeepAwake(rampActive, gv.enabled, !gv.disabled, gv.IsServer, inside))
                {
                    if (IL76DoorNative.ResetStationary != null) IL76DoorNative.ResetStationary(gv) = true;
                    if (!u.KeepingAwake) { u.KeepingAwake = true; IL76Log.Info($"{owner.DisplayName}: cargo {u.Name} kept awake on the ramp (ground-unload fix)."); }
                }
                else u.KeepingAwake = false;
            }
            UnitInside = any;
        }

        protected override void FrameStep(float dt)
        {
            if (!setupDone) Setup();
            var a = Aircraft;
            if (a == null || Ramp == null) return;
            var i = Gather(a);
            LastInputs = i;
            bool open = IL76DoorNative.RampOpenOrOpening(Ramp);
            if (owner.IsLocalPlayer && RearKey != null && RearKey.Value.IsDown())
            {
                var act = IL76DoorLogic.Toggle(settings, i, open);
                if (act == IL76DoorAction.Open) { Open(); owner.Toast(IL76DoorLogic.ToastRearOpen); }
                else if (act == IL76DoorAction.Close) { Close(); owner.Toast(IL76DoorLogic.ToastRearClosed); }
                else
                {
                    var gate = IL76DoorLogic.CanOpen(settings, i);
                    LastRefusal = act == IL76DoorAction.Refused ? gate.ToString() : "UnitInside";
                    RefusalToasts++;
                    owner.Toast(act == IL76DoorAction.Refused ? IL76DoorLogic.ToastFor(settings, gate) : IL76DoorLogic.ToastWaiting);
                }
            }
            else if (!AiPilot && IL76DoorLogic.AutoClose(settings, i, open))
            {
                Close();
                owner.Toast(IL76DoorLogic.OnGround(settings, i) ? IL76DoorLogic.ToastAutoCloseGround : IL76DoorLogic.ToastAutoCloseAir);
            }
        }

        /// <summary>Cargo035.Spawned (server): a hold has just spawned a unit. Track it for the keep-awake rule and the close hold.</summary>
        internal void OnCargoSpawned(Unit unit)
        {
            if (Failed || !Enabled || unit == null) return;
            EnsureSetup();
            var rb = unit.rb != null ? unit.rb : unit.GetComponent<Rigidbody>();
            if (Ramp == null || rb == null) return;
            for (int k = 0; k < tracked.Count; k++) if (tracked[k].Rb == rb) return;
            tracked.Add(new Tracked { Rb = rb, Unit = unit, Radius = Mathf.Max(0f, unit.maxRadius), Name = unit.name });
        }

        /// <summary>No player flies it. An AI pilot has no door key and does not know the envelope: it keeps pressing at the drop point. The
        /// native release (0.35: UnitCargo.Fire) opens the doors, drops once they are open and closes them by its timer, so guard and automatic
        /// close stay out of its way. Before this an AI aircraft near the camera never dropped its load (flight r19, 2026-12-22).</summary>
        bool AiPilot => Aircraft != null && Aircraft.Player == null;

        /// <summary>P22: may this rear cargo item fire now (air-drop guard, for players).</summary>
        internal bool ReleaseAllowed()
        {
            if (AiPilot) return true;
            if (Failed || !Enabled || !IL76Plugin.On(AirdropGuard)) return true;
            EnsureSetup();
            if (Ramp == null) return true;
            var i = Gather(Aircraft);
            bool ok = IL76DoorLogic.ReleaseAllowed(settings, i, RampOpenState());
            if (!ok) LastRefusal = "Release:" + IL76DoorLogic.CanOpen(settings, i);
            return ok;
        }

        bool RampOpenState() => Ramp != null && Ramp.enabled && IL76DoorNative.GetState(Ramp) == IL76DoorNative.StateOpen;

        protected internal override void OnModeChanged(IL76SimMode previous, IL76SimMode current)
        {
            if (current != IL76SimMode.Local) RestoreNative();
        }

        protected override void RestoreNative()
        {
            if (flushReady && fusLatch != null) { fusLatch.localPosition = fusLatchPos; fusLatch.localRotation = fusLatchRot; }
            flushReady = false; fusLatch = null;
            tracked.Clear(); UnitInside = false;
        }
    }

    /// <summary>
    /// fix013 leaf-collider gate (door-diag wf_99dc13cf-7ee, builder-colliders fix "Runtime leaf-collider gate" with the verifier's
    /// corrections a-d). The native BayDoor of each rear leaf (Clamshell_L / Clamshell_R / CentreDoor) turns only the visual frame
    /// IL76_Visual_&lt;key&gt; (BayDoor.Update writes its own localEulerAngles, BayDoor.cs:69); the leaf PART keeps its convex hull in the
    /// closed pose across the exit (83 / 83 / 100 % of the hull inside the hold corridor). While a leaf door is open or moving
    /// (IL76LeafGateLogic.DoorOpenOrMoving: openAmount &gt; 0 or openTimer &gt; 0) the leaf part's own non-trigger MeshColliders are disabled;
    /// at fully shut they come back.
    ///   * mass: rb.centerOfMass / inertiaTensor / inertiaTensorRotation are captured just before each disable (hulls on) and re-applied
    ///     after every toggle (Unity recomputes automatic mass properties when the last collider goes; the leaf is a 400-450 kg body).
    ///   * pairs: the leaf hull's IL76Contacts ignore partners are snapshotted before the disable; on re-enable they are ignored again at
    ///     once and tracked (IL76Contacts.ReclaimPairs); Contacts.MarkDirty on every toggle (correction a).
    ///   * hulls are forced back ON in RestoreNative, on leaving Local mode, in Fail, when [Features] LeafColliderGate goes off, and on
    ///     UnitPart.onPartDetached / onParentDetached (a detached leaf always ends with its hull on; its pairs go to the release queue);
    ///     a detached leaf is never toggled again (correction b).
    ///   * fix013 repair (review 2026-12-09): a due re-enable waits while a foreign non-kinematic body overlaps the closed-pose hull box
    ///     (the native door timer shuts the leaves 6 s after the last spring, wherever the cargo is; one 'leaf-collider-deferred' row);
    ///     mass properties are never re-applied onto the merged root body (simple physics after a mode change).
    ///   * the gate runs in both modes (Local and Remote) since 0.3.1: simple physics of a far AI aircraft, and a host that pushes the cargo of a
    ///     client-flown Il-76. The second case is covered by the same line but was never flown in multiplayer.
    ///   * independent of [Features] DoorController (correction c): it reads the native door state, so it covers our door key, the
    ///     air-drop path, AI drops and any native opener; with the DoorController switch off the gate still runs (switch off = native
    ///     doors, hull still follows the door). Own switch [Features] LeafColliderGate (default on; off = 0.1.2 behaviour, the closed
    ///     hulls block the exit).
    ///   * log: one 'leaf-collider' row per toggle (IL76LeafGateLogic.Row) in the BepInEx log; counters for QA reflection.
    /// Native members (game_api.py, BABDD626): BayDoor.openAmount / openTimer (protected float, BayDoor.cs:25-27), BayDoor.OpenDoor
    /// (:37-41 sets openTimer, enables), UnitPart.rb (UnitPart.cs:66), UnitPart.IsDetached (:135-138), UnitPart.onPartDetached /
    /// onParentDetached (event Action&lt;UnitPart&gt;, :125-127). 
    /// </summary>
    public sealed class IL76LeafColliderGate : IL76Feature
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        sealed class Leaf
        {
            public string Key;
            public UnitPart Part;
            public BayDoor Door;
            public MeshCollider[] Hulls = Array.Empty<MeshCollider>();
            public readonly List<MeshCollider> Disabled = new List<MeshCollider>(2);
            public readonly List<Collider> PairSelf = new List<Collider>(16);
            public readonly List<Collider> Partners = new List<Collider>(16);
            public readonly List<UnitPart> PartnerOwners = new List<UnitPart>(16);
            public bool Off, Detached, HaveMass, Deferred;
            public Vector3 Com, Inertia;
            public Quaternion InertiaRot;
        }

        readonly List<Leaf> leaves = new List<Leaf>(3);
        readonly Action<UnitPart> detachHandler;
        readonly List<Collider> scratchPartners = new List<Collider>(16);
        readonly List<UnitPart> scratchOwners = new List<UnitPart>(16);
        readonly Collider[] overlapBuf = new Collider[32];
        bool setupDone, subscribed;

        /// <summary>Hull toggles so far (QA reflection).</summary>
        public int Toggles { get; private set; }
        /// <summary>Leaves whose hulls are disabled now (QA reflection).</summary>
        public int LeavesOff { get; private set; }
        /// <summary>Leaves found with a BayDoor and at least one own non-trigger hull.</summary>
        public int LeafCount => leaves.Count;
        /// <summary>The last 'leaf-collider' row (QA reflection).</summary>
        public string LastRow { get; private set; } = "";
        /// <summary>fix013 repair: re-enables deferred because a foreign body overlapped the closed-pose hull (QA reflection).</summary>
        public int Deferrals { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = IL76Plugin.BindSwitch("Features", "LeafColliderGate", true,
                "Disable the rear leaf doors' own hulls (Clamshell_L/R, CentreDoor) while they are open, so cargo leaves through the opening " +
                "the art shows (fix013). Off = native: the leaf hulls stay in the closed pose across the exit.");
            if (Switch != null)
                Switch.SettingChanged += (s, e) =>
                {
                    var list = IL76AircraftController.All;
                    for (int i = list.Count - 1; i >= 0; i--) list[i]?.LeafGate?.ApplySwitch();
                };
        }

        public IL76LeafColliderGate(IL76AircraftController owner) : base(owner, "LeafColliderGate")
        {
            EnsureInitialized();
            detachHandler = OnLeafDetached;
        }

        // Every mode that has a flying aircraft: an AI aircraft more than 22 km from the camera flies in simple physics (mode Remote) on the
        // peer that also moves its cargo, and there the closed-pose hulls stand across the exit just the same (flight r18, 2026-12-22: the
        // second container hung on the door and braked the aircraft from 153 to 58 m/s).
        public override bool Enabled => (owner.Mode == IL76SimMode.Local || owner.Mode == IL76SimMode.Remote) && IL76Plugin.On(Switch)
            && IL76DoorNative.OpenAmount != null && IL76DoorNative.OpenTimer != null;

        void Setup()
        {
            setupDone = true;
            leaves.Clear();
            var parts = owner.Parts;
            if (parts == null) return;
            foreach (var k in IL76Keys.RearLeafKeys)
            {
                var part = parts.Find(k);
                if (part == null) continue;
                BayDoor door = null;
                foreach (var d in part.GetComponentsInChildren<BayDoor>(true)) if (d != null && !(d is CargoRamp)) { door = d; break; }
                var own = part.GetComponents<MeshCollider>();
                var hulls = new List<MeshCollider>(own.Length);
                for (int i = 0; i < own.Length; i++) if (own[i] != null && !own[i].isTrigger) hulls.Add(own[i]);
                if (door == null || hulls.Count == 0)
                {
                    IL76Log.WarnOnce("leafgate:missing:" + k, $"leaf-collider gate: {k} has {(door != null ? "a" : "no")} BayDoor and {hulls.Count} own hulls; that leaf stays native.");
                    continue;
                }
                leaves.Add(new Leaf { Key = k, Part = part, Door = door, Hulls = hulls.ToArray(), Detached = part.IsDetached() });
            }
            Subscribe();
            IL76Log.Verbose($"leaf-collider gate on {owner.DisplayName}: {leaves.Count}/{IL76Keys.RearLeafKeys.Length} leaves.");
        }

        void Subscribe()
        {
            if (subscribed) return;
            subscribed = true;
            for (int i = 0; i < leaves.Count; i++)
            {
                var p = leaves[i].Part;
                if (p == null) continue;
                p.OnDetach += detachHandler;
            }
        }

        void Unsubscribe()
        {
            if (!subscribed) return;
            subscribed = false;
            for (int i = 0; i < leaves.Count; i++)
            {
                var p = leaves[i].Part;
                if (p == null) continue;
                try { p.OnDetach -= detachHandler; p.OnDetach -= detachHandler; } catch { /* part torn down */ }
            }
        }

        protected override void FixedStep(float dt)
        {
            if (!setupDone) Setup();
            for (int i = 0; i < leaves.Count; i++)
            {
                var l = leaves[i];
                if (l.Detached || l.Part == null || l.Door == null) continue;
                if (l.Part.IsDetached()) { HandleDetach(l, "detached (poll)"); continue; }
                float amount = IL76DoorNative.OpenAmount(l.Door), timer = IL76DoorNative.OpenTimer(l.Door);
                bool want = IL76LeafGateLogic.WantHullsOn(true, true, amount, timer);
                var act = IL76LeafGateLogic.Step(!l.Off, want);
                if (act == IL76LeafGateAction.Enable)
                {
                    // fix013 repair: never switch a hull on inside a foreign body (the native 6 s door timer shuts regardless of cargo)
                    int n = ForeignOverlaps(l, out string other);
                    if (IL76LeafGateLogic.DeferEnable(act, n))
                    {
                        if (!l.Deferred)
                        {
                            l.Deferred = true; Deferrals++;
                            IL76Log.Info(owner.DisplayName + ": " + IL76LeafGateLogic.DeferredRow(l.Key, n, other));
                        }
                        continue;
                    }
                }
                if (act == IL76LeafGateAction.Disable) { l.Deferred = false; Disable(l, amount, timer); }
                else if (act == IL76LeafGateAction.Enable) { Enable(l, true, l.Deferred ? "shut-after-overlap" : "shut"); l.Deferred = false; }
            }
        }

        /// <summary>Foreign, non-kinematic rigidbodies whose colliders overlap the oriented box of the leaf's (disabled) closed-pose hulls
        /// (mesh bounds in the hull's own frame: conservative, may defer a little early). Own parts (the merged root body or a UnitPart of
        /// this aircraft), triggers, terrain / static colliders (no rigidbody) and kinematic bodies are ignored.</summary>
        int ForeignOverlaps(Leaf l, out string first)
        {
            first = null;
            var a = Aircraft;
            int count = 0;
            for (int h = 0; h < l.Disabled.Count; h++)
            {
                var c = l.Disabled[h];
                if (c == null || c.sharedMesh == null) continue;
                var tr = c.transform;
                Bounds b = c.sharedMesh.bounds;
                Vector3 s = tr.lossyScale;
                Vector3 half = new Vector3(Mathf.Abs(b.extents.x * s.x), Mathf.Abs(b.extents.y * s.y), Mathf.Abs(b.extents.z * s.z));
                int n = Physics.OverlapBoxNonAlloc(tr.TransformPoint(b.center), half, overlapBuf, tr.rotation, ~0, QueryTriggerInteraction.Ignore);
                for (int k = 0; k < n && k < overlapBuf.Length; k++)
                {
                    var o = overlapBuf[k];
                    overlapBuf[k] = null;
                    if (o == null || o.isTrigger) continue;
                    var orb = o.attachedRigidbody;
                    if (orb == null || orb.isKinematic) continue;
                    if (a != null && orb == a.rb) continue;
                    var up = orb.GetComponent<UnitPart>();
                    if (up != null && a != null && up.parentUnit == a) continue;
                    count++;
                    if (first == null) first = orb.name;
                }
            }
            return count;
        }

        void CaptureMass(Leaf l)
        {
            var rb = l.Part != null ? l.Part.rb : null;
            // simple physics: the leaf has no body of its own, and the root's values must never reach the leaf later
            if (rb == null || Aircraft == null || Aircraft.simplePhysics || rb == Aircraft.rb) { l.HaveMass = false; return; }
            l.Com = rb.centerOfMass; l.Inertia = rb.inertiaTensor; l.InertiaRot = rb.inertiaTensorRotation;
            l.HaveMass = IL76LeafGateLogic.InertiaUsable(l.Inertia.x, l.Inertia.y, l.Inertia.z);
        }

        void ApplyMass(Leaf l)
        {
            if (!l.HaveMass || l.Part == null) return;
            var rb = l.Part.rb;
            if (rb == null) return;
            // fix013 repair: after SetSimplePhysics the part's rb IS the merged root body (AeroPart.MergeWithParent); the leaf's captured
            // 400-450 kg mass properties must never be written there (same rule as IL76MassCenters). Hulls still come back on.
            var a = Aircraft;
            if (a != null && (rb == a.rb || a.simplePhysics)) return;
            rb.centerOfMass = l.Com;
            rb.inertiaTensorRotation = l.InertiaRot;
            rb.inertiaTensor = l.Inertia;
        }

        void Disable(Leaf l, float amount, float timer)
        {
            CaptureMass(l);
            l.PairSelf.Clear(); l.Partners.Clear(); l.PartnerOwners.Clear(); l.Disabled.Clear();
            var contacts = owner.Contacts;
            for (int h = 0; h < l.Hulls.Length; h++)
            {
                var c = l.Hulls[h];
                if (c == null || !c.enabled) continue;   // someone else's disabled hull: never ours to re-enable
                if (contacts != null)
                {
                    scratchPartners.Clear(); scratchOwners.Clear();
                    int n = contacts.CollectPartners(c, scratchPartners, scratchOwners);
                    for (int k = 0; k < n; k++) { l.PairSelf.Add(c); l.Partners.Add(scratchPartners[k]); l.PartnerOwners.Add(scratchOwners[k]); }
                }
                c.enabled = false;
                l.Disabled.Add(c);
            }
            ApplyMass(l);
            l.Off = true;
            Toggles++; LeavesOff++;
            contacts?.MarkDirty("leaf collider off");
            Log(l, false, amount, timer, l.Disabled.Count, l.Partners.Count, "open");
        }

        /// <summary>Hulls back on (only the ones this gate disabled), mass re-applied, the cached ignore pairs re-claimed.
        /// attached = false: the leaf just detached (pairs released once clear, never toggled again).</summary>
        void Enable(Leaf l, bool attached, string reason)
        {
            if (!l.Off) return;
            for (int h = 0; h < l.Disabled.Count; h++) { var c = l.Disabled[h]; if (c != null) c.enabled = true; }
            ApplyMass(l);
            int pairs = 0;
            var contacts = owner.Contacts;
            if (contacts != null && l.Partners.Count > 0)
            {
                // per own hull: the partners snapshotted for it
                for (int h = 0; h < l.Disabled.Count; h++)
                {
                    var c = l.Disabled[h];
                    if (c == null) continue;
                    scratchPartners.Clear(); scratchOwners.Clear();
                    for (int k = 0; k < l.Partners.Count; k++)
                        if (l.PairSelf[k] == c) { scratchPartners.Add(l.Partners[k]); scratchOwners.Add(l.PartnerOwners[k]); }
                    pairs += contacts.ReclaimPairs(c, l.Part, scratchPartners, scratchOwners, attached);
                }
            }
            int hulls = l.Disabled.Count;
            l.Disabled.Clear();
            l.Off = false;
            Toggles++; if (LeavesOff > 0) LeavesOff--;
            contacts?.MarkDirty("leaf collider on");
            float amount = l.Door != null ? IL76DoorNative.OpenAmount(l.Door) : float.NaN;
            float timer = l.Door != null ? IL76DoorNative.OpenTimer(l.Door) : float.NaN;
            Log(l, true, amount, timer, hulls, pairs, reason);
        }

        void HandleDetach(Leaf l, string reason)
        {
            if (l.Detached) return;
            l.Detached = true;   // never toggled again; hull ends ON
            l.Deferred = false;
            if (l.Off) Enable(l, false, reason);
        }

        void OnLeafDetached(UnitPart part)
        {
            try
            {
                for (int i = 0; i < leaves.Count; i++)
                    if (leaves[i].Part == part) { HandleDetach(leaves[i], "detached"); return; }
            }
            catch (Exception e) { IL76Log.WarnOnce("leafgate:detach", "leaf-collider gate detach restore failed: " + e.Message); }
        }

        void Log(Leaf l, bool enabled, float amount, float timer, int hulls, int pairs, string reason)
        {
            LastRow = IL76LeafGateLogic.Row(l.Key, enabled, amount, timer, hulls, pairs, reason);
            IL76Log.Info(owner.DisplayName + ": " + LastRow);
        }

        /// <summary>Every gated hull back on (restore / mode change / Fail / switch off).</summary>
        void RestoreAll(string reason)
        {
            for (int i = 0; i < leaves.Count; i++)
            {
                var l = leaves[i];
                l.Deferred = false;
                try { if (l.Off) Enable(l, !l.Detached && l.Part != null && !l.Part.IsDetached(), reason); }
                catch (Exception e) { IL76Log.WarnOnce("leafgate:restore:" + l.Key, "leaf-collider gate restore of " + l.Key + " failed: " + e.Message); }
            }
            LeavesOff = 0;
        }

        /// <summary>[Features] LeafColliderGate toggled at runtime: off = every hull back on now; on = the next FixedStep gates again.</summary>
        internal void ApplySwitch()
        {
            if (Failed) return;
            try { if (!IL76Plugin.On(Switch)) RestoreAll("switch off"); }
            catch (Exception e) { Fail(e); }
        }

        protected internal override void OnModeChanged(IL76SimMode previous, IL76SimMode current)
        {
            RestoreNative();   // hulls on and a fresh set-up in the new mode; the next FixedStep gates again
        }

        protected override void RestoreNative()
        {
            RestoreAll("restore");
            Unsubscribe();
            setupDone = false;
        }

        protected override void ReleaseOnTeardown() => Unsubscribe();
    }


    /// <summary>P22 air-drop guard: UnitCargo.Fire prefix (IL76 rear cargo only). Returns false (skip native) only for an owned
    /// Il-76 outside the release envelope; Finalizer swallows any own exception so the native path is never broken (L30).</summary>
    [HarmonyPatch(typeof(UnitCargo), nameof(UnitCargo.Fire))]
    static class IL76Patch_P22_CargoFireGuard
    {
        [HarmonyPriority(Priority.First)]
        static bool Prefix(Unit owner)
        {
            try
            {
                var a = owner as Aircraft;
                if (a == null || !IL76Plugin.IsOwned(a)) return true;
                var d = IL76AircraftController.Get(a)?.Doors;
                if (d == null || d.ReleaseAllowed()) return true;
                IL76Log.InfoOnce("p22:refused:" + a.GetInstanceID(), "air-drop guard refused a cargo release on " + a.name + " (" + d.LastRefusal + "); further refusals are silent.");
                return false;
            }
            catch (Exception e) { IL76Log.WarnOnce("p22", "air-drop guard failed; native release: " + e.Message); return true; }
        }

        /// <summary>L30: pass-through (native exceptions are never swallowed; the prefix catches its own).</summary>
        static Exception Finalizer(Exception __exception) => __exception;
    }
}
