// PB264Config: every tunable of the PB-264 runtime, with its derivation and the design.json path it comes from.
// Synced: design.json schema.version "1.18" (generated "inputs-sha256:ae5e71dbc74631c7", SHA-256 b6056f73...072d); tools/sync_check.py 0 mismatches.
// First synced (r1 / r2) with Design/design.json 1.1 (PB-264 design 1.1, round r1; generated "inputs-sha256:55737eeb686abd4d",
// SHA-256 b85ee46a...32cd). Round r2 (lane L) ported the MC-36 fork shape: sets 0-4 (Full, Fwd, Aft, LaserDorsal, LaserVentral),
// MFD station boxes / diagram / DSO laser-defence page, no HUD apps (runtime.not_reproduced: reverser, powered lift). The
// Reverse section below is the dormant forked reverse (PB-264 ReverseThrust 0, runtime.not_reproduced.PropReverse; r5b L33:
// [Features] PropReverse defaults to false, so the force path never runs unless a user sets it true); SpawnPreset
// keeps the fork's ratios (rpm ratio 1.0, AoA floor -1 deg, blade section 0.75 L, 1 apply frame: aircraft-independent) with the
// disc radius re-derived to the PB-264's 2.0 m bladeLength (r2; r5 m-8: the design status text "constants still MC-36's" is stale).
// Re-sync values here (one place) when the design changes; "runtime-chosen" values have no design.json entry (derivation in the
// comment). Check: Source/Runtime/tools/sync_check.py.
// Feature switches (on/off) are BepInEx config entries (PB264Plugin); numeric tunables are compile-time constants here so
// that a shipped DLL always behaves as the design says.
//
using UnityEngine;

namespace PB264Runtime
{
    // partial: the cockpit UI module keeps its layout/refresh tunables in UI/PB264Config.HudUi.cs (same class, one config).
    public static partial class PB264Config
    {
        // ======================================================================================================
        // Identity                                                                       design.json identity / runtime.assembly
        // ======================================================================================================
        public const string PluginGuid = "pb264.runtime";        // runtime.assembly.BepInPlugin.GUID
        public const string PluginName = "PB264.Runtime";        // assembly name (runtime.assembly.name)
        public const string PluginVersion = "0.7.4";
        public const string HarmonyId = "pb264.runtime";         // runtime.assembly.harmony_id
        public const string DefinitionKey = PB264Names.DefinitionKey; // runtime.assembly.gate: UnitDefinition.jsonKey == "PB264"
        public const string BlueprinterGuid = "com.nikkorap.blueprinter"; // skill runtime-companion.md "Plugin shape"

        // ======================================================================================================
        // Prop reverse (forked, dormant)  [Features] PropReverse default false (L33). The PB-264 design has no reverse
        // (propulsion.reverse "none", runtime.not_reproduced.PropReverse); the // .keys below name the MC-36 fork's record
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
            /// <summary>Blade pitch within this of PitchDeg counts as feathered (telemetry PB264Engine.Feathered and the verbose
            /// "feathered" line only; no control use). Runtime-chosen (r6).</summary>
            public const float FeatheredToleranceDeg = 1f;
        }

        // ======================================================================================================
        // Air-spawn prop preset (D-PROP)                design.json runtime.components.PB264PropSpawnPreset (post-QA-r2)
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
            /// <summary>Blade tip radius fallback when the prop's blade list is unreadable: design.json 1.1 propulsion.engines[].
            /// ConstantSpeedProp.bladeLength 2.0 m (= propDisc_collider.radius). sync_check compares both (r2; was MC-36's 2.576).</summary>
            public const float PropDiscRadius = 2.0f;
        }

        // ======================================================================================================
        // Contact exclusion / ejection clearance   design.json runtime.components.PB264ContactExclusion / PB264HatchEjectClearance
        // ======================================================================================================
        public static class Contacts
        {
            /// <summary>"re-applied every 2 s (Tu-160 runtime pattern)": here a census of the own collider set every 2 s; a full
            /// rebuild only when it changed (incremental), plus the lifecycle triggers.</summary>
            public const float CensusInterval = 2f;
            /// <summary>Pair pruning margin: own hulls whose bounds are within 0.1 m are paired (design.json runtime.components.
            /// PB264ContactExclusion.rule "within 0.1 m (PhysX contact offset margin)"; was 0.5 = the AeroPart.CheckAttachment drift).</summary>
            public const float PruneMargin = 0.1f;
            /// <summary>Release margin for detached parts: PhysX default contact offset 0.01 m (skill runtime-companion.md).</summary>
            public const float ReleaseMargin = 0.01f;
            /// <summary>Tracked pairs re-asserted per FixedUpdate (PB264ContactExclusion.rule "bounded 256-pair round-robin backstop";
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
            /// PB264HatchEjectClearance: "PilotDismounted colliders against own hulls for 3 s after an in-flight bail-out").</summary>
            public const float BailOutClearanceWindow = 3f;
        }

        // ======================================================================================================
        // MFD (tac screen)                                     design.json bay.sets (0-4) + lead brief r2 (laser-defence page)
        // ======================================================================================================
        public static class Hud
        {
            /// <summary>PB264WeaponStationApp x5 set indices, one box per design set: [0] Full, [1] Fwd, [2] Aft, [3] Dorsal Laser,
            /// [4] Ventral Laser (bay.sets[].index; labels from the live HardpointSet.name).</summary>
            public static readonly int[] WeaponStationAppSets = { PB264Names.SetFull, PB264Names.SetFwd, PB264Names.SetAft, PB264Names.SetLaserDorsal, PB264Names.SetLaserVentral };
            /// <summary>PB264HardpointDiagramApp: pips per bay display (a Full load of 500 lb bombs is 12; scaled above the count).</summary>
            public const int DiagramPips = 12;
        }

    }
}
