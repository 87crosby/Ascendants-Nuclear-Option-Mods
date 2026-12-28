// PB264HardpointDiagramApp (MFD): top-view occupancy picture of the PB-264 stores (round r2 port of the MC-36 fork, lane L).
//
// Function (mc260-code.md 2.3 behaviour, PB-264 layout from design.json 1.1 bay.sets / bay.clear_envelope):
//   * three bomb-bay displays inside the fuselage outline - BAY FULL (set 0, s 8.2-21.2), BAY FWD (set 1, s 8.2-14.7) and BAY AFT
//     (set 2, s 14.7-21.2) - each with a state-coloured marker and up to PB264Config.Hud.DiagramPips ammo pips in a centred vanilla
//     GridLayoutGroup (4 columns). Spent pips are drawn first and turn Alert; the display holding the store the selected station
//     fires next is Selected. Full precludes Fwd / Aft, so an empty bay display is hidden (PB264Config.HudUi.DiagramHideEmptyBay) and
//     the always-drawn bay outline shows an empty bay.
//   * occupancy markers for the two laser heads (DL set 3 at s 18.6, VL set 4 at s 5.0, design 1.16), beside the outline; a marker whose set is
//     empty is hidden (MC-260 hideWhenNoWeaponEquipped). Head detail (state, power) is the laser-defence page's job.
// Capacities above the pip count are scaled: lit pips = ceil(remaining / capacity x pips).
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PB264Runtime
{
    public sealed class PB264HardpointDiagramApp : PB264HudApp
    {
        sealed class Pylon
        {
            public int set, hp;
            public RectTransform rect, pipRoot;
            public Image fill;
            public Image[] border;
            public TextMeshProUGUI label;
            public GridLayoutGroup grid;
            public Image[] pips;
            public int shownPips = -1, lit = -1;
            public PB264UiState state = (PB264UiState)(-1);
        }

        sealed class Marker
        {
            public int[] sets;
            public GameObject go;
            public Image fill;
            public Image[] border;
            public TextMeshProUGUI label;
        }

        static readonly List<Weapon> weaponScratch = new List<Weapon>(16);

        Pylon[] pylons = new Pylon[0];
        Marker[] markers = new Marker[0];
        Image fuselage, wing, bay;

        protected override string AppName => "HardpointDiagram";

        protected override void Build()
        {
            var airframe = PB264UiKit.WithAlpha(PB264UiKit.AllClear, PB264Config.HudUi.DiagramAirframeAlpha);
            wing = PB264UiKit.Image(root, "Wing", airframe);
            PB264UiKit.Place(wing.rectTransform, PB264Config.HudUi.DiagramWingRect);
            fuselage = PB264UiKit.Image(root, "Fuselage", airframe);
            PB264UiKit.Place(fuselage.rectTransform, PB264Config.HudUi.DiagramFuselageRect);
            bay = PB264UiKit.Image(root, "Bay", airframe);
            PB264UiKit.Place(bay.rectTransform, PB264Config.HudUi.DiagramBayRect);

            int pipCount = Mathf.Max(0, PB264Config.Hud.DiagramPips);
            var cfgSets = PB264Config.HudUi.DiagramPylonSets;
            pylons = new Pylon[cfgSets.Length];
            for (int i = 0; i < pylons.Length; i++)
            {
                var p = new Pylon { set = cfgSets[i], hp = At(PB264Config.HudUi.DiagramPylonHardpoints, i) };
                p.rect = PB264UiKit.NewRect("Pylon_" + i, root);
                PB264UiKit.Place(p.rect, At(PB264Config.HudUi.DiagramPylonRects, i));
                p.fill = PB264UiKit.Image(p.rect, "Fill", Color.clear);
                p.border = PB264UiKit.Border(p.rect, "Border");
                p.label = kit.Text(p.rect, "Label", TextAlignmentOptions.Center);
                PB264UiKit.Place(p.label.rectTransform, 0f, 0.68f, 1f, 1f);
                SetText(p.label, At(PB264Config.HudUi.DiagramPylonLabels, i) ?? string.Empty);
                p.pipRoot = PB264UiKit.NewRect("Pips", p.rect);
                PB264UiKit.Place(p.pipRoot, 0.04f, 0.04f, 0.96f, 0.66f);
                p.grid = p.pipRoot.gameObject.AddComponent<GridLayoutGroup>();
                p.grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                p.grid.constraintCount = Mathf.Max(1, PB264Config.HudUi.DiagramPipColumns);
                p.grid.childAlignment = TextAnchor.MiddleCenter;
                p.grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
                p.grid.startAxis = GridLayoutGroup.Axis.Horizontal;
                p.pips = new Image[pipCount];
                for (int k = 0; k < pipCount; k++)
                {
                    p.pips[k] = PB264UiKit.Image(p.pipRoot, "Pip" + k, Color.clear);
                    p.pips[k].gameObject.SetActive(false);
                }
                pylons[i] = p;
            }

            var mSets = PB264Config.HudUi.DiagramMarkerSets;
            markers = new Marker[mSets.Length];
            for (int i = 0; i < markers.Length; i++)
            {
                var m = new Marker { sets = mSets[i] };
                var rt = PB264UiKit.NewRect("Marker_" + i, root);
                PB264UiKit.Place(rt, At(PB264Config.HudUi.DiagramMarkerRects, i));
                m.go = rt.gameObject;
                m.fill = PB264UiKit.Image(rt, "Fill", Color.clear);
                m.border = PB264UiKit.Border(rt, "Border");
                m.label = kit.Text(rt, "Label", TextAlignmentOptions.Center);
                SetText(m.label, At(PB264Config.HudUi.DiagramMarkerLabels, i) ?? string.Empty);
                markers[i] = m;
            }
        }

        static T At<T>(T[] a, int i) where T : class => a != null && i >= 0 && i < a.Length ? a[i] : null;
        static int At(int[] a, int i) => a != null && i >= 0 && i < a.Length ? a[i] : 0;

        protected override void Layout(Vector2 size, float hudFont)
        {
            float line = Mathf.Max(1f, Mathf.Min(size.x, size.y) * 0.006f);
            for (int i = 0; i < pylons.Length; i++)
            {
                var p = pylons[i];
                Vector2 ps = p.rect.rect.size;
                PB264UiKit.SetBorder(p.border, line);
                PB264UiKit.SetRowFont(p.label, ps.y * 0.32f);
                // centred grid: cell c with spacing 0.25c fills the pip area in either direction
                int cols = Mathf.Max(1, p.grid.constraintCount);
                int rows = Mathf.Max(1, Mathf.CeilToInt(p.pips.Length / (float)cols));
                Vector2 area = p.pipRoot.rect.size;
                float c = Mathf.Min(area.x / (cols + 0.25f * (cols - 1)), area.y / (rows + 0.25f * (rows - 1)));
                c = Mathf.Max(1f, c);
                p.grid.cellSize = new Vector2(c, c);
                p.grid.spacing = new Vector2(c * 0.25f, c * 0.25f);
            }
            for (int i = 0; i < markers.Length; i++)
            {
                var m = markers[i];
                PB264UiKit.SetBorder(m.border, line);
                PB264UiKit.SetRowFont(m.label, m.label.rectTransform.rect.height * 0.8f);
            }
        }

        protected override void OnLoadoutChanged()
        {
            for (int i = 0; i < pylons.Length; i++) { pylons[i].shownPips = -1; pylons[i].lit = -1; pylons[i].state = (PB264UiState)(-1); }
        }

        protected override void UpdateView()
        {
            var st = controller?.Stations;
            var airframe = PB264UiKit.WithAlpha(PB264UiKit.AllClear, PB264Config.HudUi.DiagramAirframeAlpha);
            wing.color = airframe;
            fuselage.color = airframe;
            bay.color = airframe;

            var selected = PB264UiStores.Selected(aircraft);
            var nextWeapon = PB264UiStores.NextWeapon(selected);
            for (int i = 0; i < pylons.Length; i++) UpdatePylon(pylons[i], st, selected, nextWeapon);
            for (int i = 0; i < markers.Length; i++) UpdateMarker(markers[i], st, selected, nextWeapon);
            weaponScratch.Clear();
        }

        void UpdatePylon(Pylon p, PB264Stations st, WeaponStation selected, Weapon nextWeapon)
        {
            int remaining = 0, capacity = 0;
            bool next = false;
            if (st != null)
            {
                st.GetWeapons(p.set, weaponScratch, p.hp, true);
                PB264UiStores.Count(weaponScratch, out remaining, out capacity);
                if (weaponScratch.Count == 0) capacity = 0;
                next = IsNext(weaponScratch, selected, nextWeapon);
            }
            int pipCount = p.pips.Length;
            int shown = Mathf.Min(capacity, pipCount);
            int lit = capacity <= pipCount ? remaining : Mathf.CeilToInt(remaining * (float)pipCount / capacity);
            lit = Mathf.Clamp(lit, 0, shown);
            var state = capacity == 0 ? PB264UiState.Invalid : remaining <= 0 ? PB264UiState.Empty : next ? PB264UiState.Selected : PB264UiState.Loaded;
            bool show = !(PB264Config.HudUi.DiagramHideEmptyBay && state == PB264UiState.Invalid);
            if (p.rect.gameObject.activeSelf != show) p.rect.gameObject.SetActive(show);
            if (!show) return;

            if (shown != p.shownPips)
            {
                p.shownPips = shown;
                for (int k = 0; k < pipCount; k++) SetActive(p.pips[k], k < shown);
                p.lit = -1;
            }
            Color c = PB264UiKit.StateColor(state);
            p.label.color = c;
            PB264UiKit.SetColor(p.border, c);
            p.fill.color = PB264UiKit.WithAlpha(c, PB264Config.HudUi.BoxBackgroundAlpha);
            // spent pips first (from the start of the grid), then the live ones in the state colour
            Color spent = PB264UiKit.Alert;
            Color live = state == PB264UiState.Selected ? PB264UiKit.Warning : PB264UiKit.AllClear;
            int spentCount = shown - lit;
            for (int k = 0; k < shown; k++) p.pips[k].color = k < spentCount ? spent : live;
            p.lit = lit;
            p.state = state;
        }

        void UpdateMarker(Marker m, PB264Stations st, WeaponStation selected, Weapon nextWeapon)
        {
            int remaining = 0;
            bool any = false, next = false;
            if (st != null)
            {
                for (int i = 0; i < m.sets.Length; i++)
                {
                    if (st.GetLoadedMount(m.sets[i]) != null) any = true;
                    st.GetWeapons(m.sets[i], weaponScratch, -1, true);
                    PB264UiStores.Count(weaponScratch, out int rem, out _);
                    remaining += rem;
                    if (weaponScratch.Count > 0) any = true;
                    if (!next) next = IsNext(weaponScratch, selected, nextWeapon);
                }
            }
            var state = !any ? PB264UiState.Invalid : remaining <= 0 ? PB264UiState.Empty : next ? PB264UiState.Selected : PB264UiState.Loaded;
            bool show = !(PB264Config.HudUi.DiagramHideEmptyMarkers && state == PB264UiState.Invalid);
            if (m.go != null && m.go.activeSelf != show) m.go.SetActive(show);
            if (!show) return;
            Color c = PB264UiKit.StateColor(state);
            m.label.color = c;
            PB264UiKit.SetColor(m.border, c);
            m.fill.color = PB264UiKit.WithAlpha(c, state == PB264UiState.Invalid ? 0f : PB264Config.HudUi.BoxBackgroundAlpha * 2f);
        }

        static bool IsNext(List<Weapon> weapons, WeaponStation selected, Weapon nextWeapon)
        {
            if (selected == null || weapons.Count == 0) return false;
            if (nextWeapon != null) return weapons.Contains(nextWeapon);
            if (PB264UiStores.HasNextWeaponIndex || selected.Weapons == null) return false;
            // no weaponIndex access: any store of the selected station counts
            for (int i = 0; i < weapons.Count; i++) if (selected.Weapons.Contains(weapons[i])) return true;
            return false;
        }
    }
}
