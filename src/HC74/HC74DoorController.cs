// HC74DoorController (lane runtime-A1, R3): door keybinds ([ front / ] rear), open gates, keep-open tokens, auto-close, the
// S2-33 rear landing close, the front sequencer (visor -> section 1 -> leaves; reverse on close), toasts and the HUD door status.
// Decisions live in Logic/HC74DoorLogic.cs (tested offline); this file gathers inputs and applies outputs on the native doors.
//
// Native facts [V GA = work/game-api/full-BABDD626]:
//   * CargoRamp.OpenDoor(float) CargoRamp.cs:174-180: DisableLatch, enabled, openTimer = duration, rampState = opening.
//   * CargoRamp.Update() CargoRamp.cs:261-280 (once per rendered frame): Opening :182-202 (to hingeAngle, then rampState = open),
//     Open :204-211 (openTimer -= fixedDeltaTime, then closing), Closing :238-259 (to +2 deg, latch, enabled = false).
//   * CargoRamp.IsOpen() CargoRamp.cs:133-136 (MountedCargo waits on it, MountedCargo.cs:315).
//   * BayDoor.OpenDoor(float) BayDoor.cs:37-41 (openTimer = duration, enabled); BayDoor.Update() BayDoor.cs:43-76 (real time; opens
//     while openTimer > 0, closes otherwise, disables itself at openAmount 0). CargoRamp overrides Update without base -> the
//     BayDoor.Update prefix reaches only plain BayDoors (upper hatch, nose visor).
//   * No native close call: close = CargoRamp rampState = closing (private enum, reflection) / BayDoor openTimer = 0
//     (functional.doors.native_model.no_close_call).
// Patches (functional.runtime.harmony_patches[2..6]): P02 CargoRamp.OpenDoor prefix, P03 BayDoor.OpenDoor postfix, P04
// CargoRamp.IsOpen postfix, P05 CargoRamp.Update prefix, P06 BayDoor.Update prefix.
// R7 (2026-11-29, extends S2-83): no timer or auto-close starts or continues a rear close while a released unit is inside the hold / ramp
// volume (HC74RampFrame, aircraft frame, live ramp pose); the S2-33 landing latch, a second close press and, on the ground, the > 20 m/s
// auto-close win. The same P21 hook keeps a ground vehicle asleep in flight until it is clear of the ramp (HC74CargoPush).
// SP: local apply on the simulating peer (functional.runtime.multiplayer_plan: MP later through a door message).
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    /// <summary>Guarded access to the private / protected door members (one place, HC74Reflect).</summary>
    internal static class HC74DoorNative
    {
        public const int StateOpening = 0, StateOpen = 1, StateClosing = 2;   // CargoRamp.RampState (CargoRamp.cs:7-12)

        public static readonly AccessTools.FieldRef<BayDoor, float> OpenTimer = HC74Reflect.Field<BayDoor, float>("openTimer");     // BayDoor.cs:25
        public static readonly AccessTools.FieldRef<BayDoor, float> OpenAmount = HC74Reflect.Field<BayDoor, float>("openAmount");   // BayDoor.cs:27
        public static readonly AccessTools.FieldRef<BayDoor, float> HingeAngle = HC74Reflect.Field<BayDoor, float>("hingeAngle");   // BayDoor.cs:6
        public static readonly AccessTools.FieldRef<BayDoor, float> CloseSpeed = HC74Reflect.Field<BayDoor, float>("closeSpeed");   // BayDoor.cs:12
        public static readonly AccessTools.FieldRef<CargoRamp, float> CurrentAngle = HC74Reflect.Field<CargoRamp, float>("currentAngle"); // CargoRamp.cs:91
        public static readonly AccessTools.FieldRef<CargoRamp, Joint> LatchJoint = HC74Reflect.Field<CargoRamp, Joint>("latchJoint");     // CargoRamp.cs:87
        public static readonly AccessTools.FieldRef<CargoRamp, Transform> RampLatch = HC74Reflect.Field<CargoRamp, Transform>("rampLatch");         // CargoRamp.cs:73
        public static readonly AccessTools.FieldRef<CargoRamp, Transform> FuselageLatch = HC74Reflect.Field<CargoRamp, Transform>("fuselageLatch"); // CargoRamp.cs:76
        static readonly FieldInfo RampStateField = HC74Reflect.FieldInfo(typeof(CargoRamp), "rampState");                             // CargoRamp.cs:43

        public static bool Ready => OpenTimer != null && OpenAmount != null && HingeAngle != null && CurrentAngle != null && RampStateField != null;

        public static int GetState(CargoRamp r) => r == null || RampStateField == null ? -1 : Convert.ToInt32(RampStateField.GetValue(r));
        public static void SetState(CargoRamp r, int state)
        {
            if (r != null && RampStateField != null) RampStateField.SetValue(r, Enum.ToObject(RampStateField.FieldType, state));
        }

        public static float Get(AccessTools.FieldRef<BayDoor, float> f, BayDoor d) => f != null && d != null ? f(d) : 0f;
        public static void Set(AccessTools.FieldRef<BayDoor, float> f, BayDoor d, float v) { if (f != null && d != null) f(d) = v; }

        /// <summary>Ramp moving or open (not closing / latched).</summary>
        public static bool RampOpenOrOpening(CargoRamp r) => r != null && r.enabled && GetState(r) != StateClosing;
        /// <summary>Ramp swinging shut (Closing and not latched yet).</summary>
        public static bool RampClosing(CargoRamp r) => r != null && r.enabled && GetState(r) == StateClosing;
        /// <summary>Ramp latched closed: Closing reached the latch and disabled the component (CargoRamp.cs:250-251).</summary>
        public static bool RampLatched(CargoRamp r) => r != null && !r.enabled && GetState(r) == StateClosing;

        /// <summary>Runtime close of a CargoRamp (no native close call).</summary>
        public static void CloseRamp(CargoRamp r)
        {
            if (r == null || !r.enabled) return;
            if (GetState(r) != StateClosing) SetState(r, StateClosing);
        }

        public static void CloseBayDoor(BayDoor d)
        {
            if (d == null) return;
            if (Get(OpenTimer, d) > 0f) Set(OpenTimer, d, 0f);
        }
    }

    public sealed class HC74DoorController : HC74Feature
    {
        // ---- static lookup from a native door to its controller (patch bodies) -----------------------------------------
        static readonly Dictionary<BayDoor, HC74DoorController> byDoor = new Dictionary<BayDoor, HC74DoorController>();

        internal static HC74DoorController ForDoor(BayDoor d) =>
            d != null && byDoor.TryGetValue(d, out var c) && c != null && c.Enabled ? c : null;

        /// <summary>Frozen API: the door controller of an owned HC-74 (null for any other aircraft).</summary>
        public static HC74DoorController For(Aircraft aircraft) => HC74AircraftController.Get(aircraft)?.Doors;

        readonly HC74DoorSettings settings;
        readonly HC74KeepOpenSet keep = new HC74KeepOpenSet();
        readonly HC74AfterReleaseTimer afterRelease = new HC74AfterReleaseTimer();
        readonly HC74FrontSequencer front = new HC74FrontSequencer();
        /// <summary>S2-83 (R7): CargoRail / OwnUnitOnRamp tokens of native rear cargo releases (player and AI).</summary>
        readonly HC74CargoKeepOpen cargoKeep = new HC74CargoKeepOpen();
        /// <summary>R7-19 / R7-27: the pilot's second close press.</summary>
        readonly HC74RearOverride rearOverride = new HC74RearOverride();
        /// <summary>Spawned rear cargo units until they are clear (Cargo035.Spawned). Item = CarriedUnit instance id;
        /// Detached = the item was rearmed / removed / fired again and the unit is followed under its own Key.</summary>
        readonly List<PushedUnit> pushed = new List<PushedUnit>();
        sealed class PushedUnit { public int Item, Key; public bool Detached; public Rigidbody Rb; public Unit Unit; public float Radius; public string Name; }
        /// <summary>R7-3: the live ramp in the aircraft frame, sampled once per frame while a unit is followed.</summary>
        readonly float toeY, toeZ;
        Transform rampTf;
        HC74RampFrame rampFrame;
        int rampFrameAt = -1, lastStep = -1;

        internal CargoRamp RearRamp, FrontRamp;
        internal BayDoor Hatch, Visor;
        Transform[] leaves = Array.Empty<Transform>();
        Quaternion[] leafBase = Array.Empty<Quaternion>();
        bool setupDone, selfCall, landingLatched;
        HC74DoorInputs lastInputs;
        // 0.5.11 flush rear-ramp closure: moves fuselageLatch from +1.8 deg to -0.08 deg and clamps Closing() to 0.00 deg
        Transform rearFuselageLatch;
        Vector3 origFusLatchLocalPos;
        Quaternion origFusLatchLocalRot;
        bool rearFlushLatchReady;
        float rearCloseDwell;

        /// <summary>Leaf unfold rotation about the leaf's local X from the built (stowed, Z-fold) pose, leaf 2 / leaf 3 (deg) [I:
        /// Z-fold of 3.75 m leaves = 180 deg each, opposite senses; R3-art interfaces: lateral axis, built folded].</summary>
        public static readonly float[] LeafUnfoldDeg = { 180f, -180f };

        public HC74DoorController(HC74AircraftController owner) : base(owner, "DoorController")
        {
            settings = HC74DoorSettings.From(owner.Config);
            HC74RampLine.ToeLocal(HC74RampPoseSettings.From(owner.Config), out toeY, out toeZ);
            foreach (var m in settings.Missing)
                HC74Log.WarnOnce("doors:missing:" + m, $"HC-74 doors: config key '{m}' absent; built-in value used (dc-1.11 key, S2-83).");
        }

        public override bool Enabled => owner.Mode == HC74SimMode.Local && HC74Plugin.On(HC74A1Switches.DoorController) && HC74DoorNative.Ready;

        internal Aircraft OwnerAircraft => Aircraft;
        public HC74DoorSettings Settings => settings;
        public HC74FrontSequencer Front => front;
        public bool LandingLatched => landingLatched;
        public HC74KeepOpenSet KeepOpen => keep;
        public HC74RearOverride RearOverride => rearOverride;
        /// <summary>R7-4: a live released unit is inside the hold / ramp volume (read-only telemetry).</summary>
        public bool RearUnitInside => cargoKeep.AnyInside;

        // ---- frozen API ------------------------------------------------------------------------------------------------

        /// <summary>Hold the door's pair open until the token is released. A token holds, it does not open: native releases open the
        /// pair (Hardpoint.SpringOpenBayDoors, Hardpoint.cs:128-138; the front through the sequencer, P02 / P03).</summary>
        public object AcquireKeepOpen(HC74Door door, HC74KeepOpenReason reason)
        {
            var pair = HC74KeepOpenSet.PairOf(door);
            var t = keep.Acquire(pair, reason);
            afterRelease.Cancel(pair);
            if (pair == HC74DoorPair.Rear && reason != HC74KeepOpenReason.Player)
            {
                // R7-4: a new release (Rapid Dragon module) ends the pilot's close override; its one native spring was refused (P02)
                bool refused = rearOverride.Active;
                rearOverride.Cancel();
                if (refused && !landingLatched) OpenRear();
            }
            return t;
        }

        public void ReleaseKeepOpen(object token) => keep.Release(token);

        /// <summary>Rear: ramp open (CargoRamp.IsOpen) and not landing-latched; front: sequencer complete (leaves down).</summary>
        public bool IsOpenForRelease(HC74Door door)
        {
            if (HC74KeepOpenSet.PairOf(door) == HC74DoorPair.Front) return front.IsOpen;
            return !landingLatched && RearRamp != null && RearRamp.IsOpen();
        }

        /// <summary>HUD door status line ("DOORS R OPEN [CargoRail] | F CLOSED").</summary>
        public string StatusLine => HC74DoorStatus.Line(RearText(), landingLatched, keep.Describe(HC74DoorPair.Rear), front.State, keep.Describe(HC74DoorPair.Front));

        string RearText()
        {
            if (RearRamp == null) return "N/A";
            int st = HC74DoorNative.GetState(RearRamp);
            if (!RearRamp.enabled) return "CLOSED";
            return st == HC74DoorNative.StateOpen ? "OPEN" : st == HC74DoorNative.StateOpening ? "OPENING" : "CLOSING";
        }

        // ---- setup -----------------------------------------------------------------------------------------------------

        /// <summary>Resolve the native doors once (also used by RampPose / RampSeat when the DoorController switch is off; the
        /// patches still act only while this feature is enabled, ForDoor).</summary>
        internal void EnsureSetup() { if (!setupDone && Aircraft != null) Setup(); }

        void Setup()
        {
            setupDone = true;
            var names = owner.Config?.Names;
            var parts = owner.Parts;
            RearRamp = parts.FindComponent<CargoRamp>(names?.RearRamp ?? HC74Names.Ramp);
            FrontRamp = parts.FindComponent<CargoRamp>(names?.FrontRamp ?? HC74Names.FrontRamp);
            var rearPart = parts.Find(names?.RearRamp ?? HC74Names.Ramp);
            rampTf = rearPart != null ? rearPart.transform : RearRamp != null ? RearRamp.transform : null;   // pivot on the hinge axis
            Hatch = FindBayDoor(names?.UpperHatch ?? HC74Names.UpperHatch);
            Visor = FindBayDoor(names?.NoseVisor ?? HC74Names.NoseVisor);
            var leafNames = names?.FrontLeaves ?? HC74Names.FrontLeaves;
            var fr = parts.Find(names?.FrontRamp ?? HC74Names.FrontRamp);
            var list = new List<Transform>();
            if (fr != null) foreach (var n in leafNames) { var t = FindDeep(fr.transform, n); if (t != null) list.Add(t); }
            leaves = list.ToArray();
            leafBase = new Quaternion[leaves.Length];
            for (int k = 0; k < leaves.Length; k++) leafBase[k] = leaves[k].localRotation;
            foreach (var d in new BayDoor[] { RearRamp, FrontRamp, Hatch, Visor }) if (d != null) byDoor[d] = this;
            EnsureRearFlushLatch();
            if (RearRamp == null || FrontRamp == null || Hatch == null || Visor == null || leaves.Length != leafNames.Length)
                HC74Log.WarnOnce("doors:missing:" + owner.DisplayName,
                    $"door controller on {owner.DisplayName}: rear ramp {(RearRamp != null)}, front ramp {(FrontRamp != null)}, hatch {(Hatch != null)}, " +
                    $"visor {(Visor != null)}, leaves {leaves.Length}/{leafNames.Length}; missing doors stay native.");
        }

        /// <summary>0.5.11: align the rear ramp's fuselageLatch to -0.08 deg along the closing arc so Closing() latches dead-flush at 0.00 deg
        /// instead of cranking the already-closed ramp +1.93 deg (+39 cm) upward into the tailcone. Idempotent; restored on RestoreNative().</summary>
        internal void EnsureRearFlushLatch()
        {
            if (rearFlushLatchReady || RearRamp == null || rampTf == null) return;
            if (HC74DoorNative.RampLatch == null || HC74DoorNative.FuselageLatch == null) return;
            var rl = HC74DoorNative.RampLatch(RearRamp);
            var fl = HC74DoorNative.FuselageLatch(RearRamp);
            if (rl == null || fl == null) return;
            float cur = HC74DoorNative.CurrentAngle != null ? HC74DoorNative.CurrentAngle(RearRamp) : 0f;
            if (!HC74RampFlushLogic.ComputeFlushLatchPose(rampTf.position, rampTf.right, rl.position, cur,
                    HC74RampFlushLogic.FlushLatchAngleDeg, out Vector3 pos, out Vector3 fwd))
                return;
            rearFuselageLatch = fl;
            origFusLatchLocalPos = fl.localPosition;
            origFusLatchLocalRot = fl.localRotation;
            Vector3 up = Vector3.Cross(fwd, rampTf.right);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.up;
            fl.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, up.normalized));
            rearFlushLatchReady = true;
            rearCloseDwell = 0f;
            HC74Log.Verbose($"{owner.DisplayName}: rear ramp fuselageLatch aligned for 0.0 deg flush closure (latch at {HC74RampFlushLogic.FlushLatchAngleDeg:F2} deg).");
        }

        void RestoreRearFlushLatch()
        {
            if (!rearFlushLatchReady) return;
            if (rearFuselageLatch != null)
            {
                rearFuselageLatch.localPosition = origFusLatchLocalPos;
                rearFuselageLatch.localRotation = origFusLatchLocalRot;
            }
            rearFuselageLatch = null;
            rearFlushLatchReady = false;
            rearCloseDwell = 0f;
        }

        BayDoor FindBayDoor(string goName)
        {
            foreach (var p in Aircraft.partLookup)
            {
                if (p == null) continue;
                foreach (var d in p.GetComponentsInChildren<BayDoor>(true))
                    if (!(d is CargoRamp) && d.gameObject.name == goName) return d;
            }
            return null;
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++) { var r = FindDeep(root.GetChild(i), name); if (r != null) return r; }
            return null;
        }

        // ---- per frame (real time: keys, gates, sequencer, leaves) -------------------------------------------------------

        protected override void FrameStep(float dt)
        {
            if (!setupDone) Setup();
            var inputs = owner.SampleDoorInputs(HC74Plugin.On(HC74A1Switches.FrontInFlight));
            lastInputs = inputs;
            double now = Time.unscaledTimeAsDouble;        // 5 s after-release close (real time, door_keybind.semantics.after_release)
            double gameNow = Time.timeAsDouble;            // R7-11: cargo token deadlines in scaled time (pause, slow motion, time acceleration)
            bool dead = Aircraft.disabled;
            if (Time.frameCount != lastStep + 1) rearOverride.Reset();   // first frame, or the switch was off in between: no stale press
            lastStep = Time.frameCount;

            // S2-33 landing latch (rear pair): overrides every token and the native holds, re-asserted every frame
            bool wasLatched = landingLatched;
            landingLatched = HC74DoorGates.UpdateLandingLatch(settings, inputs, landingLatched);
            if (landingLatched)
            {
                keep.ReleasePlayer(HC74DoorPair.Rear);
                if (!wasLatched && (HC74DoorNative.RampOpenOrOpening(RearRamp) || HC74DoorNative.Get(HC74DoorNative.OpenAmount, Hatch) > 0f))
                    owner.Toast(HC74DoorGates.ToastLanding);
                CloseRear();
            }

            if (owner.IsLocalPlayer)
            {
                if (HC74A1Switches.RearToggle != null && HC74A1Switches.RearToggle.Value.IsDown()) ToggleRear(inputs);
                if (HC74A1Switches.FrontToggle != null && HC74A1Switches.FrontToggle.Value.IsDown()) ToggleFront(inputs);
            }

            // S2-83 / R7-4: native rear cargo releases hold CargoRail / OwnUnitOnRamp tokens until the unit is clear of the ramp
            try { StepCargoKeepOpen(gameNow); }
            catch (Exception e) { CargoKeepFault(e, gameNow); }
            rearOverride.Step(keep.HeldByNonPlayer(HC74DoorPair.Rear), landingLatched, rearOverride.Active && HC74DoorNative.RampLatched(RearRamp), cargoKeep.AnyOnRail, now);
            if (cargoKeep.AnyInside) ReopenIfClosing();

            // rear: auto-close (player token only; rail / unit tokens defer the close), then the 5 s close after the last rail token;
            // never from a dead aircraft (its holds have ended, a unit may still be inside)
            if (!dead) switch (HC74RearCloser.Step(settings, keep, afterRelease, inputs, HC74DoorNative.RampOpenOrOpening(RearRamp), landingLatched, now))
            {
                case HC74RearClose.AutoClose:
                    if (keep.IsHeld(HC74DoorPair.Rear)) rearOverride.GroundClose();      // R7-18: a unit on the ramp, ground speed
                    CloseRear();
                    owner.Toast(inputs.OnGround(settings) ? "Rear doors: closing (ground speed)" : "Rear doors: too fast (closing)");
                    break;
                case HC74RearClose.AfterRelease:
                    CloseRear();
                    break;
            }
            if (!front.IsClosed && !front.Closing && HC74DoorGates.FrontAutoClose(settings, inputs))
            {
                keep.ReleasePlayer(HC74DoorPair.Front);
                if (!keep.IsHeld(HC74DoorPair.Front)) { Apply(front.RequestClose()); owner.Toast(HC74DoorGates.FrontRule(settings, inputs.FrontInFlight)); }
            }

            // 5 s close after the last rail token (front; the rear runs in HC74RearCloser above)
            if (afterRelease.Step(settings, keep, HC74DoorPair.Front, now) && !keep.IsHeld(HC74DoorPair.Front)) Apply(front.RequestClose());

            // front sequencer
            if (FrontRamp != null && Visor != null)
            {
                float visor = HC74DoorNative.Get(HC74DoorNative.OpenAmount, Visor);
                int st = HC74DoorNative.GetState(FrontRamp);
                bool s1Open = FrontRamp.enabled && st == HC74DoorNative.StateOpen;
                try { owner.FrontRampSurface?.Sync(); } catch (Exception e) { owner.FrontRampSurface?.Fail(e); }
                Apply(front.Step(settings, dt, visor, s1Open, HC74DoorNative.RampLatched(FrontRamp), keep.IsHeld(HC74DoorPair.Front)));
                PoseLeaves();
            }
        }

        /// <summary>S2-83: step the leaving unit of every hold whose door is the rear ramp (active = sliding out of the hold; inactive =
        /// spawned, the unit tracked from Cargo035.Spawned) through the pure token logic, then the units whose item is gone.</summary>
        void StepCargoKeepOpen(double now)
        {
            var a = Aircraft;
            if (RearRamp == null || a == null || a.disabled) { cargoKeep.ReleaseAll(keep); pushed.Clear(); return; }   // no ramp left / aircraft dead: every hold ends
            var st = owner.Stations;
            var stations = a.weaponStations;
            bool faulted = false;
            if (st != null && stations != null)
                for (int k = 0; k < stations.Count; k++)
                {
                    var ws = stations[k];
                    if (ws == null || !ws.Cargo || ws.Weapons == null) continue;
                    for (int w = 0; w < ws.Weapons.Count; w++)
                        try { if (ws.Weapons[w] is UnitCargo hold && hold != null && Cargo035.Leaving(hold) is CarriedUnit cu && st.CargoDoorOf(hold) == RearRamp) StepCargoItem(a, st, cu, now); }
                        catch (Exception e) { faulted = true; KeepOpenWarn(e); }                // one item's fault never drops another unit's hold
                }
            for (int k = pushed.Count - 1; k >= 0; k--) StepDetachedUnit(a, k, now);
            if (faulted) cargoKeep.Fault(keep, now);
            else cargoKeep.EndFrame(keep);
        }

        void StepCargoItem(Aircraft a, HC74Stations st, CarriedUnit cu, double now)
        {
            int id = cu.GetInstanceID();
            var i = new HC74CargoExitInputs { Fired = true, Active = cu.gameObject.activeSelf, LatencyEstimateS = float.NaN };
            var before = cargoKeep.PhaseOf(id);
            if (i.Fired && i.Active && before == HC74CargoExitPhase.None) i.LatencyEstimateS = st.EstimateReleaseLatency(cu);
            var u = PushedOf(id);
            if (u != null) Observe(a, u, ref i);
            var ph = cargoKeep.Step(settings, keep, id, i, now, out string evt);
            if (u != null && (ph == HC74CargoExitPhase.None || ph == HC74CargoExitPhase.Done)) pushed.Remove(u);   // also when a fault ended the entry without an event
            if (evt == null) return;
            if (evt == "rail") rearOverride.Cancel();                                           // a new release: the pilot wants the pair open
            if (evt == "on ramp") ReopenIfClosing();                                            // R7-21: spawned after its rail timeout
            LogKeepOpen(cu.Label(), evt, ph, i);
        }

        /// <summary>R7-4: a unit whose item is no longer stepped (rearmed, removed with a loadout change, fired again, faulted) keeps its
        /// hold under its own id.</summary>
        void StepDetachedUnit(Aircraft a, int index, double now)
        {
            var u = pushed[index];
            if (!u.Detached)
            {
                if (cargoKeep.SeenThisFrame(u.Item)) return;
                DetachUnit(u);
            }
            var i = new HC74CargoExitInputs { Fired = true, Active = false, LatencyEstimateS = float.NaN };
            Observe(a, u, ref i);
            var ph = cargoKeep.Step(settings, keep, u.Key, i, now, out string evt);
            if (ph == HC74CargoExitPhase.None || ph == HC74CargoExitPhase.Done) pushed.RemoveAt(index);
            if (evt != null) LogKeepOpen(u.Name, evt, ph, i);
        }

        /// <summary>No entry to move (the item never reached OnRamp): the next step under the unit's key acquires a fresh token.</summary>
        void DetachUnit(PushedUnit u)
        {
            cargoKeep.Detach(u.Item, u.Key);
            u.Detached = true;
        }

        void Observe(Aircraft a, PushedUnit u, ref HC74CargoExitInputs i)
        {
            bool gone = u.Rb == null || (u.Unit != null && u.Unit.disabled);
            i.UnitGone = gone;
            i.UnitTracked = !gone;
            if (gone) return;
            var f = RampFrame(a);
            Vector3 p = InAircraft(a, u.Rb);
            i.UnitFrontAftOfLipM = f.FrontAftOfLip(p.z, u.Radius);
            i.UnitTopBelowRampM = f.TopBelowLine(p.y, p.z, u.Radius);
            i.UnitClearBelow = f.ClearBelow(p.y, p.z, u.Radius);
            i.UnitInside = f.Inside(p.x, p.y, p.z, u.Radius);
        }

        /// <summary>A body in the aircraft frame, physics poses on both sides: the aircraft's transform is interpolated (Aircraft.cs:1311), so
        /// Rigidbody.position against it was up to one physics step (about 2 m at 110 m/s) off.</summary>
        static Vector3 InAircraft(Aircraft a, Rigidbody body)
        {
            var rb = a.rb;
            if (rb == null || rb.transform != a.transform) return a.transform.InverseTransformPoint(body.position);
            var q = rb.rotation;                                                                 // unit quaternion: the conjugate is its inverse (no engine call, so T1 runs it)
            return new Quaternion(-q.x, -q.y, -q.z, q.w) * (body.position - rb.position);
        }

        /// <summary>R7-3: the ramp line from the live ramp part (any pose: ground toe poses, native, air extraction, moving).</summary>
        HC74RampFrame RampFrame(Aircraft a)
        {
            if (rampFrameAt == Time.frameCount) return rampFrame;
            rampFrameAt = Time.frameCount;
            var root = a.transform;
            var ramp = rampTf != null ? rampTf : RearRamp.transform;
            Vector3 h = root.InverseTransformPoint(ramp.position), toe = root.InverseTransformPoint(ramp.TransformPoint(new Vector3(0f, toeY, toeZ)));
            rampFrame = new HC74RampFrame
            {
                Line = new HC74RampLine { HingeY = h.y, HingeZ = h.z, ToeY = toe.y, ToeZ = toe.z },
                LipZ = settings.LipZ,
                FrontZ = FrontRamp != null ? root.InverseTransformPoint(FrontRamp.transform.position).z : float.PositiveInfinity,
            };
            return rampFrame;
        }

        void LogKeepOpen(string unit, string evt, HC74CargoExitPhase ph, in HC74CargoExitInputs i)
        {
            if (evt == "held") owner.Toast(HC74DoorGates.ToastWaiting);                          // R7-4: the vehicle on the ramp holds the doors
            HC74Log.Info($"{owner.DisplayName}: rear cargo {unit}: keep-open {evt} (phase {ph}, IAS {lastInputs.Ias:F1} m/s" +
                (i.UnitTracked ? $", unit front {i.UnitFrontAftOfLipM:F1} m aft of the lip, top {i.UnitTopBelowRampM:F1} m below the ramp" : "") +
                $", rear tokens {keep.Describe(HC74DoorPair.Rear)})");
        }

        void CargoKeepFault(Exception e, double now)
        {
            cargoKeep.Fault(keep, now);
            KeepOpenWarn(e);
        }

        static void KeepOpenWarn(Exception e) => HC74Log.WarnOnce("doors:cargo-keep-open", "rear cargo keep-open step failed; tokens kept to their deadline, a unit inside stays held: " + Describe(e));

        PushedUnit PushedOf(int item)
        {
            for (int k = 0; k < pushed.Count; k++) if (!pushed[k].Detached && pushed[k].Item == item) return pushed[k];
            return null;
        }

        /// <summary>Cargo035.Spawned (server): a hold of this aircraft has just spawned <paramref name="unit"/>. Rear-ramp holds: remember the
        /// unit's body for the OwnUnitOnRamp clear test (radius = Unit.maxRadius). The game itself moves the unit clear (CarriedUnit.Deploy).</summary>
        internal void OnCargoSpawned(CarriedUnit cu, Unit unit)
        {
            if (cu == null || unit == null || Failed || !Enabled) return;
            EnsureSetup();
            if (RearRamp == null || owner.Stations == null || owner.Stations.CargoDoorOf(cu.Hold()) != RearRamp) return;
            var rb = unit.rb != null ? unit.rb : unit.GetComponent<Rigidbody>();
            if (rb == null) return;
            try
            {
                Follow(cu, cu.GetInstanceID(), rb, unit);
                ReopenIfClosing();                                                               // R7-21: before the next CargoRamp step
            }
            catch (Exception e) { HC74Log.WarnOnce("cargo:follow", "rear cargo keep-open at the spawn failed; its token runs to its deadline: " + Describe(e)); }
        }

        /// <summary>Set-up on the peers that simulate or show the aircraft.</summary>
        protected internal override void OnModeChanged(HC74SimMode previous, HC74SimMode current)
        {
            if (current == HC74SimMode.Local || current == HC74SimMode.Remote)
            {
                EnsureSetup();
                EnsureRearFlushLatch();
            }
        }

        /// <summary>R7-4 / R7-21: no close continues on a released unit inside the volume (the landing latch, the pilot's override and the
        /// ground-speed close win).</summary>
        void ReopenIfClosing()
        {
            if (!HC74RearCloser.MustReopen(true, HC74DoorNative.RampClosing(RearRamp), landingLatched, rearOverride.CloseWins || HC74DoorGates.GroundTooFast(settings, lastInputs))) return;
            OpenRear();
            HC74Log.Info($"{owner.DisplayName}: rear doors re-opened: a released unit is inside the ramp volume (rear tokens {keep.Describe(HC74DoorPair.Rear)})");
        }

        void Follow(CarriedUnit cu, int id, Rigidbody rb, Unit unit)
        {
            var old = PushedOf(id);
            if (old != null) DetachUnit(old);                                                    // fired again with the first unit still followed
            cargoKeep.Spawned(id);                                                               // after the detach: the item's entry may be done (rearm never stepped)
            pushed.Add(new PushedUnit { Item = id, Key = rb.GetInstanceID(), Rb = rb, Unit = unit, Radius = unit != null ? Mathf.Max(0f, unit.maxRadius) : 0f,
                Name = cu.Label() });
        }

        void ToggleRear(in HC74DoorInputs inputs)
        {
            bool open = HC74DoorNative.RampOpenOrOpening(RearRamp);
            var gate = HC74DoorGates.CanOpenRear(settings, inputs, landingLatched);
            double now = Time.unscaledTimeAsDouble;
            bool unitsOnly = keep.HeldByUnitsOnly(HC74DoorPair.Rear) && !cargoKeep.AnyOnRail;          // R7-35: only then a press counts
            bool overrideArmed = unitsOnly && rearOverride.Armed(now);                                // R7-19 / R7-27
            switch (HC74DoorToggle.Decide(keep.HeldBy(HC74DoorPair.Rear, HC74KeepOpenReason.Player), open, keep.HeldByNonPlayer(HC74DoorPair.Rear), gate, overrideArmed))
            {
                case HC74ToggleAction.Open:
                    rearOverride.Cancel();
                    keep.Acquire(HC74DoorPair.Rear, HC74KeepOpenReason.Player);
                    OpenRear();
                    owner.Toast(HC74DoorGates.ToastRearOpen);
                    break;
                case HC74ToggleAction.Close:
                    keep.ReleasePlayer(HC74DoorPair.Rear);
                    CloseRear();
                    owner.Toast(HC74DoorGates.ToastRearClosed);
                    break;
                case HC74ToggleAction.CloseDeferred:
                    keep.ReleasePlayer(HC74DoorPair.Rear);
                    if (unitsOnly) rearOverride.Deferred(now);
                    owner.Toast(unitsOnly ? HC74DoorGates.ToastWaitingPress : HC74DoorGates.ToastWaiting);
                    break;
                case HC74ToggleAction.CloseOverride:
                    keep.ReleasePlayer(HC74DoorPair.Rear);
                    rearOverride.Begin();
                    CloseRear();
                    owner.Toast(HC74DoorGates.ToastOverride);
                    HC74Log.Info($"{owner.DisplayName}: rear doors: close override by the pilot (second press; rear tokens {keep.Describe(HC74DoorPair.Rear)})");
                    break;
                default:
                    owner.Toast(gate.Reason);
                    break;
            }
        }

        void ToggleFront(in HC74DoorInputs inputs)
        {
            bool open = !front.IsClosed && !front.Closing;
            var gate = HC74DoorGates.CanOpenFront(settings, inputs);
            switch (HC74DoorToggle.Decide(keep.HeldBy(HC74DoorPair.Front, HC74KeepOpenReason.Player), open, keep.HeldByNonPlayer(HC74DoorPair.Front), gate))
            {
                case HC74ToggleAction.Open:
                    keep.Acquire(HC74DoorPair.Front, HC74KeepOpenReason.Player);
                    Apply(front.RequestOpen());
                    owner.Toast(HC74DoorGates.ToastFrontOpen);
                    break;
                case HC74ToggleAction.Close:
                    keep.ReleasePlayer(HC74DoorPair.Front);
                    Apply(front.RequestClose());
                    owner.Toast(HC74DoorGates.ToastFrontClosed);
                    break;
                case HC74ToggleAction.CloseDeferred:
                    keep.ReleasePlayer(HC74DoorPair.Front);
                    owner.Toast(HC74DoorGates.ToastWaiting);
                    break;
                default:
                    owner.Toast(gate.Reason);
                    break;
            }
        }

        void OpenRear()
        {
            selfCall = true;
            try
            {
                if (RearRamp != null) RearRamp.OpenDoor(settings.DoorOpenDuration);   // P02 applies the pose first (HC74RampPose)
                if (Hatch != null) Hatch.OpenDoor(settings.DoorOpenDuration);
            }
            finally { selfCall = false; }
        }

        void CloseRear()
        {
            HC74DoorNative.CloseRamp(RearRamp);
            HC74DoorNative.CloseBayDoor(Hatch);
        }

        void Apply(HC74FrontCommand cmd)
        {
            if (cmd == HC74FrontCommand.None) return;
            selfCall = true;
            try
            {
                if ((cmd & HC74FrontCommand.OpenVisor) != 0 && Visor != null) Visor.OpenDoor(settings.DoorOpenDuration);
                if ((cmd & HC74FrontCommand.OpenSection1) != 0 && FrontRamp != null) FrontRamp.OpenDoor(settings.DoorOpenDuration);
                if ((cmd & HC74FrontCommand.CloseSection1) != 0) HC74DoorNative.CloseRamp(FrontRamp);
                if ((cmd & HC74FrontCommand.CloseVisor) != 0) HC74DoorNative.CloseBayDoor(Visor);
            }
            finally { selfCall = false; }
        }

        void PoseLeaves()
        {
            for (int k = 0; k < leaves.Length && k < 2; k++)
            {
                float f = k == 0 ? front.Leaf2 : front.Leaf3;
                float trim = k == 1 && owner.FrontRampSurface != null ? owner.FrontRampSurface.Leaf3TrimDeg * f : 0f;
                leaves[k].localRotation = leafBase[k] * Quaternion.Euler(LeafUnfoldDeg[k] * f + trim, 0f, 0f);
            }
        }

        // ---- patch entry points ----------------------------------------------------------------------------------------

        /// <summary>P02: true = run the native OpenDoor.</summary>
        internal bool BeforeRampOpen(CargoRamp ramp, float duration)
        {
            if (ramp == RearRamp)
            {
                if (landingLatched || rearOverride.Active) return false;           // S2-33 / R7-4: no re-opening while latched or overridden
                rearOverride.Opened();
                owner.RampPose?.ApplyBeforeOpen(ramp);
                return true;
            }
            if (ramp == FrontRamp)
            {
                if (selfCall) return true;
                // hardpoint spring (MountedCargo at a nose exit): defer to the sequencer, keep the duration as a native hold
                Apply(front.RequestNativeOpen(duration));
                return false;
            }
            return true;
        }

        /// <summary>P03: a visor command that is not ours (hardpoint spring) starts the sequencer.</summary>
        internal void AfterBayDoorOpen(BayDoor door, float duration)
        {
            if (selfCall) return;
            if (door == Visor) Apply(front.RequestNativeOpen(duration));
        }

        /// <summary>P04: the front ramp reports open only when the sequencer is complete.</summary>
        internal bool FilterIsOpen(CargoRamp ramp, bool result) => ramp == FrontRamp ? result && front.IsOpen : result;

        /// <summary>P05: holds and 0.0 deg flush-close clamp before the native CargoRamp.Update step.</summary>
        internal void BeforeRampUpdate(CargoRamp ramp)
        {
            int st = HC74DoorNative.GetState(ramp);
            if (ramp == RearRamp)
            {
                if (landingLatched || rearOverride.Active) { if (st != HC74DoorNative.StateClosing) HC74DoorNative.SetState(ramp, HC74DoorNative.StateClosing); ClampRearClosing(ramp); return; }
                if (st == HC74DoorNative.StateOpen && keep.IsHeld(HC74DoorPair.Rear)) HC74DoorNative.Set(HC74DoorNative.OpenTimer, ramp, settings.DoorOpenDuration);
                if (st == HC74DoorNative.StateClosing) ClampRearClosing(ramp);
                else rearCloseDwell = 0f;
            }
            else if (ramp == FrontRamp)
            {
                if (st == HC74DoorNative.StateOpen && front.HoldSection1) HC74DoorNative.Set(HC74DoorNative.OpenTimer, ramp, settings.DoorOpenDuration);
            }
        }

        void ClampRearClosing(CargoRamp ramp)
        {
            if (!rearFlushLatchReady || HC74DoorNative.CurrentAngle == null) return;
            float cur = HC74DoorNative.CurrentAngle(ramp);
            float spd = HC74DoorNative.CloseSpeed != null ? HC74DoorNative.CloseSpeed(ramp) : 10f;
            float next = HC74RampFlushLogic.ClosingPreStepAngle(cur, spd, Time.fixedDeltaTime, Time.deltaTime, ref rearCloseDwell);
            if (next != cur) HC74DoorNative.CurrentAngle(ramp) = next;
        }

        /// <summary>P06: holds before the native BayDoor.Update step (upper hatch with the rear ramp, visor with the front ramp).</summary>
        internal void BeforeBayDoorUpdate(BayDoor door)
        {
            if (door == Hatch)
            {
                if (landingLatched || rearOverride.Active) { HC74DoorNative.CloseBayDoor(door); return; }
                if (keep.IsHeld(HC74DoorPair.Rear) && HC74DoorNative.RampOpenOrOpening(RearRamp)) HC74DoorNative.Set(HC74DoorNative.OpenTimer, door, settings.DoorOpenDuration);
            }
            else if (door == Visor)
            {
                if (front.HoldVisor) HC74DoorNative.Set(HC74DoorNative.OpenTimer, door, settings.DoorOpenDuration);
                else if (front.State == HC74FrontState.VisorClosing || front.IsClosed) HC74DoorNative.CloseBayDoor(door);
            }
        }

        protected override void RestoreNative()
        {
            RestoreRearFlushLatch();
            cargoKeep.ReleaseAll(keep);
            pushed.Clear();
            rearOverride.Reset();
            // native timers take over: no hold remains (the prefixes check Enabled); leaves back to the built pose
            for (int k = 0; k < leaves.Length; k++) if (leaves[k] != null) leaves[k].localRotation = leafBase[k];
            Unregister();
        }

        protected override void ReleaseOnTeardown() => Unregister();

        void Unregister()
        {
            foreach (var d in new BayDoor[] { RearRamp, FrontRamp, Hatch, Visor }) if (!ReferenceEquals(d, null)) byDoor.Remove(d);
        }
    }

    // ---- Harmony patches (functional.runtime.harmony_patches[2..6]) -------------------------------------------------------

    /// <summary>#2 CargoRamp.OpenDoor(float) CargoRamp.cs:174 (public override): rear pose before the native opening; front deferred
    /// to the sequencer; S2-33 refuses re-opening the rear while latched.</summary>
    [HarmonyPatch(typeof(CargoRamp), nameof(CargoRamp.OpenDoor), new[] { typeof(float) })]
    static class HC74Patch_P02_CargoRampOpenDoor
    {
        static bool Prepare() { HC74A1Switches.EnsureInitialized(); return true; }

        static bool Prefix(CargoRamp __instance, float duration, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            try
            {
                var c = HC74DoorController.ForDoor(__instance);
                if (c == null || !HC74Plugin.IsOwned(c.OwnerAircraft)) return true;
                return c.BeforeRampOpen(__instance, duration);
            }
            catch (Exception e) { HC74Log.WarnOnce("p02", "CargoRamp.OpenDoor hook failed; native opening: " + e); return true; }
        }
    }

    /// <summary>#3 BayDoor.OpenDoor(float) BayDoor.cs:37 (public virtual): sequencer / keep-open bookkeeping for the visor.</summary>
    [HarmonyPatch(typeof(BayDoor), nameof(BayDoor.OpenDoor), new[] { typeof(float) })]
    static class HC74Patch_P03_BayDoorOpenDoor
    {
        static void Postfix(BayDoor __instance, float duration)
        {
            try
            {
                if (__instance is CargoRamp) return;
                var c = HC74DoorController.ForDoor(__instance);
                if (c == null || !HC74Plugin.IsOwned(c.OwnerAircraft)) return;
                c.AfterBayDoorOpen(__instance, duration);
            }
            catch (Exception e) { HC74Log.WarnOnce("p03", "BayDoor.OpenDoor hook failed: " + e); }
        }
    }

    /// <summary>#4 CargoRamp.IsOpen() CargoRamp.cs:133: front ramp open only with the leaves down (MountedCargo.cs:315 waits).</summary>
    [HarmonyPatch(typeof(CargoRamp), nameof(CargoRamp.IsOpen))]
    static class HC74Patch_P04_CargoRampIsOpen
    {
        static void Postfix(CargoRamp __instance, ref bool __result)
        {
            try
            {
                var c = HC74DoorController.ForDoor(__instance);
                if (c == null || !HC74Plugin.IsOwned(c.OwnerAircraft)) return;
                __result = c.FilterIsOpen(__instance, __result);
            }
            catch (Exception e) { HC74Log.WarnOnce("p04", "CargoRamp.IsOpen hook failed: " + e); }
        }
    }

    /// <summary>#5 CargoRamp.Update() CargoRamp.cs:261 (protected override): keep-open holds, front close held until the leaves
    /// fold, S2-33 closing re-asserted.</summary>
    [HarmonyPatch(typeof(CargoRamp), "FixedUpdate")]
    static class HC74Patch_P05_CargoRampUpdate
    {
        static void Prefix(CargoRamp __instance, bool __runOriginal)
        {
            if (!__runOriginal) return;
            try
            {
                var c = HC74DoorController.ForDoor(__instance);
                if (c == null || !HC74Plugin.IsOwned(c.OwnerAircraft)) return;
                c.BeforeRampUpdate(__instance);
            }
            catch (Exception e) { HC74Log.WarnOnce("p05", "CargoRamp.Update hook failed: " + e); }
        }
    }

    /// <summary>#6 BayDoor.Update() BayDoor.cs:43 (protected virtual; plain BayDoors only): pair holds for the hatch / visor.</summary>
    [HarmonyPatch(typeof(BayDoor), "FixedUpdate")]
    static class HC74Patch_P06_BayDoorUpdate
    {
        static void Prefix(BayDoor __instance, bool __runOriginal)
        {
            if (!__runOriginal) return;
            try
            {
                var c = HC74DoorController.ForDoor(__instance);
                if (c == null || !HC74Plugin.IsOwned(c.OwnerAircraft)) return;
                c.BeforeBayDoorUpdate(__instance);
            }
            catch (Exception e) { HC74Log.WarnOnce("p06", "BayDoor.Update hook failed: " + e); }
        }
    }
}
