// HC77DroneSets (round R8, game 0.35): turns the free cargo bays 2, 3 and 4 of the aircraft bundle into drone bays when the game has loaded. Runs once, after
// Fix035 has set up the one cargo hold (same hook, later priority). Uses the game's own Q-4D mounts; nothing of the game is shipped and the bundle is unchanged.
// If anything is missing the three bays stay empty and hidden from use, and the aircraft works as without drones.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HC77Runtime.Logic;
using NuclearOption.SavedMission;
using UnityEngine;

namespace HC77Runtime
{
    internal static class HC77DroneSets
    {
        static bool installed, done;

        internal static void Install(Harmony harmony)
        {
            if (installed) return;
            installed = true;
            var ops = AccessTools.Method(AccessTools.TypeByName("Blueprinter.PatchRunner"), "ApplyAllOps");
            if (ops == null) { HC77Log.WarnOnce("dronesets", "Blueprinter.PatchRunner.ApplyAllOps not found; no drone bays."); return; }
            harmony.Patch(ops, postfix: new HarmonyMethod(typeof(HC77DroneSets), nameof(AfterOps)) { priority = Priority.High });      // Fix035 = Priority.First
        }

        static void AfterOps(Encyclopedia __0)
        {
            if (done) return;
            done = true;
            var def = __0.aircraft.FirstOrDefault(d => d != null && d.jsonKey == HC77Names.DefinitionKey && d.unitPrefab != null);
            if (def == null) return;
            var sets = def.unitPrefab.GetComponentInChildren<WeaponManager>(true).hardpointSets;
            try
            {
                var mounts = HC77DroneLayout.Mounts.Select(k => Encyclopedia.WeaponLookup.TryGetValue(k, out var m) ? m : throw new InvalidOperationException("the game has no mount " + k)).ToList();
                if (sets.Length != HC77DroneLayout.Sets) throw new InvalidOperationException($"{sets.Length} hardpoint sets, expected {HC77DroneLayout.Sets}");
                // build all three first, then change the sets: a failure leaves none half done
                var pairs = HC77DroneLayout.Bays.Select(b => Pair(sets[b.Set])).ToList();
                for (int n = 0; n < pairs.Count; n++)
                {
                    var b = HC77DroneLayout.Bays[n]; var s = sets[b.Set];
                    s.name = b.Name; s.hardpoints = pairs[n]; s.dimensions = Vector3.zero; s.massLimit = 0f; s.SymmetryWithPrev = false;
                    s.weaponOptions = new List<WeaponMount> { null }; s.weaponOptions.AddRange(mounts);
                    s.precludingHardpointSets = b.Not.ToList();
                    foreach (byte i in b.Not) if (!sets[i].precludingHardpointSets.Contains((byte)b.Set)) sets[i].precludingHardpointSets.Add((byte)b.Set);
                }
                AddPresets(def, mounts);
                HC77Log.Info($"drone bays ready: {pairs.Sum(p => p.Count)} places in {pairs.Count} bays, mounts {string.Join(", ", HC77DroneLayout.Mounts)}");
            }
            catch (Exception e)
            {
                foreach (var b in HC77DroneLayout.Bays) if (b.Set < sets.Length) sets[b.Set].weaponOptions = new List<WeaponMount> { null };
                HC77Log.WarnOnce("dronesets", "no drone bays: " + e);
            }
        }

        static readonly FieldInfo Pylons = AccessTools.Field(typeof(Hardpoint), "pylonOptions");

        static int nextIndex = HC77DroneLayout.FirstIndex;

        /// <summary>Port and starboard place from the bay's one old hardpoint: same floor part, same rear doors, same height and station.</summary>
        static List<Hardpoint> Pair(HardpointSet set)
        {
            var old = set.hardpoints[0];
            if (old.bayDoors == null || old.bayDoors.Length == 0 || !(old.bayDoors[0] is CargoRamp)) throw new InvalidOperationException(set.name + " does not open the rear ramp");
            var list = new List<Hardpoint>(2);
            foreach (float side in new[] { -HC77DroneLayout.SideM, HC77DroneLayout.SideM })
            {
                var t = new GameObject(old.transform.name + (side < 0f ? "_DroneL" : "_DroneR")).transform;
                t.SetParent(old.transform.parent, false);
                if (t.parent != old.transform.parent) throw new InvalidOperationException("cannot add a place to " + old.transform.parent.name);
                t.gameObject.layer = old.transform.gameObject.layer;
                t.SetPositionAndRotation(old.transform.position + old.transform.right * side - old.transform.up * HC77DroneLayout.DownM, old.transform.rotation);
                var h = new Hardpoint { transform = t, part = old.part, bayDoors = (BayDoor[])old.bayDoors.Clone(), doorOpenDuration = old.doorOpenDuration,
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>(), HardpointIndex = nextIndex++ };
                Pylons.SetValue(h, Array.CreateInstance(Pylons.FieldType.GetElementType(), 0));
                list.Add(h);
            }
            return list;
        }

        /// <summary>Two standard loads at the end of the list (the first entries keep their place): six air-combat or six ground-attack drones.</summary>
        static void AddPresets(AircraftDefinition def, List<WeaponMount> mounts)
        {
            var p = def.aircraftParameters; var rows = (p.StandardLoadouts ?? Array.Empty<StandardLoadout>()).ToList();
            for (int n = 0; n < mounts.Count; n++)
            {
                if (rows.Any(r => r != null && r.Name == HC77DroneLayout.Presets[n])) continue;
                var slots = Enumerable.Repeat(Loadout.Mount.Empty, HC77DroneLayout.Sets).ToList();
                foreach (var b in HC77DroneLayout.Bays) slots[b.Set] = new Loadout.Mount(mounts[n]);
                var load = new Loadout(slots); load.DebugCopyRuntimeToInspector();
                rows.Add(new StandardLoadout { Name = HC77DroneLayout.Presets[n], loadout = load, FuelRatio = 0.6f, disabled = false });
            }
            p.StandardLoadouts = rows.ToArray();
        }
    }
}
