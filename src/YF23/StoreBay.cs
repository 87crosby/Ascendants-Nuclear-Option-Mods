using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace YF23
{
    /// <summary>
    /// Front bay and main bay, each closed by a left and a right leaf and fitted with a left and a right missile rail. All of
    /// them are moved by native BayDoor components. BayDoor turns its own object about local Z while the rig hinges about
    /// local X, so the BayDoor sits on a hidden clock beside the leaf and BayController lays the leaf at the angle of its
    /// clock. A rail has a clock of its own. Only the missile hardpoints list it, so a bomb leaves past a stowed rail.
    /// </summary>
    internal static class StoreBay
    {
        internal const int Front = 0, Main = 1, Count = 2, FirstRail = 4;
        internal static readonly string[] Owners = { "fuselage_F", "YF23" };
        // The order is used everywhere: four leaves, then four rails, front before main, left before right.
        internal static readonly (string node, int bay)[] Clocks = {
            ("YF23_Bay_F_L", Front), ("YF23_Bay_F_R", Front), ("YF23_Bay_L", Main), ("YF23_Bay_R", Main),
            ("YF23_Rail_F_L", Front), ("YF23_Rail_F_R", Front), ("YF23_Rail_L", Main), ("YF23_Rail_R", Main) };

        internal static Transform Find(Transform owner, string name) =>
            owner.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name) ??
            throw new KeyNotFoundException("YF-23 part " + owner.name + " has no node " + name);

        /// <summary>One clock for every row of Clocks, on the part that carries the bay.</summary>
        internal static BayDoor[] Install(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            // Door sound of a stock jet with an internal bay; the native doors of the donor went with Donor.Strip.
            var donors = book.aircraft.Where(d => d && d.unitPrefab && (d.jsonKey == Donor.Key || d.jsonKey == "SmallFighter1" || d.jsonKey == "Fighter1")).Select(d => d.unitPrefab);
            AudioClip open = null, close = null; AudioSource voice = null;
            foreach (var d in donors.SelectMany(g => g.GetComponentsInChildren<BayDoor>(true)))
            {
                if (!open) open = Fields.Get<AudioClip>(d, "openStartSound");
                if (!close) close = Fields.Get<AudioClip>(d, "closeStartSound");
                if (!voice) voice = Fields.Get<AudioSource>(d, "doorAudioSource");
                if (open && close && voice) break;
            }
            if (!open || !close) Log.Warn("no stock bay door sound found");
            var doors = new BayDoor[Clocks.Length];
            for (int i = 0; i < Clocks.Length; i++)
            {
                bool rail = i >= FirstRail;
                var node = Rigging.Node(Clocks[i].node);
                var clock = new GameObject("YF23_Clock" + Clocks[i].node.Substring(4)) { layer = node.gameObject.layer };
                clock.transform.SetParent(parts[Owners[Clocks[i].bay]].transform, false);
                var door = doors[i] = clock.AddComponent<BayDoor>();
                Fields.Set(door, "hingeAngle", BayController.Turn);
                Fields.Set(door, "openSpeed", rail ? 2f : 2.6f);
                Fields.Set(door, "closeSpeed", rail ? 2.5f : 1.4f);
                if (rail || i % 2 == 1 || !open || !close) continue;            // one voice a bay, on its left leaf
                var source = clock.AddComponent<AudioSource>();
                source.playOnAwake = false; source.spatialBlend = 1; source.volume = voice ? voice.volume : .7f;
                source.minDistance = voice ? voice.minDistance : 8; source.maxDistance = voice ? voice.maxDistance : 180;
                source.rolloffMode = voice ? voice.rolloffMode : AudioRolloffMode.Logarithmic;
                source.outputAudioMixerGroup = voice ? voice.outputAudioMixerGroup : null;
                Fields.Set(door, "doorAudioSource", source);
                Fields.Set(door, "openStartSound", open);
                Fields.Set(door, "closeStartSound", close);
            }
            return doors;
        }

        /// <summary>For displays and lamps: bay 0 front, 1 main left, 2 main right. 0 closed, 1 open, -1 bay lost.</summary>
        internal static float Openness(Aircraft a, int bay)
        {
            if (!a || !a.TryGetComponent<BayController>(out var c)) return 0;
            if (c.Lost(bay == 0 ? Front : Main)) return -1;
            return bay == 0 ? Mathf.Max(c.Clock(0), c.Clock(1)) : c.Clock(1 + bay);
        }
    }

    /// <summary>
    /// Per aircraft: lays the door leaves and the missile rails, hides stores behind closed doors and shows a pylon only with
    /// its store. Every hardpoint names its real carrier, so the game itself drops the stores of a lost part.
    /// </summary>
    public sealed class BayController : MonoBehaviour
    {
        internal const float Turn = 90;
        public Aircraft aircraft;
        public BayDoor[] clocks;             // order of StoreBay.Clocks
        public Transform[] nodes;            // rig nodes in the same order
        public Vector3[] slides;
        public UnitPart[] sections;          // fuselage_F, YF23
        public Transform[] pylons;           // left, right of the sets Fit.FirstPylon and up, in set order

        readonly List<Renderer>[] stores = { new List<Renderer>(), new List<Renderer>() };
        readonly bool[] shown = new bool[StoreBay.Count];
        RigRow[] rows;
        float[] laid;
        WeaponManager manager;
        Interior interior;

        void Awake()
        {
            interior = aircraft.GetComponent<Interior>();
            manager = aircraft.weaponManager;
            rows = Array.ConvertAll(StoreBay.Clocks, c => RigFrames.Row(c.node));
            laid = new float[rows.Length];
        }
        void OnEnable() { manager.OnWeaponsLoaded += Loaded; }
        void OnDisable() { manager.OnWeaponsLoaded -= Loaded; }
        void Start() => Loaded();

        internal bool Lost(int bay) => !sections[bay] || sections[bay].IsDetached();
        /// <summary>Position of a clock, 0 shut or stowed, 1 open or lowered.</summary>
        internal float Clock(int i) => clocks[i] ? Mathf.Clamp01(Mathf.DeltaAngle(0, clocks[i].transform.localEulerAngles.z) / Turn) : 0;
        /// <summary>Rail position for its clock: it waits until the leaf is nearly open, then goes down smoothly.</summary>
        internal static float Lower(float clock) => Mathf.SmoothStep(0, 1, (clock - .6f) / .4f);
        bool Visible(int bay) => Lost(bay) || Mathf.Max(Clock(bay * 2), Clock(bay * 2 + 1)) > .002f;

        void Loaded()
        {
            var sets = manager.hardpointSets;
            foreach (var list in stores) list.Clear();
            for (int s = Fit.FrontBay; s < sets.Length; s++)
                for (int i = 0; i < 2; i++)
                {
                    if (s >= Fit.FirstPylon)
                    {
                        var node = pylons[(s - Fit.FirstPylon) * 2 + i];
                        if (node) node.gameObject.SetActive(sets[s].mount.WeaponMount);
                        continue;
                    }
                    var at = sets[s].hardpoints[i].transform;
                    if (at) stores[s == Fit.FrontBay ? StoreBay.Front : StoreBay.Main].AddRange(at.GetComponentsInChildren<Renderer>(true));
                }
            for (int b = 0; b < StoreBay.Count; b++) Show(b, Visible(b));
        }
        void Show(int bay, bool on)
        {
            shown[bay] = on;
            var list = stores[bay];
            for (int i = 0; i < list.Count; i++) if (list[i]) list[i].forceRenderingOff = !on;
        }
        // A clock is switched on by the order to open, before it turns, and off when it is back at zero; the leaf follows in the same frame.
        bool Rest(int i) => clocks[i] && !clocks[i].enabled && laid[i] == 0;
        bool Shut(int bay) => Rest(bay * 2) && Rest(bay * 2 + 1) && Rest(StoreBay.FirstRail + bay * 2) && Rest(StoreBay.FirstRail + bay * 2 + 1);
        void LateUpdate()
        {
            if (interior) for (int b = 0; b < StoreBay.Count; b++) interior.Shut(Interior.BayFront + b, Shut(b));
            for (int i = 0; i < clocks.Length; i++)
            {
                if (!clocks[i] || !clocks[i].enabled && laid[i] == 0) continue;     // shut and at rest
                float k = Clock(i);
                if (i >= StoreBay.FirstRail) k = Lower(k);
                if (k == laid[i]) continue;
                laid[i] = k;
                if (nodes[i]) RigFrames.Set(nodes[i], rows[i], slides[i], k);
            }
            for (int b = 0; b < StoreBay.Count; b++)
            {
                if (stores[b].Count == 0) continue;
                bool on = Visible(b);
                if (on != shown[b]) Show(b, on);
            }
        }
    }
}
