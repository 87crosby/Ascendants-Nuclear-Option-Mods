using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Mirage.Collections;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace TridentReach.Runtime
{
    [HarmonyPatch(typeof(Airbase), nameof(Airbase.TrySpawnAircraft))]
    internal static class TridentAircraftRules
    {
        internal const string AllAircraft = "Trident Reach Test Range - All Aircraft";
        internal const string MyAircraft = "Trident Reach Test Range - My Aircraft";
        internal static readonly HashSet<string> Owned = LoadOwnedAircraft();
        static readonly HashSet<string> PlayerOnly = new HashSet<string>(StringComparer.Ordinal)
        {
            "MiG21K", "Su25_Frogfoot", "blacknight2u_F117A_Nighthawk", "kestrel",
            "mig29_Fulcrum", "mig29smt_Fulcrum", "Aryx_MiG-15"
        };

        static HashSet<string> LoadOwnedAircraft()
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            using (var stream = typeof(TridentAircraftRules).Assembly.GetManifestResourceStream("TridentReach.OwnedAircraft"))
            using (var reader = new StreamReader(stream))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                    if (line.Trim().Length != 0)
                        keys.Add(line.Trim());
            }
            // An aircraft installed after this map release can opt in by exact
            // definition key. Only registered, allowed definitions can be selected.
            // Separate files let independent installers add keys without rewriting
            // each other's changes or touching the user's missions.
            string extra = Path.Combine(BepInEx.Paths.ConfigPath, "TridentReach", "MyAircraft");
            if (Directory.Exists(extra))
            {
                try
                {
                    foreach (string file in Directory.GetFiles(extra, "*.aircraft"))
                    {
                        string key = Path.GetFileNameWithoutExtension(file);
                        if (key.Length > 0 && keys.Add(key))
                            UnityEngine.Debug.Log("[Trident Reach] Additional My Aircraft entry " + key);
                    }
                }
                catch (Exception error)
                {
                    UnityEngine.Debug.LogWarning("[Trident Reach] Cannot enumerate extra aircraft: " + error.Message);
                }
            }
            return keys;
        }

        internal static bool OnTrident(Mission mission) =>
            mission?.MapKey.Path?.StartsWith("cm.tridentreach.", StringComparison.Ordinal) == true;

        internal static bool IsRange(Mission mission) => OnTrident(mission)
            && (mission.Name == AllAircraft || mission.Name == MyAircraft);

        internal static bool IsTerminal(Mission mission) => OnTrident(mission)
            && mission.Name == "Trident Reach Terminal Control";

        internal static bool RangeAllows(Mission mission, AircraftDefinition def) =>
            def.IsAllowed(mission.missionSettings.allowEventContent) && (mission.Name == AllAircraft || Owned.Contains(def.jsonKey));

        internal static List<AircraftDefinition> FilterCandidates(List<AircraftDefinition> registered)
        {
            var mission = MissionManager.CurrentMission;
            if (IsRange(mission))
                return registered.FindAll(def => def && RangeAllows(mission, def));
            if (IsTerminal(mission))
                return registered.FindAll(def => def && def.IsAllowed(mission.missionSettings.allowEventContent));
            return registered;
        }

        // FactionHQ supplies a null player for autonomous sorties. Player purchases
        // and spawns use the same airbase entry point with a non-null player.
        [HarmonyPriority(Priority.First)]
        static bool Prefix(Player player, AircraftDefinition definition, ref Airbase.TrySpawnResult __result)
        {
            if (player != null || !definition)
                return true;
            var mission = MissionManager.CurrentMission;
            if (!OnTrident(mission))
                return true;
            if (IsTerminal(mission))
                return definition.IsAllowed(mission.missionSettings.allowEventContent);
            if (IsRange(mission) ? RangeAllows(mission, definition) : !PlayerOnly.Contains(definition.jsonKey))
                return true;
            __result = default;
            return false;
        }
    }

    [HarmonyPatch(typeof(Hangar), nameof(Hangar.TrySpawnAircraft))]
    internal static class RangeHangarSpawn
    {
        [HarmonyPriority(Priority.First)]
        static bool Prefix(Hangar __instance, Player player, AircraftDefinition definition, ref Airbase.TrySpawnResult __result)
        {
            var mission = MissionManager.CurrentMission;
            if (player != null || !definition || !TridentAircraftRules.IsRange(mission))
                return true;
            var hq = __instance.attachedUnit ? __instance.attachedUnit.NetworkHQ : null;
            if (TridentAircraftRules.RangeAllows(mission, definition) && (!hq || hq.AircraftSupply.ContainsKey(definition) ||
                (RangeAircraftSupply.TryGetForSortie(hq, definition, out var supply) && supply.Count > 0)))
                return true;
            __result = default;
            return false;
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RangeAircraftSupply.ReplaceAccountingCall(instructions, nameof(RangeAircraftSupply.DebitForSpawn));
    }

    [HarmonyPatch(typeof(FactionHQ), "DeployAIAircraft")]
    internal static class RangeSortieSelection
    {
        // FactionHQ shuffles this list before checking supply, hangar fit and loadout.
        // Filter the list local to this call without changing the player's encyclopedia.
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var aircraft = AccessTools.Field(typeof(Encyclopedia), nameof(Encyclopedia.aircraft));
            var filter = AccessTools.Method(typeof(TridentAircraftRules), nameof(TridentAircraftRules.FilterCandidates));
            var tryGet = AccessTools.Method(typeof(SyncIDictionary<AircraftDefinition, FactionHQ.RuntimeSupply>), "TryGetValue");
            var supply = AccessTools.Method(typeof(RangeAircraftSupply), nameof(RangeAircraftSupply.Lookup));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(tryGet))
                {
                    instruction.opcode = OpCodes.Ldarg_0;
                    instruction.operand = null;
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Call, supply);
                    continue;
                }
                yield return instruction;
                if (instruction.LoadsField(aircraft))
                    yield return new CodeInstruction(OpCodes.Call, filter);
            }
        }
    }

    [HarmonyPatch(typeof(FactionHQ), "OnMissionLoad")]
    internal static class RangeAircraftSupply
    {
        sealed class Balance { internal int Count = 99; }
        sealed class PrivateSortie
        {
            internal Balance Balance;
            internal bool Returned;
        }

        static readonly ConditionalWeakTable<FactionHQ, Dictionary<AircraftDefinition, Balance>> reserves =
            new ConditionalWeakTable<FactionHQ, Dictionary<AircraftDefinition, Balance>>();
        static readonly ConditionalWeakTable<Aircraft, PrivateSortie> issued = new ConditionalWeakTable<Aircraft, PrivateSortie>();
        static void Prefix(FactionHQ __instance) => reserves.Remove(__instance);

        // Only the AI selection loop sees these balances. The saved and synchronized HQ inventories
        // remain authoritative for every existing row, including deliberately zero or depleted rows.
        static Balance PrivateBalance(FactionHQ hq, AircraftDefinition def)
        {
            var mission = MissionManager.CurrentMission;
            if (!TridentAircraftRules.IsRange(mission) ||
                !TridentAircraftRules.RangeAllows(mission, def) || hq.AircraftSupply.ContainsKey(def) ||
                (hq.preventJoin && hq.AIAircraftLimit == 0 && hq.addAIPerEnemyPlayer == 0))
                return null;
            var balances = reserves.GetOrCreateValue(hq);
            if (!balances.TryGetValue(def, out var balance))
                balances.Add(def, balance = new Balance());
            return balance;
        }

        internal static bool TryGetForSortie(FactionHQ hq, AircraftDefinition def, out FactionHQ.RuntimeSupply supply) =>
            Lookup(hq.AircraftSupply, def, out supply, hq);

        internal static bool Lookup(SyncIDictionary<AircraftDefinition, FactionHQ.RuntimeSupply> stock,
            AircraftDefinition def, out FactionHQ.RuntimeSupply supply, FactionHQ hq)
        {
            if (stock.TryGetValue(def, out supply))
                return true;
            var balance = PrivateBalance(hq, def);
            if (balance == null)
                return false;
            supply = new FactionHQ.RuntimeSupply(balance.Count);
            return true;
        }

        internal static IEnumerable<CodeInstruction> ReplaceAccountingCall(IEnumerable<CodeInstruction> instructions, string name)
        {
            var native = AccessTools.Method(typeof(FactionHQ), nameof(FactionHQ.AddSupplyUnit));
            var replacement = AccessTools.Method(typeof(RangeAircraftSupply), name);
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(native))
                {
                    instruction.opcode = OpCodes.Ldarg_0;
                    instruction.operand = null;
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Call, replacement);
                }
                else
                    yield return instruction;
            }
        }

        // An accepted hangar debits immediately, even when a carrier queues the physical spawn.
        static readonly ConditionalWeakTable<Hangar, Balance> queued = new ConditionalWeakTable<Hangar, Balance>();
        static readonly AccessTools.FieldRef<Hangar, bool> WaitForOpen =
            AccessTools.FieldRefAccess<Hangar, bool>("waitForOpenBeforeSpawn");
        internal static void DebitForSpawn(FactionHQ hq, UnitDefinition unit, int amount, Hangar hangar)
        {
            var balance = PrivateBalance(hq, (AircraftDefinition)unit);
            queued.Remove(hangar);
            if (balance == null)
            {
                hq.AddSupplyUnit(unit, amount);
                return;
            }
            balance.Count += amount;
            if (WaitForOpen(hangar))
                queued.Add(hangar, balance);
        }

        internal static void MarkSpawn(Aircraft aircraft, Hangar hangar, FactionHQ hq)
        {
            if (queued.TryGetValue(hangar, out var balance))
                queued.Remove(hangar);
            else
                balance = PrivateBalance(hq, aircraft.definition);
            if (balance != null)
                issued.Add(aircraft, new PrivateSortie { Balance = balance });
        }

        internal static void CreditForReturn(FactionHQ hq, UnitDefinition unit, int amount, Aircraft aircraft)
        {
            if (issued.TryGetValue(aircraft, out var sortie))
            {
                if (!sortie.Returned)
                {
                    sortie.Balance.Count = Math.Min(99, sortie.Balance.Count + amount);
                    sortie.Returned = true;
                }
                return;
            }
            hq.AddSupplyUnit(unit, amount);
        }
    }

    [HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnAircraft))]
    internal static class RangeIssuedAircraft
    {
        static void Postfix(Player player, Hangar spawningHangar, FactionHQ HQ, Aircraft __result)
        {
            if (player == null && spawningHangar && HQ && __result && TridentAircraftRules.IsRange(MissionManager.CurrentMission))
                RangeAircraftSupply.MarkSpawn(__result, spawningHangar, HQ);
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.ReturnToInventory))]
    internal static class RangeAircraftReturn
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            RangeAircraftSupply.ReplaceAccountingCall(instructions, nameof(RangeAircraftSupply.CreditForReturn));
    }
}
