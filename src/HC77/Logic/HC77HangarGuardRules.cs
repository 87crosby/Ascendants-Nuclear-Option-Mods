// HC77HangarGuardRules: the pure decision of the HC-77 hangar guard (HC77HangarGuard.cs). Same as IL76HangarGuardRules.cs. No Unity or game
// type, so the offline tests compile it.
using System;

namespace HC77Runtime
{
    public static class HC77HangarGuardRules
    {
        /// <summary>XL-Hangar 1.0.0 plugin GUID (XL-Hangar/plugin/HeavyHangar/Plugin.cs:15, BepInPlugin). Soft dependency of the plugin and
        /// the HarmonyAfter target of both guard postfixes.</summary>
        public const string XLHangarGuid = "local.nuclearoption.xlhangar";
        /// <summary>XL-Hangar's heavy hangar unit key (Plugin.JsonKey, Plugin.cs:18; its own IsHeavy test): the only hangar that may
        /// list or spawn the HC-77 while [Hangar] XLHangarOnly is on.</summary>
        public const string XLHangarUnitKey = "hangar_xl";
        /// <summary>The aircraft the guard acts on: the definition jsonKey (generated from design.json; never a display name).</summary>
        public const string AircraftKey = HC77Names.DefinitionKey;

        /// <summary>True when a hangar hides and refuses an aircraft: the switch is on, the aircraft key is "HC77" (ordinal) and the
        /// hangar's unit key is not "hangar_xl" (a null, empty or unknown key counts as a stock hangar). A null aircraft key never blocks.</summary>
        public static bool Blocks(bool enabled, string hangarUnitKey, string aircraftKey)
        {
            if (!enabled) return false;
            if (!string.Equals(aircraftKey, AircraftKey, StringComparison.Ordinal)) return false;
            return !string.Equals(hangarUnitKey, XLHangarUnitKey, StringComparison.Ordinal);
        }

        /// <summary>Fail-closed decision, used only when the normal decision threw (for example, a game update renamed a member, so the
        /// hangar's unit key cannot be read): with the switch on the HC-77 is hidden and refused at ANY hangar, hangar_xl included (the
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
