using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MH47
{
    /// <summary>
    /// Private mounts of the MH-47. The weapons are those of the game and of the Armory with their own data; only the mounting is ours:
    /// door guns with the field of fire of their station, the men of the stock squad on the side seats of this cabin, and one gun pod hung a little higher
    /// (Source/pack_payloads.py measures them all). No shared asset is changed. Stock copies are registered before the game indexes its lists.
    /// </summary>
    internal static class PayloadBuilder
    {
        const string Root = "MH47_Mounts";
        internal const string DoorGun = "MH47_GUN_127", DoorGrenades = "MH47_GUN_40MM", GunPod = "MH47_GUNPOD_20MM", SquadFront = "MH47_SQUAD_FRONT", SquadRear = "MH47_SQUAD_REAR";
        const string Armory = "ARMORY_";

        internal static void RegisterStock(Encyclopedia book, GameObject holder)
        {
            var library = Index(book);
            var root = Library(holder);
            int built = 0;
            if (Add(book, library, root, DoorGun, "Turret_12.7mm_door", Field)) built++;
            if (Add(book, library, root, DoorGrenades, "Turret_40mm_grenade", Field)) built++;
            if (Add(book, library, root, SquadFront, "Troopsx8_UtilityHelo1_R", (m, i) => Seat(m, i, 0, PayloadCatalog.SeatsFront, PayloadCatalog.HoldF, "Front"))) built++;
            if (Add(book, library, root, SquadRear, "Troopsx8_UtilityHelo1_R", (m, i) => Seat(m, i, PayloadCatalog.SeatsFront, PayloadCatalog.Seats.Length, PayloadCatalog.HoldR, "Rear"))) built++;
            foreach (var row in PayloadCatalog.Raised)
                if (Add(book, library, root, row.key, row.donor, (mount, item) => Raise(item, row.up))) built++;
            Log.Info(built + " of " + (4 + PayloadCatalog.Raised.Length) + " own mounts built from stock ones");
        }

        internal static void RegisterArmory(Encyclopedia book, GameObject holder)
        {
            // Any version will do: the mounts are looked up by key, and Fit.Offer names each one that is missing and puts the stock twin in its place.
            string version = BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.armory", out var plugin) ? plugin.Metadata.Version.ToString() : "?";
            if (!HasArmory(book)) { Log.Warn("Armory " + version + " is loaded, but the game's list has no " + Armory + " mount: stock weapons only"); return; }
            var library = Index(book);
            var wanted = PayloadCatalog.Pylon.Where(k => k.StartsWith(Armory, StringComparison.Ordinal)).ToArray();
            Log.Info("Armory " + version + ": " + wanted.Count(library.ContainsKey) + " of " + wanted.Length + " weapon mounts found");
        }

        internal static bool HasArmory(Encyclopedia book) =>
            book.weaponMounts.Any(m => m && m.jsonKey != null && m.jsonKey.StartsWith(Armory, StringComparison.Ordinal));

        /// <summary>A pod whose donor aircraft has a rack of its own between pylon and pod: ours has none, so the parts move up to our pylon.</summary>
        static void Raise(GameObject item, float up)
        {
            // The place of the item itself is reset when the game hangs it on the station: its parts move.
            for (int i = 0; i < item.transform.childCount; i++) item.transform.GetChild(i).localPosition += Vector3.up * up;
            if (item.TryGetComponent<CapsuleCollider>(out var body)) body.center += Vector3.up * up;
            if (item.GetComponent<MeshFilter>() || item.GetComponent<Weapon>()) throw new InvalidOperationException(item.name + " draws or fires from its root: it cannot be raised");
        }

        /// <summary>
        /// The stock squad of two facing benches, taken apart: its men on the side seats of this cabin (PayloadCatalog.Seats), backs to the wall. The benches stay out,
        /// the seats are ours. Two squads: twelve men in the front half of the hold, ten in the rear half.
        /// </summary>
        static void Seat(WeaponMount mount, GameObject item, int from, int to, Station station, string half)
        {
            int count = to - from;
            var squad = Single<MountedTroops>(item);
            Fields.Set(squad, "captureStrength", (float)count);
            mount.mountName = "Troops x" + count;
            // The menu shows the text of the info beside the list, and the stock one speaks of 8 men. One private copy for each half.
            var info = Object.Instantiate(mount.info);
            info.name = "MH47_Squad_" + half + "_info";
            info.weaponName = info.shortName = "Troops " + half;
            info.description = "Squad of " + count + " troops which stay with the aircraft, providing the ability to capture buildings and airbases when landed nearby";
            mount.info = squad.info = info;
            mount.mass = mount.emptyMass + count * info.massPerRound;       // read by nobody in the game; the stock mount carries 20,000 there
            var drawn = Single<MeshRenderer>(item);
            try
            {
                var men = Men(drawn.GetComponent<MeshFilter>().sharedMesh, from, to, station);
                drawn.GetComponent<MeshFilter>().sharedMesh = men;
                var stock = drawn.sharedMaterials;
                drawn.sharedMaterials = new[] { stock[Bodies] };
                drawn.transform.SetParent(item.transform, false);
                drawn.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                drawn.transform.localScale = Vector3.one;
                foreach (var lod in item.GetComponentsInChildren<LODGroup>(true)) lod.RecalculateBounds();
            }
            catch (Exception ex)
            {
                // The squad counts all the same.
                drawn.enabled = false;
                Log.Error("the men of " + mount.jsonKey + " are not drawn", ex);
            }
        }

        // Stock squad mesh utilityHelo1_troops_R: benches in the first two submeshes, the men in the third. They sit along z with their backs at x +-.87.
        const int Bodies = 2;
        static readonly float[] Rows = { -.271f, .295f, .886f, 1.449f };
        const float Back = .87f, Seat0 = .42f;                      // metres: back of a man from the middle of the bench, height of the stock seat over its floor
        // Which of the eight stock men sits on which seat of a side, so that no neighbours look alike. The stock bench gives a man .57 m, these seats .50 m.
        static readonly int[] Figures = { 0, 1, 3, 2, 0, 2, 1, 3, 0, 3, 1 };
        const float Wide = .90f, WallGap = .17f;                   // his back stands this far outboard of the seat reference (middle of the pan)

        static Mesh Men(Mesh stock, int from, int to, Station station)
        {
            if (stock.subMeshCount != Bodies + 1) throw new InvalidOperationException(stock.name + " has " + stock.subMeshCount + " parts");
            var source = Readable(stock);
            var v = source.vertices; var n = source.normals; var g = source.tangents; var uv = source.uv; var tint = source.colors32;
            var faces = source.GetTriangles(Bodies);
            Object.DestroyImmediate(source);
            // Pieces that hang together belong to one man: the nearest one to the middle of the piece.
            var root = new int[v.Length];
            for (int i = 0; i < root.Length; i++) root[i] = i;
            int Top(int i) { while (root[i] != i) i = root[i] = root[root[i]]; return i; }
            for (int i = 0; i < faces.Length; i += 3) { root[Top(faces[i + 1])] = Top(faces[i]); root[Top(faces[i + 2])] = Top(faces[i]); }
            var sum = new Vector3[v.Length]; var count = new int[v.Length];
            foreach (int f in faces) { sum[Top(f)] += v[f]; count[Top(f)]++; }
            var men = new List<int>[8];
            for (int i = 0; i < 8; i++) men[i] = new List<int>();
            for (int i = 0; i < faces.Length; i += 3)
            {
                int t = Top(faces[i]), best = 0;
                var c = sum[t] / count[t];
                for (int k = 1; k < 4; k++) if (Mathf.Abs(c.z - Rows[k]) < Mathf.Abs(c.z - Rows[best])) best = k;
                var man = men[(c.x > 0 ? 0 : 4) + best];
                man.Add(faces[i]); man.Add(faces[i + 1]); man.Add(faces[i + 2]);
            }
            var V = new List<Vector3>(); var N = new List<Vector3>(); var G = new List<Vector4>(); var U = new List<Vector2>(); var T = new List<Color32>(); var F = new List<int>();
            var seen = new Dictionary<int, int>();
            int side = PayloadCatalog.SeatsFront / 2;               // the list goes left side, right side, first the front half, then the rear one
            for (int s = from; s < to; s++)
            {
                var seat = PayloadCatalog.Seats[s];                 // x, metres aft of the nose, degrees he faces
                int row = s < PayloadCatalog.SeatsFront ? s % side : side + (s - PayloadCatalog.SeatsFront) % (Figures.Length - side);
                int m = Figures[row] + (seat.x < 0 ? 0 : 4);
                if (men[m].Count == 0) throw new InvalidOperationException(stock.name + ": man " + m + " not found");
                // In the mesh the men at x > 0 face -x, the others +x. First into the axes of the seat (z = the way he looks), then to its place.
                var face = Quaternion.Euler(0, m < 4 ? 90 : -90, 0);
                var way = Quaternion.Euler(0, seat.z, 0);
                var turn = way * face;
                var place = new Vector3(seat.x - station.X, PayloadCatalog.SeatH - station.H - Seat0, station.S - seat.y);
                seen.Clear();
                foreach (int f in men[m])
                {
                    if (!seen.TryGetValue(f, out int k))
                    {
                        seen.Add(f, k = V.Count);
                        var p = face * (v[f] - new Vector3(0, 0, Rows[m % 4]));
                        p.x *= Wide;
                        p.z += Back - WallGap;
                        V.Add(way * p + place);
                        N.Add(turn * n[f]);
                        var a = turn * (Vector3)g[f];
                        G.Add(new Vector4(a.x, a.y, a.z, g[f].w));
                        U.Add(uv[f]);
                        if (tint.Length > 0) T.Add(tint[f]);
                    }
                    F.Add(k);
                }
            }
            var mesh = new Mesh { name = "MH47_Squad", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, hideFlags = HideFlags.DontUnloadUnusedAsset };
            mesh.SetVertices(V); mesh.SetNormals(N); mesh.SetTangents(G); mesh.SetUVs(0, U);
            mesh.SetTriangles(F, 0);
            if (T.Count > 0) mesh.SetColors(T);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>A copy of a mesh the game keeps on the graphics card only.</summary>
        static Mesh Readable(Mesh from)
        {
            if (from.isReadable) return Object.Instantiate(from);
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) throw new InvalidOperationException("no graphics device");
            var to = new Mesh { indexFormat = from.indexFormat };
            to.SetVertexBufferParams(from.vertexCount, from.GetVertexAttributes());
            for (int s = 0; s < from.vertexBufferCount; s++)
                using (var b = from.GetVertexBuffer(s))
                {
                    var data = new byte[b.stride * b.count];
                    b.GetData(data);
                    to.SetVertexBufferData(data, 0, 0, data.Length, s);
                }
            using (var b = from.GetIndexBuffer())
            {
                var data = new byte[b.stride * b.count];
                b.GetData(data);
                to.SetIndexBufferParams(b.count, from.indexFormat);
                to.SetIndexBufferData(data, 0, 0, data.Length);
            }
            to.subMeshCount = from.subMeshCount;
            for (int i = 0; i < from.subMeshCount; i++) to.SetSubMesh(i, from.GetSubMesh(i));
            return to;
        }

        /// <summary>
        /// One mount for all five gun stations. The first cone of the stock turret turns with the gun and the others belong to the UH-90: they are replaced by one permitted cone and
        /// room for the blind ones, all of them still on the mount. DoorGunStow turns them to the station the gun hangs on (PayloadCatalog.Guns).
        /// </summary>
        static void Field(WeaponMount mount, GameObject item)
        {
            var turret = Single<Turret>(item);
            var stock = Fields.Get<FiringCone[]>(turret, "firingCones");
            if (stock.Length == 0 || Fields.Get<bool>(stock[0], "exclusion")) throw new InvalidOperationException(mount.jsonKey + ": unknown firing cones");
            var cones = new FiringCone[1 + PayloadCatalog.Cones];
            var axes = new Transform[cones.Length];
            for (int i = 0; i < cones.Length; i++)
            {
                axes[i] = new GameObject(i == 0 ? "MH47_Field" : "MH47_Blind_" + i).transform;
                axes[i].SetParent(item.transform, false);
                cones[i] = new FiringCone();
                Fields.Set(cones[i], "transform", axes[i]);
                Fields.Set(cones[i], "coneAngle", i == 0 ? 60f : 0f);
                Fields.Set(cones[i], "exclusion", i > 0);
            }
            Fields.Set(turret, "firingCones", cones);
            var stow = item.AddComponent<DoorGunStow>();
            stow.turret = turret;
            stow.axes = axes;
            stow.gun = Single<Gun>(item);
            // The gun counts its spare magazines only once it is awake, and the game writes rounds and menu text of a mount from the prefab: a stock door gun with
            // 600 rounds is sold as "100 rounds". Told here, WeaponMount.Initialize writes the 600 (40 mm: 192) that are really loaded and paid for.
            Fields.Set(stow.gun, "maxMagazines", Fields.Get<int>(stow.gun, "magazines"));
            stow.drawn = item.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.enabled).ToArray();
        }

        static T Single<T>(GameObject item) where T : Component
        {
            var found = item.GetComponentsInChildren<T>(true);
            return found.Length == 1 ? found[0] : throw new InvalidOperationException(item.name + " has " + found.Length + " " + typeof(T).Name);
        }

        /// <summary>One private copy. A missing donor or a changed prefab costs this mount only and is an error in the log.</summary>
        static bool Add(Encyclopedia book, Dictionary<string, WeaponMount> library, Transform root, string key, string donorKey, Action<WeaponMount, GameObject> change)
        {
            if (library.ContainsKey(key)) return false;
            if (!library.TryGetValue(donorKey, out var donor) || !donor.prefab || !donor.info)
            {
                Log.Error(key + " not built: " + donorKey + " is missing");
                return false;
            }
            if (!donor.IsAllowed(false)) { Log.Warn(key + " not built: " + donorKey + " is switched off"); return false; }
            var item = Object.Instantiate(donor.prefab, root, false);       // inactive parent: nothing wakes up
            item.name = key;
            item.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            var mount = Object.Instantiate(donor);
            mount.name = mount.jsonKey = key;
            mount.prefab = item;
            try { change(mount, item); }
            catch (Exception ex)
            {
                Object.DestroyImmediate(item);
                Object.DestroyImmediate(mount);
                Log.Error(key + " not built", ex);
                return false;
            }
            book.weaponMounts.Add(mount);
            library.Add(key, mount);
            return true;
        }

        static Dictionary<string, WeaponMount> Index(Encyclopedia book) =>
            book.weaponMounts.Where(m => m && !string.IsNullOrEmpty(m.jsonKey)).GroupBy(m => m.jsonKey).ToDictionary(g => g.Key, g => g.First());

        static Transform Library(GameObject holder)
        {
            var root = holder.transform.Find(Root);
            if (root) return root;
            root = new GameObject(Root).transform;
            root.SetParent(holder.transform, false);
            return root;
        }
    }
}
