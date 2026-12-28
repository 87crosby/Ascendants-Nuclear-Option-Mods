using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Z21
{
    // The high-RPM sweep follows the visible sections left on each native hinge.
    public sealed class RotorExposure : MonoBehaviour
    {
        // The sweep starts outside the blade cuffs and stops just inside the tip caps.
        const float Root=1.32f, Tip=Layout.RotorRadius-.02f;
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
            var material = new Material(glass) { name = "Z21_RotorSweep" };
            // Soft on all four sides: a hard tip edge draws a line across the fuselage from ahead.
            const int rows=64;
            var feather = new Texture2D(64,rows,TextureFormat.RGBA32,false) { name = "Rotor exposure fade", wrapMode = TextureWrapMode.Clamp };
            for (int y=0;y<rows;y++)
            {
                float v=y/(rows-1f), ends=Mathf.SmoothStep(0,1,v/.12f)*Mathf.SmoothStep(0,1,(1-v)/.38f);
                for (int x=0;x<64;x++)
                {
                    float s=Mathf.Sin(Mathf.PI*x/63f);
                    feather.SetPixel(x,y,new Color(.12f,.13f,.135f,.12f*s*s*ends));
                }
            }
            feather.Apply(false,true);
            material.mainTexture=feather;
            if(material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap",feather);
            if(material.HasProperty("_BaseColor")) material.SetColor("_BaseColor",Color.white);
            if(material.HasProperty("_Color")) material.SetColor("_Color",Color.white);
            if(material.HasProperty("_Metallic")) material.SetFloat("_Metallic",0);
            if(material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness",.03f);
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
                            .Select(n=>BuildRibbon(root,Mathf.Min(Tip,root+span*n/sections.Length),n)).ToArray();
                    }
                    var obj=new GameObject("Z21_RotorExposure") { layer=blade.gameObject.layer };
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
                    var group=sections[0].Find("Z21_LOD").GetComponent<LODGroup>();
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
            var radii=new[]{Root,Mathf.Lerp(Root,outerRadius,.56f),outerRadius};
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
                    vertices[index]=new Vector3(Mathf.Sin(angle)*r,.02f-.09f*(r/Tip),Mathf.Cos(angle)*r-hingeRadius);
                    normals[index]=Vector3.up;
                    uv[index]=new Vector2(u,j*.5f);
                    if(i==steps || j==radii.Length-1)continue;
                    int next=index+radii.Length;
                    foreach(int v in new[]{index,next+1,next,index,index+1,next+1,next,next+1,index,next+1,index+1,index})triangles[tri++]=v;
                }
            }
            var mesh=new Mesh{name="Z21_BladeSweep_"+sectionCount,vertices=vertices,normals=normals,uv=uv,triangles=triangles};
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        void LateUpdate()
        {
            bool turning=shaft && shaft.GetRPMRatio()*Time.timeScale>.58f;
            foreach(var blade in blades)
            {
                if(!blade) continue;
                blade.sweep.enabled=turning && blade.surface.sharedMesh;
                if(blade.sweep.enabled) blade.Follow();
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

        // The blade bends up under load. Tilt its sweep to the outermost section that is left.
        internal void Follow()
        {
            int n=System.Array.IndexOf(sizes,surface.sharedMesh);
            if(n<1 || !sections[n]) return;
            var hinge=sweep.transform.parent;
            var tip=hinge.InverseTransformPoint(sections[n].position);
            if(tip.z<1f) return;
            sweep.transform.localRotation=Quaternion.Euler(-Mathf.Atan2(tip.y+.05f,tip.z)*Mathf.Rad2Deg,0,0);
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
        }
    }

    // The tail rotor at speed: a faint ring as dense as four turning blades, with the light and
    // red tip bands in it, while the sharp blades fade to half.
    public sealed class TailSweep : MonoBehaviour
    {
        const float Inner=.36f, Tip=Layout.TailRotorRadius-.01f;
        public DuctedFan fan;
        public UnitPart part;
        public MeshRenderer ring;
        public MeshRenderer[] blades;

        static Material clear;
        static readonly Dictionary<Material,Material> Faded=new Dictionary<Material,Material>();
        static readonly Dictionary<Material,Material> Solid=new Dictionary<Material,Material>();

        // Blade triangles lie outside the grips. Model.cs keeps them apart from the hub.
        internal static bool IsBlade(Vector3 a,Vector3 b,Vector3 c)
        {
            var m=(a+b+c)/3f;
            return m.y*m.y+m.z*m.z>.44f*.44f;
        }

        internal static void AddTo(Aircraft aircraft, Material glass)
        {
            clear=glass;
            var spin=aircraft.GetComponentInChildren<TailSpin>(true);
            var group=spin.transform.Find("Z21_LOD").GetComponent<LODGroup>();
            var obj=new GameObject("Z21_TailSweep") { layer=spin.gameObject.layer };
            obj.transform.SetParent(spin.transform,false);
            obj.AddComponent<MeshFilter>().sharedMesh=Ring();
            var renderer=obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=Blur(glass);
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.enabled=false;
            var levels=group.GetLODs();
            var sweep=spin.gameObject.AddComponent<TailSweep>();
            sweep.fan=spin.fan;
            sweep.part=spin.GetComponentInParent<UnitPart>(true);
            sweep.ring=renderer;
            sweep.blades=levels.SelectMany(l=>l.renderers).OfType<MeshRenderer>()
                .Where(r=>r.name.StartsWith("RotorTail_Blades_",System.StringComparison.Ordinal)).ToArray();
            for(int level=0;level<Mathf.Min(2,levels.Length);level++)
                levels[level].renderers=levels[level].renderers.Concat(new Renderer[]{renderer}).ToArray();
            group.SetLODs(levels);
        }

        static Material Blur(Material glass)
        {
            const int width=128;
            var texture=new Texture2D(width,2,TextureFormat.RGBA32,false) { name="Tail rotor ring", wrapMode=TextureWrapMode.Clamp };
            for(int x=0;x<width;x++)
            {
                float r=Mathf.Lerp(Inner,Tip,x/(width-1f));
                var colour=r<1.21f || r>1.49f ? new Color(.27f,.29f,.29f) : r<1.31f || r>1.39f ? new Color(.77f,.78f,.75f) : new Color(.58f,.15f,.14f);
                // Four blades of .24 m chord over the circumference.
                colour.a=.15f/r*Mathf.Clamp01((r-Inner)/.16f)*Mathf.Clamp01((Tip-r)/.035f);
                texture.SetPixel(x,0,colour);
                texture.SetPixel(x,1,colour);
            }
            texture.Apply(false,true);
            return Tinted(glass,"Z21_TailSweep",texture,Color.white,0f,.18f);
        }

        // A copy of the glass is the one transparent shader variant that is certain to be in the game.
        static Material Tinted(Material glass,string name,Texture map,Color colour,float metal,float smooth)
        {
            var material=new Material(glass) { name=name, mainTexture=map };
            if(material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap",map);
            if(material.HasProperty("_BaseColor")) material.SetColor("_BaseColor",colour);
            if(material.HasProperty("_Color")) material.SetColor("_Color",colour);
            if(material.HasProperty("_Metallic")) material.SetFloat("_Metallic",metal);
            if(material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness",smooth);
            if(material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness",smooth);
            return material;
        }

        static Mesh Ring()
        {
            const int steps=48;
            var vertices=new Vector3[(steps+1)*2];
            var normals=new Vector3[vertices.Length];
            var uv=new Vector2[vertices.Length];
            var triangles=new List<int>();
            for(int i=0;i<=steps;i++)
            {
                float a=i*2f*Mathf.PI/steps;
                for(int j=0;j<2;j++)
                {
                    float r=j==0 ? Inner : Tip;
                    vertices[2*i+j]=new Vector3(0f,Mathf.Sin(a)*r,Mathf.Cos(a)*r);
                    normals[2*i+j]=Vector3.right;
                    uv[2*i+j]=new Vector2(j,.5f);
                }
                if(i==steps) continue;
                int n=2*i;
                triangles.AddRange(new[]{n,n+1,n+3,n,n+3,n+2,n,n+3,n+1,n,n+2,n+3});
            }
            var mesh=new Mesh{name="Z21_TailSweep",vertices=vertices,normals=normals,uv=uv,triangles=triangles.ToArray()};
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        static Material Fade(Material solid)
        {
            if(!Faded.TryGetValue(solid,out var faded) || !faded)
            {
                faded=Tinted(clear,solid.name+"_Fade",solid.mainTexture,new Color(1f,1f,1f,.5f),0f,.3f);
                Faded[solid]=faded;
                Solid[faded]=solid;
            }
            return faded;
        }

        void LateUpdate()
        {
            bool fast=fan && part && !part.IsDetached() && fan.GetRPM()/Airframe.TailRpm*Time.timeScale>.58f;
            if(ring) ring.enabled=fast;
            // Damage swaps the solid finish. The next frame fades the new one.
            foreach(var blade in blades)
            {
                if(!blade) continue;
                var now=blade.sharedMaterial;
                if(!now) continue;
                bool isFaded=Solid.TryGetValue(now,out var solid);
                if(fast && !isFaded) blade.sharedMaterial=Fade(now);
                else if(!fast && isFaded) blade.sharedMaterial=solid;
            }
        }
    }
}
