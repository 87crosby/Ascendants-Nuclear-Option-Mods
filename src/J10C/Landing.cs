using System;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace J10C
{
    // Called immediately before the game's ordinary control filter. The pilot
    // keeps its runway choice, traffic checks, gear sequence, steering and taxi route.
    internal static class Landing
    {
        // Bind the game's private enum once by name. No fixed ordinal or
        // per-physics-frame boxing, and no state shared between aircraft.
        static Func<AIPilotLandingState,bool> BindMode(string name)
        {
            var field = AccessTools.Field(typeof(AIPilotLandingState), "landingMode");
            var state = Expression.Parameter(typeof(AIPilotLandingState));
            var mode = Expression.Constant(Enum.Parse(field.FieldType, name));
            return Expression.Lambda<Func<AIPilotLandingState,bool>>(
                Expression.Equal(Expression.Field(state, field), mode), state).Compile();
        }
        static readonly Func<AIPilotLandingState,bool> OnFinal = BindMode("Stabilized_Approach");
        static readonly Func<AIPilotLandingState,bool> Rolling = BindMode("Touched_Down");
        static readonly AccessTools.FieldRef<AIPilotLandingState,Transform> Exit =
            AccessTools.FieldRefAccess<AIPilotLandingState,Transform>("runwayExitPoint");
        static readonly AccessTools.FieldRef<AIPilotLandingState,Airbase.Runway.RunwayUsage> Runway =
            AccessTools.FieldRefAccess<AIPilotLandingState,Airbase.Runway.RunwayUsage>("runwayUsage");
        static readonly AccessTools.FieldRef<AIPilotLandingState,float> ApproachSpeed =
            AccessTools.FieldRefAccess<AIPilotLandingState,float>("adjustedLandingSpeed");

        // In complex physics the wheels live on detached transform trees.
        // Keep only a weak association with this particular aircraft.
        sealed class Gear
        {
            readonly LandingGear[] legs;
            float lastContact = float.NegativeInfinity;
            internal Gear(Aircraft plane)
            {
                legs = plane.GetAllParts().Where(p => p).Select(p => p.transform).Append(plane.transform)
                    .Distinct().SelectMany(t => t.GetComponentsInChildren<LandingGear>(true)).Distinct().ToArray();
            }
            internal bool Loaded()
            {
                foreach (var leg in legs)
                    if (leg && leg.enabled && leg.WeightOnWheel(.01f)) { lastContact = Time.fixedTime; break; }
                return Time.fixedTime - lastContact < .6f;
            }
        }
        static readonly ConditionalWeakTable<Aircraft,Gear> GearByPlane = new ConditionalWeakTable<Aircraft,Gear>();
        static Gear ReadGear(Aircraft plane) => new Gear(plane);

        // The native taxi state does not request a road route until within
        // 20 m of its exit. During that gap its no-waypoint branch leaves
        // the final landing yaw applied, even on kilometre-long runways.
        internal static void FollowExit(AIPilotTaxiState __instance, Pilot __0,
            Transform ___exitTaxiPoint, Transform ___destinationPoint, bool ___toRunway,
            bool ___yielding, bool ___disembarking, float ___brakeUrgency)
        {
            if ((!___exitTaxiPoint && !___destinationPoint) || ___toRunway || ___yielding || ___disembarking ||
                !__0 || __0.playerControlled || __0.dead || __0.ejected || __0.currentState != __instance ||
                !__0.flightInfo.HasTakenOff || __0.AILandingState == null ||
                __instance.stuckTimerSpeedPercent > 1f || __instance.stuckTimerYawPercent > 1f) return;
            var a = __0.aircraft;
            if (!a || !Plugin.Definition || a.definition != Plugin.Definition || !a.LocalSim ||
                a.Player || a.disabled || !a.rb || a.gearState != LandingGear.GearState.LockedExtended ||
                a.radarAlt > .5f || a.pilots == null || a.pilots.Length == 0 || a.pilots[0] != __0) return;
            var use = Runway(__0.AILandingState);
            if (use.Runway == null || !use.Runway.airbase || use.Runway.airbase.AttachedAirbase) return;
            if (___destinationPoint)
            {
                // Native taxi can still be doing 15 m/s at the parking trigger.
                // Start slowing earlier. Never relax a traffic brake, change the
                // steering target, or initiate the parked/inventory transition.
                float remaining = Vector3.Distance(a.transform.position, ___destinationPoint.position);
                if (remaining > 130f) return;
                var input = a.GetInputs();
                float limit = Mathf.Sqrt(36f + 3f * Mathf.Max(0f,remaining-34f));
                float excess = a.speed - limit;
                input.throttle = Mathf.Min(input.throttle,Mathf.Clamp(.1f - .15f * excess,.01f,.5f));
                input.brake = Mathf.Max(input.brake,Mathf.Clamp01(.48f * excess));
                return;
            }
            var start = use.GetStart().position;
            var ahead = Vector3.ProjectOnPlane(use.GetDirection(), Vector3.up).normalized;
            var right = Vector3.Cross(Vector3.up, ahead);
            var offset = a.transform.position - start;
            var toExit = ___exitTaxiPoint.position - a.transform.position;
            float distance = Vector3.Dot(toExit, ahead);
            float cross = Vector3.Dot(offset, right);
            float along = Vector3.Dot(offset, ahead);
            if (along < 0 || along > use.Runway.Length || distance < 0 ||
                Mathf.Abs(Vector3.Dot(offset + toExit, right)) > use.Runway.GetWidth() * .5f) return;
            var controls = a.GetInputs();
            float side = Vector3.Dot(ahead, a.transform.right);
            float forward = Vector3.Dot(ahead, a.transform.forward);
            float heading = Mathf.Atan2(side, forward);
            float capture = Mathf.Atan2(cross, Mathf.Max(18f, 1.7f * a.speed));
            controls.yaw = Mathf.Clamp(1.55f * (heading - capture) - .37f * a.rb.angularVelocity.y, -.75f, .75f);
            if (___brakeUrgency > 0f) return;

            // Slow before the junction. The game owns the turn, road route,
            // crossing checks, service stop and inventory handoff.
            float desired = Mathf.Clamp(Mathf.Sqrt(36f + 4f * Mathf.Max(0f, distance - 32f)), 6f, 17f);
            if (Mathf.Abs(cross) > 3f || forward < .98f) desired = Mathf.Min(desired, 7f);
            controls.throttle = Mathf.Clamp(.13f + .15f * (desired - a.speed), .01f, .5f);
            controls.brake = Mathf.Clamp01(.4f * (a.speed - desired));
        }

        internal static void Filter(Aircraft a)
        {
            if (!a.LocalSim || a.Player || !a.rb || a.disabled || a.pilots == null || a.pilots.Length == 0) return;
            var pilot = a.pilots[0];
            if (!pilot || pilot.playerControlled || pilot.ejected || pilot.dead || pilot.aircraft != a ||
                !(pilot.currentState is AIPilotLandingState state)) return;
            if (!OnFinal(state) && !Rolling(state)) return;
            var use = Runway(state);
            if (use.Runway == null || !use.Runway.airbase || use.Runway.airbase.AttachedAirbase) return;
            if (Rolling(state))
            {
                // A distant cached exit can keep the landing state commanding
                // half throttle all the way to a standstill and ejection.
                // Re-evaluate at taxi speed so the native 2 s check can hand
                // off to taxi. It chooses the exit and manages registration.
                if (!Exit(state) || a.radarAlt > .25f || !use.Runway.AircraftOnRunway(a)) return;
                var ground = a.GetInputs();
                if (a.speed < 15f) Exit(state) = null;
                else if (ground.throttle > 0f)
                {
                    ground.throttle = 0f;
                    ground.brake = Mathf.Max(ground.brake, Mathf.InverseLerp(11f, 24f, a.speed) * .9f);
                }
                return;
            }
            var axis = use.GetDirection().normalized;
            var delta = use.GetTouchdownPoint() - a.GlobalPosition();
            var velocity = a.rb.velocity;
            float closing = Vector3.Dot(velocity, axis);
            if (closing < 40f) return;

            // The game scales landingSpeed by sqrt(mass / maximum weight).
            // A clean return at 40% fuel got 64 m/s and ran out of pitch
            // authority. Reference the measured clean return mass instead.
            float density = Mathf.Clamp(a.GetAirDensity() / LevelInfo.GetAirDensity(0f), .65f, 1.05f);
            float load = Mathf.Clamp(a.GetMass() / 10400f, .86f, 1.75f) / density;
            float target = Mathf.Clamp(80f * Mathf.Sqrt(load), 78f, 102f);
            ApproachSpeed(state) = target;
            if (a.gearState != LandingGear.GearState.LockedExtended) return;

            // Follow the selected runway's actual elevation, including slopes.
            // Use its extended centerline even before the threshold where the
            // terrain under the aircraft can be much lower than the pavement.
            float remaining = Vector3.Dot(delta, axis);
            float height = remaining * axis.y - delta.y - a.definition.spawnOffset.y;
            if (remaining > 2400f || height > 220f) return;
            float blend = Mathf.Clamp01((2400f - remaining) / 500f);
            float slope = .06f;
            float desired = -slope * closing + .24f * (remaining * slope - height);
            desired = Mathf.Clamp(desired, -8f, 2f);
            // Round out from the 6% slope to a gentle, positive wheel load.
            // Limit the sink rate even when the native aim crosses below ground.
            desired = Mathf.Max(desired, -1.25f - .26f * Mathf.Max(0f, height));
            float climb = velocity.y - closing * axis.y;
            float pitch = Mathf.DeltaAngle(0f, -a.transform.eulerAngles.x);
            // Ease the nose down on actual suspension compression. Staying in a
            // flare after the mains load can keep radar height above the native
            // 0.1 m rollout threshold for hundreds of metres.
            if (height < .75f && use.Runway.AircraftOnRunway(a) && GearByPlane.GetValue(a, ReadGear).Loaded())
            {
                var ground = a.GetInputs();
                ground.throttle = 0f;
                ground.pitch = Mathf.Clamp(.105f * (pitch + .75f), -.1f, .30f);
                return;
            }
            float airspeed = Mathf.Max(60f, Vector3.Dot(a.transform.forward,
                velocity - NetworkSceneSingleton<LevelInfo>.i.GetWind(a.GlobalPosition())));
            float trim = Mathf.Clamp(7.8f * load * 6400f / (airspeed * airspeed), 3f, 10.5f);
            float targetPitch = trim + Mathf.Atan2(desired + closing * axis.y, airspeed) * Mathf.Rad2Deg
                                + Mathf.Clamp(.80f * (desired - climb), -4f, 4f);
            var c = a.GetInputs();
            float command = Mathf.Clamp(.11f * (pitch - Mathf.Clamp(targetPitch, -6f, 10f)), -.65f, .65f);
            c.pitch = Mathf.Lerp(c.pitch, command, blend);
            if (height < 3f && remaining < 160f) c.throttle = 0f;
        }
    }
}
