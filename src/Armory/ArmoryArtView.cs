using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace ArmoryRuntime
{
    // Sits on every displayed weapon. Awake runs only on copies that are really spawned (the templates
    // live under an inactive library object): it asks for the full textures and adds the distant version.
    public sealed class ArtView : MonoBehaviour
    {
        public string key;
        public bool carried;    // on an aircraft: stop drawing it when it is only a few pixels long, like the native weapons
        public bool parts;      // the weapon is drawn by several moving pieces below this object
        public bool plain;      // no distant version: pieces separate in flight, or other mods edit the mesh
        public Transform frame; // where the distant version belongs, if not on this object
        static bool warned;

        internal static void Watch(GameObject view, string key, bool carried, bool parts = false, bool plain = false, Transform frame = null)
        {
            if (view.GetComponent<ArtView>()) return;
            var watch = view.AddComponent<ArtView>();
            watch.key = key; watch.carried = carried; watch.parts = parts; watch.plain = plain; watch.frame = frame;
        }

        void Awake() => DetailArt.Request(key);

        void Start()
        {
            try { AddDistant(); }
            catch (Exception e)
            {
                if (!warned) ArmoryPlugin.Log.LogWarning("Distant weapon art unavailable: " + e.Message);
                warned = true;
            }
        }

        void AddDistant()
        {
            if (GetComponent<LODGroup>() || !DetailArt.TryGet(key, out var art)) return;
            Mesh far = null;
            if (!plain)
            {
                var filter = GetComponent<MeshFilter>();
                far = parts ? art.Far : DetailArt.FarOf(filter ? filter.sharedMesh : null);
                // Rockets and missiles inside a launcher only show their nose and are light already.
                if (!parts && far && filter.sharedMesh.GetIndexCount(0) < 1200) far = null;
            }
            if (!far && !carried) return;
            var near = (parts ? GetComponentsInChildren<MeshRenderer>(true)
                : GetComponents<MeshRenderer>().Concat(GetComponentsInChildren<ArtSpin>(true).Select(s => s.GetComponent<MeshRenderer>())))
                .Where(r => r && r.enabled).ToArray();
            if (near.Length == 0) return;
            // The B-1B, F-35A and YF-23 hide the stores of a closed bay by a list of renderers made before this runs: a distant version would be missing there and drawn through the doors.
            if (far && near.Any(r => r.forceRenderingOff)) { far = null; if (!carried) return; }
            var levels = new List<LOD>(2);
            if (far)
            {
                var simple = new GameObject("Distant") { layer = near[0].gameObject.layer };
                simple.transform.SetParent(frame ? frame : transform, false);
                simple.AddComponent<MeshFilter>().sharedMesh = far;
                var renderer = simple.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = near[0].sharedMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                levels.Add(new LOD(.09f, near));
                levels.Add(new LOD(carried ? .003f : 0f, new Renderer[] { renderer }));
            }
            else levels.Add(new LOD(.003f, near));
            var group = gameObject.AddComponent<LODGroup>();
            group.SetLODs(levels.ToArray());
            group.RecalculateBounds();
        }
    }

    // Propeller of the loitering drones.
    public sealed class ArtSpin : MonoBehaviour
    {
        void Update() => transform.Rotate(0f, 0f, 4300f * Time.deltaTime, Space.Self);
    }

    // Reads the full textures of a weapon on a worker thread and hands them to the graphics card
    // over a few frames.
    internal sealed class ArtLoader : MonoBehaviour
    {
        sealed class Ready { internal DetailArt Art; internal readonly NativeArray<byte>[] Data = new NativeArray<byte>[3]; internal int Next; internal string Error; }

        static ArtLoader runner;
        readonly Queue<DetailArt> waiting = new Queue<DetailArt>();
        readonly ConcurrentQueue<Ready> ready = new ConcurrentQueue<Ready>();
        Ready current;
        int reading;
        static bool warned;
        internal static int Loaded;

        internal static void Add(DetailArt art)
        {
            if (!runner)
            {
                var home = new GameObject("Armory art loader") { hideFlags = HideFlags.HideAndDontSave };
                DontDestroyOnLoad(home);
                runner = home.AddComponent<ArtLoader>();
            }
            runner.waiting.Enqueue(art);
            runner.enabled = true;
        }

        void Update()
        {
            while (reading < 2 && waiting.Count > 0)
            {
                var art = waiting.Dequeue();
                ++reading;
                Task.Run(() => ready.Enqueue(Read(art)));
            }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            do
            {
                if (current == null && !ready.TryDequeue(out current)) break;
                Step();
            }
            while (clock.ElapsedMilliseconds < 2);
            if (current == null && reading == 0 && waiting.Count == 0) enabled = false;
        }

        void Step()
        {
            var r = current;
            try
            {
                if (r.Error != null) throw new IOException(r.Error);
                int i = r.Next++;
                r.Art.Upload(i, r.Data[i]);
                if (r.Next < 3) return;
                ++Loaded;
            }
            catch (Exception e)
            {
                if (!warned) ArmoryPlugin.Log.LogWarning(r.Art.Key + " keeps its small textures: " + e.Message);
                warned = true;
            }
            foreach (var d in r.Data) if (d.IsCreated) d.Dispose();
            current = null;
            --reading;
        }

        static Ready Read(DetailArt art)
        {
            var r = new Ready { Art = art };
            try
            {
                using var file = new FileStream(DetailArt.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
                var block = new byte[1 << 16];
                for (int i = 0; i < 3; ++i)
                {
                    int size = art.Images[i].Raw, at = 0, n;
                    var data = r.Data[i] = new NativeArray<byte>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    file.Position = art.Images[i].Offset;
                    using var packed = new DeflateStream(file, CompressionMode.Decompress, true);
                    while (at < size && (n = packed.Read(block, 0, Math.Min(block.Length, size - at))) > 0)
                    {
                        NativeArray<byte>.Copy(block, 0, data, at, n);
                        at += n;
                    }
                    if (at != size) throw new InvalidDataException("texture " + i + " ends early");
                }
            }
            catch (Exception e) { r.Error = e.GetType().Name + " " + e.Message; }
            return r;
        }
    }

    // Bomber, pallet and helicopter weapons come from the asset bundle, one mesh per moving piece.
    // Exchange the meshes by name. In flight every piece keeps its own hinge. A carried round is
    // drawn by one folded mesh on its body and the other pieces are switched off.
    internal static class BundleArt
    {
        static readonly HashSet<GameObject> done = new HashSet<GameObject>();

        internal static void Apply()
        {
            if (!DetailArt.TryGet("M2_Mattock", out _)) return;
            int flying = 0, stored = 0, kept = 0;
            foreach (var row in Encyclopedia.WeaponLookup.Values.ToArray())
            {
                if (!row) continue;
                Swap(row.prefab);
                if (row.info) Swap(row.info.weaponPrefab);
            }
            // Warheads that a missile releases have no mount of their own.
            if (Encyclopedia.Lookup != null)
                foreach (var unit in Encyclopedia.Lookup.Values.ToArray())
                    if (unit is MissileDefinition shot && shot) Swap(shot.unitPrefab);
            if (flying + stored + kept > 0) ArmoryPlugin.Log.LogInfo("Bundle weapon art: " + flying + " in flight, " + stored + " carried, " + kept + " kept");

            void Swap(GameObject root)
            {
                if (!root || !done.Add(root)) return;
                Dictionary<Transform, List<(MeshFilter filter, DetailArt.Swap swap)>> groups = null;
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = filter.sharedMesh;
                    if (!mesh || !DetailArt.Swaps.TryGetValue(mesh.name, out var swap)) continue;
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (!renderer || !renderer.enabled || Own(renderer.sharedMaterial)) continue;
                    if ((mesh.bounds.center - swap.Box.center).sqrMagnitude > .0001f || (mesh.bounds.size - swap.Box.size).sqrMagnitude > .0001f) { kept++; continue; }
                    var home = filter.transform;
                    for (var t = filter.transform; t; t = t.parent)
                        if (t.name.StartsWith("TU160W_Art_", StringComparison.Ordinal)) { home = t; break; }
                    groups ??= new Dictionary<Transform, List<(MeshFilter, DetailArt.Swap)>>();
                    if (!groups.TryGetValue(home, out var list)) groups.Add(home, list = new List<(MeshFilter, DetailArt.Swap)>());
                    list.Add((filter, swap));
                }
                if (groups == null) return;
                bool missile = root.GetComponent<Missile>();
                foreach (var group in groups)
                {
                    var list = group.Value;
                    int body = list.FindIndex(p => p.swap.Body);
                    if (body < 0 || !DetailArt.TryGet(list[body].swap.Key, out var art)) { kept++; continue; }
                    bool warhead = false;   // still riding on the bus of its missile
                    for (var t = group.Key; t; t = t.parent) warhead |= t.name == "TU160W_Bus";
                    bool flight = missile && !warhead;
                    if (flight && list.Count > 1) Pieces(group.Key, list, art);
                    else Whole(list, body, art, flight, !flight && !warhead);
                    if (flight) flying++; else stored++;
                }
            }
        }

        // Copies that another mod made from an exchanged round need no second exchange.
        static bool Own(Material m) => m && m.name.Contains("_detail");

        static void Pieces(Transform home, List<(MeshFilter filter, DetailArt.Swap swap)> list, DetailArt art)
        {
            foreach (var piece in list)
            {
                var renderer = piece.filter.GetComponent<MeshRenderer>();
                if (!art.Parts.TryGetValue(piece.swap.Part, out var mesh)) { renderer.enabled = false; continue; }
                mesh.name = piece.filter.sharedMesh.name;
                piece.filter.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { art.Finish };
            }
            // Skewer drops its booster and Harrow its shroud, so one distant shape cannot stand for them.
            bool splits = art.Key.StartsWith("M11_", StringComparison.Ordinal) || art.Key.StartsWith("M9_", StringComparison.Ordinal);
            ArtView.Watch(home.gameObject, art.Key, false, true, splits, list.Find(p => p.swap.Body).filter.transform);
        }

        static void Whole(List<(MeshFilter filter, DetailArt.Swap swap)> list, int body, DetailArt art, bool flight, bool carried)
        {
            for (int i = 0; i < list.Count; ++i)
            {
                var renderer = list[i].filter.GetComponent<MeshRenderer>();
                if (i != body) { renderer.enabled = false; continue; }
                list[i].filter.sharedMesh = art.Metre ? art.Metre : flight ? art.Mesh : art.Stowed;
                renderer.sharedMaterials = new[] { art.Finish };
            }
            ArtView.Watch(list[body].filter.gameObject, art.Key, carried);
        }
    }
}
