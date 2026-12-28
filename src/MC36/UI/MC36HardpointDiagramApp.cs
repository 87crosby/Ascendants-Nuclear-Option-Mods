// MC36HardpointDiagramApp (MFD): top-view occupancy picture of the stores.
//
// Function (design.json runtime.components."HUD/MFD apps"."MC36HardpointDiagramApp + 4 displays", mc260-code.md 2.3):
//   * four pylon displays - Wing L / Bay L / Bay R / Wing R = set 0 hp 0, set 4 hp 0, set 4 hp 1, set 0 hp 1 - each with a
//     state-coloured marker and up to MC36Config.Hud.DiagramPips ammo pips in a centred vanilla GridLayoutGroup (4 columns).
//     Spent pips are drawn first and turn Alert; the pylon holding the store the selected station fires next is Selected.
//     A pylon with no weapon shows as an empty dim outline (the MC-260 hid it; an outline keeps the picture readable).
//   * occupancy markers for the radome, the three cargo stations (front / mission / rear) and the two side guns, placed at
//     their MC-36 stations along the fuselage outline (MC36Config.HudUi.DiagramMarkerStations) and coloured like the station
//     boxes; a marker whose sets are empty is hidden (MC-260 hideWhenNoWeaponEquipped).
// Capacities above the pip count are scaled (rocket pods, guns): lit pips = ceil(remaining / capacity x pips).
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MC36Runtime
{
    public sealed class MC36HardpointDiagramApp : MC36HudApp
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
            public MC36UiState state = (MC36UiState)(-1);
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
        Image fuselage, wing;

        protected override string AppName => "HardpointDiagram";

        protected override void Build()
        {
            var airframe = MC36UiKit.WithAlpha(MC36UiKit.AllClear, MC36Config.HudUi.DiagramAirframeAlpha);
            wing = MC36UiKit.Image(root, "Wing", airframe);
            MC36UiKit.Place(wing.rectTransform, MC36Config.HudUi.DiagramWingRect);
            fuselage = MC36UiKit.Image(root, "Fuselage", airframe);
            MC36UiKit.Place(fuselage.rectTransform, MC36Config.HudUi.DiagramFuselageRect);

            int pipCount = Mathf.Max(0, MC36Config.Hud.DiagramPips);
            var cfgSets = MC36Config.HudUi.DiagramPylonSets;
            pylons = new Pylon[cfgSets.Length];
            for (int i = 0; i < pylons.Length; i++)
            {
                var p = new Pylon { set = cfgSets[i], hp = At(MC36Config.HudUi.DiagramPylonHardpoints, i) };
                p.rect = MC36UiKit.NewRect("Pylon_" + i, root);
                MC36UiKit.Place(p.rect, At(MC36Config.HudUi.DiagramPylonRects, i));
                p.fill = MC36UiKit.Image(p.rect, "Fill", Color.clear);
                p.border = MC36UiKit.Border(p.rect, "Border");
                p.label = kit.Text(p.rect, "Label", TextAlignmentOptions.Center);
                MC36UiKit.Place(p.label.rectTransform, 0f, 0.68f, 1f, 1f);
                SetText(p.label, At(MC36Config.HudUi.DiagramPylonLabels, i) ?? string.Empty);
                p.pipRoot = MC36UiKit.NewRect("Pips", p.rect);
                MC36UiKit.Place(p.pipRoot, 0.04f, 0.04f, 0.96f, 0.66f);
                p.grid = p.pipRoot.gameObject.AddComponent<GridLayoutGroup>();
                p.grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                p.grid.constraintCount = Mathf.Max(1, MC36Config.HudUi.DiagramPipColumns);
                p.grid.childAlignment = TextAnchor.MiddleCenter;
                p.grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
                p.grid.startAxis = GridLayoutGroup.Axis.Horizontal;
                p.pips = new Image[pipCount];
                for (int k = 0; k < pipCount; k++)
                {
                    p.pips[k] = MC36UiKit.Image(p.pipRoot, "Pip" + k, Color.clear);
                    p.pips[k].gameObject.SetActive(false);
                }
                pylons[i] = p;
            }

            var mSets = MC36Config.HudUi.DiagramMarkerSets;
            markers = new Marker[mSets.Length];
            for (int i = 0; i < markers.Length; i++)
            {
                var m = new Marker { sets = mSets[i] };
                var rt = MC36UiKit.NewRect("Marker_" + i, root);
                MC36UiKit.Place(rt, At(MC36Config.HudUi.DiagramMarkerRects, i));
                m.go = rt.gameObject;
                m.fill = MC36UiKit.Image(rt, "Fill", Color.clear);
                m.border = MC36UiKit.Border(rt, "Border");
                m.label = kit.Text(rt, "Label", TextAlignmentOptions.Center);
                SetText(m.label, At(MC36Config.HudUi.DiagramMarkerLabels, i) ?? string.Empty);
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
                MC36UiKit.SetBorder(p.border, line);
                MC36UiKit.SetRowFont(p.label, ps.y * 0.32f);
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
                MC36UiKit.SetBorder(m.border, line);
                MC36UiKit.SetRowFont(m.label, m.label.rectTransform.rect.height * 0.8f);
            }
        }

        protected override void OnLoadoutChanged()
        {
            for (int i = 0; i < pylons.Length; i++) { pylons[i].shownPips = -1; pylons[i].lit = -1; pylons[i].state = (MC36UiState)(-1); }
        }

        protected override void UpdateView()
        {
            var st = controller?.Stations;
            var airframe = MC36UiKit.WithAlpha(MC36UiKit.AllClear, MC36Config.HudUi.DiagramAirframeAlpha);
            wing.color = airframe;
            fuselage.color = airframe;

            var selected = MC36UiStores.Selected(aircraft);
            var nextWeapon = MC36UiStores.NextWeapon(selected);
            for (int i = 0; i < pylons.Length; i++) UpdatePylon(pylons[i], st, selected, nextWeapon);
            for (int i = 0; i < markers.Length; i++) UpdateMarker(markers[i], st, selected, nextWeapon);
            weaponScratch.Clear();
        }

        void UpdatePylon(Pylon p, MC36Stations st, WeaponStation selected, Weapon nextWeapon)
        {
            int remaining = 0, capacity = 0;
            bool next = false;
            if (st != null)
            {
                st.GetWeapons(p.set, weaponScratch, p.hp, true);
                MC36UiStores.Count(weaponScratch, out remaining, out capacity);
                if (weaponScratch.Count == 0) capacity = 0;
                next = IsNext(weaponScratch, selected, nextWeapon);
            }
            int pipCount = p.pips.Length;
            int shown = Mathf.Min(capacity, pipCount);
            int lit = capacity <= pipCount ? remaining : Mathf.CeilToInt(remaining * (float)pipCount / capacity);
            lit = Mathf.Clamp(lit, 0, shown);
            var state = capacity == 0 ? MC36UiState.Invalid : remaining <= 0 ? MC36UiState.Empty : next ? MC36UiState.Selected : MC36UiState.Loaded;

            if (shown != p.shownPips)
            {
                p.shownPips = shown;
                for (int k = 0; k < pipCount; k++) SetActive(p.pips[k], k < shown);
                p.lit = -1;
            }
            Color c = MC36UiKit.StateColor(state);
            p.label.color = c;
            MC36UiKit.SetColor(p.border, c);
            p.fill.color = MC36UiKit.WithAlpha(c, MC36Config.HudUi.BoxBackgroundAlpha);
            // spent pips first (from the start of the grid), then the live ones in the state colour
            Color spent = MC36UiKit.Alert;
            Color live = state == MC36UiState.Selected ? MC36UiKit.Warning : MC36UiKit.AllClear;
            int spentCount = shown - lit;
            for (int k = 0; k < shown; k++) p.pips[k].color = k < spentCount ? spent : live;
            p.lit = lit;
            p.state = state;
        }

        void UpdateMarker(Marker m, MC36Stations st, WeaponStation selected, Weapon nextWeapon)
        {
            int remaining = 0;
            bool any = false, next = false;
            if (st != null)
            {
                for (int i = 0; i < m.sets.Length; i++)
                {
                    if (st.GetLoadedMount(m.sets[i]) != null) any = true;
                    st.GetWeapons(m.sets[i], weaponScratch, -1, true);
                    MC36UiStores.Count(weaponScratch, out int rem, out _);
                    remaining += rem;
                    if (weaponScratch.Count > 0) any = true;
                    if (!next) next = IsNext(weaponScratch, selected, nextWeapon);
                }
            }
            var state = !any ? MC36UiState.Invalid : remaining <= 0 ? MC36UiState.Empty : next ? MC36UiState.Selected : MC36UiState.Loaded;
            bool show = !(MC36Config.HudUi.DiagramHideEmptyMarkers && state == MC36UiState.Invalid);
            if (m.go != null && m.go.activeSelf != show) m.go.SetActive(show);
            if (!show) return;
            Color c = MC36UiKit.StateColor(state);
            m.label.color = c;
            MC36UiKit.SetColor(m.border, c);
            m.fill.color = MC36UiKit.WithAlpha(c, state == MC36UiState.Invalid ? 0f : MC36Config.HudUi.BoxBackgroundAlpha * 2f);
        }

        static bool IsNext(List<Weapon> weapons, WeaponStation selected, Weapon nextWeapon)
        {
            if (selected == null || weapons.Count == 0) return false;
            if (nextWeapon != null) return weapons.Contains(nextWeapon);
            if (MC36UiStores.HasNextWeaponIndex || selected.Weapons == null) return false;
            // no weaponIndex access: any store of the selected station counts
            for (int i = 0; i < weapons.Count; i++) if (selected.Weapons.Contains(weapons[i])) return true;
            return false;
        }
    }
}
