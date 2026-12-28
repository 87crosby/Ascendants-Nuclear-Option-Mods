using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mi26
{
    internal sealed class Model
    {
        readonly Airframe frame;
        readonly Aircraft aircraft;
        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        readonly Dictionary<string, Material[]> finishes = new Dictionary<string, Material[]>();
        readonly Dictionary<Transform, List<Renderer>[]> lods = new Dictionary<Transform, List<Renderer>[]>();

        internal Model(Airframe frame, Aircraft aircraft) { this.frame = frame; this.aircraft = aircraft; }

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

        internal const string GlassMaterial = "Mi26_Ext_Glass";
        internal Material Glass => materials.TryGetValue(GlassMaterial, out var g) ? g : null;

        internal void Attach()
        {
            bool hasFar = File.Exists(Path.Combine(Plugin.DirectoryPath, Mi26Constants.Identity.Files.Lod2));
            var files = hasFar ? new[] { Mi26Constants.Identity.Files.Lod0, Mi26Constants.Identity.Files.Lod1, Mi26Constants.Identity.Files.Lod2 } : new[] { Mi26Constants.Identity.Files.Lod0, Mi26Constants.Identity.Files.Lod1 };
            for (int lod = 0; lod < files.Length; lod++)
            {
                using var r = Open(files[lod], Mi26Constants.Identity.Magics.Game);
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++) ReadMesh(r, lod);
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing art data");
            }
            foreach (var pair in lods)
            {
                var anchor = pair.Key;
                var rend = pair.Value;
                // A separate group follows each rigid, hinged, spinning, or detachable owner.
                // Use aircraft-scale screen height so all small parts switch at comparable distances.
                var node = new GameObject(Mi26Constants.Identity.LodNodeName);
                node.transform.SetParent(anchor, false);
                var lod = node.AddComponent<LODGroup>();
                var h = Mi26Constants.Art.Lod.Heights;
                var levels = new List<LOD> { new LOD(h[0], rend[0].ToArray()), new LOD(hasFar ? h[1] : h[2], rend[1].ToArray()) };
                if (hasFar) levels.Add(new LOD(h[2], rend[2].ToArray()));
                lod.SetLODs(levels.ToArray());
                lod.localReferencePoint = Vector3.zero;
                lod.size = Mi26Constants.Art.Lod.Size;
            }
            var sync = aircraft.gameObject.AddComponent<DamageVisualSync>();
            sync.paintGrey = finishes["Paint"];
            sync.paintCamo = finishes.TryGetValue("PaintCamo", out var camo) ? camo : sync.paintGrey;
            sync.paint = sync.paintGrey;
            sync.palette = finishes["Palette"];
            sync.glass = finishes.TryGetValue("Glass", out var g) ? g : (Glass ? new[] { Glass, Glass, Glass } : null);
        }

        void ReadMesh(BinaryReader r, int level)
        {
            var owner = Text(r); var motion = Text(r); var material = Text(r);
            var color = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float metallic = r.ReadSingle(), smooth = r.ReadSingle();
            var anchor = frame.Owner(owner, motion);
            // Rotating main-rotor art (hub rotator and below) is drawn on the 4 deg art shaft; re-aim it about the hub centre
            // onto the physics shaft (Airframe.PhysicsShaftTilt, RULINGS-SMOKE C7) so it spins in its own plane.
            bool rotor = frame.FollowsPhysicsShaft(anchor);
            var toPhysics = frame.ArtToPhysicsRotor;
            // Let each MeshFilter keep the local coordinates of its moving native parent.
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            var verts = new Vector3[nv]; var normals = new Vector3[nv]; var uv = new Vector2[nv];
            for (int i = 0; i < nv; i++)
            {
                var world = frame.World(Vector(r));
                var normal = aircraft.transform.TransformDirection(Vector(r));
                if (rotor) { world = frame.PhysicsRotorPoint(world); normal = toPhysics * normal; }
                verts[i] = anchor.InverseTransformPoint(world);
                normals[i] = anchor.InverseTransformDirection(normal).normalized;
                uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
            }
            var indices = new int[ni];
            for (int i = 0; i < ni; i++) indices[i] = r.ReadInt32();
            string name = owner + "_" + motion + "_" + material + "_" + level;
            var mesh = new Mesh { name = name, indexFormat = nv > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.triangles = indices;
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            var go = new GameObject(name);
            go.layer = aircraft.gameObject.layer;
            go.transform.SetParent(anchor, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = Material(material, color, metallic, smooth);
            if (color.a < .99f) renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (!lods.TryGetValue(anchor, out var lists)) lods[anchor] = lists = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
            lists[level].Add(renderer);
            // MFD screens (Mi26_Screen*) are found and driven by Mi26Cockpit (L5b) after Attach.
        }

        Texture2D Texture(string file, bool linear, bool keepReadable = false)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear)
            { name = file, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (!texture.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, file)), !keepReadable))
                throw new InvalidDataException(file);
            return texture;
        }

        static Material Placards(Material mat, string file)
        {
            var print = new Texture2D(2, 2, TextureFormat.RGBA32, true, false)
            {
                name = file, filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp, anisoLevel = 4
            };
            if (!print.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, file)), false))
                throw new InvalidDataException(file);
            // The lamps need less detail than the print, so their sheet starts at the first reduced level.
            int side = Mathf.Max(1, print.width >> 1), tall = Mathf.Max(1, print.height >> 1);
            var light = new Color32[side * tall];
            var ink = print.GetPixels32(1);
            for (int i = 0; i < light.Length; i++)
            {
                byte a = ink[i].a;
                light[i] = new Color32((byte)(a * 188 / 255), (byte)(a * 189 / 255), (byte)(a * 178 / 255), 255);
            }
            var lamps = new Texture2D(side, tall, TextureFormat.RGBA32, true, false)
            {
                name = "Mi26 placard lighting", filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp, anisoLevel = 4
            };
            lamps.SetPixels32(light); lamps.Apply(true, true);
            print.Apply(false, true);
            mat.mainTexture = print;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", print);
            mat.SetFloat("_SpecularHighlights", 0);
            mat.SetTexture("_EmissionMap", lamps);
            mat.SetColor("_EmissionColor", Color.black);
            mat.shaderKeywords = new[] { "_EMISSION", "_SPECULARHIGHLIGHTS_OFF" };
            return mat;
        }

        Material Material(string name, Color color, float metal, float smooth)
        {
            if (materials.TryGetValue(name, out var existing)) return existing;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (!shader) throw new InvalidDataException("No supported lit shader available");
            var mat = new Material(shader) { name = name };
            var tint = color.gamma;
            mat.color = tint;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Metallic", metal);
            mat.SetFloat("_Smoothness", smooth);
            mat.SetFloat("_Glossiness", smooth);
            if (name == "Paint")
            {
                var paint = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = "Mi26_paint", filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                if (!paint.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, Mi26Constants.Identity.Files.Paint[0])), false))
                    throw new InvalidDataException(Mi26Constants.Identity.Files.Paint[0]);
                paint.wrapMode = TextureWrapMode.Clamp;
                mat.mainTexture = paint;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", paint);
            }
            if (name == "Mi26_Legends")
            {
                // Static panel print uses a separate UV chart. Its alpha is the light the panel lamps give each letter.
                Mi26Cockpit.Placards = Placards(mat, "Mi26_legends.png");
            }
            if (name == "Palette")
            {
                mat.mainTexture = Texture(Mi26Constants.Identity.Files.Palette, false, true);
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mat.mainTexture);
                mat.SetTexture("_MetallicGlossMap", Texture(Mi26Constants.Identity.Files.Surface, true));
                mat.EnableKeyword("_METALLICSPECGLOSSMAP"); mat.EnableKeyword("_METALLICGLOSSMAP");
            }
            if (color.a < .99f)
            {
                mat.SetFloat("_Surface", 1); mat.SetFloat("_Mode", 3);
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0); mat.SetInt("_Cull", (int)CullMode.Off);
                mat.SetOverrideTag("RenderType", "Transparent"); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.EnableKeyword("_ALPHABLEND_ON"); mat.renderQueue = (int)RenderQueue.Transparent;
                mat.SetShaderPassEnabled("ShadowCaster", false);
            }
            if (name == GlassMaterial)
            {
                var cracked = DamageFinishes.BuildCrackedGlass(mat);
                finishes["Glass"] = new[] { mat, cracked[0], cracked[1] };
            }
            if (name == "Paint" || name == "Palette")
            {
                var variants = DamageFinishes.Build(mat, name == "Paint");
                finishes.Add(name, new[] { mat, variants[0], variants[1], variants[2] });
                if (name == "Paint")
                {
                    string camoPath = Path.Combine(Plugin.DirectoryPath, Mi26Constants.Identity.Files.Paint[1]);
                    if (File.Exists(camoPath))
                    {
                        var camoTex = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = "Mi26_paint_camo", filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                        if (!camoTex.LoadImage(File.ReadAllBytes(camoPath), false))
                            throw new InvalidDataException(camoPath);
                        camoTex.wrapMode = TextureWrapMode.Clamp;
                        var camoMat = new Material(mat) { name = "Paint_Camo" };
                        camoMat.mainTexture = camoTex;
                        if (camoMat.HasProperty("_BaseMap")) camoMat.SetTexture("_BaseMap", camoTex);
                        var camoVariants = DamageFinishes.Build(camoMat, true);
                        finishes.Add("PaintCamo", new[] { camoMat, camoVariants[0], camoVariants[1], camoVariants[2] });
                    }
                }
            }
            materials.Add(name, mat);
            return mat;
        }

        internal void BindColliders()
        {
            using var r = Open(Mi26Constants.Identity.Files.Hulls, Mi26Constants.Identity.Magics.Hulls);
            var owned = new HashSet<Collider>();
            // 0.35: impact damage is skipped between equal physics materials and the impact effect goes by the material, so the
            // added hulls carry the donor's (Metal) too.
            var metal = aircraft.GetComponentsInChildren<MeshCollider>(true).Select(c => c.sharedMaterial).FirstOrDefault(m => m);
            int count = r.ReadInt32();
            for (int k = 0; k < count; k++)
            {
                string shape = Text(r);
                int suffix = shape.IndexOf('.');
                string owner = suffix < 0 ? shape : shape.Substring(0, suffix);
                var anchor = frame.ColliderOwner(owner);
                int n = r.ReadInt32(), ni = r.ReadInt32();
                var points = new Vector3[n]; var tris = new int[ni];
                for (int j = 0; j < n; j++) points[j] = anchor.InverseTransformPoint(frame.World(Vector(r)));
                for (int j = 0; j < ni; j++) tris[j] = r.ReadInt32();
                var mesh = new Mesh { name = Mi26Constants.Identity.ColliderPrefix + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                if (!collider.sharedMaterial) collider.sharedMaterial = metal;
                owned.Add(collider);
            }
            // Disable donor colliders on retired phantom parts (shoulder_L/R, tailrotor).
            // Functional sensor triggers and landing-gear contacts stay with their native components.
            foreach (var part in aircraft.GetComponentsInChildren<UnitPart>(true))
                foreach (var collider in part.GetComponents<Collider>())
                    if (!owned.Contains(collider) && !collider.isTrigger) collider.enabled = false;
            var contacts = aircraft.gameObject.AddComponent<HullContacts>();
            contacts.shapes = aircraft.GetComponentsInChildren<Collider>(true)
                .Where(c => !c.isTrigger && (c.enabled || c.GetComponent<LandingGear>())).ToArray();
            contacts.owners = contacts.shapes.Select(c => c.GetComponentInParent<UnitPart>(true)).ToArray();
        }
    }
}
