// HC77HangarGuard: the HC-77 spawns only from the XL hangar (user, 2026-12-23: "make it spawn in the XL hangar"). It replaces the runway
// spawn of ruling D3 (HC77SpawnRelocation, up to 0.5.1): on game 0.35 an AI pilot left there tried to taxi back to the runway start behind it.
// 74 m long, 72 m span, 20.8 m tall: no hangar of the game holds it (hangar_med: door 45.78 m wide, 8.0 m high). XL-Hangar's hangar_xl
// has a door 120 m wide and 32 m high. The bundle keeps its hangar_med registration because hangar_xl offers what the base's stock
// hangars list; this guard then takes the HC-77 out of every hangar that is not hangar_xl. The spawn itself is the game's own.
// Same rule and code as the Il-76, MC-36, Tu-95 and Y-20 (user ruling 2026-11-20 "Hide it there"); only the names, the texts and the
// logging helpers differ. The decision lives in Logic/HC77HangarGuardRules.cs (pure; offline logic test).
//
// Native facts (MC-36 r074 decompile of Assembly-CSharp, read only):
//   * Hangar.GetAvailableAircraft() (public) returns the private serialized availableAircraft array ITSELF (Array.Empty when
//     attachedUnit.disabled). Its only native caller is Airbase.GetAvailableAircraft (a union over the non-disabled hangars), and that
//     one's only caller is AircraftSelectionMenu.Refresh: the spawn-menu list. CanFlyAircraft (= list contains) gates buy, requisition
//     and Fly.
//   * Hangar.CanSpawnAircraft(definition) (public) = Available && availableAircraft.Contains(definition). Callers:
//     Airbase.CanSpawnAircraft (client Fly pre-check; server AI FactionHQ.DeployAIAircraft) and [Server] Hangar.TrySpawnAircraft as its
//     first test, before Hangar.SpawnAircraft and before the airframe (player) or HQ supply (AI) is charged.
//   * Mission air starts, mission-placed, editor and encyclopedia aircraft spawn through Spawner.SpawnAircraft with spawningHangar null
//     and reach neither method.
//
// Other plugins on these paths: XL-Hangar 1.0.0 (local.nuclearoption.xlhangar) postfixes both methods (default priority). At a hangar
// whose attachedUnit.definition.jsonKey is "hangar_xl" it REPLACES both results with its HeavyList, built from the RAW availableAircraft
// arrays of that base's stock hangars; at a stock hangar it only lowers CanSpawnAircraft. So the raw arrays are never written here.
// Every other known plugin only lowers or filters results for its own aircraft, so the guard commutes with them. The owners actually
// present are logged once at startup.
//
// Rule ([Hangar] XLHangarOnly on, the default): at every hangar that is not hangar_xl (hangar_med, other stock hangars, carriers,
// ships, helipads) the HC-77 (definition jsonKey "HC77") is not listed (a NEW array without it) and CanSpawnAircraft is false.
// hangar_xl results are never touched. Both postfixes run last (Priority.Last, HarmonyAfter XL-Hangar) and only ever remove the HC-77.
// Other aircraft keep the native path. Off = native plus XL-Hangar routing (a base without a working XL hangar then spawns the HC-77
// inside a stock hangar it does not fit).
// Fail closed: if the decision itself throws while the switch is on, the HC-77 is hidden and refused at that hangar too, hangar_xl
// included (one warning). With the switch off the answer is kept. VerifyApplied (called by HC77Plugin after the patch loop) logs an
// error if either postfix is not in place.
// Without XL-Hangar no hangar offers the HC-77: it flies only from mission air starts and mission-placed aircraft (one startup line).
// Multiplayer: each peer filters its own menu with its own DLL and switch; the host's decides spawns (TrySpawnAircraft runs on the
// server). Every peer needs this runtime and XL-Hangar.
// Decision first, logging second: the result is set before the once-per-airbase log line, and that line has its own try/catch, so a
// logging failure can never let the HC-77 back into a stock hangar.
// Cost: CanSpawnAircraft does one ordinal compare for any other aircraft (the AI polls every few seconds per airbase and type).
// GetAvailableAircraft does one pass per spawn-menu refresh and allocates an array only when a stock hangar lists the HC-77. There is
// no per-frame path.
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace HC77Runtime
{
    /// <summary>Stock-hangar guard: the HC-77 is listed and spawned only by XL-Hangar's hangar_xl. See the file header.</summary>
    public static class HC77HangarGuard
    {
        /// <summary>[Hangar] XLHangarOnly. Null (not bound) counts as on.</summary>
        public static ConfigEntry<bool> XLHangarOnly;

        /// <summary>XL-Hangar's postfixes were on both Hangar methods at startup. Information only: the rule is the same either way.</summary>
        public static bool XLHangarLoaded { get; private set; }

        /// <summary>Stock-hangar lists the HC-77 was removed from, and CanSpawnAircraft answers lowered to false, this session.</summary>
        public static int HiddenCount { get; private set; }
        public static int RefusedCount { get; private set; }

        static bool initialized;
        /// <summary>Airbase (or hangar) InstanceID -> hangar_xl count when its line was logged.</summary>
        static readonly Dictionary<int, int> loggedAirbases = new Dictionary<int, int>();
        static readonly Predicate<AircraftDefinition> IsHC77Definition = IsHC77;   // allocated once

        internal static bool Enabled => HC77Plugin.On(XLHangarOnly);

        /// <summary>Called from both patches' Prepare (plugin Awake). Idempotent, and it never throws, so Prepare always returns true and
        /// the two patch classes are applied together. The soft BepInDependency on XL-Hangar means that XL's Awake (PatchAll) has
        /// already run when XL-Hangar is installed.</summary>
        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            try
            {
                XLHangarOnly = HC77Plugin.BindSwitch("Hangar", "XLHangarOnly", true,
                    "HC-77 only: the HC-77 (72 m span, 20.8 m tall) does not fit the game's own hangars, so only XL-Hangar heavy hangars " +
                    "(hangar_xl) list and spawn it; every other hangar (hangar_med, other stock hangars, carriers, ships, helipads) hides and " +
                    "refuses it, for players and AI. Without XL-Hangar no airbase offers it. Mission air starts and mission-placed HC-77 " +
                    "aircraft are not affected. Off = native (a base without a working XL hangar spawns the HC-77 inside a stock hangar it " +
                    "does not fit).");
            }
            catch (Exception e)
            {
                HC77Log.WarnOnce("hangarguard:bind", "hangar guard: binding [Hangar] XLHangarOnly failed (" + e.Message + "); the guard stays on.");
            }
            try
            {
                string listOwners = Owners(typeof(Hangar), nameof(Hangar.GetAvailableAircraft), out bool xlList);
                string spawnOwners = Owners(typeof(Hangar), nameof(Hangar.CanSpawnAircraft), out bool xlSpawn);
                XLHangarLoaded = xlList && xlSpawn;
                if (!Enabled)
                    HC77Log.Info("hangar guard: off ([Hangar] XLHangarOnly = false). A base without a working XL hangar may spawn the HC-77 " +
                                 "inside a stock hangar it does not fit (72 m span, 20.8 m tall).");
                else if (XLHangarLoaded)
                    HC77Log.Info("hangar guard: on. Only XL-Hangar heavy hangars (hangar_xl) list and spawn the HC-77; every other hangar " +
                                 "hides and refuses it, for players and AI. XL-Hangar loaded. Mission air starts are not affected.");
                else
                    HC77Log.Warn("hangar guard: on, but XL-Hangar (" + HC77HangarGuardRules.XLHangarGuid + ") is not loaded, so no airbase offers " +
                                 "the HC-77: it flies only from mission air starts and mission-placed aircraft. Install XL-Hangar, or set [Hangar] " +
                                 "XLHangarOnly = false (the HC-77 then spawns inside stock hangars it does not fit).");
                HC77Log.Info("hangar guard: other patch owners at startup: Hangar.GetAvailableAircraft [" + listOwners +
                             "], Hangar.CanSpawnAircraft [" + spawnOwners +
                             "], Hangar.TrySpawnAircraft [" + Owners(typeof(Hangar), "TrySpawnAircraft", out _) +
                             "], Hangar.SpawnAircraft [" + Owners(typeof(Hangar), "SpawnAircraft", out _) +
                             "], Airbase.TrySpawnAircraft [" + Owners(typeof(Airbase), "TrySpawnAircraft", out _) + "].");
            }
            catch (Exception e)
            {
                HC77Log.WarnOnce("hangarguard:detect", "hangar guard: startup detection failed (" + e.Message + "); the guard works the same either way.");
            }
        }

        /// <summary>Called by HC77Plugin after its patch loop: logs an error if either guard postfix is missing (the startup "on" line
        /// is written from Prepare, before Harmony applies the patch). Never throws.</summary>
        internal static void VerifyApplied()
        {
            try
            {
                bool list = OwnedByUs(nameof(Hangar.GetAvailableAircraft)), spawn = OwnedByUs(nameof(Hangar.CanSpawnAircraft));
                if (list && spawn) return;
                HC77Log.Error("hangar guard: NOT fully applied (Hangar.GetAvailableAircraft " + (list ? "patched" : "MISSING") +
                              ", Hangar.CanSpawnAircraft " + (spawn ? "patched" : "MISSING") + "). The HC-77 may be listed or spawned " +
                              "inside a stock hangar it does not fit; see the patch-class error above.");
            }
            catch (Exception e)
            {
                HC77Log.WarnOnce("hangarguard:verify", "hangar guard: patch check failed (" + e.Message + ").");
            }
        }

        /// <summary>True when this plugin owns a patch on Hangar.<paramref name="method"/>; any failure (e.g. an ambiguous overload after
        /// a game update) counts as missing.</summary>
        static bool OwnedByUs(string method)
        {
            try
            {
                var original = AccessTools.Method(typeof(Hangar), method);
                var info = original != null ? Harmony.GetPatchInfo(original) : null;
                if (info == null) return false;
                foreach (var owner in info.Owners)
                    if (string.Equals(owner, HC77Config.HarmonyId, StringComparison.Ordinal)) return true;
                return false;
            }
            catch { return false; }
        }

        /// <summary>The Harmony owners other than this plugin already patching <paramref name="type"/>.<paramref name="method"/>
        /// (comma-separated; "none"), and whether XL-Hangar is one of them.</summary>
        static string Owners(Type type, string method, out bool xl)
        {
            xl = false;
            MethodInfo original;
            try { original = AccessTools.Method(type, method); }
            catch (Exception e) { return "? (" + e.GetType().Name + ")"; }   // e.g. an ambiguous overload after a game update
            var info = original != null ? Harmony.GetPatchInfo(original) : null;
            if (info == null) return "none";
            var names = new List<string>();
            foreach (var owner in info.Owners)
            {
                if (string.Equals(owner, HC77Config.HarmonyId, StringComparison.Ordinal)) continue;
                if (string.Equals(owner, HC77HangarGuardRules.XLHangarGuid, StringComparison.Ordinal)) xl = true;
                names.Add(owner);
            }
            return names.Count == 0 ? "none" : string.Join(", ", names);
        }

        /// <summary>The HC-77 definition: UnitDefinition.jsonKey == "HC77" (ordinal; never a display name). Definitions are assets, so
        /// this deliberately does not use HC77Plugin.IsOwned (scene instances only).</summary>
        public static bool IsHC77(UnitDefinition definition) =>
            definition != null && string.Equals(definition.jsonKey, HC77HangarGuardRules.AircraftKey, StringComparison.Ordinal);

        /// <summary>hangar.attachedUnit.definition.jsonKey, or null. Unity null checks (no ?. on Unity objects).</summary>
        public static string HangarUnitKey(Hangar hangar)
        {
            if (hangar == null) return null;
            Unit unit = hangar.attachedUnit;
            if (unit == null) return null;
            UnitDefinition definition = unit.definition;
            return definition != null ? definition.jsonKey : null;
        }

        /// <summary>XL-Hangar's own test (Plugin.IsHeavy): attachedUnit.definition.jsonKey == "hangar_xl".</summary>
        public static bool IsXLHangar(Hangar hangar) =>
            string.Equals(HangarUnitKey(hangar), HC77HangarGuardRules.XLHangarUnitKey, StringComparison.Ordinal);

        /// <summary>The list the hangar offers after the guard: the same reference unless a stock hangar lists the HC-77.</summary>
        internal static AircraftDefinition[] Filter(Hangar hangar, AircraftDefinition[] list)
        {
            if (list == null || list.Length == 0) return list;
            if (!HC77HangarGuardRules.Blocks(Enabled, HangarUnitKey(hangar), HC77HangarGuardRules.AircraftKey)) return list;   // hangar_xl, or off
            return HC77HangarGuardRules.Without(list, IsHC77Definition);
        }

        /// <summary>True when the guard refuses this spawn: the HC-77 at a hangar that is not hangar_xl, with the switch on.</summary>
        internal static bool Refuses(Hangar hangar, AircraftDefinition definition)
        {
            if (!IsHC77(definition)) return false;                   // every other aircraft: one compare
            return HC77HangarGuardRules.Blocks(Enabled, HangarUnitKey(hangar), definition.jsonKey);
        }

        /// <summary>Fail closed for the list, used only when the decision threw: with the switch on, drops every HC-77 entry (also at
        /// hangar_xl). With the switch off, or if this also throws (nothing can identify the HC-77 then), the list is returned as is.
        /// Never throws.</summary>
        internal static AircraftDefinition[] FailClosedList(AircraftDefinition[] list)
        {
            try
            {
                if (!HC77HangarGuardRules.BlocksFailClosed(Enabled, HC77HangarGuardRules.AircraftKey)) return list;
                var kept = HC77HangarGuardRules.Without(list, IsHC77Definition);
                if (!ReferenceEquals(kept, list)) HiddenCount++;
                return kept;
            }
            catch { return list; }
        }

        /// <summary>Fail closed for a spawn, used only when the decision threw: true (refuse) for the HC-77 with the switch on, also at
        /// hangar_xl. Any other aircraft, the switch off, or a second failure: false (the answer is kept). Never throws.</summary>
        internal static bool FailClosedRefuses(AircraftDefinition definition)
        {
            try
            {
                if (!IsHC77(definition) || !HC77HangarGuardRules.BlocksFailClosed(Enabled, definition.jsonKey)) return false;
                RefusedCount++;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Counts, and logs one line per airbase object (per mission), again only when its hangar_xl count changes (XL-Hangar
        /// places its hangar 2 s or more after mission start). Called only AFTER the result is set, and it never throws.</summary>
        internal static void Note(Hangar hangar, bool refused)
        {
            try
            {
                if (refused) RefusedCount++; else HiddenCount++;
                Airbase airbase = hangar != null ? hangar.parentAirbase : null;
                int id = airbase != null ? airbase.GetInstanceID() : (hangar != null ? hangar.GetInstanceID() : 0);
                List<Hangar> hangars = airbase != null ? airbase.hangars : null;
                int xl = 0;
                if (hangars != null)
                    for (int i = 0; i < hangars.Count; i++) if (IsXLHangar(hangars[i])) xl++;
                if (loggedAirbases.TryGetValue(id, out int loggedXL) && loggedXL == xl) return;   // nothing new; no allocation
                loggedAirbases[id] = xl;
                int xlWorking = 0, xlListing = 0;
                if (hangars != null)
                    for (int i = 0; i < hangars.Count; i++)
                    {
                        Hangar h = hangars[i];
                        if (!IsXLHangar(h)) continue;
                        if (h.Available) xlWorking++;
                        // At hangar_xl this guard returns early, so this reads XL-Hangar's own answer (its HeavyList).
                        AircraftDefinition[] offered = h.GetAvailableAircraft();
                        if (offered != null)
                            for (int k = 0; k < offered.Length; k++)
                                if (IsHC77(offered[k])) { xlListing++; break; }
                    }
                SavedAirbase saved = airbase != null ? airbase.SavedAirbase : null;
                string name = airbase == null ? "(no airbase)"
                    : (saved != null && !string.IsNullOrEmpty(saved.DisplayName) ? saved.DisplayName : airbase.name);
                HC77Log.Info($"hangar guard: {name}: a {HangarUnitKey(hangar) ?? "?"} hangar {(refused ? "refused to spawn" : "no longer lists")} the " +
                             $"HC-77 (only hangar_xl may). This airbase has {xl} hangar_xl ({xlWorking} available, {xlListing} listing the HC-77). " +
                             "Logged once per airbase, and again if its hangar_xl count changes.");
            }
            catch (Exception e)
            {
                HC77Log.WarnOnce("hangarguard:note", "hangar guard: log line failed (" + e.Message + "); the guard decision stands.");
            }
        }
    }

    /// <summary>Hangar.GetAvailableAircraft() (public): a stock hangar's list without the HC-77 (HC77HangarGuard).</summary>
    [HarmonyPatch(typeof(Hangar), nameof(Hangar.GetAvailableAircraft))]
    static class HC77Patch_HangarList
    {
        // Always applied: the XLHangarOnly switch is read in the body, so toggling it in game takes effect at the next menu refresh.
        static bool Prepare()
        {
            HC77HangarGuard.EnsureInitialized();
            return true;
        }

        [HarmonyAfter(HC77HangarGuardRules.XLHangarGuid)]
        [HarmonyPriority(Priority.Last)]
        static void Postfix(Hangar __instance, ref AircraftDefinition[] __result)
        {
            AircraftDefinition[] kept;
            try { kept = HC77HangarGuard.Filter(__instance, __result); }
            catch (Exception e)
            {
                // fail closed (switch on): drop the HC-77 here too (also at hangar_xl), never put it in a stock hangar
                try { __result = HC77HangarGuard.FailClosedList(__result); } catch { }
                HC77Log.WarnOnce("hangarguard:list", "hangar guard (list) failed; the HC-77 is hidden at this hangar while [Hangar] XLHangarOnly is on: " + e);
                return;
            }
            if (ReferenceEquals(kept, __result)) return;
            __result = kept;                                          // decision first ...
            HC77HangarGuard.Note(__instance, false);                  // ... then the log line (never throws)
        }
    }

    /// <summary>Hangar.CanSpawnAircraft(AircraftDefinition definition) (public): false for the HC-77 at a hangar that is not hangar_xl.
    /// It gates the client Fly pre-check, the server Hangar.TrySpawnAircraft and the AI deploy.</summary>
    [HarmonyPatch(typeof(Hangar), nameof(Hangar.CanSpawnAircraft))]
    static class HC77Patch_HangarCanSpawn
    {
        static bool Prepare()
        {
            HC77HangarGuard.EnsureInitialized();
            return true;
        }

        [HarmonyAfter(HC77HangarGuardRules.XLHangarGuid)]
        [HarmonyPriority(Priority.Last)]
        static void Postfix(Hangar __instance, AircraftDefinition definition, ref bool __result)   // 'definition' = the original's name
        {
            if (!__result) return;                                    // already refused (native, XL-Hangar or another plugin): never raised
            bool refuse;
            try { refuse = HC77HangarGuard.Refuses(__instance, definition); }
            catch (Exception e)
            {
                // fail closed for the HC-77 only (switch on; also at hangar_xl); any other aircraft keeps its answer. The helper reads
                // the game fields, so a missing member there cannot throw out of this postfix.
                bool closed = false;
                try { closed = HC77HangarGuard.FailClosedRefuses(definition); } catch { }
                if (closed) __result = false;
                HC77Log.WarnOnce("hangarguard:spawn", "hangar guard (spawn) failed; the HC-77 is refused at this hangar while [Hangar] XLHangarOnly is on, other aircraft keep their answer: " + e);
                return;
            }
            if (!refuse) return;
            __result = false;                                         // decision first ...
            HC77HangarGuard.Note(__instance, true);                   // ... then the log line (never throws)
        }
    }
}
