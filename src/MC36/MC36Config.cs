// MC36Config: every tunable of the MC-36 runtime, with its derivation and the design.json path it comes from.
// Contract: Design/design.json schema.version "2.0" (design round 4, 2026-11-14: airframe x 1.12, section 5.00 x 5.50 m, no stowed
// shapes; generated "inputs-sha256:b1786dfe7969fbee"; 0.8.1 design (apply080.py, revision_080) SHA-256 26a66c51...e3e4, which follows
// 0.8.0 SHA-256 8b9cdb9a...b231, 0.7.0 SHA-256 cd4beee6...1831 and 0.6.1 SHA-256 7b8ab562...6587; runtime values unchanged, confirmed by the user on 2026-11-13).
// Runtime 0.8.1: contract parts081.json sha256 23e49c01...7147 (117 parts, 115 PartJoints, 7 tanks; heavy-transport cannon durability
// pass: root integrity -1e6 + 5-tier armorProperties + avgExt-compensated blastTolerance + 45 kN new-panel joint floor); MC36SkinCull
// switches all open-variant materials on a damaged aircraft two-sided (fixing see-through adjacent forward fuselage/sponson panels).
// 2026-11-27 user ruling Q2 "40 as runtime default": SolverIterations.Default 32 -> 40 under [Physics] Solver, fallback 48 unchanged.
// Re-sync values here (one place) when the design changes; Check: Source/Runtime/tools/sync_check.py.
using UnityEngine;

namespace MC36Runtime
{
    // partial: the cockpit UI module keeps its layout/refresh tunables in UI/MC36Config.HudUi.cs (same class, one config).
    public static partial class MC36Config
    {
        // ======================================================================================================
        // Identity                                                                       design.json identity / runtime.assembly
        // ======================================================================================================
        public const string PluginGuid = "mc36.runtime";        // runtime.assembly.BepInPlugin.GUID
        public const string PluginName = "MC36.Runtime";        // assembly name (runtime.assembly.name)
        public const string PluginVersion = "0.9.3";            // runtime release (not in design.json); printed at load for the per-run check
        public const string HarmonyId = "mc36.runtime";         // runtime.assembly.harmony_id
        public const string DefinitionKey = MC36Names.DefinitionKey; // runtime.assembly.gate: UnitDefinition.jsonKey == "MC36"
        public const string BlueprinterGuid = "com.nikkorap.blueprinter"; // skill runtime-companion.md "Plugin shape"
        /// <summary>Harmony id of the MC-260 (Aryx) addon; its global AIPilotCombatModes.EnterState postfix must run before ours
        /// (audit/mc260-code.md section 1, P1; design.json runtime.harmony_patches[0].attributes).</summary>
        public const string ForeignCargoHarmonyId = "com.aryx.cargo1";
        /// <summary>XL-Hangar 1.0.0 BepInPlugin GUID = Harmony id (XL-Hangar plugin/HeavyHangar/Plugin.cs:15,43). Runtime-chosen (not in
        /// design.json): the stock-hangar guard orders its postfixes after XL-Hangar's and reports XL-Hangar by this owner id.</summary>
        public const string XLHangarGuid = "local.nuclearoption.xlhangar";
        /// <summary>UnitDefinition.jsonKey of XL-Hangar's heavy hangar (Plugin.JsonKey, Plugin.cs:18; IsHeavy :47-48). Runtime-chosen:
        /// the only hangar that may list or spawn the MC-36 ([Hangar] XLHangarOnly, MC36HangarGuard).</summary>
        public const string XLHangarUnitKey = "hangar_xl";

        // ======================================================================================================
        // Prop reverse (beta)        design.json runtime.components.MC36PropReverse (identical to propulsion.reverse)
        // ======================================================================================================
        public static class Reverse
        {
            public const float RedirectedThrustFraction = 0.8f;   // .redirectedThrustFraction
            public const float ReverseEfficiency = 0.75f;          // .reverseEfficiency
            /// <summary>Applied force = max(0,T) x 0.8 x position x (1 + 0.75) = 1.4 T (.applied_force); the native forward thrust
            /// still acts, so the net is -0.4 T (.net_reverse_ratio).</summary>
            public const float ForceFactor = RedirectedThrustFraction * (1f + ReverseEfficiency);
            public const float NetReverseRatio = 1f - ForceFactor; // = -0.4 (.net_reverse_ratio 0.4 rearward)
            public const float BrakeMin = 0.99f;                   // .arming.brake_min (Brake is a 0/1 button: PilotPlayerState)
            public const float ThrottleMin = 0.25f;                // .arming.throttle_min (strictly greater, DESIGN.md section 8)
            public const bool RequireGearDown = true;              // .arming.gear_down
            public const float RadarAltMax = 2.0f;                 // .arming.radarAlt_max (ground only, fixes MC-260 B10)
            public const float LatchSpeedMin = 3.0f;               // .arming.latch_speed_min (m/s)
            /// <summary>.arming.weight_on_wheels "any main gear compressionDistance > 0" = LandingGear.WeightOnWheel(0).</summary>
            public const float WeightOnWheelThreshold = 0f;
            public const float DeploymentRate = 1.0f;              // .deploymentRate (fraction per second)
            public const float RetractionRate = 1.0f;              // .retractionRate (fraction per second)
            /// <summary>Beta blade visual. design.json .visual = "none on the props (hidden at rpm)" and the builder creates no
            /// BetaPivot transform (BUILDER-API.md: art A1 has no BetaPivot level), so the runtime does not look for one. The
            /// visual code is kept dormant for a bundle that adds the pivots in a later design revision (readonly: no CS0162).</summary>
            public static readonly bool BetaVisual = false;
            /// <summary>Dormant beta visual (BetaVisual): BetaPivot would rotate every blade mesh -(PropPitch + 15 deg) x position
            /// (the 14:02 build's .visual rule; runtime-chosen since 16:14).</summary>
            public const float BetaVisualOffsetDeg = 15f;
            /// <summary>Position below which the reverser counts as stowed (state DEPLOYED above it). Runtime-chosen: 0.1 % of travel.</summary>
            public const float StowedEpsilon = 0.001f;
            /// <summary>Beta visual is re-posed only when the blade angle changed by more than this (deg). Runtime-chosen: far below
            /// a visible step, skips the transform writes while the reverser is parked.</summary>
            public const float BetaVisualUpdateThresholdDeg = 0.01f;
        }

        // ======================================================================================================
        // Auto-feather                                        runtime-chosen (design.json has no runtime entry yet)
        // ======================================================================================================
        // Why: native ConstantSpeedProp.featherIfPowerLost (design.json propulsion.engines[].ConstantSpeedProp.featherIfPowerLost
        // = true) is dead code: featherMode = !operable && featherIfPowerLost is only set while the prop itself is inoperable,
        // and AutoPropPitch (the only reader) returns early when the prop is inoperable. A dead TurbineEngine leaves the prop
        // operable, so it windmills at governed pitch (DESIGN.md 7.6 engine-out case assumes a feathered dead prop).
        public static class Feather
        {
            /// <summary>Feathered blade pitch. propulsion.engines[].ConstantSpeedProp.blade_authoring: PropPitch 0 = 0.75R chord in
            /// the rotation plane, so 90 deg is edge-on to an axial flow; 2 deg short of that keeps a small windmill-braking
            /// margin while the native hubFriction (v2.0 4320 N m) stops the prop. Equal to the design bladeMaxPitch 88 (runtime.
            /// constants "feather pitch"), so feathering raises the instance's bladeMinPitch toward it (the max limit is kept).</summary>
            public const float PitchDeg = 88f;
            /// <summary>Feather / unfeather slew. propulsion.engines[].ConstantSpeedProp.pitchRate = 10 deg/s is the governor
            /// rate; a feather pump is taken as 2x that (65 -> 88 deg in 1.2 s).</summary>
            public const float RateDegPerSec = 20f;
            /// <summary>Engine must be stopped this long before feathering (filters one-frame state flicker). Runtime-chosen.</summary>
            public const float Delay = 0.5f;
            /// <summary>TurbineEngine.Update runs the engine only above this air density (native constant).</summary>
            public const float MinAirDensity = 0.2f;
        }

        // ======================================================================================================
        // Air-spawn prop preset (D-PROP)                design.json runtime.components.MC36PropSpawnPreset (post-QA-r2)
        // ======================================================================================================
        // Why: on an air spawn the native ConstantSpeedProp starts at PropPitch 0 with RPM 1.1 x rpmLimit and the governor slews
        // at pitchRate 10 deg/s, so the props windmill at fine pitch for ~1.8 s (QA r2: -185 kN per prop, -23.5 m/s from 110 m/s);
        // the Transmission throttle also SmoothDamps up from 0. On the first physics frame of an air spawn (radarAlt >
        // spawnOffset.y + 1 at Aircraft.onSpawnedInPosition, the native hot-start test) a prefix on ConstantSpeedProp.AutoPropPitch
        // writes the governed state: RPM = RpmRatio x rpmLimit, PropPitch = clamp(atan2(V_ax, BladeSectionRadiusFraction x L x
        // omega) + max(throttle x targetAOA, AoaMinDeg), bladeMinPitch, bladeMaxPitch), Transmission.throttlePosition = clamp01(
        // throttle x nominalPower / maxPower), throttleSmoothingVel = 0. pitchRate stays native (design .pitchRate "kept").
        public static class SpawnPreset
        {
            public const float RpmRatio = 1.0f;                    // .rpm_ratio (RPM = 1.0 x rpmLimit)
            public const float AoaMinDeg = -1.0f;                  // .aoa_min_deg (native AutoPropPitch floor max(num, -1))
            public const float BladeSectionRadiusFraction = 0.75f; // .blade_section_radius_fraction (native blade force at 0.75 L)
            public const int ApplyFrames = 1;                      // .apply_frames (AutoPropPitch calls that receive the preset)
        }

        // ======================================================================================================
        // Upper-hatch actuators (I-09)                       design.json cargo.ramp_hatch.upper_hatch.actuators (post-QA-r2)
        // ======================================================================================================
        // Drive (.drive): every frame after the BayDoor animates, strut.position = Fixed marker, strut.rotation = LookRotation(Hatch
        // marker - Fixed marker, tail-cone up), strut.localScale.z = distance (the art unit mesh spans local z 0..1). The lengths
        // are not inputs (the markers give the live length); they are the expected values the runtime logs its measurement against.
        public static class HatchStrut
        {
            public const float LengthClosed = 1.362f;              // .length_closed (m, hatch closed) (v2.0; v1.1 1.420)
            public const float LengthOpen = 0.941f;                // .length_open (m, hatch fully open 27 deg; pull to open) (v1.1 0.889)
            public const float LengthMin = 0.941f;                 // .length_min
            public const float LengthMax = 1.362f;                 // .length_max
            /// <summary>Closed-length tolerance of the logged check: the builder's own assertion "within 5 mm of length_closed"
            /// (.actuators.builder).</summary>
            public const float ClosedLengthTolerance = 0.005f;
            /// <summary>Hatch-marker motion (m, in the Fixed marker's frame) below which a strut is not re-posed: nothing to drive
            /// while the hatch is static (.drive). Runtime-chosen: 0.1 mm, far below a visible step.</summary>
            public const float MotionEpsilon = 1e-4f;
        }

        // ======================================================================================================
        // Powered-lift flaps                         design.json runtime.components.MC36PoweredLiftFlap (+ DESIGN.md 7.4)
        // ======================================================================================================
        public static class PoweredLift
        {
            public const float SpeedDeployed = 83f;                // .schedule.speedDeployed (m/s) (was 101 in the 14:02 build)
            public const float SpeedRetracted = 118f;              // .schedule.speedRetracted (m/s) (v1.1; was 117 in 1.0 16:14, 142 in 14:02)
            /// <summary>.schedule.alphaFactor. Design value 0 = the AoA term of the native HighLiftDevice schedule is off, so the
            /// runtime schedule is speed-only. Derivation record: not read at run time (a non-zero value needs a design revision
            /// that defines the AoA term first).</summary>
            public const float AlphaFactor = 0f;
            /// <summary>Fowler geometric area increment at full deployment, per device (.deployedArea_geometric).</summary>
            public const float DeployedAreaInner = 26.6743f;       // .deployedArea_geometric.flap_inner_L/R (v2.0; v1.1 21.2646)
            public const float DeployedAreaOuter = 22.2871f;       // .deployedArea_geometric.flap_outer_L/R (v2.0; v1.1 17.7672)
            /// <summary>Flap area immersed in the prop slipstream (slipstream width 0.85 D), per device (.S_immersed).</summary>
            public const float ImmersedAreaInner = 17.812f;        // .S_immersed.flap_inner (v2.0; v1.1 14.1996)
            public const float ImmersedAreaOuter = 15.7471f;       // .S_immersed.flap_outer (v2.0; v1.1 12.5535)
            /// <summary>Immersed fraction of the geometric Fowler increment (.f_immersed): the flap part also gets r x dS x f.</summary>
            public const float ImmersedFractionInner = 0.5918f;    // .f_immersed.flap_inner
            public const float ImmersedFractionOuter = 0.6262f;    // .f_immersed.flap_outer
            /// <summary>Share of r x S_immersed that goes on the owning wing PANEL (.slipstream_increment "panel part += r x 0.70 x
            /// S_immersed"); the flap part gets the rest (0.30) plus r x dS x f_immersed (lift at the flap centre of lift 0.47c).</summary>
            public const float PanelSlipstreamShare = 0.70f;
            /// <summary>Cap of (Vw/V)^2 - 1 (.slipstream_increment "min(..., 3)").</summary>
            public const float SlipstreamRatioCap = 3f;
            /// <summary>Actuator-disc radius = blade tip radius (propulsion.engines[].ConstantSpeedProp.bladeLength 2.576 = propDisc_collider
            /// .radius, v2.0; v1.1 2.3). sync_check compares it with all four engines.</summary>
            public const float PropDiscRadius = 2.576f;
            public const float PropDiscArea = Mathf.PI * PropDiscRadius * PropDiscRadius; // 20.85 m2 (D 5.152 m; v1.1 16.62 m2, D 4.6 m)
            /// <summary>Speed floor for the slipstream ratio (avoids V -> 0; the ratio is capped anyway). Runtime-chosen.</summary>
            public const float SlipstreamMinSpeed = 1f;
            /// <summary>Full-deployment dragArea supplement per device (.drag_supplement_dragArea_full).</summary>
            public const float DragSupplementFull = 2.0469f;        // .drag_supplement_dragArea_full (v2.0; v1.1 1.6271, 1.0 16:14 1.5592, 14:02 1.6505)
            /// <summary>Flap visual rotation at full deployment (.flap_visual.rotate_deg); used for the HUD angle readout.</summary>
            public const float FlapVisualDeg = 35f;
            /// <summary>Owning wing panel liftNormal Euler x at full deployment (.wing_camber_moving_part: -2.5 deg = +2.5 deg AoA).
            /// Applied by the runtime only if the bundle's native HighLiftDevice does not already animate that liftNormal.</summary>
            public const float WingCamberDeg = -2.5f;
            /// <summary>Flap travel rate (fraction per second): native HighLiftDevice moves 1/s; MC-260 BlownLiftDevice deploymentRate 1.</summary>
            public const float DeploymentRate = 1f;
            // .manual_override: "Custom Axis 1 (and Axis Modifier + Throttle): Auto->Manual when the axis moves > 0.002 and >= 1 s
            // since the last toggle; back to Auto after 20 s idle and V <= speedDeployed; AI always Auto; Auto writes customAxis1"
            public const float ManualAxisEpsilon = 0.002f;
            public const float ManualToggleMinInterval = 1f;
            public const float AutoReturnDelay = 20f;
            /// <summary>HUD toast duration (MC-260 BlownWingController used 4 s; audit mc260-code 2.2).</summary>
            public const float ModeToastSeconds = 4f;
            /// <summary>Position difference (L vs R mean) above which asymmetry is flagged in addition to a critical-part loss. Runtime-chosen.</summary>
            public const float AsymmetryPositionDelta = 0.1f;
        }

        // ======================================================================================================
        // Owned skin shader (0.7.0)            DESIGN-PLAN v6 sections 2 / 3.2; parts070.json runtimeRules.skinCull (MC36SkinBind)
        // ======================================================================================================
        public static class Skin
        {
            /// <summary>Owned skin / structure shader built by lane S (MC\Source\Shaders\MC36Airframe.shader).</summary>
            public const string ShaderName = "MC36/Airframe";
            /// <summary>Disabled holder renderer under the root carrying MC36_Skin: the AircraftSkin shader of the native fallback.</summary>
            public const string HolderName = "MC36SKIN|materials|native";
            /// <summary>Name prefix of the render-only generated airframe renderers (layer 14, _Structure 1, in no damage list).</summary>
            public const string StructurePrefix = "Airframe_";
            /// <summary>Env override of [Skin] Shader for one process (owned | native): private QA harness; the config is the user setting.</summary>
            public const string EnvShader = "MC36_SKIN_SHADER";
            /// <summary>_InnerFaceMinHP for InnerFace = damaged and the cull threshold: _Cull 0 while _HitPoints is below it (runtimeRules.skinCull).</summary>
            public const float InnerFaceMinHP = 99.999f;
            /// <summary>UnityEngine.Rendering.CullMode.Off: both faces (primer inner face reachable).</summary>
            public const float CullOff = 0f;
            /// <summary>UnityEngine.Rendering.CullMode.Back: the saved value on Skin / SkinClosed / SkinFar.</summary>
            public const float CullBack = 2f;
            /// <summary>Cull poll period per aircraft (runtimeRules.skinCull: LateUpdate or >= 4 Hz). Runtime-chosen: 10 Hz.</summary>
            public const float CullPollInterval = 0.1f;
        }

        // ======================================================================================================
        // Solver iterations (0.7.0)         runtime default 40 (user ruling Q2, 2026-11-27); parts070.json joints[].solverIterations 32
        //                                   (built, frozen); runtimeRules.solverFallback 48 (MC36Plugin)
        // ======================================================================================================
        public static class SolverIterations
        {
            /// <summary>Default 40 (0.7.0 user ruling Q2, 2026-11-27: "40 as runtime default"; pass 2 flew 40). The bundle's PartJoint
            /// bodies are built with 32 (contract, frozen); this value is applied to every aircraft rb after SetComplexPhysics.</summary>
            public const int Default = 40;
            /// <summary>The fallback the plan names for non-convergence (env MC36_SOLVER=48 or [Physics] Solver = 48).</summary>
            public const int Fallback = 48;
            public const string Env = "MC36_SOLVER";
            /// <summary>Accepted range (PhysX accepts 1..255).</summary>
            public const int Min = 1, Max = 255;
        }

        // ======================================================================================================
        // Sticky tensor release (0.7.0)               parts070.json runtimeRules.stickyTensorRelease (MC36TensorStick)
        // ======================================================================================================
        public static class TensorStick
        {
            /// <summary>"tensor-stick" log lines per joint before a single "suppressed" line. Runtime-chosen: a joint re-armed more
            /// than 4 times before its physics step breaks it is already a finding.</summary>
            public const int MaxLinesPerJoint = 4;
        }

        // ======================================================================================================
        // Contact exclusion / ejection clearance   design.json runtime.components.MC36ContactExclusion / MC36HatchEjectClearance
        // ======================================================================================================
        public static class Contacts
        {
            /// <summary>"re-applied every 2 s (Tu-160 runtime pattern)": here a census of the own collider set every 2 s; a full
            /// rebuild only when it changed (incremental), plus the lifecycle triggers.</summary>
            public const float CensusInterval = 2f;
            /// <summary>Pair pruning margin: own hulls whose bounds are within 0.1 m are paired (design.json runtime.components.
            /// MC36ContactExclusion.rule "within 0.1 m (PhysX contact offset margin)"; was 0.5 = the AeroPart.CheckAttachment drift).</summary>
            public const float PruneMargin = 0.1f;
            /// <summary>Release margin for detached parts: PhysX default contact offset 0.01 m (skill runtime-companion.md).</summary>
            public const float ReleaseMargin = 0.01f;
            /// <summary>Tracked pairs re-asserted per FixedUpdate (MC36ContactExclusion.rule "bounded 256-pair round-robin backstop";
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
            /// MC36HatchEjectClearance: "PilotDismounted colliders against own hulls for 3 s after an in-flight bail-out").</summary>
            public const float BailOutClearanceWindow = 3f;
        }

        // ======================================================================================================
        // Transport AI (for MC36TransportState)                    design.json runtime.components.MC36TransportState
        // ======================================================================================================
        // Derived from AircraftParameters (design.json definition.AircraftParameters): cornerSpeed 159, landingSpeed 68 (v2.0; v1.1 158 / 67).
        // Lead rulings: the AI FIRES the cargo station (native MountedCargo.Fire springs the ramp itself) and must NOT wait for
        // CargoRamp.IsOpen before firing (supersedes .door_gate); the release prediction includes rail latency
        // (MC36Stations.EstimateReleaseLatency).
        public static class Transport
        {
            /// <summary>.drop_speed_target. The AI computes the target from the LIVE AircraftParameters
            /// with the two .speed_rule factors below (MC36AI.TransportSpeedTarget); this value is the expected result and the
            /// fallback when the parameters are unreadable.</summary>
            public const float DropSpeedTarget = 119.2f;           // .drop_speed_target = max(0.75 x 159, 1.35 x 68) (v2.0; v1.1 118.5, 1.0 96)
            public const float CornerSpeedFraction = 0.75f;        // .speed_rule
            public const float LandingSpeedMultiplier = 1.35f;     // .speed_rule
            /// <summary>.distance_scale_k = drop speed / 162 (MC-260 drop speed). Derivation record of the distances below (approach,
            /// release radius, cross-track, run-in reset/rejoin = MC-260 value x k, rounded by the design); not read at run time.</summary>
            public const float DistanceScale = 0.7361f;            // .distance_scale_k = 119.25 / 162 (v2.0; v1.1 0.7315, 1.0 0.5926)
            public const float PreferredDropRadarAltitude = 400f;  // .preferredDropRadarAltitude
            public const float MinimumDropRadarAltitude = 200f;    // .minimumDropRadarAltitude
            public const float MaximumDropRadarAltitude = 600f;    // .maximumDropRadarAltitude
            public const float ApproachDistance = 740f;            // .approachDistance (1000 x k) (v2.0; v1.1 730, 1.0 590)
            public const float ReleaseRadius = 260f;               // .releaseRadius (350 x k, design keeps 260 in v2.0) (1.0 210)
            public const float MaximumReleaseHeadingError = 20f;   // .maximumReleaseHeadingError (deg)
            public const float MaximumReleaseCrossTrackError = 220f; // .maximumReleaseCrossTrackError (300 x k) (1.0 180)
            public const float ParachuteDescentSpeed = 12f;        // .parachuteDescentSpeed (m/s)
            public const float ParachuteDeploymentDelay = 2.25f;   // .parachuteDeploymentDelay (s)
            public const float HorizontalVelocityRetention = 0.1f; // .horizontalVelocityRetention
            public const float RunInResetDistance = 1450f;         // .runInResetDistance (2000 x k) (was 1200)
            public const float RunInRejoinMinimumDistance = 1850f; // .runInRejoinMinimumDistance (2500 x k) (was 1500)
            public const float RunInRejoinLeadMargin = 550f;       // .runInRejoinLeadMargin (750 x k) (was 450)
            public const float RunInRejoinHeadingError = 12f;      // .runInRejoinHeadingError (deg)
            public const float MissionSearchInterval = 5f;         // .missionSearchInterval (s)
            public const float NoMissionLandingDelay = 45f;        // .noMissionLandingDelay (s)
            public const int CargoReleaseCountPerPass = 2;         // .cargoReleaseCountPerPass
            public const bool CargoBurstSamePayloadOnly = true;    // .cargoBurstSamePayloadOnly
            public const bool UseControlNullifier = true;          // .useControlNullifier
            public const float ControlNullifierDuration = 5f;      // .controlNullifierDuration (s)
            public const float ControlNullifierInputLimit = 0.05f; // .controlNullifierInputLimit
            public const float EgressTime = 30f;                   // .egressTime (s)
            /// <summary>Poll / frame allowance added to every release-latency estimate (design .latency_basis.allowance_s). Post-QA-r2:
            /// d is the live distance of the FIRST-RELEASED MountedCargo node (the item the station fires, its own transform, so the
            /// mount root offset and the node's position in the mount are included) to the cargo door, and 0.06 s is the residual
            /// the formula leaves on both calibrations (MC-260 rear container 2.56 s measured, MC-36 pallet drop 2.680 s measured
            /// vs 2.653 s): native RailLaunch polls IsOpen every 100 ms and spawns after a WaitForFixedUpdate. The v1.1 value 0.14 s
            /// fitted the MC-260 run with the hardpoint (not the node) distance. Single basis (review M1 / V11-09): expected IsOpen
            /// 1.17 s (v2.0: kinematic 1.12 s fallback + AI.RampHingeSpringLag) + this allowance; rear MunitionsContainerx1 2.56 s.</summary>
            public const float LatencyAllowance = 0.06f;           // .latency_allowance_s (post-QA-r2; was 0.14 in v1.1)
            /// <summary>Heavy-repair mission token: case-insensitive substring of the loaded WeaponMount name (.baseRepairMountNameToken).
            /// MC-36 mounts that match in v2.0: UGVDozer1x1 (set 2), MC36_UGVDozer1x2 (set 1, "Base Repair" preset) - cargo.sets.</summary>
            public const string BaseRepairMountNameToken = "Dozer";
            /// <summary>Every token that selects the BaseRepair mission (any one matches; tested against the mount's name, mountName
            /// and jsonKey). The MC-260 token "Dozer" matched both of its repair presets (audit mc260-code.md section 5). v2.0 no
            /// longer offers the "Heavy Repair Truck (Dozer)" mount MC36_HeavyRepairDozer_x1 / MC36_RepairTruck (cargo.not_built_v20:
            /// does not leave the hold), so the token now matches the two UGV dozer mounts only; no runtime list names an option.</summary>
            public static readonly string[] BaseRepairMountNameTokens = { BaseRepairMountNameToken };
            /// <summary>.baseRepairAlsoWhenCargoHasRepairer: BaseRepair is also chosen when the next cargo item's unit prefab carries
            /// a native Repairer component, independent of the mount name (in v1.1 MC36_RepairTruck; v2.0 offers no own Repairer unit,
            /// the test stays for any offered unit that has one). Lead ruling: preserve the heavy-repair AI mission.</summary>
            public static readonly bool BaseRepairAlsoWhenCargoHasRepairer = true;
            public const float BaseRepairDropRadiusFraction = 0.25f; // .baseRepairDropRadiusFraction
            public const int BaseRepairDropPointAttempts = 24;     // .baseRepairDropPointAttempts
            public const bool ReuseBaseRepairDropPoint = true;     // .reuseBaseRepairDropPoint
            public static readonly bool LandWhenCargoEmpty = true;  // .landWhenCargoEmpty (readonly, not const: both branches stay compiled, no CS0162)
            public const float WaitingOrbitRadius = 1450f;         // .waiting_orbit.radius (was 1200)
            public const float WaitingOrbitLookAhead = 2950f;      // .waiting_orbit.look_ahead (was 2350)
            public const float WaitingOrbitBankDeg = 45f;          // .waiting_orbit.bank_deg
            public const float WaitingOrbitEffort = 0.75f;         // .waiting_orbit.effort
            public const float ThrottleSpeedGain = 0.015f;         // .throttle_law: cruiseThrottle + 0.015 (Vtarget - V)
            public const float ThrottleMin = 0.2f;                 // .throttle_law clamp
            public const float ThrottleMax = 1f;                   // .throttle_law clamp
            public const bool WritesCustomAxis1 = false;           // .writes_customAxis1 (flaps own customAxis1, fixes B8)
        }

        // ======================================================================================================
        // Gunship AI (for MC36GunshipState)                         design.json runtime.components.MC36GunshipState
        // ======================================================================================================
        public static class Gunship
        {
            public const float MaximumBank = 30f;                  // .maximumBank (deg)
            /// <summary>.speed_target. Computed live from AircraftParameters with the .speed_rule
            /// factors below (MC36AI.GunshipSpeedTarget); this is the expected result and the fallback.</summary>
            public const float SpeedTarget = 135.2f;               // .speed_target = max(0.85 x 159, 1.25 x 68) (v2.0; v1.1 134.3, 1.0 108.8)
            public const float CornerSpeedFraction = 0.85f;        // .speed_rule
            public const float LandingSpeedMultiplier = 1.25f;     // .speed_rule
            /// <summary>.orbit_radius_at_bank = V^2 / (g tan 30). The state recomputes it from the live speed target
            /// (MC36AI.GunshipOrbitRadius); this is the expected result and the fallback.</summary>
            public const float OrbitRadiusAtBank = 3220f;          // .orbit_radius_at_bank (v2.0; v1.1 3180, 1.0 2090)
            public const float OrbitLookAhead = 1850f;             // .orbitLookAhead (was 1200)
            public const float LookAheadAngleDeg = 30f;            // .lookahead_rule (aim point 30 deg ahead along the tangent)
            public const float PreferredRadarAltitude = 1500f;     // .preferredRadarAltitude
            public const bool FollowTerrain = true;                // .followTerrain
            public const float AutopilotEffort = 0.8f;             // .autopilotEffort
            public const bool WeaponSideLeft = true;               // .weaponSide "Left"
            public static readonly bool RequireSideFacingWeapon = true; // .requireSideFacingWeapon (readonly: no CS0162)
            public const float MinimumSideDot = 0.45f;             // .minimumSideDot
            public const float MaximumForwardDot = 0.65f;          // .maximumForwardDot
            public const bool AllowTurretedGuns = true;            // .allowTurretedGuns
            public static readonly string[] WhitelistedWeapons =   // .whitelistedWeapons (WeaponMount / WeaponInfo keys)
                { "MC36_Howitzer105", "MC36_Railgun127", "MC36_Autocannon57", "MC36_Rotary30" };
            public static readonly bool ReturnToLandingWhenGunsEmpty = true; // .returnToLandingWhenGunsEmpty (readonly: no CS0162)
            public const float TargetSearchInterval = 2f;          // .targetSearchInterval
            public const float NoTargetReturnToCombatDelay = 25f;  // .noTargetReturnToCombatDelay
            public const float RedirectSuppressTime = 10f;         // .redirectSuppressTime
            public const float MinimumThrottle = 0.35f;            // .minimumThrottle
            public const float MaximumThrottle = 1f;               // .maximumThrottle
            public const float SpeedThrottleGain = 0.015f;         // .speedThrottleGain
            public const float MaximumRangeFraction = 1f;          // .maximumRangeFraction
            public const float MinimumFireRange = 300f;            // .minimumFireRange
            public const float MaximumAlignmentError = 3f;         // .maximumAlignmentError (deg)
            public const float MaxTargetAngularSizeError = 3f;     // .maxTargetAngularSizeError (deg)
            public const float TargetPositionAccuracy = 1000f;     // .targetPositionAccuracy
            public const bool RequireLineOfSight = true;           // .requireLineOfSight
            /// <summary>design.json .lineOfSightVerticalOffset (1000). Native Unit.LineOfSight(origin, magnification) takes a
            /// visibility-RANGE multiplier, not a vertical offset (rt-work/il/Unit.cs: OutOfRange(origin, pos, visibility x
            /// magnification), then a StaticsMask linecast). The MC-260 passed this value there (audit mc260-code.md 2.1 "with a
            /// 1000 m offset"), which switches the range test off and keeps only the terrain linecast; the runtime keeps that
            /// behaviour under the correct name. The design entry should be renamed lineOfSightRangeMagnification.</summary>
            public const float LineOfSightRangeMagnification = 1000f;
            public const float TargetSearchRangeMultiplier = 1.2f; // .targetSearchRangeMultiplier
            public const float MinimumShotInterval = 0.05f;        // .minimumShotInterval
            public const bool WritesCustomAxis1 = false;           // .writes_customAxis1
            /// <summary>design.json runtime.harmony_patches[1] AutopilotPlane.AutoAim: taxi steering ignores the side-gun axis at radarAlt <= 1.5 m.</summary>
            public const float TaxiAimRadarAltMax = 1.5f;
            /// <summary>design.json runtime.harmony_patches[2] WeaponStation.RemoteFireSingle: 0.15 s remote volley de-dup on stations
            /// with >= 2 guns. The window actually used is min(0.15, RemoteVolleyDedupIntervalFraction x WeaponInfo.fireInterval):
            /// native Gun only sends single-fire RPCs for fireInterval > 0.2 s (rt-work/il/Gun.cs), so half the interval never drops a
            /// genuine volley that network jitter bunched up, while the N-guns x N-calls duplicates (same step) are still dropped.</summary>
            public const float RemoteVolleyDedupSeconds = 0.15f;
            public const float RemoteVolleyDedupIntervalFraction = 0.5f;
        }

        // ======================================================================================================
        // Role router                                                  design.json runtime.components.MC36RoleRouter
        // ======================================================================================================
        public static class RoleRouter
        {
            /// <summary>.missionPriority. MC36AIRouter reads it: "TransportThenGunshipThenCombat" (design) or
            /// "GunshipThenTransportThenCombat" (the other MC-260 order, audit mc260-code.md 2.1); anything else = the design order.</summary>
            public const string MissionPriority = "TransportThenGunshipThenCombat";
            public const string GunshipFirstPriority = "GunshipThenTransportThenCombat";
            public const float RoleRecheckInterval = 2f;           // .roleRecheckInterval (s)
        }

        // ======================================================================================================
        // HUD / MFD                                                    design.json runtime.components."HUD/MFD apps"
        // ======================================================================================================
        public static class Hud
        {
            /// <summary>MC36WeaponStationApp x5 set indices: [0] Wing Pylons, [2] Cargo Bay Front, [1] Cargo Bay Rear, [3] Mission Bay, [4] Bomb Bay.</summary>
            public static readonly int[] WeaponStationAppSets = { MC36Names.SetWingPylons, MC36Names.SetCargoBayFront, MC36Names.SetCargoBayRear, MC36Names.SetMissionBay, MC36Names.SetBombBay };
            /// <summary>MC36HardpointDiagramApp: Bay_L/R = set 4 hp 0/1, Wing_L/R = set 0 hp 0/1, 8 pips each.</summary>
            public const int DiagramPips = 8;
            public const string ReverserArmedText = "REVERSER ARMED";
            public const string ReverserDeployedText = "DEPLOYED";
            public const string ReverserDisarmedText = "DISARMED\nMIN SPD: 3m/s";
        }

        // ======================================================================================================
        // AI module (Source/Runtime/AI)          runtime-chosen values that design.json runtime.components does not list yet
        // ======================================================================================================
        // The design values of the AI states are in Transport / Gunship / RoleRouter above. The constants below are the
        // remaining runtime-chosen numbers, each with its derivation. Behavioural sources: audit/mc260-code.md section 2.1
        // (functional description only) and the native AIPilotCombatModes / AIHeloTransportState (rt-work/il).
        public static class AI
        {
            // ---- routing / coexistence -------------------------------------------------------------------------
            /// <summary>Type names of the MC-260 (Aryx) AI states that its global EnterState postfix installs (audit mc260-code
            /// 2.1). Detection is by type name / foreign assembly only; never an Aryx type reference (design.json runtime.coexistence).</summary>
            public static readonly string[] ForeignStateTypeNames = { "AIFixedWingTransportState", "AIFixedWingGunshipState", "AIPilotChimeraCombatModes" };
            /// <summary>Minimum fuel fraction for starting a special mission: native PilotBaseState.FuelChecker threshold 0.2.</summary>
            public const float MinFuelForMission = 0.2f;
            /// <summary>Re-entrancy guard depth for the EnterState postfix (our SwitchState runs inside the native EnterState).</summary>
            public const int MaxRouteDepth = 2;
            /// <summary>Suppression after a transport abort (missile threat): same as Gunship.RedirectSuppressTime (design.json
            /// runtime.components.MC36GunshipState.redirectSuppressTime 10 s) so the native combat state can evade first.</summary>
            public const float TransportAbortSuppressTime = Gunship.RedirectSuppressTime;
            /// <summary>Routing suppression after the transport hands back to landing because no mission was found: the native
            /// landing state returns to combat on a missile alert or a go-around above corner speed (rt-work/il/AIPilotLandingState),
            /// and without a suppression the router would re-enter the transport state at once and loop Waiting -> Landing.
            /// Equal to noMissionLandingDelay (design.json MC36TransportState.noMissionLandingDelay 45 s): one full waiting period.</summary>
            public const float NoMissionLandingSuppressTime = Transport.NoMissionLandingDelay;
            /// <summary>The 2 s role re-check (Pilot.On2sCheck) runs at most once per this fraction of roleRecheckInterval: tolerates
            /// the native tick's jitter without running twice in one interval.</summary>
            public const float RouteRecheckFraction = 0.9f;
            /// <summary>Attempts to install the coexistence guard on the MC-260 EnterState postfix (Awake, first foreign state seen,
            /// ...). Bounded so a missing or unpatchable foreign method costs nothing afterwards.</summary>
            public const int ForeignGuardMaxAttempts = 3;

            // ---- transport flight ----------------------------------------------------------------------------
            /// <summary>Run-in AutoAim effort / bank (audit mc260-code 2.1 run-in "effort 0.85, bank 45").</summary>
            public const float RunInEffort = 0.85f;
            public const float RunInBankDeg = 45f;
            /// <summary>Rejoin / turn-in AutoAim effort and bank (audit mc260-code 2.1 rejoin "AutoAim 0.9/45").</summary>
            public const float RejoinEffort = 0.9f;
            public const float RejoinBankDeg = 45f;
            /// <summary>Post-release control damping: hold the velocity direction with a soft autopilot (audit mc260-code 2.1
            /// "effort 0.25 and bank 10"), throttle floor 0.75. Duration and input limit are design values (Transport.ControlNullifier*).</summary>
            public const float NullifierEffort = 0.25f;
            public const float NullifierBankDeg = 10f;
            public const float NullifierMinThrottle = 0.75f;
            /// <summary>Moving-target lead cap on the run-in (audit mc260-code 2.1 "capped at 30 s").</summary>
            public const float MaxTargetLeadTime = 30f;
            /// <summary>Distance of the straight-ahead aim point used for "hold heading" legs (egress, extend, damping). Long enough
            /// that the AutoAim heading error stays below 1 deg for a 20 m lateral drift.</summary>
            public const float HoldHeadingAimDistance = 5000f;
            /// <summary>A missed pass is re-extended at most this often (audit mc260-code 2.1 "Reset is throttled to once per 5 s").</summary>
            public const float RunInResetMinInterval = 5f;
            /// <summary>The run-in is locked at >= this fraction of the rejoin distance (audit mc260-code 2.1 "half-scaled threshold").</summary>
            public const float RunInLockDistanceFraction = 0.5f;
            /// <summary>Burst gives up when no item left the station for this long (MountedCargo.Fire never decremented Ammo: safety on,
            /// dead hardpoint). 2 x the worst stock railDelay 1 s (audit native.md 3.1).</summary>
            public const float BurstStallTimeout = 2f;
            /// <summary>Native AutopilotPlane.AutoAim scales altitudeHold by Lerp(0.1, 1, (V - 0.9 Vland) / Vland); the runtime divides
            /// the wanted radar altitude by that factor so the drop band is actually flown at the drop speed. The correction is capped at x4.</summary>
            public const float AltitudeHoldMaxCorrection = 4f;
            /// <summary>Latency estimate refresh interval on the run-in (MC36Stations.EstimateReleaseLatency reads rail/ramp state).</summary>
            public const float LatencyRefreshInterval = 0.5f;
            /// <summary>Gear is re-asserted up this often while a special state flies (cargo stations carry GearSafety, WeaponMount).</summary>
            public const float GearCheckInterval = 1f;
            /// <summary>Gear is only raised above this radar altitude (m): clear of the 2 m on-ground band (Reverse.RadarAltMax) with
            /// margin, so a state entered on the runway never retracts onto the ground.</summary>
            public const float GearUpMinRadarAlt = 5f;
            /// <summary>Upper bound of EstimateReleaseLatency for the cheap reach gate before the full prediction: cargo floor length
            /// 19.97 m (design.json cargo.envelope.floor.length, v2.0) / slowest stock railSpeed 2 m/s + ramp to IsOpen 1.17 s (1.12 s
            /// kinematic + 0.05 s hinge lag, above railDelay 1 s) + 0.06 s allowance (fallbacks below, Transport.LatencyAllowance)
            /// = 11.21 s, rounded up with the v1.1 margin (v1.1: 17.83 m -> 10.1 s, bound 12 s). A bound below the true latency would
            /// make the gate fire late; a larger one only starts the full prediction a little earlier.</summary>
            public const float ReleaseReachLatencyBound = 13f;
            /// <summary>A re-planned mission point within this distance of the current one keeps the reservation and the transit:
            /// releaseRadius 260 m rounded down to 250 (the two points are inside one release tolerance).</summary>
            public const float SameDropPointRadius = 250f;
            /// <summary>Post-release damping is skipped below this fraction of minimumDropRadarAltitude (0.5 x 200 = 100 m) so the
            /// native terrain-avoidance pull-up is never clamped.</summary>
            public const float NullifierMinAltitudeFraction = 0.5f;
            /// <summary>HingeJoint spring lag of the ramp behind its joint target: design.json cargo.ramp_hatch.CargoRamp
            /// .hinge_spring_lag_s 0.05 s (v1.1: the MC-260's measured full open 1.90 s vs its kinematic 1.85 s). Added to the
            /// kinematic time to IsOpen, so the estimate uses the design's expected IsOpen 1.17 s (.t_isopen_expected_s 1.1688 s, v2.0).
            /// The native 100 ms IsOpen poll of MountedCargo.RailLaunch and the frame/spawn step are inside
            /// Transport.LatencyAllowance (v1.1; the 1.0 runtime modelled them as a 0.05 s poll + one fixed step).</summary>
            public const float RampHingeSpringLag = 0.05f;
            /// <summary>Fallback KINEMATIC ramp time to IsOpen when the CargoRamp members are unreadable: design.json
            /// cargo.ramp_hatch.CargoRamp.t_isopen_s 1.1188 s (v2.0; opens 5 deg below horizontal, 1.12 s after OpenDoor at 20 deg/s;
            /// v1.1 1.0935 s); RampHingeSpringLag is added on top (expected 1.1688 s, .t_isopen_expected_s).</summary>
            public const float FallbackRampOpenTime = 1.1188f;
            /// <summary>Stock rail parameters when MountedCargo's private fields are unreadable (audit native.md 3.1: railSpeed 2-5 m/s,
            /// railDelay 0-1 s): the conservative ends.</summary>
            public const float FallbackRailDelay = 1f;
            public const float FallbackRailSpeed = 2f;

            // ---- transport mission planning ------------------------------------------------------------------
            /// <summary>Ground drop point search around a combat-vehicle point (audit mc260-code 2.1 "8 samples within 750 m").</summary>
            public const float GroundDropSearchRadius = 750f;
            public const int GroundDropAttempts = 8;
            /// <summary>Drop-point terrain tests (audit mc260-code 2.1: vertical linecast +/-4000 m on StaticsMask, slope <= 35 deg).</summary>
            public const float DropLinecastHalfHeight = 4000f;
            public const float MaxDropSlopeDeg = 35f;
            /// <summary>Base-repair spiral radius floor (audit mc260-code 2.1 "radius = max(25, airbaseRadius x fraction)").</summary>
            public const float BaseRepairMinRadius = 25f;
            /// <summary>Golden angle for the deterministic sunflower sample pattern (137.508 deg).</summary>
            public const float GoldenAngleDeg = 137.50776f;
            /// <summary>Combat-vehicle standoff toward the aircraft: 60 m + 2 x target radius + min(CombatAI.GetSafeStandoffDist, 10 km)
            /// (audit mc260-code 2.1; the same 60 m / 10 km constants as native AIHeloTransportState.UpdateLZ).</summary>
            public const float CombatStandoffBase = 60f;
            public const float CombatStandoffRadiusFactor = 2f;
            public const float CombatStandoffMax = 10000f;
            /// <summary>Resupply drop offset toward the aircraft: 30 m + unit radius (native AIHeloTransportState.UpdateLZ for rearm).</summary>
            public const float ResupplyOffsetBase = 30f;

            // ---- self defence (both states) -----------------------------------------------------------------
            /// <summary>Countermeasure re-selection interval (native AIHeloTransportState 2 s).</summary>
            public const float CountermeasureInterval = 2f;
            /// <summary>Ejection check interval and limits (native AIPilotCombatModes.EjectionCheck: 5 s, radarAlt > 40, detached > 0.12).</summary>
            public const float EjectionCheckInterval = 5f;
            public const float EjectionMinRadarAlt = 40f;
            public const float EjectionDetachedRatio = 0.12f;

            // ---- gunship ------------------------------------------------------------------------------------
            /// <summary>Airbase holding orbit effort while the gunship has no target (audit mc260-code 2.1 "effort 0.65").</summary>
            public const float GunshipHoldEffort = 0.65f;
            /// <summary>Line-of-sight re-check interval per target (Unit.LineOfSight is a physics linecast).</summary>
            public const float GunshipLosInterval = 1f;
            /// <summary>Gravity used for the gun lead's drop term.</summary>
            public const float Gravity = 9.81f;
            /// <summary>Target search radius of a gunship = this x the guns' search range (it transits to its target; targets beyond
            /// the gun's reach score half). Runtime-chosen: 4 x (30 km howitzer x 1.2) covers a theatre-scale search.</summary>
            public const float GunshipTransitSearchFactor = 4f;
            /// <summary>Score factor of a target beyond the gun's maximum range (audit mc260-code.md 2.1 "halved beyond the weapon's
            /// max range").</summary>
            public const float GunshipOutOfReachScoreFactor = 0.5f;
            /// <summary>Low-pass time constant (s) of the target-acceleration estimate in the gun lead (0.5 t^2 (a + g up), audit
            /// mc260-code.md 2.1). Runtime-chosen: ~10 physics steps, filters the rigidbody velocity noise of a ground vehicle.</summary>
            public const float TargetAccelSmoothing = 0.2f;
            /// <summary>Acceleration estimates above this (m/s^2) are clamped (a ground target never pulls more than ~1 g; larger
            /// values are target switches or teleports).</summary>
            public const float TargetAccelMax = 10f;

            // ---- remote volley de-dup bookkeeping ----------------------------------------------------------------
            /// <summary>The de-dup table drops stations not fired for this long, checked at most this often (bounded clean-up).</summary>
            public const float VolleyPruneInterval = 60f;
            public const float VolleyPruneAge = 60f;
        }
    }
}
