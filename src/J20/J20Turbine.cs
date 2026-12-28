// Turns the turbine wheel at the bottom of each nozzle with that engine's
// intake fan. J20EngineFans runs first in the same LateUpdate and already
// handles RPM, spool-up, coast-down, windmilling, direction and the
// EngineFanSpin switch. This feature copies its angle and draws one wheel.
// It never writes engine, flight, damage or sound state.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace J20Runtime
{
    public sealed class J20Turbine : J20Feature
    {
        const float Depth = 1.408f, Diameter = .823f;
        const int MaxAttempts = 24;
        static readonly Mesh[] Shared = new Mesh[2];

        sealed class Wheel
        {
            internal readonly string Suffix;
            internal readonly bool Right;
            internal UnitPart Nozzle;
            internal MeshRenderer Shroud, Blades;
            internal Transform Exit, Rotor;
            internal GameObject Frame;
            internal Wheel(bool right) { Right = right; Suffix = right ? "_R" : "_L"; }
        }

        readonly Wheel left = new Wheel(false), right = new Wheel(true);
        float nextBind;
        int attempts;

        public J20Turbine(J20AircraftController owner) : base(owner, "Turbine") { }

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
            if (current != J20SimMode.Local && current != J20SimMode.Remote) RestoreNative();
        }

        protected override void FrameStep(float dt)
        {
            var a = Aircraft;
            if (a == null) return;
            if ((!left.Rotor || !right.Rotor) && attempts < MaxAttempts && Time.unscaledTime >= nextBind) Bind(a);
            Step(left, a);
            Step(right, a);
        }

        void Bind(Aircraft a)
        {
            nextBind = Time.unscaledTime + .35f;
            attempts++;
            if (a.partLookup == null) return;
            foreach (var p in a.partLookup)
            {
                if (p == null || p.parentUnit != a || p.IsDetached()) continue;
                foreach (var t in p.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null) continue;
                    Consider(left, t);
                    Consider(right, t);
                }
            }
            Build(left, a);
            Build(right, a);
            if (left.Rotor && right.Rotor) J20Log.Verbose($"{owner.DisplayName} Turbine bound: 2/2 wheels.");
            else if (attempts == MaxAttempts)
                J20Log.WarnOnce("turbine-bind", "Turbine wheels incomplete. The fixed vanes stay visible.");
        }

        static void Consider(Wheel w, Transform t)
        {
            if (!w.Exit && string.Equals(t.name, "NozzleExit" + w.Suffix, StringComparison.Ordinal)) w.Exit = t;
            else if (!w.Shroud && string.Equals(t.name, "NozzleShroud" + w.Suffix, StringComparison.Ordinal))
                w.Shroud = t.GetComponent<MeshRenderer>();
        }

        // Compose local transforms. World positions lose a millimetre or two far from the map centre.
        static Matrix4x4 Within(Transform node, Transform body)
        {
            var m = Matrix4x4.identity;
            for (; node && node != body; node = node.parent)
                m = Matrix4x4.TRS(node.localPosition, node.localRotation, node.localScale) * m;
            if (node != body) throw new InvalidOperationException("Nozzle markers sit on different parts");
            return m;
        }

        static void Build(Wheel w, Aircraft a)
        {
            if (w.Rotor || !w.Exit || !w.Shroud || !w.Shroud.sharedMaterial) return;
            var part = w.Shroud.GetComponentInParent<UnitPart>(true);
            if (part == null || part.parentUnit != a || part.IsDetached()) return;
            var body = part.transform;
            var shroud = w.Shroud.transform;
            // The nozzle mesh is modelled on the aircraft axes, so its +Z is forward.
            var centre = Within(shroud, body).inverse.MultiplyPoint3x4(
                Within(w.Exit, body).MultiplyPoint3x4(Vector3.zero)) + Vector3.forward * Depth;

            int side = w.Right ? 1 : 0, layer = shroud.gameObject.layer;
            if (!Shared[side]) Shared[side] = new J20TurbineGeometry(w.Right).Build("J20 turbine wheel" + w.Suffix);
            w.Nozzle = part;
            w.Frame = new GameObject("J20_TurbineFrame" + w.Suffix) { layer = layer };
            w.Frame.transform.SetParent(shroud, false);
            w.Frame.transform.localPosition = centre;
            var wheel = new GameObject("J20_TurbineRotor" + w.Suffix) { layer = layer };
            wheel.transform.SetParent(w.Frame.transform, false);
            wheel.AddComponent<MeshFilter>().sharedMesh = Shared[side];
            w.Blades = wheel.AddComponent<MeshRenderer>();
            w.Blades.sharedMaterial = w.Shroud.sharedMaterial;
            w.Blades.shadowCastingMode = ShadowCastingMode.Off;
            // The casing must keep shading the wheel, or sunlight would light it through the metal.
            w.Blades.receiveShadows = w.Shroud.receiveShadows;
            w.Blades.lightProbeUsage = w.Shroud.lightProbeUsage;
            w.Blades.reflectionProbeUsage = w.Shroud.reflectionProbeUsage;
            w.Blades.renderingLayerMask = w.Shroud.renderingLayerMask;
            // Stop drawing the wheel when it is only a few pixels tall. The fixed vanes remain.
            var lod = w.Frame.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.005f, new Renderer[] { w.Blades }) });
            lod.localReferencePoint = Vector3.zero;
            lod.size = Diameter;
            w.Rotor = wheel.transform;
        }

        void Step(Wheel w, Aircraft a)
        {
            if (!w.Rotor) return;
            bool visible = w.Shroud && w.Shroud.enabled && !w.Shroud.forceRenderingOff;
            if (w.Blades.enabled != visible) w.Blades.enabled = visible;
            // A nozzle that has broken off keeps its wheel, stopped where it was.
            if (!w.Nozzle || w.Nozzle.parentUnit != a || w.Nozzle.IsDetached()) return;
            var fans = owner.EngineFans;
            if (fans != null && !fans.Failed)
                w.Rotor.localRotation = Quaternion.Euler(0f, 0f, fans.SignedAngle(w.Right));
        }

        void Release()
        {
            foreach (var w in new[] { left, right })
            {
                if (w.Frame) Object.Destroy(w.Frame);
                w.Frame = null;
                w.Rotor = w.Exit = null;
                w.Shroud = w.Blades = null;
                w.Nozzle = null;
            }
            attempts = 0;
            nextBind = 0f;
        }

        protected override void RestoreNative() => Release();
        protected override void ReleaseOnTeardown() => Release();
    }
}
