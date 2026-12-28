// PALA36UiInstaller: creates the PALA-36 HUD/MFD apps at runtime and registers them in the native app managers.
//
// Native facts (rt-work/il, verified):
//   * Aircraft.SetupLocalPlayerAndUI (local player only, not editor/encyclopedia) instantiates AircraftParameters.HUDExtras
//     under FlightHud.GetHUDCenter(); the PALA-36 HUDExtras prefab carries a HUDAppManager (design.json crew_cockpit.cockpit.
//     HUDExtras "own HUDAppManager prefab (apps array initialised in Start)").
//   * Cockpit.Cockpit_OnAircraftInitialize (aircraft.onInitialize, only when CombatHUD.i.aircraft == this aircraft)
//     instantiates tacScreenUIPrefab under the Cockpit; the PALA-36 tac screen carries an MFDAppManager
//     (design.json crew_cockpit.cockpit.tacScreen).
//   * HUDAppManager / MFDAppManager (SceneSingleton): private HUDApp[] apps (serialized); private void Start() reads
//     CombatHUD.i.aircraft, subscribes onDisableUnit / PlayerSettings.OnApplyOptions and calls Initialize + RefreshSettings
//     on every app; Update calls Refresh on every app each frame; the manager GameObject is destroyed when the unit is
//     disabled (our apps are its children and go with it).
// So: a Harmony prefix on each manager's private Start appends our app components to its apps array just before the native
// loop initialises them. They are then initialised, refreshed and re-styled by the native code exactly like serialized apps.
//
// Gate: CombatHUD.i.aircraft is an owned PALA-36 (PALA36Plugin.IsOwned) flown by the local player (GameManager.IsLocalAircraft).
// Any missing manager, canvas or field is a graceful no-op (logged once); an exception in the prefix never reaches the
// native Start.
using System;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.UIStyleSystem;
using UnityEngine;

namespace PALA36Runtime
{
    internal static class PALA36UiInstaller
    {
        static readonly AccessTools.FieldRef<HUDAppManager, HUDApp[]> HudApps = PALA36Reflect.Field<HUDAppManager, HUDApp[]>("apps");
        static readonly AccessTools.FieldRef<MFDAppManager, HUDApp[]> MfdApps = PALA36Reflect.Field<MFDAppManager, HUDApp[]>("apps");
        /// <summary>TacScreen.canvas (private serialized Canvas): the screen's own canvas, preferred over a search.</summary>
        static readonly AccessTools.FieldRef<TacScreen, Canvas> TacCanvas = PALA36Reflect.Field<TacScreen, Canvas>("canvas");

        static ConfigEntry<bool> hudSwitch, mfdSwitch;

        internal static bool HudOn
        {
            get
            {
                if (hudSwitch == null) hudSwitch = PALA36Plugin.BindSwitch("Cockpit", "HudApps", true,
                    "MC-31 HUD apps (prop reverse status, powered-lift gauge) added to the HUDExtras HUDAppManager. Off = native HUD only.");
                return PALA36Plugin.On(hudSwitch);
            }
        }

        internal static bool MfdOn
        {
            get
            {
                if (mfdSwitch == null) mfdSwitch = PALA36Plugin.BindSwitch("Cockpit", "MfdApps", true,
                    "MC-31 tac-screen apps (stores boxes, hardpoint diagram, countermeasures, powered-lift gauge) added to the MFDAppManager. Off = native tac screen only.");
                return PALA36Plugin.On(mfdSwitch);
            }
        }

        static Aircraft LocalPALA36()
        {
            var hud = SceneSingleton<CombatHUD>.i;
            var a = hud != null ? hud.aircraft : null;
            if (a == null || !PALA36Plugin.IsOwned(a) || !GameManager.IsLocalAircraft(a)) return null;
            return a;
        }

        // ---- HUD (HUDExtras) ----------------------------------------------------------------------------------------
        internal static void InstallHud(HUDAppManager manager)
        {
            if (!HudOn || manager == null) return;
            var aircraft = LocalPALA36();
            if (aircraft == null) return;
            if (HudApps == null) return;   // logged once by PALA36Reflect
            var host = manager.transform;
            if (host.Find(PALA36Names.UiHudRoot) != null) return;

            var flightHud = SceneSingleton<FlightHud>.i;
            var kit = PALA36UiKit.Resolve(host, flightHud != null ? flightHud.transform : null, ThemeManager.ThemeContext.HUD);
            // the builder puts the cockpit_ui anchors on the root of PALA36_HUDExtras (PALA36StatusUiCockpit.BuildHudExtras), which
            // need not be the HUDAppManager's own object: search from the instantiated HUDExtras root
            var anchorRoot = HudExtrasRoot(host, flightHud);

            var root = PALA36UiKit.NewRect(PALA36Names.UiHudRoot, host);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = Vector2.zero;
            root.anchoredPosition = Vector2.zero;

            PALA36HudApp reverser = null, flaps = null;
            int added;
            try
            {
                reverser = Create<PALA36ReverserStatusApp>("PALA36ReverserStatusApp", anchorRoot, root, PALA36Names.HudAnchorReverser, kit, false, 0f,
                    PALA36Config.HudUi.HudReverserOffsetEm, PALA36Config.HudUi.HudReverserSizeEm);
                flaps = Create<PALA36PoweredLiftGauge>("PALA36PoweredLiftGauge", anchorRoot, root, PALA36Names.HudAnchorPoweredLift, kit, false, 0.5f,
                    PALA36Config.HudUi.HudFlapOffsetEm, PALA36Config.HudUi.HudFlapSizeEm);
                added = Append(ref HudApps(manager), reverser, flaps);
            }
            catch
            {
                // nothing half-built may stay on screen: the apps were not registered, so remove them and the root
                Discard(reverser); Discard(flaps); Discard(root);
                throw;
            }
            PALA36Log.Info($"cockpit HUD: {added} apps added to the HUDExtras HUDAppManager ({(kit.HasNativeTemplate ? "native text style" : "default font")}).");
        }

        // ---- MFD (tac screen) ---------------------------------------------------------------------------------------
        internal static void InstallMfd(MFDAppManager manager)
        {
            if (!MfdOn || manager == null) return;
            var aircraft = LocalPALA36();
            if (aircraft == null) return;
            if (MfdApps == null) return;
            var tac = manager.GetComponentInParent<TacScreen>();
            if (tac == null) tac = manager.GetComponentInChildren<TacScreen>(true);
            Transform screenRoot = tac != null ? tac.transform : manager.transform;
            if (PALA36UiKit.FindDeep(screenRoot, PALA36Names.UiMfdRoot) != null) return;

            Canvas canvas = tac != null && TacCanvas != null ? TacCanvas(tac) : null;
            if (canvas == null) canvas = manager.GetComponentInChildren<Canvas>(true);
            if (canvas == null) canvas = manager.GetComponentInParent<Canvas>();
            if (canvas == null && tac != null) canvas = tac.GetComponentInChildren<Canvas>(true);
            if (canvas == null)
            {
                PALA36Log.WarnOnce("ui:mfd-canvas", "MC-31 tac screen has no Canvas under its MFDAppManager; MFD apps not added.");
                return;
            }

            var kit = PALA36UiKit.Resolve(screenRoot, null, ThemeManager.ThemeContext.TacScreen);
            var fallback = PALA36UiKit.NewRect(PALA36Names.UiMfdRoot, canvas.transform);
            PALA36HudApp[] apps = null;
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
            PALA36Log.Info($"cockpit MFD: {added} apps added to the tac-screen MFDAppManager ({(kit.HasNativeTemplate ? "native text style" : "default font")}).");
        }

        static PALA36HudApp[] BuildMfdApps(Transform screenRoot, RectTransform fallback, PALA36UiKit kit)
        {
            // stores page: one box per set group, in a grid inside the stores anchor (or fallback rect)
            var storesHost = Host(screenRoot, PALA36Names.MfdAnchorStores, fallback, PALA36Config.HudUi.MfdStoresRect, "Stores");
            var groups = PALA36Config.HudUi.StationBoxSets;
            int cols = Mathf.Max(1, PALA36Config.HudUi.StationBoxColumns);
            int rows = Mathf.Max(1, Mathf.CeilToInt(groups.Length / (float)cols));
            const float gap = 0.015f;
            var apps = new PALA36HudApp[groups.Length + 3];
            int n = 0;
            for (int i = 0; i < groups.Length; i++)
            {
                int col = i % cols, row = i / cols;
                var go = NewAppObject("PALA36WeaponStationApp_" + i, storesHost);
                PALA36UiKit.Place((RectTransform)go.transform,
                    col / (float)cols + gap, 1f - (row + 1) / (float)rows + gap, (col + 1) / (float)cols - gap, 1f - row / (float)rows - gap);
                var app = go.AddComponent<PALA36WeaponStationApp>();
                string label = PALA36Config.HudUi.StationBoxLabels != null && i < PALA36Config.HudUi.StationBoxLabels.Length ? PALA36Config.HudUi.StationBoxLabels[i] : null;
                app.Configure(groups[i], label);
                app.Setup(kit, true, i / (float)(groups.Length + 3));
                apps[n++] = app;
            }
            apps[n++] = CreateMfd<PALA36HardpointDiagramApp>("PALA36HardpointDiagramApp", screenRoot, fallback, PALA36Names.MfdAnchorDiagram, PALA36Config.HudUi.MfdDiagramRect, kit, 0.25f);
            apps[n++] = CreateMfd<PALA36CountermeasureStatusApp>("PALA36CountermeasureStatusApp", screenRoot, fallback, PALA36Names.MfdAnchorCountermeasures, PALA36Config.HudUi.MfdCountermeasureRect, kit, 0.5f);
            apps[n++] = CreateMfd<PALA36PoweredLiftGauge>("PALA36PoweredLiftGauge", screenRoot, fallback, PALA36Names.MfdAnchorPoweredLift, PALA36Config.HudUi.MfdFlapRect, kit, 0.75f);
            return apps;
        }

        static void Discard(Component c)
        {
            if (c != null) UnityEngine.Object.Destroy(c.gameObject);
        }

        // ---- helpers ------------------------------------------------------------------------------------------------
        static GameObject NewAppObject(string name, RectTransform parent) => PALA36UiKit.NewRect(name, parent).gameObject;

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

        /// <summary>The named bundle anchor if present (app stretched inside it), else a child of the fallback root at a normalised rect.</summary>
        static RectTransform Host(Transform searchRoot, string anchorName, RectTransform fallback, float[] fallbackRect, string fallbackName)
        {
            var anchor = PALA36UiKit.FindDeep(searchRoot, anchorName);
            if (anchor != null) return anchor;
            PALA36Log.InfoOnce("ui:anchor:" + anchorName, $"bundle has no '{anchorName}' anchor; using the fallback layout (PALA36Config.HudUi).");
            var r = PALA36UiKit.NewRect(fallbackName, fallback);
            PALA36UiKit.Place(r, fallbackRect);
            return r;
        }

        static T CreateMfd<T>(string name, Transform searchRoot, RectTransform fallback, string anchorName, float[] rect, PALA36UiKit kit, float phase)
            where T : PALA36HudApp
        {
            var host = Host(searchRoot, anchorName, fallback, rect, name + "_Host");
            var app = NewAppObject(name, host).AddComponent<T>();
            app.Setup(kit, true, phase);
            return app;
        }

        static T Create<T>(string name, Transform searchRoot, RectTransform fallbackRoot, string anchorName, PALA36UiKit kit, bool mfd, float phase,
            Vector2 offsetEm, Vector2 sizeEm) where T : PALA36HudApp
        {
            var anchor = PALA36UiKit.FindDeep(searchRoot, anchorName);
            var app = NewAppObject(name, anchor != null ? anchor : fallbackRoot).AddComponent<T>();
            app.Setup(kit, mfd, phase);
            if (anchor == null)
            {
                PALA36Log.InfoOnce("ui:anchor:" + anchorName, $"bundle has no '{anchorName}' anchor; using the fallback HUD layout (PALA36Config.HudUi).");
                app.PlaceEm(offsetEm, sizeEm);
            }
            return app;
        }

        /// <summary>Append the apps to the manager's serialized array (null entries skipped). Returns the number added.</summary>
        static int Append(ref HUDApp[] array, params PALA36HudApp[] apps)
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

    /// <summary>HUDAppManager.Start (private void): PALA-36 apps are appended before the native loop initialises the apps.</summary>
    [HarmonyPatch(typeof(HUDAppManager), "Start")]
    static class PALA36Patch_HUDAppManagerStart
    {
        // Always applied (the switch is bound here and read in InstallHud), so HudApps can be turned on in game; it takes effect
        // the next time a HUDExtras manager starts (next spawn).
        static bool Prepare() { _ = PALA36UiInstaller.HudOn; return true; }

        static void Prefix(HUDAppManager __instance)
        {
            try { PALA36UiInstaller.InstallHud(__instance); }
            catch (Exception e) { PALA36Log.WarnOnce("ui:hud-install", "MC-31 HUD apps not installed; the native HUD is unchanged: " + e); }
        }
    }

    /// <summary>MFDAppManager.Start (private void): PALA-36 apps are appended before the native loop initialises the apps.</summary>
    [HarmonyPatch(typeof(MFDAppManager), "Start")]
    static class PALA36Patch_MFDAppManagerStart
    {
        // Always applied (switch bound here, read in InstallMfd); takes effect the next time a tac screen starts (next spawn).
        static bool Prepare() { _ = PALA36UiInstaller.MfdOn; return true; }

        static void Prefix(MFDAppManager __instance)
        {
            try { PALA36UiInstaller.InstallMfd(__instance); }
            catch (Exception e) { PALA36Log.WarnOnce("ui:mfd-install", "MC-31 MFD apps not installed; the native tac screen is unchanged: " + e); }
        }
    }
}
