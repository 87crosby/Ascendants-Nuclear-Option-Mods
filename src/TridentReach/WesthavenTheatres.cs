using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class WesthavenTheatres
    {
        internal static void Build(Transform map,Dictionary<Transform,BuildingHull> hulls)
        {
            const string rootName="Trident_WesthavenTheatres";
            if (map.Find(rootName) || !map.Find("Gull_Mountain_Complex/Tunnel_and_gallery_lining")) return;
            using (var stream=typeof(WesthavenTheatres).Assembly.GetManifestResourceStream("TridentReach.WesthavenTheatres"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRSTAGE1" || input.ReadInt32()!=11)
                    throw new InvalidDataException("Unexpected Westhaven theatre artwork");
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Westhaven theatres require URP Lit");
                var materials=new Material[11];
                for (int i=0;i<materials.Length;i++)
                {
                    materials[i]=SceneryGeometry.ReadFinish(input,shader,"Westhaven theatre finish "+i,i>=8);
                    // Soft stage wash keeps the wood grain and acoustic ribs readable beneath the roofs.
                    if (i==0 || i>=8)
                    {
                        materials[i].EnableKeyword("_EMISSION");
                        materials[i].SetTexture("_EmissionMap",materials[i].GetTexture("_BaseMap"));
                        materials[i].SetColor("_EmissionColor",i==0 ? new Color(.115f,.094f,.078f,1) : new Color(.34f,.34f,.34f,1));
                    }
                }
                var root=new GameObject(rootName).transform;
                root.SetParent(map,false);
                for (int i=0;i<3;i++)
                {
                    var owner=new GameObject(TridentBuildings.Marker+"Westhaven_Bandshell_"+i).transform;
                    owner.SetParent(root,false);
                    owner.localPosition=new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                    owner.localRotation=Quaternion.Euler(0,input.ReadSingle(),0);
                    var levels=new LOD[2];
                    for (int level=0;level<2;level++)
                    {
                        var child=new GameObject(level==0 ? "Concert shell detail" : "Concert shell silhouette");
                        child.transform.SetParent(owner,false);
                        var geometry=new SceneryGeometry(input,materials.Length);
                        var renderer=geometry.Render(child,materials);
                        if (level==1) renderer.shadowCastingMode=ShadowCastingMode.Off;
                        child.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                        levels[level]=new LOD(level==0?.062f:.0032f,new Renderer[]{renderer});
                    }
                    var group=owner.gameObject.AddComponent<LODGroup>();
                    group.SetLODs(levels);
                    group.RecalculateBounds();
                    var shell=new SceneryGeometry(input,1);
                    hulls.Add(owner,new BuildingHull {Vertices=shell.Points.ToArray(),
                        Indices=shell.Triangles[0].ToArray(),ReplacesAuthoredBoxes=true});
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Trailing theatre geometry");
            }
            Debug.Log("[Trident Reach] Three Westhaven concert shells fitted to the Western Heights stages.");
        }
    }
}
