using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace MV75
{
    /// <summary>
    /// Blades and blur discs of the two rotors, given to the native ConstantSpeedProp, which swaps the meshes itself:
    /// bladeDamageMeshes 0 (stump) .. 4 (sound), propDiscMeshes 0 (none, blades shown) .. 2 (fast).
    /// The art draws ONE blade per side in cruise, pointing straight up from the hub (Source/Art, motion Blade_L#0 .. #4) and the
    /// discs (Disc_L#1, #2); build.py writes them to MV75.rotor. All blades of a rotor share the meshes: each piece is turned
    /// about the shaft to where the native blade stands and stored in the axes of that blade (z = span, y = shaft at zero pitch).
    /// A blade has one renderer for all distances, because the game knows only one mesh filter per blade.
    /// </summary>
    internal static class RotorModel
    {
        internal const string File="MV75.rotor",Spin="MV75_Spin_";
        internal const int Stages=5,Discs=3;
        sealed class Piece{internal string material;internal float[] raw;internal int[] tri;}

        static string Side(UnitPart hub)=>hub.name.EndsWith("_L",StringComparison.Ordinal)?"L":hub.name.EndsWith("_R",StringComparison.Ordinal)?"R":
            throw new InvalidDataException("MV-75 rotor on part "+hub.name+": the name must end with _L or _R");
        static UnitPart Hub(ConstantSpeedProp p)=>Fields.Get<UnitPart>(p,"unitPart");

        internal static void Name(Aircraft a)
        {
            foreach(var p in a.GetComponentsInChildren<ConstantSpeedProp>(true))
                Rigging.Adopt(Spin+Side(Hub(p)),Fields.Get<GameObject>(p,"hubVisible").transform);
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
            List<Piece> Get(string key)=>art.TryGetValue(key,out var p)?p:throw new InvalidDataException("MV-75 rotor art has no "+key);

            var props=a.GetComponentsInChildren<ConstantSpeedProp>(true);
            if(props.Length!=2)throw new InvalidDataException("MV-75 has "+props.Length+" rotors, 2 expected");
            foreach(var p in props)
            {
                var hub=Hub(p);string side=Side(hub);
                Vector3 shaft=p.transform.forward,centre=p.transform.position,up=a.transform.up;
                if(Vector3.Angle(shaft,a.transform.forward)>.1f)Log.Error($"rotor {side} is not in the cruise pose while its art is bound");
                var blades=Fields.Get<List<ConstantSpeedProp.PropBlade>>(p,"blades");
                if(blades.Count!=3)throw new InvalidDataException($"MV-75 rotor {side} has {blades.Count} blades, 3 expected");
                var stages=Enumerable.Range(0,Stages).Select(k=>Get("Blade_"+side+"#"+k)).ToArray();
                var finish=stages.SelectMany(s=>s).Select(x=>x.material).Distinct().OrderBy(m=>m=="Paint"?0:1).ToArray();
                var materials=finish.Select(look.Get).ToArray();

                var node=Fields.Get<Transform>(blades[0],"transform");
                // From "straight up", where the art stands, to the azimuth of this blade.
                var turn=Quaternion.AngleAxis(Vector3.SignedAngle(up,node.forward,shaft),shaft);
                Vector3 Place(Vector3 at)=>node.InverseTransformPoint(centre+turn*(a.transform.TransformPoint(at)-centre));
                Vector3 Aim(Vector3 n)=>node.InverseTransformDirection(turn*a.transform.TransformDirection(n));
                var meshes=stages.Select((s,k)=>Join("MV75_Blade_"+side+"_"+k,s,finish,Place,Aim)).ToArray();
                float tip=meshes[Stages-1].bounds.max.z,native=Fields.Get<Transform>(blades[0],"liftTransform").localPosition.z;
                if(Mathf.Abs(tip-native)>.05f)Log.Error($"rotor {side}: the drawn blade ends at {tip:0.000} m, the native one at {native:0.000} m");
                Fields.Set(p,"bladeDamageMeshes",meshes);
                foreach(var b in blades)
                {
                    b.bladeMeshFilter.sharedMesh=meshes[Stages-1];
                    b.renderer.sharedMaterials=materials;
                    b.renderer.forceRenderingOff=false;b.renderer.enabled=true;
                    b.renderer.gameObject.layer=hub.gameObject.layer;
                    list(hub,b.renderer);
                }

                // The donor's blur picture shows seven blades: a copy of its material gets our own (Source/Art/blur.py, a view along the shaft).
                var disc=Fields.Get<MeshFilter>(p,"propDisc");
                var blur=new List<Mesh>{null};
                for(int k=1;k<Discs;k++)
                {
                    var s=Get("Disc_"+side+"#"+k);
                    blur.Add(Join("MV75_Disc_"+side+"_"+k,s,new[]{s[0].material},
                        at=>disc.transform.InverseTransformPoint(a.transform.TransformPoint(at)),n=>disc.transform.InverseTransformDirection(a.transform.TransformDirection(n))));
                }
                Fields.Set(p,"propDiscMeshes",blur);
                disc.sharedMesh=null;
                var smear=disc.GetComponent<Renderer>();
                smear.sharedMaterial=Blur(smear.sharedMaterial);
                // With the gear down the game shows a second material on the disc, every frame: the same picture with the tip lights on.
                if(Fields.Get<Material>(p,"propBlurLightsMaterial") is Material lights && lights)Fields.Set(p,"propBlurLightsMaterial",Lit(lights));
                smear.forceRenderingOff=false;smear.shadowCastingMode=ShadowCastingMode.Off;
                smear.gameObject.layer=hub.gameObject.layer;
                list(hub,smear);

                if(Fields.Get<Collider>(p,"propDiscCollider") is MeshCollider sweep && sweep)
                {
                    sweep.sharedMesh=null;sweep.convex=true;sweep.isTrigger=true;
                    sweep.sharedMesh=Sweep(sweep.transform,centre+shaft*Vector3.Dot(node.position-centre,shaft),shaft,tip);
                }
                else throw new InvalidDataException("MV-75 rotor "+side+" has no strike disc");

                // Plan view: in cruise the disc is seen edge-on, so two blades out to the sides.
                foreach(int d in new[]{-1,1})
                    foreach(var s in stages[Stages-1])panel.Add(hub.name,Turned(s.raw,a.transform.InverseTransformPoint(centre),d*90f),s.tri);
            }
            Log.Info($"rotors: 2 x 3 blades, {art.Where(e=>e.Key.EndsWith("#4",StringComparison.Ordinal)).Sum(e=>e.Value.Sum(x=>x.tri.Length/3))/2} triangles each");
        }

        static Material blur;
        // All keywords stay as they are, so that the shader variant is one the game ships; empty slots read as flat, unlit and open.
        static Material Blur(Material donor)
        {
            if(blur)return blur;
            var map=TexturePack.Load("MV75_disc",false);TexturePack.Release();
            blur=new Material(donor){name="MV75_PropDisc",hideFlags=HideFlags.DontUnloadUnusedAsset};
            blur.SetTexture("_BaseMap",map);blur.SetTexture("_MainTex",map);
            foreach(string slot in new[]{"_BumpMap","_EmissionMap","_OcclusionMap"})blur.SetTexture(slot,null);
            blur.SetColor("_EmissionColor",Color.black);
            return blur;
        }

        static Material lit;
        // The blade carries its tip light at 5.30 m (Source/Art/rotor.py). The disc is blended by the opacity of its picture, light
        // included, so a plain ring shows arcs behind the three blades of the slow picture. Weights: as bright as on the VL-49.
        static Material Lit(Material donor)
        {
            if(lit)return lit;
            lit=new Material(donor){name="MV75_PropDisc_Lights",hideFlags=HideFlags.DontUnloadUnusedAsset};
            var map=blur.GetTexture("_BaseMap");
            lit.SetTexture("_BaseMap",map);lit.SetTexture("_MainTex",map);
            foreach(string slot in new[]{"_BumpMap","_OcclusionMap"})lit.SetTexture(slot,null);
            lit.SetTexture("_EmissionMap",Ring(5.27f,.03f,.70f,.70f));
            return lit;
        }

        // Laid out like MV75_disc (Source/Art/blur.py, uv): upper half slow, lower half fast, .486 of the width = blade radius.
        static Texture2D Ring(float radius,float half,float slow,float fast)
        {
            const int n=256;const float metre=.486f*n/Rotors.Radius;
            var pixels=new Color32[n*2*n];
            for(int y=0;y<2*n;y++)
                for(int x=0;x<n;x++)
                {
                    float dx=x+.5f-n*.5f,dy=y%n+.5f-n*.5f;
                    float w=Mathf.Clamp01((half-Mathf.Abs(Mathf.Sqrt(dx*dx+dy*dy)/metre-radius))*metre+.5f)*(y<n?fast:slow);
                    pixels[y*n+x]=new Color32(0,(byte)(w*255f),(byte)(w*127f),255);
                }
            var t=new Texture2D(n,2*n,TextureFormat.RGBA32,true,true){name="MV75_TipLights",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=8,hideFlags=HideFlags.DontUnloadUnusedAsset};
            t.SetPixels32(pixels);t.Apply(true,true);
            return t;
        }

        static float[] Turned(float[] raw,Vector3 centre,float degrees)
        {
            var q=Quaternion.AngleAxis(degrees,Vector3.forward);var made=(float[])raw.Clone();
            for(int k=0;k<raw.Length;k+=8)
            {
                var p=centre+q*(new Vector3(raw[k],raw[k+1],raw[k+2])-centre);
                made[k]=p.x;made[k+1]=p.y;made[k+2]=p.z;
            }
            return made;
        }

        // One mesh, one submesh for each finish in the fixed order; a stage without a finish keeps an empty submesh.
        static Mesh Join(string name,List<Piece> pieces,string[] finish,Func<Vector3,Vector3> place,Func<Vector3,Vector3> aim)
        {
            var verts=new List<Vector3>();var normals=new List<Vector3>();var uv=new List<Vector2>();
            var tris=finish.Select(_=>new List<int>()).ToArray();
            foreach(var s in pieces)
            {
                int first=verts.Count,slot=Array.IndexOf(finish,s.material);
                if(slot<0)throw new InvalidDataException(name+": finish "+s.material);
                for(int k=0;k<s.raw.Length;k+=8)
                {
                    verts.Add(place(new Vector3(s.raw[k],s.raw[k+1],s.raw[k+2])));
                    normals.Add(aim(new Vector3(s.raw[k+3],s.raw[k+4],s.raw[k+5])).normalized);
                    uv.Add(new Vector2(s.raw[k+6],s.raw[k+7]));
                }
                foreach(int t in s.tri)tris[slot].Add(first+t);
            }
            var mesh=new Mesh{name=name,indexFormat=verts.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16,subMeshCount=finish.Length};
            mesh.SetVertices(verts);mesh.SetNormals(normals);mesh.SetUVs(0,uv);
            for(int i=0;i<tris.Length;i++)mesh.SetTriangles(tris[i],i);
            mesh.RecalculateTangents();mesh.RecalculateBounds();mesh.UploadMeshData(true);
            return mesh;
        }

        // Flat drum around the blades for the native strike check: 24 sides, .3 m thick.
        static Mesh Sweep(Transform owner,Vector3 centre,Vector3 shaft,float radius)
        {
            const int n=24;const float half=.15f;
            var across=Vector3.Cross(shaft,Mathf.Abs(shaft.y)>.9f?Vector3.right:Vector3.up).normalized;
            var points=new Vector3[2*n];var tri=new List<int>();
            for(int i=0;i<n;i++)
            {
                var out_=Quaternion.AngleAxis(360f*i/n,shaft)*across*radius;
                points[i]=owner.InverseTransformPoint(centre+out_-shaft*half);points[n+i]=owner.InverseTransformPoint(centre+out_+shaft*half);
                int j=(i+1)%n;tri.AddRange(new[]{i,j,n+j,i,n+j,n+i});
                if(i>0 && i<n-1)tri.AddRange(new[]{0,i,i+1,n,n+i+1,n+i});
            }
            var mesh=new Mesh{name="MV75_RotorSweep",vertices=points,triangles=tri.ToArray()};
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
