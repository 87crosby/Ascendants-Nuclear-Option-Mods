using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AN225
{
    // A vehicle leaves a depot only while the mission lists it in the stock of its side, and no mission knows the radar station. It draws on the
    // stock of the game's radar trucks and goes back there when it is returned. It is never written into the stock under its own key: the depots
    // would then send it out as a convoy vehicle.
    internal static class LoadsStock
    {
        static readonly string[] Lenders = { "HLT-R", "Truck2-R", "HLT-FC", "Truck2-FC" };
        static VehicleDefinition own;
        static VehicleDefinition[] from = new VehicleDefinition[0];

        internal static void Install(Harmony h)
        {
            void Hook(string name, string before, string after)
            {
                try
                {
                    var method = AccessTools.DeclaredMethod(typeof(FactionHQ), name) ?? throw new MissingMethodException(nameof(FactionHQ), name);
                    h.Patch(method, before == null ? null : new HarmonyMethod(typeof(LoadsStock), before), after == null ? null : new HarmonyMethod(typeof(LoadsStock), after));
                }
                catch (Exception e) { Debug.LogError("[An-225] loads: FactionHQ." + name + " not patched: " + e.Message); }
            }
            Hook(nameof(FactionHQ.GetVehicleSupplyRemaining), null, nameof(AfterRemaining));
            Hook(nameof(FactionHQ.CanWithdrawVehicles), null, nameof(AfterCanWithdraw));
            Hook(nameof(FactionHQ.CanReserveVehicles), null, nameof(AfterCanReserve));
            Hook(nameof(FactionHQ.WithdrawReservedVehicles), nameof(BeforeWithdraw), nameof(AfterWithdraw));
            Hook(nameof(FactionHQ.AddSupplyUnit), nameof(BeforeAdd), null);
        }

        internal static void Bind(VehicleDefinition radar, Encyclopedia book)
        {
            own = radar;
            from = radar ? Lenders.Select(k => book.vehicles.FirstOrDefault(v => v && v.jsonKey == k)).Where(v => v).ToArray() : new VehicleDefinition[0];
        }

        static bool Ours(UnitDefinition d) => own && ReferenceEquals(d, own);
        static int Listed(FactionHQ hq, VehicleDefinition d) => hq.VehicleSupply.TryGetValue(d, out var s) ? Mathf.Max(0, s.Count) : 0;
        static int Left(FactionHQ hq) => Listed(hq, own) + from.Sum(d => Listed(hq, d));

        static void AfterRemaining(FactionHQ __instance, VehicleDefinition def, ref int __result) { if (Ours(def)) __result = Left(__instance); }
        static void AfterCanWithdraw(FactionHQ __instance, VehicleDefinition def, int count, ref bool __result) { if (Ours(def)) __result = Left(__instance) >= count; }

        // A hold is checked unit by unit. Radar trucks in the same hold come out of the same stock.
        static void AfterCanReserve(FactionHQ __instance, VehicleDefinition def, int withdrawCount, Dictionary<VehicleDefinition, FactionHQ.RuntimeSupply> pendingWithdraw,
            ref FactionHQ.RuntimeSupply newPending, ref bool __result)
        {
            if (!own || pendingWithdraw == null) return;
            int Pending(VehicleDefinition d) => pendingWithdraw.TryGetValue(d, out var p) ? p.Count : 0;
            bool Room() => Left(__instance) - Pending(own) - from.Sum(Pending) >= withdrawCount;
            if (Ours(def))
            {
                __result = Room();
                newPending = __result ? new FactionHQ.RuntimeSupply(Pending(own) + withdrawCount) : default;
            }
            else if (__result && Pending(own) > 0 && from.Contains(def) && !Room()) { __result = false; newPending = default; }
        }

        // Ours is taken last, from what the trucks of the same hold leave over.
        static void BeforeWithdraw(Dictionary<VehicleDefinition, FactionHQ.RuntimeSupply> pendingWithdraw, out int __state)
        {
            __state = 0;
            if (!own || pendingWithdraw == null || !pendingWithdraw.TryGetValue(own, out var p)) return;
            __state = p.Count; pendingWithdraw.Remove(own);
        }
        static void AfterWithdraw(FactionHQ __instance, int __state)
        {
            for (int i = -1; i < from.Length && __state > 0; i++)
            {
                var d = i < 0 ? own : from[i];
                int take = Mathf.Min(__state, Listed(__instance, d));
                if (take <= 0) continue;
                __instance.ModifyUnitSupply(d, -take); __state -= take;
            }
        }

        static void BeforeAdd(FactionHQ __instance, ref UnitDefinition unitDefinition, int amount)
        {
            if (amount <= 0 || !Ours(unitDefinition) || __instance.VehicleSupply.ContainsKey(own)) return;
            var home = from.FirstOrDefault(d => __instance.VehicleSupply.ContainsKey(d));
            if (home) unitDefinition = home;
        }
    }
}
