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
    internal static class SportsGrounds
    {
        private static readonly string[] Owners = { "Tower_76_C1","Tower_233_C3","Tower_310_C4" };
        private static readonly Vector3[] Sites = {
            new Vector3(-65292.8f,26,-77131.3f),new Vector3(-13340.8f,26,23868.7f),new Vector3(72609.6f,26,67897.8f) };
        private static readonly string[] Stands = { "Grandstand detail","Grandstand approach","Grandstand distant" };
        private static readonly float[] Cutoffs = { .205f,.035f,.0012f };

        internal static void Build(Transform skyline,Dictionary<Transform,BuildingHull> hulls)
        {
            var stadiums=new Transform[Owners.Length];
            for (int i=0; i<Owners.Length; i++)
            {
                stadiums[i]=skyline.Find(Owners[i]);
                if (!stadiums[i] || (stadiums[i].localPosition-Sites[i]).sqrMagnitude>1f ||
                    !stadiums[i].GetComponent<LODGroup>()) return;
            }
            using (var stream=typeof(SportsGrounds).Assembly.GetManifestResourceStream("TridentReach.SportsGrounds"))
            using (var input=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRFIELD2" || input.ReadInt32()!=18)
                    throw new InvalidDataException("Unexpected sports grounds payload");
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Stadiums require URP Lit");
                var palette=new Material[18];
                for (int i=0; i<palette.Length; i++)
                {
                    var mat=SceneryGeometry.ReadFinish(input,shader,"Sports ground finish "+i,i>=12,i>=12 && i<15);
                    if (i>=15)
                    {
                        mat.EnableKeyword("_EMISSION");
                        mat.SetTexture("_EmissionMap",mat.GetTexture("_BaseMap"));
                        mat.SetColor("_EmissionColor",new Color(.29f,.29f,.29f,1));
                    }
                    palette[i]=mat;
                }
                foreach (var stadium in stadiums)
                {
                    var lod=stadium.GetComponent<LODGroup>();
                    foreach (var old in lod.GetLODs())
                        foreach (var renderer in old.renderers)
                            if (renderer && renderer.transform!=stadium) renderer.gameObject.SetActive(false);
                    var levels=new LOD[3];
                    for (int j=0; j<levels.Length; j++)
                    {
                        var geometry=new SceneryGeometry(input,palette.Length);
                        var child=new GameObject(Stands[j]);
                        child.transform.SetParent(stadium,false);
                        var renderer=geometry.Render(child,palette);
                        if (j==2) renderer.shadowCastingMode=ShadowCastingMode.Off;
                        child.GetComponent<MeshFilter>().sharedMesh.UploadMeshData(true);
                        levels[j]=new LOD(Cutoffs[j],new Renderer[]{renderer});
                    }
                    lod.SetLODs(levels);
                    lod.RecalculateBounds();
                    var bowl=new SceneryGeometry(input,1);
                    hulls.Add(stadium,new BuildingHull { Vertices=bowl.Points.ToArray(),
                        Indices=bowl.Triangles[0].ToArray(),ReplacesAuthoredBoxes=true });
                }
                MakeGrassBlockers(skyline.parent,stadiums);
                if (stream.Position!=stream.Length) throw new InvalidDataException("Trailing stadium data");
            }
            Debug.Log("[Trident Reach] Sports grounds fitted at Southwatch, Eastport and Northreach.");
        }

        internal const string Turf = "Trident maintained sports turf";

        private static void MakeGrassBlockers(Transform map,Transform[] stadiums)
        {
            var group=new GameObject(Turf).transform;
            group.SetParent(map,false);
            // A reusable invisible footprint. The native height baker explicitly draws
            // its mesh regardless of the renderer's enabled state.
            var mesh=new Mesh {name="Maintained playing enclosure"};
            mesh.vertices=new[]{new Vector3(-79,0,-56),new Vector3(-79,0,56),
                                new Vector3(79,0,56),new Vector3(79,0,-56)};
            mesh.triangles=new[]{0,1,2,0,2,3};
            mesh.RecalculateBounds();
            foreach (var stadium in stadiums)
            {
                var child=new GameObject(stadium.name+" turf area");
                child.transform.SetParent(group,false);
                child.transform.localPosition=map.InverseTransformPoint(stadium.position);
                child.transform.localRotation=Quaternion.Inverse(map.rotation)*stadium.rotation;
                child.AddComponent<MeshFilter>().sharedMesh=mesh;
                child.AddComponent<MeshRenderer>().enabled=false;
            }
        }
    }

    [HarmonyPatch]
    internal static class StadiumGrass
    {
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:BlockGrass");

        private static void Postfix(TerrainHeightMap __0,Transform __1)
        {
            var ground=__1.Find(SportsGrounds.Turf);
            if (!ground) return;
            foreach(var r in ground.GetComponentsInChildren<MeshRenderer>(true))
                __0.RegisterObject(new TerrainHeightMap.RenderFilter(r,TerrainHeightMap.SubmeshFilter.All,TerrainHeightMap.EntryType.Blocker));
            Debug.Log("[Trident Reach] Registered the three sports ground grass exclusions.");
        }
    }

    [HarmonyPatch(typeof(ScatterLoad),nameof(ScatterLoad.Load))]
    internal static class StadiumTrees
    {
        private struct Replant
        {
            internal int Index;
            internal Vector3 Old,New;
            internal Replant(int index,float x,float z,float nx,float nz)
            { Index=index; Old=new Vector3(x,26,z); New=new Vector3(nx,26,nz); }
        }
        // Existing park trees whose mature crowns intersected the outer seating.
        // Move each within its park, retaining every tree and the native draw order.
        private static readonly Replant[] Positions={
            new Replant(426227,-65347.99f,-77077.15f,-65352.67f,-77060.81f),
            new Replant(426921,-65264.12f,-77197.22f,-65264.24f,-77214.94f),
            new Replant(431258,-13295.453f,23940.92f,-13297.23f,23957.83f),
            new Replant(431452,-13273.296f,23805.785f,-13271.52f,23788.88f)
        };
        private static void Postfix(TextAsset binaryData,int positionCount,GraphicsBuffer targetBuffer)
        {
            if (!binaryData || binaryData.name!="tridentreach_trees" || positionCount!=434234) return;
            var points=binaryData.GetData<Vector3>();
            foreach (var p in Positions)
                if ((points[p.Index]-p.Old).sqrMagnitude>.01f) return;
            foreach (var p in Positions) targetBuffer.SetData(new[]{p.New},0,p.Index,1);
            Debug.Log("[Trident Reach] Replanted four stadium park trees outside the upper stands.");
        }
    }
}
