using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace B58
{
    /// <summary>
    /// Reads the packed meshes and hulls, binds them to parts and rig nodes, builds the LOD groups. The art comes as one mesh per owner, motion
    /// and material. Here it is joined to as few renderers as possible (Emit): structure and lettering of one node in one renderer with two
    /// materials, and the nodes of one mechanism that share a part (the petals of a nozzle, a gear leg, the levers of the pilot) in one skinned mesh.
    /// </summary>
    internal sealed class Model
    {
        // Every distance below holds for the High setting of the game, whose detail factor (QualitySettings.lodBias) is 2. Medium has .7, low .4.
        const float DetailFactor = 2f, HalfView = .57735f;          // tangent of half of 60 degrees
        static float[] Ends(float size, params float[] metres) => Array.ConvertAll(metres, m => size * .5f * DetailFactor / (m * HalfView));
        // Where LOD0, 1, 2 and 3 end. One size for all parts, the length of the aircraft, so every piece changes at the same distance. The distances are those
        // of the F-15EX (R47); the stock KR-67 holds LOD0 to 930 m with 90,000 triangles.
        const float Size = 29.5f;
        static readonly float[] Heights = Ends(Size, 383f, 1320f, 5100f, 29000f);
        // The two parts with a crew, hatches and seats have five levels. Until 22 m everything is drawn; then the hardware of LOD1 under the skin, glass, screens and crew
        // of LOD0; then LOD1, 2 and 3. Their size is smaller because no height may pass 1.
        const float CabinSize = 8f;
        static readonly float[] Cabin = Ends(CabinSize, 22f, 383f, 1320f, 5100f, 29000f);
        static readonly string[] Files = { "B58.game", "B58_LOD1.game", "B58_LOD2.game", "B58_LOD3.game" };
        // Lettering with more triangles than this keeps a renderer of its own where the structure beside it casts a shadow.
        const int LetteringMost = 1000;

        /// <summary>One mesh of the art files, still in aircraft axes.</summary>
        sealed class Piece
        {
            internal string owner, motion, tag, material;
            internal int level;
            internal Transform anchor; internal UnitPart part;
            internal float[] raw; internal int[] indices;           // 8 floats per vertex: position, normal, uv
            internal bool turned, glass;                            // seen from behind; crack pattern in place of the drawn uv
        }

        readonly Airframe frame;
        readonly Aircraft aircraft;
        readonly Paintwork look;
        readonly Dictionary<(Transform node, bool cabin), List<Renderer>[]> lods = new Dictionary<(Transform, bool), List<Renderer>[]>();
        readonly Dictionary<UnitPart, List<Renderer>> worn = new Dictionary<UnitPart, List<Renderer>>();
        readonly List<Interior.Hidden> hidden = new List<Interior.Hidden>();
        readonly HashSet<Renderer> hardware = new HashSet<Renderer>();      // of the cabin: the second level draws it from LOD1, without the tagged pieces
        readonly Dictionary<(UnitPart part, string node, int level, string tag, string finish), List<Piece>> bundles =
            new Dictionary<(UnitPart, string, int, string, string), List<Piece>>();
        readonly Touching touching;

        /// <summary>Lit faces of the cockpit by material name (names of Cockpit.Faces). Filled by Attach.</summary>
        internal static readonly Dictionary<string, MeshRenderer> Screens = new Dictionary<string, MeshRenderer>();

        internal Model(Airframe frame, Aircraft aircraft, Material donorSkin)
        {
            this.frame = frame; this.aircraft = aircraft; look = new Paintwork(donorSkin);
            touching = new Touching(frame.parts.Keys);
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

        /// <summary>figures = the renderers of the three seated figures. They need their place before the LOD groups are built.</summary>
        internal void Attach(IEnumerable<Renderer> figures)
        {
            var clock = Stopwatch.StartNew();
            Screens.Clear();
            var triangles = new int[Files.Length]; var meshes = new int[Files.Length];
            for (int level = 0; level < Files.Length; level++)
            {
                using var r = Open(Files[level], "B58G");
                meshes[level] = r.ReadInt32();
                for (int i = 0; i < meshes[level]; i++) triangles[level] += ReadMesh(r, level);
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing art data in " + Files[level]);
            }
            foreach (var bundle in bundles) Emit(bundle.Key.part, bundle.Key.node, bundle.Key.level, bundle.Key.tag, bundle.Key.finish, bundle.Value);
            AddFigures(figures);
            foreach (var pair in lods)
            {
                var node = new GameObject("B58_LOD");
                node.layer = pair.Key.node.gameObject.layer;
                node.transform.SetParent(pair.Key.node, false);
                var group = node.AddComponent<LODGroup>();
                bool cabin = pair.Key.cabin;
                IEnumerable<List<Renderer>> levels = pair.Value;
                if (cabin)
                {
                    // The second level: hardware of LOD1 where there is any, the rest of LOD0.
                    var simple = pair.Value[1].Where(hardware.Contains).ToList();
                    var near = simple.Count == 0 ? pair.Value[0].ToList() : pair.Value[0].Where(r => !hardware.Contains(r)).Concat(simple).ToList();
                    levels = new[] { pair.Value[0], near }.Concat(pair.Value.Skip(1));
                    // Seen from further away the skin around it casts the shadow.
                    foreach (var r in pair.Value.Skip(1).SelectMany(l => l)) if (hardware.Contains(r)) r.shadowCastingMode = ShadowCastingMode.Off;
                }
                var heights = cabin ? Cabin : Heights;
                group.SetLODs(levels.Select((list, i) => new LOD(heights[i], list.ToArray())).ToArray());
                group.localReferencePoint = Vector3.zero;
                group.size = cabin ? CabinSize : Size;
            }
            foreach (var face in Cockpit.Faces)
                if (!Screens.ContainsKey(face.name)) throw new InvalidDataException("B-58 display face missing: " + face.name);
            Stage.Run("displays", () => Displays.Install(aircraft));
            Stage.Run("video display", () => VideoDisplay.Install(aircraft, Displays.CameraScreen));
            Stage.Run("damage finishes", BindDamage);
            Stage.Run("interior", () => Interior.Install(aircraft, frame.parts, hidden, touching.Pairs()));
            Rigging.Log($"B-58 model: {triangles[0]}/{triangles[1]}/{triangles[2]}/{triangles[3]} triangles, {meshes[0]}/{meshes[1]}/{meshes[2]}/{meshes[3]} meshes of the art in " +
                $"{string.Join("/", drawn)} renderers of the intact aircraft, {lods.Count} LOD groups, {hidden.Count} pieces switched by Interior, " +
                $"skin {(look.Native ? "AircraftSkin" : "URP Lit")}, {clock.ElapsedMilliseconds} ms (maps {look.Milliseconds} ms)");
        }
        readonly int[] drawn = new int[4];                          // renderers on an intact aircraft with its gear down, by level of the art

        // Pieces that leave the aircraft on their own keep their own LOD group. Everything else is switched with its part. The nose leg hangs
        // on the cabin part but changes with the main legs.
        static (Transform, bool) Group(Transform anchor, UnitPart part, string node)
        {
            for (var t = anchor; t && t != part.transform; t = t.parent)
                if (Array.IndexOf(PilotSeat.HatchNodes, t.name) >= 0 || Array.IndexOf(PilotSeat.SeatNodes, t.name) >= 0) return (t, true);
            return (part.transform, Crewed(part.name) && node != Leg);
        }

        /// <summary>Parts with a crew station inside.</summary>
        static bool Crewed(string part) => part == "cockpit" || part == "fuselage_F";

        List<Renderer>[] Levels((Transform, bool) group)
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

        // Mechanisms whose nodes are drawn by one skinned mesh. Every bone lies on the part that carries the mesh.
        const string Petals = "Petals", Leg = "Leg", Levers = "Levers", Lights = "Lights";
        /// <summary>Name of the mechanism a rig row belongs to, or the row itself.</summary>
        internal static string Mechanism(string motion)
        {
            if (motion == "Fixed" || !Rigging.IsRow(motion)) return motion;
            var row = RigFrames.Row(motion);
            if (row.owner == "cockpit" && motion.IndexOf('_') < 0)      // the levers and lamps of the panels: no "_" in the name
                return motion.StartsWith(LampNode, StringComparison.Ordinal) ? Lights : Levers;
            return row.control == "nozzle" ? Petals : LegRow(row) ? Leg : motion;
        }
        const string LampNode = "B58Lamp";
        static bool LegRow(RigRow row) => row.control == "gearup" || row.control == "shock" || row.control == "spinw" || row.control == "steer";

        int ReadMesh(BinaryReader r, int level)
        {
            string owner = Text(r), motion = Text(r), material = Text(r);
            // "Fixed~core": the part before ~ is the rig node or Fixed, the part behind it says when Interior draws the mesh.
            int cut = motion.IndexOf('~');
            string tag = cut < 0 ? "" : motion.Substring(cut + 1);
            if (cut >= 0) motion = motion.Substring(0, cut);
            if (cut >= 0 && material != "Mech" && material != "Palette") throw new InvalidDataException($"{owner}/{motion}~{tag}: only Mech and Palette may be hidden, not {material}");
            r.ReadBytes(24); // colour, metal and smoothness of the review tools; Paintwork owns the finish here
            var anchor = frame.Owner(owner, motion);
            var part = anchor.GetComponentInParent<UnitPart>(true);
            if (!part) throw new InvalidDataException($"{owner}/{motion} is not carried by any part");
            if (part.name != owner) Rigging.Log($"art of {owner}/{motion} rides on part {part.name}");
            Flush(anchor, part, owner, motion);
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            var raw = new float[nv * 8]; Buffer.BlockCopy(r.ReadBytes(nv * 32), 0, raw, 0, nv * 32);
            var indices = new int[ni]; Buffer.BlockCopy(r.ReadBytes(ni * 4), 0, indices, 0, ni * 4);
            int hatch = level == 2 ? Array.IndexOf(PilotSeat.HatchNodes, motion) : -1;
            if (hatch >= 0) for (int k = 0; k < raw.Length; k += 8) lids[hatch].Add(new Vector3(raw[k], raw[k + 1], raw[k + 2]));
            if (level == 1) frame.panel.Add(owner, raw, indices);
            if (level == 0 && tag == "" && motion == "Fixed") touching.Add(part.name, raw);

            void Put(string finish, int[] faces, bool turned = false, bool glass = false)
            {
                var piece = new Piece { owner = owner, motion = motion, tag = tag, material = material, level = level, anchor = anchor, part = part, raw = raw, indices = faces, turned = turned, glass = glass };
                var key = (part, Mechanism(motion), level, tag, finish);
                if (!bundles.TryGetValue(key, out var list)) bundles[key] = list = new List<Piece>();
                list.Add(piece);
            }
            switch (material)
            {
                case "Mech": Put(Fittings, indices); break;
                case "Palette": Put(motion.StartsWith(LampNode, StringComparison.Ordinal) ? Lens : Fittings, indices); break;
                case "Amber" when Crewed(owner):
                    // Two faces of the glass, two finishes. Weathering exchanges the outer one, which then shows the cracks from both sides.
                    // A pane drawn as one sheet gets its inner face here: seen through the back of the outer one it would be a mirror.
                    var outer = Side(raw, indices, true); var inner = Side(raw, indices, false);
                    Put(material, outer, false, true);
                    if (level > 1) break;                           // beyond a kilometre nobody looks through the back of it
                    if (inner.Length * 4 > outer.Length) Put(Within, inner, false, true); else Put(Within, Reversed(outer), true, true);
                    break;
                default: Put(material, indices); break;
            }
            // Inside of the skin: the shader draws outer faces only, so a line of sight through two tears would leave the
            // aircraft. Weathering shows this layer on hurt or detached parts; on a sound aircraft it is off and costs nothing.
            if (material == "Paint" && level < 2) Put(Back, Reversed(indices), true);
            return indices.Length / 3;
        }
        // Finishes of a bundle that are not the name of an art material.
        const string Fittings = "Fittings", Lens = "Lens", Within = "Within", Back = "Lining";

        static int[] Reversed(int[] faces)
        {
            var turned = new int[faces.Length];
            for (int i = 0; i < turned.Length; i += 3) { turned[i] = faces[i]; turned[i + 1] = faces[i + 2]; turned[i + 2] = faces[i + 1]; }
            return turned;
        }

        void Emit(UnitPart part, string node, int level, string tag, string finish, List<Piece> pieces)
        {
            if (finish != Fittings) { Draw(part, node, level, tag, finish, pieces); return; }
            var steel = pieces.Where(p => p.material == "Mech").ToList(); var letters = pieces.Where(p => p.material == "Palette").ToList();
            bool alone = tag == "" && steel.Count > 0 && letters.Sum(p => p.indices.Length) > LetteringMost * 3;
            if (!alone) { Draw(part, node, level, tag, finish, steel.Concat(letters).ToList()); return; }
            Draw(part, node, level, tag, finish, steel); Draw(part, node, level, tag, finish, letters);
        }

        Material[] Finishes(string finish, List<Piece> pieces)
        {
            switch (finish)
            {
                case Fittings: return new[] { "Mech", "Palette" }.Where(m => pieces.Any(p => p.material == m)).Select(look.Get).ToArray();
                case Lens: return new[] { look.Lamps[0] };
                case Within: return new[] { look.Inside };
                case Back: return new[] { look.Lining };
                default: return new[] { look.Get(finish) };
            }
        }

        // One renderer from meshes that are drawn together: a sub-mesh per material, and a bone per node if they ride on more than one.
        void Draw(UnitPart part, string node, int level, string tag, string finish, List<Piece> pieces)
        {
            var bones = pieces.Select(p => p.anchor).Distinct().ToArray();
            bool skinned = bones.Length > 1;
            // The mesh of a leg leaves with the leg, all others stay with their part.
            var holder = !skinned ? bones[0] : node == Leg ? Rigging.Node("gear_" + GearLeg.Side(RigFrames.Row(pieces[0].motion)) + "_sprung") : part.transform;
            var materials = Finishes(finish, pieces);
            int count = pieces.Sum(p => p.raw.Length / 8);
            var verts = new Vector3[count]; var normals = new Vector3[count]; var uv = new Vector2[count];
            var weights = skinned ? new BoneWeight[count] : null;
            var faces = materials.Select(_ => new List<int>()).ToArray();
            // Read in the build pose, stored in the axes of the holder.
            var local = holder.worldToLocalMatrix * aircraft.transform.localToWorldMatrix;
            int at = 0;
            foreach (var p in pieces)
            {
                int first = at, bone = Array.IndexOf(bones, p.anchor), slot = materials.Length == 1 ? 0 : p.material == "Mech" ? 0 : 1;
                for (int k = 0; k < p.raw.Length; k += 8, at++)
                {
                    verts[at] = local.MultiplyPoint3x4(new Vector3(p.raw[k], p.raw[k + 1], p.raw[k + 2]));
                    var n = local.MultiplyVector(new Vector3(p.raw[k + 3], p.raw[k + 4], p.raw[k + 5])).normalized;
                    normals[at] = p.turned ? -n : n;
                    uv[at] = p.glass ? GlassMap(p.raw[k], p.raw[k + 1], p.raw[k + 2]) : new Vector2(p.raw[k + 6], p.raw[k + 7]);
                    if (skinned) weights[at] = new BoneWeight { boneIndex0 = bone, weight0 = 1f };
                }
                foreach (int i in p.indices) faces[slot].Add(first + i);
            }
            string name = part.name + "_" + node + (tag == "" ? "" : "~" + tag) + "_" + (finish == Fittings && materials.Length == 1 ? pieces[0].material : finish) + "_" + level;
            var mesh = new Mesh { name = name, indexFormat = count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv;
            mesh.subMeshCount = faces.Length;
            for (int i = 0; i < faces.Length; i++) mesh.SetTriangles(faces[i], i);
            bool steel = pieces.Any(p => p.material == "Mech"), paint = finish == "Paint";
            if (steel || paint) mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            var go = new GameObject(name) { layer = holder.gameObject.layer };
            go.transform.SetParent(holder, false);
            Renderer renderer;
            if (skinned)
            {
                mesh.boneWeights = weights;
                mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * holder.localToWorldMatrix).ToArray();
                var skin = go.AddComponent<SkinnedMeshRenderer>();
                skin.sharedMesh = mesh; skin.bones = bones; skin.rootBone = go.transform;
                skin.quality = SkinQuality.Bone1; skin.updateWhenOffscreen = false; skin.skinnedMotionVectors = false;
                // Only for culling: room for every pose of the mechanism.
                var room = mesh.bounds; room.Expand(2f * (node == Leg ? 1.3f : node == Petals ? .20f : .25f)); skin.localBounds = room;
                renderer = skin;
            }
            else
            {
                mesh.UploadMeshData(true);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = go.AddComponent<MeshRenderer>();
            }
            renderer.sharedMaterials = materials;
            if (finish == Back) renderer.enabled = false;
            if (level == 3 || !paint && !steel || tag != "") renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (tag != "") { renderer.enabled = false; hidden.Add(new Interior.Hidden { renderer = renderer, part = part.name, tag = Interior.Tag(tag) }); }
            // Behind closed doors the leg is as invisible as its well.
            else if (node == Leg) hidden.Add(new Interior.Hidden { renderer = renderer, part = part.name, tag = Interior.Leg(GearLeg.Side(RigFrames.Row(pieces[0].motion))) });
            if (tag == "" && finish != Back) drawn[level]++;
            var group = Group(bones[0], part, node);
            Levels(group)[level].Add(renderer);
            // Pieces behind a gate (tagged) are not in LOD1, which has the bare walls of the well only. The second level keeps them, or beyond 22 m
            // the nose well loses its frames and pipes and a torn nose is an empty shell.
            if (group.Item2 && finish == Fittings && tag == "") hardware.Add(renderer);
            if (finish.StartsWith("Screen", StringComparison.Ordinal))
            {
                if (level == 0) Screens.Add(finish, (MeshRenderer)renderer);
            }
            else if (finish != Within)
            {
                if (!worn.TryGetValue(part, out var list)) worn[part] = list = new List<Renderer>();
                list.Add(renderer);
            }
        }

        // Crack pattern: around an axis under the cabin and along it, one tile for about 2 m around and along, so no hit is seen twice. The clean pane has no texture.
        // The window under the nose lies below that axis and gets the pattern straight from below.
        static Vector2 GlassMap(float x, float y, float z) => y < .3f ? new Vector2(x * .62f, z / DamageFinishes.GlassTile) : new Vector2(Mathf.Atan2(x, y + .15f) * .78f + .5f, (z - .2f * y) / DamageFinishes.GlassTile);

        // Faces that look away from the cabin axis, without the bevels that point at the eye, or the faces of the inner shell.
        static int[] Side(float[] raw, int[] tri, bool outside)
        {
            var kept = new List<int>(tri.Length);
            Vector3 At(int i) => new Vector3(raw[i * 8], raw[i * 8 + 1], raw[i * 8 + 2]);
            Vector3[] eyes = { Cockpit.PilotEye, Cockpit.RearEye, Cockpit.ThirdEye };
            for (int i = 0; i < tri.Length; i += 3)
            {
                Vector3 a = At(tri[i]), b = At(tri[i + 1]), c = At(tri[i + 2]), mid = (a + b + c) / 3f, normal = Vector3.Cross(b - a, c - a);
                var eye = eyes[0];
                foreach (var e in eyes) if (Mathf.Abs(e.z - mid.z) < Mathf.Abs(eye.z - mid.z)) eye = e;
                var axis = new Vector3(0f, eye.y - .3f, Mathf.Clamp(mid.z, eyes[2].z - .8f, eyes[0].z));
                bool away = Vector3.Dot(normal, mid - axis) > 0f, seen = Vector3.Dot(normal, eye - mid) > 0f;
                if (outside ? !away || seen : away || !seen) continue;
                kept.Add(tri[i]); kept.Add(tri[i + 1]); kept.Add(tri[i + 2]);
            }
            if (outside && kept.Count == 0) throw new InvalidDataException("B-58 glazing has no outward faces");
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
                    ? list.Where(m => m.sharedMaterial == look.Skin).ToList() : new List<Renderer>();
            }
            Weathering.Install(aircraft, look, worn);
        }

        /// <summary>The seated figures are skinned meshes without a LOD of their own. They are drawn with the first two levels of their part.</summary>
        void AddFigures(IEnumerable<Renderer> figures)
        {
            foreach (var r in figures) Levels((r.GetComponentInParent<UnitPart>(true).transform, true))[0].Add(r);
        }

        /// <summary>Corners of the released hatches, aircraft axes: the outermost points of their LOD2 art.</summary>
        internal Vector3[][] LidCorners() => Array.ConvertAll(lids, lid =>
        {
            var points = lid.Distinct().ToArray();
            if (points.Length < 8) throw new InvalidDataException("A B-58 hatch has no art for its collider");
            return Corners(points);
        });
        readonly List<Vector3>[] lids = Array.ConvertAll(PilotSeat.HatchNodes, _ => new List<Vector3>());
        // The outermost points along 90 directions of the right half and their mirror images. A hatch is symmetric and its corners must be
        // too: a mass centre 9 mm beside the middle would roll it by hundreds of degrees a second.
        internal static Vector3[] Corners(Vector3[] points)
        {
            const int directions = 180;
            var chosen = new List<Vector3>();
            for (int k = 0; k < directions; k++)
            {
                float y = 1f - (k + .5f) * 2f / directions, r = Mathf.Sqrt(1f - y * y), turn = k * 2.3999632f;
                var way = new Vector3(Mathf.Cos(turn) * r, y, Mathf.Sin(turn) * r);
                if (way.x < 0f) continue;
                int best = 0;
                for (int i = 1; i < points.Length; i++) if (Vector3.Dot(points[i], way) > Vector3.Dot(points[best], way)) best = i;
                var c = points[best];
                if (chosen.Exists(o => (o - c).sqrMagnitude < .0004f)) continue;       // corners within 20 mm of each other are one
                chosen.Add(c);
                if (Mathf.Abs(c.x) > .01f) chosen.Add(new Vector3(-c.x, c.y, c.z));
            }
            return chosen.ToArray();
        }

        internal void BindColliders()
        {
            using var r = Open("B58.hulls", "B58C");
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
                var mesh = new Mesh { name = "B58_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                owned.Add(collider);
            }
            HullContacts.Dress(aircraft, owned);
            if (covered.Count != frame.parts.Count) throw new InvalidDataException($"B-58 hulls cover {covered.Count} of {frame.parts.Count} parts");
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
        /// <summary>Lit lenses of the warning lamps (nodes B58Lamp*): the palette with a light of its own that does not follow the hour.</summary>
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
            if (!Native && wish != "lit") Rigging.Log("B-58: AircraftSkin is not usable here, the skin uses URP Lit");
            if (Native)
            {
                Skin = new Material(donorSkin) { name = "B58_Skin" };
                var paint = TexturePack.Load("B58_paint", false);
                Skin.SetTexture("_Basecolor", paint); Skin.SetTexture("_Livery", paint);
                Skin.SetTexture("_BasecolorDmg", TexturePack.Load("B58_paint_dmg", false));
                Skin.SetTexture("_Normal", TexturePack.Load("B58_paint_n", true));
                Skin.SetTexture("_NormalDmg", TexturePack.Load("B58_paint_ndmg", true));
                Skin.SetTexture("_Metallic", TexturePack.Load("B58_paint_ms", true));
                Skin.SetTexture("_AO", TexturePack.Load("B58_paint_ao", true));
                Skin.SetFloat("_HitPoints", 100f); Skin.SetFloat("_Glossiness", SkinGloss);
            }
            else
            {
                var colour = TexturePack.Read("B58_paint", true); var damage = TexturePack.Read("B58_paint_dmg", true);
                Skin = Mapped("B58_Paint", TexturePack.Upload(colour, false, false), TexturePack.Load("B58_paint_n", true),
                    TexturePack.Load("B58_paint_ms", true), TexturePack.Load("B58_paint_ao", true));
                Paint = DamageFinishes.Paint(Skin, colour, damage, TexturePack.Load("B58_paint_ndmg", true));
            }
            var sheet = TexturePack.Read("B58_mech", true);
            Mech = DamageFinishes.Hardware(Mapped("B58_Mech", TexturePack.Upload(sheet, false, true), TexturePack.Load("B58_mech_n", true, true),
                TexturePack.Load("B58_mech_ms", true, true), TexturePack.Load("B58_mech_ao", true, true)), sheet);
            TexturePack.Release();
            Palette = DamageFinishes.Swatches(Swatch(out var lens));
            Lamps = DamageFinishes.Lenses(Palette, lens, LampLevel);
            Glass = Glazing();
            Lining = Plain("B58_Lining", new Color(.105f, .110f, .085f), .18f);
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
            if (!name.StartsWith("Screen", StringComparison.Ordinal)) throw new InvalidDataException("Unknown B-58 material " + name);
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
            var mat = Plain("B58_Palette", Color.white, .30f);
            var ink = Sheet("B58_colors.png", false); var glow = Sheet("B58_surface.png", true);
            mat.mainTexture = ink; mat.SetTexture("_BaseMap", ink);
            var pixels = ink.GetPixels32(); var mask = glow.GetPixels32();
            if (pixels.Length != mask.Length) throw new InvalidDataException("B-58 palette sheets differ in size");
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
            lens = Light("B58_lamps", 255);
            mat.SetTexture("_EmissionMap", Light("B58_legends", LegendWeight)); mat.SetColor("_EmissionColor", Color.white * Weathering.Day);
            Object.Destroy(glow);
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.shaderKeywords = new[] { "_EMISSION", "_SPECULARHIGHLIGHTS_OFF" };
            return mat;
        }

        // Clean glass has the keywords and settings of the stock material glass_int. The canopy of the real aircraft is clear and has
        // no colour of its own (photos 01, 12, 20, 22 of the reference folder); the gold film tried first gave the crew an amber veil in the
        // game (launch E3). So a faint neutral grey, and the reflections do the rest. One face looks out, one looks in.
        // Cracked panes are drawn from both sides, without reflections that would veil the view; their keywords are those of
        // Fighter1_nozzle_glow, with black emission.
        Material[] Glazing()
        {
            Material Pane(string name, Color color, float smooth, float metal, CullMode cull)
            {
                var mat = Plain(name, color, smooth);
                mat.SetFloat("_Metallic", metal);
                mat.SetFloat("_Surface", 1f); mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", (float)cull);
                mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha); mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.SetShaderPassEnabled("ShadowCaster", false);
                return mat;
            }
            Material Clear(string name, Color color, float smooth, float metal, int queue)
            {
                var mat = Pane(name, color, smooth, metal, CullMode.Back);
                mat.SetFloat("_SrcBlend", (float)BlendMode.One); mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                mat.SetFloat("_BlendModePreserveSpecular", 1f);
                mat.shaderKeywords = new[] { "_ALPHAPREMULTIPLY_ON", "_SURFACE_TYPE_TRANSPARENT" };
                mat.renderQueue = queue;
                return mat;
            }
            var clean = Clear("B58_Glass", new Color(.60f, .64f, .66f, .07f), .92f, 0f, 2950);
            Inside = Clear("B58_Glass_In", new Color(.62f, .65f, .66f, .025f), .45f, 0f, 3050);
            var broken = Pane("B58_Glass", Color.white, .5f, 0f, CullMode.Off);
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
            if (!File.Exists(path)) throw new FileNotFoundException("B-58 map missing", path);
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
