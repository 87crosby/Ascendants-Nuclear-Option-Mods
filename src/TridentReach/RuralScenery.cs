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
    internal static class RuralScenery
    {
        internal const string Root = "Trident_RuralScenery";
        internal const string Surface = "Crop cover";

        private static Mesh ReadMesh(BinaryReader reader,string name)
        {
            int count=reader.ReadInt32();
            if (count<3 || count>65535) throw new InvalidDataException("Bad rural vertices");
            var positions=new Vector3[count];
            var normals=new Vector3[count];
            var uv=new Vector2[count];
            for (int i=0;i<count;i++)
            {
                positions[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                normals[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                uv[i]=new Vector2(reader.ReadSingle(),reader.ReadSingle());
            }
            int length=reader.ReadInt32();
            if (length<=0 || length%3!=0 || length>500000) throw new InvalidDataException("Bad rural indices");
            var elements=new int[length];
            for (int j=0; j<length; j++) elements[j]=reader.ReadUInt16();
            var mesh=new Mesh { name=name,vertices=positions,normals=normals,uv=uv,triangles=elements };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Transform Child(Transform parent,string name)
        {
            var part=new GameObject(name).transform;
            part.SetParent(parent,false);
            return part;
        }

        private static MeshRenderer Show(Transform node,Mesh mesh,Material finish,bool cast)
        {
            node.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=node.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=finish;
            renderer.shadowCastingMode=cast ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows=true;
            mesh.UploadMeshData(true);
            return renderer;
        }

        private static void Parcel(BinaryReader reader,Transform root,Material[] palette)
        {
            string name=Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
            var patch=Child(root,name);
            patch.localPosition=new Vector3(reader.ReadSingle(),0f,reader.ReadSingle());
            int style=reader.ReadByte();
            // The cover uses the same triangle split as native ground. Keep its LOD separate
            // from the harvest group so a small bale stack need not draw at cruise altitude.
            var soil=Child(patch,Surface);
            var renderer=Show(soil,ReadMesh(reader,Surface),palette[style],false);
            var ground=soil.gameObject.AddComponent<LODGroup>();
            ground.SetLODs(new[] {new LOD(.017f,new Renderer[]{renderer})});
            ground.RecalculateBounds();
            if (!reader.ReadBoolean()) return;
            var crop=Child(patch,"Field work");
            var detail=Show(Child(crop,"Detail"),ReadMesh(reader,name+" near"),palette[12],true);
            var distance=Show(Child(crop,"Approach"),ReadMesh(reader,name+" far"),palette[12],false);
            var lod=crop.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(style==7?.21f:.082f,new Renderer[]{detail}),
                                new LOD(style==7?.022f:.008f,new Renderer[]{distance}) });
            lod.RecalculateBounds();
        }

        internal static void Build(Transform parent,Dictionary<Transform,BuildingHull> hulls)
        {
            if (parent.Find(Root)) return;
            using (var stream=typeof(RuralScenery).Assembly.GetManifestResourceStream("TridentReach.RuralScenery"))
            using (var reader=new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(8))!="TRRURAL1" || reader.ReadInt32()!=13)
                    throw new InvalidDataException("Invalid Trident rural parcel data.");
                var shader=Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("URP Lit required for Trident crops.");
                var palette=new Material[13];
                for (int i=0;i<palette.Length;i++)
                    palette[i]=SceneryGeometry.ReadFinish(reader,shader,"Trident crop finish "+i,true,true);
                var root=Child(parent,Root);
                int count=reader.ReadInt32();
                for (int i=0;i<count;i++) Parcel(reader,root,palette);
                if (stream.Position!=stream.Length) throw new InvalidDataException("Unexpected trailing crop geometry.");
                Debug.Log("[Trident Reach] Cultivated "+count+" fields across 20 tracts and 6 vineyards.");
            }
        }
    }

    [HarmonyPatch]
    internal static class CultivatedGrass
    {
        private static MethodBase TargetMethod()=>AccessTools.Method("CustomMaps.MapFixups:BlockGrass");
        private static void Postfix(TerrainHeightMap __0,Transform __1)
        {
            var group=__1.Find(RuralScenery.Root);
            if (!group) return;
            int count=0;
            foreach (Transform patch in group)
            {
                var ground=patch.Find(RuralScenery.Surface);
                __0.RegisterObject(new TerrainHeightMap.RenderFilter(ground.GetComponent<MeshRenderer>(),
                    TerrainHeightMap.SubmeshFilter.All,TerrainHeightMap.EntryType.Blocker));
                count++;
            }
            Debug.Log("[Trident Reach] Registered cultivated grass exclusions across "+count+" fields.");
        }
    }
}
