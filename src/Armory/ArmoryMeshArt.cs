using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace ArmoryRuntime
{
    // A few earlier Core models use a solid accent material for the painted rings.
    // Copy that material locally so a shared aircraft or stock finish is never edited.
    internal static class CorePaint
    {
        internal static void Apply()
        {
            var seen = new HashSet<GameObject>();
            var paints = new Dictionary<Material, Material>();
            foreach (var entry in Encyclopedia.WeaponLookup)
            {
                string key = entry.Key;
                if (!key.StartsWith("MR35_", StringComparison.Ordinal) && !key.StartsWith("SU35_", StringComparison.Ordinal) &&
                    !key.StartsWith("STU53_", StringComparison.Ordinal) && !key.StartsWith("MIG31BM_", StringComparison.Ordinal)) continue;
                var row = entry.Value;
                if (!row || !row.info || !row.info.weaponPrefab || !row.info.weaponPrefab.GetComponent<Missile>()) continue;
                Paint(row.prefab);
                Paint(row.info.weaponPrefab);
            }

            void Paint(GameObject root)
            {
                if (!root || !seen.Add(root)) return;
                foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var slots = renderer.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < slots.Length; i++)
                    {
                        var original = slots[i];
                        if (!original) continue;
                        string name = original.name;
                        if (name != "MR35 missile _ muted yellow" && name != "SU35 missile _ muted yellow" &&
                            !name.EndsWith("_missile___muted_yellow", StringComparison.Ordinal)) continue;
                        if (!paints.TryGetValue(original, out var paint))
                        {
                            paint = new Material(original) { name = "Armory_warm_grey" };
                            var grey = new Color(.46f, .435f, .37f, 1f);
                            if (paint.HasProperty("_BaseColor")) paint.SetColor("_BaseColor", grey);
                            if (paint.HasProperty("_Color")) paint.SetColor("_Color", grey);
                            paints.Add(original, paint);
                        }
                        slots[i] = paint;
                        changed = true;
                    }
                    if (changed) renderer.sharedMaterials = slots;
                }
            }
        }
    }

    // Unified embedded mesh loader for Armory East (27 models, 1D palette),
    // Armory West (16 models, 1D palette), and Armory North (10 models, 2D tint-row palette).
    internal sealed class EastMeshArt
    {
        readonly Mesh mesh, stowed;     // in flight, on a rack
        readonly DetailArt detail;
        readonly Material finish;
        readonly string key;
        readonly string prefix;
        float flat = 1f;                // height of the template outline against its width

        internal static Dictionary<string, EastMeshArt> Load(IEnumerable<string> expectedKeys) =>
            LoadResource("Armory.East.models", "East", expectedKeys);

        internal static Dictionary<string, EastMeshArt> LoadWest(IEnumerable<string> expectedKeys) =>
            LoadResource("Armory.West.models", "West", expectedKeys);

        internal static Dictionary<string, EastMeshArt> LoadEuro(IEnumerable<string> expectedKeys) =>
            LoadResource("Armory.Euro.models", "Euro", expectedKeys);

        internal static Dictionary<string, EastMeshArt> LoadWestGap(IEnumerable<string> expectedKeys) =>
            LoadResource("Armory.WestGap.models", "WestGap", expectedKeys);

        internal static Dictionary<string, EastMeshArt> LoadEastGap(IEnumerable<string> expectedKeys) =>
            LoadResource("Armory.EastGap.models", "EastGap", expectedKeys);

        static Dictionary<string, EastMeshArt> LoadResource(string resourceName, string prefix, IEnumerable<string> expectedKeys)
        {
            var shader = FindPaletteShader();
            var models = new Dictionary<string, EastMeshArt>(StringComparer.Ordinal);
            using var stream = typeof(EastMeshArt).Assembly.GetManifestResourceStream(resourceName);
            if (stream == null) throw new InvalidOperationException($"Embedded resource {resourceName} missing");
            using var data = new BinaryReader(stream);
            int count = data.ReadInt32();
            var expected = new HashSet<string>(expectedKeys, StringComparer.Ordinal);
            if (count != expected.Count) throw new InvalidDataException($"Unexpected {prefix} model count {count} != {expected.Count}");
            for (int i = 0; i < count; ++i)
            {
                string key = Encoding.ASCII.GetString(data.ReadBytes(data.ReadByte()));
                if (!expected.Remove(key)) throw new InvalidDataException($"Unknown or repeated {prefix} design " + key);
                models.Add(key, new EastMeshArt(data, key, prefix, shader));
            }
            if (stream.Position != stream.Length) throw new InvalidDataException($"Unexpected trailing {prefix} art data");
            return models;
        }

        internal static Shader FindPaletteShader()
        {
            var shader = new[] { "Universal Render Pipeline/Lit", "Universal Render Pipeline/Simple Lit", "Universal Render Pipeline/Unlit" }
                .Select(Shader.Find).FirstOrDefault(s => s && s.isSupported);
            if (!shader) throw new InvalidOperationException("No supported palette shader");
            return shader;
        }

        EastMeshArt(BinaryReader data, string key, string prefix, Shader shader)
        {
            this.key = key;
            this.prefix = prefix;
            int n = data.ReadInt32(), m = data.ReadInt32();
            if (n <= 0 || n > 65534 || m <= 0 || m % 3 != 0 || m > 196602)
                throw new InvalidDataException(key);
            var position = new Vector3[n];
            var normal = new Vector3[n];
            var uv = new Vector2[n];
            var indices = new int[m];
            var palette = new List<Color32>();
            var colors = new Dictionary<int, int>();
            Vector3 Vec() => new Vector3(data.ReadSingle(), data.ReadSingle(), data.ReadSingle());
            for (int i = 0; i < n; ++i)
            {
                position[i] = Vec();
                normal[i] = Vec();
                byte r = data.ReadByte(), g = data.ReadByte(), b = data.ReadByte();
                int rgb = r << 16 | g << 8 | b;
                if (!colors.TryGetValue(rgb, out int slot))
                {
                    colors.Add(rgb, slot = palette.Count);
                    palette.Add(new Color32(r, g, b, 255));
                }
                uv[i] = new Vector2(slot + 0.5f, 0.5f);
            }
            for (int i = 0; i < n; ++i) uv[i].x /= palette.Count;
            for (int i = 0; i < m; ++i)
            {
                indices[i] = data.ReadInt32();
                if ((uint)indices[i] >= (uint)n) throw new InvalidDataException(key);
            }
            // The stream above is still read in full, so it stays a working fallback.
            if (DetailArt.TryGet(key, out detail))
            {
                mesh = detail.Mesh;
                stowed = detail.Stowed;
                mesh.name = stowed.name = prefix + "_" + key; // aircraft mods recognise these names
                finish = detail.Finish;
                return;
            }
            stowed = mesh = new Mesh { name = prefix + "_" + key, vertices = position, normals = normal, uv = uv, triangles = indices };
            mesh.RecalculateBounds();
            var paint = new Texture2D(palette.Count, 1, TextureFormat.RGBA32, false, false)
            {
                name = key + "_palette",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            paint.SetPixels32(palette.ToArray());
            paint.Apply(false, true);
            finish = new Material(shader) { name = key + "_satin" };
            finish.SetTexture("_BaseMap", paint);
            finish.SetColor("_BaseColor", Color.white);
            if (finish.HasProperty("_Smoothness")) finish.SetFloat("_Smoothness", 0.25f);
            if (finish.HasProperty("_Metallic")) finish.SetFloat("_Metallic", 0.065f);
        }

        // Replace only visuals on the individual copied object. Racks, cameras,
        // particle effects, audio sources, and colliders stay intact.
        internal Transform Fit(Transform root, bool mounted)
        {
            var area = new Bounds();
            bool found = false;
            int layer = root.gameObject.layer;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = r.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh) continue;
                if (r.sharedMaterial && r.sharedMaterial.renderQueue >= 3000) continue;
                var bounds = filter.sharedMesh.bounds;
                var toLocal = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
                for (int i = 0; i < 8; ++i)
                {
                    var corner = bounds.center + Vector3.Scale(bounds.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var local = toLocal.MultiplyPoint3x4(corner);
                    if (!found) { area = new Bounds(local, Vector3.zero); layer = r.gameObject.layer; found = true; }
                    else area.Encapsulate(local);
                }
                r.enabled = false;
                filter.sharedMesh = null;
            }
            float length = area.size.z;
            if (!found || !(length > 0.01f && length < 100f))
                throw new InvalidOperationException(key + " could not fit " + root.name + " " + area);
            var display = new GameObject(prefix + "Art_" + key) { layer = layer };
            display.transform.SetParent(root, false);
            float width = length;
            var shape = mounted ? stowed : mesh;
            var scale = new Vector3(width, width, length);
            if (mounted)
            {
                var size = shape.bounds.size;
                // Other mods measure this template to decide which stations the weapon fits, so the newest
                // weapons keep the outline of their first simple models. A spawned mount gets its true size.
                bool outlined = WestDisplay.FirstSize.TryGetValue(key, out var first);
                if (!outlined) first = size;
                width = Mathf.Min(length, Mathf.Min(area.size.x / first.x, area.size.y / first.y));
                if (!(width > 0f)) throw new InvalidOperationException(key + " invalid art bounds");
                scale = outlined ? new Vector3(width * first.x / size.x, width * first.y / size.y, length * first.z / size.z)
                    : new Vector3(width, width, length);
                flat = scale.y / scale.x;
            }
            display.transform.localScale = scale;
            display.transform.localPosition = area.center - Vector3.Scale(shape.bounds.center, display.transform.localScale);
            display.AddComponent<MeshFilter>().sharedMesh = shape;
            display.AddComponent<MeshRenderer>().sharedMaterial = finish;
            if (detail != null)
            {
                // J-36 reshapes these three meshes for its bay, so they have no second version.
                ArtView.Watch(display, key, mounted, false, key == "HERON" || key == "IBIS" || key == "PEARL" || mounted && key == "STORMBREAKER");
                if (!mounted && detail.Prop)
                {
                    var prop = new GameObject("Prop") { layer = layer };
                    prop.transform.SetParent(display.transform, false);
                    prop.AddComponent<MeshFilter>().sharedMesh = detail.Prop;
                    prop.AddComponent<MeshRenderer>().sharedMaterial = finish;
                    prop.AddComponent<ArtSpin>();
                }
            }
            return display.transform;
        }

        internal void Match(List<Transform> copies)
        {
            float width = copies.Min(t => t.lossyScale.x);
            float length = copies.Min(t => t.lossyScale.z);
            if (!(width > 0f && length > 0f)) throw new InvalidOperationException(key + " has invalid view scales");
            foreach (var t in copies)
            {
                var middle = t.GetComponent<MeshFilter>().sharedMesh.bounds.center;
                var center = t.localPosition + Vector3.Scale(middle, t.localScale);
                var parent = t.parent.lossyScale;
                t.localScale = new Vector3(width / parent.x, width * flat / parent.y, length / parent.z);
                t.localPosition = center - Vector3.Scale(middle, t.localScale);
            }
        }
    }

    internal sealed class NorthMeshArt
    {
        internal readonly Mesh Mesh;
        readonly DetailArt detail;
        internal readonly Material Finish;
        internal readonly string Key;

        internal static Dictionary<string, NorthMeshArt> Load(IEnumerable<string> expectedKeys)
        {
            var shader = EastMeshArt.FindPaletteShader();
            var models = new Dictionary<string, NorthMeshArt>(StringComparer.Ordinal);
            using var stream = typeof(NorthMeshArt).Assembly.GetManifestResourceStream("Armory.North.models");
            if (stream == null) throw new InvalidOperationException("Embedded resource Armory.North.models missing");
            using var data = new BinaryReader(stream);
            int count = data.ReadInt32();
            var expected = new HashSet<string>(expectedKeys, StringComparer.Ordinal);
            if (count != expected.Count) throw new InvalidDataException($"Unexpected North model count {count} != {expected.Count}");
            for (int i = 0; i < count; ++i)
            {
                string key = Encoding.ASCII.GetString(data.ReadBytes(data.ReadByte()));
                if (!expected.Remove(key)) throw new InvalidDataException("Unknown or repeated North design " + key);
                models.Add(key, new NorthMeshArt(data, key, shader));
            }
            if (stream.Position != stream.Length) throw new InvalidDataException("Unexpected trailing North art data");
            return models;
        }

        NorthMeshArt(BinaryReader data, string key, Shader shader)
        {
            Key = key;
            int n = data.ReadInt32(), m = data.ReadInt32();
            if (n <= 0 || n > 65534 || m <= 0 || m % 3 != 0 || m > 196602)
                throw new InvalidDataException(key);
            var position = new Vector3[n];
            var normal = new Vector3[n];
            var uv = new Vector2[n];
            var indices = new int[m];
            var tints = new Dictionary<(int red, int blue), int>();
            Vector3 Vec() => new Vector3(data.ReadSingle(), data.ReadSingle(), data.ReadSingle());
            for (int i = 0; i < n; ++i)
            {
                position[i] = Vec();
                normal[i] = Vec();
                // Art uses right-handed glTF space; mirror lateral X into Unity so stencils read correctly.
                position[i].x *= -1f;
                normal[i].x *= -1f;
                byte r = data.ReadByte(), g = data.ReadByte(), b = data.ReadByte();
                var tint = (r - g, b - g);
                if (!tints.TryGetValue(tint, out int row))
                    tints.Add(tint, row = tints.Count);
                uv[i] = new Vector2((g + 0.5f) / 256f, row + 0.5f);
            }
            var palette = new Color32[256 * tints.Count];
            byte Channel(int c) => (byte)Mathf.Clamp(c, 0, 255);
            foreach (var tint in tints)
                for (int g = 0; g < 256; ++g)
                    palette[256 * tint.Value + g] = new Color32(Channel(g + tint.Key.red), (byte)g, Channel(g + tint.Key.blue), 255);
            for (int i = 0; i < n; ++i) uv[i].y /= tints.Count;
            for (int i = 0; i < m; ++i)
            {
                indices[i] = data.ReadInt32();
                if ((uint)indices[i] >= (uint)n) throw new InvalidDataException(key);
            }
            for (int i = 0; i < m; i += 3)
                if (uv[indices[i]].y != uv[indices[i + 1]].y || uv[indices[i]].y != uv[indices[i + 2]].y)
                    throw new InvalidDataException(key + " blends different paint rows");
            for (int i = 0; i < m; i += 3)
                (indices[i], indices[i + 2]) = (indices[i + 2], indices[i]);
            // The stream above is still read in full, so it stays a working fallback.
            if (DetailArt.TryGet(key, out detail))
            {
                Mesh = detail.Mesh;
                Mesh.name = "North_" + key;
                Finish = detail.Finish;
                return;
            }
            Mesh = new Mesh { name = "North_" + key, vertices = position, normals = normal, uv = uv, triangles = indices };
            Mesh.RecalculateBounds();
            var paint = new Texture2D(256, tints.Count, TextureFormat.RGBA32, false, false)
            {
                name = key + "_palette",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            paint.SetPixels32(palette);
            paint.Apply(false, true);
            Finish = new Material(shader) { name = key + "_satin" };
            Finish.SetTexture("_BaseMap", paint);
            Finish.SetColor("_BaseColor", Color.white);
            if (Finish.HasProperty("_Smoothness")) Finish.SetFloat("_Smoothness", 0.23f);
            if (Finish.HasProperty("_Metallic")) Finish.SetFloat("_Metallic", 0.06f);
        }

        internal static void ClearDonorRenderers(Transform root)
        {
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter = r.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh) continue;
                if (r.sharedMaterial && r.sharedMaterial.renderQueue >= 3000) continue;
                r.enabled = false;
                filter.sharedMesh = null;
            }
        }

        // Attach a top-flush launcher pod or APU-305 rail to the mount root.
        internal GameObject AttachTopFlush(Transform root, Vector3 scale)
        {
            int layer = root.gameObject.layer;
            var go = new GameObject("NorthArt_" + Key) { layer = layer };
            var t = go.transform;
            t.SetParent(root, false);
            t.localPosition = new Vector3(0f, -Mesh.bounds.max.y * scale.y, 0f);
            t.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = Mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Finish;
            if (detail != null) ArtView.Watch(go, Key, !root.GetComponent<Missile>());
            return go;
        }

        // Attach a centered flight missile round (or rail-hung round) scaled to its width and length in metres.
        internal GameObject AttachCentered(Transform root, Vector3 size)
        {
            int layer = root.gameObject.layer;
            var go = new GameObject("NorthArt_" + Key) { layer = layer };
            var t = go.transform;
            t.SetParent(root, false);
            t.localScale = size;
            t.localPosition = -Vector3.Scale(Mesh.bounds.center, t.localScale);
            go.AddComponent<MeshFilter>().sharedMesh = Mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Finish;
            if (detail != null) ArtView.Watch(go, Key, !root.GetComponent<Missile>());
            return go;
        }
    }
}
