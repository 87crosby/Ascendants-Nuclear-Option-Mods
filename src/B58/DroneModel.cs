// Q-6 Devilray and the belly pod: moving nodes, meshes, hulls, finishes. Same binary files as the aircraft (B58G meshes, B58C hulls, B58T maps);
// node tables = DroneRig.g.cs (DroneRig for the drone, PodRig for the pod). Everything is built once on the inactive prefabs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace B58
{
    /// <summary>
    /// The rig rows of one prefab. For every row a fixed frame [name]_Axis at the hinge and under it the moving node [name] at identity.
    /// The hinge axis is local Z for rows that the game itself turns about Z (wing hinge, bay doors), local X for all others
    /// (landing gear, control surfaces, own animation).
    /// </summary>
    internal sealed class NodeSet
    {
        readonly Transform root;
        readonly RigRow[] rows;
        readonly Func<string, Transform> owner;
        readonly Dictionary<string, Transform> nodes = new Dictionary<string, Transform>();

        internal NodeSet(Transform root, RigRow[] rows, Func<string, Transform> owner) { this.root = root; this.rows = rows; this.owner = owner; }

        internal bool Has(string name) => Array.Exists(rows, r => r.name == name);
        internal RigRow Row(string name) => Array.Find(rows, r => r.name == name) ?? throw new KeyNotFoundException("Q-6 rig has no row " + name);
        internal static bool TurnsAboutZ(RigRow r) => r.control == "spread" || r.control == "bay" || r.control == "poddoor";

        internal Transform Node(string name)
        {
            if (nodes.TryGetValue(name, out var known)) return known;
            var r = Row(name);
            // A row whose parent belongs to another part rides on its own part: the parts carry each other.
            var parent = !string.IsNullOrEmpty(r.parent) && Row(r.parent).owner == r.owner ? Node(r.parent) : owner(r.owner);
            var axis = new GameObject(name + "_Axis").transform;
            axis.gameObject.layer = parent.gameObject.layer;
            axis.SetParent(parent, false);
            Quaternion turn;
            if (TurnsAboutZ(r)) turn = Quaternion.LookRotation(r.axis, Mathf.Abs(r.axis.y) > .8f ? Vector3.forward : Vector3.up);
            else
            {
                var up = Vector3.up - r.axis * Vector3.Dot(Vector3.up, r.axis);
                if (up.sqrMagnitude < .01f) up = Vector3.forward - r.axis * Vector3.Dot(Vector3.forward, r.axis);
                up.Normalize();
                turn = Quaternion.LookRotation(Vector3.Cross(r.axis, up), up);
            }
            axis.SetPositionAndRotation(root.TransformPoint(r.pivot), root.rotation * turn);
            var node = new GameObject(name).transform;
            node.gameObject.layer = parent.gameObject.layer;
            node.SetParent(axis, false);
            return nodes[name] = node;
        }
        /// <summary>Hang the fixed frame of a row on another transform, in place.</summary>
        internal Transform Rehang(string name, Transform parent)
        {
            var node = Node(name);
            node.parent.SetParent(parent, true);
            return node;
        }
        internal void Complete() { foreach (var r in rows) Node(r.name); }

        /// <summary>A point or direction given in prefab axes at rest, after the row has been turned by k.</summary>
        internal static Vector3 Turn(RigRow r, float k, Vector3 p) => r.pivot + Quaternion.AngleAxis(r.full * k, r.axis) * (p - r.pivot);
    }

    /// <summary>One mesh of the art files in the axes of its prefab.</summary>
    internal sealed class StorePiece
    {
        internal string owner, motion, tag, material;
        internal float[] raw;                                   // 8 per vertex: position, normal, uv
        internal int[] faces;
    }

    internal static class StoreArt
    {
        static string Text(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
        static BinaryReader Open(string file, string signature)
        {
            var r = new BinaryReader(File.OpenRead(Path.Combine(Plugin.DirectoryPath, file)));
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) == signature && r.ReadInt32() == 1) return r;
            r.Dispose();
            throw new InvalidDataException(file);
        }
        internal static bool Exists(string file) => File.Exists(Path.Combine(Plugin.DirectoryPath, file));

        internal static List<StorePiece> Read(string file)
        {
            using var r = Open(file, "B58G");
            int count = r.ReadInt32();
            var list = new List<StorePiece>(count);
            for (int i = 0; i < count; i++)
            {
                var p = new StorePiece { owner = Text(r), motion = Text(r), material = Text(r), tag = "" };
                int cut = p.motion.IndexOf('~');
                if (cut >= 0) { p.tag = p.motion.Substring(cut + 1); p.motion = p.motion.Substring(0, cut); }
                r.ReadBytes(24);
                int nv = r.ReadInt32(), ni = r.ReadInt32();
                p.raw = new float[nv * 8]; Buffer.BlockCopy(r.ReadBytes(nv * 32), 0, p.raw, 0, nv * 32);
                p.faces = new int[ni]; Buffer.BlockCopy(r.ReadBytes(ni * 4), 0, p.faces, 0, ni * 4);
                list.Add(p);
            }
            if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing art data in " + file);
            return list;
        }

        internal static List<(string owner, Vector3[] points, int[] faces)> Hulls(string file)
        {
            using var r = Open(file, "B58C");
            int count = r.ReadInt32();
            var list = new List<(string, Vector3[], int[])>(count);
            for (int i = 0; i < count; i++)
            {
                string shape = Text(r);
                int dot = shape.IndexOf('.');
                int n = r.ReadInt32(), ni = r.ReadInt32();
                var points = new Vector3[n]; var faces = new int[ni];
                for (int k = 0; k < n; k++) points[k] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                for (int k = 0; k < ni; k++) faces[k] = r.ReadInt32();
                list.Add((dot < 0 ? shape : shape.Substring(0, dot), points, faces));
            }
            return list;
        }

        /// <summary>The same file name with _LOD1 .. for the next levels, as many as there are.</summary>
        internal static List<List<StorePiece>> Levels(string name)
        {
            var levels = new List<List<StorePiece>> { Read(name + ".game") };
            for (int i = 1; i < 4 && Exists(name + "_LOD" + i + ".game"); i++) levels.Add(Read(name + "_LOD" + i + ".game"));
            return levels;
        }
    }

    /// <summary>Finishes of drone and pod. Skin = the game's aircraft skin with the store sheets; hardware and lettering = the sheets of the bomber, already loaded.</summary>
    internal sealed class StoreLook
    {
        const string Sheet = "B58_store_paint";
        static readonly (string slot, string suffix, bool linear)[] Slots = {
            ("_Basecolor", "", false), ("_BasecolorDmg", "_dmg", false), ("_Normal", "_n", true), ("_NormalDmg", "_ndmg", true), ("_Metallic", "_ms", true), ("_AO", "_ao", true) };
        static bool Painted(string suffix) => System.IO.File.Exists(Path.Combine(Plugin.DirectoryPath, Sheet + suffix + ".tex"));
        internal readonly Material Skin, Mech, Palette, Glass;

        internal StoreLook(Material donorSkin, GameObject bomber)
        {
            var known = bomber.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m).Distinct().ToList();
            Material Of(string start) => known.FirstOrDefault(m => m.name.StartsWith(start, StringComparison.Ordinal));
            if (!donorSkin) donorSkin = Of("B58_Skin");
            Mech = Of("B58_Mech"); Palette = Of("B58_Palette");
            Glass = known.FirstOrDefault(m => m.name.StartsWith("B58_Glass", StringComparison.Ordinal));
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Material Plain(string name, Color c, float metal, float smooth)
            {
                var m = new Material(lit) { name = name, color = c };
                m.SetColor("_BaseColor", c); m.SetFloat("_Metallic", metal); m.SetFloat("_Smoothness", smooth);
                return m;
            }
            if (!Mech) { Log.Warn("Q-6: no hardware sheet on the bomber, plain metal instead"); Mech = Plain("B58_StoreMech", new Color(.42f, .43f, .44f), .6f, .45f); }
            if (!Palette) Palette = Plain("B58_StoreInk", new Color(.12f, .12f, .13f), 0f, .3f);
            if (!Glass) Glass = Plain("B58_StoreGlass", new Color(.02f, .025f, .03f), .1f, .92f);
            if (donorSkin && Slots.All(s => donorSkin.HasProperty(s.slot)) && donorSkin.HasProperty("_Livery"))
            {
                Skin = new Material(donorSkin) { name = "B58_StoreSkin" };
                // Damaged paint is optional: without it the intact sheet serves both, and the skin only shows its burns through _HitPoints.
                bool worn = Painted("_dmg") && Painted("_ndmg");
                if (!worn) Log.Warn("Q-6: no sheets " + Sheet + "_dmg and _ndmg, the intact paint is used for damaged skin");
                foreach (var s in Slots)
                {
                    if (!worn && s.suffix.EndsWith("dmg", StringComparison.Ordinal)) continue;
                    Skin.SetTexture(s.slot, TexturePack.Load(Sheet + s.suffix, s.linear));
                }
                if (!worn) { Skin.SetTexture("_BasecolorDmg", Skin.GetTexture("_Basecolor")); Skin.SetTexture("_NormalDmg", Skin.GetTexture("_Normal")); }
                Skin.SetTexture("_Livery", Skin.GetTexture("_Basecolor"));
                if (Skin.HasProperty("_HitPoints")) Skin.SetFloat("_HitPoints", 100f);
                if (Skin.HasProperty("_Glossiness")) Skin.SetFloat("_Glossiness", 0f);
            }
            else
            {
                Log.Warn("Q-6: the aircraft skin shader is not usable here, plain lit skin instead");
                Skin = Plain("B58_StoreSkin", Color.white, 0f, 1f);
                var c = TexturePack.Load(Sheet, false); Skin.mainTexture = c; Skin.SetTexture("_BaseMap", c);
                Skin.SetTexture("_BumpMap", TexturePack.Load(Sheet + "_n", true)); Skin.EnableKeyword("_NORMALMAP");
                Skin.SetTexture("_MetallicGlossMap", TexturePack.Load(Sheet + "_ms", true)); Skin.EnableKeyword("_METALLICSPECGLOSSMAP");
                Skin.SetTexture("_OcclusionMap", TexturePack.Load(Sheet + "_ao", true)); Skin.EnableKeyword("_OCCLUSIONMAP");
            }
            TexturePack.Release();
        }
        internal Material Get(string material)
        {
            switch (material)
            {
                case "Store": case "Paint": return Skin;
                case "Mech": return Mech;
                case "Palette": return Palette;
                case "Glass": case "Amber": case "Lens": return Glass;
            }
            throw new InvalidDataException("Unknown material in the store art: " + material);
        }
    }

    internal static class DroneModel
    {
        internal const string File = "B58_Drone", PodFile = "B58_Pod", Stowed = "Q6_Stowed";
        // Detail factor 2 of the High setting, half of a 60 degree view, as in Model.cs.
        static float[] Ends(float size, params float[] metres) => Array.ConvertAll(metres, m => size * .5f * 2f / (m * .57735f));
        const float Size = DroneRig.Length, PodSize = 19.45f;
        static readonly float[] Heights = Ends(Size, 130f, 450f, 1500f, 8000f), PodHeights = Ends(PodSize, 190f, 900f, 3500f, 12000f);
        static readonly string[] Leg = { "gearup", "steer", "shock", "spinw" };

        internal static StoreLook Look { get; private set; }
        /// <summary>Plan view with the wings out, white on clear, nose up.</summary>
        internal static Sprite Icon { get; private set; }
        /// <summary>Side view of the stowed drone in lines, nose left, like the weapon pictures of the game.</summary>
        internal static Sprite Drawing { get; private set; }

        internal static void Prepare(Material donorSkin, GameObject bomber) { if (Look == null) Look = new StoreLook(donorSkin, bomber); }

        /// <summary>One renderer from pieces of one finish; local = prefab axes to the axes of the holder.</summary>
        static MeshRenderer Draw(Transform holder, string name, Matrix4x4 local, List<StorePiece> pieces, bool shadow)
        {
            var materials = pieces.Select(p => Look.Get(p.material)).Distinct().ToArray();
            int count = pieces.Sum(p => p.raw.Length / 8), at = 0;
            var verts = new Vector3[count]; var normals = new Vector3[count]; var uv = new Vector2[count];
            var faces = materials.Select(_ => new List<int>()).ToArray();
            foreach (var p in pieces)
            {
                int first = at; var list = faces[Array.IndexOf(materials, Look.Get(p.material))];
                for (int k = 0; k < p.raw.Length; k += 8, at++)
                {
                    verts[at] = local.MultiplyPoint3x4(new Vector3(p.raw[k], p.raw[k + 1], p.raw[k + 2]));
                    normals[at] = local.MultiplyVector(new Vector3(p.raw[k + 3], p.raw[k + 4], p.raw[k + 5])).normalized;
                    uv[at] = new Vector2(p.raw[k + 6], p.raw[k + 7]);
                }
                foreach (int i in p.faces) list.Add(first + i);
            }
            var mesh = new Mesh { name = name, indexFormat = count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.subMeshCount = faces.Length;
            for (int i = 0; i < faces.Length; i++) mesh.SetTriangles(faces[i], i);
            mesh.RecalculateTangents(); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            var go = new GameObject(name) { layer = holder.gameObject.layer };
            go.transform.SetParent(holder, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            if (!shadow) renderer.shadowCastingMode = ShadowCastingMode.Off;
            return renderer;
        }
        static string Finish(StorePiece p) => p.material == "Mech" || p.material == "Palette" ? "Fittings" : p.material == "Store" ? "Paint" : p.material;
        // When a mesh is seen at all: "core" = structure that only shows once a part is gone, "legs" = wells and landing gear, "bay" = inside of the weapon bays.
        static string Shown(StorePiece p, NodeSet rig) => p.tag == "core" || p.tag == "bay" ? p.tag :
            p.tag.StartsWith("well", StringComparison.Ordinal) || rig.Has(p.motion) && Array.IndexOf(Leg, rig.Row(p.motion).control) >= 0 ? "legs" : "";

        static void Group(Transform node, List<Renderer>[] levels, float[] heights, float size)
        {
            var go = new GameObject("Q6_LOD") { layer = node.gameObject.layer };
            go.transform.SetParent(node, false);
            var group = go.AddComponent<LODGroup>();
            // The last level that has art stays until the last distance.
            int n = levels.Length;
            group.SetLODs(levels.Select((l, i) => new LOD(i == n - 1 ? heights[heights.Length - 1] : heights[i], l.ToArray())).ToArray());
            group.localReferencePoint = Vector3.zero;
            group.size = size;
        }

        /// <summary>The flying drone: art on parts and nodes, one LOD group a part, damage look, hulls.</summary>
        internal static void Attach(Aircraft a, Dictionary<string, UnitPart> parts, NodeSet rig, Func<string, Transform> owner)
        {
            var root = a.transform;
            var levels = StoreArt.Levels(File);
            var groups = new Dictionary<Transform, List<Renderer>[]>();
            var skins = parts.Values.ToDictionary(p => p, _ => new List<Renderer>());
            var hidden = new Dictionary<string, List<Renderer>> { ["core"] = new List<Renderer>(), ["legs"] = new List<Renderer>(), ["bay"] = new List<Renderer>() };
            int renderers = 0;
            for (int level = 0; level < levels.Count; level++)
                foreach (var bundle in levels[level].GroupBy(p => (Anchor(p), Finish(p), Shown(p, rig))))
                {
                    var anchor = bundle.Key.Item1; string shown = bundle.Key.Item3;
                    var part = anchor.GetComponentInParent<UnitPart>(true);
                    var r = Draw(anchor, part.name + "_" + anchor.name + "_" + bundle.Key.Item2 + shown + "_" + level, anchor.worldToLocalMatrix * root.localToWorldMatrix, bundle.ToList(),
                        level < 2 && bundle.Key.Item2 == "Paint");
                    if (!groups.TryGetValue(part.transform, out var lists)) groups[part.transform] = lists = levels.Select(_ => new List<Renderer>()).ToArray();
                    lists[level].Add(r);
                    if (bundle.Key.Item2 == "Paint") skins[part].Add(r);
                    if (hidden.TryGetValue(shown, out var some)) { some.Add(r); r.enabled = shown == "legs"; }
                    if (level == 0) renderers++;
                }
            var wings = a.GetComponent<DroneWings>();
            wings.cores = hidden["core"].ToArray(); wings.legs = hidden["legs"].ToArray(); wings.bays = hidden["bay"].ToArray();
            foreach (var g in groups) Group(g.Key, g.Value, Heights, Size);
            foreach (var s in skins)
            {
                var native = Fields.Get<DamageMaterial>(s.Key, "damageMaterial");
                if (native == null) Fields.Set(s.Key, "damageMaterial", native = new DamageMaterial());
                native.renderers = s.Value;
            }
            if (!Icon) { var plain = levels[Mathf.Min(1, levels.Count - 1)]; Icon = Badge(plain, rig); Drawing = Lines(plain, rig); }
            Log.Info($"Q-6 model: {string.Join("/", levels.Select(l => l.Sum(p => p.faces.Length / 3)))} triangles, {renderers} renderers, {groups.Count} LOD groups");

            // The art of a part that itself is the moving thing (outer wing) rides on the part; the hinge node is only the anchor of its joint.
            Transform Anchor(StorePiece p) => p.motion == "Fixed" || !rig.Has(p.motion) && Unknown(p) || rig.Row(p.motion).control == "spread" ? Fixed(p.owner) : rig.Node(p.motion);
            Transform Fixed(string name)
            {
                string node = name.StartsWith("aileron", StringComparison.Ordinal) ? "Elevon" + name.Substring(7) : name.StartsWith("canard", StringComparison.Ordinal) ? "InnerElevon" + name.Substring(6) :
                    name.StartsWith("vstab", StringComparison.Ordinal) ? "Fin" + name.Substring(5) : null;
                return node != null && rig.Has(node) ? rig.Node(node) : owner(name);
            }
            bool Unknown(StorePiece p) => throw new InvalidDataException($"Q-6 art {p.owner}/{p.motion} has no rig row");
        }

        /// <summary>One convex hull a part on the collider of the donor part. The fins are taken raised, all else as drawn.</summary>
        internal static void Hulls(Aircraft a, Dictionary<string, UnitPart> parts, NodeSet rig, Func<string, Transform> owner)
        {
            var root = a.transform;
            var used = new HashSet<Collider>();
            var covered = new HashSet<UnitPart>();
            foreach (var hull in StoreArt.Hulls(File + ".hulls"))
            {
                var t = owner(hull.owner);
                if (!t.TryGetComponent<UnitPart>(out var part)) continue;           // the engine keeps the capsule of the donor
                var fin = hull.owner.StartsWith("vstab", StringComparison.Ordinal) ? rig.Row("Fin" + hull.owner.Substring(5)) : null;
                var mesh = new Mesh { name = "Q6_Collision_" + hull.owner };
                mesh.vertices = hull.points.Select(p => t.InverseTransformPoint(root.TransformPoint(fin == null ? p : NodeSet.Turn(fin, 1f, p)))).ToArray();
                mesh.triangles = hull.faces; mesh.RecalculateBounds();
                var c = t.GetComponents<MeshCollider>().FirstOrDefault(x => !x.isTrigger && !used.Contains(x)) ?? t.gameObject.AddComponent<MeshCollider>();
                c.sharedMesh = null; c.convex = true; c.sharedMesh = mesh; c.enabled = true;
                used.Add(c); covered.Add(part);
            }
            if (covered.Count != parts.Count) throw new InvalidDataException("Q-6 hulls are missing for " + string.Join(", ", parts.Where(p => !covered.Contains(p.Value)).Select(p => p.Key)));
            HullContacts.Dress(a, used);
            foreach (var part in parts.Values)
                foreach (var c in part.GetComponents<Collider>()) if (!used.Contains(c) && !c.isTrigger) c.enabled = false;
        }

        /// <summary>Hull of the pod shell as an own object under its hardpoint. Hits on it count for the hub.</summary>
        internal static GameObject PodHull(Transform root, Transform holder, UnitPart hub)
        {
            var hull = StoreArt.Hulls(PodFile + ".hulls").Single();
            var go = new GameObject("B58_PodHull") { layer = hub.gameObject.layer };
            go.transform.SetParent(holder, false);
            var mesh = new Mesh { name = "B58_PodHull", vertices = Array.ConvertAll(hull.points, p => go.transform.InverseTransformPoint(root.TransformPoint(p))), triangles = hull.faces };
            mesh.RecalculateBounds();
            var c = go.AddComponent<MeshCollider>();
            c.convex = true; c.sharedMesh = mesh;
            HullContacts.Dress(root.GetComponent<Aircraft>(), new[] { c });
            go.AddComponent<PodHull>().hub = hub;
            return go;
        }

        static GameObject stowed;
        /// <summary>The drone as it hangs in the pod: wings back, legs and engine blades left out, doors shut, one renderer a finish and level. The game puts
        /// the mount spawnOffset.y below the origin of the drone. Shared by all pod mounts.</summary>
        internal static GameObject StowedCopy(Transform parent, NodeSet rig, float lift, GameObject holder)
        {
            if (!stowed)
            {
                stowed = new GameObject(Stowed);
                stowed.transform.SetParent(holder.transform, false);
                var levels = StoreArt.Levels(File);
                var lists = levels.Select((pieces, level) => pieces.Where(p => p.owner != "engine" && Shown(p, rig) == "")
                    .GroupBy(Finish).Select(b => (Renderer)Draw(stowed.transform, Stowed + "_" + b.Key + "_" + level, Matrix4x4.Translate(Vector3.up * lift), b.ToList(), false)).ToList()).ToArray();
                Group(stowed.transform, lists, Heights, Size);
            }
            var copy = Object.Instantiate(stowed, parent, false);
            copy.name = Stowed;
            return copy;
        }

        /// <summary>The pod under the hub. Returns the renderers of its skin.</summary>
        internal static List<Renderer> AttachPod(Transform root, NodeSet rig)
        {
            var levels = StoreArt.Levels(PodFile);
            var skin = new List<Renderer>();
            var pod = rig.Node("B58_Pod");
            var lists = levels.Select(_ => new List<Renderer>()).ToArray();
            for (int level = 0; level < levels.Count; level++)
                foreach (var bundle in levels[level].GroupBy(p => (p.motion == "Fixed" ? pod : rig.Node(p.motion), Finish(p))))
                {
                    var anchor = bundle.Key.Item1;
                    var r = Draw(anchor, "Pod_" + anchor.name + "_" + bundle.Key.Item2 + "_" + level, anchor.worldToLocalMatrix * root.localToWorldMatrix, bundle.ToList(), level < 2 && bundle.Key.Item2 == "Paint");
                    lists[level].Add(r);
                    if (bundle.Key.Item2 == "Paint") skin.Add(r);
                }
            Group(pod, lists, PodHeights, PodSize);
            Log.Info($"belly pod model: {string.Join("/", levels.Select(l => l.Sum(p => p.faces.Length / 3)))} triangles, {lists[0].Count} renderers");
            return skin;
        }

        // Square, nose up, longest side about 96 % of the picture, coverage from 2 x 2 samples.
        static Sprite Badge(List<StorePiece> pieces, NodeSet rig)
        {
            const int n = 256, w = n * 2;
            float scale = w * .96f / Mathf.Max(DroneRig.Length, DroneRig.Span), middle = DroneRig.Datum - DroneRig.Length * .5f;
            var mask = new bool[w * w];
            foreach (var p in pieces)
            {
                string side = p.owner.EndsWith("_L", StringComparison.Ordinal) ? "_L" : "_R";
                var wing = p.owner.StartsWith("wing_", StringComparison.Ordinal) || p.owner.StartsWith("aileron_", StringComparison.Ordinal) ? rig.Row("Wing" + side)
                    : rig.Has(p.motion) && rig.Row(p.motion).control == "fins" ? rig.Row(p.motion) : null;
                Vector2 At(int i)
                {
                    var v = new Vector3(p.raw[i * 8], p.raw[i * 8 + 1], p.raw[i * 8 + 2]);
                    if (wing != null) v = NodeSet.Turn(wing, 1f, v);
                    return new Vector2(v.x, v.z - middle) * scale + new Vector2(w * .5f, w * .5f);
                }
                for (int i = 0; i < p.faces.Length; i += 3) Fill(mask, w, At(p.faces[i]), At(p.faces[i + 1]), At(p.faces[i + 2]));
            }
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int i = y * 2 * w + x * 2;
                    int sum = (mask[i] ? 1 : 0) + (mask[i + 1] ? 1 : 0) + (mask[i + w] ? 1 : 0) + (mask[i + w + 1] ? 1 : 0);
                    pixels[y * n + x] = new Color32(255, 255, 255, (byte)(sum * 255 / 4));
                }
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "B58_DRONE_map", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(pixels); tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect);
            sprite.name = tex.name;
            return sprite;
        }
        /// <summary>Borders between the panels that are seen from the left: the nearest piece for every point, a line where the piece changes.</summary>
        static Sprite Lines(List<StorePiece> pieces, NodeSet rig)
        {
            const int n = 512, m = 256, w = n * 2, h = m * 2;
            const float scale = w * .92f / DroneRig.Length, front = DroneRig.Datum, middle = -.30f;
            var seen = new byte[w * h]; var depth = new float[w * h];
            for (int i = 0; i < depth.Length; i++) depth[i] = float.MaxValue;
            var names = new List<string>();
            foreach (var p in pieces)
            {
                if (p.owner == "engine" || Shown(p, rig) != "") continue;
                string name = p.owner + "/" + p.motion;
                int id = names.IndexOf(name);
                if (id < 0) { id = names.Count; names.Add(name); }
                Vector3 At(int i) => new Vector3((front - p.raw[i * 8 + 2]) * scale + w * .04f, (p.raw[i * 8 + 1] - middle) * scale + h * .5f, p.raw[i * 8]);
                for (int i = 0; i < p.faces.Length; i += 3)
                {
                    Vector3 a = At(p.faces[i]), b = At(p.faces[i + 1]), c = At(p.faces[i + 2]);
                    float area = Edge(a, b, c.x, c.y);
                    if (Mathf.Abs(area) < .01f) continue;
                    int y0 = Mathf.Max((int)Mathf.Min(a.y, Mathf.Min(b.y, c.y)), 0), y1 = Mathf.Min((int)Mathf.Max(a.y, Mathf.Max(b.y, c.y)), h - 1);
                    int x0 = Mathf.Max((int)Mathf.Min(a.x, Mathf.Min(b.x, c.x)), 0), x1 = Mathf.Min((int)Mathf.Max(a.x, Mathf.Max(b.x, c.x)), w - 1);
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float u = Edge(b, c, x + .5f, y + .5f) / area, v = Edge(c, a, x + .5f, y + .5f) / area, t = 1f - u - v;
                            if (u < 0f || v < 0f || t < 0f) continue;
                            float z = u * a.z + v * b.z + t * c.z; int at = y * w + x;
                            if (z < depth[at]) { depth[at] = z; seen[at] = (byte)(id + 1); }
                        }
                }
            }
            var line = new bool[w * h];
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    if (seen[i] == seen[i + 1] && seen[i] == seen[i + w]) continue;
                    // Two samples wide on each side: a line of two points in the finished picture.
                    line[i] = line[i + 1] = line[i + w] = line[i + w + 1] = line[i - 1] = line[i - w] = true;
                }
            var pixels = new Color32[n * m];
            for (int y = 0; y < m; y++)
                for (int x = 0; x < n; x++)
                {
                    int i = y * 2 * w + x * 2;
                    int sum = (line[i] ? 1 : 0) + (line[i + 1] ? 1 : 0) + (line[i + w] ? 1 : 0) + (line[i + w + 1] ? 1 : 0);
                    pixels[y * n + x] = new Color32(255, 255, 255, (byte)(sum * 255 / 4));
                }
            var tex = new Texture2D(n, m, TextureFormat.RGBA32, false) { name = "B58_DRONE_weapon", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(pixels); tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, n, m), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect);
            sprite.name = tex.name;
            return sprite;
        }
        static float Edge(Vector2 a, Vector2 b, float x, float y) => (x - a.x) * (b.y - a.y) - (y - a.y) * (b.x - a.x);
        static void Fill(bool[] mask, int w, Vector2 a, Vector2 b, Vector2 c)
        {
            float area = Edge(a, b, c.x, c.y);
            if (Mathf.Abs(area) < .01f) return;
            int y0 = Mathf.Max((int)Mathf.Min(a.y, Mathf.Min(b.y, c.y)), 0), y1 = Mathf.Min((int)Mathf.Max(a.y, Mathf.Max(b.y, c.y)), w - 1);
            int x0 = Mathf.Max((int)Mathf.Min(a.x, Mathf.Min(b.x, c.x)), 0), x1 = Mathf.Min((int)Mathf.Max(a.x, Mathf.Max(b.x, c.x)), w - 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + .5f, py = y + .5f;
                    if (!mask[y * w + x] && Edge(a, b, px, py) * area >= 0f && Edge(b, c, px, py) * area >= 0f && Edge(c, a, px, py) * area >= 0f) mask[y * w + x] = true;
                }
        }
    }
}
