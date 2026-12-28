// HC77AircraftController.A1: lane runtime-A1 (R3) part of the controller: the door / ramp / release-guard features, their typed
// properties, the flight-state sampling shared by those features and the owner-side toast. Hook S1 (R3-rt-interfaces (a)):
// the integrator's Initialize calls AddLaneA1Features before AddLaneA2Features.
using System;
using System.Collections.Generic;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed partial class HC77AircraftController
    {
        /// <summary>Door keybinds, gates, keep-open tokens, front sequencer, landing close, HUD door status (A1).</summary>
        public HC77DoorController Doors { get; private set; }
        /// <summary>Rear-ramp per-load toe pose and the Rapid Dragon air extraction pose (A1).</summary>
        public HC77RampPose RampPose { get; private set; }
        /// <summary>Rear-ramp re-latch at spawn (S2-14) and the lock-toast swallow window (A1).</summary>
        public HC77RampSeat RampSeat { get; private set; }
        /// <summary>Kinematic walking surface on the deployed front-ramp sections 2-3 (A1).</summary>
        public HC77FrontRampSurface FrontRampSurface { get; private set; }
        /// <summary>Owner-side release refusals and the S2-25 CG warning (A1; the checks are static, see HC77ReleaseGuard.WouldAllow).</summary>
        public HC77ReleaseGuard ReleaseGuard { get; private set; }
        /// <summary>R8: the drones in the hold (rail over the rear ramp, held presses).</summary>
        public HC77DroneBay Drones { get; private set; }

        partial void AddLaneA1Features(List<HC77Feature> features)
        {
            HC77A1Switches.EnsureInitialized();
            RampSeat = new HC77RampSeat(this);
            RampPose = new HC77RampPose(this);
            Doors = new HC77DoorController(this);
            FrontRampSurface = new HC77FrontRampSurface(this);
            ReleaseGuard = new HC77ReleaseGuard(this);
            // order: seat before the door logic (spawn), pose before the doors read the ramp, surface after the sequencer step
            features.Add(RampSeat);
            features.Add(RampPose);
            features.Add(Doors);
            features.Add(FrontRampSurface);
            features.Add(ReleaseGuard);
            Drones = new HC77DroneBay(this);                                  // after Doors: it reads the ramp state of this frame
            features.Add(Drones);
        }

        // ---- flight state (door_keybind.definitions) -------------------------------------------------------------------

        /// <summary>IAS_rt = |rb.velocity - wind| x sqrt(rho / 1.225) (Aircraft.GetWindVelocity Aircraft.cs:1043, Unit.airDensity
        /// Unit.cs:238 set at Aircraft.cs:1845).</summary>
        internal float SampleIas(out float tas, out Vector3 airVelocity)
        {
            var a = Aircraft;
            var rb = a.rb;
            Vector3 v = rb != null ? rb.velocity : Vector3.zero;
            airVelocity = v - a.GetWindVelocity();
            tas = airVelocity.magnitude;
            float rho = a.airDensity > 0f ? a.airDensity : 1.225f;
            return tas * Mathf.Sqrt(rho / 1.225f);
        }

        /// <summary>Any main gear WeightOnWheel(0) as the propulsion feature samples it (LandingGear.cs:455).</summary>
        internal bool SampleWeightOnWheels() => Propulsion != null && Propulsion.WeightOnWheels;

        internal HC77DoorInputs SampleDoorInputs(bool frontInFlight)
        {
            var a = Aircraft;
            float ias = SampleIas(out _, out _);
            return new HC77DoorInputs
            {
                WeightOnWheels = SampleWeightOnWheels(),
                RadarAlt = a.radarAlt,                 // Unit.cs:241, spawnOffset-corrected (Aircraft.cs:1805-1816)
                GroundSpeed = a.speed,                 // Unit.cs:244, ground-relative (Aircraft.cs:1840-1844)
                Ias = ias,
                VerticalSpeed = a.rb != null ? a.rb.velocity.y : 0f,
                GearLockedExtended = a.gearState == LandingGear.GearState.LockedExtended,   // Aircraft.cs:401, LandingGear.cs:63-70
                FrontInFlight = frontInFlight,
            };
        }

        internal HC77GuardInputs SampleGuardInputs()
        {
            var a = Aircraft;
            float ias = SampleIas(out float tas, out Vector3 air);
            Vector3 local = a.transform.InverseTransformDirection(air);
            float aoa = local.sqrMagnitude > 1e-4f ? Mathf.Atan2(-local.y, local.z) * Mathf.Rad2Deg : 0f;   // D1: atan2(-v.y, v.z)
            float beta = local.sqrMagnitude > 1e-4f ? Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg : 0f;  // D1: atan2(v.x, v.z)
            Vector3 vg = a.rb != null ? a.rb.velocity : Vector3.zero;
            float fpa = vg.magnitude > 0.5f ? Mathf.Asin(Mathf.Clamp(vg.y / vg.magnitude, -1f, 1f)) * Mathf.Rad2Deg : 0f;
            return new HC77GuardInputs
            {
                WeightOnWheels = SampleWeightOnWheels(),
                RadarAlt = a.radarAlt,
                GroundSpeed = a.speed,
                Ias = ias,
                TrueAirspeed = tas,
                AltitudeMsl = a.transform.position.GlobalY(),     // GlobalPositionExtensions.cs:21
                AoaDeg = aoa,
                BetaDeg = beta,
                FlightPathDeg = fpa,
                AirDensity = a.airDensity,
                FrontDoorsOpen = Doors != null && Doors.IsOpenForRelease(HC77Door.FrontRamp),
            };
        }

        // ---- owner-side toast ------------------------------------------------------------------------------------------
        readonly Dictionary<string, float> toastTimes = new Dictionary<string, float>(StringComparer.Ordinal);

        /// <summary>Show a toast in the aircraft actions report (AircraftActionsReport.ReportText, AircraftActionsReport.cs:19) for
        /// the local player's aircraft only; the same text at most once per 1.5 s [I].</summary>
        internal void Toast(string text)
        {
            if (string.IsNullOrEmpty(text) || Aircraft == null) return;
            try
            {
                if (!GameManager.IsLocalAircraft(Aircraft)) return;
                float now = Time.unscaledTime;
                if (toastTimes.TryGetValue(text, out float last) && now - last < 1.5f) return;
                toastTimes[text] = now;
                var report = SceneSingleton<AircraftActionsReport>.i;
                if (report != null) report.ReportText(text, 3f);
            }
            catch (Exception e) { HC77Log.WarnOnce("a1:toast", "toast failed: " + e.Message); }
        }
    }

    /// <summary>Feature switches of lane A1 ([Features] DoorController / RampPose / RampSeat / FrontRampSurface / ReleaseGuard) and
    /// the [Doors] bindings (functional.runtime.door_keybind.bindings). Bound once from the patch Prepare / the controller hook.</summary>
    public static class HC77A1Switches
    {
        public static BepInEx.Configuration.ConfigEntry<bool> DoorController, RampPose, RampSeat, FrontRampSurface, ReleaseGuard, FrontInFlight;
        public static BepInEx.Configuration.ConfigEntry<BepInEx.Configuration.KeyboardShortcut> RearToggle, FrontToggle;
        static bool initialized;

        public static void EnsureInitialized()
        {
            if (initialized || HC77Plugin.Instance == null) return;
            initialized = true;
            var defaults = HC77DoorSettings.From(HC77Plugin.Configs?.ForKey(HC77Names.DefinitionKey));
            DoorController = HC77Plugin.BindSwitch("Features", "DoorController", true,
                "HC-77 door keybinds, gates, keep-open, front sequencer and the rear landing close (S2-33). Off = native door timers.");
            // the switch also covers the cargo push (R7): off gives every native push value back at once
            RampPose = HC77Plugin.BindSwitch("Features", "RampPose", true,
                "HC-77 rear ramp: per-load toe pose on the ground and the Rapid Dragon air extraction pose. Off = native hingeAngle.");
            RampSeat = HC77Plugin.BindSwitch("Features", "RampSeat", true,
                "HC-77 rear ramp re-latch at spawn (the native spawn latch holds it 2 deg open). Off = native.");
            FrontRampSurface = HC77Plugin.BindSwitch("Features", "FrontRampSurface", true,
                "HC-77 walking surface on the deployed front-ramp sections 2-3 while parked. Off = no surface (drive-off drops off section 1).");
            ReleaseGuard = HC77Plugin.BindSwitch("Features", "ReleaseGuard", true,
                "HC-77 owner-side release refusals (nose exit, rear cargo taxi speed, Rapid Dragon window) and the CG warning. Off = no guard.");
            FrontInFlight = HC77Plugin.BindSwitch("Doors", "FrontInFlight", defaults.FrontInFlightDefault,
                "DECISIONS S2-6: the front doors may open in slow flight (gear down, <= 80 m/s IAS, >= 30 m AGL). Off = ground only.");
            var cfg = HC77Plugin.Instance.Config;
            RearToggle = cfg.Bind("Doors", "RearToggle", new BepInEx.Configuration.KeyboardShortcut(ParseKey(defaults.RearKey, KeyCode.RightBracket)),
                "Toggle the HC-77 rear ramp + upper hatch.");
            FrontToggle = cfg.Bind("Doors", "FrontToggle", new BepInEx.Configuration.KeyboardShortcut(ParseKey(defaults.FrontKey, KeyCode.LeftBracket)),
                "Toggle the HC-77 nose visor + front ramp (sequenced).");
        }

        static KeyCode ParseKey(string name, KeyCode fallback) =>
            !string.IsNullOrEmpty(name) && Enum.TryParse(name, out KeyCode k) ? k : fallback;
    }
}
