using System;
using System.IO;
using System.Reflection;
using System.Text;
using CustomMaps;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    [HarmonyPatch]
    internal static class UplandGeology
    {
        private const string GroupName = "Trident Upland Geology";
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:Prepare");

        private static void Postfix(object __0, MapSettings __result)
        {
            if (!__result || __result.transform.Find(GroupName)) return;
            var manifest = (MapManifest)AccessTools.Field(__0.GetType(), "Manifest").GetValue(__0);
            if (manifest.MapId != "tridentreach") return;

            using (var stream = typeof(UplandGeology).Assembly.GetManifestResourceStream("TridentReach.UplandGeology"))
            using (var input = new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8)) != "TRUPLD1\0")
                    throw new InvalidDataException("Unknown upland geology file.");
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Upland rock needs URP Lit.");
                int count = input.ReadInt32();
                var root = new GameObject(GroupName).transform;
                root.SetParent(__result.transform, false);
                // Sampled from the adjacent sunlit terrain at each formation.
                float[] rockTints = {.78f, .49f, .51f};
                if (count != rockTints.Length) throw new InvalidDataException("Unknown upland formation count.");
                for (int i = 0; i < count; i++) ReadSite(input, root, shader, rockTints[i]);
                if (stream.Position != stream.Length) throw new InvalidDataException("Unread upland geology.");
                Debug.Log("[Trident Reach] Placed " + count + " upland rock formations.");
            }
        }

        private static void ReadSite(BinaryReader input, Transform parent, Shader shader, float rockTint)
        {
            string name = Encoding.ASCII.GetString(input.ReadBytes(input.ReadByte()));
            var site = new GameObject(name);
            site.transform.SetParent(parent, false);
            site.transform.localPosition = new Vector3(input.ReadSingle(), 0f, input.ReadSingle());
            site.transform.localRotation = Quaternion.Euler(0f, input.ReadSingle(), 0f);
            site.layer = PhysicsLayers.Statics;
            var materials = new Material[3];
            string[] finishes = {" fractured stone", " weathered crown", " scree"};
            for (int i = 0; i < materials.Length; i++)
            {
                var material = SceneryGeometry.ReadFinish(input, shader, name + finishes[i], false);
                float exposure = i == 2 ? rockTint * 1.09f : rockTint;
                material.SetColor("_BaseColor", new Color(exposure, exposure, exposure, 1f));
                materials[i] = material;
            }
            var levels = new LOD[2];
            for (int level = 0; level < levels.Length; level++)
            {
                var mesh = CoastalFormations.ReadMesh(input, name + " LOD" + level);
                var surface = new GameObject(mesh.name);
                surface.transform.SetParent(site.transform, false);
                surface.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = surface.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = materials;
                renderer.shadowCastingMode = level == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                levels[level] = new LOD(level == 0 ? .14f : .008f, new Renderer[] { renderer });
                if (level == 0) site.AddComponent<MeshCollider>().sharedMesh = mesh;
                else mesh.UploadMeshData(true);
            }
            var lod = site.AddComponent<LODGroup>();
            lod.SetLODs(levels);
            lod.RecalculateBounds();
        }
    }
}
