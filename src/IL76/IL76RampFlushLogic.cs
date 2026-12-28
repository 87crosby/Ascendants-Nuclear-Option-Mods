// IL76RampFlushLogic: pure geometry and closing-angle clamping for the rear cargo ramp flush closure (0.5.11).
//
// Why: Il-76 (ported from HC-74 0.6.0)'s rear ramp meshes (ramp_skin, ramp_hold) and upper hatch (tailcone_leaf_skin, LeafLiner_upper_hatch)
// are authored dead-flush at currentAngle = 0.0 deg (identity, < 0.5 mm seam). The serialized IL76_RampFuselageLatch
// was placed at +1.8 deg assuming MECH-1 pre-rotation, so both IL76RampSeat at spawn and CargoRamp.Closing() drove the
// already-closed ramp +1.93 deg (+39 cm) upward into the tailcone, opening a large gap between the lower ramp and upper hatch.
// Fix: keep the flush 0.0 deg spawn latch (no +1.8 deg seat pass), move fuselageLatch to FlushLatchAngleDeg (-0.08 deg)
// along the closing arc, and hold CargoRamp.Closing()'s target at 0.00 deg (with a slow sag-dwell allowance up to +0.25 deg
// if heavy G-load deflects the hinge spring below the latch plane) so every open/close cycle latches flush at 0.00 deg.
// Pure (System + UnityEngine.Vector3 only; no Quaternion / Transform / game types).
using System;
using UnityEngine;

namespace IL76Runtime
{
    public static class IL76RampFlushLogic
    {
        /// <summary>Angle below flush 0.0 deg where fuselageLatch sits along the closing arc (~17 mm on the 12.5 m ramp).</summary>
        public const float FlushLatchAngleDeg = -0.08f;
        /// <summary>Nominal flush closing target angle (deg). Replaces native CargoRamp.Closing()'s +2.0 deg overshoot.</summary>
        public const float FlushTargetAngleDeg = 0.0f;
        /// <summary>Time spent holding at 0.0 deg before slowly nudging the spring target to overcome high-G static sag (s).</summary>
        public const float SagDwellDelayS = 0.35f;
        /// <summary>Slow target ramp rate after SagDwellDelayS if high-G sag holds the ramp slightly below FlushLatchAngleDeg (deg/s).</summary>
        public const float SagRampRateDegS = 0.5f;
        /// <summary>Maximum sag compensation target angle (deg; still well under native +2.0 deg and physically flush under load).</summary>
        public const float MaxSagTargetDeg = 0.25f;

        /// <summary>True only if a spawn seat pass is needed. For a ramp authored flush at identity (0.0 deg), the native
        /// CargoRamp_OnSpawned latch is already flush and must not be destroyed.</summary>
        public static bool NeedsSpawnSeat(bool seatAtSpawnConfig, bool flushAtIdentity) => seatAtSpawnConfig && !flushAtIdentity;

        /// <summary>Rodrigues rotation of vector <paramref name="v"/> by <paramref name="deg"/> about unit <paramref name="axis"/>
        /// (identical to Unity Quaternion.AngleAxis(deg, axis) * v).</summary>
        public static Vector3 RotateAroundAxis(Vector3 v, Vector3 axis, float deg)
        {
            float lenSq = axis.sqrMagnitude;
            if (lenSq < 1e-12f || float.IsNaN(deg) || float.IsInfinity(deg)) return v;
            Vector3 k = axis / (float)Math.Sqrt(lenSq);
            double rad = deg * (Math.PI / 180.0);
            float c = (float)Math.Cos(rad);
            float s = (float)Math.Sin(rad);
            float d = Vector3.Dot(k, v);
            Vector3 cross = Vector3.Cross(k, v);
            return v * c + cross * s + k * (d * (1f - c));
        }

        /// <summary>Recover the identity (0.0 deg) rampLatch arm from a live arm sampled at <paramref name="currentAngleDeg"/>,
        /// then compute the flush fuselageLatch world position and closing-direction forward vector at <paramref name="latchAngleDeg"/>.</summary>
        public static bool ComputeFlushLatchPose(
            Vector3 hingePos, Vector3 hingeAxis, Vector3 rampLatchPos, float currentAngleDeg,
            float latchAngleDeg, out Vector3 latchPos, out Vector3 latchForward)
        {
            latchPos = rampLatchPos;
            latchForward = Vector3.up;
            if (hingeAxis.sqrMagnitude < 1e-12f) return false;
            Vector3 armNow = rampLatchPos - hingePos;
            if (armNow.sqrMagnitude < 1e-4f) return false;
            // Undo any existing opening rotation so the pose is exact even if Setup runs while the ramp is open.
            Vector3 armZero = Math.Abs(currentAngleDeg) > 1e-4f ? RotateAroundAxis(armNow, hingeAxis, -currentAngleDeg) : armNow;
            Vector3 armLatch = RotateAroundAxis(armZero, hingeAxis, latchAngleDeg);
            Vector3 armAhead = RotateAroundAxis(armZero, hingeAxis, latchAngleDeg + 0.1f);
            Vector3 tangent = armAhead - armLatch;
            float tLen = tangent.magnitude;
            if (tLen < 1e-6f) return false;
            latchPos = hingePos + armLatch;
            latchForward = tangent / tLen;
            return true;
        }

        /// <summary>Pre-step currentAngle clamp for CargoRamp.Update() while Closing:
        /// CargoRamp.Closing() immediately adds Clamp(2 - currentAngle, -step, +step) with step = closeSpeed * fixedDt and writes
        /// the result to SetHingeJoint. Clamping currentAngle to (maxTarget - step) makes Closing() target maxTarget exactly.</summary>
        public static float ClosingPreStepAngle(float currentAngle, float closeSpeed, float fixedDt, float dt, ref float dwellSeconds)
        {
            if (float.IsNaN(currentAngle) || float.IsInfinity(currentAngle)) { dwellSeconds = 0f; return currentAngle; }
            float step = closeSpeed * fixedDt;
            if (float.IsNaN(step) || step < 0.001f) step = 0.001f;
            else if (step > 2.0f) step = 2.0f;

            float sagExtra = dwellSeconds > SagDwellDelayS ? (dwellSeconds - SagDwellDelayS) * SagRampRateDegS : 0f;
            if (sagExtra > MaxSagTargetDeg) sagExtra = MaxSagTargetDeg;
            float maxTarget = FlushTargetAngleDeg + sagExtra;
            float preCap = maxTarget - step;

            if (currentAngle >= preCap - 1e-4f)
            {
                if (dt > 0f && !float.IsNaN(dt) && !float.IsInfinity(dt)) dwellSeconds += dt;
                return preCap;
            }
            dwellSeconds = 0f;
            return currentAngle;
        }
    }
}
