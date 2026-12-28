using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Z11
{
    // Above 60 percent of the rotor speed the game shows a smeared blade in place of the solid one. The same here:
    // the outer four sections become a translucent sweep and only cast their shadow. A lost section shortens the sweep.
    public sealed class RotorExposure : MonoBehaviour
    {
        const float Half = .66f;        // half width of the sweep, metres
        const float Centre = -.087f;    // middle of the blade chord, behind the pitch axis
        const float Chord = .35f;
        const float Smear = .115f;      // turn during one exposure, radians

        public RotorShaft shaft;
        public RotorBladeDamage[] blades;

        internal static void Patch(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(SwashRotor),nameof(SwashRotor.ApplyDamage)),
                postfix:new HarmonyMethod(typeof(RotorExposure),nameof(AfterBladeDamage)));
        }

        static void AfterBladeDamage(SwashRotor __instance)
        {
            if(__instance.TryGetComponent<RotorBladeDamage>(out var state)) state.Sync(__instance);
        }

        internal static void AddTo(Aircraft aircraft, Material glass)
        {
            var material = new Material(glass) { name = "Z11_RotorSweep" };
            var feather = new Texture2D(96,256,TextureFormat.RGBA32,true) { name = "Rotor exposure", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            for (int y=0;y<feather.height;y++)
            {
                float radius = Airframe.Radius*y/(feather.height-1f), smear = Mathf.Max(.02f,Smear*radius), tip = Airframe.Radius-radius;
                float peak = Mathf.Min(1f,Chord/smear), flat = .5f*Mathf.Abs(Chord-smear), foot = .5f*(Chord+smear);
                bool band = tip>.13f && tip<.30f;
                // Starts under the end of the solid section, so the change does not show.
                float fade = Mathf.SmoothStep(0,1,(radius-1.35f)/.16f)*Mathf.SmoothStep(0,1,tip/.03f);
                for (int x=0;x<feather.width;x++)
                {
                    float off = Mathf.Abs((x/(feather.width-1f)-.5f)*2f*Half);
                    float cover = peak*Mathf.SmoothStep(1,0,(off-flat)/Mathf.Max(.01f,foot-flat))*fade;
                    feather.SetPixel(x,y,band ? new Color(.80f,.68f,.33f,.92f*cover) : new Color(.17f,.18f,.185f,.94f*cover));
                }
            }
            feather.Apply(true,true);
            material.mainTexture=feather;
            if(material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap",feather);
            if(material.HasProperty("_BaseColor")) material.SetColor("_BaseColor",Color.white);
            if(material.HasProperty("_Color")) material.SetColor("_Color",Color.white);
            if(material.HasProperty("_Metallic")) material.SetFloat("_Metallic",0);
            if(material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness",.08f);
            if(material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness",.08f);
            Mesh[] lengths=null;
            foreach(var shaft in aircraft.GetComponentsInChildren<RotorShaft>(true))
            {
                var blades=Fields.Get<SwashRotor[]>(shaft,"rotors");
                var effect=shaft.gameObject.AddComponent<RotorExposure>();
                effect.shaft=shaft;
                var hub=Fields.Get<Transform>(shaft,"hubRotator");
                effect.blades=new RotorBladeDamage[blades.Length];
                for(int i=0;i<blades.Length;i++)
                {
                    var blade=blades[i];
                    var children=blade.GetComponentsInChildren<Transform>(true);
                    var sections=Enumerable.Range(1,5).Select(n=>children.Single(t=>t.name=="segment"+n)).ToArray();
                    if(lengths==null)
                    {
                        float root=blade.GetDistanceFromAxis(),span=Fields.Get<float>(shaft,"bladeLength");
                        lengths=Enumerable.Range(1,sections.Length)
                            .Select(n=>BuildRibbon(root,Mathf.Min(Airframe.Radius-.01f,root+span*n/sections.Length),n)).ToArray();
                    }
                    var obj=new GameObject("Z11_RotorExposure") { layer=blade.gameObject.layer };
                    obj.transform.SetParent(blade.hinge,false);
                    var surface=obj.AddComponent<MeshFilter>();
                    surface.sharedMesh=lengths[lengths.Length-1];
                    var renderer=obj.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial=material;
                    renderer.shadowCastingMode=ShadowCastingMode.Off;
                    renderer.receiveShadows=false;
                    renderer.enabled=false;
                    var state=blade.gameObject.AddComponent<RotorBladeDamage>();
                    state.hub=hub; state.sections=sections; state.sweep=renderer;
                    state.surface=surface; state.sizes=lengths;
                    // The sections hang on each other, so the second one carries all that follow.
                    state.solid=sections[1].GetComponentsInChildren<MeshRenderer>(true).Where(m=>m.name.StartsWith("Blade",System.StringComparison.Ordinal)).ToArray();
                    effect.blades[i]=state;
                    var group=sections[0].Find("Z11_LOD").GetComponent<LODGroup>();
                    var levels=group.GetLODs();
                    for (int level=0;level<levels.Length;level++)
                    {
                        levels[level].renderers=levels[level].renderers.Concat(new Renderer[]{renderer}).ToArray();
                    }
                    group.SetLODs(levels);
                }
            }
        }

        // A flat strip with a face on each side. The picture on it is laid out by radius, so a shortened blade keeps its own part.
        static Mesh BuildRibbon(float hingeRadius,float outerRadius,int sectionCount)
        {
            const int steps=8;
            var vertices=new Vector3[(steps+1)*4]; var normals=new Vector3[vertices.Length]; var uv=new Vector2[vertices.Length];
            var triangles=new int[steps*12];
            for(int i=0;i<=steps;i++)
            {
                float r=Mathf.Lerp(1.30f,outerRadius,i/(float)steps);
                for(int j=0;j<4;j++)
                {
                    float side=(j&1)*2-1; int index=i*4+j;
                    vertices[index]=new Vector3(Centre+side*Half,.004f-.030f*Mathf.Pow(r/Airframe.Radius,3),r-hingeRadius);
                    normals[index]=j<2 ? Vector3.up : Vector3.down;
                    uv[index]=new Vector2((j&1),r/Airframe.Radius);
                }
                if(i==steps)continue;
                int a=i*4,t=i*12;
                new[]{a,a+4,a+5,a,a+5,a+1,a+2,a+7,a+6,a+2,a+3,a+7}.CopyTo(triangles,t);
            }
            var mesh=new Mesh{name="Z11_BladeSweep_"+sectionCount,vertices=vertices,normals=normals,uv=uv,triangles=triangles};
            mesh.RecalculateBounds(); mesh.RecalculateTangents();
            mesh.UploadMeshData(true);
            return mesh;
        }

        void LateUpdate()
        {
            bool turning=shaft && shaft.GetRPMRatio()*Time.timeScale>.6f;
            foreach(var blade in blades) if(blade) blade.Show(turning);
        }
    }

    public sealed class RotorBladeDamage : MonoBehaviour
    {
        public Transform hub;
        public Transform[] sections;
        public MeshRenderer sweep;
        public MeshFilter surface;
        public Mesh[] sizes;
        public MeshRenderer[] solid;
        bool shown;

        internal void Show(bool fast)
        {
            sweep.enabled=fast && surface.sharedMesh;
            if(fast==shown) return;
            shown=fast;
            Solid();
        }

        // A section that has come off is solid again.
        void Solid()
        {
            foreach(var part in solid)
                if(part) part.shadowCastingMode=shown && part.transform.IsChildOf(hub) ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
        }

        internal void Sync(SwashRotor rotor)
        {
            // ApplyDamage has already changed the native span and released its
            // debris. The native force calculation also uses this tip transform,
            // which Setup initially places at the undamaged span.
            if(rotor.tip)
            {
                var tip=rotor.tip.localPosition;
                tip.z=rotor.GetLength();
                rotor.tip.localPosition=tip;
            }
            int retained=0;
            while(retained<sections.Length && sections[retained] && sections[retained].IsChildOf(hub)) retained++;
            surface.sharedMesh=retained>0 ? sizes[retained-1] : null;
            if(retained==0) sweep.enabled=false;
            Solid();
        }
    }

    // The tail rotor turns too fast to see its blades: a faint disc with the two warning rings, like the stock fan has.
    public sealed class TailDisc : MonoBehaviour
    {
        public DuctedFan fan;
        public MeshRenderer disc;
        public MeshRenderer[] vanes;
        bool shown;

        internal static void AddTo(Transform carrier, DuctedFan fan, Material glass)
        {
            const float radius=.93f; const int size=256;
            var picture=new Texture2D(size,size,TextureFormat.RGBA32,true) { name="Tail rotor exposure", wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Trilinear };
            for(int y=0;y<size;y++) for(int x=0;x<size;x++)
            {
                float u=(x/(size-1f)-.5f)*2.04f,v=(y/(size-1f)-.5f)*2.04f,r=Mathf.Sqrt(u*u+v*v)*radius,tip=radius-r;
                bool ring=tip>.13f && tip<.19f || tip>=0 && tip<.075f;
                // Denser towards the hub, with a slight lobe for each blade.
                float lobe=.80f+.20f*Mathf.Cos(2f*Mathf.Atan2(v,u));
                float cover=Mathf.Clamp(.060f/Mathf.Max(.1f,r)+.16f,0,.5f)*lobe*Mathf.SmoothStep(0,1,(r-.10f)/.08f)*Mathf.SmoothStep(0,1,tip/.02f);
                picture.SetPixel(x,y,ring ? new Color(.80f,.36f,.16f,1.25f*cover) : new Color(.66f,.68f,.66f,cover));
            }
            picture.Apply(true,true);
            var material=new Material(glass) { name="Z11_TailSweep", mainTexture=picture };
            if(material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap",picture);
            if(material.HasProperty("_BaseColor")) material.SetColor("_BaseColor",Color.white);
            if(material.HasProperty("_Color")) material.SetColor("_Color",Color.white);
            foreach(string gloss in new[]{"_Metallic","_Smoothness","_Glossiness"}) if(material.HasProperty(gloss)) material.SetFloat(gloss,0);

            var across=Airframe.TailShaft.normalized; var ahead=Vector3.ProjectOnPlane(Vector3.forward,across).normalized; var up=Vector3.Cross(across,ahead);
            var corners=new Vector3[8]; var normals=new Vector3[8]; var uv=new Vector2[8];
            for(int i=0;i<8;i++)
            {
                float a=(i&1)*2-1,b=(i&2)-1;
                corners[i]=1.02f*radius*(a*ahead+b*up); uv[i]=new Vector2(i&1,(i&2)>>1); normals[i]=i<4 ? across : -across;
            }
            var mesh=new Mesh { name="Z11_TailSweep", vertices=corners, normals=normals, uv=uv };
            int[] front={0,1,3,0,3,2}, back={4,7,5,4,6,7};
            // Unity shows the side from which the corners run clockwise.
            if(Vector3.Dot(Vector3.Cross(corners[1]-corners[0],corners[3]-corners[0]),across)<0) (front,back)=(new[]{0,3,1,0,2,3},new[]{4,5,7,4,7,6});
            mesh.triangles=front.Concat(back).ToArray();
            mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            var obj=new GameObject("Z11_TailSweep") { layer=carrier.gameObject.layer };
            obj.transform.SetParent(carrier,false);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var show=obj.AddComponent<MeshRenderer>();
            show.sharedMaterial=material; show.shadowCastingMode=ShadowCastingMode.Off; show.receiveShadows=false; show.enabled=false;
            var effect=carrier.gameObject.AddComponent<TailDisc>();
            effect.fan=fan; effect.disc=show;
            effect.vanes=carrier.GetComponentsInChildren<MeshRenderer>(true).Where(m=>m.name.StartsWith("RotorTail_Vane",System.StringComparison.Ordinal)).ToArray();
            var group=carrier.Find("Z11_LOD").GetComponent<LODGroup>();
            var levels=group.GetLODs();
            for(int i=0;i<levels.Length;i++) levels[i].renderers=levels[i].renderers.Concat(new Renderer[]{show}).ToArray();
            group.SetLODs(levels);
        }

        void LateUpdate()
        {
            bool fast=fan && fan.GetRPM()*Time.timeScale>.45f*Airframe.TailRpm;
            if(fast==shown) return;
            shown=fast; disc.enabled=fast;
            foreach(var vane in vanes) if(vane) vane.shadowCastingMode=fast ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
        }
    }
}
