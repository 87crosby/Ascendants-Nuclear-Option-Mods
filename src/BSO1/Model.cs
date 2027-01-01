using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BSO1
{
    /// <summary>Reads the packed meshes and hulls, binds them to parts and rig nodes, builds the LOD groups.</summary>
    internal sealed class Model
    {
        // Relative screen height at which LOD0, 1, 2 and 3 end, for the length of the aircraft and not of the part, so every piece changes
        // at the same distance. The game runs with a LOD bias of 2: about 350, 1300, 4800 m and 75 km at 60 degrees.
        const float Size = 61.3f;
        static readonly float[] Heights = { .30f, .082f, .022f, .0014f };
        // Interior art ends at 120 m, whatever its level.
        const float InteriorHeight = .88f;
        const string InteriorName = "BSO1_Interior";
        // Polished swatches of a mesh get a renderer of their own from this area on, m^2. Smaller ones stay in the palette.
        const float PolishedFrom = .05f;
        static readonly string[] Files = { "BSO1.game", "BSO1_LOD1.game", "BSO1_LOD2.game", "BSO1_LOD3.game" };

        readonly Airframe frame;
        readonly Aircraft aircraft;
        readonly Paintwork look;
        readonly Dictionary<Transform, List<Renderer>[]> lods = new Dictionary<Transform, List<Renderer>[]>();
        readonly Dictionary<UnitPart, List<MeshRenderer>> worn = new Dictionary<UnitPart, List<MeshRenderer>>();

        /// <summary>Lit faces of the cockpit by material name (names of Cockpit.Faces). Filled by Attach.</summary>
        internal static readonly Dictionary<string, MeshRenderer> Screens = new Dictionary<string, MeshRenderer>();

        // Art that is no part of the airframe but comes with a loadout item. It has an owner name in the mesh and hull files like a part.
        static readonly HashSet<string> OptionNames = new HashSet<string> { "radarfin" };
        static readonly Dictionary<string, GameObject> options = new Dictionary<string, GameObject>();
        /// <summary>Drawn and hulled art of a loadout item, in aircraft coordinates about its own origin, with LOD group and one convex MeshCollider.
        /// It rests in the inactive prefab library: clone it. Ready after Attach and BindColliders.</summary>
        internal static GameObject Option(string name) => options.TryGetValue(name, out var o) && o && o.GetComponent<MeshCollider>() ? o
            : throw new InvalidDataException("BSO-1 art files hold no option " + name);
        Transform OptionRoot(string name)
        {
            if (options.TryGetValue(name, out var root) && root) return root.transform;
            root = new GameObject("BSO1_Option_" + name) { layer = aircraft.gameObject.layer };
            root.transform.SetParent(aircraft.transform.parent, false);
            root.transform.SetPositionAndRotation(aircraft.transform.position, aircraft.transform.rotation);
            options[name] = root;
            return root.transform;
        }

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

        /// <summary>front, aft = the renderers of the seated crew. They need their place before the LOD groups are built.</summary>
        internal void Attach(IEnumerable<Renderer> front, IEnumerable<Renderer> aft)
        {
            var clock = Stopwatch.StartNew();
            Screens.Clear(); options.Clear();
            var triangles = new int[Files.Length];
            for (int level = 0; level < Files.Length; level++)
            {
                using var r = Open(Files[level], "BSOG");
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++) triangles[level] += ReadMesh(r, level);
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing art data in " + Files[level]);
            }
            AddFigures(front, aft);
            foreach (var pair in lods)
            {
                var node = new GameObject("BSO1_LOD");
                node.layer = pair.Key.gameObject.layer;
                node.transform.SetParent(pair.Key, false);
                var group = node.AddComponent<LODGroup>();
                bool inside = pair.Key.name == InteriorName;
                // The heights of one group have to fall from level to level.
                group.SetLODs(pair.Value.Select((list, i) => new LOD(inside ? InteriorHeight * (1f - .001f * i) : Heights[i], list.ToArray())).ToArray());
                group.localReferencePoint = Vector3.zero;
                group.size = Size;
            }
            foreach (var face in Cockpit.Faces)
                if (!Screens.ContainsKey(face.name)) throw new InvalidDataException("BSO-1 display face missing: " + face.name);
            Displays.Install(aircraft);
            VideoDisplay.Install(aircraft);
            BindDamage();
            Rigging.Log($"BSO-1 model: {triangles[0]}/{triangles[1]}/{triangles[2]}/{triangles[3]} triangles, {lods.Values.Sum(l => l.Sum(x => x.Count))} renderers, " +
                $"{lods.Count} LOD groups, skin {(look.Native ? "AircraftSkin" : "URP Lit")}, {clock.ElapsedMilliseconds} ms (maps {look.Milliseconds} ms)");
        }

        // Every mesh is switched with its part, interior art by a group of its own on the same part.
        static Transform Carrier(UnitPart part, bool interior)
        {
            if (!interior) return part.transform;
            var node = part.transform.Find(InteriorName);
            if (node) return node;
            node = new GameObject(InteriorName) { layer = part.gameObject.layer }.transform;
            node.SetParent(part.transform, false);
            return node;
        }

        List<Renderer>[] Levels(Transform carrier)
        {
            if (!lods.TryGetValue(carrier, out var lists))
                lods[carrier] = lists = Files.Select(_ => new List<Renderer>()).ToArray();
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
                UnityEngine.Debug.LogError($"[BSO-1] rig node {t.name} is not at rest while the art of {owner}/{motion} is bound to it");
            }
        }

        int ReadMesh(BinaryReader r, int level)
        {
            string owner = Text(r), motion = Text(r), material = Text(r);
            r.ReadBytes(24); // colour, metal and smoothness of the review tools; Paintwork owns the finish here
            bool option = OptionNames.Contains(owner);
            var anchor = option ? OptionRoot(owner) : frame.Owner(owner, motion);
            bool interior = !option && Airframe.Interior(motion);
            var part = option ? null : anchor.GetComponentInParent<UnitPart>(true);
            if (option && motion != "Fixed") throw new InvalidDataException($"{owner}/{motion}: a loadout item has no moving art");
            if (!option)
            {
                if (!part) throw new InvalidDataException($"{owner}/{motion} is not carried by any part");
                if (part.name != owner) Rigging.Log($"art of {owner}/{motion} rides on part {part.name}");
                Flush(anchor, part, owner, motion);
            }
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            var raw = new float[nv * 8]; Buffer.BlockCopy(r.ReadBytes(nv * 32), 0, raw, 0, nv * 32);
            var indices = new int[ni]; Buffer.BlockCopy(r.ReadBytes(ni * 4), 0, indices, 0, ni * 4);
            // Each mesh is stored in the coordinates of the node that carries it, read in the build pose.
            var local = anchor.worldToLocalMatrix * aircraft.transform.localToWorldMatrix;
            var verts = new Vector3[nv]; var normals = new Vector3[nv]; var uv = new Vector2[nv];
            bool pane = material == "Amber" && owner == "cockpit";
            for (int i = 0, k = 0; i < nv; i++, k += 8)
            {
                verts[i] = local.MultiplyPoint3x4(new Vector3(raw[k], raw[k + 1], raw[k + 2]));
                normals[i] = local.MultiplyVector(new Vector3(raw[k + 3], raw[k + 4], raw[k + 5])).normalized;
                uv[i] = pane ? GlassMap(raw[k], raw[k + 1], raw[k + 2]) : new Vector2(raw[k + 6], raw[k + 7]);
            }
            // The combiner glass of the head-up display (BSO1InHud) is interior art and is seen from both sides.
            bool combiner = pane && interior;
            if (pane && !interior) indices = OutwardOnly(raw, indices, name: owner + "/" + motion + " " + level);
            string name = owner + "_" + motion + "_" + material + "_" + level;
            bool mapped = material == "Paint" || material == "Mech", wheel = motion == "wheel_F" || motion.StartsWith("BSO1_Wheel_", StringComparison.Ordinal);
            void Add(string title, Vector3[] v, Vector3[] n, Vector2[] t, int[] tri, Material finish, bool polished)
            {
                var mesh = new Mesh { name = title, indexFormat = v.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.vertices = v; mesh.normals = n; mesh.uv = t; mesh.triangles = tri;
                if (mapped) mesh.RecalculateTangents();
                // One texture point per triangle gives no direction, and the normal map is flat: any tangent will do.
                if (polished) mesh.tangents = Array.ConvertAll(n, Across);
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                var go = new GameObject(title) { layer = anchor.gameObject.layer };
                go.transform.SetParent(anchor, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = finish;
                // Palette casts none (lettering, lamps, cabin, fan) but for tyres and polished metal near by.
                if (interior || level == 3 || !mapped && !(level < 2 && (polished || wheel))) renderer.shadowCastingMode = ShadowCastingMode.Off;
                Levels(option ? anchor : Carrier(part, interior))[level].Add(renderer);
                if (option) return;                         // no wear stages: the fin keeps the clean finish until it is shot off
                if (material.StartsWith("Screen", StringComparison.Ordinal))
                {
                    if (level == 0) Screens.Add(material, renderer);
                    return;
                }
                if (combiner) return;                       // Weathering would exchange it for the dark or the cracked pane
                if (!worn.TryGetValue(part, out var list)) worn[part] = list = new List<MeshRenderer>();
                list.Add(renderer);
            }
            bool lamp = material == "Palette" && motion.StartsWith("BSO1Lamp", StringComparison.Ordinal);
            int[] dull = indices, bright = null;
            if (material == "Palette" && !lamp) look.Sort(uv, verts, indices, PolishedFrom, out dull, out bright);
            if (bright == null) Add(name, verts, normals, uv, indices, lamp ? look.Lamps[0] : combiner ? look.Combiner : look.Get(material), false);
            else
            {
                if (dull.Length > 0) { Pick(verts, normals, uv, dull, out var v, out var n, out var t, out var tri); Add(name, v, n, t, tri, look.Get(material), false); }
                { Pick(verts, normals, uv, bright, out var v, out var n, out var t, out var tri); Add(name + "_polished", v, n, t, tri, look.Polished[0], true); }
            }
            if (level == 1 && !interior && !option) frame.panel.Add(Rigging.Part(owner).name, raw, indices);
            return indices.Length / 3;
        }
        static Vector4 Across(Vector3 n)
        {
            var t = Vector3.Cross(n, Mathf.Abs(n.y) < .9f ? Vector3.up : Vector3.right).normalized;
            return new Vector4(t.x, t.y, t.z, 1f);
        }
        // The vertices that these triangles use, and nothing else.
        static void Pick(Vector3[] v, Vector3[] n, Vector2[] t, int[] tri, out Vector3[] pv, out Vector3[] pn, out Vector2[] pt, out int[] ptri)
        {
            var place = new int[v.Length];
            var used = new List<int>();
            ptri = new int[tri.Length];
            for (int i = 0; i < tri.Length; i++)
            {
                if (place[tri[i]] == 0) { used.Add(tri[i]); place[tri[i]] = used.Count; }
                ptri[i] = place[tri[i]] - 1;
            }
            pv = used.ConvertAll(k => v[k]).ToArray(); pn = used.ConvertAll(k => n[k]).ToArray(); pt = used.ConvertAll(k => t[k]).ToArray();
        }

        // Crack pattern: around the cabin and along its slope, 1.6 m per tile, so the windscreen and the side panes get
        // impacts of the same size. The clean pane has no texture.
        static Vector2 GlassMap(float x, float y, float z) => new Vector2(Mathf.Atan2(x, y - 1f) * .75f + .5f, (z - .5f * y) / 1.6f);

        // The crew must see nothing of an intact pane. Keep the faces that look away from the cabin axis, drop inner ones.
        static int[] OutwardOnly(float[] raw, int[] tri, string name)
        {
            var kept = new List<int>(tri.Length);
            Vector3 At(int i) => new Vector3(raw[i * 8], raw[i * 8 + 1], raw[i * 8 + 2]);
            for (int i = 0; i < tri.Length; i += 3)
            {
                Vector3 a = At(tri[i]), b = At(tri[i + 1]), c = At(tri[i + 2]), mid = (a + b + c) / 3f;
                var axis = new Vector3(0f, Cockpit.PilotEye.y, Mathf.Clamp(mid.z, Mathf.Min(Cockpit.MissionlEye.z, Cockpit.PilotEye.z), Cockpit.PilotEye.z));
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), mid - axis) <= 0f) continue;
                kept.Add(tri[i]); kept.Add(tri[i + 1]); kept.Add(tri[i + 2]);
            }
            // One odd pane must not keep the whole aircraft out of the game.
            if (kept.Count == 0) { Rigging.Log("glazing of " + name + " has no outward faces, drawn as it is"); return tri; }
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

        /// <summary>Seated figures are skinned meshes without a LOD of their own. Draw them only while the cabin is in LOD0 or 1.</summary>
        void AddFigures(IEnumerable<Renderer> front, IEnumerable<Renderer> aft)
        {
            var levels = Levels(frame.parts["cockpit"].transform);
            foreach (var r in front) { levels[0].Add(r); levels[1].Add(r); }
            levels[0].AddRange(aft);
        }

        internal void BindColliders()
        {
            using var r = Open("BSO1.hulls", "BSOC");
            var owned = new HashSet<Collider>();
            var covered = new HashSet<string>();
            int count = r.ReadInt32();
            for (int k = 0; k < count; k++)
            {
                string shape = Text(r);
                int suffix = shape.IndexOf('.');
                string owner = suffix < 0 ? shape : shape.Substring(0, suffix);
                bool option = OptionNames.Contains(owner);
                if (!option) covered.Add(Rigging.Part(owner).name);
                var anchor = option ? OptionRoot(owner) : frame.ColliderOwner(owner);
                int n = r.ReadInt32(), ni = r.ReadInt32();
                var points = new Vector3[n]; var tris = new int[ni];
                for (int j = 0; j < n; j++) points[j] = anchor.InverseTransformPoint(frame.World(Vector(r)));
                for (int j = 0; j < ni; j++) tris[j] = r.ReadInt32();
                var mesh = new Mesh { name = "BSO1_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                // The second hull of a part takes the donor's Metal as well: since 0.35 only unlike materials cause impact damage.
                collider.sharedMaterial = (option ? frame.parts["BSO1"].transform : anchor).GetComponent<MeshCollider>().sharedMaterial;
                owned.Add(collider);
            }
            if (covered.Count != frame.parts.Count) throw new InvalidDataException($"BSO-1 hulls cover {covered.Count} of {frame.parts.Count} parts");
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
    /// Every finish of the aircraft, one shared instance each. Two skin routes read the same six paint maps:
    /// Native = clone of the donor's Shader Graphs/AircraftSkin, whose damage look the game drives per part;
    /// otherwise URP Lit with normal, metal-smooth and AO maps and four worn stages that Weathering exchanges.
    /// Config [Look] Skin = native | lit. Native falls back to Lit when the shader or one of its slots is missing.
    /// </summary>
    internal sealed class Paintwork
    {
        const string SkinShader = "Shader Graphs/AircraftSkin";
        static readonly string[] SkinSlots = { "_Basecolor", "_Livery", "_BasecolorDmg", "_Normal", "_NormalDmg", "_Metallic", "_AO" };
        // Smoothness of the native skin = max(map, _Glossiness), as the compiled shader of the game reads it: 0 shows the map as
        // painted. Any other value lifts the whole skin to that gloss and the upper sides burn out in the sun.
        const float SkinGloss = 0f;

        internal bool Native { get; private set; }
        internal long Milliseconds { get; private set; }
        /// <summary>Clean outside skin. On the Lit route equal to Paint[0].</summary>
        internal Material Skin { get; private set; }
        /// <summary>Clean, light, heavy, burnt. Paint is null on the native route; Glass has three stages.</summary>
        internal Material[] Paint { get; private set; }
        internal Material[] Mech { get; private set; }
        internal Material[] Palette { get; private set; }
        /// <summary>The metal swatches of the palette sheet: inlet lip, core cowl, piston rods. Same sheet, with metal and gloss.</summary>
        internal Material[] Polished { get; private set; }
        /// <summary>Lit lenses of the warning lamps (nodes BSO1Lamp*): the palette with a light of its own that does not follow the hour.</summary>
        internal Material[] Lamps { get; private set; }
        internal Material[] Glass { get; private set; }
        internal Material Combiner { get; private set; }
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
            if (!Native && wish != "lit") Rigging.Log("BSO-1: AircraftSkin is not usable here, the skin uses URP Lit");
            if (Native)
            {
                Skin = new Material(donorSkin) { name = "BSO1_Skin" };
                var paint = Map("BSO1_paint.png", false);
                Skin.SetTexture("_Basecolor", paint); Skin.SetTexture("_Livery", paint);
                Skin.SetTexture("_BasecolorDmg", Map("BSO1_paint_dmg.png", false));
                Skin.SetTexture("_Normal", Map("BSO1_paint_n.png", true, normal: true));
                Skin.SetTexture("_NormalDmg", Map("BSO1_paint_ndmg.png", true, normal: true));
                Skin.SetTexture("_Metallic", Map("BSO1_paint_ms.png", true));
                Skin.SetTexture("_AO", Map("BSO1_paint_ao.png", true));
                Skin.SetFloat("_HitPoints", 100f); Skin.SetFloat("_Glossiness", SkinGloss);
            }
            else
            {
                var paint = Map("BSO1_paint.png", false, finish: false); var damage = Map("BSO1_paint_dmg.png", false, finish: false);
                Skin = Mapped("BSO1_Paint", paint, Map("BSO1_paint_n.png", true, normal: true), Map("BSO1_paint_ms.png", true), Map("BSO1_paint_ao.png", true));
                Paint = DamageFinishes.Paint(Skin, paint, damage, Map("BSO1_paint_ndmg.png", true, normal: true));
                Finish(paint, true); Object.Destroy(damage);
            }
            var mech = Map("BSO1_mech.png", false, repeat: true, finish: false);
            Mech = DamageFinishes.Hardware(Mapped("BSO1_Mech", mech, Map("BSO1_mech_n.png", true, normal: true, repeat: true),
                Map("BSO1_mech_ms.png", true, repeat: true), Map("BSO1_mech_ao.png", true, repeat: true)), mech);
            Finish(mech, true);
            var swatches = Swatch(out var lens, out var metal);
            Polished = DamageFinishes.Polished(metal);                      // first: Swatches gives up the pixels of the sheet
            Palette = DamageFinishes.Swatches(swatches);
            Lamps = DamageFinishes.Lenses(Palette, lens, LampLevel);
            Glass = Glazing();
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
            if (!name.StartsWith("Screen", StringComparison.Ordinal)) throw new InvalidDataException("Unknown BSO-1 material " + name);
            if (screens.TryGetValue(name, out var face)) return face;
            face = Plain(name, new Color(.008f, .023f, .028f, 1f), .18f);
            return screens[name] = face;
        }

        Material Plain(string name, Color color, float smooth)
        {
            var mat = new Material(lit) { name = name };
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
        // is lit in the game; together with a gloss map the variant is not in the player and stays dark.
        // One panel lamp feeds every legend, so its weight ends at 112. Weathering.Backlight sets the level by the hour.
        const int LegendWeight = 112, AreaLamp = 250;       // lamps of the bays and the cabin pass uncapped
        static readonly Color LampLevel = new Color(.39f, .44f, .41f, 1f);
        // Red of the surface sheet = metal. This material has none (its keyword pair leaves the map out), so swatches from MetalFrom on
        // get a second one with the keyword set of the trim sheet: the same colour sheet, the surface sheet as metal and gloss, no light.
        const int MetalFrom = 200;
        bool[] metallic;
        int sheetWidth, sheetHeight;
        Material Swatch(out Texture2D lens, out Material metal)
        {
            var mat = Plain("BSO1_Palette", Color.white, .30f);
            var ink = Sheet("BSO1_colors.png", false); var glow = Sheet("BSO1_surface.png", true);
            mat.mainTexture = ink; mat.SetTexture("_BaseMap", ink);
            var pixels = ink.GetPixels32(); var mask = glow.GetPixels32();
            if (pixels.Length != mask.Length) throw new InvalidDataException("BSO-1 palette sheets differ in size");
            Texture2D Light(string name, int most)
            {
                var lit = new Color32[pixels.Length];
                for (int i = 0; i < pixels.Length; i++)
                {
                    int w = mask[i].b == AreaLamp ? 255 : Math.Min(mask[i].b, most);
                    lit[i] = new Color32((byte)(pixels[i].r * w / 255), (byte)(pixels[i].g * w / 255), (byte)(pixels[i].b * w / 255), 255);
                }
                var t = new Texture2D(ink.width, ink.height, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                t.SetPixels32(lit); t.Apply(false, true);
                return t;
            }
            lens = Light("BSO1_lamps", 255);
            mat.SetTexture("_EmissionMap", Light("BSO1_legends", LegendWeight)); mat.SetColor("_EmissionColor", Color.white * Weathering.Day);
            metallic = Array.ConvertAll(mask, m => m.r >= MetalFrom); sheetWidth = ink.width; sheetHeight = ink.height;
            glow.Apply(false, true);
            metal = Mapped("BSO1_Polished", ink, Solid("BSO1_flat", new Color32(255, 128, 255, 128)), glow, Solid("BSO1_open", new Color32(255, 255, 255, 255)));
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.shaderKeywords = new[] { "_EMISSION", "_SPECULARHIGHLIGHTS_OFF" };
            return mat;
        }

        static Texture2D Solid(string name, Color32 value)
        {
            var t = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(Enumerable.Repeat(value, 16).ToArray()); t.Apply(false, true);
            return t;
        }

        /// <summary>Triangles on metal swatches against the rest. bright stays null when they are less than least m^2.</summary>
        internal void Sort(Vector2[] uv, Vector3[] at, int[] tri, float least, out int[] dull, out int[] bright)
        {
            var plain = new List<int>(tri.Length); var shiny = new List<int>();
            float area = 0f;
            for (int i = 0; i < tri.Length; i += 3)
            {
                var p = uv[tri[i]];
                int x = Mathf.Clamp((int)(p.x * sheetWidth), 0, sheetWidth - 1), y = Mathf.Clamp((int)(p.y * sheetHeight), 0, sheetHeight - 1);
                bool polished = metallic[y * sheetWidth + x];
                var list = polished ? shiny : plain;
                list.Add(tri[i]); list.Add(tri[i + 1]); list.Add(tri[i + 2]);
                if (polished) area += .5f * Vector3.Cross(at[tri[i + 1]] - at[tri[i]], at[tri[i + 2]] - at[tri[i]]).magnitude;
            }
            bright = area < least ? null : shiny.ToArray();
            dull = bright == null ? tri : plain.ToArray();
        }

        // Clean panes use the settings of the stock material glass_int: outward faces only, so the crew looks through
        // nothing, while the outside keeps its reflections. Cracked panes are drawn from both sides, without specular
        // light that would veil the view.
        Material[] Glazing()
        {
            Material Pane(string name, Color color, float smooth)
            {
                var mat = Plain(name, color, smooth);
                mat.SetFloat("_Surface", 1f); mat.SetFloat("_ZWrite", 0f);
                mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha); mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetOverrideTag("RenderType", "Transparent"); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.SetShaderPassEnabled("ShadowCaster", false);
                return mat;
            }
            var clean = Pane("BSO1_Glass", new Color(.13f, .16f, .175f, .34f), .92f);
            clean.SetFloat("_SrcBlend", (float)BlendMode.One); clean.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            clean.SetFloat("_BlendModePreserveSpecular", 1f); clean.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            clean.SetFloat("_Cull", (float)CullMode.Back); clean.renderQueue = 2950;
            // Glass that the pilot looks through at the native head-up display: nearly nothing, as the inner faces of the MV-75 canopy. It writes
            // no depth, so it hides nothing, and with 2950 it is drawn before anything in the usual queue of clear things (3000).
            Combiner = new Material(clean) { name = "BSO1_Combiner", color = new Color(.50f, .55f, .52f, .03f) };
            Combiner.SetColor("_BaseColor", Combiner.color); Combiner.SetFloat("_Smoothness", .45f);
            var broken = Pane("BSO1_Glass", Color.white, .5f);
            broken.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); broken.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            broken.SetFloat("_BlendModePreserveSpecular", 0f); broken.SetFloat("_Cull", (float)CullMode.Off);
            broken.SetFloat("_SpecularHighlights", 0f); broken.SetFloat("_EnvironmentReflections", 0f);
            // The player has this set of keywords only together with emission, which stays black. Without it the panes would turn opaque.
            broken.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); broken.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            broken.EnableKeyword("_EMISSION"); broken.SetColor("_EmissionColor", Color.black);
            broken.renderQueue = (int)RenderQueue.Transparent;
            var cracked = DamageFinishes.BuildCrackedGlass(broken);
            Object.Destroy(broken);
            return new[] { clean, cracked[0], cracked[1] };
        }

        static byte[] Read(string file)
        {
            var path = Path.Combine(Plugin.DirectoryPath, file);
            if (!File.Exists(path)) throw new FileNotFoundException("BSO-1 map missing", path);
            return File.ReadAllBytes(path);
        }

        static Texture2D Sheet(string file, bool linear)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear) { name = file, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (!t.LoadImage(Read(file), false)) throw new InvalidDataException(file);
            return t;
        }

        /// <summary>One map with mips. linear for everything but colour. finish = compress and drop the CPU copy.
        /// The block-compressed file of the same name (compress_maps.py) is taken as it is when it is there.</summary>
        static Texture2D Map(string file, bool linear, bool normal = false, bool repeat = false, bool finish = true)
        {
            var packed = Path.Combine(Plugin.DirectoryPath, Path.ChangeExtension(file, ".dds"));
            if (File.Exists(packed))
            {
                var ready = Packed(packed, linear);
                if (!finish) ready = Readable(ready, linear);
                ready.filterMode = FilterMode.Trilinear; ready.anisoLevel = 8;
                ready.wrapModeU = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp; ready.wrapModeV = TextureWrapMode.Clamp;
                return ready;
            }
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = Path.GetFileNameWithoutExtension(file) };
            if (!t.LoadImage(Read(file), false)) throw new InvalidDataException(file);
            bool grey = t.format == TextureFormat.R8 || t.format == TextureFormat.Alpha8 || t.format == TextureFormat.R16;
            if (grey || normal && t.format != TextureFormat.RGBA32) t = FourChannels(t, linear, grey);
            if ((t.width & 3) != 0 || (t.height & 3) != 0) throw new InvalidDataException(file + " size " + t.width + "x" + t.height);
            t.filterMode = FilterMode.Trilinear; t.anisoLevel = 8;
            t.wrapModeU = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp; t.wrapModeV = TextureWrapMode.Clamp;
            if (normal) SwizzleNormal(t);
            if (finish) Finish(t, !linear);
            return t;
        }

        // DDS with a DX10 header, every level down to 1 x 1, bottom row first. BC5 reads as (x, y, 0, 1): red times alpha is x,
        // so normals need no swizzle. The colour space comes from the caller, not from the file.
        static Texture2D Packed(string path, bool linear)
        {
            using var r = new BinaryReader(File.OpenRead(path));
            var head = r.ReadBytes(148);
            string name = Path.GetFileName(path);
            if (head.Length < 148 || Encoding.ASCII.GetString(head, 0, 4) != "DDS " || Encoding.ASCII.GetString(head, 84, 4) != "DX10") throw new InvalidDataException(name);
            int height = BitConverter.ToInt32(head, 12), width = BitConverter.ToInt32(head, 16), mips = BitConverter.ToInt32(head, 28), kind = BitConverter.ToInt32(head, 128);
            var format = kind == 98 ? TextureFormat.BC7 : kind == 83 ? TextureFormat.BC5 : kind == 71 ? TextureFormat.DXT1 : throw new InvalidDataException(name + " has format " + kind);
            var t = new Texture2D(width, height, format, mips, linear) { name = Path.GetFileNameWithoutExtension(path) };
            t.LoadRawTextureData(r.ReadBytes((int)(r.BaseStream.Length - head.Length)));
            t.Apply(false, true);
            return t;
        }

        // The staged wear of the Lit route paints on the pixels: copy a compressed map back through the graphics card.
        static Texture2D Readable(Texture2D t, bool linear)
        {
            var room = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
            var old = RenderTexture.active;
            Graphics.Blit(t, room);
            RenderTexture.active = room;
            var copy = new Texture2D(t.width, t.height, TextureFormat.RGBA32, true, linear) { name = t.name };
            copy.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0, false); copy.Apply(true, false);
            RenderTexture.active = old;
            RenderTexture.ReleaseTemporary(room); Object.Destroy(t);
            return copy;
        }

        static void Finish(Texture2D t, bool dither) { t.Compress(dither); t.Apply(false, true); }

        // A grey or RGB PNG can arrive as one or three channels. The shaders read green for occlusion and alpha for gloss.
        static Texture2D FourChannels(Texture2D t, bool linear, bool grey)
        {
            var pixels = t.GetPixels32();
            if (grey)
                for (int i = 0; i < pixels.Length; i++)
                {
                    byte v = t.format == TextureFormat.Alpha8 ? pixels[i].a : pixels[i].r;
                    pixels[i] = new Color32(v, v, v, 255);
                }
            var copy = new Texture2D(t.width, t.height, TextureFormat.RGBA32, true, linear) { name = t.name };
            copy.SetPixels32(pixels); copy.Apply(true, false);
            Object.Destroy(t);
            return copy;
        }

        // DXT5nm layout (1, y, 1, x). The normal unpacking of both shaders multiplies red into alpha, so it reads this,
        // and x and y each get a block channel of their own. Done on every mip in place, 256k texels at a time.
        static void SwizzleNormal(Texture2D t)
        {
            var buffer = new Color32[1 << 18];
            for (int level = 0; level < t.mipmapCount; level++)
            {
                var data = t.GetPixelData<Color32>(level);
                for (int at = 0; at < data.Length; at += buffer.Length)
                {
                    int n = Math.Min(buffer.Length, data.Length - at);
                    Unity.Collections.NativeArray<Color32>.Copy(data, at, buffer, 0, n);
                    for (int i = 0; i < n; i++) buffer[i] = new Color32(255, buffer[i].g, 255, buffer[i].r);
                    Unity.Collections.NativeArray<Color32>.Copy(buffer, 0, data, at, n);
                }
            }
        }
    }
}
