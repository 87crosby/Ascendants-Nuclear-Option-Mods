// PALA36Names: the single list of every bundle name the PALA-36 runtime depends on.
//
// Source: Design/design.json (schema 2.0, round 4; no runtime name changed since 1.0, v2.0 re-checked) and the names the Unity builder
// creates (Source/Editor, read-only; audit: Validation/name-binding-audit.md). design.json runtime.binding.name_contract is the authority:
//   parts[].go_name           -> part GameObject names (the runtime finds AeroParts by these names through aircraft.partLookup)
//   propulsion.engines[]      -> nacelle_part / core_part / prop_part per engine number (name_contract.engines names the go_names)
//   gear.legs[].name / .component_object -> leg (gearHinge frame) names / LandingGear GameObjects "<leg>_LandingGear"
//                                (name_contract.gear; builder PALA36SystemsGear.cs); the runtime matches the component_object names
//   crew_cockpit.canopies[]   -> Canopy GameObject names (documentation: the runtime finds Canopy by component)
//   cargo.sets[]              -> hardpoint-set order, names and hardpoint transform names
//   runtime.binding.name_contract.cockpit_ui -> the six UI anchor RectTransforms (PALA36_HUD_* / PALA36_MFD_*)
//   parts[].aero.liftNormal.transform                 -> "LiftNormal" child of every lifting part
//   runtime.components.PALA36PropReverse.visual = "none": no BetaPivot exists (the dormant beta visual does not look it up)
//   cargo.ramp_hatch.upper_hatch.actuators -> PALA36_HatchStrut_{L,R}_Fixed / _Hatch markers and the PALA36_HatchStrut_{L,R} renderers
// Contract names the runtime does not look up (by design of this runtime, see the audit): PALA36_FlapAnchor_* (flap logic lives in
// the controller), PALA36_PropDisc_* (native PropStrikeDetector), BombDoor_* (reached through Hardpoint.bayDoors; PALA36_UpperHatch is
// only the search root of the hatch-strut markers),
// PALA36_CrewDoor_L / PALA36_ServiceDoor_R (Canopy.Eject patch). PALA36_nacelle_* are art anchors (binding.art_anchors), never looked up.
//
// 0.3.0 (r031, P52 item 1): 70 parts. The 63 names of 0.2.3 are unchanged; the seven new parts of the MC-36 0.7.0 recipe carry the MC-36
// keys as PALA36_<key> (roof_FF, wall_FML / FMR, wall_AML / AMR, sponson_fwd_L / R); plus SkinHolder (INTERFACE-030 section 11). Contract:
// Design/_r031/parts031.json (go_name, checked by tools/sync_check.py). Transforms stay nested as in 0.2.3, and no runtime code resolves a
// part by a hierarchical path: parts are found by name through partLookup. No runtime code uses the part count.
// Rule (lead ruling R5): the runtime never relies on custom MonoBehaviours serialized in the bundle; it finds bundle
// transforms BY NAME. Any later bundle change that renames one of these objects must update this file in the same
// release and rerun the runtime checks. Missing or duplicate names are logged once per session and the feature that needs
// them stays native for that aircraft.
using System;

namespace PALA36Runtime
{
    public static class PALA36Names
    {
        // ---- identity -------------------------------------------------------------------------------------------
        /// <summary>design.json identity.key / definition."UnitDefinition/AircraftDefinition".jsonKey</summary>
        public const string DefinitionKey = "PALA36";

        /// <summary>0.3.0 (INTERFACE-030 sections 10 / 11): the disabled holder renderer under the root that carries the native AircraftSkin
        /// copy (PALA36_Skin) for the [Skin] Shader = native fallback. Layer 14, shadows off, in no damage list.</summary>
        public const string SkinHolder = "PALA36SKIN|materials|native";

        // ---- parts (design key -> GameObject name), design.json parts[].key / parts[].go_name ----------------------
        public const string Root = "PALA36";                       // root
        public const string Nose = "nose";                       // nose
        public const string Cockpit = "cockpit";                 // cockpit
        public const string Forebody = "fuselage_FF";            // forebody
        public const string FwdSideL = "cheek_FL";               // fwd_side_L (crew door Canopy)
        public const string FwdSideR = "cheek_FR";               // fwd_side_R (service door Canopy)
        public const string Keel = "fuselage_F";                 // keel (cargo / bomb / gun hardpoints, main gear)
        public const string WallFL = "intake_L";                 // wall_FL
        public const string WallFR = "intake_R";                 // wall_FR
        public const string WallCL = "gearbay_L";                // wall_CL
        public const string WallCR = "gearbay_R";                // wall_CR
        public const string WallAL = "PALA36_wall_AL";             // wall_AL
        public const string WallAR = "PALA36_wall_AR";             // wall_AR
        public const string RoofF = "PALA36_roof_F";               // roof_F
        public const string RoofA = "fuselage_R";                // roof_A
        public const string SponsonL = "cheek_RL";               // sponson_L
        public const string SponsonR = "cheek_RR";               // sponson_R
        public const string Ramp = "PALA36_ramp";                  // ramp (CargoRamp.rampPart, hinged: moves relative to the hold)
        public const string RampSideL = "PALA36_ramp_side_L";      // ramp_side_L
        public const string AftUpperL = "PALA36_aft_upper_L";      // aft_upper_L
        public const string HatchFrameL = "PALA36_hatch_frame_L";  // hatch_frame_L
        public const string RampSideR = "PALA36_ramp_side_R";      // ramp_side_R
        public const string AftUpperR = "PALA36_aft_upper_R";      // aft_upper_R
        public const string HatchFrameR = "PALA36_hatch_frame_R";  // hatch_frame_R
        public const string AftCrown = "PALA36_aft_crown";         // aft_crown
        public const string Tailcone = "tail";                   // tailcone
        public const string Fin = "rudder_R";                    // fin
        public const string FinUpper = "PALA36_fin_upper";         // fin_upper
        public const string RudderLower = "rudder_L";            // rudder_lower
        public const string RudderUpper = "PALA36_rudder_upper";   // rudder_upper
        public const string TailplaneL = "PALA36_tailplane_L";     // tailplane_L
        public const string ElevatorL = "elevator_L";            // elevator_L
        public const string TailplaneR = "PALA36_tailplane_R";     // tailplane_R
        public const string ElevatorR = "elevator_R";            // elevator_R
        public const string WingInnerL = "wingroot_L";           // wing_inner_L (owns flap_inner_L)
        public const string WingMidL = "wing1_L";                // wing_mid_L (owns flap_outer_L)
        public const string WingOuterL = "wing2_L";              // wing_outer_L
        public const string WingTipL = "wingtip_L";              // wing_tip_L
        public const string FlapInnerL = "flap_L";               // flap_inner_L
        public const string FlapOuterL = "PALA36_flap_outer_L";    // flap_outer_L
        public const string AileronL = "aileron_L";              // aileron_L
        public const string NacelleInnerL = "engines_L";         // nacelle_inner_L (engine 2)
        public const string PropInnerL = "PALA36_prop_inner_L";    // prop_inner_L (engine 2)
        public const string NacelleOuterL = "nozzles_L";         // nacelle_outer_L (engine 1)
        public const string PropOuterL = "PALA36_prop_outer_L";    // prop_outer_L (engine 1)
        public const string WingInnerR = "wingroot_R";           // wing_inner_R (owns flap_inner_R)
        public const string WingMidR = "wing1_R";                // wing_mid_R (owns flap_outer_R)
        public const string WingOuterR = "wing2_R";              // wing_outer_R
        public const string WingTipR = "wingtip_R";              // wing_tip_R
        public const string FlapInnerR = "flap_R";               // flap_inner_R
        public const string FlapOuterR = "PALA36_flap_outer_R";    // flap_outer_R
        public const string AileronR = "aileron_R";              // aileron_R
        public const string NacelleInnerR = "engines_R";         // nacelle_inner_R (engine 3)
        public const string PropInnerR = "PALA36_prop_inner_R";    // prop_inner_R (engine 3)
        public const string NacelleOuterR = "nozzles_R";         // nacelle_outer_R (engine 4)
        public const string PropOuterR = "PALA36_prop_outer_R";    // prop_outer_R (engine 4)
        // parts added by the design 1.0 build of 2026-11-13T16:14:55Z
        public const string KeelF = "PALA36_keel_F";               // keel_F (forward keel, belly antennas)
        public const string RampSideAftL = "PALA36_ramp_side_aft_L"; // ramp_side_aft_L
        public const string RampSideAftR = "PALA36_ramp_side_aft_R"; // ramp_side_aft_R
        public const string CoreInnerL = "PALA36_core_inner_L";    // core_inner_L (TurbineEngine + Transmission, engine 2; child of engines_L)
        public const string CoreOuterL = "PALA36_core_outer_L";    // core_outer_L (engine 1; child of nozzles_L)
        public const string CoreInnerR = "PALA36_core_inner_R";    // core_inner_R (engine 3; child of engines_R)
        public const string CoreOuterR = "PALA36_core_outer_R";    // core_outer_R (engine 4; child of nozzles_R)

        // parts added by 0.3.0 (r031 contract: planes FWD_HOLD_RING z 6.26, AFT_HOLD_RING z -5.60, SPONSON_FWD z 1.13, each snapped to a painted
        // frame; the kept name is the larger piece)
        public const string RoofFF = "PALA36_roof_FF";             // roof_FF (forward piece of roof_F, FWD_HOLD_RING)
        public const string WallFML = "PALA36_wall_FML";           // wall_FML (aft piece of wall_FL, FWD_HOLD_RING)
        public const string WallFMR = "PALA36_wall_FMR";           // wall_FMR (aft piece of wall_FR, FWD_HOLD_RING)
        public const string WallAML = "PALA36_wall_AML";           // wall_AML (forward piece of wall_AL, AFT_HOLD_RING)
        public const string WallAMR = "PALA36_wall_AMR";           // wall_AMR (forward piece of wall_AR, AFT_HOLD_RING)
        public const string SponsonFwdL = "PALA36_sponson_fwd_L";  // sponson_fwd_L (forward piece of sponson_L, SPONSON_FWD)
        public const string SponsonFwdR = "PALA36_sponson_fwd_R";  // sponson_fwd_R (forward piece of sponson_R, SPONSON_FWD)

        // parts added by 0.4.0 (r040 contract: 47 ultra-granular modular fuselage, sponson, wing LE, fin LE & tailplane LE cuts)
        public const string RoofAM = "PALA36_roof_AM";                       // roof_AM
        public const string RoofFFF = "PALA36_roof_FFF";                     // roof_FFF
        public const string WallCFL = "PALA36_wall_CFL";                     // wall_CFL
        public const string WallCFR = "PALA36_wall_CFR";                     // wall_CFR
        public const string FwdCheekL = "PALA36_fwd_cheek_L";                // fwd_cheek_L
        public const string FwdCheekR = "PALA36_fwd_cheek_R";                // fwd_cheek_R
        public const string SponsonAftL = "PALA36_sponson_aft_L";            // sponson_aft_L
        public const string SponsonAftR = "PALA36_sponson_aft_R";            // sponson_aft_R
        public const string SponsonNoseL = "PALA36_sponson_nose_L";          // sponson_nose_L
        public const string SponsonNoseR = "PALA36_sponson_nose_R";          // sponson_nose_R
        public const string AftCrownFwd = "PALA36_aft_crown_fwd";            // aft_crown_fwd
        public const string AftUpperFwdL = "PALA36_aft_upper_fwd_L";         // aft_upper_fwd_L
        public const string AftUpperFwdR = "PALA36_aft_upper_fwd_R";         // aft_upper_fwd_R
        public const string TailconeAft = "PALA36_tailcone_aft";             // tailcone_aft
        public const string RampSideMidL = "PALA36_ramp_side_mid_L";         // ramp_side_mid_L
        public const string RampSideMidR = "PALA36_ramp_side_mid_R";         // ramp_side_mid_R
        public const string NoseCollar = "PALA36_nose_collar";               // nose_collar
        public const string WallFLU = "PALA36_wall_FLU";                     // wall_FLU
        public const string WallFRU = "PALA36_wall_FRU";                     // wall_FRU
        public const string WallFMLU = "PALA36_wall_FMLU";                   // wall_FMLU
        public const string WallFMRU = "PALA36_wall_FMRU";                   // wall_FMRU
        public const string WallCLU = "PALA36_wall_CLU";                     // wall_CLU
        public const string WallCRU = "PALA36_wall_CRU";                     // wall_CRU
        public const string WallCFLU = "PALA36_wall_CFLU";                   // wall_CFLU
        public const string WallCFRU = "PALA36_wall_CFRU";                   // wall_CFRU
        public const string WallAMLU = "PALA36_wall_AMLU";                   // wall_AMLU
        public const string WallAMRU = "PALA36_wall_AMRU";                   // wall_AMRU
        public const string WallALU = "PALA36_wall_ALU";                     // wall_ALU
        public const string WallARU = "PALA36_wall_ARU";                     // wall_ARU
        public const string WingInnerLeInL = "PALA36_wing_inner_le_in_L";    // wing_inner_le_in_L
        public const string WingInnerLeOutL = "PALA36_wing_inner_le_out_L";  // wing_inner_le_out_L
        public const string WingInnerLeInR = "PALA36_wing_inner_le_in_R";    // wing_inner_le_in_R
        public const string WingInnerLeOutR = "PALA36_wing_inner_le_out_R";  // wing_inner_le_out_R
        public const string WingMidLeInL = "PALA36_wing_mid_le_in_L";        // wing_mid_le_in_L
        public const string WingMidLeOutL = "PALA36_wing_mid_le_out_L";      // wing_mid_le_out_L
        public const string WingMidLeInR = "PALA36_wing_mid_le_in_R";        // wing_mid_le_in_R
        public const string WingMidLeOutR = "PALA36_wing_mid_le_out_R";      // wing_mid_le_out_R
        public const string WingOuterLeL = "PALA36_wing_outer_le_L";         // wing_outer_le_L
        public const string WingOuterLeR = "PALA36_wing_outer_le_R";         // wing_outer_le_R
        public const string WingTipLeL = "PALA36_wing_tip_le_L";             // wing_tip_le_L
        public const string WingTipLeR = "PALA36_wing_tip_le_R";             // wing_tip_le_R
        public const string FinLe = "PALA36_fin_le";                         // fin_le
        public const string FinUpperLe = "PALA36_fin_upper_le";              // fin_upper_le
        public const string TailplaneLeInL = "PALA36_tailplane_le_in_L";     // tailplane_le_in_L
        public const string TailplaneLeOutL = "PALA36_tailplane_le_out_L";   // tailplane_le_out_L
        public const string TailplaneLeInR = "PALA36_tailplane_le_in_R";     // tailplane_le_in_R
        public const string TailplaneLeOutR = "PALA36_tailplane_le_out_R";   // tailplane_le_out_R

        /// <summary>Every part GameObject name (design.json parts[].go_name; 0.4.0: the 117 parts of the r040 contract). The count is
        /// AllParts.Length, never a literal; tools/sync_check.py and name_binding_check.py compare this list with the contract.</summary>
        public static readonly string[] AllParts =
        {
            Nose, Cockpit, Forebody, FwdSideL, FwdSideR, Keel, WallFL, WallFR, WallCL, WallCR, WallAL, WallAR, RoofF, RoofA, Root,
            SponsonL, SponsonR, Ramp, RampSideL, AftUpperL, HatchFrameL, RampSideR, AftUpperR, HatchFrameR, AftCrown, Tailcone,
            Fin, FinUpper, RudderLower, RudderUpper, TailplaneL, ElevatorL, TailplaneR, ElevatorR,
            WingInnerL, WingMidL, WingOuterL, WingTipL, FlapInnerL, FlapOuterL, AileronL, NacelleInnerL, PropInnerL, NacelleOuterL, PropOuterL,
            WingInnerR, WingMidR, WingOuterR, WingTipR, FlapInnerR, FlapOuterR, AileronR, NacelleInnerR, PropInnerR, NacelleOuterR, PropOuterR,
            KeelF, RampSideAftL, RampSideAftR, CoreInnerL, CoreOuterL, CoreInnerR, CoreOuterR,
            RoofFF, WallFML, WallFMR, WallAML, WallAMR, SponsonFwdL, SponsonFwdR,
            RoofAM, RoofFFF, WallCFL, WallCFR, FwdCheekL, FwdCheekR, SponsonAftL, SponsonAftR, SponsonNoseL, SponsonNoseR,
            AftCrownFwd, AftUpperFwdL, AftUpperFwdR, TailconeAft, RampSideMidL, RampSideMidR, NoseCollar,
            WallFLU, WallFRU, WallFMLU, WallFMRU, WallCLU, WallCRU, WallCFLU, WallCFRU, WallAMLU, WallAMRU, WallALU, WallARU,
            WingInnerLeInL, WingInnerLeOutL, WingInnerLeInR, WingInnerLeOutR, WingMidLeInL, WingMidLeOutL, WingMidLeInR, WingMidLeOutR,
            WingOuterLeL, WingOuterLeR, WingTipLeL, WingTipLeR, FinLe, FinUpperLe,
            TailplaneLeInL, TailplaneLeOutL, TailplaneLeInR, TailplaneLeOutR,
        };

        // ---- engines: design.json propulsion.engines[] (number 1..4 = outer L, inner L, inner R, outer R) -----------
        /// <summary>Nacelle part per engine index 0..3 = engine number 1..4 (TurbineEngine critical part).</summary>
        public static readonly string[] EngineNacelles = { NacelleOuterL, NacelleInnerL, NacelleInnerR, NacelleOuterR };
        /// <summary>Core part carrying the TurbineEngine + Transmission per engine index (design 16:14 build: "TurbineEngine
        /// (grafted, rebound)" on PALA36_core_*). The runtime looks here first and falls back to the nacelle.</summary>
        public static readonly string[] EngineCores = { CoreOuterL, CoreInnerL, CoreInnerR, CoreOuterR };
        /// <summary>Prop part (ConstantSpeedProp + PropStrikeDetector) per engine index 0..3 = engine number 1..4.</summary>
        public static readonly string[] EngineProps = { PropOuterL, PropInnerL, PropInnerR, PropOuterR };
        /// <summary>Child transforms (any depth) under each prop part that would carry the blade meshes for the reverse (beta)
        /// visual. Not in the v2.0 design (.visual "none") and not created by the builder: only searched when
        /// PALA36Config.Reverse.BetaVisual is switched on.</summary>
        public const string BetaPivot = "BetaPivot";

        // ---- powered-lift flaps: design.json runtime.components.PALA36PoweredLiftFlap.devices -------------------------
        // Index 0..3 = flap_inner_L, flap_outer_L, flap_inner_R, flap_outer_R. Critical parts per device = flap + owning wing
        // panel + the nacelle whose slipstream blows it (criticalParts rule in the same design entry).
        public static readonly string[] FlapParts = { FlapInnerL, FlapOuterL, FlapInnerR, FlapOuterR };
        public static readonly string[] FlapWingPanels = { WingInnerL, WingMidL, WingInnerR, WingMidR };
        public static readonly string[] FlapNacelles = { NacelleInnerL, NacelleOuterL, NacelleInnerR, NacelleOuterR };
        /// <summary>Engine core behind each flap device (criticalParts "the nacelle and core behind it", 16:14 build).</summary>
        public static readonly string[] FlapCores = { CoreInnerL, CoreOuterL, CoreInnerR, CoreOuterR };
        /// <summary>Engine index (0..3) whose prop blows each flap device.</summary>
        public static readonly int[] FlapEngineIndex = { 1, 0, 2, 3 };
        /// <summary>design.json parts[].aero.liftNormal.transform: "child 'LiftNormal' of the part".</summary>
        public const string LiftNormal = "LiftNormal";

        // ---- landing gear: design.json gear.legs[].name ------------------------------------------------------------
        // The leg name is the art gearHinge frame; the builder hangs the native LandingGear component on a child named
        // "<leg>_LandingGear" (Source/Editor/PALA36SystemsGear.cs BuildLeg; its validator requires exactly that name). The runtime
        // matches the component's GameObject name, so it binds to the *Object names below (design gear.legs[].component_object).
        public const string LandingGearSuffix = "_LandingGear";
        public const string NoseGear = "PALA36_NoseGear";                                  // gear.legs[0].name (hinge frame)
        public const string NoseGearObject = NoseGear + LandingGearSuffix;              // gear.legs[0].component_object
        public static readonly string[] MainGear =                                        // gear.legs[1..6].name (hinge frames)
        {
            "PALA36_MainGear_L1", "PALA36_MainGear_L2", "PALA36_MainGear_L3", "PALA36_MainGear_R1", "PALA36_MainGear_R2", "PALA36_MainGear_R3",
        };
        /// <summary>LandingGear GameObjects of the six main legs (weight on wheels for the reverse arming).</summary>
        public static readonly string[] MainGearObjects =
        {
            "PALA36_MainGear_L1" + LandingGearSuffix, "PALA36_MainGear_L2" + LandingGearSuffix, "PALA36_MainGear_L3" + LandingGearSuffix,
            "PALA36_MainGear_R1" + LandingGearSuffix, "PALA36_MainGear_R2" + LandingGearSuffix, "PALA36_MainGear_R3" + LandingGearSuffix,
        };

        // ---- crew exits: design.json crew_cockpit.canopies[].name -------------------------------------------------
        public const string CrewDoorL = "PALA36_CrewDoor_L";
        public const string ServiceDoorR = "PALA36_ServiceDoor_R";
        public static readonly string[] Canopies = { CrewDoorL, ServiceDoorR };

        // ---- hardpoint sets: design.json cargo.sets[] (index = WeaponManager.hardpointSets index) -------------------
        public const int SetWingPylons = 0;
        public const int SetCargoBayRear = 1;
        public const int SetCargoBayFront = 2;
        public const int SetMissionBay = 3;
        public const int SetBombBay = 4;
        public const int SetRadome = 5;
        public const int SetFrontTurret = 6;
        public const int SetRearTurret = 7;
        public const int SetTailhook = 8;
        public const int HardpointSetCount = 9;

        /// <summary>design.json cargo.sets[].name, by set index (labels for the HUD; checked against the bundle once).</summary>
        public static readonly string[] SetNames =
        {
            "Wing Pylons", "Cargo Bay Rear", "Cargo Bay Front", "Mission Bay", "Bomb Bay (2x)", "Radome", "Front Turret", "Rear Turret", "-",
        };

        /// <summary>Sets whose mounts are MountedCargo released over the ramp (bayDoors[0] = CargoRamp).</summary>
        public static readonly int[] CargoSets = { SetCargoBayRear, SetCargoBayFront, SetMissionBay };
        /// <summary>Side-gun turret sets (gunship role).</summary>
        public static readonly int[] GunSets = { SetFrontTurret, SetRearTurret };

        /// <summary>design.json cargo.sets[].hardpoints[].transform, by set index then hardpoint order.</summary>
        public static readonly string[][] HardpointTransforms =
        {
            new[] { "PALA36_Pylon_L", "PALA36_Pylon_R" },
            new[] { "PALA36_CargoBay_Rear" },
            new[] { "PALA36_CargoBay_Front" },
            new[] { "PALA36_MissionBay" },
            new[] { "PALA36_BombBay_L", "PALA36_BombBay_R" },
            new[] { "PALA36_Radome" },
            new[] { "PALA36_Gunport_Front" },
            new[] { "PALA36_Gunport_Rear" },
            new[] { "PALA36_Tailhook" },
        };

        // ---- cockpit UI (UI/ module): layout anchors in the owned HUDExtras / tac-screen prefabs ----------------------
        // design.json runtime.binding.name_contract.cockpit_ui (the authority; builder PALA36StatusUiCockpit.cs creates exactly
        // these RectTransforms in PALA36_HUDExtras.prefab and PALA36_TacScreen.prefab). When the instantiated prefab has a
        // RectTransform with one of these names, the runtime builds that app inside it (stretched to fill); otherwise it uses
        // the fallback layout in PALA36Config.HudUi. (Until v1.1 the runtime used shorter names; the builder still adds a child
        // with the old name inside each design anchor, which the runtime no longer reads.)
        public const string HudAnchorReverser = "PALA36_HUD_ReverserStatus";
        public const string HudAnchorPoweredLift = "PALA36_HUD_PoweredLiftGauge";
        public const string MfdAnchorStores = "PALA36_MFD_WeaponStations";
        public const string MfdAnchorDiagram = "PALA36_MFD_HardpointDiagram";
        public const string MfdAnchorCountermeasures = "PALA36_MFD_Countermeasures";
        public const string MfdAnchorPoweredLift = "PALA36_MFD_PoweredLiftGauge";
        /// <summary>Roots the runtime itself creates under the managers (also used to refuse a second install).</summary>
        public const string UiHudRoot = "PALA36_UI_HUD";
        public const string UiMfdRoot = "PALA36_UI_MFD";

        // ---- upper-hatch actuators (PALA36HatchStruts) ----------------------------------------------------------------
        // design.json cargo.ramp_hatch.upper_hatch.actuators (post-QA-r2, I-09): art markers PALA36_HatchStrut_{L,R}_Fixed on the
        // tailcone and PALA36_HatchStrut_{L,R}_Hatch on PALA36_UpperHatch (the BayDoor transform); the builder creates the strut
        // renderers PALA36_HatchStrut_{L,R} (mesh PALA36_HatchStrut_Unit, local +Z 0..1) under the Fixed markers. Index 0 = L, 1 = R.
        // Missing names: the struts keep their built (closed) pose and nothing else changes.
        /// <summary>BayDoor transform of the upper hatch (design name_contract.doors); the hatch markers hang under it.</summary>
        public const string UpperHatch = "PALA36_UpperHatch";
        public static readonly string[] HatchStrutFixedMarkers = { "PALA36_HatchStrut_L_Fixed", "PALA36_HatchStrut_R_Fixed" }; // .actuators[].fixed_marker
        public static readonly string[] HatchStrutHatchMarkers = { "PALA36_HatchStrut_L_Hatch", "PALA36_HatchStrut_R_Hatch" }; // .actuators[].hatch_marker
        public static readonly string[] HatchStruts = { "PALA36_HatchStrut_L", "PALA36_HatchStrut_R" };                         // .actuators.builder

        /// <summary>Part names the core runtime cannot work without (validated once per aircraft).</summary>
        public static readonly string[] RequiredByCore =
        {
            NacelleOuterL, NacelleInnerL, NacelleInnerR, NacelleOuterR,
            PropOuterL, PropInnerL, PropInnerR, PropOuterR,
            FlapInnerL, FlapOuterL, FlapInnerR, FlapOuterR,
            WingInnerL, WingMidL, WingInnerR, WingMidR,
            Ramp, Keel,
            CoreOuterL, CoreInnerL, CoreInnerR, CoreOuterR,
        };

        /// <summary>True for the GameObject of one of the six main-leg LandingGear components (exact builder names).</summary>
        internal static bool IsMainGear(string goName) =>
            goName != null && Array.IndexOf(MainGearObjects, goName) >= 0;
    }
}
