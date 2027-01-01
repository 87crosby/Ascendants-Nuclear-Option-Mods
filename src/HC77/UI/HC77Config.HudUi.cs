// HC77Config.HudUi: every tunable of the cockpit UI module (HUD / MFD apps created at runtime).
//
// Source: design.json runtime.components."HUD/MFD apps" (schema.version 2.0; unchanged since 1.0) and the behavioural description of the MC-260
// apps in Design/audit/mc260-code.md section 2.3 (no MC-260 code was read). The set-index lists, pip count and reverser texts
// live in HC77Config.Hud (core); this class only adds what the UI module itself needs. Values marked "runtime-chosen" have no
// design.json entry; their reason is given in the comment and they should move into the design contract at its next revision.
using UnityEngine;

namespace HC77Runtime
{
    public static partial class HC77Config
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
            // R4 runtime-B2: one box per loadable set [V design.json dc-1.7 functional.crew_cockpit.cockpit.tac_screen_apps.HC77
            // "HC77WeaponStationApp x (one per loadable set)"; cargo.sets = 11: 0-3 rear cargo, 4-5 nose exit, 6-9 pallet bays,
            // 10 long items] (HC77UiStoresLogic.BoxSets). Labels = the live HardpointSet.name of each set (MC-260 B4 fix by
            // construction). The R2 MC-36 boxes (Hud.WeaponStationAppSets x5 + radome / "GUNS" extras) are gone.
            public static readonly int[][] StationBoxSets = Logic.HC77UiStoresLogic.BoxSets(HC77Names.HardpointSetCount);
            /// <summary>Label override per box (null = live set name), same order as StationBoxSets.</summary>
            public static readonly string[] StationBoxLabels = new string[HC77Names.HardpointSetCount];
            /// <summary>Grid columns of the station boxes on the stores page. Runtime-chosen (11 boxes -> 2 x 6).</summary>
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
            // R4 runtime-B2 port: one marker per loadable set at its live hardpoint station (HC77HardpointDiagramApp); the MC-36
            // constant table (fuselage 38.6423 m, radome / gunport stations, wing pylons) is removed - no view value in the runtime.
            /// <summary>Fuselage outline and wing bar of the diagram (xMin, yMin, xMax, yMax); nose at the top (yMax). Runtime-chosen.</summary>
            public static readonly float[] DiagramFuselageRect = { 0.30f, 0.03f, 0.70f, 0.97f };
            public static readonly float[] DiagramWingRect = { 0.02f, 0.46f, 0.98f, 0.53f };
            /// <summary>Marker height (fraction of the diagram). Runtime-chosen: 4 bays over the hold, kinds of one bay preclude each other.</summary>
            public const float DiagramMarkerHeight = 0.06f;
            /// <summary>Markers of empty sets are hidden (mc260-code.md 2.3: hideWhenNoWeaponEquipped = 1).</summary>
            public const bool DiagramHideEmptyMarkers = true;
            /// <summary>Alpha of the airframe outline graphics. Runtime-chosen.</summary>
            public const float DiagramAirframeAlpha = 0.15f;

            // ---- countermeasures --------------------------------------------------------------------------------------
            // design.json "HC77CountermeasureStatusApp": flares count / jammer charge; re-shows on loadout change (fixes B7).
            // design.json systems: FlareEjector ammo 256, RadarJammer chargeable.
            public const string FlareText = "FLARE";                 // mc260-code.md 2.3 / section 5 string dependency
            public const string JammerText = "JAMMER";               // fallback when Countermeasure.displayName is empty
            public const string NoCountermeasureText = "NO CM";
            public const string ActiveMarkerText = ">";
            /// <summary>Jammer charge below this reads Alert (mc260-code.md 2.3: "turning red below 50%").</summary>
            public const float JammerChargeAlert = 0.5f;

            // ---- reverser (HUD) ---------------------------------------------------------------------------------------
            // design.json "HC77ReverserStatusApp": reads HC77PropReverse state (fixes B6). Texts: HC77Config.Hud.Reverser*Text.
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
            // design.json "HC77PoweredLiftGauge x2": HUDExtras + TacScreen: flap angle, intensity = mean prop power ratio, asymmetry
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

            // ---- high-lift gauge + door status (R4 runtime-B2; HUD + MFD) ---------------------------------------------
            public const string HighLiftTitle = "HIGH LIFT";
            /// <summary>Shown when the S2-26 blowback clamp holds the flaps below the lever detent.</summary>
            public const string HighLiftBlowbackText = "BLOWBACK";
            public const string DoorsUnavailableText = "DOORS N/A";
            /// <summary>Prefix of HC77DoorController.StatusLine when the rear pair is latched closed (HC77DoorLogic.cs:375-380).</summary>
            public const string DoorsRearClosedPrefix = "DOORS R CLOSED";
            public static readonly Vector2 HudDoorOffsetEm = new Vector2(0f, -9.5f);
            public static readonly Vector2 HudDoorSizeEm = new Vector2(16f, 1.4f);
            public static readonly float[] MfdDoorRect = { 0.02f, 0.82f, 0.98f, 0.90f };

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
            // (HC77Names.MfdAnchor*) and these are only a visible default.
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
