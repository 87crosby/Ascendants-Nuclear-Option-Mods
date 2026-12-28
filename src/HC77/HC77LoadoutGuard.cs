// HC77LoadoutGuard: offered-mounts-only loadout guard (lead ruling L4 of round r4b; read-back R4-09; QA r4 F-14 / n63; user ruling
// 2026-11-14 "Just don't let the plane equip anything it can't fit").
//
// Native facts (Assembly-CSharp 0.34.6, decompiled, read only):
//   * Every loadout reaches the airframe through WeaponManager.SpawnWeapons: at spawn (InitializeWeaponManager from onInitialize),
//     on every peer when the Aircraft.loadout SyncVar changes (hook onLoadoutChanged -> WeaponManager_OnLoadoutChanged), and in the
//     spawn-menu preview (LoadoutSelector). SpawnWeapons runs RemoveWeapons, then LoadHardpointSet(hardpointSets[i],
//     loadout.weapons[i]) for each set, which calls HardpointSet.SpawnMounts(aircraft, mount) for a non-null, unrestricted mount.
//     LoadHardpointSet is the only caller of SpawnMounts, and SpawnMounts the only caller of Hardpoint.SpawnMount, so a prefix on
//     SpawnMounts sees every mount that any loadout source puts on an HC-77: the mission file, the mission editor and a saved
//     player loadout (SavedLoadout.CreateLoadout), the presets (AircraftParameters.StandardLoadouts / loadouts), the AI pick
//     (WeaponManager.SelectAIAircraftWeapons), the loadout menu (LoadoutSelector) and the network copy of any of them
//     (DefinitionWriters: Encyclopedia.IndexLookup, the same objects).
//   * SavedLoadout.SelectedMount.GetWeaponMount looks a key up in the set's weaponOptions first; when it is not there it logs
//     "Could not find <key> in HardpointSet:<set>." and falls back to Encyclopedia.WeaponLookup, so a mission file can force any
//     registered mount onto any set (the HardpointSet.weaponOptions tooltip says so). QA r4 n63 mounted a non-offered native cargo
//     mount on the Mission Bay this way.
//   * LoadHardpointSet already refuses a mount natively when the HQ restricts it: HardpointSet.RemoveMounts(), and the
//     aircraft.loadout entry is left as it is. The guard ends the same way.
// Rule (owned HC-77 only, HC77Plugin.IsOwned; every other aircraft takes the native path untouched): a mount is offered by a set
// when it is one of that set's non-null weaponOptions: the same object, or the same non-empty jsonKey (the game's loadout
// identity; GetWeaponMount resolves an option's key to that option, so a key match never admits the Encyclopedia fallback).
// Any other mount is not spawned: the prefix runs HardpointSet.RemoveMounts() (the native null-mount path) and
// skips SpawnMounts. aircraft.loadout (the networked SyncVar) is not changed, so a mission file and the editor keep what they
// say, and every peer that runs this DLL strips the same set. Mass, value and warheads follow the native accounting of an empty
// set (SpawnWeapons reads them from the spawned mounts and stations afterwards).
// The runtime still holds no option list: "offered" is whatever the bundle's HardpointSet.weaponOptions offer.
// Log: one warning per set and mount key per session (L4 "logged once"); [Debug] VerboseLogging adds one line per strip.
// Switch: [Loadout] OfferedMountsOnly (default on); off = native (a mission file can force any registered mount).
// R3 (lane runtime-A2, patch #17 HardpointSet.SpawnMounts, HardpointSet.cs:35): class renamed HC77Patch_P17_LoadoutGuard; the prefix
// returns at once when an earlier prefix skipped the original (__runOriginal false: no action); the decision is HC77LoadoutLogic; a
// refused Armory-owned key (pallet prefix + B<n> or the own key namespace) is logged as "Armory-pending" (ruling R2-L2: sets 6-10 have
// 0 native options until the Armory 1.3.0 ops add theirs), never as a contract failure.
// Cost: runs only inside SpawnWeapons (spawn, loadout change, preview), at most one compare per offered option.
using System;
using BepInEx.Configuration;
using HarmonyLib;
using HC77Runtime.Logic;

namespace HC77Runtime
{
    /// <summary>Offered-mounts-only guard for owned HC-77 aircraft (lead ruling L4). See the file header.</summary>
    public static class HC77LoadoutGuard
    {
        /// <summary>[Loadout] OfferedMountsOnly. Null (not bound) counts as on.</summary>
        public static ConfigEntry<bool> OfferedMountsOnly;

        static bool initialized;

        /// <summary>Mounts the guard refused on owned HC-77 aircraft this session (every refusal, logged or not).</summary>
        public static int StrippedCount { get; private set; }

        /// <summary>The last refusal as "set &lt;index&gt; &lt;set name&gt;: &lt;jsonKey&gt; (asset &lt;name&gt;) on &lt;aircraft&gt;", or null.</summary>
        public static string LastStripped { get; private set; }

        /// <summary>Called from the patch's Prepare (plugin Awake). Idempotent.</summary>
        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            OfferedMountsOnly = HC77Plugin.BindSwitch("Loadout", "OfferedMountsOnly", true,
                "HC-77 only: a loadout (mission file, preset, AI or player) can mount only what each hardpoint set offers; any other mount " +
                "is not spawned, the set stays empty, and it is logged once. Off = native (a mission file can force any registered mount " +
                "through the game's Encyclopedia fallback).");
        }

        /// <summary>True when <paramref name="mount"/> is one of the set's offered options (or null: an empty set is always allowed).
        /// Offered = a non-null entry of HardpointSet.weaponOptions that is the same object or has the same non-empty jsonKey. The
        /// jsonKey is the game's own loadout identity (mission files, SavedLoadout.GetWeaponMount, Encyclopedia.WeaponLookup): a key
        /// that an option carries always resolves to that option, so a key match never admits the Encyclopedia fallback, and a
        /// second instance of an offered asset is never refused.</summary>
        public static bool IsOffered(HardpointSet set, WeaponMount mount) =>
            HC77LoadoutLogic.IsOffered(set != null ? set.weaponOptions : null, mount, KeyOf);

        static readonly Func<WeaponMount, string> KeyOf = m => m != null ? m.jsonKey : null;

        /// <summary>Refusals of Armory-owned keys this session (R2-L2 "Armory-pending").</summary>
        public static int PendingCount { get; private set; }

        /// <summary>The guard decision for one SpawnMounts call (HC77LoadoutLogic.Decide).</summary>
        internal static HC77LoadoutLogic.Verdict Decide(HardpointSet set, Aircraft aircraft, WeaponMount mount, bool runOriginal)
        {
            if (set == null) return HC77LoadoutLogic.Verdict.Allowed;
            var cfg = HC77Plugin.ConfigFor(aircraft);
            var s = HC77LoadoutLogic.Settings.From(cfg);
            return HC77LoadoutLogic.Decide(s, HC77Plugin.On(OfferedMountsOnly), cfg != null, runOriginal, set.weaponOptions, mount, KeyOf);
        }

        /// <summary>True when the guard refuses this mount: switch on, an owned HC-77 and a mount the set does not offer.</summary>
        internal static bool ShouldStrip(HardpointSet set, Aircraft aircraft, WeaponMount mount)
        {
            if (mount == null || set == null) return false;
            if (!HC77Plugin.On(OfferedMountsOnly)) return false;
            if (!HC77Plugin.IsOwned(aircraft)) return false;
            return !IsOffered(set, mount);
        }

        /// <summary>The native null-mount path of WeaponManager.LoadHardpointSet (pylons hidden, set.weaponMount cleared), then the log.</summary>
        internal static void Strip(HardpointSet set, Aircraft aircraft, WeaponMount mount, bool armoryPending = false)
        {
            set.RemoveMounts();
            StrippedCount++;
            if (armoryPending) PendingCount++;

            int index = -1;
            var sets = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
            if (sets != null) index = Array.IndexOf(sets, set);
            string setName = set.name ?? "?";
            string key = mount.jsonKey ?? "";
            string asset = mount.name ?? "";
            int offered = 0;
            if (set.weaponOptions != null) for (int i = 0; i < set.weaponOptions.Count; i++) if (set.weaponOptions[i] != null) offered++;
            var controller = HC77AircraftController.Get(aircraft);
            string who = controller != null ? controller.DisplayName : "HC-77 #" + aircraft.GetInstanceID();

            LastStripped = $"set {index} {setName}: {key} (asset {asset}) on {who}" + (armoryPending ? " [Armory-pending]" : "");
            if (armoryPending)
            {
                HC77Log.InfoOnce("loadoutguard:" + index + ":" + key,
                    $"loadout guard: hardpoint set {index} '{setName}' of {who} does not offer '{key}' yet: Armory-pending (R2-L2; the Armory " +
                    "ops add the HC-77 targets of this mount to the set). Not mounted, set stays empty; logged once per set and mount this session.");
                HC77Log.Verbose($"loadout guard: refused {LastStripped} (refusal {StrippedCount} this session).");
                return;
            }
            HC77Log.WarnOnce("loadoutguard:" + index + ":" + key,
                $"loadout guard: hardpoint set {index} '{setName}' of {who} does not offer '{key}' (asset {asset}; {offered} offered " +
                "options), so it is not mounted and the set stays empty (only offered mounts, lead ruling L4). The aircraft's loadout " +
                "entry is unchanged. Logged once per set and mount this session.");
            HC77Log.Verbose($"loadout guard: refused {LastStripped} (refusal {StrippedCount} this session).");
        }
    }

    /// <summary>HardpointSet.SpawnMounts(Aircraft aircraft, WeaponMount weaponMount) (public, void): the single point where any
    /// loadout's mount is spawned (only caller: WeaponManager.LoadHardpointSet inside SpawnWeapons). Skipping prefix for an owned
    /// HC-77 and a mount the set does not offer (HC77LoadoutGuard).</summary>
    [HarmonyPatch(typeof(HardpointSet), nameof(HardpointSet.SpawnMounts))]
    static class HC77Patch_P17_LoadoutGuard
    {
        // Always applied: the OfferedMountsOnly switch is read in the body, so turning it on in game takes effect at the next
        // SpawnWeapons (spawn or loadout change).
        static bool Prepare()
        {
            HC77LoadoutGuard.EnsureInitialized();
            return true;
        }

        [HarmonyPriority(Priority.First)]
        static bool Prefix(HardpointSet __instance, Aircraft aircraft, NuclearOption.SavedMission.Loadout.Mount mount, bool __runOriginal)
        {
            WeaponMount weaponMount = mount.WeaponMount;
            if (!__runOriginal) return false;   // an earlier prefix skipped SpawnMounts: no action
            try
            {
                var v = HC77LoadoutGuard.Decide(__instance, aircraft, weaponMount, true);
                if (v == HC77LoadoutLogic.Verdict.Allowed) return true;
                HC77LoadoutGuard.Strip(__instance, aircraft, weaponMount, v == HC77LoadoutLogic.Verdict.RefusedArmoryPending);
                return false;
            }
            catch (Exception e)
            {
                HC77Log.WarnOnce("loadoutguard:fail", "loadout guard failed; the native mount path is kept for this set: " + e);
                return true;
            }
        }
    }
}
