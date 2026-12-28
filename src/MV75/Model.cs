using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MV75
{
    /// <summary>Reads the packed meshes and hulls, binds them to parts and rig nodes, builds the LOD groups.</summary>
    internal sealed class Model
    {
        // Relative screen height at which LOD0, 1, 2 and 3 end, for one size of the whole aircraft, so every piece changes at the
        // same distance: 16 x .0535 = .856 m of screen height, that is 296 m at 60 degrees, then 890 m, 3.5 km and 20 km.
        // Stock helicopters and the VL-49 hold their only LOD0 to 50 x .05 = 2.5 m (100 m) and vanish at .001.
        const float Size = 16f;
        static readonly float[] Heights = { .0535f, .0155f, .004f, .0007f };
        // Levers, lettering, lamps and display faces: LOD0 only in the cockpit and within 53 m, nothing beyond 460 m.
        static readonly float[] Cabin = { .26f, .08f, .03f, .029f };
        static readonly string[] Files = { "MV75.game", "MV75_LOD1.game", "MV75_LOD2.game", "MV75_LOD3.game" };

        readonly Airframe frame;
        readonly Aircraft aircraft;
        readonly Paintwork look;
        readonly Dictionary<(Transform node, float[] heights), List<Renderer>[]> lods = new Dictionary<(Transform, float[]), List<Renderer>[]>();
        readonly Dictionary<UnitPart, List<MeshRenderer>> worn = new Dictionary<UnitPart, List<MeshRenderer>>();

        /// <summary>Lit faces of the cockpit by material name (names of Cockpit.Faces). Filled by Attach.</summary>
        internal static readonly Dictionary<string, MeshRenderer> Screens = new Dictionary<string, MeshRenderer>();

        internal Model(Airframe frame, Aircraft aircraft, Material donorSkin)
        {
            this.frame = frame; this.aircraft = aircraft; look = new Paintwork(donorSkin);
        }

        internal static string Text(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
        static Vector3 Vector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        internal static BinaryReader Open(string file, string signature)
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
                using var r = Open(Files[level], "F35G");
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++) triangles[level] += ReadMesh(r, level);
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing art data in " + Files[level]);
            }
            AddFigures(figures);
            RotorModel.Install(aircraft, look, frame.panel, (part, r) => { foreach (var level in Levels((part.transform, Heights))) level.Add(r); });
            foreach (var pair in lods)
            {
                var node = new GameObject("MV75_LOD");
                node.layer = pair.Key.node.gameObject.layer;
                node.transform.SetParent(pair.Key.node, false);
                var group = node.AddComponent<LODGroup>();
                group.SetLODs(pair.Value.Select((list, i) => new LOD(pair.Key.heights[i], list.ToArray())).ToArray());
                group.localReferencePoint = Vector3.zero;
                group.size = Size;
            }
            foreach (var face in Cockpit.Faces)
                if (!Screens.ContainsKey(face.name)) throw new InvalidDataException("MV-75 display face missing: " + face.name);
            Displays.Install(aircraft);
            VideoDisplay.Install(aircraft, Displays.CameraScreen);
            BindDamage();
            Rigging.Log($"MV-75 model: {triangles[0]}/{triangles[1]}/{triangles[2]}/{triangles[3]} triangles, {lods.Values.Sum(l => l.Sum(x => x.Count))} renderers, " +
                $"{lods.Count} LOD groups, skin {(look.Native ? "AircraftSkin" : "URP Lit")}, {clock.ElapsedMilliseconds} ms (maps {look.Milliseconds} ms)");
        }

        // Removable fittings (PylonRack.cs switches their renderers) and doors of the cockpit, which are part of the outside.
        static bool Kit(string motion) => motion.StartsWith("MV75_Stub", StringComparison.Ordinal) || motion.StartsWith("MV75_Tube", StringComparison.Ordinal) || motion.StartsWith("MV75_Turret", StringComparison.Ordinal);
        static bool Outside(string motion) => motion.StartsWith("MV75_CDoor", StringComparison.Ordinal) || motion.StartsWith("MV75_Wiper", StringComparison.Ordinal) || Kit(motion);
        // Parts whose glazing stands around the axis of the cabin and is seen from both sides. Any other glass is a lens on a housing.
        static readonly string[] Glazed = { "nose", "cockpit", "cabin_F", "cabin_L", "cabin_R", "roof_F" };

        // Everything is switched with its part. The fixed Mech of the cockpit has the long range: the avionics behind the skin and
        // the cabin walls share that mesh.
        static (Transform, float[]) Group(UnitPart part, string owner, string motion, string material)
        {
            bool cabin = owner == "cockpit" && !Outside(motion) && material != "Paint" && material != "Lining" && material != "Amber" && (motion != "Fixed" || material != "Mech");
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
            // Each mesh is stored in the coordinates of the node that carries it, read in the build pose.
            var local = anchor.worldToLocalMatrix * aircraft.transform.localToWorldMatrix;
            var verts = new Vector3[nv]; var normals = new Vector3[nv]; var uv = new Vector2[nv];
            bool pane = material == "Amber";
            for (int i = 0, k = 0; i < nv; i++, k += 8)
            {
                verts[i] = local.MultiplyPoint3x4(new Vector3(raw[k], raw[k + 1], raw[k + 2]));
                normals[i] = local.MultiplyVector(new Vector3(raw[k + 3], raw[k + 4], raw[k + 5])).normalized;
                uv[i] = pane ? GlassMap(raw[k], raw[k + 1], raw[k + 2]) : new Vector2(raw[k + 6], raw[k + 7]);
            }
            string name = owner + "_" + motion + "_" + material + "_" + level;
            if (level == 1) frame.panel.Add(owner, raw, indices);
            if (pane && (Kit(motion) || Array.IndexOf(Glazed, owner) < 0))
                Draw(name, verts, normals, uv, indices, material, look.Glass[0], anchor, part, owner, motion, level);
            else if (pane)
            {
                // Two faces of the glass, two finishes. Weathering exchanges the outer one, which then shows the cracks from both sides.
                var outer = Side(raw, indices, true);
                if (outer.Length > 0) Draw(name, verts, normals, uv, outer, material, look.Glass[0], anchor, part, owner, motion, level);
                var inner = Side(raw, indices, false);
                if (inner.Length > 0) Draw(name + "_in", verts, normals, uv, inner, material, look.Inside, anchor, part, owner, motion, level);
            }
            else Draw(name, verts, normals, uv, indices, material,
                material == "Palette" && motion.StartsWith("MV75Lamp", StringComparison.Ordinal) ? look.Lamps[0] : look.Get(material), anchor, part, owner, motion, level);
            if (material == "Paint" && level < 2 && !Kit(motion))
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

        void Draw(string name, Vector3[] verts, Vector3[] normals, Vector2[] uv, int[] indices, string material, Material finish,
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
            Levels(Group(part, owner, motion, material))[level].Add(renderer);
            if (material.StartsWith("Screen", StringComparison.Ordinal))
            {
                if (level == 0) Screens.Add(material, renderer);
            }
            else if (finish != look.Inside)
            {
                if (!worn.TryGetValue(part, out var list)) worn[part] = list = new List<MeshRenderer>();
                list.Add(renderer);
            }
        }

        // Crack pattern: around an axis along the cabin and along it, 1.6 m per tile. The clean pane has no texture.
        const float AxisHeight = .10f;
        static Vector2 GlassMap(float x, float y, float z) => new Vector2(Mathf.Atan2(x, y - AxisHeight + .25f) * 1.1f / 1.6f + .5f, (z - .2f * y) / 1.6f);

        // Windscreen, doors and cabin windows all stand around one axis along the fuselage. Outside = the faces that look away
        // from it, the rest is the inner shell.
        static int[] Side(float[] raw, int[] tri, bool outside)
        {
            var kept = new List<int>(tri.Length);
            Vector3 At(int i) => new Vector3(raw[i * 8], raw[i * 8 + 1], raw[i * 8 + 2]);
            for (int i = 0; i < tri.Length; i += 3)
            {
                Vector3 a = At(tri[i]), b = At(tri[i + 1]), c = At(tri[i + 2]), mid = (a + b + c) / 3f, normal = Vector3.Cross(b - a, c - a);
                bool away = Vector3.Dot(normal, new Vector3(mid.x, mid.y - AxisHeight, Mathf.Max(0f, mid.z - Cockpit.PilotEye.z))) > 0f;
                if (away != outside) continue;
                kept.Add(tri[i]); kept.Add(tri[i + 1]); kept.Add(tri[i + 2]);
            }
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

        /// <summary>A seated figure is a skinned mesh without a LOD of its own. As on the stock fighters it is drawn in LOD0 only.
        /// It is switched with the part it sits in: the pilots with the cockpit, the crew chief with the front cabin.</summary>
        void AddFigures(IEnumerable<Renderer> figures)
        {
            foreach (var r in figures) Levels((r.GetComponentInParent<UnitPart>(true).transform, Heights))[0].Add(r);
        }

        internal void BindColliders()
        {
            using var r = Open("MV75.hulls", "F35C");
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
                var mesh = new Mesh { name = "MV75_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                owned.Add(collider);
            }
            if (covered.Count != frame.parts.Count) throw new InvalidDataException($"MV-75 hulls cover {covered.Count} of {frame.parts.Count} parts");
            // Native contact hulls are replaced on their original unit parts.
            // Functional sensor triggers and landing-gear contacts stay with their native components.
            foreach (var part in aircraft.GetComponentsInChildren<UnitPart>(true))
                foreach (var collider in part.GetComponents<Collider>())
                    if (!owned.Contains(collider) && !collider.isTrigger) collider.enabled = false;
            HullContacts.Dress(aircraft, owned);
            var contacts = aircraft.gameObject.AddComponent<HullContacts>();
            contacts.shapes = aircraft.GetComponentsInChildren<Collider>(true)
                .Where(c => !c.isTrigger && (c.enabled || c.GetComponent<LandingGear>())).ToArray();
            contacts.owners = contacts.shapes.Select(c => c.GetComponentInParent<UnitPart>(true)).ToArray();
            // The strike discs are triggers that the game makes solid when a rotor has stopped. They must not push the own aircraft then.
            contacts.discs = aircraft.GetComponentsInChildren<ConstantSpeedProp>(true).Select(p => Fields.Get<Collider>(p, "propDiscCollider")).ToArray();
            contacts.legs = aircraft.GetComponentsInChildren<LandingGear>(true);
            contacts.legShapes = contacts.legs.Select(g => Fields.Get<Collider>(g, "gearCollider")).ToArray();
        }
    }

    /// <summary>
    /// Every finish of the aircraft, one shared instance each. Two skin routes read the same six paint maps (TexturePack):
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
        /// <summary>Lit lenses of the warning lamps (nodes MV75Lamp*): the palette with a light of its own that does not follow the hour.</summary>
        internal Material[] Lamps { get; private set; }
        internal Material[] Glass { get; private set; }
        /// <summary>Inner face of the glazing: a faint reflection for the crew. It has no worn stages.</summary>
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
            if (!Native && wish != "lit") Rigging.Log("MV-75: AircraftSkin is not usable here, the skin uses URP Lit");
            if (Native)
            {
                Skin = new Material(donorSkin) { name = "MV75_Skin" };
                var paint = TexturePack.Load("MV75_paint", false);
                Skin.SetTexture("_Basecolor", paint); Skin.SetTexture("_Livery", paint);
                Skin.SetTexture("_BasecolorDmg", TexturePack.Load("MV75_paint_dmg", false));
                Skin.SetTexture("_Normal", TexturePack.Load("MV75_paint_n", true));
                Skin.SetTexture("_NormalDmg", TexturePack.Load("MV75_paint_ndmg", true));
                Skin.SetTexture("_Metallic", TexturePack.Load("MV75_paint_ms", true));
                Skin.SetTexture("_AO", TexturePack.Load("MV75_paint_ao", true));
                Skin.SetFloat("_HitPoints", 100f); Skin.SetFloat("_Glossiness", SkinGloss);
            }
            else
            {
                var colour = TexturePack.Read("MV75_paint", true); var damage = TexturePack.Read("MV75_paint_dmg", true);
                Skin = Mapped("MV75_Paint", TexturePack.Upload(colour, false, false), TexturePack.Load("MV75_paint_n", true),
                    TexturePack.Load("MV75_paint_ms", true), TexturePack.Load("MV75_paint_ao", true));
                Paint = DamageFinishes.Paint(Skin, colour, damage, TexturePack.Load("MV75_paint_ndmg", true));
            }
            var sheet = TexturePack.Read("MV75_mech", true);
            Mech = DamageFinishes.Hardware(Mapped("MV75_Mech", TexturePack.Upload(sheet, false, true), TexturePack.Load("MV75_mech_n", true, true),
                TexturePack.Load("MV75_mech_ms", true, true), TexturePack.Load("MV75_mech_ao", true, true)), sheet);
            TexturePack.Release();
            Palette = DamageFinishes.Swatches(Swatch(out var lens));
            Lamps = DamageFinishes.Lenses(Palette, lens, LampLevel);
            Glass = Glazing();
            Lining = Plain("MV75_Lining", new Color(.120f, .135f, .090f), .18f);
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
            if (!name.StartsWith("Screen", StringComparison.Ordinal)) throw new InvalidDataException("Unknown MV-75 material " + name);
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
            var mat = Plain("MV75_Palette", Color.white, .30f);
            var ink = Sheet("MV75_colors.png", false); var glow = Sheet("MV75_surface.png", true);
            mat.mainTexture = ink; mat.SetTexture("_BaseMap", ink);
            var pixels = ink.GetPixels32(); var mask = glow.GetPixels32();
            if (pixels.Length != mask.Length) throw new InvalidDataException("MV-75 palette sheets differ in size");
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
            lens = Light("MV75_lamps", 255);
            mat.SetTexture("_EmissionMap", Light("MV75_legends", LegendWeight)); mat.SetColor("_EmissionColor", Color.white * Weathering.Day);
            Object.Destroy(glow);
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.shaderKeywords = new[] { "_EMISSION", "_SPECULARHIGHLIGHTS_OFF" };
            return mat;
        }

        // Clean glass has the keywords and settings of the stock material glass_int: laminated acrylic, nearly colourless with a trace
        // of green. One face looks out, one looks in. Cracked panes are drawn from both sides, without reflections that would veil
        // the view; their keywords are those of Fighter1_nozzle_glow, with black emission.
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
            var clean = Clear("MV75_Glass", new Color(.40f, .46f, .43f, .10f), .94f, 0f, 2950);
            Inside = Clear("MV75_Glass_In", new Color(.50f, .55f, .52f, .03f), .45f, 0f, 3050);
            var broken = Pane("MV75_Glass", Color.white, .5f, 0f, CullMode.Off);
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
            if (!File.Exists(path)) throw new FileNotFoundException("MV-75 map missing", path);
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
