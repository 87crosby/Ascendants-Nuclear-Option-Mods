// HC77HardpointDiagramApp (MFD): top-view occupancy picture of the stores (design.json dc-1.7 functional.crew_cockpit.cockpit.
// tac_screen_apps.HC77 "HC77HardpointDiagramApp"; R4 lane runtime-B2 port of the MC-36 app).
//
// One marker per loadable set (11: C1-C4 rear cargo bays, N1-N2 nose exits, P1-P4 pallet bays, L long items; HC77UiStoresLogic.
// ShortLabel), placed at the set's first hardpoint along a fuselage outline. The MC-36 constant station table (fuselage 38.64 m, radome /
// gun markers, wing pylons) is gone: stations are read live from the hardpoint transforms (aircraft-local z) and scaled between the
// most forward and most aft attached part origins of the aircraft [I: part origins approximate the nose / tail], so no view value is
// hard-coded (R4-interfaces (0)). Columns: cargo / long left, pallets right, nose exits centred; the kinds of one bay preclude each
// other and empty markers are hidden. Each marker shows "remaining/capacity" (pallet rounds, cargo items) and the state colour
// (Loaded / Selected next / Empty / Invalid), as the station boxes.
using System.Collections.Generic;
using HC77Runtime.Logic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HC77Runtime
{
    public sealed class HC77HardpointDiagramApp : HC77HudApp
    {
        sealed class Marker
        {
            public int set;
            public RectTransform rect;
            public Image fill;
            public Image[] border;
            public TextMeshProUGUI label, count;
            public int lastRemaining = -1, lastCapacity = -1;
        }

        static readonly List<Weapon> weaponScratch = new List<Weapon>(16);

        Marker[] markers = new Marker[0];
        Image fuselage, wing;
        bool placed;

        protected override string AppName => "HardpointDiagram";

        protected override void Build()
        {
            var airframe = HC77UiKit.WithAlpha(HC77UiKit.AllClear, HC77Config.HudUi.DiagramAirframeAlpha);
            wing = HC77UiKit.Image(root, "Wing", airframe);
            HC77UiKit.Place(wing.rectTransform, HC77Config.HudUi.DiagramWingRect);
            fuselage = HC77UiKit.Image(root, "Fuselage", airframe);
            HC77UiKit.Place(fuselage.rectTransform, HC77Config.HudUi.DiagramFuselageRect);

            markers = new Marker[HC77Names.HardpointSetCount];
            for (int i = 0; i < markers.Length; i++)
            {
                var m = new Marker { set = i };
                m.rect = HC77UiKit.NewRect("Marker_" + i, root);
                m.fill = HC77UiKit.Image(m.rect, "Fill", Color.clear);
                m.border = HC77UiKit.Border(m.rect, "Border");
                m.label = kit.Text(m.rect, "Label", TextAlignmentOptions.Left);
                HC77UiKit.Place(m.label.rectTransform, 0.04f, 0f, 0.45f, 1f);
                SetText(m.label, HC77UiStoresLogic.ShortLabel(i));
                m.count = kit.Text(m.rect, "Count", TextAlignmentOptions.Right);
                HC77UiKit.Place(m.count.rectTransform, 0.45f, 0f, 0.96f, 1f);
                m.rect.gameObject.SetActive(false);
                markers[i] = m;
            }
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            float line = Mathf.Max(1f, Mathf.Min(size.x, size.y) * 0.006f);
            for (int i = 0; i < markers.Length; i++)
            {
                var m = markers[i];
                HC77UiKit.SetBorder(m.border, line);
                float h = m.rect.rect.height;
                HC77UiKit.SetRowFont(m.label, h * 0.8f);
                HC77UiKit.SetRowFont(m.count, h * 0.8f);
            }
        }

        protected override void OnLoadoutChanged()
        {
            placed = false;
            for (int i = 0; i < markers.Length; i++) { markers[i].lastRemaining = -1; markers[i].lastCapacity = -1; }
        }

        /// <summary>Place the markers at the live hardpoint stations (once per loadout; transforms do not move afterwards).</summary>
        void PlaceMarkers(HC77Stations st)
        {
            placed = true;
            var a = aircraft;
            if (a == null || st == null) return;
            var rootT = a.transform;
            float zNose = float.MinValue, zTail = float.MaxValue;
            if (a.partLookup != null)
                foreach (var p in a.partLookup)
                {
                    if (p == null || p.parentUnit != a) continue;
                    float z = rootT.InverseTransformPoint(p.transform.position).z;
                    if (z > zNose) zNose = z;
                    if (z < zTail) zTail = z;
                }
            if (zNose <= zTail) { zNose = 1f; zTail = -1f; }
            var f = HC77Config.HudUi.DiagramFuselageRect;
            float h = 0.5f * HC77Config.HudUi.DiagramMarkerHeight;
            for (int i = 0; i < markers.Length; i++)
            {
                var set = st.GetSet(markers[i].set);
                var hp = set?.hardpoints != null && set.hardpoints.Count > 0 ? set.hardpoints[0] : null;
                if (hp == null || hp.transform == null) continue;
                float z = rootT.InverseTransformPoint(hp.transform.position).z;
                float y = HC77UiStoresLogic.StationY(z, zNose, zTail, f[3], f[1]);
                HC77UiStoresLogic.Column(HC77UiStoresLogic.KindOf(markers[i].set), f[0], f[2], out float x0, out float x1);
                HC77UiKit.Place(markers[i].rect, x0, y - h, x1, y + h);
            }
        }

        protected override void UpdateView()
        {
            var st = controller?.Stations;
            if (!placed) PlaceMarkers(st);
            var airframe = HC77UiKit.WithAlpha(HC77UiKit.AllClear, HC77Config.HudUi.DiagramAirframeAlpha);
            wing.color = airframe;
            fuselage.color = airframe;
            var selected = HC77UiStores.Selected(aircraft);
            var nextWeapon = HC77UiStores.NextWeapon(selected);
            for (int i = 0; i < markers.Length; i++) UpdateMarker(markers[i], st, selected, nextWeapon);
            weaponScratch.Clear();
        }

        void UpdateMarker(Marker m, HC77Stations st, WeaponStation selected, Weapon nextWeapon)
        {
            int remaining = 0, capacity = 0;
            bool any = false, next = false;
            if (st != null)
            {
                any = st.GetLoadedMount(m.set) != null;
                st.GetWeapons(m.set, weaponScratch, -1, true);
                HC77UiStores.Count(weaponScratch, out remaining, out capacity);
                if (weaponScratch.Count > 0) any = true; else capacity = 0;
                next = IsNext(weaponScratch, selected, nextWeapon);
            }
            var state = !any ? HC77UiState.Invalid : remaining <= 0 ? HC77UiState.Empty : next ? HC77UiState.Selected : HC77UiState.Loaded;
            bool show = !(HC77Config.HudUi.DiagramHideEmptyMarkers && state == HC77UiState.Invalid);
            if (m.rect.gameObject.activeSelf != show) m.rect.gameObject.SetActive(show);
            if (!show) return;
            if (remaining != m.lastRemaining || capacity != m.lastCapacity)
            {
                m.lastRemaining = remaining; m.lastCapacity = capacity;
                SetText(m.count, HC77UiStoresLogic.CountText(remaining, capacity, HC77Config.HudUi.EmptySetText));
            }
            Color c = HC77UiKit.StateColor(state);
            m.label.color = c;
            m.count.color = c;
            HC77UiKit.SetColor(m.border, c);
            m.fill.color = HC77UiKit.WithAlpha(c, state == HC77UiState.Invalid ? 0f : HC77Config.HudUi.BoxBackgroundAlpha * 2f);
        }

        static bool IsNext(List<Weapon> weapons, WeaponStation selected, Weapon nextWeapon)
        {
            if (selected == null || weapons.Count == 0) return false;
            if (nextWeapon != null) return weapons.Contains(nextWeapon);
            if (HC77UiStores.HasNextWeaponIndex || selected.Weapons == null) return false;
            for (int i = 0; i < weapons.Count; i++) if (selected.Weapons.Contains(weapons[i])) return true;
            return false;
        }
    }
}
