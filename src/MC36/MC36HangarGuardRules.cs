// MC36HangarGuardRules: the pure decision of the stock-hangar guard (MC36HangarGuard.cs). It uses no Unity or game types, so the
// offline test compiles this file with MC36Config.cs and MC36Names.cs only (A:\MC36-work\r074\tests\HangarGuard).
using System;

namespace MC36Runtime
{
    public static class MC36HangarGuardRules
    {
        /// <summary>The large hangar of the game itself (0.35; door 80 x 20 m, 79 m deep): the MC-36 fits in it (LargeHangar.cs).</summary>
        public const string LargeHangarUnitKey = "hangar_large1";

        /// <summary>True when a hangar hides and refuses an aircraft: the switch is on, the aircraft key is "MC36" (ordinal) and the
        /// hangar's unit key is neither "hangar_xl" nor "hangar_large1" (a null or unknown key counts as a stock hangar). A null aircraft key never blocks.</summary>
        public static bool Blocks(bool enabled, string hangarUnitKey, string aircraftKey)
        {
            if (!enabled) return false;
            if (!string.Equals(aircraftKey, MC36Config.DefinitionKey, StringComparison.Ordinal)) return false;
            return !string.Equals(hangarUnitKey, MC36Config.XLHangarUnitKey, StringComparison.Ordinal) && !string.Equals(hangarUnitKey, LargeHangarUnitKey, StringComparison.Ordinal);
        }

        /// <summary><paramref name="list"/> without the entries that <paramref name="drop"/> selects. Returns the SAME reference when
        /// nothing is dropped (no allocation), otherwise a NEW array in the original order. Never writes into <paramref name="list"/>:
        /// native Hangar.GetAvailableAircraft returns the hangar's serialized availableAircraft array itself, which XL-Hangar
        /// (HeavyList) reads and Blueprinter / A19J replace.</summary>
        public static T[] Without<T>(T[] list, Predicate<T> drop) where T : class
        {
            if (list == null || list.Length == 0 || drop == null) return list;
            int dropped = 0;
            for (int i = 0; i < list.Length; i++) if (drop(list[i])) dropped++;
            if (dropped == 0) return list;
            var kept = new T[list.Length - dropped];
            for (int i = 0, j = 0; i < list.Length; i++)
            {
                T item = list[i];
                if (!drop(item)) kept[j++] = item;
            }
            return kept;
        }
    }
}
