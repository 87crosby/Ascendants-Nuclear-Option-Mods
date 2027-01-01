// Head-up display and fixed-gear corrections for the aircraft that build on the stock gauges (2.7.3).
//   - Loading screen: the placeholder name stays hidden until the start animation really plays.
//   - Throttle gauge: no AFTERBURNER without reheat, no AIRBRAKE without an air brake.
//   - Fixed gear: no gear icon, no gear key, weapons never locked by the gear.
// Both head-up displays (flat and solid) are covered. Aircraft that are not listed keep the stock behaviour.
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using GearState = LandingGear.GearState;

namespace ArmoryRuntime
{
    public static class ArmoryHud
    {
        // Everything here acts on Ascendant's own aircraft alone. The game's aircraft and those of other authors stay as they are.
        static readonly HashSet<string> Ours = new HashSet<string>(StringComparer.Ordinal)
        {
            "AH1Z", "AH64E", "AN225", "AT99", "B1B", "B21", "B36M", "B47M", "B52H", "B58", "BSO1", "C17", "C21", "CI109",
            "F15EX", "F35A", "F47", "FB48", "FB62", "FS72", "H20", "H6K", "HC74", "HC77", "HC87", "HC88", "IL76", "J10C",
            "J15", "J20", "J35", "J36", "J50", "KA52", "KC46", "MC36", "MH47", "MH60X", "MI26", "MI28", "MI8", "MIG31BM",
            "MIG35", "MV75", "OA190", "PALA36", "PB264", "SA2", "SB1", "SU34", "SU35", "SU47", "SU57", "TU160", "TU95", "UH1Y",
            "XB70M", "Y20", "YF23", "Z10", "Z11", "Z19", "Z20", "Z21", "Z9"
        };

        // Skids, or wheels on legs that never fold.
        static readonly HashSet<string> FixedGear = new HashSet<string>(StringComparer.Ordinal)
        {
            "AH1Z", "AH64E", "AT99", "MH47", "MH60X", "MI26", "MI8", "SA2", "UH1Y", "Z10", "Z11", "Z19", "Z20", "Z21"
        };

        // Engines without reheat behind a gauge that announces it.
        static readonly HashSet<string> NoAfterburner = new HashSet<string>(StringComparer.Ordinal)
        {
            "B21", "B36M", "B47M", "B52H", "H20", "H6K", "HC74", "HC77", "IL76", "MC36", "PALA36", "PB264", "TU95", "Y20"
        };

        // Nothing opens at idle on these, behind a gauge that announces an air brake.
        static readonly HashSet<string> NoAirbrake = new HashSet<string>(StringComparer.Ordinal)
        {
            "B36M", "B47M", "B58", "H6K", "IL76", "PB264", "TU95", "Y20"
        };

        static ManualLogSource log;
        static FieldInfo flatRegions, flatRegionName;

        public static bool HasFixedGear(Aircraft aircraft) => aircraft && aircraft.definition && Listed(FixedGear, aircraft);
        static bool IsOurs(Aircraft aircraft) => aircraft && aircraft.definition && Listed(Ours, aircraft);
        static bool Listed(HashSet<string> keys, Aircraft aircraft) => aircraft.definition.jsonKey is string key && keys.Contains(key);

        internal static void Install(Harmony harmony, ManualLogSource logger)
        {
            log = logger;
            Group("loading screen", () =>
            {
                Patch(harmony, typeof(PhysicalLoadingScreen), nameof(PhysicalLoadingScreen.Initialize), null, null, nameof(HideUntilPlayed));
                Patch(harmony, typeof(PhysicalLoadingScreen), nameof(PhysicalLoadingScreen.PlayStartupAnimation), null, nameof(ShowToPlay), null);
            });
            Group("throttle gauges", () =>
            {
                flatRegions = AccessTools.Field(typeof(ThrottleGauge), "throttleRegions");
                flatRegionName = AccessTools.Field(flatRegions.FieldType.GetElementType(), "name");
                Patch(harmony, typeof(ThrottleGauge), nameof(ThrottleGauge.Initialize), null, nameof(FlatThrottle), null);
                Patch(harmony, typeof(PhysicalThrottleGauge), nameof(PhysicalThrottleGauge.Initialize), null, nameof(SolidThrottle), null);
            });
            Group("fixed gear", () =>
            {
                Patch(harmony, typeof(Aircraft), nameof(Aircraft.SetGear), new[] { typeof(GearState) }, nameof(StateStaysArmed), null);
                Patch(harmony, typeof(Aircraft), nameof(Aircraft.SetGear), new[] { typeof(bool) }, nameof(NoLever), null);
                Patch(harmony, typeof(Aircraft), "GearStateChanged", new[] { typeof(bool) }, nameof(NoTravel), null);
                Patch(harmony, typeof(LandingGear), "LandingGear_OnSetGear", new[] { typeof(Aircraft.OnSetGear) }, nameof(LegsStayDown), null);
                Patch(harmony, typeof(Aircraft), nameof(Aircraft.CheckRadarAlt), null, nameof(BeforeAltitude), nameof(AfterAltitude));
                Patch(harmony, typeof(GearIndicator), nameof(GearIndicator.Refresh), null, nameof(NoFlatIcon), null);
                Patch(harmony, typeof(PhysicalGearIndicator), nameof(PhysicalGearIndicator.Refresh), null, nameof(NoSolidIcon), null);
            });
        }

        // One group that no longer fits a later game must not take the weapons of the Armory down with it.
        static void Group(string name, Action install)
        {
            try { install(); }
            catch (Exception e) { log.LogError("Head-up display: " + name + " left as in the game: " + e); }
        }

        // Before the patches of the single aircraft: a prefix that answers the call skips the ones after it.
        static void Patch(Harmony harmony, Type type, string name, Type[] arguments, string prefix, string postfix)
        {
            var method = AccessTools.DeclaredMethod(type, name, arguments) ?? throw new MissingMethodException(type.FullName, name);
            harmony.Patch(method,
                prefix == null ? null : new HarmonyMethod(typeof(ArmoryHud), prefix) { priority = Priority.First },
                postfix == null ? null : new HarmonyMethod(typeof(ArmoryHud), postfix) { priority = Priority.Last });
        }

        // ---- loading screen ----

        // The prefab shows "[VeryLongAndVeryCoolAppName" and a full bar. The game hides them only for a start in the air or at the
        // end of the animation, and the animation needs the boot sequence of a stock tactical screen and the cockpit view.
        static void HideUntilPlayed(PhysicalLoadingScreen __instance, Aircraft ___aircraft)
        {
            if (!__instance.IsPlaying && IsOurs(___aircraft)) __instance.gameObject.SetActive(false);
        }

        static void ShowToPlay(PhysicalLoadingScreen __instance, Aircraft ___aircraft, TextMeshPro ___appNameText)
        {
            if (!IsOurs(___aircraft)) return;
            if (___appNameText) ___appNameText.text = string.Empty;
            __instance.gameObject.SetActive(true);
        }

        // ---- throttle gauges ----

        // The gauges belong to one aircraft and are made again for the next one, so nothing is restored.
        static void FlatThrottle(ThrottleGauge __instance, Aircraft aircraft, ref bool ___airbrake, ref bool ___afterburner, Transform ___throttleBoundaryPivot)
        {
            if (!aircraft || !aircraft.definition) return;
            if (Listed(NoAfterburner, aircraft))
            {
                ___afterburner = false;
                flatRegions.SetValue(__instance, Array.CreateInstance(flatRegions.FieldType.GetElementType(), 0));
                if (___throttleBoundaryPivot) ___throttleBoundaryPivot.gameObject.SetActive(false);
            }
            if (Listed(NoAirbrake, aircraft))
            {
                ___airbrake = false;
                foreach (var region in (Array)flatRegions.GetValue(__instance))
                    if ((string)flatRegionName.GetValue(region) == "AIRBRAKE") flatRegionName.SetValue(region, "0%");
            }
        }

        static void SolidThrottle(Aircraft aircraft, ref bool ___airbrake, ref bool ___afterburner,
            ref PhysicalThrottleGauge.ThrottleRegion[] ___throttleRegions, Transform ___throttleBoundaryPivot)
        {
            if (!aircraft || !aircraft.definition) return;
            if (Listed(NoAfterburner, aircraft))
            {
                ___afterburner = false;
                ___throttleRegions = new PhysicalThrottleGauge.ThrottleRegion[0];
                if (___throttleBoundaryPivot) ___throttleBoundaryPivot.gameObject.SetActive(false);
            }
            if (Listed(NoAirbrake, aircraft))
            {
                ___airbrake = false;
                foreach (var region in ___throttleRegions) if (region.name == "AIRBRAKE") region.name = "0%";
            }
        }

        // ---- fixed gear ----

        // Weapon safety, target designator, target markers and the computer pilot all ask the gear state whether the aircraft is
        // ready to fight. A gear that cannot move must not answer that question, so the state is "up and locked" from the first
        // moment and never changes. Each leg hears "down and locked" instead.
        static void StateStaysArmed(Aircraft __instance, ref GearState gearState)
        {
            if (!HasFixedGear(__instance)) return;
            gearState = GearState.LockedRetracted;
            if (__instance.gearState == GearState.Uninitialized && !__instance.GetComponent<ArmoryLandingAids>())
                __instance.gameObject.AddComponent<ArmoryLandingAids>().aircraft = __instance;
        }

        // The gear key, the radial menu, the computer pilot and the aircraft's own code end here. Nothing is sent to the server.
        static bool NoLever(Aircraft __instance)
        {
            if (!HasFixedGear(__instance)) return true;
            if (__instance.gearDeployed) __instance.NetworkgearDeployed = false;
            if (__instance.gearState == GearState.Uninitialized) __instance.SetGear(GearState.LockedRetracted);
            return false;
        }

        static bool NoTravel(Aircraft __instance)
        {
            if (!HasFixedGear(__instance)) return true;
            if (__instance.gearState == GearState.Uninitialized) __instance.SetGear(GearState.LockedRetracted);
            return false;
        }

        static void LegsStayDown(Aircraft ___aircraft, ref Aircraft.OnSetGear e)
        {
            if (HasFixedGear(___aircraft)) e.gearState = GearState.LockedExtended;
        }

        // The take-off music plays when the aircraft leaves the ground with its gear down.
        static void BeforeAltitude(Aircraft __instance, out bool __state)
        {
            __state = !__instance.gearDeployed && HasFixedGear(__instance);
            if (__state) __instance.gearDeployed = true;
        }

        static void AfterAltitude(Aircraft __instance, bool __state)
        {
            if (__state) __instance.gearDeployed = false;
        }

        static bool NoFlatIcon(Aircraft ___aircraft, Image ___gearIcon, Image ___brakeIcon, TextMeshProUGUI ___lowerGearText)
        {
            if (!HasFixedGear(___aircraft)) return true;
            Off(___gearIcon); Off(___brakeIcon); Off(___lowerGearText);
            return false;
        }

        static bool NoSolidIcon(Aircraft ___aircraft, MeshRenderer ___gearIconRenderer, MeshRenderer ___brakeIconRenderer, TextMeshPro ___lowerGearDisplay)
        {
            if (!HasFixedGear(___aircraft)) return true;
            if (___gearIconRenderer && ___gearIconRenderer.enabled) ___gearIconRenderer.enabled = false;
            if (___brakeIconRenderer && ___brakeIconRenderer.enabled) ___brakeIconRenderer.enabled = false;
            Off(___lowerGearDisplay);
            return false;
        }

        static void Off(Behaviour shown) { if (shown && shown.enabled) shown.enabled = false; }
    }

    /// <summary>
    /// The gear lever also worked the landing lights and the landing camera. Fixed gear has no lever, so both follow the
    /// landing itself: on the ground, or low and slow with no target selected.
    /// </summary>
    public sealed class ArmoryLandingAids : MonoBehaviour
    {
        const float LowIn = 12f, LowOut = 18f, SlowIn = 8f, SlowOut = 14f, Parked = .5f, Settle = 1f;
        static readonly AccessTools.FieldRef<Aircraft, Action<Aircraft.OnSetGear>> Listeners =
            AccessTools.FieldRefAccess<Aircraft, Action<Aircraft.OnSetGear>>("onSetGear");

        public Aircraft aircraft;
        float held;
        bool landing, safe, safeKnown;

        public bool Landing => landing;

        void Update()
        {
            if (!aircraft || aircraft.disabled) { enabled = false; return; }
            bool local = GameManager.IsLocalAircraft(aircraft);
            bool aimed = local && aircraft.weaponManager && aircraft.weaponManager.GetTargetList().Count > 0;
            bool near = landing
                ? aircraft.radarAlt < LowOut && aircraft.speed < SlowOut
                : aircraft.radarAlt < LowIn && aircraft.speed < SlowIn;
            bool want = near && !aimed;
            held = want == landing ? 0f : held + Time.deltaTime;
            // A selected target takes the camera at once.
            if (held > (landing && aimed ? 0f : Settle)) { held = 0f; landing = want; Tell(landing ? GearState.LockedExtended : GearState.LockedRetracted, local, false); }
            if (local) Safety();
        }

        // The stock ground safety ends half a metre above the ground. The panel reads it only when the gear moves.
        void Safety()
        {
            var station = aircraft.weaponManager ? aircraft.weaponManager.currentWeaponStation : null;
            if (station == null) return;
            bool now = station.SafetyIsOn(aircraft);
            if (safeKnown && now == safe) return;
            safe = now; safeKnown = true;
            Tell(GearState.LockedRetracted, true, true);
        }

        void Tell(GearState state, bool local, bool panel)
        {
            var listeners = Listeners(aircraft);
            if (listeners == null) return;
            var message = new Aircraft.OnSetGear { gearState = state };
            foreach (Action<Aircraft.OnSetGear> listener in listeners.GetInvocationList())
            {
                var owner = listener.Method.DeclaringType;
                bool meant = panel ? owner == typeof(WeaponStatus) : owner?.DeclaringType == typeof(NavLights) || local && owner == typeof(TargetCam);
                if (meant) listener(message);
            }
        }
    }
}
