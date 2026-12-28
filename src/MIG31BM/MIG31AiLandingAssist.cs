// MIG31AiLandingAssist (Polish087, MiG-31BM 0.1.57):
// Clean, coordinated AI-only landing assist for locally simulated AI MiG-31BMs in AIPilotLandingState.
// Works WITH native AutopilotPlane (never fights coordinated pitch/roll):
//   1. Pattern terrain-hold compensation (counters AutopilotPlane.cs:46 low-speed altitudeHold collapse)
//      and attitude/speed-gated ventral airbrake discipline (never deploys below 118 m/s, 60 m AGL,
//      -5.5 deg pitch, or 1.5 deg AoA so belly speedbrake nose-down moment never causes dive/pitch upset).
//   2. Unified smooth ILS localizer-capture intercept + 3.2 deg glideslope & max -7 deg descent FPA cap
//      across Turning_to_Final and off-axis Stabilized_Approach (eliminates 500 m centerline overshoots,
//      steep negative-AoA tuck-under dives from high pattern entries, and Trident Reach terrain dips).
//   3. Density-compensated IAS approach speed, horizontal glideslopeCorrection zeroing, widened
//      AutopilotPlane stabilized bank cap (countering AutopilotPlane.cs:98 19.5 deg Clamp bug),
//      speed-gated below-glideslope energy/thrust guard, and threshold-gated flare.
//   4. Gear-down protection during low-altitude Aborting_Landing (counters AIPilotLandingState.cs:457),
//      plus rollout wings-level damping, centerline steering, and anti-stuck AITaxiState handoff.
// Strictly AI-only (a.LocalSim && a.Player == null); player-piloted aircraft are never touched.
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace MIG31.Runtime
{
    internal static class MIG31AiLandingAssist
    {
        const int ModeJoiningPattern = 0;
        const int ModeTurningToFinal = 1;
        const int ModeStabilizedApproach = 2;
        const int ModeTouchedDown = 4;
        const int ModeAbortingLanding = 5;

        static readonly FieldInfo LandingModeField = AccessTools.Field(typeof(AIPilotLandingState), "landingMode");
        static readonly FieldInfo AdjustedLandingSpeedField = AccessTools.Field(typeof(AIPilotLandingState), "adjustedLandingSpeed");
        static readonly FieldInfo RunwayUsageField = AccessTools.Field(typeof(AIPilotLandingState), "runwayUsage");
        static readonly FieldInfo GlideslopeCorrField = AccessTools.Field(typeof(AIPilotLandingState), "glideslopeCorrection");
        static readonly FieldInfo TouchdownTimeField = AccessTools.Field(typeof(AIPilotLandingState), "touchdownTime");
        static readonly FieldInfo TimeOnGroundField = AccessTools.Field(typeof(AIPilotLandingState), "timeOnGround");
        static readonly FieldInfo ExitPointField = AccessTools.Field(typeof(AIPilotLandingState), "runwayExitPoint");
        static readonly AccessTools.FieldRef<Autopilot,bool> EngineDamage = AccessTools.FieldRefAccess<Autopilot,bool>("engineDamage");
        static readonly MethodInfo SwitchModeMethod = AccessTools.Method(typeof(AIPilotLandingState), "SwitchMode");
        static readonly object TurnFinalModeArg = BuildModeArg(ModeTurningToFinal);
        static readonly object StableModeArg = BuildModeArg(ModeStabilizedApproach);
        static readonly object AbortModeArg = BuildModeArg(ModeAbortingLanding);

        static object BuildModeArg(int val)
        {
            if (LandingModeField == null || !LandingModeField.FieldType.IsEnum) return null;
            return Enum.ToObject(LandingModeField.FieldType, val);
        }

        sealed class StateData
        {
            public bool loggedActive;
            public float rolloutLowSpeedSec;
            public float brakeSmoothed;
            public int goArounds;
        }

        static readonly ConditionalWeakTable<Aircraft, StateData> States = new ConditionalWeakTable<Aircraft, StateData>();
        static bool errorLogged;

        static bool IsAiMig31(Aircraft a)
        {
            return a != null && a.LocalSim && a.Player == null && a.definition != null &&
                   string.Equals(a.definition.jsonKey, "MIG31BM", StringComparison.Ordinal);
        }

        // Prevent AIPilotLandingState.AbortingLanding (line 457) from retracting landing gear below 35 m AGL or while still descending!
        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetGear), new Type[] { typeof(bool) })]
        static class PatchSetGearSafety
        {
            static bool Prefix(Aircraft __instance, bool deployed)
            {
                if (deployed || !IsAiMig31(__instance)) return true;
                var pilots = __instance.pilots;
                if (pilots == null || pilots.Length == 0 || pilots[0] == null) return true;
                if (!(pilots[0].currentState is AIPilotLandingState)) return true;
                bool lowOrDescending = __instance.radarAlt < 35f || (__instance.rb != null && __instance.rb.linearVelocity.y < 1.5f);
                return !lowOrDescending;
            }
        }

        // Clamp any destination aimpoint so AutopilotPlane never commands steeper than maxDescentTan (~7 deg down)
        // preventing negative-AoA tuck-under dives when arriving high above glideslope!
        static Vector3 ClampMaxDescentAngle(Vector3 pos, Vector3 destLocal, float maxDescentTan)
        {
            Vector3 horiz = destLocal - pos;
            horiz.y = 0f;
            float hDist = Mathf.Max(horiz.magnitude, 80f);
            float minY = pos.y - hDist * maxDescentTan;
            if (destLocal.y < minY) destLocal.y = minY;
            return destLocal;
        }

        // Cooperative AutopilotPlane.AutoAim prefix for AI MiG-31BM landings:
        //   - Joining_Pattern: restores safe terrain-follow altitudeHold (220 m nominal).
        //   - Turning_to_Final & off-axis Stabilized_Approach: unified smooth ILS localizer-capture intercept
        //     + 3.2-3.5 deg glideslope + -7 deg max descent FPA cap + AGL floor.
        //   - Stabilized_Approach: narrows the native 65 deg bank cap to 35 deg above 28 m AGL, tapers to wings-level near ground,
        //     enforces 3.0 deg glideslope floor and -7 deg max descent cap.
        //   - Aborting_Landing: crisp +14 deg climb aimpoint and low-altitude wings-level cap.
        [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim))]
        static class PatchAutoAim
        {
            static void Prefix(
                AutopilotPlane __instance,
                ref GlobalPosition toDestination,
                ref bool aimVelocity,
                ref float bankAllowed,
                ref bool followTerrain,
                ref float altitudeHold)
            {
                if (__instance == null) return;
                var a = __instance.aircraft;
                if (!IsAiMig31(a)) return;
                var pilots = a.pilots;
                if (pilots == null || pilots.Length == 0 || pilots[0] == null) return;
                if (!(pilots[0].currentState is AIPilotLandingState ls) || LandingModeField == null) return;
                try
                {
                    int mode = Convert.ToInt32(LandingModeField.GetValue(ls));

                    if (mode == ModeJoiningPattern)
                    {
                        // Counter the low-speed altitudeHold shrink without climbing way up to 500 m!
                        // Game 0.35 shrinks it only after an engine loss (Autopilot.engineDamage).
                        if(followTerrain && !(EngineDamage!=null && EngineDamage(__instance)))
                            altitudeHold=Mathf.Max(altitudeHold,220f);
                        else if(followTerrain && a.rb && a.cockpit)
                        {
                            // AutopilotPlane scales the requested clearance by 0.1..1 at pattern speeds.
                            // Match its wind-relative forward speed so 220 m survives that scaling.
                            var level=NetworkSceneSingleton<LevelInfo>.i;
                            var wind=level ? level.GetWind(a.GlobalPosition()) : Vector3.zero;
                            float v=Vector3.Dot(a.cockpit.xform.forward,a.rb.linearVelocity-wind);
                            float reference=Mathf.Max(1f,a.GetAircraftParameters().landingSpeed);
                            float scale=Mathf.Lerp(.1f,1f,v/reference-.9f);
                            altitudeHold=Mathf.Max(altitudeHold,220f/scale);
                        }
                        return;
                    }

                    if (mode == ModeTurningToFinal)
                    {
                        if (TryGetRunwayFrame(ls, out _, out var axis, out var right, out _, out var tdPos))
                        {
                            Vector3 pos = a.transform.position;
                            Vector3 offTd = pos - tdPos;
                            float along = Vector3.Dot(new Vector3(offTd.x, 0f, offTd.z), axis);
                            float cross = Vector3.Dot(new Vector3(offTd.x, 0f, offTd.z), right);
                            if (along < -450f)
                            {
                                // Account for lateral inertia. Begin rolling level before reaching the
                                // centreline, especially after a perpendicular entry to the circuit.
                                float side=Vector3.Dot(a.rb.linearVelocity,right);
                                float aimCross=Mathf.Clamp(-3.5f*side,-320f,320f);
                                float leadAlong=Mathf.Clamp(480f+.69f*Mathf.Abs(cross),480f,1600f);
                                float aimAlong=along+leadAlong;
                                Vector3 aimLocal=tdPos+axis*aimAlong+right*aimCross;
                                float gs=tdPos.y+Mathf.Clamp(-aimAlong*.060f+5f,14f,290f);
                                float agl=a.radarAlt;
                                float floor=Mathf.Min(125f,-along*.05f);
                                aimLocal.y=Mathf.Max(gs,pos.y+Mathf.Min(100f,(floor-agl)*1.3f));
                                aimLocal=ClampMaxDescentAngle(pos,aimLocal,.128f);
                                toDestination = aimLocal.ToGlobalPosition();
                                aimVelocity = true;
                                followTerrain = false;
                                // Limit high-bank pull-through in level or climbing turns.
                                // Game 0.35 takes bankAllowed as it is (0.34.6 multiplied it by .72, or .3 while sinking).
                                bankAllowed=a.rb.linearVelocity.y > -3.7f ? 50f : 40f;
                            }
                        }
                        return;
                    }

                    if (mode == ModeStabilizedApproach)
                    {
                        float alt = a.radarAlt;
                        if (alt > 28f)
                        {
                            bankAllowed=35f;
                        }
                        else if (alt > 8f)
                        {
                            bankAllowed = Mathf.Lerp(8f, 30f, (alt - 8f) / 20f);
                        }
                        else
                        {
                            // Below 8 m AGL: nearly wings-level (<= 6 deg) for clean main-gear touchdown
                            bankAllowed = Mathf.Min(bankAllowed, 6f);
                        }

                        if (TryGetRunwayFrame(ls, out _, out var axis, out var right, out var startPos, out var tdPos))
                        {
                            Vector3 pos = a.transform.position;
                            Vector3 offStart = pos - startPos; offStart.y = 0f;
                            float alongStart = Vector3.Dot(offStart, axis);
                            Vector3 offTd = pos - tdPos; offTd.y = 0f;
                            float alongTd = Vector3.Dot(offTd, axis);
                            float cross = Vector3.Dot(offTd, right);
                            Vector3 destLocal = toDestination.ToLocalPosition();

                            // Continuous lateral lead avoids switching steering laws at 80 m.
                            // Preserve the native glide path while closing on the centreline.
                            if(alongTd < -320f && a.rb)
                            {
                                float side=Vector3.Dot(a.rb.linearVelocity,right);
                                float forward=Mathf.Max(1f,Vector3.Dot(destLocal-pos,axis));
                                float lead=Mathf.Clamp(380f+.65f*Mathf.Abs(cross),380f,1450f);
                                float xz=Mathf.Clamp01((Mathf.Abs(cross)+3f*Mathf.Abs(side)-5f)/65f)
                                         *Mathf.Clamp01((-alongTd-320f)/400f);
                                Vector3 point=tdPos+axis*(alongTd+lead)-right*Mathf.Clamp(3.2f*side,-260f,260f);
                                point.y=pos.y+Mathf.Clamp((destLocal.y-pos.y)/Mathf.Max(150f,forward),-.13f,.14f)*lead;
                                destLocal=Vector3.Lerp(destLocal,point,xz);
                            }

                            if (alongStart < -220f)
                            {
                                float aimBeforeTd = Mathf.Max(0f, -Vector3.Dot(destLocal - tdPos, axis));
                                float minAimY = tdPos.y + aimBeforeTd * 0.052f + 2f;
                                if (destLocal.y < minAimY) destLocal.y = minAimY;
                                if (alongStart < -350f && alt < 40f)
                                {
                                    destLocal.y = Mathf.Max(destLocal.y, pos.y + (46f - alt) * 1.5f);
                                }
                            }

                            // Altitude-tapered descent cap: up to 10.5 deg high (catches high-alt glideslopes like Crosswind 950m),
                            // tapering smoothly to 6 deg at 30 m and 4 deg below 25 m (zero negative-AoA tuck-under & soft roundout!)
                            float maxDescTan = alt > 80f ? 0.185f : (alt > 30f ? Mathf.Lerp(0.105f, 0.185f, (alt - 30f) / 50f) : 0.070f);
                            destLocal = ClampMaxDescentAngle(pos, destLocal, maxDescTan);
                            // Round out through AutoAim before FilterInputs. Only raise the
                            // target to arrest a fast descent, never command a dive to the strip.
                            if (alt < 32f && alongStart > -340f && alongTd < 350f && a.rb)
                            {
                                float sink = Mathf.Clamp(1.25f + .16f * alt, 1.25f, 6f);
                                float lead = Mathf.Clamp(Vector3.Dot(destLocal - pos, axis), 140f, 400f);
                                float correction = Mathf.Clamp((-a.rb.linearVelocity.y - sink)*1.5f, 0f, 9f);
                                float roundOut = pos.y - lead * sink / Mathf.Max(90f, a.speed) + correction;
                                destLocal.y = Mathf.Max(destLocal.y, roundOut);
                            }
                            toDestination = destLocal.ToGlobalPosition();
                        }
                        return;
                    }

                    if (mode == ModeAbortingLanding)
                    {
                        Vector3 vel = a.rb != null ? a.rb.linearVelocity : a.transform.forward * 100f;
                        vel.y = 0f;
                        if (vel.sqrMagnitude < 1f) vel = a.transform.forward;
                        vel.y = 0f;
                        vel.Normalize();
                        Vector3 climbAim = a.transform.position + vel * 1000f + Vector3.up * 220f;
                        toDestination = climbAim.ToGlobalPosition();
                        followTerrain = false;
                        if (a.radarAlt < 25f) bankAllowed = Mathf.Min(bankAllowed, 12f);
                    }
                }
                catch (Exception e) { LogOnce(e); }
            }
        }

        [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState))]
        static class PatchLandingFixedUpdate
        {
            static void Prefix(AIPilotLandingState __instance, Pilot pilot)
            {
                if (__instance == null || pilot == null) return;
                var a = pilot.aircraft;
                if (!IsAiMig31(a)) return;
                try { BeforeNative(__instance, a); }
                catch (Exception e) { LogOnce(e); }
            }

            static void Postfix(AIPilotLandingState __instance, Pilot pilot)
            {
                if (__instance == null || pilot == null) return;
                var a = pilot.aircraft;
                if (!IsAiMig31(a)) return;
                try { AfterNative(__instance, pilot, a); }
                catch (Exception e) { LogOnce(e); }
            }
        }

        static void LogOnce(Exception e)
        {
            if (errorLogged) return;
            errorLogged = true;
            Plugin.Log?.LogWarning("MiG-31 AI landing assist fallback (native controls kept): " + e.Message);
        }

        static float ComputeTargetApproachTas(Aircraft a)
        {
            // Authentic MiG-31BM approach speed with strong lift/AoA margin:
            //   ~95 m/s light (30 t), ~100 m/s normal (33 t), ~109 m/s heavy armed (40 t),
            //   density-compensated for high-altitude airbases (e.g. Crosswind 950 m).
            float mass = a.GetMass();
            float maxW = Mathf.Max(a.definition.aircraftInfo.maxWeight, 10000f);
            float iasBase = Mathf.Sqrt(Mathf.Clamp(mass / maxW, 0.45f, 1.10f)) * 118f;
            iasBase = Mathf.Clamp(iasBase, 93f, 117f);
            float altMsl = Mathf.Max(0f, (float)a.GlobalPosition().y);
            float rhoRatio = Mathf.Exp(-altMsl / 8500f);
            float tas = iasBase / Mathf.Sqrt(Mathf.Clamp(rhoRatio, 0.55f, 1.0f));
            return Mathf.Clamp(tas, 93f, 125f);
        }

        static bool TryGetRunwayFrame(AIPilotLandingState state, out Airbase.Runway.RunwayUsage usage, out Vector3 axis, out Vector3 right, out Vector3 startPos, out Vector3 tdPos)
        {
            usage = default;
            axis = right = startPos = tdPos = Vector3.zero;
            if (RunwayUsageField == null) return false;
            usage = (Airbase.Runway.RunwayUsage)RunwayUsageField.GetValue(state);
            if (usage.Runway == null) return false;
            axis = usage.GetDirection();
            axis.y = 0f;
            if (axis.sqrMagnitude < 1e-4f) return false;
            axis.Normalize();
            right = Vector3.Cross(Vector3.up, axis).normalized;
            startPos = usage.GetStart().position;
            tdPos = usage.GetTouchdownPoint().ToLocalPosition();
            return true;
        }

        static void BeforeNative(AIPilotLandingState state, Aircraft a)
        {
            if (LandingModeField == null || AdjustedLandingSpeedField == null) return;
            int mode = Convert.ToInt32(LandingModeField.GetValue(state));
            float targetTas = ComputeTargetApproachTas(a);
            AdjustedLandingSpeedField.SetValue(state, targetTas);

            // If Joining_Pattern brings the jet straight down the final approach corridor without tripping native's
            // 2s JoinPattern sphere check, enter Turning_to_Final cleanly instead of flying an unnecessary 3 km bonus orbit!
            if (mode == ModeJoiningPattern && SwitchModeMethod != null && TurnFinalModeArg != null &&
                TryGetRunwayFrame(state, out _, out var jAxis, out var jRight, out _, out var jTdPos))
            {
                Vector3 offTd = a.transform.position - jTdPos; offTd.y = 0f;
                float along = Vector3.Dot(offTd, jAxis);
                float absCross = Mathf.Abs(Vector3.Dot(offTd, jRight));
                Vector3 flatFwd = a.transform.forward; flatFwd.y = 0f;
                if (along > -4800f && along < -1200f && absCross < 450f && flatFwd.sqrMagnitude > 1e-4f &&
                    Vector3.Angle(jAxis, flatFwd.normalized) < 35f)
                {
                    SwitchModeMethod.Invoke(state, new[] { TurnFinalModeArg });
                    mode = ModeTurningToFinal;
                }
            }

            // The native two-second checks can skip the capture window entirely.
            // Only accept a converging track. If still turning on short final, climb
            // away through the native abort state instead of aiming behind the plane.
            if (mode==ModeTurningToFinal && a.rb && SwitchModeMethod!=null &&
                TryGetRunwayFrame(state,out var runway,out var axis,out var right,out _,out var tdPos))
            {
                var offset=a.transform.position-tdPos;
                float distance=-Vector3.Dot(offset,axis);
                float cross=Vector3.Dot(offset,right);
                float side=Vector3.Dot(a.rb.linearVelocity,right), forward=Vector3.Dot(a.rb.linearVelocity,axis);
                if (distance<3400f && distance>480f && forward>65f && Mathf.Abs(side)<forward*.25f &&
                    Mathf.Abs(cross)<135f && Mathf.Abs(cross+side*4f)<85f && StableModeArg!=null)
                {
                    SwitchModeMethod.Invoke(state,new[]{StableModeArg});
                    mode=ModeStabilizedApproach;
                }
                else if(distance<=650f && AbortModeArg!=null)
                {
                    Plugin.Log?.LogInfo("MiG-31 AI missed final turn on "+runway.GetName()+" index "+runway.Runway.index+
                        ", cross="+cross.ToString("0.0")+" m. Going around.");
                    SwitchModeMethod.Invoke(state,new[]{AbortModeArg});
                    return;
                }
            }

            // Eliminate native horizontal glideslopeCorrection integrator windup (root cause of 25-50 m S-turn overshoots!).
            if (mode == ModeStabilizedApproach && GlideslopeCorrField != null)
            {
                Vector3 gc = (Vector3)GlideslopeCorrField.GetValue(state);
                gc.x = 0f;
                gc.z = 0f;
                gc.y = Mathf.Clamp(gc.y, -3.0f, 3.0f);
                GlideslopeCorrField.SetValue(state, gc);
            }
        }

        static void AfterNative(AIPilotLandingState state, Pilot pilot, Aircraft a)
        {
            if (LandingModeField == null) return;
            var rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) return;

            int mode = Convert.ToInt32(LandingModeField.GetValue(state));
            var st = States.GetOrCreateValue(a);
            if (!st.loggedActive)
            {
                st.loggedActive = true;
                Plugin.Log?.LogInfo("MiG-31 AI landing assist active on " + a.UniqueName + " (mass=" + a.GetMass().ToString("0") + " kg).");
            }

            var tf = a.transform;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 wind = level != null ? level.GetWind(tf.GlobalPosition()) : Vector3.zero;
            Vector3 airVel = rb.linearVelocity - wind;
            float tas = airVel.magnitude;
            float fwdAir = Vector3.Dot(tf.forward, airVel);
            float radarAlt = a.radarAlt;
            if (float.IsNaN(tas) || float.IsInfinity(tas) || float.IsNaN(radarAlt)) return;

            float targetTas = ComputeTargetApproachTas(a);
            Vector3 localVel = tf.InverseTransformDirection(airVel);
            float aoaDeg = Mathf.Atan2(-localVel.y, Mathf.Max(1f, localVel.z)) * Mathf.Rad2Deg;
            Vector3 localAngVel = tf.InverseTransformDirection(rb.angularVelocity);
            float bankRightDeg = -Mathf.Atan2(tf.right.y, tf.up.y) * Mathf.Rad2Deg;
            float rollRateRightDeg = -localAngVel.z * Mathf.Rad2Deg;
            float pitchUpDeg = Mathf.Asin(Mathf.Clamp(tf.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float pitchRateUpDeg = -localAngVel.x * Mathf.Rad2Deg;
            float yawRateRightDeg = localAngVel.y * Mathf.Rad2Deg;

            // Attitude gate for airborne ventral airbrake: NEVER deploy when pitched nose-down or at low/negative AoA!
            bool safeAirbrakeAttitude = pitchUpDeg > -5.5f && aoaDeg > 1.5f;

            bool hasRunway = TryGetRunwayFrame(state, out var usage, out var axis, out var right, out var startPos, out var tdPos);

            // -----------------------------------------------------------------
            // 1. JOINING PATTERN: Bleed cruise speed early with throttle + safe high-speed airbrake
            // -----------------------------------------------------------------
            if (mode == ModeJoiningPattern)
            {
                st.rolloutLowSpeedSec = 0f;
                float patTarget = targetTas + 28f; // ~128-136 m/s
                float err = fwdAir - patTarget;
                bool lowEnergy = fwdAir < patTarget + 4f && (radarAlt < 110f || aoaDeg > 10.0f || (rb.linearVelocity.y < -8.0f && fwdAir < targetTas + 12f));
                if (lowEnergy)
                {
                    inputs.throttle = Mathf.Max(inputs.throttle, 0.72f);
                    st.brakeSmoothed = Mathf.MoveTowards(st.brakeSmoothed, 0f, 3.0f * Time.fixedDeltaTime);
                    inputs.brake = st.brakeSmoothed;
                }
                else
                {
                    if (err > 0f)
                    {
                        float tCap = Mathf.Clamp(0.45f - err * 0.05f, 0f, 0.72f);
                        if (inputs.throttle > tCap) inputs.throttle = tCap;
                    }
                    float wantBrake = (safeAirbrakeAttitude && fwdAir > 135f && radarAlt > 110f && err > 5f)
                        ? Mathf.Clamp((err - 5f) * 0.038f, 0f, 0.80f) : 0f;
                    st.brakeSmoothed = Mathf.MoveTowards(st.brakeSmoothed, wantBrake, 1.8f * Time.fixedDeltaTime);
                    inputs.brake = st.brakeSmoothed;
                }
                return;
            }

            // -----------------------------------------------------------------
            // 2. TURNING TO FINAL: Smooth energy-protected turn onto localizer, drop gear early
            // -----------------------------------------------------------------
            if (mode == ModeTurningToFinal)
            {
                st.rolloutLowSpeedSec = 0f;
                float distToTd = hasRunway ? Vector3.Distance(tf.position, tdPos) : 3000f;
                float turnTarget = targetTas + Mathf.Clamp((distToTd - 900f) * 0.008f, 10f, 24f);
                float err = fwdAir - turnTarget;
                bool needEnergy = fwdAir < turnTarget + 5f && (radarAlt < 110f || aoaDeg > 9.8f || Mathf.Abs(bankRightDeg) > 32f || (rb.linearVelocity.y < -7.5f && fwdAir < targetTas + 12f));
                if (needEnergy)
                {
                    inputs.throttle = Mathf.Max(inputs.throttle, Mathf.Clamp(0.68f - err * 0.045f, 0.50f, 0.90f));
                    st.brakeSmoothed = Mathf.MoveTowards(st.brakeSmoothed, 0f, 3.0f * Time.fixedDeltaTime);
                    inputs.brake = st.brakeSmoothed;
                }
                else
                {
                    if (err > 0f)
                    {
                        float tCap = Mathf.Clamp(0.45f - err * 0.055f, 0f, 0.70f);
                        if (inputs.throttle > tCap) inputs.throttle = tCap;
                    }
                    else if (err < -4f)
                    {
                        inputs.throttle = Mathf.Max(inputs.throttle, Mathf.Clamp(0.50f - err * 0.06f, 0.50f, 0.88f));
                    }
                    float wantBrake = (safeAirbrakeAttitude && fwdAir > 128f && radarAlt > 100f && err > 6f)
                        ? Mathf.Clamp((err - 6f) * 0.038f, 0f, 0.76f) : 0f;
                    st.brakeSmoothed = Mathf.MoveTowards(st.brakeSmoothed, wantBrake, 1.8f * Time.fixedDeltaTime);
                    inputs.brake = st.brakeSmoothed;
                }

                if (tas < 150f && a.gearState == LandingGear.GearState.LockedRetracted)
                    a.SetGear(true);
                return;
            }

            // -----------------------------------------------------------------
            // 3. STABILIZED APPROACH: Speed-gated glideslope energy guard, crisp speed bleed, wings-level finish, gentle flare
            // -----------------------------------------------------------------
            if (mode == ModeStabilizedApproach)
            {
                st.rolloutLowSpeedSec = 0f;
                if (a.gearState == LandingGear.GearState.LockedRetracted)
                    a.SetGear(true);

                float tdt = TouchdownTimeField != null ? (float)TouchdownTimeField.GetValue(state) : 10f;
                Vector3 offStart = hasRunway ? (tf.position - startPos) : Vector3.zero; offStart.y = 0f;
                float alongStart = hasRunway ? Vector3.Dot(offStart, axis) : -1000f;
                Vector3 offTd = hasRunway ? (tf.position - tdPos) : Vector3.zero; offTd.y = 0f;
                float distToTd = hasRunway ? -Vector3.Dot(offTd, axis) : 1000f;
                float signedCross = hasRunway ? Vector3.Dot(offTd, right) : 0f;
                float rwyLen = hasRunway ? usage.Runway.Length : 2000f;
                float rwyWidth = hasRunway ? usage.Runway.GetWidth() : 45f;

                // Safe go-around ONLY right at threshold if genuinely off pavement (>= 14 m AGL so gear stays down)
                // or if floated past midpoint of runway!
                if (hasRunway && st.goArounds < 2 && SwitchModeMethod != null && AbortModeArg != null)
                {
                    bool offPavementNearTd = alongStart > -95f && alongStart < 100f && radarAlt > 14f && radarAlt < 30f &&
                                             Mathf.Abs(signedCross) > rwyWidth * 0.55f;
                    bool floatedTooLong = alongStart > rwyLen * 0.52f && radarAlt > 6.0f;
                    if (offPavementNearTd || floatedTooLong)
                    {
                        st.goArounds++;
                        Plugin.Log?.LogInfo("MiG-31 AI go-around (" + a.UniqueName + "): along=" + alongStart.ToString("0") +
                            "m cross=" + signedCross.ToString("0.0") + "m alt=" + radarAlt.ToString("0.0") + "m rwyW=" + rwyWidth.ToString("0") + "m.");
                        SwitchModeMethod.Invoke(state, new[] { AbortModeArg });
                        inputs.brake = 0f;
                        inputs.throttle = 1f;
                        return;
                    }
                }

                // 3a. Airspeed & speed-gated glideslope-energy control (NEVER boost throttle when flying fast!)
                // Preserve elevator authority into the round-out on long runways.
                float reserve = Mathf.Clamp01((rwyLen - 1500f) / 800f) * 9f;
                float finalTarget = targetTas + Mathf.Max(reserve, Mathf.Clamp((distToTd - 600f) * .006f, 0f, 20f));
                if (alongStart > -260f && (radarAlt < 16f || tdt < 2.2f)) finalTarget -= 2f;
                float spdErr = fwdAir - finalTarget;
                bool inFlareCut = alongStart > -140f && ((radarAlt < 8.5f && alongStart > -120f) || (tdt < 1.8f && radarAlt < 14f));

                if (inFlareCut)
                {
                    inputs.throttle = .01f;
                    st.brakeSmoothed = Mathf.MoveTowards(st.brakeSmoothed, 0f, 3.0f * Time.fixedDeltaTime);
                    inputs.brake = st.brakeSmoothed;
                }
                else
                {
                    float wantThr = Mathf.Clamp(0.44f - spdErr * 0.09f, 0f, 0.85f);
                    bool belowGs = false;
                    if (hasRunway && alongStart < -180f)
                    {
                        float gsH = (-alongStart) * 0.052f;
                        float curH = tf.position.y - tdPos.y;
                        float hDeficit = gsH - curH;
                        belowGs = hDeficit > 8f || radarAlt < 34f;
                        // STRICTLY SPEED-GATED: never add throttle when fwdAir is already well above finalTarget!
                        if (fwdAir < finalTarget + 8f && (hDeficit > 10f || radarAlt < 32f))
                        {
                            float boost = 0.65f + Mathf.Clamp(hDeficit * 0.015f, 0f, 0.28f) + (radarAlt < 32f ? 0.18f : 0f);
                            wantThr = Mathf.Max(wantThr, Mathf.Clamp(boost, 0.65f, 0.94f));
                        }
                        else if (fwdAir < targetTas - 2f && (aoaDeg > 10.2f || rb.linearVelocity.y < -8.0f))
                        {
                            wantThr = Mathf.Max(wantThr, 0.80f);
                        }
                    }
                    else if (fwdAir < targetTas - 2f && (aoaDeg > 10.2f || rb.linearVelocity.y < -7.5f))
                    {
                        wantThr = Mathf.Max(wantThr, 0.78f);
                    }
                    inputs.throttle = wantThr;

                    // Ventral airbrake while fast (> 118 m/s), clear of ground (> 45 m AGL when very fast, > 60 m normally), safe attitude, and NOT below glideslope!
                    float minBrkAlt = fwdAir > 135f ? 45f : 60f;
                    float maxBrk = fwdAir > 135f ? 0.95f : (fwdAir > 126f ? 0.72f : 0.45f);
                    float wantBrake = (!belowGs && safeAirbrakeAttitude && fwdAir > 118f && radarAlt > minBrkAlt && spdErr > 5f)
                        ? Mathf.Clamp((spdErr - 5f) * 0.045f, 0f, maxBrk) : 0f;
                    st.brakeSmoothed = Mathf.MoveTowards(st.brakeSmoothed, wantBrake, 2.2f * Time.fixedDeltaTime);
                    inputs.brake = st.brakeSmoothed;
                }

                // 3b. Wings-level finish below 5 m AGL over/near threshold so main gear touches down flat
                if (radarAlt < 5.0f && alongStart > -250f)
                {
                    float blend = Mathf.Clamp01((5.0f - radarAlt) / 3.5f);
                    float lvlRoll = Mathf.Clamp(-bankRightDeg * 0.055f - rollRateRightDeg * 0.022f, -0.65f, 0.65f);
                    inputs.roll = Mathf.Lerp(inputs.roll, lvlRoll, blend);
                }

                // 3c. Dynamic-pressure-scaled & pitch-rate-damped flare over/near threshold (zero high-speed PIO or nose-gear touchdown!)
                float flareStartAlt = Mathf.Clamp(19f + Mathf.Max(0f, -rb.linearVelocity.y - 6f) * 1.4f, 19f, 26f);
                if (hasRunway && radarAlt < flareStartAlt && alongStart > -280f)
                {
                    float hFrac = Mathf.Clamp01((radarAlt - 1.2f) / Mathf.Max(flareStartAlt - 1.2f, 8f));
                    float targetVy = -Mathf.Lerp(1.5f, 5.2f, hFrac);
                    float vyErr = targetVy - rb.linearVelocity.y;
                    float qScale = Mathf.Clamp((105f * 105f) / Mathf.Max(fwdAir * fwdAir, 8500f), 0.35f, 1.0f);
                    if (vyErr > 0.35f && aoaDeg < 12.5f && pitchUpDeg < 8.5f)
                    {
                        float pull = Mathf.Clamp((-vyErr * 0.11f + pitchRateUpDeg * 0.032f) * qScale, -0.44f * qScale, 0f);
                        inputs.pitch = Mathf.Clamp(Mathf.Min(inputs.pitch,0f) + pull, -0.92f, 0.0f);
                    }
                    // Below 10 m AGL never allow AutoAim to shove nose below +2 deg pitch (prevents nose-gear-first porpoising!)
                    if (radarAlt < 10f && pitchUpDeg < 2.2f && inputs.pitch > 0.02f)
                    {
                        inputs.pitch = 0.02f;
                    }
                }
                return;
            }

            // -----------------------------------------------------------------
            // 4. ABORTING LANDING: Keep landing gear extended until safely climbing above 35 m AGL!
            // -----------------------------------------------------------------
            if (mode == ModeAbortingLanding)
            {
                inputs.throttle = 1f;
                inputs.brake = 0f;
                st.brakeSmoothed = 0f;
                if (radarAlt < 35f || rb.linearVelocity.y < 1.5f)
                {
                    if (a.gearState != LandingGear.GearState.LockedExtended && a.gearState != LandingGear.GearState.Extending)
                        a.SetGear(true);
                }
                if (radarAlt < 20f)
                {
                    inputs.roll = Mathf.Clamp(-bankRightDeg * 0.055f - rollRateRightDeg * 0.022f, -0.65f, 0.65f);
                }
                return;
            }

            // -----------------------------------------------------------------
            // 5. TOUCHED DOWN: Wings-level damping, precision centerline steering, smart braking & anti-stuck taxi handoff
            // -----------------------------------------------------------------
            if (mode == ModeTouchedDown)
            {
                float tog = TimeOnGroundField != null ? (float)TimeOnGroundField.GetValue(state) : 0f;
                float spd = a.speed;

                // 5a. Wings-level roll damping
                inputs.roll = Mathf.Clamp(-bankRightDeg * 0.060f - rollRateRightDeg * 0.025f, -0.75f, 0.75f);

                // 5b. Gently keep nose planted below flying speed so jet never bounces back above 1 m AGL
                if (spd < 72f && pitchUpDeg > 1.5f)
                    inputs.pitch = Mathf.Clamp(0.18f + (pitchUpDeg - 1.5f) * 0.045f, -0.10f, 0.50f);
                else if (spd < 50f)
                    inputs.pitch = Mathf.Clamp(0.12f, -0.10f, 0.30f);

                // 5c. Precision centerline steering (nosewheel + rudder PD)
                if (hasRunway)
                {
                    Vector3 offStart = tf.position - startPos; offStart.y = 0f;
                    float signedCross = Vector3.Dot(offStart, right);
                    Vector3 flatFwd = tf.forward; flatFwd.y = 0f;
                    if (flatFwd.sqrMagnitude > 1e-4f)
                    {
                        flatFwd.Normalize();
                        float hdgErrDeg = Mathf.Atan2(Vector3.Dot(Vector3.Cross(flatFwd, axis), Vector3.up), Vector3.Dot(flatFwd, axis)) * Mathf.Rad2Deg;
                        float maxIntercept = spd > 40f ? 7f : 14f;
                        float interceptDeg = Mathf.Clamp(-signedCross * 0.55f, -maxIntercept, maxIntercept);
                        float steerErr = hdgErrDeg + interceptDeg;
                        float yawGain = spd > 40f ? 0.055f : 0.075f;
                        inputs.yaw = Mathf.Clamp(steerErr * yawGain - yawRateRightDeg * 0.045f, -0.95f, 0.95f);
                    }
                }

                // 5d. Deceleration & anti-stuck taxi handoff
                Transform exitPt = ExitPointField != null ? ExitPointField.GetValue(state) as Transform : null;
                if (spd > 18f)
                {
                    inputs.throttle = 0f;
                    inputs.brake = Mathf.Clamp01(0.45f + tog * 1.4f);
                    st.rolloutLowSpeedSec = 0f;
                }
                else
                {
                    inputs.brake = spd > 14f ? 0.35f : 0f;
                    if (spd < 11f) inputs.throttle = Mathf.Max(inputs.throttle, 0.28f);

                    if (spd < 16f && tog > 4.0f)
                    {
                        st.rolloutLowSpeedSec += Time.fixedDeltaTime;
                        bool exitMissingOrFar = exitPt == null;
                        if (exitPt != null)
                        {
                            Vector3 toExit = exitPt.position - tf.position; toExit.y = 0f;
                            if (Vector3.Dot(toExit, tf.forward) < -10f || st.rolloutLowSpeedSec > 4.0f)
                                exitMissingOrFar = true;
                        }
                        if (exitMissingOrFar && st.rolloutLowSpeedSec > 1.5f)
                        {
                            if (pilot.AITaxiState == null) pilot.AITaxiState = new AIPilotTaxiState();
                            if (hasRunway) usage.Runway.DeregisterLanding(a);
                            pilot.SwitchState(pilot.AITaxiState);
                        }
                    }
                }
            }
        }
    }
}
