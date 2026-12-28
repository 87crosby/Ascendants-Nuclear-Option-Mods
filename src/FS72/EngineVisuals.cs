// Project Skua effect bindings and optical sampling, new FS-72 flat jet geometry and plume dynamics.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FS72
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
        public int hand;
        static Mesh jetMesh, linerMesh, shearMesh;
        static Material luminous;
        static readonly int Emission = Shader.PropertyToID("_Color");
        MaterialPropertyBlock tint;
        float coast;

        internal void Install(string side, int sign)
        {
            hand = sign;
            if (!luminous)
            {
                // The resident unlit sprite shader supports mesh vertex tint and
                // texture alpha. Keep soft shells visible against both sky and terrain.
                var glow=Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
                if(!glow) throw new System.InvalidOperationException("Missing Gyrfalcon unlit effect shader");
                luminous=new Material(glow){name="FS72_Reheat",renderQueue=3045};
                luminous.mainTexture=Radiance();
                luminous.SetColor(Emission,Color.white);
                luminous.SetShaderPassEnabled("ShadowCaster", false);
            }
            if (!jetMesh) jetMesh = Column(false);
            if (!shearMesh) shearMesh = Column(true);
            if (!linerMesh) linerMesh = Liner();
            MeshRenderer Part(string label, Mesh mesh, int order)
            {
                var node = new GameObject("FS72_" + label + "_" + side) { layer = iris.gameObject.layer };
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
                float step = hand * coast * Mathf.Min(dt * 267f, 5.55f);
                if (fan) fan.Rotate(0, 0, step, Space.Self);
                if (turbine) turbine.Rotate(0, 0, step * .91f, Space.Self);
            }
            float target = Mathf.Lerp(1.018f, .895f, dry);
            target = Mathf.Lerp(target, 1.084f, reheat);
            aperture = Mathf.MoveTowards(aperture, target, .29f * dt);
            iris.localScale = new Vector3(1, aperture, 1);
            shear.enabled = plume.enabled = reheat >= .01f;
            heat.enabled = dry > .015f || plume.enabled;
            if (!heat.enabled) return;
            if (tint == null) tint = new MaterialPropertyBlock();
            // The hotter inner flow keeps a stable exit position. A second,
            // cooler layer expands independently. Keep changes
            // smooth and continuous across pause and camera transitions.
            float t = Time.time + hand * .793f;
            float swell = Mathf.Sin(t * 6.78f) * .64f + Mathf.Sin(t * 10.31f) * .36f;
            float drift = Mathf.Sin(t * 4.61f + .51f) * .61f + Mathf.Sin(t * 8.77f) * .39f;
            float burn = reheat * (1f + .024f * swell);
            tint.SetVector(Emission,new Vector4(.94f+1.57f*burn, .115f+.80f*burn,
                .017f+.44f*burn, .32f*dry+.6f*burn));
            heat.SetPropertyBlock(tint);
            if (!plume.enabled) return;
            float stretch = Mathf.Lerp(.29f, 1f, Mathf.Sqrt(reheat));
            float power = Mathf.SmoothStep(0f, 1f, Mathf.Sqrt(reheat));
            float radius = 1f + .012f * drift;
            plume.transform.localScale = new Vector3(radius, radius, stretch * (1f + .019f * swell));
            // A flat jet cannot rotate about the thrust axis. Keep both roots squarely seated.
            tint.SetVector(Emission,new Vector4(1.66f,1.23f,1.52f,.54f * power * (1f + .018f * drift)));
            plume.SetPropertyBlock(tint);
            radius = 1f + .022f * swell;
            shear.transform.localScale = new Vector3(radius, radius, stretch * (1f + .045f * drift));
            tint.SetVector(Emission,new Vector4(.64f,.82f,1.40f,.51f * power));
            shear.SetPropertyBlock(tint);
        }

        // Every viewing angle sees the
        // same nested sheets, each with a different span, profile and fade.
        const int CoreCount = 10, FringeCount = 6, Layers = CoreCount + FringeCount;
        const int Width = 96, Height = 160, Bands = Layers + 2;
        static float Radius(int i) => i < CoreCount ? (.5f+i)/CoreCount :
            .49f+.74f*(i-CoreCount+.5f)/FringeCount;
        static float Bell(float d) => Mathf.Exp(-d*d);
        static float Ramp(float a,float b,float x) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,x));
        static Color Gas(int layer,float t)
        {
            float r=Radius(layer);
            float bloom=Bell((t-.075f)/.19f);
            float tail=1f-Ramp(.22f,1,t);
            if(layer>=CoreCount)
            {
                float w=Bell((r-.84f)/(.24f+t*.15f));
                var rim=Color.Lerp(new Color(.125f,.044f,.44f),new Color(.035f,.25f,1f),Ramp(.86f,1.25f,r));
                rim.a=.48f*w*tail*(1f-.65f*t)*(1-Ramp(.97f,1.25f,r));
                return rim;
            }
            float wave=.83f+.12f*Mathf.Cos(13*t-.48f)+.052f*Mathf.Cos(29*t);
            float hot=Bell(r/(.19f+.35f*bloom+.12f*Bell((t-.44f)/.13f)));
            float gas=Bell(r/.79f)*wave;
            float flick=Bell((r-.62f+.17f*t)/.26f);
            float core=(1f-Ramp(.08f,.70f,t))*hot;
            var outer=Color.Lerp(new Color(.20f,.078f,.96f),new Color(.075f,.33f,.99f),Ramp(0,.67f,t));
            var body=Color.Lerp(outer,new Color(.37f,.74f,1),Bell(r/.49f));
            var heart=Color.Lerp(new Color(1f,.43f,.095f),new Color(.78f,.96f,1),Ramp(.035f,.20f,t));
            var c=Color.Lerp(body,heart,Mathf.Clamp01(core*1.44f));
            c.a=tail*(.49f*gas+.37f*core+.085f*flick)*(1f-.33f*t)*(1-Ramp(.68f,1,r));
            return c;
        }

        static Texture2D Radiance()
        {
            var tex = new Texture2D(Width, Height*Bands, TextureFormat.RGBA32, false, true)
            {
                name = "FS72_ReheatRadiance", wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[Width * Height * Bands];
            for (int y=0; y<Height; ++y)
            {
                float t = y / (Height - 1f);
                int n = Height*Width;
                float rings = .17f + .75f * Mathf.Pow(Mathf.Cos(t * 4 * Mathf.PI), 12);
                float core = .31f + .63f * Ramp(0,.57f,t);
                for (int x=0; x<Width; ++x)
                {
                    float phi = x * 2 * Mathf.PI / Width;
                    float ribs = .48f + .52f * Mathf.Pow(Mathf.Cos(phi * 12), 6);
                    int i = y*Width + x + Layers*n;
                    pixels[i] = new Color(1,.68f,.39f,(.03f+.55f*t)*ribs);
                    pixels[i+n] = new Color(1,1,1,(.31f*core+.66f*rings)*ribs);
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
                        float lanes=.68f+.32f*Mathf.Cos(13f*phi+1.6f*t+eddies);
                        float trail=1f-Ramp(.60f+.22f*eddies,.99f,t);
                        c.a=a*(.82f+.18f*eddies)*(.43f+.68f*lanes)*trail;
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
                        // Support the clipped-corner exit. Blend the hot sheet toward a
                        // round free stream downstream. The liner follows the duct instead.
                        float mix = band < Layers ? Ramp(.012f, .78f, f) : 0;
                        float x = Mathf.Cos(phi), y = Mathf.Sin(phi);
                        float box = Mathf.Pow(Mathf.Pow(Mathf.Abs(x),5)+Mathf.Pow(Mathf.Abs(y),5), -.20f);
                        float sx = Mathf.Lerp(.738f*box, .255f, mix);
                        float sy = Mathf.Lerp(.157f*box, .22f, mix);
                        if (band == Layers) { sx -= .038f*f; sy += .018f*f; }
                        if (band > Layers) { sx -= .038f; sy += .018f; }
                        xyz.Add(new Vector3(sx*r*x, sy*r*y, z));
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
            float[] radii = new float[22];
            // Blend the nested shells from the outside inward. Otherwise a cool
            // translucent sleeve tints the luminous core pink at oblique angles.
            for (int i = (fringe ? Layers : CoreCount)-1; i >= (fringe ? CoreCount : 0); --i)
            {
                for (int j=0; j<radii.Length; ++j)
                {
                    float t = j/(radii.Length-1f);
                    float expansion = 1f + .16f*Ramp(.03f,.24f,t) - .96f*Mathf.Pow(t,1.45f);
                    float wave = Mathf.Sin(2*Mathf.PI*(1.85f*t+.21f*t*t));
                    float r = Radius(i)*.978f*expansion*(1f + .042f*(1-t)*wave);
                    radii[j] = j == 0 ? Mathf.Min(.985f,r) : r;
                }
                s.Add(i, fringe ? 24 : 20, -.052f, fringe ? 3.67f : 3.32f, radii);
            }
            return s.Finish(fringe ? "FS72_BlueShear" : "FS72_IonCore");
        }
        static Mesh Liner()
        {
            var s = new Shells();
            s.Add(Layers, 40, -.04f, -.77f, .972f, .992f, .987f, .98f, .988f, .988f);
            s.Add(Layers+1, 40, -.81f, -.084f, .988f, .831f, .683f, .527f, .325f, .148f, .004f);
            return s.Finish("FS72_LuminousLiner");
        }
    }
}
