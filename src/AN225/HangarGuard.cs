using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace AN225
{
    /// <summary>
    /// The An-225 comes out of the XL hangar only: 84 m long, 88.4 m span, 18.1 m high. The hangar_xl of the mod XL Hangar has a door
    /// 120 m wide and 32 m high, no hangar of the game holds the aircraft. hangar_xl offers what the raw lists of the stock hangars of its
    /// base name, so those lists keep the An-225 (Plugin.HangarList) and are never written here. This guard takes it out of the answers of
    /// every other hangar, for players and for the AI. The spawn itself is the one of the game. Mission air starts and aircraft placed
    /// by a mission ask no hangar and are not touched. Same rule as on the HC-74.
    /// </summary>
    internal static class HangarGuard
    {
        internal const string XLHangar = "local.nuclearoption.xlhangar", XLKey = "hangar_xl", OwnKey = "AN225";
        static ConfigEntry<bool> only;
        static readonly HashSet<int> told = new HashSet<int>();
        static bool failed;

        internal static bool Enabled { get { try { return only == null || only.Value; } catch { return true; } } }

        internal static void Install(Harmony h, ConfigFile config)
        {
            try
            {
                only = config.Bind("Hangar", "XLHangarOnly", true, "The An-225 is listed and spawned by XL hangars only. Off: a base without an XL hangar " +
                    "offers it in stock hangars that it does not fit.");
            }
            catch (Exception e) { Rigging.Log("hangar switch: " + e.Message); }
            HarmonyMethod Last(string method) => new HarmonyMethod(typeof(HangarGuard), method) { priority = Priority.Last, after = new[] { XLHangar } };
            h.Patch(AccessTools.DeclaredMethod(typeof(Hangar), nameof(Hangar.GetAvailableAircraft)), postfix: Last(nameof(List)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Hangar), nameof(Hangar.CanSpawnAircraft)), postfix: Last(nameof(CanSpawn)));
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(XLHangar))
                Debug.LogWarning("[An-225] XL Hangar is not installed: no base offers the An-225, it flies from missions only.");
        }

        static bool Own(AircraftDefinition d) => d && string.Equals(d.jsonKey, OwnKey, StringComparison.Ordinal);

        /// <summary>True when this hangar must not offer the An-225. An unknown hangar counts as a stock one.</summary>
        internal static bool Blocks(bool enabled, string hangarKey) => enabled && !string.Equals(hangarKey, XLKey, StringComparison.Ordinal);

        static string Key(Hangar hangar)
        {
            var unit = hangar ? hangar.attachedUnit : null;
            var definition = unit ? unit.definition : null;
            return definition ? definition.jsonKey : null;
        }

        /// <summary>The list without the An-225. A new array when it was named, else the same one.</summary>
        internal static AircraftDefinition[] Without(AircraftDefinition[] list)
        {
            if (list == null) return null;
            int own = 0;
            foreach (var d in list) if (Own(d)) own++;
            if (own == 0) return list;
            var kept = new AircraftDefinition[list.Length - own];
            int n = 0;
            foreach (var d in list) if (!Own(d)) kept[n++] = d;
            return kept;
        }

        static void List(Hangar __instance, ref AircraftDefinition[] __result)
        {
            bool block = Enabled;
            try { block = Blocks(block, Key(__instance)); }
            catch (Exception e) { Fail(e); }                        // stays blocked while the switch is on
            if (!block) return;
            var kept = Without(__result);
            if (ReferenceEquals(kept, __result)) return;
            __result = kept;
            Tell(__instance);
        }

        static void CanSpawn(Hangar __instance, AircraftDefinition definition, ref bool __result)
        {
            if (!__result || !Own(definition)) return;
            bool block = Enabled;
            try { block = Blocks(block, Key(__instance)); }
            catch (Exception e) { Fail(e); }
            if (!block) return;
            __result = false;
            Tell(__instance);
        }

        static void Fail(Exception e)
        {
            if (failed) return;
            failed = true;
            Debug.LogError("[An-225] hangar check failed, the An-225 is refused there: " + e);
        }

        // Once per base.
        static void Tell(Hangar hangar)
        {
            try
            {
                var home = hangar.parentAirbase;
                if (!told.Add(home ? home.GetInstanceID() : hangar.GetInstanceID())) return;
                int large = 0;
                if (home) foreach (var other in home.hangars) if (Key(other) == XLKey) large++;
                Rigging.Log((home ? home.name : hangar.name) + ": stock hangars do not offer the An-225, " + large + " XL hangar" + (large == 1 ? "" : "s") + " here");
            }
            catch (Exception e) { Fail(e); }
        }
    }
}
