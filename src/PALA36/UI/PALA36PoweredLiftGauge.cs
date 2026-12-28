// PALA36PoweredLiftGauge (HUD and MFD): powered-lift flap position, mode and intensity.
//
// Function (design.json runtime.components."HUD/MFD apps"."PALA36PoweredLiftGauge x2", mc260-code.md 2.3): a title, the
// mode (AUTO / MANUAL, or NATIVE while the runtime flap system is off and the native HighLiftDevices fly), the commanded
// position, a flap glyph rotated by the deflection angle and the angle text per side, the intensity (mean turbine power
// ratio, which drives the slipstream lift here) as text and bar, and an asymmetric-lift warning in the Alert colour.
//
// B11 (MC-260 showed one angle and dereferenced UI without checks): left and right are read and shown separately
// (PALA36PoweredLift.PositionLeft/Right, AngleLeftDeg/RightDeg; a side with a non-functional device turns Alert), and every
// element is created by this app, so none can be missing.
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PALA36Runtime
{
    public sealed class PALA36PoweredLiftGauge : PALA36HudApp
    {
        sealed class Side
        {
            public TextMeshProUGUI text;
            public RectTransform glyph, flap;
            public Image chord, flapImage;
            public readonly string[] cache = new string[1024];
            public int lastTenths = int.MinValue;
        }

        RectTransform content;
        TextMeshProUGUI title, mode, intensityText, warning;
        Image intensityBack, intensityFill;
        readonly Side left = new Side(), right = new Side();
        int lastMode = -1, lastCommanded = -1, lastIntensity = -1;
        readonly string[] modeCache = new string[202];

        protected override string AppName => isMfd ? "PoweredLiftGauge[MFD]" : "PoweredLiftGauge[HUD]";

        protected override void Build()
        {
            content = PALA36UiKit.NewRect("Content", root);
            title = kit.Text(content, "Title", TextAlignmentOptions.Left);
            PALA36UiKit.Place(title.rectTransform, 0f, 0.80f, 0.62f, 1f);
            SetText(title, PALA36Config.HudUi.FlapTitle);
            mode = kit.Text(content, "Mode", TextAlignmentOptions.Right);
            PALA36UiKit.Place(mode.rectTransform, 0.55f, 0.80f, 1f, 1f);
            BuildSide(left, "Left", 0.60f, 0.80f);
            BuildSide(right, "Right", 0.40f, 0.60f);

            intensityText = kit.Text(content, "Intensity", TextAlignmentOptions.Left);
            PALA36UiKit.Place(intensityText.rectTransform, 0f, 0.20f, 0.55f, 0.40f);
            var barRoot = PALA36UiKit.NewRect("IntensityBar", content);
            PALA36UiKit.Place(barRoot, 0.58f, 0.24f, 1f, 0.36f);
            intensityBack = PALA36UiKit.Image(barRoot, "Back", Color.clear);
            intensityFill = PALA36UiKit.Image(barRoot, "Fill", Color.clear);
            PALA36UiKit.Place(intensityFill.rectTransform, 0f, 0f, 0f, 1f);

            warning = kit.Text(content, "Warning", TextAlignmentOptions.Left);
            PALA36UiKit.Place(warning.rectTransform, 0f, 0f, 1f, 0.20f);
            SetText(warning, PALA36Config.HudUi.FlapAsymmetricText);
        }

        void BuildSide(Side s, string name, float y0, float y1)
        {
            var row = PALA36UiKit.NewRect(name, content);
            PALA36UiKit.Place(row, 0f, y0, 1f, y1);
            s.text = kit.Text(row, "Angle", TextAlignmentOptions.Left);
            PALA36UiKit.Place(s.text.rectTransform, 0f, 0f, 0.55f, 1f);
            // glyph: a fixed wing-chord bar with the flap hinged at its trailing (right) end, deflected trailing edge down
            s.glyph = PALA36UiKit.NewRect("Glyph", row);
            PALA36UiKit.Place(s.glyph, 0.58f, 0.15f, 1f, 0.85f);
            s.chord = PALA36UiKit.Image(s.glyph, "Chord", Color.clear);
            var c = s.chord.rectTransform;
            c.anchorMin = new Vector2(0f, 0.5f); c.anchorMax = new Vector2(0.62f, 0.5f);
            c.pivot = new Vector2(0f, 0.5f);
            s.flap = PALA36UiKit.NewRect("Flap", s.glyph);
            s.flap.anchorMin = s.flap.anchorMax = new Vector2(0.62f, 0.5f);
            s.flap.pivot = new Vector2(0f, 0.5f);
            s.flapImage = PALA36UiKit.Image(s.flap, "Bar", Color.clear);
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            float row = size.y * 0.2f;
            if (hudFont > 0f)
            {
                PALA36UiKit.SetFixedFont(title, hudFont * 0.85f);
                PALA36UiKit.SetFixedFont(mode, hudFont * 0.85f);
                PALA36UiKit.SetFixedFont(left.text, hudFont);
                PALA36UiKit.SetFixedFont(right.text, hudFont);
                PALA36UiKit.SetFixedFont(intensityText, hudFont);
                PALA36UiKit.SetFixedFont(warning, hudFont * 0.85f);
            }
            else
            {
                PALA36UiKit.SetRowFont(title, row); PALA36UiKit.SetRowFont(mode, row);
                PALA36UiKit.SetRowFont(left.text, row); PALA36UiKit.SetRowFont(right.text, row);
                PALA36UiKit.SetRowFont(intensityText, row); PALA36UiKit.SetRowFont(warning, row);
            }
            float thick = Mathf.Max(1f, row * 0.14f);
            LayoutSide(left, thick);
            LayoutSide(right, thick);
        }

        static void LayoutSide(Side s, float thick)
        {
            float glyphWidth = s.glyph.rect.width;
            var c = s.chord.rectTransform;
            c.sizeDelta = new Vector2(0f, thick);
            c.anchoredPosition = Vector2.zero;
            s.flap.sizeDelta = new Vector2(Mathf.Max(1f, glyphWidth * 0.34f), thick);
            s.flap.anchoredPosition = Vector2.zero;
        }

        protected override void UpdateView()
        {
            var f = controller?.PoweredLift;
            bool active = f != null && !f.Failed && f.IsActive;
            float posL = active ? f.PositionLeft : 0f, posR = active ? f.PositionRight : 0f;
            bool manual = active && f.Mode == PALA36FlapMode.Manual;
            bool asym = active && f.Asymmetric;

            if (!isMfd && PALA36Config.HudUi.FlapHudHideWhenRetracted)
            {
                float eps = PALA36Config.HudUi.FlapRetractedEpsilon;
                // native fallback (runtime flaps off) has nothing to show on the HUD; the MFD instance still says NATIVE
                bool show = active && (manual || asym || posL > eps || posR > eps);
                SetActive(content, show);
                if (!show) return;
            }

            Color clear = PALA36UiKit.AllClear, warn = PALA36UiKit.Warning, alert = PALA36UiKit.Alert;
            Color dim = PALA36UiKit.StateColor(PALA36UiState.Invalid);
            title.color = clear;

            // mode + commanded position ("AUTO 50%")
            int m = !active ? 0 : manual ? 2 : 1;
            int cmd = active ? Mathf.RoundToInt(Mathf.Clamp01(f.CommandedPosition) * 100f) : 0;
            if (m != lastMode || cmd != lastCommanded)
            {
                lastMode = m; lastCommanded = cmd;
                SetText(mode, m == 0 ? PALA36Config.HudUi.FlapNativeText : ModeText(m, cmd));
            }
            mode.color = m == 2 ? warn : m == 1 ? clear : dim;

            UpdateSide(left, "L ", active ? f.AngleLeftDeg : 0f, active && SideFunctional(f, true), active, clear, alert, dim);
            UpdateSide(right, "R ", active ? f.AngleRightDeg : 0f, active && SideFunctional(f, false), active, clear, alert, dim);

            float intensity = active ? Mathf.Clamp01(f.Intensity) : 0f;
            int pct = Mathf.RoundToInt(intensity * 100f);
            if (pct != lastIntensity)
            {
                lastIntensity = pct;
                SetText(intensityText, IntensityText(pct));
                var fr = intensityFill.rectTransform;
                fr.anchorMax = new Vector2(intensity, 1f);
                fr.offsetMax = Vector2.zero;
            }
            Color ic = active ? clear : dim;
            intensityText.color = ic;
            intensityFill.color = ic;
            intensityBack.color = PALA36UiKit.WithAlpha(ic, PALA36Config.HudUi.InvalidAlpha * 0.6f);

            SetActive(warning, asym);
            if (asym) warning.color = alert;
        }

        void UpdateSide(Side s, string prefix, float angleDeg, bool functional, bool active, Color clear, Color alert, Color dim)
        {
            int tenths = Mathf.RoundToInt(Mathf.Max(0f, angleDeg) * 10f);
            if (tenths != s.lastTenths)
            {
                s.lastTenths = tenths;
                SetText(s.text, PALA36UiKit.Tenths(s.cache, prefix, "°", tenths));
                s.flap.localRotation = Quaternion.Euler(0f, 0f, -tenths * 0.1f);
            }
            Color c = !active ? dim : functional ? clear : alert;
            s.text.color = c;
            s.flapImage.color = c;
            s.chord.color = PALA36UiKit.WithAlpha(c, Mathf.Min(c.a, 0.6f));
        }

        static bool SideFunctional(PALA36PoweredLift f, bool leftSide)
        {
            var devices = f.Devices;
            if (devices == null) return true;
            for (int i = 0; i < devices.Count; i++)
            {
                var d = devices[i];
                if (d != null && d.IsLeft == leftSide && !d.Functional) return false;
            }
            return true;
        }

        string ModeText(int m, int cmd)
        {
            int idx = (m - 1) * 101 + Mathf.Clamp(cmd, 0, 100);
            return modeCache[idx] ?? (modeCache[idx] = (m == 2 ? PALA36Config.HudUi.FlapManualText : PALA36Config.HudUi.FlapAutoText) + " " + PALA36UiKit.Percent(cmd));
        }

        static readonly string[] intensityCache = new string[101];
        static string IntensityText(int pct)
        {
            pct = Mathf.Clamp(pct, 0, 100);
            return intensityCache[pct] ?? (intensityCache[pct] = PALA36Config.HudUi.FlapIntensityText + " " + PALA36UiKit.Percent(pct));
        }
    }
}
