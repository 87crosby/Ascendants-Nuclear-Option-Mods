using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace B58
{
    /// <summary>
    /// Draws the insides of the aircraft only while they can be seen. The art tags such a mesh in its motion name ("Fixed~core"); Model.cs
    /// builds its renderer switched off, without shadow, and hands it over here. Every part is a closed can without them, so nothing is missing.
    /// - core: ribs, tanks, engine cases. On for a part under Hurt hit points, for both sides of every seam that has come apart, and in the
    ///   two crew parts while one of their hatches is open or gone (hatch 0: cockpit, 1 and 2: fuselage_F). The other parts are still closed.
    ///   Crew 2 and 3 sit behind small side windows: their cabins are also drawn while the camera is outside and near enough to look in.
    /// - wellF, wellL, wellR: on unless that leg is locked up. GearLeg calls Show before the first door moves and after the last one is shut.
    ///   The leg itself has the same gate: behind closed doors nobody sees it.
    /// - bayA, bayB: on while a door leaf of either bay is not shut. This component looks at the leaves itself, whoever moves them.
    /// A hurt or torn part shows its wells as well. Uses Renderer.enabled only: LODGroup does not touch it, and the wear stages of
    /// Weathering go on while the mesh is off.
    /// </summary>
    [DefaultExecutionOrder(100)]                            // after BayController has laid the leaves
    public sealed class Interior : MonoBehaviour
    {
        internal const int Core = 0, WellF = 1, WellL = 2, WellR = 3, BayA = 4, BayB = 5;
        static readonly string[] Tags = { "core", "wellF", "wellL", "wellR", "bayA", "bayB" };
        static readonly string[] Leaves = { "B58_BayA_L", "B58_BayA_R", "B58_BayB_L", "B58_BayB_R" };
        internal const float Hurt = 97f;                    // Weathering opens the first tears in the skin here
        const float Beat = .25f;
        const float Peek = 18f, Leave = 21f;                // m from the crew windows: from here on a seat behind them is a few pixels
        static readonly Vector3 Windows = new Vector3(0f, 1.3f, 5.8f);          // middle of the two pairs of side windows
        static readonly Bounds Pilot = new Bounds(new Vector3(0f, .7f, 10.2f), new Vector3(1.7f, 2.4f, 3.6f));
        static readonly Bounds[] Rooms = { new Bounds(new Vector3(0f, .7f, 6.7f), new Vector3(1.7f, 2.4f, 2.1f)), new Bounds(new Vector3(0f, .7f, 4.7f), new Vector3(1.7f, 2.4f, 1.9f)) };     // between the bulkheads

        internal struct Hidden { internal Renderer renderer; internal string part; internal int tag; }

        public Aircraft aircraft;
        public UnitPart[] parts;
        public Renderer[] renderers;                        // of all levels of detail
        public int[] owner, tag;                            // index in parts, index in Tags
        public int[] carrier;                               // part that carries part i, -1 for the hub
        public int[] first, second;                         // pairs of parts whose art touches
        public Transform[] leaves, hatches;                 // moving nodes in the order of Leaves and PilotSeat.HatchNodes
        public int[] cabins;                                // part under each hatch
        // Gates open and nothing known until their owners have spoken: a wrong picture must not be a hole.
        readonly bool[] open = { false, true, true, true, true, true };
        bool[] hurt, gone, asked, bare;
        readonly bool[] lidless = new bool[3], ajar = new bool[3];      // hatch gone for good, hatch open now
        bool peek;                                          // somebody can look through the crew windows
        /// <summary>A camera is close to the crew windows or in a crew room. The lights of these rooms follow it.</summary>
        internal bool Peeking => peek;
        /// <summary>Crew room the camera is in, 0 or 1; -1 anywhere else.</summary>
        internal int Room { get; private set; } = -1;
        /// <summary>Renderers switched on now. For the tests.</summary>
        internal int Drawn => renderers.Count(r => r && r.enabled);
        /// <summary>A link has broken or a hatch has gone.</summary>
        internal bool Torn => Array.IndexOf(lidless, true) >= 0 || gone != null && Array.IndexOf(gone, true) >= 0;

        internal static int Tag(string name)
        {
            int i = Array.IndexOf(Tags, name);
            return i >= 0 ? i : throw new System.IO.InvalidDataException("Unknown tag ~" + name + " in the B-58 art");
        }
        /// <summary>Gate of a leg: F, L or R as in GearLeg.Side.</summary>
        internal static int Leg(string side) => side == "F" ? WellF : side == "L" ? WellL : side == "R" ? WellR : throw new ArgumentException("leg " + side);

        internal static Interior Install(Aircraft a, Dictionary<string, UnitPart> all, List<Hidden> hidden, List<(string, string)> touching)
        {
            var i = a.gameObject.AddComponent<Interior>();
            var names = all.Keys.ToList();
            int Index(string name) { int k = names.IndexOf(name); return k >= 0 ? k : throw new InvalidOperationException("Hidden art on the unknown part " + name); }
            i.aircraft = a; i.parts = all.Values.ToArray();
            i.renderers = hidden.Select(h => h.renderer).ToArray();
            i.owner = hidden.Select(h => Index(h.part)).ToArray();
            i.tag = hidden.Select(h => h.tag).ToArray();
            i.carrier = i.parts.Select(p => p.transform.parent && p.transform.parent.TryGetComponent<UnitPart>(out var on) ? Array.IndexOf(i.parts, on) : -1).ToArray();
            if (i.carrier.Count(c => c < 0) != 1) throw new InvalidOperationException("One part without a carrier expected, found " + i.carrier.Count(c => c < 0));
            i.first = touching.Select(t => Index(t.Item1)).ToArray();
            i.second = touching.Select(t => Index(t.Item2)).ToArray();
            i.leaves = Leaves.Select(Rigging.Node).ToArray();
            i.hatches = PilotSeat.HatchNodes.Select(Rigging.Node).ToArray();
            i.cabins = i.hatches.Select(h => Index(h.GetComponentInParent<UnitPart>(true).name)).ToArray();
            foreach (var leg in a.GetComponentsInChildren<GearLeg>(true)) leg.interior = i;
            return i;
        }

        // The other components may speak before Start of this one, in any order.
        void Awake() { int n = parts.Length; hurt = new bool[n]; gone = new bool[n]; asked = new bool[n]; bare = new bool[n]; }
        void Start()
        {
            foreach (var p in parts)
            {
                if (!p) continue;
                p.onApplyDamage += Struck; p.onJointBroken += Lost; p.OnDetach += Left;
            }
            for (int g = BayA; g <= BayB; g++) open[g] = false;             // the leaves speak for themselves from now on
            aircraft.onEject += Opened;
            Look(); Apply();
            InvokeRepeating(nameof(Look), UnityEngine.Random.Range(.05f, .30f), Beat);
        }
        void OnDestroy()
        {
            if (aircraft) aircraft.onEject -= Opened;
            if (parts == null) return;
            foreach (var p in parts)
            {
                if (!p) continue;
                p.onApplyDamage -= Struck; p.onJointBroken -= Lost; p.OnDetach -= Left;
            }
        }
        void Struck(UnitPart.OnApplyDamage blow) => Look();
        // The link of this part to its carrier.
        void Lost(UnitPart part) => Mark(Array.IndexOf(parts, part));
        // OnDetach also runs for every part that goes with the lost one and is still joined to it.
        void Left(UnitPart part) { if (Game035.Broke(part)) Lost(part); }
        void Opened() { for (int k = 0; k < lidless.Length; k++) lidless[k] = true; Tear(); }
        void Mark(int i) { if (i < 0 || gone[i]) return; gone[i] = true; Tear(); }
        void Tear() { Seams(carrier, gone, first, second, bare); for (int k = 0; k < cabins.Length; k++) if (lidless[k] || ajar[k] || peek && k > 0) bare[cabins[k]] = true; Apply(); }

        // Also on a clock: a repair raises no event, and the hit points of a remote aircraft can change without one.
        void Look()
        {
            bool changed = false;
            for (int i = 0; i < parts.Length; i++)
            {
                var p = parts[i];
                if (!p) { Mark(i); continue; }
                if (!asked[i] && p.IsDetached()) { asked[i] = true; Left(p); }
                bool now = p.hitPoints < Hurt;
                if (now == hurt[i]) continue;
                hurt[i] = now; changed = true;
            }
            if (changed) Apply();
            var manager = SceneSingleton<CameraStateManager>.i;
            if (!manager || !manager.mainCamera) return;
            var eye = transform.InverseTransformPoint(manager.mainCamera.transform.position);
            Room = Rooms[0].Contains(eye) ? 0 : Rooms[1].Contains(eye) ? 1 : -1;
            bool near = Peeks(eye, peek);
            if (near != peek) { peek = near; Tear(); }
        }
        /// <summary>Pure: eye in the frame of the aircraft. From the pilot's seat a wall stands before the cabins.</summary>
        internal static bool Peeks(Vector3 eye, bool before) => (eye - Windows).sqrMagnitude < (before ? Leave * Leave : Peek * Peek) && !Pilot.Contains(eye);
        // At rest a node has no angle at all, so one number tells whether a leaf or a hatch is shut. In the same frame as its first move.
        static bool Moved(Transform node) => node && Mathf.Abs(node.localRotation.x) > 1e-4f;
        void LateUpdate()
        {
            // Both insides together: under the foot of the divider one looks from an open bay into the other one.
            bool any = false;
            foreach (var leaf in leaves) any |= Moved(leaf);
            Show(BayA, any); Show(BayB, any);
            bool changed = false;
            for (int k = 0; k < hatches.Length; k++)
            {
                bool now = Moved(hatches[k]);
                if (now == ajar[k]) continue;
                ajar[k] = now; changed = true;
            }
            if (changed) Tear();
        }
        /// <summary>Called by the owner of a gate. Opening counts at once, in the same frame as the door.</summary>
        internal void Show(int gate, bool on)
        {
            if (open[gate] == on) return;
            open[gate] = on;
            if (hurt != null) Apply();
        }
        /// <summary>Pure rule of one mesh. torn = a seam of its part has come apart, struck = the part is hurt.</summary>
        internal static bool Wanted(int tag, bool torn, bool struck, bool gate) => torn || struck || tag != Core && gate;
        /// <summary>Pure: the parts with an open seam. Two parts that touch are apart when they hang on different broken links.</summary>
        internal static void Seams(int[] carrier, bool[] gone, int[] first, int[] second, bool[] bare)
        {
            // The part at the head of the piece that part i flies with: the nearest one up the chain whose own link is gone, or the hub.
            int Head(int i) { while (!gone[i] && carrier[i] >= 0) i = carrier[i]; return i; }
            Array.Clear(bare, 0, bare.Length);
            for (int k = 0; k < first.Length; k++)
                if (Head(first[k]) != Head(second[k])) bare[first[k]] = bare[second[k]] = true;
            for (int i = 0; i < gone.Length; i++)
                if (gone[i] && carrier[i] >= 0) bare[i] = bare[carrier[i]] = true;
        }
        void Apply()
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (!r) continue;
                bool on = Wanted(tag[i], bare[owner[i]], hurt[owner[i]], open[tag[i]]);
                if (r.enabled != on) r.enabled = on;
            }
        }
    }

    /// <summary>Finds the parts whose fixed art meets: both have points within about 80 mm of the same place. Used once, at registration.</summary>
    internal sealed class Touching
    {
        const float Cell = .12f, Reach = .04f;
        readonly string[] names;
        readonly Dictionary<long, ulong> cells = new Dictionary<long, ulong>();
        internal Touching(IEnumerable<string> parts)
        {
            names = parts.ToArray();
            if (names.Length > 64) throw new InvalidOperationException(names.Length + " parts do not fit in one mask");
        }
        /// <summary>vertices = 8 floats per vertex, position first, in the aircraft frame.</summary>
        internal void Add(string part, float[] vertices)
        {
            int index = Array.IndexOf(names, part);
            if (index < 0) throw new ArgumentException("no part " + part);
            ulong bit = 1UL << index;
            int Low(float v) => (int)Math.Floor((v - Reach) / Cell) + 512;
            int High(float v) => (int)Math.Floor((v + Reach) / Cell) + 512;
            for (int k = 0; k < vertices.Length; k += 8)
                for (int x = Low(vertices[k]); x <= High(vertices[k]); x++)
                    for (int y = Low(vertices[k + 1]); y <= High(vertices[k + 1]); y++)
                        for (int z = Low(vertices[k + 2]); z <= High(vertices[k + 2]); z++)
                        {
                            long key = (long)x << 40 | (long)y << 20 | (uint)z;
                            cells.TryGetValue(key, out ulong mask);
                            if ((mask & bit) == 0) cells[key] = mask | bit;
                        }
        }
        internal List<(string, string)> Pairs()
        {
            var with = new ulong[names.Length];
            foreach (ulong mask in cells.Values)
            {
                if ((mask & mask - 1) == 0) continue;           // one part only
                for (int i = 0; i < names.Length; i++) if ((mask >> i & 1) != 0) with[i] |= mask;
            }
            var pairs = new List<(string, string)>();
            for (int i = 0; i < names.Length; i++)
                for (int j = i + 1; j < names.Length; j++)
                    if ((with[i] >> j & 1) != 0) pairs.Add((names[i], names[j]));
            return pairs;
        }
    }
}
