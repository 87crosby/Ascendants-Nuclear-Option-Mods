// HC74AI: bootstrap, per-aircraft agent registry and shared helpers of the HC-74 AI module.
//
// Scope (lead rulings R4/R5/R6): server-side AI pilots of owned HC-74 aircraft only. Pilot.AICombatState is always a native
// AIPilotCombatModes and never null (fixes MC-260 B1/B2): the module routes OUT of the native combat state into
// HC74TransportState / HC74PalletStrikeState from a postfix on AIPilotCombatModes.EnterState (HC74RoleRouter), renews the left
// native instance at that moment (SwitchInto: native onMissileWarning is only subscribed in the constructor), and every
// hand-back goes to pilot.AICombatState, pilot.AILandingState or pilot.parkedState, never to null. A foreign (MC-260) state
// is never left on an HC-74 (HC74Coexistence). Every PilotBaseState method of our states is guarded (OnStateFailure).
//
// Native facts used (rt-work/il): Pilot.SwitchState(state) calls LeaveState on the old state and EnterState on the new one;
// Pilot.On2sCheck is raised every 2 s for server AI pilots (Pilot.SetStartingAiState); PilotBaseState.Initialize(pilot) is
// public and fills aircraft / controlInputs / missileWarningSystem / fuelChecker.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace HC74Runtime
{
    /// <summary>Static entry of the AI module: switches, agents and helpers shared by the states.</summary>
    public static class HC74AI
    {
        // [AI] switches (R4-interfaces (c): RoleRouter, TransportAI, PalletStrike). The MC-36 GunshipAI / TaxiAimFix /
        // RemoteVolleyDedup switches had no code behind them in the HC-74 (gunship not ported, FORK.md D) and are no longer bound.
        public static ConfigEntry<bool> RoleRouter;
        public static ConfigEntry<bool> TransportAI;
        public static ConfigEntry<bool> PalletStrikeAI;
        public static ConfigEntry<bool> FlightAssist;

        static bool initialized;
        static readonly Dictionary<HC74AircraftController, HC74AIAgent> agents = new Dictionary<HC74AircraftController, HC74AIAgent>();

        /// <summary>Called from the router patch's Prepare (plugin Awake). Idempotent.</summary>
        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            RoleRouter = HC74Plugin.BindSwitch("AI", "RoleRouter", true,
                "Route AI-flown HC-74s from the native combat state into the HC-74 transport / pallet-strike states (Transport -> PalletStrike -> native combat; DECISIONS S2-37) and take them back from a foreign MC-260 state. Off = native AI only.");
            TransportAI = HC74Plugin.BindSwitch("AI", "TransportAI", true,
                "AI airdrop of loaded cargo (approach, drop band 200-600 m, rail-latency release prediction, burst, damping, egress, repeat or land).");
            PalletStrikeAI = HC74Plugin.BindSwitch("AI", "PalletStrike", true,
                "AI Rapid Dragon pallet strike: fly the release window (S2-5 / S2-27 guard) and press one module per pass (DV-11 / S2-37). Off = the native combat AI flies pallet presets (its presses outside the window are refused while the release guard is on).");
            FlightAssist = HC74Plugin.BindSwitch("AI", "FlightAssist", true,
                "AI-only flight-envelope protection for owned HC-74s: safe bank limits, compensated terrain clearance, cruise/approach speed control, airborne yaw/sideslip coordination, proactive terrain/sink pull-up, and heavy-transport landing flare/rollout. Off = native AI flight.");
            HC74AircraftController.OnDespawn += HandleDespawn;
            HC74Coexistence.TryInstallGuard("startup");
        }

        static void HandleDespawn(HC74AircraftController c)
        {
            if (c == null) return;
            HC74RoleRouter.Forget(c);
            if (agents.TryGetValue(c, out var agent))
            {
                agents.Remove(c);
                agent.Dispose();
            }
        }

        internal static HC74AIAgent GetAgent(HC74AircraftController c) => c != null && agents.TryGetValue(c, out var a) ? a : null;

        internal static HC74AIAgent GetOrCreateAgent(HC74AircraftController c, Pilot pilot)
        {
            if (c == null || pilot == null) return null;
            if (!agents.TryGetValue(c, out var agent) || agent == null)
            {
                agent = new HC74AIAgent(c);
                agents[c] = agent;
            }
            agent.Bind(pilot);
            return agent;
        }

        // ---- shared predicates ------------------------------------------------------------------------------------

        /// <summary>True when the HC-74 AI may drive this pilot: server, AI (no player), first pilot, Plane type, has an HQ,
        /// not disabled, not dead, controller not in preview.</summary>
        internal static bool CanDrive(HC74AircraftController c, Pilot pilot)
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
        /// against HC74Config.AI.ForeignStateTypeNames for the log only.</summary>
        internal static bool IsForeignState(PilotBaseState state)
        {
            if (state == null) return false;
            var t = state.GetType();
            if (t.Assembly == typeof(PilotBaseState).Assembly || t.Assembly == typeof(HC74AI).Assembly) return false;   // game / ours
            return true;
        }

        internal static bool IsKnownForeignName(PilotBaseState state)
        {
            if (state == null) return false;
            string n = state.GetType().Name;
            var names = HC74Config.AI.ForeignStateTypeNames;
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
            catch (Exception e) { HC74Log.WarnOnce("ai:airspeed", "wind-relative airspeed unavailable, using ground speed: " + e.Message); }
            return a.speed;
        }

        /// <summary>Airspeed exactly as native AutoAim's AirspeedChecker defines it: dot(cockpit forward, rb.velocity - wind)
        /// (Autopilot.cs:113-114; the native value is refreshed every 0.5 s, this one every call). Falls back to Airspeed(a).</summary>
        internal static float NativeAirspeed(Aircraft a)
        {
            if (a == null) return 0f;
            try
            {
                var level = NetworkSceneSingleton<LevelInfo>.i;
                var fwd = a.cockpit != null && a.cockpit.xform != null ? a.cockpit.xform.forward : a.transform.forward;
                if (level != null && a.rb != null) return Vector3.Dot(fwd, a.rb.velocity - level.GetWind(a.GlobalPosition()));
            }
            catch (Exception e) { HC74Log.WarnOnce("ai:native-airspeed", "native airspeed definition unavailable, using |v - wind|: " + e.Message); }
            return Airspeed(a);
        }

        /// <summary>Radar-altitude command that, after the native AutoAim slow-speed scaling
        /// (altitudeHold x Lerp(0.1, 1, (airspeed - 0.9 Vland) / Vland), AutopilotPlane.cs:46), yields <paramref name="wanted"/>.
        /// R8 (S2-87b): the correction is capped at ai.altitude_hold.max_correction (dc-1.12: 10 = exact down to 0.9 Vland; 0.5.2: 4)
        /// and the airspeed is the native definition (HC74AiFlightLogic.CompensatedHold). Shared by the strike and the transport.</summary>
        internal static float CompensatedAltitudeHold(Aircraft a, float wanted)
        {
            var p = a.GetAircraftParameters();
            float vLand = p != null ? Mathf.Max(p.landingSpeed, 1f) : 68f;
            var c = HC74AircraftController.Get(a);
            return HC74Runtime.Logic.HC74AiFlightLogic.CompensatedHold(AltitudeHoldSettingsFor(c), wanted, NativeAirspeed(a), vLand);
        }

        static readonly Dictionary<HC74RuntimeConfig, HC74Runtime.Logic.HC74AltitudeHoldSettings> altHold =
            new Dictionary<HC74RuntimeConfig, HC74Runtime.Logic.HC74AltitudeHoldSettings>();

        /// <summary>ai.altitude_hold settings of an aircraft's config (cached per config; absent key -> 10 + WarnOnce).</summary>
        internal static HC74Runtime.Logic.HC74AltitudeHoldSettings AltitudeHoldSettingsFor(HC74AircraftController c)
        {
            var cfg = c?.Config;
            if (cfg == null) return new HC74Runtime.Logic.HC74AltitudeHoldSettings();
            if (altHold.TryGetValue(cfg, out var s)) return s;
            s = HC74Runtime.Logic.HC74AltitudeHoldSettings.From(cfg);
            foreach (var m in s.Missing) HC74Log.WarnOnce("ai:althold:missing:" + m, $"HC-74 AI: config key '{m}' absent; built-in value used (dc-1.12 key, S2-87b).");
            return altHold[cfg] = s;
        }

        /// <summary>Bank angle (deg, + = right wing down) of the aircraft root.</summary>
        internal static float BankDeg(Aircraft a)
        {
            if (a == null) return 0f;
            Vector3 right = a.transform.right;
            return Mathf.Asin(Mathf.Clamp(-right.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        /// <summary>Horizontal length of a vector.</summary>
        internal static float Flat2(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

        /// <summary>Aircraft mass (kg): the distinct part Rigidbodies (simple physics shares one body, AeroPart.cs:532-536; the HC-74
        /// MassFix keeps the root body = sum of the attached parts); 0 = unknown. <paramref name="scratch"/> is a caller-owned set.</summary>
        internal static float MassKg(Aircraft a, HashSet<int> scratch)
        {
            if (a == null) return 0f;
            float m = 0f;
            scratch.Clear();
            if (a.partLookup != null)
                foreach (var p in a.partLookup)
                    if (p != null && p.rb != null && scratch.Add(p.rb.GetInstanceID())) m += p.rb.mass;
            if (!(m > 0f) && a.rb != null) m = a.rb.mass;
            return m;
        }

        /// <summary>Body yaw rate (rad/s, + = nose right) of the aircraft rigidbody, for the S2-84 Setup yaw damper.</summary>
        internal static float YawRate(Aircraft a) =>
            a != null && a.rb != null ? a.transform.InverseTransformDirection(a.rb.angularVelocity).y : 0f;

        /// <summary>Drop speed target max(cornerSpeed x 0.75, landingSpeed x 1.35) from the live AircraftParameters, else config
        /// ai.drop_speed_mps 112.05 (design.json functional.ai.transport_state.drop_speed_rule; HC74TransportLogic).</summary>
        internal static float TransportSpeedTarget(Aircraft a, HC74Runtime.Logic.HC74TransportLogic.Settings s)
        {
            var p = a != null ? a.GetAircraftParameters() : null;
            return HC74Runtime.Logic.HC74TransportLogic.SpeedTarget(s, p != null ? p.cornerSpeed : 0f, p != null ? p.landingSpeed : 0f);
        }

        /// <summary>Gunship speed target max(cornerSpeed x 0.85, landingSpeed x 1.25) (design.json HC74GunshipState.speed_rule;
        /// 135.2 m/s in v2.0, HC74Config.Gunship.SpeedTarget).</summary>
        internal static float GunshipSpeedTarget(Aircraft a) =>
            SpeedTarget(a, HC74Config.Gunship.CornerSpeedFraction, HC74Config.Gunship.LandingSpeedMultiplier, HC74Config.Gunship.SpeedTarget);

        static float SpeedTarget(Aircraft a, float cornerFraction, float landingMultiplier, float fallback)
        {
            var p = a != null ? a.GetAircraftParameters() : null;
            if (p == null || p.cornerSpeed <= 0f || p.landingSpeed <= 0f) return fallback;
            return Mathf.Max(p.cornerSpeed * cornerFraction, p.landingSpeed * landingMultiplier);
        }

        /// <summary>Pylon-turn radius V^2 / (g tan(maximumBank)) (design.json HC74GunshipState.orbit_radius_at_bank).</summary>
        internal static float GunshipOrbitRadius(float speed)
        {
            float tan = Mathf.Tan(HC74Config.Gunship.MaximumBank * Mathf.Deg2Rad);
            if (speed <= 0f || tan <= 1e-4f) return HC74Config.Gunship.OrbitRadiusAtBank;
            return speed * speed / (HC74Config.AI.Gravity * tan);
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
        internal static void HandBack(HC74AIAgent agent, Pilot pilot, HandBackTarget target, float suppressSeconds, string reason)
        {
            if (pilot == null) return;
            if (agent != null && suppressSeconds > 0f) agent.SuppressUntil = Time.timeSinceLevelLoad + suppressSeconds;
            HC74Log.Verbose($"AI {agent?.Controller?.DisplayName}: hand back to {target} ({reason}).");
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
        internal static void SwitchInto(HC74AIAgent agent, Pilot pilot, PilotBaseState state)
        {
            var previous = pilot.currentState;
            if (previous == state) return;
            bool leftCombat = previous != null && (previous == pilot.AICombatState || IsForeignState(previous));
            pilot.SwitchState(state);
            if (!leftCombat || pilot.aircraft == null) return;
            try { pilot.AICombatState = new AIPilotCombatModes(pilot.aircraft); }
            catch (Exception e) { HC74Log.WarnOnce("ai:freshcombat", "could not renew the native combat state (old instance kept): " + e.Message); }
        }

        /// <summary>One of our states threw. Log once, mark the agent failed (the router no longer routes it) and hand the pilot
        /// to the native combat state; if even that throws, install the native combat state directly (public field).</summary>
        internal static void OnStateFailure(HC74AIAgent agent, Pilot pilot, PilotBaseState state, string where, Exception e)
        {
            HC74Log.WarnOnce("ai:state-fail:" + state?.GetType().Name + ":" + where + ":" + e.GetType().Name,
                $"HC-74 AI {state?.GetType().Name}.{where} failed; this aircraft returns to the native AI: {e}");
            if (agent != null) agent.Failed = true;
            if (pilot == null || pilot.currentState != state) return;
            try { HandBack(agent, pilot, HandBackTarget.Combat, 0f, "state failure"); }
            catch (Exception e2)
            {
                HC74Log.WarnOnce("ai:state-fail:handback", "native hand-back after an HC-74 AI failure threw; native combat state installed directly: " + e2.Message);
                if (pilot.currentState == state && pilot.AICombatState != null) pilot.currentState = pilot.AICombatState;
            }
        }
    }

    internal enum HandBackTarget { Combat, Landing, Parked }

    /// <summary>Per-aircraft AI record: our two states (created lazily, reused), the routing suppression timer and the 2 s
    /// role re-check subscription on the native pilot.</summary>
    internal sealed class HC74AIAgent
    {
        public readonly HC74AircraftController Controller;
        public Pilot Pilot { get; private set; }
        public float SuppressUntil;
        public float LastRouteCheck = -100f;
        /// <summary>True while one of our states hands the pilot back (the router must not re-route in the same call).</summary>
        public bool HandingBack;
        /// <summary>An HC-74 AI state threw on this aircraft: the router leaves it to the native AI for the rest of its life.</summary>
        public bool Failed;
        /// <summary>The loaded cargo cannot leave its rail (EstimateReleaseLatency = +inf). Kept per loadout: cleared on
        /// LoadoutChanged (rearm / new loadout), so the router does not re-enter the transport state for an undeliverable item.</summary>
        public bool DeadRail;

        HC74TransportState transport;
        HC74PalletStrikeState palletStrike;
        HC74Runtime.Logic.HC74RoleRouterLogic.Settings routerSettings;
        HC74Runtime.Logic.HC74TransportLogic.Settings transportSettings;
        readonly Action recheck;
        readonly Action<HC74AircraftController> loadoutChanged;
        Pilot subscribedPilot;

        public HC74AIAgent(HC74AircraftController controller)
        {
            Controller = controller;
            recheck = OnRecheck;
            loadoutChanged = OnLoadoutChanged;
            if (controller != null) controller.LoadoutChanged += loadoutChanged;
        }

        void OnLoadoutChanged(HC74AircraftController c)
        {
            if (DeadRail) HC74Log.Verbose($"AI {Controller?.DisplayName}: loadout changed, dead-rail flag cleared.");
            DeadRail = false;
        }

        public HC74TransportState Transport => transport ?? (transport = new HC74TransportState(this));
        public HC74PalletStrikeState PalletStrike => palletStrike ?? (palletStrike = new HC74PalletStrikeState(this));
        public bool OwnsState(PilotBaseState s) => s != null && (s == transport || s == palletStrike);

        /// <summary>Router settings from this aircraft's config (ai.role_recheck_s, ai.pallet_strike); absent keys warned once.</summary>
        public HC74Runtime.Logic.HC74RoleRouterLogic.Settings RouterSettings
        {
            get
            {
                if (routerSettings != null) return routerSettings;
                routerSettings = HC74Runtime.Logic.HC74RoleRouterLogic.Settings.From(Controller?.Config);
                foreach (var m in routerSettings.Missing) HC74Log.WarnOnce("ai:router:missing:" + m, "HC-74 role router: config key '" + m + "' absent; dc-1.7 value used.");
                return routerSettings;
            }
        }

        /// <summary>Transport settings from this aircraft's config (ai.drop_speed_mps, ai.drop_radarAlt_m).</summary>
        public HC74Runtime.Logic.HC74TransportLogic.Settings TransportSettings
        {
            get
            {
                if (transportSettings != null) return transportSettings;
                transportSettings = HC74Runtime.Logic.HC74TransportLogic.Settings.From(Controller?.Config);
                foreach (var m in transportSettings.Missing) HC74Log.WarnOnce("ai:transport:missing:" + m, "HC-74 transport AI: config key '" + m + "' absent; dc-1.7 value used.");
                return transportSettings;
            }
        }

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
            try { HC74RoleRouter.Recheck(this); }
            catch (Exception e) { HC74Log.WarnOnce("ai:recheck:" + e.GetType().Name, "AI role re-check failed; the pilot keeps its current state: " + e); }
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
            try { transport?.ReleaseReservations(); } catch (Exception e) { HC74Log.WarnOnce("ai:dispose", "drop-zone release on despawn failed: " + e.Message); }
        }
    }
}
