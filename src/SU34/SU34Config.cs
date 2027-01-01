// SU34Config: identity and compile-time settings for the Su-34 runtime.
// Design numbers are NOT copied here: they forward the generated SU34Names constants (tools/make_names.py from Design/design.json, or the
// contract fallback); tools/sync_check.py fails when a forwarded constant gets its own literal. "Runtime-chosen" values have no design
// entry (derivation in the comment). Feature switches and the contact margin are BepInEx config entries (SU34Plugin), every other
// tunable is a constant so that a shipped DLL always behaves as the design says.
// Prop / taildragger / supercharger / AI take-off / spawn-preset sections of the CI-109 fork were removed (RUNTIME.md section 2).
namespace SU34Runtime
{
    public static partial class SU34Config
    {
        // ---- identity (RUNTIME.md section 3) ----
        public const string PluginGuid = "su34.runtime";
        public const string PluginName = "SU34.Runtime";
        public const string PluginVersion = "0.2.3";
        public const string HarmonyId = "su34.runtime";
        public const string DefinitionKey = SU34Names.DefinitionKey;
        /// <summary>Hard dependency (RUNTIME.md feature 1; skill runtime-companion.md "Plugin shape").</summary>
        public const string BlueprinterGuid = "com.nikkorap.blueprinter";

        // ---- root inertia (design mass.rootInertiaTensor; SU34RootInertia.cs) ----
        public static class RootInertia
        {
            public const bool Explicit = SU34Names.RootInertiaExplicit;
            public const float Pitch = SU34Names.RootInertiaPitch;
            public const float Yaw = SU34Names.RootInertiaYaw;
            public const float Roll = SU34Names.RootInertiaRoll;
            public const float RotX = SU34Names.RootInertiaRotX;
            public const float RotY = SU34Names.RootInertiaRotY;
            public const float RotZ = SU34Names.RootInertiaRotZ;
            public const float RotW = SU34Names.RootInertiaRotW;
            /// <summary>Relative per-axis mismatch that counts as "changed". Runtime-chosen: far above float round-off, far below a physical change.</summary>
            public const float RelTol = 1e-4f;
            /// <summary>Rotation mismatch (deg) that counts as changed. Runtime-chosen.</summary>
            public const float RotTolDeg = 0.01f;
            /// <summary>Second log line of the applied tensor this long after the first apply (s).</summary>
            public const float SecondLogDelay = 60f;
            /// <summary>Per-step backstop: compare every N FixedUpdates (1 = every step). Runtime-chosen.</summary>
            public const int BackstopEverySteps = 1;
        }

        // ---- physics read-back (SU34PhysicsReadback.cs) ----
        public static class PhysicsReadback
        {
            /// <summary>Physics steps after the first Local step before the one read-back line (after the root-tensor write). Runtime-chosen.</summary>
            public const int ReadbackDelaySteps = 2;
        }

        // ---- contact exclusion / ejection clearance (SU34Contacts.cs; RUNTIME.md features 4-5) ----
        public static class Contacts
        {
            /// <summary>[Physics] AttachedContactMargin default (m): own hulls whose root-frame AABBs come within it are paired (RUNTIME.md section 5).</summary>
            public const float DefaultMargin = 0.1f;
            /// <summary>Clamp of the configured margin (RUNTIME.md section 5: 0.01-0.5; NaN or infinite gives DefaultMargin).</summary>
            public const float MinMargin = 0.01f, MaxMargin = 0.5f;
            /// <summary>Census of the own collider set (s); a full rebuild only when it changed.</summary>
            public const float CensusInterval = 2f;
            /// <summary>Release margin for detached parts: PhysX default contact offset 0.01 m (skill runtime-companion.md).</summary>
            public const float ReleaseMargin = 0.01f;
            /// <summary>Tracked pairs re-asserted per FixedUpdate (bounded backstop; ~0.12 us per pair, estimate).</summary>
            public const int BackstopPairsPerStep = 256;
            /// <summary>Detached-pair release checks per FixedUpdate.</summary>
            public const int ReleaseChecksPerStep = 32;
            /// <summary>Seconds a jettisoned hatch keeps being cleared against the airframe. Runtime-chosen.</summary>
            public const float CanopyClearanceWindow = 3f;
            /// <summary>The full hatch x airframe pass runs when the ejection collider activates, at the latest this long after Eject.</summary>
            public const float CanopyArmMaxDelay = 0.1f;
            /// <summary>Su-35 Runtime107 EjectionClearance window after StartEjectionSequence (s): hatches cleared when their collider activates.</summary>
            public const float EjectionArmWindow = 5f;
            /// <summary>A seatless bail-out is cleared only in flight (ground bail-outs stay native, skill runtime-companion.md).</summary>
            public const float BailOutMinRadarAlt = 2f;
            /// <summary>Seconds an ejected seat / crew member keeps being cleared against the own hulls.</summary>
            public const float SeatClearanceWindow = 3f;
        }

        // ---- instruments and screens (SU34Instruments.cs / SU34Screens.cs; Tu-160 pattern) ----
        public static class Cockpit
        {
            /// <summary>Instrument refresh period (s): every frame up to 60 a second, like the game's own screens.</summary>
            public const float RefreshPeriod = 0.015f;
            /// <summary>Screen build budget per frame (ms; RUNTIME.md section 4). At least one due screen is built per frame.</summary>
            public const double ScreenBudgetMs = 0.4;
            /// <summary>Over-g light: the design positive limit (U4) and a negative limit (estimate, runtime-chosen).</summary>
            public const float OverGPositive = SU34Names.GLimit;
            public const float OverGNegative = -3f;
            /// <summary>Critical-AoA light (deg). Runtime-chosen estimate for the FBW-limited Flanker family (Su-35 FBW alpha limit ~24-26).</summary>
            public const float AoACriticalDeg = 24f;
            /// <summary>Gear-up warning below this IAS (m/s; 300 km/h, estimate) with radar altitude &lt; 300 m and not climbing.</summary>
            public const float GearWarnSpeed = 83.3f;
            /// <summary>Low-fuel light (fuel level fraction).</summary>
            public const float FuelLowLevel = 0.15f;
            /// <summary>Pedestal page cycle (s): ENG/SYS and DMG alternate while any part is damaged; a new damage state shows DMG for DmgHoldSeconds.</summary>
            public const float PedCycleSeconds = 8f;
            public const float DmgHoldSeconds = 15f;
            /// <summary>Damage-page plan binding: a live part binds to the nearest plan centre within this distance (m). Runtime-chosen.</summary>
            public const float PlanBindMaxDistance = 1.0f;
        }

        // ---- AI-only takeoff & landing flight assist (SU34AiFlightAssist.cs; 0.1.4) ----
        public static class AiFlightAssist
        {
            /// <summary>Reference mass (kg) and minimum rotation speed floor (m/s) for mass-scaled rotation gating.</summary>
            public const float RefMassKg = 36000f;
            public const float RotSpeedFactor = 0.74f;
            public const float MinRotSpeed = 72f;
            /// <summary>Takeoff tailstrike pitch ceiling (deg) below LowAltM (tailstrike angle is 13.2 deg), and climbout ceiling up to ClimbAltM.</summary>
            public const float LowAltM = 15f;
            public const float LowPitchCapDeg = 10.2f;
            public const float ClimbAltM = 75f;
            public const float ClimbPitchCapDeg = 14.5f;
            /// <summary>Landing flare guard altitude (m) and maximum nose-up flare pitch (deg) below 10 m AGL.</summary>
            public const float FlareAltM = 16f;
            public const float MaxFlarePitchDeg = 10.5f;
            /// <summary>Gear deployment airspeed threshold (m/s) during Turning_to_Final and touchdownTime window (s) for approach speed brake bleed.</summary>
            public const float FinalTurnGearSpeed = 145f;
            public const float ApproachBleedWindowSec = 18f;
            public const float ApproachBleedExcessMs = 12f;
            public const float FinalTurnBleedExcessMs = 22f;
            /// <summary>Post-FBW wings-level roll hold gains and radar-altitude fade bands (fixes AutopilotPlane zero bank below 1 m).</summary>
            public const float RollGainPerDeg = 0.15f;
            public const float RateGainPerDegS = 0.04f;
            public const float RollFadeStartM = 5f;
            public const float RollFadeEndM = 10f;
            public const float ApproachRollFadeStartM = 1.5f;
            public const float ApproachRollFadeEndM = 3.0f;
            /// <summary>WeightOnWheel compression fraction threshold (0.01 = 6 mm main / 5 mm nose).</summary>
            public const float WheelContactThreshold = 0.01f;
        }

        // ---- Player takeoff & ground-roll anti-flip stability guard (SU34TakeoffStability.cs; 0.1.5) ----
        public static class TakeoffStability
        {
            /// <summary>Active envelope ceiling (m AGL and m/s IAS) while gear is deployed; 100% inert once gear retracts or above envelope.</summary>
            public const float MaxRadarAltM = 14f;
            public const float MaxAirspeedMs = 130f;
            public const float GroundAltM = 1.2f;
            /// <summary>High-speed nose-wheel steering attenuation band (m/s) and high-speed floor scale.</summary>
            public const float YawFadeStartMs = 22f;
            public const float YawFadeEndMs = 65f;
            public const float YawMinScale = 0.25f;
            /// <summary>Mass-scaled safe rotation speed (68 m/s at 31 t; clamped 58..80 m/s) and pre-rotation pitch cap.</summary>
            public const float RefMassKg = 31000f;
            public const float RefRotSpeedMs = 68f;
            public const float MinRotSpeedMs = 58f;
            public const float MaxRotSpeedMs = 80f;
            public const float PreRotRampBandMs = 16f;
            public const float PreRotMaxPull = 0.35f;
            public const float TakeoffThrottleThreshold = 0.45f;
            /// <summary>Ground tailstrike &amp; initial liftoff AoA ceilings (tailstrike is 13.2 deg).</summary>
            public const float GroundPrePitchCapDeg = 10.2f;
            public const float GroundPostPitchCapDeg = 10.6f;
            public const float LiftoffPreAoACapDeg = 14.5f;
            public const float LiftoffPostAoACapDeg = 15.0f;
            public const float ClimbAoACapGainDeg = 8.5f;
            /// <summary>Low-altitude roll-flip protection band (m AGL) and soft bank threshold (deg).</summary>
            public const float RollAltStartM = 2.0f;
            public const float RollAltEndM = 6.0f;
            public const float RollBankSoftDeg = 8.0f;
            public const float RollBankGain = 0.06f;
            public const float RollRateDamp = 0.024f;
            public const float WheelContactThreshold = 0.015f;
        }
    }
}
