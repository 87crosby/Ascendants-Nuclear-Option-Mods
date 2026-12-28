// SU57EngineFans: spins the left and right first-stage compressor fan rotors (art motion frames FanRotor_L / FanRotor_R)
// inside the forward engine nacelles based on each Turbojet's live RPM ratio (and airflow windmilling if an engine is shut
// down in flight while the nacelle stays attached).
//
// Binding rules (damage-ready-aircraft.md):
//   * No design part GameObject name literals and no part-count assumptions.
//   * Walks Aircraft.partLookup so both simple physics (remote) and complex physics (unparented scene-root UnitParts) are found.
//   * Each rotor transform's initial localRotation is saved at bind and restored in RestoreNative().
//   * Zero per-frame heap allocation; runs in LateUpdate (SU57Feature.FrameStep) so camera rendering sees smooth motion.
using System;
using HarmonyLib;
using UnityEngine;

namespace SU57Runtime
{
    public sealed class SU57EngineFans : SU57Feature
    {
        const string LeftRotorFrame = "FanRotor_L";
        const string RightRotorFrame = "FanRotor_R";

        // Turbojet.FixedUpdate uses these in addition to Ignition. Behaviour.enabled
        // alone stays true after an engine failure, and a stopped jet can still coast.
        static readonly AccessTools.FieldRef<Turbojet, bool> Operable = AccessTools.FieldRefAccess<Turbojet, bool>("operable");
        static readonly AccessTools.FieldRef<Turbojet, bool> HasFuel = AccessTools.FieldRefAccess<Turbojet, bool>("hasFuel");
        static readonly AccessTools.FieldRef<Turbojet, float> Density = AccessTools.FieldRefAccess<Turbojet, float>("minDensity");
        static readonly int Brightness = Shader.PropertyToID("_Brightness");
        static readonly int Emission = Shader.PropertyToID("_EmissionColor");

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
            public Renderer Glow, Flame;
            public UnitPart Outlet;
            public MeshRenderer Light;
            public Transform FlameScale;
            public Vector3 RestScale, RestPosition;
            public MaterialPropertyBlock OriginalBlock, Effect, OriginalFlame;
            public bool FlameOverride;
            public float Heat;
        }

        FanChannel left;
        FanChannel right;
        readonly SU57BurnerLight lights = new SU57BurnerLight();
        bool bound;
        bool loggedBind;

        public SU57EngineFans(SU57AircraftController owner) : base(owner, "EngineFans")
        {
            left.IsRight = false;
            right.IsRight = true;
        }

        public override bool Enabled =>
            !Failed
            && SU57Plugin.On(SU57Plugin.EngineFanSpin)
            && (owner.Mode == SU57SimMode.Local || owner.Mode == SU57SimMode.Remote);

        internal void ApplySwitch()
        {
            if (!SU57Plugin.On(SU57Plugin.EngineFanSpin)) RestoreNative();
        }

        protected internal override void OnModeChanged(SU57SimMode previous, SU57SimMode current)
        {
            if (current == SU57SimMode.Local || current == SU57SimMode.Remote)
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
            bound = true;
            var a = Aircraft;
            if (a == null) return;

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
                        string key = t.name;
                        if (key == "AfterburnerRig_L") BindExhaust(ref left, t, "L");
                        if (key == "AfterburnerRig_R") BindExhaust(ref right, t, "R");
                        if (left.Rotor == null && string.Equals(key, LeftRotorFrame, StringComparison.Ordinal))
                        {
                            left.Rotor = t;
                            left.NacellePart = t.GetComponentInParent<UnitPart>();
                            left.BaseRotation = t.localRotation;
                        }
                        else if (right.Rotor == null && string.Equals(key, RightRotorFrame, StringComparison.Ordinal))
                        {
                            right.Rotor = t;
                            right.NacellePart = t.GetComponentInParent<UnitPart>();
                            right.BaseRotation = t.localRotation;
                        }
                    }
                    if (left.Rotor && right.Rotor && left.Flame && right.Flame) break;
                }
            }

            // Match native IEngine instances to port (x < 0) and starboard (x >= 0) in aircraft-local space.
            if (a.engines != null)
            {
                var rootTf = a.transform;
                for (int i = 0; i < a.engines.Count; i++)
                {
                    var eng = a.engines[i];
                    if (eng == null) continue;
                    var comp = eng as Component;
                    bool isRight = i == 1;
                    if (comp != null && rootTf != null)
                    {
                        float lx = rootTf.InverseTransformPoint(comp.transform.position).x;
                        if (Mathf.Abs(lx) > 0.05f) isRight = lx > 0f;
                    }
                    if (!isRight && left.Engine == null) BindEngine(ref left, eng, comp);
                    else if (isRight && right.Engine == null) BindEngine(ref right, eng, comp);
                    else if (left.Engine == null) BindEngine(ref left, eng, comp);
                    else if (right.Engine == null) BindEngine(ref right, eng, comp);
                }
            }

            if (!loggedBind)
            {
                loggedBind = true;
                int nRot = (left.Rotor != null ? 1 : 0) + (right.Rotor != null ? 1 : 0);
                int nEng = (left.Engine != null ? 1 : 0) + (right.Engine != null ? 1 : 0);
                SU57Log.Verbose($"{owner.DisplayName} EngineFans bound: {nRot}/2 rotors, {nEng}/2 engines.");
            }
        }

        static void BindExhaust(ref FanChannel ch, Transform rig, string side)
        {
            if (ch.FlameScale) return;
            var scale = rig.Find("AfterburnerFlameScale_" + side);
            var flame = scale ? scale.Find("afterburner_flame_" + side) : null;
            var glow = rig.Find("afterburner_glow_" + side);
            if (!flame) return;
            ch.Outlet = rig.GetComponentInParent<UnitPart>(true);
            ch.Flame = flame.GetComponent<Renderer>();
            if (glow) ch.Glow = glow.GetComponent<Renderer>();
            ch.FlameScale = scale;
            ch.RestScale = scale.localScale; ch.RestPosition = scale.localPosition;
            ch.OriginalBlock = new MaterialPropertyBlock(); ch.Effect = new MaterialPropertyBlock();
            if (ch.Glow) ch.Glow.GetPropertyBlock(ch.OriginalBlock);
        }

        static void ReleaseFlame(ref FanChannel ch)
        {
            if (ch.Light && ch.Light.enabled) ch.Light.enabled = false;
            if (!ch.FlameOverride) return;
            if (ch.Flame) ch.Flame.SetPropertyBlock(ch.OriginalFlame.isEmpty ? null : ch.OriginalFlame);
            ch.FlameOverride = false;
        }

        void Exhaust(ref FanChannel ch, Aircraft aircraft, bool running, float rpm, float dt)
        {
            if (!ch.Flame || !ch.FlameScale)
            {
                ReleaseFlame(ref ch);
                return;
            }
            // Keep the nozzle exit fixed while changing length on the parent transform.
            // Native code writes the child's scale and brightness every physics update.
            // Read the smoothed native flame on this outlet. Fan visibility and
            // local RPM telemetry can be absent on a remote aircraft.
            bool attached = ch.Outlet && ch.Outlet.parentUnit == aircraft && !ch.Outlet.IsDetached();
            bool eligible = running || ch.Engine == null || owner.Mode == SU57SimMode.Remote;
            bool visible = attached && eligible && !aircraft.disabled && aircraft.Ignition &&
                ch.Flame.enabled && !ch.Flame.forceRenderingOff && ch.Flame.gameObject.activeInHierarchy;
            var material = visible ? ch.Flame.sharedMaterial : null;
            bool nativeBrightness = material && material.HasProperty(Brightness);
            float b = SU57BurnerShape.Power(visible, nativeBrightness ? material.GetFloat(Brightness) : 72f);
            if (b > 0f)
            {
                float wave = Mathf.Sin(Time.time * 14.2f + (ch.IsRight ? 1.8f : 0f));
                float len = SU57FanSpinLogic.FlameLength(b, wave);
                var scale = ch.RestScale; var pos = ch.RestPosition;
                scale.x *= .91f + .09f * b; scale.y *= .91f + .09f * b;
                scale.z *= len; pos.z = SU57BurnerShape.Lip + (pos.z - SU57BurnerShape.Lip) * len;
                ch.FlameScale.localScale = scale; ch.FlameScale.localPosition = pos;
                // Boost the side profile through the renderer only. Reading the
                // material above therefore never feeds our gain back into itself.
                if (nativeBrightness)
                {
                    if (!ch.FlameOverride)
                    {
                        ch.OriginalFlame ??= new MaterialPropertyBlock();
                        ch.Flame.GetPropertyBlock(ch.OriginalFlame);
                        ch.FlameOverride = true;
                    }
                    ch.Flame.GetPropertyBlock(ch.Effect);
                    ch.Effect.SetFloat(Brightness, b * 72f * 1.35f);
                    ch.Flame.SetPropertyBlock(ch.Effect);
                }
                lights.Show(ref ch.Light, ch.FlameScale.parent, ch.Flame, ch.Glow, b, len, wave);
            }
            else
            {
                ReleaseFlame(ref ch);
                if (ch.FlameScale.localScale != ch.RestScale)
                {
                    ch.FlameScale.localScale = ch.RestScale;
                    ch.FlameScale.localPosition = ch.RestPosition;
                }
            }
            if (!ch.Glow) return;
            float target = attached && (running || b > 0f) ? SU57FanSpinLogic.CoreHeat(rpm, b) : 0f;
            ch.Heat = Mathf.Lerp(ch.Heat, target, 1f - Mathf.Exp(-dt * (target > ch.Heat ? 12f : 4f)));
            if (ch.Heat < .001f && !running) ch.Heat = 0f;
            // Retain the native radial texture, shifting from dark amber to a warm white core.
            var tint = Color.Lerp(new Color(1f,.215f,.045f), new Color(1f,.78f,.56f), b);
            ch.Glow.GetPropertyBlock(ch.Effect);
            // This is a linear emission multiplier, not a display-space color.
            // Keep the HDR intensity out of color-space conversion and alpha.
            ch.Effect.SetVector(Emission, new Vector4(tint.r * ch.Heat, tint.g * ch.Heat, tint.b * ch.Heat, 1f));
            ch.Glow.SetPropertyBlock(ch.Effect);
        }

        static void BindEngine(ref FanChannel ch, IEngine eng, Component comp)
        {
            ch.Engine = eng;
            ch.EngineBehaviour = eng as Behaviour;
            ch.EnginePart = comp != null ? comp.GetComponentInParent<UnitPart>() : null;
        }

        protected override void FrameStep(float dt)
        {
            if (!bound) Bind();
            if (dt <= 0f) return;
            var a = Aircraft;
            if (a == null) return;
            float airspeed = a.speed;
            bool aircraftAlive = !a.disabled;
            StepChannel(ref left, a, aircraftAlive, airspeed, dt);
            StepChannel(ref right, a, aircraftAlive, airspeed, dt);
        }

        void StepChannel(ref FanChannel ch, Aircraft a, bool aircraftAlive, float airspeed, float dt)
        {
            if (!ch.Rotor && !ch.Flame && !ch.Light) return;
            bool nacelleAttached = ch.NacellePart != null && ch.NacellePart.parentUnit == a && !ch.NacellePart.IsDetached();
            bool engineAttached = ch.EnginePart == null || (ch.EnginePart.parentUnit == a && !ch.EnginePart.IsDetached());
            bool engineEnabled = aircraftAlive && engineAttached && a.Ignition && ch.Engine != null
                && ch.EngineBehaviour && ch.EngineBehaviour.isActiveAndEnabled;
            if (engineEnabled && ch.Engine is Turbojet jet)
                engineEnabled = Operable(jet) && HasFuel(jet) && a.airDensity > Density(jet);
            float rpm = engineEnabled ? ch.Engine.GetRPMRatio() : 0f;
            Exhaust(ref ch, a, engineEnabled, rpm, dt);
            if (!ch.Rotor) return;
            float target = SU57FanSpinLogic.ComputeTargetDegPerSec(nacelleAttached, engineEnabled, rpm, airspeed);
            ch.SpeedDegPerSec = SU57FanSpinLogic.StepSpeed(ch.SpeedDegPerSec, target, dt);
            if (ch.SpeedDegPerSec > 0f)
            {
                ch.AngleDeg = SU57FanSpinLogic.AdvanceAngle(ch.AngleDeg, ch.SpeedDegPerSec, dt);
                float signed = SU57FanSpinLogic.SpinSign(ch.IsRight) * ch.AngleDeg;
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
            ch.Heat = 0f;
            ReleaseFlame(ref ch);
            if (ch.Glow) ch.Glow.SetPropertyBlock(ch.OriginalBlock);
            if (ch.FlameScale)
            {
                ch.FlameScale.localScale = ch.RestScale;
                ch.FlameScale.localPosition = ch.RestPosition;
            }
            if (ch.Rotor != null) ch.Rotor.localRotation = ch.BaseRotation;
        }

        protected override void ReleaseOnTeardown()
        {
            if (left.Light) UnityEngine.Object.Destroy(left.Light.gameObject);
            if (right.Light) UnityEngine.Object.Destroy(right.Light.gameObject);
            lights.Dispose();
            left = default;
            right = default;
            bound = false;
        }
    }
}
