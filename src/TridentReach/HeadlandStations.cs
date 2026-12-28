using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class HeadlandStations
    {
        private const string Root = "Trident_HeadlandStations";

        internal static void Build(Transform map, Dictionary<Transform,BuildingHull> hulls)
        {
            if (map.Find(Root)) return;
            using (var stream=typeof(HeadlandStations).Assembly.GetManifestResourceStream("TridentReach.HeadlandStations"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRLIGHT1")
                    throw new InvalidDataException("Unrecognized light station geometry");
                var material=ReadMaterial(input);
                var root=Node(map,Root);
                int count=input.ReadInt32(), buildings=0;
                for (int i=0;i<count;i++)
                {
                    string island=Name(input);
                    var site=Node(root,island+" Light Station");
                    site.localPosition=new Vector3(input.ReadSingle(),0,input.ReadSingle());
                    site.localRotation=Quaternion.Euler(0,input.ReadSingle(),0);
                    int owners=input.ReadInt32();
                    for(int j=0;j<owners;j++)
                    {
                        string title=island+"_"+Name(input);
                        var building=Node(site,TridentBuildings.Marker+title);
                        building.localPosition=Vector(input);
                        var footing=building.gameObject.AddComponent<BoxCollider>();
                        footing.center=Vector(input);
                        footing.size=Vector(input);
                        var levels=new LOD[2];
                        for(int k=0;k<2;k++)
                        {
                            string name=title+(k==0?" detail":" distance");
                            var mesh=Surface(input,name);
                            mesh.UploadMeshData(true);
                            var renderer=Render(Node(building,name),mesh,material);
                            levels[k]=new LOD(k==0?.063f:.00135f,new Renderer[]{renderer});
                        }
                        var group=building.gameObject.AddComponent<LODGroup>();
                        group.SetLODs(levels);
                        group.RecalculateBounds();
                        hulls.Add(building,ReadHull(input));
                        buildings++;
                    }
                    var garden=Node(site,"Keepers paths and boundary");
                    var paving=Surface(input,island+" paths");
                    paving.UploadMeshData(true);
                    var surface=Render(garden,paving,material);
                    var gate=garden.gameObject.AddComponent<LODGroup>();
                    gate.SetLODs(new[]{ new LOD(.015f,new Renderer[]{surface}) });
                    gate.RecalculateBounds();
                }
                if(stream.Position!=stream.Length) throw new InvalidDataException("Unread light station geometry");
                Debug.Log("[Trident Reach] Installed "+count+" coastal light stations with "+buildings+" native building shells.");
            }
        }

        private static Transform Node(Transform parent,string title)
        {
            var node=new GameObject(title).transform;
            node.SetParent(parent,false);
            return node;
        }

        private static string Name(BinaryReader input) => Encoding.ASCII.GetString(input.ReadBytes(input.ReadByte()));
        private static Vector3 Vector(BinaryReader input) => new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());

        private static Texture2D Texture(BinaryReader input,int w,int h,string name)
        {
            int length=input.ReadInt32();
            var atlas=new Texture2D(w,h,TextureFormat.RGB24,true,false) {
                name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4
            };
            atlas.LoadRawTextureData(input.ReadBytes(length));
            atlas.Apply(false,true);
            return atlas;
        }

        private static Material ReadMaterial(BinaryReader input)
        {
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if(!shader || !shader.isSupported) throw new InvalidOperationException("Light stations require the game's URP/Lit shader");
            var material=new Material(shader){name="Trident light station masonry, metal and glass"};
            material.SetTexture("_BaseMap",Texture(input,1024,512,"Light station finishes"));
            material.SetTexture("_EmissionMap",Texture(input,256,128,"Fresnel lens emission"));
            material.SetColor("_BaseColor",new Color(.56f,.56f,.56f,1));
            material.SetFloat("_Metallic",0);
            material.SetFloat("_Smoothness",.17f);
            material.SetFloat("_SpecularHighlights",0);
            material.SetFloat("_EnvironmentReflections",0);
            material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            material.SetColor("_EmissionColor",new Color(.95f,.86f,.65f,1));
            material.EnableKeyword("_EMISSION");
            return material;
        }

        private static int[] Indices(BinaryReader input)
        {
            var tris=new int[input.ReadInt32()];
            for(int j=0;j<tris.Length;j++) tris[j]=input.ReadUInt16();
            return tris;
        }

        private static Mesh Surface(BinaryReader input,string title)
        {
            int n=input.ReadInt32();
            var verts=new Vector3[n];
            var normals=new Vector3[n];
            var uv=new Vector2[n];
            for(int i=0;i<n;i++)
            {
                verts[i]=Vector(input);
                normals[i]=Vector(input);
                uv[i]=new Vector2(input.ReadSingle(),input.ReadSingle());
            }
            var mesh=new Mesh {name=title,vertices=verts,normals=normals,uv=uv,triangles=Indices(input)};
            mesh.RecalculateBounds();
            return mesh;
        }

        private static BuildingHull ReadHull(BinaryReader input)
        {
            var points=new Vector3[input.ReadInt32()];
            for(int i=0;i<points.Length;i++)
            {
                points[i]=Vector(input);
                input.BaseStream.Seek(5*sizeof(float),SeekOrigin.Current);
            }
            return new BuildingHull{Vertices=points,Indices=Indices(input)};
        }

        private static MeshRenderer Render(Transform node,Mesh mesh,Material material)
        {
            node.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=node.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            return renderer;
        }
    }
}
