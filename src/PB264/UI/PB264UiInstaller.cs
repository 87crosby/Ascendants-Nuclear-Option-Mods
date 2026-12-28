// PB264UiInstaller: creates the PB-264 tac-screen (MFD) apps at runtime and registers them in the native MFDAppManager.
// Round r2 port (lane L): PB-264 has no HUD apps (design 1.1 runtime.not_reproduced: reverser, powered lift), so only the MFD
// patch remains: stores boxes for sets 0-4, the bay / laser diagram, countermeasures and the DSO laser-defence page.
//
// Native facts (verified for the MC-36 fork, unchanged):
//   * Cockpit.Cockpit_OnAircraftInitialize (aircraft.onInitialize, only when CombatHUD.i.aircraft == this aircraft)
//     instantiates tacScreenUIPrefab under the Cockpit; the PB-264 tac screen carries an MFDAppManager.
//   * MFDAppManager (SceneSingleton): private HUDApp[] apps (serialized); private void Start() reads CombatHUD.i.aircraft and
//     calls Initialize + RefreshSettings on every app; Update calls Refresh on every app each frame; the manager GameObject is
//     destroyed when the unit is disabled (our apps are its children and go with it).
// So: a Harmony prefix on the manager's private Start appends our app components to its apps array just before the native loop
// initialises them. Gate: CombatHUD.i.aircraft is an owned PB-264 flown by the local player. Any missing manager, canvas or field is
// a graceful no-op (logged once); an exception in the prefix never reaches the native Start.
using System;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.UIStyleSystem;
using UnityEngine;

namespace PB264Runtime
{
    internal static class PB264UiInstaller
    {
        static readonly AccessTools.FieldRef<MFDAppManager, HUDApp[]> MfdApps = PB264Reflect.Field<MFDAppManager, HUDApp[]>("apps");
        /// <summary>TacScreen.canvas (private serialized Canvas): the screen's own canvas, preferred over a search.</summary>
        static readonly AccessTools.FieldRef<TacScreen, Canvas> TacCanvas = PB264Reflect.Field<TacScreen, Canvas>("canvas");

        static ConfigEntry<bool> mfdSwitch;

        internal static bool MfdOn
        {
            get
            {
                if (mfdSwitch == null) mfdSwitch = PB264Plugin.BindSwitch("Cockpit", "MfdApps", true,
                    "PB-264 tac-screen apps (stores boxes for sets 0-4, bay / laser diagram, countermeasures, DSO laser-defence page) added to the MFDAppManager. Off = native tac screen only.");
                return PB264Plugin.On(mfdSwitch);
            }
        }

        static Aircraft LocalPB264()
        {
            var hud = SceneSingleton<CombatHUD>.i;
            var a = hud != null ? hud.aircraft : null;
            if (a == null || !PB264Plugin.IsOwned(a) || !GameManager.IsLocalAircraft(a)) return null;
            return a;
        }

        // ---- MFD (tac screen) ---------------------------------------------------------------------------------------
        internal static void InstallMfd(MFDAppManager manager)
        {
            if (!MfdOn || manager == null) return;
            var aircraft = LocalPB264();
            if (aircraft == null) return;
            if (MfdApps == null) return;
            var tac = manager.GetComponentInParent<TacScreen>();
            if (tac == null) tac = manager.GetComponentInChildren<TacScreen>(true);
            Transform screenRoot = tac != null ? tac.transform : manager.transform;
            if (PB264UiKit.FindDeep(screenRoot, PB264Names.UiMfdRoot) != null) return;

            Canvas canvas = tac != null && TacCanvas != null ? TacCanvas(tac) : null;
            if (canvas == null) canvas = manager.GetComponentInChildren<Canvas>(true);
            if (canvas == null) canvas = manager.GetComponentInParent<Canvas>();
            if (canvas == null && tac != null) canvas = tac.GetComponentInChildren<Canvas>(true);
            if (canvas == null)
            {
                PB264Log.WarnOnce("ui:mfd-canvas", "PB-264 tac screen has no Canvas under its MFDAppManager; MFD apps not added.");
                return;
            }

            var kit = PB264UiKit.Resolve(screenRoot, null, ThemeManager.ThemeContext.TacScreen);
            var fallback = PB264UiKit.NewRect(PB264Names.UiMfdRoot, canvas.transform);
            PB264HudApp[] apps = null;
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
            PB264Log.Info($"cockpit MFD: {added} apps added to the tac-screen MFDAppManager ({(kit.HasNativeTemplate ? "native text style" : "default font")}).");
        }

        static PB264HudApp[] BuildMfdApps(Transform screenRoot, RectTransform fallback, PB264UiKit kit)
        {
            // stores page: one box per set group, in a grid inside the stores anchor (or fallback rect)
            var storesHost = Host(screenRoot, PB264Names.MfdAnchorStores, fallback, PB264Config.HudUi.MfdStoresRect, "Stores");
            var groups = PB264Config.HudUi.StationBoxSets;
            int cols = Mathf.Max(1, PB264Config.HudUi.StationBoxColumns);
            int rows = Mathf.Max(1, Mathf.CeilToInt(groups.Length / (float)cols));
            const float gap = 0.015f;
            var apps = new PB264HudApp[groups.Length + 3];
            int n = 0;
            for (int i = 0; i < groups.Length; i++)
            {
                int col = i % cols, row = i / cols;
                var go = NewAppObject("PB264WeaponStationApp_" + i, storesHost);
                PB264UiKit.Place((RectTransform)go.transform,
                    col / (float)cols + gap, 1f - (row + 1) / (float)rows + gap, (col + 1) / (float)cols - gap, 1f - row / (float)rows - gap);
                var app = go.AddComponent<PB264WeaponStationApp>();
                string label = PB264Config.HudUi.StationBoxLabels != null && i < PB264Config.HudUi.StationBoxLabels.Length ? PB264Config.HudUi.StationBoxLabels[i] : null;
                app.Configure(groups[i], label);
                app.Setup(kit, true, i / (float)(groups.Length + 3));
                apps[n++] = app;
            }
            apps[n++] = CreateMfd<PB264HardpointDiagramApp>("PB264HardpointDiagramApp", screenRoot, fallback, PB264Names.MfdAnchorDiagram, PB264Config.HudUi.MfdDiagramRect, kit, 0.25f);
            apps[n++] = CreateMfd<PB264CountermeasureStatusApp>("PB264CountermeasureStatusApp", screenRoot, fallback, PB264Names.MfdAnchorCountermeasures, PB264Config.HudUi.MfdCountermeasureRect, kit, 0.5f);
            apps[n++] = CreateMfd<PB264LaserDefenceApp>("PB264LaserDefenceApp", screenRoot, fallback, PB264Names.MfdAnchorLaserDefence, PB264Config.HudUi.MfdLaserRect, kit, 0.75f);
            return apps;
        }

        static void Discard(Component c)
        {
            if (c != null) UnityEngine.Object.Destroy(c.gameObject);
        }

        // ---- helpers ------------------------------------------------------------------------------------------------
        static GameObject NewAppObject(string name, RectTransform parent) => PB264UiKit.NewRect(name, parent).gameObject;

        /// <summary>The named bundle anchor if present (app stretched inside it), else a child of the fallback root at a normalised rect.</summary>
        static RectTransform Host(Transform searchRoot, string anchorName, RectTransform fallback, float[] fallbackRect, string fallbackName)
        {
            var anchor = PB264UiKit.FindDeep(searchRoot, anchorName);
            if (anchor != null) return anchor;
            PB264Log.InfoOnce("ui:anchor:" + anchorName, $"bundle has no '{anchorName}' anchor; using the fallback layout (PB264Config.HudUi).");
            var r = PB264UiKit.NewRect(fallbackName, fallback);
            PB264UiKit.Place(r, fallbackRect);
            return r;
        }

        static T CreateMfd<T>(string name, Transform searchRoot, RectTransform fallback, string anchorName, float[] rect, PB264UiKit kit, float phase)
            where T : PB264HudApp
        {
            var host = Host(searchRoot, anchorName, fallback, rect, name + "_Host");
            var app = NewAppObject(name, host).AddComponent<T>();
            app.Setup(kit, true, phase);
            return app;
        }

        /// <summary>Append the apps to the manager's serialized array (null entries skipped). Returns the number added.</summary>
        static int Append(ref HUDApp[] array, params PB264HudApp[] apps)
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

    /// <summary>MFDAppManager.Start (private void): PB-264 apps are appended before the native loop initialises the apps.</summary>
    [HarmonyPatch(typeof(MFDAppManager), "Start")]
    static class PB264Patch_MFDAppManagerStart
    {
        // Always applied (switch bound here, read in InstallMfd); takes effect the next time a tac screen starts (next spawn).
        static bool Prepare() { _ = PB264UiInstaller.MfdOn; return true; }

        static void Prefix(MFDAppManager __instance)
        {
            try { PB264UiInstaller.InstallMfd(__instance); }
            catch (Exception e) { PB264Log.WarnOnce("ui:mfd-install", "PB-264 MFD apps not installed; the native tac screen is unchanged: " + e); }
        }
    }
}
