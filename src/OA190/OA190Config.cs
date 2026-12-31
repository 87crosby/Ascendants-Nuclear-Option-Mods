// OA190Config: every tunable of the OA-190 runtime, with its derivation and the design source it comes from.
// Design numbers are NOT copied here: they forward the generated OA190Names constants (tools/make_names.py from Design/design.json and
// Design/perf/perf_targets.json); tools/sync_check.py fails when a forwarded constant gets its own literal. "Runtime-chosen" values have
// no design entry (derivation in the comment). Feature switches (on/off) are BepInEx config entries (OA190Plugin and the features'
// own BindSwitch calls); numeric tunables are compile-time constants here so that a shipped DLL always behaves as the design says.
// Build round b1 (2026-11-24): the forked dormant Reverse / Feather classes and the PB-264 MFD constants were removed; new sections
// Supercharger (L10), GroundPitchClamp (D25), LoadoutGuard (L4 user ruling) and MassCenters (D9).
using UnityEngine;

namespace OA190Runtime
{
    public static partial class OA190Config
    {
        // ======================================================================================================
        // Identity
        // ======================================================================================================
        public const string PluginGuid = "oa190.runtime";
        public const string PluginName = "OA190.Runtime";
        public const string PluginVersion = "0.2.1";            // 0.1.12 gear sequence and cosmetic effect placement
        public const string HarmonyId = "oa190.runtime";
        public const string DefinitionKey = OA190Names.DefinitionKey;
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
            public const float SigmaCrit = OA190Names.SuperchargerSigmaCrit;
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
            public const float MinAttitudeDeg = OA190Names.GroundPitchMinDeg;
            /// <summary>Weight-on-wheel threshold as a fraction of travel (the native nose-gear test uses 0.05, ControlsFilter.cs:261).</summary>
            public const float WeightOnWheelFraction = 0.05f;
            /// <summary>Allowed nose-down input per degree of attitude margin above the floor. Runtime-chosen: full authority 4 deg above.</summary>
            public const float GainPerDeg = 0.25f;
            /// <summary>Look-ahead on the nose-down pitch rate (s): the margin shrinks by rate x lookahead. Runtime-chosen (~2 pitch-loop periods).</summary>
            public const float LookaheadSeconds = 0.4f;
        }

        // ======================================================================================================
        // Root inertia tensor (L55; design.json 1.4 mass.rootInertiaTensor; OA190RootInertia.cs)
        // ======================================================================================================
        // Postfix Aircraft.SetComplexPhysics (after the native ResetCenterOfMass, Aircraft.cs:1359) and UnitPart.ModifyMass on the root
        // body (UnitPart.cs:273 writes rb.mass), plus a per-step backstop while locally simulated in complex physics; SetSimplePhysics
        // (Aircraft.cs:1374 ResetInertiaTensor) is left native (merged body). Values forward the generated OA190Names constants.
        public static class RootInertia
        {
            public const bool Explicit = OA190Names.RootInertiaExplicit;
            public const float Pitch = OA190Names.RootInertiaPitch;
            public const float Yaw = OA190Names.RootInertiaYaw;
            public const float Roll = OA190Names.RootInertiaRoll;
            public const float RotX = OA190Names.RootInertiaRotX;
            public const float RotY = OA190Names.RootInertiaRotY;
            public const float RotZ = OA190Names.RootInertiaRotZ;
            public const float RotW = OA190Names.RootInertiaRotW;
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
        // AI loadout guard (OA-190 L14; CI-109 L4 user ruling 2026-11-24 "Native pod, no laser")
        // ======================================================================================================
        public static class LoadoutGuard
        {
            /// <summary>The store station set index (OA-190: the underwing carriers; weapons.hardpointSets, the set offering the rocket pod).</summary>
            public const int WingSet = OA190Names.WingSet;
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
            public const bool SpeedLaw = OA190Names.PropSpawnLawPresent;
            public const float SerializedPitchDeg = OA190Names.PropPitchSerialized;
            /// <summary>Blade angle = PropPitch - this (design ConstantSpeedProp.bladeAngleOffset_deg; L65: 0).</summary>
            public const float BladeAngleOffsetDeg = OA190Names.PropBladeAngleOffsetDeg;
            public const float AoaOffsetDeg = OA190Names.PropSpawnAoaOffsetDeg;
            public const float RpmRatio = OA190Names.PropSpawnRpmRatio;
            public const float LiftRadius = OA190Names.PropLiftRadius;
            public const int ApplyFrames = 1;                      // AutoPropPitch calls that receive the preset (runtime-chosen)
            /// <summary>Blade tip radius fallback (hubRadius + bladeLength).</summary>
            public const float PropDiscRadius = OA190Names.PropTipRadius;
            /// <summary>Live mean blade length vs LiftRadius mismatch that is logged once (bundle / design disagree). Runtime-chosen.</summary>
            public const float LiftRadiusWarnRel = 0.01f;
        }

        // ======================================================================================================
        // FBW spawn trim (L65; design.json 1.5 flightControls.spawnTrim.pitchAdjuster; ControlsFilter.FlyByWire.pitchAdjuster)
        // ======================================================================================================
        // Air spawn only, once per aircraft, from Unit.onInitialize (after WeaponManager_OnInitialize has spawned the loadout; before the
        // first FixedUpdate, so the first FBW Filter starts from the trim): pitchAdjuster = SpawnTrim(ammo state, TAS x sqrt(rho / RhoRef)),
        // the design table interpolated linearly in speed (clamped at the ends) and clamped to the native [-1, 1] (ControlsFilter.cs:272).
        // "ammo" = any weapon station of a gun set (OA190Names.GunSets) holds ammo; otherwise "noAmmo".
        public static class SpawnTrim
        {
            public const bool Present = OA190Names.SpawnTrimPresent;
            /// <summary>Table speeds are true airspeed at this density: look up TAS x sqrt(rho / RhoRef) (design spawnTrim.speedBasis); 0 = none.</summary>
            public const float RhoRef = OA190Names.SpawnTrimRhoRef;
            public static readonly float[] NoAmmoSpeed = OA190Names.SpawnTrimNoAmmoSpeed;
            public static readonly float[] NoAmmoValue = OA190Names.SpawnTrimNoAmmoValue;
            public static readonly float[] AmmoSpeed = OA190Names.SpawnTrimAmmoSpeed;
            public static readonly float[] AmmoValue = OA190Names.SpawnTrimAmmoValue;
        }

        // ======================================================================================================
        // Prop force point (L64; design.json 1.5 runtime.components.PropForcePoint; OA190PropForcePoint.cs)
        // ======================================================================================================
        // Harmony postfix on ConstantSpeedProp.FixedUpdate (ConstantSpeedProp.cs:698-763): in complex physics, for the OA-190 prop that is
        // operable and attached, the in-plane part Fn of this step's blade force (forceAndTorque.force minus the native imbalance force of a
        // struck prop) is taken off the spinner body (AddForce(-Fn)) and put on the root body at the aircraft centre of mass
        // (AddForceAtPosition(Fn, CoM)). Net force, axial thrust (line and value), blade / engine torques and damage stay native.
        public static class PropForcePoint
        {
            /// <summary>Default of [Features] PropForcePoint (design runtime.components.PropForcePoint.enabled).</summary>
            public const bool DefaultOn = OA190Names.PropForcePointEnabled;
        }

        // ======================================================================================================
        // AI take-off assist (L70; design.json 1.6 runtime.components.AiTakeoffAssist; OA190AiTakeoffAssist.cs)
        // ======================================================================================================
        // Aircraft.FilterInputs postfix (after the native FBW, ControlsFilter.cs:954-973) for a LocalSim OA-190 whose pilot is AI and whose
        // current pilot state is AIPilotTakeoffState: roll = native + w x (clamp(-RollGainPerDeg x bank - RateGainPerDegS x p, -1, 1) - native),
        // w = max(Fade(radarAlt; FadeRadarAlt), Fade(IAS; FadeIas)) with each fade 0 at or above its gate limit (MaxRadarAlt / MaxIas). Pitch,
        // yaw and throttle are never written by the assist. The power schedule (own switch, default off) caps only the throttle input.
        public static class AiTakeoffAssist
        {
            public const bool InDesign = OA190Names.AiTakeoffAssistInDesign;
            /// <summary>Default of [Features] AiTakeoffAssist (design runtime.components.AiTakeoffAssist.enabled).</summary>
            public const bool AssistDefaultOn = OA190Names.AiTakeoffAssistEnabled;
            public const float RollGainPerDeg = OA190Names.AiTakeoffAssistRollGainPerDeg;
            public const float RateGainPerDegS = OA190Names.AiTakeoffAssistRateGainPerDegS;
            public const float MaxRadarAlt = OA190Names.AiTakeoffAssistMaxRadarAlt;
            public const float FadeRadarAltStart = OA190Names.AiTakeoffAssistFadeRadarAltStart;
            public const float FadeRadarAltEnd = OA190Names.AiTakeoffAssistFadeRadarAltEnd;
            public const float MaxIas = OA190Names.AiTakeoffAssistMaxIas;
            public const float FadeIasStart = OA190Names.AiTakeoffAssistFadeIasStart;
            public const float FadeIasEnd = OA190Names.AiTakeoffAssistFadeIasEnd;
            /// <summary>Default of [Features] AiTakeoffPowerSchedule (design powerSchedule.enabled; L70: false = config-only fallback).</summary>
            public const bool PowerScheduleDefaultOn = OA190Names.AiTakeoffPowerScheduleEnabled;
            public const float ShaftPowerCapW = OA190Names.AiTakeoffPowerScheduleShaftPowerCapW;
            public const float CapToIas = OA190Names.AiTakeoffPowerScheduleCapToIas;
            public const float FullAtIas = OA190Names.AiTakeoffPowerScheduleFullAtIas;
            /// <summary>The episode summary is logged when the gate has stayed closed this long without a FilterInputs call (s; covers a take-off
            /// state that stops steering, e.g. no runway usage, AIPilotTakeoffState.cs:123-126). Runtime-chosen: 15 steps at 60 Hz.</summary>
            public const float SilentEndSeconds = 0.25f;
        }

        // ======================================================================================================
        // Prop torque trim (L79; design.json 1.7 runtime.components.PropTorqueTrim; OA190PropTorqueTrim.cs)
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
            public const bool InDesign = OA190Names.PropTorqueTrimInDesign;
            /// <summary>Default of [Features] PropTorqueTrim (design runtime.components.PropTorqueTrim.enabled).</summary>
            public const bool DefaultOn = OA190Names.PropTorqueTrimEnabled;
            public const float RollPowerM3 = OA190Names.PropTorqueTrimRollPowerM3;
            public const float YawPowerM3 = OA190Names.PropTorqueTrimYawPowerM3;
            public const float RollClamp = OA190Names.PropTorqueTrimRollClamp;
            public const float YawClamp = OA190Names.PropTorqueTrimYawClamp;
            public const float LowPassS = OA190Names.PropTorqueTrimLowPassS;
            public const int HandoverMode = OA190Names.PropTorqueTrimHandoverModeId;
            public const float HandoverIasStart = OA190Names.PropTorqueTrimHandoverIasStart;
            public const float HandoverIasEnd = OA190Names.PropTorqueTrimHandoverIasEnd;
            public const float HandoverRadarAltStart = OA190Names.PropTorqueTrimHandoverRadarAltStart;
            public const float HandoverRadarAltEnd = OA190Names.PropTorqueTrimHandoverRadarAltEnd;
            public const float HandoverSlewPerS = OA190Names.PropTorqueTrimHandoverSlewPerS;
            /// <summary>fix-b5 B1 (D71): the yaw term's own handover (design handover.yaw): off while the tailwheel carries load, because the yaw
            /// input also steers the tailwheel (LandingGear.cs:720) and brakes the right main (:551-553). Same law ids / ramp / slew as the roll
            /// handover; without handover.yaw the generator gives the roll values (the 8b64c65e law).</summary>
            public const int HandoverYawMode = OA190Names.PropTorqueTrimHandoverYawModeId;
            public const float HandoverYawIasStart = OA190Names.PropTorqueTrimHandoverYawIasStart;
            public const float HandoverYawIasEnd = OA190Names.PropTorqueTrimHandoverYawIasEnd;
            public const float HandoverYawRadarAltStart = OA190Names.PropTorqueTrimHandoverYawRadarAltStart;
            public const float HandoverYawRadarAltEnd = OA190Names.PropTorqueTrimHandoverYawRadarAltEnd;
            public const float HandoverYawSlewPerS = OA190Names.PropTorqueTrimHandoverYawSlewPerS;
            /// <summary>Floor on qbar (Pa) in the two divisions. Runtime-chosen = the b5 roll lane model (fixes.py max(qbar, 1)); at that qbar
            /// both terms sit on their clamps and the handover weight is 0 below the speed gate.</summary>
            public const float MinQbarPa = 1f;
            /// <summary>The FilterInputs postfix applies nothing when the last physics-step capture is older than this (s): a prop whose
            /// FixedUpdate stopped (destroyed / disabled part) cannot leave a stale term. Runtime-chosen: 15 steps at 60 Hz.</summary>
            public const float StaleSeconds = 0.25f;
            /// <summary>The summary line is logged this long after the first application (s), or earlier at teardown / switch off.</summary>
            public const float SummaryDelay = 60f;
            /// <summary>Weight-on-wheel compression fraction threshold used by OA190PropTorqueTrim.GetGearContact for OA190AiLandingAssist
            /// (read-only helper; does not alter PropTorqueTrim behaviour).</summary>
            public const float TailWheelWeightOnWheelFraction = 0.02f;
        }

        // ======================================================================================================
        // Physics read-back (L71 record; OA190PhysicsReadback.cs)
        // ======================================================================================================
        // One log line per locally simulated OA-190, ReadbackDelaySteps physics steps after the first complex-physics step (after the L55
        // tensor write): root and spinner Rigidbody mass, inertiaTensor, inertiaTensorRotation, maxAngularVelocity, Time.fixedDeltaTime and the
        // spinner prop-axis torque cap I_ax x maxAngularVelocity / fixedDeltaTime (L71: about 7.5-8.0 kN m against P / omega up to 12 kN m).
        public static class PhysicsReadback
        {
            /// <summary>Physics steps after the first Local step before the read-back (runtime-chosen: 2, after the spawn preset frame).</summary>
            public const int ReadbackDelaySteps = 2;
        }

        // ======================================================================================================
        // Contact exclusion / ejection clearance   design.json runtime.components.OA190ContactExclusion / OA190HatchEjectClearance
        // ======================================================================================================
        public static class Contacts
        {
            /// <summary>"re-applied every 2 s (Tu-160 runtime pattern)": here a census of the own collider set every 2 s; a full
            /// rebuild only when it changed (incremental), plus the lifecycle triggers.</summary>
            public const float CensusInterval = 2f;
            /// <summary>Pair pruning margin: own hulls whose bounds are within 0.1 m are paired (design.json runtime.components.
            /// OA190ContactExclusion.rule "within 0.1 m (PhysX contact offset margin)"; was 0.5 = the AeroPart.CheckAttachment drift).</summary>
            public const float PruneMargin = 0.1f;
            /// <summary>Release margin for detached parts: PhysX default contact offset 0.01 m (skill runtime-companion.md).</summary>
            public const float ReleaseMargin = 0.01f;
            /// <summary>Tracked pairs re-asserted per FixedUpdate (OA190ContactExclusion.rule "bounded 256-pair round-robin backstop";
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
            /// OA190HatchEjectClearance: "PilotDismounted colliders against own hulls for 3 s after an in-flight bail-out").</summary>
            public const float BailOutClearanceWindow = 3f;
        }

    }
}
