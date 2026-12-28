// HC77WeaponStationApp (MFD): one stores box per hardpoint-set group.
//
// Function (design.json dc-1.7 functional.crew_cockpit.cockpit.tac_screen_apps.HC77 "HC77WeaponStationApp x (one per loadable set)";
// R4 runtime-B2: 11 boxes, HC77Config.HudUi.StationBoxSets; mc260-code.md 2.3): set label, the
// short names of the stores on the set(s), the remaining count, the bay door / ramp state, and a state colour
// (Loaded = AllClear, Selected = Warning, Empty = Alert, nothing mounted = dim) on border, texts and a 0.1-alpha background.
// "Selected" marks the box holding the store the selected station fires next (only one cargo box lights up although the
// three cargo sets share one native Cargo station).
//
// B4 (MC-260 front/rear cargo labels swapped): the label is read from the live HardpointSet.name of the very set the box
// counts, so a label can never belong to another set.
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HC77Runtime
{
    public sealed class HC77WeaponStationApp : HC77HudApp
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
        bool hadDoor, doorIsRamp;
        int lastRemaining = int.MinValue;
        bool lastAnyMount;
        HC77DoorState lastDoor = (HC77DoorState)(-1);

        protected override string AppName => "WeaponStation[" + (sets.Length > 0 ? HC77UiKit.Int(sets[0]) : "?") + "]";

        internal void Configure(int[] sets, string labelOverride)
        {
            this.sets = sets ?? new int[0];
            this.labelOverride = labelOverride;
        }

        protected override void Build()
        {
            background = HC77UiKit.Image(root, "Background", HC77UiKit.WithAlpha(HC77UiKit.AllClear, HC77Config.HudUi.BoxBackgroundAlpha));
            border = HC77UiKit.Border(root, "Border");
            label = kit.Text(root, "Label", TextAlignmentOptions.Left);
            count = kit.Text(root, "Count", TextAlignmentOptions.Right);
            names = kit.Text(root, "Stores", TextAlignmentOptions.Left);
            door = kit.Text(root, "Door", TextAlignmentOptions.Left);
            labelRect = label.rectTransform; countRect = count.rectTransform; namesRect = names.rectTransform; doorRect = door.rectTransform;
            // rows from the top: label + count | stores | door
            HC77UiKit.Place(labelRect, 0f, 0.64f, 0.78f, 1f);
            HC77UiKit.Place(countRect, 0.70f, 0.64f, 1f, 1f);
            HC77UiKit.Place(namesRect, 0f, 0.32f, 1f, 0.64f);
            HC77UiKit.Place(doorRect, 0f, 0f, 1f, 0.32f);
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            float row = size.y / 3f;
            float pad = Mathf.Max(1f, Mathf.Min(size.x, size.y) * 0.06f);
            HC77UiKit.SetBorder(border, Mathf.Max(1f, Mathf.Min(size.x, size.y) * 0.025f));
            Inset(labelRect, pad); Inset(countRect, pad); Inset(namesRect, pad); Inset(doorRect, pad);
            HC77UiKit.SetRowFont(label, row);
            HC77UiKit.SetRowFont(count, row);
            HC77UiKit.SetRowFont(names, row * 0.9f);
            HC77UiKit.SetRowFont(door, row * 0.9f);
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
            doorRef = HC77UiStores.FindDoor(st, sets);
            hadDoor = doorRef != null;
            doorIsRamp = doorRef is CargoRamp;
            lastDoor = (HC77DoorState)(-1);
            SetActive(door, hadDoor);
        }

        string ResolveLabel(HC77Stations st)
        {
            if (!string.IsNullOrEmpty(labelOverride)) return labelOverride;
            if (sets.Length == 0) return string.Empty;
            int s = sets[0];
            var set = st?.GetSet(s);
            string n = set != null && !string.IsNullOrEmpty(set.name) ? set.name
                : (s >= 0 && s < HC77Names.SetNames.Length ? HC77Names.SetNames[s] : "SET " + HC77UiKit.Int(s));
            return n.ToUpperInvariant();
        }

        protected override void UpdateView()
        {
            var st = controller?.Stations;
            if (st == null)
            {
                Paint(HC77UiState.Invalid);
                SetText(count, HC77Config.HudUi.EmptySetText);
                return;
            }
            if (namesDirty) RebuildNames(st);

            bool anyMount = false;
            int remaining = 0;
            bool next = false;
            var selected = HC77UiStores.Selected(aircraft);
            var nextWeapon = HC77UiStores.NextWeapon(selected);
            for (int i = 0; i < sets.Length; i++)
            {
                int s = sets[i];
                if (st.GetLoadedMount(s) != null) anyMount = true;
                st.GetWeapons(s, weaponScratch, -1, true);
                HC77UiStores.Count(weaponScratch, out int rem, out _);
                remaining += rem;
                if (selected != null && !next)
                {
                    if (nextWeapon != null) next = weaponScratch.Contains(nextWeapon);
                    else if (!HC77UiStores.HasNextWeaponIndex)
                    {
                        // no weaponIndex access: highlight the whole selected station (cargo: the set it releases next)
                        if (selected.Cargo) next = st.NextCargoSet == s;
                        else { st.GetStations(s, stationScratch); next = stationScratch.Contains(selected); }
                    }
                }
            }
            weaponScratch.Clear();
            stationScratch.Clear();

            var state = !anyMount && remaining == 0 ? HC77UiState.Invalid
                : remaining <= 0 ? HC77UiState.Empty
                : next ? HC77UiState.Selected : HC77UiState.Loaded;
            if (remaining != lastRemaining || anyMount != lastAnyMount)
            {
                lastRemaining = remaining;
                lastAnyMount = anyMount;
                SetText(count, anyMount || remaining > 0 ? HC77UiKit.Int(remaining) : HC77Config.HudUi.EmptySetText);
            }
            Paint(state);

            var d = HC77UiStores.ReadDoor(doorRef, hadDoor, doorIsRamp);
            if (d != lastDoor)
            {
                lastDoor = d;
                SetText(door, HC77UiStores.DoorText(d, doorIsRamp));
            }
            if (hadDoor) door.color = HC77UiStores.DoorColor(d);
        }

        void Paint(HC77UiState state)
        {
            Color c = HC77UiKit.StateColor(state);
            label.color = c;
            count.color = c;
            names.color = c;
            HC77UiKit.SetColor(border, c);
            background.color = HC77UiKit.WithAlpha(c, HC77Config.HudUi.BoxBackgroundAlpha);
        }

        /// <summary>Distinct store short names on the group's sets (fired items included so an emptied set keeps its name),
        /// else the loaded mount name. Runs on loadout change only.</summary>
        void RebuildNames(HC77Stations st)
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
                if (i > 0) sb.Append(HC77Config.HudUi.NamesSeparator);
                sb.Append(nameScratch[i]);
            }
            nameScratch.Clear();
            SetText(names, sb.Length > 0 ? sb.ToString() : HC77Config.HudUi.EmptySetText);
        }
    }
}
