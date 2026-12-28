// PB264WeaponStationApp (MFD): one stores box per hardpoint-set group.
//
// Function (design.json runtime.components."HUD/MFD apps"."PB264WeaponStationApp x5", mc260-code.md 2.3): set label, the
// short names of the stores on the set(s), the remaining count, the bomb-bay door state, and a state colour
// (Loaded = AllClear, Selected = Warning, Empty = Alert, nothing mounted = dim) on border, texts and a 0.1-alpha background.
// "Selected" marks the box holding the store the selected station fires next (only one box lights up when several bay sets
// share one native weapon station).
//
// The label is read from the live HardpointSet.name of the very set the box counts, so a label can never belong to another
// set.
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PB264Runtime
{
    public sealed class PB264WeaponStationApp : PB264HudApp
    {
        static readonly List<Weapon> weaponScratch = new List<Weapon>(16);
        static readonly List<WeaponStation> stationScratch = new List<WeaponStation>(4);
        static readonly List<string> nameScratch = new List<string>(8);
        static readonly StringBuilder sb = new StringBuilder(64);

        int[] sets = new int[0];
        string labelOverride;

        Image background;
        Image[] border;
        TextMeshProUGUI label, count, names, door;
        RectTransform labelRect, countRect, namesRect, doorRect;

        bool namesDirty = true;
        BayDoor doorRef;
        bool hadDoor;
        int lastRemaining = int.MinValue;
        bool lastAnyMount;
        PB264DoorState lastDoor = (PB264DoorState)(-1);

        protected override string AppName => "WeaponStation[" + (sets.Length > 0 ? PB264UiKit.Int(sets[0]) : "?") + "]";

        internal void Configure(int[] sets, string labelOverride)
        {
            this.sets = sets ?? new int[0];
            this.labelOverride = labelOverride;
        }

        protected override void Build()
        {
            background = PB264UiKit.Image(root, "Background", PB264UiKit.WithAlpha(PB264UiKit.AllClear, PB264Config.HudUi.BoxBackgroundAlpha));
            border = PB264UiKit.Border(root, "Border");
            label = kit.Text(root, "Label", TextAlignmentOptions.Left);
            count = kit.Text(root, "Count", TextAlignmentOptions.Right);
            names = kit.Text(root, "Stores", TextAlignmentOptions.Left);
            door = kit.Text(root, "Door", TextAlignmentOptions.Left);
            labelRect = label.rectTransform; countRect = count.rectTransform; namesRect = names.rectTransform; doorRect = door.rectTransform;
            // rows from the top: label + count | stores | door
            PB264UiKit.Place(labelRect, 0f, 0.64f, 0.78f, 1f);
            PB264UiKit.Place(countRect, 0.70f, 0.64f, 1f, 1f);
            PB264UiKit.Place(namesRect, 0f, 0.32f, 1f, 0.64f);
            PB264UiKit.Place(doorRect, 0f, 0f, 1f, 0.32f);
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            float row = size.y / 3f;
            float pad = Mathf.Max(1f, Mathf.Min(size.x, size.y) * 0.06f);
            PB264UiKit.SetBorder(border, Mathf.Max(1f, Mathf.Min(size.x, size.y) * 0.025f));
            Inset(labelRect, pad); Inset(countRect, pad); Inset(namesRect, pad); Inset(doorRect, pad);
            PB264UiKit.SetRowFont(label, row);
            PB264UiKit.SetRowFont(count, row);
            PB264UiKit.SetRowFont(names, row * 0.9f);
            PB264UiKit.SetRowFont(door, row * 0.9f);
        }

        static void Inset(RectTransform rt, float pad)
        {
            rt.offsetMin = new Vector2(pad, 0f);
            rt.offsetMax = new Vector2(-pad, 0f);
        }

        protected override void OnLoadoutChanged()
        {
            namesDirty = true;
            lastRemaining = int.MinValue;
            var st = controller?.Stations;
            SetText(label, ResolveLabel(st));
            doorRef = PB264UiStores.FindDoor(st, sets);
            hadDoor = doorRef != null;
            lastDoor = (PB264DoorState)(-1);
            SetActive(door, hadDoor);
        }

        string ResolveLabel(PB264Stations st)
        {
            if (!string.IsNullOrEmpty(labelOverride)) return labelOverride;
            if (sets.Length == 0) return string.Empty;
            int s = sets[0];
            var set = st?.GetSet(s);
            string n = set != null && !string.IsNullOrEmpty(set.name) ? set.name
                : (s >= 0 && s < PB264Names.SetNames.Length ? PB264Names.SetNames[s] : "SET " + PB264UiKit.Int(s));
            return n.ToUpperInvariant();
        }

        protected override void UpdateView()
        {
            var st = controller?.Stations;
            if (st == null)
            {
                Paint(PB264UiState.Invalid);
                SetText(count, PB264Config.HudUi.EmptySetText);
                return;
            }
            if (namesDirty) RebuildNames(st);

            bool anyMount = false;
            int remaining = 0;
            bool next = false;
            var selected = PB264UiStores.Selected(aircraft);
            var nextWeapon = PB264UiStores.NextWeapon(selected);
            for (int i = 0; i < sets.Length; i++)
            {
                int s = sets[i];
                if (st.GetLoadedMount(s) != null) anyMount = true;
                st.GetWeapons(s, weaponScratch, -1, true);
                PB264UiStores.Count(weaponScratch, out int rem, out _);
                remaining += rem;
                if (selected != null && !next)
                {
                    if (nextWeapon != null) next = weaponScratch.Contains(nextWeapon);
                    else if (!PB264UiStores.HasNextWeaponIndex)
                    {
                        // no weaponIndex access: highlight the whole selected station (PB-264 carries no cargo station)
                        st.GetStations(s, stationScratch); next = stationScratch.Contains(selected);
                    }
                }
            }
            weaponScratch.Clear();
            stationScratch.Clear();

            var state = !anyMount && remaining == 0 ? PB264UiState.Invalid
                : remaining <= 0 ? PB264UiState.Empty
                : next ? PB264UiState.Selected : PB264UiState.Loaded;
            if (remaining != lastRemaining || anyMount != lastAnyMount)
            {
                lastRemaining = remaining;
                lastAnyMount = anyMount;
                SetText(count, anyMount || remaining > 0 ? PB264UiKit.Int(remaining) : PB264Config.HudUi.EmptySetText);
            }
            Paint(state);

            var d = PB264UiStores.ReadDoor(doorRef, hadDoor);
            if (d != lastDoor)
            {
                lastDoor = d;
                SetText(door, PB264UiStores.DoorText(d));
            }
            if (hadDoor) door.color = PB264UiStores.DoorColor(d);
        }

        void Paint(PB264UiState state)
        {
            Color c = PB264UiKit.StateColor(state);
            label.color = c;
            count.color = c;
            names.color = c;
            PB264UiKit.SetColor(border, c);
            background.color = PB264UiKit.WithAlpha(c, PB264Config.HudUi.BoxBackgroundAlpha);
        }

        /// <summary>Distinct store short names on the group's sets (fired items included so an emptied set keeps its name),
        /// else the loaded mount name. Runs on loadout change only.</summary>
        void RebuildNames(PB264Stations st)
        {
            namesDirty = false;
            nameScratch.Clear();
            for (int i = 0; i < sets.Length; i++)
            {
                st.GetWeapons(sets[i], weaponScratch, -1, true);
                for (int k = 0; k < weaponScratch.Count; k++)
                {
                    var info = weaponScratch[k] != null ? weaponScratch[k].info : null;
                    if (info == null || info.hideInDisplay) continue;
                    string n = !string.IsNullOrEmpty(info.shortName) ? info.shortName : info.weaponName;
                    if (!string.IsNullOrEmpty(n) && !nameScratch.Contains(n)) nameScratch.Add(n);
                }
                if (weaponScratch.Count == 0)
                {
                    var mount = st.GetLoadedMount(sets[i]);
                    if (mount != null && !string.IsNullOrEmpty(mount.mountName) && !nameScratch.Contains(mount.mountName)) nameScratch.Add(mount.mountName);
                }
            }
            weaponScratch.Clear();
            sb.Length = 0;
            for (int i = 0; i < nameScratch.Count; i++)
            {
                if (i > 0) sb.Append(PB264Config.HudUi.NamesSeparator);
                sb.Append(nameScratch[i]);
            }
            nameScratch.Clear();
            SetText(names, sb.Length > 0 ? sb.ToString() : PB264Config.HudUi.EmptySetText);
        }
    }
}
