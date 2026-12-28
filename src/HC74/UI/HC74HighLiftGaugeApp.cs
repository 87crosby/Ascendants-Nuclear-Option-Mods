// HC74HighLiftGaugeApp (HUD + tac screen): manual high-lift lever state (design.json dc-1.7 functional.crew_cockpit.cockpit.hud_apps.HC74
// "HC74HighLiftGauge" and tac_screen_apps.HC74; lane runtime-B2, R4).
//
// Reads the A2 feature's frozen API (HC74HighLift.Mode / Detent / TargetFraction, R3-rt-interfaces (a)): "AUTO 1 25%" / "MAN 3 100%",
// plus "BLOWBACK" when the S2-26 clamp holds the flaps below the lever detent (HC74UiStoresLogic.HighLiftText; percent of full travel
// from config high_lift.detent_positions, no degree literal). HUD instance hidden while Auto, detent 0 and stowed (clutter rule);
// the MFD instance always shows. Feature off / failed -> "NATIVE".
using TMPro;
using UnityEngine;

namespace HC74Runtime
{
    public sealed class HC74HighLiftGaugeApp : HC74HudApp
    {
        RectTransform content;
        TextMeshProUGUI title, line;
        int lastKey = int.MinValue;

        protected override string AppName => "HighLiftGauge";

        protected override void Build()
        {
            content = HC74UiKit.NewRect("Content", root);
            title = kit.Text(content, "Title", TextAlignmentOptions.Left);
            HC74UiKit.Place(title.rectTransform, 0f, 0.5f, 1f, 1f);
            SetText(title, HC74Config.HudUi.HighLiftTitle);
            line = kit.Text(content, "State", TextAlignmentOptions.Left);
            HC74UiKit.Place(line.rectTransform, 0f, 0f, 1f, 0.5f);
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            float f = hudFont > 0f ? hudFont : size.y * 0.32f;
            HC74UiKit.SetFixedFont(title, f * 0.85f);
            HC74UiKit.SetFixedFont(line, f);
        }

        protected override void UpdateView()
        {
            var h = controller?.HighLift;
            bool available = h != null && !h.Failed && h.Enabled;
            bool manual = available && h.Mode == Logic.HC74HighLiftMode.Manual;
            int detent = available ? h.Detent : 0;
            float target = available ? h.TargetFraction : 0f;
            bool show = isMfd || !available || Logic.HC74UiStoresLogic.HighLiftHudVisible(manual, detent, target);
            SetActive(content, show);
            if (!show) return;
            int pct = Mathf.RoundToInt(Mathf.Clamp01(target) * 100f);
            int key = !available ? -1 : (manual ? 1 : 0) | (detent << 1) | (pct << 8);
            if (key != lastKey)
            {
                lastKey = key;
                SetText(line, !available ? HC74Config.HudUi.FlapNativeText
                    : Logic.HC74UiStoresLogic.HighLiftText(manual, detent, target, h.Settings.Detents,
                        HC74Config.HudUi.FlapAutoText, HC74Config.HudUi.FlapManualText, HC74Config.HudUi.HighLiftBlowbackText));
            }
            title.color = HC74UiKit.AllClear;
            line.color = !available ? HC74UiKit.StateColor(HC74UiState.Invalid) : manual ? HC74UiKit.Warning : HC74UiKit.AllClear;
        }
    }
}
