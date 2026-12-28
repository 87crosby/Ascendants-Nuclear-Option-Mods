using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace Z19
{
    /// <summary>
    /// Weapon menus and presets of the Z-19. Everything is referenced by key and only the Z-19's own
    /// menu lists change: shared WeaponMount and WeaponInfo objects are never written.
    ///
    /// Use, three lines in Plugin.cs:
    ///   Awake:     StoreCatalog.Hook(harmony, Logger, () => Definition);
    ///   Register:  StoreCatalog.Native(__instance, def);   // after Airframe.Build, instead of the preset block
    ///   Class:     [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    ///              [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    ///
    /// Set order: 0 inner pylon pair, 1 and up outer pylons (one pair, or left and right). The aircraft has no gun of its own.
    /// The native twin heat seeker is .64 m wide, so it hangs on the outer pylons only, and only while no Armory mount is present: with the Armory the
    /// Midge and the Swift do that job in the right size.
    /// </summary>
    internal static class StoreCatalog
    {
        const string WesternPrefix = "ARMORY_WEST_", ArmoryId = "local.armory", NativePrefix = "Native ";

        const string Whorl = "ARMORY_NORTH_WHORL", Spindle = "ARMORY_NORTH_SPINDLE", Bellthorn = "ARMORY_NORTH_BELLTHORN",
            Lodestar = "ARMORY_NORTH_LODESTAR", Midge = "ARMORY_NORTH_MIDGE",
            Slate = "MI28_Slate_pack", Ember = "MI28_Ember_pod", Swift = "MI28_Swift_pair",
            Pod20 = "CI109_Gondola20", Pod30 = "CI109_Gondola30";
        const string QuadRail = "AGM1_quad", RocketTriple = "RocketPod1_triple", RocketSingle = "RocketPod1_single",
            InfraredPair = "IRMS1_double", GunPod = "gunpod_20mm", LightPod = "Gunpod12.7mm";

        // Menu order. Every entry was measured at its spawned size for 0.59 m between pylon centres. Real store and counterpart:
        // HJ-10 = Whorl (laser), AKD-9 = Spindle, fire-and-forget missile = Slate, TY-90 = Midge or Swift, rocket pods = Ember,
        // 23 mm gun pod = the 20 and 30 mm gondolas, 12.7 mm gun pod = the stock pod. The Grebe is drawn too wide for these wings and the heavy
        // Chicane stores weigh too much for this aircraft: both are left out on purpose.
        static readonly string[] InnerArmory = { Whorl, Slate, Spindle, Bellthorn, Lodestar, Ember, Midge, Swift, Pod20, Pod30 };
        static readonly string[] OuterArmory = { Whorl, Slate, Ember, Midge, Swift, Pod20, Pod30 };
        static readonly string[] InnerNative = { QuadRail, RocketTriple, RocketSingle, LightPod, GunPod };
        static readonly string[] OuterNative = { QuadRail, RocketSingle, InfraredPair, LightPod, GunPod };

        readonly struct Preset
        {
            internal readonly string Name, Inner, Outer;
            internal readonly float Fuel;
            internal Preset(string name, float fuel, string inner, string outer)
            { Name = name; Fuel = fuel; Inner = inner; Outer = outer; }
        }

        // Name, fuel, inner pair, outer pair. The first row is the fit shown most often: anti-tank missiles inboard, TY-90 outboard.
        // Fuel keeps every row below the maximum take-off weight of 4,500 kg.
        // The first row that resolves is the default for new players and unsaved mission aircraft.
        static readonly Preset[] ArmoryPresets =
        {
            new Preset("Anti-Armour", .70f, Whorl, Midge),
            new Preset("Heavy Anti-Armour", .55f, Whorl, Whorl),
            new Preset("Anti-Armour 16", .60f, Spindle, Midge),
            new Preset("Fire and Forget", .70f, Slate, Midge),
            new Preset("Mixed", .55f, Ember, Whorl),
            new Preset("Rocket Attack", .55f, Ember, Ember),
            new Preset("Rocket Escort", .70f, Ember, Midge),
            new Preset("Guns and Rockets", .70f, Ember, Pod20),
            new Preset("Scout", .90f, Midge, Pod20),
            new Preset("Escort", .90f, Midge, Midge)
        };
        static readonly Preset[] NativePresets =
        {
            new Preset(NativePrefix + "Anti-Armour", .70f, QuadRail, InfraredPair),
            new Preset(NativePrefix + "Mixed", .70f, RocketSingle, QuadRail),
            new Preset(NativePrefix + "Heavy Anti-Armour", .60f, QuadRail, QuadRail),
            new Preset(NativePrefix + "Escort", .90f, GunPod, InfraredPair)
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
                log.LogInfo("Z19 stores: Blueprinter is not installed, native stores only.");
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
                log.LogInfo("Z19 stores: " + version + ", " + Apply(aircraft.aircraftParameters, Sets(aircraft),
                    key => Find(__0, key)));
            }
            catch (Exception ex) { log.LogError("Z19 stores unchanged, native presets stay in use. " + ex); }
        }

        /// <summary>Menus and presets that need no other mod. Call while the aircraft is being registered.</summary>
        internal static void Native(Encyclopedia book, AircraftDefinition aircraft) =>
            Apply(aircraft.aircraftParameters, Sets(aircraft), key => Native(key) ? Find(book, key) : null);

        static bool Native(string key) => InnerNative.Contains(key) || OuterNative.Contains(key);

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
            if (sets == null || sets.Length < 2 || sets.Length > 3 || sets.Any(s => s?.weaponOptions == null || s.hardpoints == null))
                throw new InvalidOperationException("Z-19 needs an inner pylon pair and one or two outer pylon sets.");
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
            for (int i = 0; i < sets.Length; i++)
            {
                menus[i] = new List<WeaponMount> { null };
                var keys = i == 0 ? InnerArmory.Concat(InnerNative) : OuterArmory.Concat(OuterNative)
                    .Where(k => k != InfraredPair || !armed);
                menus[i].AddRange(keys.Where(found.ContainsKey).Select(k => found[k]));
            }

            // A preset is offered complete or not at all.
            var ready = new List<StandardLoadout>();
            void Offer(Preset row, bool standby)
            {
                if (!found.TryGetValue(row.Inner, out var inner) || !found.TryGetValue(row.Outer, out var outer)) return;
                if (!menus[0].Contains(inner) || !menus[1].Contains(outer)) return;
                ready.Add(new StandardLoadout
                {
                    Name = row.Name, FuelRatio = row.Fuel, disabled = standby,
                    loadout = Load(sets.Length, inner, outer)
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
            parameters.DefaultPlayerLoadout = Copy(first == null ? Load(sets.Length, null, null) : first.loadout);
            if (first != null) parameters.DefaultFuelLevel = first.FuelRatio;

            var missing = armory.Where(k => !found.ContainsKey(k)).ToArray();
            return $"{armory.Length - missing.Length}/{armory.Length} Armory mounts, {armoryPresets} Armory presets, " +
                $"{ready.Skip(armoryPresets).Count(r => !r.disabled)} native presets active, default {first?.Name ?? "empty"}, " +
                $"{western} Western rows removed{(missing.Length > 0 ? ", missing " + string.Join(" ", missing) : "")}.";
        }

        static bool IsWestern(WeaponMount mount) =>
            mount.jsonKey != null && mount.jsonKey.StartsWith(WesternPrefix, StringComparison.Ordinal);

        static Loadout Load(int length, WeaponMount inner, WeaponMount outer)
        {
            var mounts = new List<Loadout.Mount>(length) { new Loadout.Mount(inner) };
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
