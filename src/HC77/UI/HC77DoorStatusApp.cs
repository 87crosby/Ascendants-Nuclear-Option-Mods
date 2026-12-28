// HC77DoorStatusApp (HUD + tac screen): the door status line (design.json dc-1.7 functional.crew_cockpit.cockpit.hud_apps.HC77 /
// tac_screen_apps.HC77 "HC77DoorStatusApp"; runtime.components."HC77 UI apps" "door status line"; lane runtime-B2, R4).
//
// Text = the A1 frozen API HC77DoorController.StatusLine ("DOORS R <rear> [held] | F <front> [held]", HC77DoorLogic.cs:371-381):
// rear CLOSED / OPENING / OPEN / CLOSING or LANDING while the S2-33 landing latch holds; front sequencer state. Colour
// (HC77UiStoresLogic.DoorLevel): any door not closed or the landing latch -> Warning; no door controller -> Invalid.
// The HUD instance hides while every door is closed (clutter rule); the MFD instance always shows.
using TMPro;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77DoorStatusApp : HC77HudApp
    {
        RectTransform content;
        TextMeshProUGUI line;
        string last;

        protected override string AppName => "DoorStatus";

        protected override void Build()
        {
            content = HC77UiKit.NewRect("Content", root);
            line = kit.Text(content, "Status", TextAlignmentOptions.Left);
            line.overflowMode = TextOverflowModes.Overflow;
            HC77UiKit.Place(line.rectTransform, 0f, 0f, 1f, 1f);
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            HC77UiKit.SetFixedFont(line, hudFont > 0f ? hudFont : size.y * 0.6f);
        }

        protected override void UpdateView()
        {
            var d = controller?.Doors;
            if (d == null || d.Failed)
            {
                SetActive(content, isMfd);
                if (!isMfd) return;
                SetText(line, HC77Config.HudUi.DoorsUnavailableText);
                line.color = HC77UiKit.StateColor(HC77UiState.Invalid);
                return;
            }
            string s = d.StatusLine;
            bool frontClosed = d.Front == null || d.Front.State == Logic.HC77FrontState.Closed;
            bool rearClosed = s.StartsWith(HC77Config.HudUi.DoorsRearClosedPrefix, System.StringComparison.Ordinal);
            var level = Logic.HC77UiStoresLogic.DoorLevel(false, !(frontClosed && rearClosed), d.LandingLatched);
            bool show = isMfd || level != Logic.HC77UiStoresLogic.Level.Clear;
            SetActive(content, show);
            if (!show) return;
            if (!string.Equals(s, last, System.StringComparison.Ordinal)) { last = s; SetText(line, s); }
            line.color = level == Logic.HC77UiStoresLogic.Level.Alert ? HC77UiKit.Alert
                : level == Logic.HC77UiStoresLogic.Level.Warning ? HC77UiKit.Warning : HC77UiKit.AllClear;
        }
    }
}
