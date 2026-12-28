// HC74DoorStatusApp (HUD + tac screen): the door status line (design.json dc-1.7 functional.crew_cockpit.cockpit.hud_apps.HC74 /
// tac_screen_apps.HC74 "HC74DoorStatusApp"; runtime.components."HC74 UI apps" "door status line"; lane runtime-B2, R4).
//
// Text = the A1 frozen API HC74DoorController.StatusLine ("DOORS R <rear> [held] | F <front> [held]", HC74DoorLogic.cs:371-381):
// rear CLOSED / OPENING / OPEN / CLOSING or LANDING while the S2-33 landing latch holds; front sequencer state. Colour
// (HC74UiStoresLogic.DoorLevel): any door not closed or the landing latch -> Warning; no door controller -> Invalid.
// The HUD instance hides while every door is closed (clutter rule); the MFD instance always shows.
using TMPro;
using UnityEngine;

namespace HC74Runtime
{
    public sealed class HC74DoorStatusApp : HC74HudApp
    {
        RectTransform content;
        TextMeshProUGUI line;
        string last;

        protected override string AppName => "DoorStatus";

        protected override void Build()
        {
            content = HC74UiKit.NewRect("Content", root);
            line = kit.Text(content, "Status", TextAlignmentOptions.Left);
            line.overflowMode = TextOverflowModes.Overflow;
            HC74UiKit.Place(line.rectTransform, 0f, 0f, 1f, 1f);
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            HC74UiKit.SetFixedFont(line, hudFont > 0f ? hudFont : size.y * 0.6f);
        }

        protected override void UpdateView()
        {
            var d = controller?.Doors;
            if (d == null || d.Failed)
            {
                SetActive(content, isMfd);
                if (!isMfd) return;
                SetText(line, HC74Config.HudUi.DoorsUnavailableText);
                line.color = HC74UiKit.StateColor(HC74UiState.Invalid);
                return;
            }
            string s = d.StatusLine;
            bool frontClosed = d.Front == null || d.Front.State == Logic.HC74FrontState.Closed;
            bool rearClosed = s.StartsWith(HC74Config.HudUi.DoorsRearClosedPrefix, System.StringComparison.Ordinal);
            var level = Logic.HC74UiStoresLogic.DoorLevel(false, !(frontClosed && rearClosed), d.LandingLatched);
            bool show = isMfd || level != Logic.HC74UiStoresLogic.Level.Clear;
            SetActive(content, show);
            if (!show) return;
            if (!string.Equals(s, last, System.StringComparison.Ordinal)) { last = s; SetText(line, s); }
            line.color = level == Logic.HC74UiStoresLogic.Level.Alert ? HC74UiKit.Alert
                : level == Logic.HC74UiStoresLogic.Level.Warning ? HC74UiKit.Warning : HC74UiKit.AllClear;
        }
    }
}
