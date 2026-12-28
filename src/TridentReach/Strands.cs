using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using CustomMaps;
using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    [HarmonyPatch]
    internal static class Strands
    {
        private const string Group="Trident_Strands";
        private static MethodBase TargetMethod()=>AccessTools.Method("CustomMaps.MapFixups:BlockGrass");

        private static void Postfix(TerrainHeightMap __0, Transform __1)
        {
            var sites=__1.Find(Group);
            if (!sites) return;
            foreach(Transform site in sites)
            {
                var bank=site.Find("Dune 0").GetComponent<MeshRenderer>();
                __0.RegisterObject(new TerrainHeightMap.RenderFilter(bank,TerrainHeightMap.SubmeshFilter.All,TerrainHeightMap.EntryType.Blocker));
            }
            Debug.Log("[Trident Reach] Registered beach grass exclusions at "+sites.childCount+" sites.");
        }

        internal static void Build(Transform map)
        {
            if (map.Find(Group)) return;
            var group=new GameObject(Group).transform;
            group.SetParent(map,false);
            var props=new List<MeshRenderer>();
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            using (var stream=typeof(Strands).Assembly.GetManifestResourceStream("TridentReach.Strands"))
            using (var reader=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(8))!="TRDUNE01") throw new InvalidDataException("Wrong shore mesh format");
                for (int i=1;i<=9;i++)
                {
                    var site=new GameObject("Village strand "+i).transform;
                    site.SetParent(group,false);
                    site.localPosition=new Vector3(reader.ReadSingle(),0,reader.ReadSingle());
                    site.localRotation=Quaternion.Euler(0,reader.ReadSingle(),0);
                    site.gameObject.layer=PhysicsLayers.Statics;
                    var sand=SceneryGeometry.ReadFinish(reader,shader,"Strand "+i+" dune grass, dry sand and tideline",true);
                    sand.SetColor("_BaseColor",new Color(.54f,.54f,.54f,1));
                    var render=new MeshRenderer[4];
                    for(int k=0;k<4;k++)
                    {
                        var go=new GameObject((k<2 ? "Dune " : "Bathing grounds ")+(k%2));
                        go.transform.SetParent(site,false);
                        var mesh=HarborLife.ReadMesh(reader,site.name+" "+go.name);
                        go.AddComponent<MeshFilter>().sharedMesh=mesh;
                        render[k]=go.AddComponent<MeshRenderer>();
                        if(k<2) render[k].sharedMaterial=sand; else props.Add(render[k]);
                        if(k==0) site.gameObject.AddComponent<MeshCollider>().sharedMesh=mesh;
                        else mesh.UploadMeshData(true);
                        if(k!=2) render[k].shadowCastingMode=ShadowCastingMode.Off;
                    }
                    var solid=HarborLife.ReadMesh(reader,"Bank rocks and bathing boxes");
                    site.gameObject.AddComponent<MeshCollider>().sharedMesh=solid;
                    var lod=site.gameObject.AddComponent<LODGroup>();
                    lod.SetLODs(new[]{new LOD(.26f,new Renderer[]{render[0],render[2]}),
                                      new LOD(.009f,new Renderer[]{render[1],render[3]})});
                    lod.RecalculateBounds();
                }
                var finish=HarborLife.ReadMaterial(reader);
                foreach(var r in props) r.sharedMaterial=finish;
                if(stream.Position!=stream.Length) throw new InvalidDataException("Unread strand art");
                Debug.Log("[Trident Reach] Fitted nine dune beaches and bathing grounds.");
            }
        }
    }
}
