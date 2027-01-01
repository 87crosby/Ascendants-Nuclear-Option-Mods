using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace AH1Z
{
    /// <summary>
    /// Four underwing stations and two end rails. Reference Armory's completed mounts by exact key.
    /// Both outboards can be changed independently, while the inboards and wing tips are pairs.
    /// Never change a shared WeaponMount, WeaponInfo or Armory weapon prefab.
    /// </summary>
    internal static class StoreCatalog
    {
        internal const int GunRounds = 650;
        const string Gun = "AH1Z_CannonFeed", ArmoryId = "local.armory", NativePrefix = "Native ";
        const string Warpath = "ARMORY_WEST_HELLFIRE_R_x4", Outrider = "ARMORY_WEST_HELLFIRE_L_x4",
            Marshal = "ARMORY_WEST_JAGM_MR_x4", Tracer = "ARMORY_WEST_APKWS_pod4",
            Sidearm = "ARMORY_WEST_SIDEARM", Quickdraw = "ARMORY_WEST_AIM9X_BLK3";
        const string QuadRail = "AGM1_quad", Rockets = "RocketPod1_single", Infrared = "AAM3_single";

        static readonly string[] InnerArmory = { Warpath, Outrider, Marshal, Tracer };
        static readonly string[] OuterArmory = InnerArmory;
        static readonly string[] TipArmory = { Sidearm, Quickdraw };
        static readonly string[] InnerNative = { QuadRail, Rockets };
        static readonly string[] OuterNative = InnerNative;
        static readonly string[] TipNative = { Infrared };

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
            new Preset("Multi-Role", .65f, Warpath, Tracer, Sidearm),
            new Preset("Anti-Armour", .60f, Warpath, Warpath, Sidearm),
            new Preset("Outrider", .65f, Outrider, Outrider, Quickdraw),
            new Preset("Marshal", .65f, Marshal, Marshal, Quickdraw),
            new Preset("Rocket Attack", .60f, Tracer, Tracer, null),
            new Preset("Escort", .75f, Marshal, Tracer, Quickdraw)
        };
        static readonly Preset[] NativePresets =
        {
            new Preset(NativePrefix + "Multi-Role", .65f, QuadRail, Rockets, null),
            new Preset(NativePrefix + "Anti-Armour", .65f, QuadRail, QuadRail, null),
            new Preset(NativePrefix + "Escort", .75f, QuadRail, Rockets, Infrared)
        };

        static ManualLogSource log;
        static Func<AircraftDefinition> owner;

        // Run after the Armory 2.7 late donor expansion at priority -200. Otherwise jet mounts leak onto the rails.
        internal static void Hook(Harmony harmony, ManualLogSource logger, Func<AircraftDefinition> definition)
        {
            log = logger;
            owner = definition;
            var runner = AccessTools.TypeByName("Blueprinter.PatchRunner");
            var apply = runner == null ? null : AccessTools.Method(runner, "ApplyAllOps");
            if (apply == null)
            {
                log.LogInfo("AH1Z stores: 0/6 Armory mounts, Blueprinter is not installed, native stores only.");
                return;
            }
            harmony.Patch(apply, postfix: new HarmonyMethod(typeof(StoreCatalog), nameof(AfterContent))
                { after = new[] { ArmoryId }, priority = -300 });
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
                log.LogInfo("AH1Z stores: " + version + ", " + Apply(aircraft.aircraftParameters, Sets(aircraft),
                    key => Find(__0, key)));
            }
            catch (Exception ex) { log.LogError("AH1Z stores unchanged, native presets stay in use. " + ex); }
        }

        /// <summary>Menus and presets that need no other mod. Call while the aircraft is being registered.</summary>
        internal static void Native(Encyclopedia book, AircraftDefinition aircraft)
        {
            // The stock 20 mm rotary mount contains a complete second turret. Use just its
            // ammunition in our built-in gun and retain the game's empty magazine carrier.
            // Register this aircraft's feed before the game assigns network and save indices.
            var cannon = Find(book, "turret_20mm_rotary");
            var carrier = Find(book, "turret_30mmHE_750");
            if (!cannon || !carrier || !carrier.GunAmmo) throw new InvalidOperationException("Native cannon feed unavailable.");
            if (book.weaponMounts.Any(w => w && w.jsonKey == Gun)) throw new InvalidOperationException("AH-1Z feed key already used.");
            var feed = UnityEngine.Object.Instantiate(carrier);
            feed.name = feed.jsonKey = Gun;
            feed.info = cannon.info;
            feed.ammo = GunRounds;
            feed.mass = feed.emptyMass + feed.info.massPerRound * GunRounds;
            feed.mountName = "20 mm Rotary Cannon (" + GunRounds + " rounds)";
            var sets = Sets(aircraft);
            var builtIn = sets[0].hardpoints.Single().BuiltInWeapons.OfType<global::Gun>().Single();
            builtIn.info = feed.info; // Gun.Awake caches muzzle velocity before the first load.
            Apply(aircraft.aircraftParameters, sets, key => key == Gun ? feed : Native(key) ? Find(book, key) : null);
            book.weaponMounts.Add(feed);
        }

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
                throw new InvalidOperationException("AH-1Z needs a chin gun, an inner pylon pair, two outer pylons and the wing tips.");
            var gun = find(Gun);
            if (!gun) throw new InvalidOperationException("Native chin gun mount not found.");

            var armory = InnerArmory.Union(OuterArmory).Union(TipArmory).ToArray();
            var found = new Dictionary<string, WeaponMount>();
            foreach (string key in armory.Concat(InnerNative).Union(OuterNative).Union(TipNative))
            {
                var mount = find(key);
                if (mount) found[key] = mount;
            }

            bool armed = TipArmory.Any(found.ContainsKey);
            var menus = new List<WeaponMount>[sets.Length];
            menus[0] = new List<WeaponMount> { null, gun };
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
                $"single wingtip rails{(missing.Length > 0 ? ", missing " + string.Join(" ", missing) : "")}.";
        }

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
