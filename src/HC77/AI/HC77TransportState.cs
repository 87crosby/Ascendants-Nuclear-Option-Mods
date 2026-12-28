// HC77TransportState: server-side fixed-wing airdrop state for AI HC-77s carrying cargo
// (design.json runtime.components.HC77TransportState; values HC77Config.Transport / HC77Config.AI; R4 runtime-B2: the drop speed and
// the drop band [200, 400, 600] m come from config ai.drop_speed_mps / ai.drop_radarAlt_m through HC77TransportLogic).
//
// Phases: Search -> Transit (turn toward the drop point) -> RunIn (locked line through the point, drop band, drop speed)
// -> Release (burst of cargoReleaseCountPerPass items) -> Egress (with post-release control damping) -> next pass
// (Transit / Extend for a rejoin) or the end of the sortie (landing). No mission -> Waiting (airbase holding orbit, landing
// after noMissionLandingDelay).
//
// Release (lead ruling): the state FIRES the cargo station through the native path (pilot.Fire -> WeaponManager.Fire ->
// WeaponStation.LaunchMount -> MountedCargo.Fire, which springs the ramp and upper hatch itself). It never waits for
// CargoRamp.IsOpen. The landing point of burst item k (k = 1 first, k = n last of cargoReleaseCountPerPass) is predicted from
// the point where native RailLaunch spawns it (the item moved along its rail to the door plane, HC77Stations.ReleaseStartPosition):
//     P_k = P_exit,k + V_h x (t_k + L_k + r x t_d),  t_k = (k - 1) x fireInterval (burst timing),
//                                                  L_k = HC77Stations.EstimateReleaseLatency(item_k, ramp already opening t_k)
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
// disabled -> parked. Every PilotBaseState method is guarded: an exception hands the pilot to native combat (HC77AI.OnStateFailure).
// customAxis1 is never written (the powered-lift flap system owns it, HC77Config.Transport.WritesCustomAxis1 = false).
// R7 (DECISIONS S2-85, RF-P3): every throttle write (Aim, FlyHoldHeading / nullifier, FlyWaiting) goes through the EAS speed law
// (Logic/HC77SpeedLawLogic.cs, config ai.transport_throttle.speed_law; throttle 0f exactly in the airbrake band opens the native
// airbrakes), and ShouldRelease refuses above ai.transport_throttle.release_eas_max_mps. RF-P5: one Info line per distinct Plan()
// result / reason ("transport plan: ...").
//
// Deliberate deviation from the MC-260 (to be recorded in design.json / PARITY-MATRIX): the MC-260 stayed on the mission under
// any missile threat and held the countermeasure trigger for IR threats only (audit mc260-code.md 2.1). This state aborts to the
// native combat state (which evades and runs its own countermeasure logic) when a missile is inbound outside the final run,
// and inside the final run triggers whatever countermeasure native CountermeasureManager.ChooseCountermeasure picks (flares
// for IR, the jammer for radar threats).
// Per-step work: a handful of vector ops, no allocation, no LINQ; mission planning only every missionSearchInterval.
using System;
using System.Collections.Generic;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77TransportState : PilotBaseState
    {
        enum Phase { Search, Transit, Extend, RunIn, Release, Egress, Waiting }

        readonly HC77AIAgent agent;
        HC77DropMission mission;
        Phase phase;
        Vector3 runInDir = Vector3.forward;
        Vector3 extendDir = Vector3.forward;
        float phaseStart, nextSearch, waitingSince, lastExtendReset = -100f;
        float nextCountermeasure, nextEjectionCheck, nextGearCheck;
        float nullifierUntil = -1f;
        float latency, latencyLast, latencyTime = -100f;
        CarriedUnit latencyFirstItem, latencyLastItem;
        float speedTarget;          // HC77TransportLogic.SpeedTarget (config ai.drop_speed_mps 112.05 fallback), set on Enter
        // burst
        int releasedThisPass, ammoBeforeFire;
        float lastFireAttempt, lastReleaseTime;
        UnitDefinition burstPayload;
        bool countermeasuresOn;
        GlobalPosition lastLanding;
        // S2-85 speed law (R7)
        HC77TransportLogic.ThrottleSettings throttleSettings;
        HC77SpeedLawState law;
        float lawStamp = -1f, lawThrottle, lawTarget, nextMass, massKg;
        readonly HashSet<int> massBodies = new HashSet<int>();
        // RF-P5
        string lastPlanLogged;

        internal HC77TransportState(HC77AIAgent agent)
        {
            this.agent = agent;
            stateDisplayName = "HC-77 transport";
        }

        HC77AircraftController C => agent.Controller;

        /// <summary>The HC-77 carries a cargo station with ammo (sets 1/2/3 share one native Cargo station) whose next item can
        /// leave its rail (the per-loadout DeadRail flag is clear).</summary>
        internal static bool WantsControl(HC77AIAgent agent) =>
            agent != null && !agent.DeadRail && agent.Controller?.Stations?.CargoStation != null;

        public HC77TransportMode Mode => mission.Mode;
        /// <summary>R7 read-only telemetry (harness RF-H8 / RF-H9): last Plan() result and reason, last law EAS / throttle.</summary>
        public HC77TransportMode LastPlanResult { get; private set; } = HC77TransportMode.Waiting;
        public string LastPlanReason { get; private set; }
        public float LastEas { get; private set; }
        public float LastThrottle { get; private set; }
        public bool AirbrakeBand => law.Band;
        public GlobalPosition DropPoint => mission.Point;
        public GlobalPosition PredictedLanding => lastLanding;

        // ======================================================================================================
        // PilotBaseState (guarded: any exception hands the pilot to the native AI, HC77AI.OnStateFailure)
        // ======================================================================================================
        public override void EnterState(Pilot pilot)
        {
            try { Enter(pilot); }
            catch (Exception e) { HC77AI.OnStateFailure(agent, pilot, this, nameof(EnterState), e); }
        }

        public override void LeaveState()
        {
            try { ReleaseReservations(); }
            catch (Exception e) { HC77Log.WarnOnce("ai:transport:leave:dz", "transport LeaveState drop-zone release failed: " + e.Message); }
            try
            {
                if (countermeasuresOn && aircraft != null && aircraft.countermeasureManager != null)
                    aircraft.Countermeasures(active: false, aircraft.countermeasureManager.activeIndex);
            }
            catch (Exception e) { HC77Log.WarnOnce("ai:transport:leave:cm", "transport LeaveState countermeasure reset failed: " + e.Message); }
            countermeasuresOn = false;
        }

        public override void UpdateState(Pilot pilot) { }

        public override void FixedUpdateState(Pilot pilot)
        {
            try { Step(pilot); }
            catch (Exception e) { HC77AI.OnStateFailure(agent, pilot, this, nameof(FixedUpdateState), e); }
        }

        void Enter(Pilot pilot)
        {
            this.pilot = pilot;
            Initialize(pilot);                       // aircraft, controlInputs, missileWarningSystem, fuelChecker
            float now = Time.timeSinceLevelLoad;
            pilot.flightInfo.HasTakenOff = true;
            pilot.flightInfo.DeliveredCargo = false;
            aircraft.SetFlightAssist(enabled: true);
            if (aircraft.gearDeployed && aircraft.radarAlt > HC77Config.AI.GearUpMinRadarAlt) aircraft.SetGear(deployed: false);
            aircraft.weaponManager.SetGunsLinked(gunsLinked: true);
            speedTarget = HC77AI.TransportSpeedTarget(aircraft, agent.TransportSettings);
            throttleSettings = HC77TransportLogic.ThrottleSettings.From(C.Config);
            foreach (var m in throttleSettings.Missing)
                HC77Log.WarnOnce("ai:transport:missing:" + m, $"HC-77 transport AI: config key '{m}' absent; built-in value used (dc-1.11 key, S2-85).");
            law = default;
            lawStamp = -1f;
            nextMass = now;
            SelectCargoStation();
            nearestAirbase = aircraft.NetworkHQ != null ? aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position) : null;
            ReleaseReservations();
            mission = new HC77DropMission { Mode = HC77TransportMode.Waiting };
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
            if (aircraft.disabled) { HC77AI.HandBack(agent, pilot, HandBackTarget.Parked, 0f, "aircraft disabled"); return; }
            if (!HC77Plugin.On(HC77AI.TransportAI)) { HC77AI.HandBack(agent, pilot, HandBackTarget.Combat, 0f, "TransportAI switched off"); return; }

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
                nextGearCheck = now + HC77Config.AI.GearCheckInterval;
                if (aircraft.gearDeployed && aircraft.radarAlt > HC77Config.AI.GearUpMinRadarAlt) aircraft.SetGear(deployed: false);
                aircraft.SetFlightAssist(enabled: true);
            }
            if (SelfDefence(now)) return;
            if (EjectionCheck(now)) return;
            if (phase != Phase.Release && !fuelChecker.HasEnoughFuel())
            {
                HC77AI.HandBack(agent, pilot, HandBackTarget.Landing, 0f, "fuel");
                return;
            }

            // Mission search: while searching/waiting/transiting, and to refresh a moving resupply point.
            if (now >= nextSearch && (phase == Phase.Search || phase == Phase.Waiting || phase == Phase.Transit || mission.TrackedUnit != null))
            {
                nextSearch = now + HC77Config.Transport.MissionSearchInterval;
                RefreshMission(now);
            }
            if (mission.TrackedUnit != null)
            {
                if (mission.TrackedUnit.disabled) { mission.TrackedUnit = null; SetPhase(Phase.Search, now); nextSearch = now; }
                else if (phase == Phase.Transit || phase == Phase.Extend)
                    mission.Point = HC77MissionPlanner.TrackedPoint(aircraft, mission.TrackedUnit, mission.TrackedOffset);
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
            if (phase == Phase.Transit && mission.Mode == HC77TransportMode.BaseRepair && HC77Config.Transport.ReuseBaseRepairDropPoint
                && HC77MissionPlanner.AirbaseNeedsRepair(mission.RepairAirbase, aircraft.NetworkHQ)) return;
            var planned = HC77MissionPlanner.Plan(C);
            LogPlan(planned);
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
            bool samePoint = mission.Valid && mission.Mode == planned.Mode && FastMath.InRange(mission.Point, planned.Point, HC77Config.AI.SameDropPointRadius);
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

        static string DisplayName(HC77TransportMode m)
        {
            switch (m)
            {
                case HC77TransportMode.BaseRepair: return "Airdropping repair equipment";
                case HC77TransportMode.LandSupply: return "Airdropping supplies";
                case HC77TransportMode.NavalSupply: return "Airdropping naval supplies";
                case HC77TransportMode.CombatVehicle: return "Airdropping vehicles";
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

        float DropAltitudeHold() => HC77AI.CompensatedAltitudeHold(aircraft, agent.TransportSettings.DropAltPreferred);

        /// <summary>S2-85: the EAS speed law toward <paramref name="target"/> (one integration per fixed step; a second call in the
        /// same step for the same target returns the cached value).</summary>
        float LawThrottle(float target)
        {
            if (throttleSettings == null) throttleSettings = HC77TransportLogic.ThrottleSettings.From(C.Config);
            float now = Time.fixedTime;
            if (now == lawStamp && target == lawTarget) return lawThrottle;
            if (now >= nextMass) { nextMass = now + 1f; massKg = HC77AI.MassKg(aircraft, massBodies); }
            float eas = C.SampleIas(out _, out _);
            lawThrottle = HC77SpeedLaw.Step(throttleSettings.Law, ref law, eas, target, massKg, lawStamp < 0f ? 0f : Mathf.Max(0f, now - lawStamp));
            lawStamp = now;
            lawTarget = target;
            LastEas = eas;
            LastThrottle = lawThrottle;
            return lawThrottle;
        }

        void LogPlan(in HC77DropMission planned)
        {
            LastPlanResult = planned.Mode;
            LastPlanReason = planned.Reason;
            string line = planned.Mode + " (" + (planned.Reason ?? "no reason") + ")";
            // one line per distinct result: the key drops the digits (distances / counts change on every 5 s re-plan)
            var key = new System.Text.StringBuilder(line.Length);
            foreach (char ch in line) if (!char.IsDigit(ch)) key.Append(ch);
            string k = key.ToString();
            if (k == lastPlanLogged) return;
            lastPlanLogged = k;
            var station = C.Stations?.CargoStation;
            HC77Log.Info($"{C.DisplayName}: transport plan: {line}, {(station != null ? station.Ammo : 0)} item(s) aboard, phase {phase}");
        }

        void Aim(GlobalPosition target, float effort, float bank, Vector3 targetVel)
        {
            // Throttle first: AutoAim only overrides it when an exclusion zone is avoided (AutopilotPlane.AutoAim).
            controlInputs.throttle = LawThrottle(speedTarget);
            controlInputs.brake = 0f;
            aircraft.autopilot.AutoAim(target, aimVelocity: true, ignoreCollisions: false, runwayAlign: false, effort, bank,
                followTerrain: true, DropAltitudeHold(), targetVel);
        }

        /// <summary>Distance at which a fresh run-in may start: max(runInRejoinMinimumDistance, predicted drift + lead margin).</summary>
        float RejoinDistance()
        {
            float vh = HorizontalSpeed();
            float tDesc = HC77Config.Transport.ParachuteDeploymentDelay + agent.TransportSettings.DropAltPreferred / HC77Config.Transport.ParachuteDescentSpeed;
            float drift = vh * (SafeLatency() + HC77Config.Transport.HorizontalVelocityRetention * tDesc);
            return Mathf.Max(HC77Config.Transport.RunInRejoinMinimumDistance, drift + HC77Config.Transport.RunInRejoinLeadMargin);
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
            if (now - waitingSince >= HC77Config.Transport.NoMissionLandingDelay)
            {
                // suppression: a native landing -> combat switch (missile alert, go-around) must not re-enter this state at once
                HC77AI.HandBack(agent, pilot, HandBackTarget.Landing, HC77Config.AI.NoMissionLandingSuppressTime, "no cargo mission");
                return;
            }
            if (nearestAirbase == null && aircraft.NetworkHQ != null) nearestAirbase = aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position);
            GlobalPosition aim = nearestAirbase != null && nearestAirbase.center != null
                ? HC77AI.OrbitAimPoint(aircraft, nearestAirbase.center.GlobalPosition(), HC77Config.Transport.WaitingOrbitRadius, HC77Config.Transport.WaitingOrbitLookAhead)
                : aircraft.GlobalPosition() + HC77AI.TrackDirection(aircraft) * HC77Config.AI.HoldHeadingAimDistance;
            controlInputs.throttle = LawThrottle(HC77TransportLogic.WaitingTarget(throttleSettings, speedTarget));
            controlInputs.brake = 0f;
            aircraft.autopilot.AutoAim(aim, aimVelocity: true, ignoreCollisions: false, runwayAlign: false, HC77Config.Transport.WaitingOrbitEffort,
                HC77Config.Transport.WaitingOrbitBankDeg, followTerrain: true, DropAltitudeHold(), Vector3.zero);
            stateDisplayName = "Awaiting cargo mission";
        }

        void FlyTransit(float now)
        {
            GlobalPosition pos = aircraft.GlobalPosition();
            Vector3 toPoint = HC77AI.Flat(mission.Point - pos);
            float dist = FastMath.Distance(new GlobalPosition(pos.x, 0f, pos.z), new GlobalPosition(mission.Point.x, 0f, mission.Point.z));
            float headingErr = Vector3.Angle(HC77AI.TrackDirection(aircraft), toPoint);
            float rejoin = RejoinDistance();
            if (headingErr <= HC77Config.Transport.RunInRejoinHeadingError && dist >= rejoin * HC77Config.AI.RunInLockDistanceFraction)
            {
                runInDir = toPoint;
                SetPhase(Phase.RunIn, now);
                FlyRunIn(now, C.Stations.CargoStation);
                return;
            }
            if (dist < rejoin * HC77Config.AI.RunInLockDistanceFraction)
            {
                // Too close to line up: extend away from the point first (rejoin pattern).
                BeginExtend(now, pos);
                return;
            }
            Aim(mission.Point, HC77Config.AI.RejoinEffort, HC77Config.AI.RejoinBankDeg, Vector3.zero);
        }

        void BeginExtend(float now, GlobalPosition pos)
        {
            extendDir = HC77AI.Flat(pos - mission.Point);
            if (extendDir == Vector3.zero) extendDir = HC77AI.TrackDirection(aircraft);
            // keep the current track if it already points away from the point
            Vector3 track = HC77AI.TrackDirection(aircraft);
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
            Aim(pos + extendDir * HC77Config.AI.HoldHeadingAimDistance, HC77Config.AI.RejoinEffort, HC77Config.AI.RejoinBankDeg, Vector3.zero);
        }

        void FlyRunIn(float now, WeaponStation station)
        {
            if (station == null) return;
            GlobalPosition pos = aircraft.GlobalPosition();
            Vector3 targetVel = Vector3.zero;
            if (mission.TrackedUnit != null && mission.TrackedUnit.rb != null)
            {
                targetVel = mission.TrackedUnit.rb.velocity;
                float tGo = Mathf.Min(FastMath.Distance(pos, mission.Point) / Mathf.Max(aircraft.speed, 1f), HC77Config.AI.MaxTargetLeadTime);
                targetVel.y = 0f;
                mission.Point = HC77MissionPlanner.TrackedPoint(aircraft, mission.TrackedUnit, mission.TrackedOffset);
                Aim(mission.Point + runInDir * HC77Config.Transport.ApproachDistance + targetVel * tGo, HC77Config.AI.RunInEffort, HC77Config.AI.RunInBankDeg, targetVel);
            }
            else Aim(mission.Point + runInDir * HC77Config.Transport.ApproachDistance, HC77Config.AI.RunInEffort, HC77Config.AI.RunInBankDeg, Vector3.zero);

            Vector3 offset = pos - mission.Point;
            offset.y = 0f;
            float alongAircraft = Vector3.Dot(offset, runInDir);
            // Missed: past the point by more than runInResetDistance (throttled), or the line was lost.
            if ((alongAircraft > HC77Config.Transport.RunInResetDistance || Vector3.Angle(HC77AI.TrackDirection(aircraft), runInDir) > 90f)
                && now - lastExtendReset >= HC77Config.AI.RunInResetMinInterval)
            {
                BeginExtend(now, pos);
                return;
            }
            if (agent.DeadRail)
            {
                // the next item can never leave the rail (natively dead Right/Left rail): stop the sortie instead of looping passes;
                // the agent keeps the flag until the loadout changes, so the router does not route this cargo again
                HC77AI.HandBack(agent, pilot, HandBackTarget.Landing, HC77Config.AI.NoMissionLandingSuppressTime, "cargo rail cannot release");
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
            if (alt < agent.TransportSettings.DropAltMin || alt > agent.TransportSettings.DropAltMax) return false;
            if (!HC77TransportLogic.ReleaseSpeedOk(throttleSettings, C.SampleIas(out _, out _))) return false;   // S2-85 release EAS gate
            Vector3 track = HC77AI.TrackDirection(aircraft);
            if (Vector3.Angle(track, runInDir) > HC77Config.Transport.MaximumReleaseHeadingError) return false;
            float cross = (offset - runInDir * alongAircraft).magnitude;
            if (cross > HC77Config.Transport.MaximumReleaseCrossTrackError) return false;
            // cheap gate before the latency estimate: the aircraft must be within reach of the release window
            float vh = HorizontalSpeed();
            float tDesc = HC77Config.Transport.ParachuteDeploymentDelay + alt / HC77Config.Transport.ParachuteDescentSpeed;
            float reach = vh * (HC77Config.AI.ReleaseReachLatencyBound + HC77Config.Transport.HorizontalVelocityRetention * tDesc) + HC77Config.Transport.ReleaseRadius;
            if (alongAircraft < -reach) return false;

            // burst: first item now, last item (k = n) one fire interval per item later, same payload only
            var st = C.Stations;
            var first = st.PeekCargo(0);
            float interval = station.WeaponInfo != null ? Mathf.Max(station.WeaponInfo.fireInterval, Time.fixedDeltaTime) : Time.fixedDeltaTime;
            if (first != null) interval = Mathf.Max(interval, Cargo035.SlideTime(first.Def(), aircraft.radarAlt > Cargo035.Airborne));   // a hold drops one unit at a time
            int n = Mathf.Max(1, Mathf.Min(HC77Config.Transport.CargoReleaseCountPerPass, station.Ammo));
            CarriedUnit last = n > 1 ? st.PeekCargo(n - 1) : null;
            if (last != null && first != null && HC77Config.Transport.CargoBurstSamePayloadOnly && last.Def() != first.Def()) last = null;
            float tLast = last != null ? (n - 1) * interval : 0f;

            RefreshLatency(now, first, last, tLast);
            if (float.IsPositiveInfinity(latency))
            {
                agent.DeadRail = true;
                HC77Log.WarnOnce("ai:transport:deadrail", "HC-77 transport AI: the next cargo item has a dead rail (EstimateReleaseLatency = inf); airdrop abandoned until the loadout changes.");
                return false;
            }
            if (float.IsPositiveInfinity(latencyLast)) { last = null; tLast = 0f; }   // the burst will stop after the first item

            Vector3 vel = aircraft.rb != null ? aircraft.rb.velocity : aircraft.transform.forward * aircraft.speed;
            vel.y = 0f;
            float drift = HC77Config.Transport.HorizontalVelocityRetention * tDesc;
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
            if (along > HC77Config.Transport.ReleaseRadius)
            {
                // the predicted burst centre has already passed the target: this pass is lost
                if (now - lastExtendReset >= HC77Config.AI.RunInResetMinInterval) BeginExtend(now, aircraft.GlobalPosition());
                return false;
            }
            // centred burst: release when the predicted centre reaches the point along the run-in line
            return err.magnitude <= HC77Config.Transport.ReleaseRadius && along >= 0f;
        }

        /// <summary>Latency of the first and last burst item, refreshed every LatencyRefreshInterval or when the items change.</summary>
        void RefreshLatency(float now, CarriedUnit first, CarriedUnit last, float tLast)
        {
            if (now - latencyTime < HC77Config.AI.LatencyRefreshInterval && first == latencyFirstItem && last == latencyLastItem) return;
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
            else Aim(mission.Point + runInDir * HC77Config.Transport.ApproachDistance, HC77Config.AI.RunInEffort, HC77Config.AI.RunInBankDeg, Vector3.zero);

            CountReleases(now, station);
            bool done = releasedThisPass >= HC77Config.Transport.CargoReleaseCountPerPass;
            if (!done && HC77Config.Transport.CargoBurstSamePayloadOnly && releasedThisPass > 0)
            {
                var next = C.Stations.NextCargo;
                if (next == null || next.Def() != burstPayload) done = true;
            }
            if (!done && now - lastReleaseTime > HC77Config.AI.BurstStallTimeout) done = true;
            if (done)
            {
                if (releasedThisPass == 0)
                    HC77Log.WarnOnce("ai:transport:stall", "HC-77 transport AI: the cargo station did not release (safety or dead hardpoint); pass abandoned.");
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
            if (HC77Config.Transport.UseControlNullifier) nullifierUntil = now + HC77Config.Transport.ControlNullifierDuration;
            latencyTime = -100f;
            HC77Log.Verbose($"AI {C.DisplayName}: cargo released ({mission.Mode}), predicted landing {FastMath.Distance(lastLanding, mission.Point):F0} m from the point.");
        }

        void FlyEgress(float now)
        {
            if (now < nullifierUntil) FlyHoldHeading(now);
            else Aim(aircraft.GlobalPosition() + runInDir * HC77Config.AI.HoldHeadingAimDistance, HC77Config.AI.RunInEffort, HC77Config.AI.RunInBankDeg, Vector3.zero);
            if (now - phaseStart < HC77Config.Transport.EgressTime) return;
            BeginNextPass(now);
        }

        void BeginNextPass(float now)
        {
            if (C.Stations.CargoStation == null) { EndSortie(); return; }
            bool reuse = mission.Mode == HC77TransportMode.BaseRepair && HC77Config.Transport.ReuseBaseRepairDropPoint
                && HC77MissionPlanner.AirbaseNeedsRepair(mission.RepairAirbase, aircraft.NetworkHQ)
                && HC77MissionPlanner.IsRepairPayload(C.Stations);
            if (!reuse)
            {
                ReleaseReservations();
                mission = HC77MissionPlanner.Plan(C);
                LogPlan(mission);
                if (!mission.Valid) { SetPhase(Phase.Waiting, now); waitingSince = now; return; }
            }
            // (re-)reserve the point: a reused base-repair point was released after the previous pass
            if (!mission.Reserved && mission.TrackedUnit == null && aircraft.NetworkHQ != null && aircraft.NetworkHQ.IsDropZoneClear(mission.Point))
            {
                aircraft.NetworkHQ.RegisterDropZone(mission.Point);
                mission.Reserved = true;
            }
            nextSearch = now + HC77Config.Transport.MissionSearchInterval;
            stateDisplayName = DisplayName(mission.Mode);
            SetPhase(Phase.Transit, now);
        }

        void EndSortie()
        {
            ReleaseReservations();
            pilot.flightInfo.DeliveredCargo = true;
            if (HC77Config.Transport.LandWhenCargoEmpty) HC77AI.HandBack(agent, pilot, HandBackTarget.Landing, 0f, "cargo delivered");
            else HC77AI.HandBack(agent, pilot, HandBackTarget.Combat, 0f, "cargo delivered");
        }

        /// <summary>Post-release control damping (design.json HC77TransportState useControlNullifier): hold the velocity direction
        /// with a soft autopilot, then limit pitch/roll/yaw to +/- controlNullifierInputLimit so the cargo push reaction on the keel
        /// (native MountedCargo.PushCargoOut) is not amplified by the autopilot.</summary>
        void FlyHoldHeading(float now)
        {
            Vector3 dir = HC77AI.TrackDirection(aircraft);
            controlInputs.throttle = HC77TransportLogic.NullifierThrottle(throttleSettings, LawThrottle(speedTarget));   // S2-85 (was max(cruise, 0.75))
            controlInputs.brake = 0f;
            aircraft.autopilot.AutoAim(aircraft.GlobalPosition() + dir * HC77Config.AI.HoldHeadingAimDistance, aimVelocity: true, ignoreCollisions: false,
                runwayAlign: false, HC77Config.AI.NullifierEffort, HC77Config.AI.NullifierBankDeg, followTerrain: true, DropAltitudeHold(), Vector3.zero);
            float lim = HC77Config.Transport.ControlNullifierInputLimit;
            // never damp the terrain-avoidance pull-up below the minimum drop altitude
            if (aircraft.radarAlt < agent.TransportSettings.DropAltMin * HC77Config.AI.NullifierMinAltitudeFraction) return;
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
            var missile = HC77AI.NearestInboundMissile(aircraft);
            if (missile == null)
            {
                if (countermeasuresOn && aircraft.countermeasureManager != null)
                {
                    aircraft.Countermeasures(active: false, aircraft.countermeasureManager.activeIndex);
                    countermeasuresOn = false;
                }
                return false;
            }
            bool finalRun = phase == Phase.Release || (phase == Phase.RunIn && Vector3.Dot(aircraft.GlobalPosition() - mission.Point, runInDir) > -HC77Config.Transport.ApproachDistance);
            if (!finalRun)
            {
                HC77AI.HandBack(agent, pilot, HandBackTarget.Combat, HC77Config.AI.TransportAbortSuppressTime, "missile threat");
                return true;
            }
            if (now >= nextCountermeasure && aircraft.countermeasureManager != null)
            {
                nextCountermeasure = now + HC77Config.AI.CountermeasureInterval;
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
            nextEjectionCheck = now + HC77Config.AI.EjectionCheckInterval;
            return HC77AIShared.EjectIfLost(aircraft);
        }
    }

    internal static class HC77AIShared
    {
        /// <summary>Native ejection conditions: cockpit below sea level, stopped on the ground, or above 40 m with the nose
        /// against the velocity or more than 12 % of the airframe detached. Returns true when the ejection was started.</summary>
        internal static bool EjectIfLost(Aircraft a)
        {
            if (a == null || a.cockpit == null) return false;
            bool eject = a.cockpit.xform.position.y < Datum.LocalSeaY || (a.speed < 1f && a.radarAlt < 1f);
            if (!eject && a.radarAlt > HC77Config.AI.EjectionMinRadarAlt && a.rb != null)
            {
                eject = Vector3.Dot(a.cockpit.xform.forward, a.rb.velocity) < 0f
                     || (a.partDamageTracker != null && a.partDamageTracker.GetDetachedRatio() > HC77Config.AI.EjectionDetachedRatio);
            }
            if (eject) a.StartEjectionSequence();
            return eject;
        }
    }
}
