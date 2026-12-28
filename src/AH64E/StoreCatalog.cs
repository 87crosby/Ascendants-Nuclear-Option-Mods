using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace AH64E
{
    /// <summary>
    /// Weapon menus and presets of the AH-64E. Everything is referenced by key and only the AH-64E's own
    /// menu lists change: shared WeaponMount and WeaponInfo objects are never written.
    ///
    /// Use, three lines in Plugin.cs:
    ///   Awake:     StoreCatalog.Hook(harmony, Logger, () => Definition);
    ///   Register:  StoreCatalog.Native(__instance, def);   // after Airframe.Build, instead of the preset block
    ///   Class:     [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    ///              [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    ///
    /// Set order: 0 chin gun, 1 inner pylon pair, 2 left outer pylon, 3 right outer pylon, 4 wingtip launchers.
    /// The pylons carry the missiles and rockets, the wing tips only the twin heat seekers, as on the aircraft. The Armory
    /// counterparts of the real stores:
    ///   AGM-114L and JAGM, fire and forget    Slate          AGM-114R, laser guided            Whorl
    ///   16 missiles on two pylons             Spindle        Spike NLOS                        Grebe, Lodestar
    ///   Hydra 70 with APKWS                   Ember          AIM-92 Stinger twin launcher      Midge, Swift
    /// The native four-rail launcher and rocket pods stay in the menus as well. The native twin heat seeker is only
    /// offered while no Armory mount is present.
    /// </summary>
    internal static class StoreCatalog
    {
        const string Gun = "turret_30mmHE_750", WesternPrefix = "ARMORY_WEST_", ArmoryId = "local.armory", NativePrefix = "Native ";

        const string Whorl = "ARMORY_NORTH_WHORL", Spindle = "ARMORY_NORTH_SPINDLE", Bellthorn = "ARMORY_NORTH_BELLTHORN",
            Lodestar = "ARMORY_NORTH_LODESTAR", Midge = "ARMORY_NORTH_MIDGE", Grebe = "ARMORY_EAST_GREBE",
            Slate = "MI28_Slate_pack", Ember = "MI28_Ember_pod", Swift = "MI28_Swift_pair";
        const string QuadRail = "AGM1_quad", RocketTriple = "RocketPod1_triple", RocketSingle = "RocketPod1_single",
            InfraredPair = "IRMS1_double";

        // Menu order. Every entry was measured at its spawned size for .735 m between pylon centres.
        // Wide or heavy Chicane stores (AGM_heavyx2, AGM2_6Pod, Rocket2_4Podx3) are left out on purpose.
        static readonly string[] InnerArmory = { Slate, Whorl, Spindle, Bellthorn, Grebe, Lodestar, Ember };
        static readonly string[] OuterArmory = { Slate, Whorl, Bellthorn, Lodestar, Ember };
        static readonly string[] TipArmory = { Midge, Swift };
        static readonly string[] InnerNative = { QuadRail, RocketTriple, RocketSingle };
        static readonly string[] OuterNative = { QuadRail, RocketTriple, RocketSingle };
        static readonly string[] TipNative = { InfraredPair };

        readonly struct Preset
        {
            internal readonly string Name, Inner, Outer, Tip;
            internal readonly float Fuel;
            internal Preset(string name, float fuel, string inner, string outer, string tip)
            { Name = name; Fuel = fuel; Inner = inner; Outer = outer; Tip = tip; }
        }

        // Name, fuel, inner pair, outer pair, wing tips. Multi-Role is the usual real fit: missiles inboard, rockets outboard.
        // The first row that resolves is the default for new players and unsaved mission aircraft.
        static readonly Preset[] ArmoryPresets =
        {
            new Preset("Multi-Role", .65f, Slate, Ember, null),
            new Preset("Anti-Armour", .60f, Slate, Slate, null),
            new Preset("Anti-Armour Laser", .60f, Whorl, Whorl, null),
            new Preset("Anti-Armour 16", .70f, Spindle, null, Midge),
            new Preset("Rocket Attack", .60f, Ember, Ember, null),
            new Preset("Escort", .70f, Whorl, Ember, Midge),
            new Preset("Counter-Air", .80f, Slate, null, Swift),
            new Preset("Stand-off", .65f, Grebe, null, Midge),
            new Preset("Stand-off Attack", .65f, Lodestar, Slate, null)
        };
        static readonly Preset[] NativePresets =
        {
            new Preset(NativePrefix + "Multi-Role", .65f, QuadRail, RocketTriple, null),
            new Preset(NativePrefix + "Anti-Armour", .65f, QuadRail, QuadRail, null),
            new Preset(NativePrefix + "Escort", .75f, QuadRail, RocketSingle, InfraredPair)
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
                log.LogInfo("AH64E stores: Blueprinter is not installed, native stores only.");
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
                log.LogInfo("AH64E stores: " + version + ", " + Apply(aircraft.aircraftParameters, Sets(aircraft),
                    key => Find(__0, key)));
            }
            catch (Exception ex) { log.LogError("AH64E stores unchanged, native presets stay in use. " + ex); }
        }

        /// <summary>Menus and presets that need no other mod. Call while the aircraft is being registered.</summary>
        internal static void Native(Encyclopedia book, AircraftDefinition aircraft) =>
            Apply(aircraft.aircraftParameters, Sets(aircraft), key => Native(key) ? Find(book, key) : null);

        static bool Native(string key) => key == Gun || InnerNative.Contains(key) || OuterNative.Contains(key) || TipNative.Contains(key);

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
            if (sets == null || sets.Length != 5 || sets.Any(s => s?.weaponOptions == null || s.hardpoints == null))
                throw new InvalidOperationException("AH-64E needs a chin gun, an inner pylon pair, two outer pylons and the wing tips.");
            var gun = find(Gun);
            if (!gun) throw new InvalidOperationException("Native chin gun mount not found.");

            var armory = InnerArmory.Union(OuterArmory).Union(TipArmory).ToArray();
            var found = new Dictionary<string, WeaponMount>();
            foreach (string key in armory.Concat(InnerNative).Union(OuterNative).Union(TipNative))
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
                var keys = i == 1 ? InnerArmory.Concat(InnerNative) : i < 4 ? OuterArmory.Concat(OuterNative) :
                    armed ? TipArmory : TipNative;
                menus[i].AddRange(keys.Where(found.ContainsKey).Select(k => found[k]));
            }

            // A preset is offered complete or not at all.
            var ready = new List<StandardLoadout>();
            void Offer(Preset row, bool standby)
            {
                WeaponMount inner = null, outer = null, tip = null;
                if (row.Inner != null && !found.TryGetValue(row.Inner, out inner) || row.Outer != null && !found.TryGetValue(row.Outer, out outer) ||
                    row.Tip != null && !found.TryGetValue(row.Tip, out tip)) return;
                if (!menus[1].Contains(inner) || !menus[2].Contains(outer) || !menus[4].Contains(tip)) return;
                ready.Add(new StandardLoadout
                {
                    Name = row.Name, FuelRatio = row.Fuel, disabled = standby,
                    loadout = Load(gun, inner, outer, tip)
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
            parameters.DefaultPlayerLoadout = Copy(first == null ? Load(gun, null, null, null) : first.loadout);
            if (first != null) parameters.DefaultFuelLevel = first.FuelRatio;

            var missing = armory.Where(k => !found.ContainsKey(k)).ToArray();
            return $"{armory.Length - missing.Length}/{armory.Length} Armory mounts, {armoryPresets} Armory presets, " +
                $"{ready.Skip(armoryPresets).Count(r => !r.disabled)} native presets active, default {first?.Name ?? "gun only"}, " +
                $"{western} Western rows removed{(missing.Length > 0 ? ", missing " + string.Join(" ", missing) : "")}.";
        }

        static bool IsWestern(WeaponMount mount) =>
            mount.jsonKey != null && mount.jsonKey.StartsWith(WesternPrefix, StringComparison.Ordinal);

        static Loadout Load(WeaponMount gun, WeaponMount inner, WeaponMount outer, WeaponMount tip) =>
            Copy(new Loadout(new[] { gun, inner, outer, outer, tip }.Select(m => new Loadout.Mount(m)).ToList()));

        // The mounts of a load built in code are not serialized, so they are written to the serialized list as well.
        static Loadout Copy(Loadout load)
        {
            var copy = load.Clone();
            copy.DebugCopyRuntimeToInspector();
            return copy;
        }
    }
}
