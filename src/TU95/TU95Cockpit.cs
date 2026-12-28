// TU95Cockpit: drivers of the Tu-95 cockpit B art (user ruling U13 "B glass"; R3 contract sec. 3-5): the 6 standby dials (ASI, ADI,
// ALT for the commander and the co-pilot) and the 6 owned pages (CMD / COP PFD, CMD / COP ND, ENGINE, SYS). Patterns: MiG-31BM
// MIG31AnalogInstruments.cs (needles, ADI card), the Tu-160 0.6.0 and Su-34 screens (TU160Screens.cs / SU34Screens.cs), all read-only
// references; skill cockpit-displays.md.
//
// Binding (no part names, no counts): everything lives under Aircraft.cockpit (the cockpit UnitPart). Names come from the generated
// TU95CockpitData.cs (art instruments[], meta.cockpit pages and page rows; tools/make_cockpit.py):
//   * page rows (CmdPfdPage_Cockpit ...): MeshFilter + MeshRenderer, a flat quad with uv 0..1 over the page. The face frame (centre,
//     right = +u, up = +v) and its size are measured from the bundle mesh and must match the art within 1 mm; the page kind comes from
//     the page id (TU95ScreenPages.KindOf), the owner (cmd / cop / both) from the art;
//   * dial pivots: the frame marker GameObject (goName TU95_<id>_NeedlePivot / TU95_<id>_RollPivot), else the parent of the moving row;
//     local Z points into the panel; rest pose captured at bind (baseRot). Needle: localRotation = baseRot x Euler(0, 0, angle - rest).
//     ADI: roll on the pivot, pitch by rebuilding an owned copy of the moving row's mesh (TU95AdiCard; the bundle mesh is never edited).
//   * data (SCREEN-PAGES.md "Data"): flight values as the HUD reads them; per disc RPM (TU95Propulsion discs), torque ratio and fuel
//     flow share (TU95CockpitLogic derivations), turbine power ratio; fuel groups from Aircraft.GetFuelTanks() mapped by part KEY
//     (TU95Names.FuelGroupOf, generated from design.json); gear state; bay doors (Hardpoint.bayDoors, native openAmount) and bay rounds
//     (weapons under the bay hardpoints); the nav target = the first unit of the game's target list (WeaponManager.GetTargetList()).
// Materials (skill cockpit-displays.md "Lit materials"): ONE shared page material for all 6 pages: a runtime copy of a bundle material
// whose shaderKeywords are EXACTLY the native tac-screen set {_EMISSION, _SPECULARHIGHLIGHTS_OFF} (the live tac-screen material itself is
// skipped: its maps are the tac render texture), keywords re-assigned explicitly after the copy, base black, emission = the colour atlas
// x [Screens] Emission (static 0.75, PB-264). Opaque: page quads never overlap (TU95ScreenLayout). Fallback (no such material, or
// [Screens] Material = Unlit): Sprites/Default, then UI/Default (always-included built-in shaders), alpha-blended, same atlas.
// Updates: a 20 Hz tick, only while the cockpit set is drawn (any bound renderer enabled: Aircraft.SetCockpitRenderers) and the cockpit
// part lives; dials every tick (an ADI rebuilt only when pitch / roll changed by >= 0.05 deg), PFD pages every 2nd tick (10 Hz), one
// other page per tick round-robin (ND x 2, ENGINE, SYS: 5 Hz each; TU95CockpitLogic.NextOther); a page mesh is rebuilt only when its
// grid changed. No per-frame allocation after bind. A dead cockpit (detached, disabled, ejected) blanks the pages and parks the needles.
// Failure isolation: a page / data failure blanks the pages only (art quads restored), a dial failure parks the needles only; nothing
// throws into game code; each logged once.
// Switches: [Features] CockpitInstruments (default on), [Screens] Material / Emission, [Debug] LogInstruments.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace TU95Runtime
{
    internal static class TU95CockpitConfig
    {
        internal static ConfigEntry<bool> Switch, LogInstruments;
        internal static ConfigEntry<string> MaterialMode;
        internal static ConfigEntry<float> Emission;
        static bool initialized;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = TU95Plugin.BindSwitch("Features", "CockpitInstruments", true,
                "Tu-95 only: drive the 6 standby dials (ASI, ADI, ALT x 2) and draw the 6 cockpit pages (PFD x 2, ND x 2, ENGINE, SYS). Off = the art's rest pose and dark pages.");
            MaterialMode = TU95Plugin.BindString("Screens", "Material", "Lit",
                "Lit = a copy of a bundle material with the native tac-screen keyword set {_EMISSION, _SPECULARHIGHLIGHTS_OFF} (falls back to Unlit " +
                "when none is found); Unlit = Sprites/Default (then UI/Default).");
            Emission = TU95Plugin.BindFloat("Screens", "Emission", 0.75f,
                "Static page emission (linear, 0.1-2; NaN -> 0.75). The native tac screen runs 2.0 by day and 0.5 at night; 0.75 read well at day and dusk on PB-264.");
            LogInstruments = TU95Plugin.BindSwitch("Debug", "LogInstruments", false,
                "Every 10 s while the cockpit is drawn: one TU95_COCKPIT line with native vs shown values, dial angles and the per-tick cost.");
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

    public sealed class TU95Cockpit : MonoBehaviour
    {
        sealed class Dial
        {
            public int i, source, kind; public Transform pivot; public Quaternion baseRot; public MeshRenderer moving;
            public TU95AdiCard card; public MeshFilter filter; public Mesh original, live; public Matrix4x4 toRenderer;
            public float lastPitch = float.NaN, lastRoll = float.NaN, cardPitch = float.NaN, shown = float.NaN;
        }

        sealed class Screen
        {
            public string id; public int kind, owner; public MeshFilter filter; public MeshRenderer renderer; public Mesh original, live;
            public Material originalMat; public Vector3 centre, right, up; public float w, h; public bool flip;
            public TU95ScreenGrid grid, last; public bool everBuilt; public int quads;
        }

        const float TickSeconds = .05f, LogSeconds = 10f, BayCountSeconds = 1f;
        static Texture2D atlas; static Material litMat, unlitMat; static string litFrom; static bool atlasFailed;
        static readonly AccessTools.FieldRef<BayDoor, float> DoorOpen = TU95Reflect.Field<BayDoor, float>("openAmount");

        Aircraft aircraft; UnitPart cockpitPart;
        readonly List<Dial> dials = new List<Dial>();
        readonly List<Screen> screens = new List<Screen>();
        int[] screenKinds = new int[0];
        readonly List<Renderer> gate = new List<Renderer>();
        readonly TU95ScreenData data = new TU95ScreenData();
        readonly List<IEngine> engines = new List<IEngine>();
        readonly List<Action> failHandlers = new List<Action>();
        // fuel tanks (by group), bay doors, bay hardpoints
        FuelTank[] tanks = new FuelTank[0]; int[] tankGroup = new int[0]; float[] tankKg = new float[0];
        BayDoor[] doors = new BayDoor[0]; float[] doorOpen = new float[0];
        Transform[] bayPoints = new Transform[0];
        readonly List<Weapon> weaponScratch = new List<Weapon>();
        readonly TU95FuelFlowMeter flow = new TU95FuelFlowMeter();
        readonly float[] engPower = new float[TU95ScreenData.Engines];
        float nextTick, nextLog, nextBayCount, gMax; int otherCursor, ticks; bool wasDead, screensFailed, dialsFailed;
        // per-frame work buffers (no allocation after bind)
        readonly float[] qxy = new float[TU95ScreenLayout.MaxVerts * 2], quv = new float[TU95ScreenLayout.MaxVerts * 2];
        readonly int[] qidx = new int[TU95ScreenLayout.MaxIndices];
        readonly Vector3[] sv = new Vector3[TU95ScreenLayout.MaxVerts], sn = new Vector3[TU95ScreenLayout.MaxVerts];
        readonly Vector2[] suv = new Vector2[TU95ScreenLayout.MaxVerts];
        Vector3[] av; Vector2[] auv; Vector3[] an; Vector4[] at;
        readonly Stopwatch watch = new Stopwatch(); double costMs, peakMs; int costTicks;

        // ------------------------------------------------------------------ bind
        internal static void Attach(Aircraft a)
        {
            TU95CockpitConfig.EnsureInitialized();
            if (!TU95Plugin.On(TU95CockpitConfig.Switch) || !TU95Plugin.IsOwned(a) || a.cockpit == null) return;
            if (a.GetComponent<TU95Cockpit>()) return;
            var c = a.gameObject.AddComponent<TU95Cockpit>();
            try { c.Bind(a); }
            catch (Exception e) { TU95Log.Error("cockpit instruments did not bind; dials and pages stay as built: " + e); Destroy(c); }
        }

        void Bind(Aircraft a)
        {
            aircraft = a; cockpitPart = a.cockpit;
            var names = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var dup = new HashSet<string>(StringComparer.Ordinal);
            var want = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in TU95CockpitData.DialFrameGo) want.Add(n);
            foreach (var n in TU95CockpitData.DialMovingRow) want.Add(n);
            foreach (var n in TU95CockpitData.PageRow) want.Add(n);
            foreach (var t in cockpitPart.GetComponentsInChildren<Transform>(true))
            {
                if (!want.Contains(t.name)) continue;
                if (names.ContainsKey(t.name)) dup.Add(t.name); else names.Add(t.name, t);
            }
            foreach (var d in dup) names.Remove(d);
            if (dup.Count > 0) TU95Log.Warn("cockpit: names found more than once (not bound): " + string.Join(", ", dup));
            try { BindDials(names); } catch (Exception e) { dialsFailed = true; RestoreDials(); dials.Clear(); TU95Log.Error("cockpit dials not bound; they stay at rest: " + e); }
            try { BindScreens(names); BindSources(); } catch (Exception e) { ScreensFail("not bound", e); }
            TU95Log.Info("cockpit B: " + dials.Count + " of " + TU95CockpitData.DialId.Length + " standby dials, " + screens.Count + " of " + TU95CockpitData.PageRow.Length +
                " pages bound (material " + (screens.Count > 0 ? (litFrom ?? "unlit") : "-") + "; fuel tanks " + tanks.Length + ", bay doors " + doors.Length +
                ", bay hardpoints " + bayPoints.Length + "; cockpit records " + TU95CockpitData.CockpitSha256.Substring(0, 8) + ").");
        }

        void BindSources()
        {
            // engines (R1a RV3): the four TurbineEngines BY PART KEY (TU95Names.EngineCoreKeys, engine 1..4), never by aircraft.engines order
            var map = TU95AircraftController.Get(aircraft)?.Parts ?? new TU95PartMap(aircraft);
            for (int i = 0; i < TU95Names.EngineCount && i < TU95ScreenData.Engines; i++)
            {
                var core = map.Find(TU95Names.EngineCoreKeys[i]);
                IEngine eng = core != null ? core.GetComponentInChildren<TurbineEngine>(true) : null;
                if (eng == null) { var nac = map.Find(TU95Names.EngineNacelleKeys[i]); eng = nac != null ? nac.GetComponentInChildren<TurbineEngine>(true) : null; }
                engines.Add(eng);
                if (eng == null) { TU95Log.WarnOnce("cockpit:engine:" + i, "cockpit: no TurbineEngine on " + TU95Names.EngineCoreKeys[i] + "; engine " + (i + 1) + " reads OFF."); failHandlers.Add(null); continue; }
                int k = i; Action h = () => data.EngFail[k] = true;
                eng.OnEngineDisable += h; failHandlers.Add(h);
            }
            // fuel tanks -> group by part KEY (TU95Names.FuelGroupOf, generated from design.json fuel.tanks); capacity from the native tank
            var tl = new List<FuelTank>(); var gl = new List<int>(); int unmapped = 0;
            var native = aircraft.GetFuelTanks();
            if (native != null)
                foreach (var t in native)
                {
                    if (!t) continue;
                    int g = TU95Names.FuelGroupOf(TU95Names.KeyOf(t.gameObject.name));
                    if (g < 0) unmapped++;
                    tl.Add(t); gl.Add(g);
                    if (g >= 0 && g < TU95ScreenData.FuelGroups) data.FuelGroupCapKg[g] += t.GetCapacity();
                }
            tanks = tl.ToArray(); tankGroup = gl.ToArray(); tankKg = new float[tanks.Length];
            if (unmapped > 0) TU95Log.Warn("cockpit SYS: " + unmapped + " fuel tank(s) carry no design tank key; they count in the total only.");
            // bay doors and bay hardpoints (Hardpoint.bayDoors; the drum count = weapons loaded under those hardpoints)
            var dl = new List<BayDoor>(); var pl = new List<Transform>();
            var sets = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
            if (sets != null)
                foreach (var s in sets)
                {
                    if (s?.hardpoints == null) continue;
                    foreach (var hp in s.hardpoints)
                    {
                        if (hp?.bayDoors == null || hp.bayDoors.Length == 0) continue;
                        if (hp.transform && !pl.Contains(hp.transform)) pl.Add(hp.transform);
                        foreach (var d in hp.bayDoors) if (d && !dl.Contains(d)) dl.Add(d);
                    }
                }
            doors = DoorOpen != null ? dl.ToArray() : new BayDoor[0]; doorOpen = new float[doors.Length]; bayPoints = pl.ToArray();
            if (dl.Count > 0 && DoorOpen == null) TU95Log.Warn("cockpit SYS: BayDoor.openAmount not readable; BAY shows ----.");
        }

        void BindDials(Dictionary<string, Transform> names)
        {
            for (int i = 0; i < TU95CockpitData.DialId.Length; i++)
            {
                string id = TU95CockpitData.DialId[i];
                names.TryGetValue(TU95CockpitData.DialMovingRow[i], out var mt);
                names.TryGetValue(TU95CockpitData.DialFrameGo[i], out var pivot);
                var moving = mt ? mt.GetComponent<MeshRenderer>() : null;
                if (!pivot && mt) pivot = mt.parent;
                if (!pivot || !moving || !moving.transform.IsChildOf(pivot)) { TU95Log.Warn("cockpit dial " + id + ": pivot or moving row missing; stays at rest."); continue; }
                var d = new Dial { i = i, source = TU95InstrumentMath.SourceOf(TU95CockpitData.DialSource[i]), kind = TU95CockpitData.DialKind[i], pivot = pivot, baseRot = pivot.localRotation, moving = moving };
                if (d.kind == 1)
                {
                    d.filter = moving.GetComponent<MeshFilter>(); d.original = d.filter ? d.filter.sharedMesh : null;
                    if (!d.original || !d.original.isReadable) { TU95Log.Warn("cockpit dial " + id + ": ADI mesh missing or not readable; roll only."); }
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
                        d.card = new TU95AdiCard();
                        if (!d.card.Bind(x, y, z, u, vv, tris, TU95CockpitData.DialAperture[i], out string why)) { TU95Log.Warn("cockpit ADI " + id + " card not bound (" + why + "); roll only."); d.card = null; }
                        else
                        {
                            d.live = new Mesh { name = m.name + "_TU95Live" }; d.live.MarkDynamic(); d.live.subMeshCount = tris.Length;
                            if (av == null) { av = new Vector3[TU95AdiCard.MaxVerts]; auv = new Vector2[TU95AdiCard.MaxVerts]; an = new Vector3[TU95AdiCard.MaxVerts]; at = new Vector4[TU95AdiCard.MaxVerts]; }
                            d.filter.sharedMesh = d.live;
                        }
                    }
                }
                dials.Add(d); gate.Add(moving);
            }
        }

        void BindScreens(Dictionary<string, Transform> names)
        {
            for (int i = 0; i < TU95CockpitData.PageRow.Length; i++)
            {
                string id = TU95CockpitData.PageId[i];
                int kind = TU95ScreenPages.KindOf(id);
                if (kind < 0) { TU95Log.Warn("cockpit page " + id + ": no page kind; dark."); continue; }
                if (!names.TryGetValue(TU95CockpitData.PageRow[i], out var t)) { TU95Log.Warn("cockpit page " + id + ": row " + TU95CockpitData.PageRow[i] + " missing; dark."); continue; }
                var f = t.GetComponent<MeshFilter>(); var r = t.GetComponent<MeshRenderer>();
                if (!f || !r || !f.sharedMesh || !f.sharedMesh.isReadable) { TU95Log.Warn("cockpit page " + id + ": no readable content quad; dark."); continue; }
                var s = new Screen { id = id, kind = kind, owner = TU95CockpitData.PageOwner[i], filter = f, renderer = r, original = f.sharedMesh, originalMat = r.sharedMaterial,
                    grid = TU95ScreenPages.NewGrid(kind), last = TU95ScreenPages.NewGrid(kind) };
                if (!Face(s.original, out s.centre, out s.right, out s.up, out s.w, out s.h, out s.flip))
                { TU95Log.Warn("cockpit page " + id + ": content quad has no uv 0..1 corners; dark."); continue; }
                float dw = Mathf.Abs(s.w * 1000f - TU95CockpitData.PageWidthMm[i]), dh = Mathf.Abs(s.h * 1000f - TU95CockpitData.PageHeightMm[i]);
                if (dw > 1f || dh > 1f)
                { TU95Log.Warn("cockpit page " + id + ": face " + (s.w * 1000f).ToString("F1", CultureInfo.InvariantCulture) + " x " + (s.h * 1000f).ToString("F1", CultureInfo.InvariantCulture) + " mm differs from the art; dark."); continue; }
                screens.Add(s);
            }
            screenKinds = new int[screens.Count];
            for (int i = 0; i < screens.Count; i++) screenKinds[i] = screens[i].kind;
            if (screens.Count == 0) return;
            var mat = PageMaterial(cockpitPart.transform);
            if (!mat) { screens.Clear(); screenKinds = new int[0]; TU95Log.Error("cockpit pages: no usable material (lit copy, Sprites/Default, UI/Default); pages stay dark."); return; }
            foreach (var s in screens)
            {
                s.live = new Mesh { name = s.id + "_TU95Page" }; s.live.MarkDynamic();
                s.live.bounds = new Bounds(s.centre, new Vector3(Mathf.Abs(s.right.x) * s.w + Mathf.Abs(s.up.x) * s.h, Mathf.Abs(s.right.y) * s.w + Mathf.Abs(s.up.y) * s.h, Mathf.Abs(s.right.z) * s.w + Mathf.Abs(s.up.z) * s.h) + Vector3.one * .01f);
                s.filter.sharedMesh = s.live; s.renderer.sharedMaterial = mat;   // ONE shared page material for all pages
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
                if ((uv[i] - new Vector2(0f, 0f)).sqrMagnitude < 1e-6f) o = i;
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
            bool wantLit = !string.Equals(TU95CockpitConfig.MaterialMode?.Value, "Unlit", StringComparison.OrdinalIgnoreCase);
            if (wantLit && litMat) return litMat;
            if (!wantLit && unlitMat) return unlitMat;
            if (wantLit)
            {
                litMat = LitCopy(own);
                if (litMat) return litMat;
                TU95Log.Warn("cockpit pages: no bundle material with exactly {_EMISSION, _SPECULARHIGHLIGHTS_OFF}; unlit fallback.");
            }
            if (unlitMat) return unlitMat;
            foreach (var name in new[] { "Sprites/Default", "UI/Default" })
            {
                var sh = Shader.Find(name); if (!sh || !sh.isSupported) continue;
                unlitMat = new Material(sh) { name = "TU95_ScreenPage_Unlit", mainTexture = atlas, color = Color.white, hideFlags = HideFlags.DontUnloadUnusedAsset };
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
            // own cockpit renderers first (the builder's TU95_InstrumentLit, the native tac screen), then any loaded material
            Material template = null;
            foreach (var r in own.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.sharedMaterials) if (Usable(m)) { template = m; break; }
                if (template) break;
            }
            if (!template) foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (Usable(m)) { template = m; break; }
            if (!template) return null;
            var c = new Material(template) { name = "TU95_ScreenPage_Lit", hideFlags = HideFlags.DontUnloadUnusedAsset };
            foreach (var p in new[] { "_BaseMap", "_MainTex", "_EmissionMap" })
                if (c.HasProperty(p)) { c.SetTexture(p, atlas); c.SetTextureScale(p, Vector2.one); c.SetTextureOffset(p, Vector2.zero); }
            foreach (var p in new[] { "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap", "_ParallaxMap", "_DetailAlbedoMap", "_DetailNormalMap" })
                if (c.HasProperty(p)) c.SetTexture(p, null);
            foreach (var p in new[] { "_BaseColor", "_Color" }) if (c.HasProperty(p)) c.SetColor(p, Color.black);
            foreach (var p in new[] { "_Smoothness", "_Glossiness", "_Metallic" }) if (c.HasProperty(p)) c.SetFloat(p, 0f);
            float e = TU95CockpitConfig.EmissionValue;
            if (c.HasProperty("_EmissionColor")) c.SetColor("_EmissionColor", new Color(e, e, e, 1f));
            c.shaderKeywords = TU95CockpitLogic.NativeTacKeywords();   // new Material(template) copies the template's keywords: assign exactly
            litFrom = "lit copy of " + template.name + " (" + template.shader.name + ", " + string.Join(" ", c.shaderKeywords) + ")";
            return c;
        }

        static bool Usable(Material m)
        {
            if (!m || !m.shader || !TU95CockpitLogic.IsNativeTacKeywordSet(m.shaderKeywords)) return false;
            // the live tac screen is skipped (its emission map is the tac render texture); a copy needs a plain textured template
            return !(m.mainTexture is RenderTexture) && !(m.HasProperty("_EmissionMap") && m.GetTexture("_EmissionMap") is RenderTexture);
        }

        static bool EnsureAtlas()
        {
            if (atlas) return true;
            if (atlasFailed) return false;
            try
            {
                var px = TU95ScreenFont.BuildAtlas();
                atlas = new Texture2D(TU95ScreenFont.AtlasWidth, TU95ScreenFont.AtlasHeight, TextureFormat.RGBA32, true, false)
                { name = "TU95_ScreenAtlas", filterMode = FilterMode.Trilinear, anisoLevel = 4, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
                atlas.SetPixelData(px, 0);
                atlas.Apply(true, true);
                return true;
            }
            catch (Exception e) { atlasFailed = true; TU95Log.Error("cockpit page atlas not built; pages stay dark: " + e); return false; }
        }

        // ------------------------------------------------------------------ update
        void Update()
        {
            if (!aircraft || Time.time < nextTick) return;
            nextTick = Time.time + TickSeconds;
            if (!CockpitDrawn()) return;
            watch.Reset(); watch.Start();
            bool dead = Dead();
            if (!dialsFailed && dials.Count > 0)
            {
                try { UpdateDials(dead); }
                catch (Exception e) { dialsFailed = true; TU95Log.Error("cockpit dials stopped; needles parked at rest: " + e); try { RestoreDials(); } catch { } }
            }
            if (!screensFailed && screens.Count > 0)
            {
                try
                {
                    Read(dead);
                    if (dead != wasDead || !screens[0].everBuilt) { foreach (var s in screens) BuildScreen(s); }
                    else
                    {
                        if (TU95CockpitLogic.PfdTick(ticks)) foreach (var s in screens) if (s.kind == TU95ScreenPages.Pfd) BuildScreen(s);
                        int o = TU95CockpitLogic.NextOther(screenKinds, ref otherCursor);
                        if (o >= 0) BuildScreen(screens[o]);
                    }
                }
                catch (Exception e) { ScreensFail("stopped", e); }
            }
            wasDead = dead; ticks++;
            watch.Stop(); double ms = watch.Elapsed.TotalMilliseconds; costMs += ms; costTicks++; if (ms > peakMs) peakMs = ms;
            if (TU95CockpitConfig.LogInstruments != null && TU95CockpitConfig.LogInstruments.Value && Time.time >= nextLog) { nextLog = Time.time + LogSeconds; LogLine(); }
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
            if (dead) { flow.Reset(); return; }
            var tf = aircraft.transform; var gp = aircraft.GlobalPosition(); float alt = gp.y;
            d.SpeedKmh = aircraft.speed * 3.6f; d.AltM = alt; d.RadarAltM = aircraft.radarAlt;
            float a = LevelInfo.GetSpeedOfSound(alt); d.Mach = a > 1f ? aircraft.speed / a : float.NaN;
            var rb = aircraft.CockpitRB();
            Vector3 vel = rb ? rb.linearVelocity : tf.forward * aircraft.speed;
            d.ClimbMs = vel.y; d.HeadingDeg = tf.eulerAngles.y;
            d.PitchDeg = -TU95InstrumentMath.Signed(tf.eulerAngles.x); d.RollDeg = -TU95InstrumentMath.Signed(tf.eulerAngles.z);   // nose up +, right bank +
            d.G = Vector3.Dot(aircraft.accel + Vector3.up, tf.up); if (d.G > gMax) gMax = d.G; d.GMax = gMax;
            d.GroundKmh = new Vector2(vel.x, vel.z).magnitude * 3.6f; d.TrackDeg = TU95InstrumentMath.Wrap(Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg, 360f);
            // nav: the game's current target (first unit of the target list)
            d.NavValid = false;
            var targets = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
            if (targets != null)
                for (int i = 0; i < targets.Count; i++)
                {
                    var u = targets[i]; if (!u || u.disabled) continue;
                    var tp = u.GlobalPosition();
                    d.NavBearingDeg = TU95CockpitLogic.Bearing(gp.x, gp.z, tp.x, tp.z); d.NavRangeKm = TU95CockpitLogic.RangeKm(gp.x, gp.z, tp.x, tp.z); d.NavValid = true;
                    break;
                }
            // fuel: native total, tank groups, measured flow
            d.FuelKg = aircraft.GetFuelQuantity(); d.FuelFraction = aircraft.GetFuelLevel();
            for (int i = 0; i < tanks.Length; i++) tankKg[i] = tanks[i] ? tanks[i].fuelMass : 0f;
            TU95CockpitLogic.SumFuelGroups(tankKg, tankGroup, tanks.Length, d.FuelGroupKg);
            d.FuelGroupsValid = tanks.Length > 0;
            d.FuelFlowKgH = flow.Update(Time.time, d.FuelKg);
            // engines: per disc RPM and torque ratio, turbine power, fuel flow share
            float thr = 0f, max = 0f;
            for (int i = 0; i < engines.Count; i++) if (engines[i] != null) { thr += engines[i].GetThrust(); max += engines[i].GetMaxThrust(); }
            d.Throttle = max > 0f ? thr / max : 0f;
            var prop = TU95AircraftController.Get(aircraft)?.Propulsion;
            for (int i = 0; i < TU95ScreenData.Engines; i++)
            {
                d.EngValid[i] = EngineOk(i);
                var pe = prop?.GetEngine(i);
                var turbine = i < engines.Count ? engines[i] as TurbineEngine : null;
                float maxPower = turbine ? turbine.GetMaxPower() : 0f;
                d.EngPower[i] = d.EngValid[i] && turbine && maxPower > 0f ? Mathf.Clamp01(turbine.GetPower() / maxPower) : 0f;
                engPower[i] = d.EngPower[i];
                d.Feathered[i] = pe != null && pe.Feathered;
                int nd = pe != null ? pe.Discs.Length : 0;
                for (int j = 0; j < TU95ScreenData.DiscsPerEngine; j++)
                {
                    int k = i * TU95ScreenData.DiscsPerEngine + j;
                    var disc = j < nd ? pe.Discs[j] : null; var p = disc?.Prop;
                    d.DiscValid[k] = p;
                    d.DiscRpm[k] = p ? p.GetRPMRatio() : 0f;
                    d.DiscTorque[k] = p ? TU95CockpitLogic.TorqueRatio(p.GetPowerAvailable(), nd > 0 ? maxPower / nd : 0f, d.DiscRpm[k]) : 0f;
                }
            }
            TU95CockpitLogic.SplitFuelFlow(d.FuelFlowKgH, engPower, d.EngValid, d.EngFuelFlowKgH);
            // gear, bay doors, bay rounds (1 Hz)
            var gs = aircraft.gearState;
            d.Gear = gs == LandingGear.GearState.LockedExtended ? 1 : gs == LandingGear.GearState.Extending || gs == LandingGear.GearState.Retracting ? 2 : 0;
            if (DoorOpen != null) for (int i = 0; i < doors.Length; i++) doorOpen[i] = doors[i] ? DoorOpen(doors[i]) : float.NaN;
            d.BayDoors = TU95CockpitLogic.DoorState(doorOpen, doors.Length);
            if (Time.time >= nextBayCount)
            {
                nextBayCount = Time.time + BayCountSeconds;
                int rounds = 0;
                for (int i = 0; i < bayPoints.Length; i++)
                {
                    if (!bayPoints[i]) continue;
                    bayPoints[i].GetComponentsInChildren(true, weaponScratch);
                    for (int k = 0; k < weaponScratch.Count; k++) if (weaponScratch[k]) rounds += Math.Max(0, weaponScratch[k].GetAmmoLoaded());
                }
                weaponScratch.Clear();
                d.BayRounds = bayPoints.Length > 0 ? rounds : -1;
            }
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
                    if (float.IsNaN(d.lastRoll) || Mathf.Abs(TU95InstrumentMath.Signed(roll - d.lastRoll)) >= .05f)
                    { d.lastRoll = roll; d.pivot.localRotation = d.baseRot * Quaternion.Euler(0f, 0f, TU95InstrumentMath.Roll(roll)); }
                    d.lastPitch = pitch; d.shown = TU95InstrumentMath.Signed(pitch);
                    // the pitch card (mesh rebuild) alternates between the two ADIs: 10 Hz each, one rebuild per tick at most
                    if (d.card != null && (float.IsNaN(d.cardPitch) || dead != wasDead || TU95CockpitLogic.AdiCardTick(ticks, TU95CockpitData.DialOwner[i]))
                        && (float.IsNaN(d.cardPitch) || Mathf.Abs(TU95InstrumentMath.Signed(pitch - d.cardPitch)) >= .05f))
                    { d.cardPitch = pitch; BuildCard(d, TU95InstrumentMath.Horizon(pitch, TU95CockpitData.DialAperture[i], TU95CockpitData.DialPitchWindow[i])); }
                }
                else
                {
                    float v = dead ? TU95CockpitData.DialMin[i] : TU95InstrumentMath.Read(d.source, aircraft.speed, alt);
                    float ang = TU95InstrumentMath.Needle(v, TU95CockpitData.DialMin[i], TU95CockpitData.DialMax[i], TU95CockpitData.DialStartDeg[i], TU95CockpitData.DialSweepDeg[i], TU95CockpitData.DialWrap[i], out _);
                    if (float.IsNaN(ang)) continue;
                    d.pivot.localRotation = d.baseRot * Quaternion.Euler(0f, 0f, TU95InstrumentMath.PivotTurn(ang, TU95CockpitData.DialRestDeg[i]));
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

        void BuildScreen(Screen s)
        {
            if (!s.live) return;
            TU95ScreenPages.Draw(s.grid, s.kind, s.owner, data);
            if (s.everBuilt && TU95CockpitLogic.SameGrid(s.grid, s.last)) return;
            Array.Copy(s.grid.Ch, s.last.Ch, s.grid.Ch.Length); Array.Copy(s.grid.Col, s.last.Col, s.grid.Col.Length);
            int q = TU95ScreenLayout.Build(s.grid, s.w, s.h, qxy, quv, qidx);
            var normal = Vector3.Cross(s.right, s.up).normalized; if (s.flip) normal = -normal;
            for (int k = 0; k < q * 4; k++)
            {
                sv[k] = s.centre + s.right * qxy[2 * k] + s.up * qxy[2 * k + 1];
                suv[k] = new Vector2(quv[2 * k], quv[2 * k + 1]);
                sn[k] = -normal;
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
            TU95Log.Error("cockpit pages " + what + "; pages restored to the art quads (dials keep running): " + e);
            try { RestoreScreens(); } catch { }
            screens.Clear(); screenKinds = new int[0];
        }

        void RestoreScreens()
        {
            foreach (var s in screens)
            {
                if (s.filter && s.original && s.filter.sharedMesh == s.live) s.filter.sharedMesh = s.original;
                if (s.renderer && s.originalMat) s.renderer.sharedMaterial = s.originalMat;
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
            int n = Math.Max(1, costTicks);
            string q = "";
            foreach (var s in screens) q += " " + s.id + "/" + s.quads + "q";
            string dl = "";
            foreach (var x in dials) dl += " " + TU95CockpitData.DialId[x.i] + "=" + x.shown.ToString("0.##", ic) + (x.kind == 1 ? "/roll " + TU95InstrumentMath.Signed(x.lastRoll).ToString("0.#", ic) : "");
            string fg = "";
            for (int g = 0; g < TU95ScreenData.FuelGroups; g++) fg += (g > 0 ? "/" : "") + d.FuelGroupKg[g].ToString("0", ic);
            TU95Log.Info("TU95_COCKPIT t=" + Time.time.ToString("F1", ic) + (d.Valid ? "" : " DEAD") + " cost=" + (costMs / n).ToString("0.0000", ic) + "ms/tick peak=" + peakMs.ToString("0.0000", ic) +
                "ms ticks=" + ticks + " | native spd=" + d.SpeedKmh.ToString("0", ic) + "km/h alt=" + d.AltM.ToString("0", ic) + "m hdg=" + d.HeadingDeg.ToString("0", ic) +
                " pitch=" + d.PitchDeg.ToString("0.0", ic) + " roll=" + d.RollDeg.ToString("0.0", ic) + " mach=" + d.Mach.ToString("0.00", ic) + " g=" + d.G.ToString("0.0", ic) +
                " fuel=" + d.FuelKg.ToString("0", ic) + "kg groups=" + fg + " ff=" + d.FuelFlowKgH.ToString("0", ic) + "kg/h rpm=" + d.DiscRpm[0].ToString("0.00", ic) + "/" + d.DiscRpm[2].ToString("0.00", ic) + "/" +
                d.DiscRpm[4].ToString("0.00", ic) + "/" + d.DiscRpm[6].ToString("0.00", ic) + " tq=" + d.DiscTorque[0].ToString("0.00", ic) + " pwr=" + d.EngPower[0].ToString("0.00", ic) +
                " gear=" + d.Gear + " bay=" + d.BayDoors + " rounds=" + d.BayRounds + " nav=" + (d.NavValid ? d.NavBearingDeg.ToString("0", ic) + "/" + d.NavRangeKm.ToString("0.0", ic) + "km" : "-") +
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
            catch (Exception e) { TU95Log.Warn("cockpit teardown: " + e.Message); }
        }
    }

    /// <summary>Unit.InitializeUnit postfix: attach the cockpit drivers to an owned Tu-95 (key-gated in Attach).</summary>
    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class TU95Patch_CockpitInit
    {
        static bool Prepare() { TU95CockpitConfig.EnsureInitialized(); return true; }

        static void Postfix(Unit __instance)
        {
            try { if (__instance is Aircraft a) TU95Cockpit.Attach(a); }
            catch (Exception e) { TU95Log.WarnOnce("cockpit:init", "cockpit instruments (InitializeUnit) failed: " + e.Message); }
        }
    }
}
