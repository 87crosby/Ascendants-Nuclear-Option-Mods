// TU95Config: every compile-time constant of the Tu-95 runtime 0.1.0, with its derivation. Design numbers are NOT copied here: they
// forward the generated TU95Names constants (tools/make_names.py from Design/design.json). "Runtime-chosen" values have no design
// entry (derivation in the comment). User-tunable values (feature switches, the contact margin, the jam threshold, part-key lists)
// are BepInEx config entries bound in TU95Plugin.Awake; their documented defaults are listed in RUNTIME.md section 3.
// R1a: wing mechanization (LEVCON / LE flap jam) dropped (design.json runtime.dropped); Feather + SpawnPreset added (PB-264 ports).
// Fork history: CI-109's Supercharger, GroundPitchClamp, LoadoutGuard, SpawnPreset / SpawnTrim, PropForcePoint, AiTakeoffAssist,
// PropTorqueTrim and PhysicsReadback sections were removed with their features (Tu-95 runtime lane, round 2, 2026-12-01).
namespace TU95Runtime
{
    public static partial class TU95Config
    {
        // ======================================================================================================
        // Identity
        // ======================================================================================================
        public const string PluginGuid = "tu95.runtime";
        public const string PluginName = "TU95.Runtime";
        /// <summary>Tu-95 runtime release 0.1.5 (one version across runtime, QA harness and csproj).</summary>
        public const string PluginVersion = "0.2.1";
        public const string HarmonyId = "tu95.runtime";
        public const string DefinitionKey = TU95Names.DefinitionKey;
        /// <summary>Blueprinter GUID (skill runtime-companion.md "Plugin shape").</summary>
        public const string BlueprinterGuid = "com.nikkorap.blueprinter";

        // ======================================================================================================
        // Root inertia tensor (design.json mass.rootInertiaTensor; TU95RootInertia.cs)
        // ======================================================================================================
        // Postfix Aircraft.SetComplexPhysics (after the native ResetCenterOfMass) and UnitPart.ModifyMass on the root body, plus a per-step
        // backstop while locally simulated in complex physics; SetSimplePhysics (native ResetInertiaTensor) is left native (merged body).
        public static class RootInertia
        {
            public const bool Explicit = TU95Names.RootInertiaExplicit;
            public const float Pitch = TU95Names.RootInertiaPitch;
            public const float Yaw = TU95Names.RootInertiaYaw;
            public const float Roll = TU95Names.RootInertiaRoll;
            public const float RotX = TU95Names.RootInertiaRotX;
            public const float RotY = TU95Names.RootInertiaRotY;
            public const float RotZ = TU95Names.RootInertiaRotZ;
            public const float RotW = TU95Names.RootInertiaRotW;
            /// <summary>Relative per-axis mismatch that counts as "changed". Runtime-chosen: 1e-4 is far above float round-off of a
            /// stored value and far below any physical change.</summary>
            public const float RelTol = 1e-4f;
            /// <summary>Rotation mismatch (deg) that counts as changed. Runtime-chosen.</summary>
            public const float RotTolDeg = 0.01f;
            /// <summary>Second log line of the applied tensor, this long after the first apply.</summary>
            public const float SecondLogDelay = 60f;
            /// <summary>Per-step backstop: compare the root tensor with the design every N FixedUpdates (1 = every step; one
            /// Vector3 + Quaternion read, well under 1 us). Runtime-chosen.</summary>
            public const int BackstopEverySteps = 1;
        }

        // ======================================================================================================
        // Contact exclusion / ejection clearance (TU95Contacts.cs; design.json runtime.components.contactExclusion)
        // ======================================================================================================
        public static class Contacts
        {
            /// <summary>Census of the own collider set every 2 s; a full rebuild only when it changed (incremental), plus the
            /// lifecycle triggers (Tu-160 / CI-109 pattern).</summary>
            public const float CensusInterval = 2f;
            /// <summary>Default pair pruning margin (m): own hulls whose root-frame AABBs come within it are paired (design.json
            /// "generic root-frame AABB, margin 0.1 m"; MiG-31BM 0.1.53, Su-35 Runtime106). The live value is the config entry
            /// [Physics] AttachedContactMargin, resolved by TU95ContactLogic.ResolveMargin (clamp 0.01-0.5, NaN -> 0.1).</summary>
            public const float PruneMargin = TU95ContactLogic.DefaultMargin;
            /// <summary>Release margin for detached parts: PhysX default contact offset 0.01 m (skill runtime-companion.md).</summary>
            public const float ReleaseMargin = 0.01f;
            /// <summary>Tracked pairs re-asserted per FixedUpdate (bounded round-robin backstop; ~0.1 us per GetIgnoreCollision,
            /// skill runtime-companion.md MiG-31BM measurement: about 26 us per step at 256).</summary>
            public const int BackstopPairsPerStep = 256;
            /// <summary>Detached-pair release checks per FixedUpdate.</summary>
            public const int ReleaseChecksPerStep = 32;
            /// <summary>Seconds an ejected canopy keeps being cleared against the airframe. Runtime-chosen (Su-35 EjectionClearance
            /// arms for 5 s from StartEjectionSequence; the canopy itself fires within fireTime 0.2 s, donor facts).</summary>
            public const float CanopyClearanceWindow = 5f;
            /// <summary>The full canopy x airframe pass runs when the ejection collider becomes active, at the latest this long after
            /// arming. The ejection sequence (Aircraft.StartEjectionSequence) reaches Canopy.Eject first; 1.0 s covers it. Runtime-chosen.</summary>
            public const float CanopyArmMaxDelay = 1.0f;
            /// <summary>Bail-out without a seat on the ground stays native (skill runtime-companion.md "Ejection clearance").</summary>
            public const float BailOutMinRadarAlt = 2f;
            /// <summary>Seconds an ejected seat / pilot keeps being cleared against the own hulls. Runtime-chosen (3 s at 1.5 m rail
            /// end and ~20 m/s seat speed is far beyond the airframe).</summary>
            public const float BailOutClearanceWindow = 3f;
            /// <summary>Airborne forward-cockpit ventral bail-out (real Tu-95 downward entry/escape hatch, D70b): ground / low-speed
            /// bail-outs (&lt; 10 m/s or radarAlt &lt;= 25 m) and the aft tail-gunner cabin (local z &lt;= 0) stay 100 % native.</summary>
            public const float BailOutVentralMinSpeed = 10f;
            public const float BailOutVentralMinRadarAlt = 25f;
            /// <summary>Ventral drop from cockpitPart.transform.position along aircraft-down (3.0 m clears the -1.4 m keel by 1.25 m).</summary>
            public const float BailOutVentralDropM = 3.0f;
            /// <summary>Lateral stagger by Pilot.exitDirection (+-0.8 m: keeps LookRotation non-degenerate and separates Commander/CoPilot while staying 5.5 m inboard of the PropIn hubs).</summary>
            public const float BailOutVentralSideM = 0.8f;
            /// <summary>Net downward exit speed added along aircraft-down (m/s); cancels Setup's +2 m/s world-up so delta stays under PilotDismounted.TooMuchForce (8.33 m/s/step).</summary>
            public const float BailOutVentralDownSpeed = 5.0f;
            public const float BailOutNativeUpSpeed = 2.0f;
            /// <summary>Minimum transform.up.y to treat the aircraft as upright and drop along -transform.up (else drop along -Vector3.up).</summary>
            public const float BailOutUprightMinUpY = 0.2f;
        }

        // ======================================================================================================
        // Joint solver iterations (TU95JointSolver.cs; MC-36 SetComplexPhysics pattern, D70b)
        // ======================================================================================================
        // Native AeroPart.CreateJoints sets solverIterations = 32 only on parts that own a PartJoint, leaving the root CentreBody at
        // Unity's default 6 and leaving solverVelocityIterations = 1 on all 57 bodies (Pass 1 dmg-flex: 26.49 mm sustained at 2.58 g).
        public static class JointSolver
        {
            public const int Default = 96;
            public const int DefaultVelocity = 8;
            public const int Min = 1;
            public const int Max = 255;
            public const string Env = "TU95_SOLVER";
            public const string EnvVelocity = "TU95_SOLVER_VEL";
        }

        // ======================================================================================================
        // Auto-feather (TU95Propulsion.cs; PB-264 r6 values, design.json propulsion.perDisc pitchMax 88)
        // ======================================================================================================
        public static class Feather
        {
            /// <summary>Feather pitch (deg) = design perDisc.pitchMax 88 (PB-264 constant "feather pitch"): the runtime raises bladeMinPitch to it.</summary>
            public const float PitchDeg = 88f;
            /// <summary>Feather ramp (deg/s). PB-264 r6 (20); the native pitchRate is 15 deg/s on the Tu-95 discs.</summary>
            public const float RateDegPerSec = 20f;
            /// <summary>Seconds of continuous power loss before feathering (PB-264 0.5 s).</summary>
            public const float Delay = 0.5f;
            /// <summary>TurbineEngine.Update runs the engine only above this air density (native constant).</summary>
            public const float MinAirDensity = 0.2f;
            public const float FeatheredToleranceDeg = 1f;
        }

        // ======================================================================================================
        // Air-spawn prop preset (TU95PropSpawnPreset.cs; PB-264 values)
        // ======================================================================================================
        public static class SpawnPreset
        {
            public const float RpmRatio = 1.0f;
            public const float AoaMinDeg = -1.0f;
            public const float BladeSectionRadiusFraction = 0.75f;
            public const int ApplyFrames = 1;
            /// <summary>Last-resort blade length (m) = design propulsion.perDisc.bladeLength 2.8.</summary>
            public const float PropDiscRadius = 2.8f;
        }

        // ======================================================================================================
        // CI-109 prop features ported in R1a (TU95PropForcePoint / TU95PropTorqueTrim / TU95AiTakeoffAssist; logic TU95PropLogic.cs).
        // design.json v1.0 has no runtime.components entry for them: InDesign = true here is the runtime lane's R1a choice (FORK-REPORT s6);
        // the design lane should add the entries (R1a report open item). Values: CI-109 unless marked Tu-95.
        // ======================================================================================================
        public static class PropForcePoint
        {
            /// <summary>ON: complex physics then matches the native simple physics (whole prop force at the CoM); 4 props 6-9 m ahead of the
            /// CoM make the native in-plane force a pitch / yaw destabiliser (CI-109 L64 cause). R1b smoke: hands-off nz scatter, A/B by cfg.</summary>
            public const bool DefaultOn = true;
        }

        public static class AiTakeoffAssist
        {
            public const bool InDesign = true;
            public const bool AssistDefaultOn = true;
            public const float RollGainPerDeg = 0.15f;
            public const float RateGainPerDegS = 0.04f;
            public const float MaxRadarAlt = 10.0f;
            public const float FadeRadarAltStart = 5.0f;
            public const float FadeRadarAltEnd = 10.0f;
            /// <summary>Tu-95: V_R 75 m/s (fbw.takeoffSpeed_mps): full authority to 65 m/s, faded out by 75 (CI-109 used the same 65-75).</summary>
            public const float MaxIas = 75.0f;
            public const float FadeIasStart = 65.0f;
            public const float FadeIasEnd = 75.0f;
            public const bool PowerScheduleDefaultOn = false;
            /// <summary>Tu-95 PROVISIONAL: per-engine shaft-power cap of the (off) power schedule, 50 % of 14 MW.</summary>
            public const float ShaftPowerCapW = 7.0e6f;
            public const float CapToIas = 50.0f;
            public const float FullAtIas = 75.0f;
            public const float SeaLevelDensity = 1.225f;
            public const float SilentEndSeconds = 0.25f;
        }

        public static class PropTorqueTrim
        {
            public const bool InDesign = true;
            /// <summary>ON: with route B contra discs the summed torque is near zero, so the term is near zero (R1a task); it answers an
            /// asymmetric disc failure. Off = native.</summary>
            public const bool DefaultOn = true;
            /// <summary>Tu-95 PROVISIONAL roll / yaw control powers (m3 = moment per unit input per Pa of qbar): S 289.9 m2 x b 50.04 m x
            /// dCl/d(input) ~0.05 (ailerons) / dCn/d(input) ~0.03 (rudder). CI-109 had 5.9 / 3.7. Only scales a near-zero term.</summary>
            public const float RollPowerM3 = 725f;
            public const float YawPowerM3 = 435f;
            public const float RollClamp = 0.6f;
            public const float YawClamp = 0.5f;
            public const float LowPassS = 1.5f;
            public const int HandoverMode = 1;              // TU95PropTorqueTrimLogic speed gate ("ias")
            public const string HandoverModeName = "ias";
            public const float HandoverIasStart = 20.0f;
            public const float HandoverIasEnd = 30.0f;
            public const float HandoverRadarAltStart = 0.0f;
            public const float HandoverRadarAltEnd = 0.0f;
            public const float HandoverSlewPerS = 0.0f;
            /// <summary>Yaw term off while the nose wheel carries load (the yaw input steers it): IAS 45-55 m/s (CI-109 fix-b5 B1 values).</summary>
            public const int HandoverYawMode = 1;
            public const string HandoverYawModeName = "ias";
            public const float HandoverYawIasStart = 45.0f;
            public const float HandoverYawIasEnd = 55.0f;
            public const float HandoverYawRadarAltStart = 0.0f;
            public const float HandoverYawRadarAltEnd = 0.0f;
            public const float HandoverYawSlewPerS = 0.0f;
            public const float MinQbarPa = 1f;
            public const float StaleSeconds = 0.25f;
            public const float SummaryDelay = 60f;
        }

        // ======================================================================================================
        // Vapour points (TU95VaporPoints.cs)
        // ======================================================================================================
        public static class VaporPoints
        {
            /// <summary>Default table "point>owner part key": the donor VaporEffect wingtip vortices (Multirole1 wingtip_X/wingtipvortex_X,
            /// Design/donor/multirole1-facts.md) ride the part that carries the tip (design.json WingOuter_X role "tip vortex").</summary>
            public const string DefaultTable = "wingtipvortex_L>WingOuter_L;wingtipvortex_R>WingOuter_R";
        }
    }
}
