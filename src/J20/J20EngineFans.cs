// J20EngineFans: spins the left and right first-stage compressor fan rotors (art motion frames FanRotor_L / FanRotor_R)
// inside the forward engine nacelles based on each Turbojet's live RPM ratio (and airflow windmilling if an engine is shut
// down in flight while the nacelle stays attached).
//
// Binding rules (damage-ready-aircraft.md):
//   * No design part GameObject name literals and no part-count assumptions.
//   * Walks Aircraft.partLookup so both simple physics (remote) and complex physics (unparented scene-root UnitParts) are found.
//   * Each rotor transform's initial localRotation is saved at bind and restored in RestoreNative().
//   * Zero per-frame heap allocation; runs in LateUpdate (J20Feature.FrameStep) so camera rendering sees smooth motion.
using System;
using UnityEngine;

namespace J20Runtime
{
    public sealed class J20EngineFans : J20Feature
    {
        const string LeftRotorFrame = "FanRotor_L";
        const string RightRotorFrame = "FanRotor_R";

        struct FanChannel
        {
            public Transform Rotor;
            public UnitPart NacellePart;
            public IEngine Engine;
            public Behaviour EngineBehaviour;
            public UnitPart EnginePart;
            public Quaternion BaseRotation;
            public float SpeedDegPerSec;
            public float AngleDeg;
            public bool IsRight;
            public J20Plume Plume;
        }

        FanChannel left;
        FanChannel right;
        bool bound;
        bool loggedBind;
        float retryAt;

        public J20EngineFans(J20AircraftController owner) : base(owner, "EngineFans")
        {
            left.IsRight = false;
            right.IsRight = true;
        }

        public override bool Enabled =>
            !Failed
            && J20Plugin.On(J20Plugin.EngineFanSpin)
            && (owner.Mode == J20SimMode.Local || owner.Mode == J20SimMode.Remote);

        internal void ApplySwitch()
        {
            if (!J20Plugin.On(J20Plugin.EngineFanSpin)) RestoreNative();
        }

        protected internal override void OnModeChanged(J20SimMode previous, J20SimMode current)
        {
            if (current == J20SimMode.Local || current == J20SimMode.Remote)
            {
                if (!bound) Bind();
            }
            else if (bound)
            {
                RestoreNative();
            }
        }

        void Bind()
        {
            var a = Aircraft;
            if (a == null) return;
            bound = true;
            retryAt = Time.unscaledTime + .45f;

            // Locate FanRotor_L and FanRotor_R across Aircraft.partLookup (works in both Simple and Complex physics).
            if (a.partLookup != null)
            {
                foreach (var p in a.partLookup)
                {
                    if (p == null || p.parentUnit != a) continue;
                    if (left.Rotor && right.Rotor && left.Plume!=null && right.Plume!=null) break;
                    var ts = p.GetComponentsInChildren<Transform>(true);
                    for (int i = 0; i < ts.Length; i++)
                    {
                        var t = ts[i];
                        if (t != null && t.name == "AfterburnerRig_L" && left.Plume == null)
                            left.Plume = new J20Plume(t, p, false);
                        if (t != null && t.name == "AfterburnerRig_R" && right.Plume == null)
                            right.Plume = new J20Plume(t, p, true);
                        if (t == null) continue;
                        if (left.Rotor == null && string.Equals(t.name, LeftRotorFrame, StringComparison.Ordinal))
                        {
                            left.Rotor = t;
                            left.NacellePart = t.GetComponentInParent<UnitPart>(true);
                            left.BaseRotation = t.localRotation;
                        }
                        else if (right.Rotor == null && string.Equals(t.name, RightRotorFrame, StringComparison.Ordinal))
                        {
                            right.Rotor = t;
                            right.NacellePart = t.GetComponentInParent<UnitPart>(true);
                            right.BaseRotation = t.localRotation;
                        }
                    }
                }
            }

            BindEngines(a);

            if (!loggedBind && left.Engine != null && right.Engine != null && left.Rotor && right.Rotor)
            {
                loggedBind = true;
                int nRot = (left.Rotor != null ? 1 : 0) + (right.Rotor != null ? 1 : 0);
                int nEng = (left.Engine != null ? 1 : 0) + (right.Engine != null ? 1 : 0);
                var summary = $"{owner.DisplayName} EngineFans bound: {nRot}/2 rotors, {nEng}/2 engines.";
                J20Log.Verbose(summary);
            }
        }

        // Turbojet.Awake adds itself to engineStates; Aircraft.engines stays empty for jets. In full
        // physics each part leaves the aircraft root, so looking for a child there finds nothing.
        void BindEngines(Aircraft a)
        {
            var states = a.engineStates;
            if (states == null) return;
            for (int i = 0; i < states.Count; i++)
            {
                var jet = states[i] as Turbojet;
                if (jet == null || ReferenceEquals(jet, left.Engine) || ReferenceEquals(jet, right.Engine)) continue;
                var part = jet.GetComponentInParent<UnitPart>(true);
                if (part == null || part.parentUnit != a || part.IsDetached()) continue;
                float x = a.transform.InverseTransformPoint(jet.transform.position).x;
                if (x < -0.05f && left.Engine == null) BindEngine(ref left, jet, part);
                else if (x > 0.05f && right.Engine == null) BindEngine(ref right, jet, part);
            }
        }

        static void BindEngine(ref FanChannel ch, Turbojet jet, UnitPart part)
        {
            ch.Engine = jet;
            ch.EngineBehaviour = jet;
            ch.EnginePart = part;
        }

        protected override void FrameStep(float dt)
        {
            if (!bound || (Time.unscaledTime >= retryAt && (!loggedBind || left.Plume == null || right.Plume == null))) Bind();
            if (dt <= 0f) return;
            var a = Aircraft;
            if (a == null) return;
            float airspeed = a.speed;
            bool aircraftAlive = !a.disabled;
            StepChannel(ref left, a, aircraftAlive, airspeed, dt);
            StepChannel(ref right, a, aircraftAlive, airspeed, dt);
        }

        static void StepChannel(ref FanChannel ch, Aircraft a, bool aircraftAlive, float airspeed, float dt)
        {
            bool nacelleAttached = ch.NacellePart != null && ch.NacellePart.parentUnit == a && !ch.NacellePart.IsDetached();
            bool engineAttached = ch.EnginePart != null && ch.EnginePart.parentUnit == a && !ch.EnginePart.IsDetached();
            // The engine's own RPM already covers start-up and shutdown, so the rotor follows it down as well.
            bool engineEnabled = aircraftAlive && engineAttached && ch.Engine != null
                && ch.EngineBehaviour != null && ch.EngineBehaviour.enabled;
            float rpm = engineEnabled ? ch.Engine.GetRPMRatio() : 0f;
            // The visible afterburner is authoritative for display. The fan
            // can windmill, be unbound or be culled independently of the nozzle.
            ch.Plume?.Step(a);
            if (ch.Rotor == null) return;
            float target = J20FanSpinLogic.ComputeTargetDegPerSec(nacelleAttached, engineEnabled, rpm, airspeed);
            ch.SpeedDegPerSec = J20FanSpinLogic.StepSpeed(ch.SpeedDegPerSec, target, dt);
            if (ch.SpeedDegPerSec > 0f)
            {
                ch.AngleDeg = J20FanSpinLogic.AdvanceAngle(ch.AngleDeg, ch.SpeedDegPerSec, dt);
                float signed = J20FanSpinLogic.SpinSign(ch.IsRight) * ch.AngleDeg;
                ch.Rotor.localRotation = ch.BaseRotation * Quaternion.Euler(0f, 0f, signed);
            }
        }

        /// <summary>Displayed fan angle about local +Z in degrees, with its direction. The turbine wheel shares it.</summary>
        internal float SignedAngle(bool isRight)
        {
            float angle = isRight ? right.AngleDeg : left.AngleDeg;
            return J20FanSpinLogic.SpinSign(isRight) * angle;
        }

        protected override void RestoreNative()
        {
            RestoreChannel(ref left);
            RestoreChannel(ref right);
            loggedBind = bound = false;
        }

        static void RestoreChannel(ref FanChannel ch)
        {
            ch.SpeedDegPerSec = 0f;
            ch.Plume?.Dispose();
            ch.Plume = null;
            ch.AngleDeg = 0f;
            if (ch.Rotor != null) ch.Rotor.localRotation = ch.BaseRotation;
        }

        protected override void ReleaseOnTeardown()
        {
            left.Plume?.Dispose();
            right.Plume?.Dispose();
            left = default;
            right = default;
            bound = false;
        }
    }
}
