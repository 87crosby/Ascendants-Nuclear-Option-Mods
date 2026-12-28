// HC77YawDamper (R8, DECISIONS S2-89, RF2-P7): washed-out yaw-rate damping for every owned-AI HC-77 state.
//
// Why: native AutopilotPlane.AutoAim drives the rudder bang-bang (yaw gate num > 20 deg -> 0, AutopilotPlane.cs:117) and entered yaw
// limit cycles on the HC-77 in the 0.5.2 re-fly: run 18 released cargo at beta 11.1 deg (orbit entry off the tangent) and lost the
// lower aft walls inside a native landing-pattern cycle (|beta| <= 21.7 deg, |r| <= 31 deg/s) [M refly-0.5.2.md (b) / (c)].
// What: a postfix on AutopilotPlane.AutoAim (public override, AutopilotPlane.cs:29) for server-side, AI-flown, owned HC-77s, whatever
// state called it (HC77TransportState, HC77PalletStrikeState, the native combat / landing hand-backs): yaw -= clamp(k(EAS) x r_hp),
// r_hp = body yaw rate minus its low-pass (washout tau), k from ai.yaw_damper.gain_table (HC77AiFlightLogic.YawDamp). AutoAim ends with
// aircraft.FilterInputs() (AutopilotPlane.cs:122), which filters controlInputs in place (Aircraft.cs:1607-1617); the surfaces read
// controlInputs, so the postfix acts like the R7 strike damper written after AutoAim. Skipped below ai.yaw_damper.min_radar_alt_m, for
// players / clients, and while the strike state's own S2-87e damper acts (no double damping). HC-77-only code; MC-36 is informed by the
// lead (its transport state shares the logic).
using System;
using System.Collections.Generic;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    internal static class HC77YawDamper
    {
        sealed class Entry { public HC77YawDamperState St; public float LastT = -1f; }

        static readonly Dictionary<Aircraft, Entry> state = new Dictionary<Aircraft, Entry>();
        static readonly Dictionary<HC77RuntimeConfig, HC77YawDamperSettings> settings = new Dictionary<HC77RuntimeConfig, HC77YawDamperSettings>();
        static float nextPrune;

        internal static HC77YawDamperSettings SettingsFor(HC77AircraftController c)
        {
            var cfg = c?.Config;
            if (cfg == null) return null;
            if (settings.TryGetValue(cfg, out var s)) return s;
            s = HC77YawDamperSettings.From(cfg);
            foreach (var m in s.Missing) HC77Log.WarnOnce("ai:yawdamper:missing:" + m, $"HC-77 AI yaw damper: config key '{m}' absent; built-in value used (dc-1.12 key, S2-89).");
            return settings[cfg] = s;
        }

        /// <summary>Last damper output of an aircraft (telemetry): rudder delta, high-passed rate (rad/s), gain.</summary>
        public static bool Last(Aircraft a, out float delta, out float rateHp, out float gain)
        {
            delta = rateHp = gain = 0f;
            if (a == null || !state.TryGetValue(a, out var e)) return false;
            delta = e.St.LastDelta; rateHp = e.St.LastRateHp; gain = e.St.LastGain;
            return true;
        }

        internal static void Apply(AutopilotPlane ap)
        {
            var a = ap != null ? ap.aircraft : null;
            if (a == null || !a.IsServer || a.Player != null) return;
            if (HC77AiFlightGuard.IsActiveFor(a)) return;
            var c = HC77AircraftController.Get(a);
            if (c == null || c.IsPreview) return;
            var pilots = a.pilots;
            var pilot = pilots != null && pilots.Length > 0 ? pilots[0] : null;
            if (pilot == null || pilot.playerControlled) return;
            var s = SettingsFor(c);
            if (s == null || !s.Enabled) return;
            float now = Time.timeSinceLevelLoad;
            if (!state.TryGetValue(a, out var e)) state[a] = e = new Entry();
            float dt = e.LastT < 0f ? 0f : Mathf.Clamp(now - e.LastT, 0f, 0.5f);
            if (e.LastT >= 0f && now - e.LastT > 1f) e.St.Init = false;          // AutoAim was not called for a while: restart the washout
            e.LastT = now;
            var agent = HC77AI.GetAgent(c);
            bool strikeOwn = agent != null && pilot.currentState == agent.PalletStrike && agent.PalletStrike.OwnDamperActive;
            var inputs = a.GetInputs();
            if (inputs == null) return;
            float eas = c.SampleIas(out _, out _);
            inputs.yaw = HC77AiFlightLogic.YawDamp(s, ref e.St, inputs.yaw, HC77AI.YawRate(a), eas, a.radarAlt, dt, apply: !strikeOwn);
            if (now >= nextPrune) Prune(now);
        }

        static readonly List<Aircraft> dead = new List<Aircraft>();
        static void Prune(float now)
        {
            nextPrune = now + 30f;
            dead.Clear();
            foreach (var kv in state) if (kv.Key == null || now - kv.Value.LastT > 30f) dead.Add(kv.Key);
            foreach (var k in dead) state.Remove(k);
        }
    }

    /// <summary>P22 (R8, S2-89; design harmony_patches[21] since dc-1.12, patch-map index 21) AutopilotPlane.AutoAim (public override,
    /// AutopilotPlane.cs:29): washed-out yaw-rate damping for owned AI HC-77s after the native autopilot wrote its inputs.</summary>
    [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim), new[] { typeof(GlobalPosition), typeof(bool), typeof(bool), typeof(bool), typeof(float), typeof(float), typeof(bool), typeof(float), typeof(Vector3) })]
    static class HC77Patch_P22_AutopilotPlaneAutoAim
    {
        static void Postfix(AutopilotPlane __instance)
        {
            try { HC77YawDamper.Apply(__instance); }
            catch (Exception e) { HC77Log.WarnOnce("p22", "AutopilotPlane.AutoAim yaw-damper hook failed; native yaw unchanged: " + e.Message); }
        }
    }
}
