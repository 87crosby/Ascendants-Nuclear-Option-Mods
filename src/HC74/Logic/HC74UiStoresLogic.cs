// HC74UiStoresLogic: pure layout / text decisions of the HC-74 cockpit apps (lane runtime-B2, R4). System only.
//
// Design [V design.json dc-1.7 functional.crew_cockpit.cockpit]: hud_apps.HC74 = HC74HighLiftGauge, HC74ReverserStatusApp,
// HC74DoorStatusApp; tac_screen_apps.HC74 = HC74WeaponStationApp x (one per loadable set), HC74HardpointDiagramApp,
// HC74CountermeasureStatusApp, HC74HighLiftGauge, HC74DoorStatusApp. Loadable sets = the 11 cargo.sets (0-3 rear cargo, 4-5 nose
// exit, 6-9 pallet bays, 10 long items) [V design.json functional.cargo.sets]; the live set count wins (HC77 / later releases).
// High-lift gauge: detent index and target as a percentage of full travel from config high_lift.detent_positions
// ([0, 0.25, 0.625, 1.0]) - no degree literal in the runtime (the 40 deg full flap is an art / view value).
using System;
using System.Text;

namespace HC74Runtime.Logic
{
    public static class HC74UiStoresLogic
    {
        /// <summary>One stores box per loadable set: [[0], [1], ... [setCount - 1]].</summary>
        public static int[][] BoxSets(int setCount)
        {
            if (setCount <= 0) return Array.Empty<int[]>();
            var r = new int[setCount][];
            for (int i = 0; i < setCount; i++) r[i] = new[] { i };
            return r;
        }

        /// <summary>Grid (columns, rows) for n boxes in a page with the given column count (>= 1).</summary>
        public static void Grid(int n, int columns, out int cols, out int rows)
        {
            cols = Math.Max(1, columns);
            rows = Math.Max(1, (n + cols - 1) / cols);
        }

        /// <summary>"remaining/capacity", or the empty-set text when nothing is loaded.</summary>
        public static string CountText(int remaining, int capacity, string emptyText)
        {
            if (capacity <= 0) return emptyText;
            return Math.Max(0, Math.Min(remaining, capacity)) + "/" + capacity;
        }

        public enum Level { Clear, Warning, Alert }

        /// <summary>Stores level: empty set -> Clear, spent -> Alert, partly used -> Warning, full -> Clear.</summary>
        public static Level CountLevel(int remaining, int capacity)
        {
            if (capacity <= 0) return Level.Clear;
            if (remaining <= 0) return Level.Alert;
            return remaining < capacity ? Level.Warning : Level.Clear;
        }

        /// <summary>High-lift gauge line: "AUTO 1 25%" / "MAN 3 100%" / "MAN 3 0% BLOWBACK" (target clamped below the lever).</summary>
        public static string HighLiftText(bool manual, int detent, float targetFraction, float[] detents, string autoText, string manualText, string blowbackText)
        {
            var sb = new StringBuilder(24);
            sb.Append(manual ? manualText : autoText).Append(' ').Append(detent).Append(' ');
            sb.Append((int)Math.Round(Clamp01(targetFraction) * 100f, MidpointRounding.AwayFromZero)).Append('%');
            if (manual && detents != null && detent > 0 && detent < detents.Length && targetFraction + 1e-3f < detents[detent]) sb.Append(' ').Append(blowbackText);
            return sb.ToString();
        }

        /// <summary>The gauge is hidden on the HUD while Auto, detent 0 and fully retracted (clutter rule, MC-36 basis).</summary>
        public static bool HighLiftHudVisible(bool manual, int detent, float targetFraction) => manual || detent > 0 || targetFraction > 1e-3f;

        /// <summary>Door status level from the A1 status pieces: lost -> Alert, anything open / moving / held -> Warning.</summary>
        public static Level DoorLevel(bool anyLost, bool anyOpenOrMoving, bool landingLatched) =>
            anyLost ? Level.Alert : (anyOpenOrMoving || landingLatched) ? Level.Warning : Level.Clear;

        // ---- hardpoint diagram (R4 port: live hardpoint stations instead of the MC-36 constant table) --------------------------

        public enum SetKind { Cargo, NoseExit, Pallet, Long, Other }

        /// <summary>Kind of set k from the HC74Names set constants (cargo.sets order, dc-1.7).</summary>
        public static SetKind KindOf(int set)
        {
            if (set >= HC74Names.SetCargoB1 && set <= HC74Names.SetCargoB4) return SetKind.Cargo;
            if (set == HC74Names.SetNoseExitB1 || set == HC74Names.SetNoseExitB2) return SetKind.NoseExit;
            if (set >= HC74Names.SetPalletB1 && set <= HC74Names.SetPalletB4) return SetKind.Pallet;
            if (set == HC74Names.SetCargoLong) return SetKind.Long;
            return SetKind.Other;
        }

        /// <summary>Short diagram label: C1-C4 cargo bays, N1-N2 nose exits, P1-P4 pallet bays, L long items, else S&lt;k&gt;.</summary>
        public static string ShortLabel(int set)
        {
            switch (KindOf(set))
            {
                case SetKind.Cargo: return "C" + (set - HC74Names.SetCargoB1 + 1);
                case SetKind.NoseExit: return "N" + (set - HC74Names.SetNoseExitB1 + 1);
                case SetKind.Pallet: return "P" + (set - HC74Names.SetPalletB1 + 1);
                case SetKind.Long: return "L";
                default: return "S" + set;
            }
        }

        /// <summary>Marker column (xMin, xMax) inside the fuselage outline [fx0, fx1]: cargo / long left half, pallets right half,
        /// nose exits centred (the kinds of one bay preclude each other, and empty markers are hidden).</summary>
        public static void Column(SetKind kind, float fx0, float fx1, out float x0, out float x1)
        {
            float w = fx1 - fx0, pad = 0.08f * w;
            switch (kind)
            {
                case SetKind.Pallet: x0 = fx0 + 0.5f * w + 0.02f * w; x1 = fx1 - pad; break;
                case SetKind.NoseExit: x0 = fx0 + 0.25f * w; x1 = fx1 - 0.25f * w; break;
                default: x0 = fx0 + pad; x1 = fx0 + 0.5f * w - 0.02f * w; break;
            }
        }

        /// <summary>Diagram y of an aircraft-local z (Unity +z = forward): nose z -> yNose, tail z -> yTail, clamped inside.</summary>
        public static float StationY(float z, float zNose, float zTail, float yNose, float yTail)
        {
            float span = zNose - zTail;
            if (Math.Abs(span) < 1e-3f) return 0.5f * (yNose + yTail);
            float t = Clamp01((zNose - z) / span);
            return yNose + t * (yTail - yNose);
        }

        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }
}
