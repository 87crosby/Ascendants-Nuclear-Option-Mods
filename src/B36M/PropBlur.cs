using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace B36M
{
    // Each shaft keeps its own bindings when the native aircraft separates its parts.
    // The palette renderer stays in charge of the spinner's damage finish at every RPM.
    [DisallowMultipleComponent]
    public sealed class PropBlur : MonoBehaviour
    {
        const int Levels=3;
        [SerializeField] MeshFilter[] model=new MeshFilter[Levels];
        [SerializeField] Mesh[] whole=new Mesh[Levels], hub=new Mesh[Levels];
        [SerializeField] MeshRenderer[] disc=new MeshRenderer[Levels], fade=new MeshRenderer[Levels];
        MaterialPropertyBlock tint;
        float lastBlend=-1, lastStreak=-1;

        // Called while the original mesh's local vertex arrays are still available.
        // Keep the seal, spinner, cuffs and bolts. The outside of the cuffs is at
        // 0.581 m, the next blade ring beyond the cuff starts at 0.651 m.
        internal static void Bind(Transform shaft,int level,MeshRenderer body,Vector3[] v,Vector3[] n,
                                  Vector2[] uv,int[] triangles,List<Renderer> lod)
        {
            if(!shaft.TryGetComponent<PropBlur>(out var blur))return;
            var original=body.GetComponent<MeshFilter>();
            var inside=new List<int>();
            var outside=new List<int>();
            bool InHub(int index) => v[index].x*v[index].x+v[index].y*v[index].y < .6f*.6f;
            for(int j=0;j<triangles.Length;j+=3)
            {
                int a=triangles[j], b=triangles[j+1], c=triangles[j+2];
                var dst=InHub(a)&&InHub(b)&&InHub(c)?inside:outside;
                dst.Add(a); dst.Add(b); dst.Add(c);
            }
            Mesh Slice(List<int> indices,string suffix)
            {
                var map=new int[v.Length];
                var pos=new List<Vector3>(); var normal=new List<Vector3>(); var tc=new List<Vector2>();
                for(int k=0;k<indices.Count;k++)
                {
                    int src=indices[k];
                    if(map[src]==0)
                    {
                        pos.Add(v[src]); normal.Add(n[src]); tc.Add(uv[src]);
                        map[src]=pos.Count;
                    }
                    indices[k]=map[src]-1;
                }
                var m=new Mesh{name=original.sharedMesh.name+suffix};
                m.SetVertices(pos); m.SetNormals(normal); m.SetUVs(0,tc);
                m.SetTriangles(indices,0,true);
                m.UploadMeshData(true);
                return m;
            }
            MeshRenderer Layer(string label,Mesh geometry)
            {
                var node=new GameObject(shaft.name+"_"+label+"_"+level);
                node.layer=body.gameObject.layer;
                node.transform.SetParent(shaft,false);
                node.AddComponent<MeshFilter>().sharedMesh=geometry;
                var r=node.AddComponent<MeshRenderer>();
                r.shadowCastingMode=ShadowCastingMode.Off;
                r.enabled=false;
                lod.Add(r);
                return r;
            }
            blur.model[level]=original;
            blur.whole[level]=original.sharedMesh;
            blur.hub[level]=Slice(inside,"_Hub");
            blur.fade[level]=Layer("Fade",Slice(outside,"_Blades"));
            blur.disc[level]=Layer("Disc",null);
            // Centre the three swept sectors on the actual local blade tip azimuth.
            foreach(var p in v)
                if(p.x*p.x+p.y*p.y>2.89f*2.89f)
                {
                    blur.disc[level].transform.localRotation=Quaternion.AngleAxis(
                        Mathf.Atan2(p.y,p.x)*Mathf.Rad2Deg,Vector3.forward);
                    break;
                }
        }

        internal static void Install(Encyclopedia catalog,Aircraft a)
        {
            var shafts=a.GetComponentsInChildren<PropBlur>(true);
            if(shafts.Length==0)return;
            var palette=shafts[0].model[0].GetComponent<MeshRenderer>().sharedMaterial;
            // Use the game's prop shader when available. All geometry and the sweep
            // map are specific to our three-blade pusher, shared across the aircraft.
            var donor=catalog.aircraft.FirstOrDefault(x=>x && x.jsonKey=="COIN" && x.unitPrefab);
            var prop=donor?donor.unitPrefab.GetComponentInChildren<ConstantSpeedProp>(true):null;
            var filter=prop?Fields.Get<MeshFilter>(prop,"propDisc"):null;
            var stock=filter?filter.GetComponent<Renderer>().sharedMaterial:null;
            var disk=new Material(stock && stock.HasProperty("_BaseMap")?stock.shader:palette.shader)
                {name="B36M swept propeller"};
            var transient=new Material(palette){name="B36M fading propeller blades"};
            Transparent(disk); Transparent(transient);
            var texture=Sweep();
            disk.mainTexture=texture;
            if(disk.HasProperty("_BaseMap"))disk.SetTexture("_BaseMap",texture);
            disk.SetFloat("_Smoothness",.25f);
            var meshes=new Mesh[Levels];
            foreach(var b in shafts)
                for(int i=0;i<Levels;++i)
                {
                    if(!b.model[i])continue;
                    if(!meshes[i])meshes[i]=Revolve(i);
                    b.disc[i].GetComponent<MeshFilter>().sharedMesh=meshes[i];
                    b.disc[i].sharedMaterial=disk;
                    b.fade[i].sharedMaterial=transient;
                }
            Debug.Log($"B36M prop blur: {shafts.Length} independent pushers, {disk.shader.name}");
        }

        static void Transparent(Material m)
        {
            m.SetFloat("_Surface",1); m.SetFloat("_Mode",3);
            m.SetInt("_SrcBlend",(int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend",(int)BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite",0); m.SetInt("_Cull",(int)CullMode.Back);
            m.SetOverrideTag("RenderType","Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.EnableKeyword("_ALPHABLEND_ON");
            m.renderQueue=(int)RenderQueue.Transparent;
            m.SetShaderPassEnabled("ShadowCaster",false);
        }

        // Radius, axial half-thickness and projected chord in metres. Both faces
        // follow the blade envelope, so the disc also has a silhouette edge-on.
        static readonly Vector3[] section={
            new Vector3(.47f,.11f,.20f), new Vector3(.83f,.117f,.23f),
            new Vector3(1.36f,.12f,.34f), new Vector3(1.98f,.112f,.39f),
            new Vector3(2.51f,.086f,.35f), new Vector3(2.755f,.064f,.29f),
            new Vector3(2.86f,.04f,.20f), new Vector3(PropDrive.Radius,0,.064f)
        };

        static Mesh Revolve(int level)
        {
            int steps=level==0?96:level==1?48:24;
            int[] profile=level==0?new[]{0,1,2,3,4,5,6,7}:level==1?new[]{0,2,4,5,7}:new[]{0,3,5,7};
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();
            var indices=new List<int>();
            foreach(int side in new[]{1,-1})
                for(int row=0;row<profile.Length;row++)
                {
                    var p=section[profile[row]];
                    var tangent=section[profile[Mathf.Min(row+1,profile.Length-1)]]-
                                section[profile[Mathf.Max(row-1,0)]];
                    for(int i=0;i<steps;i++)
                    {
                        float angle=i*(2*Mathf.PI/steps), x=Mathf.Cos(angle), y=Mathf.Sin(angle);
                        int j=v.Count, k=i==steps-1?j+1-steps:j+1;
                        v.Add(new Vector3(p.x*x,p.x*y,side*p.y));
                        n.Add(new Vector3(-x*tangent.y,-y*tangent.y,side*tangent.x).normalized);
                        uv.Add(new Vector2(p.x/PropDrive.Radius,.5f+.5f*Mathf.Cos(3*angle)));
                        if(row==0)continue;
                        int a=j-steps,b=k-steps;
                        if(side>0)indices.AddRange(new[]{a,j,k,a,k,b});
                        else indices.AddRange(new[]{a,k,j,a,b,k});
                    }
                }
            var m=new Mesh{name="B36M swept volume "+level};
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0,uv); m.SetTriangles(indices,0,true);
            m.UploadMeshData(true);
            return m;
        }

        static Texture2D Sweep()
        {
            const int w=256,h=16;
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,true,false)
                {name="B36M three blade sweep",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
            var colors=new Color32[w*h];
            var graphite=new Color32(48,53,65,255);
            var gold=new Color32(255,190,96,255);
            for(int i=0,ring=1;i<w;i++)
            {
                float r=(i+.5f)*PropDrive.Radius/w;
                while(section[ring].x<r)++ring;
                var a=section[ring-1]; var b=section[ring];
                float chord=Mathf.Lerp(a.z,b.z,Mathf.InverseLerp(a.x,b.x,r));
                // Projected coverage of three blades. Give the narrow tip stripe a
                // little more visibility at game resolution, then roll off the edge.
                float tip=Mathf.SmoothStep(0,1,Mathf.InverseLerp(2.73f,2.77f,r));
                float alpha=3*chord/(2*Mathf.PI*Mathf.Max(.47f,r));
                alpha=(1.4f*alpha+.047f*tip)*Mathf.InverseLerp(PropDrive.Radius,2.86f,r);
                var c=Color.Lerp(graphite,gold,tip);
                for(int j=0;j<h;j++)
                {
                    c.a=alpha*Mathf.Lerp(.22f,1.78f,j/(h-1f));
                    colors[j*w+i]=c;
                }
            }
            tex.SetPixels32(colors); tex.Apply(true,true);
            return tex;
        }

        // The stock three-stage schedule crosses at 0.1515 and 0.7576 of
        // apparent RPM. Vary exposure continuously across both thresholds.
        internal void SetSpeed(float speed)
        {
            float blend=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.1515f,.33f,speed));
            float streak=1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.25f,.7576f,speed));
            if(blend==lastBlend && streak==lastStreak)return;
            lastBlend=blend; lastStreak=streak;
            bool sweeping=blend>0, mixing=sweeping && blend<1;
            if(sweeping)
            {
                tint??=new MaterialPropertyBlock();
                var c=new Color(1,1,1,blend);
                tint.SetColor("_BaseColor",c); tint.SetColor("_Color",c);
                var st=new Vector4(1,streak,0,.5f-.5f*streak);
                tint.SetVector("_BaseMap_ST",st); tint.SetVector("_MainTex_ST",st);
            }
            for(int i=0;i<Levels;i++)
            {
                if(!model[i])continue;
                model[i].sharedMesh=sweeping?hub[i]:whole[i];
                disc[i].enabled=sweeping;
                fade[i].enabled=mixing;
                if(sweeping)disc[i].SetPropertyBlock(tint);
            }
            if(!mixing)return;
            var blade=new Color(1,1,1,1f-blend);
            tint.SetColor("_BaseColor",blade); tint.SetColor("_Color",blade);
            tint.SetVector("_BaseMap_ST",new Vector4(1,1,0,0));
            tint.SetVector("_MainTex_ST",new Vector4(1,1,0,0));
            foreach(var layer in fade)if(layer)layer.SetPropertyBlock(tint);
        }
    }
}
