using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace B1B
{
    /// <summary>
    /// Three independent weapon bays. The doors are the rig rows B1B_Bay[ABC]_[LR], moved by native BayDoor components.
    /// BayDoor turns its own object about local Z while the rig hinges about local X, so the BayDoor sits on a hidden
    /// clock beside the leaf and BayController lays the leaf at the angle of its clock.
    /// </summary>
    internal static class StoreBay
    {
        internal const int Count = 3;
        internal static readonly string[] Codes = { "A", "B", "C" };
        internal static readonly string[] Owners = { "fuselage_F", "fuselage_F", "fuselage_R" };

        internal static Transform Find(Transform owner, string name) =>
            owner.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name) ??
            throw new KeyNotFoundException("B-1B part " + owner.name + " has no node " + name);

        /// <summary>Doors of the bays, [bay][left, right].</summary>
        internal static BayDoor[][] Install(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            // Door sound of a stock bomber, else of the donor fighter.
            var donors = new[] { "Darkreach", "FastBomber1" }.Select(k => book.aircraft.FirstOrDefault(d => d && d.jsonKey == k && d.unitPrefab))
                .Where(d => d).Select(d => d.unitPrefab).Append(a.gameObject);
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
                doors[b] = new BayDoor[2];
                for (int s = 0; s < 2; s++)
                {
                    string name = "B1B_Bay" + Codes[b] + (s == 0 ? "_L" : "_R");
                    var node = Find(parts[Owners[b]].transform, name);
                    var clock = new GameObject("B1B_Clock_Bay" + Codes[b] + (s == 0 ? "_L" : "_R")) { layer = node.gameObject.layer };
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
            }
            if (!open || !close) Debug.LogWarning("[B-1B] No stock bay door sound found.");
            return doors;
        }

        /// <summary>Door position of bay 0..2: 0 closed, 1 open, -1 bay lost. For displays and lamps.</summary>
        internal static float Openness(Aircraft a, int bay) =>
            a && a.TryGetComponent<BayController>(out var c) ? c.Openness(bay) : 0;
    }

    /// <summary>
    /// Per aircraft: lays the door leaves, hides stores behind closed doors, stows the bulkhead for a joined load, shows a pylon only with its
    /// store and takes the load of a torn-off fuselage section out of the fight.
    /// </summary>
    public sealed class BayController : MonoBehaviour
    {
        public Aircraft aircraft;
        public BayDoor[] doors;              // clocks, left and right of every bay
        public Transform[] leaves;           // rig nodes in the same order
        public UnitPart[] sections;          // carrier of every hardpoint set
        public int[] zones;                  // hardpoint set: 0..2 bay, 3 bays A and B, 4 pylons
        public Transform bulkhead;
        public Vector3 bulkheadSlide;
        public Transform[] pylons;           // two for every pylon set, in set order

        readonly List<Renderer>[] stores = { new List<Renderer>(), new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
        readonly bool[] shown = new bool[4];
        readonly List<UnitPart> gone = new List<UnitPart>();
        readonly RigRow[] rows = new RigRow[6];
        readonly float[] laid = new float[6];
        WeaponManager manager;

        void Awake()
        {
            manager = aircraft.weaponManager;
            for (int i = 0; i < rows.Length; i++) rows[i] = RigFrames.Row(leaves[i].name);
        }
        void OnEnable() { manager.OnWeaponsLoaded += Loaded; }
        void OnDisable() { manager.OnWeaponsLoaded -= Loaded; }
        void Start()
        {
            foreach (var part in sections.Distinct()) part.OnDetach += Torn;
            Loaded();
        }
        void OnDestroy()
        {
            foreach (var part in sections) if (part) part.OnDetach -= Torn;
        }

        internal float Openness(int bay)
        {
            var section = sections[bay];
            if (!section || section.IsDetached()) return -1;
            return Clock(bay * 2);
        }
        float Clock(int door) => Mathf.Clamp01(Mathf.DeltaAngle(0, doors[door].transform.localEulerAngles.z) / rows[door].full);
        bool Open(int bay) { float k = Openness(bay); return k < 0 || k > .002f; }
        bool Visible(int zone) => zone < 3 ? Open(zone) : Open(0) || Open(1);

        void Loaded()
        {
            var sets = manager.hardpointSets;
            foreach (var list in stores) list.Clear();
            int pylon = 0;
            for (int s = 0; s < sets.Length && s < zones.Length; s++)
            {
                bool loaded = sets[s].mount.WeaponMount;
                if (zones[s] == 4)
                {
                    for (int i = 0; i < 2; i++, pylon++) if (pylons[pylon]) pylons[pylon].gameObject.SetActive(loaded);
                    continue;
                }
                if (zones[s] == 3) bulkhead.localPosition = loaded ? bulkheadSlide : Vector3.zero;
                foreach (var h in sets[s].hardpoints)
                    if (h.transform) stores[zones[s]].AddRange(h.transform.GetComponentsInChildren<Renderer>(true));
            }
            for (int z = 0; z < 4; z++) Show(z, Visible(z));
        }
        void Show(int zone, bool on)
        {
            shown[zone] = on;
            var list = stores[zone];
            for (int i = 0; i < list.Count; i++) if (list[i]) list[i].forceRenderingOff = !on;
        }
        void LateUpdate()
        {
            for (int i = 0; i < doors.Length; i++)
            {
                if (!doors[i] || !doors[i].enabled && laid[i] == 0) continue;       // shut and at rest
                float k = Clock(i);
                if (k == laid[i]) continue;
                laid[i] = k;
                RigFrames.Set(leaves[i], rows[i], Vector3.zero, k);
            }
            for (int z = 0; z < 4; z++)
            {
                if (stores[z].Count == 0) continue;
                bool on = Visible(z);
                if (on != shown[z]) Show(z, on);
            }
        }

        // Stores weigh on the hub so that a load never moves the centre of gravity. When their section leaves, their
        // mass goes with it and nothing in it can be fired, counted or rearmed any more.
        void Torn(UnitPart section)
        {
            if (gone.Contains(section) || !Game035.Broke(section)) return;
            gone.Add(section);
            var sets = manager.hardpointSets;
            for (int s = 0; s < sets.Length && s < sections.Length; s++)
            {
                if (sections[s] != section) continue;
                var mount = sets[s].mount.WeaponMount;
                foreach (var h in sets[s].hardpoints)
                {
                    float mass = mount ? mount.emptyMass : 0, drag = mount ? mount.emptyDrag : 0, rcs = mount ? mount.emptyRCS : 0;
                    if (h.transform)
                        foreach (var w in h.transform.GetComponentsInChildren<MountedMissile>(true))
                        {
                            w.Rearmable = false;
                            if (w.GetAmmoTotal() == 0) continue;
                            mass += w.info.massPerRound; drag += mount.GetDragPerRound(); rcs += mount.GetRCSPerRound();
                            w.ammo = 0;
                            Fields.Set(w, "fired", true);
                        }
                    h.ModifyMass(-mass); h.ModifyDrag(-drag); h.ModifyRCS(-rcs);
                    h.part = section;                               // detached: no launch, no new mount
                    h.ModifyMass(mass);
                }
            }
            foreach (var station in aircraft.weaponStations) station.AccountAmmo();
            manager.InvokeOnStationFired();
        }
    }
}
