using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NuclearOption.SavedMission;
using TMPro;

namespace PB264Runtime
{
    internal static class PB264RefitLoadouts
    {
        internal static bool IsRefit(WeaponManager manager)
        {
            var sets = manager?.hardpointSets;
            return sets?.Length == 7 && sets[PB264TailTurretLogic.SetIndex]?.name == PB264TailTurretLogic.SetName &&
                sets[6]?.name == "Bomb Bay (Four Racks)" &&
                PB264AIFallbackGuard.OwnerOf(manager, out _)?.definition?.jsonKey == PB264Config.DefinitionKey;
        }

        internal static bool IsTailTurretSet(HardpointSet set)
        {
            if (set == null || set.hardpoints == null) return false;
            string partName = set.hardpoints.Count == 1 ? set.hardpoints[0]?.part?.name : null;
            return PB264TailTurretLogic.IsTailTurretSet(set.name, set.hardpoints.Count, partName, PB264Names.Tailcone);
        }

        internal static bool IsTailTurretHardpoint(WeaponManager manager, Hardpoint hardpoint)
        {
            if (hardpoint == null || !IsRefit(manager)) return false;
            var hps = manager.hardpointSets[PB264TailTurretLogic.SetIndex]?.hardpoints;
            if (hps == null) return false;
            for (int i = 0; i < hps.Count; i++)
                if (ReferenceEquals(hps[i], hardpoint)) return true;
            return false;
        }

        internal static WeaponMount FindTailTurretMount(HardpointSet set)
        {
            var opts = set?.weaponOptions;
            if (opts == null) return null;
            for (int i = 0; i < opts.Count; i++)
            {
                var m = opts[i];
                if (m != null && string.Equals(m.jsonKey, PB264TailTurretLogic.MountKey, StringComparison.Ordinal))
                    return m;
            }
            return null;
        }

        internal static void Upgrade(WeaponManager manager, Loadout loadout)
        {
            if (loadout?.mounts == null) return;
            int count = loadout.mounts.Count;
            if (count < 5 || count >= 7 || !IsRefit(manager)) return;
            // Older saved missions did not select the new stations.
            while (loadout.mounts.Count < 7) loadout.mounts.Add(Loadout.Mount.FromWeaponMountSafe(null));
            loadout.DebugCopyRuntimeToInspector();
        }
    }

    [HarmonyPatch, HarmonyAfter("local.armory")]
    internal static class PB264RefitHeavyPreset
    {
        static MethodBase TargetMethod() => AccessTools.Method("Blueprinter.PatchRunner:ApplyAllOps");
        static bool Prepare() => TargetMethod() != null;

        static void Postfix()
        {
            var units = Encyclopedia.Lookup;
            if (units == null || !units.TryGetValue("PB264", out var unit) || !(unit is AircraftDefinition def)) return;
            var sets = def.unitPrefab?.GetComponentInChildren<WeaponManager>(true)?.hardpointSets;
            var presets = def.aircraftParameters?.StandardLoadouts;
            if (sets?.Length != 7 || presets == null) return;
            var dorsal = sets[3].weaponOptions?.FirstOrDefault(m => m && m.jsonKey == "PB264_LaserDorsal");
            var ventral = sets[4].weaponOptions?.FirstOrDefault(m => m && m.jsonKey == "PB264_LaserVentral");
            if (dorsal == null && ventral == null) return;
            for (int p = 0; p < presets.Length; p++)
            {
                var row = presets[p];
                if (row == null || !PB264TailTurretLogic.ShouldRestoreRefitPresetLasers(row.Name)) continue;
                var mounts = row.loadout?.mounts;
                if (mounts == null || mounts.Count != 7) continue;
                if (dorsal != null) mounts[3] = Loadout.Mount.FromWeaponMountSafe(dorsal);
                if (ventral != null) mounts[4] = Loadout.Mount.FromWeaponMountSafe(ventral);
                row.loadout.DebugCopyRuntimeToInspector();
            }
        }
    }

    [HarmonyPatch(typeof(SavedLoadout), nameof(SavedLoadout.CreateLoadout), typeof(WeaponManager))]
    internal static class PB264RefitSavedLoadout
    {
        static void Postfix(WeaponManager weaponManager, Loadout __result) =>
            PB264RefitLoadouts.Upgrade(weaponManager, __result);
    }

    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.InitializeWeaponManager))]
    internal static class PB264RefitInitialLoadout
    {
        static void Prefix(WeaponManager __instance)
        {
            var aircraft = PB264AIFallbackGuard.OwnerOf(__instance, out _);
            PB264RefitLoadouts.Upgrade(__instance, aircraft?.loadout);
        }
    }

    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SpawnWeapons))]
    internal static class PB264RefitBayPreclusion
    {
        static void Prefix(WeaponManager __instance)
        {
            if (!PB264RefitLoadouts.IsRefit(__instance)) return;
            var load = PB264AIFallbackGuard.OwnerOf(__instance, out _)?.loadout;
            var mounts = load?.mounts;
            // Native AI and hand-edited missions can select mutually exclusive bays.
            if (mounts != null && mounts.Count == 7 && mounts[6].WeaponMount != null &&
                (mounts[0].WeaponMount != null || mounts[1].WeaponMount != null || mounts[2].WeaponMount != null))
            {
                mounts[6] = Loadout.Mount.FromWeaponMountSafe(null);
                load.DebugCopyRuntimeToInspector();
            }
        }
    }

    /// <summary>PB-264 only: override the spawned tail-turret Gun capacity to 1,500 rounds before AttachToHardpoint accounts ammo mass.
    /// Leaves the stock turret_20mm_rotary WeaponMount and prefab untouched for every other aircraft.</summary>
    [HarmonyPatch(typeof(Gun), nameof(Gun.AttachToHardpoint))]
    internal static class PB264RefitTailTurretAmmo
    {
        static readonly AccessTools.FieldRef<Gun, int> MagazineCapacity = PB264Reflect.Field<Gun, int>("magazineCapacity");
        static readonly AccessTools.FieldRef<Gun, int> Magazines = PB264Reflect.Field<Gun, int>("magazines");
        static readonly AccessTools.FieldRef<Gun, int> MaxMagazines = PB264Reflect.Field<Gun, int>("maxMagazines");
        static readonly AccessTools.FieldRef<Gun, int> BulletsLoaded = PB264Reflect.Field<Gun, int>("bulletsLoaded");

        static void Prefix(Gun __instance, Aircraft aircraft, Hardpoint hardpoint, WeaponMount mount)
        {
            try
            {
                if (__instance == null) return;
                bool owned = PB264Plugin.IsOwned(aircraft);
                var wm = aircraft != null ? aircraft.weaponManager : null;
                if (!PB264TailTurretLogic.ShouldOverrideGunAmmo(
                        owned,
                        PB264RefitLoadouts.IsRefit(wm),
                        PB264RefitLoadouts.IsTailTurretHardpoint(wm, hardpoint),
                        mount != null ? mount.jsonKey : null))
                    return;

                if (MagazineCapacity == null || Magazines == null || MaxMagazines == null || BulletsLoaded == null)
                {
                    PB264Log.WarnOnce("tailturret:ammo:members", "tail turret ammo fields unreadable; keeping stock capacity.");
                    return;
                }

                MagazineCapacity(__instance) = PB264TailTurretLogic.AmmoCount;
                Magazines(__instance) = 0;
                MaxMagazines(__instance) = 0;
                BulletsLoaded(__instance) = PB264TailTurretLogic.AmmoCount;
                __instance.ammo = PB264TailTurretLogic.AmmoCount;
            }
            catch (Exception e)
            {
                PB264Log.WarnOnce("tailturret:ammo:fail", "tail turret ammo override failed; keeping stock capacity: " + e.Message);
            }
        }
    }

    /// <summary>PB-264 only: display 1,500 rounds in the hangar / mission-editor dropdown for the tail turret without mutating the stock mount.</summary>
    [HarmonyPatch(typeof(WeaponSelector), "PopulateOptions")]
    internal static class PB264RefitTailTurretLabel
    {
        static readonly AccessTools.FieldRef<WeaponSelector, TMP_Dropdown> Dropdown = PB264Reflect.Field<WeaponSelector, TMP_Dropdown>("dropdown");

        static void Postfix(WeaponSelector __instance, HardpointSet hardpointSet)
        {
            try
            {
                if (__instance == null || Dropdown == null) return;
                bool isTail = PB264RefitLoadouts.IsTailTurretSet(hardpointSet);
                if (!isTail) return;
                var mount = PB264RefitLoadouts.FindTailTurretMount(hardpointSet);
                if (mount == null) return;
                var dd = Dropdown(__instance);
                if (dd == null || dd.options == null) return;
                bool changed = false;
                for (int i = 0; i < dd.options.Count; i++)
                {
                    string cur = dd.options[i].text;
                    string next = PB264TailTurretLogic.RewriteMountLabel(true, cur, mount.mountName);
                    if (!string.Equals(cur, next, StringComparison.Ordinal))
                    {
                        dd.options[i].text = next;
                        changed = true;
                    }
                }
                if (changed) dd.RefreshShownValue();
            }
            catch (Exception e)
            {
                PB264Log.WarnOnce("tailturret:label:fail", "tail turret selector label update failed: " + e.Message);
            }
        }
    }

    /// <summary>PB-264 only: map hovering the rewritten 1,500-round label back to the stock turret mount for weapon info display.</summary>
    [HarmonyPatch(typeof(WeaponSelector), nameof(WeaponSelector.HoverWeapon))]
    internal static class PB264RefitTailTurretHover
    {
        static readonly AccessTools.FieldRef<WeaponSelector, HardpointSet> HardpointSetField = PB264Reflect.Field<WeaponSelector, HardpointSet>("hardpointSet");
        static readonly AccessTools.FieldRef<WeaponSelector, Action<WeaponMount>> OnHoverField = PB264Reflect.Field<WeaponSelector, Action<WeaponMount>>("OnHover");

        static bool Prefix(WeaponSelector __instance, TMP_Text weaponLabel)
        {
            try
            {
                if (__instance == null || weaponLabel == null || HardpointSetField == null || OnHoverField == null) return true;
                var set = HardpointSetField(__instance);
                if (!PB264TailTurretLogic.IsHoveredTailTurretLabel(PB264RefitLoadouts.IsTailTurretSet(set), weaponLabel.text))
                    return true;
                var mount = PB264RefitLoadouts.FindTailTurretMount(set);
                if (mount == null) return true;
                OnHoverField(__instance)?.Invoke(mount);
                return false;
            }
            catch (Exception e)
            {
                PB264Log.WarnOnce("tailturret:hover:fail", "tail turret hover resolve failed: " + e.Message);
                return true;
            }
        }
    }
}
