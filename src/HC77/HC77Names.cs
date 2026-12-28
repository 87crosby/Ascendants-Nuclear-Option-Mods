// HC77Names: every bundle name the HC-77 runtime depends on (R2 rewrite; W file of the MC-36 0.5.2 fork, FORK.md).
//
// Authority: the released build view Design/build-view.json (dc-1.7, schema hc77-build-view-1):
//   parts[].go_name                                   -> part GameObject names (unprefixed, shared with HC-77; 77 parts)
//   runtime.binding.name_contract.owned_names(_by_category) -> the 93 HC77_* names the bundle owns (doors, gear, hardpoints,
//                                                        engines, hold bays, CoM pins, ...)
//   runtime.binding.name_contract.shared_unprefixed_names.engine_parts -> Turbofan / JetNozzle parts (nacelle_*)
//   propulsion.engines[]                              -> engine 1..4 = port_outer, port_inner, starboard_inner, starboard_outer
//   gear.legs[].name / .component_object              -> leg frames / "<leg>_LandingGear" LandingGear GameObjects (5 legs)
//   cargo.sets[]                                      -> WeaponManager.hardpointSets order (11 sets), names, hardpoint transforms
// The per-instance data config (HC77.runtime.json "names" block, HC77RuntimeConfig) repeats the door / exit / gear / nozzle
// names; HC77ConfigCheck compares both at load and logs a mismatch once (the config wins for the feature that reads it).
//
// Rule (MC-36 lead ruling R5, view runtime.binding.rule): the runtime never relies on custom MonoBehaviours serialized in the
// bundle; it finds bundle transforms BY NAME. A bundle change that renames one of these objects updates this file in the same
// release. Missing or duplicate names log once and the feature that needs them stays native for that aircraft.
//
// Not ported (FORK.md D): MC-36 props / cores / BetaPivot, powered-lift flap devices, gunship turret sets, hatch-strut markers
// (HC-77 has HC77_RampStrut_L/R in the doors category instead; their runtime reader is an R3 door feature).
using System;

namespace HC77Runtime
{
    public static class HC77Names
    {
        // ---- identity: view runtime.binding.name_contract.{key, jsonKey, definition_strings} ------------------------
        /// <summary>UnitDefinition/AircraftDefinition jsonKey of the HC-77 (the default config instance's aircraft_key).</summary>
        public const string DefinitionKey = "HC77";
        public const string DisplayName = "HC-77";          // definition_strings.unitName / code
        /// <summary>Key form of every owned identifier (prefixes.owned_identifier: form + separator).</summary>
        public const string OwnedPrefix = "HC77_";
        /// <summary>HC-77 R1 (lane B): prefix of the Armory mount keys HC-77 flies (the HC-74 pallet / cargo mounts of Armory 1.3.x,
        /// never renamed). Split from <see cref="OwnedPrefix"/>: HC77_ names HC-77's own markers and textures only.</summary>
        public const string ArmoryMountPrefix = "HC74_";
        /// <summary>HC-77 R1 (lane B): the data config lives in BepInEx/config/HC77/ (HC-74's live DLL globs only the top-level
        /// BepInEx/config/*.runtime.json, so it never sees this file and never owns an HC77 aircraft).</summary>
        public const string ConfigSubfolder = "HC77";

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
        /// <summary>HC-77 R2a (DECISIONS L6a): the tail root = left fin (HC-74 role "fin"), joint fin_L -> aft_crown carrying all 11 tail parts.</summary>
        public const string Fin = "fin_L";
        /// <summary>HC-77 R2a (L6a): the 11 tail parts, HC-74 role map 1:1 (fin -> fin_L, fin_upper -> fin_R, rudder_lower / upper ->
        /// rudder_L / R, tail_bullet -> tail_fairing, tailplanes and elevators by name). Each carries a runtime mass.part_overrides row (L23).</summary>
        public static readonly string[] TailParts =
        {
            "fin_L", "fin_R", "rudder_L", "rudder_R", "tail_fairing",
            "tailplane_L", "elevator_inner_L", "elevator_outer_L", "tailplane_R", "elevator_inner_R", "elevator_outer_R",
        };
        /// <summary>HC-74 role of each <see cref="TailParts"/> entry (same index; PARITY-ALLOWLIST tail.part_map).</summary>
        public static readonly string[] TailRolesSource =
        {
            "fin", "fin_upper", "rudder_lower", "rudder_upper", "tail_bullet",
            "tailplane_L", "elevator_inner_L", "elevator_outer_L", "tailplane_R", "elevator_inner_R", "elevator_outer_R",
        };

        /// <summary>All 77 part GameObject names (view parts[].go_name, view order).</summary>
        public static readonly string[] AllParts =
        {
            "root", "cockpit", "fwd_side_L", "fwd_side_R", "keel_F", "front_ramp", "keel_B1", "keel_B2", "keel_B3", "keel_B4",
            "wall_FL_lo", "wall_FL_up", "wall_FR_lo", "wall_FR_up", "wall_AL_lo", "wall_AL_up", "wall_AR_lo", "wall_AR_up",
            "roof_F1", "roof_F2", "roof_AL", "roof_AR", "roof_A", "ramp", "ramp_side_L", "ramp_side_aft_L", "aft_upper_L",
            "aft_upper_aft_L", "ramp_side_R", "ramp_side_aft_R", "aft_upper_R", "aft_upper_aft_R", "aft_crown", "tailcone",
            "sponson_LF", "sponson_LA", "sponson_RF", "sponson_RA",
            "wing_inner_L", "wing_mid_L", "wing_outer_L", "wing_outboard_L", "wing_tip_L", "flap_inner_L", "flap_mid_L", "flap_outer_L",
            "aileron_inner_L", "aileron_outer_L", "pylon_inner_L", "nacelle_inner_L", "pylon_outer_L", "nacelle_outer_L",
            "wing_inner_R", "wing_mid_R", "wing_outer_R", "wing_outboard_R", "wing_tip_R", "flap_inner_R", "flap_mid_R", "flap_outer_R",
            "aileron_inner_R", "aileron_outer_R", "pylon_inner_R", "nacelle_inner_R", "pylon_outer_R", "nacelle_outer_R",
            "fin_L", "fin_R", "rudder_L", "rudder_R", "tail_fairing",
            "tailplane_L", "elevator_inner_L", "elevator_outer_L", "tailplane_R", "elevator_inner_R", "elevator_outer_R",
        };
        /// <summary>Exactly 77 (review RV-07: HC-74's AI-eject ratio "fin subtree >= 10 of 77" keeps its one-part margin, L6a).</summary>
        public const int PartCount = 77;

        // Additional parts from the 0.4.0 split. Only these 32 use the HC77_ prefix in the prefab.
        // Keep the base 77-name design contract separate for the original systems and tail overrides.
        internal const int StructuralPartCount = 109;
        internal static readonly string[] SplitParts =
        {
            "fwd_side_up_L", "fwd_side_up_R", "wall_FML_lo", "wall_CFL_lo",
            "wall_FML_up", "wall_CFL_up", "wall_FMR_lo", "wall_CFR_lo",
            "wall_FMR_up", "wall_CFR_up", "wall_AML_lo", "wall_CAL_lo",
            "wall_AML_up", "wall_CAL_up", "wall_AMR_lo", "wall_CAR_lo",
            "wall_AMR_up", "wall_CAR_up", "roof_F1_aft", "roof_F2_fwd",
            "roof_AL_aft", "roof_AR_aft", "roof_A_aft", "ramp_side_mid_L",
            "ramp_side_tip_L", "aft_upper_mid_L", "aft_upper_tip_L", "ramp_side_mid_R",
            "ramp_side_tip_R", "aft_upper_mid_R", "aft_upper_tip_R", "aft_crown_aft",
        };

        // ---- engines: view propulsion.engines[] (index 0..3 = engine number 1..4) -----------------------------------
        public const int EngineCount = 4;
        /// <summary>Part that carries the Turbofan AND its one JetNozzle, per engine index (shared_unprefixed_names.engine_parts).</summary>
        public static readonly string[] EngineNacelles = { "nacelle_outer_L", "nacelle_inner_L", "nacelle_inner_R", "nacelle_outer_R" };
        /// <summary>view propulsion.engines[].id, per engine index.</summary>
        public static readonly string[] EngineIds = { "port_outer", "port_inner", "starboard_inner", "starboard_outer" };
        /// <summary>Owned engine marker stems (owned_names_by_category.engines): HC77_engine_{pos}_{Intake,FanFace,Exhaust,CoreExhaust,ThrustLine}.</summary>
        public static readonly string[] EngineMarkerStems = { "HC77_engine_outer_L", "HC77_engine_inner_L", "HC77_engine_inner_R", "HC77_engine_outer_R" };
        public const string ThrustLineSuffix = "_ThrustLine";
        public const string ExhaustSuffix = "_Exhaust";
        public const string CoreExhaustSuffix = "_CoreExhaust";
        /// <summary>Reverser visual objects HC77_Reverser_1..4 (owned_names_by_category.engines), per engine index.</summary>
        public static readonly string[] Reversers = { "HC77_Reverser_1", "HC77_Reverser_2", "HC77_Reverser_3", "HC77_Reverser_4" };
        /// <summary>Prefix of the fan/LP-turbine spin frames Fan_&lt;nacelle&gt; (propulsion.marker_contract.fan_spin_frame).</summary>
        public const string FanFramePrefix = "Fan_";

        // ---- landing gear: view gear.legs[] (5 legs; 4 main bogies on the sponson pods) ------------------------------
        public const string LandingGearSuffix = "_LandingGear";
        public const string NoseGear = "HC77_NoseGear";
        public const string NoseGearObject = NoseGear + LandingGearSuffix;
        public static readonly string[] MainGear = { "HC77_MainBogie_LF", "HC77_MainBogie_LA", "HC77_MainBogie_RF", "HC77_MainBogie_RA" };
        public static readonly string[] MainGearObjects =
        {
            "HC77_MainBogie_LF" + LandingGearSuffix, "HC77_MainBogie_LA" + LandingGearSuffix,
            "HC77_MainBogie_RF" + LandingGearSuffix, "HC77_MainBogie_RA" + LandingGearSuffix,
        };

        // ---- doors: owned_names_by_category.doors ------------------------------------------------------------------
        public const string UpperHatch = "HC77_UpperHatch";       // BayDoor paired with the rear ramp
        public const string NoseVisor = "HC77_NoseVisor";         // BayDoor paired with the front ramp
        public static readonly string[] FrontLeaves = { "HC77_FrontRamp_S2", "HC77_FrontRamp_S3" };
        public static readonly string[] RampStruts = { "HC77_RampStrut_L", "HC77_RampStrut_R" };
        public const string CrewDoorL = "HC77_CrewDoor_L";
        public const string ServiceDoorR = "HC77_ServiceDoor_R";
        public static readonly string[] Canopies = { CrewDoorL, ServiceDoorR };

        // ---- hardpoint sets: view cargo.sets[] (index = WeaponManager.hardpointSets index) ---------------------------
        public const int SetCargoB1 = 0, SetCargoB2 = 1, SetCargoB3 = 2, SetCargoB4 = 3;
        public const int SetNoseExitB1 = 4, SetNoseExitB2 = 5;
        public const int SetPalletB1 = 6, SetPalletB2 = 7, SetPalletB3 = 8, SetPalletB4 = 9;
        public const int SetCargoLong = 10;
        public const int HardpointSetCount = 11;

        /// <summary>view cargo.sets[].name by set index.</summary>
        public static readonly string[] SetNames =
        {
            "Cargo Hold (rear ramp)", "Drone Bay Front (2 x Q-4D)", "Drone Bay Middle (2 x Q-4D)", "Drone Bay Rear (2 x Q-4D)",   // game 0.35: Fix035.g.cs, HC77DroneLayout
            "Nose Exit (front half, ground only)", "Nose Exit 2 (bay 2, ground only)",
            "Pallet Bay 1 (Rapid Dragon)", "Pallet Bay 2 (Rapid Dragon)", "Pallet Bay 3 (Rapid Dragon)", "Pallet Bay 4 (Rapid Dragon)",
            "Aft Half (rear ramp)",
        };

        /// <summary>view cargo.sets[].hardpoints[] transform names by set index (one hardpoint per set).</summary>
        public static readonly string[][] HardpointTransforms =
        {
            new[] { "HC77_CargoB1" }, new[] { "HC77_CargoB2" }, new[] { "HC77_CargoB3" }, new[] { "HC77_CargoB4" },
            new[] { "HC77_NoseExitB1" }, new[] { "HC77_NoseExitB2" },
            new[] { "HC77_PalletB1" }, new[] { "HC77_PalletB2" }, new[] { "HC77_PalletB3" }, new[] { "HC77_PalletB4" },
            new[] { "HC77_CargoLong" },
        };

        /// <summary>Sets released over the rear ramp (kind "rear cargo" / "rear cargo (long)").</summary>
        public static readonly int[] RearCargoSets = { SetCargoB1, SetCargoB2, SetCargoB3, SetCargoB4, SetCargoLong };
        /// <summary>Sets released through the nose (kind "front cargo", ground only).</summary>
        public static readonly int[] FrontCargoSets = { SetNoseExitB1, SetNoseExitB2 };
        /// <summary>Every MountedCargo set (rear + front).</summary>
        public static readonly int[] CargoSets = { SetCargoB1, SetCargoB2, SetCargoB3, SetCargoB4, SetNoseExitB1, SetNoseExitB2, SetCargoLong };
        /// <summary>Gun sets: none (the HC-77 carries no guns, brief "Weapons"); kept empty for the station helpers.</summary>
        public static readonly int[] GunSets = Array.Empty<int>();
        /// <summary>Palletized-weapon sets (kind "pallet weapons"; Armory HC77_* keys, Rapid Dragon runtime is R4).</summary>
        public static readonly int[] PalletSets = { SetPalletB1, SetPalletB2, SetPalletB3, SetPalletB4 };
        /// <summary>Prefix of the pallet hardpoint transforms HC77_PalletB1..B4 (config names.pallet_mount_prefix, design config_notes); NOT the Armory mount-key prefix (rapid_dragon.module_classes.mount_key_prefix, 0 of 36 keys). Read only by the config name-agreement check; no feature code resolves stations by it (R4c-int).</summary>
        public const string PalletMountPrefix = "HC77_Pallet";
        /// <summary>Hold bay markers B1..B4 (owned_names_by_category.hold_bays).</summary>
        public static readonly string[] HoldBays = { "HC77_HoldB1", "HC77_HoldB2", "HC77_HoldB3", "HC77_HoldB4" };

        // ---- cockpit UI (UI/ module) --------------------------------------------------------------------------------
        // Not in the dc-1.7 name contract: the runtime looks for these anchors in the instantiated HUD / MFD prefabs and uses the
        // fallback layout in HC77Config.HudUi when they are absent (always, until the builder adds them) [I].
        public const string HudAnchorReverser = "HC77_HUD_ReverserStatus";
        public const string MfdAnchorStores = "HC77_MFD_WeaponStations";
        public const string MfdAnchorDiagram = "HC77_MFD_HardpointDiagram";
        public const string MfdAnchorCountermeasures = "HC77_MFD_Countermeasures";
        // DS-16 (R4c runtime-fix): anchors of the high-lift gauge and the door status line (dc-1.8 cockpit app keys; the integration
        // aligns these four literals if the released design spells them differently). The bundle built on dc-1.7 carries the
        // MC-36-era "PoweredLiftGauge" anchors (Source/Art/mod_cockpit.py, Source/Editor/HC77StatusUiCockpit.cs) at the gauge's place:
        // the runtime takes them as the high-lift gauge host when the dc-1.8 name is absent. No door anchor exists yet (fallback).
        public const string HudAnchorHighLift = "HC77_HUD_HighLiftGauge";
        public const string HudAnchorDoorStatus = "HC77_HUD_DoorStatus";
        public const string MfdAnchorHighLift = "HC77_MFD_HighLiftGauge";
        public const string MfdAnchorDoorStatus = "HC77_MFD_DoorStatus";
        /// <summary>Legacy high-lift gauge anchors of the dc-1.7 bundle (MC-36 powered-lift name, same slot).</summary>
        public const string HudAnchorHighLiftLegacy = "HC77_HUD_PoweredLiftGauge";
        public const string MfdAnchorHighLiftLegacy = "HC77_MFD_PoweredLiftGauge";
        /// <summary>Roots the runtime itself creates under the managers (also used to refuse a second install).</summary>
        public const string UiHudRoot = "HC77_UI_HUD";
        public const string UiMfdRoot = "HC77_UI_MFD";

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
