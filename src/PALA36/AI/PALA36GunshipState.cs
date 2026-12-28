// PALA36GunshipState: server-side side-gun orbit state for AI PALA-36s (design.json runtime.components.PALA36GunshipState; values
// PALA36Config.Gunship / PALA36Config.AI). The design keeps the side-gun sets 6 (Front Turret) and 7 (Rear Turret): port-side
// turrets whose allowed firing cone points left and 15 deg down (design.json cargo.gunport_cones, cone 40 deg).
//
// Geometry: a LEFT-hand pylon turn around the target (target on the left wing). Radius = V^2 / (g tan(maximumBank)) =
// 135.2^2 / (9.81 tan 30) = 3227 m (design v2.0 records 3220) at preferredRadarAltitude 1500 m (slant ~3557 m); the autopilot aims at the point 30 deg
// ahead on that circle (lookahead_rule), with AutoAim bank limit 30 deg, effort 0.8, terrain following. The radius is pulled
// in when the weakest eligible gun cannot reach the slant range. Speed: throttle law around the live speed target (135.2 m/s), clamp [0.35, 1]. Flaps stay retracted in the orbit (135.2 >= speedRetracted 118, design v2.0).
//
// Weapons: eligible stations = gun WeaponInfo, ammo > 0, mount / info key whitelisted, turret allowed, side-facing on the
// configured side (|x| >= 0.45, |z| <= 0.65 of the firing-cone / barrel direction in aircraft space). The target is pushed to
// every eligible station through the native WeaponManager target list (WeaponManager.AddTargetList -> TargetListChanged ->
// Aircraft.SetStationTargets), so the native turrets track it. The state fires each station through the native
// WeaponStation.Fire (the same call the native Turret uses) when range, line of sight, lead alignment and the minimum shot
// interval pass. Guns are unlinked (WeaponManager.SetGunsLinked(false)) because the linked path skips turreted guns.
//
// Fire gate: the lead is computed like the native turret aims (rt-work/il/AimSolver uses the shooter's rigidbody velocity, and
// Gun rounds inherit the platform velocity): aim = target + (v_target - v_muzzle) t + 0.5 t^2 (a_target + g up), with t the
// native TargetCalc.TargetLeadTime and a_target a low-passed estimate (audit mc260-code.md 2.1 lead "0.5 t^2 (a + g up)").
//
// Hand-backs (never null): no target for noTargetReturnToCombatDelay -> native combat with redirectSuppressTime; guns empty ->
// AILandingState (returnToLandingWhenGunsEmpty); inbound missile -> native combat with suppression; disabled -> parked; cargo
// loaded -> straight into the PALA-36 transport state (missionPriority). Every PilotBaseState method is guarded
// (PALA36AI.OnStateFailure). Deliberate deviation (to be recorded in design.json / PARITY-MATRIX): the MC-260 gunship stayed on
// station under missile threat; this state hands the slow orbiting aircraft to the native combat state to evade.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace PALA36Runtime
{
    public sealed class PALA36GunshipState : PilotBaseState
    {
        readonly PALA36AIAgent agent;
        readonly List<WeaponStation> scratch = new List<WeaponStation>(4);
        readonly List<WeaponStation> eligible = new List<WeaponStation>(4);
        readonly Dictionary<WeaponStation, float> lastShot = new Dictionary<WeaponStation, float>(4);

        Unit target;
        TrackingInfo targetInfo;
        Unit pendingTarget;
        float nextSearch, noTargetSince, nextCountermeasure, nextEjectionCheck, nextGearCheck, nextLos;
        bool losOk, countermeasuresOn;
        float orbitRadius = PALA36Config.Gunship.OrbitRadiusAtBank;
        float speedTarget = PALA36Config.Gunship.SpeedTarget;
        // target acceleration estimate (lead term)
        Unit accelTarget;
        Vector3 accelPrevVel, targetAccel;
        float accelPrevTime;

        internal PALA36GunshipState(PALA36AIAgent agent)
        {
            this.agent = agent;
            stateDisplayName = "MC-31 gunship";
        }

        PALA36AircraftController C => agent.Controller;
        public Unit Target => target;
        public float OrbitRadius => orbitRadius;

        /// <summary>Router test: an eligible side-gun station and a target candidate exist (2 s cadence, not per step).</summary>
        internal static bool WantsControl(PALA36AIAgent agent)
        {
            var s = agent.Gunship;
            s.aircraft = agent.Controller.Aircraft;
            if (!s.RefreshEligible()) return false;
            s.pendingTarget = s.PickTarget(out _);
            return s.pendingTarget != null;
        }

        // ======================================================================================================
        // PilotBaseState
        // ======================================================================================================
        public override void EnterState(Pilot pilot)
        {
            try { Enter(pilot); }
            catch (Exception e) { PALA36AI.OnStateFailure(agent, pilot, this, nameof(EnterState), e); }
        }

        public override void FixedUpdateState(Pilot pilot)
        {
            try { Step(pilot); }
            catch (Exception e) { PALA36AI.OnStateFailure(agent, pilot, this, nameof(FixedUpdateState), e); }
        }

        void Enter(Pilot pilot)
        {
            this.pilot = pilot;
            Initialize(pilot);
            float now = Time.timeSinceLevelLoad;
            pilot.flightInfo.HasTakenOff = true;
            aircraft.SetFlightAssist(enabled: true);
            if (aircraft.gearDeployed && aircraft.radarAlt > PALA36Config.AI.GearUpMinRadarAlt) aircraft.SetGear(deployed: false);
            aircraft.weaponManager.SetGunsLinked(gunsLinked: false);
            speedTarget = PALA36AI.GunshipSpeedTarget(aircraft);
            accelTarget = null;
            nearestAirbase = aircraft.NetworkHQ != null ? aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position) : null;
            lastShot.Clear();
            target = null; targetInfo = null;
            RefreshEligible();
            var first = pendingTarget;
            pendingTarget = null;
            if (first == null || first.disabled) first = PickTarget(out _);
            SetTarget(first);
            noTargetSince = now;
            nextSearch = now + PALA36Config.Gunship.TargetSearchInterval;
            nextCountermeasure = nextEjectionCheck = nextGearCheck = nextLos = now;
            InitOrbitRadius();
        }

        public override void LeaveState()
        {
            if (aircraft == null) return;
            try
            {
                var wm = aircraft.weaponManager;
                if (wm != null)
                {
                    wm.SetGunsLinked(gunsLinked: true);       // the native combat state expects linked guns (its EnterState sets it too)
                    if (wm.GetTargetList().Count > 0) wm.ClearTargetList();
                }
                if (countermeasuresOn && aircraft.countermeasureManager != null)
                    aircraft.Countermeasures(active: false, aircraft.countermeasureManager.activeIndex);
            }
            catch (Exception e) { PALA36Log.WarnOnce("ai:gunship:leave", "gunship LeaveState cleanup failed: " + e.Message); }
            countermeasuresOn = false;
            target = null;
            targetInfo = null;
        }

        public override void UpdateState(Pilot pilot) { }

        void Step(Pilot pilot)
        {
            if (aircraft == null) return;
            float now = Time.timeSinceLevelLoad;
            if (aircraft.disabled) { PALA36AI.HandBack(agent, pilot, HandBackTarget.Parked, 0f, "aircraft disabled"); return; }
            if (!PALA36Plugin.On(PALA36AI.GunshipAI)) { PALA36AI.HandBack(agent, pilot, HandBackTarget.Combat, 0f, "GunshipAI switched off"); return; }
            // A loaded cargo item wins under the design order (missionPriority TransportThenGunshipThenCombat): go straight to the
            // transport state (a detour through the native combat state would let a foreign postfix act and wait for the 2 s tick).
            if (!PALA36AI.GunshipFirst && PALA36Plugin.On(PALA36AI.TransportAI) && PALA36TransportState.WantsControl(agent))
            {
                PALA36Log.Verbose($"AI {C.DisplayName}: gunship -> transport (cargo loaded).");
                PALA36AI.SwitchInto(agent, pilot, agent.Transport);
                return;
            }

            if (now >= nextGearCheck)
            {
                nextGearCheck = now + PALA36Config.AI.GearCheckInterval;
                if (aircraft.gearDeployed && aircraft.radarAlt > PALA36Config.AI.GearUpMinRadarAlt) aircraft.SetGear(deployed: false);
            }
            if (SelfDefence(now)) return;
            if (now >= nextEjectionCheck)
            {
                nextEjectionCheck = now + PALA36Config.AI.EjectionCheckInterval;
                if (PALA36AIShared.EjectIfLost(aircraft)) return;
            }
            if (!fuelChecker.HasEnoughFuel()) { PALA36AI.HandBack(agent, pilot, HandBackTarget.Landing, 0f, "fuel"); return; }

            if (now >= nextSearch)
            {
                nextSearch = now + PALA36Config.Gunship.TargetSearchInterval;
                if (!RefreshEligible())
                {
                    if (PALA36Config.Gunship.ReturnToLandingWhenGunsEmpty) PALA36AI.HandBack(agent, pilot, HandBackTarget.Landing, 0f, "guns empty");
                    else PALA36AI.HandBack(agent, pilot, HandBackTarget.Combat, PALA36Config.Gunship.RedirectSuppressTime, "guns empty");
                    return;
                }
                if (!TargetValid(target)) SetTarget(PickTarget(out _));
                InitOrbitRadius();
            }

            if (target == null)
            {
                if (now - noTargetSince >= PALA36Config.Gunship.NoTargetReturnToCombatDelay)
                {
                    PALA36AI.HandBack(agent, pilot, HandBackTarget.Combat, PALA36Config.Gunship.RedirectSuppressTime, "no gunship target");
                    return;
                }
                FlyHold();
                stateDisplayName = "Gunship: searching";
                return;
            }
            noTargetSince = now;
            FlyOrbit();
            Fire(now);
            stateDisplayName = "Gunship: orbiting target";
        }

        // ======================================================================================================
        // Stations and targets
        // ======================================================================================================
        /// <summary>Rebuild the eligible side-gun station list (no allocation; PALA36Stations.GetGunStations fills the scratch list).</summary>
        bool RefreshEligible()
        {
            eligible.Clear();
            var st = C.Stations;
            if (st == null || aircraft == null) return false;
            st.GetGunStations(scratch);
            for (int i = 0; i < scratch.Count; i++)
            {
                var s = scratch[i];
                if (IsEligible(st, s)) eligible.Add(s);
            }
            return eligible.Count > 0;
        }

        bool IsEligible(PALA36Stations st, WeaponStation s)
        {
            if (s == null || s.WeaponInfo == null || !s.WeaponInfo.gun || s.Ammo <= 0) return false;
            if (!PALA36Config.Gunship.AllowTurretedGuns && s.TurretCount() > 0) return false;
            if (!IsWhitelisted(st, s)) return false;
            if (!PALA36Config.Gunship.RequireSideFacingWeapon) return true;
            Vector3 dir = StationAxis(s);
            if (dir == Vector3.zero) return false;
            Vector3 local = aircraft.transform.InverseTransformDirection(dir);
            if (Mathf.Abs(local.x) < PALA36Config.Gunship.MinimumSideDot || Mathf.Abs(local.z) > PALA36Config.Gunship.MaximumForwardDot) return false;
            return PALA36Config.Gunship.WeaponSideLeft ? local.x < 0f : local.x > 0f;
        }

        static bool IsWhitelisted(PALA36Stations st, WeaponStation s)
        {
            var list = PALA36Config.Gunship.WhitelistedWeapons;
            if (list == null || list.Length == 0) return true;
            var mount = st.GetLoadedMount(st.GetSetIndex(s));
            string infoName = s.WeaponInfo != null ? s.WeaponInfo.name : null;
            for (int i = 0; i < list.Length; i++)
            {
                string k = list[i];
                if (Same(infoName, k)) return true;
                if (mount != null && (Same(mount.jsonKey, k) || Same(mount.name, k) || Same(mount.mountName, k))) return true;
            }
            return false;
        }

        static bool Same(string a, string b) => a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>Static axis of a station: the turret's firing-cone direction when it has one (design gunport cone), else
        /// the mean barrel direction.</summary>
        static Vector3 StationAxis(WeaponStation s)
        {
            if (s.GetFiringConeDirection(out var cone, out _) && cone != Vector3.zero) return cone.normalized;
            return MeanBarrel(s, out _);
        }

        static Vector3 MeanBarrel(WeaponStation s, out Vector3 muzzle)
        {
            Vector3 sum = Vector3.zero, pos = Vector3.zero;
            int n = 0;
            var weapons = s.Weapons;
            for (int i = 0; i < weapons.Count; i++)
            {
                var w = weapons[i];
                if (w == null) continue;
                sum += w.transform.forward;
                pos += w.transform.position;
                n++;
            }
            muzzle = n > 0 ? pos / n : Vector3.zero;
            return n > 0 ? sum.normalized : Vector3.zero;
        }

        float MaxGunRange()
        {
            float r = float.MaxValue;
            for (int i = 0; i < eligible.Count; i++)
            {
                var info = eligible[i].WeaponInfo;
                if (info != null && info.targetRequirements.maxRange > 0f) r = Mathf.Min(r, info.targetRequirements.maxRange);
            }
            return r == float.MaxValue ? 0f : r * PALA36Config.Gunship.MaximumRangeFraction;
        }

        bool TargetValid(Unit u)
        {
            if (u == null || u.disabled || aircraft.NetworkHQ == null) return false;
            if (u.NetworkHQ == aircraft.NetworkHQ) return false;
            return aircraft.NetworkHQ.IsTargetPositionAccurate(u, PALA36Config.Gunship.TargetPositionAccuracy);
        }

        /// <summary>Best tracked ground target for the eligible guns: native CombatAI.AnalyzeTarget opportunity and threat per
        /// station, divided by distance; targets beyond the gun's reach count half. Aircraft and missiles are never chosen.</summary>
        Unit PickTarget(out TrackingInfo info)
        {
            info = null;
            var hq = aircraft != null ? aircraft.NetworkHQ : null;
            if (hq == null || eligible.Count == 0) return null;
            GlobalPosition from = aircraft.GlobalPosition();
            float searchRange = 0f;
            for (int i = 0; i < eligible.Count; i++)
                searchRange = Mathf.Max(searchRange, eligible[i].WeaponInfo.targetRequirements.maxRange * PALA36Config.Gunship.TargetSearchRangeMultiplier);
            // a gunship transits to its target: search well beyond the guns' reach, the score halves outside it
            float searchRadius = searchRange * PALA36Config.AI.GunshipTransitSearchFactor;
            float searchSq = searchRadius * searchRadius;
            Unit best = null;
            float bestScore = 0f;
            foreach (var kv in hq.trackingDatabase)
            {
                var ti = kv.Value;
                if (ti == null || !ti.TryGetUnit(out var u) || u == null || u.disabled) continue;
                if (u is Aircraft || u is Missile || u.NetworkHQ == hq || u.NetworkHQ == null) continue;
                if (FastMath.SquareDistance(ti.lastKnownPosition, from) > searchSq) continue;
                if (!hq.IsTargetPositionAccurate(u, PALA36Config.Gunship.TargetPositionAccuracy)) continue;
                float dist = Mathf.Max(FastMath.Distance(ti.lastKnownPosition, from), 1f);
                for (int i = 0; i < eligible.Count; i++)
                {
                    var s = eligible[i];
                    var ot = CombatAI.AnalyzeTarget(s, aircraft, ti, out _, 0f, dist, PALA36Config.Gunship.TargetSearchRangeMultiplier);
                    if (ot.opportunity <= 0f) continue;
                    float score = ot.GetCombinedScore() / dist;
                    if (dist > s.WeaponInfo.targetRequirements.maxRange) score *= PALA36Config.AI.GunshipOutOfReachScoreFactor;
                    if (score > bestScore) { bestScore = score; best = u; info = ti; }
                }
            }
            return best;
        }

        void SetTarget(Unit u)
        {
            if (u == target) return;
            target = u;
            targetInfo = u != null && aircraft.NetworkHQ != null ? aircraft.NetworkHQ.GetTrackingData(u.persistentID) : null;
            nextLos = 0f;
            var wm = aircraft.weaponManager;
            if (wm == null) return;
            var keep = wm.currentWeaponStation;
            // Give every eligible station the target (TargetListChanged sends it to the CURRENT station only).
            for (int i = 0; i < eligible.Count; i++)
            {
                wm.currentWeaponStation = eligible[i];
                wm.ClearTargetList();
                if (u != null) wm.AddTargetList(u);
            }
            wm.currentWeaponStation = eligible.Count > 0 ? eligible[0] : keep;
            if (u != null)
            {
                pilot.flightInfo.EnemyContact = true;
                pilot.SetPrimaryTarget(u);
            }
        }

        // ======================================================================================================
        // Flight
        // ======================================================================================================
        void InitOrbitRadius()
        {
            // Envelope: slant range at the orbit must stay inside [minimumFireRange, max gun range].
            float h = PALA36Config.Gunship.PreferredRadarAltitude;
            float maxR = MaxGunRange();
            float r = PALA36AI.GunshipOrbitRadius(speedTarget);
            if (maxR > 0f)
            {
                float reach = maxR * maxR - h * h;
                float maxGround = reach > 0f ? Mathf.Sqrt(reach) : 0f;
                r = Mathf.Min(r, maxGround);
            }
            orbitRadius = Mathf.Max(r, PALA36Config.Gunship.MinimumFireRange);
        }

        void SetThrottle()
        {
            controlInputs.throttle = PALA36AI.SpeedThrottle(aircraft, speedTarget, PALA36Config.Gunship.SpeedThrottleGain,
                PALA36Config.Gunship.MinimumThrottle, PALA36Config.Gunship.MaximumThrottle);
            controlInputs.brake = 0f;
        }

        void FlyOrbit()
        {
            GlobalPosition centre = target.GlobalPosition();
            Vector3 radial = PALA36AI.Flat(aircraft.GlobalPosition() - centre);
            if (radial == Vector3.zero) radial = -PALA36AI.TrackDirection(aircraft);
            // left-hand pylon turn: tangent with the centre on the left wing (left = Cross(forward, up))
            Vector3 tangent = PALA36Config.Gunship.WeaponSideLeft ? Vector3.Cross(radial, Vector3.up) : Vector3.Cross(Vector3.up, radial);
            float a = PALA36Config.Gunship.LookAheadAngleDeg * Mathf.Deg2Rad;
            Vector3 ahead = radial * Mathf.Cos(a) + tangent * Mathf.Sin(a);
            GlobalPosition aim = centre + ahead * orbitRadius;
            Vector3 targetVel = target.rb != null ? target.rb.velocity : Vector3.zero;
            SetThrottle();
            aircraft.autopilot.AutoAim(aim, aimVelocity: true, ignoreCollisions: false, runwayAlign: false, PALA36Config.Gunship.AutopilotEffort,
                PALA36Config.Gunship.MaximumBank, PALA36Config.Gunship.FollowTerrain, PALA36AI.CompensatedAltitudeHold(aircraft, PALA36Config.Gunship.PreferredRadarAltitude), targetVel);
        }

        void FlyHold()
        {
            if (nearestAirbase == null && aircraft.NetworkHQ != null) nearestAirbase = aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position);
            GlobalPosition aim = nearestAirbase != null && nearestAirbase.center != null
                ? PALA36AI.OrbitAimPoint(aircraft, nearestAirbase.center.GlobalPosition(), PALA36AI.GunshipOrbitRadius(speedTarget), PALA36Config.Gunship.OrbitLookAhead)
                : aircraft.GlobalPosition() + PALA36AI.TrackDirection(aircraft) * PALA36Config.AI.HoldHeadingAimDistance;
            SetThrottle();
            aircraft.autopilot.AutoAim(aim, aimVelocity: true, ignoreCollisions: false, runwayAlign: false, PALA36Config.AI.GunshipHoldEffort,
                PALA36Config.Gunship.MaximumBank, PALA36Config.Gunship.FollowTerrain, PALA36AI.CompensatedAltitudeHold(aircraft, PALA36Config.Gunship.PreferredRadarAltitude), Vector3.zero);
        }

        // ======================================================================================================
        // Fire
        // ======================================================================================================
        void Fire(float now)
        {
            if (target == null) return;
            if (PALA36Config.Gunship.RequireLineOfSight && now >= nextLos)
            {
                nextLos = now + PALA36Config.AI.GunshipLosInterval;
                Vector3 origin = aircraft.transform.position - Vector3.up * (aircraft.definition != null ? aircraft.definition.spawnOffset.y : 0f);
                // second argument: native visibility-range multiplier (see PALA36Config.Gunship.LineOfSightRangeMagnification)
                losOk = target.LineOfSight(origin, PALA36Config.Gunship.LineOfSightRangeMagnification);
            }
            if (PALA36Config.Gunship.RequireLineOfSight && !losOk) return;
            Vector3 targetPos = target.transform.position;
            Vector3 targetVel = target.rb != null ? target.rb.velocity : Vector3.zero;
            Vector3 accel = UpdateTargetAccel(targetVel, now);
            for (int i = 0; i < eligible.Count; i++)
            {
                var s = eligible[i];
                if (s == null || s.Ammo <= 0 || !s.Ready() || s.SafetyIsOn(aircraft)) continue;
                if (lastShot.TryGetValue(s, out float last) && now - last < PALA36Config.Gunship.MinimumShotInterval) continue;
                var info = s.WeaponInfo;
                Vector3 barrel = MeanBarrel(s, out Vector3 muzzle);
                if (barrel == Vector3.zero) continue;
                float dist = Vector3.Distance(targetPos, muzzle);
                float minRange = Mathf.Max(PALA36Config.Gunship.MinimumFireRange, info.targetRequirements.minRange);
                float maxRange = info.targetRequirements.maxRange * PALA36Config.Gunship.MaximumRangeFraction;
                if (dist < minRange || dist > maxRange) continue;
                float t = LeadTime(s, info, dist);
                // rounds inherit the muzzle's velocity (native Gun / WeaponStation.Fire pass the platform velocity), so lead with
                // the relative velocity, plus the target-acceleration and gravity-drop terms
                Vector3 muzzleVel = aircraft.rb != null ? aircraft.rb.GetPointVelocity(muzzle) : Vector3.zero;
                Vector3 aimPoint = targetPos + (targetVel - muzzleVel) * t + (accel + Vector3.up * PALA36Config.AI.Gravity) * (0.5f * t * t);
                float err = Vector3.Angle(barrel, aimPoint - muzzle);
                float size = Mathf.Atan2(Mathf.Max(target.maxRadius, 0.5f), dist) * Mathf.Rad2Deg;
                float tol = Mathf.Max(PALA36Config.Gunship.MaximumAlignmentError, Mathf.Min(size, PALA36Config.Gunship.MaxTargetAngularSizeError));
                if (err > tol) continue;
                s.Fire(aircraft, target);                       // the native Turret path (WeaponStation.Fire)
                lastShot[s] = now;
            }
        }

        /// <summary>Low-passed target acceleration (reset on a target change; clamped to TargetAccelMax).</summary>
        Vector3 UpdateTargetAccel(Vector3 targetVel, float now)
        {
            if (accelTarget != target)
            {
                accelTarget = target;
                accelPrevVel = targetVel;
                accelPrevTime = now;
                targetAccel = Vector3.zero;
                return targetAccel;
            }
            float dt = now - accelPrevTime;
            if (dt <= 1e-4f) return targetAccel;
            Vector3 raw = Vector3.ClampMagnitude((targetVel - accelPrevVel) / dt, PALA36Config.AI.TargetAccelMax);
            float k = Mathf.Clamp01(dt / Mathf.Max(PALA36Config.AI.TargetAccelSmoothing, dt));
            targetAccel = Vector3.Lerp(targetAccel, raw, k);
            accelPrevVel = targetVel;
            accelPrevTime = now;
            return targetAccel;
        }

        float LeadTime(WeaponStation s, WeaponInfo info, float dist)
        {
            float v = Mathf.Max(info.muzzleVelocity, 1f);
            if (info.dragCoef <= 1e-6f) return dist / v;
            Weapon first = null;
            for (int i = 0; i < s.Weapons.Count && first == null; i++) first = s.Weapons[i];
            if (first == null) return dist / v;
            float t = TargetCalc.TargetLeadTime(target, first.gameObject, aircraft.rb, info.muzzleVelocity, info.dragCoef, 2);
            return float.IsNaN(t) || t <= 0f ? dist / v : t;
        }

        // ======================================================================================================
        // Self defence
        // ======================================================================================================
        bool SelfDefence(float now)
        {
            var missile = PALA36AI.NearestInboundMissile(aircraft);
            if (missile == null)
            {
                if (countermeasuresOn && aircraft.countermeasureManager != null)
                {
                    aircraft.Countermeasures(active: false, aircraft.countermeasureManager.activeIndex);
                    countermeasuresOn = false;
                }
                return false;
            }
            // A slow orbiting gunship cannot out-turn a missile: the native combat state evades and runs its own countermeasure
            // logic (ChooseEvadeMode / EvadeModeIR / EvadeModeRadar); the router re-routes after the suppression.
            PALA36AI.HandBack(agent, pilot, HandBackTarget.Combat, PALA36Config.Gunship.RedirectSuppressTime, "missile threat");
            return true;
        }
    }
}
