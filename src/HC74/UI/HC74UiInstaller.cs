// HC74UiInstaller: creates the HC-74 HUD/MFD apps at runtime and registers them in the native app managers.
//
// Native facts (rt-work/il, verified):
//   * Aircraft.SetupLocalPlayerAndUI (local player only, not editor/encyclopedia) instantiates AircraftParameters.HUDExtras
//     under FlightHud.GetHUDCenter(); the HC-74 HUDExtras prefab carries a HUDAppManager (design.json crew_cockpit.cockpit.
//     HUDExtras "own HUDAppManager prefab (apps array initialised in Start)").
//   * Cockpit.Cockpit_OnAircraftInitialize (aircraft.onInitialize, only when CombatHUD.i.aircraft == this aircraft)
//     instantiates tacScreenUIPrefab under the Cockpit; the HC-74 tac screen carries an MFDAppManager
//     (design.json crew_cockpit.cockpit.tacScreen).
//   * HUDAppManager / MFDAppManager (SceneSingleton): private HUDApp[] apps (serialized); private void Start() reads
//     CombatHUD.i.aircraft, subscribes onDisableUnit / PlayerSettings.OnApplyOptions and calls Initialize + RefreshSettings
//     on every app; Update calls Refresh on every app each frame; the manager GameObject is destroyed when the unit is
//     disabled (our apps are its children and go with it).
// So: a Harmony prefix on each manager's private Start appends our app components to its apps array just before the native
// loop initialises them. They are then initialised, refreshed and re-styled by the native code exactly like serialized apps.
//
// Gate: CombatHUD.i.aircraft is an owned HC-74 (HC74Plugin.IsOwned) flown by the local player (GameManager.IsLocalAircraft).
// Any missing manager, canvas or field is a graceful no-op (logged once); an exception in the prefix never reaches the
// native Start.
using System;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.UIStyleSystem;
using UnityEngine;

namespace HC74Runtime
{
    internal static class HC74UiInstaller
    {
        static readonly AccessTools.FieldRef<HUDAppManager, HUDApp[]> HudApps = HC74Reflect.Field<HUDAppManager, HUDApp[]>("apps");
        static readonly AccessTools.FieldRef<MFDAppManager, HUDApp[]> MfdApps = HC74Reflect.Field<MFDAppManager, HUDApp[]>("apps");
        /// <summary>TacScreen.canvas (private serialized Canvas): the screen's own canvas, preferred over a search.</summary>
        static readonly AccessTools.FieldRef<TacScreen, Canvas> TacCanvas = HC74Reflect.Field<TacScreen, Canvas>("canvas");

        static ConfigEntry<bool> hudSwitch, mfdSwitch;

        internal static bool HudOn
        {
            get
            {
                if (hudSwitch == null) hudSwitch = HC74Plugin.BindSwitch("Cockpit", "HudApps", true,
                    "HC-74 HUD apps (high-lift gauge, reverser status, door status line) added to the HUDExtras HUDAppManager. Off = native HUD only.");
                return HC74Plugin.On(hudSwitch);
            }
        }

        internal static bool MfdOn
        {
            get
            {
                if (mfdSwitch == null) mfdSwitch = HC74Plugin.BindSwitch("Cockpit", "MfdApps", true,
                    "HC-74 tac-screen apps (stores box per loadable set, hardpoint diagram, countermeasures, high-lift gauge, door status) added to the MFDAppManager. Off = native tac screen only.");
                return HC74Plugin.On(mfdSwitch);
            }
        }

        static Aircraft LocalHC74()
        {
            var hud = SceneSingleton<CombatHUD>.i;
            var a = hud != null ? hud.aircraft : null;
            if (a == null || !HC74Plugin.IsOwned(a) || !GameManager.IsLocalAircraft(a)) return null;
            return a;
        }

        // ---- HUD (HUDExtras) ----------------------------------------------------------------------------------------
        internal static void InstallHud(HUDAppManager manager)
        {
            if (!HudOn || manager == null) return;
            var aircraft = LocalHC74();
            if (aircraft == null) return;
            if (HudApps == null) return;   // logged once by HC74Reflect
            var host = manager.transform;
            if (host.Find(HC74Names.UiHudRoot) != null) return;

            var flightHud = SceneSingleton<FlightHud>.i;
            var kit = HC74UiKit.Resolve(host, flightHud != null ? flightHud.transform : null, ThemeManager.ThemeContext.HUD);
            // the builder puts the cockpit_ui anchors on the root of HC74_HUDExtras (HC74StatusUiCockpit.BuildHudExtras), which
            // need not be the HUDAppManager's own object: search from the instantiated HUDExtras root
            var anchorRoot = HudExtrasRoot(host, flightHud);

            var root = HC74UiKit.NewRect(HC74Names.UiHudRoot, host);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = Vector2.zero;
            root.anchoredPosition = Vector2.zero;

            // design.json dc-1.7 crew_cockpit.cockpit.hud_apps.HC74: HC74HighLiftGauge, HC74ReverserStatusApp, HC74DoorStatusApp.
            // DS-16: named anchors (dc-1.8 cockpit app keys, HC74Names); the gauge also takes the dc-1.7 bundle's PoweredLiftGauge
            // anchor; an absent anchor keeps the fallback em layout.
            HC74HudApp reverser = null, flaps = null, doors = null;
            int added;
            try
            {
                flaps = Create<HC74HighLiftGaugeApp>("HC74HighLiftGauge", anchorRoot, root,
                    AnchorName(anchorRoot, HC74Names.HudAnchorHighLift, HC74Names.HudAnchorHighLiftLegacy), kit, false, 0.33f,
                    HC74Config.HudUi.HudFlapOffsetEm, HC74Config.HudUi.HudFlapSizeEm);
                reverser = Create<HC74ReverserStatusApp>("HC74ReverserStatusApp", anchorRoot, root, HC74Names.HudAnchorReverser, kit, false, 0f,
                    HC74Config.HudUi.HudReverserOffsetEm, HC74Config.HudUi.HudReverserSizeEm);
                doors = Create<HC74DoorStatusApp>("HC74DoorStatusApp", anchorRoot, root, HC74Names.HudAnchorDoorStatus, kit, false, 0.66f,
                    HC74Config.HudUi.HudDoorOffsetEm, HC74Config.HudUi.HudDoorSizeEm);
                added = Append(ref HudApps(manager), flaps, reverser, doors);
            }
            catch
            {
                // nothing half-built may stay on screen: the apps were not registered, so remove them and the root
                Discard(reverser); Discard(flaps); Discard(doors); Discard(root);
                throw;
            }
            HC74Log.Info($"cockpit HUD: {added} apps added to the HUDExtras HUDAppManager ({(kit.HasNativeTemplate ? "native text style" : "default font")}).");
        }

        // ---- MFD (tac screen) ---------------------------------------------------------------------------------------
        internal static void InstallMfd(MFDAppManager manager)
        {
            if (!MfdOn || manager == null) return;
            var aircraft = LocalHC74();
            if (aircraft == null) return;
            if (MfdApps == null) return;
            var tac = manager.GetComponentInParent<TacScreen>();
            if (tac == null) tac = manager.GetComponentInChildren<TacScreen>(true);
            Transform screenRoot = tac != null ? tac.transform : manager.transform;
            if (HC74UiKit.FindDeep(screenRoot, HC74Names.UiMfdRoot) != null) return;

            Canvas canvas = tac != null && TacCanvas != null ? TacCanvas(tac) : null;
            if (canvas == null) canvas = manager.GetComponentInChildren<Canvas>(true);
            if (canvas == null) canvas = manager.GetComponentInParent<Canvas>();
            if (canvas == null && tac != null) canvas = tac.GetComponentInChildren<Canvas>(true);
            if (canvas == null)
            {
                HC74Log.WarnOnce("ui:mfd-canvas", "HC-74 tac screen has no Canvas under its MFDAppManager; MFD apps not added.");
                return;
            }

            var kit = HC74UiKit.Resolve(screenRoot, null, ThemeManager.ThemeContext.TacScreen);
            var fallback = HC74UiKit.NewRect(HC74Names.UiMfdRoot, canvas.transform);
            HC74HudApp[] apps = null;
            int added;
            try
            {
                apps = BuildMfdApps(screenRoot, fallback, kit);
                added = Append(ref MfdApps(manager), apps);
            }
            catch
            {
                if (apps != null) for (int i = 0; i < apps.Length; i++) Discard(apps[i]);
                Discard(fallback);
                throw;
            }
            HC74Log.Info($"cockpit MFD: {added} apps added to the tac-screen MFDAppManager ({(kit.HasNativeTemplate ? "native text style" : "default font")}).");
        }

        static HC74HudApp[] BuildMfdApps(Transform screenRoot, RectTransform fallback, HC74UiKit kit)
        {
            // stores page: one box per set group, in a grid inside the stores anchor (or fallback rect)
            var storesHost = Host(screenRoot, HC74Names.MfdAnchorStores, fallback, HC74Config.HudUi.MfdStoresRect, "Stores");
            var groups = HC74Config.HudUi.StationBoxSets;
            int cols = Mathf.Max(1, HC74Config.HudUi.StationBoxColumns);
            int rows = Mathf.Max(1, Mathf.CeilToInt(groups.Length / (float)cols));
            const float gap = 0.015f;
            var apps = new HC74HudApp[groups.Length + 4];
            int n = 0;
            for (int i = 0; i < groups.Length; i++)
            {
                int col = i % cols, row = i / cols;
                var go = NewAppObject("HC74WeaponStationApp_" + i, storesHost);
                HC74UiKit.Place((RectTransform)go.transform,
                    col / (float)cols + gap, 1f - (row + 1) / (float)rows + gap, (col + 1) / (float)cols - gap, 1f - row / (float)rows - gap);
                var app = go.AddComponent<HC74WeaponStationApp>();
                string label = HC74Config.HudUi.StationBoxLabels != null && i < HC74Config.HudUi.StationBoxLabels.Length ? HC74Config.HudUi.StationBoxLabels[i] : null;
                app.Configure(groups[i], label);
                app.Setup(kit, true, i / (float)(groups.Length + 5));
                apps[n++] = app;
            }
            apps[n++] = CreateMfd<HC74HardpointDiagramApp>("HC74HardpointDiagramApp", screenRoot, fallback, HC74Names.MfdAnchorDiagram, HC74Config.HudUi.MfdDiagramRect, kit, 0.25f);
            apps[n++] = CreateMfd<HC74CountermeasureStatusApp>("HC74CountermeasureStatusApp", screenRoot, fallback, HC74Names.MfdAnchorCountermeasures, HC74Config.HudUi.MfdCountermeasureRect, kit, 0.5f);
            // design.json tac_screen_apps.HC74 also lists HC74HighLiftGauge and HC74DoorStatusApp: DS-16 named anchors (dc-1.8 keys;
            // the gauge also takes the dc-1.7 bundle's PoweredLiftGauge anchor), else the fallback rects
            apps[n++] = CreateMfd<HC74HighLiftGaugeApp>("HC74HighLiftGauge", screenRoot, fallback,
                AnchorName(screenRoot, HC74Names.MfdAnchorHighLift, HC74Names.MfdAnchorHighLiftLegacy), HC74Config.HudUi.MfdFlapRect, kit, 0.75f);
            apps[n++] = CreateMfd<HC74DoorStatusApp>("HC74DoorStatusApp", screenRoot, fallback, HC74Names.MfdAnchorDoorStatus, HC74Config.HudUi.MfdDoorRect, kit, 0.9f);
            return apps;
        }

        static void Discard(Component c)
        {
            if (c != null) UnityEngine.Object.Destroy(c.gameObject);
        }

        // ---- helpers ------------------------------------------------------------------------------------------------
        static GameObject NewAppObject(string name, RectTransform parent) => HC74UiKit.NewRect(name, parent).gameObject;

        /// <summary>The instantiated HUDExtras prefab root that holds <paramref name="manager"/>: native Aircraft.SetupLocalPlayerAndUI
        /// instantiates AircraftParameters.HUDExtras directly under FlightHud.GetHUDCenter(), so the root is the ancestor whose
        /// parent is the HUD centre. Falls back to the manager's own transform (no HUD centre, or the manager is not under it).</summary>
        static Transform HudExtrasRoot(Transform manager, FlightHud flightHud)
        {
            var centre = flightHud != null ? flightHud.GetHUDCenter() : null;
            if (centre == null) return manager;
            for (var t = manager; t != null; t = t.parent)
                if (t.parent == centre) return t;
            return manager;
        }

        /// <summary>DS-16: the primary anchor name, or the legacy alias when only the alias exists under the search root (the
        /// primary name is returned when neither exists, so the fallback log names the dc-1.8 key).</summary>
        static string AnchorName(Transform searchRoot, string primary, string legacy)
        {
            if (searchRoot == null || HC74UiKit.FindDeep(searchRoot, primary) != null) return primary;
            return legacy != null && HC74UiKit.FindDeep(searchRoot, legacy) != null ? legacy : primary;
        }

        /// <summary>The named bundle anchor if present (app stretched inside it), else a child of the fallback root at a normalised rect.</summary>
        static RectTransform Host(Transform searchRoot, string anchorName, RectTransform fallback, float[] fallbackRect, string fallbackName)
        {
            var anchor = anchorName != null ? HC74UiKit.FindDeep(searchRoot, anchorName) : null;
            if (anchor != null) return anchor;
            if (anchorName != null) HC74Log.InfoOnce("ui:anchor:" + anchorName, $"bundle has no '{anchorName}' anchor; using the fallback layout (HC74Config.HudUi).");
            var r = HC74UiKit.NewRect(fallbackName, fallback);
            HC74UiKit.Place(r, fallbackRect);
            return r;
        }

        static T CreateMfd<T>(string name, Transform searchRoot, RectTransform fallback, string anchorName, float[] rect, HC74UiKit kit, float phase)
            where T : HC74HudApp
        {
            var host = Host(searchRoot, anchorName, fallback, rect, name + "_Host");
            var app = NewAppObject(name, host).AddComponent<T>();
            app.Setup(kit, true, phase);
            return app;
        }

        static T Create<T>(string name, Transform searchRoot, RectTransform fallbackRoot, string anchorName, HC74UiKit kit, bool mfd, float phase,
            Vector2 offsetEm, Vector2 sizeEm) where T : HC74HudApp
        {
            var anchor = anchorName != null ? HC74UiKit.FindDeep(searchRoot, anchorName) : null;
            var app = NewAppObject(name, anchor != null ? anchor : fallbackRoot).AddComponent<T>();
            app.Setup(kit, mfd, phase);
            if (anchor == null)
            {
                if (anchorName != null) HC74Log.InfoOnce("ui:anchor:" + anchorName, $"bundle has no '{anchorName}' anchor; using the fallback HUD layout (HC74Config.HudUi).");
                app.PlaceEm(offsetEm, sizeEm);
            }
            return app;
        }

        /// <summary>Append the apps to the manager's serialized array (null entries skipped). Returns the number added.</summary>
        static int Append(ref HUDApp[] array, params HC74HudApp[] apps)
        {
            int add = 0;
            for (int i = 0; i < apps.Length; i++) if (apps[i] != null) add++;
            if (add == 0) return 0;
            var old = array ?? new HUDApp[0];
            var next = new HUDApp[old.Length + add];
            Array.Copy(old, next, old.Length);
            int k = old.Length;
            for (int i = 0; i < apps.Length; i++) if (apps[i] != null) next[k++] = apps[i];
            array = next;
            return add;
        }
    }

    /// <summary>HUDAppManager.Start (private void): HC-74 apps are appended before the native loop initialises the apps.</summary>
    [HarmonyPatch(typeof(HUDAppManager), "Start")]
    static class HC74Patch_HUDAppManagerStart
    {
        // Always applied (the switch is bound here and read in InstallHud), so HudApps can be turned on in game; it takes effect
        // the next time a HUDExtras manager starts (next spawn).
        static bool Prepare() { _ = HC74UiInstaller.HudOn; return true; }

        static void Prefix(HUDAppManager __instance)
        {
            try { HC74UiInstaller.InstallHud(__instance); }
            catch (Exception e) { HC74Log.WarnOnce("ui:hud-install", "HC-74 HUD apps not installed; the native HUD is unchanged: " + e); }
        }
    }

    /// <summary>MFDAppManager.Start (private void): HC-74 apps are appended before the native loop initialises the apps.</summary>
    [HarmonyPatch(typeof(MFDAppManager), "Start")]
    static class HC74Patch_MFDAppManagerStart
    {
        // Always applied (switch bound here, read in InstallMfd); takes effect the next time a tac screen starts (next spawn).
        static bool Prepare() { _ = HC74UiInstaller.MfdOn; return true; }

        static void Prefix(MFDAppManager __instance)
        {
            try { HC74UiInstaller.InstallMfd(__instance); }
            catch (Exception e) { HC74Log.WarnOnce("ui:mfd-install", "HC-74 MFD apps not installed; the native tac screen is unchanged: " + e); }
        }
    }
}
