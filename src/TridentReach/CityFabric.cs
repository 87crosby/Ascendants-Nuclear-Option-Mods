using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    // All courts are independent of the destructible building meshes. Their ground
    // remains in place when a building is removed, like the surrounding sidewalks.
    [HarmonyPatch]
    internal static class CityFabric
    {
        internal const string Name = "Trident_CityFabric";
        internal static HashSet<Vector2> ReadOpenings()
        {
            using (var stream=typeof(CityFabric).Assembly.GetManifestResourceStream("TridentReach.CityFabric"))
            using (var reader=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(8))!="TRCOUR02")
                    throw new InvalidDataException("Unexpected forecourt version");
                var result=new HashSet<Vector2>();
                int count=reader.ReadInt32();
                for (int i=0;i<count;i++) result.Add(new Vector2(reader.ReadSingle(),reader.ReadSingle()));
                return result;
            }
        }
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:BlockGrass");

        private static void Postfix(TerrainHeightMap __0, Transform __1)
        {
            var root=__1.Find(Name);
            if (!root) return;
            int count=0;
            foreach (Transform tile in root)
            {
                var paving=tile.Find("Paving");
                if (!paving) continue;
                foreach (var r in paving.GetComponentsInChildren<MeshRenderer>(true))
                    __0.RegisterObject(new TerrainHeightMap.RenderFilter(r,TerrainHeightMap.SubmeshFilter.All,
                        TerrainHeightMap.EntryType.Blocker));
                count++;
            }
            Debug.Log("[Trident Reach] Registered "+count+" courtyard grass exclusion tiles.");
        }

        private static Transform Child(Transform parent,string label)
        {
            var t=new GameObject(label).transform;
            t.SetParent(parent,false);
            return t;
        }

        internal static Material[] Build(Transform map)
        {
            var ground=map.Find("Trident_CityGroundDetails");
            if (!ground || map.Find(Name)) return null;
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing city paving shader");
            using (var stream=typeof(CityFabric).Assembly.GetManifestResourceStream("TridentReach.CityFabric"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRCOUR02")
                    throw new InvalidDataException("Unexpected forecourt version");
                input.ReadBytes(input.ReadInt32()*8);
                var root=Child(map,Name);
                string[] names={"Coursed limestone","Paving slabs","Basalt edging","Traffic courts","Clay brick"};
                var mat=new Material[names.Length];
                for (int i=0;i<names.Length;i++)
                {
                    mat[i]=SceneryGeometry.ReadFinish(input,shader,names[i],false);
                    mat[i].SetColor("_BaseColor",new Color(.67f,.67f,.67f,1f));
                }
                var slabs=new Material(mat[1]){ name="Pedestrian walks" };
                slabs.SetTextureScale("_BaseMap",Vector2.one*2f);
                int resurfaced=0;
                foreach (Transform tile in ground)
                {
                    if (!tile.name.StartsWith("Surfaces_",StringComparison.Ordinal)) continue;
                    foreach (var r in tile.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (r.name.EndsWith("_0",StringComparison.Ordinal)) r.sharedMaterial=slabs;
                        else if (r.name.EndsWith("_1",StringComparison.Ordinal))
                        {
                            // Old 8 m lot strips sit at the very same height as the hardstand
                            // below. Separate them without covering the paint or the entry walks.
                            r.transform.localPosition+=Vector3.up*.014f;
                            r.sharedMaterial=mat[3];
                        }
                        else continue;
                        resurfaced++;
                    }
                }
                var palette=new[]{SceneryGeometry.ReadFinish(input,shader,"Seat gardens",true)};
                palette[0].SetColor("_BaseColor",new Color(.67f,.67f,.67f,1f));
                var library=Child(root,"Garden library");
                library.gameObject.SetActive(false);
                int models=input.ReadInt32();
                var shapes=new Mesh[models,2];
                for (int m=0;m<models;m++) for (int lod=0;lod<2;lod++)
                {
                    var go=Child(library,"Template").gameObject;
                    new SceneryGeometry(input,1).Render(go,palette);
                    shapes[m,lod]=go.GetComponent<MeshFilter>().sharedMesh;
                    JoinLeaves(shapes[m,lod]);
                }
                int tiles=input.ReadInt32(),fitted=0,triangles=0;
                for (int i=0;i<tiles;i++)
                {
                    var tile=Child(root,"Court "+i);
                    tile.localPosition=new Vector3(input.ReadSingle(),0,input.ReadSingle());
                    int surfaces=input.ReadInt32(),items=input.ReadInt32();
                    if (surfaces>0) ReadPaving(input,tile,mat,surfaces,ref triangles);
                    if (items>0)
                    {
                        var garden=Child(tile,"Gardens");
                        ReadGarden(input,garden,tile.localPosition,items,shapes,palette[0]);
                        fitted+=items;
                    }
                }
                UnityEngine.Object.Destroy(library.gameObject);
                foreach (Mesh m in shapes) UnityEngine.Object.Destroy(m);
                if (stream.Position!=stream.Length) throw new InvalidDataException("Unread courtyard data");
                Debug.Log("[Trident Reach] City fabric "+triangles+" paving triangles, "+fitted+
                         " plantings, seats and lamps, "+tiles+" tiles, "+resurfaced+" existing surface batches refinished.");
                return mat;
            }
        }

        // Join only the leaf clusters in each source tree. This cuts stored vertices
        // across the city batches while keeping the timber and stone edges crisp.
        private static void JoinLeaves(Mesh mesh)
        {
            var pos=mesh.vertices;
            var uv=mesh.uv;
            var indices=mesh.triangles;
            var remap=new int[pos.Length];
            var byPoint=new Dictionary<Vector3,int>();
            var points=new List<Vector3>();
            var coords=new List<Vector2>();
            for (int i=0;i<pos.Length;i++)
            {
                var q=pos[i];
                var t=uv[i];
                int col=Mathf.FloorToInt(t.x*8);
                int row=Mathf.FloorToInt(t.y*8);
                int swatch=(7-row)*8+col;
                if (swatch>=20 && swatch<32)
                {
                    if (byPoint.TryGetValue(q,out int existing))
                    {
                        remap[i]=existing;
                        continue;
                    }
                    byPoint[q]=points.Count;
                    t.x=(col+.5f+.40f*Mathf.Sin(q.x*1.6f+q.z*.72f))/8f;
                    t.y=(row+.5f+.42f*Mathf.Sin(q.y*1.3f+q.z*.56f))/8f;
                }
                remap[i]=points.Count;
                points.Add(q);
                coords.Add(t);
            }
            if (points.Count==pos.Length) return;
            for (int i=0;i<indices.Length;i++) indices[i]=remap[indices[i]];
            mesh.Clear();
            mesh.SetVertices(points);
            mesh.SetUVs(0,coords);
            mesh.triangles=indices;
            mesh.RecalculateNormals();
        }

        private static void Levels(Transform parent,params LOD[] levels)
        {
            var group=parent.gameObject.AddComponent<LODGroup>();
            group.SetLODs(levels);
            group.localReferencePoint=new Vector3(0,38,0);
            group.size=512;
        }

        internal static void ReadPaving(BinaryReader input,Transform tile,Material[] materials,int surfaces,ref int total)
        {
            var paving=Child(tile,"Paving");
            var layer=new Renderer[surfaces];
            for (int j=0;j<surfaces;j++)
                layer[j]=ReadSurface(input,paving,materials,ref total);
            Levels(paving,new LOD(.09f,layer));
        }

        internal static Renderer ReadSurface(BinaryReader input,Transform paving,Material[] materials,ref int total)
        {
            int index=input.ReadInt32(),n=input.ReadInt32(),count=input.ReadInt32();
            var go=Child(paving,materials[index].name).gameObject;
            go.layer=6;
            var vertices=new Vector3[n];
            var uv=new Vector2[n];
            var normals=new Vector3[n];
            var triangles=new int[count];
            float scale=index==4?.125f:.08333333f;
            for (int i=0;i<n;i++)
            {
                vertices[i]=new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                uv[i]=new Vector2(input.ReadSingle(),input.ReadSingle())*scale;
                normals[i]=Vector3.up;
            }
            for (int i=0;i<count;i++) triangles[i]=input.ReadUInt16();
            total+=count/3;
            var mesh=new Mesh {name=go.name,vertices=vertices,uv=uv,normals=normals,triangles=triangles};
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=go.AddComponent<MeshRenderer>();
            r.sharedMaterial=materials[index];
            r.shadowCastingMode=ShadowCastingMode.Off;
            mesh.UploadMeshData(true);
            return r;
        }

        private static void ReadGarden(BinaryReader input,Transform parent,Vector3 origin,int count,Mesh[,] library,Material mat)
        {
            var items=new CombineInstance[count];
            var models=new int[count];
            for (int i=0;i<count;i++)
            {
                var p=new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                items[i].transform=Matrix4x4.TRS(p-origin,Quaternion.Euler(0,input.ReadSingle(),0),Vector3.one);
                models[i]=input.ReadInt32();
            }
            var levels=new LOD[2];
            for (int level=0;level<2;level++)
            {
                int vertices=0;
                for (int i=0;i<count;i++)
                {
                    items[i].mesh=library[models[i],level];
                    vertices+=items[i].mesh.vertexCount;
                }
                var mesh=new Mesh{name="Garden seating LOD"+level};
                if (vertices>65535) mesh.indexFormat=IndexFormat.UInt32;
                mesh.CombineMeshes(items,true,true);
                var go=Child(parent,mesh.name).gameObject;
                go.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=go.AddComponent<MeshRenderer>();
                r.sharedMaterial=mat;
                if (level==1) r.shadowCastingMode=ShadowCastingMode.Off;
                levels[level]=new LOD(level==0?.60f:.22f,new Renderer[]{r});
            }
            Levels(parent,levels);
            SceneryResidency.Register(parent,true);
        }
    }
}
