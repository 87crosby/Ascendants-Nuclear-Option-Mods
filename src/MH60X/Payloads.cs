using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MH60X
{
    // Two private mounts of game weapons: the 12.7 mm door gun with an arc that fits
    // the gunner's window, and the squad of eight on the seats of this cabin. The
    // game's own assets stay as they are. Source/QA/stores_fit.py reads the numbers.
    internal static class Payloads
    {
        internal const string WindowGun = "MH60X_WINDOW_127", Squad = "MH60X_SQUAD_X8";
        // Pintle on an arm outside the window. With empty pylons a gun covers 4 degrees across the nose to 70 degrees out.
        // With stores on the wing it stays within 14 degrees, clear of the longest pod. Source/QA/payload_fit.py proves both.
        internal const float GunX = 1.50f, GunUp = 1.545f, GunAhead = 1.765f, GunTurn = 33f, GunArc = 37f, GunTop = 3f;
        internal const float LoadedTurn = 5f, LoadedArc = 9f;
        // Middle of the firing cone below the horizon and its half angle: wide enough for the whole elevation at the ends of the arc.
        const float ConeDip = 13.5f, ConeWide = 44f;
        internal const float ConeLoaded = 21f;
        internal const float PaneSlide = .48f;
        internal const float FloorUp = .732f;

        internal static void Register(Encyclopedia book, GameObject holder)
        {
            var root = new GameObject("MH60X_Mounts").transform;
            root.SetParent(holder.transform,false);
            Add(book,root,WindowGun,"Turret_12.7mm_door",Window);
            Add(book,root,Squad,"Troopsx8_UtilityHelo1_R",Seat);
        }

        static void Add(Encyclopedia book, Transform root, string key, string donorKey, Action<WeaponMount,GameObject> change)
        {
            var donor = book.weaponMounts.FirstOrDefault(m => m && m.jsonKey == donorKey);
            if (!donor || !donor.prefab || !donor.info || book.weaponMounts.Any(m => m && m.jsonKey == key))
            {
                Debug.LogWarning("MH60X mount " + key + " not built from " + donorKey);
                return;
            }
            var item = Object.Instantiate(donor.prefab,root,false);     // inactive parent, nothing wakes up
            item.name = key;
            item.transform.localPosition = Vector3.zero;
            item.transform.localRotation = Quaternion.identity;
            var mount = Object.Instantiate(donor);
            mount.name = mount.jsonKey = key;
            mount.prefab = item;
            try { change(mount,item); }
            catch (Exception ex)
            {
                Object.DestroyImmediate(item);
                Object.DestroyImmediate(mount);
                Debug.LogError("MH60X mount " + key + " failed: " + ex);
                return;
            }
            book.weaponMounts.Add(mount);
        }

        static T Single<T>(GameObject item) where T : Component
        {
            var found = item.GetComponentsInChildren<T>(true);
            return found.Length == 1 ? found[0] : throw new InvalidOperationException(item.name + " has " + found.Length + " " + typeof(T).Name);
        }

        static void Window(WeaponMount mount, GameObject item)
        {
            var turret = Single<Turret>(item);
            Fields.Set(turret,"traverseRange",GunArc);
            Fields.Set(turret,"maxElevation",GunTop);
            // The stock cone turns with the gun. Ours stands still on the mount, so targets outside the arc are not taken.
            // The two stock cones that keep the gun off steep angles stay as they are.
            var middle = new GameObject("MH60X_Cone").transform;
            middle.SetParent(item.transform,false);
            middle.localRotation = Quaternion.Euler(ConeDip,0f,0f);
            var cones = Fields.Get<FiringCone[]>(turret,"firingCones");
            if (cones.Length == 0 || Fields.Get<bool>(cones[0],"exclusion")) throw new InvalidOperationException("unknown firing cones");
            Fields.Set(cones[0],"transform",middle);
            Fields.Set(cones[0],"coneAngle",ConeWide);
            // The menu counts the rounds from the prefab, where the spare magazines are not filled yet.
            var gun = Single<Gun>(item);
            Fields.Set(gun,"maxMagazines",Fields.Get<int>(gun,"magazines"));
            item.AddComponent<WindowMount>();
        }

        // Stock squad mesh: two bench submeshes, then the men. They sit along z with their backs at x +-.87.
        const int Bodies = 2;
        const float Back = .87f, Cushion = .03f, Wide = .90f, Tall = .91f;    // the stock men are taller than this cabin
        static readonly float[] Rows = { -.271f, .295f, .886f, 1.449f };
        // Eight cabin seats: right, forward of the rotor axis at the seat back, heading.
        internal static readonly Vector3[] Seats =
        {
            new Vector3(-.78f,-1.95f,0f), new Vector3(-.27f,-1.95f,0f), new Vector3(.27f,-1.95f,0f), new Vector3(.78f,-1.95f,0f),
            new Vector3(.78f,1.27f,180f), new Vector3(.27f,1.27f,180f), new Vector3(-.27f,1.27f,180f), new Vector3(-.78f,1.27f,180f)
        };
        static readonly int[] Figures = { 6, 1, 3, 4, 5, 7, 0, 2 };

        static void Seat(WeaponMount mount, GameObject item)
        {
            Single<MountedTroops>(item);
            var drawn = Single<MeshRenderer>(item);
            try
            {
                var filter = drawn.GetComponent<MeshFilter>();
                filter.sharedMesh = Men(filter.sharedMesh);
                drawn.sharedMaterials = new[] { drawn.sharedMaterials[Bodies] };
                drawn.transform.SetParent(item.transform,false);
                drawn.transform.localPosition = Vector3.zero;
                drawn.transform.localRotation = Quaternion.identity;
                drawn.transform.localScale = Vector3.one;
                foreach (var lod in item.GetComponentsInChildren<LODGroup>(true)) lod.RecalculateBounds();
            }
            catch (Exception ex)
            {
                // The squad counts all the same.
                drawn.enabled = false;
                Debug.LogWarning("MH60X squad is not drawn: " + ex);
            }
        }

        static Mesh Men(Mesh stock)
        {
            if (stock.subMeshCount != Bodies+1) throw new InvalidOperationException(stock.name + " has " + stock.subMeshCount + " parts");
            var source = Readable(stock);
            var v = source.vertices; var n = source.normals; var g = source.tangents; var uv = source.uv;
            var faces = source.GetTriangles(Bodies);
            Object.DestroyImmediate(source);
            // Connected pieces belong to the man nearest to their middle.
            var root = Enumerable.Range(0,v.Length).ToArray();
            int Top(int i) { while (root[i] != i) i = root[i] = root[root[i]]; return i; }
            for (int i=0; i<faces.Length; i+=3) { root[Top(faces[i+1])] = Top(faces[i]); root[Top(faces[i+2])] = Top(faces[i]); }
            var sum = new Vector3[v.Length]; var count = new int[v.Length];
            foreach (int f in faces) { sum[Top(f)] += v[f]; count[Top(f)]++; }
            var men = Enumerable.Range(0,8).Select(_ => new List<int>()).ToArray();
            for (int i=0; i<faces.Length; i+=3)
            {
                int t = Top(faces[i]), best = 0;
                var c = sum[t]/count[t];
                for (int k=1; k<4; k++) if (Mathf.Abs(c.z-Rows[k]) < Mathf.Abs(c.z-Rows[best])) best = k;
                men[(c.x > 0 ? 0 : 4)+best].AddRange(new[] { faces[i],faces[i+1],faces[i+2] });
            }
            var V = new List<Vector3>(); var N = new List<Vector3>(); var G = new List<Vector4>(); var U = new List<Vector2>(); var F = new List<int>();
            var seen = new Dictionary<int,int>();
            for (int s=0; s<Seats.Length; s++)
            {
                var seat = Seats[s];
                int m = Figures[s];
                if (men[m].Count == 0) throw new InvalidOperationException("man " + m + " not found");
                // Men at x > 0 face -x, the others +x. First into the axes of the seat, then to its place.
                var face = Quaternion.Euler(0,m < 4 ? 90 : -90,0);
                var way = Quaternion.Euler(0,seat.z,0);
                var turn = way*face;
                seen.Clear();
                foreach (int f in men[m])
                {
                    if (!seen.TryGetValue(f,out int k))
                    {
                        seen.Add(f,k = V.Count);
                        var p = face*(v[f]-new Vector3(0,0,Rows[m%4]));
                        p.x *= Wide;
                        p.y *= Tall;
                        p.z = (p.z+Back)*Tall+Cushion;
                        V.Add(way*p+new Vector3(seat.x,0,seat.y));
                        N.Add(turn*n[f]);
                        var a = turn*(Vector3)g[f];
                        G.Add(new Vector4(a.x,a.y,a.z,g[f].w));
                        U.Add(uv[f]);
                    }
                    F.Add(k);
                }
            }
            var mesh = new Mesh { name = "MH60X_Squad", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, hideFlags = HideFlags.DontUnloadUnusedAsset };
            mesh.SetVertices(V); mesh.SetNormals(N); mesh.SetTangents(G); mesh.SetUVs(0,U);
            mesh.SetTriangles(F,0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        // A copy of a mesh that the game keeps on the graphics card only.
        static Mesh Readable(Mesh from)
        {
            if (from.isReadable) return Object.Instantiate(from);
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) throw new InvalidOperationException("no graphics device");
            var to = new Mesh { indexFormat = from.indexFormat };
            to.SetVertexBufferParams(from.vertexCount,from.GetVertexAttributes());
            for (int s=0; s<from.vertexBufferCount; s++)
                using (var b = from.GetVertexBuffer(s))
                {
                    var data = new byte[b.stride*b.count];
                    b.GetData(data);
                    to.SetVertexBufferData(data,0,0,data.Length,s);
                }
            using (var b = from.GetIndexBuffer())
            {
                var data = new byte[b.stride*b.count];
                b.GetData(data);
                to.SetIndexBufferParams(b.count,from.indexFormat);
                to.SetIndexBufferData(data,0,0,data.Length);
            }
            to.subMeshCount = from.subMeshCount;
            for (int i=0; i<from.subMeshCount; i++) to.SetSubMesh(i,from.GetSubMesh(i));
            return to;
        }
    }

    // Rides on the fitted window gun. The pane runs forward on the outside rails, the arm appears, and stores on the wing
    // narrow the arc. Pane and arm are found through the part that carries the mount, because a part has no aircraft above
    // it in full physics. The game fits all mounts of a load in one go, so Start sees the pylons as they will fly.
    public sealed class WindowMount : MonoBehaviour
    {
        Transform pane;
        GameObject arm;
        Vector3 rest;

        void Start()
        {
            var part = GetComponentInParent<UnitPart>(true);
            if (!part || !transform.parent) return;
            bool left = transform.parent.name.EndsWith("_L",StringComparison.Ordinal);
            string side = left ? "L" : "R";
            if (part.parentUnit is Aircraft aircraft && aircraft.weaponManager.hardpointSets.Take(2).SelectMany(s => s.hardpoints)
                .Any(h => Fields.Get<GameObject>(h,"spawnedPrefab")))
            {
                var turret = GetComponentInChildren<Turret>(true);
                transform.localRotation = Quaternion.Euler(0f,(left ? 1f : -1f)*(Payloads.GunTurn-Payloads.LoadedTurn),0f);
                Fields.Set(turret,"traverseRange",Payloads.LoadedArc);
                Fields.Set(Fields.Get<FiringCone[]>(turret,"firingCones")[0],"coneAngle",Payloads.ConeLoaded);
            }
            var nodes = part.GetComponentsInChildren<Transform>(true);
            arm = nodes.FirstOrDefault(t => t.name == "MH60X_GunArm"+side)?.gameObject;
            if (arm) arm.SetActive(true);
            pane = nodes.FirstOrDefault(t => t.name == "MH60X_Pane"+side);
            if (!pane) return;
            rest = pane.localPosition;
            pane.localPosition = rest + new Vector3(left ? -.045f : .045f,0f,Payloads.PaneSlide);
        }

        void OnDestroy()
        {
            if (pane) pane.localPosition = rest;
            if (arm) arm.SetActive(false);
        }
    }
}
