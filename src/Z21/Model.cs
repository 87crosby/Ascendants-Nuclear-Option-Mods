using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Z21
{
    internal sealed class Model
    {
        readonly Airframe frame;
        readonly Aircraft aircraft;
        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        readonly Dictionary<string, Material[]> finishes = new Dictionary<string, Material[]>();
        readonly Dictionary<Transform, List<Renderer>[]> lods = new Dictionary<Transform, List<Renderer>[]>();
        readonly Dictionary<string, GearVisuals> gear = new Dictionary<string, GearVisuals>();

        // Upper edge of each crew door, where its roof hinge runs.
        readonly Dictionary<string, Vector3> doorTops = new Dictionary<string, Vector3>();

        readonly StretchMap stretch = new StretchMap();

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

        internal Material Glass => materials["Z21_Ext_Glass"];

        internal void Attach()
        {
            bool hasFar = File.Exists(Path.Combine(Plugin.DirectoryPath, "Z21_LOD2.game"));
            var files = hasFar ? new[] { "Z21.game", "Z21_LOD1.game", "Z21_LOD2.game" } : new[] { "Z21.game", "Z21_LOD1.game" };
            for (int lod = 0; lod < files.Length; lod++)
            {
                using var r = Open(files[lod], "Z21G");
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++) ReadMesh(r, lod);
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing art data");
            }
            BuildFinishes();
            foreach (var leg in gear.Values) leg.Pose();
            foreach (var pair in lods)
            {
                var anchor = pair.Key;
                var rend = pair.Value;
                // A separate group follows each rigid, hinged, spinning, or detachable owner.
                // Use aircraft-scale screen height so all small parts switch at comparable distances.
                var node = new GameObject("Z21_LOD");
                node.transform.SetParent(anchor, false);
                var lod = node.AddComponent<LODGroup>();
                var levels = new List<LOD> { new LOD(.14f, rend[0].ToArray()), new LOD(hasFar ? .04f : .0008f, rend[1].ToArray()) };
                if (hasFar) levels.Add(new LOD(.0008f, rend[2].ToArray()));
                lod.SetLODs(levels.ToArray());
                lod.localReferencePoint = Vector3.zero;
                lod.size = Layout.VisualSize;

                // Engine nacelle outboard service cover hinge (opens, then blows off and exposes the engine core)
                var covers = rend.SelectMany(level => level).Where(r => r.name.Contains("_CowlCover_")).ToArray();
                if (covers.Length > 0)
                {
                    float side = covers[0].name.StartsWith("EngineL_", StringComparison.Ordinal) ? -1f : 1f;
                    var hinge = new GameObject("Z21_CowlHinge").transform;
                    hinge.SetParent(anchor, false);
                    hinge.position = frame.World(Layout.Side(Layout.CowlHinge, side));
                    hinge.rotation = aircraft.transform.rotation;
                    foreach (var cover in covers) cover.transform.SetParent(hinge, true);
                }

                // Gull-wing cockpit door hinges on Canopy (doors spring ajar upward on damage -> blow off!)
                foreach (var (tag, side) in new[] { ("_DoorL_", -1f), ("_DoorR_", 1f) })
                {
                    var doorRenderers = rend.SelectMany(level => level).Where(r => r.name.Contains(tag)).ToArray();
                    if (doorRenderers.Length == 0) continue;
                    var hinge = new GameObject(side < 0 ? "Z21_DoorHingeL" : "Z21_DoorHingeR").transform;
                    hinge.SetParent(anchor, false);
                    hinge.position = frame.World(doorTops[tag]);
                    hinge.rotation = aircraft.transform.rotation;
                    foreach (var dr in doorRenderers) dr.transform.SetParent(hinge, true);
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

        // The stock right wheel hangs on a mirrored node. The transposed matrix keeps normals true there,
        // and CreateMesh turns the triangles round because the engine flips culling on such a node.
        static Vector3 LocalNormal(Transform t, Vector3 world) => t.localToWorldMatrix.transpose.MultiplyVector(world).normalized;

        void ReadMesh(BinaryReader r, int level)
        {
            var owner = Text(r); var motion = Text(r); var material = Text(r);
            var color = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float metallic = r.ReadSingle(), smooth = r.ReadSingle();
            var anchor = frame.Owner(owner, motion);
            bool gearPart = owner.StartsWith("Gear",StringComparison.Ordinal) && motion=="Fixed";
            var wheelOffset = motion == "Wheel" ? Vector3.down * Airframe.Compression(owner) : Vector3.zero;
            // Let each MeshFilter keep the local coordinates of its moving native parent.
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            var verts = new Vector3[nv]; var normals = new Vector3[nv]; var uv = new Vector2[nv];
            for (int i = 0; i < nv; i++)
            {
                var point = Vector(r);
                var normal = Vector(r);
                verts[i] = gearPart ? point : anchor.InverseTransformPoint(frame.World(point + wheelOffset));
                normals[i] = gearPart ? normal : LocalNormal(anchor, aircraft.transform.TransformDirection(normal));
                uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                if (level == 0 && motion.StartsWith("Door", StringComparison.Ordinal))
                {
                    string tag = "_" + motion + "_";
                    if (!doorTops.TryGetValue(tag, out var top) || point.y > top.y) doorTops[tag] = point;
                }
            }
            var indices = new int[ni];
            for (int i = 0; i < ni; i++) indices[i] = r.ReadInt32();
            if (level == 0 && material == "Paint") stretch.Add(verts, uv, indices);
            if (gearPart)
            {
                // Distant support geometry is derived from whole LOD1 islands.
                if (level==2) return;
                if (!gear.TryGetValue(owner, out var rig))
                    gear.Add(owner,rig=GearVisuals.Bind(frame,aircraft.transform,owner));
                var parts = rig.Parts(verts,indices,out var distant);
                foreach (var part in parts.Distinct())
                {
                    var mapping = new int[nv];
                    var v = new List<Vector3>();
                    var n = new List<Vector3>();
                    var u = new List<Vector2>();
                    for (int i=0; i<nv; i++)
                    {
                        if (parts[i]!=part) continue;
                        mapping[i] = v.Count;
                        var local = part.InverseTransformPoint(frame.World(verts[i]));
                        v.Add(local);
                        n.Add(LocalNormal(part, aircraft.transform.TransformDirection(normals[i])));
                        u.Add(uv[i]);
                    }
                    var faces = new List<int>();
                    var far = new List<int>();
                    foreach (int i in indices)
                    {
                        if (parts[i]!=part) continue;
                        faces.Add(mapping[i]);
                        if (level==1 && distant[i]) far.Add(mapping[i]);
                    }
                    var label = part.name+"_"+material+"_";
                    var xyz = v.ToArray(); var norm = n.ToArray(); var tex = u.ToArray();
                    CreateMesh(part,anchor,label+level,level,material,color,metallic,smooth,xyz,norm,tex,faces.ToArray());
                    if (far.Count>0)
                        CreateMesh(part,anchor,label+"2",2,material,color,metallic,smooth,xyz,norm,tex,far.ToArray());
                }
                return;
            }
            string name = owner + "_" + motion + "_" + material + "_" + level;
            // Switch the wheel and its matching support together.
            var group = motion=="Wheel" ? frame.Owner(owner,"Fixed") : anchor;
            if (owner == "RotorTail" && level < 2)
            {
                // The blades fade at speed, the hub stays solid: two meshes.
                foreach (bool blades in new[] { false, true })
                {
                    var map = Enumerable.Repeat(-1, nv).ToArray();
                    var used = new List<int>();
                    var faces = new List<int>();
                    for (int i = 0; i < ni; i += 3)
                    {
                        if (TailSweep.IsBlade(verts[indices[i]], verts[indices[i+1]], verts[indices[i+2]]) != blades) continue;
                        for (int k = i; k < i + 3; k++)
                        {
                            int v = indices[k];
                            if (map[v] < 0) { map[v] = used.Count; used.Add(v); }
                            faces.Add(map[v]);
                        }
                    }
                    if (faces.Count == 0) continue;
                    CreateMesh(anchor,group,"RotorTail_" + (blades ? "Blades_" : "Hub_") + material + "_" + level,level,material,color,metallic,smooth,
                        used.Select(v => verts[v]).ToArray(),used.Select(v => normals[v]).ToArray(),used.Select(v => uv[v]).ToArray(),faces.ToArray());
                }
                return;
            }
            CreateMesh(anchor,group,name,level,material,color,metallic,smooth,verts,normals,uv,indices);
        }

        void CreateMesh(Transform anchor, Transform group, string name, int level, string material,
                        Color color, float metallic, float smooth, Vector3[] verts, Vector3[] normals,
                        Vector2[] uv, int[] indices)
        {
            if (material == "Z21_Ext_Glass") (verts, normals, uv, indices) = TwoFaces(verts, normals, uv, indices);
            if (anchor.localToWorldMatrix.determinant < 0)
            {
                indices = (int[])indices.Clone();
                for (int i = 0; i < indices.Length; i += 3) (indices[i+1], indices[i+2]) = (indices[i+2], indices[i+1]);
            }
            int[] ink = null;
            if (level == 0 && material == "Palette")
            {
                Material(material, color, metallic, smooth);
                indices = Letters.Split(letterMask, uv, indices, out ink);
            }
            var mesh = new Mesh { name = name, indexFormat = verts.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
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
            if (!lods.TryGetValue(group, out var lists)) lods[group] = lists = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
            lists[level].Add(renderer);
            if (ink != null && ink.Length > 0)
                lists[0].Add(Letters.Attach(go, name.Replace("_Palette_", "_Lettering_"), lettering, verts, normals, uv, ink));
            if (level == 0 && (material == "Z21_ScreenL" || material == "Z21_ScreenR"))
            {
                var displays = aircraft.GetComponent<FlightDisplays>() ?? aircraft.gameObject.AddComponent<FlightDisplays>();
                displays.shafts = aircraft.GetComponentsInChildren<RotorShaft>(true);
                displays.tail = aircraft.GetComponentInChildren<DuctedFan>(true);
                displays.turbines = aircraft.GetComponentsInChildren<TurbineEngine>(true);
                if (material.EndsWith("L")) displays.left = renderer; else displays.right = renderer;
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
                var paint = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = "Z21_paint", filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                if (!paint.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, "Z21_paint.png")), false))
                    throw new InvalidDataException("Z21_paint.png");
                paint.wrapMode = TextureWrapMode.Clamp;
                mat.mainTexture = paint;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", paint);
            }
            if (name == "Palette")
            {
                mat.mainTexture = Texture("Z21_colors.png", false, true);
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mat.mainTexture);
                var surface = Texture("Z21_surface.png", true, true);
                letterMask = surface.GetPixels32();
                lettering = Letters.Ink(shader, (Texture2D)mat.mainTexture, surface, letterMask);
                mat.SetTexture("_MetallicGlossMap", surface);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP"); mat.EnableKeyword("_METALLICGLOSSMAP");
            }
            if (color.a < .99f)
            {
                mat.SetFloat("_Surface", 1); mat.SetFloat("_Mode", 3);
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0); mat.SetInt("_Cull", (int)(name == "Z21_Ext_Glass" ? CullMode.Back : CullMode.Off));
                mat.SetOverrideTag("RenderType", "Transparent"); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.EnableKeyword("_ALPHABLEND_ON"); mat.renderQueue = (int)RenderQueue.Transparent;
                mat.SetShaderPassEnabled("ShadowCaster", false);
            }
            if (name == "Z21_Ext_Glass")
            {
                var cracked = DamageFinishes.BuildCrackedGlass(mat);
                finishes["Glass"] = new[] { mat, cracked[0], cracked[1] };
            }
            materials.Add(name, mat);
            return mat;
        }

        // Runs after the meshes are read: the marks on the paint keep off its stretched areas.
        void BuildFinishes()
        {
            foreach (string name in new[] { "Paint", "Palette" })
            {
                var mat = materials[name];
                var variants = DamageFinishes.Build(mat, name == "Paint", stretch);
                finishes.Add(name, new[] { mat, variants[0], variants[1], variants[2] });
            }
            string camoPath = Path.Combine(Plugin.DirectoryPath, "Z21_paint_camo.png");
            if (!File.Exists(camoPath)) return;
            var camoTex = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = "Z21_paint_camo", filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            if (!camoTex.LoadImage(File.ReadAllBytes(camoPath), false))
                throw new InvalidDataException("Z21_paint_camo.png");
            camoTex.wrapMode = TextureWrapMode.Clamp;
            var camoMat = new Material(materials["Paint"]) { name = "Paint_Camo" };
            camoMat.mainTexture = camoTex;
            if (camoMat.HasProperty("_BaseMap")) camoMat.SetTexture("_BaseMap", camoTex);
            var camoVariants = DamageFinishes.Build(camoMat, true, stretch);
            finishes.Add("PaintCamo", new[] { camoMat, camoVariants[0], camoVariants[1], camoVariants[2] });
        }

        internal void BindColliders()
        {
            using var r = Open("Z21.hulls", "Z21H");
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
                var mesh = new Mesh { name = "Z21_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                // Without the donor's metal the game takes a hit on this shell for concrete.
                if (!collider.sharedMaterial) collider.sharedMaterial = anchor.GetComponents<MeshCollider>().Select(c => c.sharedMaterial).FirstOrDefault(m => m);
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                owned.Add(collider);
            }
            // Disable donor colliders on retired phantom parts (shoulder_L/R).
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
