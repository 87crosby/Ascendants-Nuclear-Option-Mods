// HC74Drones: Q-4D Hammerhead drones (game 0.35, unit UCAV1) released from the cargo bay over the rear ramp, as the Mercator does from its belly.
//
// The two mounts are copies of the game's own UCAV1_internal_A2A / UCAV1_internal_A2G, made in memory after Blueprinter has applied its operations (nothing of the
// game is shipped). Changes on the copy: the drone lies on the floor, slides aft instead of down, and the bay that is furthest aft goes first.
// They are offered in the four pallet bays (sets 6-9), one drone per bay.
//
// Release (this peer simulates the aircraft): native MountedUnit.Fire (ammunition, network) -> rear pair opens in the extraction pose -> the drone slides to a point
// clear of the lip -> native MountedUnit.RailLaunch with no rail left spawns the drone and unlocks its controls. On every other peer the native slide runs with a
// delay for the doors and the rail length of the bay.
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using HC74Runtime.Logic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HC74Runtime
{
    /// <summary>The two drone mounts and the preset loads that use them.</summary>
    internal static class HC74DroneMounts
    {
        internal const string KeyA2A = "HC74_UCAV1_A2A", KeyA2G = "HC74_UCAV1_A2G";
        const float Down = -0.55f;          // the game's holder keeps the drone 0.61 m over its origin (spawnOffset 1.25 m); here the belly is 6 cm over the floor
        static readonly int[] Sets = { HC74Names.SetPalletB1, HC74Names.SetPalletB2, HC74Names.SetPalletB3, HC74Names.SetPalletB4 };
        static bool done;

        internal static bool IsDrone(WeaponMount m) => m != null && (m.jsonKey == KeyA2A || m.jsonKey == KeyA2G);

        internal static void Install(Harmony harmony)
        {
            var ops = AccessTools.Method(AccessTools.TypeByName("Blueprinter.PatchRunner"), "ApplyAllOps");
            // after Fix035 (Priority.First), before Armory (normal)
            if (ops != null) harmony.Patch(ops, postfix: new HarmonyMethod(typeof(HC74DroneMounts), nameof(AfterOps)) { priority = Priority.High });
        }

        static void AfterOps(Encyclopedia __0)
        {
            if (done) return;
            done = true;
            try { Build(__0); }
            catch (Exception e) { HC74Log.WarnOnce("drones:build", "drones are not offered: " + e); }
        }

        static void Build(Encyclopedia book)
        {
            AircraftDefinition def = null;
            foreach (var d in book.aircraft) if (d != null && d.jsonKey == HC74Names.DefinitionKey) def = d;
            if (def == null) return;
            var holder = new GameObject("HC74_DroneTemplates");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            var a2a = Copy(book, "UCAV1_internal_A2A", KeyA2A, holder.transform);
            var a2g = Copy(book, "UCAV1_internal_A2G", KeyA2G, holder.transform);
            var sets = def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            foreach (int i in Sets) { sets[i].weaponOptions.Add(a2a); sets[i].weaponOptions.Add(a2g); sets[i].name = HC74Names.SetNames[i]; }
            Preset(def, sets.Length, "Drone carrier (4 x Q-4D A2A)", a2a, a2a, a2a, a2a);
            Preset(def, sets.Length, "Drone carrier (4 x Q-4D A2G)", a2g, a2g, a2g, a2g);
            HC74Log.Info("Q-4D drones: 2 mounts in " + Sets.Length + " cargo bays, 2 preset loads");
        }

        static WeaponMount Copy(Encyclopedia book, string from, string key, Transform holder)
        {
            if (!Encyclopedia.WeaponLookup.TryGetValue(from, out var native) || !native.prefab) throw new InvalidOperationException(from + " is not in the game");
            var prefab = Object.Instantiate(native.prefab, holder, false);
            prefab.name = key;
            prefab.SetActive(true);
            prefab.transform.localPosition = new Vector3(0f, Down, 0f);
            var unit = prefab.GetComponent<MountedUnit>();
            HC74Drones.Set(unit, "railDirection", MountedUnit.RailDirection.Backward);
            HC74Drones.Set(unit, "angle", Vector3.zero);
            var m = Object.Instantiate(native);
            m.name = m.jsonKey = key;
            m.prefab = prefab;
            m.sortWeapons = false;          // order by Weapon.priority, see HC74Drones.OnAttached
            m.mass = unit.definition.mass;
            Encyclopedia.WeaponLookup.Add(key, m);
            book.weaponMounts.Add(m);
            ((INetworkDefinition)m).LookupIndex = book.IndexLookup.Count;
            book.IndexLookup.Add(m);
            return m;
        }

        static void Preset(AircraftDefinition def, int sets, string name, params WeaponMount[] bays)
        {
            var mounts = new List<NuclearOption.SavedMission.Loadout.Mount>();
            for (int i = 0; i < sets; i++) mounts.Add(NuclearOption.SavedMission.Loadout.Mount.Empty);
            for (int i = 0; i < bays.Length; i++) mounts[Sets[i]] = NuclearOption.SavedMission.Loadout.Mount.FromWeaponMountSafe(bays[i]);
            var load = new NuclearOption.SavedMission.Loadout(mounts);
            load.DebugCopyRuntimeToInspector();
            var p = def.aircraftParameters;
            var list = new List<StandardLoadout>(p.StandardLoadouts ?? Array.Empty<StandardLoadout>());
            // same fuel as the first cargo preset
            list.Add(new StandardLoadout { Name = name, loadout = load, FuelRatio = list.Count > 0 ? list[0].FuelRatio : 0.6f, disabled = false });
            p.StandardLoadouts = list.ToArray();
        }
    }

    public sealed class HC74Drones : HC74Feature
    {
        internal static readonly AccessTools.FieldRef<MountedUnit, bool> Fired = HC74Reflect.Field<MountedUnit, bool>("fired");
        static readonly AccessTools.FieldRef<MountedUnit, bool> Lost = HC74Reflect.Field<MountedUnit, bool>("detached");
        static readonly AccessTools.FieldRef<MountedUnit, float> RailSpeed = HC74Reflect.Field<MountedUnit, float>("railSpeed");
        static readonly AccessTools.FieldRef<MountedUnit, float> RailLength = HC74Reflect.Field<MountedUnit, float>("railLength");
        static readonly AccessTools.FieldRef<MountedUnit, float> RailDelay = HC74Reflect.Field<MountedUnit, float>("railDelay");
        static readonly Func<MountedUnit, Unit, Unit, UniTask> RailLaunch = AccessTools.MethodDelegate<Func<MountedUnit, Unit, Unit, UniTask>>(AccessTools.Method(typeof(MountedUnit), "RailLaunch"));

        sealed class Item { public MountedUnit Drone; public WeaponStation Station; public Unit Target; public object Token; public float Wait, Speed; public bool Moving; }

        readonly List<Item> items = new List<Item>();
        /// <summary>Drones released by this aircraft (test runs).</summary>
        public int Released { get; private set; }
        /// <summary>The one drone whose native launch runs right now (its prefix lets it pass).</summary>
        static MountedUnit passing;

        public HC74Drones(HC74AircraftController owner) : base(owner, "Drones") { }
        public override bool Enabled => owner.Mode == HC74SimMode.Local;
        public bool AnyInHold => items.Count > 0;

        internal static void Set(object o, string field, object value) => AccessTools.Field(o.GetType(), field).SetValue(o, value);

        static WeaponMount MountOf(Weapon w) => w != null && HC74RapidDragon.WeaponMountOf != null ? HC74RapidDragon.WeaponMountOf(w) : null;
        internal static bool IsDrone(Weapon w) => w is MountedUnit && HC74DroneMounts.IsDrone(MountOf(w));

        /// <summary>A drone was put into a bay: the bay furthest aft fires first, and the rail reaches from here to the clear point behind the lip.</summary>
        internal static void OnAttached(MountedUnit d, Aircraft a)
        {
            float z = a.transform.InverseTransformPoint(d.transform.position).z;
            d.priority = HC74DroneLogic.Priority(z);
            RailLength(d) = HC74DroneLogic.RailLength(z);
            RailSpeed(d) = HC74DroneLogic.MaxSpeed;
            RailDelay(d) = HC74DroneLogic.RemoteDoorDelay;
        }

        /// <summary>Something that is still loaded lies between this store and the ramp, and one of the two is a drone. Null = the way is free.</summary>
        internal static string Blocked(Aircraft a, Weapon next)
        {
            if (next == null) return null;
            var root = a.transform; bool drone = IsDrone(next);
            float z = root.InverseTransformPoint(next.transform.position).z;
            foreach (var st in a.weaponStations)
                foreach (var w in st.Weapons)
                {
                    if (w == null || w == next || w.GetAmmoLoaded() < 1 || !(w is MountedUnit || w is MountedMissile) || !(drone || IsDrone(w))) continue;
                    if (HC74DroneLogic.InTheWay(z, root.InverseTransformPoint(w.transform.position).z)) return "Release the load behind it first: " + (w.info != null ? w.info.weaponName : w.name);
                }
            return null;
        }

        /// <summary>Prefix of the native launch. False = this feature moves the drone.</summary>
        internal static bool LetNativeRun(MountedUnit d, Unit owner, Unit target)
        {
            if (d == passing || !IsDrone(d) || !(owner is Aircraft a)) return true;
            var me = HC74AircraftController.Get(a)?.Drones;
            if (me == null || !me.Enabled || me.Failed) return true;
            me.Add(d, target);
            return false;
        }

        void Add(MountedUnit d, Unit target)
        {
            var it = new Item { Drone = d, Target = target };
            foreach (var s in Aircraft.weaponStations) if (s.Weapons.Contains(d)) it.Station = s;
            if (owner.Doors != null && owner.Doors.Enabled)
            {
                it.Token = owner.Doors.AcquireKeepOpen(HC74Door.RearRamp, HC74KeepOpenReason.PalletRail);
                owner.RampPose?.RequestAirExtraction(it.Token);
            }
            items.Add(it);
            HC74Log.Verbose($"{owner.DisplayName}: drone pressed, {items.Count} in the hold on the way out");
        }

        protected override void FrameStep(float dt)
        {
            if (items.Count == 0) return;
            var doors = owner.Doors;
            bool latched = doors != null && doors.Enabled && doors.LandingLatched;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                var it = items[i]; var d = it.Drone;
                if (d == null || Lost(d) || !d.gameObject.activeSelf || Aircraft == null || Aircraft.disabled) { Drop(i); continue; }
                if (!it.Moving)
                {
                    it.Wait += dt;
                    if (latched || it.Wait > HC74DroneLogic.GiveUpAfter) { Restore(it, latched ? "the ramp is closed for the landing" : "the ramp did not open"); Drop(i); continue; }
                    if (!DoorsReady(it)) continue;
                    it.Moving = true;
                }
                it.Speed = HC74DroneLogic.NextSpeed(it.Speed, dt);
                var t = d.transform; var root = Aircraft.transform;
                t.position -= it.Speed * dt * root.forward;
                if (root.InverseTransformPoint(t.position).z > HC74DroneLogic.ReleaseZ) continue;
                RailSpeed(d) = it.Speed; RailLength(d) = 0f; RailDelay(d) = 0f;
                Drop(i);
                passing = d;
                try { RailLaunch(d, Aircraft, it.Target).Forget(); }
                finally { passing = null; }
                Released++;
                HC74Log.Verbose($"{owner.DisplayName}: drone {Released} left over the ramp at {it.Speed:0.0} m/s");
            }
        }

        bool DoorsReady(Item it)
        {
            var d = owner.Doors;
            if (d == null || !d.Enabled) return it.Wait >= HC74DroneLogic.RemoteDoorDelay;
            if (d.Hatch != null && HC74DoorNative.Get(HC74DoorNative.OpenAmount, d.Hatch) < 0.98f) return false;
            return d.IsOpenForRelease(HC74Door.RearRamp) && (owner.RampPose == null || !owner.RampPose.Enabled || owner.RampPose.LastKind == HC74RampPoseKind.AirExtraction);
        }

        /// <summary>The drone has not moved yet: it is loaded again (its weight never left the bay).</summary>
        void Restore(Item it, string why)
        {
            Fired(it.Drone) = false; it.Drone.ammo = 1;
            if (it.Station != null) HC74RapidDragon.Reindex(it.Station);
            owner.Toast("Drone stays aboard: " + why);
        }

        void Drop(int i)
        {
            var token = items[i].Token;
            items.RemoveAt(i);
            if (token == null) return;
            owner.RampPose?.ReleasePose(token);
            owner.Doors?.ReleaseKeepOpen(token);
        }

        protected override void RestoreNative() { for (int i = items.Count - 1; i >= 0; i--) Drop(i); }
    }

    [HarmonyPatch(typeof(MountedUnit), nameof(MountedUnit.AttachToHardpoint))]
    static class HC74Patch_DroneAttach
    {
        static void Postfix(MountedUnit __instance, Aircraft aircraft)
        {
            try { if (aircraft != null && HC74Drones.IsDrone(__instance)) HC74Drones.OnAttached(__instance, aircraft); }
            catch (Exception e) { HC74Log.WarnOnce("drones:attach", "drone set-up failed: " + e); }
        }
    }

    [HarmonyPatch(typeof(MountedUnit), "RailLaunch")]
    static class HC74Patch_DroneLaunch
    {
        static bool Prefix(MountedUnit __instance, Unit owner, Unit target, ref UniTask __result, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            try { if (HC74Drones.LetNativeRun(__instance, owner, target)) return true; __result = default; return false; }
            catch (Exception e) { HC74Log.WarnOnce("drones:launch", "drone release failed, the native one runs: " + e); return true; }
        }
    }
}
