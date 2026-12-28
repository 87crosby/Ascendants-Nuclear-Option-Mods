// PB264LaserDefenceApp (MFD, DSO page): cosmetic, read-only status of the two point-defence laser heads (round r2, lane L; r9 P4-4).
//
// Per head (dorsal = set 3, ventral = set 4; PB264Names.LaserSets) one row:  <HEAD>  <STATE>  PWR nn%
// The state is PB264LaserHeadLogic.Decide (pure, unit-tested; rules and native evidence in its file header), first match of:
//   NOT FITTED  the set is empty (no Armory head loaded; L10 presets restore them through the Armory)
//   DAMAGED     out of action by native damage only: the head's weapon is no longer attached (Weapon.IsAttached), the Turret is gone
//               (DestroyTurret), its native disabled flag is set (Turret.cs:561-574 after the PB264 host binder registered the host),
//               or the bound host part is detached. r9 (P4-4): NOT Turret.isActiveAndEnabled: the native FixedUpdate switches an intact
//               idle auto turret off every step (Turret.cs:833-836), which read the unselected head as DAMAGED in pass 4 run 11.
//   BAY SAFE    [r4 L27] the bay interlock holds the ventral head while a bomb-bay leaf is open (PB264LaserInterlock.IsHolding)
//   FIRING      the head's WeaponStation fired within PB264Config.HudUi.LaserFiringHold (Laser.Fire writes LastFiredTime, Laser.cs:220)
//   HOLD        [r9] not selected and the native hold fire is on (CombatHUD.turretAutoControl false: no auto fire, Turret.cs:851)
//   CHARGING    the aircraft PowerSupply cannot give the full beam: GetPowerAvailable() < LaserReadyPowerFraction
//   READY       selected: the head is under pilot control (native Turret.manual, WeaponStation.SetStationActive)
//   AUTO        [r9] not selected: the native datalink auto-defence (engage at will); the turret wakes when it gets a target
// plus one supply row: PWR = PowerSupply.GetPowerAvailable() (the beam fraction a head would get, PowerSupply.cs:115-118), Alert below
// the AAM1 no-damage fraction, and CHG = PowerSupply.GetCharge() (PowerSupply.cs:105-108).
// Reads only; writes only its own UI. No target choice, aim, fire, cone, power or weapon value anywhere (weapon-behaviour boundary, L2).
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PB264Runtime
{
    public sealed class PB264LaserDefenceApp : PB264HudApp
    {
        static readonly List<Weapon> weaponScratch = new List<Weapon>(2);
        static readonly List<WeaponStation> stationScratch = new List<WeaponStation>(2);

        sealed class Row
        {
            public int set;
            public TextMeshProUGUI head, state;
            public RectTransform headRect, stateRect;
            public PB264LaserHeadState last = (PB264LaserHeadState)(-1);
        }

        TextMeshProUGUI title, power, charge;
        RectTransform titleRect, powerRect, chargeRect;
        Image background;
        Image[] border;
        Row[] rows = new Row[0];
        int lastPowerPct = -1, lastChargePct = -1;

        protected override string AppName => "LaserDefence";
        protected override float Interval => PB264Config.HudUi.LaserRefreshInterval;

        protected override void Build()
        {
            background = PB264UiKit.Image(root, "Background", PB264UiKit.WithAlpha(PB264UiKit.AllClear, PB264Config.HudUi.BoxBackgroundAlpha));
            border = PB264UiKit.Border(root, "Border");
            title = kit.Text(root, "Title", TextAlignmentOptions.Left);
            titleRect = title.rectTransform;
            SetText(title, PB264Config.HudUi.LaserTitle);
            var sets = PB264Names.LaserSets;
            int n = sets.Length;
            float rowH = 1f / (n + 2);                     // title, one row per head, the supply row
            PB264UiKit.Place(titleRect, 0f, 1f - rowH, 1f, 1f);
            rows = new Row[n];
            for (int i = 0; i < n; i++)
            {
                var r = new Row { set = sets[i] };
                float yMax = 1f - rowH * (i + 1), yMin = yMax - rowH;
                r.head = kit.Text(root, "Head" + i, TextAlignmentOptions.Left);
                r.state = kit.Text(root, "State" + i, TextAlignmentOptions.Right);
                r.headRect = r.head.rectTransform; r.stateRect = r.state.rectTransform;
                PB264UiKit.Place(r.headRect, 0f, yMin, 0.45f, yMax);
                PB264UiKit.Place(r.stateRect, 0.40f, yMin, 1f, yMax);
                SetText(r.head, i < PB264Config.HudUi.LaserHeadLabels.Length ? PB264Config.HudUi.LaserHeadLabels[i] : "HEAD " + PB264UiKit.Int(i + 1));
                rows[i] = r;
            }
            power = kit.Text(root, "Power", TextAlignmentOptions.Left);
            charge = kit.Text(root, "Charge", TextAlignmentOptions.Right);
            powerRect = power.rectTransform; chargeRect = charge.rectTransform;
            PB264UiKit.Place(powerRect, 0f, 0f, 0.5f, rowH);
            PB264UiKit.Place(chargeRect, 0.5f, 0f, 1f, rowH);
        }

        protected override void Layout(Vector2 size, float hudFont)
        {
            float row = size.y / (rows.Length + 2);
            float pad = Mathf.Max(1f, Mathf.Min(size.x, size.y) * 0.04f);
            PB264UiKit.SetBorder(border, Mathf.Max(1f, Mathf.Min(size.x, size.y) * 0.015f));
            Inset(titleRect, pad); Inset(powerRect, pad); Inset(chargeRect, pad);
            PB264UiKit.SetRowFont(title, row);
            PB264UiKit.SetRowFont(power, row * 0.9f);
            PB264UiKit.SetRowFont(charge, row * 0.9f);
            for (int i = 0; i < rows.Length; i++)
            {
                Inset(rows[i].headRect, pad); Inset(rows[i].stateRect, pad);
                PB264UiKit.SetRowFont(rows[i].head, row * 0.9f);
                PB264UiKit.SetRowFont(rows[i].state, row * 0.9f);
            }
        }

        static void Inset(RectTransform rt, float pad)
        {
            rt.offsetMin = new Vector2(pad, 0f);
            rt.offsetMax = new Vector2(-pad, 0f);
        }

        protected override void OnLoadoutChanged()
        {
            for (int i = 0; i < rows.Length; i++) rows[i].last = (PB264LaserHeadState)(-1);
        }

        protected override void UpdateView()
        {
            var st = controller?.Stations;
            var supply = aircraft != null ? aircraft.GetPowerSupply() : null;
            float available = supply != null ? supply.GetPowerAvailable() : 0f;
            float chg = supply != null ? supply.GetCharge() : 0f;
            int fitted = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                var r = rows[i];
                var s = Read(st, aircraft, r.set, available, out bool isFitted);
                if (isFitted) fitted++;
                if (s != r.last)
                {
                    r.last = s;
                    SetText(r.state, Text(s));
                    Color c = StateColor(s);
                    r.state.color = c;
                    r.head.color = s == PB264LaserHeadState.NotFitted ? PB264UiKit.WithAlpha(PB264UiKit.AllClear, PB264Config.HudUi.InvalidAlpha) : PB264UiKit.AllClear;
                }
            }
            int pp = Mathf.RoundToInt(Mathf.Clamp01(available) * 100f), cp = Mathf.RoundToInt(Mathf.Clamp01(chg) * 100f);
            if (pp != lastPowerPct) { lastPowerPct = pp; SetText(power, PB264Config.HudUi.LaserPowerText + " " + PB264UiKit.Percent(pp)); }
            if (cp != lastChargePct) { lastChargePct = cp; SetText(charge, PB264Config.HudUi.LaserChargeText + " " + PB264UiKit.Percent(cp)); }
            power.color = supply == null || available < PB264Config.HudUi.LaserNoDamagePowerFraction ? PB264UiKit.Alert
                : available < PB264Config.HudUi.LaserReadyPowerFraction ? PB264UiKit.Warning : PB264UiKit.AllClear;
            charge.color = PB264UiKit.AllClear;
            Color frame = fitted > 0 ? PB264UiKit.AllClear : PB264UiKit.WithAlpha(PB264UiKit.AllClear, PB264Config.HudUi.InvalidAlpha);
            title.color = frame;
            PB264UiKit.SetColor(border, frame);
            background.color = PB264UiKit.WithAlpha(frame, PB264Config.HudUi.BoxBackgroundAlpha);
        }

        /// <summary>State of the head on <paramref name="set"/> from native state only (see the file header).</summary>
        internal static PB264LaserHeadState Read(PB264Stations st, Aircraft aircraft, int set, float powerAvailable, out bool fitted)
        {
            fitted = false;
            if (st == null || st.GetLoadedMount(set) == null) return PB264LaserHeadState.NotFitted;
            fitted = true;
            st.GetWeapons(set, weaponScratch, -1, true);
            var weapon = weaponScratch.Count > 0 ? weaponScratch[0] : null;
            weaponScratch.Clear();
            bool attached = weapon != null && weapon.IsAttached();
            var turret = weapon != null ? weapon.GetComponentInParent<Turret>() : null;
            bool alive = turret != null, disabled = PB264LaserHeads.NativeDisabled(turret), detached = PB264LaserHeads.HostDetached(turret);
            if (!attached || PB264LaserHeadLogic.OutOfAction(alive, disabled, detached))
                return PB264LaserHeadLogic.Decide(true, attached, alive, disabled, detached, false, false, false, false, true);
            st.GetStations(set, stationScratch);
            var station = stationScratch.Count > 0 ? stationScratch[0] : null;
            stationScratch.Clear();
            float now = Time.timeSinceLevelLoad;              // the clock Laser.Fire writes LastFiredTime with (Laser.cs:220)
            bool fired = station != null && station.LastFiredTime > 0f && now - station.LastFiredTime <= PB264Config.HudUi.LaserFiringHold;
            return PB264LaserHeadLogic.Decide(true, true, true, false, false,
                PB264LaserInterlock.IsHolding(turret),         // r4 L27: ventral head held while a bay leaf is open
                fired,
                PB264LaserHeads.PilotControl(turret, aircraft, station),
                PB264LaserHeads.HoldFire(aircraft),
                powerAvailable >= PB264Config.HudUi.LaserReadyPowerFraction);
        }

        static string Text(PB264LaserHeadState s)
        {
            switch (s)
            {
                case PB264LaserHeadState.Damaged: return PB264Config.HudUi.LaserDamagedText;
                case PB264LaserHeadState.BaySafe: return PB264Config.HudUi.LaserBaySafeText;
                case PB264LaserHeadState.Firing: return PB264Config.HudUi.LaserFiringText;
                case PB264LaserHeadState.Hold: return PB264Config.HudUi.LaserHoldText;
                case PB264LaserHeadState.Charging: return PB264Config.HudUi.LaserChargingText;
                case PB264LaserHeadState.Ready: return PB264Config.HudUi.LaserReadyText;
                case PB264LaserHeadState.Auto: return PB264Config.HudUi.LaserAutoText;
                default: return PB264Config.HudUi.LaserNotFittedText;
            }
        }

        static Color StateColor(PB264LaserHeadState s)
        {
            switch (s)
            {
                case PB264LaserHeadState.Damaged: return PB264UiKit.Alert;
                case PB264LaserHeadState.BaySafe: return PB264UiKit.Warning;
                case PB264LaserHeadState.Firing: return PB264UiKit.Warning;
                case PB264LaserHeadState.Hold: return PB264UiKit.Warning;
                case PB264LaserHeadState.Charging: return PB264UiKit.Warning;
                case PB264LaserHeadState.Ready: return PB264UiKit.AllClear;
                case PB264LaserHeadState.Auto: return PB264UiKit.AllClear;
                default: return PB264UiKit.WithAlpha(PB264UiKit.AllClear, PB264Config.HudUi.InvalidAlpha);
            }
        }
    }
}
