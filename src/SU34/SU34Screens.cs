// SU34Screens (RUNTIME.md feature 11; port of Tu-160 TU160Screens.cs 0.6.0): the runtime MFD faces, part of the SU34Instruments reader.
// The builder leaves one pivot per screen under SU34_Instruments named "SU34I|screen|<id>|<Page>|-1|0|0||<w>,<h>,<page>" whose renderer is a
// flat content quad 2 mm over the recessed face (cockpit set). Each screen gets an owned dynamic mesh and one shared material: the built-in
// "Sprites/Default" shader (fallback "UI/Default"; [Debug] ScreensShader or env SU34_SCREENS_SHADER first) with the generated glyph atlas
// (SU34ScreenAtlas). Pages (SU34ScreenPages.cs, pure C#) emit vertex-coloured, clipped quads; sRGB colours converted to linear, unlit.
// Updates: the 20 Hz tick refreshes the data and marks screens due by page (SU34ScreenPages.Every, phases staggered); due screens are built
// over the following frames within SU34Config.Cockpit.ScreenBudgetMs (0.12 ms) per frame (at least one per frame), only while the cockpit set
// is drawn; a dead cockpit blanks every screen; a screen failure never stops the needles (screens go dark). No per-frame allocation.
// Pedestal ("ped" page): ENG/SYS <-> DMG by SU34PedCycleLogic (DMG held 15 s after a part's state worsens; alternating 8 s while damaged).
// R2a: concept B standby LCDs (95 x 85): "stbycas" (pilot, with the CAS band) and "stby" (WSO); attitude pages (PFD, STBY) build first.
// R1 fix C3: screen nodes are parsed / validated with the instrument nodes (SU34NodeSpec; a malformed one is skipped, never fatal); each
// screen binds and builds in its own try: a failing screen is restored (original mesh + material from the SU34SwapLedger) and dropped
// (DropScreen) while the others run; ScreensFail (shared data / material errors) restores and drops all screens; the needles never stop.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace SU34Runtime
{
    // R4 (R2a): the instrument enums live in SU34RuntimeLogic.cs (offline-tested name lists without the Count sentinel)
    using Kind = SU34GaugeKind;
    using S = SU34GaugeSource;
    using Lt = SU34GaugeLight;
    public sealed partial class SU34Instruments
    {
        sealed class Mfd
        {
            public string id; public int page, every, phase; public float w, h; public Transform pivot; public MeshFilter filter; public MeshRenderer renderer;
            public Mesh original, mesh; public Material originalMat; public Bounds bounds; public int verts; public bool due, failed;
        }

        static readonly string[] WarnKey = { "Fire", "EngFail", "LowAlt", "Gear", "AoACrit", "OverG", "CabinDmg", "HydFail", "FuelLow", "WingDmg", "TailDmg", "FuseDmg", "FuelLeak", "EngDmg", "Brake" };
        static ScreenCanvas canvas; static Vector3[] sVerts; static Vector2[] sUv; static Color32[] sCol; static readonly byte[] lin = new byte[256];
        static Material screenMat; static Texture2D screenTex; static string screenShader; static bool screenTried;
        readonly List<Mfd> screens = new List<Mfd>();
        readonly ScreenData sd = new ScreenData();
        readonly int[] lastState = new int[SU34Names.PlanCount];
        float lastRise = float.NaN;
        readonly System.Diagnostics.Stopwatch screenWatch = new System.Diagnostics.Stopwatch();
        int screenTick, screenBuilds, screenFrame0 = -1, screenNext; double screenMs, screenPeak, firstBuildMs = -1;

        void ScreensFail(string what, Exception e)
        {
            SU34Log.Error("screens " + what + "; screens stay dark: " + e);
            try { ScreensDestroy(); } catch { }
            screens.Clear();
        }

        /// <summary>C3: one screen failed: its original mesh / material go back and it is dropped; the other screens and the needles carry on.</summary>
        void DropScreen(Mfd s, string what, Exception e)
        {
            s.failed = true; s.due = false;
            SU34Log.WarnOnce("screens:drop:" + s.id, "screen " + s.id + " " + what + "; that screen stays dark: " + e.Message);
            UndoTarget(s.filter, s.renderer);
        }

        void RemoveFailedScreens()
        {
            int before = screens.Count;
            screens.RemoveAll(x => x.failed);
            if (screens.Count != before) screenNext = screens.Count > 0 ? screenNext % screens.Count : 0;
        }

        bool AnyScreenDrawn()
        {
            for (int i = 0; i < screens.Count; i++) if (screens[i].renderer != null && screens[i].renderer.enabled) return true;
            return false;
        }

        void BindScreens()
        {
            if (screens.Count == 0) return;
            try { BindScreensCore(); }
            catch (Exception e) { ScreensFail("did not bind", e); }
        }

        void BindScreensCore()
        {
            if (!EnsureScreenMaterial())
            {
                SU34Log.Error("screens: no usable unlit vertex-colour shader (Sprites/Default, UI/Default); screens stay dark");
                screens.Clear(); return;
            }
            for (int i = 0; i < screens.Count; i++)
            {
                var s = screens[i];
                try
                {
                    s.every = SU34ScreenPages.Every[s.page]; s.phase = i % s.every;
                    s.original = s.filter.sharedMesh; s.originalMat = s.renderer.sharedMaterial;
                    s.mesh = new Mesh { name = s.id + "_Live" }; s.mesh.MarkDynamic(); owned.Add(s.mesh);
                    s.bounds = new Bounds(Vector3.zero, new Vector3(s.w, s.h, .01f));
                    s.mesh.bounds = s.bounds;
                    meshLedger.Record(s.filter, s.original); matLedger.Record(s.renderer, s.originalMat);   // C3: originals back on drop / destroy
                    s.filter.sharedMesh = s.mesh; s.renderer.sharedMaterial = screenMat;
                    s.renderer.shadowCastingMode = ShadowCastingMode.Off; s.renderer.receiveShadows = false;
                }
                catch (Exception e) { DropScreen(s, "did not bind", e); }
            }
            RemoveFailedScreens();
            if (screens.Count == 0) { SU34Log.Error("screens: no screen bound; screens stay dark"); return; }
            for (int i = 0; i < lastState.Length; i++) lastState[i] = SU34PlanLogic.PIntact;
            var ids = new string[screens.Count]; for (int i = 0; i < ids.Length; i++) ids[i] = screens[i].id + ":" + SU34ScreenPages.Names[screens[i].page];
            SU34Log.Info("screens bound: " + screens.Count + " (" + string.Join(", ", ids) + "), shader " + screenShader + ".");
        }

        static bool EnsureScreenMaterial()
        {
            if (screenMat != null) return true;
            if (screenTried) return false;
            screenTried = true;
            Shader sh = null; string which = null;
            string forced = Environment.GetEnvironmentVariable("SU34_SCREENS_SHADER");
            string cfg = ShaderConfig != null ? ShaderConfig.Value : null;
            foreach (var name in new[] { forced, cfg, "Sprites/Default", "UI/Default" })
            {
                if (string.IsNullOrEmpty(name)) continue;
                var s = Shader.Find(name); if (s != null && s.isSupported) { sh = s; which = name; break; }
            }
            if (sh == null) return false;
            var data = Convert.FromBase64String(SU34ScreenAtlas.Data);
            int w = SU34ScreenAtlas.Width, h = SU34ScreenAtlas.Height, n = w * h, p = 0;
            var px = new Color32[n];
            foreach (var b in data)
            {
                int run = 1; byte lv;
                if (b < 16) lv = (byte)(b * 17);
                else if (b < 136) { run = b - 15; lv = 0; }
                else { run = b - 135; lv = 255; }
                for (int k = 0; k < run && p < n; k++, p++) { int row = p / w, col = p % w; px[(h - 1 - row) * w + col] = new Color32(255, 255, 255, lv); }
            }
            if (p != n) throw new InvalidOperationException("Screen atlas decodes to " + p + " of " + n + " pixels");
            screenTex = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "SU34_ScreenAtlas", filterMode = FilterMode.Trilinear, anisoLevel = 4, wrapMode = TextureWrapMode.Clamp };
            screenTex.SetPixels32(px); screenTex.Apply(true, true);
            screenMat = new Material(sh) { name = "SU34_Screens", mainTexture = screenTex, color = Color.white };
            if (screenMat.HasProperty("_RendererColor")) screenMat.SetColor("_RendererColor", Color.white);
            if (screenMat.HasProperty("_Flip")) screenMat.SetVector("_Flip", Vector4.one);
            screenMat.SetFloat("unity_GUIZTestMode", (float)CompareFunction.LessEqual);
            screenMat.SetVector("_TextureSampleAdd", Vector4.zero);
            screenShader = which;
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            for (int i = 0; i < 256; i++) { float c = i / 255f; lin[i] = (byte)Mathf.RoundToInt(255f * (linear ? Mathf.GammaToLinearSpace(c) : c)); }
            canvas = new ScreenCanvas();
            sVerts = new Vector3[ScreenCanvas.MaxVerts]; sUv = new Vector2[ScreenCanvas.MaxVerts]; sCol = new Color32[ScreenCanvas.MaxVerts];
            return true;
        }

        void FillScreenData(float pitch, float roll)
        {
            var d = sd; var tf = aircraft.transform;
            d.Valid = true;
            d.SpeedKmh = val[(int)S.SpeedKmh]; d.Mach = val[(int)S.Mach]; d.AltM = val[(int)S.AltM]; d.ClimbMs = val[(int)S.ClimbMs];
            d.Heading = val[(int)S.Heading]; d.Pitch = pitch; d.Roll = roll; d.G = val[(int)S.G]; d.GMax = val[(int)S.GMax]; d.AoA = val[(int)S.AoA];
            d.FuelT = val[(int)S.FuelT]; d.FuelKg = val[(int)S.FuelKg]; d.FuelLevel = aircraft.GetFuelLevel();
            d.GroundKmh = val[(int)S.GroundKmh]; d.Drift = val[(int)S.Drift]; d.BearingRel = val[(int)S.BearingRel];
            d.BearingValid = val[(int)S.BearingValid] > .5f && airbase != null;
            if (d.BearingValid) { var v = airbase.position - tf.position; v.y = 0f; d.AirbaseKm = v.magnitude / 1000f; } else d.AirbaseKm = float.NaN;
            d.Hyd1 = val[(int)S.Hyd1]; d.Hyd2 = val[(int)S.Hyd2];
            var gs = aircraft.gearState;
            d.Gear = gs == LandingGear.GearState.LockedExtended ? 1 : gs == LandingGear.GearState.Extending || gs == LandingGear.GearState.Retracting ? 2 : 0;
            d.LegNose = gearNose != null; d.LegL = gearL != null; d.LegR = gearR != null;
            d.Brake = lights[(int)Lt.Brake];
            d.Engines = engineCount;
            for (int i = 0; i < engineCount; i++)
            {
                d.Rpm[i] = rpm[i]; d.Egt[i] = egt[i]; d.OilP[i] = oilP[i]; d.OilT[i] = oilT[i]; d.FuelP[i] = fuelP[i];
                d.EngValid[i] = engValid[i]; d.EngFailed[i] = engFailed[i]; d.EngDamaged[i] = engDamaged[i];
            }
            var w = d.Warn;
            w[ScreenData.WFire] = lights[(int)Lt.Fire]; w[ScreenData.WEngFail] = lights[(int)Lt.EngFail]; w[ScreenData.WLowAlt] = lights[(int)Lt.LowAlt];
            w[ScreenData.WGear] = lights[(int)Lt.Gear]; w[ScreenData.WAoACrit] = lights[(int)Lt.AoACrit]; w[ScreenData.WOverG] = lights[(int)Lt.OverG];
            w[ScreenData.WCabinDmg] = lights[(int)Lt.CabinDmg]; w[ScreenData.WHydFail] = lights[(int)Lt.HydFail]; w[ScreenData.WFuelLow] = lights[(int)Lt.FuelLow];
            w[ScreenData.WWingDmg] = lights[(int)Lt.WingDmg]; w[ScreenData.WTailDmg] = lights[(int)Lt.TailDmg]; w[ScreenData.WFuseDmg] = lights[(int)Lt.FuseDmg];
            w[ScreenData.WFuelLeak] = lights[(int)Lt.FuelLeak]; w[ScreenData.WEngDmg] = lights[(int)Lt.EngDmg]; w[ScreenData.WBrake] = lights[(int)Lt.Brake];
            bool anyDamaged = false, rose = false;
            for (int i = 0; i < planParts.Length; i++)
            {
                var p = planParts[i];
                d.PartBound[i] = p != null || d.PartBound[i];   // a bound part stays bound after it is destroyed (shows "gone")
                bool gone = d.PartBound[i] && (p == null || p.IsDetached());
                d.PartGone[i] = gone; d.PartHp[i] = gone ? 0f : p != null ? p.hitPoints : 0f;
                if (!d.PartBound[i]) continue;
                int st = SU34PlanLogic.StateOf(d.PartHp[i], gone);
                if (st != SU34PlanLogic.PIntact) anyDamaged = true;
                if (st > lastState[i]) rose = true;
                lastState[i] = st;
            }
            if (rose) lastRise = Time.time;
            d.PedPage = SU34PedCycleLogic.Page(Time.time, lastRise, anyDamaged, SU34Config.Cockpit.PedCycleSeconds, SU34Config.Cockpit.DmgHoldSeconds);
        }

        void UpdateScreens(float pitch, float roll)
        {
            if (screens.Count == 0) return;
            screenWatch.Reset(); screenWatch.Start();
            try
            {
                FillScreenData(pitch, roll);
                screenTick++;
                foreach (var s in screens)
                    if ((screenTick + s.phase) % s.every == 0) s.due = true;
            }
            catch (Exception e) { ScreensFail("stopped", e); }
            screenWatch.Stop(); screenMs += screenWatch.Elapsed.TotalMilliseconds;
            if (screenFrame0 < 0) screenFrame0 = Time.frameCount;
        }

        void PumpScreens()
        {
            if (screens.Count == 0 || dead || !sd.Valid || !AnyScreenDrawn()) return;
            screenWatch.Reset(); screenWatch.Start();
            int n = screens.Count, built = 0;
            try
            {
                for (int pass = 0; pass < 2; pass++)
                    for (int k = 0; k < n; k++)
                    {
                        var s = screens[(screenNext + k) % n];
                        if (!s.due || SU34ScreenPages.Attitude(s.page) != (pass == 0)) continue;   // attitude pages (PFD, STBY) first
                        if (built > 0 && screenWatch.Elapsed.TotalMilliseconds >= SU34Config.Cockpit.ScreenBudgetMs) { pass = 2; break; }
                        try { BuildScreen(s); s.due = false; built++; }
                        catch (Exception e) { DropScreen(s, "stopped", e); }
                    }
                screenNext = (screenNext + 1) % n;
                RemoveFailedScreens();
            }
            catch (Exception e) { ScreensFail("stopped", e); }
            screenWatch.Stop(); double ms = screenWatch.Elapsed.TotalMilliseconds; screenMs += ms; if (ms > screenPeak) screenPeak = ms;
            if (firstBuildMs < 0 && built > 0) { firstBuildMs = ms; SU34Log.Verbose("screens: first build " + ms.ToString("0.###", CultureInfo.InvariantCulture) + " ms."); }
        }

        void BuildScreen(Mfd s)
        {
            var c = canvas;
            SU34ScreenPages.Draw(c, s.page, sd, s.w, s.h);
            int n = c.NV; float hx = c.W * .5f, hy = c.H * .5f, kx = s.w / c.W, ky = s.h / c.H;
            for (int i = 0; i < n; i++)
            {
                sVerts[i] = new Vector3((c.X[i] - hx) * kx, (c.Y[i] - hy) * ky, 0f);
                sUv[i] = new Vector2(c.U[i], c.V[i]);
                uint col = c.C[i];
                sCol[i] = new Color32(lin[(col >> 24) & 255], lin[(col >> 16) & 255], lin[(col >> 8) & 255], (byte)(col & 255));
            }
            var m = s.mesh;
            m.Clear(true);
            if (n > 0)
            {
                m.SetVertices(sVerts, 0, n); m.SetUVs(0, sUv, 0, n); m.SetColors(sCol, 0, n);
                m.SetIndices(c.I, 0, c.NI, MeshTopology.Triangles, 0, false);
            }
            m.bounds = s.bounds;
            s.verts = n; screenBuilds++;
        }

        void ScreensDead()
        {
            sd.Valid = false;
            if (canvas == null) return;
            foreach (var s in screens)
            {
                if (s.mesh == null || s.failed) continue;
                try { BuildScreen(s); s.due = false; }
                catch (Exception e) { DropScreen(s, "stopped", e); }
            }
            try { RemoveFailedScreens(); } catch (Exception e) { ScreensFail("stopped", e); }
        }

        void LogScreens()
        {
            if (screens.Count == 0) return;
            var d = sd; var ic = CultureInfo.InvariantCulture;
            int frames = screenFrame0 < 0 ? 0 : Math.Max(1, Time.frameCount - screenFrame0);
            var sb = new StringBuilder(2048);
            sb.Append("SU34_SCREENS t=").Append(Time.time.ToString("F1", ic)).Append(dead ? " DEAD" : "").Append(" shader=").Append(screenShader)
              .Append(" screens=").Append(screens.Count).Append(" builds=").Append(screenBuilds).Append(" cost=").Append((frames > 0 ? screenMs / frames : 0).ToString("0.0000", ic))
              .Append("ms/frame peak=").Append(screenPeak.ToString("0.0000", ic)).Append("ms first=").Append(firstBuildMs.ToString("0.000", ic)).Append("ms verts=");
            foreach (var s in screens) sb.Append(s.id).Append(':').Append(s.verts).Append(' ');
            void Q(string k, float native, int shown) => sb.Append(k).Append('=').Append(native.ToString("0.###", ic)).Append('/').Append(d.Shown[shown].ToString("0.###", ic)).Append(' ');
            sb.Append("| native/shown ");
            Q("spd", d.SpeedKmh, ScreenData.SSpd); Q("alt", d.AltM, ScreenData.SAlt); Q("hdg", d.Heading, ScreenData.SHdg); Q("pitch", d.Pitch, ScreenData.SPitch);
            Q("roll", d.Roll, ScreenData.SRoll); Q("vsi", d.ClimbMs, ScreenData.SVsi); Q("mach", d.Mach, ScreenData.SMach); Q("g", d.G, ScreenData.SG);
            Q("gmax", d.GMax, ScreenData.SGMax); Q("aoa", d.AoA, ScreenData.SAoA); Q("gs", d.GroundKmh, ScreenData.SGs); Q("drift", d.Drift, ScreenData.SDrift);
            Q("brg", d.BearingValid ? d.BearingRel : float.NaN, ScreenData.SBrg); Q("distKm", d.AirbaseKm, ScreenData.SDist); Q("fuelT", d.FuelT, ScreenData.SFuel);
            Q("fuelKg", d.FuelKg, ScreenData.SFuelKg); Q("hyd1", d.Hyd1, ScreenData.SHyd1); Q("hyd2", d.Hyd2, ScreenData.SHyd2);
            for (int i = 0; i < d.Engines && i < 4; i++) { Q("rpm" + (i + 1), d.Rpm[i], ScreenData.SRpm + i); Q("egt" + (i + 1), d.Egt[i], ScreenData.SEgt + i); }
            sb.Append("gear=").Append(d.Gear).Append(" legs=").Append(d.LegNose ? 'N' : '-').Append(d.LegL ? 'L' : '-').Append(d.LegR ? 'R' : '-');
            sb.Append(" ped=").Append(d.PedPage == SU34PedCycleLogic.Dmg ? "dmg" : "engsys");
            sb.Append(" | CAS active=").Append(d.CasActive).Append(':');
            for (int i = 0; i < d.CasCount; i++) sb.Append(' ').Append(WarnKey[d.CasShown[i]]);
            sb.Append(" | DMG");
            int intact = 0, bound = 0;
            for (int i = 0; i < SU34Names.PlanCount; i++)
            {
                if (!d.PartBound[i]) continue;
                bound++;
                int st = SU34PlanLogic.StateOf(d.PartHp[i], d.PartGone[i]);
                if (st == SU34PlanLogic.PIntact) { intact++; continue; }
                var p = i < planParts.Length ? planParts[i] : null;
                sb.Append(' ').Append(p != null ? p.name : "#" + i).Append('=').Append(st == SU34PlanLogic.PDamaged ? "dmg" : st == SU34PlanLogic.PCritical ? "crit" : "gone")
                  .Append('(').Append(d.PartHp[i].ToString("0", ic)).Append(')');
            }
            sb.Append(" intact=").Append(intact).Append('/').Append(bound);
            sb.Append(" | ENG");
            for (int i = 0; i < d.Engines; i++) sb.Append(' ').Append(i + 1).Append(':').Append(!d.EngValid[i] ? "off" : d.EngFailed[i] ? "fire" : d.EngDamaged[i] ? "dmg" : "ok");
            SU34Log.Info(sb.ToString());
            screenMs = 0; screenPeak = 0; screenFrame0 = Time.frameCount;
        }

        void ScreensDestroy()
        {
            foreach (var s in screens) UndoTarget(s.filter, s.renderer);   // C3: ledger originals (only where ours is still shown)
        }
    }
}
