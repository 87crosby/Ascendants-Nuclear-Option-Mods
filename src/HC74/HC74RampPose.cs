// HC74RampPose (lane runtime-A1, R3): rear-ramp pose per load (G2 toe solver on the ground) and the Rapid Dragon air extraction
// pose; decisions in Logic/HC74RampPoseLogic.cs. functional.doors.poses.owner [V]: writes the protected hingeAngle (BayDoor.cs:6)
// by reflection and, when the ramp is already open, sets rampState back to opening so Opening() slews to the new pose at
// openSpeed (CargoRamp.cs:184). The pose is applied before every native opening (P02 prefix, HC74DoorController.BeforeRampOpen).
using System;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    public sealed class HC74RampPose : HC74Feature
    {
        readonly HC74RampPoseSettings settings;
        readonly HC74ExtractionTokens tokens = new HC74ExtractionTokens();
        float nativeHinge = float.NaN;
        public HC74RampPoseKind LastKind { get; private set; } = HC74RampPoseKind.AirNative;
        /// <summary>The hingeAngle the pose last targeted (frozen MP state owner: HC74RampPose.TargetHingeAngle).</summary>
        public float TargetHingeAngle { get; private set; } = float.NaN;

        public HC74RampPose(HC74AircraftController owner) : base(owner, "RampPose")
        {
            settings = HC74RampPoseSettings.From(owner.Config);
        }

        public override bool Enabled => owner.Mode == HC74SimMode.Local && HC74Plugin.On(HC74A1Switches.RampPose) && HC74DoorNative.Ready;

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

        HC74RampPoseInputs Sample()
        {
            var a = Aircraft;
            var i = new HC74RampPoseInputs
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
                var part = owner.Parts.Find(owner.Config?.Names?.RearRamp ?? HC74Names.Ramp);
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
            Refresh(ramp, force: true);
        }

        protected override void FrameStep(float dt)
        {
            var ramp = Ramp;
            if (ramp == null || !HC74DoorNative.RampOpenOrOpening(ramp)) return;
            Refresh(ramp, force: false);
        }

        void Refresh(CargoRamp ramp, bool force)
        {
            if (ramp == null) return;
            if (float.IsNaN(nativeHinge)) nativeHinge = HC74DoorNative.Get(HC74DoorNative.HingeAngle, ramp);
            var i = Sample();
            HC74RampPoseKind kind = HC74RampPoseLogic.Select(settings, i);
            bool ground = kind == HC74RampPoseKind.GroundParked || kind == HC74RampPoseKind.GroundMoving;
            if (ground && float.IsNaN(i.HingeHeight)) return;          // no ground under the hinge: keep the current pose
            float target = HC74RampPoseLogic.TargetHingeAngle(settings, i, out kind);
            LastKind = kind;
            float current = HC74DoorNative.Get(HC74DoorNative.HingeAngle, ramp);
            if (!force && !HC74RampPoseLogic.NeedsRePose(settings, current, target)) return;
            TargetHingeAngle = target;
            HC74DoorNative.Set(HC74DoorNative.HingeAngle, ramp, target);
            if (HC74DoorNative.GetState(ramp) == HC74DoorNative.StateOpen) HC74DoorNative.SetState(ramp, HC74DoorNative.StateOpening);
        }

        protected override void RestoreNative()
        {
            tokens.Clear();
            var ramp = Ramp;
            if (ramp != null && !float.IsNaN(nativeHinge)) HC74DoorNative.Set(HC74DoorNative.HingeAngle, ramp, nativeHinge);
        }
    }
}
