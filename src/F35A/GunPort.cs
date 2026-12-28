using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace F35A
{
    /// <summary>
    /// The internal 25 mm cannon: the gun of the stock trainer pod (gunpod_25mm_trainer) without its pod, 181 rounds, muzzle
    /// at the port of the left shoulder. The mount is a set option like every other, so the AI and the ammunition count need nothing special.
    /// </summary>
    internal static class GunPort
    {
        internal const string Key = "F35A_GUN25_internal", Door = "F35A_GunDoor";
        const string DonorKey = "gunpod_25mm_trainer";
        const int Rounds = 181;
        // Aircraft axes from the hardpoint of Fit.cs (x -1.40, s 5.65, H 2.11). The barrels lie under the skin; rounds, flash and
        // tracers start 12 cm ahead of the port and 6 cm clear of the shoulder's collider, or it would stop them (BulletSim has no owner check).
        static readonly Vector3 Muzzle = new Vector3(-.04f, .19f, .55f);
        // The impulse acts on the centre line: 17 kN at the real place would yaw the aircraft off the target.
        static readonly Vector3 Recoil = new Vector3(1.40f, -.11f, 0);

        internal static void Register(Encyclopedia book, Transform library)
        {
            if (book.weaponMounts.Any(m => m && m.jsonKey == Key)) return;
            var donor = book.weaponMounts.FirstOrDefault(m => m && m.jsonKey == DonorKey);
            if (!donor || !donor.prefab || !donor.info) throw new InvalidOperationException("F-35A cannon: stock mount " + DonorKey + " is missing");
            var root = Object.Instantiate(donor.prefab, library, false);        // inactive parent: nothing wakes up
            root.name = Key;
            root.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var c in root.GetComponentsInChildren<ColorableMount>(true)) Object.DestroyImmediate(c);
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true)) Object.DestroyImmediate(r);
            foreach (var f in root.GetComponentsInChildren<MeshFilter>(true)) Object.DestroyImmediate(f);
            var gun = root.GetComponentsInChildren<Gun>(true).Single();
            gun.transform.localPosition = Vector3.zero;                         // its 0.2 degrees nose up stay
            var muzzle = Fields.Get<Transform[]>(gun, "muzzles").Single();
            muzzle.position = root.transform.TransformPoint(Muzzle);
            Fields.Get<Transform>(gun, "recoilTransform").position = root.transform.TransformPoint(Recoil);
            Fields.Set(gun, "magazineCapacity", Rounds);
            Fields.Set(gun, "magazines", 0);

            var mount = ScriptableObject.CreateInstance<WeaponMount>();
            mount.name = mount.jsonKey = Key;
            mount.prefab = root;
            mount.info = donor.info;
            mount.ammo = Rounds;                                                // Initialize finds no gun under the inactive holder
            mount.mountName = donor.info.weaponName + " (" + Rounds + " rounds)";
            mount.sortWeapons = true;
            mount.GearSafety = donor.GearSafety;
            mount.GroundSafety = donor.GroundSafety;
            Fields.Set(mount, "disabled", false);
            Fields.Set(mount, "isEventContent", false);
            mount.Initialize();
            mount.mass = mount.emptyMass + Rounds * donor.info.massPerRound;    // Initialize weighs missiles only; the gun itself is empty weight
            book.weaponMounts.Add(mount);
            Log.Info("cannon mount: " + mount.mountName + ", " + mount.mass.ToString("0") + " kg of rounds");
        }

        internal static void Install(Aircraft a, Transform door)
        {
            var clock = new GameObject("F35A_Clock_Gun").AddComponent<BayDoor>();
            clock.transform.SetParent(door.parent, false);
            // Speeds of the two gun doors of SmallFighter1: open in two frames, shut in .2 s.
            Fields.Set(clock, "hingeAngle", 90f);
            Fields.Set(clock, "openSpeed", 30f);
            Fields.Set(clock, "closeSpeed", 5f);
            var control = a.gameObject.AddComponent<GunDoor>();
            control.aircraft = a; control.clock = clock; control.leaf = door;
        }
    }

    /// <summary>Per aircraft: opens the gun port while rounds leave it and closes it .3 s after the last one.</summary>
    public sealed class GunDoor : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<Weapon, float> LastFired = AccessTools.FieldRefAccess<Weapon, float>("lastFired");
        public Aircraft aircraft;
        public BayDoor clock;
        public Transform leaf;
        WeaponManager manager;
        RigRow row;
        Gun gun;
        float laid;

        void Awake() { manager = aircraft.weaponManager; row = RigFrames.Row(GunPort.Door); }
        void OnEnable() { manager.OnWeaponsLoaded += Loaded; }
        void OnDisable() { manager.OnWeaponsLoaded -= Loaded; }
        void Start() => Loaded();
        void Loaded()
        {
            var at = manager.hardpointSets[Fit.Gun].hardpoints[0].transform;
            gun = at ? at.GetComponentInChildren<Gun>(true) : null;
        }
        void LateUpdate()
        {
            if (!clock || !leaf) return;
            if (gun && gun.enabled && Time.timeSinceLevelLoad - LastFired(gun) < .1f) clock.OpenDoor(.3f);
            if (!clock.enabled && laid == 0) return;
            float k = Mathf.Clamp01(clock.transform.localEulerAngles.z / 90f);
            if (k == laid) return;
            laid = k;
            RigFrames.Set(leaf, row, Vector3.zero, k);
        }
    }
}
