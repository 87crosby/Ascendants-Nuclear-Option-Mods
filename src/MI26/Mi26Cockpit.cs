using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Mi26
{
    // T2 glass cockpit binding (DESIGN 7.2). Called by Airframe (L5a) on the prefab after the art is attached:
    //  - 5 MFDs bound by the screen material names in cockpit.mfds (FlightDisplays samples, InstrumentPanel draws the pages);
    //  - 10 live needles (AnalogInstruments, standby + engineer panel, faces at the contract centre/normal/radius);
    //  - tac screen: the native TacScreen UI prefab renders into the shared TacScreenRenderer RenderTexture shown through
    //    TacScreen.screenMaterial (tacScreenDisplay.mat; Cockpit.tacScreenRender is never read, Cockpit.cs:51). The
    //    pedestal quad (material Mi26_TacScreen) gets that material and the Ka-52 H10 skip is released
    //    (Mi26DamageSystems.Mi26CockpitOwnsTacScreen); without the quad the H10 fallback stays;
    //  - NVG-compatible lighting: Day / Dusk (auto at night, as TacScreen.cs:276-284) / Night (panel flood on the native
    //    light switch, Aircraft.ToggleNavLights) / NVG (NightVision active: green-only palette, low emission).
    // Live components are bound from Unit.partLookup at first use (B2-FIXLIST item 3) and logged once per local aircraft:
    //  MI26_COCKPIT_BIND {who, unitId, phase "bind", shafts, turbines, fans, tanks, screens, screensBound, gauges}.
    // RULINGS-F5 F5-7 (FX-14): the Screen[] / NeedleGauge[] tables are rebuilt on every spawned instance (FlightDisplays.
    // EnsureScreens / AnalogInstruments.EnsureGauges); the atSpawn self-test (Mi26Cargo.SelfTest -> SelfTest below) logs
    //  MI26_COCKPIT_BIND {who, unitId, phase "instance", screens, screensBound, screensWant, gauges, gaugesWant, faces,
    //                     screenRebuilds, gaugeRebuilds}
    // once per spawned instance and adds the rows cockpit.screens / cockpit.needles.
    public static class Mi26Cockpit
    {
        public enum LightMode { Day, Dusk, Night, Nvg }
        public enum Surface { Mfd, Needles }

        internal static bool PanelLightsOn;
        static LightMode lastLogged = (LightMode)(-1);
        static readonly HashSet<int> boundLogged = new HashSet<int>();
        // 0.35: night vision is on while its post-processing volume is enabled (NightVision.SetActive); the Volume is read as its base type Behaviour
        static readonly AccessTools.FieldRef<NightVision, Behaviour> NvgVolume = NvgRef();
        static AccessTools.FieldRef<NightVision, Behaviour> NvgRef() { try { return AccessTools.FieldRefAccess<NightVision, Behaviour>("postProcessing"); } catch { return null; } }
        static bool NvgOn(NightVision nv) { var v = nv && NvgVolume != null ? NvgVolume(nv) : null; return v && v.enabled; }

        public sealed class Binding
        {
            public RotorShaft[] Shafts = Array.Empty<RotorShaft>();
            public TurbineEngine[] Turbines = Array.Empty<TurbineEngine>();   // E1 = port (art X <), E2 = starboard
            public DuctedFan[] Fans = Array.Empty<DuctedFan>();
            public List<FuelTank> Tanks = new List<FuelTank>();
            public bool Empty => Shafts.Length == 0 && Turbines.Length == 0;
        }

        static readonly AccessTools.FieldRef<Aircraft, List<FuelTank>> FuelTanks = TanksRef();     // Aircraft.cs:435
        static AccessTools.FieldRef<Aircraft, List<FuelTank>> TanksRef() { try { return AccessTools.FieldRefAccess<Aircraft, List<FuelTank>>("fuelTanks"); } catch { return null; } }

        internal static Binding Bind(Aircraft aircraft)
        {
            var b = new Binding();
            if (!aircraft) return b;
            var root = aircraft.transform;
            b.Shafts = CargoContract.PartComponents<RotorShaft>(aircraft).ToArray();
            b.Turbines = CargoContract.PartComponents<TurbineEngine>(aircraft)
                .OrderBy(t => root.InverseTransformPoint(t.transform.position).x).ToArray();
            b.Fans = CargoContract.PartComponents<DuctedFan>(aircraft).ToArray();
            var tanks = FuelTanks != null ? FuelTanks(aircraft) : null;
            b.Tanks = tanks != null ? tanks.Where(t => t).ToList() : CargoContract.PartComponents<FuelTank>(aircraft).ToList();
            if (GameManager.IsLocalAircraft(aircraft) && boundLogged.Add(aircraft.GetInstanceID()))
            {
                var d = aircraft.GetComponent<FlightDisplays>();
                var a = aircraft.GetComponent<AnalogInstruments>();
                CargoLog.Line("MI26_COCKPIT_BIND", "who", CargoContract.Who(aircraft), "unitId", CargoContract.UnitId(aircraft), "phase", "bind",
                    "shafts", b.Shafts.Length, "turbines", b.Turbines.Length, "fans", b.Fans.Length, "tanks", b.Tanks.Count,
                    "screens", d && d.screens != null ? d.screens.Length : 0, "screensBound", d ? d.BoundCount : 0,
                    "gauges", a && a.gauges != null ? a.gauges.Length : 0);
            }
            return b;
        }

        // EGT from the power ratio (cockpit.engineerPanel FE_EGT*: "approximation from power ratio"): idle 350 C to 850 C
        // at 100 % power; ambient when the engine does not run.
        internal static float EgtC(bool running, float powerPct) => running ? 350f + 500f * Mathf.Clamp01(powerPct / 100f) : 20f;

        public static LightMode CurrentLightMode()
        {
            LightMode m;
            if (NvgOn(NightVision.i)) m = LightMode.Nvg;
            else if (PanelLightsOn) m = LightMode.Night;
            else
            {
                var level = NetworkSceneSingleton<LevelInfo>.i;
                m = level && (level.timeOfDay < 6f || level.timeOfDay > 18f) ? LightMode.Dusk : LightMode.Day;
            }
            if (m != lastLogged) { lastLogged = m; CargoLog.Line("MI26_COCKPIT_LIGHTS", "mode", m.ToString().ToLowerInvariant(), "panel", PanelLightsOn); }
            return m;
        }

        public static float EmissionFor(LightMode m, Surface s)
        {
            switch (m)
            {
                case LightMode.Nvg: return s == Surface.Mfd ? .12f : .06f;
                case LightMode.Night: return s == Surface.Mfd ? .35f : .22f;
                case LightMode.Dusk: return s == Surface.Mfd ? .3f : .12f;
                default: return s == Surface.Mfd ? .7f : .3f;
            }
        }

        internal static void ApplyEmission(Material m, LightMode mode, Surface s)
        {
            if (!m || !m.HasProperty("_EmissionColor")) return;
            float e = EmissionFor(mode, s);
            m.SetColor("_EmissionColor", new Color(e, e, e, 1f));
        }

        // Printed panels. The lamps come up at dusk and stay low enough for goggles.
        internal static Material Placards;
        internal static void LightPlacards(LightMode mode, bool powered)
        {
            if (!Placards) return;
            float level = !powered ? 0f : mode == LightMode.Day ? .3f : mode == LightMode.Nvg ? .35f : 1.6f;
            Placards.SetColor("_EmissionColor", new Color(level, level, level, 1f));
        }

        // The cockpit light switch is the native light toggle (Aircraft.ToggleNavLights, Aircraft.cs:1669-1679).
        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.ToggleNavLights))]
        static class PanelLightSwitch
        {
            static void Postfix(Aircraft __instance)
            {
                try
                {
                    if (!__instance || !__instance.definition || __instance.definition.jsonKey != CargoContract.Key || !GameManager.IsLocalAircraft(__instance)) return;
                    PanelLightsOn = !PanelLightsOn;
                    CargoLog.Line("MI26_COCKPIT_LIGHTS", "mode", CurrentLightMode().ToString().ToLowerInvariant(), "panel", PanelLightsOn);
                }
                catch (Exception e) { CargoLog.Error("Mi26Cockpit.PanelLightSwitch", e); }
            }
        }

        public static void Attach(Aircraft aircraft, Transform modelRoot)
        {
            try
            {
                var all = aircraft.GetComponentsInChildren<Renderer>(true);
                Renderer[] ByMaterial(string name) => all.Where(r => r && r.sharedMaterial && Clean(r.sharedMaterial.name) == name).ToArray();

                // F5-7: the binding is stored as Object refs + an index array (Unity-serializable, survives Instantiate);
                // the Screen table itself is rebuilt from it (FlightDisplays.BuildScreens) on the prefab and on every instance.
                var mfds = Mi26Constants.Cockpit.Mfds;
                var refs = new List<Renderer>();
                var of = new List<int>();
                for (int i = 0; i < mfds.Length; i++)
                    foreach (var r in ByMaterial(mfds[i].Material)) { refs.Add(r); of.Add(i); }
                var displays = aircraft.gameObject.GetComponent<FlightDisplays>() ?? aircraft.gameObject.AddComponent<FlightDisplays>();
                displays.screenRenderers = refs.ToArray();
                displays.screenOf = of.ToArray();
                displays.refreshHz = Mi26Constants.Cockpit.RefreshHz;
                displays.screens = FlightDisplays.BuildScreens(displays.screenRenderers, displays.screenOf, null);
                var screens = displays.screens;
                int bound = displays.BoundCount;

                // Needles: anchor on the cockpit art (the MFD owner), template = a lit screen material.
                var firstScreen = screens.SelectMany(s => s.renderers).FirstOrDefault(r => r);
                var anchor = firstScreen ? firstScreen.transform.parent : (modelRoot ? modelRoot : aircraft.transform);
                var template = firstScreen ? firstScreen.sharedMaterial : all.FirstOrDefault(r => r && r.sharedMaterial)?.sharedMaterial;
                int needles = 0;
                AnalogInstruments ai = null;
                if (template)
                {
                    ai = AnalogInstruments.Install(aircraft, anchor, template, mat => ByMaterial(mat).FirstOrDefault());
                    needles = ai.gauges.Length;
                    ai.flood = MakeFlood(aircraft, anchor);
                }

                // Tac screen retarget (pedestal quad).
                var tac = ByMaterial(Mi26Constants.Cockpit.TacScreen.Material);
                bool tacBound = false;
                var cockpit = aircraft.GetComponentInChildren<Cockpit>(true);
                if (tac.Length > 0 && cockpit)
                {
                    var uiPrefab = Traverse.Create(cockpit).Field("tacScreenUIPrefab").GetValue<GameObject>();      // Cockpit.cs:54
                    var ts = uiPrefab ? uiPrefab.GetComponent<TacScreen>() : null;
                    var mat = ts ? Traverse.Create(ts).Field("screenMaterial").GetValue<Material>() : null;     // TacScreen.cs:41
                    if (mat)
                    {
                        foreach (var r in tac) r.sharedMaterial = mat;
                        Traverse.Create(cockpit).Field("tacScreenRender").SetValue(tac[0]);
                        Mi26DamageSystems.Mi26CockpitOwnsTacScreen = true;
                        tacBound = true;
                    }
                }
                CargoLog.Line("MI26_COCKPIT", "screens", bound, "screensWant", Mi26Constants.Cockpit.LiveCount.Screens,
                    "needles", needles, "needlesWant", Mi26Constants.Cockpit.LiveCount.Needles,
                    "artFaces", ai ? ai.ArtFaces : 0, "tacQuad", tac.Length > 0, "tacBound", tacBound, "cockpit", (bool)cockpit,
                    "flood", ai && ai.flood);
                if (bound < Mi26Constants.Cockpit.LiveCount.Screens)
                    CargoLog.ErrorOnce("Mi26Cockpit.Attach", "MFD materials bound " + bound + "/" + Mi26Constants.Cockpit.LiveCount.Screens);
            }
            catch (Exception e) { CargoLog.Error("Mi26Cockpit.Attach", e); }
        }

        // Panel flood light (DESIGN 7.2 "panel flood lights on the cockpit light switch"): a soft NVG-green point light
        // halfway between the commander's eye and the panel plane origin, reaching the whole panel; off unless Night.
        static Light MakeFlood(Aircraft aircraft, Transform anchor)
        {
            var root = aircraft.transform;
            // Centre of the two pilots' eyes (crew.stations[0..1]); the panel plane origin if the crew list is short.
            var st = Mi26Constants.Crew.Stations;
            var eye = st.Length > 1 ? (st[0].Eye + st[1].Eye) * .5f : st.Length > 0 ? st[0].Eye : Mi26Constants.Cockpit.PanelPlane.Origin;
            var panel = Mi26Constants.Cockpit.PanelPlane.Origin;
            var go = new GameObject("MI26_PanelFlood");
            go.transform.SetParent(anchor, false);
            go.transform.position = root.TransformPoint(CargoContract.Local((eye + panel) * .5f));
            go.layer = aircraft.gameObject.layer;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = Mathf.Max(.5f, (eye - panel).magnitude * 2f);
            l.intensity = .6f;
            l.color = new Color(.62f, 1f, .66f);
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.ForceVertex;
            l.enabled = false;
            return l;
        }

        static string Clean(string n) => n == null ? null : n.Replace(" (Instance)", "");

        // For the atSpawn self-test (Mi26Cargo.SelfTest, F5-7: cockpit rows are IN the atSpawn gate since F5, so any in-game
        // run shows a lost binding): the INSTANCE tables after the lazy rebuild (EnsureScreens with the part-renderer
        // fallback, EnsureGauges), screens bound / needles / faces, and one MI26_COCKPIT_BIND phase "instance" line.
        public static void SelfTest(Aircraft aircraft, Action<string, bool, string, string> check)
        {
            int wantS = Mi26Constants.Cockpit.LiveCount.Screens, wantN = Mi26Constants.Cockpit.LiveCount.Needles;
            var d = aircraft.GetComponent<FlightDisplays>();
            if (d) d.EnsureScreens(mat => PartRenderers(aircraft, mat));
            int total = d && d.screens != null ? d.screens.Length : 0;
            int bound = d ? d.BoundCount : 0;
            var pages = d && d.screens != null ? string.Join("|", d.screens.Select(s => s == null ? "-" : s.id + ":" + s.page)) : "";
            check("cockpit.screens", d && total == wantS && bound == wantS,
                "screens=" + total + " bound=" + bound + " refs=" + (d && d.screenRenderers != null ? d.screenRenderers.Length : 0) + " pages=" + pages,
                "screens=" + wantS + " bound=" + wantS);
            var a = aircraft.GetComponent<AnalogInstruments>();
            if (a) a.EnsureGauges();
            int n = a && a.gauges != null ? a.gauges.Length : 0;
            bool faces = a && a.faces;
            check("cockpit.needles", a && n == wantN && faces, "gauges=" + n + " faces=" + faces + " artFaces=" + (a ? a.ArtFaces : 0),
                "gauges=" + wantN + " faces=True");
            CargoLog.Line("MI26_COCKPIT_BIND", "who", CargoContract.Who(aircraft), "unitId", CargoContract.UnitId(aircraft), "phase", "instance",
                "screens", total, "screensBound", bound, "screensWant", wantS, "gauges", n, "gaugesWant", wantN, "faces", faces,
                "screenRebuilds", d ? d.Rebuilds : 0, "gaugeRebuilds", a ? a.Rebuilds : 0);
        }

        // Material-name fallback over the live parts (Unit.partLookup; complex physics has unparented them, AeroPart.cs:336).
        static Renderer[] PartRenderers(Aircraft aircraft, string material)
        {
            var parts = aircraft ? aircraft.partLookup : null;
            if (parts == null) return Array.Empty<Renderer>();
            return parts.Where(p => p).SelectMany(p => p.GetComponentsInChildren<Renderer>(true))
                .Where(r => r && r.sharedMaterial && Clean(r.sharedMaterial.name) == material).Distinct().ToArray();
        }
    }
}
