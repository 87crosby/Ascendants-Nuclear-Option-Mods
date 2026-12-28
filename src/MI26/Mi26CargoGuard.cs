using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Mi26
{
    // Ground-unload ramp-tear guard (DESIGN 8.6, cargo.groundUnloadGuard), each FixedUpdate while the CargoRamp is
    // not latched:
    //  1. every server-owned GroundVehicle overlapping the exit box gets private resetStationary = true
    //     (consumed in GroundVehicle.UpdateJobFields, GroundVehicle.cs:1110-1127), so it never snaps stationary on the ramp;
    //  2. while any GroundVehicle or Container overlaps the box, OpenDoor(doorOpenDuration) on the ramp and both clamshells,
    //     so the ramp never enters closing (the hold springs its doors when a unit starts to slide, not while the spawned
    //     unit still stands on the ramp);
    //  3. the TailSkid is retracted (art pivot) and its colliders disabled while the ramp is unlatched.
    // Also emits MI26_RAMP on every rampState change and IsOpen() flip (LOGFORMAT.md).
    // F1 (RULINGS-F1 F1-1, F1-FIXLIST items 3-4): lost-ramp handling (stand-in exit door swap on rampPart.OnDetach,
    // CargoRamp.IsOpen prefix, RampState "lost") and the CargoRamp closing stall guard, both scoped to registered Mi-26 ramps.
    // Attribution (B2-FIXLIST item 15): MI26_RAMP carries who/unitId of this Mi-26; MI26_GUARD carries who/ownerId of this
    // Mi-26 and keeps unit/unitId for the cargo unit in the box (LOGFORMAT field names unchanged).
    public sealed class Mi26CargoGuard : MonoBehaviour
    {
        public Aircraft aircraft;
        public CargoRamp ramp;
        public UnitPart rampPart;                   // the Ramp AeroPart (CargoRamp.rampPart, CargoRamp.cs:52)
        public BayDoor rampExit;                    // cargo.ramp.lostRampExit stand-in (plain native BayDoor, not a part)
        public Transform rampToe;
        public Mi26Clamshell[] clamshells;
        public UnitPart tailSkid;
        public Transform skidPivot;
        public Collider[] skidColliders;
        public Vector3 boxCentre, boxHalf;          // aircraft-root local frame
        public Quaternion skidRest;

        static readonly AccessTools.FieldRef<GroundVehicle, bool> ResetStationary = Ref<GroundVehicle, bool>("resetStationary"); // GroundVehicle.cs:241
        static readonly AccessTools.FieldRef<CargoRamp, float> CurrentAngle = Ref<CargoRamp, float>("currentAngle");
        static readonly AccessTools.FieldRef<BayDoor, float> OpenTimer = Ref<BayDoor, float>("openTimer");
        static readonly FieldInfo RampStateField = AccessTools.Field(typeof(CargoRamp), "rampState");
        static readonly AccessTools.FieldRef<CargoRamp, AeroPart> RampPartRef = Ref<CargoRamp, AeroPart>("rampPart");
        static readonly AccessTools.FieldRef<BayDoor, float> CloseSpeedRef = Ref<BayDoor, float>("closeSpeed");
        static readonly AccessTools.FieldRef<UnitCargo, bool> DropPendingRef = Ref<UnitCargo, bool>("serverDropPending");        // drop ordered, doors still opening

        static AccessTools.FieldRef<T, F> Ref<T, F>(string name)
        {
            try { return AccessTools.Field(typeof(T), name) != null ? AccessTools.FieldRefAccess<T, F>(name) : null; }
            catch { return null; }
        }

        // B2-FIXLIST item 18: the box overlaps the Mi-26's own hold/ramp/clamshell hulls; 256 slots and own colliders skipped
        // before any other test, so a full buffer of own hulls can no longer hide a vehicle.
        const int HitBuffer = 256;
        readonly Collider[] hits = new Collider[HitBuffer];
        bool bufferFullLogged;
        readonly HashSet<Unit> inside = new HashSet<Unit>();
        readonly HashSet<Unit> seen = new HashSet<Unit>();
        readonly HashSet<GroundVehicle> stationaryLogged = new HashSet<GroundVehicle>();
        string lastState;
        bool lastIsOpen, haveRamp, skidRetracted, skidColliderOn = true;
        float skidAngle, lastReopenLog = -10f;
        bool rampLost, rampCycle, rampSubscribed, rampSwapped;
        // F5 (F5-HR request 3, case 20): ONE settled MI26_RAMP sample per open cycle at rest on the ground.
        const float SettledAfterS = 2f, SettledSpeed = 0.5f, SettledRadarAlt = 3f, GroundProbeUp = 2f, GroundProbeLen = 12f;
        float openSince = -1f, pitchAtOpening = float.NaN;
        bool cycleSeen, settledLogged;
        public bool Unlatched => !ramp || rampLost || rampCycle;
        public bool RampLost => rampLost;

        // F8 (Mi26TakeoffHold, F8-DIAG G1/G3). landDeliveryPending: set by Mi26LzGuard.LogDelivery on a land delivery
        // (mode land AND transportMode != NavalSupply; an airdrop sets it false), cleared below when the ramp latches after an
        // open cycle. heldAt: Time.fixedTime of the last take-off tick Mi26TakeoffHold held (-1 = not held).
        internal bool landDeliveryPending;
        internal string pendingTransport;
        internal float lastDropAt = -100f;           // Time.time of the last unit that started to leave the hold (Mi26LzGuard.LogDelivery)
        internal float heldAt = -1f;
        internal bool AiHeld => heldAt >= 0f && Time.fixedTime - heldAt <= 3f * Time.fixedDeltaTime + 1e-4f;
        float clearSince = -1f;
        bool closeIssued;
        bool closeNoTimerLogged;   // F8 final (3): closeOnClear issued:false (openTimer unresolved) logged once per guard

        // ------------------------------------------------------------------ registered Mi-26 ramps (F1-FIXLIST item 4)
        // Keyed by reference (a destroyed CargoRamp keeps its managed identity), so the Harmony prefixes below can still
        // recognise a ramp whose component Destroy(this) already ran (CargoRamp_OnDetached).
        sealed class RefEq : IEqualityComparer<CargoRamp>
        {
            public bool Equals(CargoRamp a, CargoRamp b) => ReferenceEquals(a, b);
            public int GetHashCode(CargoRamp o) => RuntimeHelpers.GetHashCode(o);
        }
        internal sealed class RampInfo
        {
            internal Mi26CargoGuard guard;
            internal UnitPart part;
            internal bool lostLogged;
            internal readonly DoorStallGuard stall = new DoorStallGuard();
        }
        static readonly Dictionary<CargoRamp, RampInfo> Registry = new Dictionary<CargoRamp, RampInfo>(new RefEq());
        internal static bool IsRegistered(CargoRamp r) => !ReferenceEquals(r, null) && Registry.ContainsKey(r);
        internal static RampInfo Info(CargoRamp r) => !ReferenceEquals(r, null) && Registry.TryGetValue(r, out var i) ? i : null;

        // Build time (prefab): exit box from the contract and the skid colliders.
        internal void Configure()
        {
            float m = CargoContract.GuardMargin;
            var tx = CargoContract.ExitTunnelX; var ty = CargoContract.ExitTunnelY; var hz = CargoContract.HoldZ;
            var minArt = new Vector3(tx[0] - m, ty[0] - m, CargoContract.RampOpenToeZ - m);
            var maxArt = new Vector3(tx[1] + m, ty[1] + m, hz[1] + m);
            var a = CargoContract.Local(minArt); var b = CargoContract.Local(maxArt);
            boxCentre = (a + b) * .5f;
            boxHalf = new Vector3(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y), Mathf.Abs(b.z - a.z)) * .5f;
            if (tailSkid)
            {
                var list = new List<Collider>();
                foreach (var c in tailSkid.GetComponentsInChildren<Collider>(true))
                    if (c && c.GetComponentInParent<UnitPart>() == tailSkid) list.Add(c);
                skidColliders = list.ToArray();
            }
            skidRest = skidPivot ? skidPivot.localRotation : Quaternion.identity;
        }

        void Start()
        {
            if (!aircraft) aircraft = GetComponent<Aircraft>();
            haveRamp = ramp;
            if (ResetStationary == null) CargoLog.ErrorOnce("Mi26CargoGuard", "GroundVehicle.resetStationary not resolved");
            if (RampStateField == null) CargoLog.ErrorOnce("Mi26CargoGuard", "CargoRamp.rampState not resolved");
            if (DropPendingRef == null) CargoLog.ErrorOnce("Mi26CargoGuard", "UnitCargo.serverDropPending not resolved (F8 close-on-clear disabled: native ramp timing + hold cap)");
            if (ramp)
            {
                if (!rampPart && RampPartRef != null) rampPart = RampPartRef(ramp);
                Registry[ramp] = new RampInfo { guard = this, part = rampPart };
                // UnitPart.Break invokes OnDetach synchronously, before CargoRamp_OnDetached's deferred Destroy(this) takes
                // effect at the end of the frame. 0.35: OnDetach is raised for a break of the ramp itself AND for a cascade
                // (AftBody / HoldAft lost with the ramp still on it), and the native CargoRamp now removes itself in both.
                if (rampPart) { rampPart.OnDetach += OnRampDetached; rampSubscribed = true; }
                if (!rampExit) CargoLog.ErrorOnce("Mi26CargoGuard", "lost-ramp stand-in exit door missing (cargo.ramp.lostRampExit)");
            }
        }

        void OnDestroy()
        {
            if (rampSubscribed && rampPart) rampPart.OnDetach -= OnRampDetached;
            if (!ReferenceEquals(ramp, null)) Registry.Remove(ramp);
        }

        // F1-FIXLIST item 4: in the same detach event, every Hardpoint.bayDoors entry that points at this CargoRamp is swapped to
        // the stand-in, put to open for good: the hold asks bayDoors[0].IsOpen() before every drop (UnitCargo.Fire and
        // ServerDeployWhenDoorsOpen), so with the ramp gone the cargo still leaves. SpringOpenBayDoors on it is a no-op.
        void OnRampDetached(UnitPart p)
        {
            try { SwapLostRamp("detached"); }
            catch (Exception e) { CargoLog.Error("Mi26CargoGuard.OnRampDetached", e); }
        }

        internal int SwapLostRamp(string why)
        {
            if (rampSwapped) return 0;
            rampSwapped = true;
            if (!rampExit) rampExit = Mi26Cargo.BuildRampExit(aircraft, null);
            if (!rampExit) { CargoLog.ErrorOnce("Mi26CargoGuard", "lost ramp: no stand-in exit door, nothing swapped"); return 0; }
            rampExit.SetOpenInstant(true);                    // open/close speed 0: it never moves again, IsOpen() stays true
            int hardpoints = 0;
            var sets = aircraft && aircraft.weaponManager ? aircraft.weaponManager.hardpointSets : null;
            if (sets != null)
                foreach (var set in sets)
                    if (set != null && set.hardpoints != null)
                        foreach (var hp in set.hardpoints)
                            if (hp != null && hp.bayDoors != null)
                                for (int i = 0; i < hp.bayDoors.Length; i++)
                                    if (ReferenceEquals(hp.bayDoors[i], ramp)) { hp.bayDoors[i] = rampExit; hardpoints++; }
            CargoLog.Line("MI26_CARGO", "ev", "rampLost", "who", CargoContract.Who(aircraft), "unitId", CargoContract.UnitId(aircraft), "why", why,
                "standIn", rampExit ? rampExit.name : null, "standInOpen", rampExit.IsOpen(), "hardpointsSwapped", hardpoints);
            return hardpoints;
        }

        // QA/cockpit semantics: "closed" = latched = !ramp.enabled (CargoRamp.Closing disables itself past the latch line),
        // never an angle test (the latch crosses about -1.9 deg). "lost" = the CargoRamp is gone or its part detached
        // (checked first: on the detach frame the component still exists until its deferred Destroy).
        public static string RampState(CargoRamp r)
        {
            if (!r) return "lost";
            if (RampDetached(r)) return "lost";
            if (!r.enabled) return "closed";                       // latched (or never opened)
            var v = RampStateField?.GetValue(r);
            return v == null ? "unknown" : v.ToString().ToLowerInvariant();
        }

        // The ramp part detached (or destroyed). Unresolved accessor = unknown = not detached (logged once at Start).
        public static bool RampDetached(CargoRamp r)
        {
            if (!r) return true;
            var info = Info(r);
            UnitPart p = info != null && info.part ? info.part : (RampPartRef != null ? RampPartRef(r) : null);
            if (ReferenceEquals(p, null)) return false;
            return !p || p.IsDetached();
        }

        public static float RampAngle(CargoRamp r) => r && CurrentAngle != null ? CurrentAngle(r) : 0f;
        // 0.35 has no latch joint any more: the closed ramp is held by its hinge spring at the angle where the CargoRamp turned
        // itself off. Closed and latched are therefore the same state on every peer.
        public static bool RampClosed(CargoRamp r) => r && !RampDetached(r) && Mi26TakeoffHold.LatchedFrom(!r.enabled);
        internal static bool RampLatched(CargoRamp r) => RampClosed(r);

        // ------------------------------------------------------------------ Harmony: lost ramp = open (F1-FIXLIST item 4)
        // CargoRamp.IsOpen compares two transforms; once the ramp is destroyed or detached that would test debris or throw. For
        // registered Mi-26 ramps only, a Unity-null CargoRamp or a detached ramp part counts as open; the first hit per ramp
        // logs MI26_RAMPLOST.
        [HarmonyPatch(typeof(CargoRamp), nameof(CargoRamp.IsOpen))]
        static class LostRampIsOpen
        {
            static bool Prefix(CargoRamp __instance, ref bool __result)
            {
                var info = Info(__instance);
                if (info == null) return true;                                     // not a Mi-26 ramp: native code
                try
                {
                    if (__instance && info.part && !info.part.IsDetached()) return true;
                    __result = true;
                    if (!info.lostLogged)
                    {
                        info.lostLogged = true;
                        var owner = info.guard ? info.guard.aircraft : null;
                        CargoLog.Line("MI26_RAMPLOST", "who", CargoContract.Who(owner), "unitId", CargoContract.UnitId(owner),
                            "destroyed", !__instance, "partDetached", !info.part || info.part.IsDetached(), "isOpen", true);
                    }
                    return false;
                }
                catch (Exception e) { CargoLog.Error("Mi26CargoGuard.LostRampIsOpen", e); __result = true; return false; }
            }
        }

        // ------------------------------------------------------------------ Harmony: ramp closing stall guard (item 3)
        // CargoRamp.Closing moves the drive target toward +2 deg at closeSpeed whatever the real angle and re-sets the spring.
        // With an unbreakable hinge, a blocked ramp would wind its spring against the AftBody joint. For registered Mi-26
        // ramps: while |measured angle - currentAngle| > lagDeg the step runs with closeSpeed 0 (target held, spring re-set to
        // the same target, the latch test still runs), then closeSpeed is restored. Simple physics has no joint: nothing to
        // guard. The measured angle includes the angle the joint was created at (DoorJoints.Angle).
        [HarmonyPatch(typeof(CargoRamp), "Closing")]
        static class RampStallGuard
        {
            static void Prefix(CargoRamp __instance, out float __state)
            {
                __state = float.NaN;
                var info = Info(__instance);
                if (info == null || CloseSpeedRef == null || CurrentAngle == null) return;
                try
                {
                    if (!DoorJoints.Angle(info.part as AeroPart, out float measured)) return;
                    var owner = info.guard ? info.guard.aircraft : null;
                    if (info.stall.Hold(owner, info.part ? info.part.name : "Ramp", measured, CurrentAngle(__instance)))
                    {
                        __state = CloseSpeedRef(__instance);
                        CloseSpeedRef(__instance) = 0f;
                    }
                }
                catch (Exception e) { CargoLog.Error("Mi26CargoGuard.RampStallGuard", e); }
            }

            static void Postfix(CargoRamp __instance, float __state)
            {
                if (!float.IsNaN(__state) && CloseSpeedRef != null) CloseSpeedRef(__instance) = __state;
            }
        }

        public bool Occupied => inside.Count > 0;
        public int OccupiedCount => inside.Count;

        void FixedUpdate()
        {
            if (!aircraft || aircraft.disabled) return;
            try { Step(); }
            catch (Exception e) { CargoLog.Error("Mi26CargoGuard.FixedUpdate", e); enabled = false; }
        }

        void Step()
        {
            string rs = RampState(ramp);
            // Lost (destroyed, or its part detached on this very frame): log once, swap the exit (idempotent backstop of the
            // detach event), treat as unlatched (skid retracted, collider off: R1 :894-895 extended it on the detach frame).
            if (haveRamp && rs == "lost" && !rampLost)
            {
                rampLost = true;
                CargoLog.Line("MI26_RAMP", "who", CargoContract.Who(aircraft), "unitId", CargoContract.UnitId(aircraft), "state", "lost", "isOpen", true,
                    "angle", 0f, "toeZ", null, "latched", false, "detached", true, "by", "native");
                SwapLostRamp("guard");
            }
            // The native ramp starts enabled in "closing" until CargoRamp_OnSpawned: count a cycle only from the first
            // opening/open, end it when the ramp disables itself after closing.
            if (rs == "opening" || rs == "open") rampCycle = true;
            else if (rs == "closed")
            {
                if (rampCycle && landDeliveryPending) landDeliveryPending = false;   // F8 G1: latched after a cycle
                rampCycle = false;
            }
            bool unlatched = !ramp || rampLost || rampCycle;
            LogRamp();

            // (3) skid follows the latch state
            SetSkid(unlatched);

            if (!unlatched)
            {
                clearSince = -1f; closeIssued = false;
                if (inside.Count > 0) { foreach (var u in inside) CargoLog.Line("MI26_GUARD", "who", CargoContract.Who(aircraft), "ownerId", CargoContract.UnitId(aircraft), "ev", "exit", "unit", u ? u.unitName : null, "unitId", Id(u), "rampState", RampState(ramp), "occupied", 0); inside.Clear(); }
                return;
            }

            // (1)+(2) units in the exit box
            var root = aircraft.transform;
            int n = Physics.OverlapBoxNonAlloc(root.TransformPoint(boxCentre), boxHalf, hits, root.rotation, ~0, QueryTriggerInteraction.Ignore);
            seen.Clear();
            if (n >= hits.Length && !bufferFullLogged)
            {
                bufferFullLogged = true;
                CargoLog.ErrorOnce("Mi26CargoGuard", "exit-box overlap buffer full (" + hits.Length + ")");
            }
            for (int i = 0; i < n; i++)
            {
                var c = hits[i];
                if (!c) continue;
                var arb = c.attachedRigidbody;
                if (arb && arb == aircraft.rb) continue;                                   // own root hull (simple + complex)
                var unit = arb ? arb.GetComponent<Unit>() : null;
                if (!unit) { var up = c.GetComponentInParent<UnitPart>(); unit = up ? up.parentUnit : c.GetComponentInParent<Unit>(); }
                if (!unit || unit == aircraft || unit.disabled) continue;                  // own unparented part rbs (UnitPart.parentUnit)
                if (!(unit is GroundVehicle) && !(unit is Container)) continue;
                seen.Add(unit);
            }
            foreach (var u in seen)
            {
                if (inside.Add(u)) CargoLog.Line("MI26_GUARD", "who", CargoContract.Who(aircraft), "ownerId", CargoContract.UnitId(aircraft), "ev", "enter", "unit", u.unitName, "unitId", Id(u), "rampState", RampState(ramp), "occupied", seen.Count);
                if (u is GroundVehicle gv && gv.IsServer && ResetStationary != null)
                {
                    ResetStationary(gv) = true;
                    if (stationaryLogged.Add(gv)) CargoLog.Line("MI26_GUARD", "who", CargoContract.Who(aircraft), "ownerId", CargoContract.UnitId(aircraft), "ev", "stationary", "unit", gv.unitName, "unitId", Id(gv), "rampState", RampState(ramp), "occupied", seen.Count);
                }
            }
            if (inside.Count != seen.Count)
            {
                var gone = new List<Unit>();
                foreach (var u in inside) if (!seen.Contains(u)) gone.Add(u);
                foreach (var u in gone)
                {
                    inside.Remove(u);
                    if (u is GroundVehicle g) stationaryLogged.Remove(g);
                    CargoLog.Line("MI26_GUARD", "who", CargoContract.Who(aircraft), "ownerId", CargoContract.UnitId(aircraft), "ev", "exit", "unit", u ? u.unitName : null, "unitId", Id(u), "rampState", RampState(ramp), "occupied", inside.Count);
                }
            }
            if (inside.Count > 0)
            {
                string before = RampState(ramp);
                float dur = CargoContract.DoorOpenDuration;
                // Opening/open: only top the timer up (OpenDoor every tick would replay the stop clip and the HUD report).
                // Closing: reverse it with OpenDoor (the native call).
                if (ramp && !rampLost)
                {
                    if (before == "closing" || OpenTimer == null) ramp.OpenDoor(dur);
                    else if (OpenTimer(ramp) < dur) OpenTimer(ramp) = dur;
                }
                if (clamshells != null) foreach (var c in clamshells) if (c) c.OpenDoor(dur);
                if (before == "closing" && Time.time - lastReopenLog > 1f)
                {
                    lastReopenLog = Time.time;
                    CargoLog.Line("MI26_GUARD", "who", CargoContract.Who(aircraft), "ownerId", CargoContract.UnitId(aircraft), "ev", "reopen", "unit", null, "unitId", null, "rampState", before, "occupied", inside.Count);
                }
            }
            CloseOnClearStep();
        }

        // F8 G3 (Mi26TakeoffHold): while the AI is held on the ground after a land delivery, close the ramp once the exit box
        // is empty AND no hold has a drop pending or a unit still sliding out (Railing), continuously for Mi26TakeoffHold.ClearS.
        // The debounce restarts while a unit slides, so a pallet spawned on the last sliding frame is in the box before the
        // close can be issued. Close = open timers to 0: CargoRamp.Open enters closing on its next step; the clamshells close
        // once the ramp is closed (Mi26Clamshell.FixedUpdate). An occupant later reopens the ramp through the block above
        // (never closes on a unit).
        void CloseOnClearStep()
        {
            if (!AiHeld || !ramp || rampLost) { clearSince = -1f; closeIssued = false; return; }
            int railing = inside.Count > 0 ? 0 : Railing();
            // railing < 0 = unknown (UnitCargo.serverDropPending unresolved): never issue the close (native timing + cap)
            if (inside.Count > 0 || railing != 0) { clearSince = -1f; closeIssued = false; return; }
            if (clearSince < 0f) clearSince = Time.time;
            float clearS = Time.time - clearSince;
            if (closeIssued || !Mi26TakeoffHold.CloseOnClear(true, inside.Count, railing, clearS)) return;
            closeIssued = true;
            string before = RampState(ramp);
            int clams = 0;
            if (OpenTimer != null)
            {
                OpenTimer(ramp) = 0f;
                if (clamshells != null) foreach (var c in clamshells) if (c && !c.fallback) { OpenTimer(c) = 0f; clams++; }   // fallback leaves (plain BayDoor) keep native timing
                Mi26TakeoffHold.LogCloseOnClear(aircraft, clearS, before, clams, true);
            }
            else if (!closeNoTimerLogged)
            {
                closeNoTimerLogged = true;                                // F8 final (3): no timer write = no close; say so once
                Mi26TakeoffHold.LogCloseOnClear(aircraft, clearS, before, 0, false);
            }
        }

        // Holds of this aircraft with cargo on the move: a drop ordered while the doors still open (serverDropPending) or a unit
        // sliding (Cargo035.Leaving, active until it spawns). -1 = unknown (accessor unresolved): fail safe, CloseOnClearStep
        // never closes then.
        int Railing()
        {
            if (DropPendingRef == null) return -1;
            int n = 0;
            var stations = aircraft.weaponStations;
            for (int s = 0; stations != null && s < stations.Count; s++)
            {
                var st = stations[s];
                if (st == null || !st.Cargo || st.Weapons == null) continue;
                for (int w = 0; w < st.Weapons.Count; w++)
                {
                    if (!(st.Weapons[w] is UnitCargo hold) || !hold) continue;
                    var u = Cargo035.Leaving(hold);
                    if (DropPendingRef(hold) || (u && u.gameObject.activeSelf)) n++;
                }
            }
            return n;
        }

        static string Id(Unit u) => u ? u.persistentID.ToString() : null;

        // F8 close (Mi26TakeoffHold release why=closed): every live non-fallback clamshell leaf is Closed (Mi26Clamshell.Closed;
        // a detached leaf or a fallback plain BayDoor does not block).
        internal bool ClamshellsClosed()
        {
            if (clamshells == null) return true;
            foreach (var c in clamshells)
                if (c && !c.fallback && !c.Detached && !c.Closed) return false;
            return true;
        }
        internal static bool DropPendingResolved => DropPendingRef != null;

        void LogRamp()
        {
            if (!ramp || rampLost) return;                            // the lost line is logged once by Step
            string state = rampCycle ? RampState(ramp) : "closed";
            bool isOpen = ramp.IsOpen();
            SettledRamp(state, isOpen);
            if (state == lastState && isOpen == lastIsOpen) return;
            string by = inside.Count > 0 && state != "closed" ? "guard" : "native";
            lastState = state; lastIsOpen = isOpen;
            float? toeZ = null;
            if (rampToe) toeZ = CargoContract.Art(aircraft.transform.InverseTransformPoint(rampToe.position)).z;
            // latched = the ramp turned itself off when closed (0.35 has no latch joint).
            CargoLog.Line("MI26_RAMP", "who", CargoContract.Who(aircraft), "unitId", CargoContract.UnitId(aircraft), "state", state, "isOpen", isOpen,
                "angle", RampAngle(ramp), "toeZ", toeZ, "latched", RampLatched(ramp), "detached", RampDetached(ramp), "by", by);
        }

        static float PitchDeg(Transform t) => Mathf.Asin(Mathf.Clamp(t.forward.y, -1f, 1f)) * Mathf.Rad2Deg;   // + nose up

        // F5 (F5-HR request 3, F5-1 / FX-15 option B): the change lines above sample toeZ while the ramp still swings, so
        // case 20 had no settled toe. Once per opening cycle, when the ramp has been "open" >= SettledAfterS with the
        // aircraft at rest (speed < SettledSpeed m/s, radarAlt < SettledRadarAlt m), log ONE MI26_RAMP with settled true:
        //   toeZ            deck-line toe, art Z in the aircraft frame (same quantity as the change lines and G5.ramp_toe)
        //   toeAboveGroundM toe world Y minus the highest non-aircraft StaticsMask hit under the toe (Mi26Hangar filter)
        //   pitchJackDeg    nose-down pitch change since the cycle began (tail jack), null when the cycle began off the
        //                   ground or moving; G5.ramp_toe_hull predicts <= 0.08 deg (tail lift <= 0.011 m), the contract
        //                   limit is tail lift <= 0.02 m = 0.14 deg at the toe arm (F5-M-STATUS requests).
        void SettledRamp(string state, bool isOpen)
        {
            if (state != "opening" && state != "open")
            { openSince = -1f; pitchAtOpening = float.NaN; cycleSeen = false; settledLogged = false; return; }
            bool rest = aircraft.speed < SettledSpeed && aircraft.radarAlt < SettledRadarAlt;
            if (!cycleSeen) { cycleSeen = true; pitchAtOpening = rest ? PitchDeg(aircraft.transform) : float.NaN; }
            if (state != "open") { openSince = -1f; return; }
            if (openSince < 0f) openSince = Time.time;
            float since = Time.time - openSince;
            if (settledLogged || since < SettledAfterS || !rest) return;
            settledLogged = true;
            float? toeZ = null, above = null;
            string ground = null;
            if (rampToe)
            {
                var toe = rampToe.position;
                toeZ = CargoContract.Art(aircraft.transform.InverseTransformPoint(toe)).z;
                float best = float.NegativeInfinity;
                foreach (var hit in Physics.RaycastAll(toe + Vector3.up * GroundProbeUp, Vector3.down, GroundProbeLen,
                             PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore))
                {
                    var c = hit.collider;
                    if (!c || c.GetComponentInParent<Unit>() is Aircraft) continue;
                    if (hit.point.y > best) { best = hit.point.y; ground = c.name; }
                }
                if (!float.IsNegativeInfinity(best)) above = toe.y - best;
            }
            float? jack = float.IsNaN(pitchAtOpening) ? (float?)null : pitchAtOpening - PitchDeg(aircraft.transform);
            CargoLog.Line("MI26_RAMP", "who", CargoContract.Who(aircraft), "unitId", CargoContract.UnitId(aircraft), "state", state,
                "isOpen", isOpen, "angle", RampAngle(ramp), "toeZ", toeZ, "latched", RampLatched(ramp), "detached", RampDetached(ramp),
                "by", "native", "settled", true, "sinceOpenS", since, "toeAboveGroundM", above, "ground", ground,
                "pitchJackDeg", jack, "speed", aircraft.speed, "radarAlt", aircraft.radarAlt);
        }

        void SetSkid(bool retract)
        {
            float target = retract ? CargoContract.SkidRetractDeg : 0f;
            if (skidPivot && !Mathf.Approximately(skidAngle, target))
            {
                // Same rate as the clamshells (contract), about the art pivot axis (aft-up = negative pitch about +X).
                skidAngle = Mathf.MoveTowards(skidAngle, target, CargoContract.ClamOpenRate * Time.fixedDeltaTime);
                var axis = CargoContract.Local(CargoContract.SkidAxis) - CargoContract.Local(Vector3.zero);
                skidPivot.localRotation = skidRest * Quaternion.AngleAxis(skidAngle, axis.normalized);   // +X pitch = aft-up
            }
            bool colliderOn = !retract;
            if (colliderOn != skidColliderOn)
            {
                skidColliderOn = colliderOn;
                if (skidColliders != null) foreach (var c in skidColliders) if (c) c.enabled = colliderOn;
            }
            if (retract != skidRetracted)
            {
                skidRetracted = retract;
                CargoLog.Line("MI26_SKID", "retracted", retract, "collider", colliderOn);
                CargoLog.Line("MI26_GUARD", "who", CargoContract.Who(aircraft), "ownerId", CargoContract.UnitId(aircraft), "ev", "skid", "unit", null, "unitId", null, "rampState", RampState(ramp), "occupied", inside.Count);
            }
        }
    }
}
