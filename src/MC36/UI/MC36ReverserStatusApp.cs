// MC36ReverserStatusApp (HUD): prop reverse (beta) state per engine and in total.
//
// Function (design.json runtime.components."HUD/MFD apps"."MC36ReverserStatusApp", mc260-code.md 2.3): the MC-260 showed one
// text - "REVERSER ARMED", "DEPLOYED" or "DISARMED\nMIN SPD: 3m/s". This app shows that summary (texts MC36Config.Hud) and
// one row per engine 1..4 (outer L, inner L, inner R, outer R): DISARMED / ARMED / DEPLOYED, or INOP when the prop cannot
// reverse.
//
// B6 (MC-260 re-derived the state from inputs and could show DEPLOYED before the latch): the state is read from the runtime
// reverser itself (MC36Propulsion: MC36Engine.ReverseState / ReverseInhibit, AggregateReverseState / AggregateInhibit),
// so the HUD shows exactly what the force model does.
using TMPro;
using UnityEngine;

namespace MC36Runtime
{
    public sealed class MC36ReverserStatusApp : MC36HudApp
    {
        const int EngineCount = 4;
        const MC36ReverseInhibit Inoperable = MC36ReverseInhibit.PropInoperable | MC36ReverseInhibit.MissingParts;

        RectTransform content;
        TextMeshProUGUI title, summary;
        readonly TextMeshProUGUI[] engineLabel = new TextMeshProUGUI[EngineCount];
        readonly TextMeshProUGUI[] engineState = new TextMeshProUGUI[EngineCount];
        readonly int[] lastEngine = { -1, -1, -1, -1 };
        int lastSummary = -1;

        protected override string AppName => "ReverserStatus";

        protected override void Build()
        {
            content = MC36UiKit.NewRect("Content", root);
            title = kit.Text(content, "Title", TextAlignmentOptions.Left);
            MC36UiKit.Place(title.rectTransform, 0f, 0.82f, 1f, 1f);
            SetText(title, MC36Config.HudUi.ReverserTitle);
            summary = kit.Text(content, "Summary", TextAlignmentOptions.TopLeft);
            summary.overflowMode = TextOverflowModes.Overflow;   // the disarmed text has two lines
            MC36UiKit.Place(summary.rectTransform, 0f, 0.50f, 1f, 0.82f);
            for (int i = 0; i < EngineCount; i++)
            {
                // engines 1..4 in a 2 x 2 block: L engines on the left column (1 outer, 2 inner), R on the right (3 inner, 4 outer)
                float x0 = i < 2 ? 0f : 0.5f;
                float y1 = (i == 0 || i == 3) ? 0.50f : 0.25f;
                var cell = MC36UiKit.NewRect("Engine" + (i + 1), content);
                MC36UiKit.Place(cell, x0, y1 - 0.25f, x0 + 0.5f, y1);
                engineLabel[i] = kit.Text(cell, "Number", TextAlignmentOptions.Left);
                MC36UiKit.Place(engineLabel[i].rectTransform, 0f, 0f, 0.18f, 1f);
                SetText(engineLabel[i], MC36UiKit.Int(i + 1));
                engineState[i] = kit.Text(cell, "State", TextAlignmentOptions.Left);
                MC36UiKit.Place(engineState[i].rectTransform, 0.18f, 0f, 1f, 1f);
            }
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            float f = hudFont > 0f ? hudFont : size.y * 0.16f;
            MC36UiKit.SetFixedFont(title, f * 0.85f);
            MC36UiKit.SetFixedFont(summary, f);
            for (int i = 0; i < EngineCount; i++)
            {
                MC36UiKit.SetFixedFont(engineLabel[i], f * 0.85f);
                MC36UiKit.SetFixedFont(engineState[i], f * 0.85f);
            }
        }

        protected override void UpdateView()
        {
            var p = controller?.Propulsion;
            bool available = p != null && !p.Failed && MC36Plugin.On(MC36Plugin.PropReverse);
            bool anyActive = false;
            if (available)
            {
                for (int i = 0; i < EngineCount; i++)
                {
                    var e = p.GetEngine(i);
                    if (e != null && e.ReverseState != MC36ReverseState.Disarmed) anyActive = true;
                }
            }
            bool show = !MC36Config.HudUi.ReverserHideAirborne || anyActive || (p != null && p.WeightOnWheels);
            SetActive(content, show);
            if (!show) return;

            Color clear = MC36UiKit.AllClear, warn = MC36UiKit.Warning, alert = MC36UiKit.Alert;
            Color dim = MC36UiKit.StateColor(MC36UiState.Invalid);
            title.color = clear;

            // summary: 0 off, 1 disarmed (min speed), 2 disarmed, 3 armed, 4 deployed
            int sum;
            if (!available) sum = 0;
            else if (p.AggregateReverseState == MC36ReverseState.Deployed) sum = 4;
            else if (p.AggregateReverseState == MC36ReverseState.Armed) sum = 3;
            else sum = (p.AggregateInhibit & MC36ReverseInhibit.BelowLatchSpeed) != 0 ? 1 : 2;
            if (sum != lastSummary)
            {
                lastSummary = sum;
                SetText(summary, sum == 4 ? MC36Config.Hud.ReverserDeployedText
                    : sum == 3 ? MC36Config.Hud.ReverserArmedText
                    : sum == 1 ? MC36Config.Hud.ReverserDisarmedText
                    : sum == 2 ? MC36Config.HudUi.ReverserDisarmedPlainText
                    : MC36Config.HudUi.ReverserOffText);
            }
            summary.color = sum == 4 ? warn : sum == 3 ? clear : dim;

            for (int i = 0; i < EngineCount; i++)
            {
                var e = available ? p.GetEngine(i) : null;
                // 0 n/a, 1 disarmed, 2 armed, 3 deployed, 4 inop
                int s = e == null ? 0
                    : (e.ReverseInhibit & Inoperable) != 0 ? 4
                    : e.ReverseState == MC36ReverseState.Deployed ? 3
                    : e.ReverseState == MC36ReverseState.Armed ? 2 : 1;
                if (s != lastEngine[i])
                {
                    lastEngine[i] = s;
                    SetText(engineState[i], s == 4 ? MC36Config.HudUi.EngineInopText
                        : s == 3 ? MC36Config.HudUi.EngineDeployedText
                        : s == 2 ? MC36Config.HudUi.EngineArmedText
                        : s == 1 ? MC36Config.HudUi.EngineDisarmedText
                        : MC36Config.HudUi.EmptySetText);
                }
                Color c = s == 4 ? alert : s == 3 ? warn : s == 2 ? clear : dim;
                engineState[i].color = c;
                engineLabel[i].color = c;
            }
        }
    }
}
