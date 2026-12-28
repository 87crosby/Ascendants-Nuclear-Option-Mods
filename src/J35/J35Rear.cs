// J-35 visual pass, after J35EngineFans in the controller's LateUpdate.
// Retain native ignition, brightness, texture animation, heat haze and audio.
// No engine, flight, particle or force parameter is written by this feature.
using UnityEngine;
using UnityEngine.Rendering;

namespace J35Runtime
{
    internal sealed class J35Rear : J35Feature
    {
        readonly Channel left = new Channel(false);
        readonly Channel right = new Channel(true);
        readonly J35BurnerLight light = new J35BurnerLight();
        float nextBind;
        int attempts;

        internal J35Rear(J35AircraftController controller) : base(controller, "Rear") { }

        public override bool Enabled => !Failed &&
            (owner.Mode == J35SimMode.Local || owner.Mode == J35SimMode.Remote);

        protected internal override void OnModeChanged(J35SimMode previous, J35SimMode current)
        {
            if (!Enabled) RestoreNative();
        }

        protected override void FrameStep(float dt)
        {
            var aircraft = Aircraft;
            if (!aircraft || !J35Plugin.IsOwned(aircraft)) return;
            if ((!left.Bound || !right.Bound) && Time.unscaledTime >= nextBind && attempts < 20)
            {
                nextBind = Time.unscaledTime + .35f;
                attempts++;
                if (aircraft.partLookup != null)
                {
                    foreach (var part in aircraft.partLookup)
                    {
                        if (!part || part.parentUnit != aircraft || part.IsDetached()) continue;
                        foreach (var x in part.GetComponentsInChildren<Transform>(true))
                        {
                            if (!x) continue;
                            string key = x.name;
                            if (!left.Bound) left.Consider(key, x);
                            if (!right.Bound) right.Consider(key, x);
                        }
                    }
                    left.Bind(aircraft);
                    right.Bind(aircraft);
                }
                if (left.Bound && right.Bound)
                    J35Log.Info(owner.DisplayName + " Rear artwork bound, two synchronized rotors and native circular plumes.");
                else if (attempts == 20)
                    J35Log.WarnOnce("rear-bind", "J-35 rear visual binding incomplete. Missing sides retain native effects.");
            }
            left.Step(aircraft,light);
            right.Step(aircraft,light);
        }

        void Release(bool restore)
        {
            left.Dispose(restore);
            right.Dispose(restore);
            light.Dispose();
            nextBind = 0;
            attempts = 0;
        }

        protected override void RestoreNative() => Release(true);
        protected override void ReleaseOnTeardown() => Release(false);

        sealed class Channel
        {
            // Native round meshes, as measured in SU57Systems.cs. Positive
            // local Z points into the aircraft along the actual moving rig.
            const float FlameRadius = .570f, FlameStart = .814f;
            const float GlowRadius = .517f, GlowEnd = .659f;
            static readonly int Brightness = Shader.PropertyToID("_Brightness");
            readonly bool right;
            readonly string suffix;
            Transform front, exit, vector, rig, scale, glow, rotor;
            Renderer flame, sleeve, glowRenderer;
            MeshRenderer blades, plume;
            UnitPart nozzle;
            GameObject frame;
            Mesh mesh;
            Quaternion inverseRest;
            Vector3 scaleRest, scalePosition, glowRest, glowPosition;
            bool fitted;
            internal bool Bound { get; private set; }

            internal Channel(bool starboard)
            {
                right = starboard;
                suffix = right ? "_R" : "_L";
            }

            internal void Consider(string key, Transform x)
            {
                if (key == "FanRotor" + suffix) front = x;
                else if (key == "NozzleExit" + suffix) exit = x;
                else if (key == "NozzleVector" + suffix) vector = x;
                else if (key == "NozzleShroud" + suffix) sleeve = x.GetComponent<MeshRenderer>();
                else if (key == "AfterburnerRig" + suffix) rig = x;
            }

            // Avoid subtracting world-space positions at large map coordinates.
            // NozzleExit and the center of the vector pivot both stay fixed
            // relative to the nozzle body while the petals and flame turn.
            static Matrix4x4 ToBody(Transform node, Transform body)
            {
                var m = Matrix4x4.identity;
                while (node && node != body)
                {
                    m = Matrix4x4.TRS(node.localPosition, node.localRotation, node.localScale) * m;
                    node = node.parent;
                }
                if (node != body) throw new System.InvalidOperationException("Unrelated J-35 nozzle markers");
                return m;
            }

            internal void Bind(Aircraft aircraft)
            {
                if (Bound || !front || !exit || !vector || !rig || !sleeve || !sleeve.sharedMaterial) return;
                nozzle = rig.GetComponentInParent<UnitPart>(true);
                if (!nozzle || nozzle.parentUnit != aircraft || nozzle.IsDetached()) return;
                scale = rig.Find("AfterburnerFlameScale" + suffix);
                glow = rig.Find("afterburner_glow" + suffix);
                var child = scale ? scale.Find("afterburner_flame" + suffix) : null;
                flame = child ? child.GetComponent<Renderer>() : null;
                if (!flame || !glow) return;
                glowRenderer=glow.GetComponent<Renderer>();
                scaleRest = scale.localScale;
                scalePosition = scale.localPosition;
                glowRest = glow.localScale;
                glowPosition = glow.localPosition;
                inverseRest = Quaternion.Inverse(front.localRotation);

                var body = nozzle.transform;
                var local = ToBody(sleeve.transform, body).inverse;
                var lip = (local * ToBody(exit, body)).MultiplyPoint3x4(Vector3.zero);
                var pivot = (local * ToBody(vector, body)).MultiplyPoint3x4(Vector3.zero);
                var axis = (pivot - lip).normalized;
                if (axis.sqrMagnitude < .99f)
                    throw new System.InvalidOperationException("J-35 nozzle markers coincide");

                // Seat the wheel behind the stationary return rings. Its
                // outer edge clears the bore for every rotation angle.
                int layer = sleeve.gameObject.layer;
                frame = new GameObject("J35_RearFrame" + suffix) { layer = layer };
                frame.transform.SetParent(sleeve.transform, false);
                frame.transform.localPosition = lip + axis * 1.28f;
                frame.transform.localRotation = Quaternion.LookRotation(axis, Vector3.up);
                var wheel = new GameObject("J35_RearRotor" + suffix) { layer = layer };
                rotor = wheel.transform;
                rotor.SetParent(frame.transform, false);
                mesh = new J35RearGeometry(right).Build(wheel.name);
                wheel.AddComponent<MeshFilter>().sharedMesh = mesh;
                blades = wheel.AddComponent<MeshRenderer>();
                blades.sharedMaterial = sleeve.sharedMaterial;
                blades.shadowCastingMode = ShadowCastingMode.Off;
                blades.receiveShadows = false;
                // Retire this small detail below a few pixels without altering
                // the aircraft's existing damage or LOD renderer tables.
                var lod = frame.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(.005f, new Renderer[] { blades }) });
                lod.localReferencePoint = Vector3.zero;
                lod.size = .632f;
                Bound = true;
            }

            internal void Step(Aircraft aircraft,J35BurnerLight light)
            {
                if (!Bound) return;
                bool attached = nozzle && nozzle.parentUnit == aircraft && !nozzle.IsDetached();
                if (blades)
                {
                    bool visible = attached && sleeve && sleeve.enabled && !sleeve.forceRenderingOff;
                    if (blades.enabled != visible) blades.enabled = visible;
                    // J35EngineFans already applies per-engine RPM, spool-up,
                    // windmilling, mirror direction and the EngineFanSpin switch.
                    // Copy its phase instead of running a second integrator.
                    if (attached && front && rotor)
                        rotor.localRotation = J35Plugin.On(J35Plugin.EngineFanSpin)
                            ? inverseRest * front.localRotation : Quaternion.identity;
                }
                if (!attached || aircraft.disabled || !flame || !scale || !glow ||
                    !flame.enabled || flame.forceRenderingOff || !flame.gameObject.activeInHierarchy)
                {
                    RestoreEffects();
                    return;
                }
                var material = flame.sharedMaterial;
                float power = material && material.HasProperty(Brightness)
                    ? Mathf.Clamp01(material.GetFloat(Brightness) / 72f) : 1f;
                float strength = Mathf.Sqrt(power);
                float width = Mathf.Lerp(.337f, .357f, strength) / FlameRadius;
                float length = Mathf.Lerp(.79f, .951f, strength);
                // JetNozzle animates the child scale. Compensate only on its
                // parent to hold the near end 52 mm inside the rolled lip.
                fitted = true;
                scale.localScale = new Vector3(width, width, length);
                scale.localPosition = Vector3.forward * (.052f + FlameStart * length * flame.transform.localScale.z);
                // The glow extends further into the narrower section. Leave
                // radial clearance at the smallest 330 mm ceramic lining.
                const float glowXY = .315f / GlowRadius, glowZ = .86f;
                glow.localScale = new Vector3(glowXY, glowXY, glowZ);
                glow.localPosition = Vector3.forward * (.032f + GlowEnd * glowZ);
                // Fill the outlet and soften the transition into a transparent
                // outer wake. Its luminosity follows the game's own ignition.
                if (power > .001f)
                {
                    float wave = Mathf.Sin(Time.time*33.4f+(right?1.75f:0f));
                    light.Show(ref plume,rig,flame,glowRenderer,power,
                        (.42f+.58f*strength)*flame.transform.localScale.z,wave);
                }
                else if (plume) plume.enabled=false;
            }

            void RestoreEffects()
            {
                if (plume) plume.enabled=false;
                if (!fitted) return;
                if (scale) { scale.localScale = scaleRest; scale.localPosition = scalePosition; }
                if (glow) { glow.localScale = glowRest; glow.localPosition = glowPosition; }
                fitted = false;
            }

            internal void Dispose(bool restore)
            {
                if (restore) RestoreEffects();
                if (frame) Object.Destroy(frame);
                if (mesh) Object.Destroy(mesh);
                if (plume) Object.Destroy(plume.gameObject);
                plume=null;
                front = exit = vector = rig = scale = glow = rotor = null;
                flame = sleeve = glowRenderer = null;
                blades = null;
                nozzle = null;
                frame = null;
                mesh = null;
                Bound = fitted = false;
            }
        }
    }
}
