using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// What the computer pilot of the game needs for a 30 m tandem. Its states and autopilots stay as they are; these hooks set limits around them, only for this
    /// aircraft and only on the computer that flies it. Source/QA/rotor_model.py (Pilot, Sim.limits) reads the constants and flies them.
    ///   transit      full collective would run into the speed limit: the lever is cut around FlightLimits.PilotSpeed
    ///   approach     AutoAim does not slow down in time; from SlowFrom on OwnHover flies in place of Autopilot.Hover
    ///                the transport state sinks from 500 m on and would touch 150 m short at 19 m/s: it keeps a height for its distance until it is over the spot
    ///   touchdown    2.5 m/s high up, less from SinkFree down: the aft wheels touch at SinkLow
    ///   landing zone the game asks one point for its slope: here the whole ground under both rotors has to be free and level
    ///   unloading    not before the wheels stand: a ramp that is on its way down would strike the ground first
    ///   take-off     not before the ramp is latched
    /// </summary>
    internal static class AiApproach
    {
        internal const float TransitBand = 6f, TransitLever = .1f;      // lever limit: 1 this far below PilotSpeed, TransitLever this far above
        internal const float TransitMost = .8f;                         // lever, computer pilot above 20 m/s
        internal const float TransitClimb = 6f;                         // m/s: the lever goes back to level flight as the climb gets there
        internal const float SlowFrom = 2800f;                          // m
        internal const float ApproachGain = 1.4f, NearGain = .35f;      // speed over the ground: gain x root of the distance, near the spot in proportion
        internal const float LeanSlow = .30f, LeanFast = .16f;          // tangent of the lean, below 15 m/s and above 45 m/s
        internal const float HeightGain = .3f, PilotClimb = 5f, PilotGain = .05f, SumGain = .02f, SumMost = .3f;       // climb rate by height error; lever by climb rate error
        internal const float GlideSlope = .1f, GlideLeast = 7f, GlideMost = 30f, OverSpot = 6f, OverSpeed = 2.5f;     // height over the spot by distance; sink when this near and this slow
        internal const float SinkLow = .9f, SinkHigh = 2.5f;            // m/s. The native auto hover ignores less than a tenth of the lever = .5 m/s
        internal const float SinkFrom = 2f, SinkFree = 9f;              // radar altitude between which the sink limit rises
        static readonly float[] CruiseSpeeds = { 0f, 20f, 40f, 60f, 75f, 90f };
        static readonly float[] CruiseLever = { .5f, .37f, .32f, .35f, .43f, .55f };       // lever in level flight
        const float StandHeight = .35f, StandSink = .25f;
        // Landing zone, metres: radius of both discs about the middle of the aircraft and a margin; how far anything may stand up there; how level the ground under the wheels is.
        const float ZoneRadius = 17f, ZoneHigh = 1.8f, WheelRadius = 6.5f, WheelStep = .55f;
        const int ZoneTries = 5, ZonePatience = 12;
        const float HoldMost = 40f, HoldHeight = 2f;

        sealed class Memory { internal CargoRamp ramp; internal bool looked; internal float held, flown = -9f, looked2 = -9f, ahead, sum; internal int misses; internal GlobalPosition last; }
        static readonly ConditionalWeakTable<Aircraft,Memory> memories = new ConditionalWeakTable<Aircraft,Memory>();
        static readonly ConditionalWeakTable<Aircraft,Memory>.CreateValueCallback Fresh = _ => new Memory();

        static bool Ours(Aircraft a) => a && Plugin.Definition && a.definition == Plugin.Definition;
        static Memory Of(Aircraft a)
        {
            var m = memories.GetValue(a, Fresh);
            if (!m.looked) { m.looked = true; m.ramp = a.GetComponentInChildren<CargoRamp>(true); }
            return m;
        }

        internal static void InstallHooks(Harmony h)
        {
            HarmonyMethod Own(string name) => new HarmonyMethod(typeof(AiApproach), name);
            h.Patch(AccessTools.DeclaredMethod(typeof(AutopilotHelo), nameof(AutopilotHelo.AutoAim),
                new[] { typeof(GlobalPosition), typeof(float), typeof(Vector3), typeof(Vector3), typeof(bool) }), prefix: Own(nameof(Slow)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Autopilot), nameof(Autopilot.Hover)), prefix: Own(nameof(OwnHover)));
            h.Patch(AccessTools.DeclaredMethod(typeof(AIHeloTakeoffState), nameof(AIHeloTakeoffState.FixedUpdateState)), prefix: Own(nameof(WaitForRamp)));
            h.Patch(AccessTools.DeclaredMethod(typeof(AIHeloTransportState), "DeployCargo"), prefix: Own(nameof(WaitForWheels)));
            h.Patch(AccessTools.DeclaredMethod(AccessTools.Inner(typeof(AIHeloTransportState), "TouchdownPlan"), "TryFindBetterTouchdownPoint"), prefix: Own(nameof(FindZone)));
        }

        /// <summary>From HoverAssist, in front of the native filter, when no player flies.</summary>
        internal static void Shape(Aircraft a, Rotors rotors, ControlInputs c)
        {
            float v = rotors.Airspeed;
            // AutoAim climbs with full lever and then drops the nose to 28 degrees to get back to its height.
            if (!a.IsAutoHoverEnabled()) c.throttle = Mathf.Min(c.throttle, FlightLimits.Table(CruiseSpeeds, CruiseLever, v) + Mathf.Max(TransitClimb - a.rb.linearVelocity.y, 0f) * PilotGain);
            if (v > 20f) c.throttle = Mathf.Min(c.throttle, Mathf.Lerp(TransitMost, TransitLever, Mathf.InverseLerp(FlightLimits.PilotSpeed - TransitBand, FlightLimits.PilotSpeed + TransitBand, v)));
        }

        // Parameter names are those of the game; Harmony finds them by name.
        static bool Slow(AutopilotHelo __instance, GlobalPosition toDestination, float altitudeHold)
        {
            var a = __instance.aircraft;
            if (!Ours(a)) return true;
            var state = a.pilots.Length > 0 && a.pilots[0] ? a.pilots[0].currentState : null;
            if (!(state is AIHeloLandingState) && !(state is AIHeloTransportState)) return true;
            Vector3 way = toDestination - a.GlobalPosition();
            way.y = 0f;
            if (way.sqrMagnitude > SlowFrom * SlowFrom || state is AIHeloTransportState && altitudeHold > 90f) return true;       // 200 m and more: a drop from the air, no landing
            __instance.Hover(toDestination, altitudeHold, a.transform.forward);
            return false;
        }

        /// <summary>
        /// Autopilot.Hover for this aircraft. The native law leans up to 27 degrees at any speed and moves the lever from stop to stop: 25 t would climb 40 m with the
        /// rotors overspeeding. This one brakes evenly along ApproachGain x root of the distance, leans less the faster it flies, looks at the ground ahead and moves the lever by climb rate.
        /// </summary>
        static bool OwnHover(Autopilot __instance, GlobalPosition destination, float altitudeHold, Vector3 aimDirection)
        {
            var a = __instance.aircraft;
            if (!Ours(a)) return true;
            var m = Of(a);
            var body = a.transform;
            var c = a.GetInputs();
            float dt = Time.fixedDeltaTime, now = Time.timeSinceLevelLoad;
            Vector3 v = a.rb.linearVelocity, way = destination - a.GlobalPosition();
            bool first = now - m.flown > .2f;
            Vector3 run = first ? Vector3.zero : (destination - m.last) / dt;
            if (run.sqrMagnitude > 900f) run = Vector3.zero;                // a new target, not a moving one
            m.last = destination; m.flown = now;
            float rise = way.y; way.y = 0f; run.y = 0f;
            float far = way.magnitude, speed = Mathf.Sqrt(v.x * v.x + v.z * v.z);

            // Where to: speed by distance, lean by the difference.
            Vector3 flat = new Vector3(v.x, 0f, v.z);
            Vector3 want = far > .01f ? way / far * Mathf.Min(ApproachGain * Mathf.Sqrt(far), NearGain * far) : Vector3.zero;
            Vector3 up = Vector3.up + Vector3.ClampMagnitude((want + run - flat) * .1f, Mathf.Lerp(LeanSlow, LeanFast, Mathf.InverseLerp(15f, 45f, speed)));
            var level = HoverAssist.Level(v - a.GetWindVelocity()) * Mathf.Deg2Rad;
            Vector3 ahead = Vector3.ProjectOnPlane(body.forward, Vector3.up).normalized;
            up += ahead * level.x + Vector3.Cross(Vector3.up, ahead) * level.y;
            Vector3 aim = speed > 25f ? flat : far > 60f ? way : aimDirection;

            // How high: over the target, the ground below and the ground ahead.
            if (now - m.looked2 > .5f) { m.looked2 = now; m.ahead = Ahead(a, flat, speed, way, far); }
            if (altitudeHold < -50f && (far > OverSpot || speed > OverSpeed && a.radarAlt > .5f * GlideLeast)) altitudeHold = Mathf.Clamp(far * GlideSlope, GlideLeast, GlideMost);
            float error = Mathf.Max(rise, -a.radarAlt);
            if (far > OverSpot) error = Mathf.Max(error, m.ahead - body.position.y);
            float climb = Mathf.Clamp((error + altitudeHold) * HeightGain, -Mathf.Lerp(SinkLow, SinkHigh, Mathf.InverseLerp(SinkFrom, SinkFree, a.radarAlt)), PilotClimb);
            if (a.IsAutoHoverEnabled())
            {
                c.throttle = Mathf.Clamp01(.5f + climb / Flight.ClimbSense);
                m.sum = float.NaN;
            }
            else
            {
                float cruise = FlightLimits.Table(CruiseSpeeds, CruiseLever, speed) + (climb - v.y) * PilotGain;
                if (first || float.IsNaN(m.sum)) m.sum = Mathf.Clamp(c.throttle - cruise, -SumMost, SumMost);
                m.sum = Mathf.Clamp(m.sum + (climb - v.y) * SumGain * dt, -SumMost, SumMost);
                c.throttle = Mathf.Clamp01(cruise + m.sum);
            }

            Vector3 spin = a.rb.transform.InverseTransformDirection(a.rb.angularVelocity);
            float Loop(float[] g, float e, float rate) => Mathf.Clamp(e * g[0] - rate * g[2], -1f, 1f) * 2f;
            c.pitch = Loop(Flight.HoverPitch, TargetCalc.GetAngleOnAxis(body.up, up, body.right), spin.x);
            c.yaw = Loop(Flight.HoverYaw, -.25f * TargetCalc.GetAngleOnAxis(aim, body.forward, body.up), spin.y);
            c.roll = Loop(Flight.HoverRoll, TargetCalc.GetAngleOnAxis(up, body.up, body.forward), -spin.z);
            a.FilterInputs();
            return false;
        }

        /// <summary>Highest ground on the next ten seconds of the way, local height.</summary>
        static float Ahead(Aircraft a, Vector3 flat, float speed, Vector3 way, float far)
        {
            var from = a.transform.position;
            float top = Datum.LocalSeaY;
            Vector3 along = speed > 10f ? flat / speed : far > 1f ? way / far : Vector3.zero;
            for (int i = 1; i <= 4; i++)
            {
                Vector3 at = from + along * Mathf.Min(Mathf.Max(speed, 10f) * 2.5f * i, far);
                at.y = Datum.LocalSeaY;
                if (Physics.Linecast(at + Vector3.up * 5000f, at - Vector3.up * 500f, out var hit, PhysicsLayers.AutopilotAvoid.value)) top = Mathf.Max(top, hit.point.y);
            }
            return top;
        }

        static bool WaitForRamp(Pilot pilot)
        {
            var a = pilot.aircraft;
            if (!Ours(a)) return true;
            var m = Of(a);
            bool wait = m.ramp && m.ramp.enabled && a.radarAlt < HoldHeight && a.speed < 3f && m.held < HoldMost && !(Doors.Of(a) is Doors doors && doors.RampStays);
            if (!wait)
            {
                if (a.radarAlt > HoldHeight) m.held = 0f;
                return true;
            }
            m.held += Time.fixedDeltaTime;
            var c = a.GetInputs();
            c.throttle = .05f; c.brake = 1f; c.pitch = 0f; c.roll = 0f; c.yaw = 0f;
            return false;
        }

        static readonly AccessTools.FieldRef<PilotBaseState,Aircraft> AircraftOf = AccessTools.FieldRefAccess<PilotBaseState,Aircraft>("aircraft");
        static bool WaitForWheels(AIHeloTransportState __instance)
        {
            var a = AircraftOf(__instance);
            return !Ours(a) || a.radarAlt > 10f || a.radarAlt < StandHeight || a.speed < 1f && Mathf.Abs(a.rb.linearVelocity.y) < StandSink;
        }

        // The native search asks for the slope at one point and for the distance to other drop zones. The candidate has to pass here first; if it does not, a few others
        // near the target are tried. After many misses the native rule alone decides: a poor place is better than an aircraft that circles for ever.
        static bool FindZone(GlobalPosition targetPosition, ref Vector3 queryPosition, ref Vector3 hitPoint, Aircraft aircraft, ref bool __result)
        {
            if (!Ours(aircraft)) return true;
            var m = Of(aircraft);
            if (m.misses >= ZonePatience) { m.misses = 0; return true; }
            for (int i = 0; i < ZoneTries; i++)
            {
                var from = queryPosition;
                if (i > 0)
                {
                    var off = Random.insideUnitCircle * (30f * (m.misses + i));
                    from = targetPosition.ToLocalPosition() + new Vector3(off.x, 4000f, off.y);
                }
                if (!Free(from)) continue;
                queryPosition = from; m.misses = 0;
                return true;
            }
            m.misses++;
            hitPoint = queryPosition; __result = false;
            return false;
        }

        /// <summary>Nothing taller than ZoneHigh under the rotors, level ground under the wheels, no water.</summary>
        static bool Free(Vector3 from)
        {
            if (!Hit(from, out var middle)) return false;
            for (int ring = 1; ring <= 4; ring++)
            {
                float r = ZoneRadius * ring / 4f;
                int n = 4 + 3 * ring;
                for (int k = 0; k < n; k++)
                {
                    float w = (k + .5f * ring) * 2f * Mathf.PI / n;
                    if (!Hit(from + new Vector3(Mathf.Sin(w) * r, 0f, Mathf.Cos(w) * r), out var p)) return false;
                    float step = p.y - middle.y;
                    if (step > ZoneHigh || r < WheelRadius && Mathf.Abs(step) > WheelStep) return false;
                }
            }
            return true;
        }
        static bool Hit(Vector3 from, out Vector3 point)
        {
            bool found = Physics.Raycast(from, Vector3.down, out var hit, 8000f, PhysicsLayers.StaticsMask);
            point = hit.point;
            return found && !WaterManager.IsUnderWater(hit.point);
        }
    }
}
