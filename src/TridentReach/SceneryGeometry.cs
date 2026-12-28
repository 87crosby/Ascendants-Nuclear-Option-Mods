using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal sealed class BuildingHull
    {
        internal Vector3[] Vertices;
        internal int[] Indices;
        internal bool ReplacesAuthoredBoxes;
    }

    internal sealed class SceneryGeometry
    {
        internal readonly List<Vector3> Points;
        internal readonly List<int>[] Triangles;
        internal readonly List<Vector2> uv;

        internal static Material ReadFinish(BinaryReader input,Shader shader,string name,bool clamp,bool bc1=false)
        {
            int width=input.ReadUInt16(), height=input.ReadUInt16();
            var texture = new Texture2D(width,height,bc1 ? TextureFormat.DXT1 : TextureFormat.RGB24,true,false) {
                name=name, filterMode=FilterMode.Trilinear, anisoLevel=4,
                wrapMode=clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat
            };
            int length=bc1 ? 8 : 3;
            while (width>1 || height>1)
            {
                length+=bc1 ? 8*((width+3)/4)*((height+3)/4) : 3*width*height;
                width=Math.Max(1,width/2);
                height=Math.Max(1,height/2);
            }
            texture.LoadRawTextureData(input.ReadBytes(length));
            texture.Apply(false,true);
            var mat = new Material(shader) {name=texture.name};
            mat.SetTexture("_BaseMap",texture);
            mat.SetColor("_BaseColor",new Color(.55f,.55f,.55f,1));
            mat.SetFloat("_Smoothness",.17f);
            mat.SetFloat("_Metallic",0);
            mat.SetFloat("_SpecularHighlights",0);
            mat.SetFloat("_EnvironmentReflections",0);
            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            return mat;
        }

        internal static Texture2D ReadLighting(BinaryReader reader,string label)
        {
            int w=reader.ReadUInt16(),h=reader.ReadUInt16(),bytes=0;
            var texture=new Texture2D(w,h,TextureFormat.RGB24,true,false){name=label,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
            for (;;)
            {
                bytes+=3*w*h;
                if(w==1 && h==1) break;
                w=Math.Max(1,w/2);h=Math.Max(1,h/2);
            }
            texture.LoadRawTextureData(reader.ReadBytes(bytes));
            texture.Apply(false,true);
            return texture;
        }

        internal SceneryGeometry(BinaryReader input,int materials)
        {
            int faces=input.ReadInt32();
            if (faces<1 || faces>100000) throw new InvalidDataException("Invalid scenery mesh length");
            Points=new List<Vector3>(faces*4);
            uv=new List<Vector2>(faces*4);
            Triangles=new List<int>[materials];
            for (int f=0; f<faces; f++)
            {
                int index=input.ReadByte(), corners=input.ReadByte(), start=Points.Count;
                if (index>=materials || corners<3 || corners>8) throw new InvalidDataException("Invalid scenery face");
                if (Triangles[index]==null) Triangles[index]=new List<int>();
                var tris=Triangles[index];
                for (int j=0; j<corners; j++)
                {
                    Points.Add(new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle()));
                    uv.Add(new Vector2(input.ReadSingle(),input.ReadSingle()));
                    if (j>=2) { tris.Add(start); tris.Add(start+j-1); tris.Add(start+j); }
                }
            }
        }

        internal MeshRenderer Render(GameObject part,Material[] palette)
        {
            var mesh=new Mesh {name=part.name};
            if (Points.Count>65535) mesh.indexFormat=IndexFormat.UInt32;
            mesh.SetVertices(Points);
            mesh.SetUVs(0,uv);
            var active=new List<Material>();
            int submeshes=0;
            foreach (var indices in Triangles) if (indices!=null) submeshes++;
            mesh.subMeshCount=submeshes;
            for (int i=0; i<Triangles.Length; i++)
            {
                if (Triangles[i]==null) continue;
                mesh.SetTriangles(Triangles[i],active.Count,false);
                active.Add(palette[i]);
            }
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            part.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=part.AddComponent<MeshRenderer>();
            renderer.sharedMaterials=active.ToArray();
            return renderer;
        }
    }
}
