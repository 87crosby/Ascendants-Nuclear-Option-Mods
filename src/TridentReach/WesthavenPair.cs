using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class WesthavenPair
    {
        internal static void Build(Transform skyline,Dictionary<Transform,BuildingHull> solids)
        {
            if (!skyline.Find("Tower_669_C2")) return;
            using (var s=typeof(WesthavenPair).Assembly.GetManifestResourceStream("TridentReach.WesthavenPair"))
            using (var input=new BinaryReader(s))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRPAIR01") throw new InvalidDataException("Wrong Westhaven tower mesh version");
                var mat=SkylineIdentity.Material(input);
                mat.name="Westhaven glass, champagne aluminium and pearl ceramic";
                mat.GetTexture("_BaseMap").mipMapBias=-.55f;
                var names=new[]{"Westhaven Meridian","Westhaven Solstice"};
                for (int building=0;building<2;building++)
                {
                    string name="Tower_"+input.ReadInt32()+"_C2";
                    var anchor=new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                    float height=input.ReadSingle();
                    var t=skyline.Find(name);
                    if (!t || (t.localPosition-anchor).sqrMagnitude>.04f) throw new InvalidDataException("Westhaven tower pivot changed");
                    foreach (Transform child in t) child.gameObject.SetActive(false);
                    var lod=t.GetComponent<LODGroup>();
                    var levels=new LOD[3];
                    float[] steps={.235f,.048f,.001f};
                    for(int i=0;i<3;i++)
                    {
                        var data=new SkylineIdentity.Geometry(input);
                        var mesh=new Mesh {name=names[building]+" LOD"+i, vertices=data.Vertices, uv=data.UV};
                        mesh.SetTriangles(data.Triangles,0,true);
                        mesh.RecalculateNormals();
                        mesh.UploadMeshData(true);
                        var g=new GameObject(mesh.name){layer=t.gameObject.layer};
                        g.transform.SetParent(t,false);
                        g.AddComponent<MeshFilter>().sharedMesh=mesh;
                        var renderer=g.AddComponent<MeshRenderer>();
                        renderer.sharedMaterial=mat;
                        renderer.shadowCastingMode=i==2 ? ShadowCastingMode.Off : ShadowCastingMode.On;
                        levels[i]=new LOD(steps[i],new Renderer[]{renderer});
                    }
                    lod.SetLODs(levels);
                    lod.localReferencePoint=new Vector3(0,height/2,0);
                    lod.size=height;
                    var hull=new SkylineIdentity.Geometry(input);
                    solids[t]=new BuildingHull{Vertices=hull.Vertices,Indices=hull.Triangles,ReplacesAuthoredBoxes=true};
                    Debug.Log("[Trident Reach] "+names[building]+" fitted to "+name+" at "+height+" m.");
                }
                if (s.Position!=s.Length) throw new InvalidDataException("Unread Westhaven tower data");
            }
        }
    }
}
