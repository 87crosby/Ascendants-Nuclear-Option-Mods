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
    internal static class FarmLandscape
    {
        internal const string Root = "Trident_FarmLandscape";
        private const float Cell = 170f;

        private sealed class Model
        {
            internal string Name;
            internal Vector3 ColliderCenter, ColliderSize;
            internal Mesh[] Meshes;
            internal BuildingHull Hull;
        }

        private struct Placement
        {
            internal Model Model;
            internal Vector3 Position, Scale;
            internal Quaternion Rotation;
        }

        private static string ReadString(BinaryReader input) => Encoding.UTF8.GetString(input.ReadBytes(input.ReadUInt16()));
        private static Vector3 ReadVector(BinaryReader input) => new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());

        private static Transform Node(Transform parent, string name)
        {
            var node = new GameObject(name).transform;
            node.SetParent(parent, false);
            return node;
        }

        private static Material ReadMaterial(BinaryReader input)
        {
            var pixels = input.ReadBytes(input.ReadInt32());
            var atlas = new Texture2D(1024, 512, TextureFormat.RGBA32, true, false)
            {
                name = "Trident farm finishes", wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear, anisoLevel = 4
            };
            atlas.LoadRawTextureData(pixels);
            atlas.Apply(false, true);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) throw new InvalidDataException("Missing Trident farm Lit shader");
            var material = new Material(shader) { name = "Trident rural landscape" };
            material.SetTexture("_BaseMap", atlas);
            material.renderQueue = (int)RenderQueue.AlphaTest;
            material.SetOverrideTag("RenderType", "TransparentCutout");
            material.SetFloat("_AlphaClip", 1f);
            material.SetFloat("_Cutoff", .44f);
            material.EnableKeyword("_ALPHATEST_ON");
            material.SetColor("_BaseColor", new Color(.55f, .55f, .55f, 1f));
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", .11f);
            material.SetFloat("_SpecularHighlights", 0f);
            material.SetFloat("_EnvironmentReflections", 0f);
            material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            return material;
        }

        private static Mesh ReadMesh(BinaryReader input, string name)
        {
            int count = input.ReadInt32();
            var positions = new Vector3[count];
            var normals = new Vector3[count];
            var uvs = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                positions[i] = ReadVector(input);
                normals[i] = ReadVector(input);
                uvs[i] = new Vector2(input.ReadSingle(), input.ReadSingle());
            }
            var indices = new int[input.ReadInt32()];
            for (int i = 0; i < indices.Length; i++) indices[i] = input.ReadUInt16();
            var mesh = new Mesh { name = name, vertices = positions, normals = normals, uv = uvs, triangles = indices };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Placement ReadPlacement(BinaryReader input, Model[] models)
        {
            return new Placement {
                Model = models[input.ReadUInt16()], Position = ReadVector(input),
                Rotation = Quaternion.Euler(0f, input.ReadSingle(), 0f), Scale = ReadVector(input)
            };
        }

        private static MeshRenderer Render(Transform node, Mesh mesh, Material material, bool shadows)
        {
            node.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = node.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            return renderer;
        }

        private static void Levels(Transform node, Mesh[] meshes, Material material, float near, float far)
        {
            var nearRenderer = Render(Node(node, "Detail"), meshes[0], material, true);
            var farRenderer = Render(Node(node, "Distance"), meshes[1], material, false);
            var lod = node.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(near, new Renderer[] { nearRenderer }), new LOD(far, new Renderer[] { farRenderer }) });
            lod.RecalculateBounds();
        }

        private static void Building(Transform yard, Placement p, Material material, int index,
                                     Dictionary<Transform,BuildingHull> hulls)
        {
            // Registration moves this whole hierarchy to the native MapBuildingSet. The donor
            // uses the collider in this building's own frame to size and place its debris.
            var root = Node(yard, TridentBuildings.Marker + "Farm_" + index + "_" + p.Model.Name);
            root.localPosition = p.Position;
            root.localRotation = p.Rotation;
            root.localScale = p.Scale;
            var collider = root.gameObject.AddComponent<BoxCollider>();
            collider.center = p.Model.ColliderCenter;
            collider.size = p.Model.ColliderSize;
            if (p.Model.Hull != null) hulls.Add(root, p.Model.Hull);
            Levels(root, p.Model.Meshes, material, .052f, .0025f);
        }

        private static void FieldBatch(Transform yard, Vector2Int key, List<Placement> placements, Material material)
        {
            var origin = new Vector3((key.x + .5f) * Cell, 0f, (key.y + .5f) * Cell);
            var group = Node(yard, "FieldMargin_" + key.x + "_" + key.y);
            group.localPosition = origin;
            var meshes = new Mesh[2];
            var combine = new CombineInstance[placements.Count];
            for (int level = 0; level < 2; level++)
            {
                int vertices = 0;
                for (int i = 0; i < placements.Count; i++)
                {
                    var p = placements[i];
                    combine[i] = new CombineInstance { mesh = p.Model.Meshes[level],
                        transform = Matrix4x4.TRS(p.Position - origin, p.Rotation, p.Scale) };
                    vertices += combine[i].mesh.vertexCount;
                }
                var batch = new Mesh { name = group.name + "_LOD" + level,
                    indexFormat = vertices > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                batch.CombineMeshes(combine, true, true);
                meshes[level] = batch;
            }
            Levels(group, meshes, material, .14f, .009f);
            SceneryResidency.Register(group,true);
        }

        internal static void Build(Transform parent, Dictionary<Transform,BuildingHull> hulls)
        {
            if (parent.Find(Root)) return;
            int buildings = 0, objects = 0, batches = 0;
            using (var resource = typeof(FarmLandscape).Assembly.GetManifestResourceStream("TridentReach.FarmLandscape"))
            using (var input = new BinaryReader(resource))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8)) != "TRFARM01")
                    throw new InvalidDataException("Invalid Trident Reach farm data");
                var material = ReadMaterial(input);
                var models = new Model[input.ReadInt32()];
                for (int i = 0; i < models.Length; i++)
                {
                    var m = new Model { Name = ReadString(input), ColliderCenter = ReadVector(input), ColliderSize = ReadVector(input) };
                    m.Meshes = new[] { ReadMesh(input, m.Name + "_LOD0"), ReadMesh(input, m.Name + "_LOD1") };
                    if (m.Name == "granary" || m.Name == "fruit_barn" || m.Name == "dairy_barn")
                    {
                        // The structural LOD preserves the open loading canopy, grain-bin
                        // alley and free-stall bays. Use it for these irregular roofs.
                        m.Hull = new BuildingHull { Vertices = m.Meshes[1].vertices,
                            Indices = m.Meshes[1].triangles, ReplacesAuthoredBoxes = true };
                    }
                    models[i] = m;
                }
                var group = Node(parent, Root);
                int count = input.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    var yard = Node(group, "Farm_" + ReadString(input).Replace(' ', '_'));
                    yard.localPosition = new Vector3(input.ReadSingle(), 0f, input.ReadSingle());
                    int number = input.ReadInt32();
                    for (int j = 0; j < number; j++) Building(yard, ReadPlacement(input, models), material, j, hulls);
                    buildings += number;
                    number = input.ReadInt32();
                    var cells = new Dictionary<Vector2Int, List<Placement>>();
                    for (int j = 0; j < number; j++)
                    {
                        var p = ReadPlacement(input, models);
                        var key = new Vector2Int(Mathf.FloorToInt(p.Position.x / Cell), Mathf.FloorToInt(p.Position.z / Cell));
                        if (!cells.TryGetValue(key, out var bucket)) cells.Add(key, bucket = new List<Placement>());
                        bucket.Add(p);
                    }
                    foreach (var entry in cells) FieldBatch(yard, entry.Key, entry.Value, material);
                    batches += cells.Count;
                    objects += number;
                    var pavement = ReadMesh(input, "Trident farm gravel");
                    pavement.UploadMeshData(true);
                    var gravel = Node(yard, "Yard_gravel");
                    var renderer = Render(gravel, pavement, material, false);
                    var lod = gravel.gameObject.AddComponent<LODGroup>();
                    lod.SetLODs(new[] { new LOD(.007f, new Renderer[] { renderer }) });
                    lod.RecalculateBounds();
                }
                if (input.BaseStream.Position != input.BaseStream.Length) throw new InvalidDataException("Unexpected trailing farm data");
                foreach (var m in models) foreach (var mesh in m.Meshes) mesh.UploadMeshData(true);
                Debug.Log("[Trident Reach] Rural landscape: " + count + " farmyards, " + buildings + " native buildings, "
                          + objects + " outdoor instances across " + batches + " field batches.");
            }
        }
    }

    [HarmonyPatch]
    internal static class FarmYardGrass
    {
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:BlockGrass");

        private static void Postfix(TerrainHeightMap __0, Transform __1)
        {
            var farms = __1.Find(FarmLandscape.Root);
            if (!farms) return;
            int registered = 0;
            foreach (Transform yard in farms)
            {
                var gravel = yard.Find("Yard_gravel");
                if (!gravel) continue;
                var renderer = gravel.GetComponent<MeshRenderer>();
                __0.RegisterObject(new TerrainHeightMap.RenderFilter(renderer, TerrainHeightMap.SubmeshFilter.All,
                    TerrainHeightMap.EntryType.Blocker));
                registered++;
            }
            Debug.Log("[Trident Reach] Registered rural yard grass exclusions: " + registered + ".");
        }
    }
}
