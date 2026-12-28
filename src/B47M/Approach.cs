using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Usage = Airbase.Runway.RunwayUsage;

namespace B47M
{
    // Guidance only. The pilot still owns the landing state, airfield selection,
    // traffic checks, runway reservation, abort, touchdown and taxi lifecycle.
    internal sealed class Approach
    {
        static readonly ConditionalWeakTable<AIPilotLandingState, Approach> flights =
            new ConditionalWeakTable<AIPilotLandingState, Approach>();
        static readonly MethodInfo change = AccessTools.Method(typeof(AIPilotLandingState), "SwitchMode");
        static object[] Mode(string name) => new[] { Enum.Parse(change.GetParameters()[0].ParameterType, name) };
        static readonly object[] intercept = Mode("Turning_to_Final"), final = Mode("Stabilized_Approach"),
                                 touchdown = Mode("Touched_Down"), abort = Mode("Aborting_Landing");
        const float Slope = .045f, MainHeight = 3.25f;
        readonly Aircraft a;
        readonly LandingGear front, aft;
        ApproachPath route;
        float terrain, nextLook, mass, nextMass;
        bool planned;

        Approach(Aircraft plane)
        {
            a = plane;
            var bogies = plane.GetAllParts().Where(p => p).SelectMany(p =>
                p.GetComponentsInChildren<LandingGear>(true)).Distinct().ToArray();
            front = bogies.FirstOrDefault(g => g.name == "gear_F_sprung");
            aft = bogies.FirstOrDefault(g => g.name == "gear_A_sprung");
        }

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AIPilotLandingState), "FixedUpdateState"),
                prefix: new HarmonyMethod(typeof(Approach), nameof(Guide)),
                postfix: new HarmonyMethod(typeof(Approach), nameof(Rollout)));
        }

        static bool Local(Pilot p)
        {
            if (!p || p.playerControlled || p.dead || p.ejected) return false;
            var plane = p.aircraft;
            return plane && plane.definition && plane.definition.jsonKey == "B47M" &&
                plane.LocalSim && !plane.Player && !plane.disabled && plane.rb;
        }

        static bool Guide(AIPilotLandingState __instance, Pilot pilot, Usage ___runwayUsage,
                          ref float ___alignedTime, ref Transform ___runwayExitPoint)
        {
            if (!Local(pilot) || pilot.currentState != __instance || ___runwayUsage.Runway == null ||
                !___runwayUsage.Runway.airbase || ___runwayUsage.Runway.airbase.AttachedAirbase) return true;
            var state = __instance;
            string mode = state.stateDisplayName;
            // Do not hand off at the first taxi intersection while still at
            // flying speed. Native taxi pathfinding resumes at rollout speed.
            if (mode == "Touched Down" && pilot.aircraft.speed > 19) ___runwayExitPoint = null;
            if (mode == "Joining Pattern")
            {
                flights.Remove(state);
                change.Invoke(state, intercept);
            }
            else if (mode != "Turning to Final" && mode != "Stabilized Approach") return true;

            // Native FinalTurn counts two short episodes of pointing at the
            // touchdown point, even on a crossing heading. Require the actual
            // extended centreline below before admitting stabilized flight.
            ___alignedTime = 0;
            if (!flights.TryGetValue(state, out var guidance))
            {
                guidance = new Approach(pilot.aircraft);
                flights.Add(state, guidance);
            }
            guidance.Fly(state, ___runwayUsage);
            return false;
        }

        void Fly(AIPilotLandingState state, Usage runway)
        {
            var axis = runway.GetDirection();
            float length = Vector3.ProjectOnPlane(axis, Vector3.up).magnitude;
            float grade = axis.y / Mathf.Max(length, 1);
            axis = Vector3.ProjectOnPlane(axis, Vector3.up).normalized;
            var right = Vector3.Cross(Vector3.up, axis);
            var tr = a.transform;
            var touch = runway.GetTouchdownPoint();
            var p = a.GlobalPosition() - touch;
            var v = a.rb.velocity;
            var ground = new Vector2(Vector3.Dot(v, right), Vector3.Dot(v, axis));
            var pos = new Vector2(Vector3.Dot(p, right), Vector3.Dot(p, axis));
            float d = -pos.y, x = pos.x, h = p.y - MainHeight;
            float height = h + d * grade;
            float track = Mathf.Atan2(ground.x, ground.y);
            float error = Mathf.Abs(track) * Mathf.Rad2Deg;
            float bank = Mathf.DeltaAngle(0, -tr.eulerAngles.z);
            float pitch = Mathf.DeltaAngle(0, -tr.eulerAngles.x);
            var rates = tr.InverseTransformDirection(a.rb.angularVelocity) * Mathf.Rad2Deg;
            var c = a.GetInputs();
            bool stable = state.stateDisplayName == "Stabilized Approach";
            if (stable && d < 450 && ((aft && aft.WeightOnWheel(.001f)) || (front && front.WeightOnWheel(.001f))))
            {
                change.Invoke(state, touchdown);
                return;
            }

            if (Time.time >= nextMass)
            {
                mass = a.GetMass();
                nextMass = Time.time + 1;
            }
            float density = Mathf.Sqrt(Mathf.Clamp(a.airDensity / 1.225f, .4f, 1.14f));
            var air = v - NetworkSceneSingleton<LevelInfo>.i.GetWind(a.GlobalPosition());
            float eas = air.magnitude * density;
            float reference = Mathf.Clamp(89f * Mathf.Sqrt(mass / 63300f), 72f, 103f);
            // The slow roll response of the swept wing calls for a long lead.
            float lead = Mathf.Clamp(ground.magnitude * 15, 900, 2800);
            if (!planned)
            {
                planned = true;
                // A late RTB from the threshold or a base leg is flown back
                // out to the intercept. Never dive or tighten the turn to fit.
                if (d < 7800 || Mathf.Abs(x) > d * .25f || error > 50 ||
                    h > d * .082f || eas > reference + 40)
                    route = new ApproachPath(pos, track, ground.magnitude);
            }
            Vector2 aim = new Vector2(-x, lead);
            float remaining = 0;
            if (route != null)
            {
                aim = route.Aim(pos, lead, out remaining);
                if (remaining < 700) route = null;
            }
            if (!stable && route == null && d >= 5200 && d <= 12500 &&
                Mathf.Abs(x) < Mathf.Min(260, d * .03f) && error < 9 && eas < reference + 33 &&
                h < d * .075f && Mathf.Abs(bank) < 16)
            {
                change.Invoke(state, final);
                stable = true;
            }
            if ((!stable && route == null && d < 5200) ||
                (stable && d < 1500 && (Mathf.Abs(x) > Mathf.Max(16, d * .045f) ||
                h > Mathf.Max(45, d * .093f) || eas > reference + 18 ||
                (d < 950 && a.gearState != LandingGear.GearState.LockedExtended) || d < -360)))
            {
                change.Invoke(state, abort);
                c.throttle = 1;
                c.brake = 0;
                return;
            }

            float distance = route == null ? d : 10800 + remaining;
            if (distance < 13700 && eas < 129 && a.gearState == LandingGear.GearState.LockedRetracted)
                a.SetGear(true);
            float aimHeight = Mathf.Clamp(distance * Slope, 0, 800);
            float flare = stable && d < 600 ? Mathf.SmoothStep(0, 1, Mathf.InverseLerp(16, 5, height)) : 0;
            float vs = Mathf.Clamp((aimHeight - h) * .16f -
                (distance < 17500 ? Slope * (route == null ? ground.y : ground.magnitude) : 0), -11, 17);
            // Clear intervening terrain in the pattern and on long final.
            if (distance > 1750)
            {
                if (Time.time >= nextLook)
                {
                    nextLook = Time.time + .2f;
                    terrain = 0;
                    var ahead = Vector3.ProjectOnPlane(v, Vector3.up).normalized;
                    for (int i = 0; i < 6; i++)
                    {
                        var from = tr.position + ahead * (i * 370) + Vector3.up * 2300;
                        if (Physics.Raycast(from, Vector3.down, out var hit, 10000f,
                            (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ExclusionZonesMask, QueryTriggerInteraction.Ignore))
                            terrain = Mathf.Max(terrain, hit.point.y - Datum.LocalSeaY);
                    }
                }
                float margin = Mathf.Lerp(54, 185, Mathf.InverseLerp(1750, 7000, distance));
                vs = Mathf.Max(vs, Mathf.Clamp((terrain + margin - a.GlobalPosition().y) * .18f, -15, 20));
            }
            if (stable && d < 1500) vs = Mathf.Clamp(vs, -6.5f, -.75f);
            vs = Mathf.Lerp(vs, grade * ground.y - 1.05f, flare);

            float target = Mathf.Clamp(reference + Mathf.Max(0, distance - 600) * .0022f, reference, 118);
            c.throttle = Mathf.Clamp01(.12f + .058f * (target - eas) + .028f * Mathf.Max(0, vs + 4)) * (1 - flare);
            c.brake = 0;
            c.customAxis1 = 0;
            float angleError = Mathf.DeltaAngle(track * Mathf.Rad2Deg, Mathf.Atan2(aim.x, aim.y) * Mathf.Rad2Deg);
            float acc = 2 * ground.sqrMagnitude / Mathf.Max(500, aim.magnitude) *
                Mathf.Sin(Mathf.Clamp(angleError, -85, 85) * Mathf.Deg2Rad);
            float limit = Mathf.Lerp(5, 38, Mathf.InverseLerp(400, 5500, distance));
            if (a.radarAlt < 75) limit = Mathf.Min(limit, 12);
            float desired = Mathf.Clamp(Mathf.Atan(acc / 9.81f) * Mathf.Rad2Deg, -limit, limit);
            if (stable && d < 2000)
                desired = Mathf.Lerp(desired, Mathf.Clamp(-.24f * x - 1.7f * ground.x, -6, 6),
                    Mathf.InverseLerp(2000, 1000, d));
            c.roll = Mathf.Clamp(.10f * (desired - bank) + .020f * rates.z, -.78f, .78f);
            c.yaw = 0;
            if (stable && height < 12 && d < 450)
            {
                float heading = Mathf.Atan2(Vector3.Dot(tr.forward, right), Vector3.Dot(tr.forward, axis)) * Mathf.Rad2Deg;
                c.yaw = Mathf.Clamp(-.015f * x - .047f * heading - .024f * rates.y, -.23f, .23f) * flare;
            }

            // Approximate flap-down trim around the observed 63 t / 94 m/s
            // condition, then close the loop on vertical speed and pitch rate.
            float load = mass / 63300f * 8836 / Mathf.Max(3600, eas * eas) /
                Mathf.Max(.65f, Mathf.Cos(bank * Mathf.Deg2Rad));
            float alpha = Mathf.Clamp(1.1f + 8.4f * (load - 1) + 5.4f * Mathf.InverseLerp(109, 143, eas), -4, 8);
            float path = Mathf.Atan2(vs, Mathf.Max(60, air.magnitude)) * Mathf.Rad2Deg;
            float command = Mathf.Clamp(alpha + path + .38f * (vs - v.y), -8, flare > 0 ? 7 : 15);
            c.pitch = Mathf.Clamp(-.19f * (command - pitch) - .043f * rates.x, -.78f, .60f);
        }

        static void Rollout(AIPilotLandingState __instance, Pilot pilot, Usage ___runwayUsage, float ___timeOnGround)
        {
            if (!Local(pilot) || pilot.currentState != __instance || __instance.stateDisplayName != "Touched Down" ||
                !flights.TryGetValue(__instance, out var guide)) return;
            var plane = guide.a;
            if (plane.speed < 15 && ___timeOnGround > 2)
            {
                if (pilot.AITaxiState == null) pilot.AITaxiState = new AIPilotTaxiState();
                ___runwayUsage.Runway.DeregisterLanding(plane);
                pilot.SwitchState(pilot.AITaxiState);
                return;
            }
            var axis = Vector3.ProjectOnPlane(___runwayUsage.GetDirection(), Vector3.up).normalized;
            var right = Vector3.Cross(Vector3.up, axis);
            float x = Vector3.Dot(plane.GlobalPosition() - ___runwayUsage.GetTouchdownPoint(), right);
            var tr = plane.transform;
            float heading = Mathf.Atan2(Vector3.Dot(tr.forward, right), Vector3.Dot(tr.forward, axis)) * Mathf.Rad2Deg;
            float pitch = Mathf.DeltaAngle(0, -tr.eulerAngles.x);
            var rates = tr.InverseTransformDirection(plane.rb.angularVelocity) * Mathf.Rad2Deg;
            var c = plane.GetInputs();
            c.throttle = 0;
            c.brake = Mathf.Clamp01((___timeOnGround - .24f) / 1.15f);
            c.yaw = Mathf.Clamp(-.021f * x - .064f * heading - .024f * rates.y, -.24f, .24f);
            c.roll = Mathf.Clamp(.043f * Mathf.DeltaAngle(0, tr.eulerAngles.z) + .013f * rates.z, -.38f, .38f);
            c.pitch = pitch > 1 ? Mathf.Clamp(.07f * pitch - .025f * rates.x, 0, .32f) : 0;
        }
    }
}
