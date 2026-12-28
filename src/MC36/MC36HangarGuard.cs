// MC36HangarGuard: stock-hangar guard (user ruling 2026-11-20 "Hide it there"; Validation/reviews/hangar-fit-0.6.1.md). The MC-36,
// with its fin top at 14.11 m, does not fit the native hangar_med, whose collision ceiling and door are 8.0 m high: a hangar spawn
// would put the fin and T-tail inside the roof slab, and the aircraft could not taxi out.
//
// Native facts (Assembly-CSharp BABDD626, decompiled, read only; design check wf_bc127907-785):
//   * Hangar.GetAvailableAircraft() (public, 26 IL bytes) returns the private serialized availableAircraft array ITSELF
//     (Array.Empty when attachedUnit.disabled). Its only native caller is Airbase.GetAvailableAircraft (a union over the non-disabled
//     hangars), and that one's only caller is AircraftSelectionMenu.Refresh: the spawn-menu list. CanFlyAircraft (= list contains)
//     gates buy, requisition and Fly.
//   * Hangar.CanSpawnAircraft(definition) (public, 23 IL bytes) = Available && availableAircraft.Contains(definition). Callers:
//     Airbase.CanSpawnAircraft (client Fly pre-check; server AI FactionHQ.DeployAIAircraft) and [Server] Hangar.TrySpawnAircraft as
//     its first test (line 581), before Hangar.SpawnAircraft and before the airframe (player) or HQ supply (AI) is charged. Player
//     requests (CmdRequestSpawnAircraft) and AI spawns both get there through Airbase.TrySpawnAircraft.
//   * Mission air starts, mission-placed, editor and encyclopedia aircraft spawn through Spawner.SpawnAircraft with spawningHangar
//     null and reach neither method.
//
// Other plugins on these paths (installed game, 2026-11-20; r074 scans). Each one only lowers or filters results, for its own
// aircraft, so the guard commutes with all of them:
//   * XL-Hangar 1.0.0 (local.nuclearoption.xlhangar) postfixes both methods. At a hangar whose attachedUnit.definition.jsonKey is
//     "hangar_xl" it REPLACES both results with its HeavyList, built from the RAW availableAircraft arrays of that base's stock
//     hangars. At a stock hangar it only lowers CanSpawnAircraft. Blueprinter writes the bundle's hangar_med registration into those
//     raw arrays (Airbase.AddHangar prefix), so the registration must stay: it is how XL-Hangar offers the MC-36.
//   * Icarus (baanish.icarus) postfixes both methods (helipads, its own aircraft) and prefixes Hangar.TrySpawnAircraft and
//     Spawner.SpawnAircraft. Centurion prefixes Airbase.TrySpawnAircraft (its own aircraft) and reads hangar_med spawn points for
//     its AI taxi. A19J writes availableAircraft, hooks Hangar.Awake and prefixes Spawner.SpawnAircraft (its own variant). HC74
//     prefixes Hangar.SpawnAircraft (its own aircraft, after the gate). The owners actually present are logged once at startup.
//
// Rule ([Hangar] XLHangarOnly on, the default): at every hangar that is not hangar_xl (hangar_med, other stock hangars, carriers,
// ships, helipads) the MC-36 (definition jsonKey "MC36") is not listed (a NEW array without it; the raw array is never written) and
// CanSpawnAircraft is false. hangar_xl results are never touched. Both postfixes run last (Priority.Last, after XL-Hangar) and only
// ever remove the MC-36; no installed plugin has a postfix that runs after them (a later plugin's own Priority.Last postfix or a
// finalizer could, so any new hangar plugin needs a re-check). Other aircraft keep the native path. Off = the 0.6.1 behaviour
// (native plus XL-Hangar routing).
// Fail closed: if the decision itself throws (for example, a game update renamed a member) while the switch is on, the MC-36 is
// hidden and refused at that hangar too, hangar_xl included (one warning), because the user's rule is "never in a stock hangar".
// With the switch off the answer is kept. VerifyApplied (called after the patch loop) logs an
// error if either postfix is not in place.
// Without XL-Hangar no hangar offers the MC-36: it flies only from mission air starts and mission-placed aircraft (one startup line).
// Multiplayer: each peer filters its own menu with its own DLL and switch; the host's decides spawns (Hangar.cs:581 runs on the
// server). Every peer needs MC-36 0.6.2 and XL-Hangar.
// Decision first, logging second: the result is set before the once-per-airbase log line, and that line has its own try/catch, so a
// logging failure can never let the MC-36 back into a stock hangar.
// Cost: CanSpawnAircraft does one ordinal compare for any other aircraft (the AI polls every 5 s per airbase and type with supply).
// GetAvailableAircraft does one pass per spawn-menu refresh and allocates an array only when a stock hangar lists the MC-36. There
// is no per-frame path. A log line is built once per airbase object (per mission), and again only if that airbase's hangar_xl count
// changes (XL-Hangar places its hangar 2 s or more after mission start).
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace MC36Runtime
{
    /// <summary>Stock-hangar guard: the MC-36 is listed and spawned only by XL-Hangar's hangar_xl. See the file header.</summary>
    public static class MC36HangarGuard
    {
        /// <summary>[Hangar] XLHangarOnly. Null (not bound) counts as on.</summary>
        public static ConfigEntry<bool> XLHangarOnly;

        /// <summary>XL-Hangar's postfixes (owner local.nuclearoption.xlhangar) were on both Hangar methods at startup. Information only:
        /// the rule is the same with or without XL-Hangar.</summary>
        public static bool XLHangarLoaded { get; private set; }

        /// <summary>Stock-hangar lists the MC-36 was removed from, and CanSpawnAircraft answers lowered to false, this session.</summary>
        public static int HiddenCount { get; private set; }
        public static int RefusedCount { get; private set; }

        static bool initialized;
        /// <summary>Airbase (or hangar) InstanceID -> hangar_xl count when its line was logged.</summary>
        static readonly Dictionary<int, int> loggedAirbases = new Dictionary<int, int>();
        static readonly Predicate<AircraftDefinition> IsMC36Definition = IsMC36;   // allocated once

        internal static bool Enabled => MC36Plugin.On(XLHangarOnly);

        /// <summary>Called from both patches' Prepare (plugin Awake). Idempotent, and it never throws, so Prepare always returns true and
        /// the two patch classes are applied together. The soft BepInDependency on XL-Hangar means that XL's Awake (PatchAll) has
        /// already run when XL-Hangar is installed.</summary>
        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            try
            {
                XLHangarOnly = MC36Plugin.BindSwitch("Hangar", "XLHangarOnly", true,
                    "MC-36 only: the MC-36 (14.1 m tall, 45.9 m span) does not fit the game's own hangars, so only XL-Hangar heavy hangars " +
                    "(hangar_xl) list and spawn it; every other hangar (hangar_med, other stock hangars, carriers, ships, helipads) hides and " +
                    "refuses it, for players and AI. Without XL-Hangar no airbase offers it. Mission air starts and mission-placed MC-36 " +
                    "aircraft are not affected. Off = native (a base without a working XL hangar spawns the MC-36 inside a stock hangar it " +
                    "does not fit).");
            }
            catch (Exception e)
            {
                MC36Log.WarnOnce("hangarguard:bind", "hangar guard: binding [Hangar] XLHangarOnly failed (" + e.Message + "); the guard stays on.");
            }
            try
            {
                string listOwners = Owners(typeof(Hangar), nameof(Hangar.GetAvailableAircraft), out bool xlList);
                string spawnOwners = Owners(typeof(Hangar), nameof(Hangar.CanSpawnAircraft), out bool xlSpawn);
                XLHangarLoaded = xlList && xlSpawn;
                if (!Enabled)
                    MC36Log.Info("hangar guard: off ([Hangar] XLHangarOnly = false). A base without a working XL hangar may spawn the MC-36 " +
                                 "inside a stock hangar it does not fit (14.1 m tall).");
                else if (XLHangarLoaded)
                    MC36Log.Info("hangar guard: on. Only XL-Hangar heavy hangars (hangar_xl) list and spawn the MC-36; every other hangar " +
                                 "hides and refuses it, for players and AI. XL-Hangar loaded. Mission air starts are not affected.");
                else
                    MC36Log.Warn("hangar guard: on, but XL-Hangar (" + MC36Config.XLHangarGuid + ") is not loaded, so no airbase offers the " +
                                 "MC-36: it flies only from mission air starts and mission-placed aircraft. Install XL-Hangar, or set [Hangar] " +
                                 "XLHangarOnly = false (the MC-36 then spawns inside stock hangars it does not fit).");
                MC36Log.Info("hangar guard: other patch owners at startup: Hangar.GetAvailableAircraft [" + listOwners +
                             "], Hangar.CanSpawnAircraft [" + spawnOwners +
                             "], Hangar.TrySpawnAircraft [" + Owners(typeof(Hangar), "TrySpawnAircraft", out _) +
                             "], Hangar.SpawnAircraft [" + Owners(typeof(Hangar), "SpawnAircraft", out _) +
                             "], Airbase.TrySpawnAircraft [" + Owners(typeof(Airbase), "TrySpawnAircraft", out _) + "].");
            }
            catch (Exception e)
            {
                MC36Log.WarnOnce("hangarguard:detect", "hangar guard: startup detection failed (" + e.Message + "); the guard works the same either way.");
            }
        }

        /// <summary>Called by MC36Plugin after its patch loop: logs an error if either guard postfix is missing (the startup "on" line
        /// is written from Prepare, before Harmony applies the patch). Never throws.</summary>
        internal static void VerifyApplied()
        {
            try
            {
                bool list = OwnedByUs(nameof(Hangar.GetAvailableAircraft)), spawn = OwnedByUs(nameof(Hangar.CanSpawnAircraft));
                if (list && spawn) return;
                MC36Log.Error("hangar guard: NOT fully applied (Hangar.GetAvailableAircraft " + (list ? "patched" : "MISSING") +
                              ", Hangar.CanSpawnAircraft " + (spawn ? "patched" : "MISSING") + "). The MC-36 may be listed or spawned " +
                              "inside a stock hangar it does not fit; see the patch-class error above.");
            }
            catch (Exception e)
            {
                MC36Log.WarnOnce("hangarguard:verify", "hangar guard: patch check failed (" + e.Message + ").");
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
                    if (string.Equals(owner, MC36Config.HarmonyId, StringComparison.Ordinal)) return true;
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
                if (string.Equals(owner, MC36Config.HarmonyId, StringComparison.Ordinal)) continue;
                if (string.Equals(owner, MC36Config.XLHangarGuid, StringComparison.Ordinal)) xl = true;
                names.Add(owner);
            }
            return names.Count == 0 ? "none" : string.Join(", ", names);
        }

        /// <summary>The MC-36 definition: UnitDefinition.jsonKey == "MC36" (ordinal; never a display name).</summary>
        public static bool IsMC36(UnitDefinition definition) =>
            definition != null && string.Equals(definition.jsonKey, MC36Config.DefinitionKey, StringComparison.Ordinal);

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
            string.Equals(HangarUnitKey(hangar), MC36Config.XLHangarUnitKey, StringComparison.Ordinal);

        /// <summary>The list the hangar offers after the guard: the same reference unless a stock hangar lists the MC-36.</summary>
        internal static AircraftDefinition[] Filter(Hangar hangar, AircraftDefinition[] list)
        {
            if (list == null || list.Length == 0) return list;
            if (!MC36HangarGuardRules.Blocks(Enabled, HangarUnitKey(hangar), MC36Config.DefinitionKey)) return list;   // hangar_xl, or off
            return MC36HangarGuardRules.Without(list, IsMC36Definition);
        }

        /// <summary>True when the guard refuses this spawn: the MC-36 at a hangar that is not hangar_xl, with the switch on.</summary>
        internal static bool Refuses(Hangar hangar, AircraftDefinition definition)
        {
            if (!IsMC36(definition)) return false;                   // every other aircraft: one compare
            return MC36HangarGuardRules.Blocks(Enabled, HangarUnitKey(hangar), definition.jsonKey);
        }

        /// <summary>Fail closed for the list, used only when the decision threw: with the switch on, drops every MC-36 entry (also at
        /// hangar_xl). With the switch off, or if this also throws (nothing can identify the MC-36 then), the list is returned as is.
        /// Never throws.</summary>
        internal static AircraftDefinition[] FailClosedList(AircraftDefinition[] list)
        {
            try
            {
                if (!Enabled) return list;
                var kept = MC36HangarGuardRules.Without(list, IsMC36Definition);
                if (!ReferenceEquals(kept, list)) HiddenCount++;
                return kept;
            }
            catch { return list; }
        }

        /// <summary>Fail closed for a spawn, used only when the decision threw: true (refuse) for the MC-36 with the switch on, also at
        /// hangar_xl. Any other aircraft, the switch off, or a second failure: false (the answer is kept). Never throws.</summary>
        internal static bool FailClosedRefuses(AircraftDefinition definition)
        {
            try
            {
                if (!Enabled || !IsMC36(definition)) return false;
                RefusedCount++;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Counts, and logs one line per airbase object (per mission), again only when its hangar_xl count changes. Called
        /// only AFTER the result is set, and it never throws.</summary>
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
                                if (IsMC36(offered[k])) { xlListing++; break; }
                    }
                SavedAirbase saved = airbase != null ? airbase.SavedAirbase : null;
                string name = airbase == null ? "(no airbase)"
                    : (saved != null && !string.IsNullOrEmpty(saved.DisplayName) ? saved.DisplayName : airbase.name);
                MC36Log.Info($"hangar guard: {name}: a {HangarUnitKey(hangar) ?? "?"} hangar {(refused ? "refused to spawn" : "no longer lists")} the " +
                             $"MC-36 (only hangar_xl may). This airbase has {xl} hangar_xl ({xlWorking} available, {xlListing} listing the MC-36). " +
                             "Logged once per airbase, and again if its hangar_xl count changes.");
            }
            catch (Exception e)
            {
                MC36Log.WarnOnce("hangarguard:note", "hangar guard: log line failed (" + e.Message + "); the guard decision stands.");
            }
        }
    }

    /// <summary>Hangar.GetAvailableAircraft() (public): a stock hangar's list without the MC-36 (MC36HangarGuard).</summary>
    [HarmonyPatch(typeof(Hangar), nameof(Hangar.GetAvailableAircraft))]
    static class MC36Patch_HangarList
    {
        // Always applied: the XLHangarOnly switch is read in the body, so toggling it in game takes effect at the next menu refresh.
        static bool Prepare()
        {
            MC36HangarGuard.EnsureInitialized();
            return true;
        }

        [HarmonyAfter(MC36Config.XLHangarGuid)]
        [HarmonyPriority(Priority.Last)]
        static void Postfix(Hangar __instance, ref AircraftDefinition[] __result)
        {
            AircraftDefinition[] kept;
            try { kept = MC36HangarGuard.Filter(__instance, __result); }
            catch (Exception e)
            {
                // fail closed (switch on): drop the MC-36 here too (also at hangar_xl), never put it in a stock hangar
                try { __result = MC36HangarGuard.FailClosedList(__result); } catch { }
                MC36Log.WarnOnce("hangarguard:list", "hangar guard (list) failed; the MC-36 is hidden at this hangar while [Hangar] XLHangarOnly is on: " + e);
                return;
            }
            if (ReferenceEquals(kept, __result)) return;
            __result = kept;                                          // decision first ...
            MC36HangarGuard.Note(__instance, false);                  // ... then the log line (never throws)
        }
    }

    /// <summary>Hangar.CanSpawnAircraft(AircraftDefinition definition) (public): false for the MC-36 at a hangar that is not hangar_xl.
    /// It gates the client Fly pre-check, the server Hangar.TrySpawnAircraft (line 581) and the AI deploy.</summary>
    [HarmonyPatch(typeof(Hangar), nameof(Hangar.CanSpawnAircraft))]
    static class MC36Patch_HangarCanSpawn
    {
        static bool Prepare()
        {
            MC36HangarGuard.EnsureInitialized();
            return true;
        }

        [HarmonyAfter(MC36Config.XLHangarGuid)]
        [HarmonyPriority(Priority.Last)]
        static void Postfix(Hangar __instance, AircraftDefinition definition, ref bool __result)   // 'definition' = the original's name
        {
            if (!__result) return;                                    // already refused (native, XL-Hangar or another plugin): never raised
            bool refuse;
            try { refuse = MC36HangarGuard.Refuses(__instance, definition); }
            catch (Exception e)
            {
                // fail closed for the MC-36 only (switch on; also at hangar_xl); any other aircraft keeps its answer. The helper reads
                // the game fields, so a missing member there cannot throw out of this postfix.
                bool closed = false;
                try { closed = MC36HangarGuard.FailClosedRefuses(definition); } catch { }
                if (closed) __result = false;
                MC36Log.WarnOnce("hangarguard:spawn", "hangar guard (spawn) failed; the MC-36 is refused at this hangar while [Hangar] XLHangarOnly is on, other aircraft keep their answer: " + e);
                return;
            }
            if (!refuse) return;
            __result = false;                                         // decision first ...
            MC36HangarGuard.Note(__instance, true);                   // ... then the log line (never throws)
        }
    }
}
