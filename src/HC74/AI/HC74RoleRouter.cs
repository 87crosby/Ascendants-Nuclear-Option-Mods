// HC74RoleRouter: the single entry point of the HC-74 AI (design.json dc-1.7 functional.runtime.components.HC74RoleRouter,
// functional.ai.router; harmony_patches[16]; R4 lane runtime-B2 - renamed from the R2 skeleton class HC74AIRouter).
//
// Postfix on AIPilotCombatModes.EnterState(Pilot) (public override, AIPilotCombatModes.cs:132), ordered AFTER the MC-260's global
// postfix (Harmony id com.aryx.cargo1) and at low priority. For owned HC-74 aircraft only, with a server-side AI pilot, it routes by
// HC74RoleRouterLogic.Decide [V functional.ai.router.priority / order_ruling = DECISIONS S2-37]:
//   * cargo station with ammo (rail not dead)                      -> HC74TransportState
//   * pallet station with ammo, runtime guard on, ai.pallet_strike -> HC74PalletStrikeState (DV-11 confirmed, option a)
//   * otherwise                                                    -> stays in the native combat state (with the release guard
//     off the native combat AI flies pallet presets itself: native lip release).
// All other aircraft are untouched: the first test is HC74Plugin.IsOwned.
//
// Coexistence (lead ruling: "re-route HC74 aircraft to our state"): a foreign (MC-260) state is NEVER left on an HC-74 - it is
// replaced by our state when one applies, else by a fresh native combat state (HC74Coexistence.RestoreNativeCombat). Foreign states
// are recognised by assembly (not the game's, not ours).
//
// pilot.AICombatState is always a native AIPilotCombatModes (renewed by HC74AI.SwitchInto when we route out of it), so take-off,
// landing aborts and our own hand-backs all come back through this postfix (MC-36 B1/B2/B3 fix; rule "never sets
// pilot.AICombatState = null"). A role re-check runs on the pilot's native 2 s tick (Pilot.On2sCheck) while the native combat state
// (or a foreign state) is active; its period is config ai.role_recheck_s (2.0) x 0.9.
using System;
using System.Collections.Generic;
using HarmonyLib;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    internal static class HC74RoleRouter
    {
        static int depth;

        /// <summary>Last decision per aircraft (telemetry / UI; never read for routing).</summary>
        internal static readonly Dictionary<HC74AircraftController, string> LastReason = new Dictionary<HC74AircraftController, string>();

        /// <summary>Postfix body: the native combat state <paramref name="entered"/> has just run EnterState for <paramref name="pilot"/>.</summary>
        internal static void OnCombatEntered(AIPilotCombatModes entered, Pilot pilot)
        {
            if (pilot == null) return;
            var aircraft = pilot.aircraft;
            if (!HC74Plugin.IsOwned(aircraft)) return;                // every other aircraft: untouched
            if (depth >= HC74Config.AI.MaxRouteDepth) return;
            var current = pilot.currentState;
            bool foreign = HC74AI.IsForeignState(current);
            // Something else (native code) already moved the pilot on inside EnterState: leave it.
            if (current != entered && !foreign) return;
            if (foreign) HC74Coexistence.TryInstallGuard("foreign state on an HC-74");
            if (pilot.playerControlled) return;

            depth++;
            try
            {
                var c = HC74AircraftController.Get(aircraft);
                HC74AIAgent agent = c != null && HC74AI.CanDrive(c, pilot) ? HC74AI.GetOrCreateAgent(c, pilot) : null;
                string why = "pilot not driven by the HC-74 AI";
                bool routed = agent != null && TryRoute(agent, pilot, foreign, out why);
                if (!routed && foreign && pilot.currentState == current) KeepNative(pilot, current, why);
            }
            finally { depth--; }
        }

        /// <summary>2 s re-check (Pilot.On2sCheck): only while the native combat state (or a foreign state) is active.</summary>
        internal static void Recheck(HC74AIAgent agent)
        {
            var pilot = agent?.Pilot;
            if (pilot == null) return;
            float now = Time.timeSinceLevelLoad;
            if (!HC74RoleRouterLogic.RecheckDue(agent.RouterSettings, now, agent.LastRouteCheck)) return;
            var current = pilot.currentState;
            bool foreign = HC74AI.IsForeignState(current);
            if (!foreign && (current == null || current != pilot.AICombatState)) return;
            if (!HC74AI.CanDrive(agent.Controller, pilot)) return;
            if (depth >= HC74Config.AI.MaxRouteDepth) return;
            if (foreign) HC74Coexistence.TryInstallGuard("foreign state on an HC-74 (re-check)");
            depth++;
            try
            {
                bool routed = TryRoute(agent, pilot, foreign, out string why);
                if (!routed && foreign && pilot.currentState == current) KeepNative(pilot, current, "re-check: " + why);
            }
            finally { depth--; }
        }

        /// <summary>We do not route: a foreign state must not stay on an HC-74, the native combat state takes over.</summary>
        static void KeepNative(Pilot pilot, PilotBaseState foreign, string reason)
        {
            if (!HC74Coexistence.RestoreNativeCombat(pilot, foreign, reason))
                HC74Log.WarnOnce("ai:foreign-kept:" + foreign.GetType().Name,
                    $"HC-74 AI: foreign state {foreign.GetType().Name} could not be replaced on an HC-74 ({reason}); it keeps flying until the next re-check.");
        }

        /// <summary>Gather the router inputs and apply HC74RoleRouterLogic.Decide.</summary>
        static bool TryRoute(HC74AIAgent agent, Pilot pilot, bool replacingForeign, out string why)
        {
            float now = Time.timeSinceLevelLoad;
            agent.LastRouteCheck = now;
            var aircraft = pilot.aircraft;
            var c = agent.Controller;
            var i = new HC74RoleRouterLogic.Inputs
            {
                RouterOn = HC74Plugin.On(HC74AI.RoleRouter),
                TransportOn = HC74Plugin.On(HC74AI.TransportAI),
                PalletStrikeOn = HC74Plugin.On(HC74AI.PalletStrikeAI),
                AgentFailed = agent.Failed,
                HandingBack = agent.HandingBack,
                Suppressed = now < agent.SuppressUntil,
            };
            // the cheap gates first; the station scans only when nothing native-only applies
            if (i.RouterOn && !i.AgentFailed && !i.HandingBack && !i.Suppressed)
            {
                i.MissileInbound = HC74AI.NearestInboundMissile(aircraft) != null;
                i.LowFuel = aircraft.GetFuelLevel() <= HC74Config.AI.MinFuelForMission;
                if (!i.MissileInbound && !i.LowFuel)
                {
                    i.CargoReady = HC74TransportState.WantsControl(agent);
                    i.PalletReady = !i.CargoReady && HC74PalletStrikeState.HasPallets(c);
                    i.GuardActive = c.ReleaseGuard != null && c.ReleaseGuard.Enabled && !c.ReleaseGuard.Failed;
                }
            }
            var route = HC74RoleRouterLogic.Decide(agent.RouterSettings, i, out why);
            LastReason[c] = why;
            switch (route)
            {
                case HC74Route.Transport: Switch(agent, pilot, agent.Transport, replacingForeign); return true;
                case HC74Route.PalletStrike: Switch(agent, pilot, agent.PalletStrike, replacingForeign); return true;
                default: return false;
            }
        }

        static void Switch(HC74AIAgent agent, Pilot pilot, PilotBaseState state, bool replacingForeign)
        {
            if (pilot.currentState == state) return;
            if (replacingForeign)
                HC74Log.InfoOnce("ai:foreign-replaced:" + pilot.currentState.GetType().Name,
                    $"HC-74 AI: replaced foreign state {pilot.currentState.GetType().Name}" +
                    (HC74AI.IsKnownForeignName(pilot.currentState) ? " (MC-260 addon)" : "") + " with " + state.GetType().Name + ".");
            HC74Log.Verbose($"AI {agent.Controller.DisplayName}: -> {state.GetType().Name}.");
            HC74AI.SwitchInto(agent, pilot, state);
        }

        internal static void Forget(HC74AircraftController c)
        {
            if (c != null) LastReason.Remove(c);
        }
    }

    /// <summary>#16 AIPilotCombatModes.EnterState(Pilot) postfix (public override void, AIPilotCombatModes.cs:132). Runs after the
    /// MC-260's global postfix.</summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.EnterState))]
    static class HC74Patch_AICombatEnterState
    {
        static bool Prepare()
        {
            HC74AI.EnsureInitialized();
            return true;    // the switches are read at run time so they can be toggled in game
        }

        [HarmonyAfter(HC74Config.ForeignCargoHarmonyId)]
        [HarmonyPriority(Priority.Low)]
        static void Postfix(AIPilotCombatModes __instance, Pilot pilot)
        {
            try { HC74RoleRouter.OnCombatEntered(__instance, pilot); }
            catch (Exception e) { HC74Log.WarnOnce("ai:router:" + e.GetType().Name, "HC-74 AI routing failed; the pilot stays in its current (native) state: " + e); }
        }
    }
}
