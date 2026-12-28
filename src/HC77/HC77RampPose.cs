// HC77RampPose (lane runtime-A1, R3): rear-ramp pose per load (G2 toe solver on the ground) and the Rapid Dragon air extraction
// pose; decisions in Logic/HC77RampPoseLogic.cs. functional.doors.poses.owner [V]: writes the protected hingeAngle (BayDoor.cs:6)
// by reflection and, when the ramp is already open, sets rampState back to opening so Opening() slews to the new pose at
// openSpeed (CargoRamp.cs:184). The pose is applied before every native opening (P02 prefix, HC77DoorController.BeforeRampOpen).
using System;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77RampPose : HC77Feature
    {
        readonly HC77RampPoseSettings settings;
        readonly HC77ExtractionTokens tokens = new HC77ExtractionTokens();
        float nativeHinge = float.NaN;
        public HC77RampPoseKind LastKind { get; private set; } = HC77RampPoseKind.AirNative;
        /// <summary>The hingeAngle the pose last targeted (frozen MP state owner: HC77RampPose.TargetHingeAngle).</summary>
        public float TargetHingeAngle { get; private set; } = float.NaN;

        public HC77RampPose(HC77AircraftController owner) : base(owner, "RampPose")
        {
            settings = HC77RampPoseSettings.From(owner.Config);
        }

        public override bool Enabled => owner.Mode == HC77SimMode.Local && HC77Plugin.On(HC77A1Switches.RampPose) && HC77DoorNative.Ready;

        CargoRamp Ramp { get { owner.Doors?.EnsureSetup(); return owner.Doors?.RearRamp; } }

        /// <summary>Frozen API: hold the air extraction pose (hingeAngle -11.0, rotation 13.0 deg) for a Rapid Dragon module.
        /// False on the ground or with the feature off (the ramp keeps its native / ground pose).</summary>
        public bool RequestAirExtraction(object token)
        {
            if (!Enabled) return false;
            var i = Sample();
            bool airborne = !(i.WeightOnWheels || i.RadarAlt <= settings.OnGroundRadarAltMax);
            bool ok = tokens.Add(token, airborne);
            if (ok) Refresh(Ramp, force: false);
            return ok;
        }

        /// <summary>Frozen API: drop an extraction token (the pose returns to native at the next refresh).</summary>
        public void ReleasePose(object token)
        {
            if (tokens.Remove(token) && Enabled) Refresh(Ramp, force: false);
        }

        HC77RampPoseInputs Sample()
        {
            var a = Aircraft;
            var i = new HC77RampPoseInputs
            {
                WeightOnWheels = owner.SampleWeightOnWheels(),
                RadarAlt = a.radarAlt,
                GroundSpeed = a.speed,
                ExtractionRequested = tokens.Any,
                PitchDeg = -Mathf.DeltaAngle(0f, a.transform.eulerAngles.x),   // Unity +X = nose down
                HingeHeight = float.NaN,
            };
            var ramp = Ramp;
            if (ramp != null)
            {
                // h_hinge: raycast down from the hinge point (ramp part pivot [I]) on the terrain / ship layers (as Aircraft.cs:1807)
                var part = owner.Parts.Find(owner.Config?.Names?.RearRamp ?? HC77Names.Ramp);
                Vector3 hinge = part != null ? part.transform.position : ramp.transform.position;
                if (Physics.Raycast(hinge, Vector3.down, out RaycastHit hit, 50f, (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask))
                    i.HingeHeight = hit.distance;
            }
            return i;
        }

        /// <summary>P02 path: set the pose right before a native OpenDoor on the rear ramp.</summary>
        internal void ApplyBeforeOpen(CargoRamp ramp)
        {
            if (!Enabled || ramp == null) return;
            if (owner.Doors != null && HC77RampPoseLogic.ShouldFreeze(owner.Doors.RearRampOccupied, HC77DoorNative.RampOpenOrOpening(ramp))) return;
            Refresh(ramp, force: true);
        }

        protected override void FrameStep(float dt)
        {
            var ramp = Ramp;
            if (ramp == null || !HC77DoorNative.RampOpenOrOpening(ramp)) return;
            if (owner.Doors != null && HC77RampPoseLogic.ShouldFreeze(owner.Doors.RearRampOccupied, true)) return;
            Refresh(ramp, force: false);
        }

        void Refresh(CargoRamp ramp, bool force)
        {
            if (ramp == null) return;
            if (float.IsNaN(nativeHinge)) nativeHinge = HC77DoorNative.Get(HC77DoorNative.HingeAngle, ramp);
            var i = Sample();
            HC77RampPoseKind kind = HC77RampPoseLogic.Select(settings, i);
            bool ground = kind == HC77RampPoseKind.GroundParked || kind == HC77RampPoseKind.GroundMoving;
            if (ground && float.IsNaN(i.HingeHeight)) return;          // no ground under the hinge: keep the current pose
            float target = HC77RampPoseLogic.TargetHingeAngle(settings, i, out kind);
            LastKind = kind;
            float current = HC77DoorNative.Get(HC77DoorNative.HingeAngle, ramp);
            if (!force && !HC77RampPoseLogic.NeedsRePose(settings, current, target)) return;
            TargetHingeAngle = target;
            HC77DoorNative.Set(HC77DoorNative.HingeAngle, ramp, target);
            if (HC77DoorNative.GetState(ramp) == HC77DoorNative.StateOpen) HC77DoorNative.SetState(ramp, HC77DoorNative.StateOpening);
        }

        protected override void RestoreNative()
        {
            tokens.Clear();
            var ramp = Ramp;
            if (ramp != null && !float.IsNaN(nativeHinge)) HC77DoorNative.Set(HC77DoorNative.HingeAngle, ramp, nativeHinge);
        }
    }
}
