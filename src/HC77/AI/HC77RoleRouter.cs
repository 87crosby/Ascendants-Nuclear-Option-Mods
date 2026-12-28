// HC77RoleRouter: the single entry point of the HC-77 AI (design.json dc-1.7 functional.runtime.components.HC77RoleRouter,
// functional.ai.router; harmony_patches[16]; R4 lane runtime-B2 - renamed from the R2 skeleton class HC77AIRouter).
//
// Postfix on AIPilotCombatModes.EnterState(Pilot) (public override, AIPilotCombatModes.cs:132), ordered AFTER the MC-260's global
// postfix (Harmony id com.aryx.cargo1) and at low priority. For owned HC-77 aircraft only, with a server-side AI pilot, it routes by
// HC77RoleRouterLogic.Decide [V functional.ai.router.priority / order_ruling = DECISIONS S2-37]:
//   * cargo station with ammo (rail not dead)                      -> HC77TransportState
//   * pallet station with ammo, runtime guard on, ai.pallet_strike -> HC77PalletStrikeState (DV-11 confirmed, option a)
//   * otherwise                                                    -> stays in the native combat state (with the release guard
//     off the native combat AI flies pallet presets itself: native lip release).
// All other aircraft are untouched: the first test is HC77Plugin.IsOwned.
//
// Coexistence (lead ruling: "re-route HC77 aircraft to our state"): a foreign (MC-260) state is NEVER left on an HC-77 - it is
// replaced by our state when one applies, else by a fresh native combat state (HC77Coexistence.RestoreNativeCombat). Foreign states
// are recognised by assembly (not the game's, not ours).
//
// pilot.AICombatState is always a native AIPilotCombatModes (renewed by HC77AI.SwitchInto when we route out of it), so take-off,
// landing aborts and our own hand-backs all come back through this postfix (MC-36 B1/B2/B3 fix; rule "never sets
// pilot.AICombatState = null"). A role re-check runs on the pilot's native 2 s tick (Pilot.On2sCheck) while the native combat state
// (or a foreign state) is active; its period is config ai.role_recheck_s (2.0) x 0.9.
using System;
using System.Collections.Generic;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    internal static class HC77RoleRouter
    {
        static int depth;

        /// <summary>Last decision per aircraft (telemetry / UI; never read for routing).</summary>
        internal static readonly Dictionary<HC77AircraftController, string> LastReason = new Dictionary<HC77AircraftController, string>();

        /// <summary>Postfix body: the native combat state <paramref name="entered"/> has just run EnterState for <paramref name="pilot"/>.</summary>
        internal static void OnCombatEntered(AIPilotCombatModes entered, Pilot pilot)
        {
            if (pilot == null) return;
            var aircraft = pilot.aircraft;
            if (!HC77Plugin.IsOwned(aircraft)) return;                // every other aircraft: untouched
            if (depth >= HC77Config.AI.MaxRouteDepth) return;
            var current = pilot.currentState;
            bool foreign = HC77AI.IsForeignState(current);
            // Something else (native code) already moved the pilot on inside EnterState: leave it.
            if (current != entered && !foreign) return;
            if (foreign) HC77Coexistence.TryInstallGuard("foreign state on an HC-77");
            if (pilot.playerControlled) return;

            depth++;
            try
            {
                var c = HC77AircraftController.Get(aircraft);
                HC77AIAgent agent = c != null && HC77AI.CanDrive(c, pilot) ? HC77AI.GetOrCreateAgent(c, pilot) : null;
                string why = "pilot not driven by the HC-77 AI";
                bool routed = agent != null && TryRoute(agent, pilot, foreign, out why);
                if (!routed && foreign && pilot.currentState == current) KeepNative(pilot, current, why);
            }
            finally { depth--; }
        }

        /// <summary>2 s re-check (Pilot.On2sCheck): only while the native combat state (or a foreign state) is active.</summary>
        internal static void Recheck(HC77AIAgent agent)
        {
            var pilot = agent?.Pilot;
            if (pilot == null) return;
            float now = Time.timeSinceLevelLoad;
            if (!HC77RoleRouterLogic.RecheckDue(agent.RouterSettings, now, agent.LastRouteCheck)) return;
            var current = pilot.currentState;
            bool foreign = HC77AI.IsForeignState(current);
            if (!foreign && (current == null || current != pilot.AICombatState)) return;
            if (!HC77AI.CanDrive(agent.Controller, pilot)) return;
            if (depth >= HC77Config.AI.MaxRouteDepth) return;
            if (foreign) HC77Coexistence.TryInstallGuard("foreign state on an HC-77 (re-check)");
            depth++;
            try
            {
                bool routed = TryRoute(agent, pilot, foreign, out string why);
                if (!routed && foreign && pilot.currentState == current) KeepNative(pilot, current, "re-check: " + why);
            }
            finally { depth--; }
        }

        /// <summary>We do not route: a foreign state must not stay on an HC-77, the native combat state takes over.</summary>
        static void KeepNative(Pilot pilot, PilotBaseState foreign, string reason)
        {
            if (!HC77Coexistence.RestoreNativeCombat(pilot, foreign, reason))
                HC77Log.WarnOnce("ai:foreign-kept:" + foreign.GetType().Name,
                    $"HC-77 AI: foreign state {foreign.GetType().Name} could not be replaced on an HC-77 ({reason}); it keeps flying until the next re-check.");
        }

        /// <summary>Gather the router inputs and apply HC77RoleRouterLogic.Decide.</summary>
        static bool TryRoute(HC77AIAgent agent, Pilot pilot, bool replacingForeign, out string why)
        {
            float now = Time.timeSinceLevelLoad;
            agent.LastRouteCheck = now;
            var aircraft = pilot.aircraft;
            var c = agent.Controller;
            var i = new HC77RoleRouterLogic.Inputs
            {
                RouterOn = HC77Plugin.On(HC77AI.RoleRouter),
                TransportOn = HC77Plugin.On(HC77AI.TransportAI),
                PalletStrikeOn = HC77Plugin.On(HC77AI.PalletStrikeAI),
                AgentFailed = agent.Failed,
                HandingBack = agent.HandingBack,
                Suppressed = now < agent.SuppressUntil,
            };
            // the cheap gates first; the station scans only when nothing native-only applies
            if (i.RouterOn && !i.AgentFailed && !i.HandingBack && !i.Suppressed)
            {
                i.MissileInbound = HC77AI.NearestInboundMissile(aircraft) != null;
                i.LowFuel = aircraft.GetFuelLevel() <= HC77Config.AI.MinFuelForMission;
                if (!i.MissileInbound && !i.LowFuel)
                {
                    i.CargoReady = HC77TransportState.WantsControl(agent);
                    i.PalletReady = !i.CargoReady && HC77PalletStrikeState.HasPallets(c);
                    i.GuardActive = c.ReleaseGuard != null && c.ReleaseGuard.Enabled && !c.ReleaseGuard.Failed;
                }
            }
            var route = HC77RoleRouterLogic.Decide(agent.RouterSettings, i, out why);
            LastReason[c] = why;
            switch (route)
            {
                case HC77Route.Transport: Switch(agent, pilot, agent.Transport, replacingForeign); return true;
                case HC77Route.PalletStrike: Switch(agent, pilot, agent.PalletStrike, replacingForeign); return true;
                default: return false;
            }
        }

        static void Switch(HC77AIAgent agent, Pilot pilot, PilotBaseState state, bool replacingForeign)
        {
            if (pilot.currentState == state) return;
            if (replacingForeign)
                HC77Log.InfoOnce("ai:foreign-replaced:" + pilot.currentState.GetType().Name,
                    $"HC-77 AI: replaced foreign state {pilot.currentState.GetType().Name}" +
                    (HC77AI.IsKnownForeignName(pilot.currentState) ? " (MC-260 addon)" : "") + " with " + state.GetType().Name + ".");
            HC77Log.Verbose($"AI {agent.Controller.DisplayName}: -> {state.GetType().Name}.");
            HC77AI.SwitchInto(agent, pilot, state);
        }

        internal static void Forget(HC77AircraftController c)
        {
            if (c != null) LastReason.Remove(c);
        }
    }

    /// <summary>#16 AIPilotCombatModes.EnterState(Pilot) postfix (public override void, AIPilotCombatModes.cs:132). Runs after the
    /// MC-260's global postfix.</summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.EnterState))]
    static class HC77Patch_AICombatEnterState
    {
        static bool Prepare()
        {
            HC77AI.EnsureInitialized();
            return true;    // the switches are read at run time so they can be toggled in game
        }

        [HarmonyAfter(HC77Config.ForeignCargoHarmonyId)]
        [HarmonyPriority(Priority.Low)]
        static void Postfix(AIPilotCombatModes __instance, Pilot pilot)
        {
            try { HC77RoleRouter.OnCombatEntered(__instance, pilot); }
            catch (Exception e) { HC77Log.WarnOnce("ai:router:" + e.GetType().Name, "HC-77 AI routing failed; the pilot stays in its current (native) state: " + e); }
        }
    }
}
