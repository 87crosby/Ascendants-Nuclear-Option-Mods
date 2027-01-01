// SU57Cockpit: drivers of the Su-57 cockpit art (user pick U5 / L45 / L52 / L59): the 3 standby dials (ASI, ADI, ALT) and the owned
// pages on the upfront (UFD) and right (RWD) displays. Patterns: MiG-31BM MIG31AnalogInstruments.cs (needles, ADI card) and the Tu-160
// 0.6.0 Screens (TU160Screens.cs / TU160ScreenPages.cs), all read-only references; skill cockpit-displays.md.
//
// Binding (no part names, no counts): everything lives under Aircraft.cockpit (the cockpit UnitPart). Names come from the generated
// SU57CockpitData.cs (art instruments[] and page rows, tools/make_cockpit.py):
//   * page rows UfdPage_Cockpit / RwdPage_Cockpit: MeshFilter + MeshRenderer, a flat quad with uv 0..1 over the page. The face frame
//     (centre, right = +u, up = +v) and its size are measured from the bundle mesh and must match the art within 1 mm;
//   * dial pivots: the frame marker GameObject (goName, e.g. SU57_SU57_Analog_SBY_ASI_NeedlePivot), else the parent of the moving row;
//     local Z points into the panel; rest pose captured at bind (baseRot). Needle: localRotation = baseRot x Euler(0, 0, angle - rest).
//     ADI: roll on the pivot, pitch by rebuilding an owned copy of the moving row's mesh (SU57AdiCard; the bundle mesh is never edited).
// Materials (skill cockpit-displays.md "Lit materials"): the pages use a runtime copy of a bundle material whose shaderKeywords are
// EXACTLY the native tac-screen set {_EMISSION, _SPECULARHIGHLIGHTS_OFF} (the builder's SU57_InstrumentLit or the native tac screen),
// keywords re-assigned explicitly after the copy (the live tac-screen material itself is skipped: its maps are the tac render texture), base black, emission = the colour atlas x [Screens] Emission (static 0.75, PB-264).
// Opaque: page quads never overlap (SU57ScreenLayout). Fallback (no such material, or [Screens] Material = Unlit): Sprites/Default,
// then UI/Default (always-included built-in shaders), alpha-blended, same atlas.
// Updates: a 20 Hz tick, only while the cockpit set is drawn (any bound renderer enabled: Aircraft.SetCockpitRenderers) and the
// cockpit part lives; dials every tick (ADI rebuilt only when pitch / roll changed by >= 0.05 deg), screens one per tick (10 Hz each),
// a screen mesh rebuilt only when its grid changed. No per-frame allocation after bind. A dead cockpit (detached, disabled, ejected)
// blanks the pages and parks the needles. Any failure: that group stays native (art pose / dark page), logged once.
// Switches: [Features] CockpitInstruments (default on), [Screens] Material / Emission / UfdPage / RwdPage, [Debug] LogInstruments.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace SU57Runtime
{
    internal static class SU57CockpitConfig
    {
        internal static ConfigEntry<bool> Switch, LogInstruments;
        internal static ConfigEntry<string> MaterialMode, UfdPage, RwdPage;
        internal static ConfigEntry<float> Emission;
        static bool initialized;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = SU57Plugin.BindSwitch("Features", "CockpitInstruments", true,
                "Su-57 only: drive the standby dials (ASI, ADI, ALT) and draw the upfront / right display pages. Off = the art's rest pose and dark pages.");
            MaterialMode = SU57Plugin.BindString("Screens", "Material", "Lit",
                "Lit = a copy of a bundle material with the native tac-screen keyword set {_EMISSION, _SPECULARHIGHLIGHTS_OFF} (falls back to Unlit " +
                "when none is found); Unlit = Sprites/Default (then UI/Default).");
            Emission = SU57Plugin.BindFloat("Screens", "Emission", 0.75f,
                "Static page emission (linear, 0.1-2; NaN -> 0.75). The native tac screen runs 2.0 by day and 0.5 at night; 0.75 read well at day and dusk on PB-264.");
            UfdPage = SU57Plugin.BindString("Screens", "UfdPage", "NAV", "Left display on entry. Choose NAV, SYS, FLT or CTRL.");
            RwdPage = SU57Plugin.BindString("Screens", "RwdPage", "SYS", "Right display on entry. Choose NAV, SYS, FLT or CTRL.");
            LogInstruments = SU57Plugin.BindSwitch("Debug", "LogInstruments", false,
                "Every 10 s while the cockpit is drawn: one SU57_COCKPIT line with native vs shown values, dial angles and the per-frame cost.");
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

    public sealed partial class SU57Cockpit : MonoBehaviour
    {
        sealed class Dial
        {
            public int i, source, kind; public Transform pivot; public Quaternion baseRot; public MeshRenderer moving;
            public SU57AdiCard card; public MeshFilter filter; public Mesh original, live; public Matrix4x4 toRenderer;
            public float lastPitch = float.NaN, lastRoll = float.NaN, shown = float.NaN;
        }

        sealed class Screen
        {
            public string id; public int page; public MeshFilter filter; public MeshRenderer renderer; public Mesh original, live;
            public Material originalMat; public Vector3 centre, right, up; public float w, h; public bool flip;
            public MaterialPropertyBlock originalProperties;
            public ShadowCastingMode shadows; public bool receive;
            public SU57ScreenGrid grid = new SU57ScreenGrid(), last = new SU57ScreenGrid(); public bool everBuilt; public int quads;
        }

        const float TickSeconds = .015f, LogSeconds = 10f;
        static Texture2D atlas; static Material litMat, unlitMat; static string litFrom; static bool atlasFailed;

        Aircraft aircraft; UnitPart cockpitPart;
        readonly List<Dial> dials = new List<Dial>();
        readonly List<Screen> screens = new List<Screen>();
        readonly List<Renderer> gate = new List<Renderer>();
        readonly SU57ScreenData data = new SU57ScreenData();
        readonly List<IEngine> engines = new List<IEngine>();
        readonly List<Action> failHandlers = new List<Action>();
        string[] partKeys = new string[0]; UnitPart[] parts = new UnitPart[0];
        float nextTick, nextLog, gMax; int screenTurn, ticks; bool wasDead, screensFailed, dialsFailed;
        // per-frame work buffers (no allocation after bind)
        readonly float[] qxy = new float[SU57ScreenLayout.MaxVerts * 2], quv = new float[SU57ScreenLayout.MaxVerts * 2];
        readonly int[] qidx = new int[SU57ScreenLayout.MaxIndices];
        readonly Vector3[] sv = new Vector3[SU57ScreenLayout.MaxVerts], sn = new Vector3[SU57ScreenLayout.MaxVerts];
        readonly Vector2[] suv = new Vector2[SU57ScreenLayout.MaxVerts];
        Vector3[] av; Vector2[] auv; Vector3[] an; Vector4[] at;
        readonly Stopwatch watch = new Stopwatch(); double costMs, peakMs; int costFrames;

        // ------------------------------------------------------------------ bind
        internal static void Attach(Aircraft a)
        {
            SU57CockpitConfig.EnsureInitialized();
            if (!SU57Plugin.On(SU57CockpitConfig.Switch) || !SU57Plugin.IsOwned(a) || a.cockpit == null) return;
            if (a.GetComponent<SU57Cockpit>()) return;
            var c = a.gameObject.AddComponent<SU57Cockpit>();
            try { c.Bind(a); }
            catch (Exception e) { SU57Log.Error("cockpit instruments did not bind; dials and pages stay as built: " + e); Destroy(c); }
        }

        void Bind(Aircraft a)
        {
            aircraft = a; cockpitPart = a.cockpit;
            var names = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var dup = new HashSet<string>(StringComparer.Ordinal);
            var want = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in SU57CockpitData.DialFrameGo) want.Add(n);
            foreach (var n in SU57CockpitData.DialMovingRow) want.Add(n);
            foreach (var n in SU57CockpitData.PageRow) want.Add(n);
            want.Add("Pedals_Cockpit");
            want.Add("GearLever_Cockpit");
            want.Add("DisplayBezels_Cockpit");
            foreach (var t in cockpitPart.GetComponentsInChildren<Transform>(true))
            {
                if (!want.Contains(t.name)) continue;
                if (names.ContainsKey(t.name)) dup.Add(t.name); else names.Add(t.name, t);
            }
            foreach (var d in dup) names.Remove(d);
            if (dup.Count > 0) SU57Log.Warn("cockpit: names found more than once (not bound): " + string.Join(", ", dup));
            try { BindDials(names); } catch (Exception e) { dialsFailed = true; RestoreDials(); dials.Clear(); SU57Log.Error("cockpit dials not bound; they stay at rest: " + e); }
            try { BindScreens(names); } catch (Exception e) { ScreensFail("not bound", e); }
            BindControls(names);
            if (names.TryGetValue("DisplayBezels_Cockpit", out var bezel))
            {
                try { PlainKeycaps(bezel); }
                catch (Exception ex) { SU57Log.Warn("Could not blank the old page labels: " + ex.Message); }
            }
            BindDamage();
            BindEngines();
            SU57Log.Info("cockpit: " + dials.Count + " of " + SU57CockpitData.DialId.Length + " standby dials, " + screens.Count + " of " + SU57CockpitData.PageRow.Length +
                " pages bound (material " + (screens.Count > 0 ? (litFrom ?? "unlit") : "-") + ", art " + SU57CockpitData.ArtSha256.Substring(0, 8) + ").");
        }

        // Turbojet.Awake registers on engineStates; the aircraft's engines list stays empty for jets. The two can register in either
        // order, so the readouts are put on their physical sides here. Repeated from Update until both are there.
        void BindEngines()
        {
            if (engines.Count > 0 || aircraft.engineStates == null || aircraft.engineStates.Count < 2) return;
            var first = aircraft.engineStates[0] as Turbojet;
            var second = aircraft.engineStates[1] as Turbojet;
            if (!first || !second) return;
            float x0 = aircraft.transform.InverseTransformPoint(first.transform.position).x;
            float x1 = aircraft.transform.InverseTransformPoint(second.transform.position).x;
            engines.Add(x0 <= x1 ? first : second);
            engines.Add(x0 <= x1 ? second : first);
            for (int i = 0; i < engines.Count; i++)
            {
                int k = i; Action h = () => { if (k == 0) data.EngFailL = true; else if (k == 1) data.EngFailR = true; };
                engines[i].OnEngineDisable += h; failHandlers.Add(h);
            }
            SU57Log.Info("cockpit: both engine readouts bound, left to right.");
        }

        void BindDamage()
        {
            var keys = new List<string>(); var list = new List<UnitPart>();
            if (aircraft.partLookup != null)
                foreach (var p in aircraft.partLookup)
                {
                    if (p == null || p.parentUnit != aircraft) continue;
                    var k = SU57Names.KeyOf(p.gameObject.name); if (k == null) continue;
                    keys.Add(k); list.Add(p);
                }
            partKeys = keys.ToArray(); parts = list.ToArray();
        }

        void BindDials(Dictionary<string, Transform> names)
        {
            for (int i = 0; i < SU57CockpitData.DialId.Length; i++)
            {
                string id = SU57CockpitData.DialId[i];
                names.TryGetValue(SU57CockpitData.DialMovingRow[i], out var mt);
                names.TryGetValue(SU57CockpitData.DialFrameGo[i], out var pivot);
                var moving = mt ? mt.GetComponent<MeshRenderer>() : null;
                if (!pivot && mt) pivot = mt.parent;
                if (!pivot || !moving || !moving.transform.IsChildOf(pivot)) { SU57Log.Warn("cockpit dial " + id + ": pivot or moving row missing; stays at rest."); continue; }
                var d = new Dial { i = i, source = SU57InstrumentMath.SourceOf(SU57CockpitData.DialSource[i]), kind = SU57CockpitData.DialKind[i], pivot = pivot, baseRot = pivot.localRotation, moving = moving };
                if (d.kind == 1)
                {
                    d.filter = moving.GetComponent<MeshFilter>(); d.original = d.filter ? d.filter.sharedMesh : null;
                    if (!d.original || !d.original.isReadable) { SU57Log.Warn("cockpit dial " + id + ": ADI mesh missing or not readable; roll only."); }
                    else
                    {
                        var m = d.original; var v = m.vertices; var uv = m.uv; int n = v.Length;
                        var toPivot = pivot.worldToLocalMatrix * moving.transform.localToWorldMatrix;
                        d.toRenderer = toPivot.inverse;
                        float[] x = new float[n], y = new float[n], z = new float[n], u = new float[n], vv = new float[n];
                        for (int k = 0; k < n; k++)
                        {
                            var p = toPivot.MultiplyPoint3x4(v[k]); x[k] = p.x; y[k] = p.y; z[k] = p.z;
                            if (uv != null && uv.Length == n) { u[k] = uv[k].x; vv[k] = uv[k].y; }
                        }
                        var tris = new int[m.subMeshCount][];
                        for (int s = 0; s < tris.Length; s++) tris[s] = m.GetTriangles(s);
                        d.card = new SU57AdiCard();
                        if (!d.card.Bind(x, y, z, u, vv, tris, SU57CockpitData.DialAperture[i], out string why)) { SU57Log.Warn("cockpit ADI card not bound (" + why + "); roll only."); d.card = null; }
                        else
                        {
                            d.live = new Mesh { name = m.name + "_SU57Live" }; d.live.MarkDynamic(); d.live.subMeshCount = tris.Length;
                            if (av == null) { av = new Vector3[SU57AdiCard.MaxVerts]; auv = new Vector2[SU57AdiCard.MaxVerts]; an = new Vector3[SU57AdiCard.MaxVerts]; at = new Vector4[SU57AdiCard.MaxVerts]; }
                            d.filter.sharedMesh = d.live;
                        }
                    }
                }
                dials.Add(d); gate.Add(moving);
            }
        }

        void BindScreens(Dictionary<string, Transform> names)
        {
            for (int i = 0; i < SU57CockpitData.PageRow.Length; i++)
            {
                string id = SU57CockpitData.PageId[i];
                if (!names.TryGetValue(SU57CockpitData.PageRow[i], out var t)) { SU57Log.Warn("cockpit page " + id + ": row " + SU57CockpitData.PageRow[i] + " missing; dark."); continue; }
                var f = t.GetComponent<MeshFilter>(); var r = t.GetComponent<MeshRenderer>();
                if (!f || !r || !f.sharedMesh || !f.sharedMesh.isReadable) { SU57Log.Warn("cockpit page " + id + ": no readable content quad; dark."); continue; }
                var s = new Screen { id = id, filter = f, renderer = r, original = f.sharedMesh, originalMat = r.sharedMaterial };
                if (!Face(s.original, out s.centre, out s.right, out s.up, out s.w, out s.h, out s.flip))
                { SU57Log.Warn("cockpit page " + id + ": content quad has no uv 0..1 corners; dark."); continue; }
                float dw = Mathf.Abs(s.w * 1000f - SU57CockpitData.PageWidthMm[i]), dh = Mathf.Abs(s.h * 1000f - SU57CockpitData.PageHeightMm[i]);
                if (dw > 1f || dh > 1f)
                { SU57Log.Warn("cockpit page " + id + ": face " + (s.w * 1000f).ToString("F1", CultureInfo.InvariantCulture) + " x " + (s.h * 1000f).ToString("F1", CultureInfo.InvariantCulture) + " mm differs from the art; dark."); continue; }
                var cfg = id == "UFD" ? SU57CockpitConfig.UfdPage : SU57CockpitConfig.RwdPage;
                int pg = SU57ScreenPages.PageOf(cfg != null ? cfg.Value : null); s.page = pg >= 0 ? pg : SU57ScreenPages.DefaultPage(id);
                screens.Add(s);
            }
            if (screens.Count == 0) return;
            var mat = PageMaterial(cockpitPart.transform);
            if (!mat) { screens.Clear(); SU57Log.Error("cockpit pages: no usable material (lit copy, Sprites/Default, UI/Default); pages stay dark."); return; }
            foreach (var s in screens)
            {
                s.live = new Mesh { name = s.id + "_SU57Page" }; s.live.MarkDynamic();
                s.originalProperties = new MaterialPropertyBlock();
                s.renderer.GetPropertyBlock(s.originalProperties);
                s.shadows = s.renderer.shadowCastingMode; s.receive = s.renderer.receiveShadows;
                s.live.bounds = new Bounds(s.centre, new Vector3(Mathf.Abs(s.right.x) * s.w + Mathf.Abs(s.up.x) * s.h, Mathf.Abs(s.right.y) * s.w + Mathf.Abs(s.up.y) * s.h, Mathf.Abs(s.right.z) * s.w + Mathf.Abs(s.up.z) * s.h) + Vector3.one * .01f);
                s.filter.sharedMesh = s.live; s.renderer.sharedMaterial = mat;
                s.renderer.shadowCastingMode = ShadowCastingMode.Off; s.renderer.receiveShadows = false;
                gate.Add(s.renderer);
            }
        }

        /// <summary>Face frame of a flat quad whose uv covers 0..1: origin at uv (0,0), right = +u edge, up = +v edge (renderer-local).
        /// flip = the art's front-face winding is opposite to the page quads' (bottom-left, top-left, top-right).</summary>
        static bool Face(Mesh m, out Vector3 centre, out Vector3 right, out Vector3 up, out float w, out float h, out bool flip)
        {
            centre = right = up = Vector3.zero; w = h = 0f; flip = false;
            var v = m.vertices; var uv = m.uv;
            if (v == null || uv == null || uv.Length != v.Length) return false;
            int o = -1, ux = -1, vy = -1;
            for (int i = 0; i < uv.Length; i++)
            {
                if (uv[i].sqrMagnitude < 1e-6f) o = i;
                else if ((uv[i] - new Vector2(1f, 0f)).sqrMagnitude < 1e-6f) ux = i;
                else if ((uv[i] - new Vector2(0f, 1f)).sqrMagnitude < 1e-6f) vy = i;
            }
            if (o < 0 || ux < 0 || vy < 0) return false;
            var r = v[ux] - v[o]; var u = v[vy] - v[o]; w = r.magnitude; h = u.magnitude;
            if (w < 1e-3f || h < 1e-3f) return false;
            right = r / w; up = u / h; centre = v[o] + r * .5f + u * .5f;
            var tri = m.GetTriangles(0);
            if (tri.Length < 3) return false;
            var artN = Vector3.Cross(v[tri[1]] - v[tri[0]], v[tri[2]] - v[tri[0]]);
            var ourN = Vector3.Cross(up, right);   // (BL, TL, TR): Cross(TL - BL, TR - BL) = Cross(up, right)
            flip = Vector3.Dot(artN, ourN) < 0f;
            return true;
        }

        static Material PageMaterial(Transform own)
        {
            if (!EnsureAtlas()) return null;
            bool wantLit = !string.Equals(SU57CockpitConfig.MaterialMode?.Value, "Unlit", StringComparison.OrdinalIgnoreCase);
            if (wantLit && litMat) return litMat;
            if (!wantLit && unlitMat) return unlitMat;
            if (wantLit)
            {
                litMat = LitCopy(own);
                if (litMat) return litMat;
                SU57Log.Warn("cockpit pages: no bundle material with exactly {_EMISSION, _SPECULARHIGHLIGHTS_OFF}; unlit fallback.");
            }
            if (unlitMat) return unlitMat;
            foreach (var name in new[] { "Sprites/Default", "UI/Default" })
            {
                var sh = Shader.Find(name); if (!sh || !sh.isSupported) continue;
                unlitMat = new Material(sh) { name = "SU57_ScreenPage_Unlit", mainTexture = atlas, color = Color.white, hideFlags = HideFlags.DontUnloadUnusedAsset };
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
            // own cockpit renderers first (the builder's SU57_InstrumentLit, the native tac screen), then any loaded material
            Material template = null;
            foreach (var r in own.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.sharedMaterials) if (Usable(m)) { template = m; break; }
                if (template) break;
            }
            if (!template) foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (Usable(m)) { template = m; break; }
            if (!template) return null;
            var c = new Material(template) { name = "SU57_ScreenPage_Lit", hideFlags = HideFlags.DontUnloadUnusedAsset };
            foreach (var p in new[] { "_BaseMap", "_MainTex", "_EmissionMap" })
                if (c.HasProperty(p)) { c.SetTexture(p, atlas); c.SetTextureScale(p, Vector2.one); c.SetTextureOffset(p, Vector2.zero); }
            foreach (var p in new[] { "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap", "_ParallaxMap", "_DetailAlbedoMap", "_DetailNormalMap" })
                if (c.HasProperty(p)) c.SetTexture(p, null);
            foreach (var p in new[] { "_BaseColor", "_Color" }) if (c.HasProperty(p)) c.SetColor(p, Color.black);
            foreach (var p in new[] { "_Smoothness", "_Glossiness", "_Metallic" }) if (c.HasProperty(p)) c.SetFloat(p, 0f);
            float e = SU57CockpitConfig.EmissionValue;
            if (c.HasProperty("_EmissionColor")) c.SetColor("_EmissionColor", new Color(e, e, e, 1f));
            c.shaderKeywords = SU57CockpitLogic.NativeTacKeywords();   // new Material(template) copies the template's keywords: assign exactly
            litFrom = "lit copy of " + template.name + " (" + template.shader.name + ", " + string.Join(" ", c.shaderKeywords) + ")";
            return c;
        }

        static bool Usable(Material m)
        {
            if (!m || !m.shader || !SU57CockpitLogic.IsNativeTacKeywordSet(m.shaderKeywords)) return false;
            // the live tac screen is skipped (its emission map is the tac render texture); a copy needs a plain textured template
            return !(m.mainTexture is RenderTexture) && !(m.HasProperty("_EmissionMap") && m.GetTexture("_EmissionMap") is RenderTexture);
        }

        static bool EnsureAtlas()
        {
            if (atlas) return true;
            if (atlasFailed) return false;
            try
            {
                var px = SU57ScreenFont.BuildAtlas();
                atlas = new Texture2D(SU57ScreenFont.AtlasWidth, SU57ScreenFont.AtlasHeight, TextureFormat.RGBA32, true, false)
                { name = "SU57_ScreenAtlas", filterMode = FilterMode.Trilinear, anisoLevel = 4, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
                atlas.SetPixelData(px, 0);
                atlas.Apply(true, true);
                return true;
            }
            catch (Exception e) { atlasFailed = true; SU57Log.Error("cockpit page atlas not built; pages stay dark: " + e); return false; }
        }

        // ------------------------------------------------------------------ update
        void Update()
        {
            if (!aircraft) { ReleasePointer(); return; }
            if (screens.Count > 0 && !panelInputFailed)
            {
                try { HandlePanel(); }
                catch (Exception e)
                {
                    panelInputFailed = true;
                    ReleasePointer();
                    SU57Log.Warn("Side display input disabled: " + e.Message);
                }
            }
            if (Time.time < nextTick) return;
            nextTick = Time.time + TickSeconds;
            if (!CockpitDrawn()) return;
            watch.Reset(); watch.Start();
            try
            {
                bool dead = Dead();
                if (engines.Count == 0) BindEngines();
                Read(dead);
                if (!dialsFailed)
                    try { UpdateDials(dead); }
                    catch (Exception e) { dialsFailed = true; RestoreDials(); SU57Log.Error("Standby instruments stopped: " + e); }
                if (!screensFailed && screens.Count > 0)
                {
                    if (ticks == 0 || dead != wasDead) { foreach (var s in screens) BuildScreen(s); }
                    else { foreach (var s in screens) if ((screenTurn + s.page) % 2 == 0) BuildScreen(s); screenTurn++; }   // every second frame, text that stays is skipped
                }
                wasDead = dead; ticks++;
            }
            catch (Exception e) { if (!screensFailed) ScreensFail("stopped", e); }
            watch.Stop(); double ms = watch.Elapsed.TotalMilliseconds; costMs += ms; if (ms > peakMs) peakMs = ms;
            if (SU57CockpitConfig.LogInstruments != null && SU57CockpitConfig.LogInstruments.Value && Time.time >= nextLog) { nextLog = Time.time + LogSeconds; LogLine(); }
        }

        void LateUpdate()
        {
            costFrames++;
            if (aircraft && CockpitDrawn()) MoveControls();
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
            if (dead) return;
            var tf = aircraft.transform; float alt = aircraft.GlobalPosition().y;
            var inputs = aircraft.GetInputs();
            d.PitchDeg = -SU57InstrumentMath.Signed(tf.eulerAngles.x);
            d.RollDeg = -SU57InstrumentMath.Signed(tf.eulerAngles.z);
            d.StickPitch = -SU57CockpitLogic.Travel(inputs.pitch);
            d.StickRoll = SU57CockpitLogic.Travel(inputs.roll);
            d.Rudder = SU57CockpitLogic.Travel(inputs.yaw);
            d.Brake = Mathf.Clamp01(inputs.brake);
            d.ThrottleCmd = Mathf.Clamp01(inputs.throttle);
            d.SpeedKmh = aircraft.speed * 3.6f; d.AltM = alt; d.RadarAltM = aircraft.radarAlt;
            float a = LevelInfo.GetSpeedOfSound(alt); d.Mach = a > 1f ? aircraft.speed / a : float.NaN;
            var rb = aircraft.CockpitRB();
            Vector3 vel = rb ? rb.linearVelocity : tf.forward * aircraft.speed;
            d.ClimbMs = vel.y; d.HeadingDeg = tf.eulerAngles.y;
            d.G = Vector3.Dot(aircraft.accel + Vector3.up, tf.up); if (d.G > gMax) gMax = d.G; d.GMax = gMax;
            var lv = tf.InverseTransformDirection(vel); d.AoaDeg = lv.z > 5f ? Mathf.Atan2(-lv.y, lv.z) * Mathf.Rad2Deg : 0f;
            d.FuelKg = aircraft.GetFuelQuantity(); d.FuelFraction = aircraft.GetFuelLevel();
            float thr = 0f, max = 0f;
            for (int i = 0; i < engines.Count; i++) if (engines[i] != null) { thr += engines[i].GetThrust(); max += engines[i].GetMaxThrust(); }
            d.Throttle = max > 0f ? thr / max : 0f;
            d.EngValidL = EngineOk(0); d.EngValidR = EngineOk(1);
            d.ThrustL = d.EngValidL ? ThrustFraction(engines[0]) : float.NaN;
            d.ThrustR = d.EngValidR ? ThrustFraction(engines[1]) : float.NaN;
            d.RpmL = d.EngValidL ? engines[0].GetRPMRatio() : 0f; d.RpmR = d.EngValidR ? engines[1].GetRPMRatio() : 0f;
            var gs = aircraft.gearState;
            d.Gear = gs == LandingGear.GearState.LockedExtended ? 1 : gs == LandingGear.GearState.Extending || gs == LandingGear.GearState.Retracting ? 2 : 0;
            int dmg = 0, crit = 0, gone = 0, worst = 0; string worstKey = null; float worstHp = 101f;
            for (int i = 0; i < parts.Length; i++)
            {
                var p = parts[i]; bool off = !p || p.parentUnit != aircraft || p.IsDetached(); float hp = off ? 0f : p.hitPoints;
                int state = SU57CockpitLogic.PartState(off, hp);
                if (state == 1) dmg++; else if (state == 2) crit++; else if (state == 3) gone++;
                if (state > worst || (state == worst && state > 0 && hp < worstHp)) { worst = state; worstKey = partKeys[i]; worstHp = hp; }
            }
            d.PartsTotal = parts.Length; d.PartsDamaged = dmg; d.PartsCritical = crit; d.PartsGone = gone; d.WorstPartKey = worstKey; d.WorstPartState = worst;
        }

        static float ThrustFraction(IEngine engine)
        {
            float max = engine.GetMaxThrust();
            return max > 0 ? Mathf.Clamp01(engine.GetThrust() / max) : float.NaN;
        }

        bool EngineOk(int i)
        {
            if (i >= engines.Count || engines[i] == null) return false;
            var b = engines[i] as Behaviour; return b && b.enabled;
        }

        void UpdateDials(bool dead)
        {
            var tf = aircraft.transform; float alt = data.AltM;
            foreach (var d in dials)
            {
                if (!d.pivot) continue;
                int i = d.i;
                if (d.kind == 1)
                {
                    float pitch = dead ? 0f : tf.eulerAngles.x, roll = dead ? 0f : tf.eulerAngles.z;
                    if (!float.IsNaN(d.lastPitch) && Mathf.Abs(SU57InstrumentMath.Signed(pitch - d.lastPitch)) < .05f && Mathf.Abs(SU57InstrumentMath.Signed(roll - d.lastRoll)) < .05f) continue;
                    d.lastPitch = pitch; d.lastRoll = roll;
                    d.pivot.localRotation = d.baseRot * Quaternion.Euler(0f, 0f, SU57InstrumentMath.Roll(roll));
                    if (d.card != null) BuildCard(d, SU57InstrumentMath.Horizon(pitch, SU57CockpitData.DialAperture[i], SU57CockpitData.DialPitchWindow[i]));
                    d.shown = SU57InstrumentMath.Signed(pitch);
                }
                else
                {
                    float v = dead ? SU57CockpitData.DialMin[i] : SU57InstrumentMath.Read(d.source, aircraft.speed, alt);
                    float ang = SU57InstrumentMath.Needle(v, SU57CockpitData.DialMin[i], SU57CockpitData.DialMax[i], SU57CockpitData.DialStartDeg[i], SU57CockpitData.DialSweepDeg[i], SU57CockpitData.DialWrap[i], out _);
                    if (float.IsNaN(ang)) continue;
                    d.pivot.localRotation = d.baseRot * Quaternion.Euler(0f, 0f, SU57InstrumentMath.PivotTurn(ang, SU57CockpitData.DialRestDeg[i]));
                    d.shown = v;
                }
            }
        }

        void BuildCard(Dial d, float shift)
        {
            var c = d.card; c.Build(shift);
            int n = c.VertexCount;
            for (int k = 0; k < n; k++)
            {
                av[k] = d.toRenderer.MultiplyPoint3x4(new Vector3(c.X[k], c.Y[k], c.Z[k]));
                auv[k] = new Vector2(c.U[k], c.V[k]);
                an[k] = d.toRenderer.MultiplyVector(Vector3.back).normalized;
                at[k] = new Vector4(1f, 0f, 0f, 1f);
            }
            var m = d.live; m.Clear(true);
            if (n == 0) return;
            m.SetVertices(av, 0, n); m.SetNormals(an, 0, n); m.SetTangents(at, 0, n); m.SetUVs(0, auv, 0, n);
            m.subMeshCount = c.SubCount;
            for (int s = 0; s < c.SubCount; s++) m.SetIndices(c.Tri[s], 0, c.TriCount[s], MeshTopology.Triangles, s, false, 0);
            m.RecalculateBounds();
        }

        MeshFilter bezelFilter;
        Mesh bezelOriginal, bezelPlain;

        // The 0.1.6 bundle put the four custom captions on the separate bezel mesh.
        // Retain the molded keycaps, sampling the graphite swatch used by their neighbours.
        // Never write to the bundle asset or to the native screen mesh or material.
        void PlainKeycaps(Transform bezel)
        {
            var filter = bezel.GetComponent<MeshFilter>();
            var source = filter ? filter.sharedMesh : null;
            if (!source || !source.isReadable || source.vertexCount != 4444) return;
            var uv = source.uv;
            int captions = 0;
            for (int i = 0; i < uv.Length; i++)
            {
                if (!SU57CockpitLogic.CaptionCorner(uv[i].x, uv[i].y)) continue;
                uv[i] = new Vector2(.046875f, .046875f);
                captions++;
            }
            if (captions != 16) return;
            bezelFilter = filter;
            bezelOriginal = source;
            bezelPlain = Instantiate(source);
            bezelPlain.name = "SU57_PlainBezels";
            bezelPlain.uv = uv;
            bezelFilter.sharedMesh = bezelPlain;
        }

        void BuildScreen(Screen s)
        {
            if (!s.live) return;
            SU57ScreenPages.Draw(s.grid, s.page, s.id, data);
            if (s.everBuilt && s.grid.SameAs(s.last)) return;
            s.grid.CopyTo(s.last);
            int q = SU57ScreenLayout.Build(s.grid, s.w, s.h, qxy, quv, qidx, backing:true);
            var normal = Vector3.Cross(s.right, s.up).normalized; if (s.flip) normal = -normal;
            for (int k = 0; k < q * 4; k++)
            {
                sv[k] = s.centre + s.right * qxy[2 * k] + s.up * qxy[2 * k + 1];
                suv[k] = new Vector2(quv[2 * k], quv[2 * k + 1]);
                sn[k] = -normal;
            }
            // Keep the backing within the 2 mm gap between the side graphics and dark glass.
            // Without it sunlight can show the grey glass between opaque character cells.
            if (q > 0)
            {
                var offset = Vector3.Cross(s.right, s.up).normalized * .0006f;
                for (int k = 0; k < 4; k++) sv[k] += offset;
            }
            if (s.flip) for (int k = 0; k < q * 6; k += 3) { int t = qidx[k + 1]; qidx[k + 1] = qidx[k + 2]; qidx[k + 2] = t; }
            var m = s.live; var b = m.bounds; m.Clear(true);
            if (q > 0) { m.SetVertices(sv, 0, q * 4); m.SetNormals(sn, 0, q * 4); m.SetUVs(0, suv, 0, q * 4); m.SetIndices(qidx, 0, q * 6, MeshTopology.Triangles, 0, false, 0); }
            m.bounds = b; s.quads = q; s.everBuilt = true;
        }

        // ------------------------------------------------------------------ failure, log, teardown
        void ScreensFail(string what, Exception e)
        {
            screensFailed = true;
            SU57Log.Error("cockpit pages " + what + "; pages restored to the art quads: " + e);
            try { RestoreScreens(); } catch { }
            screens.Clear();
        }

        void RestoreScreens()
        {
            ReleasePointer();
            foreach (var s in screens)
            {
                if (s.filter && s.original && s.filter.sharedMesh == s.live) s.filter.sharedMesh = s.original;
                if (s.renderer && s.originalMat) s.renderer.sharedMaterial = s.originalMat;
                if (s.renderer && s.originalProperties != null)
                {
                    s.renderer.SetPropertyBlock(s.originalProperties);
                    s.renderer.shadowCastingMode = s.shadows; s.renderer.receiveShadows = s.receive;
                }
                if (s.live) Destroy(s.live);
            }
        }

        void RestoreDials()
        {
            foreach (var d in dials)
            {
                if (d.pivot) d.pivot.localRotation = d.baseRot;
                if (d.filter && d.original && d.filter.sharedMesh == d.live) d.filter.sharedMesh = d.original;
                if (d.live) Destroy(d.live);
            }
        }

        void LogLine()
        {
            var ic = CultureInfo.InvariantCulture; var d = data;
            int frames = Math.Max(1, costFrames);
            string q = "";
            foreach (var s in screens) q += " " + s.id + ":" + SU57ScreenPages.Names[s.page] + "/" + s.quads + "q";
            string dl = "";
            foreach (var x in dials) dl += " " + SU57CockpitData.DialId[x.i] + "=" + x.shown.ToString("0.##", ic) + (x.kind == 1 ? "/roll " + SU57InstrumentMath.Signed(x.lastRoll).ToString("0.#", ic) : "");
            SU57Log.Info("SU57_COCKPIT t=" + Time.time.ToString("F1", ic) + (d.Valid ? "" : " DEAD") + " cost=" + (costMs / frames).ToString("0.0000", ic) + "ms/frame peak=" + peakMs.ToString("0.0000", ic) +
                "ms ticks=" + ticks + " | native spd=" + d.SpeedKmh.ToString("0", ic) + "km/h alt=" + d.AltM.ToString("0", ic) + "m hdg=" + d.HeadingDeg.ToString("0", ic) +
                " mach=" + d.Mach.ToString("0.00", ic) + " g=" + d.G.ToString("0.0", ic) + " aoa=" + d.AoaDeg.ToString("0.0", ic) + " fuel=" + d.FuelKg.ToString("0", ic) + "kg/" +
                (d.FuelFraction * 100f).ToString("0", ic) + "% rpm=" + d.RpmL.ToString("0.00", ic) + "/" + d.RpmR.ToString("0.00", ic) + " dmg=" + d.PartsDamaged + "/" + d.PartsCritical + "/" + d.PartsGone +
                " | dials" + dl + " | pages" + q + " material=" + (litFrom ?? "-"));
            costMs = 0; peakMs = 0; costFrames = 0;
        }

        void OnDestroy()
        {
            ReleasePointer();
            ResetControls();
            if (bezelFilter && bezelFilter.sharedMesh == bezelPlain) bezelFilter.sharedMesh = bezelOriginal;
            if (bezelPlain) Destroy(bezelPlain);
            try
            {
                for (int i = 0; i < Math.Min(engines.Count, failHandlers.Count); i++) if (engines[i] is UnityEngine.Object o && o) engines[i].OnEngineDisable -= failHandlers[i];
                RestoreScreens(); RestoreDials();
            }
            catch (Exception e) { SU57Log.Warn("cockpit teardown: " + e.Message); }
        }
    }

    /// <summary>Unit.InitializeUnit postfix: attach the cockpit drivers to an owned Su-57 (key-gated in Attach).</summary>
    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class SU57Patch_CockpitInit
    {
        static bool Prepare() { SU57CockpitConfig.EnsureInitialized(); return true; }

        static void Postfix(Unit __instance)
        {
            try { if (__instance is Aircraft a) SU57Cockpit.Attach(a); }
            catch (Exception e) { SU57Log.WarnOnce("cockpit:init", "cockpit instruments (InitializeUnit) failed: " + e.Message); }
        }
    }
}
