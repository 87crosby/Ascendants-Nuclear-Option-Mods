using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace Z10
{
    /// <summary>
    /// Weapon menus and presets of the Z-10. Everything is referenced by key and only the Z-10's own
    /// menu lists change: shared WeaponMount and WeaponInfo objects are never written.
    ///
    /// Use, three lines in Plugin.cs:
    ///   Awake:     StoreCatalog.Hook(harmony, Logger, () => Definition);
    ///   Register:  StoreCatalog.Native(__instance, def);   // after Airframe.Build, instead of the preset block
    ///   Class:     [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    ///              [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    ///
    /// Set order: 0 chin gun, 1 inner pylon pair, 2 and up outer pylons (one pair, or left and right).
    /// The native twin heat seeker goes on the outer pylons only while no Armory mount is present: with the Armory the
    /// Midge and the Swift do that job in the right size.
    /// </summary>
    internal static class StoreCatalog
    {
        const string Gun = "turret_30mmHE_750", WesternPrefix = "ARMORY_WEST_", ArmoryId = "local.armory", NativePrefix = "Native ";

        const string Whorl = "ARMORY_NORTH_WHORL", Spindle = "ARMORY_NORTH_SPINDLE", Bellthorn = "ARMORY_NORTH_BELLTHORN",
            Lodestar = "ARMORY_NORTH_LODESTAR", Midge = "ARMORY_NORTH_MIDGE", Grebe = "ARMORY_EAST_GREBE",
            Slate = "MI28_Slate_pack", Ember = "MI28_Ember_pod", Swift = "MI28_Swift_pair";
        const string QuadRail = "AGM1_quad", RocketTriple = "RocketPod1_triple", RocketSingle = "RocketPod1_single",
            InfraredPair = "IRMS1_double";

        // Menu order. Every entry was measured at its spawned size for 0.76 m between pylon centres.
        // Wide or heavy Chicane stores (AGM_heavyx2, AGM2_6Pod, Rocket2_4Podx3) are left out on purpose.
        static readonly string[] InnerArmory = { Whorl, Slate, Spindle, Bellthorn, Grebe, Lodestar, Ember, Midge, Swift };
        static readonly string[] OuterArmory = { Whorl, Slate, Ember, Midge, Swift };
        static readonly string[] InnerNative = { QuadRail, RocketTriple, RocketSingle, InfraredPair };
        static readonly string[] OuterNative = { QuadRail, RocketSingle, InfraredPair };

        readonly struct Preset
        {
            internal readonly string Name, Inner, Outer;
            internal readonly float Fuel;
            internal Preset(string name, float fuel, string inner, string outer)
            { Name = name; Fuel = fuel; Inner = inner; Outer = outer; }
        }

        // Name, fuel, inner pair, outer pair. Mixed is the usual real fit: guided missiles outboard, rockets inboard.
        // The first row that resolves is the default for new players and unsaved mission aircraft.
        static readonly Preset[] ArmoryPresets =
        {
            new Preset("Mixed", .50f, Ember, Whorl),
            new Preset("Anti-Armour", .50f, Whorl, Whorl),
            new Preset("Anti-Armour 16", .55f, Spindle, Midge),
            new Preset("Fire and Forget", .65f, Slate, Midge),
            new Preset("Rocket Attack", .50f, Ember, Ember),
            new Preset("Rocket Escort", .65f, Ember, Midge),
            new Preset("Escort", .80f, Midge, Midge),
            new Preset("Stand-off", .55f, Grebe, Midge)
        };
        static readonly Preset[] NativePresets =
        {
            new Preset(NativePrefix + "Mixed", .65f, RocketSingle, QuadRail),
            new Preset(NativePrefix + "Anti-Armour", .65f, QuadRail, QuadRail),
            new Preset(NativePrefix + "Escort", .80f, InfraredPair, InfraredPair)
        };

        static ManualLogSource log;
        static Func<AircraftDefinition> owner;

        /// <summary>Run after Blueprinter and Armory have registered and attached all content.</summary>
        internal static void Hook(Harmony harmony, ManualLogSource logger, Func<AircraftDefinition> definition)
        {
            log = logger;
            owner = definition;
            var runner = AccessTools.TypeByName("Blueprinter.PatchRunner");
            var apply = runner == null ? null : AccessTools.Method(runner, "ApplyAllOps");
            if (apply == null)
            {
                log.LogInfo("Z10 stores: Blueprinter is not installed, native stores only.");
                return;
            }
            harmony.Patch(apply, postfix: new HarmonyMethod(typeof(StoreCatalog), nameof(AfterContent))
                { after = new[] { ArmoryId }, priority = Priority.Last });
        }

        // __0 is the encyclopedia argument of PatchRunner.ApplyAllOps.
        static void AfterContent(Encyclopedia __0)
        {
            try
            {
                var aircraft = owner?.Invoke();
                if (!aircraft) return;
                string version = Chainloader.PluginInfos.TryGetValue(ArmoryId, out var info)
                    ? "Armory " + info.Metadata.Version : "no Armory";
                log.LogInfo("Z10 stores: " + version + ", " + Apply(aircraft.aircraftParameters, Sets(aircraft),
                    key => Find(__0, key)));
            }
            catch (Exception ex) { log.LogError("Z10 stores unchanged, native presets stay in use. " + ex); }
        }

        /// <summary>Menus and presets that need no other mod. Call while the aircraft is being registered.</summary>
        internal static void Native(Encyclopedia book, AircraftDefinition aircraft) =>
            Apply(aircraft.aircraftParameters, Sets(aircraft), key => Native(key) ? Find(book, key) : null);

        static bool Native(string key) => key == Gun || InnerNative.Contains(key) || OuterNative.Contains(key);

        static HardpointSet[] Sets(AircraftDefinition aircraft) =>
            aircraft.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;

        // The lookup table is empty while the encyclopedia is still loading, so fall back to its list.
        static WeaponMount Find(Encyclopedia book, string key)
        {
            if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(key, out var mount) && Usable(mount, key))
                return mount;
            return book ? book.weaponMounts.FirstOrDefault(m => Usable(m, key)) : null;
        }

        static bool Usable(WeaponMount mount, string key) =>
            mount && mount.jsonKey == key && mount.prefab && mount.info && mount.IsAllowed(false);

        /// <summary>
        /// Rebuild menus and presets from keys. Safe to repeat. All results are prepared first and
        /// written last, so an unexpected layout leaves the aircraft as it was.
        /// </summary>
        internal static string Apply(AircraftParameters parameters, HardpointSet[] sets, Func<string, WeaponMount> find)
        {
            if (sets == null || sets.Length < 3 || sets.Length > 4 || sets.Any(s => s?.weaponOptions == null || s.hardpoints == null))
                throw new InvalidOperationException("Z-10 needs a chin gun, an inner pylon pair and one or two outer pylon sets.");
            var gun = find(Gun);
            if (!gun) throw new InvalidOperationException("Native chin gun mount not found.");

            var armory = InnerArmory.Union(OuterArmory).ToArray();
            var found = new Dictionary<string, WeaponMount>();
            foreach (string key in armory.Concat(InnerNative).Union(OuterNative))
            {
                var mount = find(key);
                if (mount) found[key] = mount;
            }

            bool armed = armory.Any(found.ContainsKey);

            // Fixed lists: no Western rows, no nuclear Chicane rocket, nothing that was not measured.
            int western = sets.Sum(s => s.weaponOptions.Count(w => w && IsWestern(w)));
            var menus = new List<WeaponMount>[sets.Length];
            menus[0] = sets[0].weaponOptions.Where(w => !w || !IsWestern(w)).ToList();
            if (!menus[0].Contains(gun)) menus[0].Add(gun);
            for (int i = 1; i < sets.Length; i++)
            {
                menus[i] = new List<WeaponMount> { null };
                var keys = i == 1 ? InnerArmory.Concat(InnerNative) : OuterArmory.Concat(OuterNative)
                    .Where(k => k != InfraredPair || !armed);
                menus[i].AddRange(keys.Where(found.ContainsKey).Select(k => found[k]));
            }

            // A preset is offered complete or not at all.
            var ready = new List<StandardLoadout>();
            void Offer(Preset row, bool standby)
            {
                if (!found.TryGetValue(row.Inner, out var inner) || !found.TryGetValue(row.Outer, out var outer)) return;
                if (!menus[1].Contains(inner) || !menus[2].Contains(outer)) return;
                ready.Add(new StandardLoadout
                {
                    Name = row.Name, FuelRatio = row.Fuel, disabled = standby,
                    loadout = Load(sets.Length, gun, inner, outer)
                });
            }
            foreach (var row in ArmoryPresets) Offer(row, false);
            int armoryPresets = ready.Count;
            // Computer pilots draw among enabled rows. A native row stands by once its Armory namesake is complete.
            foreach (var row in NativePresets) Offer(row, ready.Any(r => NativePrefix + r.Name == row.Name));

            for (int i = 0; i < sets.Length; i++)
            {
                sets[i].weaponOptions = menus[i];
                // Null here breaks the weapon menu (WeaponSelector.SetInteractable, Ka-52 0.3.1).
                sets[i].precludingHardpointSets ??= new List<byte>();
            }
            parameters.StandardLoadouts = ready.ToArray();
            // New players and unsaved mission aircraft start with this load.
            var first = ready.FirstOrDefault();
            parameters.DefaultPlayerLoadout = Copy(first == null ? Load(sets.Length, gun, null, null) : first.loadout);
            if (first != null) parameters.DefaultFuelLevel = first.FuelRatio;

            var missing = armory.Where(k => !found.ContainsKey(k)).ToArray();
            return $"{armory.Length - missing.Length}/{armory.Length} Armory mounts, {armoryPresets} Armory presets, " +
                $"{ready.Skip(armoryPresets).Count(r => !r.disabled)} native presets active, default {first?.Name ?? "gun only"}, " +
                $"{western} Western rows removed{(missing.Length > 0 ? ", missing " + string.Join(" ", missing) : "")}.";
        }

        static bool IsWestern(WeaponMount mount) =>
            mount.jsonKey != null && mount.jsonKey.StartsWith(WesternPrefix, StringComparison.Ordinal);

        static Loadout Load(int length, WeaponMount gun, WeaponMount inner, WeaponMount outer)
        {
            var mounts = new List<Loadout.Mount>(length) { new Loadout.Mount(gun), new Loadout.Mount(inner) };
            while (mounts.Count < length) mounts.Add(new Loadout.Mount(outer));
            return Copy(new Loadout(mounts));
        }

        // The mounts of a load built in code are not serialized, so they are written to the serialized list as well.
        static Loadout Copy(Loadout load)
        {
            var copy = load.Clone();
            copy.DebugCopyRuntimeToInspector();
            return copy;
        }
    }
}
