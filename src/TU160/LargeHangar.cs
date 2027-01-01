// The game's own large hangar (hangar_large1 of 0.35: door 80 m wide and 20 m high, 79 m deep, 23.5 m high inside). The Tu-160 fits in it and
// starts from it. The same file serves all large aircraft; only the values marked "this aircraft" differ.
// 1. The hangar offers the aircraft, for players and AI.
// 2. Hangars it does not fit in never offer it, and where a base has a large hangar the other hangars leave the aircraft to it.
// 3. An AI pilot rolls straight out of the door until the wings are clear of the building. The game lets it turn after 10 m, which is still
//    inside, and a wing or the nose then meets the front wall.
// 4. On the taxiway such an AI pilot steers fully in corners and gives enough throttle to keep a heavy aircraft rolling, and it drops route points
//    that lie inside its turning circle. The game has it drive around such a point for good. Where the route starts beside the hangar and then
//    runs back across its front, the aircraft joins it in front of the door instead of driving the loop.
// 5. The door stays open until the whole aircraft is out. The game closes it as soon as the middle of the aircraft is one aircraft length away from
//    its stand; the tail of most of these is still up to 24 m inside then, and the door comes down on it when the aircraft is slow or stops.
// 6. It waits short of the runway while another aircraft is still lining up there.
// 7. The longest ones (B-36M, B-52H, C-17) start the turn onto the runway before its middle line. The game has them roll straight up to the line and
//    turn there; they then swing 30 to 50 m past it, over the edge, and the B-36M once did not get out of the grass again.
// 8. The heaviest ones (B-36M, B-52H, Tu-95, Tu-160) leave the ground late at full load. Where the runway is too short for that, an AI pilot gets the
//    lightest of the standard loads, and does not start at all where even that is not enough. Players choose for themselves.
// XL Hangar is not needed. Where it is installed and a base has one, it goes first, as before.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using RoadPathfinding;
using UnityEngine;

namespace TU160Runtime
{
    internal static class LargeHangar
    {
        const string Me = "TU160";                                    // this aircraft
        static readonly string[] Never = { "hangar_med" };                 // this aircraft: hangars of the game it does not fit in
        internal const string Large = "hangar_large1", XL = "hangar_xl";
        const float Front = 42f, Back = -45f;                         // metres from the middle of the hangar: outside of the door, behind the back wall

        static class Ai                                                // members of the game's AI pilot; if an update renames one, only RollOut stops
        {
            internal static readonly AccessTools.FieldRef<PilotBaseState, ControlInputs> Inputs = AccessTools.FieldRefAccess<PilotBaseState, ControlInputs>("controlInputs");
            internal static readonly AccessTools.FieldRef<AIPilotTaxiState, PathfindingAgent> Agent = AccessTools.FieldRefAccess<AIPilotTaxiState, PathfindingAgent>("pathfinder");
            internal static readonly AccessTools.FieldRef<AIPilotTaxiState, Transform> Goal = AccessTools.FieldRefAccess<AIPilotTaxiState, Transform>("destinationPoint");
            internal static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> ToRunway = AccessTools.FieldRefAccess<AIPilotTaxiState, bool>("toRunway");
            internal static readonly AccessTools.FieldRef<AIPilotTaxiState, float> SlowFor = AccessTools.FieldRefAccess<AIPilotTaxiState, float>("stuckTimerSpeed");
            internal static readonly AccessTools.FieldRef<AIPilotTaxiState, float> TurnFor = AccessTools.FieldRefAccess<AIPilotTaxiState, float>("stuckTimerYaw");
            internal static readonly AccessTools.FieldRef<PathfindingAgent, List<GlobalPosition>> Route = AccessTools.FieldRefAccess<PathfindingAgent, List<GlobalPosition>>("waypoints");
            internal static readonly AccessTools.FieldRef<PathfindingAgent, List<Node>> Nodes = AccessTools.FieldRefAccess<PathfindingAgent, List<Node>>("nodes");
            internal static readonly Func<PathfindingAgent, List<Node>, List<GlobalPosition>> Next =
                AccessTools.MethodDelegate<Func<PathfindingAgent, List<Node>, List<GlobalPosition>>>(AccessTools.Method(typeof(PathfindingAgent), "GetNextWaypoints"));
        }
        static class Start                                             // the same for the take-off; separate, so that a change there does not stop RollOut
        {
            internal static readonly AccessTools.FieldRef<AIPilotTakeoffState, Airbase.Runway.RunwayUsage?> Runway = AccessTools.FieldRefAccess<AIPilotTakeoffState, Airbase.Runway.RunwayUsage?>("runwayUsage");
        }
        const float Full = 1850f, Light = 1850f;                  // this aircraft: metres of runway an AI pilot needs with the heaviest and the lightest load; 0: always enough
        static readonly bool Long = false;                            // this aircraft
        static Action<string> warn; static bool stopped, loose;

        internal static void Install(Harmony harmony, Action<string> log)
        {
            warn = log;
            void Patch(Type type, string method, string prefix, string postfix)
            {
                try
                {
                    harmony.Patch(AccessTools.DeclaredMethod(type, method), prefix != null ? new HarmonyMethod(typeof(LargeHangar), prefix) : null,
                        postfix != null ? new HarmonyMethod(typeof(LargeHangar), postfix) { priority = Priority.Last } : null);
                }
                catch (Exception e) { log(Me + " large hangar: " + type.Name + "." + method + " stays as in the game: " + e.Message); }
            }
            Patch(typeof(Hangar), "Awake", nameof(Offer), null);
            Patch(typeof(Hangar), nameof(Hangar.CanSpawnAircraft), null, nameof(Accept));
            if (Never.Length > 0) Patch(typeof(Hangar), nameof(Hangar.GetAvailableAircraft), null, nameof(Listed));
            Patch(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState), null, nameof(RollOut));
            Patch(typeof(Hangar), "DoorSequenceNormal", nameof(DoorStaysOpen), null);
            if (Full > 0f) Patch(typeof(Hangar), nameof(Hangar.TrySpawnAircraft), nameof(Room), null);
            if (Long) Patch(typeof(AIPilotTakeoffState), nameof(AIPilotTakeoffState.FixedUpdateState), null, nameof(LineUp));
        }

        static bool Mine(UnitDefinition d) => d && d.jsonKey == Me;
        internal static string Kind(Hangar h) => h && h.attachedUnit && h.attachedUnit.definition ? h.attachedUnit.definition.jsonKey : null;

        static void Offer(Hangar __instance, ref AircraftDefinition[] ___availableAircraft)
        {
            if (Kind(__instance) != Large || ___availableAircraft == null || Array.Exists(___availableAircraft, Mine)) return;
            var me = Encyclopedia.i && Encyclopedia.i.aircraft != null ? Encyclopedia.i.aircraft.Find(Mine) : null; if (!me) return;
            var more = new AircraftDefinition[___availableAircraft.Length + 1]; ___availableAircraft.CopyTo(more, 0); more[more.Length - 1] = me;
            ___availableAircraft = more;
        }

        static void Listed(Hangar __instance, ref AircraftDefinition[] __result)
        {
            if (__result != null && Array.IndexOf(Never, Kind(__instance)) >= 0 && Array.Exists(__result, Mine)) __result = Array.FindAll(__result, d => !Mine(d));
        }

        static void Accept(Hangar __instance, AircraftDefinition definition, ref bool __result)
        {
            if (!__result || !Mine(definition)) return;
            string kind = Kind(__instance); if (kind == Large || kind == XL) return;
            if (Array.IndexOf(Never, kind) >= 0 || Taken(__instance.parentAirbase)) __result = false;
        }

        /// <summary>A standing large or XL hangar at the base that takes this aircraft, busy or not.</summary>
        static bool Taken(Airbase airbase)
        {
            if (!airbase || airbase.hangars == null) return false;
            foreach (var h in airbase.hangars)
            {
                if (!h || h.Disabled) continue;
                string kind = Kind(h); if (kind != Large && kind != XL) continue;
                var list = h.GetAvailableAircraft(); if (list != null && Array.Exists(list, Mine)) return true;
            }
            return false;
        }

        static bool Room(Hangar __instance, Player player, AircraftDefinition definition, ref Loadout loadout, ref float fuelLevel, ref Airbase.TrySpawnResult __result)
        {
            if (player || !Mine(definition)) return true;
            try
            {
                float near = float.MaxValue, length = 0f; var runways = __instance.parentAirbase ? __instance.parentAirbase.runways : null; if (runways == null) return true;
                foreach (var runway in runways)                                                 // the nearest one, as the AI pilot chooses it
                    if (runway != null && runway.Takeoff && runway.GetDistance(__instance.transform).Distance is float far && far < near) { near = far; length = runway.Length; }
                if (length <= 0f || length >= Full) return true;
                if (length < Light) { __result = default; return false; }
                StandardLoadout best = null; float least = float.MaxValue; var manager = definition.unitPrefab.GetComponent<Aircraft>().weaponManager; var hq = __instance.attachedUnit.NetworkHQ;
                foreach (var load in definition.aircraftParameters.StandardLoadouts)
                {
                    if (load == null || load.disabled || load.loadout == null || !load.AllowedByHQ(manager, hq)) continue;
                    float mass = 0f; foreach (var mount in load.loadout.mounts) if (mount.WeaponMount) mass += mount.WeaponMount.mass;
                    if (mass > 0f && mass < least) { least = mass; best = load; }
                }
                if (best != null) { loadout = best.loadout; fuelLevel = Mathf.Min(fuelLevel, best.FuelRatio); }
            }
            catch (Exception e) { warn(Me + ": an AI pilot starts with the load the game gave it: " + e); }
            return true;
        }

        /// <summary>maxRadius: how far the middle of the aircraft has to be from its stand before the door closes.</summary>
        static void DoorStaysOpen(Hangar __instance, ref float maxRadius)
        {
            if (Kind(__instance) != Large) return;
            try
            {
                var spawned = AccessTools.Field(typeof(Hangar), "spawnedObject").GetValue(__instance) as GameObject; var aircraft = spawned ? spawned.GetComponent<Aircraft>() : null;
                if (aircraft && Mine(aircraft.definition)) maxRadius = Mathf.Max(maxRadius, Front + aircraft.definition.length * .7f);
            }
            catch (Exception e) { warn(Me + " large hangar: the door closes as in the game: " + e); }
        }

        static void RollOut(AIPilotTaxiState __instance, Pilot pilot)
        {
            if (stopped) return;
            try { Roll(__instance, pilot); }
            catch (Exception e) { stopped = true; warn(Me + " large hangar: AI pilots taxi as in the game from now on: " + e); }
        }

        static void Roll(AIPilotTaxiState __instance, Pilot pilot)
        {
            if (!pilot || pilot.playerControlled || pilot.currentState != __instance || pilot.flightInfo.HasTakenOff) return;
            var aircraft = pilot.aircraft; if (!aircraft || !aircraft.IsServer || aircraft.disabled || !Mine(aircraft.definition)) return;
            var hangar = aircraft.NetworkspawningHangar; if (Kind(hangar) != Large || hangar.Disabled) return;
            var here = hangar.transform.InverseTransformPoint(aircraft.transform.position); float clear = Front + aircraft.definition.width * 0.4f;
            var inputs = Ai.Inputs(__instance); var drive = Drives.GetOrCreateValue(aircraft); bool near = here.z >= Back && here.z < clear + 60f && Mathf.Abs(here.x) <= 65f;
            if (near && aircraft.speed > 6f) inputs.brake = 1f;                              // leaves room for the turn onto the taxiway
            inputs.throttle = drive.Throttle(inputs.throttle, inputs.brake, aircraft.speed, Time.fixedDeltaTime);
            if (!near || here.z >= clear) { if (near) Enter(__instance, hangar, here.z, drive); Corner(__instance, aircraft, inputs, drive); Hold(__instance, aircraft, inputs, drive); return; }
            // straight for a point on the middle line 35 m ahead. Gently: above 0.4 the game slows the aircraft to a walk.
            var way = hangar.transform.TransformPoint(new Vector3(0f, 0f, here.z + 35f)) - aircraft.transform.position; way.y = 0f; var look = aircraft.transform.forward; look.y = 0f;
            inputs.yaw = Mathf.Clamp(Vector3.SignedAngle(look, way, Vector3.up) / 20f, -.35f, .35f);
        }

        static void LineUp(AIPilotTakeoffState __instance, Pilot pilot)
        {
            if (loose) return;
            try { Turn(__instance, pilot); }
            catch (Exception e) { loose = true; warn(Me + ": AI pilots turn onto the runway as in the game from now on: " + e); }
        }

        /// <summary>A turn of 20 m radius that ends on the middle line: full steering from the moment the rest of the turn needs the distance that is left.
        /// Before that, and once the aircraft looks along the runway, the game steers.</summary>
        static void Turn(AIPilotTakeoffState state, Pilot pilot)
        {
            const float Radius = 20f;
            if (!pilot || pilot.playerControlled || pilot.currentState != state) return;
            var aircraft = pilot.aircraft; if (!aircraft || !aircraft.IsServer || aircraft.disabled || !Mine(aircraft.definition) || aircraft.radarAlt > 1f || aircraft.speed > 15f) return;
            var use = Start.Runway(state); if (!use.HasValue || use.Value.Runway == null) return;
            var along = use.Value.GetDirection(); along.y = 0f; along.Normalize(); var look = aircraft.transform.forward; look.y = 0f; look.Normalize();
            float off = Vector3.SignedAngle(look, along, Vector3.up); if (Mathf.Abs(off) < 20f || Mathf.Abs(off) > 150f) return;
            var gap = use.Value.Runway.Start.position - aircraft.transform.position; gap.y = 0f; gap -= along * Vector3.Dot(gap, along);      // to the middle line, straight across
            var across = (look - along * Vector3.Dot(look, along)).normalized;                                                              // the way the aircraft crosses it
            if (Vector3.Dot(gap, across) > Radius * (1f - Mathf.Cos(off * Mathf.Deg2Rad))) return;
            aircraft.GetInputs().yaw = Mathf.Sign(off) * Mathf.Clamp(1f - (aircraft.speed - 5f) * .08f, .45f, 1f);
        }

        static readonly ConditionalWeakTable<Aircraft, Drive> Drives = new ConditionalWeakTable<Aircraft, Drive>();

        static void Corner(AIPilotTaxiState state, Aircraft aircraft, ControlInputs inputs, Drive drive)
        {
            var agent = Ai.Agent(state); var points = agent == null ? null : Ai.Route(agent); if (points == null || points.Count < 1) return;
            var at = aircraft.GlobalPosition(); var look = aircraft.transform.forward; look.y = 0f; look.Normalize();
            float dx = points[0].x - at.x, dz = points[0].z - at.z;
            inputs.yaw = Drive.Yaw(inputs.yaw, Vector3.SignedAngle(look, new Vector3(dx, 0f, dz), Vector3.up), aircraft.speed);
            if (!drive.Missed(dx, dz, look.x, look.z, aircraft.speed, Time.fixedDeltaTime) || points.Count < 2) return;      // the last point is the take-off spot: never skipped
            while (points.Count > 1 && Drive.Inside(points[0].x - at.x, points[0].z - at.z, look.x, look.z, drive.Radius)) points.RemoveAt(0);
        }

        /// <summary>The game sends an aircraft onto the runway as soon as it is its own radius and 12 m away from the start, whoever is still lining up there.
        /// With wings this wide the two then touch: stay short of it until the one ahead is rolling or gone, two minutes at the most.</summary>
        static void Hold(AIPilotTaxiState state, Aircraft aircraft, ControlInputs inputs, Drive drive)
        {
            var goal = Ai.Goal(state); if (!goal || !Ai.ToRunway(state) || drive.Held > 120f) return;
            var at = aircraft.transform.position; if (Vector3.Distance(goal.position, at) > aircraft.maxRadius + 35f) return;
            foreach (var other in UnitRegistry.allUnits)
            {
                if (!(other is Aircraft ahead) || ahead == aircraft || ahead.disabled || ahead.radarAlt > 5f || ahead.speed > 40f) continue;
                if (ahead.pilots == null || ahead.pilots.Length == 0 || !(ahead.pilots[0]?.currentState is AIPilotTakeoffState)) continue;
                if (Vector3.Distance(ahead.transform.position, at) > aircraft.maxRadius + ahead.maxRadius + 120f) continue;
                inputs.brake = 1f; inputs.throttle = 0f; Ai.SlowFor(state) = 0f; Ai.TurnFor(state) = 0f; drive.Held += Time.fixedDeltaTime; return;
            }
        }

        /// <summary>From the door onto the route.</summary>
        static void Enter(AIPilotTaxiState state, Hangar hangar, float here, Drive drive)
        {
            var agent = Ai.Agent(state); var points = agent == null ? null : Ai.Route(agent); if (points == null) return;
            Vector3 At(int i) => hangar.transform.InverseTransformPoint(points[i].ToLocalPosition());
            if (!drive.Joined && points.Count > 0)
            {
                drive.Joined = true; var first = At(0);
                if (Mathf.Abs(first.x) > Mathf.Max(0f, first.z - here))                        // more to the side than ahead, or behind
                {
                    var nodes = Ai.Nodes(agent); float length = 0f; int cross = -1; var where = Vector3.zero;
                    for (int i = 1; length < 500f; i++)
                    {
                        for (int guard = 0; i >= points.Count && nodes.Count > 0 && guard < 20; guard++) points.AddRange(Ai.Next(agent, nodes));
                        if (i >= points.Count) break;
                        Vector3 a = At(i - 1), b = At(i); length += Vector3.Distance(a, b); if (a.x < 0f == b.x < 0f) continue;
                        var p = Vector3.Lerp(a, b, a.x / (a.x - b.x)); if (p.z > here + 5f && p.z < here + 150f) { cross = i; where = p; }
                    }
                    if (cross > 0)
                    {   // aim a little further along the route, so that the turn onto it starts early
                        points.RemoveRange(0, cross); float left = 40f;
                        while (points.Count > 1 && Vector3.Distance(where, At(0)) < left) { left -= Vector3.Distance(where, At(0)); where = At(0); points.RemoveAt(0); }
                        points.Insert(0, hangar.transform.TransformPoint(Vector3.MoveTowards(where, At(0), left)).ToGlobalPosition());
                    }
                }
            }
            // points that lie behind the aircraft by now would turn it back to the door
            while (points.Count > 1 && At(0).z < here && At(1).z > At(0).z + 1f) points.RemoveAt(0);
        }

        /// <summary>How one heavy aircraft takes the corners. Plain arithmetic.</summary>
        sealed class Drive
        {
            const double Aside = .42, Settle = 8, Tightest = 20, Widest = 130;                 // 25 degrees; seconds until a turn is as tight as it gets; metres
            double last = double.NaN, rate, best = Widest, turning; int side; float extra; internal bool Joined; internal float Held;
            internal double Radius => best;

            /// <summary>The game gives about 20 % throttle in a turn and removes an aircraft that stays below 1 m/s for 30 s. The throttle rises slowly,
            /// up to the game's own taxi limit, until the aircraft rolls.</summary>
            internal float Throttle(float given, float brake, float speed, float dt)
            {
                if (brake > .01f || given <= .01f) { extra = 0f; return given; }
                if (speed < 1.5f && given > .1f) extra += .04f * dt; else if (speed > 2f) extra -= .04f * dt;
                extra = Mathf.Clamp(extra, 0f, .5f); return Mathf.Max(given, Mathf.Min(.5f, given + extra));
            }

            /// <summary>off: angle to the point ahead in degrees, right is positive; yaw: what the game gives. Never less than that, never the other way.</summary>
            internal static float Yaw(float yaw, double off, double speed)
            {
                double corner = Math.Max(0, Math.Min(1, (Math.Abs(off) - 15) / 20)), most = Math.Max(.45, Math.Min(1, 1 - (speed - 5) * .08));   // gently while it is fast
                if (corner <= 0 || yaw * off <= 0 || Math.Abs(yaw) >= most) return yaw;
                return (float)(Math.Sign(yaw) * Math.Min(most, Math.Abs(yaw) * (1 + 1.8 * corner)));
            }

            /// <summary>True when the point lies inside the circle the aircraft drives while it turns that way as hard as it can.</summary>
            internal static bool Inside(double dx, double dz, double hx, double hz, double radius)
            {
                double ahead = dx * hx + dz * hz, aside = Math.Abs(dx * hz - dz * hx) - radius; return ahead * ahead + aside * aside < .81 * radius * radius;
            }

            /// <summary>dx, dz: from the aircraft to the point; hx, hz: the way it looks. True when the point can no longer be reached in this turn.</summary>
            internal bool Missed(double dx, double dz, double hx, double hz, double speed, double dt)
            {
                double head = Math.Atan2(hx, hz), error = Math.IEEERemainder(Math.Atan2(dx, dz) - head, 2 * Math.PI);
                if (!double.IsNaN(last) && dt > 0) rate += (Math.IEEERemainder(head - last, 2 * Math.PI) / dt - rate) * Math.Min(1, dt * 2);
                last = head; int now = Math.Abs(error) > Aside && speed > 1 && Math.Abs(rate) > .015 && Math.Sign(rate) == Math.Sign(error) ? Math.Sign(error) : 0;
                if (now == 0 || now != side) { side = now; turning = 0; best = Widest; return false; }
                turning += dt; best = Math.Max(Tightest, Math.Min(best, speed / Math.Abs(rate)));
                return turning > Settle && Inside(dx, dz, hx, hz, best);
            }
        }
    }
}
