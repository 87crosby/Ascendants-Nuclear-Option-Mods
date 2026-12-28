// PALA36AI: bootstrap, per-aircraft agent registry and shared helpers of the PALA-36 AI module.
//
// Scope (lead rulings R4/R5/R6): server-side AI pilots of owned PALA-36 aircraft only. Pilot.AICombatState is always a native
// AIPilotCombatModes and never null (fixes MC-260 B1/B2): the module routes OUT of the native combat state into
// PALA36TransportState / PALA36GunshipState from a postfix on AIPilotCombatModes.EnterState (PALA36AIRouter), renews the left
// native instance at that moment (SwitchInto: native onMissileWarning is only subscribed in the constructor), and every
// hand-back goes to pilot.AICombatState, pilot.AILandingState or pilot.parkedState, never to null. A foreign (MC-260) state
// is never left on an PALA-36 (PALA36Coexistence). Every PilotBaseState method of our states is guarded (OnStateFailure).
//
// Native facts used (rt-work/il): Pilot.SwitchState(state) calls LeaveState on the old state and EnterState on the new one;
// Pilot.On2sCheck is raised every 2 s for server AI pilots (Pilot.SetStartingAiState); PilotBaseState.Initialize(pilot) is
// public and fills aircraft / controlInputs / missileWarningSystem / fuelChecker.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace PALA36Runtime
{
    /// <summary>Static entry of the AI module: switches, agents and helpers shared by the states.</summary>
    public static class PALA36AI
    {
        public static ConfigEntry<bool> RoleRouter;
        public static ConfigEntry<bool> TransportAI;
        public static ConfigEntry<bool> GunshipAI;
        public static ConfigEntry<bool> TaxiAimFix;
        public static ConfigEntry<bool> RemoteVolleyDedup;

        static bool initialized;
        static readonly Dictionary<PALA36AircraftController, PALA36AIAgent> agents = new Dictionary<PALA36AircraftController, PALA36AIAgent>();

        /// <summary>Called from the router patch's Prepare (plugin Awake). Idempotent.</summary>
        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            RoleRouter = PALA36Plugin.BindSwitch("AI", "RoleRouter", true,
                "Route AI-flown MC-31s from the native combat state into the MC-31 transport / gunship states (and take them back from a foreign MC-260 state). Off = native AI only.");
            TransportAI = PALA36Plugin.BindSwitch("AI", "TransportAI", true,
                "AI airdrop of loaded cargo (approach, drop band, rail-latency release prediction, burst, damping, egress, repeat or land).");
            GunshipAI = PALA36Plugin.BindSwitch("AI", "GunshipAI", true,
                "AI left-hand pylon-turn orbit with the side guns (sets 6/7).");
            TaxiAimFix = PALA36Plugin.BindSwitch("AI", "TaxiAimFix", true,
                "MC-31 only: AI taxi steering ignores the side-gun axis (AutopilotPlane.AutoAim at radar altitude <= 1.5 m).");
            RemoteVolleyDedup = PALA36Plugin.BindSwitch("AI", "RemoteVolleyDedup", true,
                "MC-31 only: drop a second remote single-fire call on a multi-gun side-gun station within min(0.15 s, half the gun's fire interval).");
            PALA36AircraftController.OnDespawn += HandleDespawn;
            PALA36Coexistence.TryInstallGuard("startup");
        }

        /// <summary>Mission order from PALA36Config.RoleRouter.MissionPriority (design.json PALA36RoleRouter.missionPriority).</summary>
        internal static bool GunshipFirst =>
            string.Equals(PALA36Config.RoleRouter.MissionPriority, PALA36Config.RoleRouter.GunshipFirstPriority, StringComparison.Ordinal);

        static void HandleDespawn(PALA36AircraftController c)
        {
            if (c == null) return;
            if (agents.TryGetValue(c, out var agent))
            {
                agents.Remove(c);
                agent.Dispose();
            }
        }

        internal static PALA36AIAgent GetAgent(PALA36AircraftController c) => c != null && agents.TryGetValue(c, out var a) ? a : null;

        internal static PALA36AIAgent GetOrCreateAgent(PALA36AircraftController c, Pilot pilot)
        {
            if (c == null || pilot == null) return null;
            if (!agents.TryGetValue(c, out var agent) || agent == null)
            {
                agent = new PALA36AIAgent(c);
                agents[c] = agent;
            }
            agent.Bind(pilot);
            return agent;
        }

        // ---- shared predicates ------------------------------------------------------------------------------------

        /// <summary>True when the PALA-36 AI may drive this pilot: server, AI (no player), first pilot, Plane type, has an HQ,
        /// not disabled, not dead, controller not in preview.</summary>
        internal static bool CanDrive(PALA36AircraftController c, Pilot pilot)
        {
            if (c == null || pilot == null || c.IsPreview) return false;
            var a = c.Aircraft;
            if (a == null || pilot.aircraft != a) return false;
            if (!a.IsServer || a.Player != null || pilot.playerControlled || pilot.dead || pilot.ejected) return false;
            if (pilot.pilotType != Pilot.PilotType.Plane) return false;
            if (a.NetworkHQ == null || a.disabled) return false;
            var pilots = a.pilots;
            return pilots != null && pilots.Length > 0 && pilots[0] == pilot;
        }

        /// <summary>True for a state installed by another assembly (not the game, not this runtime). Type names are matched
        /// against PALA36Config.AI.ForeignStateTypeNames for the log only.</summary>
        internal static bool IsForeignState(PilotBaseState state)
        {
            if (state == null || state is PALA36TransportState || state is PALA36GunshipState) return false;
            var t = state.GetType();
            if (t.Assembly == typeof(PilotBaseState).Assembly) return false;
            return true;
        }

        internal static bool IsKnownForeignName(PilotBaseState state)
        {
            if (state == null) return false;
            string n = state.GetType().Name;
            var names = PALA36Config.AI.ForeignStateTypeNames;
            for (int i = 0; i < names.Length; i++) if (string.Equals(n, names[i], StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Nearest live missile that targets this aircraft (MissileWarning.knownMissiles is read, never modified:
        /// the native combat state prunes that shared list itself). No allocation.</summary>
        internal static Missile NearestInboundMissile(Aircraft a)
        {
            var mws = a != null ? a.GetMissileWarningSystem() : null;
            var list = mws?.knownMissiles;
            if (list == null || list.Count == 0) return null;
            Missile best = null;
            float bestSq = float.MaxValue;
            Vector3 p = a.transform.position;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m == null || m.disabled || m.targetID != a.persistentID) continue;
                float sq = (m.transform.position - p).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = m; }
            }
            return best;
        }

        // ---- shared flight helpers --------------------------------------------------------------------------------

        /// <summary>Airspeed as native AutopilotPlane.AutoAim sees it (its airspeedChecker): rigidbody velocity minus the level
        /// wind, the same expression native ConstantSpeedProp uses (rb.velocity - NetworkSceneSingleton&lt;LevelInfo&gt;.i.GetWind(pos)).
        /// Falls back to Unit.speed (ground speed) when the wind source is unavailable.</summary>
        internal static float Airspeed(Aircraft a)
        {
            if (a == null) return 0f;
            try
            {
                var level = NetworkSceneSingleton<LevelInfo>.i;
                if (level != null && a.rb != null) return (a.rb.velocity - level.GetWind(a.transform.GlobalPosition())).magnitude;
            }
            catch (Exception e) { PALA36Log.WarnOnce("ai:airspeed", "wind-relative airspeed unavailable, using ground speed: " + e.Message); }
            return a.speed;
        }

        /// <summary>Radar-altitude command that, after the native AutoAim slow-speed scaling
        /// (altitudeHold x Lerp(0.1, 1, (airspeed - 0.9 Vland) / Vland), AutopilotPlane.AutoAim), yields <paramref name="wanted"/>.</summary>
        internal static float CompensatedAltitudeHold(Aircraft a, float wanted)
        {
            var p = a.GetAircraftParameters();
            float vLand = p != null ? Mathf.Max(p.landingSpeed, 1f) : 68f;
            float factor = Mathf.Lerp(0.1f, 1f, (Airspeed(a) - vLand * 0.9f) / vLand);
            factor = Mathf.Max(factor, 1f / PALA36Config.AI.AltitudeHoldMaxCorrection);
            return wanted / factor;
        }

        /// <summary>Throttle law cruiseThrottle + gain (Vtarget - V), clamped (design.json PALA36TransportState.throttle_law /
        /// PALA36GunshipState speedThrottleGain).</summary>
        internal static float SpeedThrottle(Aircraft a, float vTarget, float gain, float min, float max)
        {
            var p = a.GetAircraftParameters();
            float cruise = p != null ? p.cruiseThrottle : 0.4f;
            return Mathf.Clamp(cruise + gain * (vTarget - a.speed), min, max);
        }

        /// <summary>Drop speed target max(cornerSpeed x 0.75, landingSpeed x 1.35) from the live AircraftParameters
        /// (design.json PALA36TransportState.speed_rule; 119.2 m/s for the v2.0 PALA-36 parameters, PALA36Config.Transport.DropSpeedTarget).</summary>
        internal static float TransportSpeedTarget(Aircraft a) =>
            SpeedTarget(a, PALA36Config.Transport.CornerSpeedFraction, PALA36Config.Transport.LandingSpeedMultiplier, PALA36Config.Transport.DropSpeedTarget);

        /// <summary>Gunship speed target max(cornerSpeed x 0.85, landingSpeed x 1.25) (design.json PALA36GunshipState.speed_rule;
        /// 135.2 m/s in v2.0, PALA36Config.Gunship.SpeedTarget).</summary>
        internal static float GunshipSpeedTarget(Aircraft a) =>
            SpeedTarget(a, PALA36Config.Gunship.CornerSpeedFraction, PALA36Config.Gunship.LandingSpeedMultiplier, PALA36Config.Gunship.SpeedTarget);

        static float SpeedTarget(Aircraft a, float cornerFraction, float landingMultiplier, float fallback)
        {
            var p = a != null ? a.GetAircraftParameters() : null;
            if (p == null || p.cornerSpeed <= 0f || p.landingSpeed <= 0f) return fallback;
            return Mathf.Max(p.cornerSpeed * cornerFraction, p.landingSpeed * landingMultiplier);
        }

        /// <summary>Pylon-turn radius V^2 / (g tan(maximumBank)) (design.json PALA36GunshipState.orbit_radius_at_bank).</summary>
        internal static float GunshipOrbitRadius(float speed)
        {
            float tan = Mathf.Tan(PALA36Config.Gunship.MaximumBank * Mathf.Deg2Rad);
            if (speed <= 0f || tan <= 1e-4f) return PALA36Config.Gunship.OrbitRadiusAtBank;
            return speed * speed / (PALA36Config.AI.Gravity * tan);
        }

        /// <summary>Horizontal unit vector (zero when degenerate).</summary>
        internal static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            float m = v.magnitude;
            return m > 1e-4f ? v / m : Vector3.zero;
        }

        /// <summary>Horizontal velocity direction, falling back to the nose direction at low speed.</summary>
        internal static Vector3 TrackDirection(Aircraft a)
        {
            Vector3 d = a.rb != null ? Flat(a.rb.velocity) : Vector3.zero;
            if (d == Vector3.zero) d = Flat(a.transform.forward);
            if (d == Vector3.zero) d = Vector3.forward;
            return d;
        }

        /// <summary>Loose holding orbit around a point (aim = centre + radial x R + tangent x lookAhead). The turn direction
        /// follows the side the centre currently lies on, so the aircraft never reverses its turn.</summary>
        internal static GlobalPosition OrbitAimPoint(Aircraft a, GlobalPosition centre, float radius, float lookAhead)
        {
            Vector3 radial = Flat(a.GlobalPosition() - centre);
            if (radial == Vector3.zero) radial = -TrackDirection(a);
            Vector3 tangent = Vector3.Cross(radial, Vector3.up);          // centre on the left (counter-clockwise)
            if (Vector3.Dot(tangent, TrackDirection(a)) < 0f) tangent = -tangent;
            return centre + radial * radius + tangent * lookAhead;
        }

        /// <summary>Hand the pilot back to a native state. Never null (fixes MC-260 B1). The native combat instance it enters is
        /// the fresh one installed when the pilot was routed out (SwitchInto), so its missile reaction is subscribed.</summary>
        internal static void HandBack(PALA36AIAgent agent, Pilot pilot, HandBackTarget target, float suppressSeconds, string reason)
        {
            if (pilot == null) return;
            if (agent != null && suppressSeconds > 0f) agent.SuppressUntil = Time.timeSinceLevelLoad + suppressSeconds;
            PALA36Log.Verbose($"AI {agent?.Controller?.DisplayName}: hand back to {target} ({reason}).");
            PilotBaseState next;
            switch (target)
            {
                case HandBackTarget.Landing:
                    if (pilot.AILandingState == null) pilot.AILandingState = new AIPilotLandingState();
                    next = pilot.AILandingState;
                    break;
                case HandBackTarget.Parked:
                    next = pilot.parkedState;
                    break;
                default:
                    if (pilot.AICombatState == null && pilot.aircraft != null) pilot.AICombatState = new AIPilotCombatModes(pilot.aircraft);
                    next = pilot.AICombatState;
                    break;
            }
            if (next == null) return;
            if (agent != null) agent.HandingBack = true;
            try { pilot.SwitchState(next); }
            finally { if (agent != null) agent.HandingBack = false; }
        }

        /// <summary>Switch the pilot into one of our states. When the state left was the native combat state (or a foreign state,
        /// which the MC-260 entered by leaving the native combat state), pilot.AICombatState gets a FRESH AIPilotCombatModes:
        /// the native constructor is the only place that subscribes MissileWarning.onMissileWarning and LeaveState unsubscribes
        /// it (rt-work/il/AIPilotCombatModes.cs), so re-entering the left instance would skip the randomised missile reaction for
        /// every later evasion (also on native landing -> combat transitions).</summary>
        internal static void SwitchInto(PALA36AIAgent agent, Pilot pilot, PilotBaseState state)
        {
            var previous = pilot.currentState;
            if (previous == state) return;
            bool leftCombat = previous != null && (previous == pilot.AICombatState || IsForeignState(previous));
            pilot.SwitchState(state);
            if (!leftCombat || pilot.aircraft == null) return;
            try { pilot.AICombatState = new AIPilotCombatModes(pilot.aircraft); }
            catch (Exception e) { PALA36Log.WarnOnce("ai:freshcombat", "could not renew the native combat state (old instance kept): " + e.Message); }
        }

        /// <summary>One of our states threw. Log once, mark the agent failed (the router no longer routes it) and hand the pilot
        /// to the native combat state; if even that throws, install the native combat state directly (public field).</summary>
        internal static void OnStateFailure(PALA36AIAgent agent, Pilot pilot, PilotBaseState state, string where, Exception e)
        {
            PALA36Log.WarnOnce("ai:state-fail:" + state?.GetType().Name + ":" + where + ":" + e.GetType().Name,
                $"MC-31 AI {state?.GetType().Name}.{where} failed; this aircraft returns to the native AI: {e}");
            if (agent != null) agent.Failed = true;
            if (pilot == null || pilot.currentState != state) return;
            try { HandBack(agent, pilot, HandBackTarget.Combat, 0f, "state failure"); }
            catch (Exception e2)
            {
                PALA36Log.WarnOnce("ai:state-fail:handback", "native hand-back after an MC-31 AI failure threw; native combat state installed directly: " + e2.Message);
                if (pilot.currentState == state && pilot.AICombatState != null) pilot.currentState = pilot.AICombatState;
            }
        }
    }

    internal enum HandBackTarget { Combat, Landing, Parked }

    /// <summary>Per-aircraft AI record: our two states (created lazily, reused), the routing suppression timer and the 2 s
    /// role re-check subscription on the native pilot.</summary>
    internal sealed class PALA36AIAgent
    {
        public readonly PALA36AircraftController Controller;
        public Pilot Pilot { get; private set; }
        public float SuppressUntil;
        public float LastRouteCheck = -100f;
        /// <summary>True while one of our states hands the pilot back (the router must not re-route in the same call).</summary>
        public bool HandingBack;
        /// <summary>An PALA-36 AI state threw on this aircraft: the router leaves it to the native AI for the rest of its life.</summary>
        public bool Failed;
        /// <summary>The loaded cargo cannot leave its rail (EstimateReleaseLatency = +inf). Kept per loadout: cleared on
        /// LoadoutChanged (rearm / new loadout), so the router does not re-enter the transport state for an undeliverable item.</summary>
        public bool DeadRail;

        PALA36TransportState transport;
        PALA36GunshipState gunship;
        readonly Action recheck;
        readonly Action<PALA36AircraftController> loadoutChanged;
        Pilot subscribedPilot;

        public PALA36AIAgent(PALA36AircraftController controller)
        {
            Controller = controller;
            recheck = OnRecheck;
            loadoutChanged = OnLoadoutChanged;
            if (controller != null) controller.LoadoutChanged += loadoutChanged;
        }

        void OnLoadoutChanged(PALA36AircraftController c)
        {
            if (DeadRail) PALA36Log.Verbose($"AI {Controller?.DisplayName}: loadout changed, dead-rail flag cleared.");
            DeadRail = false;
        }

        public PALA36TransportState Transport => transport ?? (transport = new PALA36TransportState(this));
        public PALA36GunshipState Gunship => gunship ?? (gunship = new PALA36GunshipState(this));
        public bool OwnsState(PilotBaseState s) => s != null && (s == transport || s == gunship);

        public void Bind(Pilot pilot)
        {
            if (pilot == subscribedPilot) return;
            Unsubscribe();
            Pilot = pilot;
            if (pilot != null)
            {
                pilot.On2sCheck += recheck;
                subscribedPilot = pilot;
            }
        }

        void OnRecheck()
        {
            try { PALA36AIRouter.Recheck(this); }
            catch (Exception e) { PALA36Log.WarnOnce("ai:recheck:" + e.GetType().Name, "AI role re-check failed; the pilot keeps its current state: " + e); }
        }

        void Unsubscribe()
        {
            if (subscribedPilot != null)
            {
                try { subscribedPilot.On2sCheck -= recheck; } catch { /* pilot destroyed */ }
                subscribedPilot = null;
            }
        }

        public void Dispose()
        {
            Unsubscribe();
            try { if (Controller != null) Controller.LoadoutChanged -= loadoutChanged; } catch { /* controller torn down */ }
            try { transport?.ReleaseReservations(); } catch (Exception e) { PALA36Log.WarnOnce("ai:dispose", "drop-zone release on despawn failed: " + e.Message); }
        }
    }
}
