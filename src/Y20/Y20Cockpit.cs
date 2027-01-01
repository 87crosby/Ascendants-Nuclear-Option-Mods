// Y-20 cockpit instruments. Native renderers retain aircraft visibility and cockpit
// layers. Six pilot pages and two navigator pages render onto the viewer-facing
// surfaces of the authored slabs. Each uses a private live texture only after the
// cockpit has been drawn. Shared assets are never edited.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Y20Runtime
{
    internal static class Y20CockpitConfig
    {
        internal static ConfigEntry<bool> Switch, LogInstruments;
        internal static ConfigEntry<string> MaterialMode;
        internal static ConfigEntry<float> Emission;
        static bool initialized;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = Y20Plugin.BindSwitch("Features", "CockpitInstruments", true,
                "Y-20 only: drive the 6 standby dials (ASI, ADI, ALT x 2) and draw 8 live displays (PFD x 2, ND x 2, ENGINE, SYS and two navigator pages). Off = the art's rest pose and dark pages.");
            MaterialMode = Y20Plugin.BindString("Screens", "Material", "Lit",
                "Lit = a copy of a bundle material with the native tac-screen keyword set {_EMISSION, _SPECULARHIGHLIGHTS_OFF} (falls back to Unlit " +
                "when none is found); Unlit = Sprites/Default (then UI/Default).");
            Emission = Y20Plugin.BindFloat("Screens", "Emission", 0.75f,
                "Static page emission (linear, 0.1-2; NaN -> 0.75). The native tac screen runs 2.0 by day and 0.5 at night; 0.75 read well at day and dusk on PB-264.");
            LogInstruments = Y20Plugin.BindSwitch("Debug", "LogInstruments", false,
                "Every 10 s while the cockpit is drawn: one Y20_COCKPIT line with native vs shown values, dial angles and the per-tick cost.");
        }

        internal static float EmissionValue
        {
            get
            {
                float e = Emission != null ? Emission.Value : .75f;
                return float.IsNaN(e) || float.IsInfinity(e) ? .75f : Mathf.Clamp(e, .1f, 2f);
            }
        }
    }

    public sealed partial class Y20Cockpit : MonoBehaviour
    {
        sealed class Dial
        {
            public int i, source, kind; public Transform pivot; public Quaternion baseRot; public MeshRenderer moving;
            public Y20DialFace card; public MeshFilter filter; public Mesh original, live; public Material originalMat;
            public float lastPitch = float.NaN, lastRoll = float.NaN, cardPitch = float.NaN, shown = float.NaN;
        }

        sealed class Screen
        {
            public string id;
            public int index, page, updates;
            public MeshFilter filter;
            public MeshRenderer renderer;
            public Mesh original, live;
            public Material originalMat, material;
            public Y20FlightDisplay canvas;
            public Texture2D texture;
            public UnitPart owner;
            public ShadowCastingMode shadows;
            public float aspect;
            public bool lit, receiveShadows, failed, dirty = true;
            // the page in work: what it shows and its own copy of the readings
            public PageWorker press;
            public readonly Y20ScreenData seen = new Y20ScreenData();
            public readonly Y20FlightHistory track = new Y20FlightHistory();
            public int drawn, heading, altitude, holds; public bool whole; public float due;
        }

        const float TickSeconds = .015f, LogSeconds = 10f;
        readonly Y20FlightHistory history = new Y20FlightHistory();
        int headingBug = -1, altitudeBug = -1;
        int holdModes;
        internal void HoldModes(int modes) { holdModes=modes; }
        float displayGain = 1f;
        static Material litMat, unlitMat;
        static string litFrom;
        static readonly AccessTools.FieldRef<BayDoor, float> DoorOpen = Y20Reflect.Field<BayDoor, float>("openAmount");

        Aircraft aircraft; UnitPart cockpitPart;
        readonly List<Dial> dials = new List<Dial>();
        readonly List<Screen> screens = new List<Screen>();
        readonly List<Renderer> gate = new List<Renderer>();
        readonly Y20ScreenData data = new Y20ScreenData();
        readonly List<IEngine> engines = new List<IEngine>();
        readonly List<Action> failHandlers = new List<Action>();
        // Tank groups and cargo doors
        FuelTank[] tanks = new FuelTank[0]; int[] tankGroup = new int[0]; float[] tankKg = new float[0];
        BayDoor[] doors = new BayDoor[0]; float[] doorOpen = new float[0];
        readonly Y20FuelFlowMeter flow = new Y20FuelFlowMeter();
        readonly float[] engPower = new float[Y20ScreenData.Engines];
        float nextTick, nextLog, gMax; int ticks; bool wasDead, screensFailed, dialsFailed;
        readonly Stopwatch watch = new Stopwatch(); double costMs, peakMs; int costTicks;

        // ------------------------------------------------------------------ bind
        internal static void Attach(Aircraft a)
        {
            Y20CockpitConfig.EnsureInitialized();
            if (!Y20Plugin.On(Y20CockpitConfig.Switch) || !Y20Plugin.IsOwned(a) || a.cockpit == null) return;
            if (a.GetComponent<Y20Cockpit>()) return;
            var c = a.gameObject.AddComponent<Y20Cockpit>();
            try { c.Bind(a); }
            catch (Exception e) { Y20Log.Error("cockpit instruments did not bind; dials and pages stay as built: " + e); Destroy(c); }
        }

        void Bind(Aircraft a)
        {
            aircraft = a; cockpitPart = a.cockpit;
            var names = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var dup = new HashSet<string>(StringComparer.Ordinal);
            var want = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in Y20CockpitData.DialFrameGo) want.Add(n);
            foreach (var n in Y20CockpitData.DialMovingRow) want.Add(n);
            foreach (var n in Y20CockpitData.PageRow) want.Add(n);
            foreach (var t in cockpitPart.GetComponentsInChildren<Transform>(true))
            {
                if (!want.Contains(t.name)) continue;
                if (names.ContainsKey(t.name)) dup.Add(t.name); else names.Add(t.name, t);
            }
            foreach (var d in dup) names.Remove(d);
            if (dup.Count > 0) Y20Log.Warn("cockpit: names found more than once (not bound): " + string.Join(", ", dup));
            try { BindDials(names); } catch (Exception e) { dialsFailed = true; RestoreDials(); dials.Clear(); Y20Log.Error("cockpit dials not bound; they stay at rest: " + e); }
            try { BindScreens(names); BindSources(); } catch (Exception e) { ScreensFail("not bound", e); }
            Y20Log.Info("cockpit B: " + dials.Count + " of " + Y20CockpitData.DialId.Length + " standby dials, " + screens.Count + " of 8" +
                " pages bound (material " + (screens.Count > 0 ? (litFrom ?? "unlit") : "-") + "; fuel tanks " + tanks.Length + ", bay doors " + doors.Length +
                "; cockpit records " + Y20CockpitData.CockpitSha256.Substring(0, 8) + ").");
            Y20FlightDeck.Connect(this, a);
        }

        void BindSources()
        {
            // engines (R0b): the four Turbofans BY PART KEY (Y20Keys.EngineKeys, nacelle fallback; engine 1..4), never by aircraft.engines order
            var map = Y20AircraftController.Get(aircraft)?.Parts ?? new Y20PartMap(aircraft);
            for (int i = 0; i < Y20Keys.EngineCount && i < Y20ScreenData.Engines; i++)
            {
                var core = map.Find(Y20Keys.EngineKeys[i]);
                IEngine eng = core != null ? core.GetComponentInChildren<Turbofan>(true) : null;
                if (eng == null) { var nac = map.Find(Y20Keys.NacelleKeys[i]); eng = nac != null ? nac.GetComponentInChildren<Turbofan>(true) : null; }
                engines.Add(eng);
                if (eng == null) { Y20Log.WarnOnce("cockpit:engine:" + i, "cockpit: no Turbofan on " + Y20Keys.EngineKeys[i] + "; engine " + (i + 1) + " reads OFF."); failHandlers.Add(null); continue; }
                int k = i; Action h = () => data.EngFail[k] = true;
                eng.OnEngineDisable += h; failHandlers.Add(h);
            }
            // fuel tanks -> group by part KEY (Y20Names.FuelGroupOf, generated from design.json fuel.tanks); capacity from the native tank
            var tl = new List<FuelTank>(); var gl = new List<int>(); int unmapped = 0;
            var native = aircraft.GetFuelTanks();
            if (native != null)
                foreach (var t in native)
                {
                    if (!t) continue;
                    int g = Y20Names.FuelGroupOf(Y20Names.KeyOf(t.gameObject.name));
                    if (g < 0) unmapped++;
                    tl.Add(t); gl.Add(g);
                    if (g >= 0 && g < Y20ScreenData.FuelGroups) data.FuelGroupCapKg[g] += t.GetCapacity();
                }
            tanks = tl.ToArray(); tankGroup = gl.ToArray(); tankKg = new float[tanks.Length];
            if (unmapped > 0) Y20Log.Warn("cockpit SYS: " + unmapped + " fuel tank(s) carry no design tank key; they count in the total only.");
            // Read the transport's cargo door components even on an empty flight.
            var dl = new List<BayDoor>();
            if (DoorOpen != null)
                foreach (var key in Y20Names.RearLeafKeys)
                {
                    var part = map.Find(key);
                    if (!part) continue;
                    var door = part.GetComponentInChildren<BayDoor>(true);
                    if (door && !dl.Contains(door)) dl.Add(door);
                }
            doors = dl.ToArray();
            doorOpen = new float[doors.Length];
        }

        void BindDials(Dictionary<string, Transform> names)
        {
            for (int i = 0; i < Y20CockpitData.DialId.Length; i++)
            {
                string id = Y20CockpitData.DialId[i];
                names.TryGetValue(Y20CockpitData.DialMovingRow[i], out var mt);
                names.TryGetValue(Y20CockpitData.DialFrameGo[i], out var pivot);
                var moving = mt ? mt.GetComponent<MeshRenderer>() : null;
                if (!pivot && mt) pivot = mt.parent;
                if (!pivot || !moving || !moving.transform.IsChildOf(pivot)) { Y20Log.Warn("cockpit dial " + id + ": pivot or moving row missing; stays at rest."); continue; }
                var d = new Dial { i = i, source = Y20InstrumentMath.SourceOf(Y20CockpitData.DialSource[i]), kind = Y20CockpitData.DialKind[i], pivot = pivot, baseRot = pivot.localRotation, moving = moving };
                d.filter = moving.GetComponent<MeshFilter>();
                d.original = d.filter ? d.filter.sharedMesh : null;
                d.originalMat = moving.sharedMaterial;
                if (d.original)
                {
                    try
                    {
                        d.card = new Y20DialFace(i, pivot, moving);
                        d.live = d.card.Mesh;
                        d.filter.sharedMesh = d.live;
                        moving.sharedMaterial = d.card.Material;
                    }
                    catch (Exception e) { Y20Log.Warn("Dial " + id + " kept its mechanical fallback: " + e); }
                }
                dials.Add(d); gate.Add(moving);
            }
        }

        void BindScreens(Dictionary<string, Transform> names)
        {
            var nav = new Y20PartMap(aircraft).Find("NavNose");
            if (nav)
                foreach (var t in nav.GetComponentsInChildren<Transform>(true))
                    if (t.name == "CkNavPage1_NavNose" || t.name == "CkNavPage2_NavNose") names[t.name] = t;
            var template = PageMaterial(cockpitPart.transform);
            if (!template) { Y20Log.Error("cockpit pages: no supported shader"); return; }
            for (int i = 0; i < 8; i++)
            {
                string row = i < 6 ? Y20CockpitData.PageRow[i] : i == 6 ? "CkNavPage1_NavNose" : "CkNavPage2_NavNose";
                string id = i < 6 ? Y20CockpitData.PageId[i] : i == 6 ? "NAV_1" : "NAV_2";
                if (!names.TryGetValue(row, out var t)) { Y20Log.Warn("cockpit page " + id + ": missing " + row); continue; }
                var s = new Screen { index = i, page = i, id = id, filter = t.GetComponent<MeshFilter>(),
                    renderer = t.GetComponent<MeshRenderer>(), owner = i < 6 ? cockpitPart : nav };
                try
                {
                    if (!s.filter || !s.renderer || !s.filter.sharedMesh || !s.filter.sharedMesh.isReadable)
                        throw new InvalidOperationException("missing readable slab");
                    s.original = s.filter.sharedMesh;
                    s.originalMat = s.renderer.sharedMaterial;
                    // The two lower-deck displays follow the new nose section.
                    // Use the measured Y-20 slab extents in millimetres.
                    s.aspect = Face(s, aircraft.transform, i < 6 ? Y20CockpitData.PageWidthMm[i] : 158.863f,
                        i < 6 ? Y20CockpitData.PageHeightMm[i] : 152.115f);
                    s.material = new Material(template) { name = "Y20_Display_" + i };
                    s.lit = template == litMat;
                    s.shadows = s.renderer.shadowCastingMode; s.receiveShadows = s.renderer.receiveShadows;
                    // Keep the original renderer and layer so native cockpit visibility remains authoritative.
                    screens.Add(s); gate.Add(s.renderer);
                }
                catch (Exception e)
                {
                    if (s.live) Destroy(s.live);
                    if (s.material) Destroy(s.material);
                    Y20Log.Warn("cockpit page " + id + ": " + e.Message);
                }
            }
        }

        // The source is a closed slab, with both front and rear sharing the same
        // corner UVs. Navigator slabs can also carry swatch UVs. Find the broad
        // face pointing into the cockpit before deriving its two on-glass axes.
        static float Face(Screen s, Transform root, float widthMm, float heightMm)
        {
            var t = s.filter.transform;
            var v = s.original.vertices; var tri = s.original.GetTriangles(0);
            Vector3 aft = t.InverseTransformDirection(-root.forward);
            Vector3 right = t.InverseTransformDirection(root.right);
            Vector3 normal = Vector3.zero; float best = 0f, depth = 0f;
            for (int i = 0; i+2 < tri.Length; i += 3)
            {
                var a = v[tri[i]];
                var n = Vector3.Cross(v[tri[i+1]] - a, v[tri[i+2]] - a);
                float score = Vector3.Dot(n, aft);
                if (score <= best) continue;
                best = score; normal = n.normalized; depth = Vector3.Dot(a, normal);
            }
            if (best <= .0001f) throw new InvalidOperationException("no inward-facing surface");
            right = Vector3.ProjectOnPlane(right, normal).normalized;
            var up = Vector3.Cross(right, normal).normalized;
            float left = float.PositiveInfinity, bottom = left, top = float.NegativeInfinity, edge = top;
            foreach (var p in v)
            {
                float x = Vector3.Dot(right, p), y = Vector3.Dot(up, p);
                left = Mathf.Min(left,x); edge = Mathf.Max(edge,x);
                bottom = Mathf.Min(bottom,y); top = Mathf.Max(top,y);
            }
            float w = edge-left, h = top-bottom;
            if (Mathf.Abs(w*1000f-widthMm)>1.5f || Mathf.Abs(h*1000f-heightMm)>1.5f)
                throw new InvalidOperationException("slab dimensions differ from authored face");
            // BL, TL, TR, BR in the viewer's frame. The legacy first triangle
            // belonged to the back wall and could cull the entire lit display.
            var origin = right*left + up*bottom + normal*(depth + .0001f);
            s.live = new Mesh { name = s.id + "_Y20Page" };
            s.live.vertices = new[] { origin, origin + up*h, origin + up*h + right*w, origin + right*w };
            s.live.normals = new[] { normal, normal, normal, normal };
            s.live.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            s.live.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
            s.live.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            s.live.RecalculateBounds();
            return w/h;
        }

        static Material PageMaterial(Transform own)
        {
            bool wantLit = !string.Equals(Y20CockpitConfig.MaterialMode?.Value, "Unlit", StringComparison.OrdinalIgnoreCase);
            if (wantLit && litMat) return litMat;
            if (!wantLit && unlitMat) return unlitMat;
            if (wantLit)
            {
                litMat = LitCopy(own);
                if (litMat) return litMat;
                Y20Log.Warn("cockpit pages: no bundle material with exactly {_EMISSION, _SPECULARHIGHLIGHTS_OFF}; unlit fallback.");
            }
            if (unlitMat) return unlitMat;
            foreach (var name in new[] { "Sprites/Default", "UI/Default" })
            {
                var sh = Shader.Find(name); if (!sh || !sh.isSupported) continue;
                unlitMat = new Material(sh) { name = "Y20_ScreenPage_Unlit", color = Color.white, hideFlags = HideFlags.DontUnloadUnusedAsset };
                if (unlitMat.HasProperty("_RendererColor")) unlitMat.SetColor("_RendererColor", Color.white);
                if (unlitMat.HasProperty("_Flip")) unlitMat.SetVector("_Flip", Vector4.one);
                unlitMat.SetFloat("unity_GUIZTestMode", (float)CompareFunction.LessEqual);
                unlitMat.SetVector("_TextureSampleAdd", Vector4.zero);
                litFrom = "unlit " + name;
                return unlitMat;
            }
            return null;
        }

        /// <summary>Copy of the first loaded material whose keyword set is exactly the native tac-screen set (cockpit-displays.md).</summary>
        static Material LitCopy(Transform own)
        {
            // own cockpit renderers first (the builder's Y20_InstrumentLit, the native tac screen), then any loaded material
            Material template = null;
            foreach (var r in own.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.sharedMaterials) if (Usable(m)) { template = m; break; }
                if (template) break;
            }
            if (!template) foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (Usable(m)) { template = m; break; }
            if (!template) return null;
            var c = new Material(template) { name = "Y20_ScreenPage_Lit", hideFlags = HideFlags.DontUnloadUnusedAsset };
            foreach (var p in new[] { "_BaseMap", "_MainTex", "_EmissionMap" })
                if (c.HasProperty(p)) { c.SetTexture(p, null); c.SetTextureScale(p, Vector2.one); c.SetTextureOffset(p, Vector2.zero); }
            foreach (var p in new[] { "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap", "_ParallaxMap", "_DetailAlbedoMap", "_DetailNormalMap" })
                if (c.HasProperty(p)) c.SetTexture(p, null);
            foreach (var p in new[] { "_BaseColor", "_Color" }) if (c.HasProperty(p)) c.SetColor(p, Color.black);
            foreach (var p in new[] { "_Smoothness", "_Glossiness", "_Metallic" }) if (c.HasProperty(p)) c.SetFloat(p, 0f);
            float e = Y20CockpitConfig.EmissionValue;
            if (c.HasProperty("_EmissionColor")) c.SetColor("_EmissionColor", new Color(e, e, e, 1f));
            c.shaderKeywords = Y20CockpitLogic.NativeTacKeywords();   // new Material(template) copies the template's keywords: assign exactly
            litFrom = "lit copy of " + template.name + " (" + template.shader.name + ", " + string.Join(" ", c.shaderKeywords) + ")";
            return c;
        }

        static bool Usable(Material m)
        {
            if (!m || !m.shader || !m.shader.isSupported || !m.HasProperty("_EmissionMap") || !m.HasProperty("_EmissionColor")
                || !Y20CockpitLogic.IsNativeTacKeywordSet(m.shaderKeywords)) return false;
            // the live tac screen is skipped (its emission map is the tac render texture); a copy needs a plain textured template
            return !(m.mainTexture is RenderTexture) && !(m.HasProperty("_EmissionMap") && m.GetTexture("_EmissionMap") is RenderTexture);
        }

        // ------------------------------------------------------------------ update
        void Update()
        {
            if (!aircraft) return;
            ShowScreens();
            if (Time.time < nextTick) return;
            nextTick = Time.time + TickSeconds;
            if (!CockpitDrawn()) return;
            watch.Reset(); watch.Start();
            bool dead = Dead();
            if (!dialsFailed && dials.Count > 0)
            {
                try { UpdateDials(dead); }
                catch (Exception e) { dialsFailed = true; Y20Log.Error("cockpit dials stopped; needles parked at rest: " + e); try { RestoreDials(); } catch { } }
            }
            if (!screensFailed && screens.Count > 0)
            {
                try
                {
                    Read(dead);
                    // The flight pages follow every frame, the others thirty times a second.
                    foreach (var s in screens)
                    {
                        if (dead != wasDead) s.dirty = true;
                        if (s.dirty || !dead && Time.time >= s.due) BuildScreen(s);
                    }
                }
                catch (Exception e) { ScreensFail("stopped", e); }
            }
            wasDead = dead; ticks++;
            watch.Stop(); double ms = watch.Elapsed.TotalMilliseconds; costMs += ms; costTicks++; if (ms > peakMs) peakMs = ms;
            if (Y20CockpitConfig.LogInstruments != null && Y20CockpitConfig.LogInstruments.Value && Time.time >= nextLog) { nextLog = Time.time + LogSeconds; LogLine(); }
        }

        bool CockpitDrawn()
        {
            for (int i = 0; i < gate.Count; i++) if (gate[i] && gate[i].enabled && gate[i].gameObject.activeInHierarchy) return true;
            return false;
        }

        bool Dead() => !cockpitPart || cockpitPart.parentUnit != aircraft || cockpitPart.IsDetached() || cockpitPart.hitPoints <= 0f || aircraft.disabled || aircraft.HasEjected();

        void Read(bool dead)
        {
            var d = data; d.Valid = !dead;
            if (dead) { flow.Reset(); history.Clear(); return; }
            var tf = aircraft.transform; var gp = aircraft.GlobalPosition(); float alt = gp.y;
            d.SpeedKmh = aircraft.speed * 3.6f; d.AltM = alt; d.RadarAltM = aircraft.radarAlt;
            float a = LevelInfo.GetSpeedOfSound(alt); d.Mach = a > 1f ? aircraft.speed / a : float.NaN;
            var rb = aircraft.CockpitRB();
            Vector3 vel = rb ? rb.linearVelocity : Vector3.zero;
            d.ClimbMs = rb ? vel.y : float.NaN; d.HeadingDeg = tf.eulerAngles.y;
            d.PitchDeg = -Y20InstrumentMath.Signed(tf.eulerAngles.x); d.RollDeg = -Y20InstrumentMath.Signed(tf.eulerAngles.z);   // nose up +, right bank +
            d.G = Vector3.Dot(aircraft.accel + Vector3.up, tf.up); if (d.G > gMax) gMax = d.G; d.GMax = gMax;
            d.GroundKmh = rb ? new Vector2(vel.x, vel.z).magnitude * 3.6f : float.NaN;
            d.TrackDeg = rb ? Y20InstrumentMath.Wrap(Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg, 360f) : float.NaN;
            history.Update(Time.time, gp.x, gp.z, alt);
            // fuel: native total, tank groups, measured flow
            d.FuelKg = aircraft.GetFuelQuantity(); d.FuelFraction = aircraft.GetFuelLevel();
            for (int i = 0; i < tanks.Length; i++) tankKg[i] = tanks[i] ? tanks[i].fuelMass : 0f;
            Y20CockpitLogic.SumFuelGroups(tankKg, tankGroup, tanks.Length, d.FuelGroupKg);
            d.FuelGroupsValid = tanks.Length > 0;
            d.FuelFlowKgH = flow.Update(Time.time, d.FuelKg);
            // Only the native fan RPM, thrust ratio and measured flow are displayed.
            float thr = 0f, max = 0f;
            for (int i = 0; i < engines.Count; i++) if (EngineOk(i)) { thr += engines[i].GetThrust(); max += engines[i].GetMaxThrust(); }
            d.Throttle = max > 0f ? thr / max : 0f;
            var prop = Y20AircraftController.Get(aircraft)?.Propulsion;
            int revDeployed = 0;
            for (int i = 0; i < Y20ScreenData.Engines; i++)
            {
                d.EngValid[i] = EngineOk(i);
                var pe = prop?.GetEngine(i);
                var fan = i < engines.Count ? engines[i] as Turbofan : null;
                float n1 = fan ? Mathf.Max(0f, fan.GetRPMRatio()) : 0f;
                float maxT = fan ? fan.GetMaxThrust() : 0f;
                d.EngPower[i] = d.EngValid[i] && fan && maxT > 0f ? Mathf.Clamp01(fan.GetThrust() / maxT) : float.NaN;
                engPower[i] = d.EngPower[i];
                bool rev = pe != null && pe.ReverseState == Y20ReverseState.Deployed;
                if (rev) revDeployed++;
                d.Reversed[i] = rev;
                int k0 = i * Y20ScreenData.DiscsPerEngine, k1 = k0 + 1;
                d.DiscValid[k0] = d.DiscValid[k1] = fan;
                d.DiscRpm[k0] = n1;
                d.DiscRpm[k1] = Y20CockpitLogic.N2FromN1(n1);
                d.DiscTorque[k0] = fan ? Y20CockpitLogic.EgtRatio(fan.GetSpoolPercentage(), n1) : 0f;
                d.DiscTorque[k1] = pe != null ? pe.ReversePosition : 0f;
            }
            Y20CockpitLogic.SplitFuelFlow(d.FuelFlowKgH, engPower, d.EngValid, d.EngFuelFlowKgH);
            // Transport configuration
            var gs = aircraft.gearState;
            d.Gear = gs == LandingGear.GearState.LockedExtended ? 1 : gs == LandingGear.GearState.Extending || gs == LandingGear.GearState.Retracting ? 2 : 0;
            if (DoorOpen != null) for (int i = 0; i < doors.Length; i++) doorOpen[i] = doors[i] ? DoorOpen(doors[i]) : float.NaN;
            d.BayDoors = Y20CockpitLogic.DoorState(doorOpen, doors.Length);
            d.BayRounds = revDeployed; // compatibility field for the SYS reverse indication
        }

        bool EngineOk(int i)
        {
            if (i >= engines.Count || engines[i] == null) return false;
            var b = engines[i] as Behaviour; return b && b.enabled;
        }

        void UpdateDials(bool dead)
        {
            var tf = aircraft.transform; float alt = aircraft.GlobalPosition().y;
            foreach (var d in dials)
            {
                if (!d.pivot) continue;
                int i = d.i;
                if (d.kind == 1)
                {
                    float pitch = dead ? 0f : tf.eulerAngles.x, roll = dead ? 0f : tf.eulerAngles.z;
                    if (float.IsNaN(d.lastRoll) || Mathf.Abs(Y20InstrumentMath.Signed(roll - d.lastRoll)) >= .05f)
                    {
                        d.lastRoll = roll;
                        var turn = Quaternion.Euler(0f, 0f, Y20InstrumentMath.Roll(roll));
                        d.pivot.localRotation = d.baseRot * turn;
                        d.card?.KeepLevel(turn);
                    }
                    d.lastPitch = pitch; d.shown = Y20InstrumentMath.Signed(pitch);
                    // the pitch card (mesh rebuild) alternates between the two ADIs: 10 Hz each, one rebuild per tick at most
                    if (d.card != null && (float.IsNaN(d.cardPitch) || dead != wasDead || Y20CockpitLogic.AdiCardTick(ticks, Y20CockpitData.DialOwner[i]))
                        && (float.IsNaN(d.cardPitch) || Mathf.Abs(Y20InstrumentMath.Signed(pitch - d.cardPitch)) >= .05f))
                    { d.cardPitch = pitch; BuildCard(d, Y20InstrumentMath.Horizon(pitch, Y20CockpitData.DialAperture[i], Y20CockpitData.DialPitchWindow[i])); }
                }
                else
                {
                    float v = dead ? Y20CockpitData.DialMin[i] : Y20InstrumentMath.Read(d.source, aircraft.speed, alt);
                    float ang = Y20InstrumentMath.Needle(v, Y20CockpitData.DialMin[i], Y20CockpitData.DialMax[i], Y20CockpitData.DialStartDeg[i], Y20CockpitData.DialSweepDeg[i], Y20CockpitData.DialWrap[i], out _);
                    if (float.IsNaN(ang)) continue;
                    var turn = Quaternion.Euler(0f, 0f, Y20InstrumentMath.PivotTurn(ang, Y20CockpitData.DialRestDeg[i]));
                    d.pivot.localRotation = d.baseRot * turn;
                    d.card?.KeepLevel(turn);
                    d.shown = v;
                }
            }
        }

        static void BuildCard(Dial d, float shift) => d.card.Shift(shift);

        internal void SetFaceGain(float gain)
        {
            foreach (var d in dials) d.card?.Gain(gain);
        }

        Screen Panel(int index)
        {
            foreach (var s in screens) if (s.index == index) return s;
            return null;
        }

        internal Y20ScreenData Readings => data;
        internal int CurrentPage(int screen) => Panel(screen)?.page ?? -1;
        internal int DisplayUpdates(int screen) => Panel(screen)?.updates ?? 0;
        internal Renderer DisplayRenderer(int screen) => Panel(screen)?.renderer;

        internal void SelectPage(int screen, int delta)
        {
            var s = Panel(screen);
            if (s == null) return;
            s.page = (s.page + delta % 8 + 8) % 8;
            s.dirty = true;
        }

        internal void HeadingBug(int degrees)
        {
            headingBug = (degrees % 360 + 360) % 360;
            foreach (var s in screens) if (s.page == 0 || s.page == 1 || s.page == 4 || s.page == 5) s.dirty = true;
        }

        internal void AltitudeBug(int metres)
        {
            altitudeBug = Mathf.Clamp(metres, 0, 99999);
            foreach (var s in screens) if (s.page == 0 || s.page == 5 || s.page == 7) s.dirty = true;
        }

        internal void DisplayGain(float gain)
        {
            displayGain = float.IsNaN(gain) ? 1f : Mathf.Clamp(gain, .25f, 1.25f);
            foreach (var s in screens) if (s.material) ApplyGain(s);
        }

        void ApplyGain(Screen s)
        {
            float e = displayGain * (s.lit ? Y20CockpitConfig.EmissionValue : 1f);
            var color = new Color(e,e,e,1f);
            if (s.lit) s.material.SetColor("_EmissionColor", color);
            else s.material.color = color;
        }

        void PreparePage(Screen s)
        {
            if (s.texture) Destroy(s.texture);
            s.canvas = new Y20FlightDisplay(s.page);
            var canvas = s.canvas;
            s.press = new PageWorker(() =>
            {
                if (s.whole) canvas.Draw(s.drawn, s.seen, s.track, s.heading, s.altitude, s.holds);
                else Array.Clear(canvas.Pixels, 0, canvas.Pixels.Length);
            });
            int w = s.canvas.Width, h = s.canvas.Height;
            s.texture = new Texture2D(w,h,TextureFormat.RGBA32,false,false)
            { name = "Y20_MFD_" + s.index, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            s.texture.SetPixelData(s.canvas.Pixels, 0); s.texture.Apply(false, false);      // dark until the first drawing is there
            // Preserve circles and glyph proportions when a page changes panels.
            float ratio = s.aspect * h / w;
            float dx = Mathf.Max(1f,ratio)*.5f, dy = Mathf.Max(1f,1f/ratio)*.5f;
            s.live.uv = new[] { new Vector2(.5f-dx,.5f-dy), new Vector2(.5f-dx,.5f+dy),
                                new Vector2(.5f+dx,.5f+dy), new Vector2(.5f+dx,.5f-dy) };
            if (s.lit)
            {
                s.material.SetTexture("_EmissionMap",s.texture);
                if (s.material.HasProperty("_BaseMap")) s.material.SetTexture("_BaseMap",s.texture);
            }
            s.material.mainTexture = s.texture;
            ApplyGain(s);
            s.filter.sharedMesh = s.live;
            s.renderer.sharedMaterial = s.material;
            s.renderer.shadowCastingMode = ShadowCastingMode.Off;
            s.renderer.receiveShadows = false;
        }

        void BuildScreen(Screen s)
        {
            if (!s.live || !s.renderer || !s.filter || !s.material || s.failed) return;
            if (s.press != null && !s.press.Ready) return;          // still in work, comes next
            try
            {
                if (!s.texture || s.canvas == null || s.canvas.Width != Y20FlightDisplay.PageWidth(s.page)
                    || s.canvas.Height != Y20FlightDisplay.PageHeight(s.page)) PreparePage(s);
                s.whole = s.owner && s.owner.parentUnit == aircraft && !s.owner.IsDetached() && s.owner.hitPoints > 0;
                s.drawn = s.page; s.heading = headingBug; s.altitude = altitudeBug; s.holds = holdModes;
                Snapshot<Y20ScreenData>.Copy(data, s.seen); Snapshot<Y20FlightHistory>.Copy(history, s.track);
                s.due = Time.time + (s.page == 0 || s.page == 5 ? .015f : .03f);
                s.dirty = false;
                s.press.Start();
            }
            catch (Exception e)
            {
                s.failed = true;
                Y20Log.Error("cockpit display " + s.id + " restored independently: " + e);
                RestoreScreen(s);
            }
        }

        /// <summary>Puts the finished pages on their screens.</summary>
        void ShowScreens()
        {
            foreach (var s in screens)
            {
                if (s.failed || s.press == null) continue;
                try
                {
                    if (!s.press.Finished() || !s.texture || s.canvas == null) continue;
                    s.texture.SetPixelData(s.canvas.Pixels, 0);
                    s.texture.Apply(false, false);
                    s.updates++;
                }
                catch (Exception e)
                {
                    s.failed = true;
                    Y20Log.Error("cockpit display " + s.id + " restored independently: " + e);
                    RestoreScreen(s);
                }
            }
        }

        static void RestoreScreen(Screen s)
        {
            if (s.filter && s.filter.sharedMesh == s.live) s.filter.sharedMesh = s.original;
            if (s.renderer && s.renderer.sharedMaterial == s.material)
            {
                s.renderer.sharedMaterial = s.originalMat;
                s.renderer.shadowCastingMode = s.shadows;
                s.renderer.receiveShadows = s.receiveShadows;
            }
            if (s.live) Destroy(s.live);
            if (s.material) Destroy(s.material);
            if (s.texture) Destroy(s.texture);
            s.canvas = null;
        }

        // ------------------------------------------------------------------ failure, log, teardown
        void ScreensFail(string what, Exception e)
        {
            screensFailed = true;
            Y20Log.Error("cockpit pages " + what + "; pages restored to the art quads (dials keep running): " + e);
            try { RestoreScreens(); } catch { }
            screens.Clear();
        }

        void RestoreScreens()
        {
            foreach (var s in screens) RestoreScreen(s);
        }

        void RestoreDials()
        {
            foreach (var d in dials)
            {
                if (d.pivot) d.pivot.localRotation = d.baseRot;
                if (d.filter && d.original && d.filter.sharedMesh == d.live) d.filter.sharedMesh = d.original;
                if (d.moving && d.originalMat) d.moving.sharedMaterial = d.originalMat;
                d.card?.Dispose();
                d.card = null;

            }
        }

        void LogLine()
        {
            var ic = CultureInfo.InvariantCulture; var d = data;
            int n = Math.Max(1, costTicks);
            string q = "";
            foreach (var s in screens) q += " " + s.id + "/" + s.page + "@" + s.updates;
            string dl = "";
            foreach (var x in dials) dl += " " + Y20CockpitData.DialId[x.i] + "=" + x.shown.ToString("0.##", ic) + (x.kind == 1 ? "/roll " + Y20InstrumentMath.Signed(x.lastRoll).ToString("0.#", ic) : "");
            string fg = "";
            for (int g = 0; g < Y20ScreenData.FuelGroups; g++) fg += (g > 0 ? "/" : "") + d.FuelGroupKg[g].ToString("0", ic);
            Y20Log.Info("Y20_COCKPIT t=" + Time.time.ToString("F1", ic) + (d.Valid ? "" : " DEAD") + " cost=" + (costMs / n).ToString("0.0000", ic) + "ms/tick peak=" + peakMs.ToString("0.0000", ic) +
                "ms ticks=" + ticks + " | native spd=" + d.SpeedKmh.ToString("0", ic) + "km/h alt=" + d.AltM.ToString("0", ic) + "m hdg=" + d.HeadingDeg.ToString("0", ic) +
                " pitch=" + d.PitchDeg.ToString("0.0", ic) + " roll=" + d.RollDeg.ToString("0.0", ic) + " mach=" + d.Mach.ToString("0.00", ic) + " g=" + d.G.ToString("0.0", ic) +
                " fuel=" + d.FuelKg.ToString("0", ic) + "kg groups=" + fg + " ff=" + d.FuelFlowKgH.ToString("0", ic) + "kg/h rpm=" + d.DiscRpm[0].ToString("0.00", ic) + "/" + d.DiscRpm[2].ToString("0.00", ic) + "/" +
                d.DiscRpm[4].ToString("0.00", ic) + "/" + d.DiscRpm[6].ToString("0.00", ic) + " tq=" + d.DiscTorque[0].ToString("0.00", ic) + " pwr=" + d.EngPower[0].ToString("0.00", ic) +
                " gear=" + d.Gear + " bay=" + d.BayDoors + " rev=" + d.BayRounds +
                " | dials" + dl + " | pages" + q + " material=" + (litFrom ?? "-"));
            costMs = 0; peakMs = 0; costTicks = 0;
        }

        void OnDestroy()
        {
            try
            {
                for (int i = 0; i < Math.Min(engines.Count, failHandlers.Count); i++) if (failHandlers[i] != null && engines[i] is UnityEngine.Object o && o) engines[i].OnEngineDisable -= failHandlers[i];
                RestoreScreens(); RestoreDials();
            }
            catch (Exception e) { Y20Log.Warn("cockpit teardown: " + e.Message); }
        }
    }

    /// <summary>Unit.InitializeUnit postfix: attach the cockpit drivers to an owned Y-20 (key-gated in Attach).</summary>
    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class Y20Patch_CockpitInit
    {
        static bool Prepare() { Y20CockpitConfig.EnsureInitialized(); return true; }

        static void Postfix(Unit __instance)
        {
            try { if (__instance is Aircraft a) Y20Cockpit.Attach(a); }
            catch (Exception e) { Y20Log.WarnOnce("cockpit:init", "cockpit instruments (InitializeUnit) failed: " + e.Message); }
        }
    }
}
