// HC74GroundSpoilersLogic: pure decisions of the ground lift dump (DECISIONS S2-10; lane runtime-A2, R3).
//
// Sources: config "ground_spoilers" (= functional.runtime.parameters.HC74GroundSpoilers): enabled, lift_dump_fraction 0.5, 12 hosts
// (wing_inner/mid/outer + flap_inner/mid/outer, L and R), throttle_max 0.1, speed_min_mps 3.0, deploy_delay_s 1.0,
// retract_throttle_min 0.5. Effect: AeroPart.SetWingArea(current x (1 - 0.50)) on each host (AeroPart.cs:132).
//
// Arming (parameters.HC74GroundSpoilers.arming): gear down, weight on a main gear, throttle <= 0.1, speed >= 3 m/s, held for
// deploy_delay_s (1 s after touchdown) -> deployed; retract when throttle >= 0.5, the weight leaves the wheels or the gear is up.
//
// Wing-area bookkeeping (HostArea): the hosts also carry native HighLiftDevices that write an ABSOLUTE wing area whenever their
// position moves (HighLiftDevice.cs:95-98), and battle damage changes the area by a DELTA (AeroPart.ModifyWingArea, AeroPart.cs:231).
// The dump is therefore re-applied every step from a tracked base: base = the current area at deployment, or when the host's
// native high-lift area (Lerp(partAreaRetracted, partAreaDeployed, position)) moved since the last step (the device wrote an
// ABSOLUTE area this step, HighLiftDevice.cs:95-98, which drops damage deltas natively too), else the previous base plus any
// foreign delta since the last write (battle damage, AeroPart.ModifyWingArea :231; R4 runtime-B2 fix of the R3-rt minor: the R3
// code took the native area every step and so dropped damage deltas on HighLiftDevice hosts). Retraction writes the base back.
// This never compounds (a 0.5 dump applied twice would give 0.25).
using System;

namespace HC74Runtime.Logic
{
    public static class HC74GroundSpoilersLogic
    {
        public sealed class Settings
        {
            public bool Enabled = true;
            public float LiftDumpFraction = 0.5f, ThrottleMax = 0.1f, SpeedMin = 3f, DeployDelay = 1f, RetractThrottleMin = 0.5f;
            public string[] Hosts = Array.Empty<string>();

            public static Settings From(HC74RuntimeConfig c)
            {
                var s = new Settings();
                var raw = c?.Raw;
                if (raw == null) return s;
                s.Enabled = HC74Json.Bool(raw, "ground_spoilers.enabled", s.Enabled);
                s.LiftDumpFraction = HC74Json.Float(raw, "ground_spoilers.lift_dump_fraction", s.LiftDumpFraction);
                s.ThrottleMax = HC74Json.Float(raw, "ground_spoilers.throttle_max", s.ThrottleMax);
                s.SpeedMin = HC74Json.Float(raw, "ground_spoilers.speed_min_mps", s.SpeedMin);
                s.DeployDelay = HC74Json.Float(raw, "ground_spoilers.deploy_delay_s", s.DeployDelay);
                s.RetractThrottleMin = HC74Json.Float(raw, "ground_spoilers.retract_throttle_min", s.RetractThrottleMin);
                s.Hosts = HC74Json.Strings(raw, "ground_spoilers.hosts") ?? s.Hosts;
                return s;
            }
        }

        public struct Inputs
        {
            public bool FeatureOn, GearDown, WeightOnWheels;
            public float Throttle, Speed;
        }

        public struct State
        {
            public bool Deployed;
            /// <summary>Seconds the arming conditions have held without interruption.</summary>
            public float ArmedFor;
        }

        /// <summary>One step of the deploy / retract state machine. Returns the new Deployed.</summary>
        public static bool Step(Settings s, in Inputs i, ref State st, float dt)
        {
            if (!i.FeatureOn || !s.Enabled || !i.GearDown || !i.WeightOnWheels)
            {
                st.Deployed = false; st.ArmedFor = 0f;
                return false;
            }
            if (st.Deployed)
            {
                if (i.Throttle >= s.RetractThrottleMin) { st.Deployed = false; st.ArmedFor = 0f; }
                return st.Deployed;
            }
            bool armed = i.Throttle <= s.ThrottleMax && i.Speed >= s.SpeedMin;
            st.ArmedFor = armed ? st.ArmedFor + dt : 0f;
            if (armed && st.ArmedFor >= s.DeployDelay - 1e-5f) st.Deployed = true;
            return st.Deployed;
        }

        /// <summary>Per-host wing-area tracking (see the file header).</summary>
        public struct HostArea
        {
            public bool Active;
            public float Base;
            public float LastWritten;
            /// <summary>Native high-lift area seen at the previous step (HasNative false until the first readable value).</summary>
            public bool HasNative;
            public float LastNative;
        }

        public const float WriteTolerance = 1e-4f;

        /// <summary>
        /// One host, one step. <paramref name="current"/> = AeroPart.GetWingArea() now; <paramref name="nativeArea"/> = the native
        /// high-lift area of the host when known (else null; used only to detect a native absolute write this step). Returns the
        /// area to write, or null for "leave it".
        /// </summary>
        public static float? AreaStep(ref HostArea h, float current, bool deployed, float fraction, float? nativeArea)
        {
            bool nativeMoved = nativeArea.HasValue && h.HasNative && Math.Abs(nativeArea.Value - h.LastNative) > WriteTolerance;
            if (nativeArea.HasValue) { h.HasNative = true; h.LastNative = nativeArea.Value; }
            if (!deployed)
            {
                if (!h.Active) return null;
                h.Active = false;
                float restore = nativeMoved ? current : h.Base + (current - h.LastWritten);
                return Math.Abs(restore - current) > WriteTolerance ? restore : (float?)null;
            }
            float baseArea = !h.Active || nativeMoved ? current : h.Base + (current - h.LastWritten);
            h.Base = baseArea;
            h.Active = true;
            float target = baseArea * (1f - Clamp01(fraction));
            h.LastWritten = target;
            return Math.Abs(target - current) > WriteTolerance ? target : (float?)null;
        }

        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
