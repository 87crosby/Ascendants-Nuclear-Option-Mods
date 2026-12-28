using System;
using System.Collections.Generic;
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
    internal static class HarborLife
    {
        private const string GroupName = "Trident_HarborLife";
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:Prepare");

        private static void Postfix(object __0, MapSettings __result)
        {
            if (!__result || __result.transform.Find(GroupName)) return;
            var manifest = (MapManifest)AccessTools.Field(__0.GetType(), "Manifest").GetValue(__0);
            if (manifest.MapId != "tridentreach" || !__result.transform.Find("Trident_OriginalCitySkylines")) return;

            using (var stream = typeof(HarborLife).Assembly.GetManifestResourceStream("TridentReach.HarborLife"))
            using (var reader = new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "TRHBR02\0")
                    throw new InvalidDataException("Unrecognized Trident harbor mesh file.");
                int count = reader.ReadInt32();
                var root = new GameObject(GroupName).transform;
                root.SetParent(__result.transform, false);
                var surfaces = new List<MeshRenderer>(count * 2);
                for (int i = 0; i < count; i++) ReadSite(reader, root, surfaces);
                var material = ReadMaterial(reader);
                if (stream.Position != stream.Length) throw new InvalidDataException("Unread waterfront art.");
                foreach (var renderer in surfaces) renderer.sharedMaterial = material;
                Debug.Log("[Trident Reach] Harbor life placed at " + count + " island ports.");
            }
        }

        internal static Material ReadMaterial(BinaryReader reader)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("Trident harbor art needs the game's URP Lit shader.");
            var atlas = new Texture2D(512, 512, TextureFormat.RGB24, true)
            {
                name = "Trident harbor timber, steel, marine paint and glazing",
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4
            };
            atlas.LoadRawTextureData(reader.ReadBytes(1048575)); // RGB24 mip chain from 512 square through 1.
            atlas.Apply(false, true);
            var material = new Material(shader) { name = "Trident working waterfront" };
            material.SetTexture("_BaseMap", atlas);
            material.SetColor("_BaseColor", new Color(.55f, .55f, .55f, 1f));
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", .14f);
            material.SetFloat("_SpecularHighlights", 0f);
            material.SetFloat("_EnvironmentReflections", 0f);
            material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            return material;
        }

        private static void ReadSite(BinaryReader reader, Transform parent, List<MeshRenderer> surfaces)
        {
            string name = Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
            float x = reader.ReadSingle(), z = reader.ReadSingle(), yaw = reader.ReadSingle();
            var site = new GameObject(name);
            site.transform.SetParent(parent, false);
            site.transform.localPosition = new Vector3(x, 0, z);
            site.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            ReadLevels(reader, site, surfaces, .12f, .008f);
            if (reader.ReadByte() == 0) return;

            var vessel = new GameObject(Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte())));
            vessel.transform.SetParent(site.transform, false);
            vessel.transform.localPosition = new Vector3(reader.ReadSingle(), 0, reader.ReadSingle());
            vessel.transform.localRotation = Quaternion.Euler(0, reader.ReadSingle(), 0);
            ReadLevels(reader, vessel, surfaces, .063f, .0033f);
            vessel.layer = PhysicsLayers.Statics;
            var shape = ReadMesh(reader, vessel.name + " solid surfaces");
            vessel.AddComponent<MeshCollider>().sharedMesh = shape;
        }

        private static void ReadLevels(BinaryReader reader, GameObject owner, List<MeshRenderer> surfaces, float near, float far)
        {
            var levels = new LOD[2];
            for (int i = 0; i < levels.Length; i++)
            {
                var mesh = ReadMesh(reader, owner.name + " LOD" + i);
                mesh.UploadMeshData(true);
                var surface = new GameObject(mesh.name);
                surface.transform.SetParent(owner.transform, false);
                surface.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = surface.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode = i == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                surfaces.Add(renderer);
                levels[i] = new LOD(i == 0 ? near : far, new Renderer[] { renderer });
            }
            var group = owner.AddComponent<LODGroup>();
            group.SetLODs(levels);
            group.RecalculateBounds();
        }

        internal static Mesh ReadMesh(BinaryReader reader, string name)
        {
            int vertexCount = reader.ReadInt32(), indexCount = reader.ReadInt32();
            var vertices = new Vector3[vertexCount];
            var normals = new Vector3[vertexCount];
            var uv = new Vector2[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                vertices[i] = new Vector3(reader.ReadInt16() * .01f, reader.ReadInt16() * .01f, reader.ReadInt16() * .01f);
                normals[i] = new Vector3(reader.ReadSByte() / 126f, reader.ReadSByte() / 126f, reader.ReadSByte() / 126f);
                uv[i] = new Vector2(reader.ReadUInt16() / 65535f, reader.ReadUInt16() / 65535f);
            }
            var indices = new int[indexCount];
            for (int i = 0; i < indexCount; i++) indices[i] = reader.ReadUInt16();
            var mesh = new Mesh { name = name, vertices = vertices, normals = normals, uv = uv };
            mesh.SetTriangles(indices, 0, true);
            return mesh;
        }
    }
}
