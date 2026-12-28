// J-36 engine artwork. The game still owns the thrust point, ignition, fuel,
// afterburner ramp, noise, haze and audio. These meshes use the live shaders.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace J36
{
    internal static partial class Flight
    {
        static void SetupExhaust(Transform root, int sign, string side, Dictionary<string,UnitPart> parts,
                                 Turbojet jet, JetNozzle nozzle, Transform thrust)
        {
            var intake = parts[sign == 0 ? "tail_L" : "intake_" + side];
            var outlet = parts[sign == 0 ? "tail_R" : "nozzle_" + side];
            var engine = parts[sign == 0 ? "tail" : "engine_" + side];
            var fx = engine.gameObject.AddComponent<EngineVisuals>();
            fx.jet = jet;
            fx.nozzle = nozzle;
            fx.engine = engine;
            fx.intake = intake;
            fx.outlet = outlet;
            fx.aircraft = root.GetComponent<Aircraft>();
            fx.sign = sign == 0 ? 1 : sign;
            fx.fan = Frame("Engine_Intake_" + side, intake.transform);
            fx.fan.SetPositionAndRotation(root.TransformPoint(sign == 0 ? Point(0, 10.82f, 1.45f) : Point(2.72f * sign, 8.55f, -.365f)), root.rotation);
            fx.turbine = Frame("Engine_Turbine_" + side, outlet.transform);
            fx.turbine.SetPositionAndRotation(root.TransformPoint(sign == 0 ? Point(0, 21.38f, .34f) : Point(1.77f * sign, 21.38f, .22f)), root.rotation);

            // JetNozzle writes a unit XY scale to the flame itself every frame.
            // Its separate parent controls the length of the visible gas column.
            fx.plume = Frame("J36_Plume_" + side, outlet.transform);
            fx.plume.SetPositionAndRotation(thrust.position, root.rotation);
            var burners = Read<Array>(nozzle, "afterburners");
            foreach (var burner in burners)
            {
                Put(burner, "thrust", Reheat / burners.Length);
                Put(burner, "fuelConsumption", 3.55f / burners.Length);
                Put(burner, "flameBrightness", 72f);
                Put(burner, "nozzleGlowBrightness", 45f);

                MeshRenderer Replace(string field, Transform node, bool core)
                {
                    var old = Read<Renderer>(burner, field);
                    old.forceRenderingOff = true;
                    var mf = node.gameObject.AddComponent<MeshFilter>();
                    mf.sharedMesh = ExhaustSurface();
                    var mr = node.gameObject.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = old.sharedMaterial;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.enabled = core;
                    Put(burner, field, mr);
                    return mr;
                }
                var liner = Frame("J36_Core_" + side, outlet.transform);
                liner.SetPositionAndRotation(thrust.position, root.rotation);
                fx.core = Replace("nozzleGlowRenderer", liner, true);
                // Preserve the native actuator, but draw only one gas volume.
                Read<Renderer>(burner,"flameRenderer").forceRenderingOff=true;
                var gas=Frame("J36_Exhaust_"+side,fx.plume);
                gas.gameObject.AddComponent<MeshFilter>().sharedMesh=GasMesh();
                fx.flame=gas.gameObject.AddComponent<MeshRenderer>();
                fx.flame.shadowCastingMode=ShadowCastingMode.Off;
                fx.flame.receiveShadows=false;
                fx.flame.sharedMaterial=GasMaterial();
                fx.flame.enabled=false;
            }
        }

        // Concentric shells integrate a soft radial falloff from side and rear.
        static Mesh GasMesh()
        {
            const int layers=8,steps=20,n=32;
            var vertices=new List<Vector3>();
            var uv=new List<Vector2>();
            var indices=new List<int>();
            for(int k=1;k<=layers;k++)
            {
                float f=k/(float)layers;
                for(int j=0;j<=steps;j++)
                {
                    float v=j/(float)steps;
                    float radius=f*(1f-.32f*v-.045f*Mathf.Sin(v*16));
                    for(int i=0;i<n;i++)
                    {
                        float theta=i*(2*Mathf.PI/n);
                        int a=vertices.Count;
                        vertices.Add(new Vector3(.69f*radius*Mathf.Cos(theta),.33f*radius*Mathf.Sin(theta),.06f-3.9f*v));
                        uv.Add(new Vector2(f,v));
                        if(j==steps)continue;
                        int b=i==n-1?a-n+1:a+1;
                        indices.Add(a);indices.Add(a+n);indices.Add(b);
                        indices.Add(b);indices.Add(a+n);indices.Add(b+n);
                    }
                }
            }
            var mesh=new Mesh{name="J36_ExhaustVolume"};
            mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals();mesh.RecalculateBounds();mesh.UploadMeshData(true);
            return mesh;
        }

        static Material GasMaterial()
        {
            var mat=new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
            mat.name="J36 reheat light";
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
                    c.a=.145f*column*(.69f+.31f*wave*wave)*Mathf.Pow(1-v,1.85f);
                    texture.SetPixel(x,y,c);
                }
            texture.Apply(true,true);
            mat.mainTexture=texture;
            if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",texture);
            mat.SetTexture("_EmissionMap",texture);
            mat.color=new Color(0,0,0,1);
            return mat;
        }
        // Profiles are (aft distance, width radius, height radius) from the native thrust point.
        // Keep the annular liner open so the turbine can be seen at idle.
        static Mesh ExhaustSurface()
        {
            // A circular turbine duct transitions into the shallow rectangular
            // opening. Inset the ellipse slightly to avoid coincident liner faces.
            var profile = new[] {
                new Vector3(-1.90f,.578f,.578f), new Vector3(-1.45f,.605f,.519f),
                new Vector3(-.96f,.632f,.455f), new Vector3(-.42f,.665f,.384f),
                new Vector3(-.16f,.680f,.350f), new Vector3(.005f,.692f,.328f)
            };
            const int slices = 48, stride = slices + 1;
            var vertices = new Vector3[profile.Length * stride];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[(profile.Length-1)*slices*6];
            int next = 0;
            for (int i = 0; i < profile.Length; i++)
            {
                var p = profile[i];
                for (int j = 0; j <= slices; j++)
                {
                    float u = (float)j / slices;
                    float a = u * Mathf.PI * 2f;
                    int k = i * stride + j;
                    vertices[k] = new Vector3(p.y * Mathf.Cos(a), p.z * Mathf.Sin(a), -p.x);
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
            var mesh = new Mesh { name = "J36_AnnularLiner" };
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
            float ripple = Mathf.Sin(19f * Time.time + sign);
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
