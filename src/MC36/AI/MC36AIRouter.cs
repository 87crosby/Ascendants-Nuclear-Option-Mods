// MC36AIRouter: the single entry point of the MC-36 AI (design.json runtime.components.MC36RoleRouter,
// runtime.harmony_patches[0]).
//
// Postfix on AIPilotCombatModes.EnterState(Pilot) (public override, verified in rt-work/il/AIPilotCombatModes.cs), ordered
// AFTER the MC-260's global postfix (Harmony id com.aryx.cargo1) and at low priority. For owned MC-36 aircraft only, with a
// server-side AI pilot, it routes by MC36Config.RoleRouter.MissionPriority (design: TransportThenGunshipThenCombat):
//   * cargo station with ammo (rail not dead) -> MC36TransportState
//   * eligible side-gun station + target      -> MC36GunshipState
//   * otherwise                               -> stays in the native combat state.
// All other aircraft are untouched: the first test is MC36Plugin.IsOwned.
//
// Coexistence (lead ruling: "re-route MC36 aircraft to our state"): a foreign (MC-260) state is NEVER left on an MC-36.
//   * it is replaced by our state when one applies, or
//   * it is replaced by a fresh native combat state (MC36Coexistence.RestoreNativeCombat: reverse-patched original EnterState,
//     so the MC-260 postfix does not fire again) whenever we do not route: RoleRouter / TransportAI off ("Off = native AI
//     only"), our own hand-back in progress, suppression after a missile abort, missile inbound, low fuel, failed agent.
//   * when the coexistence guard is installed (MC36Coexistence.TryInstallGuard) the MC-260 postfix skips MC-36 aircraft and no
//     foreign state appears at all; the router then only sees the native combat state.
// Foreign states are recognised by assembly (not the game's, not ours); type names only for the log (no Aryx type reference).
//
// pilot.AICombatState is always a native AIPilotCombatModes (renewed by MC36AI.SwitchInto when we route out of it), so
// take-off (AIPilotTakeoffState -> AICombatState), landing aborts (AIPilotLandingState -> AICombatState) and our own
// hand-backs all come back through this postfix (fixes MC-260 B1/B2/B3). A role re-check also runs on the pilot's native 2 s
// tick (Pilot.On2sCheck) while the native combat state (or a foreign state) is active.
using System;
using HarmonyLib;
using UnityEngine;

namespace MC36Runtime
{
    internal static class MC36AIRouter
    {
        static int depth;

        /// <summary>Postfix body: the native combat state <paramref name="entered"/> has just run EnterState for <paramref name="pilot"/>.</summary>
        internal static void OnCombatEntered(AIPilotCombatModes entered, Pilot pilot)
        {
            if (pilot == null) return;
            var aircraft = pilot.aircraft;
            if (!MC36Plugin.IsOwned(aircraft)) return;                // every other aircraft: untouched
            if (depth >= MC36Config.AI.MaxRouteDepth) return;
            var current = pilot.currentState;
            bool foreign = MC36AI.IsForeignState(current);
            // Something else (native code) already moved the pilot on inside EnterState: leave it.
            if (current != entered && !foreign) return;
            if (foreign) MC36Coexistence.TryInstallGuard("foreign state on an MC-36");
            if (pilot.playerControlled) return;

            depth++;
            try
            {
                bool routed = false;
                var c = MC36AircraftController.Get(aircraft);
                MC36AIAgent agent = c != null && MC36AI.CanDrive(c, pilot) ? MC36AI.GetOrCreateAgent(c, pilot) : null;
                if (agent != null && !agent.HandingBack && !agent.Failed && MC36Plugin.On(MC36AI.RoleRouter))
                    routed = TryRoute(agent, pilot, foreign);
                if (!routed && foreign && pilot.currentState == current)
                    KeepNative(pilot, current, agent == null ? "pilot not driven by the MC-36 AI"
                        : agent.HandingBack ? "MC-36 hand-back" : agent.Failed ? "MC-36 AI failed"
                        : !MC36Plugin.On(MC36AI.RoleRouter) ? "RoleRouter off" : "no MC-36 mission applies now");
            }
            finally { depth--; }
        }

        /// <summary>2 s re-check (Pilot.On2sCheck): only while the native combat state (or a foreign state) is active.</summary>
        internal static void Recheck(MC36AIAgent agent)
        {
            var pilot = agent?.Pilot;
            if (pilot == null) return;
            float now = Time.timeSinceLevelLoad;
            if (now - agent.LastRouteCheck < MC36Config.RoleRouter.RoleRecheckInterval * MC36Config.AI.RouteRecheckFraction) return;
            var current = pilot.currentState;
            bool foreign = MC36AI.IsForeignState(current);
            if (!foreign && (current == null || current != pilot.AICombatState)) return;
            if (!MC36AI.CanDrive(agent.Controller, pilot)) return;
            if (depth >= MC36Config.AI.MaxRouteDepth) return;
            if (foreign) MC36Coexistence.TryInstallGuard("foreign state on an MC-36 (re-check)");
            depth++;
            try
            {
                bool routed = false;
                if (!agent.Failed && MC36Plugin.On(MC36AI.RoleRouter)) routed = TryRoute(agent, pilot, foreign);
                else agent.LastRouteCheck = now;
                if (!routed && foreign && pilot.currentState == current) KeepNative(pilot, current, "re-check: no MC-36 mission applies");
            }
            finally { depth--; }
        }

        /// <summary>We do not route: a foreign state must not stay on an MC-36, the native combat state takes over.</summary>
        static void KeepNative(Pilot pilot, PilotBaseState foreign, string reason)
        {
            if (!MC36Coexistence.RestoreNativeCombat(pilot, foreign, reason))
                MC36Log.WarnOnce("ai:foreign-kept:" + foreign.GetType().Name,
                    $"MC-36 AI: foreign state {foreign.GetType().Name} could not be replaced on an MC-36 ({reason}); it keeps flying until the next re-check.");
        }

        /// <summary>Mission priority (design.json MC36RoleRouter.missionPriority).</summary>
        static bool TryRoute(MC36AIAgent agent, Pilot pilot, bool replacingForeign)
        {
            float now = Time.timeSinceLevelLoad;
            agent.LastRouteCheck = now;
            var aircraft = pilot.aircraft;
            // Suppression after a missile abort, a live missile threat and low fuel keep the pilot native (a foreign state is
            // restored to native combat by the caller, never left flying).
            if (now < agent.SuppressUntil) return false;
            if (MC36AI.NearestInboundMissile(aircraft) != null) return false;
            if (aircraft.GetFuelLevel() <= MC36Config.AI.MinFuelForMission) return false;

            bool gunshipFirst = MC36AI.GunshipFirst;
            for (int pass = 0; pass < 2; pass++)
            {
                bool tryGunship = gunshipFirst ? pass == 0 : pass == 1;
                if (!tryGunship)
                {
                    if (MC36Plugin.On(MC36AI.TransportAI) && MC36TransportState.WantsControl(agent))
                    {
                        Switch(agent, pilot, agent.Transport, replacingForeign);
                        return true;
                    }
                }
                else if (MC36Plugin.On(MC36AI.GunshipAI) && MC36GunshipState.WantsControl(agent))
                {
                    Switch(agent, pilot, agent.Gunship, replacingForeign);
                    return true;
                }
            }
            return false;
        }

        static void Switch(MC36AIAgent agent, Pilot pilot, PilotBaseState state, bool replacingForeign)
        {
            if (pilot.currentState == state) return;
            if (replacingForeign)
                MC36Log.InfoOnce("ai:foreign-replaced:" + pilot.currentState.GetType().Name,
                    $"MC-36 AI: replaced foreign state {pilot.currentState.GetType().Name}" +
                    (MC36AI.IsKnownForeignName(pilot.currentState) ? " (MC-260 addon)" : "") + " with " + state.GetType().Name + ".");
            MC36Log.Verbose($"AI {agent.Controller.DisplayName}: -> {state.GetType().Name}.");
            MC36AI.SwitchInto(agent, pilot, state);
        }
    }

    /// <summary>AIPilotCombatModes.EnterState(Pilot) postfix (public override void). Runs after the MC-260's global postfix.</summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.EnterState))]
    static class MC36Patch_AICombatEnterState
    {
        static bool Prepare()
        {
            MC36AI.EnsureInitialized();
            return true;    // the switches are read at run time so they can be toggled in game
        }

        [HarmonyAfter(MC36Config.ForeignCargoHarmonyId)]
        [HarmonyPriority(Priority.Low)]
        static void Postfix(AIPilotCombatModes __instance, Pilot pilot)
        {
            try { MC36AIRouter.OnCombatEntered(__instance, pilot); }
            catch (Exception e) { MC36Log.WarnOnce("ai:router:" + e.GetType().Name, "MC-36 AI routing failed; the pilot stays in its current (native) state: " + e); }
        }
    }
}
