using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    // Local to the map prefab. Gardens are independent of the adjacent
    // destructible houses and have no AI, network or collision components.
    internal static class Neighborhoods
    {
        private static Transform Child(Transform parent,string name)
        {
            var t=new GameObject(name).transform;
            t.SetParent(parent,false);
            return t;
        }

        internal static void Build(Transform map)
        {
            if (!map.Find("Trident_CityGroundDetails") || map.Find("Trident_Neighborhoods")) return;
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) throw new InvalidOperationException("Missing garden shader");
            using (var stream=typeof(Neighborhoods).Assembly.GetManifestResourceStream("TridentReach.Neighborhoods"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRGARD01")
                    throw new InvalidDataException("Invalid neighborhood format");
                var material=SceneryGeometry.ReadFinish(input,shader,"Residential garden materials",true);
                material.SetColor("_BaseColor",new Color(.62f,.62f,.62f,1));
                material.enableInstancing=true;
                int count=input.ReadInt32();
                var shared=new Mesh[count,2];
                var palette=new[]{material};
                var root=Child(map,"Trident_Neighborhoods");
                var scratch=Child(root,"Garden mesh library");
                scratch.gameObject.SetActive(false);
                for (int i=0;i<count;i++) for (int lod=0;lod<2;lod++)
                {
                    var part=Child(scratch,"Garden "+i+" LOD"+lod).gameObject;
                    new SceneryGeometry(input,1).Render(part,palette);
                    var mesh=part.GetComponent<MeshFilter>().sharedMesh;
                    mesh.UploadMeshData(true);
                    shared[i,lod]=mesh;
                }
                UnityEngine.Object.Destroy(scratch.gameObject);
                int tiles=input.ReadInt32(), total=0;
                for (int i=0;i<tiles;i++)
                {
                    var tile=Child(root,"Residential cluster "+i);
                    tile.localPosition=new Vector3(input.ReadSingle(),26,input.ReadSingle());
                    int n=input.ReadInt32();
                    total+=n;
                    var levels=new[]{new Renderer[n],new Renderer[n]};
                    for (int j=0;j<n;j++)
                    {
                        var point=new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                        var rotation=Quaternion.Euler(0,input.ReadSingle(),0);
                        int id=input.ReadInt32();
                        for (int lod=0;lod<2;lod++)
                        {
                            var t=Child(tile,lod==0 ? "Courtyard planting" : "Garden silhouette");
                            t.localPosition=point-tile.localPosition;
                            t.localRotation=rotation;
                            t.gameObject.AddComponent<MeshFilter>().sharedMesh=shared[id,lod];
                            var renderer=t.gameObject.AddComponent<MeshRenderer>();
                            renderer.sharedMaterial=material;
                            if (lod==1) renderer.shadowCastingMode=ShadowCastingMode.Off;
                            levels[lod][j]=renderer;
                        }
                    }
                    var group=tile.gameObject.AddComponent<LODGroup>();
                    group.SetLODs(new[]{new LOD(.67f,levels[0]),new LOD(.206f,levels[1])});
                    group.localReferencePoint=new Vector3(0,3,0);
                    group.size=530;
                    SceneryResidency.Register(tile,false);
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Trailing garden data");
                Debug.Log("[Trident Reach] Residential gardens "+total+" fitted to "+tiles+" clusters using "+count+" shared layouts.");
            }
        }
    }
}
