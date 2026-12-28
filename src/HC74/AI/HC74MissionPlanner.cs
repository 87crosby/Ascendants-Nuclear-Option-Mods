// HC74MissionPlanner: chooses where an AI HC-74 drops its cargo (design.json runtime.components.HC74TransportState.modes:
// CombatVehicle, LandSupply, NavalSupply, BaseRepair, Waiting).
//
// Priority (audit mc260-code 2.1, behaviour only):
//   1. BaseRepair  - the next cargo item's loaded WeaponMount name contains the heavy-repair token ("Dozer",
//                    HC74Config.Transport.BaseRepairMountNameTokens) or its unit carries a native Repairer
//                    (.baseRepairAlsoWhenCargoHasRepairer; no v2.0 own unit has one): nearest friendly, non-attached, enabled airbase with a
//                    disabled (destroyed) repairable Building (the MC-260 test, audit mc260-code.md 2.1); drop point on a
//                    deterministic sunflower spiral inside max(25 m, airbase radius x 0.25).
//                    Deliberate deviation (to be recorded in design.json): a repair payload is never sent toward the enemy; with
//                    no such airbase the mission is Waiting (airbase orbit, then landing after noMissionLandingDelay).
//   2. Land/NavalSupply - payload WeaponInfo.rearmGround / rearmShip: FactionHQ.RearmMissionController.TryGetUnitNeedingRearm;
//                    the point sits 30 m + unit radius toward the aircraft and tracks the unit.
//   3. CombatVehicle - nearest tracked ground enemy (FactionHQ.TryGetNearestGroundEnemy) with a standoff toward the aircraft
//                    of 60 m + 2 x radius + min(CombatAI.GetSafeStandoffDist, 10 km); a closer friendly mission objective
//                    (MissionPosition.TryGetClosestObjectivePosition) wins without standoff. Ground point found by up to 8
//                    samples within 750 m.
//   4. none        -> Waiting.
// Every ground point passes: vertical linecast +/-4000 m on PhysicsLayers.StaticsMask, above sea level, slope <= 35 deg, not on
// a Building, FactionHQ.IsDropZoneClear. All APIs are public (rt-work/il FactionHQ, MissionPosition, CombatAI, Airbase,
// Building, RearmMissionController). Runs at most every missionSearchInterval (5 s); not a per-step path.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HC74Runtime
{
    public enum HC74TransportMode { CombatVehicle, LandSupply, NavalSupply, BaseRepair, Waiting }

    internal struct HC74DropMission
    {
        public HC74TransportMode Mode;
        public GlobalPosition Point;
        /// <summary>Unit the point follows (resupply), else null.</summary>
        public Unit TrackedUnit;
        public float TrackedOffset;
        /// <summary>Airbase being repaired (BaseRepair), else null.</summary>
        public Airbase RepairAirbase;
        /// <summary>True when the point was registered with FactionHQ.RegisterDropZone.</summary>
        public bool Reserved;
        /// <summary>Why Plan() returned this mission (R7 RF-P5: one Info line per distinct result; run 18 went to Waiting with 2 items
        /// aboard and nothing said why).</summary>
        public string Reason;
        public bool Valid => Mode != HC74TransportMode.Waiting;
    }

    internal static class HC74MissionPlanner
    {
        /// <summary>Plan a mission for the next cargo item. Returns a Waiting mission when nothing applies.</summary>
        internal static HC74DropMission Plan(HC74AircraftController c)
        {
            var result = new HC74DropMission { Mode = HC74TransportMode.Waiting };
            var a = c.Aircraft;
            var hq = a != null ? a.NetworkHQ : null;
            var st = c.Stations;
            var station = st?.CargoStation;
            if (hq == null) { result.Reason = "no faction HQ"; return result; }
            if (station == null) { result.Reason = "no cargo station with ammo"; return result; }

            // 1. heavy-repair payload: only ever toward a damaged friendly airbase
            if (IsRepairPayload(st))
            {
                if (!TryFindRepairAirbase(a, hq, out var airbase)) { result.Reason = "repair payload: no damaged friendly airbase"; return result; }
                var counts = new int[5];
                if (TryFindRepairPoint(a, hq, airbase, out var p, counts))
                {
                    result.Mode = HC74TransportMode.BaseRepair;
                    result.Point = p;
                    result.RepairAirbase = airbase;
                    result.Reason = "repair " + airbase.name;
                }
                else result.Reason = "repair payload: no ground point at " + airbase.name + " (" + Rejections(counts) + ")";
                return result;
            }

            // 2. supplies
            var next = st.NextCargo;
            if (Cargo035.Rearms(next.Def(), out bool ships))
            {
                var rearm = hq.RearmMissionController;
                if (rearm != null && rearm.TryGetUnitNeedingRearm(ships, !ships, out var unit) && unit != null)
                {
                    result.Mode = unit is Ship ? HC74TransportMode.NavalSupply : HC74TransportMode.LandSupply;
                    result.TrackedUnit = unit;
                    result.TrackedOffset = HC74Config.AI.ResupplyOffsetBase + unit.maxRadius;
                    result.Point = TrackedPoint(a, unit, result.TrackedOffset);
                    result.Reason = "supply " + unit.unitName;
                }
                else result.Reason = rearm == null ? "supply payload: no rearm mission controller" : "supply payload: no unit needs rearm";
                return result;
            }

            // 3. combat vehicles / deployables
            GlobalPosition from = a.GlobalPosition();
            bool have = false;
            string what = null;
            GlobalPosition candidate = default;
            float candidateDist = float.MaxValue;
            if (hq.TryGetNearestGroundEnemy(from, out var nearest) && nearest != null && nearest.TryGetUnit(out var enemy) && enemy != null)
            {
                GlobalPosition enemyPos = nearest.lastKnownPosition;
                Vector3 toward = HC74AI.Flat(from - enemyPos);
                if (toward == Vector3.zero) toward = -HC74AI.TrackDirection(a);
                GlobalPosition p0 = enemyPos + toward * (HC74Config.AI.CombatStandoffBase + HC74Config.AI.CombatStandoffRadiusFactor * enemy.maxRadius);
                float standoff = Mathf.Min(CombatAI.GetSafeStandoffDist(p0, hq), HC74Config.AI.CombatStandoffMax);
                candidate = p0 + toward * standoff;
                candidateDist = FastMath.Distance(from, enemyPos);
                have = true;
                what = $"enemy {enemy.unitName} {candidateDist:F0} m, standoff {standoff:F0} m";
            }
            if (MissionPosition.TryGetClosestObjectivePosition(a, out var objective) && objective.Distance < candidateDist)
            {
                candidate = objective.Position;
                have = true;
                what = $"objective {objective.Distance:F0} m";
            }
            if (!have) { result.Reason = "no tracked ground enemy and no objective"; return result; }
            var rej = new int[5];
            if (TryFindGroundPoint(hq, candidate, HC74Config.AI.GroundDropSearchRadius, HC74Config.AI.GroundDropAttempts, out var ground, rej))
            {
                result.Mode = HC74TransportMode.CombatVehicle;
                result.Point = ground;
                result.Reason = what;
            }
            else result.Reason = $"{what}: no valid ground point in {HC74Config.AI.GroundDropAttempts} samples within {HC74Config.AI.GroundDropSearchRadius:F0} m ({Rejections(rej)})";
            return result;
        }

        static readonly Dictionary<UnitDefinition, bool> repairerCache = new Dictionary<UnitDefinition, bool>();

        /// <summary>Heavy-repair payload: the next item's mount name contains a design token ("Dozer",
        /// HC74Config.Transport.BaseRepairMountNameTokens) or, with .baseRepairAlsoWhenCargoHasRepairer, the item's unit prefab
        /// carries a native Repairer (none of the v2.0 own units). Cached per cargo definition; runs every missionSearchInterval at most.</summary>
        internal static bool IsRepairPayload(HC74Stations st)
        {
            if (st == null) return false;
            if (st.NextCargoMountNameContainsAny(HC74Config.Transport.BaseRepairMountNameTokens)) return true;
            if (!HC74Config.Transport.BaseRepairAlsoWhenCargoHasRepairer) return false;
            var def = st.NextCargo.Def();
            if (def == null) return false;
            if (!repairerCache.TryGetValue(def, out bool has))
            {
                var prefab = def.unitPrefab;
                has = prefab != null && prefab.GetComponentInChildren<Repairer>(true) != null;
                repairerCache[def] = has;
            }
            return has;
        }

        /// <summary>Point offset from a moving unit toward the aircraft (resupply).</summary>
        internal static GlobalPosition TrackedPoint(Aircraft a, Unit unit, float offset)
        {
            Vector3 toward = HC74AI.Flat(a.GlobalPosition() - unit.GlobalPosition());
            if (toward == Vector3.zero) toward = -HC74AI.TrackDirection(a);
            return unit.GlobalPosition() + toward * offset;
        }

        /// <summary>True while the airbase still has a disabled (destroyed) repairable building (MC-260 test "disabled Building
        /// with IsRepairable()", audit mc260-code.md 2.1; also the reuse test for the next pass).</summary>
        internal static bool AirbaseNeedsRepair(Airbase airbase, FactionHQ hq)
        {
            if (airbase == null || airbase.disabled || airbase.AttachedAirbase || airbase.CurrentHQ != hq) return false;
            var buildings = airbase.buildings;
            if (buildings == null) return false;
            for (int i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                if (b != null && b.disabled && b.IsRepairable()) return true;
            }
            return false;
        }

        static bool TryFindRepairAirbase(Aircraft a, FactionHQ hq, out Airbase best)
        {
            best = null;
            float bestSq = float.MaxValue;
            Vector3 p = a.transform.position;
            foreach (var airbase in hq.GetAirbases())
            {
                if (!AirbaseNeedsRepair(airbase, hq) || airbase.center == null) continue;
                float sq = (airbase.center.position - p).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = airbase; }
            }
            return best != null;
        }

        static bool TryFindRepairPoint(Aircraft a, FactionHQ hq, Airbase airbase, out GlobalPosition point, int[] rejections = null)
        {
            float radius = Mathf.Max(HC74Config.AI.BaseRepairMinRadius, airbase.GetRadius() * HC74Config.Transport.BaseRepairDropRadiusFraction);
            return TryFindGroundPoint(hq, airbase.center.GlobalPosition(), radius, HC74Config.Transport.BaseRepairDropPointAttempts, out point, rejections);
        }

        /// <summary>Ground-point rejection counts (RF-P5): no terrain hit, water, slope, building, drop zone taken.</summary>
        static string Rejections(int[] r) =>
            r == null || r.Length < 5 ? "" : $"no hit {r[0]}, water {r[1]}, slope {r[2]}, building {r[3]}, drop zone {r[4]}";

        /// <summary>Deterministic sunflower spiral (sample 0 = the centre): the first sample that passes the terrain and
        /// drop-zone tests wins.</summary>
        internal static bool TryFindGroundPoint(FactionHQ hq, GlobalPosition centre, float radius, int attempts, out GlobalPosition point, int[] rejections = null)
        {
            point = centre;
            float golden = HC74Config.AI.GoldenAngleDeg * Mathf.Deg2Rad;
            for (int i = 0; i < attempts; i++)
            {
                float r = i == 0 ? 0f : radius * Mathf.Sqrt(i / (float)Mathf.Max(attempts - 1, 1));
                float ang = i * golden;
                GlobalPosition sample = centre + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                int why = TestGroundPoint(hq, sample, out var ground);
                if (why < 0)
                {
                    point = ground;
                    return true;
                }
                if (rejections != null && why < rejections.Length) rejections[why]++;
            }
            return false;
        }

        /// <summary>-1 = usable; else the rejection: 0 no terrain hit, 1 water, 2 slope, 3 building, 4 drop zone not clear.</summary>
        static int TestGroundPoint(FactionHQ hq, GlobalPosition sample, out GlobalPosition ground)
        {
            ground = sample;
            Vector3 local = sample.ToLocalPosition();
            float h = HC74Config.AI.DropLinecastHalfHeight;
            local.y = Datum.LocalSeaY;
            if (!Physics.Linecast(local + Vector3.up * h, local - Vector3.up * h, out var hit, PhysicsLayers.StaticsMask)) return 0;
            if (hit.point.y <= Datum.LocalSeaY) return 1;
            if (Vector3.Angle(hit.normal, Vector3.up) > HC74Config.AI.MaxDropSlopeDeg) return 2;
            if (hit.collider != null && hit.collider.GetComponentInParent<Building>() != null) return 3;
            ground = hit.point.ToGlobalPosition();
            return hq.IsDropZoneClear(ground) ? -1 : 4;
        }
    }
}
