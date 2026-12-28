using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FB48
{
    // One controller travels with each nozzle. All references are bound on
    // the inactive prototype so Unity remaps them before native parts unlink.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public UnitPart intake, engine, outlet;
        public Turbojet jet;
        public JetNozzle nozzle;
        public Transform fan, turbine, iris;
        public MeshRenderer plume, heat, shear;
        public float spool, reheat, aperture = 1;
        public float apertureTarget = 1, lipRadius, rootRadius, petalAngle;
        public int deformedLods;
        public int hand;
        static Mesh jetMesh, linerMesh, shearMesh;
        static Material luminous;
        static readonly int Emission = Shader.PropertyToID("_Color");
        MaterialPropertyBlock tint;
        float coast, apertureSpeed, applied;
        List<Leaves> leaves;

        // The local origin is the exit plane (station 21.80). Slip the leaves
        // radially over their seals with zero travel at the 21.05 m trunnions.
        // All layers use one displacement per station, including the backing
        // sleeve and folded rims. Their thickness and axial alignment survive
        // the entire stroke. Neither the parent nor its colliders are scaled.
        const float Span = .75f, Bore = .524f;
        sealed class Leaves
        {
            public readonly Mesh mesh;
            readonly Vector3[] rest, travel, pose;
            readonly int root, lip, edge;

            public Leaves(MeshFilter filter)
            {
                // MeshFilter.mesh creates a private copy on first access.
                // Never write the aircraft prototype shared by both players
                // and previews. Reuse these buffers until this part despawns.
                mesh = filter.mesh;
                mesh.MarkDynamic();
                rest = mesh.vertices;
                travel = new Vector3[rest.Length];
                pose = new Vector3[rest.Length];
                float min = float.PositiveInfinity, max = 0, baseMax = 0;
                for (int i = 0; i < rest.Length; ++i)
                {
                    var p = rest[i];
                    float r = Radius(p);
                    travel[i] = new Vector3(p.x, p.y, 0) * (Mathf.Clamp01(1 - p.z / Span) / r);
                    // Measure the actual outer hinge, bore and turned edge
                    // for flight diagnostics, independent of vertex order.
                    if (Mathf.Abs(p.z - Span) < .0001f && r > baseMax) { root = i; baseMax = r; }
                    if (Mathf.Abs(p.z) > .0001f) continue;
                    if (r < min) { lip = i; min = r; }
                    if (r > max) { edge = i; max = r; }
                }
            }

            static float Radius(Vector3 p) => Mathf.Sqrt(p.x*p.x + p.y*p.y);

            public void Set(float shift, EngineVisuals engine)
            {
                for (int i = 0; i < rest.Length; ++i) pose[i] = rest[i] + travel[i] * shift;
                mesh.vertices = pose;
                mesh.RecalculateNormals();
                engine.rootRadius = Radius(pose[root]);
                engine.lipRadius = Radius(pose[lip]);
                engine.petalAngle = Mathf.Atan2(engine.rootRadius - Radius(pose[edge]), Span) * Mathf.Rad2Deg;
            }
        }

        void MoveLeaves(float dry, float dt)
        {
            if (leaves == null)
            {
                leaves = new List<Leaves>(3);
                foreach (Transform child in iris)
                {
                    if (!child.name.StartsWith("nozzle_", System.StringComparison.Ordinal)) continue;
                    var filter = child.GetComponent<MeshFilter>();
                    if (filter && filter.sharedMesh && filter.sharedMesh.isReadable)
                        leaves.Add(new Leaves(filter));
                }
                deformedLods = leaves.Count;
            }
            apertureTarget = Mathf.Lerp(Mathf.Lerp(1.025f, .935f, dry), 1.10f, reheat);
            // Respond to this engine's actual burner state. The vanes open
            // briskly on ignition and settle more slowly as reheat fades.
            if (dt > 0)
                aperture = Mathf.SmoothDamp(aperture, apertureTarget, ref apertureSpeed,
                    apertureTarget > aperture ? .13f : .21f, .43f, dt);
            // Suppress sub-tenth-millimetre edits at steady power.
            if (Mathf.Abs(applied - aperture) < .00015f) return;
            applied = aperture;
            foreach (var skin in leaves) skin.Set((applied - 1) * Bore, this);
            heat.transform.localScale = new Vector3(applied, applied, 1);
        }

        void OnDestroy()
        {
            if (leaves != null) foreach (var skin in leaves) if (skin.mesh) Destroy(skin.mesh);
        }

        internal void Install(string side, int sign)
        {
            hand = sign;
            if (!luminous)
            {
                // The resident unlit sprite shader supports mesh vertex tint and
                // texture alpha. Keep soft shells visible against both sky and terrain.
                var glow=Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
                if(!glow) throw new System.InvalidOperationException("Missing Skua unlit effect shader");
                luminous=new Material(glow){name="FB48_Reheat",renderQueue=3045};
                luminous.mainTexture=Radiance();
                luminous.SetColor(Emission,Color.white);
                luminous.SetShaderPassEnabled("ShadowCaster", false);
            }
            if (!jetMesh) jetMesh = Column(false);
            if (!shearMesh) shearMesh = Column(true);
            if (!linerMesh) linerMesh = Liner();
            MeshRenderer Part(string label, Mesh mesh, int order)
            {
                var node = new GameObject("FB48_" + label + "_" + side) { layer = iris.gameObject.layer };
                node.transform.SetParent(iris, false);
                node.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = node.AddComponent<MeshRenderer>();
                r.sharedMaterial = luminous;
                r.sortingOrder = order;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                r.enabled = false;
                return r;
            }
            heat = Part("Core", linerMesh, 0);
            // Keep the bright core above the cool halo when looking along
            // the engine axis, even as their bounds cross during the pulse.
            plume = Part("Plume", jetMesh, 2);
            shear = Part("Shear", shearMesh, 1);
        }

        void LateUpdate()
        {
            if (!iris || !heat || !plume || !shear) return;
            bool intact = jet && nozzle && intake && engine && outlet &&
                !intake.IsDetached() && !engine.IsDetached() && !outlet.IsDetached();
            spool = intact ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            float dry = intact ? Mathf.Clamp01(jet.GetSpoolPercentage()) : 0f;
            // JetNozzle.GetTotalThrust is the sum of its active burner stages
            // only. This respects the game's ignition, RPM and cut-off rules.
            reheat = intact ? Mathf.Clamp01(nozzle.GetTotalThrust() / Mathf.Max(1, nozzle.GetMaxThrust())) : 0f;
            float dt = Time.deltaTime;
            coast = Mathf.MoveTowards(coast, spool, dt * (spool >= coast ? 3f : .56f));
            if (coast > 0)
            {
                // Bound the visible step below half a blade pitch to avoid
                // wagon-wheel reversal across different client frame rates.
                float step = hand * coast * Mathf.Min(dt * 282f, 5.35f);
                if (fan) fan.Rotate(0, 0, step, Space.Self);
                if (turbine) turbine.Rotate(0, 0, step * .91f, Space.Self);
            }
            MoveLeaves(dry, dt);
            shear.enabled = plume.enabled = reheat >= .01f;
            heat.enabled = dry > .015f || plume.enabled;
            if (!heat.enabled) return;
            if (tint == null) tint = new MaterialPropertyBlock();
            // The hotter inner flow keeps a stable exit position. A second,
            // cooler layer twists and expands independently. Keep changes
            // smooth and continuous across pause and camera transitions.
            float t = Time.time + hand * .793f;
            float swell = Mathf.Sin(t * 6.78f) * .64f + Mathf.Sin(t * 10.31f) * .36f;
            float drift = Mathf.Sin(t * 4.61f + .51f) * .61f + Mathf.Sin(t * 8.77f) * .39f;
            float burn = reheat * (1f + .024f * swell);
            tint.SetVector(Emission,new Vector4(.94f+2.3f*burn, .115f+1.08f*burn,
                .017f+.44f*burn, .34f*dry+.64f*burn));
            heat.SetPropertyBlock(tint);
            if (!plume.enabled) return;
            float stretch = Mathf.Lerp(.29f, 1f, Mathf.Sqrt(reheat));
            float power = Mathf.SmoothStep(0f, 1f, Mathf.Sqrt(reheat));
            float radius = applied * (1f + .012f * drift);
            plume.transform.localScale = new Vector3(radius, radius, stretch * (1f + .019f * swell));
            plume.transform.localRotation = Quaternion.Euler(0, 0, hand * (21f * t + 4f * drift));
            tint.SetVector(Emission,new Vector4(2.5f,2.32f,1.14f,.30f * power * (1f + .018f * drift)));
            plume.SetPropertyBlock(tint);
            radius = applied * (1f + .022f * swell);
            shear.transform.localScale = new Vector3(radius, radius, stretch * (1f + .045f * drift));
            shear.transform.localRotation = Quaternion.Euler(0, 0, -hand * (39f * t + 6f * swell));
            tint.SetVector(Emission,new Vector4(1.05f,1.52f,2.36f,.224f * power));
            shear.SetPropertyBlock(tint);
        }

        // Sample the gas density at concentric radii. Each radius has its
        // own atlas strip, wrapping around the jet and fading out downstream.
        // Bright compression fronts are entirely inside that shared volume.
        const int CoreCount = 16, FringeCount = 9, Layers = CoreCount + FringeCount;
        const int Width = 48, Height = 144, Bands = Layers + 2;
        static float Radius(int layer) => layer < CoreCount ?
            (layer + .5f) / CoreCount : .42f + .87f * (layer - CoreCount + .5f) / FringeCount;
        static float Bell(float d) => Mathf.Exp(-d*d);
        static float Ramp(float a, float b, float x) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, x));

        static Color Gas(int layer, float t)
        {
            float r = Radius(layer);
            // Progressively closer, weaker compression fronts. Broaden their
            // crests and diffuse the final cells into the surrounding stream.
            float u = 4.43f * t + 1.42f * t * t + .038f;
            float phase = 2f * Mathf.Repeat(u, 1f) - 1f;
            float width = 1f - Mathf.Sqrt(phase * phase + .006f);
            float envelope = 1f - Ramp(.32f, 1f, t);
            float mixing = Ramp(.02f,.78f,t);
            if (layer >= CoreCount)
            {
                float shell = Bell((r - .815f + .046f * width) / (.21f + .124f * mixing));
                float rim = 1f - Ramp(.93f,1.29f,r);
                float density = (.37f + .11f * width) * shell * rim * (1f - .67f*t) * envelope;
                var edge = Color.Lerp(new Color(.163f,.094f,.775f),new Color(.025f,.154f,.99f),
                    Ramp(.64f,1.04f,r));
                edge.a = density;
                return edge;
            }
            float edgeRadius = .071f + .505f * width;
            float front = Bell((r - edgeRadius) / (.065f + .088f*t));
            float axis = Bell(r / (.125f + .275f * width));
            float cell = (.51f * front + .42f * axis) * Ramp(.01f,.31f,width)
                       * (1f - Ramp(.23f,.86f,t)) * (.94f - .49f*t);
            float baseCone = Bell(r / (.636f - .28f*t)) * Mathf.Exp(-5.4f*t) * envelope;
            float stream = (.216f + .12f * width) * Bell(r/.62f) * (1f - .79f*t) * envelope;
            float total = .65f*baseCone + stream + cell;
            var cool = Color.Lerp(new Color(.69f,.122f,.017f),new Color(.091f,.078f,.62f),
                Ramp(.25f,.93f,r) * .78f + .30f*mixing);
            var hot = Color.Lerp(new Color(1f,.75f,.213f), new Color(.66f,.594f,.823f), mixing);
            var color = Color.Lerp(cool,hot, (cell + .36f*baseCone) / Mathf.Max(.001f,total));
            color.a = Mathf.Min(.93f,total) * (1f - Ramp(.65f,1f,r));
            return color;
        }

        static Texture2D Radiance()
        {
            var tex = new Texture2D(Width, Height*Bands, TextureFormat.RGBA32, false, true)
            {
                name = "FB48_ReheatRadiance", wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[Width * Height * Bands];
            for (int y=0; y<Height; ++y)
            {
                float t = y / (Height - 1f);
                int n = Height*Width;
                float rings = .37f + .53f * Mathf.Pow(Mathf.Cos(t * 3 * Mathf.PI), 14);
                float core = .31f + .63f * Ramp(0,.57f,t);
                for (int x=0; x<Width; ++x)
                {
                    float phi = x * 2 * Mathf.PI / Width;
                    float ribs = .74f + .26f * Mathf.Pow(Mathf.Cos(phi * 10), 4);
                    int i = y*Width + x + Layers*n;
                    pixels[i] = new Color(1,.68f,.39f,(.09f+.52f*t)*ribs);
                    pixels[i+n] = new Color(1,1,1,(.64f*core+.36f*rings)*ribs);
                }
                for (int layer=0; layer<Layers; ++layer)
                {
                    Color c = Gas(layer,t);
                    float a = c.a;
                    for (int x=0; x<Width; ++x)
                    {
                        float phi = x * 2 * Mathf.PI / Width + layer*.094f;
                        float eddies = .49f*Mathf.Sin(5*phi - 17*t) + .31f*Mathf.Sin(11*phi + 22*t)
                                     + .20f*Mathf.Sin(17*phi - 41*t);
                        c.a = a * (1f + (layer < CoreCount ? .104f : .36f)*eddies);
                        pixels[layer*n + y*Width+x] = c;
                    }
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        sealed class Shells
        {
            readonly List<Vector3> xyz = new List<Vector3>();
            readonly List<Vector2> uv = new List<Vector2>();
            readonly List<int> indices = new List<int>();
            // Radii from lip to tail, local negative Z aft. A negative length
            // sweeps a luminous liner forward into the duct instead.
            internal void Add(int band, int sides, float start, float length, params float[] radii)
            {
                int stride = sides+1;
                for (int j=0; j<radii.Length; ++j)
                {
                    float f = (float)j/(radii.Length-1);
                    for (int i=0; i<=sides; ++i)
                    {
                        float u = (float)i/sides;
                        float phi = u * Mathf.PI * 2;
                        int a = xyz.Count;
                        float r = radii[j], z = -start - f*length;
                        if (band < Layers)
                        {
                            // A small downstream curl breaks up silhouette
                            // bands while the lip stays seated in the iris.
                            float warp = (band < CoreCount ? .024f : .058f) * f;
                            r *= 1f + warp*Mathf.Sin(3f*phi + 8f*f + .26f*band);
                            z += warp * Mathf.Sin(4f*phi - 15f*f + .29f*band);
                        }
                        xyz.Add(new Vector3(r*Mathf.Cos(phi), r*Mathf.Sin(phi), z));
                        uv.Add(new Vector2(u, (band * Height + .5f + (Height-1)*f) / (Height*Bands)));
                        if (i==sides || j==radii.Length-1) continue;
                        indices.Add(a); indices.Add(a+stride); indices.Add(a+1);
                        indices.Add(a+1); indices.Add(a+stride); indices.Add(a+stride+1);
                    }
                }
            }
            internal Mesh Finish(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(xyz);
                mesh.SetUVs(0, uv);
                var color=new Color32[xyz.Count];System.Array.Fill(color,new Color32(255,255,255,255));
                mesh.colors32=color;
                mesh.SetTriangles(indices, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                return mesh;
            }
        }

        static Mesh Column(bool fringe)
        {
            var s = new Shells();
            float[] radii = new float[13];
            // Blend the nested shells from the outside inward. Otherwise a cool
            // translucent sleeve tints the luminous core pink at oblique angles.
            for (int i = (fringe ? Layers : CoreCount)-1; i >= (fringe ? CoreCount : 0); --i)
            {
                for (int j=0; j<radii.Length; ++j)
                {
                    float t = j/(radii.Length-1f);
                    float expansion = 1f + .115f * Ramp(0f,.092f,t) - .49f*t*t;
                    float wave = Mathf.Sin(2*Mathf.PI*(4.43f*t+1.42f*t*t));
                    float r = Radius(i)*.493f*expansion*(1f + .042f*(1-t)*wave);
                    radii[j] = j == 0 ? Mathf.Min(.497f,r) : r;
                }
                s.Add(i, fringe ? 18 : 16, -.048f, 6.44f, radii);
            }
            return s.Finish(fringe ? "FB48_BlueShear" : "FB48_CompressionCells");
        }
        static Mesh Liner()
        {
            var s = new Shells();
            // Leave clearance at the fixed neck, even at the full opening.
            s.Add(Layers, 40, -.033f, -1.64f, .505f, .513f, .519f, .513f, .558f, .596f);
            s.Add(Layers+1, 40, -1.674f, -.124f, .595f, .501f, .404f, .302f, .201f, .092f, .003f);
            return s.Finish("FB48_LuminousLiner");
        }
    }
}
