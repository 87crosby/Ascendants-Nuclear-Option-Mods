using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using CustomMaps;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace TridentReach.Runtime
{
    // Game 0.35 draws a map as tiles. Each tile has its own earth colour, relief, shade, plant and rock maps,
    // and its mesh runs from 0 to 1 across that tile. The loader gives a custom map one tile for everything,
    // flat and unshaded. This gives every land tile of Trident Reach its own set, the way Inland is drawn.
    // Terrain shape, colliders and the map bundle stay as they are.
    [HarmonyPatch]
    internal static class GroundCover
    {
        private const float World = 240640f, MeshTile = 5120f, TileSize = 20480f, Rim = 40f, Span = TileSize + 2f * Rim;
        // Metres per repeat. Heartland and Inland use 803, 62 and 1024 m. These divide the 5,120 m mesh tile
        // evenly, so the pattern carries on from one ground tile to the next.
        private const float Macro = MeshTile / 6f, Micro = MeshTile / 82f, Breakup = MeshTile / 5f;
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:Prepare");

        private static void Postfix(object __0, MapSettings __result)
        {
            if (!__result) return;
            var manifest = (MapManifest)AccessTools.Field(__0.GetType(), "Manifest").GetValue(__0);
            if (manifest.MapId != "tridentreach") return;
            var clock = Stopwatch.StartNew();
            var parts = new List<MeshRenderer>();
            Material shared = null;
            foreach (var part in __result.GetComponentsInChildren<MeshRenderer>(true))
            {
                // Only the loader's own copy for this map; the shipped materials are shared with the stock maps.
                var ground = part.sharedMaterials.FirstOrDefault(m => m && m.name.EndsWith("__tridentreach") && m.HasProperty("_macro_scale"));
                if (!ground) continue;
                shared = ground;
                parts.Add(part);
            }
            if (!shared) { Debug.LogWarning("[Trident Reach] The map has no ground material to work on."); return; }

            // The sea floor stays one tile. Its repeats must cover the whole map, and an offset of zero puts
            // scorch marks where the explosions were.
            Repeat(shared, World);
            shared.SetVector("_offset", Vector4.zero);
            try { Tile(__result, parts, shared, clock); }
            catch (Exception e) { Debug.LogError("[Trident Reach] Ground tiles were not applied: " + e); }
        }

        private static void Repeat(Material ground, float width)
        {
            ground.SetVector("_macro_scale", new Vector4(width / Macro, width / Macro));
            ground.SetVector("_micro_scale", new Vector4(width / Micro, width / Micro));
            ground.SetFloat("_breakup_scale", width / Breakup);
        }

        private static void Tile(MapSettings map, List<MeshRenderer> parts, Material shared, Stopwatch clock)
        {
            Dictionary<string, Texture2D> art;
            string plan;
            using (var stream = typeof(GroundCover).Assembly.GetManifestResourceStream("TridentReach.GroundTiles"))
            {
                var bundle = AssetBundle.LoadFromStream(stream);
                if (!bundle) throw new InvalidOperationException("the ground textures could not be read");
                art = bundle.LoadAllAssets<Texture2D>().ToDictionary(t => t.name);
                plan = bundle.LoadAllAssets<TextAsset>().Single().text;
                bundle.Unload(false);
            }
            long read = clock.ElapsedMilliseconds;

            var owner = new Dictionary<int, int>();
            var corners = new List<Vector2>();
            var grounds = new List<Material>();
            foreach (var line in plan.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
            {
                // west edge, south edge, then the mesh tiles as column.row counted from the south-west
                var cells = line.Split(' ');
                int k = grounds.Count;
                var corner = new Vector2(float.Parse(cells[0], CultureInfo.InvariantCulture) - Rim, float.Parse(cells[1], CultureInfo.InvariantCulture) - Rim);
                foreach (var cell in cells.Skip(2)) { var at = cell.Split('.'); owner[int.Parse(at[0]) * 100 + int.Parse(at[1])] = k; }
                var ground = new Material(shared) { name = "Trident_ground_" + k + "__tridentreach" };
                string id = "_" + k.ToString("00");
                ground.SetTexture("_tile_basecolor", art["tr_base" + id]);
                ground.SetTexture("_tile_normal", art["tr_n" + id]);
                ground.SetTexture("_tile_ao", art["tr_ao" + id]);
                ground.SetTexture("_layer1_splat", art["tr_veg" + id]);
                ground.SetTexture("_rocky_splat", art["tr_rocky" + id]);
                ground.SetTexture("_grass_splat", art["tr_grass" + id]);
                ground.SetTexture("_veg_color", art["tr_vegcolor"]);
                ground.SetColor("_shrub_tint", new Color(.86f, .86f, .82f));
                ground.SetColor("_rock_tint", new Color(.40f, .37f, .34f));
                ground.SetFloat("_breakup_intensity", .9f);
                Repeat(ground, Span);
                ground.SetFloat("_divisions", Span / World);
                ground.SetVector("_offset", new Vector4((corner.x + World / 2f) / World, (corner.y + World / 2f) / World));
                corners.Add(corner);
                grounds.Add(ground);
            }

            var done = new Dictionary<Mesh, int>();
            var uv = new List<Vector2>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            int land = 0;
            foreach (var part in parts)
            {
                var mesh = part.GetComponent<MeshFilter>()?.sharedMesh;
                if (!mesh) continue;
                if (!done.TryGetValue(mesh, out int k))
                {
                    mesh.GetUVs(0, uv);
                    float left = float.MaxValue, right = float.MinValue, low = float.MaxValue, high = float.MinValue;
                    foreach (var p in uv) { left = Mathf.Min(left, p.x); right = Mathf.Max(right, p.x); low = Mathf.Min(low, p.y); high = Mathf.Max(high, p.y); }
                    int column = Mathf.FloorToInt((left + right) / 2f * World / MeshTile), row = Mathf.FloorToInt((low + high) / 2f * World / MeshTile);
                    if (!owner.TryGetValue(column * 100 + row, out k)) k = -1;
                    done[mesh] = k;
                    if (k >= 0)
                    {
                        var corner = corners[k] + new Vector2(World / 2f, World / 2f);
                        for (int i = 0; i < uv.Count; i++) uv[i] = (uv[i] * World - corner) / Span;
                        mesh.SetUVs(0, uv);
                        // The relief map is drawn with east to the right and north up; some meshes were built with other tangents.
                        mesh.GetNormals(normals);
                        tangents.Clear();
                        foreach (var n in normals)
                        {
                            var east = (Vector3.right - n * n.x).normalized;
                            tangents.Add(new Vector4(east.x, east.y, east.z, -1f));
                        }
                        mesh.SetTangents(tangents);
                    }
                }
                if (k < 0) continue;
                part.sharedMaterials = part.sharedMaterials.Select(m => m == shared ? grounds[k] : m).ToArray();
                land++;
            }
            map.TerrainColorMap = art["tr_tint"];
            Debug.Log($"[Trident Reach] Ground: {grounds.Count} tiles on {land} land meshes, textures read in {read} ms, ready after {clock.ElapsedMilliseconds} ms.");
        }
    }
}
