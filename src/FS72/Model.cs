using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace FS72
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

        MeshRenderer left,right,video;
        Material lettering;
        Color32[] glow;
        // The near seat has two layers, trim sheet and swatches. The far ones have one.
        readonly List<MeshRenderer>[] seatLayers = { new List<MeshRenderer>(), new List<MeshRenderer>(), new List<MeshRenderer>() };
        internal Material Glass => materials["Amber"];

        internal void Attach()
        {
            bool hasFar = File.Exists(Path.Combine(Plugin.DirectoryPath, "FS72_LOD2.game"));
            var files = hasFar ? new[] { "FS72.game", "FS72_LOD1.game", "FS72_LOD2.game" } : new[] { "FS72.game", "FS72_LOD1.game" };
            for (int lod = 0; lod < files.Length; lod++)
            {
                using var r = Open(files[lod], "F72G");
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
                var node = new GameObject("FS72_LOD");
                node.transform.SetParent(anchor, false);
                var lod = node.AddComponent<LODGroup>();
                var levels = new List<LOD> { new LOD(.14f, rend[0].ToArray()), new LOD(hasFar ? .04f : .0008f, rend[1].ToArray()) };
                if (hasFar) levels.Add(new LOD(.0008f, rend[2].ToArray()));
                lod.SetLODs(levels.ToArray());
                lod.localReferencePoint = Vector3.zero;
                lod.size = 20.8f;

            }
            if(!left || !right)throw new InvalidDataException("Gyrfalcon instrument surfaces missing");
            if (seatLayers.Take(files.Length).Any(level => level.Count == 0)) throw new InvalidDataException("Gyrfalcon seat layer missing");
            var seat = aircraft.gameObject.AddComponent<SeatVisibility>();
            seat.pilot = aircraft.pilots.Single();
            seat.layers = seatLayers.SelectMany(level => level).ToArray();
            Displays.Install(aircraft,left,right);
            aircraft.GetComponent<Displays>().lettering = lettering;
            VideoDisplay.Install(aircraft,video);
            var sync=aircraft.gameObject.AddComponent<Weathering>();
            sync.paint=finishes["Paint"]; sync.hardware=finishes["Palette"]; sync.mech=finishes["Mech"]; sync.glass=finishes["Glass"];
            sync.renderers=lods.Values.SelectMany(levels=>levels).SelectMany(list=>list).OfType<MeshRenderer>().ToArray();
            sync.regions=sync.renderers.Select(r=>r.GetComponentInParent<UnitPart>(true)).ToArray();
        }

        void ReadMesh(BinaryReader r, int level)
        {
            var owner = Text(r); var motion = Text(r); var material = Text(r);
            var color = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float metallic = r.ReadSingle(), smooth = r.ReadSingle();
            bool isSeat = motion == "FS72_Seat";
            var anchor = frame.Owner(owner, isSeat ? "Fixed" : motion);
            var wheelOffset=Vector3.zero;
            // Let each MeshFilter keep the local coordinates of its moving native parent.
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            var verts = new Vector3[nv]; var normals = new Vector3[nv]; var uv = new Vector2[nv];
            for (int i = 0; i < nv; i++)
            {
                verts[i] = anchor.InverseTransformPoint(frame.World(Vector(r) + wheelOffset));
                normals[i] = anchor.InverseTransformDirection(aircraft.transform.TransformDirection(Vector(r))).normalized;
                uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
            }
            var indices = new int[ni];
            for (int i = 0; i < ni; i++) indices[i] = r.ReadInt32();
            var look = Material(material, color, metallic, smooth);
            int[] letters = null;
            if (level == 0 && owner == "cockpit" && material == "Palette" && motion.IndexOf("Seat", StringComparison.Ordinal) < 0)
                indices = Letters.Split(glow, verts, uv, indices, out letters);
            string name = owner + "_" + motion + "_" + material + "_" + level;
            var mesh = new Mesh { name = name, indexFormat = nv > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.triangles = indices;
            mesh.RecalculateBounds();
            if (material == "Paint" || material == "Mech") mesh.RecalculateTangents();
            mesh.UploadMeshData(true);
            var go = new GameObject(name);
            go.layer = aircraft.gameObject.layer;
            go.transform.SetParent(anchor, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = look;
            if (color.a < .99f) renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (!lods.TryGetValue(anchor, out var lists)) lods[anchor] = lists = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
            lists[level].Add(renderer);
            if (letters != null && letters.Length > 0)
                lists[level].Add(Letters.Attach(go, lettering, verts, normals, uv, letters));
            if (isSeat)
            {
                if (owner != "cockpit" || material != "Palette" && material != "Mech" || seatLayers[level].Any(layer => layer.sharedMaterial == look))
                    throw new InvalidDataException("Unexpected Gyrfalcon seat mesh " + name);
                seatLayers[level].Add(renderer);
            }
            if(level==0 && material=="ScreenL")left=renderer;
            if(level==0 && material=="ScreenR")right=renderer;
            if(level==0 && material=="ScreenCam")video=renderer;
        }

        Texture2D Texture(string file, bool linear, bool keepReadable = false)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear)
            { name = file, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (!texture.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, file)), !keepReadable))
                throw new InvalidDataException(file);
            return texture;
        }

        // One finished sheet, compressed with all its mips by Source/Art/textures.py. It goes to the card as it is.
        static Texture2D Map(string file, bool linear, bool repeat)
        {
            using var r = Open(file, "F72T");
            var format = (TextureFormat)r.ReadInt32();
            int width = r.ReadInt32(), height = r.ReadInt32(), mips = r.ReadInt32(), size = r.ReadInt32();
            if (r.BaseStream.Length - r.BaseStream.Position != size || !SystemInfo.SupportsTextureFormat(format)) throw new InvalidDataException(file);
            var t = new Texture2D(width, height, format, mips, linear) { name = Path.GetFileNameWithoutExtension(file), filterMode = FilterMode.Trilinear, anisoLevel = 8 };
            t.wrapModeU = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp; t.wrapModeV = TextureWrapMode.Clamp;
            t.LoadRawTextureData(r.ReadBytes(size)); t.Apply(false, true);
            return t;
        }

        // Colour, relief and finish. Red = metal, green = occlusion, alpha = gloss, so one sheet serves both slots.
        // These three keywords together are a set the player build holds.
        static void Mapped(Material mat, Texture2D color, string stem, bool repeat)
        {
            mat.mainTexture = color; mat.SetTexture("_BaseMap", color);
            mat.SetTexture("_BumpMap", Map(stem + "_n.tex", true, repeat)); mat.SetFloat("_BumpScale", 1f); mat.EnableKeyword("_NORMALMAP");
            var surface = Map(stem + "_ms.tex", true, repeat);
            mat.SetTexture("_MetallicGlossMap", surface); mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.SetTexture("_OcclusionMap", surface); mat.SetFloat("_OcclusionStrength", 1f); mat.EnableKeyword("_OCCLUSIONMAP");
            // The sheet holds the gloss. These only scale it, and the damage stages turn them down.
            mat.SetFloat("_Smoothness", 1f); mat.SetFloat("_Glossiness", 1f);
        }

        Material Material(string name, Color color, float metal, float smooth)
        {
            if (materials.TryGetValue(name, out var existing)) return existing;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (!shader) throw new InvalidDataException("No supported lit shader available");
            var mat = new Material(shader) { name = name };
            if(name.StartsWith("Screen", StringComparison.Ordinal)) { color=new Color(.008f,.023f,.028f,1f); smooth=.18f; }
            // Against the midday sky the outward face needs a deeper copper
            // absorption than the studio glass. Back face stays culled below.
            if (name=="Amber") color=new Color(.63f,.232f,.062f,.328f);
            var tint = color.gamma;
            mat.color = tint;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Metallic", metal);
            mat.SetFloat("_Smoothness", smooth);
            mat.SetFloat("_Glossiness", smooth);
            Texture2D drawing = null;
            if (name == "Paint")
            {
                Mapped(mat, Map("FS72_paint.tex", false, false), "FS72_paint", false);
                drawing = new Texture2D(2, 2, TextureFormat.RGBA32, false, false) { name = "FS72_paint", filterMode = FilterMode.Trilinear, anisoLevel = 8, wrapMode = TextureWrapMode.Clamp };
                if (!drawing.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, "FS72_paint.png")), false)) throw new InvalidDataException("FS72_paint.png");
            }
            if (name == "Mech")
            {
                Mapped(mat, Map("FS72_mech.tex", false, true), "FS72_mech", true);
                finishes.Add(name, DamageFinishes.Hardware(mat, new[] { 1, 2, 3 }.Select(k => Map("FS72_mech_" + k + ".tex", false, true)).ToArray()));
            }
            if (name == "Palette")
            {
                mat.mainTexture = Texture("FS72_colors.png", false, true);
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mat.mainTexture);
                var surface=Texture("FS72_surface.png", true, true);
                mat.SetTexture("_MetallicGlossMap", surface);
                // This keyword set has no shader variant in the player, so it never lights.
                // It stays because the set decides which variant the airframe is drawn with.
                if(mat.HasProperty("_EmissionMap") && mat.HasProperty("_EmissionColor"))
                {
                    var ink=((Texture2D)mat.mainTexture).GetPixels32();
                    var mask=surface.GetPixels32();
                    for(int i=0;i<ink.Length;i++)
                    {
                        int weight=mask[i].b;
                        ink[i]=new Color32((byte)(ink[i].r*weight/255),(byte)(ink[i].g*weight/255),
                            (byte)(ink[i].b*weight/255),255);
                    }
                    var backlight=new Texture2D(surface.width,surface.height,TextureFormat.RGBA32,false)
                        { name="FS72 Legend lighting", filterMode=FilterMode.Point };
                    backlight.SetPixels32(ink);backlight.Apply(false,true);
                    mat.SetTexture("_EmissionMap",backlight);
                    mat.SetColor("_EmissionColor",new Color(.39f,.44f,.41f,1));
                    mat.EnableKeyword("_EMISSION");
                }
                mat.EnableKeyword("_METALLICSPECGLOSSMAP"); mat.EnableKeyword("_METALLICGLOSSMAP");
                // The finish texture's blue channel marks the legends, which light here.
                glow = surface.GetPixels32();
                lettering = Letters.Ink(shader, (Texture2D)mat.mainTexture, surface, glow);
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
            if (name == "Amber")
            {
                // Intact glazing has just the outward amber face. From the pilot's
                // side no environment probe or specular layer covers the scenery.
                mat.SetFloat("_SpecularHighlights",0); mat.SetFloat("_EnvironmentReflections",0);
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                var cracked = DamageFinishes.BuildCrackedGlass(mat);
                mat.SetInt("_Cull",(int)CullMode.Back);
                finishes["Glass"] = new[] { mat, cracked[0], cracked[1] };
            }
            if (name == "Paint" || name == "Palette")
            {
                var variants = DamageFinishes.Build(mat, name == "Paint", drawing);
                if (drawing) UnityEngine.Object.Destroy(drawing);
                finishes.Add(name, new[] { mat, variants[0], variants[1], variants[2] });
            }
            materials.Add(name, mat);
            return mat;
        }

        internal void BindColliders()
        {
            using var r = Open("FS72.hulls", "F72H");
            var owned = new HashSet<Collider>();
            int count = r.ReadInt32();
            for (int k = 0; k < count; k++)
            {
                string shape = Text(r);
                int suffix = shape.IndexOf('.');
                string owner = suffix < 0 ? shape : shape.Substring(0, suffix);
                var anchor = frame.ColliderOwner(owner);
                int n = r.ReadInt32(), ni = r.ReadInt32();
                var points = new Vector3[n]; var tris = new int[ni];
                var statusVertices = new Vector2[n];
                for (int j = 0; j < n; j++)
                {
                    var position = Vector(r);
                    statusVertices[j] = new Vector2(position.x, position.z);
                    points[j] = anchor.InverseTransformPoint(frame.World(position));
                }
                for (int j = 0; j < ni; j++) tris[j] = r.ReadInt32();
                frame.panel.Add(anchor.name, statusVertices, tris);
                var mesh = new Mesh { name = "FS72_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                owned.Add(collider);
            }
            // Native contact hulls are replaced on their original unit parts.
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

