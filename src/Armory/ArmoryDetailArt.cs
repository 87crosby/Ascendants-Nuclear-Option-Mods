using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace ArmoryRuntime
{
    // Detailed meshes and compressed texture sets from Armory.Art.bin, which sits beside this DLL.
    // If the file, the texture formats or a suitable game material is missing, every caller keeps
    // the embedded models, so weapons always have a visible shape.
    // Each weapon starts with small textures. The full set is read when the weapon first appears
    // on an aircraft or in flight (ArtLoader), so memory only holds the weapons that are in use.
    internal sealed class DetailArt
    {
        internal string Key;
        internal Mesh Mesh, Stowed, Far, StowedFar, Prop, Metre;
        internal readonly Dictionary<string, Mesh> Parts = new Dictionary<string, Mesh>(StringComparer.Ordinal);
        internal Material Finish;
        internal Vector2 Paint, Edge;
        internal readonly Image[] Images = new Image[3];
        internal readonly Texture2D[] Textures = new Texture2D[3];
        bool asked;

        internal struct Image { internal int Width, Height, Mips, Raw; internal long Offset; }
        internal struct Swap { internal string Key, Part; internal bool Body; internal Bounds Box; }
        internal struct Seat { internal Vector3 Origin, Position, Scale; internal float Roll; internal Vector3[] Posts; }

        static readonly GraphicsFormat[] formats = { GraphicsFormat.RGBA_BC7_SRGB, GraphicsFormat.RG_BC5_UNorm, GraphicsFormat.RGBA_BC7_UNorm };
        static readonly string[] suffix = { "_paint", "_normal", "_mask" };
        static Dictionary<string, DetailArt> models;
        static readonly Dictionary<Mesh, DetailArt> byMesh = new Dictionary<Mesh, DetailArt>();
        static readonly Dictionary<Mesh, Mesh> farOf = new Dictionary<Mesh, Mesh>();
        static readonly Dictionary<Texture, DetailArt> byPaint = new Dictionary<Texture, DetailArt>();
        internal static readonly Dictionary<string, Swap> Swaps = new Dictionary<string, Swap>(StringComparer.Ordinal);
        internal static readonly Dictionary<string, Seat[]> Seats = new Dictionary<string, Seat[]>(StringComparer.Ordinal);
        internal static string FilePath;
        const int Header = 37;

        internal static bool TryGet(string key, out DetailArt art)
        {
            if (models == null)
            {
                try { models = Load(); }
                catch (Exception e)
                {
                    models = new Dictionary<string, DetailArt>();
                    byMesh.Clear(); farOf.Clear(); byPaint.Clear(); Swaps.Clear(); Seats.Clear();
                    ArmoryPlugin.Log.LogWarning("Detailed weapon art unavailable, using the simple models: " + e.Message);
                }
            }
            return models.TryGetValue(key, out art);
        }

        internal static DetailArt Of(Mesh mesh) => mesh && byMesh.TryGetValue(mesh, out var art) ? art : null;

        // Light version of a near mesh, shown when the weapon is far away.
        internal static Mesh FarOf(Mesh mesh) => mesh && farOf.TryGetValue(mesh, out var far) ? far : null;
        internal static void SetFar(Mesh mesh, Mesh far) { if (mesh && far) farOf[mesh] = far; }

        internal static void Request(string key)
        {
            if (models == null || key == null || !models.TryGetValue(key, out var art) || art.asked) return;
            art.asked = true;
            ArtLoader.Add(art);
        }

        // Displays another mod built from these meshes without the ArtView component would keep the
        // small textures. Find them once all mods have registered and load their full set at once.
        internal static void RequestUnwatched()
        {
            if (models == null || models.Count == 0) return;
            int found = 0;
            foreach (var r in Resources.FindObjectsOfTypeAll<MeshRenderer>())
            {
                var m = r.sharedMaterial;
                if (!m || !m.name.Contains("_detail") || !m.HasProperty("_BaseMap")) continue;
                var paint = m.GetTexture("_BaseMap");
                if (!paint || !byPaint.TryGetValue(paint, out var art) || art.asked || r.GetComponentInParent<ArtView>(true)) continue;
                Request(art.Key);
                found++;
            }
            if (found > 0) ArmoryPlugin.Log.LogInfo("Weapon art loaded early for " + found + " displays of other mods");
        }

        static Dictionary<string, DetailArt> Load()
        {
            string path = Path.Combine(Path.GetDirectoryName(typeof(DetailArt).Assembly.Location), "Armory.Art.bin");
            if (!File.Exists(path)) throw new FileNotFoundException("Armory.Art.bin is not installed");
            if (!SystemInfo.SupportsTextureFormat(TextureFormat.BC7) || !SystemInfo.SupportsTextureFormat(TextureFormat.BC5))
                throw new NotSupportedException("BC7/BC5 textures are not supported here");
            var template = FindTemplate();
            if (!template) throw new InvalidOperationException("no textured Lit material found");
            FilePath = path;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            byte[] index;
            long textures;
            using (var file = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)))
            {
                long size = file.BaseStream.Length;
                if (Encoding.ASCII.GetString(file.ReadBytes(9)) != "ARMORYART" || file.ReadInt32() != 2)
                    throw new InvalidDataException("not a version 2 art file");
                int count = file.ReadInt32(), bytes = file.ReadInt32();
                textures = file.ReadInt64();
                file.ReadUInt32(); file.ReadUInt32(); // checksums, tested when the release is built
                if (count <= 0 || count > 1024 || bytes <= 0 || Header + bytes + textures != size) throw new InvalidDataException("art file is incomplete");
                index = file.ReadBytes(bytes);
                if (index.Length != bytes) throw new EndOfStreamException();
            }
            var result = new Dictionary<string, DetailArt>(StringComparer.Ordinal);
            using (var data = new BinaryReader(new MemoryStream(index, false)))
            {
                string Name() => Encoding.ASCII.GetString(data.ReadBytes(data.ReadByte()));
                Vector3 Vec() => new Vector3(data.ReadSingle(), data.ReadSingle(), data.ReadSingle());
                Bounds Box() { var b = new Bounds(); b.SetMinMax(Vec(), Vec()); return b; }
                int count = data.ReadInt32();
                for (int k = 0; k < count; ++k)
                {
                    var art = new DetailArt { Key = Name() };
                    art.Paint = new Vector2(data.ReadSingle(), data.ReadSingle());
                    art.Edge = new Vector2(data.ReadSingle(), data.ReadSingle());
                    Mesh metreFar = null;
                    for (int meshes = data.ReadByte(); meshes > 0; --meshes)
                    {
                        string name = Name();
                        var box = Box();
                        int n = data.ReadInt32(), t = data.ReadInt32();
                        int at = (int)data.BaseStream.Position;
                        if (n <= 0 || n > 65534 || t <= 0 || t % 3 != 0 || at + n * 48L + t * 2L > index.Length) throw new InvalidDataException(art.Key + " " + name);
                        var mesh = Build(art.Key + "_" + name, index, at, n, t, box);
                        data.BaseStream.Position = at + n * 48 + t * 2;
                        switch (name)
                        {
                            case "near": art.Mesh = mesh; break;
                            case "stow": art.Stowed = mesh; break;
                            case "far": art.Far = mesh; break;
                            case "stowfar": art.StowedFar = mesh; break;
                            case "prop": art.Prop = mesh; break;
                            case "m:near": art.Metre = mesh; break;
                            case "m:far": metreFar = mesh; break;
                            default: art.Parts.Add(name.Substring(2), mesh); break;
                        }
                    }
                    if (!art.Mesh) throw new InvalidDataException(art.Key + " has no mesh");
                    if (!art.Stowed) { art.Stowed = art.Mesh; art.StowedFar = art.Far; }
                    byMesh.Add(art.Mesh, art);
                    if (art.Stowed != art.Mesh) byMesh.Add(art.Stowed, art);
                    SetFar(art.Mesh, art.Far);
                    SetFar(art.Stowed, art.StowedFar);
                    SetFar(art.Metre, metreFar);

                    var finish = new Material(template) { name = art.Key + "_detail", hideFlags = HideFlags.DontUnloadUnusedAsset };
                    for (int i = 0; i < 3; ++i)
                    {
                        var s = new Image { Width = data.ReadInt32(), Height = data.ReadInt32(), Mips = data.ReadInt32(), Raw = data.ReadInt32(), Offset = data.ReadInt64() };
                        data.ReadInt32(); // stored size
                        int first = data.ReadInt32(), bytes = data.ReadInt32();
                        if (s.Width < 4 || s.Width > 4096 || s.Height < 4 || s.Height > 4096 || first < 0 || first >= s.Mips ||
                            s.Raw != Bytes(s.Width, s.Height, 0, s.Mips) || bytes != Bytes(s.Width, s.Height, first, s.Mips))
                            throw new InvalidDataException(art.Key + " texture");
                        s.Offset += Header + index.Length;
                        art.Images[i] = s;
                        art.Textures[i] = Create(art, i, first, data.ReadBytes(bytes));
                    }
                    Set(finish, "_BaseMap", art.Textures[0]);
                    if (finish.HasProperty("_MainTex")) finish.SetTexture("_MainTex", art.Textures[0]);
                    Set(finish, "_BumpMap", art.Textures[1]);
                    Set(finish, "_MetallicGlossMap", art.Textures[2]);
                    Set(finish, "_OcclusionMap", art.Textures[2]);
                    finish.SetColor("_BaseColor", Color.white);
                    if (finish.HasProperty("_Color")) finish.SetColor("_Color", Color.white);
                    finish.SetFloat("_Smoothness", 1f);
                    finish.SetFloat("_BumpScale", 1f);
                    finish.SetFloat("_OcclusionStrength", 1f);
                    art.Finish = finish;
                    byPaint.Add(art.Textures[0], art);
                    result.Add(art.Key, art);
                }
                for (int n = data.ReadInt32(); n > 0; --n)
                {
                    string mesh = Name();
                    Swaps.Add(mesh, new Swap { Key = Name(), Part = Name(), Body = data.ReadByte() != 0, Box = Box() });
                }
                for (int n = data.ReadInt32(); n > 0; --n)
                {
                    string mount = Name();
                    var seats = new Seat[data.ReadByte()];
                    for (int i = 0; i < seats.Length; ++i)
                    {
                        seats[i] = new Seat { Origin = Vec(), Position = Vec(), Scale = Vec(), Roll = data.ReadSingle() };
                        int posts = data.ReadInt32();
                        if (posts % 32 != 0 || posts > 256) throw new InvalidDataException(mount);
                        if (posts == 0) continue;
                        seats[i].Posts = new Vector3[posts];
                        for (int j = 0; j < posts; ++j) seats[i].Posts[j] = Vec();
                    }
                    Seats.Add(mount, seats);
                }
                if (data.BaseStream.Position != index.Length) throw new InvalidDataException("trailing art data");
            }
            ArmoryPlugin.Log.LogInfo("Armory detailed art: " + result.Count + " models in " + clock.ElapsedMilliseconds + " ms, material from " + template.name);
            return result;
        }

        static int Bytes(int width, int height, int from, int to)
        {
            int sum = 0;
            for (int mip = from; mip < to; ++mip)
                sum += (Math.Max(1, width >> mip) + 3) / 4 * ((Math.Max(1, height >> mip) + 3) / 4) * 16;
            return sum;
        }

        static readonly VertexAttributeDescriptor[] layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        };

        // The box is stored with the mesh, because rack layouts and aircraft bays were measured with it.
        static Mesh Build(string name, byte[] data, int at, int vertices, int indices, Bounds box)
        {
            const MeshUpdateFlags quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;
            var mesh = new Mesh { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
            mesh.SetVertexBufferParams(vertices, layout);
            mesh.SetVertexBufferData(data, at, 0, vertices * 48, 0, quiet);
            mesh.SetIndexBufferParams(indices, IndexFormat.UInt16);
            mesh.SetIndexBufferData(data, at + vertices * 48, 0, indices * 2, quiet);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, indices, MeshTopology.Triangles) { bounds = box, vertexCount = vertices }, quiet);
            mesh.bounds = box;
            return mesh;
        }

        static void Set(Material material, string slot, Texture2D texture)
        {
            material.SetTexture(slot, texture);
            material.SetTextureScale(slot, Vector2.one);
            material.SetTextureOffset(slot, Vector2.zero);
        }

        static Texture2D Create(DetailArt art, int i, int first, byte[] data)
        {
            var s = art.Images[i];
            var t = new Texture2D(Math.Max(1, s.Width >> first), Math.Max(1, s.Height >> first), formats[i], s.Mips - first, TextureCreationFlags.MipChain)
            {
                name = art.Key + suffix[i],
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                hideFlags = HideFlags.DontUnloadUnusedAsset
            };
            t.LoadRawTextureData(data);
            t.Apply(false, false); // stays readable until the full set replaces it
            return t;
        }

        // Grow the small texture in place, so materials that other mods copied receive it as well.
        internal void Upload(int i, Unity.Collections.NativeArray<byte> data)
        {
            var s = Images[i];
            var t = Textures[i];
            bool grown = false;
            try { grown = t.Reinitialize(s.Width, s.Height, formats[i], true) && t.mipmapCount == s.Mips; }
            catch (Exception e) { ArmoryPlugin.Log.LogWarning(Key + " texture replaced instead of grown: " + e.Message); }
            if (!grown)
            {
                var next = new Texture2D(s.Width, s.Height, formats[i], s.Mips, TextureCreationFlags.MipChain)
                    { name = t.name, wrapMode = t.wrapMode, filterMode = t.filterMode, anisoLevel = t.anisoLevel, hideFlags = t.hideFlags };
                foreach (var slot in new[] { "_BaseMap", "_MainTex", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap" })
                    if (Finish.HasProperty(slot) && Finish.GetTexture(slot) == t) Finish.SetTexture(slot, next);
                Textures[i] = t = next;
            }
            t.LoadRawTextureData(data);
            t.Apply(false, true);
        }

        // Unity strips unused shader variants from a build. Copy a game material that already
        // draws opaque paint, normals, metal/smoothness and occlusion, so the variant exists.
        static Material FindTemplate()
        {
            var need = new[] { "_METALLICSPECGLOSSMAP", "_NORMALMAP", "_OCCLUSIONMAP" };
            Material Usable(IEnumerable<Material> list) => list.FirstOrDefault(m =>
                m && m.shader && m.shader.isSupported && m.shader.name == "Universal Render Pipeline/Lit" &&
                m.renderQueue < (int)RenderQueue.AlphaTest &&
                new HashSet<string>(m.shaderKeywords).SetEquals(need));
            var own = Encyclopedia.WeaponLookup
                .Where(e => e.Value && e.Value.prefab &&
                    (e.Key.StartsWith("TU160_", StringComparison.Ordinal) || e.Key.StartsWith("KA52_", StringComparison.Ordinal)))
                .OrderBy(e => e.Key, StringComparer.Ordinal)
                .SelectMany(e => e.Value.prefab.GetComponentsInChildren<MeshRenderer>(true))
                .SelectMany(r => r.sharedMaterials);
            var found = Usable(own);
            return found ? found : Usable(Resources.FindObjectsOfTypeAll<Material>().OrderBy(m => m.name, StringComparer.Ordinal));
        }
    }

    // The four Core air-to-air families are drawn from 80 to 100 plain parts per round, grouped under
    // "<name>_OriginalArt". Hide that group and show one detailed mesh of the same size in its place.
    internal static class CoreArt
    {
        static readonly (string part, string key, float length)[] Families =
        {
            ("_R77M_", "C_GLAIVEM", 3.65f), ("_R771_", "C_GLAIVE", 3.65f), ("_AAM31_", "C_GLAIVE", 3.65f),
            ("_R74_", "C_FANG", 3.00f), ("_IRMS4_", "C_FANG", 3.00f),
            ("_R37M_", "C_LONGBOW", 4.20f), ("_AAM58_", "C_LONGBOW", 4.20f),
        };

        static readonly HashSet<GameObject> done = new HashSet<GameObject>();

        internal static void Apply()
        {
            int swapped = 0, kept = 0;
            foreach (var row in Encyclopedia.WeaponLookup.Values.ToArray())
            {
                if (!row) continue;
                Swap(row.prefab);
                if (row.info) Swap(row.info.weaponPrefab);
            }
            if (swapped + kept > 0) ArmoryPlugin.Log.LogInfo("Core missile art: " + swapped + " rounds detailed, " + kept + " kept");

            void Swap(GameObject root)
            {
                if (!root || !done.Add(root)) return;
                bool carried = !root.GetComponent<Missile>();
                foreach (var group in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!group.name.EndsWith("_OriginalArt", StringComparison.Ordinal)) continue;
                    var family = Families.FirstOrDefault(f => group.name.Contains(f.part));
                    if (family.key == null || !DetailArt.TryGet(family.key, out var art)) continue;
                    if (Replace(group, art, family.key, family.length, carried)) swapped++; else kept++;
                }
            }
        }

        static bool Replace(Transform group, DetailArt art, string key, float length, bool carried)
        {
            var home = group.parent;
            if (!home || home.Find("CoreArt_" + key)) return false;
            var old = group.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.enabled && r.gameObject.activeSelf).ToArray();
            if (old.Length == 0) return false;
            Vector3 low = Vector3.one * 1e9f, high = -low;
            foreach (var r in old)
            {
                var filter = r.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh) continue;
                var toHome = home.worldToLocalMatrix * r.transform.localToWorldMatrix;
                var b = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; ++i)
                {
                    var p = toHome.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    low = Vector3.Min(low, p);
                    high = Vector3.Max(high, p);
                }
            }
            // Rotated part boxes can only overstate the width, so compare length exactly and width loosely.
            var size = art.Mesh.bounds.size * length;
            var seen = high - low;
            if (Mathf.Abs(seen.z - size.z) > .06f || Mathf.Abs(low.z + high.z) > .04f ||
                Mathf.Abs(seen.x - size.x) > .16f || Mathf.Abs(seen.y - size.y) > .16f)
            {
                ArmoryPlugin.Log.LogWarning(group.name + " keeps its original art: size " + seen.ToString("F3") + " expected " + size.ToString("F3"));
                return false;
            }
            var view = new GameObject("CoreArt_" + key) { layer = old[0].gameObject.layer };
            var t = view.transform;
            t.SetParent(home, false);
            t.localScale = Vector3.one * length;
            // The belly station carries its Longbow with the two upper tail fins folded.
            view.AddComponent<MeshFilter>().sharedMesh = seen.y < size.y - .03f ? Folded(art.Mesh) : art.Mesh;
            view.AddComponent<MeshRenderer>().sharedMaterial = art.Finish;
            ArtView.Watch(view, key, carried);
            foreach (var r in old) r.enabled = false;
            return true;
        }

        static Mesh folded;
        static Mesh Folded(Mesh source)
        {
            if (folded) return folded;
            folded = Bent(source);
            var box = new Bounds();
            box.SetMinMax(new Vector3(-.076279f, -.076279f, -.5f), new Vector3(.076279f, .05609f, .5f));
            folded.bounds = box;
            var far = DetailArt.FarOf(source);
            if (far) DetailArt.SetFar(folded, Bent(far));
            return folded;

            Mesh Bent(Mesh from)
            {
                const float root = .0262f, keep = .478f;
                var mesh = UnityEngine.Object.Instantiate(from);
                mesh.name = from.name + "_Folded";
                var p = mesh.vertices;
                for (int i = 0; i < p.Length; ++i)
                    if (p[i].z < -.26f && p[i].y > root && Mathf.Abs(p[i].x) > root && p[i].x * p[i].x + p[i].y * p[i].y > .0022f)
                        p[i] = new Vector3(Mathf.Sign(p[i].x) * (root + (Mathf.Abs(p[i].x) - root) * keep), root + (p[i].y - root) * keep, p[i].z);
                mesh.vertices = p;
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
