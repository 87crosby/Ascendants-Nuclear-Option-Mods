using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace B58
{
    /// <summary>One row of PayloadCatalog.g.cs. Zone = hardpoint set of Fit.cs: 0 either bay, 2 long store in both bays, 3 wing pylons. Scale and Roll belong to the drawn round only.</summary>
    internal sealed class PackedMount
    {
        internal readonly string Key, Donor;
        internal readonly bool West;
        internal readonly int Zone, EmptyKg;
        internal readonly Vector3 Centre;
        internal readonly float Scale, Roll, Delay, Speed, Drag, EmptyDrag, Signature, EmptySignature;
        internal readonly short[] Slots, Parts;
        /// <summary>Place and scale of the drawn weapon in its round, for the newer Armory weapons (WestGapArt): a mount of the Armory shows their true size only
        /// once it hangs on an aircraft, the template that we copy from is squeezed into a smaller outline. Null = the copy is right as it is.</summary>
        internal readonly float[] Seat;
        internal int Count => Slots.Length / 6;
        internal bool Inside => Zone != Fit.Pylons;
        internal PackedMount(string key, string donor, bool west, int zone, float[] centre, float scale, float roll, int emptyKg,
            float delay, float speed, float drag, float emptyDrag, float signature, float emptySignature, short[] slots, short[] parts, float[] seat = null)
        {
            Seat = seat;
            Key = key; Donor = donor; West = west; Zone = zone; Scale = scale; Roll = roll; Centre = new Vector3(centre[0], centre[1], centre[2]);
            EmptyKg = emptyKg; Delay = delay; Speed = speed; Slots = slots; Parts = parts;
            Drag = drag; EmptyDrag = emptyDrag; Signature = signature; EmptySignature = emptySignature;
        }
    }

    /// <summary>
    /// Builds the private B58_* mounts from the packed layouts. Every round is a copy of one mounted round of a stock or
    /// Armory donor; no shared asset is changed. Rounds, launcher and timing come from Source/pack_payloads.py.
    /// </summary>
    internal static class PayloadBuilder
    {
        const string Root = "B58_Mounts";

        internal static void RegisterStock(Encyclopedia book, GameObject holder)
        {
            Register(book, holder, false);
        }
        internal static void RegisterArmory(Encyclopedia book, GameObject holder) => Register(book, holder, true);
        internal static bool HasArmory(Encyclopedia book) =>
            book.weaponMounts.Any(m => m && m.jsonKey != null && m.jsonKey.StartsWith("ARMORY_WEST_", StringComparison.Ordinal));

        static void Register(Encyclopedia book, GameObject holder, bool west)
        {
            if (west && !HasArmory(book))
            {
                Log.Info("Armory is not installed: stock loads only");
                return;
            }
            var library = book.weaponMounts.Where(m => m && !string.IsNullOrEmpty(m.jsonKey)).GroupBy(m => m.jsonKey).ToDictionary(g => g.Key, g => g.First());
            var root = Library(holder);
            RackMesh.Bind(holder);
            int built = 0;
            foreach (var spec in PayloadCatalog.Mounts)
            {
                if (spec.West != west || library.ContainsKey(spec.Key)) continue;
                library.TryGetValue(spec.Donor, out var donor);
                var round = donor && donor.prefab ? donor.prefab.GetComponentsInChildren<MountedMissile>(true).FirstOrDefault() : null;
                if (!donor) continue;                               // an older Armory: Fit.Offer names all that is missing in one line
                if (!round || !donor.info)
                {
                    Log.Error(spec.Key + " not built: donor " + spec.Donor + " has no mounted round.");
                    continue;
                }
                if (!west && !donor.IsAllowed(false)) continue;       // the Armory's Hailstorm inherits the switch-off of the stock cluster bomb; the other bombers carry it too
                var mount = Build(spec, donor, round, root);
                book.weaponMounts.Add(mount);
                if (west)
                {
                    Encyclopedia.WeaponLookup[mount.jsonKey] = mount;
                    ((INetworkDefinition)mount).LookupIndex = book.IndexLookup.Count;
                    book.IndexLookup.Add(mount);
                }
                built++;
            }
            Log.Info(built + (west ? " Armory" : " stock") + " weapon mounts built.");
        }

        static Transform Library(GameObject holder)
        {
            var root = holder.transform.Find(Root);
            if (root) return root;
            root = new GameObject(Root).transform;
            root.SetParent(holder.transform, false);
            return root;
        }

        static WeaponMount Build(PackedMount spec, WeaponMount donor, MountedMissile donorRound, Transform library)
        {
            var root = new GameObject(spec.Key).transform;
            root.SetParent(library, false);
            var round = Template(spec, donor, donorRound, library);
            for (int i = 0; i < spec.Count; i++)
            {
                int k = i * 6;
                var item = Object.Instantiate(round, root, false);
                item.name = "Round_" + (i + 1);
                item.transform.localPosition = new Vector3(spec.Slots[k], spec.Slots[k + 1], spec.Slots[k + 2]) * .001f;
                item.transform.localRotation = Quaternion.Euler(0, 0, spec.Slots[k + 3] * .1f);
                var mm = item.GetComponent<MountedMissile>();
                mm.priority = spec.Slots[k + 4];
                Fields.Set(mm, "railLength", spec.Slots[k + 5] * .001f);
            }
            Object.DestroyImmediate(round);
            if (spec.Parts.Length > 0) RackMesh.Attach(root, spec.Key + "_Rack", spec.Parts);
            root.gameObject.AddComponent<StoreMirror>();

            var mount = ScriptableObject.CreateInstance<WeaponMount>();
            mount.name = mount.jsonKey = spec.Key;
            mount.prefab = root.gameObject;
            mount.info = donor.info;
            mount.ammo = spec.Count;                                // read by Initialize, so set it first
            string weapon = string.IsNullOrEmpty(donor.info.weaponName) ? donor.mountName : donor.info.weaponName;
            mount.mountName = spec.Count > 1 ? weapon + " x" + spec.Count : weapon;
            mount.missileBay = spec.Inside;
            mount.sortWeapons = true;                               // lowest priority number first: pylons before bays, lower rounds before upper ones, the two sides or bays in turn
            mount.GearSafety = donor.GearSafety;
            mount.GroundSafety = donor.GroundSafety;
            mount.emptyMass = spec.EmptyKg;
            // Loaded values of the whole mount: the game takes one share per round off as they leave, down to the empty ones.
            mount.drag = spec.Drag; mount.emptyDrag = spec.EmptyDrag;
            mount.RCS = spec.Signature; mount.emptyRCS = spec.EmptySignature;
            Fields.Set(mount, "disabled", false);
            Fields.Set(mount, "isEventContent", false);
            mount.Initialize();
            return mount;
        }

        /// <summary>One clean round: no colliders, unit scale; the drawn body is scaled and rolled about its centre, which is the root.</summary>
        static GameObject Template(PackedMount spec, WeaponMount donor, MountedMissile source, Transform library)
        {
            var round = Object.Instantiate(source.gameObject, library, false);      // inactive parent: nothing wakes up
            round.name = "B58_Round";
            round.SetActive(true);
            round.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            round.transform.localScale = Vector3.one;
            foreach (var c in round.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            var children = new List<Transform>();
            foreach (Transform c in round.transform) children.Add(c);
            var centre = new GameObject(StoreMirror.Centre) { layer = round.layer }.transform;
            centre.SetParent(round.transform, false);
            var roll = Quaternion.Euler(0, 0, spec.Roll);
            centre.SetLocalPositionAndRotation(-(roll * spec.Centre * spec.Scale), roll);
            centre.localScale = Vector3.one * spec.Scale;
            foreach (var c in children) c.SetParent(centre, false);
            if (spec.Seat != null)
                foreach (var view in children.Where(c => c.name.StartsWith("WestGapArt_", StringComparison.Ordinal)))
                {
                    view.localPosition = new Vector3(spec.Seat[0], spec.Seat[1], spec.Seat[2]);
                    view.localScale = new Vector3(spec.Seat[3], spec.Seat[4], spec.Seat[5]);
                }
            var filter = round.GetComponent<MeshFilter>();
            var body = round.GetComponent<MeshRenderer>();
            if (body)
            {
                if (filter && filter.sharedMesh && body.enabled && !body.forceRenderingOff)
                {
                    centre.gameObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    var r = centre.gameObject.AddComponent<MeshRenderer>();
                    r.sharedMaterials = body.sharedMaterials;
                    r.shadowCastingMode = body.shadowCastingMode;
                    r.receiveShadows = body.receiveShadows;
                }
                Object.DestroyImmediate(body);
            }
            if (filter) Object.DestroyImmediate(filter);
            // The cap of the stock cluster bomb is a renderer without a mesh in the game's own prefab: switched off like the emptied pieces of the Armory.
            foreach (var x in round.GetComponentsInChildren<MeshRenderer>(true))
                if (x.enabled && x.TryGetComponent<MeshFilter>(out var shape) && !shape.sharedMesh) x.enabled = false;
            if (!round.GetComponentsInChildren<MeshRenderer>(true).Any(x => x.enabled))
                Log.Error(spec.Key + ": donor round " + spec.Donor + " draws nothing.");
            var mm = round.GetComponent<MountedMissile>();
            mm.info = donor.info;
            mm.ammo = 1;
            mm.Rearmable = true;
            Fields.Set(mm, "railDirection", MountedMissile.RailDirection.Down);
            Fields.Set(mm, "railSpeed", spec.Speed);
            Fields.Set(mm, "railDelay", 0f);                        // DoorHold waits instead, for the time and for the doors
            var hold = round.AddComponent<DoorHold>();
            hold.Delay = spec.Delay;
            hold.enabled = false;
            Fields.Set(mm, "bayDoors", Array.Empty<BayDoor>());     // none of its own: it opens those of its hardpoint; null would throw at the launch
            Fields.Set(mm, "rotaryTransform", null);
            Fields.Set(mm, "rotaryDegrees", 0f);
            // Particles that stay behind on the donor prefab would be moved around on a shared asset.
            var smoke = Fields.Get<ParticleSystem>(mm, "deployParticles");
            if (smoke && !smoke.transform.IsChildOf(round.transform)) Fields.Set(mm, "deployParticles", null);
            return round;
        }
    }

    /// <summary>
    /// The layouts are packed for the right side. On a station whose name ends in _L the rounds, their visual roll and the rack are mirrored. Awake runs
    /// inside Hardpoint.SpawnMount before the rounds are attached, so a rearm puts them back to the mirrored place too.
    /// </summary>
    public sealed class StoreMirror : MonoBehaviour
    {
        internal const string Centre = "B58_Centre";
        void Awake()
        {
            var station = transform.parent;
            if (!station || !station.name.EndsWith("_L", StringComparison.Ordinal)) return;
            foreach (Transform item in transform)
            {
                if (!item.GetComponent<MountedMissile>()) { item.localScale = new Vector3(-1, 1, 1); continue; }
                item.localPosition = Vector3.Scale(item.localPosition, new Vector3(-1, 1, 1));
                var body = item.Find(Centre);
                body.SetLocalPositionAndRotation(Vector3.Scale(body.localPosition, new Vector3(-1, 1, 1)), Quaternion.Inverse(body.localRotation));
            }
        }
    }

    /// <summary>Launcher and rack meshes from the part lists of the packer, drawn with the aircraft's own trim sheet.</summary>
    internal static class RackMesh
    {
        // Finish number of the packer (Grey Alloy Steel Black Bronze Strut Rubber White) -> strip of Source/Art/mech.py (Fascia Alloy Steel Bakelite Bronze Strut Rubber BayWhite).
        static readonly int[] Strip = { 9, 3, 5, 10, 7, 15, 12, 0 };
        static readonly Color[] Plain = {
            new Color(.44f, .46f, .47f), new Color(.60f, .62f, .63f), new Color(.36f, .37f, .38f), new Color(.15f, .16f, .17f),
            new Color(.47f, .34f, .20f), new Color(.70f, .71f, .72f), new Color(.06f, .06f, .06f), new Color(.78f, .79f, .77f) };
        static Material sheet;
        static readonly Material[] plain = new Material[Plain.Length];

        /// <summary>Find the trim sheet the art already put on this aircraft. Without it every finish gets a plain painted material.</summary>
        internal static void Bind(GameObject holder)
        {
            if (sheet) return;
            sheet = holder.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials)
                .FirstOrDefault(m => m && m.name.StartsWith("B58_Mech", StringComparison.Ordinal));
            if (!sheet) Log.Warn("no trim sheet on the airframe: launchers use plain paint.");
        }
        static Material Paint(int finish)
        {
            if (sheet) return sheet;
            if (plain[finish]) return plain[finish];
            var m = plain[finish] = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "B58_Rack" + finish, color = Plain[finish] };
            m.SetFloat("_Metallic", finish == 0 || finish == 3 || finish >= 5 ? .05f : .65f);
            m.SetFloat("_Smoothness", .42f);
            return m;
        }

        internal static MeshRenderer Attach(Transform parent, string name, short[] parts)
        {
            var node = new GameObject(name) { layer = parent.gameObject.layer };
            node.transform.SetParent(parent, false);
            var kit = new Kit();
            for (int i = 0; i < parts.Length; i += 10) kit.Part(parts, i);
            node.AddComponent<MeshFilter>().sharedMesh = kit.Bake(name, sheet, out var finishes);
            var r = node.AddComponent<MeshRenderer>();
            r.sharedMaterials = finishes.Select(Paint).ToArray();
            return r;
        }

        sealed class Kit
        {
            readonly List<Vector3> at = new List<Vector3>(4096), up = new List<Vector3>(4096);
            readonly List<Vector2> uv = new List<Vector2>(4096);
            readonly List<int>[] tris = new List<int>[Strip.Length];
            Quaternion turn; Vector3 centre; int finish;

            // kind finish copies, x y z, a b c in mm, roll in degrees.
            internal void Part(short[] p, int i)
            {
                finish = p[i + 1];
                var c = new Vector3(p[i + 3], p[i + 4], p[i + 5]) * .001f;
                var s = new Vector3(p[i + 6], p[i + 7], p[i + 8]) * .001f;
                for (int k = 0; k < p[i + 2]; k++)
                {
                    var ring = Quaternion.Euler(0, 0, 360f / p[i + 2] * k);
                    centre = ring * c; turn = ring * Quaternion.Euler(0, 0, p[i + 9]);
                    if (p[i] == 0) Box(s * .5f);
                    else Rod(p[i] == 1 ? Quaternion.identity : Quaternion.Euler(-90, 0, 0), s.x, s.y, s.z * .5f);
                }
            }
            int Vertex(Vector3 p, Vector3 n, float along, float across)
            {
                at.Add(centre + turn * p); up.Add(turn * n);
                uv.Add(new Vector2(along * .25f, 1 - (Strip[finish] + .03f + Mathf.Clamp01(across) * .94f) / 16f));
                return at.Count - 1;
            }
            List<int> List => tris[finish] ?? (tris[finish] = new List<int>());
            void Quad(int a, int b, int c, int d) { var t = List; t.Add(a); t.Add(b); t.Add(c); t.Add(a); t.Add(c); t.Add(d); }
            void Box(Vector3 h)
            {
                // Long flat panels stay sharp; the ends of small fittings get a small bevel from the normals only.
                for (int axis = 0; axis < 3; axis++)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        int u = (axis + 1) % 3, v = (axis + 2) % 3;
                        Vector3 n = default, du = default, dv = default;
                        n[axis] = s; du[u] = h[u]; dv[v] = h[v] * s;
                        bool longU = h[u] >= h[v];
                        int first = at.Count;
                        for (int q = 0; q < 4; q++)
                        {
                            float a = q == 0 || q == 3 ? -1 : 1, b = q < 2 ? -1 : 1;
                            float l = longU ? a * h[u] : b * h[v], w = longU ? b * h[v] : a * h[u];
                            Vertex(n * h[axis] + du * a + dv * b, n, l + centre.z, .5f + w * 2);
                        }
                        Quad(first, first + 1, first + 2, first + 3);
                    }
            }
            // Turned part along local z, radius a in front, b behind.
            void Rod(Quaternion lay, float a, float b, float half)
            {
                int n = a > .1f || b > .1f ? 28 : a > .03f ? 14 : 8;
                float slope = (b - a) / (2 * half);
                int first = at.Count;
                for (int i = 0; i <= n; i++)
                {
                    float t = i * 2 * Mathf.PI / n; var d = new Vector3(Mathf.Cos(t), Mathf.Sin(t), 0);
                    var normal = lay * new Vector3(d.x, d.y, slope).normalized;
                    float wide = Mathf.Min(1, Mathf.PI * Mathf.Max(a, b) * 2), across = Mathf.PingPong(i * 4f / n, 1) * wide;
                    Vertex(lay * (d * a + Vector3.forward * half), normal, half, across);
                    Vertex(lay * (d * b - Vector3.forward * half), normal, -half, across);
                }
                for (int i = 0; i < n; i++) Quad(first + i * 2, first + i * 2 + 1, first + i * 2 + 3, first + i * 2 + 2);
                for (int s = -1; s <= 1; s += 2)
                {
                    float r = s > 0 ? a : b; if (r < .004f) continue;
                    var normal = lay * new Vector3(0, 0, s);
                    int mid = Vertex(lay * new Vector3(0, 0, half * s), normal, 0, .5f), ring = at.Count;
                    for (int i = 0; i <= n; i++)
                    {
                        float t = i * 2 * Mathf.PI / n * s;
                        Vertex(lay * new Vector3(Mathf.Cos(t) * r, Mathf.Sin(t) * r, half * s), normal, Mathf.Cos(t) * r, .5f + Mathf.Sin(t) * r * 2);
                    }
                    for (int i = 0; i < n; i++) { List.Add(mid); List.Add(ring + i); List.Add(ring + i + 1); }
                }
            }
            internal Mesh Bake(string name, bool oneSheet, out int[] finishes)
            {
                var mesh = new Mesh { name = name };
                if (at.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(at); mesh.SetNormals(up); mesh.SetUVs(0, uv);
                var used = Enumerable.Range(0, tris.Length).Where(i => tris[i] != null).ToArray();
                if (oneSheet)
                {
                    mesh.SetTriangles(used.SelectMany(i => tris[i]).ToList(), 0);
                    finishes = new[] { used[0] };
                }
                else
                {
                    mesh.subMeshCount = used.Length;
                    for (int i = 0; i < used.Length; i++) mesh.SetTriangles(tris[used[i]], i);
                    finishes = used;
                }
                mesh.RecalculateTangents(); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
                return mesh;
            }
        }
    }
}
