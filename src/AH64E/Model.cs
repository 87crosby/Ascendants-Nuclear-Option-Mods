using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace AH64E
{
    internal sealed class Model
    {
        readonly Airframe frame;
        readonly Aircraft aircraft;
        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        readonly Dictionary<string, Material[]> finishes = new Dictionary<string, Material[]>();
        readonly Dictionary<Transform, List<Renderer>[]> lods = new Dictionary<Transform, List<Renderer>[]>();
        readonly Dictionary<string, GearVisuals> gear = new Dictionary<string, GearVisuals>();
        readonly SkinMaterial skin;
        const int LevelCount = 3;
        // Screen height, for the length of the aircraft and not of the part, at which LOD0, 1 and 2 end. All pieces switch together.
        static readonly float[] Heights = { .14f, .04f, .0008f };
        static readonly string[] Files = { "AH64E.game", "AH64E_LOD1.game", "AH64E_LOD2.game" };

        // The lettering carries its own lamp-lit material.
        Color32[] letterMask;
        Material lettering;

        internal Model(Airframe frame, Aircraft aircraft) { this.frame = frame; this.aircraft = aircraft; skin = SkinMaterial.Load(aircraft); }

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

        internal Material Glass => materials["AH64E_Ext_Glass"];

        internal void Attach()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var triangles = new int[LevelCount];
            for (int level = 0; level < LevelCount; level++)
            {
                using var r = Open(Files[level], "A64G");
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++) triangles[level] += ReadMesh(r, level);
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing art data in " + Files[level]);
            }
            foreach (var leg in gear.Values) leg.Pose();
            foreach (var pair in lods)
            {
                var anchor = pair.Key;
                // A separate group follows each rigid, hinged, spinning, or detachable owner.
                var node = new GameObject("AH64E_LOD");
                node.transform.SetParent(anchor, false);
                var group = node.AddComponent<LODGroup>();
                group.SetLODs(pair.Value.Select((list, i) => new LOD(Heights[i], list.ToArray())).ToArray());
                group.localReferencePoint = Vector3.zero;
                group.size = Dims.LodSize;
                var all = pair.Value.SelectMany(level => level).ToArray();
                // Hinge lines come from the design file. PartDamageVisual turns these nodes by name.
                foreach (var side in new[] { -1f, 1f })
                    if (anchor == frame.Owner(side < 0f ? "EngineL" : "EngineR", "Fixed"))
                        Hinge(anchor, side < 0f ? "CowlL" : "CowlR", Dims.Mirror(Dims.CowlHinge, side), all, "_CowlCover_");
                Hinge(anchor, "DoorL", Dims.HingeDoorL, all, "_DoorL_");
                Hinge(anchor, "DoorR", Dims.HingeDoorR, all, "_DoorR_");
            }
            aircraft.GetComponent<FlightDisplays>().lettering = lettering;
            var sync = aircraft.gameObject.AddComponent<DamageVisualSync>();
            sync.skins = skin.Clean;
            sync.stages = skin.Stages ?? Array.Empty<Material>();
            sync.palette = finishes["Palette"];
            sync.glass = finishes["Glass"];
            int listed = BindDamage();
            TailLeg.Install(aircraft, frame.Owner("GearN", "Fixed"));
            Debug.Log($"[AH-64E] model {triangles[0]}/{triangles[1]}/{triangles[2]} triangles, {lods.Values.Sum(l => l[0].Count)}/{lods.Values.Sum(l => l[1].Count)}/{lods.Values.Sum(l => l[2].Count)} renderers, " +
                $"{lods.Count} LOD groups, skin {(skin.Native ? "AircraftSkin" : "URP Lit")} on {listed} renderers, glass {Glass.shader.name}, maps {MapFile.Bytes / 1048576f:0.0} MB in {skin.Milliseconds} ms, meshes {clock.ElapsedMilliseconds} ms");
        }

        void Hinge(Transform anchor, string name, Vector3 place, Renderer[] all, string tag)
        {
            var pieces = all.Where(r => r.name.Contains(tag)).ToArray();
            if (pieces.Length == 0) return;
            var hinge = new GameObject("AH64E_Hinge_" + name).transform;
            hinge.SetParent(anchor, false);
            hinge.SetPositionAndRotation(frame.World(place), aircraft.transform.rotation);
            foreach (var piece in pieces) piece.transform.SetParent(hinge, true);
        }

        // The game writes _HitPoints to the first material of every renderer in this list and nowhere else. On the Lit route the
        // list stays empty: a write would only give the renderer a private copy of a material that PartDamageVisual exchanges.
        int BindDamage()
        {
            int sum = 0;
            foreach (var part in aircraft.GetComponentsInChildren<UnitPart>(true))
            {
                var native = Fields.Get<DamageMaterial>(part, "damageMaterial");
                if (native == null) Fields.Set(part, "damageMaterial", native = new DamageMaterial());
                native.renderers = skin.Native ? part.GetComponentsInChildren<MeshRenderer>(true)
                    .Where(r => r.sharedMaterial == skin.Clean[0] && r.GetComponentInParent<UnitPart>(true) == part).Cast<Renderer>().ToList() : new List<Renderer>();
                sum += native.renderers.Count;
            }
            return sum;
        }

        // The starboard main leg of the Chicane is its port leg with scale x -1. InverseTransformDirection knows no scale and would
        // light that wheel and leg from the wrong side; the transposed matrix is right for every parent.
        Vector3 Normal(Transform parent, Vector3 normal) =>
            parent.localToWorldMatrix.transpose.MultiplyVector(aircraft.transform.TransformDirection(normal)).normalized;

        int ReadMesh(BinaryReader r, int level)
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
                normals[i] = gearPart ? normal : Normal(anchor, normal);
                uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
            }
            var indices = new int[ni];
            for (int i = 0; i < ni; i++) indices[i] = r.ReadInt32();
            if (gearPart)
            {
                // Distant support geometry is derived from whole LOD1 islands.
                if (level==2) return ni/3;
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
                        n.Add(Normal(part, normals[i]));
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
                return ni/3;
            }
            string name = owner + "_" + motion + "_" + material + "_" + level;
            // Switch the wheel and its matching support together.
            var group = motion=="Wheel" ? frame.Owner(owner,"Fixed") : anchor;
            CreateMesh(anchor,group,name,level,material,color,metallic,smooth,verts,normals,uv,indices);
            return ni/3;
        }

        // A pane needs a face for each side. Seen from behind, a normal points away from the eye and the shader answers with
        // the full mirror reflection of a grazing view: from both seats the canopy showed the landscape twice.
        static (Vector3[], Vector3[], Vector2[], int[]) TwoFaces(Vector3[] verts, Vector3[] normals, Vector2[] uv, int[] indices)
        {
            int n = verts.Length, m = indices.Length;
            var faces = new int[m * 2];
            for (int i = 0; i < m; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                if (Vector3.Dot(Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]), normals[a] + normals[b] + normals[c]) < 0) (b, c) = (c, b);
                faces[i] = a; faces[i + 1] = b; faces[i + 2] = c;
                faces[m + i] = n + a; faces[m + i + 1] = n + c; faces[m + i + 2] = n + b;
            }
            return (verts.Concat(verts).ToArray(), normals.Concat(normals.Select(v => -v)).ToArray(), uv.Concat(uv).ToArray(), faces);
        }

        void CreateMesh(Transform anchor, Transform group, string name, int level, string material,
                        Color color, float metallic, float smooth, Vector3[] verts, Vector3[] normals,
                        Vector2[] uv, int[] indices)
        {
            if (color.a < .99f) (verts, normals, uv, indices) = TwoFaces(verts, normals, uv, indices);
            // The engine turns culling round on a mirrored node (the starboard gear leg), so its triangles must turn as well.
            if (anchor.localToWorldMatrix.determinant < 0)
            {
                indices = (int[])indices.Clone();
                for (int i = 0; i < indices.Length; i += 3) (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
            }
            int[] ink = null;
            if (level == 0 && material == "Palette")
            {
                Material(material, color, metallic, smooth);
                indices = Letters.Split(letterMask, uv, indices, out ink);
            }
            var mesh = new Mesh { name = name, indexFormat = verts.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.triangles = indices;
            if (material == "Paint") mesh.RecalculateTangents();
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
            if (level == 0 && (material == "AH64E_ScreenL" || material == "AH64E_ScreenR"))
            {
                var displays = aircraft.GetComponent<FlightDisplays>() ?? aircraft.gameObject.AddComponent<FlightDisplays>();
                displays.shafts = aircraft.GetComponentsInChildren<RotorShaft>(true);
                displays.tail = aircraft.GetComponentInChildren<DuctedFan>(true);
                displays.turbines = aircraft.GetComponentsInChildren<TurbineEngine>(true);
                if (material.EndsWith("L")) displays.left = renderer; else displays.right = renderer;
            }
        }

        static Texture2D Swatches(string file, bool linear)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear)
            { name = file, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (!texture.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, file)), false))
                throw new InvalidDataException(file);
            return texture;
        }

        // The game ships the transparent variants of URP Lit only under the name CloudAware/Lit: the same shader and the same
        // properties, and glass behind a cloud fades with the cloud. The plain shader keeps transparent variants only together with
        // other keywords. For this glass it would blend the opaque variant, over every cloud. The cracked glass and the rotor sweep
        // are copies of this one.
        static Shader Clear(Shader lit)
        {
            var own = Shader.Find("CloudAware/Lit");
            return own && own.isSupported && own.FindPropertyIndex("_Surface") >= 0 && own.FindPropertyIndex("_BaseMap") >= 0 ? own : lit;
        }

        // Paint = SkinMaterial. Palette and screens stay on URP Lit, clear parts see above.
        Material Material(string name, Color color, float metal, float smooth)
        {
            if (name == "Paint") return skin.Clean[0];
            if (materials.TryGetValue(name, out var existing)) return existing;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (!shader) throw new InvalidDataException("No supported lit shader available");
            if (color.a < .99f) shader = Clear(shader);
            var mat = new Material(shader) { name = name };
            var tint = color.gamma;
            mat.color = tint;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Metallic", metal);
            mat.SetFloat("_Smoothness", smooth);
            mat.SetFloat("_Glossiness", smooth);
            if (name == "Palette")
            {
                mat.mainTexture = Swatches("AH64E_colors.png", false);
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mat.mainTexture);
                var surface = Swatches("AH64E_surface.png", true);
                letterMask = surface.GetPixels32();
                lettering = Letters.Ink(shader, (Texture2D)mat.mainTexture, surface, letterMask);
                mat.SetTexture("_MetallicGlossMap", surface);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP"); mat.EnableKeyword("_METALLICGLOSSMAP");
            }
            if (color.a < .99f)
            {
                mat.SetFloat("_Surface", 1); mat.SetFloat("_Mode", 3);
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0); mat.SetInt("_Cull", (int)CullMode.Back);   // TwoFaces
                mat.SetOverrideTag("RenderType", "Transparent"); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.EnableKeyword("_ALPHABLEND_ON"); mat.renderQueue = (int)RenderQueue.Transparent;
                mat.SetShaderPassEnabled("ShadowCaster", false);
            }
            if (name == "AH64E_Ext_Glass") finishes["Glass"] = new[] { mat }.Concat(DamageFinishes.BuildCrackedGlass(mat)).ToArray();
            if (name == "Palette") finishes["Palette"] = new[] { mat }.Concat(DamageFinishes.Build(mat)).ToArray();
            materials.Add(name, mat);
            return mat;
        }

        internal void BindColliders()
        {
            using var r = Open("AH64E.hulls", "A64H");
            var owned = new HashSet<Collider>();
            // The game damages a part only when the two surfaces differ in material, so added hulls need the one of the airframe.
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
                var statusVertices = new Vector2[n];
                for (int j = 0; j < n; j++)
                {
                    var position = Vector(r);
                    statusVertices[j] = new Vector2(position.x, position.z);
                    points[j] = anchor.InverseTransformPoint(frame.World(position));
                }
                for (int j = 0; j < ni; j++) tris[j] = r.ReadInt32();
                frame.panel.Add(anchor.name, statusVertices, tris);
                var mesh = new Mesh { name = "AH64E_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                if (!collider.sharedMaterial) collider.sharedMaterial = metal;
                owned.Add(collider);
            }
            // Every part has a hull of its own. One without would keep its stock box in the wrong place, so say so. The loader's
            // log keeps the level of a line, the log of the game does not.
            var bare = aircraft.GetComponentsInChildren<UnitPart>(true).Where(p => !p.GetComponents<Collider>().Any(owned.Contains)).ToArray();
            if (bare.Length > 0)
                BepInEx.Logging.Logger.CreateLogSource("AH-64E").LogError("no collision hull for " + string.Join(", ", bare.Select(p => p.name)));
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
