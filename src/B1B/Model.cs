using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace B1B
{
    /// <summary>Reads the packed meshes and hulls, binds them to parts and rig nodes, builds the LOD groups.</summary>
    internal sealed class Model
    {
        // Relative screen height at which LOD0, 1, 2 and 3 end, for the length of the aircraft and not of the part,
        // so every piece changes at the same distance: about 260, 860, 2750 m and 55 km at 60 degrees.
        const float Size = 44.5f;
        static readonly float[] Heights = { .15f, .045f, .014f, .0007f };
        static readonly string[] Files = { "B1B.game", "B1B_LOD1.game", "B1B_LOD2.game", "B1B_LOD3.game" };

        readonly Airframe frame;
        readonly Aircraft aircraft;
        readonly Paintwork look;
        readonly Dictionary<Transform, List<Renderer>[]> lods = new Dictionary<Transform, List<Renderer>[]>();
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

        /// <summary>front, aft = the renderers of the seated crew. They need their place before the LOD groups are built.</summary>
        internal void Attach(IEnumerable<Renderer> front, IEnumerable<Renderer> aft)
        {
            var clock = Stopwatch.StartNew();
            Screens.Clear();
            var triangles = new int[Files.Length];
            for (int level = 0; level < Files.Length; level++)
            {
                using var r = Open(Files[level], "B1BG");
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++) triangles[level] += ReadMesh(r, level);
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing art data in " + Files[level]);
            }
            AddFigures(front, aft);
            foreach (var pair in lods)
            {
                var node = new GameObject("B1B_LOD");
                node.layer = pair.Key.gameObject.layer;
                node.transform.SetParent(pair.Key, false);
                var group = node.AddComponent<LODGroup>();
                group.SetLODs(pair.Value.Select((list, i) => new LOD(Heights[i], list.ToArray())).ToArray());
                group.localReferencePoint = Vector3.zero;
                group.size = Size;
            }
            foreach (var face in Cockpit.Faces)
                if (!Screens.ContainsKey(face.name)) throw new InvalidDataException("B-1B display face missing: " + face.name);
            Displays.Install(aircraft, Screens["ScreenL"], Screens["ScreenR"], Screens["ScreenL2"], Screens["ScreenR2"]);
            VideoDisplay.Install(aircraft, Screens["ScreenCam"], Screens["ScreenSys"]);
            BindDamage();
            Rigging.Log($"B-1B model: {triangles[0]}/{triangles[1]}/{triangles[2]}/{triangles[3]} triangles, {lods.Values.Sum(l => l.Sum(x => x.Count))} renderers, " +
                $"{lods.Count} LOD groups, skin {(look.Native ? "AircraftSkin" : "URP Lit")}, {clock.ElapsedMilliseconds} ms (maps {look.Milliseconds} ms)");
        }

        // Pieces that leave the aircraft on their own keep their own LOD group. Everything else is switched with its part.
        static Transform Carrier(Transform anchor, UnitPart part)
        {
            for (var t = anchor; t && t != part.transform; t = t.parent)
                if (t.name.StartsWith("B1B_Hatch_", StringComparison.Ordinal) || t.name.StartsWith("B1B_Seat_", StringComparison.Ordinal)) return t;
            return part.transform;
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
                UnityEngine.Debug.LogError($"[B-1B] rig node {t.name} is not at rest while the art of {owner}/{motion} is bound to it");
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
            bool pane = material == "Amber" && owner == "cockpit" && motion != "B1B_Sniper";
            for (int i = 0, k = 0; i < nv; i++, k += 8)
            {
                verts[i] = local.MultiplyPoint3x4(new Vector3(raw[k], raw[k + 1], raw[k + 2]));
                normals[i] = local.MultiplyVector(new Vector3(raw[k + 3], raw[k + 4], raw[k + 5])).normalized;
                uv[i] = pane ? GlassMap(raw[k], raw[k + 1], raw[k + 2]) : new Vector2(raw[k + 6], raw[k + 7]);
            }
            if (pane) indices = OutwardOnly(raw, indices);
            string name = owner + "_" + motion + "_" + material + "_" + level;
            var mesh = new Mesh { name = name, indexFormat = nv > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.triangles = indices;
            if (material == "Paint" || material == "Mech") mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            var go = new GameObject(name) { layer = anchor.gameObject.layer };
            go.transform.SetParent(anchor, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material == "Palette" && motion.StartsWith("B1BLamp", StringComparison.Ordinal) ? look.Lamps[0] : look.Get(material);
            if (level == 3 || material != "Paint" && material != "Mech") renderer.shadowCastingMode = ShadowCastingMode.Off;
            Levels(Carrier(anchor, part))[level].Add(renderer);
            if (material.StartsWith("Screen", StringComparison.Ordinal))
            {
                if (level == 0) Screens.Add(material, renderer);
            }
            else
            {
                if (!worn.TryGetValue(part, out var list)) worn[part] = list = new List<MeshRenderer>();
                list.Add(renderer);
            }
            if (level == 1) frame.panel.Add(owner, raw, indices);
            return indices.Length / 3;
        }

        // Crack pattern: around the cabin and along its slope, 1.6 m per tile, so the windscreen and the side panes get
        // impacts of the same size. The clean pane has no texture.
        static Vector2 GlassMap(float x, float y, float z) => new Vector2(Mathf.Atan2(x, y - 1f) * .75f + .5f, (z - .5f * y) / 1.6f);

        // The crew must see nothing of an intact pane. Keep the faces that look away from the cabin axis, drop inner ones.
        static int[] OutwardOnly(float[] raw, int[] tri)
        {
            var kept = new List<int>(tri.Length);
            Vector3 At(int i) => new Vector3(raw[i * 8], raw[i * 8 + 1], raw[i * 8 + 2]);
            for (int i = 0; i < tri.Length; i += 3)
            {
                Vector3 a = At(tri[i]), b = At(tri[i + 1]), c = At(tri[i + 2]), mid = (a + b + c) / 3f;
                var axis = new Vector3(0f, Cockpit.PilotEye.y, Mathf.Clamp(mid.z, Cockpit.OsoEye.z, Cockpit.PilotEye.z));
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), mid - axis) <= 0f) continue;
                kept.Add(tri[i]); kept.Add(tri[i + 1]); kept.Add(tri[i + 2]);
            }
            if (kept.Count == 0) throw new InvalidDataException("B-1B glazing has no outward faces");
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
            using var r = Open("B1B.hulls", "B1BC");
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
                var mesh = new Mesh { name = "B1B_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                owned.Add(collider);
            }
            if (covered.Count != frame.parts.Count) throw new InvalidDataException($"B-1B hulls cover {covered.Count} of {frame.parts.Count} parts");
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
        // Smoothness of the native skin = map x 2 x _Glossiness, so .5 shows the map as painted.
        const float SkinGloss = .5f;

        internal bool Native { get; private set; }
        internal long Milliseconds { get; private set; }
        /// <summary>Clean outside skin. On the Lit route equal to Paint[0].</summary>
        internal Material Skin { get; private set; }
        /// <summary>Clean, light, heavy, burnt. Paint is null on the native route; Glass has three stages.</summary>
        internal Material[] Paint { get; private set; }
        internal Material[] Mech { get; private set; }
        internal Material[] Palette { get; private set; }
        /// <summary>Lit lenses of the warning lamps (nodes B1BLamp*): the palette with a light of its own that does not follow the hour.</summary>
        internal Material[] Lamps { get; private set; }
        internal Material[] Glass { get; private set; }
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
            if (!Native && wish != "lit") Rigging.Log("B-1B: AircraftSkin is not usable here, the skin uses URP Lit");
            if (Native)
            {
                Skin = new Material(donorSkin) { name = "B1B_Skin" };
                var paint = Map("B1B_paint.png", false);
                Skin.SetTexture("_Basecolor", paint); Skin.SetTexture("_Livery", paint);
                Skin.SetTexture("_BasecolorDmg", Map("B1B_paint_dmg.png", false));
                Skin.SetTexture("_Normal", Map("B1B_paint_n.png", true, normal: true));
                Skin.SetTexture("_NormalDmg", Map("B1B_paint_ndmg.png", true, normal: true));
                Skin.SetTexture("_Metallic", Map("B1B_paint_ms.png", true));
                Skin.SetTexture("_AO", Map("B1B_paint_ao.png", true));
                Skin.SetFloat("_HitPoints", 100f); Skin.SetFloat("_Glossiness", SkinGloss);
            }
            else
            {
                var paint = Map("B1B_paint.png", false, finish: false); var damage = Map("B1B_paint_dmg.png", false, finish: false);
                Skin = Mapped("B1B_Paint", paint, Map("B1B_paint_n.png", true, normal: true), Map("B1B_paint_ms.png", true), Map("B1B_paint_ao.png", true));
                Paint = DamageFinishes.Paint(Skin, paint, damage, Map("B1B_paint_ndmg.png", true, normal: true));
                Finish(paint, true); Object.Destroy(damage);
            }
            var mech = Map("B1B_mech.png", false, repeat: true, finish: false);
            Mech = DamageFinishes.Hardware(Mapped("B1B_Mech", mech, Map("B1B_mech_n.png", true, normal: true, repeat: true),
                Map("B1B_mech_ms.png", true, repeat: true), Map("B1B_mech_ao.png", true, repeat: true)), mech);
            Finish(mech, true);
            Palette = DamageFinishes.Swatches(Swatch(out var lens));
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
            if (!name.StartsWith("Screen", StringComparison.Ordinal)) throw new InvalidDataException("Unknown B-1B material " + name);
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
        // was seen lit in the sibling aircraft; together with a gloss map the variant is not in the player and stays dark.
        // One panel lamp feeds every legend, so its weight ends at 112. Weathering.Backlight sets the level by the hour.
        const int LegendWeight = 112;
        static readonly Color LampLevel = new Color(.39f, .44f, .41f, 1f);
        Material Swatch(out Texture2D lens)
        {
            var mat = Plain("B1B_Palette", Color.white, .30f);
            var ink = Sheet("B1B_colors.png", false); var glow = Sheet("B1B_surface.png", true);
            mat.mainTexture = ink; mat.SetTexture("_BaseMap", ink);
            var pixels = ink.GetPixels32(); var mask = glow.GetPixels32();
            if (pixels.Length != mask.Length) throw new InvalidDataException("B-1B palette sheets differ in size");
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
            lens = Light("B1B_lamps", 255);
            mat.SetTexture("_EmissionMap", Light("B1B_legends", LegendWeight)); mat.SetColor("_EmissionColor", Color.white * Weathering.Day);
            Object.Destroy(glow);
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.shaderKeywords = new[] { "_EMISSION", "_SPECULARHIGHLIGHTS_OFF" };
            return mat;
        }

        // Clean panes use the settings of the stock material glass_int: outward faces only, so the crew looks through
        // nothing, while the outside keeps its reflections. Cracked panes are drawn from both sides and, as in the
        // sibling aircraft, without specular light that would veil the view.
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
            var clean = Pane("B1B_Glass", new Color(.13f, .16f, .175f, .34f), .92f);
            clean.SetFloat("_SrcBlend", (float)BlendMode.One); clean.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            clean.SetFloat("_BlendModePreserveSpecular", 1f); clean.EnableKeyword("_ALPHAPREMULTIPLY_ON");
            clean.SetFloat("_Cull", (float)CullMode.Back); clean.renderQueue = 2950;
            var broken = Pane("B1B_Glass", Color.white, .5f);
            broken.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); broken.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            broken.SetFloat("_BlendModePreserveSpecular", 0f); broken.SetFloat("_Cull", (float)CullMode.Off);
            broken.SetFloat("_SpecularHighlights", 0f); broken.SetFloat("_EnvironmentReflections", 0f);
            broken.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); broken.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            broken.renderQueue = (int)RenderQueue.Transparent;
            var cracked = DamageFinishes.BuildCrackedGlass(broken);
            Object.Destroy(broken);
            return new[] { clean, cracked[0], cracked[1] };
        }

        static byte[] Read(string file)
        {
            var path = Path.Combine(Plugin.DirectoryPath, file);
            if (!File.Exists(path)) throw new FileNotFoundException("B-1B map missing", path);
            return File.ReadAllBytes(path);
        }

        static Texture2D Sheet(string file, bool linear)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear) { name = file, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (!t.LoadImage(Read(file), false)) throw new InvalidDataException(file);
            return t;
        }

        /// <summary>One map with mips. linear for everything but colour. finish = compress and drop the CPU copy.</summary>
        static Texture2D Map(string file, bool linear, bool normal = false, bool repeat = false, bool finish = true)
        {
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
