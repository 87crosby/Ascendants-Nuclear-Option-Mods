// PALA36TransportState: server-side fixed-wing airdrop state for AI PALA-36s carrying cargo
// (design.json runtime.components.PALA36TransportState; values PALA36Config.Transport / PALA36Config.AI).
//
// Phases: Search -> Transit (turn toward the drop point) -> RunIn (locked line through the point, drop band, drop speed)
// -> Release (burst of cargoReleaseCountPerPass items) -> Egress (with post-release control damping) -> next pass
// (Transit / Extend for a rejoin) or the end of the sortie (landing). No mission -> Waiting (airbase holding orbit, landing
// after noMissionLandingDelay).
//
// Release (lead ruling): the state FIRES the cargo station through the native path (pilot.Fire -> WeaponManager.Fire ->
// WeaponStation.LaunchMount -> MountedCargo.Fire, which springs the ramp and upper hatch itself). It never waits for
// CargoRamp.IsOpen. The landing point of burst item k (k = 1 first, k = n last of cargoReleaseCountPerPass) is predicted from
// the point where native RailLaunch spawns it (the item moved along its rail to the door plane, PALA36Stations.ReleaseStartPosition):
//     P_k = P_exit,k + V_h x (t_k + L_k + r x t_d),  t_k = (k - 1) x fireInterval (burst timing),
//                                                  L_k = PALA36Stations.EstimateReleaseLatency(item_k, ramp already opening t_k)
//                                                        (max(rail delay, ramp until IsOpen incl. hinge lag) + rail travel
//                                                        of the item itself + 0.06 s allowance, post-QA-r2 release rule)
//                                                  t_d = parachuteDeploymentDelay + radarAlt / parachuteDescentSpeed,
//                                                  r   = horizontalVelocityRetention
// The burst is centred on the drop point: the station is fired when the centre (P_1 + P_n) / 2 reaches the point along the run-in
// line within releaseRadius, the heading error is <= 20 deg, the cross-track error <= 220 m and the radar altitude is inside
// [200, 600] m. The front-set items slide several metres further than the rear ones, so the last item's latency is estimated too.
//
// Hand-backs never null pilot.AICombatState (MC-260 B1): empty -> AILandingState (landWhenCargoEmpty) or the native combat
// state; missile threat outside the final run -> native combat state with a 10 s routing suppression; no mission -> landing
// with a 45 s routing suppression; dead rail -> landing, and the agent's per-loadout DeadRail flag keeps the router out;
// disabled -> parked. Every PilotBaseState method is guarded: an exception hands the pilot to native combat (PALA36AI.OnStateFailure).
// customAxis1 is never written (the powered-lift flap system owns it, PALA36Config.Transport.WritesCustomAxis1 = false).
//
// Deliberate deviation from the MC-260 (to be recorded in design.json / PARITY-MATRIX): the MC-260 stayed on the mission under
// any missile threat and held the countermeasure trigger for IR threats only (audit mc260-code.md 2.1). This state aborts to the
// native combat state (which evades and runs its own countermeasure logic) when a missile is inbound outside the final run,
// and inside the final run triggers whatever countermeasure native CountermeasureManager.ChooseCountermeasure picks (flares
// for IR, the jammer for radar threats).
// Per-step work: a handful of vector ops, no allocation, no LINQ; mission planning only every missionSearchInterval.
using System;
using UnityEngine;

namespace PALA36Runtime
{
    public sealed class PALA36TransportState : PilotBaseState
    {
        enum Phase { Search, Transit, Extend, RunIn, Release, Egress, Waiting }

        readonly PALA36AIAgent agent;
        PALA36DropMission mission;
        Phase phase;
        Vector3 runInDir = Vector3.forward;
        Vector3 extendDir = Vector3.forward;
        float phaseStart, nextSearch, waitingSince, lastExtendReset = -100f;
        float nextCountermeasure, nextEjectionCheck, nextGearCheck;
        float nullifierUntil = -1f;
        float latency, latencyLast, latencyTime = -100f;
        CarriedUnit latencyFirstItem, latencyLastItem;
        float speedTarget = PALA36Config.Transport.DropSpeedTarget;
        // burst
        int releasedThisPass, ammoBeforeFire;
        float lastFireAttempt, lastReleaseTime;
        UnitDefinition burstPayload;
        bool countermeasuresOn;
        GlobalPosition lastLanding;

        internal PALA36TransportState(PALA36AIAgent agent)
        {
            this.agent = agent;
            stateDisplayName = "MC-31 transport";
        }

        PALA36AircraftController C => agent.Controller;

        /// <summary>The PALA-36 carries a cargo station with ammo (sets 1/2/3 share one native Cargo station) whose next item can
        /// leave its rail (the per-loadout DeadRail flag is clear).</summary>
        internal static bool WantsControl(PALA36AIAgent agent) =>
            agent != null && !agent.DeadRail && agent.Controller?.Stations?.CargoStation != null;

        public PALA36TransportMode Mode => mission.Mode;
        public GlobalPosition DropPoint => mission.Point;
        public GlobalPosition PredictedLanding => lastLanding;

        // ======================================================================================================
        // PilotBaseState (guarded: any exception hands the pilot to the native AI, PALA36AI.OnStateFailure)
        // ======================================================================================================
        public override void EnterState(Pilot pilot)
        {
            try { Enter(pilot); }
            catch (Exception e) { PALA36AI.OnStateFailure(agent, pilot, this, nameof(EnterState), e); }
        }

        public override void LeaveState()
        {
            try { ReleaseReservations(); }
            catch (Exception e) { PALA36Log.WarnOnce("ai:transport:leave:dz", "transport LeaveState drop-zone release failed: " + e.Message); }
            try
            {
                if (countermeasuresOn && aircraft != null && aircraft.countermeasureManager != null)
                    aircraft.Countermeasures(active: false, aircraft.countermeasureManager.activeIndex);
            }
            catch (Exception e) { PALA36Log.WarnOnce("ai:transport:leave:cm", "transport LeaveState countermeasure reset failed: " + e.Message); }
            countermeasuresOn = false;
        }

        public override void UpdateState(Pilot pilot) { }

        public override void FixedUpdateState(Pilot pilot)
        {
            try { Step(pilot); }
            catch (Exception e) { PALA36AI.OnStateFailure(agent, pilot, this, nameof(FixedUpdateState), e); }
        }

        void Enter(Pilot pilot)
        {
            this.pilot = pilot;
            Initialize(pilot);                       // aircraft, controlInputs, missileWarningSystem, fuelChecker
            float now = Time.timeSinceLevelLoad;
            pilot.flightInfo.HasTakenOff = true;
            pilot.flightInfo.DeliveredCargo = false;
            aircraft.SetFlightAssist(enabled: true);
            if (aircraft.gearDeployed && aircraft.radarAlt > PALA36Config.AI.GearUpMinRadarAlt) aircraft.SetGear(deployed: false);
            aircraft.weaponManager.SetGunsLinked(gunsLinked: true);
            speedTarget = PALA36AI.TransportSpeedTarget(aircraft);
            SelectCargoStation();
            nearestAirbase = aircraft.NetworkHQ != null ? aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position) : null;
            ReleaseReservations();
            mission = new PALA36DropMission { Mode = PALA36TransportMode.Waiting };
            releasedThisPass = 0;
            nullifierUntil = -1f;
            latencyTime = -100f;
            nextCountermeasure = nextEjectionCheck = nextGearCheck = now;
            SetPhase(Phase.Search, now);
            nextSearch = now;
            waitingSince = now;
        }

        void Step(Pilot pilot)
        {
            if (aircraft == null) return;
            float now = Time.timeSinceLevelLoad;
            if (aircraft.disabled) { PALA36AI.HandBack(agent, pilot, HandBackTarget.Parked, 0f, "aircraft disabled"); return; }
            if (!PALA36Plugin.On(PALA36AI.TransportAI)) { PALA36AI.HandBack(agent, pilot, HandBackTarget.Combat, 0f, "TransportAI switched off"); return; }

            var station = C.Stations.CargoStation;
            if (station == null)
            {
                // Station empty: finish the damping window of the last release, then end the sortie.
                if (now < nullifierUntil) { FlyHoldHeading(now); return; }
                EndSortie();
                return;
            }

            if (now >= nextGearCheck)
            {
                nextGearCheck = now + PALA36Config.AI.GearCheckInterval;
                if (aircraft.gearDeployed && aircraft.radarAlt > PALA36Config.AI.GearUpMinRadarAlt) aircraft.SetGear(deployed: false);
                aircraft.SetFlightAssist(enabled: true);
            }
            if (SelfDefence(now)) return;
            if (EjectionCheck(now)) return;
            if (phase != Phase.Release && !fuelChecker.HasEnoughFuel())
            {
                PALA36AI.HandBack(agent, pilot, HandBackTarget.Landing, 0f, "fuel");
                return;
            }

            // Mission search: while searching/waiting/transiting, and to refresh a moving resupply point.
            if (now >= nextSearch && (phase == Phase.Search || phase == Phase.Waiting || phase == Phase.Transit || mission.TrackedUnit != null))
            {
                nextSearch = now + PALA36Config.Transport.MissionSearchInterval;
                RefreshMission(now);
            }
            if (mission.TrackedUnit != null)
            {
                if (mission.TrackedUnit.disabled) { mission.TrackedUnit = null; SetPhase(Phase.Search, now); nextSearch = now; }
                else if (phase == Phase.Transit || phase == Phase.Extend)
                    mission.Point = PALA36MissionPlanner.TrackedPoint(aircraft, mission.TrackedUnit, mission.TrackedOffset);
            }

            switch (phase)
            {
                case Phase.Search: FlyWaiting(now); if (phase == Phase.Search) SetPhase(Phase.Waiting, now); break;
                case Phase.Waiting: FlyWaiting(now); break;
                case Phase.Transit: FlyTransit(now); break;
                case Phase.Extend: FlyExtend(now); break;
                case Phase.RunIn: FlyRunIn(now, station); break;
                case Phase.Release: FlyRelease(now, station); break;
                case Phase.Egress: FlyEgress(now); break;
            }
        }

        // ======================================================================================================
        // Mission
        // ======================================================================================================
        void RefreshMission(float now)
        {
            // Keep a locked run or a committed base-repair point; otherwise re-plan.
            if (phase == Phase.RunIn || phase == Phase.Release || phase == Phase.Egress || phase == Phase.Extend) return;
            if (phase == Phase.Transit && mission.Mode == PALA36TransportMode.BaseRepair && PALA36Config.Transport.ReuseBaseRepairDropPoint
                && PALA36MissionPlanner.AirbaseNeedsRepair(mission.RepairAirbase, aircraft.NetworkHQ)) return;
            var planned = PALA36MissionPlanner.Plan(C);
            if (!planned.Valid)
            {
                if (phase != Phase.Waiting)
                {
                    ReleaseReservations();
                    mission = planned;
                    SetPhase(Phase.Waiting, now);
                    waitingSince = now;
                }
                stateDisplayName = "Awaiting cargo mission";
                return;
            }
            bool samePoint = mission.Valid && mission.Mode == planned.Mode && FastMath.InRange(mission.Point, planned.Point, PALA36Config.AI.SameDropPointRadius);
            if (samePoint && planned.TrackedUnit == null) return;     // keep the reservation and the transit
            ReleaseReservations();
            mission = planned;
            if (mission.TrackedUnit == null && aircraft.NetworkHQ != null && aircraft.NetworkHQ.IsDropZoneClear(mission.Point))
            {
                aircraft.NetworkHQ.RegisterDropZone(mission.Point);
                mission.Reserved = true;
            }
            stateDisplayName = DisplayName(mission.Mode);
            if (phase == Phase.Search || phase == Phase.Waiting) SetPhase(Phase.Transit, now);
        }

        static string DisplayName(PALA36TransportMode m)
        {
            switch (m)
            {
                case PALA36TransportMode.BaseRepair: return "Airdropping repair equipment";
                case PALA36TransportMode.LandSupply: return "Airdropping supplies";
                case PALA36TransportMode.NavalSupply: return "Airdropping naval supplies";
                case PALA36TransportMode.CombatVehicle: return "Airdropping vehicles";
                default: return "Awaiting cargo mission";
            }
        }

        internal void ReleaseReservations()
        {
            if (mission.Reserved)
            {
                try { aircraft?.NetworkHQ?.DeregisterDropZone(mission.Point); } catch { /* HQ gone */ }
                mission.Reserved = false;
            }
        }

        // ======================================================================================================
        // Flight phases
        // ======================================================================================================
        void SetPhase(Phase p, float now)
        {
            phase = p;
            phaseStart = now;
        }

        float DropAltitudeHold() => PALA36AI.CompensatedAltitudeHold(aircraft, PALA36Config.Transport.PreferredDropRadarAltitude);

        void Aim(GlobalPosition target, float effort, float bank, Vector3 targetVel)
        {
            // Throttle first: AutoAim only overrides it when an exclusion zone is avoided (AutopilotPlane.AutoAim).
            controlInputs.throttle = PALA36AI.SpeedThrottle(aircraft, speedTarget, PALA36Config.Transport.ThrottleSpeedGain,
                PALA36Config.Transport.ThrottleMin, PALA36Config.Transport.ThrottleMax);
            controlInputs.brake = 0f;
            aircraft.autopilot.AutoAim(target, aimVelocity: true, ignoreCollisions: false, runwayAlign: false, effort, bank,
                followTerrain: true, DropAltitudeHold(), targetVel);
        }

        /// <summary>Distance at which a fresh run-in may start: max(runInRejoinMinimumDistance, predicted drift + lead margin).</summary>
        float RejoinDistance()
        {
            float vh = HorizontalSpeed();
            float tDesc = PALA36Config.Transport.ParachuteDeploymentDelay + PALA36Config.Transport.PreferredDropRadarAltitude / PALA36Config.Transport.ParachuteDescentSpeed;
            float drift = vh * (SafeLatency() + PALA36Config.Transport.HorizontalVelocityRetention * tDesc);
            return Mathf.Max(PALA36Config.Transport.RunInRejoinMinimumDistance, drift + PALA36Config.Transport.RunInRejoinLeadMargin);
        }

        float HorizontalSpeed()
        {
            if (aircraft.rb == null) return aircraft.speed;
            Vector3 v = aircraft.rb.velocity;
            v.y = 0f;
            return v.magnitude;
        }

        void FlyWaiting(float now)
        {
            if (now - waitingSince >= PALA36Config.Transport.NoMissionLandingDelay)
            {
                // suppression: a native landing -> combat switch (missile alert, go-around) must not re-enter this state at once
                PALA36AI.HandBack(agent, pilot, HandBackTarget.Landing, PALA36Config.AI.NoMissionLandingSuppressTime, "no cargo mission");
                return;
            }
            if (nearestAirbase == null && aircraft.NetworkHQ != null) nearestAirbase = aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position);
            GlobalPosition aim = nearestAirbase != null && nearestAirbase.center != null
                ? PALA36AI.OrbitAimPoint(aircraft, nearestAirbase.center.GlobalPosition(), PALA36Config.Transport.WaitingOrbitRadius, PALA36Config.Transport.WaitingOrbitLookAhead)
                : aircraft.GlobalPosition() + PALA36AI.TrackDirection(aircraft) * PALA36Config.AI.HoldHeadingAimDistance;
            var p = aircraft.GetAircraftParameters();
            controlInputs.throttle = p != null ? p.cruiseThrottle : PALA36Config.Transport.ThrottleMin;
            aircraft.autopilot.AutoAim(aim, aimVelocity: true, ignoreCollisions: false, runwayAlign: false, PALA36Config.Transport.WaitingOrbitEffort,
                PALA36Config.Transport.WaitingOrbitBankDeg, followTerrain: true, DropAltitudeHold(), Vector3.zero);
            stateDisplayName = "Awaiting cargo mission";
        }

        void FlyTransit(float now)
        {
            GlobalPosition pos = aircraft.GlobalPosition();
            Vector3 toPoint = PALA36AI.Flat(mission.Point - pos);
            float dist = FastMath.Distance(new GlobalPosition(pos.x, 0f, pos.z), new GlobalPosition(mission.Point.x, 0f, mission.Point.z));
            float headingErr = Vector3.Angle(PALA36AI.TrackDirection(aircraft), toPoint);
            float rejoin = RejoinDistance();
            if (headingErr <= PALA36Config.Transport.RunInRejoinHeadingError && dist >= rejoin * PALA36Config.AI.RunInLockDistanceFraction)
            {
                runInDir = toPoint;
                SetPhase(Phase.RunIn, now);
                FlyRunIn(now, C.Stations.CargoStation);
                return;
            }
            if (dist < rejoin * PALA36Config.AI.RunInLockDistanceFraction)
            {
                // Too close to line up: extend away from the point first (rejoin pattern).
                BeginExtend(now, pos);
                return;
            }
            Aim(mission.Point, PALA36Config.AI.RejoinEffort, PALA36Config.AI.RejoinBankDeg, Vector3.zero);
        }

        void BeginExtend(float now, GlobalPosition pos)
        {
            extendDir = PALA36AI.Flat(pos - mission.Point);
            if (extendDir == Vector3.zero) extendDir = PALA36AI.TrackDirection(aircraft);
            // keep the current track if it already points away from the point
            Vector3 track = PALA36AI.TrackDirection(aircraft);
            if (Vector3.Dot(track, extendDir) > 0f) extendDir = track;
            lastExtendReset = now;
            SetPhase(Phase.Extend, now);
            stateDisplayName = "Repositioning for cargo run";
        }

        void FlyExtend(float now)
        {
            GlobalPosition pos = aircraft.GlobalPosition();
            Vector3 off = pos - mission.Point;
            off.y = 0f;
            if (off.magnitude >= RejoinDistance())
            {
                SetPhase(Phase.Transit, now);
                stateDisplayName = DisplayName(mission.Mode);
                FlyTransit(now);
                return;
            }
            Aim(pos + extendDir * PALA36Config.AI.HoldHeadingAimDistance, PALA36Config.AI.RejoinEffort, PALA36Config.AI.RejoinBankDeg, Vector3.zero);
        }

        void FlyRunIn(float now, WeaponStation station)
        {
            if (station == null) return;
            GlobalPosition pos = aircraft.GlobalPosition();
            Vector3 targetVel = Vector3.zero;
            if (mission.TrackedUnit != null && mission.TrackedUnit.rb != null)
            {
                targetVel = mission.TrackedUnit.rb.velocity;
                float tGo = Mathf.Min(FastMath.Distance(pos, mission.Point) / Mathf.Max(aircraft.speed, 1f), PALA36Config.AI.MaxTargetLeadTime);
                targetVel.y = 0f;
                mission.Point = PALA36MissionPlanner.TrackedPoint(aircraft, mission.TrackedUnit, mission.TrackedOffset);
                Aim(mission.Point + runInDir * PALA36Config.Transport.ApproachDistance + targetVel * tGo, PALA36Config.AI.RunInEffort, PALA36Config.AI.RunInBankDeg, targetVel);
            }
            else Aim(mission.Point + runInDir * PALA36Config.Transport.ApproachDistance, PALA36Config.AI.RunInEffort, PALA36Config.AI.RunInBankDeg, Vector3.zero);

            Vector3 offset = pos - mission.Point;
            offset.y = 0f;
            float alongAircraft = Vector3.Dot(offset, runInDir);
            // Missed: past the point by more than runInResetDistance (throttled), or the line was lost.
            if ((alongAircraft > PALA36Config.Transport.RunInResetDistance || Vector3.Angle(PALA36AI.TrackDirection(aircraft), runInDir) > 90f)
                && now - lastExtendReset >= PALA36Config.AI.RunInResetMinInterval)
            {
                BeginExtend(now, pos);
                return;
            }
            if (agent.DeadRail)
            {
                // the next item can never leave the rail (natively dead Right/Left rail): stop the sortie instead of looping passes;
                // the agent keeps the flag until the loadout changes, so the router does not route this cargo again
                PALA36AI.HandBack(agent, pilot, HandBackTarget.Landing, PALA36Config.AI.NoMissionLandingSuppressTime, "cargo rail cannot release");
                return;
            }
            if (ShouldRelease(now, station, offset, alongAircraft))
            {
                burstPayload = C.Stations.NextCargo.Def();
                releasedThisPass = 0;
                ammoBeforeFire = station.Ammo;
                lastFireAttempt = 0f;
                SetPhase(Phase.Release, now);
                stateDisplayName = "Releasing cargo";
                lastReleaseTime = now;
                TryFire(now, station);
            }
        }

        /// <summary>Release test with the rail-latency prediction (see the file header).</summary>
        bool ShouldRelease(float now, WeaponStation station, Vector3 offset, float alongAircraft)
        {
            float alt = aircraft.radarAlt;
            if (alt < PALA36Config.Transport.MinimumDropRadarAltitude || alt > PALA36Config.Transport.MaximumDropRadarAltitude) return false;
            Vector3 track = PALA36AI.TrackDirection(aircraft);
            if (Vector3.Angle(track, runInDir) > PALA36Config.Transport.MaximumReleaseHeadingError) return false;
            float cross = (offset - runInDir * alongAircraft).magnitude;
            if (cross > PALA36Config.Transport.MaximumReleaseCrossTrackError) return false;
            // cheap gate before the latency estimate: the aircraft must be within reach of the release window
            float vh = HorizontalSpeed();
            float tDesc = PALA36Config.Transport.ParachuteDeploymentDelay + alt / PALA36Config.Transport.ParachuteDescentSpeed;
            float reach = vh * (PALA36Config.AI.ReleaseReachLatencyBound + PALA36Config.Transport.HorizontalVelocityRetention * tDesc) + PALA36Config.Transport.ReleaseRadius;
            if (alongAircraft < -reach) return false;

            // burst: first item now, last item (k = n) one fire interval per item later, same payload only
            var st = C.Stations;
            var first = st.PeekCargo(0);
            float interval = station.WeaponInfo != null ? Mathf.Max(station.WeaponInfo.fireInterval, Time.fixedDeltaTime) : Time.fixedDeltaTime;
            if (first != null) interval = Mathf.Max(interval, Cargo035.SlideTime(first.Def(), aircraft.radarAlt > Cargo035.Airborne));   // a hold drops one unit at a time
            int n = Mathf.Max(1, Mathf.Min(PALA36Config.Transport.CargoReleaseCountPerPass, station.Ammo));
            CarriedUnit last = n > 1 ? st.PeekCargo(n - 1) : null;
            if (last != null && first != null && PALA36Config.Transport.CargoBurstSamePayloadOnly && last.Def() != first.Def()) last = null;
            float tLast = last != null ? (n - 1) * interval : 0f;

            RefreshLatency(now, first, last, tLast);
            if (float.IsPositiveInfinity(latency))
            {
                agent.DeadRail = true;
                PALA36Log.WarnOnce("ai:transport:deadrail", "MC-31 transport AI: the next cargo item has a dead rail (EstimateReleaseLatency = inf); airdrop abandoned until the loadout changes.");
                return false;
            }
            if (float.IsPositiveInfinity(latencyLast)) { last = null; tLast = 0f; }   // the burst will stop after the first item

            Vector3 vel = aircraft.rb != null ? aircraft.rb.velocity : aircraft.transform.forward * aircraft.speed;
            vel.y = 0f;
            float drift = PALA36Config.Transport.HorizontalVelocityRetention * tDesc;
            Vector3 start1 = first != null ? st.ReleaseStartPosition(first) : aircraft.transform.position;
            GlobalPosition landingFirst = start1.ToGlobalPosition() + vel * (latency + drift);
            Vector3 aft = aircraft.transform.forward; aft.y = 0f;                 // the unit leaves with the slide speed, aft
            if (first != null) landingFirst = landingFirst - aft * (st.ReleaseSpeed(first) * drift);
            GlobalPosition centre = landingFirst;
            if (last != null)
            {
                GlobalPosition landingLast = st.ReleaseStartPosition(last).ToGlobalPosition() + vel * (tLast + latencyLast + drift) - aft * (st.ReleaseSpeed(last) * drift);
                centre = landingFirst + (landingLast - landingFirst) * 0.5f;
            }
            lastLanding = centre;
            Vector3 err = centre - mission.Point;
            err.y = 0f;
            float along = Vector3.Dot(err, runInDir);
            if (along > PALA36Config.Transport.ReleaseRadius)
            {
                // the predicted burst centre has already passed the target: this pass is lost
                if (now - lastExtendReset >= PALA36Config.AI.RunInResetMinInterval) BeginExtend(now, aircraft.GlobalPosition());
                return false;
            }
            // centred burst: release when the predicted centre reaches the point along the run-in line
            return err.magnitude <= PALA36Config.Transport.ReleaseRadius && along >= 0f;
        }

        /// <summary>Latency of the first and last burst item, refreshed every LatencyRefreshInterval or when the items change.</summary>
        void RefreshLatency(float now, CarriedUnit first, CarriedUnit last, float tLast)
        {
            if (now - latencyTime < PALA36Config.AI.LatencyRefreshInterval && first == latencyFirstItem && last == latencyLastItem) return;
            latencyTime = now;
            latencyFirstItem = first;
            latencyLastItem = last;
            float l = first != null ? C.Stations.EstimateReleaseLatency(first) : 0f;
            latency = float.IsNaN(l) ? 0f : l;
            float l2 = last != null ? C.Stations.EstimateReleaseLatency(last, tLast) : 0f;
            latencyLast = float.IsNaN(l2) ? 0f : l2;
        }

        float SafeLatency()
        {
            if (float.IsPositiveInfinity(latency) || float.IsNaN(latency)) return 0f;
            return latency;
        }

        void FlyRelease(float now, WeaponStation station)
        {
            // fly the line; after the first item leaves, the post-release damping holds the attitude
            if (now < nullifierUntil) FlyHoldHeading(now);
            else Aim(mission.Point + runInDir * PALA36Config.Transport.ApproachDistance, PALA36Config.AI.RunInEffort, PALA36Config.AI.RunInBankDeg, Vector3.zero);

            CountReleases(now, station);
            bool done = releasedThisPass >= PALA36Config.Transport.CargoReleaseCountPerPass;
            if (!done && PALA36Config.Transport.CargoBurstSamePayloadOnly && releasedThisPass > 0)
            {
                var next = C.Stations.NextCargo;
                if (next == null || next.Def() != burstPayload) done = true;
            }
            if (!done && now - lastReleaseTime > PALA36Config.AI.BurstStallTimeout) done = true;
            if (done)
            {
                if (releasedThisPass == 0)
                    PALA36Log.WarnOnce("ai:transport:stall", "MC-31 transport AI: the cargo station did not release (safety or dead hardpoint); pass abandoned.");
                ReleaseReservations();
                SetPhase(Phase.Egress, now);
                stateDisplayName = "Egressing cargo drop";
                return;
            }
            TryFire(now, station);
        }

        void SelectCargoStation()
        {
            var st = C.Stations.CargoStation;
            var wm = aircraft.weaponManager;
            if (st == null || wm == null) return;
            if (wm.currentWeaponStation != st) wm.currentWeaponStation = st;
            if (wm.GetTargetList().Count > 0) wm.ClearTargetList();     // one target or none -> LaunchMount, not a salvo
        }

        void TryFire(float now, WeaponStation station)
        {
            SelectCargoStation();
            // SafetyIsOn includes the gear safety (true unless the gear is LockedRetracted); the 1 s gear check raises the gear
            if (!station.Ready() || station.SalvoInProgress || station.SafetyIsOn(aircraft)) return;
            ammoBeforeFire = station.Ammo;
            lastFireAttempt = now;
            pilot.Fire();
            // On the server the first Fire only opens the doors; the drop lowers UnitCargo.ammo and re-counts the station, so a
            // release is normally visible in the same step (the station may now be empty and no longer returned as CargoStation).
            CountReleases(now, station);
        }

        void CountReleases(float now, WeaponStation station)
        {
            if (lastFireAttempt <= 0f || station.Ammo >= ammoBeforeFire) return;
            releasedThisPass += ammoBeforeFire - station.Ammo;
            ammoBeforeFire = station.Ammo;
            lastReleaseTime = now;
            OnItemReleased(now);
        }

        void OnItemReleased(float now)
        {
            pilot.flightInfo.LastCargoDelivery = now;
            pilot.flightInfo.EnemyContact = true;
            if (PALA36Config.Transport.UseControlNullifier) nullifierUntil = now + PALA36Config.Transport.ControlNullifierDuration;
            latencyTime = -100f;
            PALA36Log.Verbose($"AI {C.DisplayName}: cargo released ({mission.Mode}), predicted landing {FastMath.Distance(lastLanding, mission.Point):F0} m from the point.");
        }

        void FlyEgress(float now)
        {
            if (now < nullifierUntil) FlyHoldHeading(now);
            else Aim(aircraft.GlobalPosition() + runInDir * PALA36Config.AI.HoldHeadingAimDistance, PALA36Config.AI.RunInEffort, PALA36Config.AI.RunInBankDeg, Vector3.zero);
            if (now - phaseStart < PALA36Config.Transport.EgressTime) return;
            BeginNextPass(now);
        }

        void BeginNextPass(float now)
        {
            if (C.Stations.CargoStation == null) { EndSortie(); return; }
            bool reuse = mission.Mode == PALA36TransportMode.BaseRepair && PALA36Config.Transport.ReuseBaseRepairDropPoint
                && PALA36MissionPlanner.AirbaseNeedsRepair(mission.RepairAirbase, aircraft.NetworkHQ)
                && PALA36MissionPlanner.IsRepairPayload(C.Stations);
            if (!reuse)
            {
                ReleaseReservations();
                mission = PALA36MissionPlanner.Plan(C);
                if (!mission.Valid) { SetPhase(Phase.Waiting, now); waitingSince = now; return; }
            }
            // (re-)reserve the point: a reused base-repair point was released after the previous pass
            if (!mission.Reserved && mission.TrackedUnit == null && aircraft.NetworkHQ != null && aircraft.NetworkHQ.IsDropZoneClear(mission.Point))
            {
                aircraft.NetworkHQ.RegisterDropZone(mission.Point);
                mission.Reserved = true;
            }
            nextSearch = now + PALA36Config.Transport.MissionSearchInterval;
            stateDisplayName = DisplayName(mission.Mode);
            SetPhase(Phase.Transit, now);
        }

        void EndSortie()
        {
            ReleaseReservations();
            pilot.flightInfo.DeliveredCargo = true;
            if (PALA36Config.Transport.LandWhenCargoEmpty) PALA36AI.HandBack(agent, pilot, HandBackTarget.Landing, 0f, "cargo delivered");
            else PALA36AI.HandBack(agent, pilot, HandBackTarget.Combat, 0f, "cargo delivered");
        }

        /// <summary>Post-release control damping (design.json PALA36TransportState useControlNullifier): hold the velocity direction
        /// with a soft autopilot, then limit pitch/roll/yaw to +/- controlNullifierInputLimit so the cargo push reaction on the keel
        /// (native MountedCargo.PushCargoOut) is not amplified by the autopilot.</summary>
        void FlyHoldHeading(float now)
        {
            Vector3 dir = PALA36AI.TrackDirection(aircraft);
            var p = aircraft.GetAircraftParameters();
            float cruise = p != null ? p.cruiseThrottle : PALA36Config.Transport.ThrottleMin;
            controlInputs.throttle = Mathf.Max(cruise, PALA36Config.AI.NullifierMinThrottle);
            controlInputs.brake = 0f;
            aircraft.autopilot.AutoAim(aircraft.GlobalPosition() + dir * PALA36Config.AI.HoldHeadingAimDistance, aimVelocity: true, ignoreCollisions: false,
                runwayAlign: false, PALA36Config.AI.NullifierEffort, PALA36Config.AI.NullifierBankDeg, followTerrain: true, DropAltitudeHold(), Vector3.zero);
            float lim = PALA36Config.Transport.ControlNullifierInputLimit;
            // never damp the terrain-avoidance pull-up below the minimum drop altitude
            if (aircraft.radarAlt < PALA36Config.Transport.MinimumDropRadarAltitude * PALA36Config.AI.NullifierMinAltitudeFraction) return;
            controlInputs.pitch = Mathf.Clamp(controlInputs.pitch, -lim, lim);
            controlInputs.roll = Mathf.Clamp(controlInputs.roll, -lim, lim);
            controlInputs.yaw = Mathf.Clamp(controlInputs.yaw, -lim, lim);
        }

        // ======================================================================================================
        // Self defence and ejection
        // ======================================================================================================
        /// <summary>Countermeasures for any inbound missile the aircraft can counter (IR flares or a jammer whose threat types
        /// contain the seeker). Outside the final run, an inbound missile aborts to the native combat state (which evades) with
        /// a routing suppression. Returns true when the state was left.</summary>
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
            bool finalRun = phase == Phase.Release || (phase == Phase.RunIn && Vector3.Dot(aircraft.GlobalPosition() - mission.Point, runInDir) > -PALA36Config.Transport.ApproachDistance);
            if (!finalRun)
            {
                PALA36AI.HandBack(agent, pilot, HandBackTarget.Combat, PALA36Config.AI.TransportAbortSuppressTime, "missile threat");
                return true;
            }
            if (now >= nextCountermeasure && aircraft.countermeasureManager != null)
            {
                nextCountermeasure = now + PALA36Config.AI.CountermeasureInterval;
                string type = aircraft.countermeasureManager.ChooseCountermeasure(missile);
                if (!string.IsNullOrEmpty(type))
                {
                    aircraft.Countermeasures(active: true, aircraft.countermeasureManager.activeIndex);
                    countermeasuresOn = true;
                }
            }
            return false;
        }

        /// <summary>Native ejection rules (AIPilotCombatModes.EjectionCheck), every 5 s.</summary>
        bool EjectionCheck(float now)
        {
            if (now < nextEjectionCheck) return false;
            nextEjectionCheck = now + PALA36Config.AI.EjectionCheckInterval;
            return PALA36AIShared.EjectIfLost(aircraft);
        }
    }

    internal static class PALA36AIShared
    {
        /// <summary>Native ejection conditions: cockpit below sea level, stopped on the ground, or above 40 m with the nose
        /// against the velocity or more than 12 % of the airframe detached. Returns true when the ejection was started.</summary>
        internal static bool EjectIfLost(Aircraft a)
        {
            if (a == null || a.cockpit == null) return false;
            bool eject = a.cockpit.xform.position.y < Datum.LocalSeaY || (a.speed < 1f && a.radarAlt < 1f);
            if (!eject && a.radarAlt > PALA36Config.AI.EjectionMinRadarAlt && a.rb != null)
            {
                eject = Vector3.Dot(a.cockpit.xform.forward, a.rb.velocity) < 0f
                     || (a.partDamageTracker != null && a.partDamageTracker.GetDetachedRatio() > PALA36Config.AI.EjectionDetachedRatio);
            }
            if (eject) a.StartEjectionSequence();
            return eject;
        }
    }
}
