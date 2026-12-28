// HC74HighLiftLogic: pure decisions of the manual high-lift lever (lane runtime-A2, R3).
//
// Sources: config "high_lift" (= functional.runtime.parameters.HC74HighLift / high_lift_manual): detent_positions [0, 0.25, 0.625, 1]
// (flap 0 / 10 / 25 / 40 deg), axis_epsilon 0.002, toggle_min_interval_s 1.0, auto_return_s 20, blowback true, 16 devices,
// speedDeployed 99 / speedRetracted 142 m/s.
//   * Native schedule (HighLiftDevice.cs:84): clamp01(1 - max(V - speedDeployed, 0) / (speedRetracted - speedDeployed)).
//   * Mode (MC-36 MC36PoweredLift form): Auto -> Manual when Custom Axis 1 (ControlInputs.customAxis1) moves by more than
//     axis_epsilon from the last value this runtime saw / wrote and >= toggle_min_interval_s since the last toggle; Manual -> Auto after
//     auto_return_s without lever movement (and since the last toggle) at V <= speedDeployed. AI / not the local player: always Auto.
//   * Manual flap target = the detent nearest to the lever; S2-26 blowback: above speedRetracted the target is
//     min(detent, native schedule) (the schedule is 0 there, so the flaps run in at 1 /s, HighLiftDevice.cs:97).
//   * Slat / wing devices (design "slats"): 1 whenever the flap target > 0, else the native schedule.
using System;
using System.Collections.Generic;

namespace HC74Runtime.Logic
{
    public enum HC74HighLiftMode { Auto, Manual }

    public static class HC74HighLiftLogic
    {
        public sealed class Settings
        {
            public float[] Detents = { 0f, 0.25f, 0.625f, 1f };
            public float AxisEpsilon = 0.002f, ToggleMinInterval = 1f, AutoReturn = 20f;
            public bool Blowback = true;
            public float SpeedDeployed = 99f, SpeedRetracted = 142f;
            public string[] Devices = Array.Empty<string>();

            public static Settings From(HC74RuntimeConfig c)
            {
                var s = new Settings();
                var raw = c?.Raw;
                if (raw == null) return s;
                var d = HC74A2Json.Floats(raw, "high_lift.detent_positions");
                if (d != null && d.Length > 0) { Array.Sort(d); s.Detents = d; }
                s.AxisEpsilon = HC74Json.Float(raw, "high_lift.axis_epsilon", s.AxisEpsilon);
                s.ToggleMinInterval = HC74Json.Float(raw, "high_lift.toggle_min_interval_s", s.ToggleMinInterval);
                s.AutoReturn = HC74Json.Float(raw, "high_lift.auto_return_s", s.AutoReturn);
                s.Blowback = HC74Json.Bool(raw, "high_lift.blowback", s.Blowback);
                s.SpeedDeployed = HC74Json.Float(raw, "high_lift.speedDeployed_mps", s.SpeedDeployed);
                s.SpeedRetracted = HC74Json.Float(raw, "high_lift.speedRetracted_mps", s.SpeedRetracted);
                s.Devices = HC74Json.Strings(raw, "high_lift.devices") ?? s.Devices;
                return s;
            }
        }

        /// <summary>HighLiftDevice.cs:84 schedule (without the swing-wing / alpha terms, unused on the HC-74).</summary>
        public static float Schedule(float speed, float speedDeployed, float speedRetracted)
        {
            float span = speedRetracted - speedDeployed;
            if (span <= 0f) return speed <= speedDeployed ? 1f : 0f;
            return Clamp01(1f - Math.Max(speed - speedDeployed, 0f) / span);
        }

        /// <summary>Index of the detent nearest to the lever value (ties go to the lower detent).</summary>
        public static int NearestDetent(float[] detents, float lever)
        {
            lever = Clamp01(lever);
            int best = 0; float bestD = float.MaxValue;
            for (int k = 0; k < detents.Length; k++)
            {
                float dd = Math.Abs(detents[k] - lever);
                if (dd < bestD - 1e-6f) { bestD = dd; best = k; }
            }
            return best;
        }

        /// <summary>Manual flap target with the S2-26 blowback clamp.</summary>
        public static float ManualFlapTarget(Settings s, int detent, float speed)
        {
            float lever = s.Detents.Length > 0 ? s.Detents[Math.Max(0, Math.Min(detent, s.Detents.Length - 1))] : 0f;
            if (s.Blowback && speed > s.SpeedRetracted) return Math.Min(lever, Schedule(speed, s.SpeedDeployed, s.SpeedRetracted));
            return lever;
        }

        /// <summary>Slat / wing-panel device target: 1 while the flap target is above 0, else its native schedule.</summary>
        public static float SlatTarget(float flapTarget, float nativeSchedule) => flapTarget > 0f ? 1f : nativeSchedule;

        public struct Lever
        {
            public HC74HighLiftMode Mode;
            public int Detent;
            public float LastSeenAxis;
            public float LastToggleTime;
            public float LastAxisChangeTime;
            public bool Initialized;
        }

        /// <summary>
        /// Mode / detent step on the simulating peer. <paramref name="manualAllowed"/> = switch on, local player, not AI.
        /// Returns the axis value the runtime should write back into customAxis1 (Auto: the schedule, so remote peers see it), or
        /// null to leave the player's axis untouched (Manual).
        /// </summary>
        public static float? StepLever(Settings s, ref Lever l, float axis, float speed, float now, bool manualAllowed, out float flapTarget)
        {
            float schedule = Schedule(speed, s.SpeedDeployed, s.SpeedRetracted);
            if (!l.Initialized)
            {
                l.Initialized = true; l.LastSeenAxis = axis; l.LastToggleTime = float.NegativeInfinity; l.LastAxisChangeTime = now;
                l.Mode = HC74HighLiftMode.Auto;
            }
            if (!manualAllowed)
            {
                if (l.Mode != HC74HighLiftMode.Auto) { l.Mode = HC74HighLiftMode.Auto; l.LastToggleTime = now; }
            }
            else
            {
                if (Math.Abs(axis - l.LastSeenAxis) > s.AxisEpsilon)
                {
                    l.LastAxisChangeTime = now;
                    if (l.Mode == HC74HighLiftMode.Auto && now - l.LastToggleTime >= s.ToggleMinInterval)
                    { l.Mode = HC74HighLiftMode.Manual; l.LastToggleTime = now; }
                }
                if (l.Mode == HC74HighLiftMode.Manual && now - l.LastToggleTime >= s.AutoReturn && now - l.LastAxisChangeTime >= s.AutoReturn
                    && speed <= s.SpeedDeployed)
                { l.Mode = HC74HighLiftMode.Auto; l.LastToggleTime = now; }
            }

            if (l.Mode == HC74HighLiftMode.Manual)
            {
                l.Detent = NearestDetent(s.Detents, axis);
                flapTarget = ManualFlapTarget(s, l.Detent, speed);
                l.LastSeenAxis = axis;
                return null;
            }
            flapTarget = schedule;
            l.Detent = NearestDetent(s.Detents, schedule);
            l.LastSeenAxis = schedule;
            return schedule;
        }

        /// <summary>Remote copy: follow the owner's synced axis (Auto writes the schedule there), with the blowback clamp.</summary>
        public static float RemoteFlapTarget(Settings s, float axis, float speed)
        {
            float t = Clamp01(axis);
            if (s.Blowback && speed > s.SpeedRetracted) t = Math.Min(t, Schedule(speed, s.SpeedDeployed, s.SpeedRetracted));
            return t;
        }

        /// <summary>One HighLiftDevice.FixedUpdate position step (HighLiftDevice.cs:95-97): moves at 1 /s toward the target.
        /// Returns true when the native body would write (position changed by more than 0.001).</summary>
        public static bool DevicePositionStep(ref float position, float target, float fixedDt)
        {
            if (Math.Abs(target - position) <= 0.001f) return false;
            position += Math.Max(-fixedDt, Math.Min(fixedDt, target - position));
            return true;
        }

        /// <summary>True for a flap device name (the rest of high_lift.devices are wing / slat devices).</summary>
        public static bool IsFlapDevice(string part) => part != null && part.StartsWith("flap_", StringComparison.Ordinal);

        internal static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

        /// <summary>Once-per-physics-step gate (R4 runtime-B2 fix of the R3-rt minor "one-step lag", HC74HighLift.cs FixedStep vs
        /// HighLiftDevice.FixedUpdate HighLiftDevice.cs:82): the lever is evaluated by whichever runs first in a step - the patch #11
        /// prefix (native FixedUpdate, before the controller's [DefaultExecutionOrder(1000)] step) or the feature step - so the devices
        /// use THIS step's target. True the first time per <paramref name="stepTime"/> (Time.fixedTime; exact per step).</summary>
        public static bool FirstInStep(ref float lastStepTime, float stepTime)
        {
            if (stepTime == lastStepTime) return false;
            lastStepTime = stepTime;
            return true;
        }
    }

    /// <summary>Small JSON helpers for the A2 logic settings (arrays of numbers / objects).</summary>
    internal static class HC74A2Json
    {
        public static float[] Floats(object root, string path)
        {
            if (!(HC74Json.At(root, path) is List<object> l)) return null;
            var a = new float[l.Count];
            for (int k = 0; k < l.Count; k++) { if (!(l[k] is double d)) return null; a[k] = (float)d; }
            return a;
        }

        public static float[] Floats(Dictionary<string, object> obj, string key)
        {
            if (obj == null || !obj.TryGetValue(key, out var v) || !(v is List<object> l)) return null;
            var a = new float[l.Count];
            for (int k = 0; k < l.Count; k++) { if (!(l[k] is double d)) return null; a[k] = (float)d; }
            return a;
        }

        public static List<Dictionary<string, object>> Objects(object root, string path)
        {
            var r = new List<Dictionary<string, object>>();
            if (HC74Json.At(root, path) is List<object> l) foreach (var o in l) if (o is Dictionary<string, object> d) r.Add(d);
            return r;
        }

    }
}
