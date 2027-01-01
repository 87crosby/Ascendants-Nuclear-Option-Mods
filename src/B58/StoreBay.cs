using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace B58
{
    /// <summary>
    /// The two weapon bays of the hub. The leaves are the rig rows B58_Bay[AB]_[LR], moved by native BayDoor components: a BayDoor turns its own object
    /// about local Z while the rig hinges about local X, so it sits on a hidden clock beside the leaf and BayController lays the leaf at the angle of its clock.
    /// Timing: a leaf is open 1 / OpenSpeed = .38 s after the press, the packer lets the first round go after .45 s (delay in PayloadCatalog.g.cs), and DoorHold
    /// below keeps it on its rack for as long as a door of its bay is not fully open.
    /// </summary>
    internal static class StoreBay
    {
        internal const int Count = 2;
        internal const float OpenSpeed = 2.6f, CloseSpeed = 1.4f;
        /// <summary>Seconds the doors stay open after the last release.</summary>
        internal const float DoorTime = 2f;
        internal static readonly string[] Codes = { "A", "B" };

        /// <summary>Doors of the bays, [bay][left, right].</summary>
        internal static BayDoor[][] Install(Encyclopedia book, Aircraft a)
        {
            // Door sound of a stock bomber, else of the donor fighter.
            var donors = new[] { "Darkreach", "FastBomber1" }.Select(k => book.aircraft.FirstOrDefault(d => d && d.jsonKey == k && d.unitPrefab))
                .Where(d => d).Select(d => d.unitPrefab).Append(a.gameObject);
            AudioClip open = null, close = null;
            AudioSource voice = null;
            foreach (var d in donors.SelectMany(g => g.GetComponentsInChildren<BayDoor>(true)))
            {
                if (!open) open = Fields.Get<AudioClip>(d, "openStartSound");
                if (!close) close = Fields.Get<AudioClip>(d, "closeStartSound");
                if (!voice) voice = Fields.Get<AudioSource>(d, "doorAudioSource");
                if (open && close && voice) break;
            }
            if (!open || !close) Log.Warn("no stock bay door sound found: the doors are silent");

            var doors = new BayDoor[Count][];
            for (int b = 0; b < Count; b++)
            {
                doors[b] = new BayDoor[2];
                for (int s = 0; s < 2; s++)
                {
                    string name = Leaf(b, s);
                    var leaf = Rigging.Node(name);
                    var clock = new GameObject("B58_Clock_Bay" + Codes[b] + (s == 0 ? "_L" : "_R")) { layer = leaf.gameObject.layer };
                    clock.transform.SetParent(leaf.parent, false);
                    var door = clock.AddComponent<BayDoor>();
                    Fields.Set(door, "hingeAngle", RigFrames.Row(name).full);
                    Fields.Set(door, "openSpeed", OpenSpeed);
                    Fields.Set(door, "closeSpeed", CloseSpeed);
                    if (s == 0 && open && close)
                    {
                        var source = clock.AddComponent<AudioSource>();
                        source.playOnAwake = false; source.spatialBlend = 1f;
                        source.volume = voice ? voice.volume : .7f;
                        source.minDistance = voice ? voice.minDistance : 8f; source.maxDistance = voice ? voice.maxDistance : 180f;
                        source.rolloffMode = voice ? voice.rolloffMode : AudioRolloffMode.Logarithmic;
                        source.outputAudioMixerGroup = voice ? voice.outputAudioMixerGroup : null;
                        Fields.Set(door, "doorAudioSource", source);
                        Fields.Set(door, "openStartSound", open);
                        Fields.Set(door, "closeStartSound", close);
                    }
                    doors[b][s] = door;
                }
            }
            var control = a.gameObject.AddComponent<BayController>();
            control.aircraft = a;
            control.doors = doors.SelectMany(d => d).ToArray();
            control.leaves = Enumerable.Range(0, Count * 2).Select(i => Rigging.Node(Leaf(i / 2, i % 2))).ToArray();
            control.bulkhead = Rigging.Node("B58_Bulkhead");
            control.bulkheadSlide = RigFrames.Slide(a.transform, control.bulkhead, "B58_Bulkhead");
            return doors;
        }
        static string Leaf(int bay, int side) => "B58_Bay" + Codes[bay] + (side == 0 ? "_L" : "_R");

        /// <summary>Door position of bay 0 (A) or 1 (B): 0 shut, 1 open. For the inside of the bays, displays and lamps.</summary>
        internal static float Openness(Aircraft a, int bay) =>
            a && a.TryGetComponent<BayController>(out var c) ? c.Openness(bay) : 0f;
    }

    /// <summary>
    /// Per aircraft: lays the door leaves, draws the stores of a bay only while its doors are not shut, and parks the panel between the bays in front
    /// while a long store hangs in both. Runs after BayDoor (FixedUpdate) and also follows BayDoor.SetOpenInstant of the hangar menu.
    /// </summary>
    public sealed class BayController : MonoBehaviour
    {
        public Aircraft aircraft;
        public BayDoor[] doors;              // clocks: A left, A right, B left, B right
        public Transform[] leaves;           // rig nodes in the same order
        public Transform bulkhead;
        public Vector3 bulkheadSlide;

        readonly List<Renderer>[] stores = { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };        // sets Bay A, Bay B, long
        readonly bool[] shown = new bool[3];
        readonly RigRow[] rows = new RigRow[4];
        readonly float[] laid = new float[4];
        WeaponManager manager;

        void Awake()
        {
            manager = aircraft.weaponManager;
            for (int i = 0; i < rows.Length; i++) rows[i] = RigFrames.Row(leaves[i].name);
        }
        void OnEnable() => manager.OnWeaponsLoaded += Loaded;
        void OnDisable() { if (manager) manager.OnWeaponsLoaded -= Loaded; }
        void Start() => Loaded();

        internal float Openness(int bay) => Mathf.Max(Clock(bay * 2), Clock(bay * 2 + 1));
        float Clock(int door) => doors[door] ? Mathf.Clamp01(Mathf.DeltaAngle(0f, doors[door].transform.localEulerAngles.z) / rows[door].full) : 0f;
        bool Visible(int set) => set < Fit.Long ? Openness(set) > .002f : Openness(0) > .002f || Openness(1) > .002f;

        void Loaded()
        {
            var sets = manager.hardpointSets;
            for (int s = 0; s < stores.Length; s++)
            {
                stores[s].Clear();
                foreach (var h in sets[s].hardpoints)
                    if (h.transform) stores[s].AddRange(h.transform.GetComponentsInChildren<Renderer>(true));
                Show(s, Visible(s));
            }
            if (bulkhead) bulkhead.localPosition = sets[Fit.Long].mount.WeaponMount ? bulkheadSlide : Vector3.zero;
        }
        void Show(int set, bool on)
        {
            shown[set] = on;
            foreach (var r in stores[set]) if (r) r.forceRenderingOff = !on;
        }
        void LateUpdate()
        {
            for (int i = 0; i < doors.Length; i++)
            {
                float k = Clock(i);
                if (k == laid[i] || !leaves[i]) continue;
                laid[i] = k;
                RigFrames.Set(leaves[i], rows[i], Vector3.zero, k);
            }
            for (int s = 0; s < stores.Length; s++)
            {
                if (stores[s].Count == 0) continue;
                bool on = Visible(s);
                if (on != shown[s]) Show(s, on);
            }
        }
    }

    /// <summary>
    /// On every round of PayloadBuilder. The game lets a round go a fixed time after the press and never looks at the doors. Here the launch waits until that
    /// time has passed AND every door of the hardpoint is fully open, pressing them open again meanwhile; then the game's own launch runs unchanged. All
    /// releases, of the player, the AI and other clients, near and far from the camera, go through MountedMissile.RailLaunch, so there is no way round it.
    /// </summary>
    public sealed class DoorHold : MonoBehaviour
    {
        internal const float Open = .999f;
        static readonly AccessTools.FieldRef<BayDoor, float> amount = AccessTools.FieldRefAccess<BayDoor, float>("openAmount");
        static readonly AccessTools.FieldRef<Weapon, Hardpoint> place = AccessTools.FieldRefAccess<Weapon, Hardpoint>("hardpoint");
        static System.Reflection.MethodInfo launch;
        static bool pass;

        public float Delay;                  // seconds after the press; the game's own railDelay is 0 on these rounds
        MountedMissile round;
        Unit owner, target;
        float waited;

        internal static void Install(Harmony harmony)
        {
            launch = AccessTools.DeclaredMethod(typeof(MountedMissile), "RailLaunch", new[] { typeof(Unit), typeof(Unit) }) ?? throw new MissingMethodException("MountedMissile", "RailLaunch");
            harmony.Patch(launch, prefix: new HarmonyMethod(typeof(DoorHold), nameof(Hold)));
        }
        static bool Hold(MountedMissile __instance, Unit owner, Unit target, ref UniTask __result)
        {
            if (pass || !__instance.TryGetComponent<DoorHold>(out var hold)) return true;
            hold.round = __instance; hold.owner = owner; hold.target = target; hold.waited = 0f;
            hold.enabled = true;
            __result = UniTask.CompletedTask;
            return false;
        }
        void OnDisable() { enabled = false; owner = target = null; }

        void Update()
        {
            if (!owner || round.ammo > 0) { enabled = false; return; }         // the bomber is gone, or the rack was filled again meanwhile
            waited += Time.deltaTime;
            var h = place(round);
            bool open = true;
            if (h != null && h.bayDoors != null)
            {
                foreach (var d in h.bayDoors) if (d && d.gameObject.activeInHierarchy && amount(d) < Open) open = false;
                if (!open || waited >= Delay) h.SpringOpenBayDoors();           // held open while it waits, and for the way out
            }
            if (!open || waited < Delay) return;
            Unit by = owner, at = target;
            enabled = false;
            pass = true;
            try { ((UniTask)launch.Invoke(round, new object[] { by, at })).Forget(); }
            finally { pass = false; }
        }
    }
}
