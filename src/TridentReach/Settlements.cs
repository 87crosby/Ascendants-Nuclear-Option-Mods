using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class Settlements
    {
        internal const string Pavement="Trident settlement pavement";

        internal static void Build(Transform map, Dictionary<Transform,BuildingHull> hulls)
        {
            var landmarks=map.Find("Trident_MapLandmarks");
            if (!landmarks || map.Find(Pavement) || !map.Find("Gull_Mountain_Complex/Tunnel_and_gallery_lining")) return;
            using (var input=OpenResource())
            {
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing settlement shader");
                var mat=SceneryGeometry.ReadFinish(input,shader,"Village masonry, forest canopy and woodwork",true);
                mat.SetTexture("_EmissionMap",SceneryGeometry.ReadLighting(input,"Village windows and painted signs"));
                mat.SetColor("_EmissionColor",new Color(.23f,.21f,.17f,1));
                mat.EnableKeyword("_EMISSION");
                mat.GetTexture("_BaseMap").mipMapBias=-.65f;
                mat.GetTexture("_EmissionMap").mipMapBias=-.65f;
                var materials=new[]{mat};
                var masks=Child(map,Pavement);
                int count=input.ReadByte(),buildings=0;
                for(int i=0;i<count;i++)
                {
                    string id=input.ReadString();
                    var site=landmarks.Find(id);
                    if (!site) throw new InvalidDataException("Settlement missing "+id);
                    int plots=input.ReadByte();
                    for (int j=0;j<plots;j++)
                    {
                        string name=input.ReadString();
                        string plinth=input.ReadString()+"_foundation";
                        var owner=site.Find(TridentBuildings.Marker+name);
                        var pad=owner ? owner.Find(plinth) : null;
                        var box=pad ? pad.GetComponent<BoxCollider>() : null;
                        float w=input.ReadSingle(),d=input.ReadSingle();
                        if (!box || Mathf.Abs(w-box.size.x)>.02f || Mathf.Abs(d-box.size.z)>.02f)
                            throw new InvalidDataException("Unexpected "+id+"/"+name+" lot");
                        Refit(owner,box,input,materials,hulls);
                        buildings++;
                    }
                    var yard=Child(site,"Landscape and street furniture");
                    ReadLevels(input,yard,materials,0,site.name.StartsWith("village-",StringComparison.Ordinal)?.21f:.085f,.013f);
                    var geometry=new SceneryGeometry(input,1);
                    var blocker=Child(masks,id+" pedestrian and road paving");
                    blocker.localPosition=masks.InverseTransformPoint(site.position);
                    blocker.localRotation=Quaternion.Inverse(masks.rotation)*site.rotation;
                    var mesh=new Mesh{name=blocker.name};
                    mesh.SetVertices(geometry.Points);
                    mesh.SetTriangles(geometry.Triangles[0],0);
                    mesh.RecalculateBounds();
                    blocker.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
                    blocker.gameObject.AddComponent<MeshRenderer>().enabled=false;
                }
                if (input.BaseStream.Position!=input.BaseStream.Length) throw new InvalidDataException("Unread settlement artwork");
                Debug.Log("[Trident Reach] Rebuilt "+buildings+" native village and lookout buildings across "+count+" sites.");
            }
        }

        private static BinaryReader OpenResource()
        {
            using (var stream=typeof(Settlements).Assembly.GetManifestResourceStream("TridentReach.Settlements"))
            using (var header=new BinaryReader(stream))
            {
                int length=header.ReadInt32();
                if (length<8 || length>64*1024*1024) throw new InvalidDataException("Invalid settlement data length");
                var data=new MemoryStream(length);
                using (var source=new DeflateStream(stream,CompressionMode.Decompress)) source.CopyTo(data);
                if (data.Length!=length) throw new InvalidDataException("Incomplete settlement artwork");
                data.Position=0;
                var reader=new BinaryReader(data);
                if (Encoding.ASCII.GetString(reader.ReadBytes(8))!="TRPLCE03") throw new InvalidDataException("Invalid settlement format");
                return reader;
            }
        }

        private static Transform Child(Transform parent,string name)
        {
            var node=new GameObject(name).transform;
            node.SetParent(parent,false);
            return node;
        }

        private static void Refit(Transform owner,BoxCollider box,BinaryReader input,Material[] palette,Dictionary<Transform,BuildingHull> hulls)
        {
            foreach (var previous in owner.GetComponentsInChildren<MeshRenderer>(true))
            {
                previous.forceRenderingOff=true;
                previous.gameObject.SetActive(false);
            }
            var fit=Child(owner,"Settlement architecture");
            fit.localRotation=box.transform.localRotation;
            fit.localPosition=box.transform.localPosition+fit.localRotation*(box.center+Vector3.up*(box.size.y*.5f));
            ReadLevels(input,fit,palette,box.size.y,.068f,.0026f);
            var geometry=ReadGeometry(input,box.size.y);
            var points=geometry.Points.ToArray();
            for (int j=0;j<points.Length;j++) points[j]=fit.localPosition+fit.localRotation*points[j];
            hulls.Add(owner,new BuildingHull{Vertices=points,Indices=geometry.Triangles[0].ToArray(),ReplacesAuthoredBoxes=true});
        }

        private static SceneryGeometry ReadGeometry(BinaryReader input,float depth)
        {
            var mesh=new SceneryGeometry(input,1);
            if (depth>0)
                for(int i=0;i<mesh.Points.Count;i++)
                {
                    var v=mesh.Points[i];
                    if (v.y<0) mesh.Points[i]=new Vector3(v.x,v.y*depth,v.z);
                }
            return mesh;
        }

        private static void SoftenFoliage(Mesh mesh)
        {
            var uv=mesh.uv;
            var vertices=mesh.vertices;
            var normals=mesh.normals;
            var sum=new Dictionary<Vector3,Vector3>();
            for (int i=0;i<vertices.Length;i++)
            {
                if (uv[i].y<.50f || uv[i].y>.625f) continue;
                int swatch=(int)(uv[i].x*8);
                if (swatch!=2 && swatch!=5 && swatch!=7) continue;
                Vector3 n;
                sum.TryGetValue(vertices[i],out n);
                sum[vertices[i]]=n+normals[i];
            }
            for (int i=0;i<vertices.Length;i++)
                if (sum.TryGetValue(vertices[i],out var smooth))
                    normals[i]=Vector3.Lerp(normals[i],smooth.normalized,.72f).normalized;
            mesh.normals=normals;
        }

        private static void ReadLevels(BinaryReader input,Transform node,Material[] palette,float depth,float near,float far)
        {
            var levels=new LOD[2];
            for(int i=0;i<2;i++)
            {
                var part=Child(node,i==0?"Street detail":"Distant profile").gameObject;
                var renderer=ReadGeometry(input,depth).Render(part,palette);
                if(i==1) renderer.shadowCastingMode=ShadowCastingMode.Off;
                var mesh=part.GetComponent<MeshFilter>().sharedMesh;
                if (depth==0) SoftenFoliage(mesh);
                mesh.UploadMeshData(true);
                levels[i]=new LOD(i==0?near:far,new[]{(Renderer)renderer});
            }
            var group=node.gameObject.AddComponent<LODGroup>();
            group.SetLODs(levels);
            group.RecalculateBounds();
        }
    }
}
