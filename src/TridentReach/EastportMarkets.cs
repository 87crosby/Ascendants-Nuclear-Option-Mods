using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class EastportMarkets
    {
        internal const string Plinths = "Trident_EastportMarketPlinths";
        private static readonly string[] Names = { "ProduceExchange", "FlowerCourt", "PottersYard" };

        internal static void Build(Transform map, Dictionary<Transform,BuildingHull> hulls)
        {
            const string rootName = "Trident_EastportMarkets";
            if (map.Find(rootName) || !map.Find("Gull_Mountain_Complex/Tunnel_and_gallery_lining") ||
                !map.Find("Trident_OriginalCitySkylines")) return;
            using (var stream = typeof(EastportMarkets).Assembly.GetManifestResourceStream("TridentReach.EastportMarkets"))
            using (var input = new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRMARK01")
                    throw new InvalidDataException("Unexpected Eastport market artwork");
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Eastport markets require URP Lit");
                var finish = SceneryGeometry.ReadFinish(input,shader,"Eastport market architecture and wares",true);
                // Reflected light under the eaves keeps the baskets, flower heads and glazed pots legible.
                finish.EnableKeyword("_EMISSION");
                finish.SetTexture("_EmissionMap",finish.GetTexture("_BaseMap"));
                finish.SetColor("_EmissionColor",new Color(.13f,.12f,.10f,1));
                var materials = new[]{finish};
                var markets = new GameObject(rootName).transform;
                markets.SetParent(map,false);
                var plinths = new GameObject(Plinths).transform;
                plinths.SetParent(map,false);
                var slab = MarketFootprint();
                foreach (string name in Names)
                {
                    var owner = new GameObject(TridentBuildings.Marker+"Eastport_"+name).transform;
                    owner.SetParent(markets,false);
                    owner.localPosition = new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                    owner.localRotation = Quaternion.Euler(0,input.ReadSingle(),0);
                    var levels = new LOD[2];
                    for (int i=0; i<levels.Length; i++)
                    {
                        var child = new GameObject(i==0 ? "Market architecture and wares" : "Market roofscape");
                        child.transform.SetParent(owner,false);
                        var renderer = new SceneryGeometry(input,1).Render(child,materials);
                        if (i==1) renderer.shadowCastingMode = ShadowCastingMode.Off;
                        child.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                        levels[i] = new LOD(i==0 ? .095f : .006f,new Renderer[]{renderer});
                    }
                    var group = owner.gameObject.AddComponent<LODGroup>();
                    group.SetLODs(levels);
                    group.RecalculateBounds();
                    var shell = new SceneryGeometry(input,1);
                    hulls.Add(owner,new BuildingHull {Vertices=shell.Points.ToArray(),Indices=shell.Triangles[0].ToArray(),ReplacesAuthoredBoxes=true});
                    var mask = new GameObject(name+" terrace footprint");
                    mask.transform.SetParent(plinths,false);
                    mask.transform.localPosition = owner.localPosition;
                    mask.transform.localRotation = owner.localRotation;
                    mask.AddComponent<MeshFilter>().sharedMesh = slab;
                    mask.AddComponent<MeshRenderer>().enabled = false;
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Trailing Eastport market geometry");
            }
            Debug.Log("[Trident Reach] Eastport Produce Exchange, Flower Court and Potters' Yard fitted to the three market terraces.");
        }

        private static Mesh MarketFootprint()
        {
            // The existing C3 terrace has chamfered corners and its stone foundation spans this octagon.
            var mesh = new Mesh {name="Eastport civic terrace grass mask"};
            mesh.vertices = new[]{new Vector3(-37,0,-23),new Vector3(37,0,-23),new Vector3(39,0,-21),
                new Vector3(39,0,21),new Vector3(37,0,23),new Vector3(-37,0,23),new Vector3(-39,0,21),new Vector3(-39,0,-21)};
            mesh.triangles = new[]{0,2,1,0,3,2,0,4,3,0,5,4,0,6,5,0,7,6};
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    [HarmonyPatch]
    internal static class EastportMarketGrass
    {
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:BlockGrass");

        private static void Postfix(TerrainHeightMap __0, Transform __1)
        {
            var plinths = __1.Find(EastportMarkets.Plinths);
            if (!plinths) return;
            foreach (var mr in plinths.GetComponentsInChildren<MeshRenderer>(true))
                __0.RegisterObject(new TerrainHeightMap.RenderFilter(mr,TerrainHeightMap.SubmeshFilter.All,TerrainHeightMap.EntryType.Blocker));
        }
    }
}
