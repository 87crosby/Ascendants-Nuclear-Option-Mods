// CI109Config: every tunable of the CI-109 runtime, with its derivation and the design source it comes from.
// Design numbers are NOT copied here: they forward the generated CI109Names constants (tools/make_names.py from Design/design.json and
// Design/perf/perf_targets.json); tools/sync_check.py fails when a forwarded constant gets its own literal. "Runtime-chosen" values have
// no design entry (derivation in the comment). Feature switches (on/off) are BepInEx config entries (CI109Plugin and the features'
// own BindSwitch calls); numeric tunables are compile-time constants here so that a shipped DLL always behaves as the design says.
// Build round b1 (2026-11-24): the forked dormant Reverse / Feather classes and the PB-264 MFD constants were removed; new sections
// Supercharger (L10), GroundPitchClamp (D25), LoadoutGuard (L4 user ruling) and MassCenters (D9).
using UnityEngine;

namespace CI109Runtime
{
    public static partial class CI109Config
    {
        // ======================================================================================================
        // Identity
        // ======================================================================================================
        public const string PluginGuid = "ci109.runtime";
        public const string PluginName = "CI109.Runtime";
        public const string PluginVersion = "0.2.1";            // runtime release (not in design.json); b2: 0.1.1 (L55); b3: 0.1.2 (L64/L65); b4: 0.1.3 (L70/L71); b5: 0.1.4 (L79/L80); 0.2.0: 0.1.5 (L85/L89); 0.1.10: 0.1.6 (L91 exhaust flames); 0.1.11: 0.1.7 (L92 functional cockpit dials); 0.1.12: 0.2.0 (L93 muted exhaust flames + spawn-menu preview guard)
        public const string HarmonyId = "ci109.runtime";
        public const string DefinitionKey = CI109Names.DefinitionKey;
        public const string BlueprinterGuid = "com.nikkorap.blueprinter"; // skill runtime-companion.md "Plugin shape"

        // ======================================================================================================
        // Supercharger (L10; PERF.md section 7; perf_targets.json supercharger)
        // ======================================================================================================
        // Postfix on TurbineEngine.Update (TurbineEngine.cs:267-339). Native line :287-288 recompute currentPower from scratch every
        // Update (rpm/maxRPM x maxPower x throttle x airDensity/1.225), so one multiplication per Update never compounds; the IR
        // intensity (:298) is computed before the postfix and stays native. Law: P = native x max(1, min(1, sigma/sigmaCrit)/sigma).
        public static class Supercharger
        {
            /// <summary>Critical density ratio: full rated power down to this sigma (5.7 km), the native sigma law (scaled) above.</summary>
            public const float SigmaCrit = CI109Names.SuperchargerSigmaCrit;
            /// <summary>Sea-level density used by the native line :288.</summary>
            public const float SeaLevelDensity = 1.225f;
            /// <summary>Native run gate (TurbineEngine.cs:273): the engine runs only above this air density.</summary>
            public const float MinAirDensity = 0.2f;
        }

        // ======================================================================================================
        // Ground pitch clamp (D25; design.json gear.propClearance.runtimeGroundPitchClamp)
        // ======================================================================================================
        // Mirrors ControlsFilter.cs:261-264 (nose-gear-only native clamp: targetPitchAngVel <= current nose-down rate) for a
        // taildragger: while the mains have weight on wheel and the tailwheel has none, the pitch input may not drive the attitude
        // below MinAttitudeDeg. Sign: the native FBW loop (ControlsFilter.cs:266-273) raises inputs.pitch to raise localAngularVelocity.x,
        // and Unity +x angular velocity is nose-down, so a positive pitch input is nose-down.
        public static class GroundPitchClamp
        {
            public const float MinAttitudeDeg = CI109Names.GroundPitchMinDeg;
            /// <summary>Weight-on-wheel threshold as a fraction of travel (the native nose-gear test uses 0.05, ControlsFilter.cs:261).</summary>
            public const float WeightOnWheelFraction = 0.05f;
            /// <summary>Allowed nose-down input per degree of attitude margin above the floor. Runtime-chosen: full authority 4 deg above.</summary>
            public const float GainPerDeg = 0.25f;
            /// <summary>Look-ahead on the nose-down pitch rate (s): the margin shrinks by rate x lookahead. Runtime-chosen (~2 pitch-loop periods).</summary>
            public const float LookaheadSeconds = 0.4f;
        }

        // ======================================================================================================
        // Root inertia tensor (L55; design.json 1.4 mass.rootInertiaTensor; CI109RootInertia.cs)
        // ======================================================================================================
        // Postfix Aircraft.SetComplexPhysics (after the native ResetCenterOfMass, Aircraft.cs:1359) and UnitPart.ModifyMass on the root
        // body (UnitPart.cs:273 writes rb.mass), plus a per-step backstop while locally simulated in complex physics; SetSimplePhysics
        // (Aircraft.cs:1374 ResetInertiaTensor) is left native (merged body). Values forward the generated CI109Names constants.
        public static class RootInertia
        {
            public const bool Explicit = CI109Names.RootInertiaExplicit;
            public const float Pitch = CI109Names.RootInertiaPitch;
            public const float Yaw = CI109Names.RootInertiaYaw;
            public const float Roll = CI109Names.RootInertiaRoll;
            public const float RotX = CI109Names.RootInertiaRotX;
            public const float RotY = CI109Names.RootInertiaRotY;
            public const float RotZ = CI109Names.RootInertiaRotZ;
            public const float RotW = CI109Names.RootInertiaRotW;
            /// <summary>Relative per-axis mismatch that counts as "changed" (a write and a counted re-apply). Runtime-chosen: 1e-4 is far
            /// above float round-off of a stored value and far below any physical change (fuel rescale 1 kg of 396 kg = 2.5e-3).</summary>
            public const float RelTol = 1e-4f;
            /// <summary>Rotation mismatch (deg) that counts as changed. Runtime-chosen.</summary>
            public const float RotTolDeg = 0.01f;
            /// <summary>Second log line of the applied tensor, this long after the first apply (L55 / L58: "after 60 s").</summary>
            public const float SecondLogDelay = 60f;
            /// <summary>Per-step backstop: compare the root tensor with the design every N FixedUpdates (1 = every step). Runtime-chosen.</summary>
            public const int BackstopEverySteps = 1;
        }

        // ======================================================================================================
        // AI loadout guard (L4 user ruling 2026-11-24 "Native pod, no laser")
        // ======================================================================================================
        public static class LoadoutGuard
        {
            /// <summary>The wing set index (rockets / bombs; weapons.hardpointSets).</summary>
            public const int WingSet = CI109Names.WingSet;
        }

        // ======================================================================================================
        // Air-spawn prop preset (L65; design.json 1.5 propulsion.spawnPreset + propulsion.ConstantSpeedProp.PropPitch)
        // ======================================================================================================
        // On the first AutoPropPitch after an air spawn: RPM = RpmRatio x rpmLimit (governed), blade angle = atan2(vAx, 0.75 R omegaGov)
        // + AoaOffsetDeg (L65; omegaGov = RpmRatio x rpmLimit x 2 pi / 60, R = the live mean PropBlade.GetCurrentLength, else LiftRadius),
        // PropPitch = clamp(blade angle + BladeAngleOffsetDeg, bladeMinPitch, bladeMaxPitch) (L65 convention: offset 0, blade angle = PropPitch),
        // Transmission.throttlePosition = clamp01(throttle x nominalPower / maxPower), throttleSmoothingVel = 0.
        // Design without the law (<= 1.4, SpeedLaw false): the legacy fixed PropPitch = SerializedPitchDeg (35, the 0.1.1 behaviour).
        public static class SpawnPreset
        {
            public const bool SpeedLaw = CI109Names.PropSpawnLawPresent;
            public const float SerializedPitchDeg = CI109Names.PropPitchSerialized;
            /// <summary>Blade angle = PropPitch - this (design ConstantSpeedProp.bladeAngleOffset_deg; L65: 0).</summary>
            public const float BladeAngleOffsetDeg = CI109Names.PropBladeAngleOffsetDeg;
            public const float AoaOffsetDeg = CI109Names.PropSpawnAoaOffsetDeg;
            public const float RpmRatio = CI109Names.PropSpawnRpmRatio;
            public const float LiftRadius = CI109Names.PropLiftRadius;
            public const int ApplyFrames = 1;                      // AutoPropPitch calls that receive the preset (runtime-chosen)
            /// <summary>Blade tip radius fallback (hubRadius + bladeLength).</summary>
            public const float PropDiscRadius = CI109Names.PropTipRadius;
            /// <summary>Live mean blade length vs LiftRadius mismatch that is logged once (bundle / design disagree). Runtime-chosen.</summary>
            public const float LiftRadiusWarnRel = 0.01f;
        }

        // ======================================================================================================
        // FBW spawn trim (L65; design.json 1.5 flightControls.spawnTrim.pitchAdjuster; ControlsFilter.FlyByWire.pitchAdjuster)
        // ======================================================================================================
        // Air spawn only, once per aircraft, from Unit.onInitialize (after WeaponManager_OnInitialize has spawned the loadout; before the
        // first FixedUpdate, so the first FBW Filter starts from the trim): pitchAdjuster = SpawnTrim(ammo state, TAS x sqrt(rho / RhoRef)),
        // the design table interpolated linearly in speed (clamped at the ends) and clamped to the native [-1, 1] (ControlsFilter.cs:272).
        // "ammo" = any weapon station of a gun set (CI109Names.GunSets) holds ammo; otherwise "noAmmo".
        public static class SpawnTrim
        {
            public const bool Present = CI109Names.SpawnTrimPresent;
            /// <summary>Table speeds are true airspeed at this density: look up TAS x sqrt(rho / RhoRef) (design spawnTrim.speedBasis); 0 = none.</summary>
            public const float RhoRef = CI109Names.SpawnTrimRhoRef;
            public static readonly float[] NoAmmoSpeed = CI109Names.SpawnTrimNoAmmoSpeed;
            public static readonly float[] NoAmmoValue = CI109Names.SpawnTrimNoAmmoValue;
            public static readonly float[] AmmoSpeed = CI109Names.SpawnTrimAmmoSpeed;
            public static readonly float[] AmmoValue = CI109Names.SpawnTrimAmmoValue;
        }

        // ======================================================================================================
        // Prop force point (L64; design.json 1.5 runtime.components.PropForcePoint; CI109PropForcePoint.cs)
        // ======================================================================================================
        // Harmony postfix on ConstantSpeedProp.FixedUpdate (ConstantSpeedProp.cs:698-763): in complex physics, for the CI-109 prop that is
        // operable and attached, the in-plane part Fn of this step's blade force (forceAndTorque.force minus the native imbalance force of a
        // struck prop) is taken off the spinner body (AddForce(-Fn)) and put on the root body at the aircraft centre of mass
        // (AddForceAtPosition(Fn, CoM)). Net force, axial thrust (line and value), blade / engine torques and damage stay native.
        public static class PropForcePoint
        {
            /// <summary>Default of [Features] PropForcePoint (design runtime.components.PropForcePoint.enabled).</summary>
            public const bool DefaultOn = CI109Names.PropForcePointEnabled;
        }

        // ======================================================================================================
        // AI take-off assist (L70; design.json 1.6 runtime.components.AiTakeoffAssist; CI109AiTakeoffAssist.cs)
        // ======================================================================================================
        // Aircraft.FilterInputs postfix (after the native FBW, ControlsFilter.cs:954-973) for a LocalSim CI-109 whose pilot is AI and whose
        // current pilot state is AIPilotTakeoffState: roll = native + w x (clamp(-RollGainPerDeg x bank - RateGainPerDegS x p, -1, 1) - native),
        // w = max(Fade(radarAlt; FadeRadarAlt), Fade(IAS; FadeIas)) with each fade 0 at or above its gate limit (MaxRadarAlt / MaxIas). Pitch,
        // yaw and throttle are never written by the assist. The power schedule (own switch, default off) caps only the throttle input.
        public static class AiTakeoffAssist
        {
            public const bool InDesign = CI109Names.AiTakeoffAssistInDesign;
            /// <summary>Default of [Features] AiTakeoffAssist (design runtime.components.AiTakeoffAssist.enabled).</summary>
            public const bool AssistDefaultOn = CI109Names.AiTakeoffAssistEnabled;
            public const float RollGainPerDeg = CI109Names.AiTakeoffAssistRollGainPerDeg;
            public const float RateGainPerDegS = CI109Names.AiTakeoffAssistRateGainPerDegS;
            public const float MaxRadarAlt = CI109Names.AiTakeoffAssistMaxRadarAlt;
            public const float FadeRadarAltStart = CI109Names.AiTakeoffAssistFadeRadarAltStart;
            public const float FadeRadarAltEnd = CI109Names.AiTakeoffAssistFadeRadarAltEnd;
            public const float MaxIas = CI109Names.AiTakeoffAssistMaxIas;
            public const float FadeIasStart = CI109Names.AiTakeoffAssistFadeIasStart;
            public const float FadeIasEnd = CI109Names.AiTakeoffAssistFadeIasEnd;
            /// <summary>Default of [Features] AiTakeoffPowerSchedule (design powerSchedule.enabled; L70: false = config-only fallback).</summary>
            public const bool PowerScheduleDefaultOn = CI109Names.AiTakeoffPowerScheduleEnabled;
            public const float ShaftPowerCapW = CI109Names.AiTakeoffPowerScheduleShaftPowerCapW;
            public const float CapToIas = CI109Names.AiTakeoffPowerScheduleCapToIas;
            public const float FullAtIas = CI109Names.AiTakeoffPowerScheduleFullAtIas;
            /// <summary>The episode summary is logged when the gate has stayed closed this long without a FilterInputs call (s; covers a take-off
            /// state that stops steering, e.g. no runway usage, AIPilotTakeoffState.cs:123-126). Runtime-chosen: 15 steps at 60 Hz.</summary>
            public const float SilentEndSeconds = 0.25f;
        }

        // ======================================================================================================
        // Prop torque trim (L79; design.json 1.7 runtime.components.PropTorqueTrim; CI109PropTorqueTrim.cs)
        // ======================================================================================================
        // Per physics step (the ConstantSpeedProp.FixedUpdate postfix shared with the L64 force point): the native blade torque T
        // (forceAndTorque.torque, the vector the native AddTorque applies to the spinner) scaled by min(1, cap / |T|), cap = spinner I_ax x
        // maxAngularVelocity / fixedDeltaTime read from the spinner Rigidbody that step (L71 vector cap); Tz / Ty = its aircraft forward / up
        // components; qbar = 0.5 rho |rb.velocity - wind|^2; raw roll = clamp(Tz / (RollPowerM3 qbar), +-RollClamp), raw yaw =
        // clamp(-Ty / (YawPowerM3 qbar), +-YawClamp); both through a first-order low-pass (LowPassS, seeded with the first sample); term = w x
        // filtered, w = handover weight per HandoverMode (slewed when the design gives a slew). Skips (design scope): switch off / not local /
        // merged reset; an inoperable or detached prop or a non-finite value decays the filtered term to 0 over the low-pass.
        // Aircraft.FilterInputs postfix at Priority.HigherThanNormal (after the native FBW, BEFORE the L70 assist and the D25 clamp, which run
        // at Normal): roll = clamp(roll + weight x roll term, -1, 1), yaw likewise. Player and AI. Pitch and throttle never written.
        public static class PropTorqueTrim
        {
            public const bool InDesign = CI109Names.PropTorqueTrimInDesign;
            /// <summary>Default of [Features] PropTorqueTrim (design runtime.components.PropTorqueTrim.enabled).</summary>
            public const bool DefaultOn = CI109Names.PropTorqueTrimEnabled;
            public const float RollPowerM3 = CI109Names.PropTorqueTrimRollPowerM3;
            public const float YawPowerM3 = CI109Names.PropTorqueTrimYawPowerM3;
            public const float RollClamp = CI109Names.PropTorqueTrimRollClamp;
            public const float YawClamp = CI109Names.PropTorqueTrimYawClamp;
            public const float LowPassS = CI109Names.PropTorqueTrimLowPassS;
            public const int HandoverMode = CI109Names.PropTorqueTrimHandoverModeId;
            public const float HandoverIasStart = CI109Names.PropTorqueTrimHandoverIasStart;
            public const float HandoverIasEnd = CI109Names.PropTorqueTrimHandoverIasEnd;
            public const float HandoverRadarAltStart = CI109Names.PropTorqueTrimHandoverRadarAltStart;
            public const float HandoverRadarAltEnd = CI109Names.PropTorqueTrimHandoverRadarAltEnd;
            public const float HandoverSlewPerS = CI109Names.PropTorqueTrimHandoverSlewPerS;
            /// <summary>fix-b5 B1 (D71): the yaw term's own handover (design handover.yaw): off while the tailwheel carries load, because the yaw
            /// input also steers the tailwheel (LandingGear.cs:720) and brakes the right main (:551-553). Same law ids / ramp / slew as the roll
            /// handover; without handover.yaw the generator gives the roll values (the 8b64c65e law).</summary>
            public const int HandoverYawMode = CI109Names.PropTorqueTrimHandoverYawModeId;
            public const float HandoverYawIasStart = CI109Names.PropTorqueTrimHandoverYawIasStart;
            public const float HandoverYawIasEnd = CI109Names.PropTorqueTrimHandoverYawIasEnd;
            public const float HandoverYawRadarAltStart = CI109Names.PropTorqueTrimHandoverYawRadarAltStart;
            public const float HandoverYawRadarAltEnd = CI109Names.PropTorqueTrimHandoverYawRadarAltEnd;
            public const float HandoverYawSlewPerS = CI109Names.PropTorqueTrimHandoverYawSlewPerS;
            /// <summary>L85 / L89: WeightOnWheel threshold (LandingGear.cs:455-458) across all landing gear legs that gates the yaw term off
            /// whenever any wheel touches the runway (prevents right-rudder kick on both 3-point touchdown and high-speed main-wheel braking roll-out
            /// where braking unloads the tailwheel while mains carry ~6-16 mm compression).</summary>
            public const float TailWheelWeightOnWheelFraction = 0.002f;
            /// <summary>Floor on qbar (Pa) in the two divisions. Runtime-chosen = the b5 roll lane model (fixes.py max(qbar, 1)); at that qbar
            /// both terms sit on their clamps and the handover weight is 0 below the speed gate.</summary>
            public const float MinQbarPa = 1f;
            /// <summary>The FilterInputs postfix applies nothing when the last physics-step capture is older than this (s): a prop whose
            /// FixedUpdate stopped (destroyed / disabled part) cannot leave a stale term. Runtime-chosen: 15 steps at 60 Hz.</summary>
            public const float StaleSeconds = 0.25f;
            /// <summary>The summary line is logged this long after the first application (s), or earlier at teardown / switch off.</summary>
            public const float SummaryDelay = 60f;
        }

        // ======================================================================================================
        // Physics read-back (L71 record; CI109PhysicsReadback.cs)
        // ======================================================================================================
        // One log line per locally simulated CI-109, ReadbackDelaySteps physics steps after the first complex-physics step (after the L55
        // tensor write): root and spinner Rigidbody mass, inertiaTensor, inertiaTensorRotation, maxAngularVelocity, Time.fixedDeltaTime and the
        // spinner prop-axis torque cap I_ax x maxAngularVelocity / fixedDeltaTime (L71: about 7.5-8.0 kN m against P / omega up to 12 kN m).
        public static class PhysicsReadback
        {
            /// <summary>Physics steps after the first Local step before the read-back (runtime-chosen: 2, after the spawn preset frame).</summary>
            public const int ReadbackDelaySteps = 2;
        }

        // ======================================================================================================
        // Contact exclusion / ejection clearance   design.json runtime.components.CI109ContactExclusion / CI109HatchEjectClearance
        // ======================================================================================================
        public static class Contacts
        {
            /// <summary>"re-applied every 2 s (Tu-160 runtime pattern)": here a census of the own collider set every 2 s; a full
            /// rebuild only when it changed (incremental), plus the lifecycle triggers.</summary>
            public const float CensusInterval = 2f;
            /// <summary>Pair pruning margin: own hulls whose bounds are within 0.1 m are paired (design.json runtime.components.
            /// CI109ContactExclusion.rule "within 0.1 m (PhysX contact offset margin)"; was 0.5 = the AeroPart.CheckAttachment drift).</summary>
            public const float PruneMargin = 0.1f;
            /// <summary>Release margin for detached parts: PhysX default contact offset 0.01 m (skill runtime-companion.md).</summary>
            public const float ReleaseMargin = 0.01f;
            /// <summary>Tracked pairs re-asserted per FixedUpdate (CI109ContactExclusion.rule "bounded 256-pair round-robin backstop";
            /// was 64; ~0.1 us per GetIgnoreCollision, skill runtime-companion.md MiG-31BM measurement = ~26 us per step).</summary>
            public const int BackstopPairsPerStep = 256;
            /// <summary>Detached-pair release checks per FixedUpdate.</summary>
            public const int ReleaseChecksPerStep = 32;
            /// <summary>Seconds a jettisoned door/canopy keeps being cleared against the airframe (native Canopy enables its
            /// ejection collider one FixedUpdate after Eject; fireTime is a fraction of a second). Runtime-chosen.</summary>
            public const float CanopyClearanceWindow = 3f;
            /// <summary>The full door x airframe pass runs when the ejection collider becomes active, at the latest this long after
            /// Eject (native enables it after one FixedUpdate; 0.1 s = 5 steps at 50 Hz covers a late UniTask continuation).
            /// Afterwards only BackstopPairsPerStep door pairs are re-asserted per step. Runtime-chosen.</summary>
            public const float CanopyArmMaxDelay = 0.1f;
            /// <summary>In-flight bail-out only (ground bail-outs stay native, skill runtime-companion.md "Ejection clearance").</summary>
            public const float BailOutMinRadarAlt = 2f;
            /// <summary>Seconds a bailed-out crew member keeps being cleared against the own hulls (design.json runtime.components.
            /// CI109HatchEjectClearance: "PilotDismounted colliders against own hulls for 3 s after an in-flight bail-out").</summary>
            public const float BailOutClearanceWindow = 3f;
        }

        // ======================================================================================================
        // Full-power exhaust flames (L91; visual only; CI109ExhaustFlames.cs)
        // ======================================================================================================
        // Stochastic fire tongues, glowing sparks and warm cowl side flicker emerging from the 12 individual exhaust ejector stubs
        // (Exhaust_L1..L6 / Exhaust_R1..R6 on CI109_engine_bay, Source/Art/mod_fuselage.py) strictly when the engine is running at
        // full power. Purely visual (read-only on TurbineEngine / Aircraft / UnitPart; zero physics, thrust, fuel or IR changes).
        public static class ExhaustFlames
        {
            public const int PortsPerSide = 6;
            public const int TotalPorts = 12;
            // Exact stub mouth centres in CI109_engine_bay local space (CI-109.meshes.json Exhaust_L1..6 / R1..6 minus engine_bay origin [0, 0.3158, 0.475]).
            // Slight +6 mm outboard bias (still inside bore [0.460, 0.526]) lets each plume lick outboard past the stub behind it.
            public const float PortXAbs = 0.499f;
            public const float PortY = -0.0158f;
            public const float PortZFirst = 1.070f;
            public const float PortZPitch = 0.175f;
            // Gas jet direction in engine_bay local space: aft + ~14.8 deg outboard (clears the next stub's outer shoulder & wing root fillet) and ~0.5 deg down (clears glare shield).
            public const float DirXOutboard = 0.255f;
            public const float DirYDown = -0.008f;
            public const float DirZAft = -0.967f;
            /// <summary>Root inset inside the dark exhaust stub bore along -dir (m).</summary>
            public const float BoreInsetM = 0.010f;
            /// <summary>Full-power throttle ramp start and full threshold (0..1): off below Start, full stochastic rate at Full.</summary>
            public const float ThrottleStart = 0.92f;
            public const float ThrottleFull = 0.99f;
            /// <summary>Minimum TurbineEngine.startedAmount and RPMRatio required for combustion flames.</summary>
            public const float MinStartedAmount = 0.50f;
            public const float MinRpmRatio = 0.75f;
            /// <summary>Maximum camera distance (m) for flame renderers, spark emission and warm cowl point lights.</summary>
            public const float MaxRenderDistanceM = 350f;
            public const float MaxSparkDistanceM = 120f;
            public const float MaxLightDistanceM = 90f;
            /// <summary>L93 muted day vs night HDR emission multiplier (understated natural exhaust licks without neon yellow or bloom blowout).</summary>
            public const float DayBrightness = 0.62f;
            public const float NightScale = 0.55f;
        }

        // ======================================================================================================
        // Spawn-menu preview ground-drop guard (L93; AircraftSelectionMenu only; CI109PreviewGuard.cs)
        // ======================================================================================================
        // Strictly active in CI109SimMode.Preview while CameraStateManager.cameraMode == CameraMode.selection (zero effect on
        // Local/Remote flight, hangar spawn, takeoff, landing or Encyclopedia). Prevents CI-109's short-travel tailwheel castPoint
        // from starting underground, breaking on slopes/carriers/hitches, or sinking on unpaved airfield floors.
        public static class PreviewGuard
        {
            public const float ProbeAboveM = 3.0f;
            public const float ProbeLengthM = 14.0f;
            public const float WheelSafetyAboveM = 2.5f;
            public const float WheelSafetyLengthM = 6.0f;
            public const float MaxSlopeDeg = 20f;
            /// <summary>Target castPoint headroom fraction of suspensionTravel at spawn (0.80 -> ~12 cm tail / ~16 cm main clearance).</summary>
            public const float TargetClearanceFrac = 0.80f;
            public const float MinSpawnLiftM = 0.050f;
            public const float MaxSpawnLiftM = 0.80f;
            /// <summary>Vertical drop below parked spawnOffset.y (m) that triggers a rigid-group floor rescue.</summary>
            public const float FloorRescueDropM = 0.16f;
            public const float FloorRescueClearanceM = 0.045f;
            public const float MaxTiltErrDeg = 22f;
            public const float SafetySpringCapFactor = 1.6f;
        }

        // ======================================================================================================
        // Functional cockpit dials & indicators (L92; visual only; CI109CockpitDials.cs)
        // ======================================================================================================
        // Exact dial centres, radii, panel basis and instrument-atlas swatch UVs in CI109_cockpit local space
        // (Source/Art/mod_cockpit.py + Source/Art/tex/ci109_interior_textures.py minus CI109_cockpit origin [0, 0.1552, -1.3518]).
        public static class CockpitDials
        {
            // Main instrument panel basis (tilted back 11.31 deg; PN faces pilot, EUP is 12 o'clock up, EX = +X starboard right).
            public static readonly Vector3 PanelNormal = new Vector3(0f, 0.196116f, -0.980581f);
            public static readonly Vector3 PanelUp = new Vector3(0f, 0.980581f, 0.196116f);

            // 6 main panel dial face centres (CI109_cockpit local space) and face radii (m).
            public static readonly Vector3 PosAsi = new Vector3(-0.217f, 0.850683f, 0.688387f);
            public static readonly Vector3 PosAlt = new Vector3( 0.217f, 0.850683f, 0.688387f);
            public static readonly Vector3 PosRpm = new Vector3(-0.090f, 0.715683f, 0.661387f);
            public static readonly Vector3 PosEng = new Vector3( 0.090f, 0.715683f, 0.661387f);
            public static readonly Vector3 PosOil = new Vector3(-0.250f, 0.718255f, 0.661902f);
            public static readonly Vector3 PosClk = new Vector3( 0.250f, 0.718255f, 0.661902f);
            public const float RadiusAsi = 0.036f;
            public const float RadiusAlt = 0.036f;
            public const float RadiusRpm = 0.032f;
            public const float RadiusEng = 0.032f;
            public const float RadiusOil = 0.022f;
            public const float RadiusClk = 0.022f;

            // Starboard console O2 dial face centre (normal = +Y, up = +Z) & FLOW blinker window.
            public static readonly Vector3 PosO2 = new Vector3(0.372f, 0.5298f, 0.2868f);
            public const float RadiusO2 = 0.020f;
            public static readonly Vector3 PosO2Flow = new Vector3(0.372f, 0.5305f, 0.2338f);
            public const float O2FlowW = 0.026f;
            public const float O2FlowH = 0.009f;

            // 2x2 starboard advisory annunciators (GEAR, FLAP, FUEL, WARN) proud of panel face by 0.25 mm.
            public static readonly Vector3 PosAnnunGear = new Vector3(0.2075f, 0.647977f, 0.642339f);
            public static readonly Vector3 PosAnnunFlap = new Vector3(0.2485f, 0.647977f, 0.642339f);
            public static readonly Vector3 PosAnnunFuel = new Vector3(0.2075f, 0.634739f, 0.639692f);
            public static readonly Vector3 PosAnnunWarn = new Vector3(0.2485f, 0.634739f, 0.639692f);
            public const float AnnunW = 0.0374f;
            public const float AnnunH = 0.0103f;

            // Left windscreen AoA Indexer Chevron Pod face (proud by 0.3 mm).
            public static readonly Vector3 PosAoaPod = new Vector3(-0.111554f, 1.065899f, 0.654677f);
            public static readonly Vector3 AoaNormal = new Vector3(0.197261f, -0.072675f, -0.977654f);
            public static readonly Vector3 AoaUp = new Vector3(0.014374f, 0.997356f, -0.071239f);
            public const float AoaW = 0.0155f;
            public const float AoaH = 0.0460f;

            // Overhead standby magnetic ("whiskey") compass window (proud of white card, facing -Z toward pilot).
            public static readonly Vector3 PosCompass = new Vector3(0.0f, 1.1508f, 0.53485f);
            public const float CompassW = 0.024f;
            public const float CompassH = 0.010f;

            // Needle depth offsets above dial face (matching mod_cockpit.py so needles rotate cleanly beneath the 3D central hub cap).
            public const float NeedlePrimaryOffsetM = 0.0012f;
            public const float NeedleSecondaryOffsetM = 0.0020f;

            // Instrument atlas UV swatch bounds for static needle stripping and native backlit needle texturing.
            public const float SwatchNeedleU0 = 0.09375f;
            public const float SwatchNeedleU1 = 0.12500f;
            public const float SwatchNeedleY0 = 0.12500f;
            public const float SwatchNeedleY1 = 0.15625f;
            public const float SwatchNeedleV0 = 0.03125f;
            public const float SwatchNeedleV1 = 0.06250f;

            // Scale calibrations (exact match to Source/Art/tex/ci109_interior_textures.py DIAL table).
            public const float AsiMaxKmh = 800f;
            public const float RpmMaxDisplay = 2800f;
            public const float RpmGovernedPeak = 2720f;
            public const float BoostMinAta = 0.6f;
            public const float BoostMaxAta = 1.8f;
            public const float TempMaxC = 100f;
            public const float OilMaxBar = 10f;
            public const float O2MaxBar = 150f;
            public const float RudderPedalMaxDeg = 14f;
        }

    }
}
