using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Mi26
{
    // AI landing-zone guard (DESIGN 8.5, cargo.ai.lzGuard, R16) for game 0.35: every landing of an AI Mi-26 in the transport
    // state goes to a touchdown point tested for rotor-ring and tail-sector clearance and slope. Three modes land:
    //  - CombatVehicle: the native TouchdownPlan rolls one point per second (slope only). Postfix on TransportCombatVehicle:
    //    a point that passes is kept (plan slope 0 = native stops rolling); one that fails is deregistered and cleared (plan
    //    slope 15), so native rolls again;
    //  - LandSupply (one fixed point beside the unit, no ground, slope or obstacle test) and Troops (the centre of the
    //    objective or enemy airbase): the guard searches a point itself around the native one (Search) and hands it to the plan
    //    (drop zone, ejection check) and to `destination`.
    // Until a point is accepted Mi26AiTuning keeps the aircraft at hover height (Unproven). Air drops land nowhere: no guard.
    // Deliveries: MI26_DELIVERY per unit leaving the hold (UnitCargo.DeployNext). F8 G1 (Mi26TakeoffHold): `transport` = the
    // native TransportMode name; Mi26CargoGuard.landDeliveryPending = mode land AND transport != NavalSupply.
    // LandThenDrop: 0.35 orders the drop from 5 m (vehicles) or 3 m (supplies) above the ground; an AI Mi-26 opens its doors
    // there and lets the cargo go on the ground, one unit after the other, each after the last one has left the ramp.
    public static class Mi26LzGuard
    {
        // Every number comes from cargo.ai.lzGuard (design.3): radials, radiusM, tailSectorM, staticsClearM, maxSlopeDeg,
        // slopeSamples. The radial and tail casts run at the rotor-ring band bottom (availability.padClearance) and at
        // staticsClearM above the touchdown point; the slope probes span +-staticsClearM vertically.

        static readonly Type StateType = typeof(AIHeloTransportState);
        static readonly FieldInfo PlanField = AccessTools.Field(StateType, "touchdownPlan");             // a private struct: boxed copies
        static readonly FieldInfo AirdropField = AccessTools.Field(StateType, "airdrop");
        static readonly FieldInfo AircraftField = AccessTools.Field(StateType, "aircraft");
        static readonly FieldInfo DestField = AccessTools.Field(StateType, "destination");              // PilotBaseState
        static readonly FieldInfo TransportPosField = AccessTools.Field(StateType, "transportPosition");  // the unit, objective or airbase
        static readonly FieldInfo CommittedField = AccessTools.Field(StateType, "committedToLanding");  // LandSupply: point fixed inside 5 km
        static readonly FieldInfo StuckField = AccessTools.Field(StateType, "stuckTimer");
        static readonly FieldInfo TransportModeField = AccessTools.Field(StateType, "transportMode");   // F8 G1
        static readonly Type PlanType = PlanField?.FieldType;
        static readonly FieldInfo Touchdown = PlanType == null ? null : AccessTools.Field(PlanType, "touchdownPosition");   // GlobalPosition?
        static readonly FieldInfo Slope = PlanType == null ? null : AccessTools.Field(PlanType, "slope");
        const float SlopeOpen = 15f, SlopeDone = 0f;        // plan slope: native start value (rolls go on) / below 3 (native is satisfied)
        // F10D (review of F10-2941687d, major): the last accepted touchdown in GLOBAL coordinates (gtd.AsVector3()), like
        // `rejected`. A local key moved by >= 64 m on every floating-origin shift, so the accepted point was evaluated again;
        // an acceptBudget point then failed (count cleared) and was re-rolled during the approach.
        static readonly Dictionary<AIHeloTransportState, Vector3> accepted = new Dictionary<AIHeloTransportState, Vector3>();
        // F10 close (review): the last rejected touchdown (global coordinates, floating-origin safe) and the count of
        // consecutive rejected rolls per AI state; the count drives LzGeom.Decide's budget.
        static readonly Dictionary<AIHeloTransportState, Vector3> rejected = new Dictionary<AIHeloTransportState, Vector3>();
        static readonly Dictionary<AIHeloTransportState, int> rejects = new Dictionary<AIHeloTransportState, int>();
        // Search (LandSupply): the native point beside the unit, kept because `destination` is overwritten with the accepted one.
        static readonly Dictionary<AIHeloTransportState, Vector3> anchors = new Dictionary<AIHeloTransportState, Vector3>();
        // F10E (review minor + nit): the VisitReset postfix target, named in the lzguard.fields self-test row; the prune
        // predicate (AI state whose aircraft is Unity-null) as one cached delegate.
        static readonly MethodInfo EnterMethod = AccessTools.Method(StateType, "EnterState", new[] { typeof(Pilot) });
        static readonly Func<AIHeloTransportState, bool> Dead = DeadState;
        // F11C: per visit, the global touchdown whose frozen-heading check already ran, and the count of frozen rerolls (not
        // cleared by a roll-time strict accept, so the frozen reroll budget always ends; cleared by VisitReset).
        static readonly Dictionary<AIHeloTransportState, Vector3> frozen = new Dictionary<AIHeloTransportState, Vector3>();
        static readonly Dictionary<AIHeloTransportState, int> lowRejects = new Dictionary<AIHeloTransportState, int>();
        static bool reportedMissing;

        internal static IEnumerable<string> MissingFields()
        {
            if (EnterMethod == null) yield return "AIHeloTransportState.EnterState";
            if (PlanField == null) yield return "AIHeloTransportState.touchdownPlan";
            if (AirdropField == null) yield return "AIHeloTransportState.airdrop";
            if (AircraftField == null) yield return "PilotBaseState.aircraft";
            if (DestField == null) yield return "PilotBaseState.destination";
            if (TransportPosField == null) yield return "AIHeloTransportState.transportPosition";
            if (CommittedField == null) yield return "AIHeloTransportState.committedToLanding";
            if (StuckField == null) yield return "AIHeloTransportState.stuckTimer";
            if (Touchdown == null) yield return "TouchdownPlan.touchdownPosition";
            if (Slope == null) yield return "TouchdownPlan.slope";
        }

        // For Mi26SelfTest (L5a): one row, the missing private fields of the LZ guard.
        public static void SelfTest(Action<string, bool, string> check)
        {
            var miss = new List<string>(MissingFields());
            // F8 close: the take-off hold's reflection targets fold into this row's detail (row count unchanged, TOKENS s4)
            if (TransportModeField == null) miss.Add("AIHeloTransportState.transportMode");
            if (!Mi26CargoGuard.DropPendingResolved) miss.Add("UnitCargo.serverDropPending");
            foreach (var f in Mi26TakeoffHold.MissingFields()) if (!miss.Contains(f)) miss.Add(f);
            foreach (var f in Mi26SoftTouchdown.MissingFields()) if (!miss.Contains(f)) miss.Add(f);   // F11C (review minor)
            check("lzguard.fields", miss.Count == 0, miss.Count == 0 ? "all resolved (incl. F8 hold fields)" : string.Join(",", miss));
        }

        static bool Ready()
        {
            if (PlanField != null && Touchdown != null && Slope != null && AircraftField != null && AirdropField != null && DestField != null &&
                TransportPosField != null && CommittedField != null) return true;
            if (!reportedMissing)
            {
                reportedMissing = true;
                var miss = new List<string>(MissingFields());
                CargoLog.Line("MI26_SELFTEST FAIL", "phase", "lzguard", "unitId", null,
                    "checks", new CargoLog.RawJson("[{\"id\":\"lzguard.fields\",\"ok\":false,\"got\":\"missing\",\"want\":\"resolved\"}]"),
                    "fails", new[] { "lzguard.fields" }, "missingFields", miss, "missingMounts", new string[0]);
                CargoLog.ErrorOnce("Mi26LzGuard", "LZ guard disabled, missing fields: " + string.Join(",", MissingFields()));
            }
            return false;
        }

        static Aircraft Subject(AIHeloTransportState s)
        {
            var a = AircraftField?.GetValue(s) as Aircraft;
            return a && a.definition && a.definition.jsonKey == CargoContract.Key ? a : null;
        }

        static bool Airdrop(AIHeloTransportState st) => AirdropField != null && AirdropField.GetValue(st) is bool b && b;
        internal static string Mode(AIHeloTransportState st) => TransportModeField != null ? TransportModeField.GetValue(st)?.ToString() : null;

        // Mi26AiTuning: a landing whose touchdown point is not accepted yet (stay at hover height). False when the guard cannot run.
        internal static bool Unproven(AIHeloTransportState st) => !Airdrop(st) && Ready() && !accepted.ContainsKey(st);

        // The 1 s mission step of each landing mode (checkMode true); the frame step (checkMode false) is left alone.
        [HarmonyPatch(typeof(AIHeloTransportState), "TransportCombatVehicle")]
        static class NativeTouchdown
        {
            static void Postfix(AIHeloTransportState __instance, bool checkMode) { if (checkMode) Guard(__instance, Plan); }
        }

        [HarmonyPatch(typeof(AIHeloTransportState), "TransportLandSupply")]
        static class SupplyTouchdown
        {
            static void Postfix(AIHeloTransportState __instance, bool checkMode) { if (checkMode) Guard(__instance, Supply); }
        }

        [HarmonyPatch(typeof(AIHeloTransportState), "TransportTroops")]
        static class TroopTouchdown
        {
            static void Postfix(AIHeloTransportState __instance, bool checkMode) { if (checkMode) Guard(__instance, Troops); }
        }

        static void Guard(AIHeloTransportState st, Action<AIHeloTransportState, Aircraft> step)
        {
            try
            {
                var aircraft = Subject(st);
                if (!aircraft || !Ready() || Airdrop(st) || !aircraft.pilots.Any(p => p && ReferenceEquals(p.currentState, st))) return;   // the step may have left the state
                step(st, aircraft);
            }
            catch (Exception e) { CargoLog.Error("Mi26LzGuard.Guard", e); }
        }

        static bool Down(Aircraft a) => a.radarAlt < .5f && a.speed < 1f;           // standing on the ground: no new LZ any more

        // CombatVehicle: judge the point native has just rolled (or still holds).
        static void Plan(AIHeloTransportState st, Aircraft aircraft)
        {
            object plan = PlanField.GetValue(st);
            if (!(Touchdown.GetValue(plan) is GlobalPosition gtd))
            {
                if (Down(aircraft)) return;
                accepted.Remove(st);
                // waiting above the target without a native candidate counts too; at the end it lands where native would
                var at = ((GlobalPosition)DestField.GetValue(st)).AsVector3();
                if (LzGeom.HorizDist(aircraft.GlobalPosition().AsVector3(), at) < LzGeom.WaitingM) NoGround(st, at);
                return;
            }
            if (accepted.TryGetValue(st, out var last) && (last - gtd.AsVector3()).sqrMagnitude < .01f)
            {
                Frozen(st, aircraft, plan, gtd);                                    // F11C: once per touchdown per visit, inside 50 m
                return;
            }
            if (Down(aircraft)) return;
            if (Judge(st, aircraft, gtd)) { Slope.SetValue(plan, SlopeDone); PlanField.SetValue(st, plan); }
            else Discard(st, aircraft, plan, gtd);
        }

        // A second without a usable candidate. After GiveUpRolls the native destination is taken as it is.
        static bool NoGround(AIHeloTransportState st, Vector3 native)
        {
            int k = rejects.TryGetValue(st, out var kk) ? kk : 0;
            rejects[st] = k + 1;
            if (k < LzGeom.GiveUpRolls) return false;
            accepted[st] = native;
            return true;
        }

        // Drop a touchdown point: free its zone and give the plan back to the search.
        static void Discard(AIHeloTransportState st, Aircraft aircraft, object plan, GlobalPosition gtd)
        {
            aircraft.NetworkHQ?.DeregisterDropZone(gtd);
            Touchdown.SetValue(plan, null);
            Slope.SetValue(plan, SlopeOpen);
            PlanField.SetValue(st, plan);                                           // write the struct back
        }

        static void Supply(AIHeloTransportState st, Aircraft aircraft)
        {
            if (!(CommittedField.GetValue(st) is bool b) || !b) return;             // native still follows the unit (> 5 km away)
            if (!anchors.TryGetValue(st, out var anchor)) anchors[st] = anchor = ((GlobalPosition)DestField.GetValue(st)).AsVector3();
            var unit = ((GlobalPosition)TransportPosField.GetValue(st)).AsVector3();
            // never nearer to the unit than the native point (2 x the larger radius), and near enough for the load to reach it
            float native = LzGeom.HorizDist(anchor, unit);
            Search(st, aircraft, anchor, unit, native - 1f, Mathf.Max(LzGeom.SupplyReachM, native + 1f));
        }

        static void Troops(AIHeloTransportState st, Aircraft aircraft)
        {
            // native goes home once it stands more than 100 m from the objective's centre: SearchRadiusM stays below that
            var centre = ((GlobalPosition)TransportPosField.GetValue(st)).AsVector3();
            if (accepted.TryGetValue(st, out var held) && LzGeom.HorizDist(held, centre) > LzGeom.SearchRadiusM + 1f && !Down(aircraft))
            {
                object plan = PlanField.GetValue(st);                              // another objective now
                if (Touchdown.GetValue(plan) is GlobalPosition old) Discard(st, aircraft, plan, old);
                accepted.Remove(st); frozen.Remove(st);
            }
            Search(st, aircraft, centre, centre, -1f, float.MaxValue);
        }

        // Own touchdown search: a few points per second in a disc that grows to SearchRadiusM around the native point.
        // Points keep nearM to farM from `from`.
        static void Search(AIHeloTransportState st, Aircraft aircraft, Vector3 anchor, Vector3 from, float nearM, float farM)
        {
            object plan = PlanField.GetValue(st);
            if (accepted.TryGetValue(st, out var ok))
            {
                var g = new GlobalPosition(ok);
                DestField.SetValue(st, g);                                          // Troops: native rewrites it every second
                Frozen(st, aircraft, plan, g);
                return;
            }
            if (Down(aircraft)) return;
            var hq = aircraft.NetworkHQ;
            if (hq == null || LzGeom.HorizDist(aircraft.GlobalPosition().AsVector3(), anchor) > LzGeom.SearchFromM) return;
            for (int i = 0; i < LzGeom.SearchRolls; i++)
            {
                int k = rejects.TryGetValue(st, out var kk) ? kk : 0;
                Vector3 p = anchor;
                for (int n = 0; k > 0 && n < 12; n++)
                {
                    var roll = UnityEngine.Random.insideUnitCircle * LzGeom.SearchDisc(k);
                    p = anchor + new Vector3(roll.x, 0f, roll.y);
                    float d = LzGeom.HorizDist(p, from);
                    if (d >= nearM && d <= farM) break;
                    p = anchor;
                }
                var at = new GlobalPosition(p).ToLocalPosition();
                bool found = Physics.Linecast(at + Vector3.up * 4000f, at - Vector3.up * 4000f, out var hit, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore) &&
                             !WaterManager.IsUnderWater(hit.point);
                var gtd = found ? hit.point.ToGlobalPosition() : default;
                if (!found || !hq.IsDropZoneClear(gtd))
                {
                    if (NoGround(st, anchor)) return;
                    continue;
                }
                if (!Judge(st, aircraft, gtd)) continue;
                hq.RegisterDropZone(gtd);
                Touchdown.SetValue(plan, gtd);
                Slope.SetValue(plan, SlopeDone);
                PlanField.SetValue(st, plan);                                       // native frees the zone (LeaveState) and checks the distance
                DestField.SetValue(st, gtd);
                return;
            }
        }

        // One touchdown point: test, log, count. True = accepted.
        static bool Judge(AIHeloTransportState st, Aircraft aircraft, GlobalPosition gtd)
        {
            var td = gtd.ToLocalPosition();
            var gv = gtd.AsVector3();
            int k = rejects.TryGetValue(st, out var kk) ? kk : 0;
            k = LzGeom.RejectsBefore(k, rejected.TryGetValue(st, out var lastRej) ? (lastRej - gv).magnitude : 0f);
            // F10: no tail direction any more (the landing heading is unknown at roll time: F9 case 29 tail 169 deg off).
            // F10E: k is passed so Clear tests the zero-offset tail-reach cylinder only when the budget is reached.
            var c = Clear(td, k);
            // F11B (review major, case 22): predicted chin-turret footprint (Nose); the heading uses the rigidbody pose only (no
            // transform / hierarchy lookup; Unity-null rb -> -1 = not tested). F11C (RULINGS-F11 F11C item 1): LOGGED ONLY, no
            // longer a filter: the roll-time heading prediction adds false rejects (F10E 22 d1 / 29 / R2 rolled 1490-1570 m out at
            // a bearing 31-153 deg off the landing heading); the frozen-heading low-footprint check (Frozen, inside 50 m) gates
            // instead.
            var arb = aircraft.rb;
            c.noseHits = arb ? Nose(LzGeom.NoseDir(arb.position, arb.rotation * Vector3.forward, c.td), c.td, c.normal, c.deck) : -1;
            string action = LzGeom.Decide(c.ok, c.ringHits, c.slope, CargoContract.LzMaxSlopeDeg, c.planar, k, c.budgetHits);
            CargoLog.Line("MI26_LZGUARD", "who", CargoContract.Who(aircraft), "unitId", CargoContract.UnitId(aircraft), "ok", c.ok, "touchdown", gv, "ringHits", c.ringHits,
                "tailHit", c.tailHits > 0, "slopeDeg", c.slope, "action", action,
                "budgetHits", c.budgetHits < 0 ? null : (object)c.budgetHits, "noseHits", c.noseHits < 0 ? null : (object)c.noseHits,
                "guard", LzGeom.Version, "tailHits", c.tailHits, "tiltDeg", c.tiltDeg, "planarResM", c.planarRes, "firstHit", c.firstHit,
                "rejects", k, "transport", Mode(st));
            if (action != LzGeom.Reroll)
            {
                accepted[st] = gv;                                                  // F10D: global key (floating-origin safe)
                // F10E (review minor): only a STRICT accept restarts the count. acceptBudget keeps rejected/rejects, so a later
                // roll is judged with the budget already spent and the > ResetDistM reset keeps its reference.
                if (LzGeom.ClearsRejects(action)) { rejected.Remove(st); rejects.Remove(st); }
                PruneDead();
                return true;
            }
            accepted.Remove(st);
            rejected[st] = gv;
            rejects[st] = k + 1;
            PruneDead();
            return false;
        }

        // F10E (review minor + nit): a new transport visit (native EnterState; the AI state object lives as long as the aircraft
        // and re-enters after every take-off) starts the LZ bookkeeping afresh: a leftover count or accepted/rejected point of
        // the previous visit never carries over. 0.35 leaves committedToLanding set, so a second supply sortie would fly to the
        // first one's point: cleared here (Mi-26 only).
        [HarmonyPatch(typeof(AIHeloTransportState), nameof(AIHeloTransportState.EnterState))]
        static class VisitReset
        {
            static void Postfix(AIHeloTransportState __instance)
            {
                try
                {
                    LzGeom.ResetVisit(accepted, rejected, rejects, __instance);
                    LzGeom.ResetFrozen(frozen, lowRejects, __instance);                     // F11C: per-visit frozen check + count
                    anchors.Remove(__instance);
                    if (CommittedField != null && Subject(__instance)) CommittedField.SetValue(__instance, false);
                }
                catch (Exception e) { CargoLog.Error("Mi26LzGuard.VisitReset", e); }
            }
        }

        // F10E (review nit): drop the keys of AI states whose aircraft is gone once a dictionary holds more than
        // LzGeom.PruneAbove entries (runs after a store in Judge / Frozen; no hierarchy lookup, Unity-null check only).
        static void PruneDead()
        {
            LzGeom.Prune(accepted, Dead, LzGeom.PruneAbove);
            LzGeom.Prune(rejected, Dead, LzGeom.PruneAbove);
            LzGeom.Prune(rejects, Dead, LzGeom.PruneAbove);
            LzGeom.Prune(frozen, Dead, LzGeom.PruneAbove);                                  // F11C
            LzGeom.Prune(lowRejects, Dead, LzGeom.PruneAbove);
            LzGeom.Prune(anchors, Dead, LzGeom.PruneAbove);
        }

        // F11C (RULINGS-F11 F11C item 1): low-footprint clearance at the FROZEN heading. Native Hover aims along the aircraft's own
        // forward axis (AIHeloTransportState.FixedUpdateState), so the landing heading is known once the AI is inside 50 m. Once
        // per touchdown per visit (frozen key = global touchdown), when the rigidbody is within LzGeom.FrozenRangeM (horizontal,
        // GLOBAL coordinates: floating-origin safe) and its yaw rate has settled (or below FrozenForceRaM), the three low body
        // boxes (LzGeom.LowBox: nose group, belly/hold, aft ramp-toe arc + open clamshells; band LowBandLoM-LowBandHiM above the
        // deck along the fitted ground normal; grown by the touchdown-offset allowance + heading drift) are tested against
        // Statics at the current heading. Blocked -> the point is discarded as in Plan, counted in the reroll budget; a per-visit
        // frozen count (lowRejects) is NOT cleared by a roll-time strict accept, so after FrozenBudget frozen rerolls the
        // touchdown is accepted as noseBudget (logged; the soft touchdown limits the contact speed).
        // In-game safety: rigidbody pose + Physics queries only (no transform / hierarchy / component lookup), Unity-null rb ->
        // no check yet; called inside Guard's try/catch.
        static void Frozen(AIHeloTransportState st, Aircraft aircraft, object plan, GlobalPosition gtd)
        {
            var td = gtd.ToLocalPosition();
            var gv = gtd.AsVector3();
            if (frozen.TryGetValue(st, out var done) && (done - gv).sqrMagnitude < .01f) return;
            var rb = aircraft.rb;
            if (!rb) return;
            var gp = rb.position.ToGlobalPosition().AsVector3();
            float ra = aircraft.radarAlt, yawRate = Mathf.Abs(rb.angularVelocity.y) * Mathf.Rad2Deg;
            float dist = LzGeom.HorizDist(gp, gv);
            if (!LzGeom.FrozenDue(dist, yawRate, ra)) return;
            frozen[st] = gv;
            var dir = LzGeom.Heading(rb.rotation * Vector3.forward);
            int hits = -1; string first = null;
            if (dir != Vector3.zero && Plane(td, out var normal, out float deck)) hits = Low(td, normal, dir, deck, out first);
            int k = rejects.TryGetValue(st, out var kk) ? kk : 0;
            k = LzGeom.RejectsBefore(k, rejected.TryGetValue(st, out var lr) ? (lr - gv).magnitude : 0f);
            int lk = lowRejects.TryGetValue(st, out var lkk) ? lkk : 0;
            string action = LzGeom.FrozenDecide(hits, Math.Max(k / (LzGeom.RerollBudget / LzGeom.FrozenBudget), lk));
            CargoLog.Line("MI26_LZGUARD", "who", CargoContract.Who(aircraft), "unitId", CargoContract.UnitId(aircraft), "ok", hits == 0, "touchdown", gv,
                "action", action, "guard", LzGeom.Version, "frozen", true, "lowHits", hits < 0 ? null : (object)hits, "lowFirst", first,
                "headingDeg", LzGeom.HeadingDeg(dir), "distM", dist, "yawRateDegS", yawRate, "radarAlt", ra, "rejects", k, "lowRejects", lk);
            if (action != LzGeom.Reroll) { PruneDead(); return; }
            accepted.Remove(st);
            rejected[st] = gv;
            rejects[st] = k + 1;
            lowRejects[st] = lk + 1;
            Discard(st, aircraft, plan, gtd);
            PruneDead();
        }

        // F11C: slope-probe plane at the touchdown (same probes as Clear): fitted normal (up when not planar / too steep) and the
        // deck height of the centre probe relative to td. false = the centre probe found no ground (not tested).
        static bool Plane(Vector3 td, out Vector3 normal, out float deck)
        {
            int mask = PhysicsLayers.StaticsMask;
            float r = CargoContract.LzRadius, clearH = CargoContract.LzStaticsClear;
            int samples = Mathf.Max(1, CargoContract.LzSlopeSamples);
            var pts = new Vector3[samples];
            int n = 0; bool centre = false; deck = 0f;
            for (int i = 0; i < samples; i++)
            {
                var p = td + LzGeom.ProbeOffset(i, samples, r * .5f);
                if (!Physics.Linecast(p + Vector3.up * clearH, p - Vector3.up * clearH, out var hit, mask, QueryTriggerInteraction.Ignore)) continue;
                pts[n++] = hit.point - td;
                if (i == 0) { deck = hit.point.y - td.y; centre = true; }
            }
            bool planar = LzGeom.FitPlane(pts, n, out normal, out _);
            if (!planar || Vector3.Angle(normal, Vector3.up) >= CargoContract.LzMaxSlopeDeg) normal = Vector3.up;
            return centre;
        }

        // F11C: the LzGeom.LowCount body boxes, one Physics.CheckBox each (3 per check); returns the boxes hit, first = its name.
        static int Low(Vector3 td, Vector3 normal, Vector3 dir, float deck, out string first)
        {
            int mask = PhysicsLayers.StaticsMask, hits = 0;
            first = null;
            for (int i = 0; i < LzGeom.LowCount; i++)
            {
                if (!LzGeom.LowBox(i, td, normal, dir, deck, out var centre, out var half, out var fwd)) return -1;
                if (!Physics.CheckBox(centre, half, Quaternion.LookRotation(fwd, normal), mask, QueryTriggerInteraction.Ignore)) continue;
                hits++;
                if (first == null) first = LzGeom.LowName(i);
            }
            return hits;
        }

        static bool DeadState(AIHeloTransportState s)
        {
            var a = AircraftField != null ? AircraftField.GetValue(s) as Aircraft : null;   // isinst, no unboxing
            return !a;                                                                      // Unity null: destroyed or never set
        }

        // F10 close (review): the r 30 tail cylinder contains the r 22 main cylinder (radius and band), so ringHits > 0 implies
        // tailHits > 0 and the strict decision is set by the r 30 cylinder; ringHits (main zone) is kept for lzGuardExercised and
        // for the budget accept (LzGeom.Decide: after RerollBudget rejected rolls a roll with the main zone AND the zero-offset
        // tail reach r 24.1 clear, level and planar is accepted; F10E).
        // F10 (RULINGS-F10 item 2, A:/Mi26-work/diag/F10): full-coverage rotor clearance. The 8 radial linecasts at r 17 m (F2-F9)
        // missed a box between the rays (F9 case 29: ContainerStack1 at bearings 9.3-36.1 deg) and r 17 left 1.0 m for the
        // touchdown error (tips 16.0 m, observed offsets up to 5.91 m). Now two 360-deg cylinders about the ground normal through
        // the touchdown point, tested with exact Physics.CheckBox strip tiles (LzGeom): main rotor r 22 m, band 3.0-10.5 m;
        // tail rotor r 30 m (heading unknown at roll time), band 3.0-11.5 m. The band is measured along the normal of the plane
        // fitted through the slope probes, so a uniform slope never enters the band (skeptic); a non-planar probe set (a static
        // or a step under a probe, max residual > PlanarTolM) rejects. Slope rule (max probe-normal angle < maxSlopeDeg) unchanged.
        internal struct ClearResult
        {
            internal bool ok, planar;
            internal int ringHits, tailHits, budgetHits, noseHits;
            internal Vector3 td, normal;                                                  // F11B: frame for the nose footprint
            internal float deck;
            internal float slope, tiltDeg, planarRes;
            internal string firstHit;
        }

        static ClearResult Clear(Vector3 td, int rejectsBefore)
        {
            int mask = PhysicsLayers.StaticsMask;
            float r = CargoContract.LzRadius, clearH = CargoContract.LzStaticsClear;
            var up = Vector3.up;
            var res = new ClearResult();
            // Slope probes (as F2-F9: centre + a ring at half the radius, cargo.ai.lzGuard); F10 also keeps the hit points.
            int samples = Mathf.Max(1, CargoContract.LzSlopeSamples);
            var pts = new Vector3[samples];
            int n = 0;
            float slope = 0f, deck = 0f;
            for (int i = 0; i < samples; i++)
            {
                var off = LzGeom.ProbeOffset(i, samples, r * .5f);
                var p = td + off;
                if (Physics.Linecast(p + up * clearH, p - up * clearH, out var hit, mask, QueryTriggerInteraction.Ignore))
                {
                    slope = Mathf.Max(slope, Vector3.Angle(hit.normal, up));
                    pts[n++] = hit.point - td;
                    if (i == 0) deck = hit.point.y - td.y;                                // F11B: deck height under the touchdown point
                }
                else slope = 90f;
            }
            res.slope = slope;
            bool planar = LzGeom.FitPlane(pts, n, out var normal, out res.planarRes);
            res.planar = planar;
            res.tiltDeg = Vector3.Angle(normal, up);
            if (!planar || res.tiltDeg >= CargoContract.LzMaxSlopeDeg) normal = up;      // frame only; the line rejects anyway
            LzGeom.Basis(normal, out var ex, out var ez);
            var rot = Quaternion.LookRotation(ez, normal);                                // box x = ex, y = normal, z = ez
            int first = -1; float firstR = 0f, firstHi = 0f;
            res.ringHits = Cylinder(td, normal, ex, rot, LzGeom.MainRadiusM, LzGeom.MainBandHiM, mask, ref first, ref firstR, ref firstHi);
            res.tailHits = Cylinder(td, normal, ex, rot, LzGeom.TailRadiusM, LzGeom.TailBandHiM, mask, ref first, ref firstR, ref firstHi);
            if (first >= 0)
            {
                LzGeom.Strip(first, firstR, LzGeom.StripM, out float u, out float hu, out float hw);
                var cols = Physics.OverlapBox(td + normal * ((LzGeom.BandLoM + firstHi) * .5f) + ex * u,
                    new Vector3(hu, (firstHi - LzGeom.BandLoM) * .5f, hw), rot, mask, QueryTriggerInteraction.Ignore);
                if (cols != null) foreach (var col in cols) if (col) { res.firstHit = col.name; break; }
            }
            res.ok = LzGeom.Accept(res.ringHits, res.tailHits, slope, CargoContract.LzMaxSlopeDeg, planar);
            res.td = td; res.normal = normal; res.deck = deck;                            // F11B: nose footprint frame (TestTouchdown)
            // F10E (review minor): the zero-offset tail-rotor reach (r 24.1 m, band 3.0-11.5 m, same strips + plane frame) is
            // tested only when a budget accept is possible (budget reached, main zone clear); -1 = not tested (logged null).
            res.budgetHits = -1;
            if (LzGeom.NeedBudgetCylinder(res.ok, res.ringHits, rejectsBefore))
            {
                int bFirst = -1; float bR = 0f, bHi = 0f;                                  // firstHit stays the main/tail one
                res.budgetHits = Cylinder(td, normal, ex, rot, LzGeom.BudgetRadiusM, LzGeom.TailBandHiM, mask, ref bFirst, ref bR, ref bHi);
            }
            return res;
        }

        // F11B (review major, case 22 turret on the Helipad (1) 1.32 m box): the predicted chin-turret footprint (LzGeom.NoseBox:
        // NoseArmM ahead of the touchdown along the predicted landing heading, +-NoseHalfM, band NoseBandLoM-NoseBandHiM above the
        // deck), one Physics.CheckBox against Statics: 1 hit, 0 clear, -1 heading unknown (not tested).
        static int Nose(Vector3 dir, Vector3 td, Vector3 normal, float deck)
        {
            int mask = PhysicsLayers.StaticsMask;
            if (!LzGeom.NoseBox(td, normal, dir, deck, out var centre, out var half, out var fwd)) return -1;
            return Physics.CheckBox(centre, half, Quaternion.LookRotation(fwd, normal), mask, QueryTriggerInteraction.Ignore) ? 1 : 0;
        }

        // One cylinder: Strips(R) CheckBox calls (bounded: 44 + 60 per evaluation, + 49 for the F10E budget cylinder only when
        // tested; LzGeom.StripM 1.0 m).
        static int Cylinder(Vector3 td, Vector3 normal, Vector3 ex, Quaternion rot, float R, float hi, int mask,
            ref int first, ref float firstR, ref float firstHi)
        {
            int hits = 0, strips = LzGeom.Strips(R, LzGeom.StripM);
            float mid = (LzGeom.BandLoM + hi) * .5f, hh = (hi - LzGeom.BandLoM) * .5f;
            for (int i = 0; i < strips; i++)
            {
                LzGeom.Strip(i, R, LzGeom.StripM, out float u, out float hu, out float hw);
                if (hw <= 0f) continue;
                if (!Physics.CheckBox(td + normal * mid + ex * u, new Vector3(hu, hh, hw), rot, mask, QueryTriggerInteraction.Ignore)) continue;
                hits++;
                if (first < 0) { first = i; firstR = R; firstHi = hi; }
            }
            return hits;
        }

        static AIHeloTransportState Transport(Aircraft a)
        {
            foreach (var p in a.pilots ?? Array.Empty<Pilot>()) if (p && p.AIHeloTransportState != null) return p.AIHeloTransportState;
            return null;
        }

        static bool Mi26(Aircraft a) => a && a.definition && a.definition.jsonKey == CargoContract.Key;
        static bool Ai(Aircraft a) => a.Player == null && !GameManager.IsLocalAircraft(a);

        // One unit starts to leave the hold (runs on every peer). land / airdrop by the height CarriedUnit.Deploy itself uses.
        [HarmonyPatch(typeof(UnitCargo), nameof(UnitCargo.DeployNext))]
        static class LogDelivery
        {
            // never throw into DeployNext (it would leave the hold half dropped)
            static void Postfix(UnitCargo __instance)
            {
                try
                {
                    var aircraft = __instance.GetAircraft();
                    var unit = Cargo035.Leaving(__instance);
                    if (!Mi26(aircraft) || unit == null || !unit.gameObject.activeSelf) return;
                    var guard = aircraft.GetComponent<Mi26CargoGuard>();
                    if (guard) guard.lastDropAt = Time.time;
                    var st = Ai(aircraft) ? Transport(aircraft) : null;
                    if (st == null) return;                                          // AI deliveries only, as before
                    bool airdrop = aircraft.radarAlt > Cargo035.Airborne;
                    object plan = PlanField?.GetValue(st);
                    Vector3? target = plan != null && Touchdown != null && Touchdown.GetValue(plan) is GlobalPosition g ? g.AsVector3() : (Vector3?)null;
                    string transport = Mode(st);
                    var station = aircraft.weaponManager ? aircraft.weaponManager.currentWeaponStation : null;
                    CargoLog.Line("MI26_DELIVERY", "who", CargoContract.Who(aircraft), "unitId", CargoContract.UnitId(aircraft), "mode", airdrop ? "airdrop" : "land", "station", station != null ? (int)station.Number : -1,
                        "mount", Cargo035.Def(unit) ? Cargo035.Def(unit).jsonKey : null, "left", Cargo035.Count(__instance), "target", null, "targetPos", target,
                        "pos", aircraft.transform.position.ToGlobalPosition().AsVector3(), "radarAlt", aircraft.radarAlt, "speed", aircraft.speed,
                        "transport", transport);
                    if (guard)
                    {
                        guard.landDeliveryPending = Mi26TakeoffHold.PendingFor(airdrop, transport);
                        guard.pendingTransport = transport;
                    }
                }
                catch (Exception e) { CargoLog.Error("Mi26LzGuard.LogDelivery", e); }
            }
        }

        // AI drop on the ground: below the air-drop height the order only opens the doors until the aircraft stands and the last
        // unit is off the ramp (LzGeom.DropNow). The player and air drops are native.
        [HarmonyPatch(typeof(UnitCargo), nameof(UnitCargo.Fire))]
        static class LandThenDrop
        {
            static bool Prefix(UnitCargo __instance, WeaponStation weaponStation)
            {
                try
                {
                    var a = __instance.GetAircraft();
                    if (!Mi26(a) || !Ai(a) || a.radarAlt > Cargo035.Airborne) return true;
                    var g = a.GetComponent<Mi26CargoGuard>();
                    if (!g || LzGeom.DropNow(a.radarAlt, a.speed, g.Occupied, Time.time - g.lastDropAt)) return true;
                    __instance.SpringOpenBayDoors();
                    if (a.IsServer && weaponStation != null && weaponStation.Weapons != null) a.RpcSpringOpenBayDoors(weaponStation.Number, (byte)weaponStation.Weapons.IndexOf(__instance));
                    return false;
                }
                catch (Exception e) { CargoLog.Error("Mi26LzGuard.LandThenDrop", e); return true; }
            }
        }

        // 0.35 ejects a crew that stands for more than 35 s in the transport state. A hold with several units needs longer: the
        // clock runs from the last unit that left.
        [HarmonyPatch(typeof(AIHeloTransportState), "EjectionCheck")]
        static class UnloadingIsNotStuck
        {
            static void Prefix(AIHeloTransportState __instance)
            {
                try
                {
                    var a = Subject(__instance);
                    if (!a || StuckField == null) return;
                    var g = a.GetComponent<Mi26CargoGuard>();
                    if (g && Time.time - g.lastDropAt < LzGeom.UnloadingS) StuckField.SetValue(__instance, 0f);
                }
                catch (Exception e) { CargoLog.Error("Mi26LzGuard.UnloadingIsNotStuck", e); }
            }
        }
    }

    // F10 (RULINGS-F10 item 2): pure geometry of the LZ guard (no Unity engine calls; F10Rows run it offline). Runtime
    // literals, not airframe.json (the design/contract flow would change the packaged constants and the zip beyond the DLL):
    // DELTA F10-1 in A:/Mi26-work/f10/TOKENS-delta.md asks the lead to adopt them as cargo.ai.lzGuard numbers. They are kept
    // separate from availability.padClearance on purpose (that feeds Hangar.CanSpawnAircraft pad availability).
    public static class LzGeom
    {
        public const string Version = "cyl10";
        // Main rotor: tip 16.0 m (hinge 1.0 + blade 15.0, airframe.json mainRotor; F9 case 29 in-game strikes at 15.80-15.90 m
        // from the root = hub over the root) + touchdown allowance 6.0 m (16 paired AI touchdowns F6-F9: max 5.91 m, all to
        // starboard, heading unknown at roll time -> every direction) = 22.0 m.
        public const float MainRadiusM = 22.0f;
        // Tail rotor: reach 24.03 m from the hub + 6.0 m allowance, 360 deg (F9 case 29: the roll-time tail guess was 169 deg off).
        public const float TailRadiusM = 30.0f;
        // Band above the touchdown point along the ground normal: bottom 3.0 m (= padClearance.rotorRing.zBand[0], not shared);
        // main top 10.5 m (coned tip ~10.3 m; tips at collective 0 measured 6.84-6.91 m, lowest ~5.5 m); tail top 11.5 m
        // (tail hub 7.56 + radius 3.805 = 11.37 m; the padClearance tail zBand top 10.5 m is 0.87 m short).
        public const float BandLoM = 3.0f;
        public const float MainBandHiM = 10.5f;
        public const float TailBandHiM = 11.5f;
        // Strip width: overshoot beyond R is at most sqrt(R^2 + 2Rw - w^2) - R = 0.96 m (R 22) / 0.97 m (R 30).
        public const float StripM = 1.0f;
        // Max residual of the slope probes from their fitted plane: above it the probe set is not one ground plane (a static,
        // a wall or a step under a probe) and the frame of the band cannot be trusted -> reject.
        public const float PlanarTolM = 1.0f;

        public static int Strips(float R, float w) => R <= 0f || w <= 0f ? 0 : (int)Math.Ceiling(2.0 * R / w - 1e-6);

        // Strip i: across-axis centre u, half width hu, along-axis half length hw (the chord at the strip edge nearest the axis,
        // so the strip box contains disc x strip exactly; 0 = empty).
        public static void Strip(int i, float R, float w, out float u, out float hu, out float hw)
        {
            float u0 = -R + i * w, u1 = Math.Min(u0 + w, R);
            float near = u0 <= 0f && u1 >= 0f ? 0f : Math.Min(Math.Abs(u0), Math.Abs(u1));
            hw = near >= R ? 0f : (float)Math.Sqrt((double)R * R - (double)near * near);
            u = (u0 + u1) * .5f; hu = (u1 - u0) * .5f;
        }

        public static float MaxReach(float R, float w) => (float)Math.Sqrt((double)R * R + 2.0 * R * w - (double)w * w);

        // Probe i of n: 0 = centre, else a ring of radius rr at world-fixed bearings (0 = +z).
        public static Vector3 ProbeOffset(int i, int n, float rr)
        {
            if (i <= 0 || n <= 1) return Vector3.zero;
            double a = (i - 1) * Math.PI * 2.0 / (n - 1);
            return new Vector3((float)(Math.Sin(a) * rr), 0f, (float)(Math.Cos(a) * rr));
        }

        // Least-squares plane y = a + b x + c z through n points (relative to the touchdown point). true = at least 3 points,
        // well posed and every residual <= PlanarTolM. normal = up when not well posed.
        public static bool FitPlane(Vector3[] p, int n, out Vector3 normal, out float maxRes)
        {
            normal = Vector3.up; maxRes = 0f;
            if (p == null || n < 3) return false;
            double s1 = n, sx = 0, sz = 0, sxx = 0, sxz = 0, szz = 0, sy = 0, sxy = 0, szy = 0;
            for (int i = 0; i < n; i++)
            {
                double x = p[i].x, y = p[i].y, z = p[i].z;
                sx += x; sz += z; sxx += x * x; sxz += x * z; szz += z * z; sy += y; sxy += x * y; szy += z * y;
            }
            double det = s1 * (sxx * szz - sxz * sxz) - sx * (sx * szz - sxz * sz) + sz * (sx * sxz - sxx * sz);
            if (Math.Abs(det) < 1e-6) return false;
            double da = sy * (sxx * szz - sxz * sxz) - sx * (sxy * szz - sxz * szy) + sz * (sxy * sxz - sxx * szy);
            double db = s1 * (sxy * szz - szy * sxz) - sy * (sx * szz - sxz * sz) + sz * (sx * szy - sxy * sz);
            double dc = s1 * (sxx * szy - sxz * sxy) - sx * (sx * szy - sxy * sz) + sy * (sx * sxz - sxx * sz);
            double a = da / det, b = db / det, c = dc / det;
            for (int i = 0; i < n; i++)
                maxRes = Math.Max(maxRes, (float)Math.Abs(p[i].y - (a + b * p[i].x + c * p[i].z)));
            normal = new Vector3((float)-b, 1f, (float)-c).normalized;
            return maxRes <= PlanarTolM;
        }

        // Frame of the band: ex, normal, ez orthonormal (ez = world forward projected on the plane; ex = Cross(normal, ez)).
        public static void Basis(Vector3 normal, out Vector3 ex, out Vector3 ez)
        {
            var f = new Vector3(0f, 0f, 1f);
            ez = (f - normal * Vector3.Dot(normal, f)).normalized;
            ex = Vector3.Cross(normal, ez);
        }

        public static bool Accept(int ringHits, int tailHits, float slope, float maxSlope, bool planar) =>
            ringHits == 0 && tailHits == 0 && slope < maxSlope && planar;

        // F10 close (independent review, major "no reroll budget"): near towns, airbases or on rough terrain the strict r 30
        // cylinder could reject for ever. F10E (review minor, corrected): after RerollBudget consecutive rejected rolls (~30 s: native
        // rolls once per second in 0.35, once per 3 s before) a roll is accepted as "acceptBudget" when its MAIN rotor zone (r 22
        // = tip 16.0 + 6.0 m allowance, band 3.0-10.5 m) is clear AND the ZERO-OFFSET tail-rotor reach (r BudgetRadiusM 24.1, band
        // 3.0-11.5 m) is clear, with slope < max and a planar probe set. The budget waives only the 6.0 m touchdown allowance
        // beyond the zero-offset tail reach (the r 24.1-30 m ring of the strict tail cylinder); a static inside the zero-offset
        // reach of either rotor still rerolls. After GiveUpRolls the next roll is taken as it is ("giveUp": the native landing
        // without a guard), because an aircraft that waits at hover height for ever delivers nothing. The count restarts after a
        // STRICT accept, at a new visit (EnterState) and when a roll is more than ResetDistM from the last rejected roll (a new
        // LZ; native discs have a radius of 3000 m); acceptBudget and giveUp keep it (ClearsRejects).
        public const int RerollBudget = 30, GiveUpRolls = 90, FrozenBudget = 10;
        public const float ResetDistM = 6500f;
        // Own search (LandSupply, Troops): SearchRolls points per second, from SearchFromM out, in a disc of 5 m per roll up to
        // SearchRadiusM (troops: native leaves again beyond 100 m from the objective). SupplyReachM: munitions containers and
        // pallets rearm within 100 m, and they end up to 25 m behind the touchdown point.
        public const int SearchRolls = 2;
        public const float SearchRadiusM = 80f, SearchFromM = 3000f, SupplyReachM = 75f, WaitingM = 500f;
        public static float SearchDisc(int rejectsBefore) => Math.Min(5f * rejectsBefore, SearchRadiusM);

        // AI drop on the ground: standing (or settled on uneven ground, where the radar altitude keeps a rest), and the last unit
        // off the ramp or DropWaitS gone. UnloadingS: a unit that left this recently means the crew is at work.
        public const float DropRaM = .5f, DropSpeedMs = 3f, RestRaM = 1.5f, RestSpeedMs = .3f, DropWaitS = 8f, UnloadingS = 15f;
        public static bool DropNow(float radarAlt, float speed, bool rampOccupied, float sinceDropS) =>
            ((radarAlt < DropRaM && speed < DropSpeedMs) || (radarAlt < RestRaM && speed < RestSpeedMs)) && (!rampOccupied || sinceDropS >= DropWaitS);
        public const string AcceptStrict = "accept", AcceptBudget = "acceptBudget", Reroll = "reroll", GiveUp = "giveUp";
        // Zero-offset tail-rotor reach: hub [1.25, -20.22, 7.56] (airframe.json tailRotor.hub, axis lateral, disc in the
        // fore-aft/vertical plane) radius 3.805 -> horizontal reach from the main-rotor axis sqrt(1.25^2 + 24.025^2) = 24.06 m
        // (24.03 m = 20.22 + 3.805 fore-aft only), top 7.56 + 3.805 = 11.37 m (TailBandHiM 11.5) -> 24.1 m.
        public const float BudgetRadiusM = 24.1f;
        // Dictionaries of the LZ guard are pruned of dead AI states above this many keys.
        public const int PruneAbove = 64;

        // budgetHits: tiles hit in the zero-offset tail-reach cylinder (-1 = not tested; NeedBudgetCylinder).
        public static string Decide(bool strictOk, int ringHits, float slope, float maxSlope, bool planar, int rejectsBefore, int budgetHits) =>
            strictOk ? AcceptStrict
            : rejectsBefore >= RerollBudget && ringHits == 0 && budgetHits == 0 && slope < maxSlope && planar ? AcceptBudget
            : rejectsBefore >= GiveUpRolls ? GiveUp
            : Reroll;

        public static bool NeedBudgetCylinder(bool strictOk, int ringHits, int rejectsBefore) =>
            !strictOk && ringHits == 0 && rejectsBefore >= RerollBudget;

        // F11B (review major, case 22): chin-turret footprint. The native AI flies toward the touchdown and hovers on its own
        // heading near it, so the landing heading is predicted at roll time as the horizontal bearing aircraft -> touchdown
        // (beyond NoseHoverM) or the current heading (inside). The EOTurret (native part "nose", 100 kg) hangs NoseArmM ahead of the root with its bottom 0.84 m
        // above the gear plane; a Statics collider between NoseBandLoM and NoseBandHiM above the deck within +-NoseHalfM of the
        // predicted turret point rerolls the touchdown (F10E 22 d1: 1.32 m box under the turret; F6 22 d5 / F7 22 d2 0.85-1.32 m
        // features within 1 m). Strict and acceptBudget alike (NoseGate); the touchdown offset (<= 5.91 m) is NOT covered.
        // Arm = the contract EO scanner (EOTurret) position ahead of the root (markers.eoScanner.pos[1], 11.3 m; diag 11.25 m).
        public static readonly float NoseArmM = Mi26Constants.Markers.EoScanner.Pos.y;
        public const float NoseHalfM = 1.5f, NoseBandLoM = 0.7f, NoseBandHiM = 1.6f, NoseHoverM = 50f;

        public static Vector3 NoseDir(Vector3 from, Vector3 fwd, Vector3 td)
        {
            float dx = td.x - from.x, dz = td.z - from.z, m = (float)Math.Sqrt(dx * dx + dz * dz);
            if (m > NoseHoverM) return new Vector3(dx / m, 0f, dz / m);
            float fm = (float)Math.Sqrt(fwd.x * fwd.x + fwd.z * fwd.z);
            return fm > 1e-3f ? new Vector3(fwd.x / fm, 0f, fwd.z / fm) : Vector3.zero;
        }

        // Box of the turret footprint in the touchdown plane frame (fwd = dir projected on the plane); false = no heading.
        public static bool NoseBox(Vector3 td, Vector3 normal, Vector3 dir, float deck, out Vector3 centre, out Vector3 half, out Vector3 fwd)
        {
            float d = normal.x * dir.x + normal.y * dir.y + normal.z * dir.z;
            float fx = dir.x - normal.x * d, fy = dir.y - normal.y * d, fz = dir.z - normal.z * d, fm = (float)Math.Sqrt(fx * fx + fy * fy + fz * fz);
            centre = td; half = new Vector3(0f, 0f, 0f); fwd = new Vector3(0f, 0f, 0f);
            if (!(fm > 1e-2f)) return false;
            fwd = new Vector3(fx / fm, fy / fm, fz / fm);
            float h = deck + (NoseBandLoM + NoseBandHiM) * .5f;
            centre = new Vector3(td.x + normal.x * h + fwd.x * NoseArmM, td.y + normal.y * h + fwd.y * NoseArmM, td.z + normal.z * h + fwd.z * NoseArmM);
            half = new Vector3(NoseHalfM, (NoseBandHiM - NoseBandLoM) * .5f, NoseHalfM);
            return true;
        }

        // A hit nose footprint turns an accept or acceptBudget into a reroll; otherwise the action is unchanged.
        // F11C: used by FrozenDecide only (the roll-time noseHits is logged, not gating).
        public static string NoseGate(string action, int noseHits) => noseHits > 0 ? Reroll : action;

        // ---- F11C (RULINGS-F11 F11C item 1): low-footprint clearance at the frozen heading (Mi26LzGuard.Frozen). Runtime literals
        // (DELTA F11C-1: to airframe.json cargo.ai.lzGuard with DELTA F10-1 / F11-1 / F11B-1 in the next contract round).
        // Trigger: native hovers on its own heading near the touchdown; the check waits for a settled yaw rate (a visit that
        // starts inside 50 m after a take-off turns 12 deg/s for ~1 s: F10E 22 d2 82 -> 100 deg) or for the radar altitude to
        // fall below FrozenForceRaM (the hover-down starts inside 20 m at 20 m height, Mi26AiTuning.HoverHeight).
        public const float FrozenRangeM = 50f, FrozenYawRateDegS = 3f, FrozenForceRaM = 12f;
        public const string NoseBudget = "noseBudget";
        // Band above the deck along the fitted normal: bottom = lowest fixed non-gear hull bottom 0.60 m (Belly, hold floors;
        // Source/Art/Mi26_collision.hulls at the landed pose, A:/Mi26-work/f11c/analysis/lowparts.json) - 0.10 m (ride height
        // +-0.03 + 2 deg bank x 1.8 m half width); covers the turret (0.737 m) down to 1.2 deg nose down. Top 1.6 m (ruling).
        // The open ramp toe rests ON the deck by design (toe z -0.03): a static lower than 0.5 m under the toe is not seen (ramp
        // hinge unbreakable, drive loads bounded by cargo.doorStallGuard).
        public const float LowBandLoM = 0.5f, LowBandHiM = 1.6f;
        // Touchdown-offset allowance in the BODY frame (20 recorded AI touchdowns F6-F10E, diag/F11/touchdowns.json + FLT pose,
        // A:/Mi26-work/f11c/analysis/frozen.json): every offset lies to starboard, right 1.47-2.87 m except one 5.66 m (F6 22 d4),
        // forward -0.31..+0.52 except one 1.36 m. Allowance = p95 (nearest rank, 19th of 20) per side: right 2.9, fwd 0.6, aft 0.4,
        // port 0 (none observed); + DriftM 1.0 m on every side for the heading drift after the trigger (<= 4.7 deg at <= 11.8 m
        // arm = 0.97 m). The outlier (5.66 m right) is NOT covered: that touchdown relies on the soft touchdown.
        public const float AllowRightM = 2.9f, AllowPortM = 0f, AllowFwdM = 0.6f, AllowAftM = 0.4f, DriftM = 1.0f;
        // Body boxes (x starboard, y forward from the root, i.e. the rotor axis; hull extents below 1.6 m at the landed pose):
        // 0 nose group = FwdCabin 0.70, EOTurret 0.74, NoseBay 0.96, Vitebsk 1.32, Radome 1.43 (x +-2.29, y 6.05..11.82);
        // 1 belly = Belly + hold floors 0.60, hold walls / AftDoorL 1.35 (x +-1.82, y -6.25..6.05);
        // 2 aft = open-ramp toe arc 0..64.6 deg (toe on the deck) + clamshell arcs 0..100 deg 1.35 (x +-2.54, y -9.1..-6.04).
        public const int LowCount = 3;
        static readonly float[] LowX = { 2.29f, 1.82f, 2.54f }, LowY0 = { 6.05f, -6.25f, -9.1f }, LowY1 = { 11.82f, 6.05f, -6.03f };

        public static string LowName(int i) => i == 0 ? "nose" : i == 1 ? "belly" : i == 2 ? "aft" : null;

        public static float HorizDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        // Inside 50 m (global horizontal distance) AND (yaw rate settled OR low): run the frozen check now.
        public static bool FrozenDue(float distM, float yawRateDegS, float radarAlt) =>
            distM <= FrozenRangeM && (yawRateDegS <= FrozenYawRateDegS || radarAlt < FrozenForceRaM);

        // Horizontal unit heading of a forward vector (zero when vertical / NaN).
        public static Vector3 Heading(Vector3 fwd)
        {
            float m = (float)Math.Sqrt(fwd.x * fwd.x + fwd.z * fwd.z);
            return m > 1e-3f ? new Vector3(fwd.x / m, 0f, fwd.z / m) : Vector3.zero;
        }

        public static float HeadingDeg(Vector3 dir)
        {
            double a = Math.Atan2(dir.x, dir.z) * 180.0 / Math.PI;
            return (float)(a < 0 ? a + 360.0 : a);
        }

        // Box i of the low footprint in the touchdown plane frame (fwd = dir projected on the plane, right = Cross(normal, fwd));
        // the body extents grown by the allowance + drift; false = no heading.
        public static bool LowBox(int i, Vector3 td, Vector3 normal, Vector3 dir, float deck, out Vector3 centre, out Vector3 half, out Vector3 fwd)
        {
            centre = td; half = new Vector3(0f, 0f, 0f); fwd = new Vector3(0f, 0f, 0f);
            if (i < 0 || i >= LowCount) return false;
            float d = normal.x * dir.x + normal.y * dir.y + normal.z * dir.z;
            float fx = dir.x - normal.x * d, fy = dir.y - normal.y * d, fz = dir.z - normal.z * d, fm = (float)Math.Sqrt(fx * fx + fy * fy + fz * fz);
            if (!(fm > 1e-2f)) return false;
            fwd = new Vector3(fx / fm, fy / fm, fz / fm);
            var right = Vector3.Cross(normal, fwd);
            float x0 = -LowX[i] - DriftM - AllowPortM, x1 = LowX[i] + DriftM + AllowRightM;
            float y0 = LowY0[i] - DriftM - AllowAftM, y1 = LowY1[i] + DriftM + AllowFwdM;
            float cx = (x0 + x1) * .5f, cy = (y0 + y1) * .5f, h = deck + (LowBandLoM + LowBandHiM) * .5f;
            centre = td + normal * h + fwd * cy + right * cx;
            half = new Vector3((x1 - x0) * .5f, (LowBandHiM - LowBandLoM) * .5f, (y1 - y0) * .5f);
            return true;
        }

        // Frozen decision: clear (0) or untested (-1) -> accept; hit -> reroll, or noseBudget once FrozenBudget rerolls are spent.
        public static string FrozenDecide(int lowHits, int rejectsBefore) =>
            lowHits > 0 && rejectsBefore >= FrozenBudget ? NoseBudget : NoseGate(AcceptStrict, lowHits);

        // F11C: a new visit forgets the frozen key and the frozen count (generic: offline rows use plain keys).
        public static void ResetFrozen<TK>(Dictionary<TK, Vector3> frozen, Dictionary<TK, int> lowRejects, TK key)
        {
            if (key == null) return;
            frozen?.Remove(key);
            lowRejects?.Remove(key);
        }

        // Only a strict accept clears the rejected point and the count (F10E); acceptBudget and reroll keep them.
        public static bool ClearsRejects(string action) => action == AcceptStrict;

        public static int RejectsBefore(int count, float distFromLastRejectM) =>
            count < 0 || !(distFromLastRejectM <= ResetDistM) ? 0 : count;

        // F10E: a new visit forgets the key's accepted point, rejected point and count (generic: offline rows use plain keys).
        public static void ResetVisit<TK>(Dictionary<TK, Vector3> accepted, Dictionary<TK, Vector3> rejected, Dictionary<TK, int> rejects, TK key)
        {
            if (key == null) return;
            accepted?.Remove(key);
            rejected?.Remove(key);
            rejects?.Remove(key);
        }

        // F10E: remove the keys for which dead(key) is true, only when d holds more than `above` keys; returns the count removed.
        // Keys are collected first (the dictionary is never modified while it is enumerated).
        public static int Prune<TK, TV>(Dictionary<TK, TV> d, Func<TK, bool> dead, int above)
        {
            if (d == null || dead == null || d.Count <= above) return 0;
            List<TK> gone = null;
            foreach (var key in d.Keys)
                if (dead(key))
                {
                    if (gone == null) gone = new List<TK>();
                    gone.Add(key);
                }
            if (gone == null) return 0;
            foreach (var key in gone) d.Remove(key);
            return gone.Count;
        }
    }
}
