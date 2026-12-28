// PALA36CountermeasureStatusApp (MFD): flare count and jammer charge.
//
// Function (design.json runtime.components."HUD/MFD apps"."PALA36CountermeasureStatusApp", mc260-code.md 2.3): flares show
// "FLARE" and the remaining count (Alert at 0); the jammer shows its name and the PowerSupply charge % (Alert below 50%).
// Both rows are shown at once and the active countermeasure is marked. Colours from ThemeManager AllClear / Alert.
//
// B7 (MC-260 app hid itself for good when no countermeasure existed at Initialize): this app never hides itself. It
// re-scans on every loadout change / rearm (PALA36AircraftController.LoadoutChanged) and whenever a cached countermeasure has
// been destroyed, and shows "NO CM" while there is none.
//
// Native API (rt-work/il, all public): Countermeasure.{displayName, chargeable, ammo, aircraft}; FlareEjector (ammo is
// decremented on every peer as flares eject, as the native CombatHUD readout uses it); RadarJammer draws from
// Aircraft.GetPowerSupply(), PowerSupply.GetCharge() is 0..1; CountermeasureManager.activeIndex / GetActiveCountermeasure().
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace PALA36Runtime
{
    public sealed class PALA36CountermeasureStatusApp : PALA36HudApp
    {
        static readonly List<Countermeasure> cmScratch = new List<Countermeasure>(8);

        readonly List<FlareEjector> flares = new List<FlareEjector>(4);
        readonly List<Countermeasure> others = new List<Countermeasure>(4);
        string flareName = PALA36Config.HudUi.FlareText, otherName = PALA36Config.HudUi.JammerText;
        bool otherChargeable;
        bool scanDirty = true;
        bool activeLookupBroken;

        RectTransform flareRow, otherRow;
        TextMeshProUGUI flareMark, flareLabel, flareValue, otherMark, otherLabel, otherValue, noneText;
        int lastFlare = int.MinValue, lastOther = int.MinValue;

        protected override string AppName => "CountermeasureStatus";

        protected override void Build()
        {
            flareRow = PALA36UiKit.NewRect("FlareRow", root);
            PALA36UiKit.Place(flareRow, 0f, 0.5f, 1f, 1f);
            otherRow = PALA36UiKit.NewRect("JammerRow", root);
            PALA36UiKit.Place(otherRow, 0f, 0f, 1f, 0.5f);
            BuildRow(flareRow, out flareMark, out flareLabel, out flareValue);
            BuildRow(otherRow, out otherMark, out otherLabel, out otherValue);
            noneText = kit.Text(root, "None", TextAlignmentOptions.Center);
            SetText(noneText, PALA36Config.HudUi.NoCountermeasureText);
        }

        void BuildRow(RectTransform row, out TextMeshProUGUI mark, out TextMeshProUGUI label, out TextMeshProUGUI value)
        {
            mark = kit.Text(row, "Active", TextAlignmentOptions.Left);
            PALA36UiKit.Place(mark.rectTransform, 0f, 0f, 0.08f, 1f);
            SetText(mark, PALA36Config.HudUi.ActiveMarkerText);
            label = kit.Text(row, "Name", TextAlignmentOptions.Left);
            PALA36UiKit.Place(label.rectTransform, 0.08f, 0f, 0.66f, 1f);
            value = kit.Text(row, "Value", TextAlignmentOptions.Right);
            PALA36UiKit.Place(value.rectTransform, 0.66f, 0f, 1f, 1f);
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            float row = size.y * 0.5f;
            PALA36UiKit.SetRowFont(flareMark, row); PALA36UiKit.SetRowFont(flareLabel, row); PALA36UiKit.SetRowFont(flareValue, row);
            PALA36UiKit.SetRowFont(otherMark, row); PALA36UiKit.SetRowFont(otherLabel, row); PALA36UiKit.SetRowFont(otherValue, row);
            PALA36UiKit.SetRowFont(noneText, row);
        }

        protected override void OnLoadoutChanged()
        {
            scanDirty = true;
            lastFlare = lastOther = int.MinValue;
        }

        void Scan()
        {
            scanDirty = false;
            flares.Clear();
            others.Clear();
            if (aircraft == null) return;
            if (aircraft.partLookup != null)
            {
                foreach (var part in aircraft.partLookup)
                {
                    if (part == null) continue;
                    cmScratch.Clear();
                    part.GetComponentsInChildren(true, cmScratch);   // weapon-mount pods hang under hardpoints of the parts
                    Collect();
                }
            }
            cmScratch.Clear();
            aircraft.GetComponents(cmScratch);
            Collect();
            cmScratch.Clear();

            flareName = flares.Count > 0 && !string.IsNullOrEmpty(flares[0].displayName) ? flares[0].displayName.ToUpperInvariant() : PALA36Config.HudUi.FlareText;
            otherName = others.Count > 0 && !string.IsNullOrEmpty(others[0].displayName) ? others[0].displayName.ToUpperInvariant() : PALA36Config.HudUi.JammerText;
            otherChargeable = false;
            for (int i = 0; i < others.Count; i++) if (others[i].chargeable || others[i] is RadarJammer) otherChargeable = true;
            SetText(flareLabel, flareName);
            SetText(otherLabel, otherName);
            lastFlare = lastOther = int.MinValue;
        }

        void Collect()
        {
            for (int i = 0; i < cmScratch.Count; i++)
            {
                var c = cmScratch[i];
                if (c == null || (c.aircraft != null && c.aircraft != aircraft)) continue;
                if (c is FlareEjector f) { if (!flares.Contains(f)) flares.Add(f); }
                else if (!others.Contains(c)) others.Add(c);
            }
        }

        protected override void UpdateView()
        {
            if (!scanDirty)
            {
                for (int i = 0; i < flares.Count && !scanDirty; i++) if (flares[i] == null) scanDirty = true;
                for (int i = 0; i < others.Count && !scanDirty; i++) if (others[i] == null) scanDirty = true;
            }
            if (scanDirty) Scan();

            bool hasFlares = flares.Count > 0, hasOther = others.Count > 0;
            SetActive(flareRow, hasFlares);
            SetActive(otherRow, hasOther);
            SetActive(noneText, !hasFlares && !hasOther);
            noneText.color = PALA36UiKit.StateColor(PALA36UiState.Invalid);

            var active = ActiveCountermeasure();
            if (hasFlares)
            {
                int ammo = 0;
                for (int i = 0; i < flares.Count; i++) ammo += Mathf.Max(0, flares[i].ammo);
                if (ammo != lastFlare) { lastFlare = ammo; SetText(flareValue, PALA36UiKit.Int(ammo)); }
                Color c = ammo > 0 ? PALA36UiKit.AllClear : PALA36UiKit.Alert;
                flareLabel.color = c; flareValue.color = c; flareMark.color = c;
                SetActive(flareMark, active is FlareEjector);
            }
            if (hasOther)
            {
                Color c;
                if (otherChargeable)
                {
                    var ps = aircraft.GetPowerSupply();
                    float charge = ps != null ? Mathf.Clamp01(ps.GetCharge()) : 0f;
                    int pct = Mathf.RoundToInt(charge * 100f);
                    if (pct != lastOther) { lastOther = pct; SetText(otherValue, PALA36UiKit.Percent(pct)); }
                    c = charge < PALA36Config.HudUi.JammerChargeAlert ? PALA36UiKit.Alert : PALA36UiKit.AllClear;
                }
                else
                {
                    int ammo = 0;
                    for (int i = 0; i < others.Count; i++) ammo += Mathf.Max(0, others[i].ammo);
                    if (ammo != lastOther) { lastOther = ammo; SetText(otherValue, PALA36UiKit.Int(ammo)); }
                    c = ammo > 0 ? PALA36UiKit.AllClear : PALA36UiKit.Alert;
                }
                otherLabel.color = c; otherValue.color = c; otherMark.color = c;
                SetActive(otherMark, active != null && !(active is FlareEjector));
            }
        }

        /// <summary>The countermeasure the pilot has selected, or null. CountermeasureManager.GetActiveCountermeasure indexes
        /// its private list with activeIndex unchecked (255 after an AI threat choice), so it is guarded.</summary>
        Countermeasure ActiveCountermeasure()
        {
            if (activeLookupBroken || aircraft == null) return null;
            var mgr = aircraft.countermeasureManager;
            if (mgr == null || mgr.activeIndex == byte.MaxValue) return null;
            try { return mgr.GetActiveCountermeasure(); }
            catch (Exception e)
            {
                activeLookupBroken = true;
                PALA36Log.WarnOnce("ui:cm-active", "active countermeasure not readable; the MFD stops marking it: " + e.Message);
                return null;
            }
        }
    }
}
