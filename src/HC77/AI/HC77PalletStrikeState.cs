// HC77PalletStrikeState: server-side AI state that flies the Rapid Dragon release window and presses ONE pallet module per pass
// (design.json dc-1.7 functional.ai.pallet_strike_state; DV-11 confirmed by DECISIONS S2-37 option a; lane runtime-B2, R4).
//
// Why: the shared release guard (S2-5 / S2-27, HC77ReleaseGuard) refuses every pallet press outside the IAS / height / AoA / sideslip /
// MSL / flight-path / predicted-last-release window, player and AI alike; the native combat AI does not fly into that window, so with
// the runtime on the router hands pallet presets here (HC77RoleRouter, Transport -> PalletStrike -> native combat).
// Decisions: HC77PalletStrikeLogic (pure, T1 B2). This file only gathers inputs and applies outputs:
//   * target + station: CombatAI.ChooseHQTarget(aircraft, 1, pallet stations) (CombatAI.cs:245; it skips cargo stations, :278);
//     pallet stations are the loaded sets whose mount jsonKey starts with a rapid_dragon.module_classes[*].mount_key_prefix
//     (HC77ReleaseGuardLogic.PalletFor, the A1 classification; never names.pallet_mount_prefix).
//   * flight: AutopilotPlane.AutoAim toward the target at the profile height (CompensatedAltitudeHold) and the S2-59 mass-scheduled
//     IAS clamp(1.25 Vs_full(m), 75, 90) (HC77PalletStrikeLogic.TargetIas; m = sum of the distinct part bodies, refreshed every
//     MassRefreshS) through the throttle law of the transport state; bank limited while setting up (wings level for the guard).
//   * press: only when HC77ReleaseGuard.WouldAllow(aircraft, station) is true: currentWeaponStation = station, target list = [target],
//     pilot.Fire() -> WeaponManager.Fire (WeaponManager.cs:560) -> LaunchMount (one target, WeaponManager.cs:585) -> the Rapid
//     Dragon hold-and-spawn (lane B1). One press per pass, then egress.
//   * Busy = lane B1's HC77RapidDragon.For(a).Busy (a module on the rail / in flight; null = Rapid Dragon off) or the native
//     station not ready / salvo in progress.
// R7 (DECISIONS S2-84, RF-P1): the throttle is the state's own EAS speed law (HC77SpeedLaw, config ai.pallet_strike_profile.speed_law:
// throttle 0f exactly opens the native airbrakes above the band edge; 0.5.1 reused the transport law, whose 0.20 floor held ~147 EAS
// against the guard maximum 95 in run 16). Setup holds the MSL altitude captured at entry (AutoAim followTerrain false toward the
// target at that height; the guard still checks >= 350 m AGL), Setup is entered / pressed only with fpa >= setup_entry_fpa_min_deg,
// and a yaw-rate damper runs after AutoAim in Setup and in Transit inside the launch cone (run 16 AutoAim yaw limit cycle).
// Hand-backs never null pilot.AICombatState (MC-36 B1 fix): done / no target -> native combat; missile outside setup -> native
// combat with the transport abort suppression; fuel -> landing; disabled -> parked. Every PilotBaseState method is guarded.
// R8 (DECISIONS S2-87 / S2-88, RF2-P1..P5): Setup on geometry (the fpa floor only at the press); exact altitude-hold compensation
// (HC77AiFlightLogic, cap 10); a level approach at a captured MSL near the zone (followTerrain false, terrain warning active); Transit
// never crosses the target (range below the minimum -> Egress); Egress breaks away egress_break_deg off the bearing once no module is
// in the hold and flies out to egress_min_distance_m; re-attacks fly a run-in point for a straight final; the S2-84 damper acts only
// wings level near the target line; free-fall pallets press on the predicted impact centroid (HC77ReleaseSolutionLogic, S2-88).
// Telemetry (RF2-P5): LastWhy / LastWhyT / LastRefusalT / BandOpenEas / BandCloseEas / RunIn* / Level* / Solution*, and one Info line
// per phase change.
// R8b (R8 acceptance F2 / F3; no new config key): Search latches the strike target for the pass (HC77PalletStrikeLogic.KeepLatchedTarget:
// a nearest-flip between units of one group never re-seeds the run-in / level approach; a destroyed, lost or distant target does); a
// pass that starts aligned outside the zone captures its run-in at once; free-fall passes aim the ground track at the wind-lead point
// (HC77ReleaseSolutionLogic.CrossLead, the real wind), and the free-fall heading error is measured to that point.
using System;
using System.Collections.Generic;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77PalletStrikeState : PilotBaseState
    {
        /// <summary>Target / station re-search period (s; runtime-chosen [I], the router's 2 s tick basis).</summary>
        const float SearchInterval = 2f;
        /// <summary>Mass refresh period for the S2-59 IAS (s; runtime-chosen [I]: fuel burn and pallet releases are slow).</summary>
        const float MassRefreshS = 1f;
        /// <summary>R8b F2: a latched target counts as lost once the HQ position is no longer accurate to this (m): the native
        /// ChooseHQTarget eligibility test IsTargetPositionAccurate(unit, 1000f) (CombatAI.cs:292), mirrored, not a tuning value.</summary>
        const float NativeTargetAccuracyM = 1000f;

        readonly HC77AIAgent agent;
        HC77PalletStrikeLogic.Settings settings;
        HC77PalletStrikeLogic.State st;
        readonly List<WeaponStation> pallets = new List<WeaponStation>(4);
        WeaponStation station;
        Unit target;
        float nextSearch, nextEjectionCheck, nextMass, massKg;
        readonly HashSet<int> bodies = new HashSet<int>();
        string lastRefusal;
        // S2-84 (R7)
        HC77SpeedLawState law;
        HC77StrikePhase prevPhase;
        float setupHoldMsl, lastHeadingErr;
        // S2-87 / S2-88 (R8)
        Unit runInTarget;
        readonly List<HC77RoundSpawn> noSpawns = null;
        // R8b F3: free-fall wind lead (flat offset target -> aim point; zero for other classes / no solution)
        Vector3 solutionLead;
        Unit lastTarget;

        internal HC77PalletStrikeState(HC77AIAgent agent)
        {
            this.agent = agent;
            stateDisplayName = "HC-77 pallet strike";
        }

        HC77AircraftController C => agent.Controller;
        public HC77StrikePhase Phase => st.Phase;
        public int Presses => st.Presses;
        public string LastRefusal => lastRefusal;
        /// <summary>R7 read-only telemetry (harness RF-H9): last decision inputs, EAS, target EAS, throttle and airbrake band.</summary>
        public HC77PalletStrikeLogic.Inputs LastInputs { get; private set; }
        public float LastEas { get; private set; }
        public float LastTargetEas { get; private set; }
        public float LastThrottle { get; private set; }
        public bool AirbrakeBand => law.Band;
        public float SetupHoldMsl => setupHoldMsl;
        /// <summary>R8 telemetry (RF2-P5): last Step reason and its time, time of the last guard sample, band edges, run-in, level
        /// approach, release solution, bank and the S2-87e damper flag.</summary>
        public string LastWhy { get; private set; }
        public float LastWhyT { get; private set; }
        public float LastRefusalT { get; private set; }
        public float BandOpenEas { get; private set; }
        public float BandCloseEas { get; private set; }
        public bool RunInCaptured => st.RunInCaptured;
        public Vector3 RunInPoint { get; private set; }
        public bool LevelApproach => st.Level;
        public float LevelMsl => st.LevelMsl;
        public bool FreeFall => LastInputs.FreeFall;
        public string SolutionWhy { get; private set; }
        public float SolutionLastReleaseAgl { get; private set; }
        public float LastBankDeg { get; private set; }
        public float ZoneOuterM { get; private set; }
        public bool OwnDamperActive { get; private set; }
        /// <summary>R8b telemetry: free-fall wind lead (flat offset target -> aim point, m) and the number of target re-seeds (a new
        /// latched target) since the state was entered.</summary>
        public Vector3 SolutionLead => solutionLead;
        public int TargetReseeds { get; private set; }

        internal static HC77PalletStrikeLogic.Settings SettingsFor(HC77AircraftController c)
        {
            var s = HC77PalletStrikeLogic.Settings.From(c?.Config, HC77ReleaseGuard.SettingsFor(c?.Config));
            foreach (var m in s.Missing)
                HC77Log.WarnOnce("ai:strike:missing:" + m, $"HC-77 pallet strike: config key '{m}' absent; dc-1.7 design value used (proposed dc-1.8 key).");
            foreach (var m in s.MissingR7)
                HC77Log.WarnOnce("ai:strike:missing:" + m, $"HC-77 pallet strike: config key '{m}' absent; built-in value used (dc-1.11 key, S2-84).");
            foreach (var m in s.MissingR8)
                HC77Log.WarnOnce("ai:strike:missing:" + m, $"HC-77 pallet strike: config key '{m}' absent; built-in value used (dc-1.12 key, S2-87 / S2-88).");
            return s;
        }

        /// <summary>Loaded pallet stations with ammo (router input and target search list).</summary>
        internal static void PalletStations(HC77AircraftController c, List<WeaponStation> result)
        {
            result.Clear();
            var stations = c?.Stations;
            var guard = HC77ReleaseGuard.SettingsFor(c?.Config);
            if (stations == null || guard == null) return;
            for (int set = 0; set < stations.SetCount; set++)
            {
                var mount = stations.GetLoadedMount(set);
                if (mount == null || HC77ReleaseGuardLogic.PalletFor(guard, mount.jsonKey) == null) continue;
                var ws = stations.GetStation(set);
                if (ws != null && ws.Ammo > 0 && !result.Contains(ws)) result.Add(ws);
            }
        }

        static readonly List<WeaponStation> probe = new List<WeaponStation>(4);

        internal static bool HasPallets(HC77AircraftController c)
        {
            PalletStations(c, probe);
            return probe.Count > 0;
        }

        // ---- PilotBaseState (guarded) ------------------------------------------------------------------------------------
        public override void EnterState(Pilot pilot)
        {
            try { Enter(pilot); }
            catch (Exception e) { HC77AI.OnStateFailure(agent, pilot, this, nameof(EnterState), e); }
        }

        public override void LeaveState()
        {
            try
            {
                var wm = aircraft != null ? aircraft.weaponManager : null;
                if (wm != null && wm.GetTargetList().Count > 0) wm.ClearTargetList();
            }
            catch (Exception e) { HC77Log.WarnOnce("ai:strike:leave", "pallet strike LeaveState cleanup failed: " + e.Message); }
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
            Initialize(pilot);
            settings = SettingsFor(C);
            st = default;
            law = default;
            prevPhase = HC77StrikePhase.Transit;
            float now = Time.timeSinceLevelLoad;
            pilot.flightInfo.HasTakenOff = true;
            aircraft.SetFlightAssist(enabled: true);
            if (aircraft.gearDeployed && aircraft.radarAlt > HC77Config.AI.GearUpMinRadarAlt) aircraft.SetGear(deployed: false);
            station = null; target = null; runInTarget = null; lastTarget = null; solutionLead = Vector3.zero; TargetReseeds = 0;
            nextSearch = now; nextEjectionCheck = now; nextMass = now; massKg = 0f;
            st.PhaseStart = now;
            LastWhy = null; LastWhyT = now; LastRefusalT = -1f; OwnDamperActive = false;
        }

        void Step(Pilot pilot)
        {
            if (aircraft == null) return;
            float now = Time.timeSinceLevelLoad;
            if (aircraft.disabled) { HC77AI.HandBack(agent, pilot, HandBackTarget.Parked, 0f, "aircraft disabled"); return; }
            if (!HC77Plugin.On(HC77AI.PalletStrikeAI)) { HC77AI.HandBack(agent, pilot, HandBackTarget.Combat, 0f, "PalletStrike switched off"); return; }
            if (now >= nextEjectionCheck)
            {
                nextEjectionCheck = now + HC77Config.AI.EjectionCheckInterval;
                if (HC77AIShared.EjectIfLost(aircraft)) return;
            }
            if (st.Phase != HC77StrikePhase.Setup && HC77AI.NearestInboundMissile(aircraft) != null)
            {
                HC77AI.HandBack(agent, pilot, HandBackTarget.Combat, HC77Config.AI.TransportAbortSuppressTime, "missile threat");
                return;
            }
            if (st.Phase != HC77StrikePhase.Setup && !fuelChecker.HasEnoughFuel())
            {
                HC77AI.HandBack(agent, pilot, HandBackTarget.Landing, 0f, "fuel");
                return;
            }
            if (now >= nextSearch && st.Phase != HC77StrikePhase.Setup) { nextSearch = now + SearchInterval; Search(); }
            if (target != null && target.disabled) { target = null; nextSearch = now; }

            var inputs = Gather(out Vector3 toTarget);
            bool press = HC77PalletStrikeLogic.Step(settings, ref st, inputs, now, out string why);
            LastInputs = inputs;
            lastHeadingErr = inputs.HeadingErrDeg;
            if (why != null && why != LastWhy) { LastWhy = why; LastWhyT = now; }
            if (st.Phase == HC77StrikePhase.Setup && prevPhase != HC77StrikePhase.Setup)
                setupHoldMsl = st.Level ? st.LevelMsl : aircraft.GlobalPosition().y;   // S2-84 MSL hold (R8: the level-approach height)
            if (st.Phase != prevPhase)
                HC77Log.Info($"AI {C.DisplayName}: pallet strike {prevPhase} -> {st.Phase} ({why ?? "-"}) EAS {LastEas:F1} fpa {inputs.FpaDeg:F1} " +
                    $"range {inputs.Range:F0} herr {inputs.HeadingErrDeg:F0}" + (inputs.FreeFall ? $" along {inputs.AlongMissM:F0} cross {inputs.CrossMissM:F0} throw {inputs.ThrowM:F0}" : ""));
            prevPhase = st.Phase;
            if (press) Press();
            if (st.Phase == HC77StrikePhase.Done)
            {
                // no target: suppress re-routing for the transport abort time so the router does not bounce native <-> strike every
                // 2 s tick while the HQ tracks nothing (the native combat state keeps searching meanwhile) [I]
                float suppress = why == "no target" ? HC77Config.AI.TransportAbortSuppressTime : 0f;
                HC77AI.HandBack(agent, pilot, HandBackTarget.Combat, suppress, "pallet strike: " + (why ?? "done"));
                return;
            }
            Fly(toTarget);
        }

        void Search()
        {
            PalletStations(C, pallets);
            if (pallets.Count == 0) { station = null; target = null; return; }
            var r = CombatAI.ChooseHQTarget(aircraft, 1f, pallets);         // CombatAI.cs:245
            Unit chosen = r.target;
            // R8b F2: latch the target for the pass; the HQ choice alternates between the units of one group as the nearer one
            // (score / range, CombatAI.cs:287) in every turn, which must not re-seed the run-in
            if (target != null && chosen != target)
            {
                var hq = aircraft.NetworkHQ;
                bool usable = !target.disabled && hq != null && hq.IsTargetPositionAccurate(target, NativeTargetAccuracyM);
                float apart = chosen != null ? HC77AI.Flat2(chosen.GlobalPosition() - target.GlobalPosition()) : float.PositiveInfinity;
                if (HC77PalletStrikeLogic.KeepLatchedTarget(settings, usable, chosen != null, apart)) chosen = target;
            }
            if (chosen != null && lastTarget != null && chosen != lastTarget) TargetReseeds++;
            if (chosen != null) lastTarget = chosen;
            target = chosen;
            if (target != runInTarget) { st.RunInSet = false; st.RunInCaptured = false; st.Level = false; }   // S2-87e: a new target starts a new run-in
            station = r.chosenWeaponStation != null ? r.chosenWeaponStation : pallets[0];
            stateDisplayName = target != null ? "Pallet strike" : "Pallet strike: no target";
        }

        HC77PalletStrikeLogic.Inputs Gather(out Vector3 toTarget)
        {
            toTarget = Vector3.zero;
            solutionLead = Vector3.zero;
            var i = new HC77PalletStrikeLogic.Inputs { HasTarget = target != null && station != null, Ammo = station != null ? station.Ammo : 0 };
            i.FpaDeg = C.SampleGuardInputs().FlightPathDeg;                    // S2-84 flight-path floor (the guard's fpa)
            var rd = HC77RapidDragon.For(aircraft);                          // frozen B1 API (R4-interfaces (c))
            if (station != null) i.Busy = (rd != null && rd.Busy) || station.SalvoInProgress || (station.Ammo > 0 && !station.Ready());
            if (!i.HasTarget) return i;
            toTarget = target.GlobalPosition() - aircraft.GlobalPosition();
            i.Range = new Vector3(toTarget.x, 0f, toTarget.z).magnitude;
            i.MaxRange = station.WeaponInfo != null ? station.WeaponInfo.targetRequirements.maxRange : 0f;
            Vector3 flatTo = HC77AI.Flat(toTarget);
            i.HeadingErrDeg = flatTo == Vector3.zero ? 0f : Vector3.Angle(HC77AI.TrackDirection(aircraft), flatTo);
            // S2-88: free-fall classes predict the impact centroid of the next pallet with the runtime's own model
            if (HC77RapidDragon.PressModel(aircraft, station, out var rdS, out var cls, out float row, out float wait, out float railY)
                && settings.Solution.IsFreeFall(cls.Class))
            {
                i.FreeFall = true;
                var tr = aircraft.transform;
                var pin = new HC77ReleasePredictInputs
                {
                    Velocity = aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero, Nose = tr.forward, Up = tr.up,
                    Wind = aircraft.GetWindVelocity(), Rho = aircraft.airDensity,
                    HeightAboveTarget = aircraft.GlobalPosition().y - target.GlobalPosition().y,
                    RowStation = row, DoorsWait = wait, RailY = railY,
                };
                var pr = HC77ReleaseSolutionLogic.Predict(rdS, cls, settings.Solution, pin, noSpawns);
                SolutionWhy = pr.Why;
                SolutionLastReleaseAgl = pr.Valid ? pr.LastReleaseHeight : float.NaN;
                if (pr.Valid)
                {
                    Vector3 track = HC77AI.TrackDirection(aircraft);
                    HC77ReleaseSolutionLogic.Miss(pr.Centroid, toTarget, track, out float along, out float cross);
                    i.SolutionValid = true; i.AlongMissM = along; i.CrossMissM = cross; i.ThrowM = HC77ReleaseSolutionLogic.Throw(pr.Centroid, track);
                    // R8b F3: lead the drift into the wind; the free-fall heading error is measured to the lead point
                    solutionLead = HC77ReleaseSolutionLogic.CrossLead(pr.Centroid, track);
                    Vector3 toAim = HC77AI.Flat(toTarget + solutionLead);
                    if (toAim != Vector3.zero) i.HeadingErrDeg = Vector3.Angle(track, toAim);
                }
            }
            if (st.Phase == HC77StrikePhase.Setup || HC77PalletStrikeLogic.InZone(settings, i))
            {
                i.GuardAllows = HC77ReleaseGuard.WouldAllow(aircraft, station, out lastRefusal);
                LastRefusalT = Time.timeSinceLevelLoad;
            }
            return i;
        }

        void Press()
        {
            var wm = aircraft.weaponManager;
            if (wm == null || station == null) return;
            if (wm.currentWeaponStation != station) wm.currentWeaponStation = station;
            if (wm.GetTargetList().Count > 0) wm.ClearTargetList();
            if (target != null) wm.AddTargetList(target);                   // one target -> LaunchMount (WeaponManager.cs:585)
            pilot.Fire();
            HC77Log.Verbose($"AI {C.DisplayName}: pallet press #{st.Presses} on {station.WeaponInfo?.weaponName} at {target?.unitName}.");
        }

        /// <summary>Aircraft mass (kg): the distinct part Rigidbodies (simple physics shares one body, AeroPart.cs:532-536; the HC-77
        /// MassFix keeps the root body = sum of the attached parts). 0 = unknown (TargetIas then uses the reference mass).</summary>
        float MassKg()
        {
            float now = Time.timeSinceLevelLoad;
            if (now < nextMass) return massKg;
            nextMass = now + MassRefreshS;
            float m = 0f;
            bodies.Clear();
            if (aircraft.partLookup != null)
                foreach (var p in aircraft.partLookup)
                    if (p != null && p.rb != null && bodies.Add(p.rb.GetInstanceID())) m += p.rb.mass;
            if (!(m > 0f) && aircraft.rb != null) m = aircraft.rb.mass;
            return massKg = m;
        }

        void Fly(Vector3 toTarget)
        {
            float agl = HC77PalletStrikeLogic.TargetAgl(settings, aircraft.GetAircraftParameters() != null ? aircraft.GetAircraftParameters().minimumRadarAlt : 0f);
            float mass = MassKg();
            float targetEas = HC77PalletStrikeLogic.TargetIas(settings, mass);
            float eas = C.SampleIas(out _, out _);
            // S2-84: the strike EAS speed law (throttle 0f exactly in the airbrake band; never the transport 0.20 floor)
            controlInputs.throttle = HC77SpeedLaw.Step(settings.SpeedLaw, ref law, eas, targetEas, mass, Time.fixedDeltaTime);
            controlInputs.brake = 0f;
            LastEas = eas; LastTargetEas = targetEas; LastThrottle = controlInputs.throttle;
            BandOpenEas = HC77SpeedLaw.OpenEas(settings.SpeedLaw, targetEas); BandCloseEas = HC77SpeedLaw.CloseEas(settings.SpeedLaw, targetEas);
            LastBankDeg = HC77AI.BankDeg(aircraft);
            GlobalPosition aim;
            bool followTerrain = true;
            float effort = HC77Config.AI.RunInEffort, bank = HC77Config.AI.RunInBankDeg;
            var li = LastInputs;
            float zoneOuter = HC77PalletStrikeLogic.ZoneOuter(settings, li);
            ZoneOuterM = zoneOuter;
            GlobalPosition here = aircraft.GlobalPosition();
            if (target == null)
                aim = here + HC77AI.TrackDirection(aircraft) * HC77Config.AI.HoldHeadingAimDistance;
            else if (st.Phase == HC77StrikePhase.Egress)
            {
                // S2-87d break-away: the track while a module is in the hold, then egress_break_deg off the target bearing
                var rd = HC77RapidDragon.For(aircraft);
                Vector3 dir = HC77PalletStrikeLogic.EgressDirection(settings, HC77AI.TrackDirection(aircraft), toTarget, rd != null && rd.AnyInHold);
                aim = here + dir * HC77Config.AI.HoldHeadingAimDistance;
            }
            else
            {
                GlobalPosition tgt = target.GlobalPosition();
                GlobalPosition tgtAim = tgt + solutionLead;                    // R8b F3: free-fall wind-lead point (= tgt otherwise)
                aim = tgtAim;
                // S2-87e run-in point (frozen attack direction per pass; sticky capture; R8b F2b: aligned outside the zone captures)
                if (!st.RunInSet || runInTarget != target)
                {
                    HC77PalletStrikeLogic.BeginRunIn(settings, ref st, toTarget, li.Range, li.HeadingErrDeg, zoneOuter);
                    runInTarget = target;
                }
                Vector3 off = HC77PalletStrikeLogic.RunInOffset(settings, st, zoneOuter);
                GlobalPosition p = tgt + off;
                RunInPoint = new Vector3(p.x, p.y, p.z);
                float distP = HC77AI.Flat2(p - here);
                if (!HC77PalletStrikeLogic.UpdateRunIn(settings, ref st, distP, li.Range, li.HeadingErrDeg, zoneOuter) && st.Phase == HC77StrikePhase.Transit)
                    aim = p;
                // S2-87c level approach near the zone: MSL hold at max(current MSL, target ground + profile AGL), no terrain following
                if (HC77PalletStrikeLogic.LevelApproach(settings, ref st, li.Range, zoneOuter, here.y, tgt.y + agl))
                {
                    aim = new GlobalPosition(aim.x, st.LevelMsl, aim.z);
                    followTerrain = false;
                }
                if (st.Phase == HC77StrikePhase.Setup)
                {
                    bank = settings.SetupBankDeg;
                    if (settings.SetupHoldMsl)
                    {
                        // MSL hold: AutoAim with followTerrain false steers in 3-D toward the destination (AutopilotPlane.cs:49-52),
                        // so aim at the target's horizontal position at the captured altitude (no descent)
                        aim = new GlobalPosition(tgtAim.x, st.Level ? st.LevelMsl : setupHoldMsl, tgtAim.z);
                        followTerrain = false;
                    }
                }
            }
            aircraft.autopilot.AutoAim(aim, aimVelocity: true, ignoreCollisions: false, runwayAlign: false, effort, bank,
                followTerrain, HC77AI.CompensatedAltitudeHold(aircraft, agl), Vector3.zero);
            // S2-84 yaw damper after AutoAim (FilterInputs ran inside AutoAim, AutopilotPlane.cs:122; the surfaces read controlInputs);
            // S2-87e: only wings level with the heading error <= yaw_damper_heading_max_deg (never against a coordinated turn)
            OwnDamperActive = target != null && HC77PalletStrikeLogic.DamperActive(settings, st.Phase, lastHeadingErr, LastBankDeg);
            if (OwnDamperActive)
                controlInputs.yaw = HC77PalletStrikeLogic.YawDamp(settings, controlInputs.yaw, HC77AI.YawRate(aircraft), eas);
        }
    }
}
