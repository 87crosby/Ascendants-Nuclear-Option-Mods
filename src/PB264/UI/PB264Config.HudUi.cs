// PB264Config.HudUi: every tunable of the cockpit UI module (tac-screen apps created at runtime). Round r2 port (lane L).
//
// Source: design.json 1.1 bay.sets (0 Full, 1 Fwd, 2 Aft, 3 Dorsal Laser, 4 Ventral Laser), bay.clear_envelope, geometry_overrides,
// lasers.heads, lasers_spec aircraft_side.power_supply, and the behavioural description of the MC-260 apps (mc260-code.md 2.3; no
// MC-260 code read). PB-264 has no HUD apps (runtime.not_reproduced: reverser, powered lift); all apps live on the tac screen.
// Values marked "runtime-chosen" have no design.json entry; their reason is in the comment. sync_check.py compares the rest.
using UnityEngine;

namespace PB264Runtime
{
    public static partial class PB264Config
    {
        public static class HudUi
        {
            // ---- refresh rates --------------------------------------------------------------------------------------
            /// <summary>HUD apps refresh period (kept for the shared base class; PB-264 installs no HUD app).</summary>
            public const float HudRefreshInterval = 0.03f;
            /// <summary>MFD apps refresh period (5 Hz). Runtime-chosen: stores, doors and countermeasures change slowly.</summary>
            public const float MfdRefreshInterval = 0.03f;
            /// <summary>Laser-defence page refresh period (10 Hz). Runtime-chosen: firing bursts are short (Laser.LateUpdate stops the
            /// beam 0.2 s after the last Fire), so the page samples faster than the stores page.</summary>
            public const float LaserRefreshInterval = 0.03f;

            // ---- weapon station boxes ---------------------------------------------------------------------------------
            // One box per design set (PB264Config.Hud.WeaponStationAppSets: 0 Full, 1 Fwd, 2 Aft, 3 Dorsal Laser, 4 Ventral Laser). Each box
            // reads exactly its set, and its label is the live HardpointSet.name of that set (fixes MC-260 B4 by construction).
            public static readonly int[][] StationBoxSets = BuildStationBoxSets();
            /// <summary>Label override per box (null = live set name), same order as StationBoxSets.</summary>
            public static readonly string[] StationBoxLabels = new string[PB264Names.HardpointSetCount];

            static int[][] BuildStationBoxSets()
            {
                var design = Hud.WeaponStationAppSets;
                var all = new int[design.Length][];
                for (int i = 0; i < design.Length; i++) all[i] = new[] { design[i] };
                return all;
            }
            /// <summary>Grid columns of the station boxes on the stores page. Runtime-chosen (5 boxes -> 2 x 3: bay sets left / right,
            /// lasers below).</summary>
            public const int StationBoxColumns = 2;
            /// <summary>Box background alpha (mc260-code.md 2.3: "Background at alpha 0.1").</summary>
            public const float BoxBackgroundAlpha = 0.1f;
            /// <summary>Alpha of the "invalid" (nothing mounted) state colour. Runtime-chosen: native colour at 0.25.</summary>
            public const float InvalidAlpha = 0.25f;
            public const string EmptySetText = "-";
            public const string NamesSeparator = " / ";
            // bomb-bay door texts (bay.doors: 4 BayDoor leaves; the PB-264 has no CargoRamp, r5 m-3 removed the forked ramp texts)
            public const string DoorsClosedText = "DOORS CLOSED";
            public const string DoorsMovingText = "DOORS MOVING";
            public const string DoorsOpenText = "DOORS OPEN";
            public const string DoorsLostText = "DOORS LOST";
            /// <summary>BayDoor open fraction at or above which a door reads OPEN (native openAmount is clamped 0..1).</summary>
            public const float DoorOpenFraction = 0.999f;

            // ---- hardpoint diagram (top view, nose up) ----------------------------------------------------------------
            /// <summary>Fuselage length used to place everything by station: design.json geometry_overrides.fuselage_length (station s =
            /// metres aft of the nose tip, conventions.station). sync_check compares it.</summary>
            public const float DiagramFuselageLength = 33.5f;    // design 1.15 (U14 rounded tail end s 33.50; 1.13 / 1.14: closed point 34.40)
            /// <summary>Fuselage outline (xMin, yMin, xMax, yMax); nose at the top (y = yMax), tail at the bottom (y = yMin). Declared before
            /// every rect built from stations (static initialisers run in text order).</summary>
            public static readonly float[] DiagramFuselageRect = { 0.40f, 0.03f, 0.60f, 0.97f };
            /// <summary>Bomb bay: design.json bay.clear_envelope.s [8.2, 21.2] and split_s 14.7 ([1.15] U14 / U15; Fwd = first half, Aft = second half).
            /// sync_check compares them.</summary>
            public static readonly float[] DiagramBayStations = { 8.2f, 14.7f, 21.2f };
            /// <summary>Bay displays: Full spans the bay, Fwd / Aft one half each (bay.sets[0..2]); hp 0 of each set.</summary>
            public static readonly int[] DiagramPylonSets = { PB264Names.SetFull, PB264Names.SetFwd, PB264Names.SetAft };
            public static readonly int[] DiagramPylonHardpoints = { 0, 0, 0 };
            public static readonly string[] DiagramPylonLabels = { "BAY FULL", "BAY FWD", "BAY AFT" };
            /// <summary>Station span (s from, s to) of each bay display, same order as DiagramPylonSets.</summary>
            public static readonly float[][] DiagramPylonStations =
            {
                new[] { DiagramBayStations[0], DiagramBayStations[2] },
                new[] { DiagramBayStations[0], DiagramBayStations[1] },
                new[] { DiagramBayStations[1], DiagramBayStations[2] },
            };
            /// <summary>Bay displays x extent (inside the fuselage outline). Runtime-chosen.</summary>
            public static readonly float[] DiagramBayX = { 0.41f, 0.59f };
            /// <summary>Full precludes Fwd / Aft (bay.sets[0].precludingHardpointSets [1, 2]): an empty bay display is hidden so the
            /// Full display and the two halves never overlap; the bay outline below stays as the empty-bay picture.</summary>
            public const bool DiagramHideEmptyBay = true;
            public static readonly float[][] DiagramPylonRects = BuildPylonRects();
            /// <summary>Pip grid columns (mc260-code.md 2.3: centred grid, 4 columns).</summary>
            public const int DiagramPipColumns = 4;

            /// <summary>Laser heads as shipped: dorsal s 24.10 = the refit head station (Source/Art/pb264_tail_refit.py, design 1.18 lasers.refit_dorsal_U21.station_s;
            /// the base design keeps bay.sets[3] at s 18.60), ventral s 5.00 = design.json bay.sets[4].hardpoints[0].sxz[0] (since design 1.16 / U16).
            /// Drawn beside the outline (dorsal right, ventral left) because the dorsal head sits over the aft bay half. sync_check compares
            /// the stations.</summary>
            public static readonly int[][] DiagramMarkerSets = { new[] { PB264Names.SetLaserDorsal }, new[] { PB264Names.SetLaserVentral } };
            public static readonly string[] DiagramMarkerLabels = { "DL", "VL" };
            public static readonly float[] DiagramMarkerStations = { 24.1f, 5.0f };
            public static readonly float[][] DiagramMarkerX = { new[] { 0.66f, 0.80f }, new[] { 0.20f, 0.34f } };
            public const float DiagramMarkerHeight = 0.06f;
            public static readonly float[][] DiagramMarkerRects = BuildMarkerRects();
            /// <summary>An empty laser set (no Armory head loaded) hides its marker (mc260-code.md 2.3 hideWhenNoWeaponEquipped = 1).</summary>
            public const bool DiagramHideEmptyMarkers = true;

            /// <summary>Wing bar along the mean aerodynamic chord: geometry_overrides.MAC_LE 14.3665 and MAC 3.156 (s 14.37-17.52).
            /// sync_check compares them.</summary>
            public static readonly float[] DiagramWingStations = { 14.3665f, 17.5225f };
            public static readonly float[] DiagramWingRect = BuildStationRect(DiagramWingStations, 0.02f, 0.98f);
            /// <summary>Bay outline (always drawn, airframe alpha): the bay envelope.</summary>
            public static readonly float[] DiagramBayRect = BuildStationRect(new[] { DiagramBayStations[0], DiagramBayStations[2] }, DiagramBayX[0], DiagramBayX[1]);
            /// <summary>Alpha of the airframe outline graphics. Runtime-chosen.</summary>
            public const float DiagramAirframeAlpha = 0.15f;

            static float StationY(float s) => DiagramFuselageRect[3] - s / DiagramFuselageLength * (DiagramFuselageRect[3] - DiagramFuselageRect[1]);
            static float[] BuildStationRect(float[] s, float x0, float x1) => new[] { x0, StationY(s[1]), x1, StationY(s[0]) };

            static float[][] BuildPylonRects()
            {
                var r = new float[DiagramPylonStations.Length][];
                for (int i = 0; i < r.Length; i++) r[i] = BuildStationRect(DiagramPylonStations[i], DiagramBayX[0], DiagramBayX[1]);
                return r;
            }

            static float[][] BuildMarkerRects()
            {
                var rects = new float[DiagramMarkerStations.Length][];
                for (int i = 0; i < rects.Length; i++)
                {
                    float y = StationY(DiagramMarkerStations[i]), h = DiagramMarkerHeight * 0.5f;
                    rects[i] = new[] { DiagramMarkerX[i][0], y - h, DiagramMarkerX[i][1], y + h };
                }
                return rects;
            }

            // ---- countermeasures --------------------------------------------------------------------------------------
            // FlareEjector_0..3 (design systems / art markers) and the native jammer if the donor carries one.
            public const string FlareText = "FLARE";
            public const string JammerText = "JAMMER";
            public const string NoCountermeasureText = "NO CM";
            public const string ActiveMarkerText = ">";
            /// <summary>Jammer charge below this reads Alert (mc260-code.md 2.3: "turning red below 50%").</summary>
            public const float JammerChargeAlert = 0.5f;

            // ---- DSO laser-defence page (cosmetic, read-only) ---------------------------------------------------------------
            // Per head (dorsal = set 3, ventral = set 4): NOT FITTED (set empty) / DAMAGED / BAY SAFE / FIRING / HOLD / CHARGING / READY
            // (selected) / AUTO (not selected), and the aircraft PowerSupply state (precedence: PB264LaserHeadLogic). Reads native state
            // only: Turret private 'disabled' (set by the native host handlers, Turret.cs:561-574) and 'manual' (pilot control,
            // WeaponStation.SetStationActive), the host UnitPart IsDetached, CombatHUD.turretAutoControl (hold fire), the head's
            // WeaponStation.LastFiredTime (Laser.Fire, Laser.cs:220), PowerSupply.GetCharge / GetPowerAvailable (PowerSupply.cs:105-118).
            // r9 (P4-4): Turret.enabled is not read (the native FixedUpdate switches an idle auto turret off, Turret.cs:833-836).
            // Writes nothing outside its own UI; no target, aim, fire or power value.
            public const string LaserTitle = "LASER DEFENCE";
            public static readonly string[] LaserHeadLabels = { "DORSAL", "VENTRAL" };
            public const string LaserNotFittedText = "NOT FITTED";
            public const string LaserDamagedText = "DAMAGED";
            public const string LaserBaySafeText = "BAY SAFE";          // r4 L27: ventral head held by the bay interlock
            public const string LaserFiringText = "FIRING";
            public const string LaserChargingText = "CHARGING";
            public const string LaserReadyText = "READY";               // selected head (native "Turret under pilot control")
            public const string LaserAutoText = "AUTO";                 // r9 P4-4: head not selected, auto-defence (engage at will)
            public const string LaserHoldText = "HOLD";                 // r9 P4-4: head not selected, native hold fire on
            public const string LaserPowerText = "PWR";
            public const string LaserChargeText = "CHG";
            /// <summary>A head reads FIRING while its station fired within this time. Native Laser.LateUpdate stops the beam 0.2 s after
            /// the last Fire (Laser.cs:230); 0.25 s bridges one 5 Hz frame gap. Runtime-chosen.</summary>
            public const float LaserFiringHold = 0.25f;
            /// <summary>READY needs the full beam: PowerSupply.GetPowerAvailable() (= supplyAtCharge(charge), 1.0 above the 70 % knee,
            /// lasers_spec aircraft_side.power_supply.duty_cycle.rule) at or above this fraction; below it the head reads CHARGING.</summary>
            public const float LaserReadyPowerFraction = 0.999f;
            /// <summary>Power fraction below which the PWR line turns Alert: the AAM1 no-damage threshold (lasers_spec aircraft_side.
            /// power_supply.no_damage_threshold_power_fraction.AAM1 0.353): a beam below it no longer hurts an AAM1. sync_check compares it.</summary>
            public const float LaserNoDamagePowerFraction = 0.353f;

            // ---- HUD (kept for the shared base class) ---------------------------------------------------------------------
            /// <summary>HUD text size as a fraction of PlayerSettings.hudTextSize (native gauges use fontSize - 4).</summary>
            public const float HudFontScale = 0.45f;

            // ---- MFD fallback layout (no named anchor in the tac-screen prefab) ---------------------------------------
            // Normalised rects (xMin, yMin, xMax, yMax) of the tac-screen canvas. Runtime-chosen; design 1.1 lists no cockpit_ui anchors,
            // so these are the layout until the bundle provides PB264Names.MfdAnchor* RectTransforms.
            public static readonly float[] MfdStoresRect = { 0.02f, 0.02f, 0.60f, 0.58f };
            public static readonly float[] MfdDiagramRect = { 0.62f, 0.02f, 0.98f, 0.58f };
            public static readonly float[] MfdCountermeasureRect = { 0.62f, 0.60f, 0.98f, 0.72f };
            public static readonly float[] MfdLaserRect = { 0.02f, 0.60f, 0.60f, 0.98f };
            /// <summary>MFD text height as a fraction of its row height (fonts follow the rect, so the canvas scale does not matter).</summary>
            public const float MfdRowFontFraction = 0.78f;
            /// <summary>Auto-size floor as a fraction of the row font (long weapon names shrink before they are cut).</summary>
            public const float MfdAutoSizeFloor = 0.5f;
        }
    }
}
