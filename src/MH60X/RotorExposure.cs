using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace MH60X
{
    // The high-RPM sweep follows the visible sections left on each native hinge.
    public sealed class RotorExposure : MonoBehaviour
    {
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
            var material = new Material(glass) { name = "MH60X_RotorSweep" };
            var feather = new Texture2D(64,32,TextureFormat.RGBA32,false) { name = "Rotor exposure fade", wrapMode = TextureWrapMode.Clamp };
            for (int x=0;x<64;x++)
            {
                // Soft on all four sides: a hard tip edge shows as a line across the dark hull.
                float across = Mathf.Sin(Mathf.PI*x/63f);
                for (int y=0;y<32;y++)
                {
                    float v = y/31f;
                    float along = Mathf.SmoothStep(0,1,v/.2f)*Mathf.SmoothStep(0,1,(1f-v)/.4f);
                    feather.SetPixel(x,y,new Color(.12f,.13f,.135f,.12f*across*across*along));
                }
            }
            feather.Apply(false,true);
            material.mainTexture=feather;
            if(material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap",feather);
            if(material.HasProperty("_BaseColor")) material.SetColor("_BaseColor",Color.white);
            if(material.HasProperty("_Color")) material.SetColor("_Color",Color.white);
            if(material.HasProperty("_Metallic")) material.SetFloat("_Metallic",0);
            if(material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness",.18f);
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
                            .Select(n=>BuildRibbon(root,Mathf.Min(8.18f,root+span*n/sections.Length),n)).ToArray();
                    }
                    var obj=new GameObject("MH60X_RotorExposure") { layer=blade.gameObject.layer };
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
                    effect.blades[i]=state;
                    var group=sections[0].Find("MH60X_LOD").GetComponent<LODGroup>();
                    var levels=group.GetLODs();
                    for (int level=0;level<Mathf.Min(2,levels.Length);level++)
                    {
                        levels[level].renderers=levels[level].renderers.Concat(new Renderer[]{renderer}).ToArray();
                    }
                    group.SetLODs(levels);
                }
            }
        }

        static Mesh BuildRibbon(float hingeRadius,float outerRadius,int sectionCount)
        {
            const int steps=12;
            var radii=new[]{1.30f,Mathf.Lerp(1.30f,outerRadius,(5.10f-1.30f)/(8.18f-1.30f)),outerRadius};
            var vertices=new Vector3[(steps+1)*radii.Length];
            var normals=new Vector3[vertices.Length];
            var uv=new Vector2[vertices.Length];
            var triangles=new int[steps*(radii.Length-1)*12];
            int tri=0;
            for(int i=0;i<=steps;i++)
            {
                float u=i/(float)steps;
                float angle=(u-.5f)*.49f;
                for(int j=0;j<radii.Length;j++)
                {
                    int index=i*radii.Length+j;
                    float r=radii[j];
                    vertices[index]=new Vector3(Mathf.Sin(angle)*r,.02f-.09f*(r/8.18f),Mathf.Cos(angle)*r-hingeRadius);
                    normals[index]=Vector3.up;
                    uv[index]=new Vector2(u,j*.5f);
                    if(i==steps || j==radii.Length-1)continue;
                    int next=index+radii.Length;
                    foreach(int v in new[]{index,next+1,next,index,index+1,next+1,next,next+1,index,next+1,index+1,index})triangles[tri++]=v;
                }
            }
            var mesh=new Mesh{name="MH60X_BladeSweep_"+sectionCount,vertices=vertices,normals=normals,uv=uv,triangles=triangles};
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        void LateUpdate()
        {
            bool turning=shaft && shaft.GetRPMRatio()*Time.timeScale>.58f;
            foreach(var blade in blades)
            {
                if(blade) blade.sweep.enabled=turning && blade.surface.sharedMesh;
            }
        }
    }

    public sealed class RotorBladeDamage : MonoBehaviour
    {
        public Transform hub;
        public Transform[] sections;
        public MeshRenderer sweep;
        public MeshFilter surface;
        public Mesh[] sizes;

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
        }
    }
}
