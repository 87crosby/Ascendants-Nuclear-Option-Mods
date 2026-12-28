using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using E = Mi26.Mi26Constants.Envelope;
using T = Mi26.Mi26Constants.Ai.Tuning;

namespace Mi26
{
    // Game 0.35 (the .cs:line numbers in the items below are those of 0.34.6, where the tuning was found and flown). What changed:
    //  - AutoAim: argument toDestination; collective slew 0.5/s; bank gain 0.1 per degree instead of 0.05 (the turn lever of
    //    item 5 therefore works with half the angle, TurnClampRt); the terrain test is TerrainWarningSystem.Urgency, which grows
    //    with every 0.5 s check that still sees the ground and is only fresh while followTerrain && distance > 500 m. Items 1 and 6
    //    count it from TerrainUrgent up = two checks in a row (one alone also happens in level flight a little below the hold).
    //  - AIHeloTransportState: auto-hover from 500 m (was 300 m) with Hover(destination, -100, ..): native lets the aircraft sink
    //    at 2.7 m/s from there and has no height profile any more. Items 3 and 9 keep theirs: the target height is now the
    //    mod's own (height), handed to Autopilot.Hover while the transport tick of a Mi-26 runs: 20 m until the touchdown point is
    //    accepted (Mi26LzGuard.Unproven) and within 20 m, then down at 2 m/s with the holds of items 3 and 9.
    //  - Item 8 (a): native clears auto-hover itself beyond 500 m, but only once per second and not in the modes that drop from
    //    the air (RepairVehicle, NavalSupply) or before a supply flight has fixed its point.
    // F2 lane E3 (RULINGS-F2 F2-5): Mi-26-only tuning of the native AI approach and hover-down. Each piece answers one
    // cause found in the replica (Source/Tools/replica_ai_landing.py, records A:/Mi26-work/f2/e3/*.json) and is modelled
    // there with the same equations (NativeHeloAI.autoaim / fly, tuning keys in brackets):
    //  1. Collective cap vs speed in AutopilotHelo.AutoAim (AutopilotHelo.cs:94-214) [collCapV0/collCapV1/collCapMin]:
    //     native num7 = clamp01(0.5 + dist/1000 - V/50) (:180) pins the collective at 1.0 on any leg longer than 500 + 20 V m,
    //     so the AI accelerates to 60-75 m/s (130 m/s and an inverted departure on a long leg, replica cruise.py); a hard
    //     reversal there (the delivery tasking turn,
    //     :148 RotateTowards + :177 bank target up to atan(2) = 63 deg) runs out of cyclic pitch authority and zooms or
    //     departs (replica rollprobe: 49.6 t, 70 m/s, collective 1.0 -> nose up 52 deg with full nose-down cyclic; B1 smoke
    //     AI on design.3 showed the same signature in game, diag/airstart-ai.md F5).
    //     cap = 1 - (1 - CollCapMin) * clamp01((V - CollCapV0) / (CollCapV1 - CollCapV0)); not applied while terrain
    //     avoidance is active (terrainAvoidanceUrgency > 0, :149-151,:184). AutoAim ends with aircraft.FilterInputs() (:213),
    //     which filters controlInputs IN PLACE (Aircraft.cs:1607-1618, HeloControlsFilter.cs:78-91; E1's Mi26Envelope is a
    //     prefix there), so this postfix sets the value the rotor reads this physics step and the native slew (:190) starts
    //     from it next step; the replica applies it at the same point (after its filter). Both caps are min(): E1's AI
    //     governor (envelope.aiCollective*, from 66 m/s) and this one (from 40 m/s) compose without conflict.
    //  2. Sink limiter in the same postfix [sinkLimitMs/sinkLimitAglM]: native a3 (:181) asks for a sink of up to
    //     (0.4 - 0.05 e)/0.2 m/s when the AI is e m above its hold height (collective 0 for seconds); below SinkLimitAglM
    //     and faster than SinkLimitMs the collective rises at the native slew (1/s, :190) instead, but never above the
    //     envelope's AI collective ceiling at this speed (EnvelopeAiCap = Mi26Envelope.Shape's min(capC(V), AI governor);
    //     RULINGS-F3 F3-7: the limiter must not undo the envelope, which is applied inside FilterInputs before this
    //     postfix). Without it the AI at
    //     47-56 t cannot arrest the sink after a zoom (no OGE hover margin, RULINGS-F2 F2-1) and hits the ground.
    //     Floor [floorAglM]: AutoAim flies the approach only while the touchdown point is >= 300 m away (:601,:614) at a
    //     9 m hold (:555); at ~40 m/s the blend (:183) swings the collective 0.1-0.7 and a heavy Mi-26 sinks into the
    //     ground short of the LZ, where the radarAlt < 2 cut (:627-633) lands it (replica: 47.35 t, 123-134 m short at
    //     35-40 m/s). Below FloorAglM with any sink the collective also rises at the native slew.
    //  3. Hover-down gate in AIHeloTransportState.FixedUpdateState (:601-611) [descentGateM/descentGateVh/descentGateMaxS]:
    //     native targetHeight starts falling 2 m/s as soon as the touchdown point is within 20 m (:609) while the
    //     Autopilot.Hover position loop (Autopilot.cs:267-269, 6 s velocity lead) still converges with a ~5 s time
    //     constant, so the Mi-26 touched down 4.3-6.9 m off (rule <= 4.0 m). The prefix holds targetHeight (cancels the
    //     -2 m/s step) while the horizontal error > DescentGateM or the horizontal speed > DescentGateVh, for at most
    //     DescentGateMaxS of cumulative hold per approach (reset when the error exceeds 20 m again; after that the native
    //     descent resumes, so a delivery is never blocked).
    // Applied by Plugin.cs:64 harmony.PatchAll(typeof(Plugin).Assembly) like Mi26LzGuard. Every patch returns at once for
    // any aircraft whose definition.jsonKey is not the Mi-26 key. Values: the contract airframe.json ai.tuning (design.7,
    // RULINGS-F3 F3-7) through gen_constants (Mi26Constants.Ai.Tuning); the replica's replica_ai_landing.TUNING equals the
    // contract (test_replica_ai_landing.py, keys in brackets above). Exception: the item-9 literals TransportHoverM / GateApproachM
    // (native values) and GateReholdMinAglM (RULINGS-F7 STOP-1 A) are runtime literals, not yet in ai.tuning (lane DELTA request).
    //  4. Native tail-rotor-failure set-down (AutopilotHelo.cs:116-137: throttle 0 + brake 1 and an early return at
    //     :125-130 / :131-136) is left fully native: the prefix reads tailRotorFailure (the value that branch tests) and
    //     the postfix then does nothing, so the sink/floor rules cannot raise the collective against the set-down.
    //     Not keyed on controlInputs.brake: the helo AI states set brake = 1 and never clear it (AIHeloTakeoffState.cs:53,
    //     AIHeloLandingState.cs:181, AIHeloTransportState.cs:629), so brake == 1 is the normal in-flight value.
    // F4 lane A (RULINGS-F4, design.8 ai.tuning; replica mirror replica_ai_landing.turn_clamp / NativeHeloAI.autoaim):
    //  5. F4-3 turn lever [turnClampDeg/turnClampV0Ms/turnClampFadeMs] (lane T, A:/Mi26-work/f3/t/proto_turn.py): the AutoAim
    //     prefix rotates the `destination` argument (AutopilotHelo.cs:94; read at :114 vector, :138-140 magnitude / vector3,
    //     :148 RotateTowards(current, vector3, 0.8), :161-163 tiltPID) to at most lim deg off the horizontal velocity heading
    //     (same horizontal distance and height), lim = 180 - (180 - turnClampDeg) min((Vh - turnClampV0Ms) / turnClampFadeMs, 1)
    //     above turnClampV0Ms, so the native bank target atan(clamp(-0.05 num6, -2, 2)) (:174-178, up to 63 deg) sees at most
    //     turnClampDeg (case-28 post-arrival turn-back at ~87 m/s, F3R-3). Below turnClampV0Ms nothing changes. The VRS
    //     override (:109-112) still replaces it, as it replaces the native destination.
    //  6. F4-5 terrain yield [terrainYield/terrainYieldRiseM/terrainYieldAglM/terrainYieldMinMs]: while the native terrain
    //     avoidance is active (terrainAvoidanceUrgency > 0, :149-151, its +0.5 urgency collective demand :184), or the ground
    //     rises more than terrainYieldRiseM from under the aircraft to the native terrain waypoint (:151; TerrainRise from
    //     waypointDelta.y :157), or above terrainYieldMinMs the AI is below terrainYieldAglM and sinking, the postfix
    //     restores the native collective that entered FilterInputs (captured by FilterCaptureFirst, before Mi26Envelope's
    //     prefix; it rises at the native 1/s slew, :190) up to the shared player/AI cap (Mi26Envelope.SharedPathCollectiveCap,
    //     captured by FilterCaptureLast with the inputs Shape used): the AI governor (envelope.aiCollective*) and item 1's
    //     AI speed cap yield, a shared-path cap never does (F4-8). The turn lever acts only below turnClampMaxAglM.
    //     F4 review fixer [terrainYieldMaxAboveWpM]: the ground-rise trigger acts only while the AI is less than
    //     terrainYieldMaxAboveWpM above the native terrain waypoint (-waypointDelta.y, :157). design.8 fired it at any height, so
    //     over hills it restored the native long-leg collective 300-1,600 m above the ground (B1 turn-back UPSET, light-AI orbit).
    //  7. F4-8: the sink limiter is capped by EnvelopeAiCap = min(SharedPathCollectiveCap, AI governor). If a capture is
    //     missing this step (no HeloControlsFilter.Filter call inside AutoAim) neither the yield nor the sink limiter raises
    //     the collective (fail-safe).
    // F5 lane A (RULINGS-F5 F5-6, FX-21; replica mirror replica_ai_landing.fly / fly_landing [autoHoverRelease]):
    //  8. Auto-hover release. Native auto-hover (ControlsFilter.AutoHover.Active: SetAutoHover ControlsFilter.cs:896-907, Set
    //     :418-421, IsAutoHoverEnabled :909-912) is switched on by AIHeloTransportState only for the hover-in below 300 m
    //     (AIHeloTransportState.cs:601-607) and is cleared in this chain only by AIHeloTakeoffState.LeaveState (:102-107). On the
    //     first tick after a re-entry the transport state picks its branch on the STALE destination of its previous visit
    //     (:549-551 run before SearchForLandingSpot :567 / :568 refresh it): after a land delivery and take-off the AI is ~13 m
    //     from the old LZ, so :603-607 switch auto-hover on and every later AutoAim leg (:612-615) and the AIHeloLandingState
    //     transit inherit it. AIHeloLandingState flies Autopilot.Hover(approach point, targetHeight 45) whenever auto-hover is on
    //     (AIHeloLandingState.cs:188-193) instead of AutoAim(..., followTerrain = magnitude > 200) (:194-197); Hover holds
    //     destination.y + altitudeHold above SEA LEVEL with no terrain term (Autopilot.cs:262-263,276) at the AutoHover speed
    //     (ControlsFilter.cs:394-405). fixpass-F4-ee5cf710 case 22: 60.0 m MSL (Maris helipad 15.3 + 45) at 16 m/s over ground
    //     rising to 58-61 m: nose, NoseBay and Radome torn off at t 317. The stock SAH-46 does the same in that state (replica,
    //     A:/Mi26-work/f5/a). Mi-26 native AI only:
    //     (a) AIHeloTransportState.FixedUpdateState postfix: while the pilot is still in this state, airborne (radarAlt >= 2,
    //         :627) and the branch the next tick takes is an AutoAim one (airdrop :583-600, or the refreshed destination >= 300 m
    //         :601,:612-615), a set auto-hover is cleared. The state sets flight assist itself every tick (:566).
    //     (b) AIHeloLandingState.FixedUpdateState prefix: before the approach point is reached (reachedApproachPoint false,
    //         :109-121; the native state switches auto-hover on only after it, inside 200 m of the landing point :129-133) and
    //         airborne (radarAlt >= 0.2, :179) a set auto-hover is cleared, so the native AutoAim branch (:194-197) flies the
    //         transit at targetHeight 45 above the terrain (followTerrain), as every AI without a stale auto-hover does
    //         (fixpass case 23 landed at the base on it). From the approach point on the state is fully native.
    // F7 (RULINGS-F7 STOP-1 option A, F7-DIAG case 22; replica mirror replica_ai_landing.GATE_F7 / fly(gate_f7=...)):
    //  9. Hover-down gate on a RE-ENTRY and its hysteresis. After a land delivery the native AI takes off (AIHeloTakeoffState),
    //     re-tasks through AIHeloCombatState and re-enters AIHeloTransportState ~13-17 m from the same touchdown point
    //     (multi-pallet / multi-requester re-delivery, 2 km LZ commit AIHeloTransportState.cs:108-114). EnterState (:245-274)
    //     never resets targetHeight and :609 resets it only beyond 20 m, so the hover-down resumed from the STALE value of the
    //     previous landing (F6 22: -12.27 / 1.23 / 3.40 m) and item 3 kept "holding" that stale value with a spent budget: the AI
    //     descended straight and touched down 5.9 m off (d4). (a) AIHeloTransportState.EnterState postfix marks the visit; on its
    //     first FixedUpdateState tick the gate budget and hold state are reset and, inside 20 m, a stale targetHeight is raised to
    //     max(targetHeight, radarAlt, height above the destination) (ReentryTargetHeight), so the AI holds its height while
    //     Autopilot.Hover re-centres and the item-3 hover-down then runs as on a first approach. targetHeight is in the Hover
    //     frame (Autopilot.cs:260-262 holds destination.y + altitudeHold), radarAlt is ground distance - spawnOffset.y
    //     (Aircraft.cs:1429-1432, 3 m): raising only to radarAlt commanded a ~3 m drop at the re-entry (F7 close, review M1).
    //     (b) Hysteresis: no new hold after a release in the same approach, and no new hold below GateReholdMinAglM (6 m AGL)
    //     (StartHold), checked on the radarAlt AND on the height the hold would pin (targetHeight - spawnOffset.y): in a 2 m/s
    //     descent the native target lags ~3 m below the aircraft, so a hold started at radarAlt 6-8 m would settle at 3-5 m
    //     (F7 close, review M2). F6 22 d5: a re-hold at radarAlt 5.89 m (error 2.0019 m, tgtH 5.33) pinned the AI at radarAlt
    //     3 m for 36 s until the 60 s cap. A hold that started above 6 m continues as before.
    //     First approaches are unchanged: they enter beyond 20 m (the reset is a no-op there) and their only post-release hold
    //     was one tick at touchdown (radarAlt <= 0.32 m, vh > 1, F6 22/R2) inside the native radarAlt < 2 cut (:627-633:
    //     collective 0), which (b) now skips (logged once as gateNoRehold).
    public static class Mi26AiTuning
    {
        public const float CollCapV0 = T.CollCapV0, CollCapV1 = T.CollCapV1, CollCapMin = T.CollCapMin;
        public const float SinkLimitMs = T.SinkLimitMs, SinkLimitAglM = T.SinkLimitAglM, FloorAglM = T.FloorAglM;
        public const float DescentGateM = T.DescentGateM, DescentGateVh = T.DescentGateVh, DescentGateMaxS = T.DescentGateMaxS;
        public const float TurnClampDeg = T.TurnClampDeg, TurnClampV0Ms = T.TurnClampV0Ms, TurnClampFadeMs = T.TurnClampFadeMs;
        public const float TurnClampMaxAglM = T.TurnClampMaxAglM;
        static readonly float TerrainYield = T.TerrainYield;                           // static copy: no constant-condition warning
        public const float TerrainYieldRiseM = T.TerrainYieldRiseM, TerrainYieldAglM = T.TerrainYieldAglM;
        public const float TerrainYieldMinMs = T.TerrainYieldMinMs;
        public const float TerrainYieldMaxAboveWpM = T.TerrainYieldMaxAboveWpM;
        static readonly float AutoHoverRelease = T.AutoHoverRelease;                   // static copy: no constant-condition warning
        public const float TransportHoverM = 500f;                                       // AIHeloTransportState.ManageLanding (native)
        public const float GateApproachM = 20f, HoverHeightM = 20f, DescentMs = 2f, LowestM = -100f;   // the 0.34 hover-down; -100 = native 0.35
        public const float TerrainMinDistM = 500f, TerrainUrgent = 1f;                   // AutopilotHelo.AutoAim: terrain check beyond 500 m
        const float TurnClampRt = TurnClampDeg * .05f / .1f;                             // same bank limit with the 0.35 bank gain
        public const float GateReholdMinAglM = 6f;                                       // F7 item 9 (b), RULINGS-F7 STOP-1 A

        static readonly FieldInfo ApInputs = AccessTools.Field(typeof(Autopilot), "controlInputs");
        static readonly FieldInfo ApTailRotorFailure = AccessTools.Field(typeof(AutopilotHelo), "tailRotorFailure");   // AutopilotHelo.cs:16
        static readonly FieldInfo ApWaypointDelta = AccessTools.Field(typeof(Autopilot), "waypointDelta");            // Autopilot.cs:164, set :157
        static readonly FieldInfo StAircraft = AccessTools.Field(typeof(PilotBaseState), "aircraft");
        static readonly FieldInfo StDestination = AccessTools.Field(typeof(PilotBaseState), "destination");
        static readonly FieldInfo StAirdrop = AccessTools.Field(typeof(AIHeloTransportState), "airdrop");
        static readonly FieldInfo StMode = AccessTools.Field(typeof(AIHeloTransportState), "transportMode");
        static readonly FieldInfo StReachedApproach = AccessTools.Field(typeof(AIHeloLandingState), "reachedApproachPoint");   // AIHeloLandingState.cs:39
        static readonly Dictionary<AIHeloTransportState, float> height = new Dictionary<AIHeloTransportState, float>();   // target height, Hover frame
        static Aircraft hoverAircraft;                  // the Mi-26 whose transport tick runs now, and what its Hover gets
        static float hoverHeight;
        static readonly Dictionary<AIHeloTransportState, float> held = new Dictionary<AIHeloTransportState, float>();
        static readonly Dictionary<int, float> lastLog = new Dictionary<int, float>();
        static readonly HashSet<AIHeloTransportState> holding = new HashSet<AIHeloTransportState>();
        static readonly HashSet<AIHeloTransportState> entered = new HashSet<AIHeloTransportState>();      // F7 item 9 (a)
        static readonly HashSet<AIHeloTransportState> released = new HashSet<AIHeloTransportState>();     // F7 item 9 (b)
        static readonly HashSet<AIHeloTransportState> noReholdLogged = new HashSet<AIHeloTransportState>();
        // F4-5 / F4-8 capture: set by the AutoAim prefix for the Mi-26 whose AutoAim is running (Unity main thread), read by
        // the two HeloControlsFilter.Filter prefixes that run inside its aircraft.FilterInputs() (:213), cleared by the postfix.
        static ControlInputs capInputs;
        static Aircraft capAircraft;
        static float capNative = float.NaN, capShared = float.NaN;

        internal static IEnumerable<string> MissingFields()
        {
            if (ApInputs == null) yield return "Autopilot.controlInputs";
            if (ApTailRotorFailure == null) yield return "AutopilotHelo.tailRotorFailure";
            if (ApWaypointDelta == null) yield return "Autopilot.waypointDelta";
            if (StAircraft == null) yield return "PilotBaseState.aircraft";
            if (StDestination == null) yield return "PilotBaseState.destination";
            if (StAirdrop == null) yield return "AIHeloTransportState.airdrop";
            if (StMode == null) yield return "AIHeloTransportState.transportMode";
            if (StReachedApproach == null) yield return "AIHeloLandingState.reachedApproachPoint";
        }

        // For a self-test row (L5a wiring): "aituning.fields".
        public static void SelfTest(Action<string, bool, string> check)
        {
            var miss = new List<string>(MissingFields());
            check("aituning.fields", miss.Count == 0, miss.Count == 0 ? "all resolved" : string.Join(",", miss));
        }

        static bool IsMi26(Aircraft a) => a && a.definition && a.definition.jsonKey == CargoContract.Key;

        // Pure functions (same equations as replica_ai_landing.NativeHeloAI.autoaim).
        public static float CollectiveCap(float speed) =>
            1f - (1f - CollCapMin) * Mathf.Clamp01((speed - CollCapV0) / (CollCapV1 - CollCapV0));

        // The envelope's AI governor (Mi26Envelope.Shape with ai = true): max(1 - aiCollectiveCutPerMs (V - aiCollectiveOnsetMs),
        // aiCollectiveFloor). Replica: replica_ai_landing.ai_governor.
        public static float AiGovernor(float speed) =>
            Mathf.Max(1f - E.AiCollectiveCutPerMs * Mathf.Max(speed - E.AiCollectiveOnsetMs, 0f), E.AiCollectiveFloor);

        // F3-7 / F4-8: the envelope's collective ceiling for the native AI = min(the shared player/AI cap Shape applied this
        // step (Mi26Envelope.SharedPathCollectiveCap: CollectiveCap, NoseUpCollectiveCap, the F4-7 protection), AI governor);
        // 1 with the envelope off. Replica mirror: replica_ai_landing.env_ai_collective_cap(env, speed, sharedCap).
        static readonly bool EnvelopeOn = E.Enabled;                                 // static copy: no constant-condition warning
        public static float EnvelopeAiCap(float speed, float sharedCap)
        {
            if (!EnvelopeOn) return 1f;
            return Mathf.Min(sharedCap, AiGovernor(speed));
        }

        // filtered = controlInputs.throttle after FilterInputs (envelope + autoHover), nativePre = the native collective that
        // entered FilterInputs (after the :190 slew), previous = the value before AutoAim, sharedCap = the shared-path cap
        // (NaN = not captured this step: no raise at all).
        // Ground rise from under the aircraft to the native terrain waypoint (replica terrain_rise): waypoint = terrain ahead
        // + 1 + altitudeHold (Autopilot.TerrainWaypoint), smoothed over 1 s; ground here = position.y - radarAlt - spawnOffset.y
        // (CheckRadarAlt); climb = waypointDelta.y. A raised hold (airdrop 200 m) is not a rise. The avoidance vector that 0.35
        // adds to the waypoint stays in: it only grows while the terrain check fires.
        public static float TerrainRise(float climb, float altitudeHold, float radarAlt, float spawnOffsetY) =>
            climb - 1f - altitudeHold + radarAlt + spawnOffsetY;

        // AutoAim's terrain urgency as items 1 and 6 use it: 0 when this call did not check the terrain (stale value).
        public static float Urgent(float urgency, bool followTerrain, float dist) =>
            followTerrain && dist > TerrainMinDistM && urgency >= TerrainUrgent ? urgency : 0f;

        // F4-5 trigger (replica terrain_yield_active): terrain avoidance active (:149-151), or the ground rises more than
        // TerrainYieldRiseM to the terrain waypoint while the AI is less than TerrainYieldMaxAboveWpM above that waypoint
        // (climb = waypointDelta.y, :157), or above TerrainYieldMinMs below TerrainYieldAglM radar altitude and sinking (at
        // speed the native AI holds height by pitch only, :180-183).
        public static bool TerrainYieldActive(float urgency, float radarAlt, float vy, float speed, float rise, float climb)
        {
            if (TerrainYield <= 0f) return false;
            if (urgency > 0f) return true;
            if (rise > TerrainYieldRiseM && -climb < TerrainYieldMaxAboveWpM) return true;
            return speed > TerrainYieldMinMs && radarAlt < TerrainYieldAglM && vy < 0f;
        }

        public static float Collective(float filtered, float nativePre, float previous, float speed, float vy, float radarAlt,
            float urgency, float rise, float climb, float sharedCap, float dt)
        {
            float t = urgency > 0f ? filtered : Mathf.Min(filtered, CollectiveCap(speed));   // terrain avoidance (:149-151,:184) keeps full power
            if (float.IsNaN(sharedCap)) return t;
            if (!float.IsNaN(nativePre) && TerrainYieldActive(urgency, radarAlt, vy, speed, rise, climb))
                t = Mathf.Max(t, Mathf.Min(nativePre, sharedCap));                          // F4-5: AI governor + speed cap yield
            if ((vy < -SinkLimitMs && radarAlt < SinkLimitAglM) || (vy < 0f && radarAlt < FloorAglM))
                t = Mathf.Max(t, Mathf.Min(Mathf.Min(previous + dt, 1f), EnvelopeAiCap(speed, sharedCap)));   // F3-7 / F4-8
            return t;
        }

        // F4-3: the destination delta (destination - position) rotated to at most lim deg off the horizontal velocity
        // heading; false (delta unchanged) when inside lim or at/below turnClampV0Ms. Replica: replica_ai_landing.turn_clamp.
        // Only below TurnClampMaxAglM radar altitude: far above the terrain waypoint num6 (:174, about the banked body up)
        // reads the waypoint depression as a lateral angle and a clamped light AI that cannot descend holds an orbit.
        public static bool TurnClamp(Vector3 velocity, Vector3 delta, float radarAlt, out Vector3 clamped)
        {
            clamped = delta;
            float sp = Mathf.Sqrt(velocity.x * velocity.x + velocity.z * velocity.z);
            if (sp <= TurnClampV0Ms || radarAlt >= TurnClampMaxAglM) return false;
            float lim = (180f - (180f - TurnClampRt) * Mathf.Min((sp - TurnClampV0Ms) / TurnClampFadeMs, 1f)) * Mathf.Deg2Rad;
            float hv = Mathf.Atan2(velocity.x, velocity.z);
            float err = Mathf.Repeat(Mathf.Atan2(delta.x, delta.z) - hv + Mathf.PI, 2f * Mathf.PI) - Mathf.PI;
            if (Mathf.Abs(err) <= lim) return false;
            float dist = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
            float h2 = hv + (err >= 0f ? lim : -lim);
            clamped = new Vector3(dist * Mathf.Sin(h2), delta.y, dist * Mathf.Cos(h2));
            return true;
        }

        public static bool HoldDescent(float horizontalError, float horizontalSpeed, float heldS) =>
            horizontalError <= 20f && (horizontalError > DescentGateM || horizontalSpeed > DescentGateVh) && heldS < DescentGateMaxS;

        // F7 item 9 (b): may a hold START this tick (an ongoing hold always continues)? Not after a release in the same
        // approach, not below GateReholdMinAglM. Replica: replica_ai_landing.gate_start_hold.
        // holdAglM = the radar altitude the hold pins: targetHeight - spawnOffset.y (Hover frame -> radarAlt over the LZ).
        public static bool StartHold(bool releasedThisApproach, float radarAlt, float holdAglM) =>
            !releasedThisApproach && radarAlt >= GateReholdMinAglM && holdAglM >= GateReholdMinAglM;

        // F7 item 9 (a): the targetHeight a re-entry inside GateApproachM resumes from (never lowered): at least the current
        // height in the Hover frame (aircraft y - destination y) and at least radarAlt (RULINGS-F7). Replica:
        // replica_ai_landing.reentry_target_height.
        public static float ReentryTargetHeight(float targetHeight, float radarAlt, float heightAboveDest) =>
            Mathf.Max(targetHeight, Mathf.Max(radarAlt, heightAboveDest));

        // F5-6 (a): clear a set auto-hover after a transport tick whose next branch is AutoAim (a drop from the air, or the
        // destination >= 500 m away). Replica: replica_ai_landing.fly (autoHoverRelease).
        public static bool ReleaseInTransport(bool autoHover, bool airdrop, float horizontalDist, float radarAlt) =>
            AutoHoverRelease > 0f && autoHover && radarAlt >= 2f && (airdrop || horizontalDist >= TransportHoverM);

        // F5-6 (b): clear a set auto-hover in AIHeloLandingState before the approach point (AIHeloLandingState.cs:109-121,
        // :179, :188-197). Replica: replica_ai_landing.fly_landing (autoHoverRelease).
        public static bool ReleaseInLanding(bool autoHover, bool reachedApproachPoint, float radarAlt) =>
            AutoHoverRelease > 0f && autoHover && !reachedApproachPoint && radarAlt >= 0.2f;

        static void Log(Aircraft a, string ev, params object[] kv)
        {
            int id = a.GetInstanceID();
            if (ev.StartsWith("coll") || ev.StartsWith("sink") || ev.StartsWith("turn") || ev.StartsWith("terrain"))
                if (lastLog.TryGetValue(id ^ ev.GetHashCode(), out var t) && Time.time - t < 10f) return;   // gate events always log
            lastLog[id ^ ev.GetHashCode()] = Time.time;
            var all = new List<object> { "who", CargoContract.Who(a), "unitId", CargoContract.UnitId(a), "ev", ev };
            all.AddRange(kv);
            CargoLog.Line("MI26_AITUNE", all.ToArray());
        }

        [HarmonyPatch(typeof(AutopilotHelo), nameof(AutopilotHelo.AutoAim),
            new[] { typeof(GlobalPosition), typeof(float), typeof(Vector3), typeof(Vector3), typeof(bool) })]
        static class AutoAimCollective
        {
            static void Prefix(AutopilotHelo __instance, ref GlobalPosition toDestination, out float __state)
            {
                __state = float.NaN;
                capInputs = null; capAircraft = null; capNative = float.NaN; capShared = float.NaN;
                try
                {
                    if (ApInputs == null || !IsMi26(__instance.aircraft)) return;
                    // item 4: the native tail-rotor-failure branch (AutopilotHelo.cs:116) runs native only (no postfix)
                    if (ApTailRotorFailure != null && (bool)ApTailRotorFailure.GetValue(__instance)) return;
                    var ci = ApInputs.GetValue(__instance) as ControlInputs;
                    var a = __instance.aircraft;
                    if (ci == null || !a.rb) return;
                    __state = ci.throttle;
                    capInputs = ci; capAircraft = a;
                    // item 5 (F4-3): destination at most lim deg off the velocity heading above turnClampV0Ms
                    Vector3 delta = toDestination - a.GlobalPosition();
                    if (TurnClamp(a.rb.linearVelocity, delta, a.radarAlt, out Vector3 nd))
                    {
                        toDestination = a.GlobalPosition() + nd;
                        Log(a, "turnClamp", "speed", a.speed, "fromDeg", Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg,
                            "toDeg", Mathf.Atan2(nd.x, nd.z) * Mathf.Rad2Deg, "velDeg", Mathf.Atan2(a.rb.linearVelocity.x, a.rb.linearVelocity.z) * Mathf.Rad2Deg);
                    }
                }
                catch (Exception e) { CargoLog.Error("Mi26AiTuning.AutoAim.Prefix", e); }
            }

            static void Postfix(AutopilotHelo __instance, GlobalPosition toDestination, float altitudeHold, bool followTerrain, float __state)
            {
                float nat = capNative, shared = capShared;
                capInputs = null; capAircraft = null; capNative = float.NaN; capShared = float.NaN;
                try
                {
                    if (float.IsNaN(__state)) return;
                    var a = __instance.aircraft;
                    var ci = ApInputs.GetValue(__instance) as ControlInputs;
                    if (ci == null || !a || !a.rb) return;
                    if (altitudeHold < 0f && a.radarAlt < SoftTd.CutRaM) return;                // 0.35: this is a landing order; Mi26SoftTouchdown has the collective
                    float filtered = ci.throttle;
                    var tw = __instance.GetTerrainWarningSystem();
                    float urg = tw != null ? Urgent(tw.Urgency, followTerrain, (toDestination - a.GlobalPosition()).magnitude) : 0f;
                    float climb = ApWaypointDelta != null ? ((Vector3)ApWaypointDelta.GetValue(__instance)).y : 0f;   // :157 this call
                    float rise = TerrainRise(climb, altitudeHold, a.radarAlt, a.definition.spawnOffset.y);
                    float t = Collective(filtered, nat, __state, a.speed, a.rb.linearVelocity.y, a.radarAlt, urg, rise, climb, shared, Time.fixedDeltaTime);
                    if (t != filtered)
                    {
                        ci.throttle = t;
                        string ev = t < filtered ? "collCap"
                            : TerrainYieldActive(urg, a.radarAlt, a.rb.linearVelocity.y, a.speed, rise, climb) ? "terrainYield" : "sinkLimit";   // the sink limiter may also act
                        Log(a, ev, "native", nat, "filtered", filtered, "collective", t, "sharedCap", shared, "urgency", urg, "rise", rise, "climb", climb,
                            "speed", a.speed, "vy", a.rb.linearVelocity.y, "radarAlt", a.radarAlt);
                    }
                }
                catch (Exception e) { CargoLog.Error("Mi26AiTuning.AutoAim.Postfix", e); }
            }
        }

        // F4-5 capture: the native collective entering HeloControlsFilter.Filter (Aircraft.FilterInputs :1616, called at
        // AutopilotHelo.cs:213) BEFORE Mi26Envelope's prefix (Normal priority) applies the caps.
        [HarmonyPatch(typeof(HeloControlsFilter), nameof(HeloControlsFilter.Filter))]
        static class FilterCaptureFirst
        {
            [HarmonyPriority(Priority.First)]
            static void Prefix(ControlInputs inputs)
            {
                if (capInputs != null && ReferenceEquals(inputs, capInputs)) capNative = inputs.throttle;
            }
        }

        // F4-8 capture: AFTER Mi26Envelope's prefix, the shared player/AI cap with the inputs Shape used (speed = Aircraft.speed,
        // pitchDn / qDn from the same rb as Mi26Envelope.FilterPrefix, shapedPitch = the shaped stick).
        [HarmonyPatch(typeof(HeloControlsFilter), nameof(HeloControlsFilter.Filter))]
        static class FilterCaptureLast
        {
            [HarmonyPriority(Priority.Last)]
            static void Prefix(ControlInputs inputs, Rigidbody rb)
            {
                try
                {
                    if (capInputs == null || !ReferenceEquals(inputs, capInputs) || !capAircraft || !rb) return;
                    if (!EnvelopeOn) { capShared = 1f; return; }
                    var tf = rb.transform;
                    float pitchDn = -Mathf.Asin(Mathf.Clamp(tf.forward.y, -1f, 1f)) * Mathf.Rad2Deg;    // as Mi26Envelope.FilterPrefix
                    Vector3 w = tf.InverseTransformDirection(rb.angularVelocity);
                    capShared = Mi26Envelope.SharedPathCollectiveCap(capAircraft.speed, pitchDn, w.x * Mathf.Rad2Deg, inputs.pitch);
                }
                catch (Exception e) { capShared = float.NaN; CargoLog.Error("Mi26AiTuning.FilterCaptureLast", e); }
            }
        }

        [HarmonyPatch(typeof(AIHeloTransportState), nameof(AIHeloTransportState.FixedUpdateState))]
        static class HoverDownGate
        {
            static void Prefix(AIHeloTransportState __instance)
            {
                hoverAircraft = null;
                try
                {
                    if (StAircraft == null || StDestination == null || StAirdrop == null || StMode == null) return;
                    var a = StAircraft.GetValue(__instance) as Aircraft;
                    if (!IsMi26(a) || !a.rb || !Lands(__instance)) return;
                    Gate(__instance, a);
                    hoverHeight = height.TryGetValue(__instance, out float h) ? h : HoverHeightM;
                    hoverAircraft = a;
                }
                catch (Exception e) { CargoLog.Error("Mi26AiTuning.HoverDownGate", e); }
            }

            // Combat vehicles, supplies and troops are landed; the other modes drop from the air.
            static bool Lands(AIHeloTransportState st)
            {
                if ((bool)StAirdrop.GetValue(st)) return false;
                var m = (AIHeloTransportState.TransportMode)StMode.GetValue(st);
                return m == AIHeloTransportState.TransportMode.CombatVehicle || m == AIHeloTransportState.TransportMode.LandSupply || m == AIHeloTransportState.TransportMode.Troops;
            }

            // One tick of the target height (items 3 and 9).
            static void Gate(AIHeloTransportState __instance, Aircraft a)
            {
                var dest = (GlobalPosition)StDestination.GetValue(__instance);
                Vector3 d = dest - a.GlobalPosition();
                float hAbove = -d.y;                                      // Hover frame height (Autopilot.Hover)
                d.y = 0f;
                float mag = d.magnitude;
                float th = height.TryGetValue(__instance, out float th0) ? th0 : HoverHeightM;
                held.TryGetValue(__instance, out float h);                // cumulative hold time of this approach
                if (entered.Remove(__instance))                           // F7 item 9 (a): first tick of a (re)entry
                {
                    bool wasHolding = holding.Remove(__instance);
                    released.Remove(__instance); noReholdLogged.Remove(__instance);
                    float stale = h;
                    held[__instance] = 0f; h = 0f;
                    if (mag <= GateApproachM)                             // the hover-down resumes this tick
                    {
                        float nt = ReentryTargetHeight(th, a.radarAlt, hAbove);
                        Log(a, "gateReentry", "heldS", stale, "wasHolding", wasHolding, "errorM", mag, "radarAlt", a.radarAlt,
                            "staleTargetHeight", th, "targetHeight", nt, "heightAboveDest", hAbove);
                        height[__instance] = th = nt;
                    }
                }
                // hover height until the point is near and accepted (a point rejected on the way down sends it up again; not
                // out of the soft touchdown)
                if (mag > GateApproachM || (a.radarAlt >= SoftTd.CutRaM && Mi26LzGuard.Unproven(__instance)))
                {
                    height[__instance] = HoverHeightM;
                    held[__instance] = 0f; holding.Remove(__instance); released.Remove(__instance); noReholdLogged.Remove(__instance);
                    return;
                }
                var v = a.rb.linearVelocity; v.y = 0f;
                float down = Mathf.Max(th - DescentMs * Time.fixedDeltaTime, LowestM);
                if (!HoldDescent(mag, v.magnitude, h))
                {
                    if (holding.Remove(__instance))
                    {
                        released.Add(__instance);
                        Log(a, "gateRelease", "heldS", h, "errorM", mag, "vh", v.magnitude, "radarAlt", a.radarAlt);
                    }
                    height[__instance] = down;
                    return;
                }
                float holdAgl = th - a.definition.spawnOffset.y;          // radarAlt the hold would pin (review M2)
                if (!holding.Contains(__instance) && !StartHold(released.Contains(__instance), a.radarAlt, holdAgl))   // F7 item 9 (b)
                {
                    if (noReholdLogged.Add(__instance))
                        Log(a, "gateNoRehold", "reason", released.Contains(__instance) ? "released" : "lowAgl", "heldS", h, "errorM", mag,
                            "vh", v.magnitude, "radarAlt", a.radarAlt, "holdAglM", holdAgl);
                    height[__instance] = down;
                    return;
                }
                height[__instance] = th;                                              // held: no step down this tick
                held[__instance] = h + Time.fixedDeltaTime;
                if (holding.Add(__instance)) Log(a, "gateHold", "heldS", h, "errorM", mag, "vh", v.magnitude, "radarAlt", a.radarAlt);
            }

            static Exception Finalizer(Exception __exception)
            {
                hoverAircraft = null;                                          // never a stale reference across ticks
                return __exception;
            }

            // F5-6 (a): after the native tick clear a set auto-hover when the next tick flies AutoAim. Only while the pilot is
            // still in this state (the delivery / airdrop branches may have switched it).
            static void Postfix(AIHeloTransportState __instance, Pilot pilot)
            {
                hoverAircraft = null;
                try
                {
                    if (StAircraft == null || StDestination == null || StAirdrop == null || StMode == null) return;
                    var a = StAircraft.GetValue(__instance) as Aircraft;
                    if (!IsMi26(a) || !a.rb || pilot == null || !ReferenceEquals(pilot.currentState, __instance)) return;
                    var dest = (GlobalPosition)StDestination.GetValue(__instance);
                    Vector3 d = dest - a.GlobalPosition();
                    d.y = 0f;
                    bool airdrop = !Lands(__instance);
                    if (!ReleaseInTransport(a.IsAutoHoverEnabled(), airdrop, d.magnitude, a.radarAlt)) return;
                    a.GetControlsFilter().SetAutoHover(false);
                    Log(a, "autoHoverRelease", "state", "transport", "airdrop", airdrop, "distM", d.magnitude, "radarAlt", a.radarAlt,
                        "speed", a.speed, "still", a.IsAutoHoverEnabled());
                }
                catch (Exception e) { CargoLog.Error("Mi26AiTuning.HoverDownGate.Postfix", e); }
            }
        }

        // The mod's target height instead of native's -100 while the transport tick of a Mi-26 runs.
        [HarmonyPatch(typeof(Autopilot), nameof(Autopilot.Hover))]
        static class HoverDownHeight
        {
            static void Prefix(Autopilot __instance, ref float altitudeHold)
            {
                if (hoverAircraft && ReferenceEquals(__instance.aircraft, hoverAircraft)) altitudeHold = hoverHeight;
            }
        }

        // F7 item 9 (a): mark the (re)entry of AIHeloTransportState; the gate prefix resets the gate on this visit's first
        // FixedUpdateState tick.
        [HarmonyPatch(typeof(AIHeloTransportState), nameof(AIHeloTransportState.EnterState))]
        static class HoverDownGateEntry
        {
            static void Postfix(AIHeloTransportState __instance)
            {
                try
                {
                    var a = StAircraft != null ? StAircraft.GetValue(__instance) as Aircraft : null;
                    if (IsMi26(a)) entered.Add(__instance);
                }
                catch (Exception e) { CargoLog.Error("Mi26AiTuning.HoverDownGateEntry", e); }
            }
        }

        // F5-6 (b): AIHeloLandingState transit to the approach point flies the native AutoAim branch (:194-197), never a stale
        // auto-hover Hover (:188-193).
        [HarmonyPatch(typeof(AIHeloLandingState), nameof(AIHeloLandingState.FixedUpdateState))]
        static class LandingAutoHoverRelease
        {
            static void Prefix(AIHeloLandingState __instance)
            {
                try
                {
                    if (StAircraft == null || StDestination == null || StReachedApproach == null) return;
                    var a = StAircraft.GetValue(__instance) as Aircraft;
                    if (!IsMi26(a) || !a.rb) return;
                    bool reached = (bool)StReachedApproach.GetValue(__instance);
                    if (!ReleaseInLanding(a.IsAutoHoverEnabled(), reached, a.radarAlt)) return;
                    a.GetControlsFilter().SetAutoHover(false);
                    var dest = (GlobalPosition)StDestination.GetValue(__instance);
                    Vector3 d = dest - a.GlobalPosition();
                    d.y = 0f;
                    Log(a, "autoHoverRelease", "state", "landing", "distM", d.magnitude, "radarAlt", a.radarAlt, "speed", a.speed,
                        "still", a.IsAutoHoverEnabled());
                }
                catch (Exception e) { CargoLog.Error("Mi26AiTuning.LandingAutoHoverRelease", e); }
            }
        }
    }
}
