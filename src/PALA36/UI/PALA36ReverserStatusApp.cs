// PALA36ReverserStatusApp (HUD): prop reverse (beta) state per engine and in total.
//
// Function (design.json runtime.components."HUD/MFD apps"."PALA36ReverserStatusApp", mc260-code.md 2.3): the MC-260 showed one
// text - "REVERSER ARMED", "DEPLOYED" or "DISARMED\nMIN SPD: 3m/s". This app shows that summary (texts PALA36Config.Hud) and
// one row per engine 1..4 (outer L, inner L, inner R, outer R): DISARMED / ARMED / DEPLOYED, or INOP when the prop cannot
// reverse.
//
// B6 (MC-260 re-derived the state from inputs and could show DEPLOYED before the latch): the state is read from the runtime
// reverser itself (PALA36Propulsion: PALA36Engine.ReverseState / ReverseInhibit, AggregateReverseState / AggregateInhibit),
// so the HUD shows exactly what the force model does.
using TMPro;
using UnityEngine;

namespace PALA36Runtime
{
    public sealed class PALA36ReverserStatusApp : PALA36HudApp
    {
        const int EngineCount = 4;
        const PALA36ReverseInhibit Inoperable = PALA36ReverseInhibit.PropInoperable | PALA36ReverseInhibit.MissingParts;

        RectTransform content;
        TextMeshProUGUI title, summary;
        readonly TextMeshProUGUI[] engineLabel = new TextMeshProUGUI[EngineCount];
        readonly TextMeshProUGUI[] engineState = new TextMeshProUGUI[EngineCount];
        readonly int[] lastEngine = { -1, -1, -1, -1 };
        int lastSummary = -1;

        protected override string AppName => "ReverserStatus";

        protected override void Build()
        {
            content = PALA36UiKit.NewRect("Content", root);
            title = kit.Text(content, "Title", TextAlignmentOptions.Left);
            PALA36UiKit.Place(title.rectTransform, 0f, 0.82f, 1f, 1f);
            SetText(title, PALA36Config.HudUi.ReverserTitle);
            summary = kit.Text(content, "Summary", TextAlignmentOptions.TopLeft);
            summary.overflowMode = TextOverflowModes.Overflow;   // the disarmed text has two lines
            PALA36UiKit.Place(summary.rectTransform, 0f, 0.50f, 1f, 0.82f);
            for (int i = 0; i < EngineCount; i++)
            {
                // engines 1..4 in a 2 x 2 block: L engines on the left column (1 outer, 2 inner), R on the right (3 inner, 4 outer)
                float x0 = i < 2 ? 0f : 0.5f;
                float y1 = (i == 0 || i == 3) ? 0.50f : 0.25f;
                var cell = PALA36UiKit.NewRect("Engine" + (i + 1), content);
                PALA36UiKit.Place(cell, x0, y1 - 0.25f, x0 + 0.5f, y1);
                engineLabel[i] = kit.Text(cell, "Number", TextAlignmentOptions.Left);
                PALA36UiKit.Place(engineLabel[i].rectTransform, 0f, 0f, 0.18f, 1f);
                SetText(engineLabel[i], PALA36UiKit.Int(i + 1));
                engineState[i] = kit.Text(cell, "State", TextAlignmentOptions.Left);
                PALA36UiKit.Place(engineState[i].rectTransform, 0.18f, 0f, 1f, 1f);
            }
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            float f = hudFont > 0f ? hudFont : size.y * 0.16f;
            PALA36UiKit.SetFixedFont(title, f * 0.85f);
            PALA36UiKit.SetFixedFont(summary, f);
            for (int i = 0; i < EngineCount; i++)
            {
                PALA36UiKit.SetFixedFont(engineLabel[i], f * 0.85f);
                PALA36UiKit.SetFixedFont(engineState[i], f * 0.85f);
            }
        }

        protected override void UpdateView()
        {
            var p = controller?.Propulsion;
            bool available = p != null && !p.Failed && PALA36Plugin.On(PALA36Plugin.PropReverse);
            bool anyActive = false;
            if (available)
            {
                for (int i = 0; i < EngineCount; i++)
                {
                    var e = p.GetEngine(i);
                    if (e != null && e.ReverseState != PALA36ReverseState.Disarmed) anyActive = true;
                }
            }
            bool show = !PALA36Config.HudUi.ReverserHideAirborne || anyActive || (p != null && p.WeightOnWheels);
            SetActive(content, show);
            if (!show) return;

            Color clear = PALA36UiKit.AllClear, warn = PALA36UiKit.Warning, alert = PALA36UiKit.Alert;
            Color dim = PALA36UiKit.StateColor(PALA36UiState.Invalid);
            title.color = clear;

            // summary: 0 off, 1 disarmed (min speed), 2 disarmed, 3 armed, 4 deployed
            int sum;
            if (!available) sum = 0;
            else if (p.AggregateReverseState == PALA36ReverseState.Deployed) sum = 4;
            else if (p.AggregateReverseState == PALA36ReverseState.Armed) sum = 3;
            else sum = (p.AggregateInhibit & PALA36ReverseInhibit.BelowLatchSpeed) != 0 ? 1 : 2;
            if (sum != lastSummary)
            {
                lastSummary = sum;
                SetText(summary, sum == 4 ? PALA36Config.Hud.ReverserDeployedText
                    : sum == 3 ? PALA36Config.Hud.ReverserArmedText
                    : sum == 1 ? PALA36Config.Hud.ReverserDisarmedText
                    : sum == 2 ? PALA36Config.HudUi.ReverserDisarmedPlainText
                    : PALA36Config.HudUi.ReverserOffText);
            }
            summary.color = sum == 4 ? warn : sum == 3 ? clear : dim;

            for (int i = 0; i < EngineCount; i++)
            {
                var e = available ? p.GetEngine(i) : null;
                // 0 n/a, 1 disarmed, 2 armed, 3 deployed, 4 inop
                int s = e == null ? 0
                    : (e.ReverseInhibit & Inoperable) != 0 ? 4
                    : e.ReverseState == PALA36ReverseState.Deployed ? 3
                    : e.ReverseState == PALA36ReverseState.Armed ? 2 : 1;
                if (s != lastEngine[i])
                {
                    lastEngine[i] = s;
                    SetText(engineState[i], s == 4 ? PALA36Config.HudUi.EngineInopText
                        : s == 3 ? PALA36Config.HudUi.EngineDeployedText
                        : s == 2 ? PALA36Config.HudUi.EngineArmedText
                        : s == 1 ? PALA36Config.HudUi.EngineDisarmedText
                        : PALA36Config.HudUi.EmptySetText);
                }
                Color c = s == 4 ? alert : s == 3 ? warn : s == 2 ? clear : dim;
                engineState[i].color = c;
                engineLabel[i].color = c;
            }
        }
    }
}
