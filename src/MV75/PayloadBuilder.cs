using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MV75
{
    /// <summary>
    /// Private mounts of the MV-75. The weapons are those of the game and of the Armory with their own data; only the mounting is ours:
    /// the nose turret a little smaller and with less traverse, door guns with a narrower arc, two rounds in launch tubes, one squad on the
    /// seats of the cabin, and stores drawn smaller so that they clear body, sponson and rotor (Source/pack_payloads.py measures them all).
    /// No shared asset is changed. Stock copies are registered before the game indexes its lists, Armory copies after the Armory is done.
    /// </summary>
    internal static class PayloadBuilder
    {
        const string Root = "MV75_Mounts";
        internal const string NoseGun = "MV75_TURRET_20MM", DoorGun = "MV75_DOOR_127", DoorGrenades = "MV75_DOOR_40MM", TubeRounds = "MV75_TUBES_X2", Squad = "MV75_SQUAD_X14";
        internal const int Troops = 14;
        const string Armory = "ARMORY_";

        internal static void RegisterStock(Encyclopedia book, GameObject holder)
        {
            var library = Index(book);
            var root = Library(holder);
            int built = 0;
            if (Add(book, library, root, NoseGun, "turret_20mm_rotary", false, Chin)) built++;
            if (Add(book, library, root, DoorGun, "Turret_12.7mm_door", false, Narrow)) built++;
            if (Add(book, library, root, DoorGrenades, "Turret_40mm_grenade", false, Narrow)) built++;
            if (Add(book, library, root, TubeRounds, "AGM_scanner1_double_compact", false, InTubes)) built++;
            if (Add(book, library, root, Squad, "Troopsx8_UtilityHelo1_R", false, Seat)) built++;
            foreach (var row in PayloadCatalog.Scaled)
                if (row.stock && Add(book, library, root, row.key, row.donor, false, (mount, item) => Smaller(item, row.scale, row.rail, row.speed, row.ahead))) built++;
            Log.Info(built + " stock weapon mounts built.");
        }

        internal static void RegisterArmory(Encyclopedia book, GameObject holder)
        {
            // Any version will do: the mounts are looked up by key, and Fit.Offer names each one that is missing and puts the stock twin in its place.
            string version = BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("local.armory", out var plugin) ? plugin.Metadata.Version.ToString() : "?";
            if (!HasArmory(book)) { Log.Warn("Armory " + version + " is loaded, but the game's list has no " + Armory + " mount: stock weapons only"); return; }
            var library = Index(book);
            var root = Library(holder);
            int built = 0;
            foreach (var row in PayloadCatalog.Scaled)
                if (!row.stock && Add(book, library, root, row.key, row.donor, true, (mount, item) => Smaller(item, row.scale, row.rail, row.speed, row.ahead))) built++;
            var wanted = PayloadCatalog.Pylon.Where(k => k.StartsWith(Armory, StringComparison.Ordinal)).ToArray();
            Log.Info("Armory " + version + ": " + wanted.Count(library.ContainsKey) + " of " + wanted.Length + " weapon mounts found, " +
                built + " of " + PayloadCatalog.Scaled.Count(r => !r.stock) + " copies built.");
        }

        internal static bool HasArmory(Encyclopedia book) =>
            book.weaponMounts.Any(m => m && m.jsonKey != null && m.jsonKey.StartsWith(Armory, StringComparison.Ordinal));

        /// <summary>
        /// Drawn smaller about the pylon foot. With a rail the missile leaves straight ahead at the speed of the rail: ejected downwards it
        /// would fall through the sponson. Rockets, guns and canisters keep the launch of their donor.
        /// </summary>
        static void Smaller(GameObject item, float scale, float rail, float speed, float ahead)
        {
            item.transform.localScale = Vector3.one * scale;
            if (rail <= 0) return;
            var toe = item.AddComponent<ToeOut>();
            toe.degrees = PayloadCatalog.Toe;
            toe.ahead = ahead;
            foreach (var round in item.GetComponentsInChildren<MountedMissile>(true)) Rail(round, rail, speed, 0f);
        }
        static void Rail(MountedMissile round, float length, float speed, float delay)
        {
            Fields.Set(round, "railDirection", MountedMissile.RailDirection.Forward);
            Fields.Set(round, "railLength", length);
            Fields.Set(round, "railSpeed", speed);
            Fields.Set(round, "railDelay", delay);
        }

        /// <summary>Nose turret: clear of body and probe in every permitted aim, and of the ground while the aircraft stands.</summary>
        static void Chin(WeaponMount mount, GameObject item)
        {
            item.transform.localScale = Vector3.one * PayloadCatalog.TurretScale;
            var turret = Single<Turret>(item);
            Fields.Set(turret, "traverseRange", PayloadCatalog.TurretYaw);
            Fields.Set(turret, "minElevation", PayloadCatalog.TurretLow);
            Fields.Set(turret, "maxElevation", PayloadCatalog.TurretTop);
            item.AddComponent<TurretGuard>().turret = turret;
        }

        /// <summary>The two rounds stand in the tubes of their side; the rack of the donor is not drawn. The cover opens during the delay of the rail.</summary>
        static void InTubes(WeaponMount mount, GameObject item)
        {
            var rounds = item.GetComponentsInChildren<MountedMissile>(true);
            if (rounds.Length != 2) throw new InvalidOperationException(mount.jsonKey + " has " + rounds.Length + " rounds");
            foreach (var r in item.GetComponentsInChildren<Renderer>(true))
                if (!r.GetComponentInParent<MountedMissile>(true)) r.enabled = false;
            var up = Quaternion.Euler(-PayloadCatalog.Tubes.Pitch, 0, 0) * Vector3.up * PayloadCatalog.TubeHalf;      // of the aircraft, seen in the mount
            for (int i = 0; i < 2; i++)
            {
                rounds[i].transform.SetParent(item.transform, false);
                rounds[i].transform.SetLocalPositionAndRotation(i == 0 ? up : -up, Quaternion.identity);
                rounds[i].transform.localScale = Vector3.one * PayloadCatalog.TubeScale;
                Rail(rounds[i], PayloadCatalog.TubeRail, TubeCovers.Speed, TubeCovers.Travel);
            }
            item.AddComponent<TubeCovers>().rounds = rounds;
        }

        /// <summary>
        /// The stock squad of two facing benches, taken apart: the men on the seats of this cabin (PayloadCatalog.Seats). The benches stay out, the seats are ours;
        /// only the two seats at the doorway, whose pans the cabin art shows folded up, get the pan of the stock bench under their man.
        /// The squad counts fourteen. Thirteen are drawn: on the fourteenth seat, at the left cabin window, sits the crew chief of the aircraft (Airframe.cs, Crew).
        /// </summary>
        static void Seat(WeaponMount mount, GameObject item)
        {
            var squad = Single<MountedTroops>(item);
            Fields.Set(squad, "captureStrength", (float)Troops);
            mount.mountName = "Assault squad x" + Troops;
            // The menu shows the text of the info beside the list, and the stock one speaks of 8 men. A private copy: the squad has a station of its own in any case.
            var info = Object.Instantiate(mount.info);
            info.name = "MV75_Squad_info";
            info.weaponName = info.shortName = "Assault Squad";
            info.description = "Squad of " + Troops + " troops which stay with the aircraft, providing the ability to capture buildings and airbases when landed nearby";
            mount.info = squad.info = info;
            mount.mass = mount.emptyMass + Troops * info.massPerRound;      // read by nobody in the game; the stock mount carries 20,000 there
            var drawn = Single<MeshRenderer>(item);
            try
            {
                var men = Men(drawn.GetComponent<MeshFilter>().sharedMesh);
                drawn.GetComponent<MeshFilter>().sharedMesh = men;
                var stock = drawn.sharedMaterials;
                drawn.sharedMaterials = new[] { stock[Bodies], stock[0], stock[1] };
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
        const float Back = .87f, Cushion = .03f;                    // metres: back of a man; how far he sits in front of the seat reference
        // Which of the eight stock men sits on which seat, -1 = nobody drawn. The stock bench gives a man .57 m, these seats .52 m: with this order and
        // the men .94 as wide no arm, knee or boot goes through a neighbour or the man opposite (all pairs tested against the stock mesh).
        static readonly int[] Figures = { 6, 1, 3, 4, 5, 7, 0, 2, 3, 4, 6, 7, -1, 1 };
        const float Wide = .94f;
        static readonly int[] Folded = { 2, 5 };                    // seats B1 and B4: cabin_hold.py folds them to keep the doorway free
        const float PanLow = .36f, PanHigh = .47f, PanSide = .40f, PanHalf = .30f;  // where the pan of a man lies in the bench: height, from the middle, along the bench
        // A man who faces the cabin wall has .60 m before it. His boots go back under the seat, or they come out through the skin.
        const float Deep = .92f, Tuck = .20f, Knee = .52f;

        static Mesh Men(Mesh stock)
        {
            if (stock.subMeshCount != Bodies + 1) throw new InvalidOperationException(stock.name + " has " + stock.subMeshCount + " parts");
            var source = Readable(stock);
            var v = source.vertices; var n = source.normals; var g = source.tangents; var uv = source.uv; var tint = source.colors32;
            var faces = source.GetTriangles(Bodies);
            var bench = new[] { source.GetTriangles(0), source.GetTriangles(1) };       // frame, cloth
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
            var pans = new[] { new List<int>(), new List<int>() };
            var seen = new Dictionary<int, int>();
            var station = PayloadCatalog.Cabin;
            if (Figures.Length != PayloadCatalog.Seats.Length) throw new InvalidOperationException(PayloadCatalog.Seats.Length + " seats, " + Figures.Length + " figures");
            for (int s = 0; s < Figures.Length; s++)
            {
                var seat = PayloadCatalog.Seats[s];                 // x, metres aft of the nose, degrees he faces
                int m = Figures[s];
                if (m < 0) continue;
                if (men[m].Count == 0) throw new InvalidOperationException(stock.name + ": man " + m + " not found");
                // In the mesh the men at x > 0 face -x, the others +x. First into the axes of the seat (z = the way he looks), then to its place.
                var face = Quaternion.Euler(0, m < 4 ? 90 : -90, 0);
                var way = Quaternion.Euler(0, seat.z, 0);
                var turn = way * face;
                var place = new Vector3(seat.x - station.X, 0, station.S - seat.y);
                bool wall = Mathf.Abs(Mathf.Sin(seat.z * Mathf.Deg2Rad)) > .5f;
                seen.Clear();
                Put(men[m], F);
                if (Array.IndexOf(Folded, s) >= 0)
                    for (int b = 0; b < 2; b++) Put(Pan(bench[b], m), pans[b]);
                void Put(List<int> from, List<int> to)
                {
                    foreach (int f in from)
                    {
                        if (!seen.TryGetValue(f, out int k))
                        {
                            seen.Add(f, k = V.Count);
                            var p = face * (v[f] - new Vector3(0, 0, Rows[m % 4]));
                            p.x *= Wide;
                            p.z += Back + Cushion;
                            if (wall) p.z = p.z * Deep - Tuck * Mathf.Clamp01((Knee - p.y) / Knee);
                            V.Add(way * p + place);
                            N.Add(turn * n[f]);
                            var a = turn * (Vector3)g[f];
                            G.Add(new Vector4(a.x, a.y, a.z, g[f].w));
                            U.Add(uv[f]);
                            if (tint.Length > 0) T.Add(tint[f]);
                        }
                        to.Add(k);
                    }
                }
            }
            List<int> Pan(int[] from, int m)
            {
                var found = new List<int>();
                bool In(Vector3 q) => q.y > PanLow && q.y < PanHigh && (m < 4 ? q.x : -q.x) > PanSide && Mathf.Abs(q.z - Rows[m % 4]) < PanHalf;
                for (int i = 0; i < from.Length; i += 3)
                    if (In(v[from[i]]) && In(v[from[i + 1]]) && In(v[from[i + 2]])) { found.Add(from[i]); found.Add(from[i + 1]); found.Add(from[i + 2]); }
                return found;
            }
            var mesh = new Mesh { name = "MV75_Squad", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, hideFlags = HideFlags.DontUnloadUnusedAsset };
            mesh.SetVertices(V); mesh.SetNormals(N); mesh.SetTangents(G); mesh.SetUVs(0, U);
            mesh.subMeshCount = 3;
            mesh.SetTriangles(F, 0); mesh.SetTriangles(pans[0], 1); mesh.SetTriangles(pans[1], 2);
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
        /// The gun points outboard. It must not reach the stores on the stub pylon ahead of it nor the opened door behind it, and higher it would hit
        /// the nacelle. The permitted cone of the stock mount turns with the gun; ours stands still on the mount, so targets outside the arc are not taken.
        /// </summary>
        static void Narrow(WeaponMount mount, GameObject item)
        {
            var turret = Single<Turret>(item);
            Fields.Set(turret, "traverseRange", PayloadCatalog.GunArc);
            Fields.Set(turret, "maxElevation", PayloadCatalog.GunTop);
            var cones = Fields.Get<FiringCone[]>(turret, "firingCones");
            if (cones.Length == 0 || Fields.Get<bool>(cones[0], "exclusion")) throw new InvalidOperationException(mount.jsonKey + ": unknown firing cones");
            Fields.Set(cones[0], "transform", item.transform);
            Fields.Set(cones[0], "coneAngle", PayloadCatalog.GunArc);
            var stow = item.AddComponent<DoorGunStow>();
            stow.turret = turret;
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
        static bool Add(Encyclopedia book, Dictionary<string, WeaponMount> library, Transform root, string key, string donorKey, bool late, Action<WeaponMount, GameObject> change)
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
            if (late)
            {
                // The game has indexed its lists already. Every player needs the same mods, as with any other added content.
                Encyclopedia.WeaponLookup[key] = mount;
                ((INetworkDefinition)mount).LookupIndex = book.IndexLookup.Count;
                book.IndexLookup.Add(mount);
            }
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
