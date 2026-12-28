// HC74Names: every bundle name the HC-74 runtime depends on (R2 rewrite; W file of the MC-36 0.5.2 fork, FORK.md).
//
// Authority: the released build view Design/build-view.json (dc-1.7, schema hc74-build-view-1):
//   parts[].go_name                                   -> part GameObject names (unprefixed, shared with HC-77; 77 parts)
//   runtime.binding.name_contract.owned_names(_by_category) -> the 93 HC74_* names the bundle owns (doors, gear, hardpoints,
//                                                        engines, hold bays, CoM pins, ...)
//   runtime.binding.name_contract.shared_unprefixed_names.engine_parts -> Turbofan / JetNozzle parts (nacelle_*)
//   propulsion.engines[]                              -> engine 1..4 = port_outer, port_inner, starboard_inner, starboard_outer
//   gear.legs[].name / .component_object              -> leg frames / "<leg>_LandingGear" LandingGear GameObjects (5 legs)
//   cargo.sets[]                                      -> WeaponManager.hardpointSets order (11 sets), names, hardpoint transforms
// The per-instance data config (HC74.runtime.json "names" block, HC74RuntimeConfig) repeats the door / exit / gear / nozzle
// names; HC74ConfigCheck compares both at load and logs a mismatch once (the config wins for the feature that reads it).
//
// Rule (MC-36 lead ruling R5, view runtime.binding.rule): the runtime never relies on custom MonoBehaviours serialized in the
// bundle; it finds bundle transforms BY NAME. A bundle change that renames one of these objects updates this file in the same
// release. Missing or duplicate names log once and the feature that needs them stays native for that aircraft.
//
// Not ported (FORK.md D): MC-36 props / cores / BetaPivot, powered-lift flap devices, gunship turret sets, hatch-strut markers
// (HC-74 has HC74_RampStrut_L/R in the doors category instead; their runtime reader is an R3 door feature).
using System;

namespace HC74Runtime
{
    public static class HC74Names
    {
        // ---- identity: view runtime.binding.name_contract.{key, jsonKey, definition_strings} ------------------------
        /// <summary>UnitDefinition/AircraftDefinition jsonKey of the HC-74 (the default config instance's aircraft_key).</summary>
        public const string DefinitionKey = "HC74";
        public const string DisplayName = "HC-74";          // definition_strings.unitName / code
        /// <summary>Key form of every owned identifier (prefixes.owned_identifier: form + separator).</summary>
        public const string OwnedPrefix = "HC74_";

        // ---- parts (go_name = key, unprefixed): view parts[] -------------------------------------------------------
        /// <summary>Built prefab root GameObject (the Aircraft object) = the jsonKey; the view's root part go_name "root" is renamed
        /// by the builder (R2c round-status:39, R3 seam S4).</summary>
        public const string Root = DefinitionKey;
        public const string Cockpit = "cockpit";
        public const string FwdSideL = "fwd_side_L";
        public const string FwdSideR = "fwd_side_R";
        public const string KeelF = "keel_F";
        public const string FrontRamp = "front_ramp";          // CargoRamp host (front exit, section 1)
        public const string Ramp = "ramp";                     // CargoRamp host (rear exit)
        public const string Tailcone = "tailcone";
        public const string Fin = "fin";

        /// <summary>All 111 part GameObject names (view parts[].go_name, view order; 0.6.0 modular contract).</summary>
        public static readonly string[] AllParts =
        {
            "root", "cockpit", "fwd_side_L", "fwd_side_up_L", "fwd_side_R", "fwd_side_up_R", "keel_F", "front_ramp",
            "keel_B1", "keel_B2", "keel_B3", "keel_B4", "wall_FL_lo", "wall_FL_lo_B2", "wall_FL_up", "wall_FL_up_B2",
            "wall_FR_lo", "wall_FR_lo_B2", "wall_FR_up", "wall_FR_up_B2", "wall_AL_lo", "wall_AL_lo_B4", "wall_AL_up", "wall_AL_up_B4",
            "wall_AR_lo", "wall_AR_lo_B4", "wall_AR_up", "wall_AR_up_B4", "roof_F1", "roof_F2", "roof_AL", "roof_AL_aft",
            "roof_AR", "roof_AR_aft", "roof_A", "roof_A_aft", "ramp", "ramp_side_L", "ramp_side_aft_L", "aft_upper_L",
            "aft_upper_aft_L", "ramp_side_R", "ramp_side_aft_R", "aft_upper_R", "aft_upper_aft_R", "aft_crown", "aft_crown_fwd", "tailcone",
            "sponson_LF", "sponson_LA", "sponson_RF", "sponson_RA", "wing_inner_L", "wing_inner_le_in_L", "wing_inner_le_out_L", "wing_mid_L",
            "wing_mid_le_L", "wing_outer_L", "wing_outer_le_L", "wing_outboard_L", "wing_outboard_le_L", "wing_tip_L", "wing_tip_le_L", "flap_inner_L",
            "flap_mid_L", "flap_outer_L", "aileron_inner_L", "aileron_outer_L", "pylon_inner_L", "nacelle_inner_L", "pylon_outer_L", "nacelle_outer_L",
            "wing_inner_R", "wing_inner_le_in_R", "wing_inner_le_out_R", "wing_mid_R", "wing_mid_le_R", "wing_outer_R", "wing_outer_le_R", "wing_outboard_R",
            "wing_outboard_le_R", "wing_tip_R", "wing_tip_le_R", "flap_inner_R", "flap_mid_R", "flap_outer_R", "aileron_inner_R", "aileron_outer_R",
            "pylon_inner_R", "nacelle_inner_R", "pylon_outer_R", "nacelle_outer_R", "fin", "fin_le", "fin_upper", "fin_upper_le",
            "rudder_lower", "rudder_upper", "tail_bullet", "tailplane_L", "tailplane_le_in_L", "tailplane_outer_L", "tailplane_le_out_L", "elevator_inner_L",
            "elevator_outer_L", "tailplane_R", "tailplane_le_in_R", "tailplane_outer_R", "tailplane_le_out_R", "elevator_inner_R", "elevator_outer_R",
        };
        public const int PartCount = 111;

        // ---- engines: view propulsion.engines[] (index 0..3 = engine number 1..4) -----------------------------------
        public const int EngineCount = 4;
        /// <summary>Part that carries the Turbofan AND its one JetNozzle, per engine index (shared_unprefixed_names.engine_parts).</summary>
        public static readonly string[] EngineNacelles = { "nacelle_outer_L", "nacelle_inner_L", "nacelle_inner_R", "nacelle_outer_R" };
        /// <summary>view propulsion.engines[].id, per engine index.</summary>
        public static readonly string[] EngineIds = { "port_outer", "port_inner", "starboard_inner", "starboard_outer" };
        /// <summary>Owned engine marker stems (owned_names_by_category.engines): HC74_engine_{pos}_{Intake,FanFace,Exhaust,CoreExhaust,ThrustLine}.</summary>
        public static readonly string[] EngineMarkerStems = { "HC74_engine_outer_L", "HC74_engine_inner_L", "HC74_engine_inner_R", "HC74_engine_outer_R" };
        public const string ThrustLineSuffix = "_ThrustLine";
        public const string ExhaustSuffix = "_Exhaust";
        public const string CoreExhaustSuffix = "_CoreExhaust";
        /// <summary>Reverser visual objects HC74_Reverser_1..4 (owned_names_by_category.engines), per engine index.</summary>
        public static readonly string[] Reversers = { "HC74_Reverser_1", "HC74_Reverser_2", "HC74_Reverser_3", "HC74_Reverser_4" };
        /// <summary>R12 (0.5.8, HC-77 0.3.4 port): prefix of the fan / LP-turbine spin frames Fan_&lt;nacelle&gt; (art mod_nacelle.py
        /// fan_frame = 'Fan_' + part, a frame on the nacelle centreline at the fan face, fwd +Z / up +Y; not a config name).</summary>
        public const string FanFramePrefix = "Fan_";

        // ---- landing gear: view gear.legs[] (5 legs; 4 main bogies on the sponson pods) ------------------------------
        public const string LandingGearSuffix = "_LandingGear";
        public const string NoseGear = "HC74_NoseGear";
        public const string NoseGearObject = NoseGear + LandingGearSuffix;
        public static readonly string[] MainGear = { "HC74_MainBogie_LF", "HC74_MainBogie_LA", "HC74_MainBogie_RF", "HC74_MainBogie_RA" };
        public static readonly string[] MainGearObjects =
        {
            "HC74_MainBogie_LF" + LandingGearSuffix, "HC74_MainBogie_LA" + LandingGearSuffix,
            "HC74_MainBogie_RF" + LandingGearSuffix, "HC74_MainBogie_RA" + LandingGearSuffix,
        };

        // ---- doors: owned_names_by_category.doors ------------------------------------------------------------------
        public const string UpperHatch = "HC74_UpperHatch";       // BayDoor paired with the rear ramp
        public const string NoseVisor = "HC74_NoseVisor";         // BayDoor paired with the front ramp
        public static readonly string[] FrontLeaves = { "HC74_FrontRamp_S2", "HC74_FrontRamp_S3" };
        public static readonly string[] RampStruts = { "HC74_RampStrut_L", "HC74_RampStrut_R" };
        public const string CrewDoorL = "HC74_CrewDoor_L";
        public const string ServiceDoorR = "HC74_ServiceDoor_R";
        public static readonly string[] Canopies = { CrewDoorL, ServiceDoorR };

        // ---- hardpoint sets: view cargo.sets[] (index = WeaponManager.hardpointSets index) ---------------------------
        public const int SetCargoB1 = 0, SetCargoB2 = 1, SetCargoB3 = 2, SetCargoB4 = 3;
        public const int SetNoseExitB1 = 4, SetNoseExitB2 = 5;
        public const int SetPalletB1 = 6, SetPalletB2 = 7, SetPalletB3 = 8, SetPalletB4 = 9;
        public const int SetCargoLong = 10;
        public const int HardpointSetCount = 11;

        /// <summary>Set names in the loadout menu since 0.7.0 (game 0.35): one hold per exit (sets 0, 4, 10; Fix035.g.cs), sets 1, 2, 3 and 5 are retired and hidden,
        /// sets 6-9 take a pallet or a drone (HC74Drones.cs).</summary>
        public static readonly string[] SetNames =
        {
            "Cargo Hold (rear ramp)", "Cargo Bay 2 (rear exit)", "Cargo Bay 3 (rear exit)", "Cargo Bay 4 (rear exit)",
            "Nose Exit (front half, ground only)", "Nose Exit 2 (bay 2, ground only)",
            "Bay 1 (pallet or drone)", "Bay 2 (pallet or drone)", "Bay 3 (pallet or drone)", "Bay 4 (pallet or drone)",
            "Aft Half (rear ramp)",
        };

        /// <summary>view cargo.sets[].hardpoints[] transform names by set index (one hardpoint per set).</summary>
        public static readonly string[][] HardpointTransforms =
        {
            new[] { "HC74_CargoB1" }, new[] { "HC74_CargoB2" }, new[] { "HC74_CargoB3" }, new[] { "HC74_CargoB4" },
            new[] { "HC74_NoseExitB1" }, new[] { "HC74_NoseExitB2" },
            new[] { "HC74_PalletB1" }, new[] { "HC74_PalletB2" }, new[] { "HC74_PalletB3" }, new[] { "HC74_PalletB4" },
            new[] { "HC74_CargoLong" },
        };

        /// <summary>Sets released over the rear ramp (kind "rear cargo" / "rear cargo (long)").</summary>
        public static readonly int[] RearCargoSets = { SetCargoB1, SetCargoB2, SetCargoB3, SetCargoB4, SetCargoLong };
        /// <summary>Sets released through the nose (kind "front cargo", ground only).</summary>
        public static readonly int[] FrontCargoSets = { SetNoseExitB1, SetNoseExitB2 };
        /// <summary>Every MountedCargo set (rear + front).</summary>
        public static readonly int[] CargoSets = { SetCargoB1, SetCargoB2, SetCargoB3, SetCargoB4, SetNoseExitB1, SetNoseExitB2, SetCargoLong };
        /// <summary>Gun sets: none (the HC-74 carries no guns, brief "Weapons"); kept empty for the station helpers.</summary>
        public static readonly int[] GunSets = Array.Empty<int>();
        /// <summary>Palletized-weapon sets (kind "pallet weapons"; Armory HC74_* keys, Rapid Dragon runtime is R4).</summary>
        public static readonly int[] PalletSets = { SetPalletB1, SetPalletB2, SetPalletB3, SetPalletB4 };
        /// <summary>Prefix of the pallet hardpoint transforms HC74_PalletB1..B4 (config names.pallet_mount_prefix, design config_notes); NOT the Armory mount-key prefix (rapid_dragon.module_classes.mount_key_prefix, 0 of 36 keys). Read only by the config name-agreement check; no feature code resolves stations by it (R4c-int).</summary>
        public const string PalletMountPrefix = "HC74_Pallet";
        /// <summary>Hold bay markers B1..B4 (owned_names_by_category.hold_bays).</summary>
        public static readonly string[] HoldBays = { "HC74_HoldB1", "HC74_HoldB2", "HC74_HoldB3", "HC74_HoldB4" };

        // ---- cockpit UI (UI/ module) --------------------------------------------------------------------------------
        // Not in the dc-1.7 name contract: the runtime looks for these anchors in the instantiated HUD / MFD prefabs and uses the
        // fallback layout in HC74Config.HudUi when they are absent (always, until the builder adds them) [I].
        public const string HudAnchorReverser = "HC74_HUD_ReverserStatus";
        public const string MfdAnchorStores = "HC74_MFD_WeaponStations";
        public const string MfdAnchorDiagram = "HC74_MFD_HardpointDiagram";
        public const string MfdAnchorCountermeasures = "HC74_MFD_Countermeasures";
        // DS-16 (R4c runtime-fix): anchors of the high-lift gauge and the door status line (dc-1.8 cockpit app keys; the integration
        // aligns these four literals if the released design spells them differently). The bundle built on dc-1.7 carries the
        // MC-36-era "PoweredLiftGauge" anchors (Source/Art/mod_cockpit.py, Source/Editor/HC74StatusUiCockpit.cs) at the gauge's place:
        // the runtime takes them as the high-lift gauge host when the dc-1.8 name is absent. No door anchor exists yet (fallback).
        public const string HudAnchorHighLift = "HC74_HUD_HighLiftGauge";
        public const string HudAnchorDoorStatus = "HC74_HUD_DoorStatus";
        public const string MfdAnchorHighLift = "HC74_MFD_HighLiftGauge";
        public const string MfdAnchorDoorStatus = "HC74_MFD_DoorStatus";
        /// <summary>Legacy high-lift gauge anchors of the dc-1.7 bundle (MC-36 powered-lift name, same slot).</summary>
        public const string HudAnchorHighLiftLegacy = "HC74_HUD_PoweredLiftGauge";
        public const string MfdAnchorHighLiftLegacy = "HC74_MFD_PoweredLiftGauge";
        /// <summary>Roots the runtime itself creates under the managers (also used to refuse a second install).</summary>
        public const string UiHudRoot = "HC74_UI_HUD";
        public const string UiMfdRoot = "HC74_UI_MFD";

        /// <summary>Part names the R2 skeleton cannot work without (validated once per aircraft).</summary>
        public static readonly string[] RequiredByCore =
        {
            "nacelle_outer_L", "nacelle_inner_L", "nacelle_inner_R", "nacelle_outer_R", Ramp, FrontRamp, Cockpit,
        };

        /// <summary>True for the GameObject of one of the four main-bogie LandingGear components (exact builder names).</summary>
        internal static bool IsMainGear(string goName) => goName != null && Array.IndexOf(MainGearObjects, goName) >= 0;

        /// <summary>Set index of a hardpoint transform name, or -1.</summary>
        internal static int SetOfHardpoint(string transformName)
        {
            if (transformName == null) return -1;
            for (int s = 0; s < HardpointTransforms.Length; s++)
                if (Array.IndexOf(HardpointTransforms[s], transformName) >= 0) return s;
            return -1;
        }
    }
}
