// PALA36UiKit: builds the runtime HUD/MFD graphics in the native look.
//
// Style: nothing is shipped. Text objects are clones of a plain native TextMeshProUGUI found in the host hierarchy (the
// HUDExtras / tac-screen prefab instance, else the FlightHud), so they keep the native font, material and TextStyleApplier
// (NuclearOption.UIStyleSystem, verified rt-work/il/TextStyleApplier.cs: it re-applies the theme font/colour on
// ThemeManager.ThemeGroupChanged). State colours come from ThemeManager.Active.ColorTheme (AllClear / Warning / Alert), as the
// native HUD uses them (CombatHUD.DisplayCountermeasures, FlightHud.SetVirtualJoystick). Images are plain untextured
// UnityEngine.UI.Image quads.
using System;
using System.Collections.Generic;
using System.Globalization;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PALA36Runtime
{
    /// <summary>Display state of a station, pylon or marker (the MC-260 apps used the same four, mc260-code.md 2.3).</summary>
    public enum PALA36UiState { Invalid, Loaded, Selected, Empty }

    internal sealed class PALA36UiKit
    {
        static readonly List<TextMeshProUGUI> tmpScratch = new List<TextMeshProUGUI>(64);
        static readonly List<Component> componentScratch = new List<Component>(8);

        readonly TextMeshProUGUI template;
        readonly TMP_FontAsset font;

        PALA36UiKit(TextMeshProUGUI template, TMP_FontAsset font) { this.template = template; this.font = font; }

        public bool HasNativeTemplate => template != null;

        /// <summary>Resolve the native text template from <paramref name="primary"/>, else <paramref name="secondary"/>.</summary>
        public static PALA36UiKit Resolve(Transform primary, Transform secondary, ThemeManager.ThemeContext context)
        {
            TextMeshProUGUI best = Pick(primary, context, out TMP_FontAsset font);
            if (best == null)
            {
                best = Pick(secondary, context, out TMP_FontAsset font2);
                if (font == null) font = font2;
            }
            if (best == null && font == null)
            {
                try { font = TMP_Settings.defaultFontAsset; } catch { font = null; }
                PALA36Log.WarnOnce("ui:template:" + context, "no native TextMeshPro text found under the " + context +
                    " host; MC-31 apps use the TMP default font.");
            }
            return new PALA36UiKit(best, best != null ? best.font : font);
        }

        static TextMeshProUGUI Pick(Transform root, ThemeManager.ThemeContext context, out TMP_FontAsset anyFont)
        {
            anyFont = null;
            if (root == null) return null;
            tmpScratch.Clear();
            root.GetComponentsInChildren(true, tmpScratch);
            TextMeshProUGUI best = null;
            int bestScore = int.MinValue;
            for (int i = 0; i < tmpScratch.Count; i++)
            {
                var t = tmpScratch[i];
                if (t == null) continue;
                if (anyFont == null && t.font != null) anyFont = t.font;
                if (!IsCleanTemplate(t, out TextStyleApplier applier)) continue;
                int score = 0;
                if (applier != null) score += 2;
                if (applier != null && applier.Context == context) score += 2;
                if (t.gameObject.activeInHierarchy) score += 1;
                if (score > bestScore) { bestScore = score; best = t; }
            }
            tmpScratch.Clear();
            return best;
        }

        /// <summary>A leaf text object carrying nothing but text, layout and style components (never a HUDApp or a script that
        /// would run twice on the clone).</summary>
        static bool IsCleanTemplate(TextMeshProUGUI t, out TextStyleApplier applier)
        {
            applier = null;
            if (t.transform.childCount != 0) return false;
            componentScratch.Clear();
            t.GetComponents(componentScratch);
            bool clean = true;
            for (int i = 0; i < componentScratch.Count && clean; i++)
            {
                var c = componentScratch[i];
                if (c == null) continue;
                if (c is TextStyleApplier a) { applier = a; continue; }
                if (c is RectTransform || c is CanvasRenderer || c is TextMeshProUGUI || c is LayoutElement || c is BaseMeshEffect) continue;
                clean = false;
            }
            componentScratch.Clear();
            return clean;
        }

        // ---- builders -------------------------------------------------------------------------------------------------
        public static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            if (parent != null) go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            Stretch(rt);
            return rt;
        }

        public static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
        }

        /// <summary>Anchor <paramref name="rt"/> to a normalised rect of its parent.</summary>
        public static void Place(RectTransform rt, float xMin, float yMin, float xMax, float yMax)
        {
            rt.anchorMin = new Vector2(xMin, yMin);
            rt.anchorMax = new Vector2(xMax, yMax);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        public static void Place(RectTransform rt, float[] r)
        {
            if (r == null || r.Length < 4) { Stretch(rt); return; }
            Place(rt, r[0], r[1], r[2], r[3]);
        }

        public TextMeshProUGUI Text(RectTransform parent, string name, TextAlignmentOptions alignment)
        {
            TextMeshProUGUI t;
            if (template != null)
            {
                var go = UnityEngine.Object.Instantiate(template.gameObject, parent, false);
                go.name = name;
                t = go.GetComponent<TextMeshProUGUI>();
                Stretch(t.rectTransform);
                SetLayer(go.transform, parent.gameObject.layer);
                go.SetActive(true);
            }
            else
            {
                var rt = NewRect(name, parent);
                t = rt.gameObject.AddComponent<TextMeshProUGUI>();
                if (font != null) t.font = font;
            }
            t.enabled = true;
            t.text = string.Empty;
            t.alignment = alignment;
            t.raycastTarget = false;
            t.richText = false;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.enableAutoSizing = false;
            t.margin = Vector4.zero;
            return t;
        }

        public static Image Image(RectTransform parent, string name, Color color)
        {
            var rt = NewRect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            img.color = color;
            return img;
        }

        /// <summary>Four edge images (top, bottom, left, right); thickness set by <see cref="SetBorder"/>.</summary>
        public static Image[] Border(RectTransform parent, string name)
        {
            var b = new Image[4];
            for (int i = 0; i < 4; i++) b[i] = Image(parent, name + i, Color.white);
            Place(b[0].rectTransform, 0f, 1f, 1f, 1f);
            Place(b[1].rectTransform, 0f, 0f, 1f, 0f);
            Place(b[2].rectTransform, 0f, 0f, 0f, 1f);
            Place(b[3].rectTransform, 1f, 0f, 1f, 1f);
            return b;
        }

        public static void SetBorder(Image[] b, float thickness)
        {
            if (b == null || b.Length < 4) return;
            b[0].rectTransform.offsetMin = new Vector2(0f, -thickness); b[0].rectTransform.offsetMax = Vector2.zero;
            b[1].rectTransform.offsetMin = Vector2.zero; b[1].rectTransform.offsetMax = new Vector2(0f, thickness);
            b[2].rectTransform.offsetMin = Vector2.zero; b[2].rectTransform.offsetMax = new Vector2(thickness, 0f);
            b[3].rectTransform.offsetMin = new Vector2(-thickness, 0f); b[3].rectTransform.offsetMax = Vector2.zero;
        }

        public static void SetColor(Image[] b, Color c)
        {
            if (b == null) return;
            for (int i = 0; i < b.Length; i++) if (b[i] != null) b[i].color = c;
        }

        static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }

        /// <summary>Depth-first search for a descendant named <paramref name="name"/> (install time only).</summary>
        public static RectTransform FindDeep(Transform root, string name)
        {
            if (root == null || string.IsNullOrEmpty(name)) return null;
            var stack = new Stack<Transform>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var t = stack.Pop();
                if (t.name == name && t is RectTransform rt) return rt;
                for (int i = t.childCount - 1; i >= 0; i--) stack.Push(t.GetChild(i));
            }
            return null;
        }

        /// <summary>Set a font size (MFD: from the row height; auto-size down to a floor for long strings).</summary>
        public static void SetRowFont(TextMeshProUGUI t, float rowHeight)
        {
            if (t == null) return;
            float size = Mathf.Max(1f, rowHeight * PALA36Config.HudUi.MfdRowFontFraction);
            t.enableAutoSizing = true;
            t.fontSizeMax = size;
            t.fontSizeMin = Mathf.Max(1f, size * PALA36Config.HudUi.MfdAutoSizeFloor);
            t.fontSize = size;
        }

        public static void SetFixedFont(TextMeshProUGUI t, float size)
        {
            if (t == null) return;
            t.enableAutoSizing = false;
            t.fontSize = Mathf.Max(1f, size);
        }

        // ---- colours ------------------------------------------------------------------------------------------------
        static readonly Color FallbackAllClear = new Color(0.2f, 1f, 0.2f, 1f);
        static readonly Color FallbackWarning = new Color(1f, 0.85f, 0.1f, 1f);
        static readonly Color FallbackAlert = new Color(1f, 0.218f, 0f, 1f);

        static ColorTheme Theme
        {
            get
            {
                var g = ThemeManager.Active;
                if (g == null) return null;
                var c = g.ColorTheme;
                return c != null ? c : null;
            }
        }

        public static Color AllClear { get { var t = Theme; return t != null ? t.AllClear : FallbackAllClear; } }
        public static Color Warning { get { var t = Theme; return t != null ? t.Warning : FallbackWarning; } }
        public static Color Alert { get { var t = Theme; return t != null ? t.Alert : FallbackAlert; } }

        public static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        public static Color StateColor(PALA36UiState s)
        {
            switch (s)
            {
                case PALA36UiState.Selected: return Warning;
                case PALA36UiState.Empty: return Alert;
                case PALA36UiState.Loaded: return AllClear;
                default: return WithAlpha(AllClear, PALA36Config.HudUi.InvalidAlpha);
            }
        }

        // ---- allocation-free number strings -----------------------------------------------------------------------
        static readonly string[] intCache = new string[1024];
        static readonly string[] percentCache = new string[101];

        public static string Int(int v)
        {
            if (v >= 0 && v < intCache.Length) return intCache[v] ?? (intCache[v] = v.ToString(CultureInfo.InvariantCulture));
            return v.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>"0%" .. "100%" (clamped).</summary>
        public static string Percent(int v)
        {
            v = Mathf.Clamp(v, 0, 100);
            return percentCache[v] ?? (percentCache[v] = v.ToString(CultureInfo.InvariantCulture) + "%");
        }

        /// <summary>prefix + value with one decimal + suffix, cached per tenth in <paramref name="cache"/> (index = tenths).</summary>
        public static string Tenths(string[] cache, string prefix, string suffix, int tenths)
        {
            if (cache != null && tenths >= 0 && tenths < cache.Length)
                return cache[tenths] ?? (cache[tenths] = Format(prefix, suffix, tenths));
            return Format(prefix, suffix, tenths);
        }

        static string Format(string prefix, string suffix, int tenths) =>
            prefix + (tenths / 10f).ToString("F1", CultureInfo.InvariantCulture) + suffix;
    }
}
