// PB264HudApp: base class of every PB-264 HUD/MFD app. A real native HUDApp subclass, so the native HUDAppManager /
// MFDAppManager drive it exactly like their serialized apps (rt-work/il/HUDAppManager.cs, MFDAppManager.cs):
//   Start:            apps[i].Initialize(aircraft); apps[i].RefreshSettings();   (aircraft = CombatHUD.i.aircraft)
//   Update:           apps[i].Refresh() every frame
//   OnApplyOptions:   apps[i].RefreshSettings()
// PB264UiInstaller appends the instances to the manager's private apps array before its Start runs.
//
// Every entry point is wrapped: an exception disables this app only (its GameObject is hidden, the manager keeps calling it
// and it returns at once), logs once, and never reaches the native loop, so native apps keep working.
// Refresh is throttled to PB264Config.HudUi.{Hud,Mfd}RefreshInterval; the work per tick is bounded and allocation-free once
// the strings it shows have been seen (number strings are cached).
using System;
using NuclearOption.UIStyleSystem;
using UnityEngine;

namespace PB264Runtime
{
    public abstract class PB264HudApp : HUDApp
    {
        protected Aircraft aircraft;
        protected PB264AircraftController controller;
        internal PB264UiKit kit;
        protected RectTransform root;
        protected bool isMfd;

        bool built, failed, controllerSubscribed, themeSubscribed;
        float nextRefresh, phase;
        Vector2 lastSize = new Vector2(-1f, -1f);
        int lastFontSize = -1;

        // HUD fallback placement in "em" (multiples of the HUD text size) when no named anchor hosts the app
        bool emPlacement;
        Vector2 emOffset, emSize;

        protected abstract string AppName { get; }
        /// <summary>Create the graphics (called once from Initialize).</summary>
        protected abstract void Build();
        /// <summary>Size-dependent layout: fonts, borders, grid cells. <paramref name="hudFont"/> is the HUD text size (0 on MFD).</summary>
        protected abstract void Layout(Vector2 size, float hudFont);
        /// <summary>Throttled state refresh.</summary>
        protected abstract void UpdateView();
        /// <summary>Weapons loaded / rearmed (PB264AircraftController.LoadoutChanged) and once after Build.</summary>
        protected virtual void OnLoadoutChanged() { }

        protected virtual float Interval => isMfd ? PB264Config.HudUi.MfdRefreshInterval : PB264Config.HudUi.HudRefreshInterval;
        protected float HudFont => fontSize * PB264Config.HudUi.HudFontScale;

        /// <summary>Installer hook, before the manager's Start: kit, host type and refresh phase (0..1 of the period, so the
        /// apps of one manager do not all refresh in the same frame).</summary>
        internal void Setup(PB264UiKit kit, bool mfd, float phase)
        {
            this.kit = kit;
            isMfd = mfd;
            this.phase = Mathf.Repeat(phase, 1f);
            type = mfd ? AppType.MFD : AppType.HUD;
            root = (RectTransform)transform;
        }

        /// <summary>HUD fallback: centre-anchored at <paramref name="offsetEm"/> with <paramref name="sizeEm"/>, scaled by the HUD text size.</summary>
        internal void PlaceEm(Vector2 offsetEm, Vector2 sizeEm)
        {
            emPlacement = true;
            emOffset = offsetEm;
            emSize = sizeEm;
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
        }

        public override void Initialize(Aircraft aircraft)
        {
            try
            {
                this.aircraft = aircraft;
                if (root == null) root = (RectTransform)transform;
                if (kit == null) throw new InvalidOperationException("app was not set up by PB264UiInstaller");
                Build();
                built = true;
                TrySubscribeController();           // runs OnLoadoutChanged once when the controller exists
                ThemeManager.ThemeGroupChanged.AddListener(this, HandleThemeChanged);
                themeSubscribed = true;
                if (!controllerSubscribed) OnLoadoutChanged();
                nextRefresh = Time.time + phase * Interval;
            }
            catch (Exception e) { Fail(e); }
        }

        public override void RefreshSettings()
        {
            try
            {
                base.RefreshSettings();
                if (built && !failed) ApplyLayout();
            }
            catch (Exception e) { Fail(e); }
        }

        public override void Refresh()
        {
            if (!built || failed) return;
            float t = Time.time;
            if (t < nextRefresh) return;
            nextRefresh = t + Interval;
            try
            {
                if (!controllerSubscribed) TrySubscribeController();
                if (fontSize != lastFontSize || (!emPlacement && root.rect.size != lastSize)) ApplyLayout();
                UpdateView();
            }
            catch (Exception e) { Fail(e); }
        }

        void ApplyLayout()
        {
            lastFontSize = fontSize;
            Vector2 size;
            if (emPlacement)
            {
                float em = Mathf.Max(1f, fontSize);
                root.sizeDelta = emSize * em;
                root.anchoredPosition = emOffset * em;
                size = root.sizeDelta;
            }
            else size = root.rect.size;
            if (size.x <= 0f || size.y <= 0f) return;   // host not laid out yet: retried on the next tick
            lastSize = size;
            Layout(size, isMfd ? 0f : HudFont);
        }

        void TrySubscribeController()
        {
            if (controllerSubscribed) return;
            controller = PB264AircraftController.Get(aircraft);
            if (controller == null) return;
            controller.LoadoutChanged += HandleLoadoutChanged;
            controllerSubscribed = true;
            try { OnLoadoutChanged(); } catch (Exception e) { Fail(e); }
        }

        void HandleLoadoutChanged(PB264AircraftController c)
        {
            if (!built || failed) return;
            try
            {
                OnLoadoutChanged();
                nextRefresh = 0f;   // show the new loadout on the next frame
            }
            catch (Exception e) { Fail(e); }
        }

        void HandleThemeChanged()
        {
            // Colours are re-read from ThemeManager on every tick; refresh at once so a theme switch shows without delay.
            nextRefresh = 0f;
            lastSize = new Vector2(-1f, -1f);
        }

        protected void Fail(Exception e)
        {
            if (failed) return;
            failed = true;
            PB264Log.WarnOnce("ui:fail:" + AppName + ":" + e.GetType().Name,
                $"cockpit app {AppName} disabled (native HUD/MFD apps unaffected): {e}");
            try { gameObject.SetActive(false); } catch { /* already torn down */ }
        }

        protected virtual void OnDestroy()
        {
            if (themeSubscribed) ThemeManager.ThemeGroupChanged.RemoveListener(this);
            themeSubscribed = false;
            if (controllerSubscribed && controller != null) controller.LoadoutChanged -= HandleLoadoutChanged;
            controllerSubscribed = false;
        }

        /// <summary>Show/hide a child without touching it when unchanged.</summary>
        protected static void SetActive(Component c, bool active)
        {
            if (c != null && c.gameObject.activeSelf != active) c.gameObject.SetActive(active);
        }

        protected static void SetText(TMPro.TextMeshProUGUI t, string s)
        {
            if (t != null && !ReferenceEquals(t.text, s) && t.text != s) t.text = s;
        }
    }
}
