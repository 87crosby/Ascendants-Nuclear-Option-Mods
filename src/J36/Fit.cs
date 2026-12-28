using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace J36
{
    internal static class Fit
    {
        // Build the aircraft's own selection lists. All items are references to the
        // existing encyclopedia. The two main pairs share a door on the same side.
        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var options = AccessTools.Field(typeof(Hardpoint), "pylonOptions");
            var owner = parts["fuselage_F"];
            int id = 0;
            HardpointSet Pair(string label, string hinge, float x, float station, float y, params WeaponMount[] choices)
            {
                var set = new HardpointSet {name = label, precludingHardpointSets = new List<byte>(),
                    weaponOptions = new List<WeaponMount> {null}};
                set.weaponOptions.AddRange(choices);
                foreach (int sign in new[] {-1, 1})
                {
                    string leaf = hinge + (sign < 0 ? "L" : "R");
                    var door = owner.transform.Find(leaf)?.GetComponent<BayDoor>();
                    if (!door) throw new InvalidOperationException("Missing J-36 bay hinge " + leaf);
                    var mount = new GameObject("J36_Station_" + id);
                    if (hinge == "J36_Bay_") StoredShape.Watch(mount);
                    var t = mount.transform;
                    t.SetParent(owner.transform, false);
                    t.rotation = a.transform.rotation;
                    t.position = a.transform.TransformPoint(new Vector3(sign * x, y, 14.35f - station));
                    var point = new Hardpoint {part = owner, transform = t, HardpointIndex = id++,
                        bayDoors = new[] {door}, doorOpenDuration = 2.4f,
                        BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>()};
                    options.SetValue(point, Array.CreateInstance(options.FieldType.GetElementType(), 0));
                    set.hardpoints.Add(point);
                }
                return set;
            }
            WeaponMount Native(string key) => book.weaponMounts.First(w => w && w.jsonKey == key);
            var medium = Native("AAM1_single");
            var light = Native("AAM3_single");
            var heavy = Native("bomb_500_single");
            a.weaponManager.hardpointSets = new[] {
                Pair("Main bay inner", "J36_Bay_", .30f, 12.60f, -.24f, medium, heavy),
                Pair("Main bay outer", "J36_Bay_", .90f, 12.60f, -.24f, medium, heavy),
                Pair("Side bays", "J36_Side_", 1.72f, 13.10f, -.25f, light)
            };
            Commit(a.definition, new[] {
                Row("Fighter", .55f, medium, medium, light),
                Row("Clean", .55f, null, null, null),
                Row("Heavy Strike", .75f, heavy, heavy, light),
                Row("Ferry", 1f, null, null, light)
            });
            a.loadout = Game035.Row(a.definition.aircraftParameters.DefaultPlayerLoadout.Weapons().ToList());
        }

        internal static StandardLoadout Row(string title, float fuel, params WeaponMount[] selection) =>
            new StandardLoadout {Name = title, FuelRatio = fuel, loadout = Game035.Row(selection.ToList())};

        internal static void Commit(AircraftDefinition def, StandardLoadout[] rows)
        {
            var ap = def.aircraftParameters;
            ap.StandardLoadouts = rows;
            Game035.Default(ap, rows.Select(r => Game035.Row(r.loadout.Weapons().ToList())).ToList());
        }
    }
}
