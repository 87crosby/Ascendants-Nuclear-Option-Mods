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
    [HarmonyPatch]
    internal static class IslandAirfields
    {
        private const string Group="Trident_IslandAirfields";

        private static MethodBase TargetMethod()=>AccessTools.Method("CustomMaps.MapFixups:BlockGrass");

        private static void Postfix(TerrainHeightMap __0,Transform __1)
        {
            var extra=__1.Find(Group);
            if(!extra) return;
            int count=0;
            // Match the actual triangle coverage of old and new hardstand,
            // preserving the open grass between separate areas of pavement.
            for(int n=1;n<=6;n++)
            {
                var site=__1.Find("F"+n+" O"+n+" Airfield_OriginalAirportPrecinct");
                if(!site) continue;
                foreach(var surface in site.GetComponentsInChildren<MeshRenderer>(true))
                    if(surface.name.StartsWith("TridentAirport_",StringComparison.Ordinal)
                        && surface.name.Contains("_paving_"))
                    {
                        __0.RegisterObject(new TerrainHeightMap.RenderFilter(surface,
                            TerrainHeightMap.SubmeshFilter.All,TerrainHeightMap.EntryType.Blocker));
                        count++;
                    }
            }
            foreach(var surface in extra.GetComponentsInChildren<MeshRenderer>(true))
                if(surface.name=="Near details")
                {
                    __0.RegisterObject(new TerrainHeightMap.RenderFilter(surface,
                        TerrainHeightMap.SubmeshFilter.All,TerrainHeightMap.EntryType.Blocker));
                    count++;
                }
            Debug.Log("[Trident Reach] Registered "+count+" outer airfield grass exclusions.");
        }

        private static string Label(BinaryReader reader)
        {
            return Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
        }

        internal static void Build(Transform map,Dictionary<Transform,BuildingHull> hulls)
        {
            if (map.Find(Group)) return;
            // Do not register any owners with the early pre-mountain bundles.
            for(int i=1;i<=6;i++)
            {
                var precinct=map.Find("F"+i+" O"+i+" Airfield_OriginalAirportPrecinct");
                string required=(i==1 || i==3) ? "Squadron_flight_operations" : "Outer_operations";
                if(!precinct || !precinct.Find(TridentBuildings.Marker+required)) return;
            }
            using (var stream=typeof(IslandAirfields).Assembly.GetManifestResourceStream("TridentReach.IslandAirfields"))
            using (var data=new BinaryReader(stream))
            {
                if(Encoding.ASCII.GetString(data.ReadBytes(8))!="TRPORT01")
                    throw new InvalidDataException("Island airfield artwork format mismatch");
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if(!shader || !shader.isSupported) throw new InvalidOperationException("Missing island architecture shader");
                var paint=SceneryGeometry.ReadFinish(data,shader,"Island timber, roofing, glass and painted steel",true);
                var glow=SceneryGeometry.ReadLighting(data,"Island arrivals signs and clerestories");
                paint.GetTexture("_BaseMap").mipMapBias=-.52f;
                glow.mipMapBias=-.52f;
                paint.SetTexture("_EmissionMap",glow);
                paint.SetColor("_EmissionColor",new Color(.47f,.45f,.40f,1));
                paint.EnableKeyword("_EMISSION");
                // Existing owners stay in place and keep their own buildings and network
                // identities. Append just the four new pavilions to an independent parent.
                var extra=new GameObject(Group).transform;
                extra.SetParent(map,false);
                int replaced=0,added=0;
                for(int i=0;i<6;i++)
                {
                    var site=map.Find(Label(data));
                    if(!site) throw new InvalidDataException("Unrecognized outer airfield pivot");
                    int n=data.ReadByte();
                    for(int j=0;j<n;j++)
                    {
                        string item=Label(data);
                        var p=new Vector3(data.ReadSingle(),0f,data.ReadSingle());
                        int kind=data.ReadByte();
                        Transform owner;
                        if(kind==0)
                        {
                            owner=site.Find(TridentBuildings.Marker+item);
                            if(!owner || (owner.localPosition-p).sqrMagnitude>.04f)
                                throw new InvalidDataException("Missing or shifted outer precinct building "+item);
                            foreach(var old in owner.GetComponentsInChildren<MeshRenderer>(true))
                            {
                                old.forceRenderingOff=true;
                                old.gameObject.SetActive(false);
                            }
                            replaced++;
                        }
                        else
                        {
                            owner=new GameObject(kind==1 ? TridentBuildings.Marker+item : site.name+" "+item).transform;
                            owner.SetParent(extra,false);
                            owner.localPosition=site.localPosition+p;
                            if(kind==1) added++;
                        }
                        var detail=new GameObject("Island architecture").transform;
                        detail.SetParent(owner,false);
                        var levels=new LOD[2];
                        for(int k=0;k<2;k++)
                        {
                            var surface=new GameObject(k==0 ? "Near details" : "Approach silhouette");
                            surface.transform.SetParent(detail,false);
                            var mesh=HarborLife.ReadMesh(data,item+" LOD "+k);
                            surface.AddComponent<MeshFilter>().sharedMesh=mesh;
                            var renderer=surface.AddComponent<MeshRenderer>();
                            renderer.sharedMaterial=paint;
                            if(k==1) renderer.shadowCastingMode=ShadowCastingMode.Off;
                            mesh.UploadMeshData(true);
                            levels[k]=new LOD(k==0 ? .118f : .0035f,new Renderer[]{renderer});
                        }
                        var lod=detail.gameObject.AddComponent<LODGroup>();
                        lod.SetLODs(levels);
                        lod.RecalculateBounds();
                        if(kind==2) continue;
                        var solid=HarborLife.ReadMesh(data,item+" contact surface");
                        hulls.Add(owner,new BuildingHull { Vertices=solid.vertices, Indices=solid.triangles,
                            ReplacesAuthoredBoxes=true });
                        UnityEngine.Object.Destroy(solid);
                    }
                }
                if(stream.Position!=stream.Length || replaced!=22 || added!=4)
                    throw new InvalidDataException("Island airfield ownership mismatch");
                Debug.Log("[Trident Reach] Refitted 22 island airfield buildings and added 4 local passenger pavilions across 6 fields.");
            }
        }
    }
}
