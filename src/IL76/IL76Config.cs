// IL76Config: every compile-time constant of the Il-76 runtime 0.1.0, with its derivation. Design numbers are NOT copied here: they
// forward the generated IL76Names constants (tools/make_names.py from Design/design.json). "Runtime-chosen" values have no design
// entry (derivation in the comment). User-tunable values (feature switches, the contact margin, the jam threshold, part-key lists)
// are BepInEx config entries bound in IL76Plugin.Awake; their documented defaults are listed in RUNTIME.md section 3.
// R0b: Tu-95 prop sections (Feather, SpawnPreset, PropForcePoint, PropTorqueTrim) removed; Reverser + Hold added (HC-74 ports).
// Fork history: CI-109's Supercharger, GroundPitchClamp, LoadoutGuard, SpawnPreset / SpawnTrim, PropForcePoint, AiTakeoffAssist,
// PropTorqueTrim and PhysicsReadback sections were removed with their features (Il-76 runtime lane, round 2, 2026-12-01).
namespace IL76Runtime
{
    public static partial class IL76Config
    {
        // ======================================================================================================
        // Identity
        // ======================================================================================================
        public const string PluginGuid = "il76.runtime";
        public const string PluginName = "IL76.Runtime";
        /// <summary>0.2.0 adds live panel dials, engraved legends and green phosphor display pages.</summary>
        public const string PluginVersion = "0.3.2";
        public const string HarmonyId = "il76.runtime";
        public const string DefinitionKey = IL76Names.DefinitionKey;
        /// <summary>Blueprinter GUID (skill runtime-companion.md "Plugin shape").</summary>
        public const string BlueprinterGuid = "com.nikkorap.blueprinter";

        // ======================================================================================================
        // Root inertia tensor (design.json mass.rootInertiaTensor; IL76RootInertia.cs)
        // ======================================================================================================
        // Postfix Aircraft.SetComplexPhysics (after the native ResetCenterOfMass) and UnitPart.ModifyMass on the root body, plus a per-step
        // backstop while locally simulated in complex physics; SetSimplePhysics (native ResetInertiaTensor) is left native (merged body).
        public static class RootInertia
        {
            public const bool Explicit = IL76Names.RootInertiaExplicit;
            public const float Pitch = IL76Names.RootInertiaPitch;
            public const float Yaw = IL76Names.RootInertiaYaw;
            public const float Roll = IL76Names.RootInertiaRoll;
            public const float RotX = IL76Names.RootInertiaRotX;
            public const float RotY = IL76Names.RootInertiaRotY;
            public const float RotZ = IL76Names.RootInertiaRotZ;
            public const float RotW = IL76Names.RootInertiaRotW;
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
        // Contact exclusion / ejection clearance (IL76Contacts.cs; design.json runtime.components.contactExclusion)
        // ======================================================================================================
        public static class Contacts
        {
            /// <summary>Census of the own collider set every 2 s; a full rebuild only when it changed (incremental), plus the
            /// lifecycle triggers (Tu-160 / CI-109 pattern).</summary>
            public const float CensusInterval = 2f;
            /// <summary>Default pair pruning margin (m): own hulls whose root-frame AABBs come within it are paired (design.json
            /// "generic root-frame AABB, margin 0.1 m"; MiG-31BM 0.1.53, Su-35 Runtime106). The live value is the config entry
            /// [Physics] AttachedContactMargin, resolved by IL76ContactLogic.ResolveMargin (clamp 0.01-0.5, NaN -> 0.1).</summary>
            public const float PruneMargin = IL76ContactLogic.DefaultMargin;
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
            /// <summary>Airborne forward-cockpit bail-out through the Il-76 escape hatch (fit x 4.50-5.36, RV19 / L23): ground / low-speed
            /// bail-outs (&lt; 10 m/s or radarAlt &lt;= 25 m) and the aft tail-gunner cabin (local z &lt;= 0) stay 100 % native.</summary>
            public const float BailOutVentralMinSpeed = 10f;
            public const float BailOutVentralMinRadarAlt = 25f;
            /// <summary>Minimum drop from cockpitPart.transform.position along world down when not upright (R1a: the drop is at least
            /// cockpit y - BailOutHatchKeelY + clearance, so it always clears the lowest part box at the hatch).</summary>
            public const float BailOutVentralDropM = 3.0f;
            /// <summary>R1a (RV19): clearance below the lowest part box at the hatch station (generated BailOutHatchKeelY, -2.66 m on v1.0).</summary>
            public const float BailOutHatchClearanceM = 1.25f;
            /// <summary>Lateral stagger by Pilot.exitDirection (+-0.8 m: keeps LookRotation non-degenerate and separates Commander/CoPilot while staying clear of the inner engine intakes).</summary>
            public const float BailOutVentralSideM = 0.8f;
            /// <summary>Net downward exit speed added along aircraft-down (m/s); cancels Setup's +2 m/s world-up so delta stays under PilotDismounted.TooMuchForce (8.33 m/s/step).</summary>
            public const float BailOutVentralDownSpeed = 5.0f;
            public const float BailOutNativeUpSpeed = 2.0f;
            /// <summary>Minimum transform.up.y to treat the aircraft as upright and drop along -transform.up (else drop along -Vector3.up).
            /// fix014: only the fallback when Aircraft.accel is not finite (IL76BailoutLogic.EscapeSide).</summary>
            public const float BailOutUprightMinUpY = 0.2f;

            // ---- fix014 (runtime 0.1.6): radial bail-out clear of the rolling T-tail (run 27 dmg-eject seat_overlaps) ----
            // Run 27 (0.1.3 final pass): spiral dive, pitch -27..-43 deg, roll rate 25-33 deg/s, nz ~0, 177-243 m/s. Crew 1 / 0 took the
            // world-down branch; at pitch -43 deg 68 % of that offset and push ran along the fuselage axis, so they reached the tail
            // station 2.07-2.26 s after the exit only 10-13 m from the axis and the rolling stabiliser swept them (0.07-0.43 m overlaps).
            // Now: escape side from the load factor (belly when nz &gt; +BailOutNzMin, roof when nz &lt; -BailOutNzMin, else world down),
            // made radial (perpendicular to transform.forward), and placed at a radial distance that clears BailOutTailRadiusM +
            // BailOutTailMarginM by the tail station. Kinematic model + sweep: D:/IL76-work/fix014/eject/eject_model.py.
            /// <summary>Radius swept by the furthest part of the T-tail about the fuselage axis (m). design.json fd5ba52f: Stab_L origin
            /// (-4.668, 10.24, -23.32), stab span 17.57 -&gt; tip |x| 8.785, top y 10.24 + 0.30 thickness -&gt; sqrt(8.785^2 + 10.54^2) = 13.72;
            /// fin top 7.115 + 7.1 / 2 = 10.67 and the tail cone are inside it. Rounded up to 13.8.</summary>
            public const float BailOutTailRadiusM = 13.8f;
            /// <summary>Forward edge of the tail band (root z, m): stabiliser root leading edge ~ -20.5 (Stab origin z -23.32, elevator
            /// trailing edge ~ -28.5); -20.0 = earliest arrival, conservative.</summary>
            public const float BailOutTailStationZ = -20.0f;
            /// <summary>Clearance beyond BailOutTailRadiusM required at the tail station (m; fix014 acceptance: &gt;= 2 m).</summary>
            public const float BailOutTailMarginM = 2.0f;
            /// <summary>Crew aft drift against the airframe a = BailOutDriftA0 + BailOutDriftK * speed^2 (m/s^2). Run 27 replay calibrates
            /// the crew drag at k = 5.4e-4 1/m (model tail entry 1.91-2.07 s, observed overlaps 2.07-2.26 s); the runtime uses 6.0e-4
            /// (about 5 % earlier arrival = conservative) and a0 = 0 (airframe thrust minus drag ~ 0 in run 27: dV/dt = g sin(dive)).</summary>
            public const float BailOutDriftK = 6.0e-4f;
            public const float BailOutDriftA0 = 0.0f;
            /// <summary>Adverse radial acceleration allowance (m/s^2): the load factor can change sign after the exit (run 27: nz -0.29 .. +0.38
            /// within 2 s); 0.4 g covers it.</summary>
            public const float BailOutAdverseAccel = 0.4f * 9.81f;
            /// <summary>Longest time (s) the adverse allowance acts: the side is picked from the load factor at the exit, so a wrong-side
            /// load factor is a transient (run 27: sign changes within ~1-2 s); the closing velocity it leaves (a x window) is counted until the
            /// tail station (IL76BailoutLogic.ExitRadius).</summary>
            public const float BailOutAdverseWindowS = 2.0f;
            /// <summary>|nz| (g) above which the load factor picks the escape side (below it gravity is common to crew and airframe).</summary>
            public const float BailOutNzMin = 0.15f;
            /// <summary>Radial exit direction counts as belly (escape hatch placement) when dot(radial, -up) &gt;= this (cos 25.8 deg).</summary>
            public const float BailOutBellyMinDot = 0.9f;
            /// <summary>Degenerate projection threshold for the radial direction (|world down x axis| &lt; 0.25: steep dive / climb).</summary>
            public const float BailOutRadialMinFrac = 0.25f;
            /// <summary>Radial placement cap (m from the fuselage axis) and its radar-altitude cap (fraction of radarAlt, &gt; 25 m gate).</summary>
            public const float BailOutRadialMaxM = 14.0f;
            public const float BailOutRadialMaxAltFrac = 0.5f;
            // ---- fix014b (review): native PilotDismounted.Setup (PilotDismounted.cs:453-456) linecasts BailOutNativeDownCastM straight down
            // (world) from the returned spot (mask ~ExclusionZonesMask: terrain AND the Il-76's own colliders) and moves the crew to the
            // hit point + 1.3 m. A spot that low over the ground (radarAlt 25-30 m) or over the own airframe (roof exit) is undone.
            /// <summary>Length of the native down linecast in Setup (m, PilotDismounted.cs:454). Native fact.</summary>
            public const float BailOutNativeDownCastM = 20f;
            /// <summary>Extra height kept above BailOutNativeDownCastM over the ground (flat-ground estimate radarAlt + spawnOffset.y; the
            /// runtime linecast check below catches sloped ground). Runtime-chosen.</summary>
            public const float BailOutGroundMarginM = 1.5f;
            /// <summary>Tilts (deg, about the fuselage axis, towards the crew member's exit side first, then the other) tried when the native
            /// down linecast from the designed spot would hit something (roof exit over the own canopy, inverted belly exit). Kept below
            /// 90 deg so the load-factor drift still carries the crew away from the axis. Runtime-chosen.</summary>
            public static readonly float[] BailOutTiltDeg = { 20f, 35f, 50f, 65f, 80f };
            /// <summary>Radius step (m) towards the minimum placement when no tilt clears the native down linecast. Runtime-chosen.</summary>
            public const float BailOutRadiusStepM = 2f;
        }

        // ======================================================================================================
        // Joint solver iterations (IL76JointSolver.cs; MC-36 SetComplexPhysics pattern, D70b)
        // ======================================================================================================
        // Native AeroPart.CreateJoints sets solverIterations = 32 only on parts that own a PartJoint, leaving the root CentreBody at
        // Unity's default 6 and leaving solverVelocityIterations = 1 on all 57 bodies (Pass 1 dmg-flex: 26.49 mm sustained at 2.58 g).
        public static class JointSolver
        {
            public const int Default = 96;
            public const int DefaultVelocity = 8;
            public const int Min = 1;
            public const int Max = 255;
            public const string Env = "IL76_SOLVER";
            public const string EnvVelocity = "IL76_SOLVER_VEL";
        }

        // ======================================================================================================
        // R0b turbofan / cargo features (HC-74 0.6.0 ports). Tu-95 Feather, SpawnPreset, PropForcePoint and PropTorqueTrim were removed
        // with their features (no props on the Il-76).
        // ======================================================================================================
        public static class Reverser
        {
            /// <summary>Brief s2 / REF: reversers on the outboard pair only (engines 1 and 4), used on landing.</summary>
            public const string DefaultEngines = "1,4";
            /// <summary>HC-74 D8: reverse force / native thrust at full deployment (net -0.40 T).</summary>
            public const float ForceFactor = 1.4f;
            public const float RadarAltMaxM = 2f;
        }

        public static class Hold
        {
            /// <summary>D26: hold volume from the design (dimensions.hold; ramp length = hinge axis -> rampLatch, not 4.5 m), generated.</summary>
            public const float HalfWidthM = IL76Names.HoldHalfWidthM;
            public const float HeightM = IL76Names.HoldHeightM;
            public const float FloorLengthM = IL76Names.HoldFloorLengthM;
            public const float RampLengthM = IL76Names.HoldRampLengthM;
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
            /// <summary>Il-76MD-90A R0b re-derivation: REF VR 210-260 km/h (58-72 m/s) at 90-150 t, ~80 m/s at 210 t (VR ~ sqrt(m)): full
            /// authority to 60 m/s (light VR), faded out by 75 m/s (mid-weight VR); the radar-alt fade covers heavier lift-offs.</summary>
            public const float MaxIas = 75.0f;
            public const float FadeIasStart = 60.0f;
            public const float FadeIasEnd = 75.0f;
            public const bool PowerScheduleDefaultOn = false;
            /// <summary>Retired in R0b (turbofans): kept only for the log text of the no-op power schedule.</summary>
            public const float ShaftPowerCapW = 0f;
            public const float CapToIas = 50.0f;
            public const float FullAtIas = 75.0f;
            public const float SeaLevelDensity = 1.225f;
            public const float SilentEndSeconds = 0.25f;
        }

        // ======================================================================================================
        // Vapour points (IL76VaporPoints.cs)
        // ======================================================================================================
        public static class VaporPoints
        {
            /// <summary>Default table "point>owner part key": the donor VaporEffect wingtip vortices (Multirole1 wingtip_X/wingtipvortex_X,
            /// Design/donor/multirole1-facts.md) ride the part that carries the tip (design.json WingOuter_X role "tip vortex").</summary>
            public const string DefaultTable = "wingtipvortex_L>WingTip_L;wingtipvortex_R>WingTip_R";
        }
    }
}
