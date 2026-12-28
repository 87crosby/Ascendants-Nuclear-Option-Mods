// OA190LoadoutGuard: two loadout rules for owned OA-190 aircraft, both applied at the single native spawn point of a mount.
//  (1) L4 AI rocket rule (USER RULING 2026-11-24 "Native pod, no laser"; DECISIONS.md L4): the native RocketPod1_single is laser-guided,
//      and CombatAI.LookForMissileTargets (CombatAI.cs:188) calls aircraft.GetLaserDesignator().GetMaxTargets() for laser-guided weapons,
//      which throws on a OA-190 (no designator, L5). The rocket preset is player-only and is not in AircraftParameters.StandardLoadouts
//      (FactionHQ.DeployAIAircraft picks AI loadouts only from there, AircraftParameters.cs:115-141), but a mission file can still give an
//      AI-controlled OA190 rockets. Then the wing set spawns the light bomb (bomb_125_single) instead, or stays empty (Clean patrol) when
//      the set offers no bomb or the HQ restricts it. A loadout change only: no weapon behaviour, guidance or targeting code is touched.
//      AI-controlled = networked and no Player (WeaponManager.SpawnWeapons itself reads aircraft.Player at this point, :350/:373);
//      player aircraft and the never-networked spawn-menu preview are never touched.
//      Switch [Loadout] AIRocketSwap (default on). The aircraft's loadout entry (the networked SyncVar / mission object) is not
//      written: every peer running this DLL makes the same deterministic swap, and mission data stays as authored.
//  (2) Offered-mounts-only (forked; [Loadout] OfferedMountsOnly, default on): a mount that the set does not offer is not spawned.
//  OA-190 r2 (DECISIONS L14, CI-109 nit N1): the guarded stores are OA190Names.AiForbiddenWingMounts (design weapons.aiLoadoutGuard
//      UNION the L14 floor in tools/make_names.py: RocketPod1_single (laser), gunpod_20mm (the native gun_20mm_pod) and bomb_500_single,
//      player-only until an AI take-off + landing case with them has flown). An AI-controlled OA-190 given one of them on the carrier set
//      (OA190Names.WingSet) carries the first AI-safe store of OA190Names.LightBombMounts (design preference order) that the set offers
//      and the HQ does not restrict, else a clean station. The [Loadout] AIRocketSwap description names every guarded store and the
//      replacement list (it is built from the generated lists, so it never goes stale). The switch key is kept (QA reads it).
// Native facts (Assembly-CSharp 0.34.6, decompiled, read only):
//   * Every loadout reaches the airframe through WeaponManager.SpawnWeapons: at spawn (InitializeWeaponManager from onInitialize),
//     on every peer when the Aircraft.loadout SyncVar changes (hook onLoadoutChanged -> WeaponManager_OnLoadoutChanged), and in the
//     spawn-menu preview (LoadoutSelector). SpawnWeapons runs RemoveWeapons, then LoadHardpointSet(hardpointSets[i],
//     loadout.weapons[i]) for each set, which calls HardpointSet.SpawnMounts(aircraft, mount) for a non-null, unrestricted mount.
//     LoadHardpointSet is the only caller of SpawnMounts, and SpawnMounts the only caller of Hardpoint.SpawnMount, so a prefix on
//     SpawnMounts sees every mount that any loadout source puts on an OA-190: the mission file, the mission editor and a saved
//     player loadout (SavedLoadout.CreateLoadout), the presets (AircraftParameters.StandardLoadouts / loadouts), the AI pick
//     (WeaponManager.SelectAIAircraftWeapons), the loadout menu (LoadoutSelector) and the network copy of any of them
//     (DefinitionWriters: Encyclopedia.IndexLookup, the same objects).
//   * SavedLoadout.SelectedMount.GetWeaponMount looks a key up in the set's weaponOptions first; when it is not there it logs
//     "Could not find <key> in HardpointSet:<set>." and falls back to Encyclopedia.WeaponLookup, so a mission file can force any
//     registered mount onto any set (the HardpointSet.weaponOptions tooltip says so; the fork's QA saw a mission file mount a
//     non-offered native mount this way).
//   * LoadHardpointSet already refuses a mount natively when the HQ restricts it: HardpointSet.RemoveMounts(), and the
//     aircraft.loadout entry is left as it is. The guard ends the same way.
// Rule (owned OA-190 only, OA190Plugin.IsOwned; every other aircraft takes the native path untouched): a mount is offered by a set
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

namespace OA190Runtime
{
    /// <summary>Offered-mounts-only guard for owned OA-190 aircraft (L33; design runtime switch list). See the file header.</summary>
    public static class OA190LoadoutGuard
    {
        /// <summary>[Loadout] OfferedMountsOnly. Null (not bound) counts as on.</summary>
        public static ConfigEntry<bool> OfferedMountsOnly;

        static bool initialized;

        /// <summary>Mounts the guard refused on owned OA-190 aircraft this session (every refusal, logged or not).</summary>
        public static int StrippedCount { get; private set; }

        /// <summary>The last refusal as "set &lt;index&gt; &lt;set name&gt;: &lt;jsonKey&gt; (asset &lt;name&gt;) on &lt;aircraft&gt;", or null.</summary>
        public static string LastStripped { get; private set; }

        /// <summary>[Loadout] AIRocketSwap (L4 user ruling). Null (not bound) counts as on.</summary>
        public static ConfigEntry<bool> AIRocketSwap;

        /// <summary>AI rocket swaps this session (bombs or clean) and the last one as text (telemetry / QA).</summary>
        public static int AiSwapCount { get; private set; }
        public static string LastAiSwap { get; private set; }

        /// <summary>Called from the patch's Prepare (plugin Awake). Idempotent.</summary>
        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            AIRocketSwap = OA190Plugin.BindSwitch("Loadout", "AIRocketSwap", true, AiSwapDescription());
            OfferedMountsOnly = OA190Plugin.BindSwitch("Loadout", "OfferedMountsOnly", true,
                "OA-190 only: a loadout (mission file, preset, AI or player) can mount only what each hardpoint set offers; any other mount " +
                "is not spawned, the set stays empty, and it is logged once. Off = native (a mission file can force any registered mount " +
                "through the game's Encyclopedia fallback).");
        }

        /// <summary>The [Loadout] AIRocketSwap description (CI-109 nit N1: it names every guarded store and the AI-safe replacement list,
        /// both read from the generated OA190Names lists, so it never goes stale against the design).</summary>
        internal static string AiSwapDescription() => OA190LoadoutGuardLogic.AiSwapDescription(OA190Names.AiForbiddenWingMounts, OA190Names.LightBombMounts);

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

        /// <summary>L4 / L14 AI store rule. Returns the mount to spawn: the same mount (keep), the first offered, unrestricted AI-safe store
        /// (swap), or null (clean).</summary>
        internal static WeaponMount AiRocketRule(HardpointSet set, Aircraft aircraft, WeaponMount mount, out OA190LoadoutAction action)
        {
            action = OA190LoadoutAction.Keep;
            if (mount == null || set == null || aircraft == null) return mount;
            if (!OA190Plugin.On(AIRocketSwap) || !OA190Plugin.IsOwned(aircraft)) return mount;
            var sets = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
            int index = sets != null ? Array.IndexOf(sets, set) : -1;
            // AI-safe replacement: the first OA190Names.LightBombMounts entry (design preference order) that the set offers and the HQ
            // does not restrict (L14); none offered -> clean; offered but every one restricted -> clean
            WeaponMount bomb = null;
            bool anyOffered = false;
            var hq = aircraft.NetworkHQ;
            var safe = OA190Names.LightBombMounts;
            if (set.weaponOptions != null)
                for (int k = 0; k < safe.Length && bomb == null; k++)
                    for (int i = 0; i < set.weaponOptions.Count; i++)
                    {
                        var o = set.weaponOptions[i];
                        if (o == null || !string.Equals(o.jsonKey, safe[k], StringComparison.Ordinal)) continue;
                        anyOffered = true;
                        bool r = hq != null && hq.restrictedWeapons != null && hq.restrictedWeapons.Contains(o.name);
                        if (!r) { bomb = o; break; }
                    }
            bool restricted = bomb == null && anyOffered;
            action = OA190LoadoutGuardLogic.Decide(aircraft.networked, aircraft.Player != null, index, OA190Config.LoadoutGuard.WingSet,
                mount.jsonKey, OA190Names.AiForbiddenWingMounts, anyOffered, restricted);
            if (action == OA190LoadoutAction.Keep) return mount;
            AiSwapCount++;
            var controller = OA190AircraftController.Get(aircraft);
            string who = controller != null ? controller.DisplayName : "OA-190 #" + aircraft.GetInstanceID();
            LastAiSwap = $"{who}: set {index} {mount.jsonKey} -> {(action == OA190LoadoutAction.SwapToBombs ? bomb.jsonKey : "clean")}";
            OA190Log.InfoOnce("loadoutguard:ai:" + action + ":" + mount.jsonKey, "AI loadout guard (L14): " + LastAiSwap +
                " (an AI-controlled OA-190 does not carry " + OA190LoadoutGuardLogic.Join(OA190Names.AiForbiddenWingMounts, ", ", "none") +
                "; logged once per store and action this session).");
            OA190Log.Verbose("AI loadout guard: " + LastAiSwap + $" (swap {AiSwapCount}).");
            return action == OA190LoadoutAction.SwapToBombs ? bomb : null;
        }

        /// <summary>True when the guard refuses this mount: switch on, an owned OA-190 and a mount the set does not offer.</summary>
        internal static bool ShouldStrip(HardpointSet set, Aircraft aircraft, WeaponMount mount)
        {
            if (mount == null || set == null) return false;
            if (!OA190Plugin.On(OfferedMountsOnly)) return false;
            if (!OA190Plugin.IsOwned(aircraft)) return false;
            return !IsOffered(set, mount);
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
            var controller = OA190AircraftController.Get(aircraft);
            string who = controller != null ? controller.DisplayName : "OA-190 #" + aircraft.GetInstanceID();

            LastStripped = $"set {index} {setName}: {key} (asset {asset}) on {who}";
            OA190Log.WarnOnce("loadoutguard:" + index + ":" + key,
                $"loadout guard: hardpoint set {index} '{setName}' of {who} does not offer '{key}' (asset {asset}; {offered} offered " +
                "options), so it is not mounted and the set stays empty (only offered mounts: [Loadout] OfferedMountsOnly). The aircraft's loadout " +
                "entry is unchanged. Logged once per set and mount this session.");
            OA190Log.Verbose($"loadout guard: refused {LastStripped} (refusal {StrippedCount} this session).");
        }
    }

    /// <summary>HardpointSet.SpawnMounts(Aircraft aircraft, WeaponMount weaponMount) (public, void): the single point where any
    /// loadout's mount is spawned (only caller: WeaponManager.LoadHardpointSet inside SpawnWeapons). Skipping prefix for an owned
    /// OA-190 and a mount the set does not offer (OA190LoadoutGuard).</summary>
    [HarmonyPatch(typeof(HardpointSet), nameof(HardpointSet.SpawnMounts))]
    static class OA190Patch_LoadoutGuard
    {
        // Always applied: the OfferedMountsOnly switch is read in the body, so turning it on in game takes effect at the next
        // SpawnWeapons (spawn or loadout change).
        static bool Prepare()
        {
            OA190LoadoutGuard.EnsureInitialized();
            return true;
        }

        [HarmonyPriority(Priority.First)]
        static bool Prefix(HardpointSet __instance, Aircraft aircraft, ref NuclearOption.SavedMission.Loadout.Mount mount)
        {
            try
            {
                WeaponMount weaponMount = mount.WeaponMount;
                var replaced = OA190LoadoutGuard.AiRocketRule(__instance, aircraft, weaponMount, out var action);
                if (action == OA190LoadoutAction.SwapToClean)
                {
                    __instance.RemoveMounts();   // the native null-mount path of LoadHardpointSet (WeaponManager.cs:444-446)
                    return false;
                }
                if (!ReferenceEquals(replaced, weaponMount)) { mount = NuclearOption.SavedMission.Loadout.Mount.FromWeaponMountSafe(replaced); weaponMount = replaced; }
                if (!OA190LoadoutGuard.ShouldStrip(__instance, aircraft, weaponMount)) return true;
                OA190LoadoutGuard.Strip(__instance, aircraft, weaponMount);
                return false;
            }
            catch (Exception e)
            {
                OA190Log.WarnOnce("loadoutguard:fail", "loadout guard failed; the native mount path is kept for this set: " + e);
                return true;
            }
        }
    }
}
