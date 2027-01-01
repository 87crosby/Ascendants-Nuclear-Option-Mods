// Weapons of the Q-6 and the pod loads of the bomber. A pod load is a WeaponMount with the game's MountedUnit, made from a copy of UCAV1_internal_A2G.
// Source/QA/drone_graph.py reads the literals of this file and checks every load against the clear box of a bay.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace B58
{
    internal static class DroneSets
    {
        // Place of the weapon mount of a bay; the other bay is mirrored. BayS counts from the nose, because the origin of the drone moves with its shape.
        const float BayX = .239f, BayY = -.175f, BayS = 5.28f, BayZ = DroneRig.Datum - BayS, DoorsOpen = 2f;
        internal const int BayIndexL = 41, BayIndexR = 42;

        internal const string Prefix = "B58_POD_", Donor = "UCAV1_internal_A2G";
        const float PodKg = 700f, LoadedDrag = .24f, PodDrag = .22f, Signature = .15f;       // empty pod; dragArea; radar size
        internal const float RailSpeed = 5.8f, RailLength = 2.45f, RailDelay = .35f;

        // Key, name, one mount for each bay, what the menu says. West = needs the Armory. No load with radar-homing missiles: ARAD-45 is switched off in the game,
        // and every other one is longer than the bay of 3.76 m (ARAD-116 4.44, Armory ARAD-187 3.92, ARAD-188 4.57). Fit.cs then takes the default for "Drone SEAD".
        static readonly (string key, string name, string bay, bool west, string text)[] Loads = {
            ("STRIKE", "Q-6 (Strike)", "AGM1_double_internal_inline", false, "four AGM-48 against vehicles and light defences"),
            ("GLIDE", "Q-6 (Glide bombs)", "bomb_glide1_double_inernal", false, "four PAB-80LR glide bombs against fixed targets"),
            ("ESCORT", "Q-6 (Air-to-air)", "AAM4_single_internal", false, "two AAM-36 Scimitar against aircraft"),
            ("STANDOFF", "Q-6 (Stand-off)", "ARMORY_WEST_RUSTY_DAGGER_bay_internal", true, "two ALM-C180 stand-off missiles"),
        };
        /// <summary>Load of the presets, and what it falls back to.</summary>
        internal const string Default = Prefix + "STRIKE";

        static readonly List<WeaponMount> pods = new List<WeaponMount>();
        static readonly HashSet<WeaponInfo> infos = new HashSet<WeaponInfo>();
        /// <summary>The loads for hardpoint set 4 of the bomber. Empty when there is no drone; the Armory loads come with Armory().</summary>
        internal static List<WeaponMount> PodMounts() => new List<WeaponMount>(pods);
        internal static bool IsPod(WeaponInfo info) => info && infos.Contains(info);
        /// <summary>The load with air-to-air missiles; every other one is for targets on the ground.</summary>
        internal static bool AgainstAircraft(WeaponInfo info) => info && info.name == Prefix + "ESCORT";

        /// <summary>One hardpoint set with a place in each bay.</summary>
        internal static void Bays(Aircraft a, NodeSet rig)
        {
            var options = AccessTools.Field(typeof(Hardpoint), "pylonOptions") ?? throw new MissingFieldException("Hardpoint", "pylonOptions");
            var part = a.GetComponent<UnitPart>();
            Hardpoint Bay(string side, int sign, int index)
            {
                var t = new GameObject("Q6_Bay_" + side) { layer = a.gameObject.layer }.transform;
                t.SetParent(a.transform, false);
                t.localPosition = new Vector3(sign * BayX, BayY, BayZ);
                var h = new Hardpoint { transform = t, part = part, HardpointIndex = index, doorOpenDuration = DoorsOpen,
                    bayDoors = new[] { rig.Node("BayDoor_" + side + "1").GetComponent<BayDoor>(), rig.Node("BayDoor_" + side + "2").GetComponent<BayDoor>() },
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
                options.SetValue(h, Array.CreateInstance(options.FieldType.GetElementType(), 0));
                return h;
            }
            a.weaponManager.hardpointSets = new[] { new HardpointSet { name = "Weapon bays", SymmetryName = "Weapon bays", weaponOptions = new List<WeaponMount> { null },
                precludingHardpointSets = new List<byte>(), hardpoints = new List<Hardpoint> { Bay("L", -1, BayIndexL), Bay("R", 1, BayIndexR) } } };
        }

        /// <summary>Stock loads. After DroneUnit.Register and before Fit.Configure.</summary>
        internal static void Register(Encyclopedia book, GameObject holder) => Build(book, holder, false);
        /// <summary>Loads with Armory weapons, once those are on the list.</summary>
        internal static void Armory(Encyclopedia book, GameObject holder) { if (PayloadBuilder.HasArmory(book)) Build(book, holder, true); }

        static void Build(Encyclopedia book, GameObject holder, bool west)
        {
            if (!DroneUnit.Ready) return;
            var stock = Find(book, Donor);
            if (!stock || !stock.prefab || !stock.info || !stock.prefab.GetComponentInChildren<MountedUnit>(true)) { Log.Error("no pod loads: the game has no usable " + Donor); return; }
            var set = DroneUnit.Definition.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets[0];
            int built = 0;
            foreach (var load in Loads)
            {
                if (load.west != west || Find(book, Prefix + load.key)) continue;
                var bay = Find(book, load.bay);
                if (!bay || !bay.prefab || !bay.info || !bay.IsAllowed(false)) { Log.Warn($"{load.name}: no usable weapon {load.bay}, load left out"); continue; }
                if (!set.weaponOptions.Contains(bay)) set.weaponOptions.Add(bay);
                var mount = Mount(Prefix + load.key, load.name, load.text, bay, stock, holder);
                pods.Add(mount); infos.Add(mount.info);
                book.weaponMounts.Add(mount);
                if (west)
                {
                    // The tables are complete at this point.
                    Encyclopedia.WeaponLookup[mount.jsonKey] = mount;
                    ((INetworkDefinition)mount).LookupIndex = book.IndexLookup.Count;
                    book.IndexLookup.Add(mount);
                }
                built++;
            }
            if (!west && built > 0)
                DroneUnit.Definition.aircraftParameters.DefaultPlayerLoadout = Game035.Row(new[] { set.weaponOptions.First(m => m) });
            Log.Info($"{built} pod loads with the Q-6 built" + (west ? " (Armory)." : "."));
        }
        static WeaponMount Find(Encyclopedia book, string key) => book.weaponMounts.FirstOrDefault(m => m && m.jsonKey == key);

        static WeaponMount Mount(string key, string name, string text, WeaponMount bay, WeaponMount stock, GameObject holder)
        {
            var library = holder.transform.Find("B58_PodLoads");
            if (!library) { library = new GameObject("B58_PodLoads").transform; library.SetParent(holder.transform, false); }
            float cost = DroneUnit.Value + 2f * bay.prefab.GetComponentsInChildren<MountedMissile>(true).Length * bay.info.costPerRound;

            var info = Object.Instantiate(stock.info);
            info.name = key;
            info.weaponName = info.shortName = name;
            info.description = "Q-6 Devilray jet attack drone in the belly pod: " + text + ". It fights on its own after the release.";
            info.costPerRound = cost;
            info.massPerRound = DroneFlight.CarriedKg;
            info.fireInterval = 1f;
            if (DroneModel.Drawing) info.weaponIcon = DroneModel.Drawing;

            var prefab = Object.Instantiate(stock.prefab, library, false);
            prefab.name = key;
            prefab.SetActive(true);
            prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            var unit = prefab.GetComponentInChildren<MountedUnit>(true);
            unit.info = info; unit.ammo = 1; unit.Rearmable = true;
            unit.definition = DroneUnit.Definition;
            Fields.Set(unit, "railDirection", MountedUnit.RailDirection.Down);
            Fields.Set(unit, "angle", Vector3.zero);
            Fields.Set(unit, "railSpeed", RailSpeed); Fields.Set(unit, "railLength", RailLength); Fields.Set(unit, "railDelay", RailDelay);
            Fields.Set(unit, "fuelLevel", 1f);
            Fields.Set(unit, "loadout", Game035.Row(new[] { bay }));
            var rack = unit.gameObject.AddComponent<PodRack>();
            rack.unit = unit;
            // The game puts the drone spawnOffset.y over the mount; the hanging copy stands at the same place.
            rack.drawn = DroneModel.StowedCopy(unit.transform, DroneUnit.Rig, DroneUnit.Definition.spawnOffset.y, holder);
            rack.drawn.SetActive(false);

            var mount = Object.Instantiate(stock);
            mount.name = mount.jsonKey = key;
            mount.prefab = prefab; mount.info = info; mount.ammo = 1;
            mount.mountName = name;
            mount.missileBay = false; mount.sortWeapons = false;
            mount.GearSafety = true; mount.GroundSafety = true;
            mount.emptyMass = PodKg;
            mount.drag = LoadedDrag; mount.emptyDrag = PodDrag;
            mount.RCS = Signature; mount.emptyRCS = Signature;
            Fields.Set(mount, "disabled", false);
            Fields.Set(mount, "isEventContent", false);
            mount.Initialize();
            return mount;
        }
    }
}
