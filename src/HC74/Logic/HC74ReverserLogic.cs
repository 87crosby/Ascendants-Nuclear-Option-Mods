// HC74ReverserLogic: pure decisions of the ground thrust reverser (lane runtime-A2, R3). No game / Unity object types.
//
// Sources: config "reverser" (design.json functional.runtime.config.reverser = parameters.HC74ThrustReverser): force_factor 1.4,
// brake_min 0.99, throttle_min 0.25, radarAlt_max_m 2.0, latch_speed_min_mps 3.0, deploy / retract rate 1.0 /s.
//   * Net thrust: the native nozzle pushes +T along thrustTransform.forward (JetNozzle.cs:409); the runtime adds
//     -force_factor x position x max(0, T) (T = Turbofan.GetThrust(), Turbofan.cs:263) -> net (1 - 1.4) T = -0.40 T at full
//     deployment (DESIGN 7, functional.runtime.reverser.net_ratio -0.4).
//   * Arming (MC-36 MC36PropReverse form, copied): gear down, weight on a main wheel, radar altitude <= 2 m, Brake >= 0.99 and
//     throttle >= 0.25 (ControlInputs.cs brake / throttle). The latch closes only at or above 3 m/s and stays closed while commanded.
//   * D8 "no reverse push below 3 m/s": the force is applied only while the forward ground speed is >= latch speed (the MC-36
//     latch alone kept pushing after the stop; the MC-260 backed up and tipped). [I] reading of D8 over the copied latch.
using System;
using UnityEngine;

namespace HC74Runtime.Logic
{
    public static class HC74ReverserLogic
    {
        /// <summary>Same bit values as HC74ReverseInhibit (HC74Propulsion.cs) so the feature casts directly.</summary>
        [Flags]
        public enum Inhibit
        {
            None = 0,
            FeatureOff = 1 << 0,
            GearUp = 1 << 1,
            NotOnGround = 1 << 2,
            AboveRadarAltitude = 1 << 3,
            BelowLatchSpeed = 1 << 4,
            BrakeReleased = 1 << 5,
            ThrottleLow = 1 << 6,
            EngineInoperable = 1 << 7,
            MissingParts = 1 << 9,
        }

        /// <summary>Same order as HC74ReverseState.</summary>
        public enum State { Disarmed, Armed, Deployed }

        public sealed class Settings
        {
            public float ForceFactor = 1.4f, BrakeMin = 0.99f, ThrottleMin = 0.25f, RadarAltMax = 2f, LatchSpeedMin = 3f;
            public float DeployRate = 1f, RetractRate = 1f;
            /// <summary>Position above which the HUD shows DEPLOYED (MC-36 StowedEpsilon form) [I].</summary>
            public float StowedEpsilon = 0.001f;

            public static Settings From(HC74RuntimeConfig c)
            {
                var s = new Settings();
                var r = c?.Reverser;
                if (r == null) return s;
                s.ForceFactor = r.ForceFactor; s.BrakeMin = r.BrakeMin; s.ThrottleMin = r.ThrottleMin; s.RadarAltMax = r.RadarAltMaxM;
                s.LatchSpeedMin = r.LatchSpeedMinMps; s.DeployRate = r.DeployRate; s.RetractRate = r.RetractRate;
                return s;
            }
        }

        /// <summary>Aircraft-level inputs of one step.</summary>
        public struct Inputs
        {
            public bool FeatureOn, GearDown, WeightOnWheels;
            public float RadarAlt, Brake, Throttle;
            /// <summary>|velocity| (Unit.speed) for the latch.</summary>
            public float Speed;
            /// <summary>velocity . aircraft forward (m/s) for the D8 push gate.</summary>
            public float ForwardSpeed;
        }

        public struct Engine
        {
            public bool Bound, Operable;
            public bool Latched;
            public float Position;
        }

        public struct Result
        {
            public State State;
            public Inhibit Inhibit;
            /// <summary>Reverse force = ForceScale x max(0, thrust), along -thrustTransform.forward.</summary>
            public float ForceScale;
        }

        /// <summary>Ground inhibits shared by the four engines.</summary>
        public static Inhibit Ground(Settings s, in Inputs i)
        {
            var g = Inhibit.None;
            if (!i.FeatureOn) g |= Inhibit.FeatureOff;
            if (!i.GearDown) g |= Inhibit.GearUp;
            if (!i.WeightOnWheels) g |= Inhibit.NotOnGround;
            if (i.RadarAlt > s.RadarAltMax) g |= Inhibit.AboveRadarAltitude;
            return g;
        }

        /// <summary>One engine, one step: latch, position (rates), force scale and HUD state.</summary>
        public static Result Step(Settings s, in Inputs i, ref Engine e, float dt)
        {
            var inhibit = Ground(s, i);
            if (!e.Bound) inhibit |= Inhibit.MissingParts;
            if (!e.Operable) inhibit |= Inhibit.EngineInoperable;
            bool groundReady = inhibit == Inhibit.None;
            bool brake = i.Brake >= s.BrakeMin;
            bool throttle = i.Throttle >= s.ThrottleMin;
            if (!brake) inhibit |= Inhibit.BrakeReleased;
            if (!throttle) inhibit |= Inhibit.ThrottleLow;
            bool commanded = groundReady && brake && throttle;

            if (!commanded) e.Latched = false;
            else if (i.Speed >= s.LatchSpeedMin) e.Latched = true;
            if (commanded && !e.Latched) inhibit |= Inhibit.BelowLatchSpeed;

            float target = e.Latched ? 1f : 0f;
            float rate = target > e.Position ? s.DeployRate : s.RetractRate;
            e.Position = Mathf.MoveTowards(e.Position, target, Math.Max(0f, rate) * dt);

            bool push = i.FeatureOn && e.Bound && e.Operable && e.Position > 0f && i.ForwardSpeed >= s.LatchSpeedMin;
            if (e.Position > 0f && i.ForwardSpeed < s.LatchSpeedMin) inhibit |= Inhibit.BelowLatchSpeed;

            var r = new Result { ForceScale = push ? s.ForceFactor * e.Position : 0f };
            if (e.Position > s.StowedEpsilon) r.State = State.Deployed;
            else if (groundReady && (e.Latched || i.Speed >= s.LatchSpeedMin)) r.State = State.Armed;
            else
            {
                r.State = State.Disarmed;
                if (groundReady && i.Speed < s.LatchSpeedMin) inhibit |= Inhibit.BelowLatchSpeed;
            }
            r.Inhibit = inhibit;
            return r;
        }

        /// <summary>Net thrust ratio of one engine at a reverser position (1 = native, -0.40 at full with factor 1.4).</summary>
        public static float NetThrustRatio(Settings s, float position, bool pushing) => 1f - (pushing ? s.ForceFactor * Mathf.Clamp01(position) : 0f);
    }
}
