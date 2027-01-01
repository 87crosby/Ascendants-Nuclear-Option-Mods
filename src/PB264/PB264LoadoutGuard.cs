// PB264LoadoutGuard: offered-mounts-only loadout guard. PB-264 authority: lead ruling L33 (Design/DECISIONS.md, r5 M-2) and the
// design.json runtime switch list entry [Loadout] OfferedMountsOnly (default on). The guard came with the MC-36 fork (its rulings
// are not PB-264's); for the PB-264 it backs the bay preset rules and the Armory replacedBy rows (L2, L10): a mission file cannot
// force a mount that no set offers. The Armory laser mounts pass because the Armory adds them to the laser sets' weaponOptions
// (in-game run 1 gate "laser options present").
//
// Native facts (Assembly-CSharp 0.34.6, decompiled, read only):
//   * Every loadout reaches the airframe through WeaponManager.SpawnWeapons: at spawn (InitializeWeaponManager from onInitialize),
//     on every peer when the Aircraft.loadout SyncVar changes (hook onLoadoutChanged -> WeaponManager_OnLoadoutChanged), and in the
//     spawn-menu preview (LoadoutSelector). SpawnWeapons runs RemoveWeapons, then LoadHardpointSet(hardpointSets[i],
//     loadout.weapons[i]) for each set, which calls HardpointSet.SpawnMounts(aircraft, mount) for a non-null, unrestricted mount.
//     LoadHardpointSet is the only caller of SpawnMounts, and SpawnMounts the only caller of Hardpoint.SpawnMount, so a prefix on
//     SpawnMounts sees every mount that any loadout source puts on an PB-264: the mission file, the mission editor and a saved
//     player loadout (SavedLoadout.CreateLoadout), the presets (AircraftParameters.StandardLoadouts / loadouts), the AI pick
//     (WeaponManager.SelectAIAircraftWeapons), the loadout menu (LoadoutSelector) and the network copy of any of them
//     (DefinitionWriters: Encyclopedia.IndexLookup, the same objects).
//   * SavedLoadout.SelectedMount.GetWeaponMount looks a key up in the set's weaponOptions first; when it is not there it logs
//     "Could not find <key> in HardpointSet:<set>." and falls back to Encyclopedia.WeaponLookup, so a mission file can force any
//     registered mount onto any set (the HardpointSet.weaponOptions tooltip says so; the fork's QA saw a mission file mount a
//     non-offered native mount this way).
//   * LoadHardpointSet already refuses a mount natively when the HQ restricts it: HardpointSet.RemoveMounts(), and the
//     aircraft.loadout entry is left as it is. The guard ends the same way.
// Rule (owned PB-264 only, PB264Plugin.IsOwned; every other aircraft takes the native path untouched): a mount is offered by a set
// when it is one of that set's non-null weaponOptions: the same object, or the same non-empty jsonKey (the game's loadout
// identity; GetWeaponMount resolves an option's key to that option, so a key match never admits the Encyclopedia fallback).
// Any other mount is not spawned: the prefix runs HardpointSet.RemoveMounts() (the native null-mount path) and
// skips SpawnMounts. aircraft.loadout (the networked SyncVar) is not changed, so a mission file and the editor keep what they
// say, and every peer that runs this DLL strips the same set. Mass, value and warheads follow the native accounting of an empty
// set (SpawnWeapons reads them from the spawned mounts and stations afterwards).
// The runtime still holds no option list: "offered" is whatever the bundle's HardpointSet.weaponOptions offer.
// Log: one warning per set and mount key per session ("logged once"); [Debug] VerboseLogging adds one line per strip.
// Switch: [Loadout] OfferedMountsOnly (default on); off = native (a mission file can force any registered mount).
// Cost: runs only inside SpawnWeapons (spawn, loadout change, preview), at most one compare per offered option.
using System;
using BepInEx.Configuration;
using HarmonyLib;

namespace PB264Runtime
{
    /// <summary>Offered-mounts-only guard for owned PB-264 aircraft (L33; design runtime switch list). See the file header.</summary>
    public static class PB264LoadoutGuard
    {
        /// <summary>[Loadout] OfferedMountsOnly. Null (not bound) counts as on.</summary>
        public static ConfigEntry<bool> OfferedMountsOnly;

        static bool initialized;
        static readonly System.Collections.Generic.HashSet<string>[] legacyOffered =
        {
            new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal),
            new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal),
            new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal),
        };

        internal static void RegisterLegacyOffered(int setIndex, string jsonKey)
        {
            if (setIndex >= 0 && setIndex < legacyOffered.Length && !string.IsNullOrEmpty(jsonKey))
                legacyOffered[setIndex].Add(jsonKey);
        }

        /// <summary>Mounts the guard refused on owned PB-264 aircraft this session (every refusal, logged or not).</summary>
        public static int StrippedCount { get; private set; }

        /// <summary>The last refusal as "set &lt;index&gt; &lt;set name&gt;: &lt;jsonKey&gt; (asset &lt;name&gt;) on &lt;aircraft&gt;", or null.</summary>
        public static string LastStripped { get; private set; }

        /// <summary>Called from the patch's Prepare (plugin Awake). Idempotent.</summary>
        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            OfferedMountsOnly = PB264Plugin.BindSwitch("Loadout", "OfferedMountsOnly", true,
                "PB-264 only: a loadout (mission file, preset, AI or player) can mount only what each hardpoint set offers; any other mount " +
                "is not spawned, the set stays empty, and it is logged once. Off = native (a mission file can force any registered mount " +
                "through the game's Encyclopedia fallback).");
        }

        /// <summary>True when <paramref name="mount"/> is one of the set's offered options (or null: an empty set is always allowed).
        /// Offered = a non-null entry of HardpointSet.weaponOptions that is the same object or has the same non-empty jsonKey. The
        /// jsonKey is the game's own loadout identity (mission files, SavedLoadout.GetWeaponMount, Encyclopedia.WeaponLookup): a key
        /// that an option carries always resolves to that option, so a key match never admits the Encyclopedia fallback, and a
        /// second instance of an offered asset is never refused.</summary>
        public static bool IsOffered(HardpointSet set, WeaponMount mount)
        {
            if (mount == null) return true;
            var options = set != null ? set.weaponOptions : null;
            if (options == null) return false;
            string key = mount.jsonKey;
            for (int i = 0; i < options.Count; i++)
            {
                var option = options[i];
                if (option == null) continue;
                if (option == mount) return true;
                if (!string.IsNullOrEmpty(key) && string.Equals(option.jsonKey, key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>True when the guard refuses this mount: switch on, an owned PB-264 and a mount the set does not offer.</summary>
        internal static bool ShouldStrip(HardpointSet set, Aircraft aircraft, WeaponMount mount)
        {
            if (mount == null || set == null) return false;
            if (!PB264Plugin.On(OfferedMountsOnly)) return false;
            if (!PB264Plugin.IsOwned(aircraft)) return false;
            if (IsOffered(set, mount)) return false;
            // Allow original bundle bay mounts from saved missions even after dropdowns upgrade to PB264_* packed sets.
            var sets = aircraft.weaponManager?.hardpointSets;
            if (sets != null && !string.IsNullOrEmpty(mount.jsonKey))
            {
                int idx = Array.IndexOf(sets, set);
                if (idx >= 0 && idx < legacyOffered.Length && legacyOffered[idx].Contains(mount.jsonKey))
                    return false;
            }
            return true;
        }

        /// <summary>The native null-mount path of WeaponManager.LoadHardpointSet (pylons hidden, set.weaponMount cleared), then the log.</summary>
        internal static void Strip(HardpointSet set, Aircraft aircraft, WeaponMount mount)
        {
            set.RemoveMounts();
            StrippedCount++;

            int index = -1;
            var sets = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
            if (sets != null) index = Array.IndexOf(sets, set);
            string setName = set.name ?? "?";
            string key = mount.jsonKey ?? "";
            string asset = mount.name ?? "";
            int offered = 0;
            if (set.weaponOptions != null) for (int i = 0; i < set.weaponOptions.Count; i++) if (set.weaponOptions[i] != null) offered++;
            var controller = PB264AircraftController.Get(aircraft);
            string who = controller != null ? controller.DisplayName : "PB-264 #" + aircraft.GetInstanceID();

            LastStripped = $"set {index} {setName}: {key} (asset {asset}) on {who}";
            PB264Log.WarnOnce("loadoutguard:" + index + ":" + key,
                $"loadout guard: hardpoint set {index} '{setName}' of {who} does not offer '{key}' (asset {asset}; {offered} offered " +
                "options), so it is not mounted and the set stays empty (only offered mounts: [Loadout] OfferedMountsOnly). The aircraft's loadout " +
                "entry is unchanged. Logged once per set and mount this session.");
            PB264Log.Verbose($"loadout guard: refused {LastStripped} (refusal {StrippedCount} this session).");
        }
    }

    /// <summary>HardpointSet.SpawnMounts(Aircraft aircraft, WeaponMount weaponMount) (public, void): the single point where any
    /// loadout's mount is spawned (only caller: WeaponManager.LoadHardpointSet inside SpawnWeapons). Skipping prefix for an owned
    /// PB-264 and a mount the set does not offer (PB264LoadoutGuard).</summary>
    [HarmonyPatch(typeof(HardpointSet), nameof(HardpointSet.SpawnMounts))]
    static class PB264Patch_LoadoutGuard
    {
        // Always applied: the OfferedMountsOnly switch is read in the body, so turning it on in game takes effect at the next
        // SpawnWeapons (spawn or loadout change).
        static bool Prepare()
        {
            PB264LoadoutGuard.EnsureInitialized();
            return true;
        }

        [HarmonyPriority(Priority.First)]
        static bool Prefix(HardpointSet __instance, Aircraft aircraft, NuclearOption.SavedMission.Loadout.Mount mount)
        {
            WeaponMount weaponMount = mount.WeaponMount;
            try
            {
                if (!PB264LoadoutGuard.ShouldStrip(__instance, aircraft, weaponMount)) return true;
                PB264LoadoutGuard.Strip(__instance, aircraft, weaponMount);
                return false;
            }
            catch (Exception e)
            {
                PB264Log.WarnOnce("loadoutguard:fail", "loadout guard failed; the native mount path is kept for this set: " + e);
                return true;
            }
        }
    }
}
