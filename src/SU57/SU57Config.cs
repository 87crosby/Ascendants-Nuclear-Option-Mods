// SU57Config: every compile-time constant of the Su-57 runtime 0.1.0, with its derivation. Design numbers are NOT copied here: they
// forward the generated SU57Names constants (tools/make_names.py from Design/design.json). "Runtime-chosen" values have no design
// entry (derivation in the comment). User-tunable values (feature switches, the contact margin, the jam threshold, part-key lists)
// are BepInEx config entries bound in SU57Plugin.Awake; their documented defaults are listed in RUNTIME.md section 3.
// Fork history: CI-109's Supercharger, GroundPitchClamp, LoadoutGuard, SpawnPreset / SpawnTrim, PropForcePoint, AiTakeoffAssist,
// PropTorqueTrim and PhysicsReadback sections were removed with their features (Su-57 runtime lane, round 2, 2026-12-01).
namespace SU57Runtime
{
    public static partial class SU57Config
    {
        // ======================================================================================================
        // Identity
        // ======================================================================================================
        public const string PluginGuid = "su57.runtime";
        public const string PluginName = "SU57.Runtime";
        /// <summary>Su-57 runtime release 0.1.9 with reduced rear-view afterburner glare.</summary>
        public const string PluginVersion = "0.2.1";
        public const string HarmonyId = "su57.runtime";
        public const string DefinitionKey = SU57Names.DefinitionKey;
        /// <summary>Blueprinter GUID (skill runtime-companion.md "Plugin shape").</summary>
        public const string BlueprinterGuid = "com.nikkorap.blueprinter";

        // ======================================================================================================
        // Root inertia tensor (design.json mass.rootInertiaTensor; SU57RootInertia.cs)
        // ======================================================================================================
        // Postfix Aircraft.SetComplexPhysics (after the native ResetCenterOfMass) and UnitPart.ModifyMass on the root body, plus a per-step
        // backstop while locally simulated in complex physics; SetSimplePhysics (native ResetInertiaTensor) is left native (merged body).
        public static class RootInertia
        {
            public const bool Explicit = SU57Names.RootInertiaExplicit;
            public const float Pitch = SU57Names.RootInertiaPitch;
            public const float Yaw = SU57Names.RootInertiaYaw;
            public const float Roll = SU57Names.RootInertiaRoll;
            public const float RotX = SU57Names.RootInertiaRotX;
            public const float RotY = SU57Names.RootInertiaRotY;
            public const float RotZ = SU57Names.RootInertiaRotZ;
            public const float RotW = SU57Names.RootInertiaRotW;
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
        // Contact exclusion / ejection clearance (SU57Contacts.cs; design.json runtime.components.contactExclusion)
        // ======================================================================================================
        public static class Contacts
        {
            /// <summary>Census of the own collider set every 2 s; a full rebuild only when it changed (incremental), plus the
            /// lifecycle triggers (Tu-160 / CI-109 pattern).</summary>
            public const float CensusInterval = 2f;
            /// <summary>Default pair pruning margin (m): own hulls whose root-frame AABBs come within it are paired (design.json
            /// "generic root-frame AABB, margin 0.1 m"; MiG-31BM 0.1.63, Su-35 Runtime106). The live value is the config entry
            /// [Physics] AttachedContactMargin, resolved by SU57ContactLogic.ResolveMargin (clamp 0.01-0.5, NaN -> 0.1).</summary>
            public const float PruneMargin = SU57ContactLogic.DefaultMargin;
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
        }

        // ======================================================================================================
        // Wing mechanization jam (SU57WingMechanization.cs)
        // ======================================================================================================
        public static class WingMechanization
        {
            /// <summary>Default part-key patterns whose ControlSurface / HighLiftDevice jam on their own damage (L10: LEVCON =
            /// ControlSurface, LE flaps = HighLiftDevice; design.json parts LEVCON_X, LEFlapIn_X, LEFlapOut_X).</summary>
            public const string DefaultKeys = "LEVCON;LEFlap";
            /// <summary>Default jam threshold in hit points (MiG-31 R083 slat rule; FS-41 animated surfaces stop below 30 HP).</summary>
            public const float DefaultJamHitPoints = SU57JamLogic.DefaultJamHitPoints;
        }

        // ======================================================================================================
        // Vapour points (SU57VaporPoints.cs)
        // ======================================================================================================
        public static class VaporPoints
        {
            /// <summary>Default table "point>owner part key": the donor VaporEffect wingtip vortices (Multirole1 wingtip_X/wingtipvortex_X,
            /// Design/donor/multirole1-facts.md) ride the part that carries the tip (design.json WingOuter_X role "tip vortex").</summary>
            public const string DefaultTable = "wingtipvortex_L>WingOuter_L;wingtipvortex_R>WingOuter_R";
        }
    }
}
