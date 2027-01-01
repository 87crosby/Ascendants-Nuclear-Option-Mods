// PALA36Config.HudUi: every tunable of the cockpit UI module (HUD / MFD apps created at runtime).
//
// Source: design.json runtime.components."HUD/MFD apps" (schema.version 2.0; unchanged since 1.0) and the behavioural description of the MC-260
// apps in Design/audit/mc260-code.md section 2.3 (no MC-260 code was read). The set-index lists, pip count and reverser texts
// live in PALA36Config.Hud (core); this class only adds what the UI module itself needs. Values marked "runtime-chosen" have no
// design.json entry; their reason is given in the comment and they should move into the design contract at its next revision.
using UnityEngine;

namespace PALA36Runtime
{
    public static partial class PALA36Config
    {
        public static class HudUi
        {
            // ---- refresh rates --------------------------------------------------------------------------------------
            /// <summary>HUD apps refresh period (10 Hz). Runtime-chosen: the task bound is 5-10 Hz; the HUD shows moving flaps and
            /// reverser travel, so it takes the upper end. The native managers call Refresh every frame; the apps throttle.</summary>
            public const float HudRefreshInterval = 0.03f;
            /// <summary>MFD apps refresh period (5 Hz). Runtime-chosen: stores, doors and countermeasures change slowly.</summary>
            public const float MfdRefreshInterval = 0.03f;

            // ---- weapon station boxes ---------------------------------------------------------------------------------
            // The first five boxes ARE design.json runtime.components."HUD/MFD apps"."PALA36WeaponStationApp x5": sets [0] Wing Pylons,
            // [2] Cargo Bay Front, [1] Cargo Bay Rear, [3] Mission Bay, [4] Bomb Bay - built from PALA36Config.Hud.WeaponStationAppSets
            // (single source of truth). Runtime ADDITIONS (not in design.json yet; to be recorded there and in PARITY-MATRIX as
            // deliberate additions): a Radome box and a combined side-gun box (sets 6+7), so every loadable set has a readout.
            // Each box reads exactly the sets listed for it, and its label is taken from the live HardpointSet.name of the first of
            // those sets (fixes MC-260 B4 by construction).
            public static readonly int[][] ExtraStationBoxSets =
            {
                new[] { PALA36Names.SetRadome },
                new[] { PALA36Names.SetFrontTurret, PALA36Names.SetRearTurret },
            };
            /// <summary>Label override per extra box (null = live set name). Only the combined gun box needs one.</summary>
            public static readonly string[] ExtraStationBoxLabels = { null, "GUNS" };
            /// <summary>All boxes: the design x5 (Hud.WeaponStationAppSets, one set each) followed by the extras.</summary>
            public static readonly int[][] StationBoxSets = BuildStationBoxSets();
            /// <summary>Label override per box (null = live set name), same order as StationBoxSets.</summary>
            public static readonly string[] StationBoxLabels = BuildStationBoxLabels();

            static int[][] BuildStationBoxSets()
            {
                var design = Hud.WeaponStationAppSets;
                var all = new int[design.Length + ExtraStationBoxSets.Length][];
                for (int i = 0; i < design.Length; i++) all[i] = new[] { design[i] };
                for (int i = 0; i < ExtraStationBoxSets.Length; i++) all[design.Length + i] = ExtraStationBoxSets[i];
                return all;
            }

            static string[] BuildStationBoxLabels()
            {
                int n = Hud.WeaponStationAppSets.Length;
                var labels = new string[n + ExtraStationBoxLabels.Length];
                for (int i = 0; i < ExtraStationBoxLabels.Length; i++) labels[n + i] = ExtraStationBoxLabels[i];
                return labels;
            }
            /// <summary>Grid columns of the station boxes on the stores page. Runtime-chosen (7 boxes -> 2 x 4).</summary>
            public const int StationBoxColumns = 2;
            /// <summary>Box background alpha (mc260-code.md 2.3: "Background at alpha 0.1").</summary>
            public const float BoxBackgroundAlpha = 0.1f;
            /// <summary>Alpha of the "invalid" (nothing mounted) state colour. Runtime-chosen: native colour at 0.25 (the MC-260
            /// serialized white alpha 0.2 for its unavailable colour, mc260-code.md 2.3).</summary>
            public const float InvalidAlpha = 0.25f;
            public const string EmptySetText = "-";
            public const string NamesSeparator = " / ";
            public const string RampClosedText = "RAMP CLOSED";
            public const string RampMovingText = "RAMP MOVING";
            public const string RampOpenText = "RAMP OPEN";
            public const string RampLostText = "RAMP LOST";
            public const string DoorsClosedText = "DOORS CLOSED";
            public const string DoorsMovingText = "DOORS MOVING";
            public const string DoorsOpenText = "DOORS OPEN";
            public const string DoorsLostText = "DOORS LOST";
            /// <summary>BayDoor open fraction at or above which a door reads OPEN (native openAmount is clamped 0..1).</summary>
            public const float DoorOpenFraction = 0.999f;

            // ---- hardpoint diagram ------------------------------------------------------------------------------------
            // design.json "PALA36HardpointDiagramApp + 4 displays": Bay_L/R = set 4 hp 0/1, Wing_L/R = set 0 hp 0/1, 8 pips each
            // (PALA36Config.Hud.DiagramPips); "layout: vanilla GridLayoutGroup".
            public static readonly int[] DiagramPylonSets = { PALA36Names.SetWingPylons, PALA36Names.SetBombBay, PALA36Names.SetBombBay, PALA36Names.SetWingPylons };
            public static readonly int[] DiagramPylonHardpoints = { 0, 0, 1, 1 };
            public static readonly string[] DiagramPylonLabels = { "WING L", "BAY L", "BAY R", "WING R" };
            /// <summary>Normalised rects (xMin, yMin, xMax, yMax) of the four pylon displays in the diagram (top view, nose up).
            /// Runtime-chosen schematic: wing pylons under the wing bar, bomb bays inside the fuselage outline.</summary>
            public static readonly float[][] DiagramPylonRects =
            {
                new[] { 0.03f, 0.28f, 0.33f, 0.46f },
                new[] { 0.37f, 0.30f, 0.495f, 0.52f },
                new[] { 0.505f, 0.30f, 0.63f, 0.52f },
                new[] { 0.67f, 0.28f, 0.97f, 0.46f },
            };
            /// <summary>Pip grid columns (mc260-code.md 2.3: centred grid, 4 columns).</summary>
            public const int DiagramPipColumns = 4;
            /// <summary>Single-set occupancy markers along the fuselage: radome, cargo front, mission bay, cargo rear, side guns.</summary>
            public static readonly int[][] DiagramMarkerSets =
            {
                new[] { PALA36Names.SetRadome },
                new[] { PALA36Names.SetCargoBayFront },
                new[] { PALA36Names.SetMissionBay },
                new[] { PALA36Names.SetCargoBayRear },
                new[] { PALA36Names.SetFrontTurret },
                new[] { PALA36Names.SetRearTurret },
            };
            public static readonly string[] DiagramMarkerLabels = { "RDR", "FWD", "MSN", "AFT", "G1", "G2" };
            /// <summary>Fuselage outline and wing bar of the diagram (xMin, yMin, xMax, yMax). The outline spans the fuselage from the
            /// nose (top, y = yMax) to the tail (bottom, y = yMin).</summary>
            public static readonly float[] DiagramFuselageRect = { 0.36f, 0.04f, 0.64f, 0.98f };
            /// <summary>Fuselage length used to place markers by station: 38.6423 m (design.json geometry_overrides.fuselage_length,
            /// v2.0; v1.1 36 m; station s = metres aft of the nose tip, conventions.station). sync_check compares it.</summary>
            public const float DiagramFuselageLength = 38.6423f;
            /// <summary>Station s (m aft of the nose) of each marker, same order as DiagramMarkerSets, from the PALA-36 hardpoints
            /// (design.json cargo.sets[].hardpoints[0].design, s = -Y; v2.0 r4b): radome 22.40, cargo front 10.28 (r4b: front node
            /// 0.10 m aft, R4-08), mission bay 20.20 (r4b set 3), cargo rear 20.29, front gunport 7.39, rear gunport 24.86. sync_check
            /// compares them.</summary>
            public static readonly float[] DiagramMarkerStations = { 22.4f, 10.2804f, 20.2f, 20.2856f, 7.392f, 24.864f };
            /// <summary>Marker x extent (xMin, xMax): centreline stations inside the fuselage outline; the gunports on the left side
            /// (design.json runtime.components.PALA36GunshipState.weaponSide "Left").</summary>
            public static readonly float[][] DiagramMarkerX =
            {
                new[] { 0.40f, 0.60f },
                new[] { 0.39f, 0.61f },
                new[] { 0.39f, 0.61f },
                new[] { 0.39f, 0.61f },
                new[] { 0.24f, 0.35f },
                new[] { 0.24f, 0.35f },
            };
            /// <summary>Marker height (fraction of the diagram). v2.0: the mission bay (s 20.40) and the rear cargo station (s 20.29)
            /// nearly coincide, but the sets preclude each other (cargo.sets[3].precludingHardpointSets [1, 2, 4, 5]) and empty markers
            /// are hidden, so only one of the two is ever drawn; the radome marker (s 22.40) is 0.051 of the diagram from the rear
            /// cargo marker, so 0.046 keeps those separate.</summary>
            public const float DiagramMarkerHeight = 0.046f;
            /// <summary>Marker rects (xMin, yMin, xMax, yMax), same order, centred on y = yNose - s / L x (yNose - yTail).</summary>
            public static readonly float[][] DiagramMarkerRects = BuildMarkerRects();

            static float[][] BuildMarkerRects()
            {
                float yNose = DiagramFuselageRect[3], yTail = DiagramFuselageRect[1];
                var rects = new float[DiagramMarkerStations.Length][];
                for (int i = 0; i < rects.Length; i++)
                {
                    float y = yNose - DiagramMarkerStations[i] / DiagramFuselageLength * (yNose - yTail);
                    float h = DiagramMarkerHeight * 0.5f;
                    var x = DiagramMarkerX[i];
                    rects[i] = new[] { x[0], y - h, x[1], y + h };
                }
                return rects;
            }
            /// <summary>Markers of empty sets are hidden (mc260-code.md 2.3: hideWhenNoWeaponEquipped = 1); this also keeps the
            /// mutually exclusive cargo markers and bomb-bay displays (sets 1/2/3 vs 4) from overlapping. Pylon displays stay as dim
            /// outlines (deliberate: keeps the four-pylon picture readable).</summary>
            public const bool DiagramHideEmptyMarkers = true;
            public static readonly float[] DiagramWingRect = { 0.02f, 0.47f, 0.98f, 0.55f };
            /// <summary>Alpha of the airframe outline graphics. Runtime-chosen.</summary>
            public const float DiagramAirframeAlpha = 0.15f;

            // ---- countermeasures --------------------------------------------------------------------------------------
            // design.json "PALA36CountermeasureStatusApp": flares count / jammer charge; re-shows on loadout change (fixes B7).
            // design.json systems: FlareEjector ammo 256, RadarJammer chargeable.
            public const string FlareText = "FLARE";                 // mc260-code.md 2.3 / section 5 string dependency
            public const string JammerText = "JAMMER";               // fallback when Countermeasure.displayName is empty
            public const string NoCountermeasureText = "NO CM";
            public const string ActiveMarkerText = ">";
            /// <summary>Jammer charge below this reads Alert (mc260-code.md 2.3: "turning red below 50%").</summary>
            public const float JammerChargeAlert = 0.5f;

            // ---- reverser (HUD) ---------------------------------------------------------------------------------------
            // design.json "PALA36ReverserStatusApp": reads PALA36PropReverse state (fixes B6). Texts: PALA36Config.Hud.Reverser*Text.
            public const string ReverserTitle = "REVERSE";
            public const string ReverserDisarmedPlainText = "DISARMED";   // RUNTIME-API.md "HUD text" (no latch-speed inhibit)
            public const string ReverserOffText = "REVERSE OFF";          // feature switched off / failed
            public const string EngineDisarmedText = "DISARMED";
            public const string EngineArmedText = "ARMED";
            public const string EngineDeployedText = "DEPLOYED";
            public const string EngineInopText = "INOP";
            /// <summary>Hide the HUD reverser block in flight while every engine is DISARMED. Runtime-chosen (HUD clutter).</summary>
            public const bool ReverserHideAirborne = true;

            // ---- powered-lift gauge (HUD + MFD) -----------------------------------------------------------------------
            // design.json "PALA36PoweredLiftGauge x2": HUDExtras + TacScreen: flap angle, intensity = mean prop power ratio, asymmetry
            // warning, per-side angle (fixes B11).
            public const string FlapTitle = "POWERED LIFT";
            public const string FlapAutoText = "AUTO";
            public const string FlapManualText = "MANUAL";
            public const string FlapNativeText = "NATIVE";
            public const string FlapIntensityText = "THRUST";
            public const string FlapAsymmetricText = "ASYMMETRIC LIFT";
            /// <summary>Hide the HUD flap block while both sides are retracted, Auto and symmetric. Runtime-chosen (HUD clutter);
            /// the MFD instance is always shown.</summary>
            public const bool FlapHudHideWhenRetracted = true;
            public const float FlapRetractedEpsilon = 0.001f;

            // ---- HUD fallback layout (no named anchor in the HUDExtras prefab) ----------------------------------------
            // In "em": multiples of the native HUD text size (PlayerSettings.hudTextSize, 40 by default), relative to the HUD
            // centre where Aircraft.SetupLocalPlayerAndUI instantiates HUDExtras. Runtime-chosen: lower left / lower right of the
            // boresight, clear of the native centre symbology. Needs an in-game look (no named anchor yet in the bundle).
            public static readonly Vector2 HudReverserOffsetEm = new Vector2(-11f, -7f);
            public static readonly Vector2 HudReverserSizeEm = new Vector2(7f, 4.2f);
            public static readonly Vector2 HudFlapOffsetEm = new Vector2(11f, -7f);
            public static readonly Vector2 HudFlapSizeEm = new Vector2(7f, 4.2f);
            /// <summary>HUD text size as a fraction of PlayerSettings.hudTextSize (native gauges use fontSize - 4).</summary>
            public const float HudFontScale = 0.45f;

            // ---- MFD fallback layout (no named anchor in the tac-screen prefab) ---------------------------------------
            // Normalised rects (xMin, yMin, xMax, yMax) of the tac-screen canvas. Runtime-chosen; the AB-4 based screen is laid out as
            // 8 upright regions (design.json crew_cockpit.cockpit.tacScreen), so the bundle should provide the named anchors
            // (PALA36Names.MfdAnchor*) and these are only a visible default.
            public static readonly float[] MfdStoresRect = { 0.02f, 0.02f, 0.60f, 0.58f };
            public static readonly float[] MfdDiagramRect = { 0.62f, 0.02f, 0.98f, 0.58f };
            public static readonly float[] MfdCountermeasureRect = { 0.62f, 0.60f, 0.98f, 0.72f };
            public static readonly float[] MfdFlapRect = { 0.02f, 0.60f, 0.40f, 0.80f };
            /// <summary>MFD text height as a fraction of its row height (fonts follow the rect, so the canvas scale does not matter).</summary>
            public const float MfdRowFontFraction = 0.78f;
            /// <summary>Auto-size floor as a fraction of the row font (long weapon names shrink before they are cut).</summary>
            public const float MfdAutoSizeFloor = 0.5f;
        }
    }
}
