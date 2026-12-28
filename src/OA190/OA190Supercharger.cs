// OA190Supercharger (lead ruling L10; PERF.md section 7; perf_targets.json supercharger): full rated power up to the critical
// altitude (5.7 km, sigma 0.5766), the native density law above it, for the OA-190's TurbineEngine only.
//
// Native facts (decompiled Assembly-CSharp, game_api.py, read only):
//   * TurbineEngine.Update (TurbineEngine.cs:267-339). Running branch: :287 currentPower = currentRPM / maxRPM x maxPower x throttle;
//     :288 currentPower *= aircraft.airDensity / 1.225f (the density line); :289-292 zero below minRPM; :293-297 x startedAmount;
//     :298 heatSource.intensity = Lerp(IRMin, IRMax, currentPower / maxPower). Not running: :311 currentPower = 0.
//     :333 powerRatio = currentPower^2 / maxPower^2; :334-337 once per second UseFuel(powerRatio x maxFuelConsumption), which sets
//     lastFuelCheck = Time.timeSinceLevelLoad (:174-178) and draws through Aircraft.UseFuel (Aircraft.cs:965-984).
//   * Transmission reads GetPower() = currentPower (TurbineEngine.cs:140-143), so the prop receives the delivered power.
//   * powerRatio is read only by Animate (:255/:258, audio; it runs inside Update before this postfix) and the fuel line.
// Postfix (OA190 engines only, gate = UnitDefinition.jsonKey "OA190"; switch [Features] Supercharger, default on):
//   * Skipped when aircraft is null (Update returned early at :269-272 without recomputing currentPower: multiplying a kept value
//     would compound), when currentPower <= 0 (stopped, below minRPM, not started) or airDensity <= 0.2 (engine off natively).
//   * Otherwise currentPower was recomputed from scratch on this Update, so one multiplication never compounds across frames:
//     currentPower *= OA190SuperchargerLogic.Factor(sigma, sigmaCrit) = max(1, min(1, sigma/sigmaCrit)/sigma).
//   * powerRatio = (currentPower / maxPower)^2; when this Update just ran the native fuel tick (lastFuelCheck == timeSinceLevelLoad),
//     Aircraft.UseFuel((ratioNew - ratioNative) x maxFuelConsumption) so the fuel flow follows the delivered power.
//   * IR untouched: heatSource.intensity was set at :298 from the native power before the postfix.
// Fallback: switch off or a missing native member -> the native sigma law (all A/B floors are set on it, L10).
// Cost: one postfix per Update per TurbineEngine in the scene; non-OA190 engines leave after one reference compare chain.
using System;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace OA190Runtime
{
    public static class OA190Supercharger
    {
        public static ConfigEntry<bool> Enabled;
        static readonly AccessTools.FieldRef<TurbineEngine, float> LastFuelCheck = OA190Reflect.Field<TurbineEngine, float>("lastFuelCheck");
        static readonly AccessTools.FieldRef<TurbineEngine, float> MaxFuelConsumption = OA190Reflect.Field<TurbineEngine, float>("maxFuelConsumption");

        /// <summary>Last factor applied (telemetry / QA log; 1 when idle).</summary>
        public static float LastFactor { get; private set; } = 1f;
        /// <summary>Updates in which the factor was above 1 (session count, telemetry only).</summary>
        public static long BoostedUpdates { get; private set; }
        /// <summary>Extra fuel drawn by the supercharger this session (kg).</summary>
        public static double ExtraFuelKg { get; private set; }

        static bool initialized;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Enabled = OA190Plugin.BindSwitch("Features", "Supercharger", true,
                "OA-190 only (L10): full rated engine power up to 5.7 km (critical altitude), the native density law above it; fuel flow follows " +
                "the delivered power; IR signature unchanged. Off = native density law at every altitude.");
        }

        internal static void Apply(TurbineEngine engine)
        {
            var a = engine.aircraft;
            if (a == null) return;                                    // native returned early: currentPower not recomputed
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, OA190Names.DefinitionKey, StringComparison.Ordinal)) return;
            if (!OA190Plugin.On(Enabled)) return;
            float p = engine.currentPower;
            if (!(p > 0f)) return;
            float rho = a.airDensity;
            if (!(rho > OA190Config.Supercharger.MinAirDensity)) return;
            float f = OA190SuperchargerLogic.Factor(rho / OA190Config.Supercharger.SeaLevelDensity, OA190Config.Supercharger.SigmaCrit);
            LastFactor = f;
            if (!(f > 1f)) return;
            float maxPower = engine.maxPower;
            float ratioNative = engine.powerRatio;
            engine.currentPower = p * f;
            float ratioNew = OA190SuperchargerLogic.PowerRatio(engine.currentPower, maxPower);
            engine.powerRatio = ratioNew;
            BoostedUpdates++;
            if (LastFuelCheck != null && MaxFuelConsumption != null && LastFuelCheck(engine) == Time.timeSinceLevelLoad)
            {
                float extra = OA190SuperchargerLogic.ExtraFuel(ratioNative, ratioNew, MaxFuelConsumption(engine));
                if (extra > 0f)
                {
                    a.UseFuel(extra);
                    ExtraFuelKg += extra;
                }
            }
        }
    }

    /// <summary>TurbineEngine.Update (private): supercharger postfix (OA190Supercharger).</summary>
    [HarmonyPatch(typeof(TurbineEngine), "Update")]
    static class OA190Patch_Supercharger
    {
        static bool Prepare()
        {
            OA190Supercharger.EnsureInitialized();
            return true;
        }

        static void Postfix(TurbineEngine __instance)
        {
            try { OA190Supercharger.Apply(__instance); }
            catch (Exception e) { OA190Log.WarnOnce("supercharger:fail", "supercharger postfix failed; the engine keeps the native density law: " + e.Message); }
        }
    }
}
