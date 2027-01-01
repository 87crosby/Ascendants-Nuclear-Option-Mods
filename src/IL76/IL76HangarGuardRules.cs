// IL76HangarGuardRules: the pure decision of the Il-76 stock-hangar guard (IL76HangarGuard.cs; U7, DECISIONS "XL hangars only, with
// the IL76 stock-hangar guard (MC-36 pattern)"). Ported from MC-36 MC36HangarGuardRules.cs (r074). It uses no Unity or game type, so
// the offline logic test (tools/logic-test) compiles this file with the generated IL76Names.cs only.
using System;

namespace IL76Runtime
{
    public static class IL76HangarGuardRules
    {
        /// <summary>XL-Hangar 1.0.0 plugin GUID (XL-Hangar/plugin/HeavyHangar/Plugin.cs:15, BepInPlugin). Soft dependency of the plugin and
        /// the HarmonyAfter target of both guard postfixes.</summary>
        public const string XLHangarGuid = "local.nuclearoption.xlhangar";
        /// <summary>XL-Hangar's heavy hangar unit key (Plugin.JsonKey, Plugin.cs:18; its own IsHeavy test): the only hangar that may
        /// list or spawn the Il-76 while [Hangar] XLHangarOnly is on.</summary>
        public const string XLHangarUnitKey = "hangar_xl";
        /// <summary>The aircraft the guard acts on: the definition jsonKey (generated from design.json; never a display name).</summary>
        public const string AircraftKey = IL76Names.DefinitionKey;

        /// <summary>The large hangar of the game itself (0.35; door 80 x 20 m, 79 m deep): the Il-76 fits in it (LargeHangar.cs).</summary>
        public const string LargeHangarUnitKey = "hangar_large1";

        /// <summary>True when a hangar hides and refuses an aircraft: the switch is on, the aircraft key is "IL76" (ordinal) and the
        /// hangar's unit key is neither "hangar_xl" nor "hangar_large1" (a null, empty or unknown key counts as a stock hangar). A null aircraft key never blocks.</summary>
        public static bool Blocks(bool enabled, string hangarUnitKey, string aircraftKey)
        {
            if (!enabled) return false;
            if (!string.Equals(aircraftKey, AircraftKey, StringComparison.Ordinal)) return false;
            return !string.Equals(hangarUnitKey, XLHangarUnitKey, StringComparison.Ordinal) && !string.Equals(hangarUnitKey, LargeHangarUnitKey, StringComparison.Ordinal);
        }

        /// <summary>Fail-closed decision, used only when the normal decision threw (for example, a game update renamed a member, so the
        /// hangar's unit key cannot be read): with the switch on the Il-76 is hidden and refused at ANY hangar, hangar_xl included (the
        /// user's rule is "never in a stock hangar"); any other aircraft, or the switch off, keeps its answer.</summary>
        public static bool BlocksFailClosed(bool enabled, string aircraftKey) =>
            enabled && string.Equals(aircraftKey, AircraftKey, StringComparison.Ordinal);

        /// <summary><paramref name="list"/> without the entries that <paramref name="drop"/> selects. Returns the SAME reference when
        /// nothing is dropped (no allocation), otherwise a NEW array in the original order. Never writes into <paramref name="list"/>:
        /// native Hangar.GetAvailableAircraft returns the hangar's serialized availableAircraft array itself, which XL-Hangar
        /// (HeavyList) reads and Blueprinter replaces.</summary>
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
