// HC77ReverserStatusApp (HUD): prop reverse (beta) state per engine and in total.
//
// Function (design.json runtime.components."HUD/MFD apps"."HC77ReverserStatusApp", mc260-code.md 2.3): the MC-260 showed one
// text - "REVERSER ARMED", "DEPLOYED" or "DISARMED\nMIN SPD: 3m/s". This app shows that summary (texts HC77Config.Hud) and
// one row per engine 1..4 (outer L, inner L, inner R, outer R): DISARMED / ARMED / DEPLOYED, or INOP when the prop cannot
// reverse.
//
// B6 (MC-260 re-derived the state from inputs and could show DEPLOYED before the latch): the state is read from the runtime
// reverser itself (HC77Propulsion: HC77Engine.ReverseState / ReverseInhibit, AggregateReverseState / AggregateInhibit),
// so the HUD shows exactly what the force model does.
using TMPro;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77ReverserStatusApp : HC77HudApp
    {
        const int EngineCount = 4;
        const HC77ReverseInhibit Inoperable = HC77ReverseInhibit.EngineInoperable | HC77ReverseInhibit.MissingParts;

        RectTransform content;
        TextMeshProUGUI title, summary;
        readonly TextMeshProUGUI[] engineLabel = new TextMeshProUGUI[EngineCount];
        readonly TextMeshProUGUI[] engineState = new TextMeshProUGUI[EngineCount];
        readonly int[] lastEngine = { -1, -1, -1, -1 };
        int lastSummary = -1;

        protected override string AppName => "ReverserStatus";

        protected override void Build()
        {
            content = HC77UiKit.NewRect("Content", root);
            title = kit.Text(content, "Title", TextAlignmentOptions.Left);
            HC77UiKit.Place(title.rectTransform, 0f, 0.82f, 1f, 1f);
            SetText(title, HC77Config.HudUi.ReverserTitle);
            summary = kit.Text(content, "Summary", TextAlignmentOptions.TopLeft);
            summary.overflowMode = TextOverflowModes.Overflow;   // the disarmed text has two lines
            HC77UiKit.Place(summary.rectTransform, 0f, 0.50f, 1f, 0.82f);
            for (int i = 0; i < EngineCount; i++)
            {
                // engines 1..4 in a 2 x 2 block: L engines on the left column (1 outer, 2 inner), R on the right (3 inner, 4 outer)
                float x0 = i < 2 ? 0f : 0.5f;
                float y1 = (i == 0 || i == 3) ? 0.50f : 0.25f;
                var cell = HC77UiKit.NewRect("Engine" + (i + 1), content);
                HC77UiKit.Place(cell, x0, y1 - 0.25f, x0 + 0.5f, y1);
                engineLabel[i] = kit.Text(cell, "Number", TextAlignmentOptions.Left);
                HC77UiKit.Place(engineLabel[i].rectTransform, 0f, 0f, 0.18f, 1f);
                SetText(engineLabel[i], HC77UiKit.Int(i + 1));
                engineState[i] = kit.Text(cell, "State", TextAlignmentOptions.Left);
                HC77UiKit.Place(engineState[i].rectTransform, 0.18f, 0f, 1f, 1f);
            }
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            float f = hudFont > 0f ? hudFont : size.y * 0.16f;
            HC77UiKit.SetFixedFont(title, f * 0.85f);
            HC77UiKit.SetFixedFont(summary, f);
            for (int i = 0; i < EngineCount; i++)
            {
                HC77UiKit.SetFixedFont(engineLabel[i], f * 0.85f);
                HC77UiKit.SetFixedFont(engineState[i], f * 0.85f);
            }
        }

        protected override void UpdateView()
        {
            var p = controller?.Propulsion;
            bool available = p != null && !p.Failed && HC77Plugin.On(HC77Plugin.ThrustReverser);
            bool anyActive = false;
            if (available)
            {
                for (int i = 0; i < EngineCount; i++)
                {
                    var e = p.GetEngine(i);
                    if (e != null && e.ReverseState != HC77ReverseState.Disarmed) anyActive = true;
                }
            }
            bool show = !HC77Config.HudUi.ReverserHideAirborne || anyActive || (p != null && p.WeightOnWheels);
            SetActive(content, show);
            if (!show) return;

            Color clear = HC77UiKit.AllClear, warn = HC77UiKit.Warning, alert = HC77UiKit.Alert;
            Color dim = HC77UiKit.StateColor(HC77UiState.Invalid);
            title.color = clear;

            // summary: 0 off, 1 disarmed (min speed), 2 disarmed, 3 armed, 4 deployed
            int sum;
            if (!available) sum = 0;
            else if (p.AggregateReverseState == HC77ReverseState.Deployed) sum = 4;
            else if (p.AggregateReverseState == HC77ReverseState.Armed) sum = 3;
            else sum = (p.AggregateInhibit & HC77ReverseInhibit.BelowLatchSpeed) != 0 ? 1 : 2;
            if (sum != lastSummary)
            {
                lastSummary = sum;
                SetText(summary, sum == 4 ? HC77Config.Hud.ReverserDeployedText
                    : sum == 3 ? HC77Config.Hud.ReverserArmedText
                    : sum == 1 ? HC77Config.Hud.ReverserDisarmedText
                    : sum == 2 ? HC77Config.HudUi.ReverserDisarmedPlainText
                    : HC77Config.HudUi.ReverserOffText);
            }
            summary.color = sum == 4 ? warn : sum == 3 ? clear : dim;

            for (int i = 0; i < EngineCount; i++)
            {
                var e = available ? p.GetEngine(i) : null;
                // 0 n/a, 1 disarmed, 2 armed, 3 deployed, 4 inop
                int s = e == null ? 0
                    : (e.ReverseInhibit & Inoperable) != 0 ? 4
                    : e.ReverseState == HC77ReverseState.Deployed ? 3
                    : e.ReverseState == HC77ReverseState.Armed ? 2 : 1;
                if (s != lastEngine[i])
                {
                    lastEngine[i] = s;
                    SetText(engineState[i], s == 4 ? HC77Config.HudUi.EngineInopText
                        : s == 3 ? HC77Config.HudUi.EngineDeployedText
                        : s == 2 ? HC77Config.HudUi.EngineArmedText
                        : s == 1 ? HC77Config.HudUi.EngineDisarmedText
                        : HC77Config.HudUi.EmptySetText);
                }
                Color c = s == 4 ? alert : s == 3 ? warn : s == 2 ? clear : dim;
                engineState[i].color = c;
                engineLabel[i].color = c;
            }
        }
    }
}
