using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace YF23
{
    /// <summary>Reads the packed meshes and hulls, binds them to parts and rig nodes, builds the LOD groups.</summary>
    internal sealed class Model
    {
        // Relative screen height at which LOD0, 1, 2 and 3 end, for the length of the aircraft and not of the part, so every
        // piece changes at the same distance. The game's High setting runs with a detail factor of 2, which doubles every distance: with .0535
        // the full model of an F-35A was still drawn 590 m away and six of them cost 1.6 ms (measured on 24 December).
        // These end at about 110 m, 870 m, 3.5 km and 23 km with that factor, at a field of view of 60 degrees.
        const float Size = 16f;
        static readonly float[] Heights = { .25f, .032f, .008f, .0012f };
        // Levers, lettering, lamps and display faces: LOD0 only in the cockpit and within 70 m, nothing beyond 550 m.
        static readonly float[] Cabin = { .40f, .16f, .05f, .049f };
        // The seat stays visible through the glass, but its cushions and buckles are for close views.
        static readonly float[] Seat = { .40f, .032f, .008f, .0012f };
        static readonly string[] Files = { "YF23.game", "YF23_LOD1.game", "YF23_LOD2.game", "YF23_LOD3.game" };

        readonly Airframe frame;
        readonly Aircraft aircraft;
        readonly Paintwork look;
        readonly Interior.Maker unseen = new Interior.Maker();
        readonly Dictionary<(Transform node, float[] heights), List<Renderer>[]> lods = new Dictionary<(Transform, float[]), List<Renderer>[]>();
        readonly Dictionary<UnitPart, List<MeshRenderer>> worn = new Dictionary<UnitPart, List<MeshRenderer>>();

        /// <summary>Lit faces of the cockpit by material name (names of Cockpit.Faces). Filled by Attach.</summary>
        internal static readonly Dictionary<string, MeshRenderer> Screens = new Dictionary<string, MeshRenderer>();

        internal Model(Airframe frame, Aircraft aircraft, Material donorSkin)
        {
            this.frame = frame; this.aircraft = aircraft; look = new Paintwork(donorSkin);
        }

        static string Text(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
        static Vector3 Vector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        static BinaryReader Open(string file, string signature)
        {
            var r = new BinaryReader(File.OpenRead(Path.Combine(Plugin.DirectoryPath, file)));
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != signature || r.ReadInt32() != 1)
            {
                r.Dispose();
                throw new InvalidDataException(file);
            }
            return r;
        }

        /// <summary>figures = the renderers of the seated pilot. They need their place before the LOD groups are built.</summary>
        internal void Attach(IEnumerable<Renderer> figures)
        {
            var clock = Stopwatch.StartNew();
            Screens.Clear();
            var triangles = new int[Files.Length];
            for (int level = 0; level < Files.Length; level++)
            {
                using var r = Open(Files[level], "Y23G");
                int count = r.ReadInt32();
                unseen.Level(count);
                for (int i = 0; i < count; i++) triangles[level] += ReadMesh(r, level);
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing art data in " + Files[level]);
            }
            AddFigures(figures);
            foreach (var pair in lods)
            {
                var node = new GameObject("YF23_LOD");
                node.layer = pair.Key.node.gameObject.layer;
                node.transform.SetParent(pair.Key.node, false);
                var group = node.AddComponent<LODGroup>();
                group.SetLODs(pair.Value.Select((list, i) => new LOD(pair.Key.heights[i], list.ToArray())).ToArray());
                group.localReferencePoint = Vector3.zero;
                group.size = Size;
            }
            foreach (var face in Cockpit.Faces)
                if (!Screens.ContainsKey(face.name)) throw new InvalidDataException("YF-23 display face missing: " + face.name);
            Displays.Install(aircraft);
            VideoDisplay.Install(aircraft, Displays.CameraScreen);
            BindDamage();
            unseen.Install(aircraft, frame.parts.Values);
            Rigging.Log($"YF-23 model: {triangles[0]}/{triangles[1]}/{triangles[2]}/{triangles[3]} triangles, {lods.Values.Sum(l => l.Sum(x => x.Count))} renderers, " +
                $"{lods.Count} LOD groups, skin {(look.Native ? "AircraftSkin" : "URP Lit")}, {clock.ElapsedMilliseconds} ms (maps {look.Milliseconds} ms)");
        }

        // Pieces that leave the aircraft on their own keep their own LOD group. Everything else is switched with its part.
        // The fixed Mech of the cockpit stays with the part: the avionics behind the skin and the cabin walls share that mesh.
        static (Transform, float[]) Group(Transform anchor, UnitPart part, string owner, string motion, string material)
        {
            for (var t = anchor; t && t != part.transform; t = t.parent)
                if (t.name == PilotSeat.LidNode) return (t, Heights);
                else if (t.name == PilotSeat.SeatNode) return (t, Seat);
            bool cabin = owner == "cockpit" && material != "Paint" && material != "Lining" && material != "Amber" && (motion != "Fixed" || material != "Mech");
            return (part.transform, cabin ? Cabin : Heights);
        }

        List<Renderer>[] Levels((Transform, float[]) group)
        {
            if (!lods.TryGetValue(group, out var lists))
                lods[group] = lists = Files.Select(_ => new List<Renderer>()).ToArray();
            return lists;
        }

        // The art is drawn with every node at rest. A node that is already posed here would keep the art out of place by that
        // angle for good, so this must show in the log (the QA run fails on it).
        readonly HashSet<Transform> flush = new HashSet<Transform>();
        void Flush(Transform anchor, UnitPart part, string owner, string motion)
        {
            for (var t = anchor; t && t != part.transform; t = t.parent)
            {
                if (!flush.Add(t)) return;
                if (!Rigging.IsRow(t.name) || Quaternion.Angle(t.localRotation, Quaternion.identity) < .01f && t.localPosition.sqrMagnitude < 1e-8f) continue;
                Log.Error($"rig node {t.name} is not at rest while the art of {owner}/{motion} is bound to it");
            }
        }

        int ReadMesh(BinaryReader r, int level)
        {
            string owner = Text(r), motion = Text(r), material = Text(r);
            r.ReadBytes(24); // colour, metal and smoothness of the review tools; Paintwork owns the finish here
            var anchor = frame.Owner(owner, motion);
            var part = anchor.GetComponentInParent<UnitPart>(true);
            if (!part) throw new InvalidDataException($"{owner}/{motion} is not carried by any part");
            if (part.name != owner) Rigging.Log($"art of {owner}/{motion} rides on part {part.name}");
            Flush(anchor, part, owner, motion);
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            var raw = new float[nv * 8]; Buffer.BlockCopy(r.ReadBytes(nv * 32), 0, raw, 0, nv * 32);
            var indices = new int[ni]; Buffer.BlockCopy(r.ReadBytes(ni * 4), 0, indices, 0, ni * 4);
            var pieces = unseen.Next(indices, level);
            // Each mesh is stored in the coordinates of the node that carries it, read in the build pose.
            var local = anchor.worldToLocalMatrix * aircraft.transform.localToWorldMatrix;
            var verts = new Vector3[nv]; var normals = new Vector3[nv]; var uv = new Vector2[nv];
            bool pane = material == "Amber" && owner == "cockpit";      // the lid and the fixed windscreen ahead of its bow
            for (int i = 0, k = 0; i < nv; i++, k += 8)
            {
                verts[i] = local.MultiplyPoint3x4(new Vector3(raw[k], raw[k + 1], raw[k + 2]));
                normals[i] = local.MultiplyVector(new Vector3(raw[k + 3], raw[k + 4], raw[k + 5])).normalized;
                uv[i] = pane ? GlassMap(raw[k], raw[k + 1], raw[k + 2]) : new Vector2(raw[k + 6], raw[k + 7]);
            }
            string name = owner + "_" + motion + "_" + material + "_" + level;
            if (level == 2 && motion == PilotSeat.LidNode)
                for (int i = 0, k = 0; i < nv; i++, k += 8) lid.Add(new Vector3(raw[k], raw[k + 1], raw[k + 2]));
            if (level == 1) frame.panel.Add(owner, raw, indices);
            if (pane)
            {
                // Two faces of the glass, two finishes. Weathering exchanges the outer one, which then shows the cracks from both sides.
                Draw(name, verts, normals, uv, Side(raw, indices, true), material, look.Glass[0], anchor, part, owner, motion, level);
                var inner = Side(raw, indices, false);
                if (inner.Length > 0) Draw(name + "_in", verts, normals, uv, inner, material, look.Inside, anchor, part, owner, motion, level);
            }
            else
            {
                var finish = material == "Palette" && motion.StartsWith("YF23Lamp", StringComparison.Ordinal) ? look.Lamps[0] : look.Get(material);
                foreach (var piece in pieces)
                {
                    // Hardware that cannot be seen on a whole aircraft gets renderers of its own (Interior).
                    Vector3[] at = verts, facing = normals; var map = uv; var corners = piece.indices;
                    if (pieces.Count > 1) Interior.Maker.Pack(ref at, ref facing, ref map, ref corners);
                    unseen.Add(Draw(name + piece.suffix, at, facing, map, corners, material, finish, anchor, part, owner, motion, level), piece);
                }
            }
            if (material == "Paint" && level < 2)
            {
                // Inside of the skin: the shader draws outer faces only, so a line of sight through two tears would leave the
                // aircraft. Weathering shows this layer on hurt or detached parts; on a sound aircraft it is off and costs nothing.
                var turned = new int[indices.Length];
                for (int i = 0; i < turned.Length; i += 3) { turned[i] = indices[i]; turned[i + 1] = indices[i + 2]; turned[i + 2] = indices[i + 1]; }
                for (int i = 0; i < nv; i++) normals[i] = -normals[i];
                Draw(name + "_lining", verts, normals, uv, turned, "Lining", look.Lining, anchor, part, owner, motion, level);
            }
            return indices.Length / 3;
        }

        MeshRenderer Draw(string name, Vector3[] verts, Vector3[] normals, Vector2[] uv, int[] indices, string material, Material finish,
            Transform anchor, UnitPart part, string owner, string motion, int level)
        {
            var mesh = new Mesh { name = name, indexFormat = verts.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.triangles = indices;
            if (material == "Paint" || material == "Mech") mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            var go = new GameObject(name) { layer = anchor.gameObject.layer };
            go.transform.SetParent(anchor, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = finish;
            if (material == "Lining") renderer.enabled = false;
            if (level == 3 || material != "Paint" && material != "Mech") renderer.shadowCastingMode = ShadowCastingMode.Off;
            Levels(Group(anchor, part, owner, motion, material))[level].Add(renderer);
            if (material.StartsWith("Screen", StringComparison.Ordinal))
            {
                if (level == 0) Screens.Add(material, renderer);
            }
            else if (finish != look.Inside)
            {
                if (!worn.TryGetValue(part, out var list)) worn[part] = list = new List<MeshRenderer>();
                list.Add(renderer);
            }
            return renderer;
        }

        // Crack pattern: around an axis in the cabin and along it, 1.6 m per tile, fitted to the master surface of the canopy
        // (Source/Art/shape.py). The clean pane has no texture.
        const float GlassAxis = .40f, GlassArc = .80f;
        static Vector2 GlassMap(float x, float y, float z) => new Vector2(Mathf.Atan2(x, y - GlassAxis) * GlassArc / 1.6f + .5f, z / 1.6f);

        // Faces that look away from the cabin axis, without the bevels that point at the eye, or the faces of the inner shell.
        static int[] Side(float[] raw, int[] tri, bool outside)
        {
            var kept = new List<int>(tri.Length);
            Vector3 At(int i) => new Vector3(raw[i * 8], raw[i * 8 + 1], raw[i * 8 + 2]);
            var eye = Cockpit.PilotEye;
            for (int i = 0; i < tri.Length; i += 3)
            {
                Vector3 a = At(tri[i]), b = At(tri[i + 1]), c = At(tri[i + 2]), mid = (a + b + c) / 3f, normal = Vector3.Cross(b - a, c - a);
                var axis = new Vector3(0f, eye.y, Mathf.Clamp(mid.z, eye.z - .8f, eye.z));
                bool away = Vector3.Dot(normal, mid - axis) > 0f, seen = Vector3.Dot(normal, eye - mid) > 0f;
                if (outside ? !away || seen : away || !seen) continue;
                kept.Add(tri[i]); kept.Add(tri[i + 1]); kept.Add(tri[i + 2]);
            }
            if (outside && kept.Count == 0) throw new InvalidDataException("YF-23 glazing has no outward faces");
            return kept.ToArray();
        }

        // The game writes _HitPoints to the first material of every renderer in this list. On the Lit route the list stays
        // empty, because each write would give the renderer a private copy of a material that Weathering exchanges.
        void BindDamage()
        {
            foreach (var part in frame.parts.Values)
            {
                var native = Fields.Get<DamageMaterial>(part, "damageMaterial");
                if (native == null) Fields.Set(part, "damageMaterial", native = new DamageMaterial());
                native.renderers = look.Native && worn.TryGetValue(part, out var list)
                    ? list.Where(m => m.sharedMaterial == look.Skin).Cast<Renderer>().ToList() : new List<Renderer>();
            }
            Weathering.Install(aircraft, look, worn);
        }

        /// <summary>The seated figure is a skinned mesh without a LOD of its own. As on the stock fighters it is drawn in LOD0 only.</summary>
        void AddFigures(IEnumerable<Renderer> figures)
        {
            var levels = Levels((frame.parts["cockpit"].transform, Heights));
            foreach (var r in figures) levels[0].Add(r);
        }

        /// <summary>Convex body of the released lid: the outermost points of its LOD2 art, in the axes of the node that flies off.</summary>
        internal Mesh LidHull(Transform body)
        {
            var points = lid.Distinct().Select(p => body.InverseTransformPoint(frame.World(p))).ToArray();
            if (points.Length < 8) throw new InvalidDataException("YF-23 lid has no art for its collider");
            var chosen = new HashSet<int>();
            const int directions = 60;
            for (int k = 0; k < directions; k++)
            {
                float y = 1f - (k + .5f) * 2f / directions, r = Mathf.Sqrt(1f - y * y), turn = k * 2.3999632f;
                var way = new Vector3(Mathf.Cos(turn) * r, y, Mathf.Sin(turn) * r);
                int best = 0;
                for (int i = 1; i < points.Length; i++) if (Vector3.Dot(points[i], way) > Vector3.Dot(points[best], way)) best = i;
                chosen.Add(best);
            }
            var corners = chosen.Select(i => points[i]).ToArray();
            // Only the points count for a convex collider; the triangles just have to use all of them.
            var mesh = new Mesh { name = "YF23_Collision_lid", vertices = corners };
            mesh.triangles = Enumerable.Range(0, corners.Length - 2).SelectMany(i => new[] { i, i + 1, i + 2 }).ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }
        readonly List<Vector3> lid = new List<Vector3>();

        internal void BindColliders()
        {
            using var r = Open("YF23.hulls", "Y23C");
            var owned = new HashSet<Collider>();
            var covered = new HashSet<string>();
            int count = r.ReadInt32();
            for (int k = 0; k < count; k++)
            {
                string shape = Text(r);
                int suffix = shape.IndexOf('.');
                string owner = suffix < 0 ? shape : shape.Substring(0, suffix);
                covered.Add(owner);
                var anchor = frame.ColliderOwner(owner);
                int n = r.ReadInt32(), ni = r.ReadInt32();
                var points = new Vector3[n]; var tris = new int[ni];
                for (int j = 0; j < n; j++) points[j] = anchor.InverseTransformPoint(frame.World(Vector(r)));
                for (int j = 0; j < ni; j++) tris[j] = r.ReadInt32();
                var mesh = new Mesh { name = "YF23_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                owned.Add(collider);
            }
            if (covered.Count != frame.parts.Count) throw new InvalidDataException($"YF-23 hulls cover {covered.Count} of {frame.parts.Count} parts");
            // Native contact hulls are replaced on their original unit parts.
            // Functional sensor triggers and landing-gear contacts stay with their native components.
            foreach (var part in aircraft.GetComponentsInChildren<UnitPart>(true))
                foreach (var collider in part.GetComponents<Collider>())
                    if (!owned.Contains(collider) && !collider.isTrigger) collider.enabled = false;
            var contacts = aircraft.gameObject.AddComponent<HullContacts>();
            contacts.shapes = aircraft.GetComponentsInChildren<Collider>(true)
                .Where(c => !c.isTrigger && (c.enabled || c.GetComponent<LandingGear>())).ToArray();
            contacts.owners = contacts.shapes.Select(c => c.GetComponentInParent<UnitPart>(true)).ToArray();
            contacts.legs = aircraft.GetComponentsInChildren<LandingGear>(true);
            contacts.legShapes = contacts.legs.Select(g => Fields.Get<Collider>(g, "gearCollider")).ToArray();
        }
    }

    /// <summary>
    /// Every finish of the aircraft, one shared instance each. Two skin routes read the same six paint maps (TexturePack,
    /// 8192 x 4096 and 4096 x 2048):
    /// Native = clone of the donor's Shader Graphs/AircraftSkin, whose damage look the game drives per part;
    /// otherwise URP Lit with normal, metal-smooth and AO maps and four worn stages that Weathering exchanges.
    /// Config [Look] Skin = native | lit. Native falls back to Lit when the shader or one of its slots is missing.
    /// </summary>
    internal sealed class Paintwork
    {
        const string SkinShader = "Shader Graphs/AircraftSkin";
        static readonly string[] SkinSlots = { "_Basecolor", "_Livery", "_BasecolorDmg", "_Normal", "_NormalDmg", "_Metallic", "_AO" };
        // Smoothness of the native skin = max(map, _Glossiness), read in the compiled shader of the game: 0 shows the map as painted,
        // .5 would lift the whole aircraft to a flat .5. 50 of the 56 stock liveries have 0, the glossiest .5.
        const float SkinGloss = 0f;

        internal bool Native { get; private set; }
        internal long Milliseconds { get; private set; }
        /// <summary>Clean outside skin. On the Lit route equal to Paint[0].</summary>
        internal Material Skin { get; private set; }
        /// <summary>Clean, light, heavy, burnt. Paint is null on the native route; Glass has three stages.</summary>
        internal Material[] Paint { get; private set; }
        internal Material[] Mech { get; private set; }
        internal Material[] Palette { get; private set; }
        /// <summary>Lit lenses of the warning lamps (nodes YF23Lamp*): the palette with a light of its own that does not follow the hour.</summary>
        internal Material[] Lamps { get; private set; }
        internal Material[] Glass { get; private set; }
        /// <summary>Inner face of the canopy: a trace of gold and a faint reflection for the pilot. It has no worn stages.</summary>
        internal Material Inside { get; private set; }
        /// <summary>Back of the skin, seen through tears: dark primer without maps.</summary>
        internal Material Lining { get; private set; }
        readonly Dictionary<string, Material> screens = new Dictionary<string, Material>();
        readonly Shader lit;

        internal static Material FindDonorSkin(Aircraft a) => a.GetComponentsInChildren<Renderer>(true)
            .SelectMany(r => r.sharedMaterials).FirstOrDefault(m => m && m.shader && m.shader.name == SkinShader);

        internal Paintwork(Material donorSkin)
        {
            var clock = Stopwatch.StartNew();
            lit = Shader.Find("Universal Render Pipeline/Lit");
            if (!lit) throw new InvalidDataException("URP Lit is not available");
            string wish = Plugin.Instance.Config.Bind("Look", "Skin", "native",
                "native = the game's own aircraft skin shader with per-part damage; lit = URP Lit with staged wear").Value;
            Native = wish != "lit" && donorSkin && SkinSlots.All(donorSkin.HasProperty) && donorSkin.HasProperty("_HitPoints") && donorSkin.HasProperty("_Glossiness");
            if (!Native && wish != "lit") Rigging.Log("YF-23: AircraftSkin is not usable here, the skin uses URP Lit");
            if (Native)
            {
                Skin = new Material(donorSkin) { name = "YF23_Skin" };
                var paint = TexturePack.Load("YF23_paint", false);
                Skin.SetTexture("_Basecolor", paint); Skin.SetTexture("_Livery", paint);
                Skin.SetTexture("_BasecolorDmg", TexturePack.Load("YF23_paint_dmg", false));
                Skin.SetTexture("_Normal", TexturePack.Load("YF23_paint_n", true));
                Skin.SetTexture("_NormalDmg", TexturePack.Load("YF23_paint_ndmg", true));
                Skin.SetTexture("_Metallic", TexturePack.Load("YF23_paint_ms", true));
                Skin.SetTexture("_AO", TexturePack.Load("YF23_paint_ao", true));
                Skin.SetFloat("_HitPoints", 100f); Skin.SetFloat("_Glossiness", SkinGloss);
            }
            else
            {
                var colour = TexturePack.Read("YF23_paint", true); var damage = TexturePack.Read("YF23_paint_dmg", true);
                Skin = Mapped("YF23_Paint", TexturePack.Upload(colour, false, false), TexturePack.Load("YF23_paint_n", true),
                    TexturePack.Load("YF23_paint_ms", true), TexturePack.Load("YF23_paint_ao", true));
                Paint = DamageFinishes.Paint(Skin, colour, damage, TexturePack.Load("YF23_paint_ndmg", true));
            }
            var sheet = TexturePack.Read("YF23_mech", true);
            Mech = DamageFinishes.Hardware(Mapped("YF23_Mech", TexturePack.Upload(sheet, false, true), TexturePack.Load("YF23_mech_n", true, true),
                TexturePack.Load("YF23_mech_ms", true, true), TexturePack.Load("YF23_mech_ao", true, true)), sheet);
            TexturePack.Release();
            Palette = DamageFinishes.Swatches(Swatch(out var lens));
            Lamps = DamageFinishes.Lenses(Palette, lens, LampLevel);
            Glass = Glazing();
            Lining = Plain("YF23_Lining", new Color(.105f, .110f, .085f), .18f);
            Milliseconds = clock.ElapsedMilliseconds;
        }

        internal Material Get(string name)
        {
            switch (name)
            {
                case "Paint": return Skin;
                case "Mech": return Mech[0];
                case "Palette": return Palette[0];
                case "Amber": return Glass[0];
            }
            if (!name.StartsWith("Screen", StringComparison.Ordinal)) throw new InvalidDataException("Unknown YF-23 material " + name);
            if (screens.TryGetValue(name, out var face)) return face;
            face = Plain(name, new Color(.008f, .023f, .028f, 1f), .18f);
            return screens[name] = face;
        }

        // 0.35 draws its clouds after the scene. CloudAware/Lit is URP Lit with the same properties whose clear surfaces fade with a cloud in front; the
        // stock cockpit glass moved to it. The plain shader would paint our panes over every cloud. The player has the variant of the clean glass in both
        // shaders, that of the cracked glass only in the plain one.
        static Shader Clouded(Shader plain)
        {
            var own = Shader.Find("CloudAware/Lit");
            return own && own.isSupported && own.FindPropertyIndex("_Surface") >= 0 && own.FindPropertyIndex("_BaseColor") >= 0 ? own : plain;
        }
        Material Plain(string name, Color color, float smooth, Shader shader = null)
        {
            var mat = new Material(shader ? shader : lit) { name = name };
            mat.color = color; mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Metallic", 0f); mat.SetFloat("_Smoothness", smooth);
            return mat;
        }

        // Keyword set of 67 stock materials, so the variant is in the player: metal-smooth + normal + occlusion, no emission.
        Material Mapped(string name, Texture2D color, Texture2D normal, Texture2D surface, Texture2D occlusion)
        {
            var mat = Plain(name, Color.white, 1f);
            mat.mainTexture = color; mat.SetTexture("_BaseMap", color);
            mat.SetTexture("_BumpMap", normal); mat.SetFloat("_BumpScale", 1f); mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_MetallicGlossMap", surface); mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.SetTexture("_OcclusionMap", occlusion); mat.SetFloat("_OcclusionStrength", 1f); mat.EnableKeyword("_OCCLUSIONMAP");
            return mat;
        }

        // Swatches for lettering and small coloured parts. Blue of the surface sheet = legend backlight. This pair of keywords
        // was seen lit in the sibling aircraft; together with a gloss map the variant is not in the player and stays dark.
        // One panel lamp feeds every legend, so its weight ends at 112. Weathering.Backlight sets the level by the hour.
        const int LegendWeight = 112;
        static readonly Color LampLevel = new Color(.39f, .44f, .41f, 1f);
        Material Swatch(out Texture2D lens)
        {
            var mat = Plain("YF23_Palette", Color.white, .30f);
            var ink = Sheet("YF23_colors.png", false); var glow = Sheet("YF23_surface.png", true);
            mat.mainTexture = ink; mat.SetTexture("_BaseMap", ink);
            var pixels = ink.GetPixels32(); var mask = glow.GetPixels32();
            if (pixels.Length != mask.Length) throw new InvalidDataException("YF-23 palette sheets differ in size");
            Texture2D Light(string name, int most)
            {
                var lit = new Color32[pixels.Length];
                for (int i = 0; i < pixels.Length; i++)
                {
                    int w = Math.Min(mask[i].b, most);
                    lit[i] = new Color32((byte)(pixels[i].r * w / 255), (byte)(pixels[i].g * w / 255), (byte)(pixels[i].b * w / 255), 255);
                }
                var t = new Texture2D(ink.width, ink.height, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                t.SetPixels32(lit); t.Apply(false, true);
                return t;
            }
            lens = Light("YF23_lamps", 255);
            mat.SetTexture("_EmissionMap", Light("YF23_legends", LegendWeight)); mat.SetColor("_EmissionColor", Color.white * Weathering.Day);
            Object.Destroy(glow);
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.shaderKeywords = new[] { "_EMISSION", "_SPECULARHIGHLIGHTS_OFF" };
            return mat;
        }

        // Clean glass has the keywords and settings of the stock material glass_int. The coating of the real canopy is a thin metal
        // film: a quarter metallic with a gold base gives gold reflections (r .17 g .13 b .07 head on), while the own colour stays
        // faint, so the cabin behind keeps 60 % of its light and does not go black. One face looks out, one looks in.
        // Cracked panes are drawn from both sides, without reflections that would veil the view; their keywords are those of
        // Fighter1_nozzle_glow, with black emission.
        Material[] Glazing()
        {
            var sky = Clouded(lit);
            Material Pane(string name, Color color, float smooth, float metal, CullMode cull, Shader shader = null)
            {
                var mat = Plain(name, color, smooth, shader);
                mat.SetFloat("_Metallic", metal);
                mat.SetFloat("_Surface", 1f); mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", (float)cull);
                mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha); mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.SetShaderPassEnabled("ShadowCaster", false);
                return mat;
            }
            Material Clear(string name, Color color, float smooth, float metal, int queue)
            {
                var mat = Pane(name, color, smooth, metal, CullMode.Back, sky);
                mat.SetFloat("_SrcBlend", (float)BlendMode.One); mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                mat.SetFloat("_BlendModePreserveSpecular", 1f);
                mat.shaderKeywords = new[] { "_ALPHAPREMULTIPLY_ON", "_SURFACE_TYPE_TRANSPARENT" };
                mat.renderQueue = queue;
                return mat;
            }
            var clean = Clear("YF23_Glass", new Color(.55f, .40f, .17f, .16f), .92f, .25f, 2950);
            Inside = Clear("YF23_Glass_In", new Color(.62f, .50f, .27f, .035f), .45f, 0f, 3050);
            var broken = Pane("YF23_Glass", Color.white, .5f, 0f, CullMode.Off);
            broken.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); broken.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            broken.SetFloat("_BlendModePreserveSpecular", 0f);
            broken.SetFloat("_SpecularHighlights", 0f); broken.SetFloat("_EnvironmentReflections", 0f);
            broken.SetColor("_EmissionColor", Color.black);
            broken.shaderKeywords = new[] { "_EMISSION", "_ENVIRONMENTREFLECTIONS_OFF", "_SPECULARHIGHLIGHTS_OFF", "_SURFACE_TYPE_TRANSPARENT" };
            broken.renderQueue = (int)RenderQueue.Transparent;
            var cracked = DamageFinishes.BuildCrackedGlass(broken);
            Object.Destroy(broken);
            return new[] { clean, cracked[0], cracked[1] };
        }

        static byte[] Read(string file)
        {
            var path = Path.Combine(Plugin.DirectoryPath, file);
            if (!File.Exists(path)) throw new FileNotFoundException("YF-23 map missing", path);
            return File.ReadAllBytes(path);
        }

        static Texture2D Sheet(string file, bool linear)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear) { name = file, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (!t.LoadImage(Read(file), false)) throw new InvalidDataException(file);
            return t;
        }
    }
}
