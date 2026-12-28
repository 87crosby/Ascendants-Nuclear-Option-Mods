using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace MH47
{
    /// <summary>
    /// Blades and blur discs of the two rotors on the native nodes. The art draws ONE blade per rotor over the nose, straight and level (motion Blade_F#0 .. #4: how
    /// much is left, #4 the whole blade) and two pictures of the turning rotor (Disc_F#1 slow, #2 fast); build.py writes them to MH47.rotor.
    /// A native blade is a chain of five segments: the game bends the chain when the rotor stands still and throws off the outer ones when a blade is hit. So the whole
    /// blade is cut at the segment joints, where the art has its vertex rings, and every segment also gets the torn end that it shows as the last one.
    /// The three blades of a rotor share the meshes, all aircraft share the materials. The native blur swap gets the same mesh and finish twice: it changes nothing.
    /// </summary>
    internal static class RotorModel
    {
        internal const string File="MH47.rotor",Spin="MH47_Spin_",Skin="MH47_Blade_",Disc="MH47_Disc_";
        const float First=Rotors.HingeRadius,Step=(Rotors.Radius-Rotors.HingeRadius)/Rotors.Segments;
        sealed class Piece{internal string material;internal float[] raw;internal int[] tri;}

        /// <summary>The spinning nodes of the native shafts get their rig names.</summary>
        internal static void Name(Aircraft a)
        {
            foreach(var s in a.GetComponentsInChildren<RotorShaft>(true))
            {
                if(s.name!="hub_F" && s.name!="hub_A")throw new InvalidDataException("MH-47 rotor shaft on part "+s.name);
                Rigging.Adopt(Spin+s.name[4],Fields.Get<Transform>(s,"hubRotator"));
            }
        }

        /// <summary>list = add a renderer to every LOD level of the group of this part.</summary>
        internal static void Install(Aircraft a,Paintwork look,StatusPanel panel,Action<UnitPart,Renderer> list)
        {
            var art=new Dictionary<string,List<Piece>>();
            using(var r=Model.Open(File,"F35G"))
            {
                for(int i=r.ReadInt32();i>0;i--)
                {
                    Model.Text(r);
                    string stage=Model.Text(r),material=Model.Text(r);
                    r.ReadBytes(24);
                    int nv=r.ReadInt32(),ni=r.ReadInt32();
                    var raw=new float[nv*8];Buffer.BlockCopy(r.ReadBytes(nv*32),0,raw,0,nv*32);
                    var tri=new int[ni];Buffer.BlockCopy(r.ReadBytes(ni*4),0,tri,0,ni*4);
                    if(!art.TryGetValue(stage,out var pieces))art[stage]=pieces=new List<Piece>();
                    pieces.Add(new Piece{material=material,raw=raw,tri=tri});
                }
                if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Trailing art data in "+File);
            }
            List<Piece> Get(string key)=>art.TryGetValue(key,out var p)?p:throw new InvalidDataException("MH-47 rotor art has no "+key);

            var rotors=a.GetComponent<Rotors>();var visuals=a.GetComponent<RotorVisuals>();
            var root=a.transform;int triangles=0;
            for(int i=0;i<2;i++)
            {
                string side=i==0?"F":"A";var hub=rotors.hubs[i];var blades=i==0?rotors.front:rotors.aft;
                var stages=Enumerable.Range(0,Rotors.Segments).Select(k=>Get(Skin.Substring(5)+side+"#"+k)).ToArray();
                var finish=stages.SelectMany(s=>s).Select(x=>x.material).Distinct().OrderBy(m=>m=="Paint"?0:1).ToArray();
                var materials=finish.Select(look.Get).ToArray();

                // The first blade stands where the art stands: over the nose, hinge and blade node level, no pitch.
                var node=blades[0].transform;
                Vector3 Place(Vector3 at)=>node.InverseTransformPoint(root.TransformPoint(at));
                Vector3 Aim(Vector3 n)=>node.InverseTransformDirection(root.TransformDirection(n));
                Mesh Cut(string name,int stage,int from,int upTo)=>Join(name,stages[stage],finish,Place,Aim,new Vector3(0f,0f,from*Step),z=>z>=(from==0?-100f:from*Step) && z<(upTo>=Rotors.Segments?100f:upTo*Step));
                var whole=Enumerable.Range(0,Rotors.Segments).Select(k=>Cut($"MH47_Blade_{side}_{k}",Rotors.Segments-1,k,k+1)).ToArray();
                var torn=Enumerable.Range(0,Rotors.Segments).Select(k=>k==Rotors.Segments-1?whole[k]:Cut($"MH47_Blade_{side}_{k}_torn",k,k,Rotors.Segments)).ToArray();
                float tip=whole[Rotors.Segments-1].bounds.max.z+(Rotors.Segments-1)*Step,native=Rotors.Radius-Rotors.HingeRadius;
                if(Mathf.Abs(tip-native)>.05f)Log.Error($"rotor {side}: the drawn blade ends at {tip:0.000} m, the native one at {native:0.000} m");
                foreach(var m in whole)triangles+=(int)(Enumerable.Range(0,m.subMeshCount).Sum(k=>(long)m.GetIndexCount(k))/3);
                foreach(var b in blades)
                {
                    var rows=Fields.Get<Array>(b,"segments");
                    for(int k=0;k<rows.Length;k++)
                    {
                        var row=rows.GetValue(k);
                        var filter=Fields.Get<MeshFilter>(row,"meshFilter");var shown=Fields.Get<MeshRenderer>(row,"meshRenderer");
                        filter.sharedMesh=whole[k];shown.sharedMaterials=materials;
                        foreach(var f in new[]{"slowMesh","fastMesh"})Fields.Set(row,f,whole[k]);
                        foreach(var f in new[]{"slowMaterial","fastMaterial"})Fields.Set(row,f,materials[0]);
                        list(hub,shown);
                    }
                }

                // The picture of the turning rotor lies under the head and turns with it.
                var spin=Fields.Get<Transform>(rotors.shafts[i],"hubRotator");
                var go=new GameObject(Disc+side){layer=spin.gameObject.layer};
                go.transform.SetParent(spin,false);
                var pictures=new Mesh[2];
                for(int k=0;k<2;k++)
                {
                    var s=Get(Disc.Substring(5)+side+"#"+(k+1));
                    pictures[k]=Join($"MH47_Disc_{side}_{k+1}",s,new[]{s[0].material},at=>go.transform.InverseTransformPoint(root.TransformPoint(at)),n=>go.transform.InverseTransformDirection(root.TransformDirection(n)),Vector3.zero,_=>true);
                }
                var disc=go.AddComponent<MeshFilter>();disc.sharedMesh=pictures[1];
                var smear=go.AddComponent<MeshRenderer>();
                smear.sharedMaterial=Blur(rotors.blurPattern);
                smear.shadowCastingMode=ShadowCastingMode.Off;smear.receiveShadows=false;smear.enabled=false;
                list(hub,smear);
                visuals.Take(i,disc,smear,pictures,whole,torn);

                // Plan view of the status page: three blades around the head.
                for(int k=0;k<Rotors.Blades;k++)
                    foreach(var s in stages[Rotors.Segments-1])panel.Add(hub.name,Turned(s.raw,root.InverseTransformPoint(hub.transform.position),root.InverseTransformDirection(hub.transform.up),k*360f/Rotors.Blades),s.tri);
            }
            Log.Info($"rotors: 2 x {Rotors.Blades} blades in {Rotors.Segments} segments, {triangles/2} triangles each");
        }

        static Material blur;
        // A copy of the blur finish of the stock blade with our own picture. All keywords stay as they are, so that the shader variant is one the game ships.
        static Material Blur(Material donor)
        {
            if(blur)return blur;
            var map=TexturePack.Load("MH47_disc",false);TexturePack.Release();
            blur=new Material(donor){name="MH47_RotorDisc",hideFlags=HideFlags.DontUnloadUnusedAsset};
            foreach(string slot in new[]{"_BaseMap","_MainTex"})if(blur.HasProperty(slot)){blur.SetTexture(slot,map);blur.SetTextureScale(slot,Vector2.one);blur.SetTextureOffset(slot,Vector2.zero);}
            foreach(string slot in new[]{"_BumpMap","_EmissionMap","_OcclusionMap","_MetallicGlossMap","_SpecGlossMap"})if(blur.HasProperty(slot))blur.SetTexture(slot,null);
            foreach(string slot in new[]{"_BaseColor","_Color"})if(blur.HasProperty(slot))blur.SetColor(slot,Color.white);
            if(blur.HasProperty("_EmissionColor"))blur.SetColor("_EmissionColor",Color.black);
            foreach(string slot in new[]{"_Smoothness","_Glossiness"})if(blur.HasProperty(slot))blur.SetFloat(slot,.15f);
            if(blur.HasProperty("_Metallic"))blur.SetFloat("_Metallic",0f);
            return blur;
        }

        static float[] Turned(float[] raw,Vector3 centre,Vector3 mast,float degrees)
        {
            var q=Quaternion.AngleAxis(degrees,mast);var made=(float[])raw.Clone();
            for(int k=0;k<raw.Length;k+=8)
            {
                var p=centre+q*(new Vector3(raw[k],raw[k+1],raw[k+2])-centre);
                made[k]=p.x;made[k+1]=p.y;made[k+2]=p.z;
            }
            return made;
        }

        // One mesh with one submesh for each finish in the fixed order, of the triangles whose middle lies in the wanted stretch of the span.
        static Mesh Join(string name,List<Piece> pieces,string[] finish,Func<Vector3,Vector3> place,Func<Vector3,Vector3> aim,Vector3 origin,Func<float,bool> wanted)
        {
            var verts=new List<Vector3>();var normals=new List<Vector3>();var uv=new List<Vector2>();
            var tris=finish.Select(_=>new List<int>()).ToArray();
            foreach(var s in pieces)
            {
                int slot=Array.IndexOf(finish,s.material),n=s.raw.Length/8;
                if(slot<0)throw new InvalidDataException(name+": finish "+s.material);
                var at=new Vector3[n];var given=new int[n];
                for(int k=0;k<n;k++){at[k]=place(new Vector3(s.raw[8*k],s.raw[8*k+1],s.raw[8*k+2]));given[k]=-1;}
                for(int t=0;t<s.tri.Length;t+=3)
                {
                    if(!wanted((at[s.tri[t]].z+at[s.tri[t+1]].z+at[s.tri[t+2]].z)/3f))continue;
                    for(int c=0;c<3;c++)
                    {
                        int k=s.tri[t+c];
                        if(given[k]<0)
                        {
                            given[k]=verts.Count;
                            verts.Add(at[k]-origin);
                            normals.Add(aim(new Vector3(s.raw[8*k+3],s.raw[8*k+4],s.raw[8*k+5])).normalized);
                            uv.Add(new Vector2(s.raw[8*k+6],s.raw[8*k+7]));
                        }
                        tris[slot].Add(given[k]);
                    }
                }
            }
            if(verts.Count==0)throw new InvalidDataException(name+" is empty");
            var mesh=new Mesh{name=name,indexFormat=verts.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16,subMeshCount=finish.Length};
            mesh.SetVertices(verts);mesh.SetNormals(normals);mesh.SetUVs(0,uv);
            for(int i=0;i<tris.Length;i++)mesh.SetTriangles(tris[i],i);
            mesh.RecalculateTangents();mesh.RecalculateBounds();mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
