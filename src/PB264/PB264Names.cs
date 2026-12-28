// PB264Names: the single list of every bundle name the PB-264 runtime depends on (round r2 port, lane L; was the MC-36 fork copy).
// Synced: design.json schema.version "1.18" (generated "inputs-sha256:ae5e71dbc74631c7", SHA-256 b6056f73...072d); tools/sync_check.py 0 mismatches.
// First generated (r2) from Design/design.json 1.1 (generated "inputs-sha256:55737eeb686abd4d", SHA-256 b85ee46a...32cd) plus the
// lead ruling L16 operative names (builder contract BUILDER-API 0.3 wins over art and parts.json). design.json is the authority:
//   parts[].go_name                         -> the 45 part GameObject names (aircraft.partLookup; contact exclusion, laser host binder)
//   propulsion.engines[]                    -> nacelle_part / core_part / prop_part per engine number 1..4
//   gear.legs[].name / .component_object    -> hinge frames / "<leg>_LandingGear" objects (builder PB264SystemsGear.cs)
//   bay.sets[]                              -> hardpoint-set order 0-4 (Full, Fwd, Aft, LaserDorsal, LaserVentral), names, hardpoint
//                                              transforms (L16 PB264_HP_Bay*, PB264_HP_Laser*), bay doors and laser plugs
//   crew_cockpit.pilots[]                   -> Crew_1..4 markers; GameObjects Pilot / Copilot / Bombardier / DSO (L16)
//   runtime.binding.name_contract.cockpit_ui-> tac-screen anchors (design 1.1 lists none; the runtime falls back to its own layout)
// Not looked up by this runtime: PB264_PropDisc_* (native PropStrikeDetector), PB264_BayDoor_* (reached through Hardpoint.bayDoors),
// laser_*_cover (native Hardpoint.ShowPylon), Crew_* (native Pilot components; listed for the MFD crew label only).
//
// Rule (lead ruling R5): the runtime never relies on custom MonoBehaviours serialized in the bundle; it finds bundle transforms BY
// NAME. A bundle change that renames one of these objects must update this file in the same release and rerun
// Source/Runtime/tools/sync_check.py. Missing or duplicate names are logged once per aircraft and that feature stays native.
using System;

namespace PB264Runtime
{
    public static class PB264Names
    {
        // ---- identity -------------------------------------------------------------------------------------------
        /// <summary>design.json identity.key / definition."UnitDefinition/AircraftDefinition".jsonKey</summary>
        public const string DefinitionKey = "PB264";

        // ---- parts (design key -> GameObject name), design.json parts[].key / parts[].go_name ----------------------
        public const string Root = "PB264";                             // root (Unit.Awake renames the unit root; parts keep theirs)
        public const string Cockpit = "PB264_cockpit";                  // cockpit (the one glazed cockpit part, L7)
        public const string Forebody = "PB264_forebody";                // forebody (ventral laser host parent)
        public const string FwdCrown = "PB264_fwd_crown";               // fwd_crown
        public const string BayWallR = "PB264_bay_wall_R";              // bay_wall_R (BayDoor leaves FR / AR)
        public const string BayWallL = "PB264_bay_wall_L";              // bay_wall_L (BayDoor leaves FL / AL)
        public const string AftFuselage = "PB264_aft_fuselage";         // aft_fuselage (dorsal laser host parent)
        public const string AftBoom = "PB264_aft_boom";                 // aft_boom
        public const string Tailcone = "PB264_tailcone";                // tailcone
        public const string LaserVentral = "PB264_laser_ventral";       // laser_ventral (host UnitPart of set 4)
        public const string LaserDorsal = "PB264_laser_dorsal";         // laser_dorsal (host UnitPart of set 3)
        public const string WingInnerR = "PB264_wing_inner_R";          // wing_inner_R
        public const string WingInnerL = "PB264_wing_inner_L";          // wing_inner_L
        public const string FlapInnerR = "PB264_flap_inner_R";          // flap_inner_R
        public const string FlapInnerL = "PB264_flap_inner_L";          // flap_inner_L
        public const string WingMidR = "PB264_wing_mid_R";              // wing_mid_R
        public const string WingMidL = "PB264_wing_mid_L";              // wing_mid_L
        public const string FlapOuterR = "PB264_flap_outer_R";          // flap_outer_R
        public const string FlapOuterL = "PB264_flap_outer_L";          // flap_outer_L
        public const string WingOuterR = "PB264_wing_outer_R";          // wing_outer_R
        public const string WingOuterL = "PB264_wing_outer_L";          // wing_outer_L
        public const string AileronR = "PB264_aileron_R";               // aileron_R
        public const string AileronL = "PB264_aileron_L";               // aileron_L
        public const string WingTipR = "PB264_wing_tip_R";              // wing_tip_R
        public const string WingTipL = "PB264_wing_tip_L";              // wing_tip_L
        public const string NacelleInnerR = "PB264_nacelle_inner_R";    // nacelle_inner_R (engine 3)
        public const string NacelleInnerL = "PB264_nacelle_inner_L";    // nacelle_inner_L (engine 2)
        public const string NacelleOuterR = "PB264_nacelle_outer_R";    // nacelle_outer_R (engine 4)
        public const string NacelleOuterL = "PB264_nacelle_outer_L";    // nacelle_outer_L (engine 1)
        public const string CoreInnerR = "PB264_core_inner_R";          // core_inner_R (TurbineEngine + Transmission, engine 3)
        public const string CoreInnerL = "PB264_core_inner_L";          // core_inner_L (engine 2)
        public const string PropInnerR = "PB264_prop_inner_R";          // prop_inner_R (ConstantSpeedProp, engine 3)
        public const string PropInnerL = "PB264_prop_inner_L";          // prop_inner_L (engine 2)
        public const string CoreOuterR = "PB264_core_outer_R";          // core_outer_R (engine 4)
        public const string CoreOuterL = "PB264_core_outer_L";          // core_outer_L (engine 1)
        public const string PropOuterR = "PB264_prop_outer_R";          // prop_outer_R (engine 4)
        public const string PropOuterL = "PB264_prop_outer_L";          // prop_outer_L (engine 1)
        public const string TailplaneR = "PB264_tailplane_R";           // tailplane_R
        public const string TailplaneL = "PB264_tailplane_L";           // tailplane_L
        public const string ElevatorR = "PB264_elevator_R";             // elevator_R
        public const string ElevatorL = "PB264_elevator_L";             // elevator_L
        public const string FinR = "PB264_fin_R";                       // fin_R
        public const string FinL = "PB264_fin_L";                       // fin_L
        public const string RudderR = "PB264_rudder_R";                 // rudder_R
        public const string RudderL = "PB264_rudder_L";                 // rudder_L

        /// <summary>All 45 part GameObject names, in design.json parts[] order.</summary>
        public static readonly string[] AllParts =
        {
            Cockpit, Forebody, FwdCrown, Root, BayWallR, BayWallL, AftFuselage, AftBoom, Tailcone, LaserVentral, LaserDorsal,
            WingInnerR, WingInnerL, FlapInnerR, FlapInnerL, WingMidR, WingMidL, FlapOuterR, FlapOuterL, WingOuterR, WingOuterL,
            AileronR, AileronL, WingTipR, WingTipL, NacelleInnerR, NacelleInnerL, NacelleOuterR, NacelleOuterL,
            CoreInnerR, CoreInnerL, PropInnerR, PropInnerL, CoreOuterR, CoreOuterL, PropOuterR, PropOuterL,
            TailplaneR, TailplaneL, ElevatorR, ElevatorL, FinR, FinL, RudderR, RudderL,
        };

        // ---- engines: design.json propulsion.engines[] (number 1..4 = outer L, inner L, inner R, outer R) -----------
        /// <summary>Nacelle part per engine index 0..3 = engine number 1..4 (TurbineEngine criticalParts [core, nacelle]).</summary>
        public static readonly string[] EngineNacelles = { NacelleOuterL, NacelleInnerL, NacelleInnerR, NacelleOuterR };
        /// <summary>Core part carrying the TurbineEngine + Transmission per engine index (name_contract.engines).</summary>
        public static readonly string[] EngineCores = { CoreOuterL, CoreInnerL, CoreInnerR, CoreOuterR };
        /// <summary>Prop part (ConstantSpeedProp + PropStrikeDetector) per engine index 0..3 = engine number 1..4.</summary>
        public static readonly string[] EngineProps = { PropOuterL, PropInnerL, PropInnerR, PropOuterR };
        /// <summary>Dormant beta-visual pivot (forked reverse code; PB-264 has ReverseThrust 0 and no such transform). Never present.</summary>
        public const string BetaPivot = "BetaPivot";
        /// <summary>design.json parts[].aero.liftNormal.transform: "child 'LiftNormal' of the part".</summary>
        public const string LiftNormal = "LiftNormal";

        // ---- landing gear: design.json gear.legs[].name / .component_object --------------------------------------------
        public const string LandingGearSuffix = "_LandingGear";
        public const string NoseGear = "PB264_NoseGear";                                  // gear.legs[0].name (hinge frame)
        public const string NoseGearObject = NoseGear + LandingGearSuffix;              // gear.legs[0].component_object
        public static readonly string[] MainGear = { "PB264_MainGear_L", "PB264_MainGear_R" };          // gear.legs[1..2].name
        /// <summary>LandingGear GameObjects of the two four-wheel main bogies (weight on wheels).</summary>
        public static readonly string[] MainGearObjects = { "PB264_MainGear_L" + LandingGearSuffix, "PB264_MainGear_R" + LandingGearSuffix };

        // ---- crew: design.json crew_cockpit.pilots[] (L9 crew 4, L16 names) ---------------------------------------------
        /// <summary>Pilot GameObject names (L16), index 0..3 = Crew_1..4.</summary>
        public static readonly string[] CrewNames = { "Pilot", "Copilot", "Bombardier", "DSO" };
        /// <summary>Art markers the builder places each Pilot root at (crew_cockpit.pilots[].marker).</summary>
        public static readonly string[] CrewMarkers = { "Crew_1", "Crew_2", "Crew_3", "Crew_4" };
        /// <summary>Index of the defensive-systems officer (crew_cockpit.pilots[3].role "DSO / flight engineer"): owner of the laser page.</summary>
        public const int CrewDso = 3;
        /// <summary>crew_cockpit.canopies: none (no ejecting canopy; the crack Canopy is not in Aircraft.canopies, G-09).</summary>
        public static readonly string[] Canopies = new string[0];

        // ---- hardpoint sets: design.json bay.sets[] (index = WeaponManager.hardpointSets index; L3 laser sets last) --------
        public const int SetFull = 0;
        public const int SetFwd = 1;
        public const int SetAft = 2;
        public const int SetLaserDorsal = 3;
        public const int SetLaserVentral = 4;
        public const int HardpointSetCount = 5;

        /// <summary>design.json bay.sets[].name, by set index (labels for the MFD; checked against the bundle once).</summary>
        public static readonly string[] SetNames = { "Bomb Bay (Full)", "Bomb Bay (Forward)", "Bomb Bay (Aft)", "Dorsal Laser", "Ventral Laser" };
        /// <summary>Bomb-bay sets (Full precludes Fwd / Aft: bay.sets[0].precludingHardpointSets [1, 2]).</summary>
        public static readonly int[] BaySets = { SetFull, SetFwd, SetAft };
        /// <summary>Laser sets (options [null, PB264_Laser*] after the Armory op; L10).</summary>
        public static readonly int[] LaserSets = { SetLaserDorsal, SetLaserVentral };

        /// <summary>design.json bay.sets[].hardpoints[].transform, by set index then hardpoint order (L16).</summary>
        public static readonly string[][] HardpointTransforms =
        {
            new[] { "PB264_HP_BayFull" },
            new[] { "PB264_HP_BayFwd" },
            new[] { "PB264_HP_BayAft" },
            new[] { "PB264_HP_LaserDorsal" },
            new[] { "PB264_HP_LaserVentral" },
        };
        /// <summary>design.json bay.doors.leaves[].name (BayDoor leaves; Full = all four, Fwd = FL/FR, Aft = AL/AR).</summary>
        public static readonly string[] BayDoors = { "PB264_BayDoor_FL", "PB264_BayDoor_FR", "PB264_BayDoor_AL", "PB264_BayDoor_AR" };
        /// <summary>design.json bay.sets[3|4].plug: blanking caps shown when a laser set is empty (native Hardpoint.ShowPylon).</summary>
        public static readonly string[] LaserPlugs = { "laser_dorsal_cover", "laser_ventral_cover" };

        // ---- cockpit UI (UI/ module): tac-screen anchors -----------------------------------------------------------------
        // design.json runtime.binding.name_contract.cockpit_ui (1.1: empty list). When the instantiated tac-screen prefab has a
        // RectTransform with one of these names, the runtime builds that app inside it; otherwise it uses PB264Config.HudUi's
        // fallback layout. No HUD apps on PB-264 (runtime.not_reproduced: reverser / powered lift).
        public const string MfdAnchorStores = "PB264_MFD_WeaponStations";
        public const string MfdAnchorDiagram = "PB264_MFD_HardpointDiagram";
        public const string MfdAnchorCountermeasures = "PB264_MFD_Countermeasures";
        /// <summary>DSO laser-defence page (cosmetic, read-only: per-head state and power fraction; no targeting code).</summary>
        public const string MfdAnchorLaserDefence = "PB264_MFD_LaserDefence";
        /// <summary>Root the runtime itself creates under the tac-screen canvas (also used to refuse a second install).</summary>
        public const string UiMfdRoot = "PB264_UI_MFD";

        /// <summary>Part names the core runtime cannot work without (validated once per aircraft): the four engine modules.</summary>
        public static readonly string[] RequiredByCore =
        {
            NacelleOuterL, NacelleInnerL, NacelleInnerR, NacelleOuterR,
            PropOuterL, PropInnerL, PropInnerR, PropOuterR,
            CoreOuterL, CoreInnerL, CoreInnerR, CoreOuterR,
        };

        /// <summary>True for the GameObject of one of the two main-bogie LandingGear components (exact builder names).</summary>
        internal static bool IsMainGear(string goName) =>
            goName != null && Array.IndexOf(MainGearObjects, goName) >= 0;
    }
}
