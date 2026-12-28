// PALA36AIRouter: the single entry point of the PALA-36 AI (design.json runtime.components.PALA36RoleRouter,
// runtime.harmony_patches[0]).
//
// Postfix on AIPilotCombatModes.EnterState(Pilot) (public override, verified in rt-work/il/AIPilotCombatModes.cs), ordered
// AFTER the MC-260's global postfix (Harmony id com.aryx.cargo1) and at low priority. For owned PALA-36 aircraft only, with a
// server-side AI pilot, it routes by PALA36Config.RoleRouter.MissionPriority (design: TransportThenGunshipThenCombat):
//   * cargo station with ammo (rail not dead) -> PALA36TransportState
//   * eligible side-gun station + target      -> PALA36GunshipState
//   * otherwise                               -> stays in the native combat state.
// All other aircraft are untouched: the first test is PALA36Plugin.IsOwned.
//
// Coexistence (lead ruling: "re-route PALA36 aircraft to our state"): a foreign (MC-260) state is NEVER left on an PALA-36.
//   * it is replaced by our state when one applies, or
//   * it is replaced by a fresh native combat state (PALA36Coexistence.RestoreNativeCombat: reverse-patched original EnterState,
//     so the MC-260 postfix does not fire again) whenever we do not route: RoleRouter / TransportAI off ("Off = native AI
//     only"), our own hand-back in progress, suppression after a missile abort, missile inbound, low fuel, failed agent.
//   * when the coexistence guard is installed (PALA36Coexistence.TryInstallGuard) the MC-260 postfix skips PALA-36 aircraft and no
//     foreign state appears at all; the router then only sees the native combat state.
// Foreign states are recognised by assembly (not the game's, not ours); type names only for the log (no Aryx type reference).
//
// pilot.AICombatState is always a native AIPilotCombatModes (renewed by PALA36AI.SwitchInto when we route out of it), so
// take-off (AIPilotTakeoffState -> AICombatState), landing aborts (AIPilotLandingState -> AICombatState) and our own
// hand-backs all come back through this postfix (fixes MC-260 B1/B2/B3). A role re-check also runs on the pilot's native 2 s
// tick (Pilot.On2sCheck) while the native combat state (or a foreign state) is active.
using System;
using HarmonyLib;
using UnityEngine;

namespace PALA36Runtime
{
    internal static class PALA36AIRouter
    {
        static int depth;

        /// <summary>Postfix body: the native combat state <paramref name="entered"/> has just run EnterState for <paramref name="pilot"/>.</summary>
        internal static void OnCombatEntered(AIPilotCombatModes entered, Pilot pilot)
        {
            if (pilot == null) return;
            var aircraft = pilot.aircraft;
            if (!PALA36Plugin.IsOwned(aircraft)) return;                // every other aircraft: untouched
            if (depth >= PALA36Config.AI.MaxRouteDepth) return;
            var current = pilot.currentState;
            bool foreign = PALA36AI.IsForeignState(current);
            // Something else (native code) already moved the pilot on inside EnterState: leave it.
            if (current != entered && !foreign) return;
            if (foreign) PALA36Coexistence.TryInstallGuard("foreign state on an MC-31");
            if (pilot.playerControlled) return;

            depth++;
            try
            {
                bool routed = false;
                var c = PALA36AircraftController.Get(aircraft);
                PALA36AIAgent agent = c != null && PALA36AI.CanDrive(c, pilot) ? PALA36AI.GetOrCreateAgent(c, pilot) : null;
                if (agent != null && !agent.HandingBack && !agent.Failed && PALA36Plugin.On(PALA36AI.RoleRouter))
                    routed = TryRoute(agent, pilot, foreign);
                if (!routed && foreign && pilot.currentState == current)
                    KeepNative(pilot, current, agent == null ? "pilot not driven by the MC-31 AI"
                        : agent.HandingBack ? "MC-31 hand-back" : agent.Failed ? "MC-31 AI failed"
                        : !PALA36Plugin.On(PALA36AI.RoleRouter) ? "RoleRouter off" : "no MC-31 mission applies now");
            }
            finally { depth--; }
        }

        /// <summary>2 s re-check (Pilot.On2sCheck): only while the native combat state (or a foreign state) is active.</summary>
        internal static void Recheck(PALA36AIAgent agent)
        {
            var pilot = agent?.Pilot;
            if (pilot == null) return;
            float now = Time.timeSinceLevelLoad;
            if (now - agent.LastRouteCheck < PALA36Config.RoleRouter.RoleRecheckInterval * PALA36Config.AI.RouteRecheckFraction) return;
            var current = pilot.currentState;
            bool foreign = PALA36AI.IsForeignState(current);
            if (!foreign && (current == null || current != pilot.AICombatState)) return;
            if (!PALA36AI.CanDrive(agent.Controller, pilot)) return;
            if (depth >= PALA36Config.AI.MaxRouteDepth) return;
            if (foreign) PALA36Coexistence.TryInstallGuard("foreign state on an MC-31 (re-check)");
            depth++;
            try
            {
                bool routed = false;
                if (!agent.Failed && PALA36Plugin.On(PALA36AI.RoleRouter)) routed = TryRoute(agent, pilot, foreign);
                else agent.LastRouteCheck = now;
                if (!routed && foreign && pilot.currentState == current) KeepNative(pilot, current, "re-check: no MC-31 mission applies");
            }
            finally { depth--; }
        }

        /// <summary>We do not route: a foreign state must not stay on an PALA-36, the native combat state takes over.</summary>
        static void KeepNative(Pilot pilot, PilotBaseState foreign, string reason)
        {
            if (!PALA36Coexistence.RestoreNativeCombat(pilot, foreign, reason))
                PALA36Log.WarnOnce("ai:foreign-kept:" + foreign.GetType().Name,
                    $"MC-31 AI: foreign state {foreign.GetType().Name} could not be replaced on an MC-31 ({reason}); it keeps flying until the next re-check.");
        }

        /// <summary>Mission priority (design.json PALA36RoleRouter.missionPriority).</summary>
        static bool TryRoute(PALA36AIAgent agent, Pilot pilot, bool replacingForeign)
        {
            float now = Time.timeSinceLevelLoad;
            agent.LastRouteCheck = now;
            var aircraft = pilot.aircraft;
            // Suppression after a missile abort, a live missile threat and low fuel keep the pilot native (a foreign state is
            // restored to native combat by the caller, never left flying).
            if (now < agent.SuppressUntil) return false;
            if (PALA36AI.NearestInboundMissile(aircraft) != null) return false;
            if (aircraft.GetFuelLevel() <= PALA36Config.AI.MinFuelForMission) return false;

            bool gunshipFirst = PALA36AI.GunshipFirst;
            for (int pass = 0; pass < 2; pass++)
            {
                bool tryGunship = gunshipFirst ? pass == 0 : pass == 1;
                if (!tryGunship)
                {
                    if (PALA36Plugin.On(PALA36AI.TransportAI) && PALA36TransportState.WantsControl(agent))
                    {
                        Switch(agent, pilot, agent.Transport, replacingForeign);
                        return true;
                    }
                }
                else if (PALA36Plugin.On(PALA36AI.GunshipAI) && PALA36GunshipState.WantsControl(agent))
                {
                    Switch(agent, pilot, agent.Gunship, replacingForeign);
                    return true;
                }
            }
            return false;
        }

        static void Switch(PALA36AIAgent agent, Pilot pilot, PilotBaseState state, bool replacingForeign)
        {
            if (pilot.currentState == state) return;
            if (replacingForeign)
                PALA36Log.InfoOnce("ai:foreign-replaced:" + pilot.currentState.GetType().Name,
                    $"MC-31 AI: replaced foreign state {pilot.currentState.GetType().Name}" +
                    (PALA36AI.IsKnownForeignName(pilot.currentState) ? " (MC-260 addon)" : "") + " with " + state.GetType().Name + ".");
            PALA36Log.Verbose($"AI {agent.Controller.DisplayName}: -> {state.GetType().Name}.");
            PALA36AI.SwitchInto(agent, pilot, state);
        }
    }

    /// <summary>AIPilotCombatModes.EnterState(Pilot) postfix (public override void). Runs after the MC-260's global postfix.</summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.EnterState))]
    static class PALA36Patch_AICombatEnterState
    {
        static bool Prepare()
        {
            PALA36AI.EnsureInitialized();
            return true;    // the switches are read at run time so they can be toggled in game
        }

        [HarmonyAfter(PALA36Config.ForeignCargoHarmonyId)]
        [HarmonyPriority(Priority.Low)]
        static void Postfix(AIPilotCombatModes __instance, Pilot pilot)
        {
            try { PALA36AIRouter.OnCombatEntered(__instance, pilot); }
            catch (Exception e) { PALA36Log.WarnOnce("ai:router:" + e.GetType().Name, "MC-31 AI routing failed; the pilot stays in its current (native) state: " + e); }
        }
    }
}
