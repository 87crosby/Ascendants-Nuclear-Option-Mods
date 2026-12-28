// MC36Names: the single list of every bundle name the MC-36 runtime depends on.
//
// Source: Design/design.json (schema 2.0, round 4; no runtime name changed since 1.0, v2.0 re-checked; 0.7.0 adds 7 part GameObjects
// from the r080 contract A:\MC36-work\r080\parts070.json, sha256 221ca19b...1239: 70 parts, no rename, no re-parent) and the names the Unity builder
// creates (Source/Editor, read-only; audit: Validation/name-binding-audit.md). design.json runtime.binding.name_contract is the authority:
//   parts[].go_name           -> part GameObject names (the runtime finds AeroParts by these names through aircraft.partLookup)
//   propulsion.engines[]      -> nacelle_part / core_part / prop_part per engine number (name_contract.engines names the go_names)
//   gear.legs[].name / .component_object -> leg (gearHinge frame) names / LandingGear GameObjects "<leg>_LandingGear"
//                                (name_contract.gear; builder MC36SystemsGear.cs); the runtime matches the component_object names
//   crew_cockpit.canopies[]   -> Canopy GameObject names (documentation: the runtime finds Canopy by component)
//   cargo.sets[]              -> hardpoint-set order, names and hardpoint transform names
//   runtime.binding.name_contract.cockpit_ui -> the six UI anchor RectTransforms (MC36_HUD_* / MC36_MFD_*)
//   parts[].aero.liftNormal.transform                 -> "LiftNormal" child of every lifting part
//   runtime.components.MC36PropReverse.visual = "none": no BetaPivot exists (the dormant beta visual does not look it up)
//   cargo.ramp_hatch.upper_hatch.actuators -> MC36_HatchStrut_{L,R}_Fixed / _Hatch markers and the MC36_HatchStrut_{L,R} renderers
// Contract names the runtime does not look up (by design of this runtime, see the audit): MC36_FlapAnchor_* (flap logic lives in
// the controller), MC36_PropDisc_* (native PropStrikeDetector), BombDoor_* (reached through Hardpoint.bayDoors; MC36_UpperHatch is
// only the search root of the hatch-strut markers),
// MC36_CrewDoor_L / MC36_ServiceDoor_R (Canopy.Eject patch). MC36_nacelle_* are art anchors (binding.art_anchors), never looked up.
//
// Rule (lead ruling R5): the runtime never relies on custom MonoBehaviours serialized in the bundle; it finds bundle
// transforms BY NAME. Any later bundle change that renames one of these objects must update this file in the same
// release and rerun the runtime checks. Missing or duplicate names are logged once per session and the feature that needs
// them stays native for that aircraft.
using System;

namespace MC36Runtime
{
    public static class MC36Names
    {
        // ---- identity -------------------------------------------------------------------------------------------
        /// <summary>design.json identity.key / definition."UnitDefinition/AircraftDefinition".jsonKey</summary>
        public const string DefinitionKey = "MC36";

        // ---- parts (design key -> GameObject name), design.json parts[].key / parts[].go_name ----------------------
        public const string Root = "MC36";                       // root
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
        public const string WallAL = "MC36_wall_AL";             // wall_AL
        public const string WallAR = "MC36_wall_AR";             // wall_AR
        public const string RoofF = "MC36_roof_F";               // roof_F
        public const string RoofA = "fuselage_R";                // roof_A
        public const string SponsonL = "cheek_RL";               // sponson_L
        public const string SponsonR = "cheek_RR";               // sponson_R
        public const string Ramp = "MC36_ramp";                  // ramp (CargoRamp.rampPart, hinged: moves relative to the hold)
        public const string RampSideL = "MC36_ramp_side_L";      // ramp_side_L
        public const string AftUpperL = "MC36_aft_upper_L";      // aft_upper_L
        public const string HatchFrameL = "MC36_hatch_frame_L";  // hatch_frame_L
        public const string RampSideR = "MC36_ramp_side_R";      // ramp_side_R
        public const string AftUpperR = "MC36_aft_upper_R";      // aft_upper_R
        public const string HatchFrameR = "MC36_hatch_frame_R";  // hatch_frame_R
        public const string AftCrown = "MC36_aft_crown";         // aft_crown
        public const string Tailcone = "tail";                   // tailcone
        public const string Fin = "rudder_R";                    // fin
        public const string FinUpper = "MC36_fin_upper";         // fin_upper
        public const string RudderLower = "rudder_L";            // rudder_lower
        public const string RudderUpper = "MC36_rudder_upper";   // rudder_upper
        public const string TailplaneL = "MC36_tailplane_L";     // tailplane_L
        public const string ElevatorL = "elevator_L";            // elevator_L
        public const string TailplaneR = "MC36_tailplane_R";     // tailplane_R
        public const string ElevatorR = "elevator_R";            // elevator_R
        public const string WingInnerL = "wingroot_L";           // wing_inner_L (owns flap_inner_L)
        public const string WingMidL = "wing1_L";                // wing_mid_L (owns flap_outer_L)
        public const string WingOuterL = "wing2_L";              // wing_outer_L
        public const string WingTipL = "wingtip_L";              // wing_tip_L
        public const string FlapInnerL = "flap_L";               // flap_inner_L
        public const string FlapOuterL = "MC36_flap_outer_L";    // flap_outer_L
        public const string AileronL = "aileron_L";              // aileron_L
        public const string NacelleInnerL = "engines_L";         // nacelle_inner_L (engine 2)
        public const string PropInnerL = "MC36_prop_inner_L";    // prop_inner_L (engine 2)
        public const string NacelleOuterL = "nozzles_L";         // nacelle_outer_L (engine 1)
        public const string PropOuterL = "MC36_prop_outer_L";    // prop_outer_L (engine 1)
        public const string WingInnerR = "wingroot_R";           // wing_inner_R (owns flap_inner_R)
        public const string WingMidR = "wing1_R";                // wing_mid_R (owns flap_outer_R)
        public const string WingOuterR = "wing2_R";              // wing_outer_R
        public const string WingTipR = "wingtip_R";              // wing_tip_R
        public const string FlapInnerR = "flap_R";               // flap_inner_R
        public const string FlapOuterR = "MC36_flap_outer_R";    // flap_outer_R
        public const string AileronR = "aileron_R";              // aileron_R
        public const string NacelleInnerR = "engines_R";         // nacelle_inner_R (engine 3)
        public const string PropInnerR = "MC36_prop_inner_R";    // prop_inner_R (engine 3)
        public const string NacelleOuterR = "nozzles_R";         // nacelle_outer_R (engine 4)
        public const string PropOuterR = "MC36_prop_outer_R";    // prop_outer_R (engine 4)
        // parts added by the design 1.0 build of 2026-11-13T16:14:55Z
        public const string KeelF = "MC36_keel_F";               // keel_F (forward keel, belly antennas)
        public const string RampSideAftL = "MC36_ramp_side_aft_L"; // ramp_side_aft_L
        public const string RampSideAftR = "MC36_ramp_side_aft_R"; // ramp_side_aft_R
        public const string CoreInnerL = "MC36_core_inner_L";    // core_inner_L (TurbineEngine + Transmission, engine 2; child of engines_L)
        public const string CoreOuterL = "MC36_core_outer_L";    // core_outer_L (engine 1; child of nozzles_L)
        public const string CoreInnerR = "MC36_core_inner_R";    // core_inner_R (engine 3; child of engines_R)
        public const string CoreOuterR = "MC36_core_outer_R";    // core_outer_R (engine 4; child of nozzles_R)
        // parts added by the 0.7.0 rework (r080 contract parts070.json: 3 cut planes z 6.26 / -5.60 / 1.13, the kept name is the larger piece)
        public const string RoofFF = "MC36_roof_FF";             // roof_FF (forward piece of roof_F, FWD_HOLD_RING)
        public const string WallFML = "MC36_wall_FML";           // wall_FML (aft piece of wall_FL, FWD_HOLD_RING)
        public const string WallFMR = "MC36_wall_FMR";           // wall_FMR (aft piece of wall_FR, FWD_HOLD_RING)
        public const string WallAML = "MC36_wall_AML";           // wall_AML (forward piece of wall_AL, AFT_HOLD_RING)
        public const string WallAMR = "MC36_wall_AMR";           // wall_AMR (forward piece of wall_AR, AFT_HOLD_RING)
        public const string SponsonFwdL = "MC36_sponson_fwd_L";  // sponson_fwd_L (forward piece of sponson_L, SPONSON_FWD)
        public const string SponsonFwdR = "MC36_sponson_fwd_R";  // sponson_fwd_R (forward piece of sponson_R, SPONSON_FWD)
        // parts added by the 0.8.0 modular damage rework (parts080.json, +47 parts -> 117 parts total)
        public const string RoofAM = "MC36_roof_AM";                   // roof_AM
        public const string RoofFFF = "MC36_roof_FFF";                 // roof_FFF
        public const string WallCFL = "MC36_wall_CFL";                 // wall_CFL
        public const string WallCFR = "MC36_wall_CFR";                 // wall_CFR
        public const string FwdCheekL = "MC36_fwd_cheek_L";            // fwd_cheek_L
        public const string FwdCheekR = "MC36_fwd_cheek_R";            // fwd_cheek_R
        public const string SponsonAftL = "MC36_sponson_aft_L";        // sponson_aft_L
        public const string SponsonAftR = "MC36_sponson_aft_R";        // sponson_aft_R
        public const string SponsonNoseL = "MC36_sponson_nose_L";      // sponson_nose_L
        public const string SponsonNoseR = "MC36_sponson_nose_R";      // sponson_nose_R
        public const string AftCrownFwd = "MC36_aft_crown_fwd";        // aft_crown_fwd
        public const string AftUpperFwdL = "MC36_aft_upper_fwd_L";     // aft_upper_fwd_L
        public const string AftUpperFwdR = "MC36_aft_upper_fwd_R";     // aft_upper_fwd_R
        public const string TailconeAft = "MC36_tailcone_aft";         // tailcone_aft
        public const string RampSideMidL = "MC36_ramp_side_mid_L";     // ramp_side_mid_L
        public const string RampSideMidR = "MC36_ramp_side_mid_R";     // ramp_side_mid_R
        public const string NoseCollar = "MC36_nose_collar";           // nose_collar
        public const string WallFLU = "MC36_wall_FLU";                 // wall_FLU
        public const string WallFRU = "MC36_wall_FRU";                 // wall_FRU
        public const string WallFMLU = "MC36_wall_FMLU";               // wall_FMLU
        public const string WallFMRU = "MC36_wall_FMRU";               // wall_FMRU
        public const string WallCLU = "MC36_wall_CLU";                 // wall_CLU
        public const string WallCRU = "MC36_wall_CRU";                 // wall_CRU
        public const string WallCFLU = "MC36_wall_CFLU";               // wall_CFLU
        public const string WallCFRU = "MC36_wall_CFRU";               // wall_CFRU
        public const string WallAMLU = "MC36_wall_AMLU";               // wall_AMLU
        public const string WallAMRU = "MC36_wall_AMRU";               // wall_AMRU
        public const string WallALU = "MC36_wall_ALU";                 // wall_ALU
        public const string WallARU = "MC36_wall_ARU";                 // wall_ARU
        public const string WingInnerLeInL = "MC36_wing_inner_le_in_L";   // wing_inner_le_in_L
        public const string WingInnerLeOutL = "MC36_wing_inner_le_out_L"; // wing_inner_le_out_L
        public const string WingInnerLeInR = "MC36_wing_inner_le_in_R";   // wing_inner_le_in_R
        public const string WingInnerLeOutR = "MC36_wing_inner_le_out_R"; // wing_inner_le_out_R
        public const string WingMidLeInL = "MC36_wing_mid_le_in_L";       // wing_mid_le_in_L
        public const string WingMidLeOutL = "MC36_wing_mid_le_out_L";     // wing_mid_le_out_L
        public const string WingMidLeInR = "MC36_wing_mid_le_in_R";       // wing_mid_le_in_R
        public const string WingMidLeOutR = "MC36_wing_mid_le_out_R";     // wing_mid_le_out_R
        public const string WingOuterLeL = "MC36_wing_outer_le_L";        // wing_outer_le_L
        public const string WingOuterLeR = "MC36_wing_outer_le_R";        // wing_outer_le_R
        public const string WingTipLeL = "MC36_wing_tip_le_L";            // wing_tip_le_L
        public const string WingTipLeR = "MC36_wing_tip_le_R";            // wing_tip_le_R
        public const string FinLe = "MC36_fin_le";                        // fin_le
        public const string FinUpperLe = "MC36_fin_upper_le";             // fin_upper_le
        public const string TailplaneLeInL = "MC36_tailplane_le_in_L";    // tailplane_le_in_L
        public const string TailplaneLeOutL = "MC36_tailplane_le_out_L";  // tailplane_le_out_L
        public const string TailplaneLeInR = "MC36_tailplane_le_in_R";    // tailplane_le_in_R
        public const string TailplaneLeOutR = "MC36_tailplane_le_out_R";  // tailplane_le_out_R

        /// <summary>Every part GameObject name (design.json parts[].go_name; 0.8.0: the 117 parts of parts080.json). The count is
        /// AllParts.Length, never a literal; sync_check.py compares this list with design.json and the contract.</summary>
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
            WingInnerLeInL, WingInnerLeOutL, WingInnerLeInR, WingInnerLeOutR,
            WingMidLeInL, WingMidLeOutL, WingMidLeInR, WingMidLeOutR,
            WingOuterLeL, WingOuterLeR, WingTipLeL, WingTipLeR,
            FinLe, FinUpperLe, TailplaneLeInL, TailplaneLeOutL, TailplaneLeInR, TailplaneLeOutR,
        };

        // ---- engines: design.json propulsion.engines[] (number 1..4 = outer L, inner L, inner R, outer R) -----------
        /// <summary>Nacelle part per engine index 0..3 = engine number 1..4 (TurbineEngine critical part).</summary>
        public static readonly string[] EngineNacelles = { NacelleOuterL, NacelleInnerL, NacelleInnerR, NacelleOuterR };
        /// <summary>Core part carrying the TurbineEngine + Transmission per engine index (design 16:14 build: "TurbineEngine
        /// (grafted, rebound)" on MC36_core_*). The runtime looks here first and falls back to the nacelle.</summary>
        public static readonly string[] EngineCores = { CoreOuterL, CoreInnerL, CoreInnerR, CoreOuterR };
        /// <summary>Prop part (ConstantSpeedProp + PropStrikeDetector) per engine index 0..3 = engine number 1..4.</summary>
        public static readonly string[] EngineProps = { PropOuterL, PropInnerL, PropInnerR, PropOuterR };
        /// <summary>Child transforms (any depth) under each prop part that would carry the blade meshes for the reverse (beta)
        /// visual. Not in the v2.0 design (.visual "none") and not created by the builder: only searched when
        /// MC36Config.Reverse.BetaVisual is switched on.</summary>
        public const string BetaPivot = "BetaPivot";

        // ---- powered-lift flaps: design.json runtime.components.MC36PoweredLiftFlap.devices -------------------------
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
        // "<leg>_LandingGear" (Source/Editor/MC36SystemsGear.cs BuildLeg; its validator requires exactly that name). The runtime
        // matches the component's GameObject name, so it binds to the *Object names below (design gear.legs[].component_object).
        public const string LandingGearSuffix = "_LandingGear";
        public const string NoseGear = "MC36_NoseGear";                                  // gear.legs[0].name (hinge frame)
        public const string NoseGearObject = NoseGear + LandingGearSuffix;              // gear.legs[0].component_object
        public static readonly string[] MainGear =                                        // gear.legs[1..6].name (hinge frames)
        {
            "MC36_MainGear_L1", "MC36_MainGear_L2", "MC36_MainGear_L3", "MC36_MainGear_R1", "MC36_MainGear_R2", "MC36_MainGear_R3",
        };
        /// <summary>LandingGear GameObjects of the six main legs (weight on wheels for the reverse arming).</summary>
        public static readonly string[] MainGearObjects =
        {
            "MC36_MainGear_L1" + LandingGearSuffix, "MC36_MainGear_L2" + LandingGearSuffix, "MC36_MainGear_L3" + LandingGearSuffix,
            "MC36_MainGear_R1" + LandingGearSuffix, "MC36_MainGear_R2" + LandingGearSuffix, "MC36_MainGear_R3" + LandingGearSuffix,
        };

        // ---- crew exits: design.json crew_cockpit.canopies[].name -------------------------------------------------
        public const string CrewDoorL = "MC36_CrewDoor_L";
        public const string ServiceDoorR = "MC36_ServiceDoor_R";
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
            new[] { "MC36_Pylon_L", "MC36_Pylon_R" },
            new[] { "MC36_CargoBay_Rear" },
            new[] { "MC36_CargoBay_Front" },
            new[] { "MC36_MissionBay" },
            new[] { "MC36_BombBay_L", "MC36_BombBay_R" },
            new[] { "MC36_Radome" },
            new[] { "MC36_Gunport_Front" },
            new[] { "MC36_Gunport_Rear" },
            new[] { "MC36_Tailhook" },
        };

        // ---- cockpit UI (UI/ module): layout anchors in the owned HUDExtras / tac-screen prefabs ----------------------
        // design.json runtime.binding.name_contract.cockpit_ui (the authority; builder MC36StatusUiCockpit.cs creates exactly
        // these RectTransforms in MC36_HUDExtras.prefab and MC36_TacScreen.prefab). When the instantiated prefab has a
        // RectTransform with one of these names, the runtime builds that app inside it (stretched to fill); otherwise it uses
        // the fallback layout in MC36Config.HudUi. (Until v1.1 the runtime used shorter names; the builder still adds a child
        // with the old name inside each design anchor, which the runtime no longer reads.)
        public const string HudAnchorReverser = "MC36_HUD_ReverserStatus";
        public const string HudAnchorPoweredLift = "MC36_HUD_PoweredLiftGauge";
        public const string MfdAnchorStores = "MC36_MFD_WeaponStations";
        public const string MfdAnchorDiagram = "MC36_MFD_HardpointDiagram";
        public const string MfdAnchorCountermeasures = "MC36_MFD_Countermeasures";
        public const string MfdAnchorPoweredLift = "MC36_MFD_PoweredLiftGauge";
        /// <summary>Roots the runtime itself creates under the managers (also used to refuse a second install).</summary>
        public const string UiHudRoot = "MC36_UI_HUD";
        public const string UiMfdRoot = "MC36_UI_MFD";

        // ---- upper-hatch actuators (MC36HatchStruts) ----------------------------------------------------------------
        // design.json cargo.ramp_hatch.upper_hatch.actuators (post-QA-r2, I-09): art markers MC36_HatchStrut_{L,R}_Fixed on the
        // tailcone and MC36_HatchStrut_{L,R}_Hatch on MC36_UpperHatch (the BayDoor transform); the builder creates the strut
        // renderers MC36_HatchStrut_{L,R} (mesh MC36_HatchStrut_Unit, local +Z 0..1) under the Fixed markers. Index 0 = L, 1 = R.
        // Missing names: the struts keep their built (closed) pose and nothing else changes.
        /// <summary>BayDoor transform of the upper hatch (design name_contract.doors); the hatch markers hang under it.</summary>
        public const string UpperHatch = "MC36_UpperHatch";
        public static readonly string[] HatchStrutFixedMarkers = { "MC36_HatchStrut_L_Fixed", "MC36_HatchStrut_R_Fixed" }; // .actuators[].fixed_marker
        public static readonly string[] HatchStrutHatchMarkers = { "MC36_HatchStrut_L_Hatch", "MC36_HatchStrut_R_Hatch" }; // .actuators[].hatch_marker
        public static readonly string[] HatchStruts = { "MC36_HatchStrut_L", "MC36_HatchStrut_R" };                         // .actuators.builder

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
