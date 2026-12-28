using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace XB70M
{
    internal static partial class Flight
    {
        // The private prefab starts with one native jet on each side. Keep those
        // components and construct four additional jets, each on its own AeroPart.
        // Each outlet, sound and haze belongs to just one engine after the split.
        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var inner = parts["engine_" + side];
            var outer = parts["nozzle_" + side];
            var common = parts["intake_" + side];
            var donor = inner.GetComponent<Turbojet>();
            var outlet = outer.GetComponent<JetNozzle>();
            var exhaust = Read<Transform>(outlet, "thrustTransform");
            float turbineLevel = EngineSound035.Level(donor) * .43f;
            var afterburners = Read<Array>(outlet, "afterburners");
            if (afterburners.Length == 0) throw new InvalidOperationException("Missing native reheat template");
            foreach (var burner in afterburners)
            {
                Read<Renderer>(burner, "nozzleGlowRenderer").forceRenderingOff = true;
                Read<Renderer>(burner, "flameRenderer").forceRenderingOff = true;
            }
            if (exhaust.TryGetComponent<MeshRenderer>(out var glow)) glow.forceRenderingOff = true;
            if (exhaust.TryGetComponent<MeshFilter>(out var shell)) shell.sharedMesh = null;

            var skin = ExhaustSurface();
            var jetMesh = GasMesh();
            var gas = GasMaterial();
            var template = afterburners.GetValue(0);
            var glowMaterial = Read<Renderer>(template, "nozzleGlowRenderer").sharedMaterial;
            var flameMaterial = Read<Renderer>(template, "flameRenderer").sharedMaterial;

            void Install(UnitPart part, int index, float offset)
            {
                float x = offset * sign;
                string id = "_" + index + "_" + side;
                var jet = part == inner ? donor : part.gameObject.AddComponent<Turbojet>();
                var nozzle = part == outer ? outlet : part.gameObject.AddComponent<JetNozzle>();
                EngineSound035.Turbine(jet, donor, turbineLevel);
                foreach (var name in new[] {"minRPM","maxRPM","startupRate","failureMessageAudio"})
                    Put(jet, name, Read<object>(donor, name));
                Put(jet, "failureMessage", (sign < 0 ? "LEFT " : "RIGHT ") + "ENGINE " + (sign < 0 ? 3 - index : 4 + index) + " FIRE");
                jet.maxThrust = MaxThrust;
                jet.damageFactor = 1f;
                Put(jet, "maxSpeed", ThrustKnee);
                Put(jet, "throttleRemap", new Vector2(0f, .82f));
                Put(jet, "spoolRate", 720f);
                Put(jet, "fuelConsumptionMin", .115f);
                Put(jet, "fuelConsumptionMax", 1.73f);
                Put(jet, "thrustVectoring", Vector3.zero);
                Put(jet, "vectoringTransforms", Array.Empty<Transform>());
                Put(jet, "damageThreshold", 42f);
                // One rotating group per native damage channel, a shared inlet
                // and exhaust frame per bank. A detached outlet cannot push a
                // surviving airframe or leave a free-floating exhaust effect.
                Put(jet, "criticalParts", part == outer ? new[] { part, common } : new[] { part, common, outer });
                Put(jet, "minDensity", .036f);
                Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .83f),
                    new Keyframe(11000, .66f), new Keyframe(16000, .49f), new Keyframe(20000, .31f),
                    new Keyframe(22500, .17f), new Keyframe(25000, .01f)));
                Put(jet, "nozzles", new[] { nozzle });

                var thrust = part == outer ? exhaust : UnityEngine.Object.Instantiate(exhaust, outer.transform, false);
                thrust.name = "XB70M_Thrust" + id;
                thrust.SetPositionAndRotation(root.TransformPoint(Point(x, 55.25f, -1.38f)), root.rotation);
                Put(nozzle, "part", outer);
                Put(nozzle, "engine", null);
                Put(nozzle, "turbojet", jet);
                Put(nozzle, "thrustTransform", thrust);
                Put(nozzle, "thrustProportion", 1f);
                Put(nozzle, "vectorTransforms", Array.Empty<Transform>());
                foreach (var name in new[] {"failureEffect","IRMin","IRMax"})
                    Put(nozzle, name, Read<object>(outlet, name));
                var haze = Read<object>(outlet, "heatHaze");
                Put(haze, "system", thrust.GetComponentInChildren<ParticleSystem>(true));
                foreach (var name in new[] { "sizeMin", "sizeMax", "opacityMin", "opacityMax" })
                    Put(haze, name, Read<float>(haze, name) * (name.StartsWith("size") ? .85f : .57f));
                Put(nozzle, "heatHaze", haze);

                Transform Axis(string label, Transform parent, float station)
                {
                    var node = Frame("XB70M_" + label + id, parent);
                    node.SetPositionAndRotation(root.TransformPoint(Point(x, station, -1.38f)), root.rotation);
                    return node;
                }
                MeshRenderer Surface(Transform node, Mesh mesh, Material material)
                {
                    node.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var r = node.gameObject.AddComponent<MeshRenderer>();
                    r.sharedMaterial = material;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    return r;
                }
                var fx = part.gameObject.AddComponent<EngineVisuals>();
                fx.engine = part;
                fx.jet = jet;
                fx.outlet = outer;
                fx.intake = common;
                fx.nozzle = nozzle;
                fx.aircraft = root.GetComponent<Aircraft>();
                fx.sign = sign;
                fx.phase = index * 1.32f;
                fx.fan = Axis("Fan", inner.transform, 45.15f);
                fx.turbine = Axis("Turbine", outer.transform, 53.26f);
                fx.plume = Axis("Plume", outer.transform, 55.25f);
                fx.core = Surface(Axis("Core", outer.transform, 55.25f), skin, glowMaterial);
                fx.flame = Surface(Frame("XB70M_Gas" + id, fx.plume), jetMesh, gas);
                fx.flame.enabled = false;

                // JetNozzle owns the actual throttle, fuel and thrust. Each
                // afterburner needs independent ramp, sound and renderer state.
                // Its stock scale write goes to an unrendered control node.
                var actuator = Surface(Frame("XB70M_Reheat" + id, fx.plume), null, flameMaterial);
                actuator.forceRenderingOff = true;
                var burners = Array.CreateInstance(afterburners.GetType().GetElementType(), 1);
                var burner = Activator.CreateInstance(template.GetType(), true);
                foreach (var field in new[] { "IRIntensity", "temperature", "smoothing" })
                    Put(burner, field, Read<object>(template, field));
                Put(burner, "thrustDirection", thrust);
                Put(burner, "throttleStart", .82f);
                Put(burner, "throttleEnd", 1f);
                Put(burner, "thrust", Reheat);
                Put(burner, "fuelConsumption", 3.55f);
                EngineSound035.Reheat(burner, template, part == outer ? null : thrust.gameObject);
                Put(burner, "flameRenderer", actuator);
                Put(burner, "nozzleGlowRenderer", fx.core);
                Put(burner, "flameBrightness", 0f);
                Put(burner, "nozzleGlowBrightness", 12f);
                burners.SetValue(burner, 0);
                Put(nozzle, "afterburners", burners);
            }
            Install(inner, 0, .75f);
            Install(parts["gearbay_" + side], 1, 2.25f);
            Install(outer, 2, 3.75f);
        }

        // Concentric shells integrate a soft radial falloff from side and rear.
        static Mesh GasMesh()
        {
            const int layers=6,steps=16,n=24;
            var vertices=new List<Vector3>();
            var uv=new List<Vector2>();
            var indices=new List<int>();
            for(int k=1;k<=layers;k++)
            {
                float f=k/(float)layers;
                for(int j=0;j<=steps;j++)
                {
                    float v=j/(float)steps;
                    float radius=.552f*f*(1f-.32f*v-.045f*Mathf.Sin(v*16));
                    for(int i=0;i<n;i++)
                    {
                        float theta=i*(2*Mathf.PI/n);
                        int a=vertices.Count;
                        vertices.Add(new Vector3(radius*Mathf.Cos(theta),radius*Mathf.Sin(theta),.06f-4.85f*v));
                        uv.Add(new Vector2(f,v));
                        if(j==steps)continue;
                        int b=i==n-1?a-n+1:a+1;
                        indices.Add(a);indices.Add(a+n);indices.Add(b);
                        indices.Add(b);indices.Add(a+n);indices.Add(b+n);
                    }
                }
            }
            var mesh=new Mesh{name="XB70M_ExhaustVolume"};
            mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals();mesh.RecalculateBounds();mesh.UploadMeshData(true);
            return mesh;
        }

        static Material GasMaterial()
        {
            var mat=new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            mat.name="Valkyrie reheat light";
            mat.SetFloat("_Surface",1);mat.SetFloat("_Mode",3);
            mat.SetInt("_SrcBlend",(int)BlendMode.SrcAlpha);mat.SetInt("_DstBlend",(int)BlendMode.One);
            mat.SetInt("_ZWrite",0);mat.SetInt("_Cull",(int)CullMode.Back);
            mat.SetOverrideTag("RenderType","Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");mat.EnableKeyword("_ALPHABLEND_ON");
            mat.EnableKeyword("_EMISSION");mat.renderQueue=(int)RenderQueue.Transparent+1;
            mat.SetShaderPassEnabled("ShadowCaster",false);
            var texture=new Texture2D(64,256,TextureFormat.RGBA32,true,true);
            texture.wrapModeU=TextureWrapMode.Clamp;texture.wrapModeV=TextureWrapMode.Clamp;
            for(int y=0;y<256;y++)
                for(int x=0;x<64;x++)
                {
                    float v=y/255f,u=x/64f;
                    float wave=.5f+.5f*Mathf.Cos(18f*v-1.4f);
                    Color c=Color.Lerp(new Color(1f,.53f,.22f),new Color(.30f,.41f,1f),Mathf.SmoothStep(0,1,v*3.3f));
                    float column=Mathf.Exp(-2.85f*u*u);
                    c.a=.185f*column*(.69f+.31f*wave*wave)*Mathf.Pow(1-v,1.85f);
                    texture.SetPixel(x,y,c);
                }
            texture.Apply(true,true);
            mat.mainTexture=texture;
            if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",texture);
            mat.SetTexture("_EmissionMap",texture);
            mat.color=new Color(0,0,0,1);
            return mat;
        }
        // Profiles are (aft distance, radius) from the native thrust point.
        // Keep the annular liner open so the turbine can be seen at idle.
        static Mesh ExhaustSurface()
        {
            var profile = new[] {
                new Vector2(-1.83f,.847f), new Vector2(-1.48f,.851f),
                new Vector2(-.96f,.869f), new Vector2(-.42f,.842f),
                new Vector2(-.16f,.834f), new Vector2(.014f,.838f)
            };
            const int slices = 48, stride = slices + 1;
            var vertices = new Vector3[profile.Length * stride];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[(profile.Length-1)*slices*6];
            int next = 0;
            for (int i = 0; i < profile.Length; i++)
            {
                var p = profile[i]; p.y*=.666f;
                for (int j = 0; j <= slices; j++)
                {
                    float u = (float)j / slices;
                    float a = u * Mathf.PI * 2f;
                    int k = i * stride + j;
                    vertices[k] = new Vector3(p.y * Mathf.Cos(a), p.y * Mathf.Sin(a), -p.x);
                    uv[k] = new Vector2(u, Mathf.InverseLerp(profile[0].x, profile[profile.Length-1].x, p.x));
                    if (j == slices || i == profile.Length-1) continue;
                    int b = k + 1;
                    int c = k + stride;
                    triangles[next++] = k;
                    triangles[next++] = b;
                    triangles[next++] = c;
                    triangles[next++] = c;
                    triangles[next++] = b;
                    triangles[next++] = k + stride + 1;
                }
            }
            var mesh = new Mesh { name = "XB70M_AnnularLiner" };
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }

    public sealed class EngineVisuals : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbojet jet;
        public JetNozzle nozzle;
        public UnitPart intake, engine, outlet;
        public Transform fan, turbine, plume;
        public Renderer core, flame;
        public int sign;
        public float phase, spool;
        Quaternion fanRest, turbineRest;
        float fanPhase, turbinePhase, heat;
        MaterialPropertyBlock block;
        static readonly int Emission = Shader.PropertyToID("_EmissionColor");

        void Start()
        {
            fanRest = fan.localRotation;
            turbineRest = turbine.localRotation;
            block = new MaterialPropertyBlock();
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            bool connected = aircraft && engine && !engine.IsDetached() && jet && jet.isActiveAndEnabled
                && intake && !intake.IsDetached() && outlet && !outlet.IsDetached() && nozzle && nozzle.isActiveAndEnabled;
            float rpm = connected ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            spool = rpm;
            // Compress the visual rates so individual blades remain legible at game frame rates.
            if (rpm > .001f)
            {
                fanPhase = Mathf.Repeat(fanPhase + dt * sign * 818f * rpm, 360f);
                turbinePhase = Mathf.Repeat(turbinePhase + dt * sign * 1145f * rpm, 360f);
                if (fan) fan.localRotation = fanRest * Quaternion.AngleAxis(fanPhase, Vector3.forward);
                if (turbine) turbine.localRotation = turbineRest * Quaternion.AngleAxis(turbinePhase, Vector3.forward);
            }
            if (!plume || !core || !flame) return;
            float boost = connected && aircraft.Ignition ? Mathf.Clamp01(nozzle.GetTotalThrust() / Flight.Reheat) : 0f;
            float target = boost + (connected && aircraft.Ignition ? .032f * rpm * rpm : 0f);
            heat = Mathf.Lerp(heat, target, 1f - Mathf.Exp(-dt * (target > heat ? 12f : 4f)));
            float ripple = Mathf.Sin(19f * Time.time + sign + phase);
            flame.enabled = boost > .01f;
            plume.localScale = new Vector3(1f, 1f, .16f + .84f * boost + .017f * boost * ripple);
            Color glow = Color.Lerp(new Color(1f,.109f,.014f), new Color(1f,.62f,.32f), boost);
            block.SetColor(Emission, glow * (heat * (12f + .45f * ripple)));
            core.SetPropertyBlock(block);
            block.SetColor(Emission,Color.white*(boost*(4.5f+.17f*ripple)));
            flame.SetPropertyBlock(block);
        }
    }
}
