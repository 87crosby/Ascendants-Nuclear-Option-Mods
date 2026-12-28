// HC77RampPoseLogic: rear-ramp pose selection and the G2 ground solver (lane runtime-A1, R3). Pure (System only).
// Source: functional.doors.poses (rear_policy, ground_solver) [V design.json dc-1.7]:
//   rotation = phi0 - pitch - asin((target_toe_z - h_hinge) / R), hingeAngle = -(rotation - 2.0), rotation clamped [12.0, 27.1] deg
//   phi0 = toe_angle_closed_deg 8.6765, R = toe_radius_m 12.6483, mesh pre-rotation 2.0 deg (config doors.rear_ramp.*).
// Policy: parked (Aircraft.IsLanded: radarAlt < 5 and speed < 2.5, Aircraft.cs:1560) toe 0.00 m; on the ground and moving toe
// 0.15 m; airborne native hingeAngle -22.7409; airborne with a Rapid Dragon extraction token -11.0 (rotation 13.0); a MountedCargo
// release while the air pose is held switches to the native pose first.
using System;

namespace HC77Runtime.Logic
{
    public enum HC77RampPoseKind { GroundParked, GroundMoving, AirNative, AirExtraction }

    public sealed class HC77RampPoseSettings
    {
        public float NativeHingeAngle = -22.7409f, AirPoseHingeAngle = -11f, MeshPreRotation = 2f;
        public float ToeRadius = 12.6483f, ToeAngleClosed = 8.6765f, RotationMin = 12f, RotationMax = 27.1f;
        public float ParkedToe = 0f, MovingToe = 0.15f;
        public float OnGroundRadarAltMax = 2f;
        /// <summary>Re-pose only when the target differs by more than this (deg) [I: avoids re-slewing on solver noise].</summary>
        public float RePoseThreshold = 0.25f;

        public static HC77RampPoseSettings From(HC77RuntimeConfig config)
        {
            var s = new HC77RampPoseSettings();
            var raw = config?.Raw;
            if (raw == null) return s;
            s.NativeHingeAngle = HC77Json.Float(raw, "doors.rear_ramp.native_hingeAngle", s.NativeHingeAngle);
            s.AirPoseHingeAngle = HC77Json.Float(raw, "doors.rear_ramp.air_pose_hingeAngle", s.AirPoseHingeAngle);
            s.MeshPreRotation = HC77Json.Float(raw, "doors.rear_ramp.mesh_pre_rotation_deg", s.MeshPreRotation);
            s.ToeRadius = HC77Json.Float(raw, "doors.rear_ramp.toe_radius_m", s.ToeRadius);
            s.ToeAngleClosed = HC77Json.Float(raw, "doors.rear_ramp.toe_angle_closed_deg", s.ToeAngleClosed);
            s.RotationMin = HC77Json.Float(raw, "doors.rear_ramp.rotation_min_deg", s.RotationMin);
            s.RotationMax = HC77Json.Float(raw, "doors.rear_ramp.rotation_max_deg", s.RotationMax);
            s.ParkedToe = HC77Json.Float(raw, "doors.rear_ramp.parked_toe_m", s.ParkedToe);
            s.MovingToe = HC77Json.Float(raw, "doors.rear_ramp.moving_toe_m", s.MovingToe);
            s.OnGroundRadarAltMax = HC77Json.Float(raw, "door_keybind.on_ground_radarAlt_max_m", s.OnGroundRadarAltMax);
            return s;
        }
    }

    public struct HC77RampPoseInputs
    {
        public bool WeightOnWheels;
        public float RadarAlt, GroundSpeed;
        /// <summary>A Rapid Dragon extraction token is held (HC77RampPose.RequestAirExtraction).</summary>
        public bool ExtractionRequested;
        /// <summary>A MountedCargo (non-pallet) release is waiting on the rear ramp.</summary>
        public bool CargoReleasePending;
        /// <summary>Nose-up pitch (deg) and hinge height above the ground under the toe (m), for the ground solver.</summary>
        public float PitchDeg, HingeHeight;
    }

    public static class HC77RampPoseLogic
    {
        const double Deg = 180.0 / Math.PI;

        public static HC77RampPoseKind Select(HC77RampPoseSettings s, in HC77RampPoseInputs i)
        {
            bool onGround = i.WeightOnWheels || i.RadarAlt <= s.OnGroundRadarAltMax;
            if (onGround)
            {
                bool parked = i.RadarAlt < 5f && i.GroundSpeed < 2.5f;   // Aircraft.IsLanded (Aircraft.cs:1560-1566)
                return parked ? HC77RampPoseKind.GroundParked : HC77RampPoseKind.GroundMoving;
            }
            if (i.ExtractionRequested && !i.CargoReleasePending) return HC77RampPoseKind.AirExtraction;
            return HC77RampPoseKind.AirNative;
        }

        /// <summary>G2 solver: rotation (deg, clamped) for a toe height above the ground; clamped reports the clamp.</summary>
        public static float SolveRotation(HC77RampPoseSettings s, float targetToeZ, float hingeHeight, float pitchDeg, out bool clamped)
        {
            double ratio = (targetToeZ - hingeHeight) / s.ToeRadius;
            if (ratio > 1) ratio = 1; else if (ratio < -1) ratio = -1;
            double rot = s.ToeAngleClosed - pitchDeg - Math.Asin(ratio) * Deg;
            clamped = rot < s.RotationMin || rot > s.RotationMax;
            if (rot < s.RotationMin) rot = s.RotationMin; else if (rot > s.RotationMax) rot = s.RotationMax;
            return (float)rot;
        }

        /// <summary>Toe height above the ground for a rotation (inverse of the solver; used to calibrate tests).</summary>
        public static float ToeHeight(HC77RampPoseSettings s, float rotationDeg, float hingeHeight, float pitchDeg) =>
            (float)(hingeHeight + s.ToeRadius * Math.Sin((s.ToeAngleClosed - pitchDeg - rotationDeg) / Deg));

        public static float HingeAngleFromRotation(HC77RampPoseSettings s, float rotationDeg) => -(rotationDeg - s.MeshPreRotation);
        public static float RotationFromHingeAngle(HC77RampPoseSettings s, float hingeAngle) => -hingeAngle + s.MeshPreRotation;

        /// <summary>Target BayDoor.hingeAngle for the pose.</summary>
        public static float TargetHingeAngle(HC77RampPoseSettings s, in HC77RampPoseInputs i, out HC77RampPoseKind kind)
        {
            kind = Select(s, i);
            switch (kind)
            {
                case HC77RampPoseKind.AirExtraction: return s.AirPoseHingeAngle;
                case HC77RampPoseKind.AirNative: return s.NativeHingeAngle;
                default:
                    float toe = kind == HC77RampPoseKind.GroundParked ? s.ParkedToe : s.MovingToe;
                    return HingeAngleFromRotation(s, SolveRotation(s, toe, i.HingeHeight, i.PitchDeg, out _));
            }
        }

        /// <summary>True when the current hingeAngle should be replaced by the target (beyond the re-pose threshold).</summary>
        public static bool NeedsRePose(HC77RampPoseSettings s, float current, float target) => Math.Abs(current - target) > s.RePoseThreshold;

        /// <summary>Freeze the rear ramp pose while the ramp is open / opening and a released cargo unit still occupies the hold / ramp
        /// volume, so pitch or hinge-height shifts do not drive the ramp into a resting vehicle during parked ground unloading.</summary>
        public static bool ShouldFreeze(bool rearUnitInside, bool rampOpenOrOpening) => rearUnitInside && rampOpenOrOpening;
    }

    /// <summary>Air extraction token bookkeeping (frozen API RequestAirExtraction(object) -> bool / ReleasePose(object)).</summary>
    public sealed class HC77ExtractionTokens
    {
        readonly System.Collections.Generic.HashSet<object> tokens = new System.Collections.Generic.HashSet<object>();
        /// <summary>Accept a token only airborne (the air pose is never taken on the ground); an already held token stays true.</summary>
        public bool Add(object token, bool airborne)
        {
            if (token == null) return false;
            if (tokens.Contains(token)) return true;
            if (!airborne) return false;
            tokens.Add(token);
            return true;
        }
        public bool Remove(object token) => token != null && tokens.Remove(token);
        public bool Any => tokens.Count > 0;
        public void Clear() => tokens.Clear();
    }
}
