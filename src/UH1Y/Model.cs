using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace UH1Y
{
    internal sealed class Model
    {
        readonly Airframe frame;
        readonly Aircraft aircraft;
        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        readonly Dictionary<string, Material[]> finishes = new Dictionary<string, Material[]>();
        readonly Dictionary<Transform, List<Renderer>[]> lods = new Dictionary<Transform, List<Renderer>[]>();

        // The lettering carries its own lamp-lit material.
        Color32[] letterMask;
        Material lettering;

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

        internal Material Glass => materials["UH1Y_Ext_Glass"];

        internal void Attach()
        {
            bool hasFar = File.Exists(Path.Combine(Plugin.DirectoryPath, "UH1Y_LOD2.game"));
            var files = hasFar ? new[] { "UH1Y.game", "UH1Y_LOD1.game", "UH1Y_LOD2.game" } : new[] { "UH1Y.game", "UH1Y_LOD1.game" };
            for (int lod = 0; lod < files.Length; lod++)
            {
                using var r = Open(files[lod], "H60G");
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
                var node = new GameObject("UH1Y_LOD");
                node.transform.SetParent(anchor, false);
                var lod = node.AddComponent<LODGroup>();
                var levels = new List<LOD> { new LOD(.14f, rend[0].ToArray()), new LOD(hasFar ? .04f : .0008f, rend[1].ToArray()) };
                if (hasFar) levels.Add(new LOD(.0008f, rend[2].ToArray()));
                lod.SetLODs(levels.ToArray());
                lod.localReferencePoint = Vector3.zero;
                lod.size = Airframe.LodSize;

                var stages = rend.SelectMany(level => level).Where(r => r.name.Contains("_FanFront_") || r.name.Contains("_FanRear_")).ToArray();
                if (stages.Length > 0)
                {
                    string owner = stages[0].name.Split('_')[0];
                    string side = owner.Substring(owner.Length-1);
                    bool front = owner.StartsWith("Intake",StringComparison.Ordinal);
                    var shaft = new GameObject(front ? "UH1Y_Compressor" : "UH1Y_Turbine").transform;
                    shaft.SetParent(anchor,false);
                    shaft.position = frame.World(Dims.Mirror(front ? Dims.FanFront : Dims.FanRear,side=="L" ? -1f : 1f));
                    shaft.rotation = aircraft.transform.rotation;
                    foreach (var stage in stages) stage.transform.SetParent(shaft,true);
                    var spin = shaft.gameObject.AddComponent<EngineStage>();
                    spin.engine = frame.Owner("Engine"+side,"Fixed").GetComponent<TurbineEngine>();
                    spin.carrier = anchor.GetComponent<UnitPart>();
                    spin.sign = side=="L" ? -1 : 1;
                    if (!spin.engine || !spin.carrier) throw new InvalidDataException("Missing drive for "+owner);
                }
                // Engine nacelle outboard service cover hinge (hinges open -> blows off to expose the engine core)
                var covers = rend.SelectMany(level => level).Where(r => r.name.Contains("_CowlCover_")).ToArray();
                if (covers.Length > 0)
                {
                    float side = covers[0].name.StartsWith("EngineL_", StringComparison.Ordinal) ? -1f : 1f;
                    var hinge = new GameObject("UH1Y_CowlHinge").transform;
                    hinge.SetParent(anchor, false);
                    hinge.position = frame.World(Dims.Mirror(Dims.CowlHinge,side));
                    hinge.rotation = aircraft.transform.rotation;
                    foreach (var cover in covers) cover.transform.SetParent(hinge, true);
                }

                // Cabin doors run aft on their rails. Rollers sit at the door centre.
                foreach (var (tag, side) in new[] { ("_DoorL_", -1f), ("_DoorR_", 1f) })
                {
                    var doorRenderers = rend.SelectMany(level => level).Where(r => r.name.Contains(tag)).ToArray();
                    if (doorRenderers.Length == 0) continue;
                    var slide = new GameObject(side < 0 ? "UH1Y_DoorSlideL" : "UH1Y_DoorSlideR").transform;
                    slide.SetParent(anchor, false);
                    slide.SetPositionAndRotation(frame.World(new Vector3(side * 1.15f, 1.42f, .34f)), aircraft.transform.rotation);
                    foreach (var dr in doorRenderers) dr.transform.SetParent(slide, true);
                }
            }
            aircraft.GetComponent<FlightDisplays>().lettering = lettering;
            var sync = aircraft.gameObject.AddComponent<DamageVisualSync>();
            sync.paintGrey = finishes["Paint"];
            sync.paintCamo = finishes.TryGetValue("PaintCamo", out var camo) ? camo : sync.paintGrey;
            sync.paint = sync.paintGrey;
            sync.palette = finishes["Palette"];
            sync.glass = finishes.TryGetValue("Glass", out var g) ? g : new[] { Glass, Glass, Glass };
        }

        void ReadMesh(BinaryReader r, int level)
        {
            var owner = Text(r); var motion = Text(r); var material = Text(r);
            var color = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float metallic = r.ReadSingle(), smooth = r.ReadSingle();
            var anchor = frame.Owner(owner, motion);
            
            // Let each MeshFilter keep the local coordinates of its moving native parent.
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            // The stock right wheel is mirrored, so normals need the transposed matrix, not a plain rotation.
            var toLocal = anchor.localToWorldMatrix.transpose;
            var verts = new Vector3[nv]; var normals = new Vector3[nv]; var uv = new Vector2[nv];
            for (int i = 0; i < nv; i++)
            {
                verts[i] = anchor.InverseTransformPoint(frame.World(Vector(r)));
                normals[i] = toLocal.MultiplyVector(aircraft.transform.TransformDirection(Vector(r))).normalized;
                uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
            }
            var indices = new int[ni];
            for (int i = 0; i < ni; i++) indices[i] = r.ReadInt32();
            if (color.a < .99f) (verts, normals, uv, indices) = TwoFaces(verts, normals, uv, indices);
            // Unity turns the visible side round under a mirrored parent, so the faces must be wound the other way there.
            if (anchor.localToWorldMatrix.determinant < 0)
                for (int i = 0; i + 2 < indices.Length; i += 3) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
            string name = owner + "_" + motion + "_" + material + "_" + level;
            int[] ink = null;
            if (level == 0 && material == "Palette")
            {
                Material(material, color, metallic, smooth);
                indices = Letters.Split(letterMask, uv, indices, out ink);
            }
            var mesh = new Mesh { name = name, indexFormat = verts.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.triangles = indices;
            mesh.RecalculateBounds();
            mesh.UploadMeshData(!material.StartsWith("UH1Y_Screen",StringComparison.Ordinal));
            var go = new GameObject(name);
            go.layer = aircraft.gameObject.layer;
            go.transform.SetParent(anchor, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = Material(material, color, metallic, smooth);
            if (color.a < .99f) renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (!lods.TryGetValue(anchor, out var lists)) lods[anchor] = lists = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
            lists[level].Add(renderer);
            if (ink != null && ink.Length > 0)
                lists[0].Add(Letters.Attach(go, name.Replace("_Palette_", "_Lettering_"), lettering, verts, normals, uv, ink));
            if (level < 2 && (material == "UH1Y_ScreenL" || material == "UH1Y_ScreenR"))
            {
                var displays = aircraft.GetComponent<FlightDisplays>() ?? aircraft.gameObject.AddComponent<FlightDisplays>();
                if (level == 0)
                {
                    displays.shafts = aircraft.GetComponentsInChildren<RotorShaft>(true);
                    displays.tail = aircraft.GetComponentInChildren<DuctedFan>(true);
                    displays.turbines = aircraft.GetComponentsInChildren<TurbineEngine>(true);
                    bool pilot = owner == "Cabin", leftHand = material.EndsWith("L");
                    if (pilot && leftHand) displays.left = renderer;
                    else if (pilot) displays.right = renderer;
                    else if (leftHand) displays.crewLeft = renderer;
                    else displays.crewRight = renderer;
                }
                else if (material.EndsWith("L")) displays.leftRepeats.Add(renderer);
                else displays.rightRepeats.Add(renderer);
            }
        }

        // A pane needs a face for each side. Seen from behind, a normal points away from the eye
        // and the shader answers with the full mirror reflection of a grazing view.
        static (Vector3[], Vector3[], Vector2[], int[]) TwoFaces(Vector3[] verts, Vector3[] normals, Vector2[] uv, int[] indices)
        {
            int n = verts.Length, m = indices.Length;
            var faces = new int[m * 2];
            for (int i = 0; i < m; i += 3)
            {
                int a = indices[i], b = indices[i+1], c = indices[i+2];
                if (Vector3.Dot(Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]), normals[a] + normals[b] + normals[c]) < 0) (b, c) = (c, b);
                faces[i] = a; faces[i+1] = b; faces[i+2] = c;
                faces[m+i] = n + a; faces[m+i+1] = n + c; faces[m+i+2] = n + b;
            }
            return (verts.Concat(verts).ToArray(), normals.Concat(normals.Select(v => -v)).ToArray(), uv.Concat(uv).ToArray(), faces);
        }

        Texture2D Texture(string file, bool linear, bool keepReadable = false)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear)
            { name = file, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (!texture.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, file)), !keepReadable))
                throw new InvalidDataException(file);
            return texture;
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
                var paint = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = "UH1Y_paint", filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                if (!paint.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, "UH1Y_paint.png")), false))
                    throw new InvalidDataException("UH1Y_paint.png");
                paint.wrapMode = TextureWrapMode.Clamp;
                mat.mainTexture = paint;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", paint);
            }
            if (name == "Palette")
            {
                mat.mainTexture = Texture("UH1Y_colors.png", false, true);
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mat.mainTexture);
                var surface = Texture("UH1Y_surface.png", true, true);
                letterMask = surface.GetPixels32();
                lettering = Letters.Ink(shader, (Texture2D)mat.mainTexture, surface, letterMask);
                mat.SetTexture("_MetallicGlossMap", surface);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP"); mat.EnableKeyword("_METALLICGLOSSMAP");
            }
            if (color.a < .99f)
            {
                mat.SetFloat("_Surface", 1); mat.SetFloat("_Mode", 3);
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0); mat.SetInt("_Cull", (int)CullMode.Back);
                mat.SetOverrideTag("RenderType", "Transparent"); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.EnableKeyword("_ALPHABLEND_ON"); mat.renderQueue = (int)RenderQueue.Transparent;
                mat.SetShaderPassEnabled("ShadowCaster", false);
            }
            if (name == "UH1Y_Ext_Glass")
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
                    string camoPath = Path.Combine(Plugin.DirectoryPath, "UH1Y_paint_camo.png");
                    if (File.Exists(camoPath))
                    {
                        var camoTex = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = "UH1Y_paint_camo", filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                        if (!camoTex.LoadImage(File.ReadAllBytes(camoPath), false))
                            throw new InvalidDataException("UH1Y_paint_camo.png");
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
            using var r = Open("UH1Y.hulls", "H60H");
            var owned = new HashSet<Collider>();
            // A shell without a surface material gives concrete dust when it is hit.
            var metal = aircraft.GetComponentsInChildren<UnitPart>(true).SelectMany(p => p.GetComponents<Collider>()).Select(c => c.sharedMaterial).FirstOrDefault(m => m);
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
                var mesh = new Mesh { name = "UH1Y_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                if (!collider.sharedMaterial) collider.sharedMaterial = metal;
                owned.Add(collider);
            }
            // Disable extra donor colliders left after binding the new shells.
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
