using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace YF23
{
    /// <summary>
    /// The internal 20 mm cannon: the native internal gun (gun_20mm_internal), 480 rounds, muzzle at the port of the right
    /// shoulder. The mount is a set option like every other, so the AI and the ammunition count need nothing special.
    /// </summary>
    internal static class GunPort
    {
        internal const string Key = "YF23_GUN20_internal", Door = "YF23_GunDoor";
        const string DonorKey = "gun_20mm_internal";
        const int Rounds = 480;
        /// <summary>Hardpoint, aircraft axes: the barrels of the art at x .70, h .44, s 5.55 (shape.GUN).</summary>
        internal static readonly Vector3 Station = new Vector3(.70f, .44f, Rig.Datum - 5.55f);
        // From the hardpoint. Rounds and tracers start at s 4.93, h .74: ahead of the port and 7 cm above every collider hull on
        // their way (tops out at h .67 at x .70), or those would stop them (BulletSim has no owner check).
        static readonly Vector3 Muzzle = new Vector3(0, .30f, .62f);
        // Flash and smoke sit in the port itself, from the muzzle.
        static readonly Vector3 Flash = new Vector3(0, -.09f, -.33f);
        // The impulse acts on the centre line: at the real place it would yaw the aircraft off the target.
        static readonly Vector3 Recoil = new Vector3(-.70f, -.44f, 0);

        internal static void Register(Encyclopedia book, Transform library)
        {
            if (book.weaponMounts.Any(m => m && m.jsonKey == Key)) return;
            var donor = book.weaponMounts.FirstOrDefault(m => m && m.jsonKey == DonorKey);
            if (!donor || !donor.prefab || !donor.info) throw new InvalidOperationException("YF-23 cannon: stock mount " + DonorKey + " is missing");
            var root = Object.Instantiate(donor.prefab, library, false);        // inactive parent: nothing wakes up
            root.name = Key;
            root.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var c in root.GetComponentsInChildren<ColorableMount>(true)) Object.DestroyImmediate(c);
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true)) Object.DestroyImmediate(r);
            foreach (var f in root.GetComponentsInChildren<MeshFilter>(true)) Object.DestroyImmediate(f);
            var gun = root.GetComponentsInChildren<Gun>(true).Single();
            gun.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            var muzzle = Fields.Get<Transform[]>(gun, "muzzles").Single();
            muzzle.position = root.transform.TransformPoint(Muzzle);
            foreach (Transform effect in muzzle) effect.localPosition = Flash;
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
            var clock = new GameObject("YF23_Clock_Gun").AddComponent<BayDoor>();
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
