// J35EngineFans: spins the left and right first-stage compressor fan rotors (art motion frames FanRotor_L / FanRotor_R)
// inside the forward engine nacelles based on each Turbojet's live RPM ratio (and airflow windmilling if an engine is shut
// down in flight while the nacelle stays attached).
//
// Binding rules (damage-ready-aircraft.md):
//   * No design part GameObject name literals and no part-count assumptions.
//   * Walks Aircraft.partLookup so both simple physics (remote) and complex physics (unparented scene-root UnitParts) are found.
//   * Each rotor transform's initial localRotation is saved at bind and restored in RestoreNative().
//   * Zero per-frame heap allocation; runs in LateUpdate (J35Feature.FrameStep) so camera rendering sees smooth motion.
using System;
using UnityEngine;

namespace J35Runtime
{
    public sealed class J35EngineFans : J35Feature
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
        }

        FanChannel left;
        FanChannel right;
        bool bound;
        bool warned;
        float waitingSeconds;

        public J35EngineFans(J35AircraftController owner) : base(owner, "EngineFans")
        {
            left.IsRight = false;
            right.IsRight = true;
        }

        public override bool Enabled =>
            !Failed
            && J35Plugin.On(J35Plugin.EngineFanSpin)
            && (owner.Mode == J35SimMode.Local || owner.Mode == J35SimMode.Remote);

        internal void ApplySwitch()
        {
            if (!J35Plugin.On(J35Plugin.EngineFanSpin)) RestoreNative();
        }

        protected internal override void OnModeChanged(J35SimMode previous, J35SimMode current)
        {
            if (current == J35SimMode.Local || current == J35SimMode.Remote)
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
            if (a == null || a.partLookup == null || a.partLookup.Count == 0) return;
            bound = true;

            // Locate FanRotor_L and FanRotor_R across Aircraft.partLookup (works in both Simple and Complex physics).
            if (a.partLookup != null)
            {
                foreach (var p in a.partLookup)
                {
                    if (p == null || p.parentUnit != a) continue;
                    var ts = p.GetComponentsInChildren<Transform>(true);
                    for (int i = 0; i < ts.Length; i++)
                    {
                        var t = ts[i];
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
                    if (left.Rotor != null && right.Rotor != null) break;
                }
            }

            BindEngines(a);
        }

        // Turbojet.Awake registers in engineStates, which can fill after the aircraft's
        // first mode change. Never rescan the artwork or replace a damaged side.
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
                if (x >  0.05f && right.Engine == null) BindEngine(ref right, jet, part);
            }

            if (left.Engine == null || right.Engine == null) return;
            if (left.Rotor != null && right.Rotor != null)
                J35Log.Info($"{owner.DisplayName} EngineFans bound: 2/2 rotors, 2/2 engines.");
            else WarnIncomplete();
        }

        void WarnIncomplete()
        {
            if (warned) return;
            warned = true;
            int nRot = (left.Rotor != null ? 1 : 0) + (right.Rotor != null ? 1 : 0);
            int nEng = (left.Engine != null ? 1 : 0) + (right.Engine != null ? 1 : 0);
            J35Log.Warn($"{owner.DisplayName} EngineFans bound: {nRot}/2 rotors, {nEng}/2 engines.");
        }

        static void BindEngine(ref FanChannel ch, Turbojet jet, UnitPart part)
        {
            ch.Engine = jet;
            ch.EngineBehaviour = jet;
            ch.EnginePart = part;
        }

        protected override void FrameStep(float dt)
        {
            if (!bound) Bind();
            if (dt <= 0f) return;
            var a = Aircraft;
            if (a == null) return;
            if (bound && (left.Engine == null || right.Engine == null))
            {
                BindEngines(a);
                waitingSeconds += dt;
                if (!warned && waitingSeconds >= 5f && (left.Engine == null || right.Engine == null))
                    WarnIncomplete();
            }
            float airspeed = a.speed;
            bool aircraftAlive = !a.disabled;
            StepChannel(ref left, a, aircraftAlive, airspeed, dt);
            StepChannel(ref right, a, aircraftAlive, airspeed, dt);
        }

        static void StepChannel(ref FanChannel ch, Aircraft a, bool aircraftAlive, float airspeed, float dt)
        {
            if (ch.Rotor == null) return;
            bool nacelleAttached = ch.NacellePart != null && ch.NacellePart.parentUnit == a && !ch.NacellePart.IsDetached();
            bool engineAttached = ch.EnginePart != null && ch.EnginePart.parentUnit == a && !ch.EnginePart.IsDetached();
            bool engineEnabled = aircraftAlive && engineAttached && ch.Engine != null
                && ch.EngineBehaviour != null && ch.EngineBehaviour.enabled;
            float rpm = engineEnabled ? ch.Engine.GetRPMRatio() : 0f;
            float target = J35FanSpinLogic.ComputeTargetDegPerSec(nacelleAttached, engineEnabled, rpm, airspeed);
            ch.SpeedDegPerSec = J35FanSpinLogic.StepSpeed(ch.SpeedDegPerSec, target, dt);
            if (ch.SpeedDegPerSec > 0f)
            {
                ch.AngleDeg = J35FanSpinLogic.AdvanceAngle(ch.AngleDeg, ch.SpeedDegPerSec, dt);
                float signed = J35FanSpinLogic.SpinSign(ch.IsRight) * ch.AngleDeg;
                ch.Rotor.localRotation = ch.BaseRotation * Quaternion.Euler(0f, 0f, signed);
            }
        }

        protected override void RestoreNative()
        {
            RestoreChannel(ref left);
            RestoreChannel(ref right);
        }

        static void RestoreChannel(ref FanChannel ch)
        {
            ch.SpeedDegPerSec = 0f;
            ch.AngleDeg = 0f;
            if (ch.Rotor != null) ch.Rotor.localRotation = ch.BaseRotation;
        }

        protected override void ReleaseOnTeardown()
        {
            left = default;
            right = default;
            bound = false;
        }
    }
}
