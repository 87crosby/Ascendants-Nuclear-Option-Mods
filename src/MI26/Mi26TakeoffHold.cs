using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Mi26
{
    // F8 (RULINGS-F8 F8-2 R2; A:/Mi26-work/diag/F8-DIAG.md plan G1-G5): an AI Mi-26 on the ground after a LAND delivery
    // does not lift off until its ramp is clear and latched, like a real crew.
    // Native (game 0.35): AIHeloTransportState.ChooseTransportMode switches to AIHeloTakeoffState at its next 1 s tick once the
    // hold is empty. The hold counts a unit as gone when it STARTS to slide, so the switch comes while the last unit is still
    // on the ramp, and nothing commands the ramp to close: Mi26CargoGuard tops the 12 s open timer while the box is occupied.
    // Without the hold the AI lifts with the pallet still on the ramp (0.34.6 F7 R2: nose-up, drift, ramp toe x Helipad).
    //  G1 bookkeeping (Mi26LzGuard.LogDelivery, per unit): a delivery with mode land AND transportMode != NavalSupply sets
    //     Mi26CargoGuard.landDeliveryPending; the guard clears it when the ramp latches after an open cycle
    //     (Mi26CargoGuard.Step; the spawn 'closing' state before CargoRamp_OnSpawned is not a cycle). An airdrop delivery
    //     sets it false.
    //  G2 hold: prefix on AIHeloTakeoffState.FixedUpdateState (Mi-26 AI only; EnterState registers the visit). On the first
    //     tick of a visit with a pending land delivery and the ramp present, not lost and not latched, inside the touchdown
    //     band (radarAlt < 2 && speed < 10) the hold starts: brake 1, throttle 0, pitch/roll/yaw 0 (the native landed
    //     state) and the native tick is skipped, so spawnTime stays frozen and the native 30 s eject only counts after the
    //     release.
    //     Release (authoritative order = Decide and the F8 close notes below): ramp lost -> why=lost; latched AND every live
    //     non-fallback clamshell closed -> why=closed; out of the band -> why=airborne; heldS (ramp clock) >= CapS or
    //     simS >= SimCapS -> why=cap (lifts even if the guard is still occupied). One hold per visit; after the release the
    //     visit is native. A visit entry with a pending land delivery and an unlatched ramp that is not held logs holdSkipped.
    //  G3 close on clear (Mi26CargoGuard.CloseOnClearStep): while the AI is held, once no drop is pending and no unit slides
    //     in the hold AND the guard box is empty, continuously for ClearS, the ramp's and the clamshells' open timers are set
    //     to 0, so native closing starts on the next step (CargoRamp.Open). The guard's reopen-if-occupied is unchanged: never
    //     closes on a unit.
    //  G4 cap 30 s of hold: the normal hold is 8.6-11.7 s from take-off entry over the 12 logged 0.34.6 cycles (dwell 1.0-2.6 s
    //     + ClearS + travel 7.9-8.0 s). 0.35 steps the ramp in FixedUpdate, so its travel no longer depends on the frame rate.
    //  G5 log: MI26_AITUNE ev holdStart / holdRelease / holdSkipped / closeOnClear (A:/Mi26-work/f8/runtime/TOKENS.md).
    // Airdrops leave to the combat state and set no pending; naval supply sets no pending (an air drop too). The player never
    // runs AI pilot states and is not registered.
    // F8 close (A:/Mi26-work/f8/close, review gaps):
    //  - release why=closed needs the ramp latched AND every live non-fallback clamshell Closed (they only start closing after
    //    the ramp, about 4 s): the AI lifts with the doors shut, like a real crew;
    //  - 0.35: ramp and hold both run on the physics clock, so heldS counts every hold tick (the 0.34.6 ramp moved once per
    //    rendered frame and needed its own clock), and closed = the CargoRamp component is off (no latch joint exists any
    //    more: LatchedFrom). SimCapS stays as the backstop should heldS ever stop counting;
    //  - a hold ended by an exception logs why=error; an ejection (Aircraft.StartEjectionSequence drops the pilot without
    //    LeaveState) logs why=ejected and frees the visit; dead visits are purged on EnterState;
    //  - while held, the native Takeoff_OnTakeDamage eject (ANY main-part damage while !HasTakenOff) is replaced by the
    //    transport-state criteria it would have had on the ground without the hold (AIHeloTransportState.EjectionCheck:
    //    detached ratio > 0.12 or rotor RPM < 0.1 x max): MI26_AITUNE ev holdDamage;
    //  - landDeliveryPending is cleared on every holdRelease and on a Native decision with the ramp latched (stale pending).
    // F8 final (RULINGS-F8 Review2 runtime ruling (1)-(3), A:/Mi26-work/f8/final):
    //  - drop zone: native AIHeloTransportState.LeaveState deregisters the touchdown drop zone when the state switches to
    //    take-off; the hold keeps the AI on that LZ, so holdStart registers the aircraft's position with the same native call
    //    (aircraft.NetworkHQ.RegisterDropZone: a plain per-peer list, written where the AI pilot states run = the server) and
    //    every EndHold why (and the stale/dead/left/ejected visit paths) deregisters that saved position exactly once;
    //  - held ground eject: every EjectCheckS of hold sim time the transport state's ground criteria (EjectionCheck: speed < 1
    //    && radarAlt < 5, then detached ratio > 0.12 or rotor RPM < 0.1 x max) run on the held aircraft; true -> MI26_AITUNE
    //    holdDamage src periodic and Aircraft.StartEjectionSequence, which ends the hold why=ejected.
    // Known limitation (stated, not changed): on a multiplayer CLIENT the AI Mi-26's ramp keeps native timing (the hold and
    // the close-on-clear run where the pilot state runs = the server; CargoRamp timers are per peer).
    public static class Mi26TakeoffHold
    {
        public const float BandRadarAltM = 2f;      // touchdown band (the native one until 0.34.6)
        public const float BandSpeedMs = 10f;       // AIHeloTransportState.FixedUpdateState (landed: speed < 10)
        public const float CapS = 30f;              // G4
        public const float SimCapS = 60f;           // F8 close: hard backstop of the hold
        public const float ClearS = 0.5f;           // G3 debounce: box empty AND nothing sliding, continuously
        public const float DamageDetachedRatio = 0.12f;   // AIHeloTransportState.EjectionCheck
        public const float DamageRpmFraction = 0.1f;      // AIHeloTransportState.EjectionCheck
        public const string NavalSupply = "NavalSupply";   // AIHeloTransportState.TransportMode.NavalSupply
        public const float EjectCheckS = 5f;               // F8 final: pilot.On5sCheck period of EjectionCheck
        public const float EjectGroundSpeedMs = 1f;        // F8 final: EjectionCheck (speed < 1f && radarAlt < 5f)
        public const float EjectGroundRadarAltM = 5f;      // F8 final: EjectionCheck

        // F10 (RULINGS-F10 item 3, A:/Mi26-work/diag/F10): rotor safety of the hold. Floor = 0.98 x nominal rotor rpm: the 4 clean
        // in-game holds (F8 smoke R2, F9 smoke R2, F9 rest 22 x2) held 1.0312-1.0326 (min 1.0255 in the 8 s before holdStart),
        // F9 rest 29 (rotor in ContainerStack1, condition 0 from t117.5) was 0.9331 at holdStart. Nominal = maxRPM / 1.06
        // (RotorShaft.GetMaxRPM, RotorShaft.cs:281-284). Not RotorShaft.condition: Mi26DamageSystems.SyncRotorMast lowers it on
        // mast damage with a healthy rotor (skeptic), which would skip/release holds in real play.
        public const float RotorRpmFloor = 0.98f;
        public const float MaxRpmPerNominal = 1.06f;   // RotorShaft.cs:283

        public enum Act { Native, Start, Hold, Release, Skip }

        // ------------------------------------------------------------------ pure decision helpers (F8MTests)
        public static bool InBand(float radarAlt, float speed) => radarAlt < BandRadarAltM && speed < BandSpeedMs;

        // G1: does this delivery leave a pending land delivery? (mode land AND transportMode != NavalSupply)
        public static bool PendingFor(bool airdrop, string transportMode) => !airdrop && transportMode != NavalSupply;

        // G2: one decision per tick. holding = a hold of this visit is active; decided = this visit already started, skipped,
        // released or went native. Order while holding: lost, closed (latched AND clamshells closed), airborne, cap (heldS >=
        // CapS, or simS >= SimCapS).
        public static Act Decide(bool holding, bool decided, bool pending, bool rampPresent, bool rampLost, bool latched,
            float radarAlt, float speed, float heldS, out string why, bool clamsClosed = true, float simS = 0f)
        {
            why = null;
            bool lost = !rampPresent || rampLost;
            if (holding)
            {
                if (lost) { why = "lost"; return Act.Release; }
                if (latched && clamsClosed) { why = "closed"; return Act.Release; }
                if (!InBand(radarAlt, speed)) { why = "airborne"; return Act.Release; }
                if (heldS >= CapS || simS >= SimCapS) { why = "cap"; return Act.Release; }
                return Act.Hold;
            }
            if (decided || !pending) return Act.Native;
            if (lost) { why = "lost"; return Act.Skip; }
            if (latched) return Act.Native;
            if (!InBand(radarAlt, speed)) { why = "airborne"; return Act.Skip; }
            return Act.Start;
        }

        // F10: why the rotor ends or forbids a hold (null = rotor fine). strikes = RotorShaft.RotorStrike calls on this visit's
        // shaft while the visit was undecided or held; destroyed = the shaft reference is set but the Unity object is gone;
        // haveRpm false (shaft or maxRPM unresolved) = rpm criterion off, as HeldEjectCheck.
        public static string RotorWhy(int strikes, bool destroyed, bool haveRpm, float rpm, float maxRpm)
        {
            if (strikes > 0) return "rotorStrike";
            if (destroyed) return "rotorRpm";
            if (haveRpm && maxRpm > 0f && rpm < RotorRpmFloor * maxRpm / MaxRpmPerNominal) return "rotorRpm";
            return null;
        }

        // F10: the rotor gate on top of Decide (add-only): a held visit that would keep holding is released, a visit that would
        // start a hold skips it; every other decision is unchanged (a Release keeps its own why).
        public static Act RotorGate(Act act, string rotorWhy, ref string why)
        {
            if (rotorWhy == null) return act;
            if (act == Act.Hold) { why = rotorWhy; return Act.Release; }
            if (act == Act.Start) { why = rotorWhy; return Act.Skip; }
            return act;
        }

        // G3: issue the close this tick? clearS = seconds the box has been empty AND nothing sliding, continuously.
        // railing < 0 = unknown (UnitCargo.serverDropPending unresolved): never close (fail safe: native timing plus the cap).
        public static bool CloseOnClear(bool held, int occupied, int railing, float clearS) =>
            held && occupied == 0 && railing == 0 && clearS >= ClearS;

        // Held take-off damage (F8 close): eject only on the transport-state criteria (AIHeloTransportState.EjectionCheck).
        public static bool HoldDamageEjects(float detachedRatio, bool haveRotor, float rpm, float maxRpm) =>
            detachedRatio > DamageDetachedRatio || (haveRotor && rpm < DamageRpmFraction * maxRpm);

        // F8 final: periodic held ground eject. Due once per EjectCheckS of hold sim time (nextS advances by one period).
        public static bool EjectCheckDue(float simS, ref float nextS)
        {
            if (simS < nextS) return false;
            nextS += EjectCheckS;
            return true;
        }

        // F8 final: the transport state's ground eject criteria (AIHeloTransportState.EjectionCheck) on the held aircraft.
        public static bool PeriodicEjects(float radarAlt, float speed, float detachedRatio, bool haveRotor, float rpm, float maxRpm) =>
            speed < EjectGroundSpeedMs && radarAlt < EjectGroundRadarAltM && HoldDamageEjects(detachedRatio, haveRotor, rpm, maxRpm);

        // F8 final: drop-zone bookkeeping of one visit; true = do the native call now (never twice in a row).
        public static bool ZoneTake(ref bool held) { if (held) return false; held = true; return true; }
        public static bool ZoneFree(ref bool held) { if (!held) return false; held = false; return true; }

        // Is a CargoRamp latched? disabled = !ramp.enabled: CargoRamp turns itself off at spawn and when Closing passes the latch
        // line. Until 0.34.6 a FixedJoint had to follow one step later; 0.35 never makes one, so off = latched on every peer.
        public static bool LatchedFrom(bool disabled) => disabled;

        // Skid clearance after the latch (the TailSkid extends when the ramp latches, Mi26CargoGuard.SetSkid): margin to the
        // bumper contact angle at a nose-up pitch (deg, positive = nose up).
        public static float SkidMarginDeg(float noseUpDeg) => Mi26Constants.Gear.TailStrike.Predicted.BumperDeg - noseUpDeg;

        // ------------------------------------------------------------------ runtime
        // Reflection handles in their own holder: the Mi26TakeoffHold type initializer then only builds the visit map, so the
        // unregistered-visit path of the prefix runs without HarmonyLib (offline test).
        static class Fields
        {
            internal static readonly FieldInfo StAircraft = AccessTools.Field(typeof(PilotBaseState), "aircraft");
            internal static readonly FieldInfo StInputs = AccessTools.Field(typeof(PilotBaseState), "controlInputs");
            internal static readonly FieldInfo StRotor = AccessTools.Field(typeof(AIHeloTakeoffState), "rotorShaft");    // AIHeloTakeoffState.cs:10
            internal static readonly FieldInfo StMaxRpm = AccessTools.Field(typeof(AIHeloTakeoffState), "maxRPM");       // :12
            internal static readonly MethodInfo OnDamage = AccessTools.Method(typeof(AIHeloTakeoffState), "Takeoff_OnTakeDamage"); // :93
            internal static readonly MethodInfo Strike = AccessTools.Method(typeof(RotorShaft), "RotorStrike", new[] { typeof(float) }); // RotorShaft.cs:467 (F10)
        }

        sealed class Visit
        {
            internal Aircraft aircraft;
            internal Mi26CargoGuard guard;
            internal bool decided, holding;
            internal float heldS, simS, lastDamageLog = -10f;
            internal int ticks;
            internal bool zoneHeld;                 // F8 final: this visit registered a drop zone not yet deregistered
            internal FactionHQ zoneHQ;              // the HQ it was registered with (kept: the aircraft may be gone at the end)
            internal GlobalPosition zonePos;        // the registered position (deregistered with the same value)
            internal float nextEjectS = EjectCheckS;   // F8 final: hold sim time of the next periodic ground eject check
            internal int strikes;                   // F10: RotorShaft.RotorStrike calls on this visit's shaft (undecided or held)
        }

        // F8 final (1): register the held aircraft's position as a drop zone (native call as AIHeloTransportState.cs:172).
        static bool TakeZone(Visit v, Aircraft a)
        {
            if (v.zoneHeld) return false;
            var hq = a.NetworkHQ;
            if (hq == null) return false;                                   // no faction HQ (Unity null): nothing to hold
            var pos = a.GlobalPosition();
            hq.RegisterDropZone(pos);
            v.zoneHQ = hq; v.zonePos = pos;
            return ZoneTake(ref v.zoneHeld);
        }

        // F8 final (1): deregister the saved drop zone once (as AIHeloTransportState.cs:714). Reference null check only: a
        // destroyed HQ still holds its managed list, so the call is harmless then. Never throws.
        static bool FreeZone(Visit v)
        {
            if (v == null || !ZoneFree(ref v.zoneHeld)) return false;
            var hq = v.zoneHQ;
            v.zoneHQ = null;
            try { if (!(hq is null)) hq.DeregisterDropZone(v.zonePos); }
            catch (Exception e) { CargoLog.Error("Mi26TakeoffHold.FreeZone", e); }
            return true;
        }
        static readonly Dictionary<AIHeloTakeoffState, Visit> visits = new Dictionary<AIHeloTakeoffState, Visit>();

        // Folded into the lzguard.fields self-test row detail (Mi26LzGuard.SelfTest; row count unchanged, TOKENS s4).
        internal static IEnumerable<string> MissingFields()
        {
            if (Fields.StAircraft == null) yield return "PilotBaseState.aircraft";
            if (Fields.StInputs == null) yield return "PilotBaseState.controlInputs";
            if (Fields.StRotor == null) yield return "AIHeloTakeoffState.rotorShaft";
            if (Fields.StMaxRpm == null) yield return "AIHeloTakeoffState.maxRPM";
            if (Fields.OnDamage == null) yield return "AIHeloTakeoffState.Takeoff_OnTakeDamage";
            if (Fields.Strike == null) yield return "RotorShaft.RotorStrike";
        }

        // Which take-off visits are registered (EnterState): the Mi-26 key only, never the local player or a player-flown aircraft.
        public static bool Registers(string jsonKey, bool localAircraft, bool hasPlayer) =>
            jsonKey == Mi26Constants.Identity.Key && !localAircraft && !hasPlayer;

        static bool IsMi26Ai(Aircraft a) =>
            a && a.definition && Registers(a.definition.jsonKey, GameManager.IsLocalAircraft(a), a.Player != null);

        static void Log(Aircraft a, string ev, params object[] kv)
        {
            var all = new List<object> { "who", CargoContract.Who(a), "unitId", CargoContract.UnitId(a), "ev", ev };
            all.AddRange(kv);
            CargoLog.Line("MI26_AITUNE", all.ToArray());
        }

        // F8 final (3): + field issued (true = the open timers were written; false = BayDoor.openTimer unresolved, logged once).
        internal static void LogCloseOnClear(Aircraft a, float clearS, string rampState, int clamshells, bool issued)
        {
            Log(a, "closeOnClear", "clearS", clearS, "rampState", rampState, "occupied", 0, "railing", 0, "clamshells", clamshells, "issued", issued);
        }

        [HarmonyPatch(typeof(AIHeloTakeoffState), nameof(AIHeloTakeoffState.EnterState))]
        static class TakeoffEntry
        {
            static void Postfix(AIHeloTakeoffState __instance)
            {
                try
                {
                    if (visits.TryGetValue(__instance, out var stale)) FreeZone(stale);   // F8 final: a re-entry never leaks a zone
                    visits.Remove(__instance);
                    PurgeDead();
                    if (Fields.StAircraft == null) { CargoLog.ErrorOnce("Mi26TakeoffHold", "PilotBaseState.aircraft not resolved: take-off hold disabled"); return; }
                    var a = Fields.StAircraft.GetValue(__instance) as Aircraft;
                    if (!IsMi26Ai(a)) return;
                    if (Fields.StInputs == null) { CargoLog.ErrorOnce("Mi26TakeoffHold", "PilotBaseState.controlInputs not resolved: take-off hold disabled"); return; }
                    visits[__instance] = new Visit { aircraft = a, guard = a.GetComponent<Mi26CargoGuard>() };
                }
                catch (Exception e) { CargoLog.Error("Mi26TakeoffHold.TakeoffEntry", e); }
            }
        }

        // Visits whose aircraft is gone (Unity-null) are dropped (one entry per aircraft at most otherwise).
        static void PurgeDead()
        {
            if (visits.Count == 0) return;
            List<AIHeloTakeoffState> dead = null;
            foreach (var kv in visits)
                if (!kv.Value.aircraft) { if (dead == null) dead = new List<AIHeloTakeoffState>(); dead.Add(kv.Key); }
            if (dead != null) foreach (var k in dead) { FreeZone(visits[k]); visits.Remove(k); }   // F8 final: purge frees the zone
        }

        [HarmonyPatch(typeof(AIHeloTakeoffState), nameof(AIHeloTakeoffState.FixedUpdateState))]
        static class TakeoffTick
        {
            // Split so the unregistered path touches no Unity API (offline test: F8MTests hold.nonMi26Untouched).
            static bool Prefix(AIHeloTakeoffState __instance) =>
                !visits.TryGetValue(__instance, out var v) || Tick(__instance, v);   // not a registered Mi-26 AI visit: native

            static bool Tick(AIHeloTakeoffState __instance, Visit v)
            {
                if (v.decided && !v.holding) return true;                       // visit already native (one hold per visit)
                try
                {
                    var a = v.aircraft;
                    if (!a || !a.rb)
                    {
                        if (v.holding) EndHold(v, "lost", false);
                        v.decided = true;
                        return true;
                    }
                    var g = v.guard;
                    var ramp = g ? g.ramp : null;
                    bool present = g && ramp;
                    string rs = present ? Mi26CargoGuard.RampState(ramp) : "lost";
                    bool lost = !present || g.RampLost || rs == "lost";
                    // F9: the latch only matters while holding or on an undecided visit with a pending land delivery (Decide
                    // returns Native for !pending whatever latched is).
                    bool pending = g && g.landDeliveryPending;
                    bool latched = (v.holding || (!v.decided && pending)) && present && !lost && Mi26CargoGuard.RampLatched(ramp);
                    bool clams = !g || g.ClamshellsClosed();
                    var act = Decide(v.holding, v.decided, pending, present, lost, latched, a.radarAlt, a.speed, v.heldS, out string why, clams, v.simS);
                    // F10 (item 3): rotor strike / rpm below the floor -> release at once or never start (same gating as the latch)
                    if (act == Act.Hold || act == Act.Start)
                    {
                        RotorRead(__instance, out bool destroyed, out bool haveRpm, out float rpm, out float max);
                        string rw = RotorWhy(v.strikes, destroyed, haveRpm, rpm, max);
                        var gated = RotorGate(act, rw, ref why);
                        if (gated != act)
                            Log(a, "holdRotor", "why", rw, "act", gated == Act.Release ? "release" : "skip", "strikes", v.strikes, "destroyed", destroyed,
                                "haveRpm", haveRpm, "rpm", rpm, "maxRpm", max, "floorRpm", max > 0f ? RotorRpmFloor * max / MaxRpmPerNominal : 0f,
                                "heldS", v.heldS, "radarAlt", a.radarAlt);
                        act = gated;
                    }
                    switch (act)
                    {
                        case Act.Native:
                            v.decided = true;
                            if (pending && latched && g) g.landDeliveryPending = false;   // F8 close: stale pending (ramp never opened)
                            return true;
                        case Act.Skip:
                            v.decided = true;
                            Log(a, "holdSkipped", "why", why, "radarAlt", a.radarAlt, "speed", a.speed, "rampState", rs,
                                "occupied", g ? g.OccupiedCount : 0, "pending", pending);
                            return true;
                        case Act.Release:
                            EndHold(v, why, true);
                            return true;
                        case Act.Start:
                            v.decided = true; v.holding = true; v.heldS = 0f; v.simS = 0f; v.ticks = 0;
                            v.nextEjectS = EjectCheckS;
                            bool zone = TakeZone(v, a);                                 // F8 final (1)
                            Log(a, "holdStart", "radarAlt", a.radarAlt, "speed", a.speed, "rampState", rs, "occupied", g.OccupiedCount,
                                "pending", pending, "transport", g.pendingTransport, "capS", CapS, "simCapS", SimCapS,
                                "dropZone", zone, "ejectCheckS", EjectCheckS);
                            break;
                    }
                    var ci = Fields.StInputs.GetValue(__instance) as ControlInputs;
                    if (ci == null) { EndHold(v, "noInputs", true); return true; }        // defensive (set in EnterState)
                    ci.brake = 1f;                                              // the native landed state (AIHeloTransportState)
                    ci.throttle = 0f;
                    ci.pitch = 0f;
                    ci.yaw = 0f;
                    ci.roll = 0f;
                    v.simS += Time.fixedDeltaTime;
                    v.heldS += Time.fixedDeltaTime;                             // the ramp steps in FixedUpdate too
                    v.ticks++;
                    g.heldAt = Time.fixedTime;
                    // F8 final (2): the transport state's 5 s ground eject on hold sim time; an eject ends the hold (EjectEnd,
                    // why=ejected) and this tick still skips the native code (as the native take-off eject returns, :56).
                    if (EjectCheckDue(v.simS, ref v.nextEjectS)) HeldEjectCheck(__instance, v);
                    return false;                                               // native tick skipped: spawnTime frozen (:52)
                }
                catch (Exception e)
                {
                    CargoLog.Error("Mi26TakeoffHold.TakeoffTick", e);
                    try { EndHold(v, "error", true); }
                    catch (Exception) { v.decided = true; v.holding = false; if (v.guard) v.guard.heldAt = -1f; FreeZone(v); }
                    return true;
                }
            }
        }

        static void EndHold(Visit v, string why, bool log)
        {
            bool was = v.holding;
            v.holding = false; v.decided = true;
            bool freed = FreeZone(v);                                           // F8 final (1): every EndHold why frees the zone
            var g = v.guard;
            if (g) { g.heldAt = -1f; if (was) g.landDeliveryPending = false; }   // F8 close: no stale pending after a hold
            if (!was || !log || !v.aircraft) return;
            var a = v.aircraft;
            var ramp = g ? g.ramp : null;
            Log(a, "holdRelease", "why", why, "heldS", v.heldS, "rampState", g && ramp ? Mi26CargoGuard.RampState(ramp) : "lost",
                "occupied", g ? g.OccupiedCount : 0, "radarAlt", a.radarAlt, "speed", a.speed,
                "latched", g && Mi26CargoGuard.RampLatched(ramp),
                "clamsClosed", g ? g.ClamshellsClosed() : (bool?)null, "simS", v.simS, "ticks", v.ticks,
                "capClock", why == "cap" ? (v.heldS >= CapS ? "ramp" : "sim") : null, "dropZoneFreed", freed);
        }

        // F8 final (2): periodic held ground eject (AIHeloTransportState.EjectionCheck :673-705 criteria, helpers above). Rotor
        // and max RPM come from this take-off state (its first RotorShaft in partLookup, AIHeloTakeoffState.cs:32-40; the transport
        // state uses heloControlsFilter.GetRotorShaft(), AIHeloTransportState.cs:262; for the Mi-26 both are the single mast
        // RotorShaft, Airframe.cs:486); unknown rotor or max = rpm criterion off.
        static void HeldEjectCheck(AIHeloTakeoffState st, Visit v)
        {
            var a = v.aircraft;
            if (!a || a.partDamageTracker == null) return;
            float ratio = a.partDamageTracker.GetDetachedRatio();
            var shaft = Fields.StRotor != null ? Fields.StRotor.GetValue(st) as RotorShaft : null;
            float max = 0f;
            bool haveRotor = shaft != null && MaxRpm(st, out max);         // F9: no direct unboxing (unknown max = rpm criterion off)
            float rpm = haveRotor ? shaft.GetRPM() : 0f;
            if (!PeriodicEjects(a.radarAlt, a.speed, ratio, haveRotor, rpm, max)) return;
            Log(a, "holdDamage", "eject", true, "detachedRatio", ratio, "rpm", rpm, "maxRpm", max, "haveRotor", haveRotor, "heldS", v.heldS, "src", "periodic");
            a.StartEjectionSequence();                                          // as AIHeloTransportState.cs:704; EjectEnd ends the hold
        }

        // F9 (audit, RULINGS-F9 item 3): AIHeloTakeoffState.maxRPM (AIHeloTakeoffState.cs:12, private float) read without a
        // direct unboxing cast: G4 resolves the name, not the type. Not a float (or unresolved) = unknown (max 0, false).
        static bool MaxRpm(AIHeloTakeoffState st, out float max)
        {
            max = 0f;
            if (Fields.StMaxRpm == null || !(Fields.StMaxRpm.GetValue(st) is float m)) return false;
            max = m;
            return true;
        }

        // F10: the take-off state's rotor (AIHeloTakeoffState.rotorShaft, :10; set in EnterState from partLookup, :32-40). A set
        // reference whose Unity object is gone = destroyed (never a stale GetRPM read); unresolved field / unset reference / unknown
        // maxRPM = haveRpm false (rpm criterion off).
        static void RotorRead(AIHeloTakeoffState st, out bool destroyed, out bool haveRpm, out float rpm, out float max)
        {
            destroyed = false; haveRpm = false; rpm = 0f; max = 0f;
            var shaft = Fields.StRotor != null ? Fields.StRotor.GetValue(st) as RotorShaft : null;
            if (shaft is null) return;
            if (!shaft) { destroyed = true; return; }
            if (!MaxRpm(st, out max)) return;
            rpm = shaft.GetRPM();
            haveRpm = true;
        }

        // F10 (item 3): count native rotor strikes (SwashRotor.CheckCollisions -> RotorShaft.RotorStrike, SwashRotor.cs:452-466)
        // on the shaft of every undecided or held Mi-26 AI take-off visit. The shaft is matched by reference with the state's
        // rotorShaft field: no hierarchy lookup (parts are unparented in complex physics, F9 lesson). Empty map = return at once.
        // Prepare() = false skips the patch if the method is gone (the lzguard.fields self-test row then names it).
        [HarmonyPatch]
        static class RotorStrikeCount
        {
            static bool Prepare() => Fields.Strike != null;
            static MethodBase TargetMethod() => Fields.Strike;

            static void Postfix(RotorShaft __instance)
            {
                if (visits.Count == 0 || Fields.StRotor == null) return;
                try
                {
                    foreach (var kv in visits)
                    {
                        var v = kv.Value;
                        if (v.decided && !v.holding) continue;
                        if (ReferenceEquals(Fields.StRotor.GetValue(kv.Key), __instance)) v.strikes++;
                    }
                }
                catch (Exception e) { CargoLog.Error("Mi26TakeoffHold.RotorStrikeCount", e); }
            }
        }

        // The pilot left the take-off state while a hold was active (native ejection or an external switch): end the hold
        // (why=leftState) so the guard stops its close-on-clear and the QA readers see the end of the hold.
        [HarmonyPatch(typeof(AIHeloTakeoffState), nameof(AIHeloTakeoffState.LeaveState))]
        static class TakeoffLeave
        {
            static void Postfix(AIHeloTakeoffState __instance)
            {
                try
                {
                    if (!visits.TryGetValue(__instance, out var v)) return;
                    visits.Remove(__instance);
                    if (v.holding) EndHold(v, "leftState", true);
                    FreeZone(v);                                                // F8 final: no-op unless still held (idempotent)
                }
                catch (Exception e) { CargoLog.Error("Mi26TakeoffHold.TakeoffLeave", e); }
            }
        }

        // F8 close: an ejection drops the pilot from the JobManager tick without LeaveState (Pilot.cs:441-444): end any hold of
        // that aircraft (why=ejected) and free its visits. Cheap for every other aircraft (empty map = return).
        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
        static class EjectEnd
        {
            static void Postfix(Aircraft __instance)
            {
                if (visits.Count == 0) return;
                try
                {
                    List<AIHeloTakeoffState> gone = null;
                    foreach (var kv in visits)
                        if (ReferenceEquals(kv.Value.aircraft, __instance)) { if (gone == null) gone = new List<AIHeloTakeoffState>(); gone.Add(kv.Key); }
                    if (gone == null) return;
                    foreach (var k in gone)
                    {
                        var v = visits[k];
                        visits.Remove(k);
                        if (v.holding) EndHold(v, "ejected", true);
                        FreeZone(v);                                            // F8 final: no-op unless still held (idempotent)
                    }
                }
                catch (Exception e) { CargoLog.Error("Mi26TakeoffHold.EjectEnd", e); }
            }
        }

        // F8 close: while THIS visit is held, the native any-damage eject (AIHeloTakeoffState.cs:93-100) runs only on the
        // transport-state criteria (HoldDamageEjects). Prepare() = false skips the patch if the private method is gone (the
        // lzguard.fields self-test row then names it); unknown inputs fail towards the native eject.
        [HarmonyPatch]
        static class TakeoffDamage
        {
            static bool Prepare() => Fields.OnDamage != null;
            static MethodBase TargetMethod() => Fields.OnDamage;

            static bool Prefix(AIHeloTakeoffState __instance)
            {
                if (!visits.TryGetValue(__instance, out var v) || !v.holding) return true;
                try
                {
                    var a = v.aircraft;
                    if (!a || a.partDamageTracker == null) return true;
                    float ratio = a.partDamageTracker.GetDetachedRatio();
                    var shaft = Fields.StRotor != null ? Fields.StRotor.GetValue(__instance) as RotorShaft : null;
                    float max = 0f;
                    bool haveRotor = shaft != null && MaxRpm(__instance, out max);   // F9: no direct unboxing
                    float rpm = haveRotor ? shaft.GetRPM() : 0f;
                    bool eject = HoldDamageEjects(ratio, haveRotor, rpm, max);
                    if (eject || Time.time - v.lastDamageLog >= 1f)
                    {
                        v.lastDamageLog = Time.time;
                        Log(a, "holdDamage", "eject", eject, "detachedRatio", ratio, "rpm", rpm, "maxRpm", max, "haveRotor", haveRotor, "heldS", v.heldS);
                    }
                    return eject;                                               // true: native handler ejects (EjectEnd ends the hold)
                }
                catch (Exception e) { CargoLog.Error("Mi26TakeoffHold.TakeoffDamage", e); return true; }
            }
        }
    }
}
