using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace F35A
{
    /// <summary>
    /// Two weapon bays, left and right, each with an inner and an outer door: rig rows F35A_Bay_[LR]_[In|Out], moved by
    /// native BayDoor components. BayDoor turns its own object about local Z while the rig hinges about local X, so the
    /// BayDoor sits on a hidden clock beside the leaf and BayController lays the leaf at the angle of its clock.
    /// A third clock lowers the missile rail. Only the air-to-air hardpoint lists it, so a bomb leaves past a stowed rail.
    /// </summary>
    internal static class StoreBay
    {
        internal const int Count = 2;
        internal static readonly string[] Codes = { "L", "R" };
        internal static readonly string[] Owners = { "bay_L", "bay_R" };
        internal static readonly string[] Leaves = { "_In", "_Out" };
        internal static string Leaf(int bay, int leaf) => "F35A_Bay_" + Codes[bay] + Leaves[leaf];

        internal static Transform Find(Transform owner, string name) =>
            owner.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name) ??
            throw new KeyNotFoundException("F-35A part " + owner.name + " has no node " + name);

        /// <summary>Clocks of the bays, [left, right][inner, outer, rail].</summary>
        internal static BayDoor[][] Install(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            // Door sound of the donor itself, else of another stock jet with an internal bay.
            var donors = new[] { a.gameObject }.Concat(book.aircraft.Where(d => d && d.unitPrefab && (d.jsonKey == "SmallFighter1" || d.jsonKey == "Fighter1")).Select(d => d.unitPrefab));
            AudioClip open = null, close = null; AudioSource voice = null;
            foreach (var d in donors.SelectMany(g => g.GetComponentsInChildren<BayDoor>(true)))
            {
                if (!open) open = Fields.Get<AudioClip>(d, "openStartSound");
                if (!close) close = Fields.Get<AudioClip>(d, "closeStartSound");
                if (!voice) voice = Fields.Get<AudioSource>(d, "doorAudioSource");
                if (open && close && voice) break;
            }
            float volume = voice ? voice.volume : .7f, near = voice ? voice.minDistance : 8, far = voice ? voice.maxDistance : 180;
            var rolloff = voice ? voice.rolloffMode : AudioRolloffMode.Logarithmic;
            var mixer = voice ? voice.outputAudioMixerGroup : null;
            foreach (var old in a.GetComponentsInChildren<BayDoor>(true)) UnityEngine.Object.DestroyImmediate(old);

            var doors = new BayDoor[Count][];
            for (int b = 0; b < Count; b++)
            {
                doors[b] = new BayDoor[3];
                for (int s = 0; s < 2; s++)
                {
                    string name = Leaf(b, s);
                    var node = Find(parts[Owners[b]].transform, name);
                    var clock = new GameObject("F35A_Clock_Bay_" + Codes[b] + Leaves[s]) { layer = node.gameObject.layer };
                    clock.transform.SetParent(node.parent, false);
                    var door = clock.AddComponent<BayDoor>();
                    Fields.Set(door, "hingeAngle", RigFrames.Row(name).full);
                    Fields.Set(door, "openSpeed", 2.6f);
                    Fields.Set(door, "closeSpeed", 1.4f);
                    if (s == 0 && open && close)
                    {
                        var source = clock.AddComponent<AudioSource>();
                        source.playOnAwake = false; source.spatialBlend = 1; source.volume = volume;
                        source.minDistance = near; source.maxDistance = far; source.rolloffMode = rolloff; source.outputAudioMixerGroup = mixer;
                        Fields.Set(door, "doorAudioSource", source);
                        Fields.Set(door, "openStartSound", open);
                        Fields.Set(door, "closeStartSound", close);
                    }
                    doors[b][s] = door;
                }
                var launcher = new GameObject("F35A_Clock_Rail_" + Codes[b]).AddComponent<BayDoor>();
                launcher.transform.SetParent(doors[b][0].transform.parent, false);
                Fields.Set(launcher, "hingeAngle", BayController.RailTurn);
                Fields.Set(launcher, "openSpeed", 2f);
                Fields.Set(launcher, "closeSpeed", 2.5f);
                doors[b][2] = launcher;
            }
            if (!open || !close) Log.Warn("no stock bay door sound found");
            return doors;
        }

        /// <summary>Door position of bay 0 left, 1 right: 0 closed, 1 open, -1 bay lost. For displays and lamps.</summary>
        internal static float Openness(Aircraft a, int bay) =>
            a && a.TryGetComponent<BayController>(out var c) ? c.Openness(bay) : 0;
    }

    /// <summary>
    /// Per aircraft: lays the door leaves and the missile rail of each bay, hides stores behind closed doors and shows a
    /// pylon only with its store. Every hardpoint names its real carrier, so the game itself drops the stores of a lost part.
    /// </summary>
    public sealed class BayController : MonoBehaviour
    {
        public Aircraft aircraft;
        internal const float RailTurn = 90;
        public BayDoor[] doors;              // clocks: left inner, left outer, right inner, right outer
        public BayDoor[] launchers;          // clocks of the rails: left, right
        public Transform[] leaves;           // rig nodes in the same order
        public UnitPart[] sections;          // bay_L, bay_R
        public Transform[] rails;            // F35A_Rail_L, F35A_Rail_R
        public Vector3[] railSlides;
        public Transform[] pylons;           // left, right of the sets Fit.FirstPylon and up, in set order

        readonly List<Renderer>[] stores = { new List<Renderer>(), new List<Renderer>() };
        readonly bool[] shown = new bool[2];
        readonly RigRow[] rows = new RigRow[4], railRows = new RigRow[2];
        readonly float[] laid = new float[4], lowered = new float[2];
        WeaponManager manager;
        Interior interior;

        void Awake()
        {
            interior = aircraft.GetComponent<Interior>();
            manager = aircraft.weaponManager;
            for (int i = 0; i < rows.Length; i++) rows[i] = RigFrames.Row(leaves[i].name);
            for (int i = 0; i < railRows.Length; i++) railRows[i] = RigFrames.Row(rails[i].name);
        }
        void OnEnable() { manager.OnWeaponsLoaded += Loaded; }
        void OnDisable() { manager.OnWeaponsLoaded -= Loaded; }
        void Start() => Loaded();

        internal float Openness(int bay)
        {
            var section = sections[bay];
            if (!section || section.IsDetached()) return -1;
            return Mathf.Max(Clock(bay * 2), Clock(bay * 2 + 1));
        }
        float Clock(int door) => Turned(doors[door], rows[door].full);
        static float Turned(BayDoor clock, float full) => Mathf.Clamp01(Mathf.DeltaAngle(0, clock.transform.localEulerAngles.z) / full);
        /// <summary>Rail position for its clock: it waits until the inner leaf is nearly open, then goes down smoothly.</summary>
        internal static float Lower(float clock) => Mathf.SmoothStep(0, 1, (clock - .6f) / .4f);
        bool Visible(int bay) { float k = Openness(bay); return k < 0 || k > .002f; }

        void Loaded()
        {
            var sets = manager.hardpointSets;
            foreach (var list in stores) list.Clear();
            for (int s = 0; s < sets.Length; s++)
            {
                if (s >= Fit.FirstPylon)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        var node = pylons[(s - Fit.FirstPylon) * 2 + i];
                        if (node) node.gameObject.SetActive(sets[s].mount.WeaponMount);
                    }
                }
                else if (s >= Fit.FirstBay)
                    for (int i = 0; i < 2; i++)
                    {
                        var at = sets[s].hardpoints[i].transform;
                        if (at) stores[i].AddRange(at.GetComponentsInChildren<Renderer>(true));
                    }
            }
            for (int b = 0; b < 2; b++) Show(b, Visible(b));
        }
        void Show(int bay, bool on)
        {
            shown[bay] = on;
            var list = stores[bay];
            for (int i = 0; i < list.Count; i++) if (list[i]) list[i].forceRenderingOff = !on;
        }
        // A clock is switched on by the order to open, before it turns, and off when it is back at zero; the leaf follows in the same frame.
        bool Rest(int door) => doors[door] && !doors[door].enabled && laid[door] == 0;
        bool Shut(int bay) => Rest(bay * 2) && Rest(bay * 2 + 1) && launchers[bay] && !launchers[bay].enabled && lowered[bay] == 0;
        void LateUpdate()
        {
            if (interior) for (int b = 0; b < 2; b++) interior.Shut(Interior.BayLeft + b, Shut(b));
            for (int i = 0; i < doors.Length; i++)
            {
                if (!doors[i] || !doors[i].enabled && laid[i] == 0) continue;       // shut and at rest
                float k = Clock(i);
                if (k == laid[i]) continue;
                laid[i] = k;
                if (leaves[i]) RigFrames.Set(leaves[i], rows[i], Vector3.zero, k);
            }
            for (int b = 0; b < 2; b++)
            {
                if (!rails[b] || !launchers[b] || !launchers[b].enabled && lowered[b] == 0) continue;
                float k = Lower(Turned(launchers[b], RailTurn));
                if (k == lowered[b]) continue;
                lowered[b] = k;
                RigFrames.Set(rails[b], railRows[b], railSlides[b], k);
            }
            for (int b = 0; b < 2; b++)
            {
                if (stores[b].Count == 0) continue;
                bool on = Visible(b);
                if (on != shown[b]) Show(b, on);
            }
        }
    }
}
