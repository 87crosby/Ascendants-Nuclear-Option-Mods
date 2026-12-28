// TU160 0.6.0 glass cockpit (runtime side, part of the TU160Instruments reader; gated to key "TU160" by its Harmony postfix).
// The editor leaves one pivot per screen under TU160_Instruments, named "TU160I|screen|<id>|<Page>|-1|0|0||<w>,<h>,<page>", whose
// renderer is a flat content quad 2 mm over the recessed screen face (cockpit detail set, LOD0, cockpitRenderers). Here every
// screen gets an owned dynamic mesh and one shared material: the built-in "Sprites/Default" shader (always-included in the game
// build; fallback "UI/Default" with depth test LessEqual; env TU160_SCREENS_SHADER forces another) with one generated texture (TU160ScreenAtlas: glyphs + the mod's own
// planform pictures, white RGB, coverage in alpha, mip-mapped). The pages (TU160ScreenPages.cs, pure C#, also run offline by the
// previewer) emit vertex-coloured, clipped quads; colours are sRGB designs converted to linear vertex colours, at most 0.92 of
// full scale and unlit (no emission, no HDR), so the screens read as lit glass in day and dusk without blooming.
// Readings are the 0.5.3 values of TU160Instruments (same native sources and approximations); damage page: UnitPart.hitPoints /
// IsDetached of the 41 parts (part sets "plan:<key>" written by the editor). Updates: the 20 Hz tick refreshes the data and marks
// the PFDs due every tick, ND / SYS / ENG every 2nd, DMG / CAS every 4th (phases staggered); the due screens are then built over
// the following frames (PFDs first, then the rest) within a 0.12 ms budget per frame (at least one screen per frame), only
// while the cockpit set is drawn; a dead cockpit (detached, disabled, crew ejected) blanks every screen. No per-frame allocation. Debug: one "TU160_SCREENS" line next to TU160_INSTRUMENTS
// (native value / displayed value per quantity, CAS slots, non-intact parts, shader, build cost).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TU160Runtime
{
    public sealed partial class TU160Instruments
    {
        sealed class Mfd
        {
            public string id; public int page, every, phase; public float w, h; public Transform pivot; public MeshFilter filter; public MeshRenderer renderer;
            public Mesh original, mesh; public Material originalMat; public Bounds bounds; public int verts; public bool due;
        }

        static readonly string[] WarnKey = { "Fire", "EngFail", "LowAlt", "Gear", "AoACrit", "OverG", "CabinDmg", "HydFail", "FuelLow", "WingDmg", "TailDmg", "FuseDmg", "FuelLeak", "EngDmg", "Sweeping", "Brake" };
        static ScreenCanvas canvas; static Vector3[] sVerts; static Vector2[] sUv; static Color32[] sCol; static readonly byte[] lin = new byte[256];
        static Material screenMat; static Texture2D screenTex; static string screenShader; static bool screenTried;
        readonly List<Mfd> screens = new List<Mfd>();
        readonly ScreenData sd = new ScreenData();
        UnitPart[] planParts = new UnitPart[0];
        readonly System.Diagnostics.Stopwatch screenWatch = new System.Diagnostics.Stopwatch();
        int screenTick, screenBuilds, screenFrame0 = -1, screenNext; double screenMs, screenPeak;
        const double ScreenBudgetMs = .12;

        void BindScreen(Transform t, string[] f)
        {
            Need(f.Length >= 9, "Short screen node " + t.name);
            var x = f[8].Split(',');
            Need(x.Length == 3, "Screen node without size: " + t.name);
            var s = new Mfd { id = f[2], pivot = t, w = F(x[0]), h = F(x[1]), page = TU160ScreenPages.PageOf(x[2]) };
            Need(s.page >= 0, "Unknown screen page " + x[2]);
            Need(Mathf.Abs(s.w * 1000f - TU160ScreenPages.DesignW[s.page]) < 1f && Mathf.Abs(s.h * 1000f - TU160ScreenPages.DesignH[s.page]) < 1f,
                "Screen " + s.id + " size " + s.w + " x " + s.h + " differs from the page design");
            s.filter = t.GetComponentInChildren<MeshFilter>(true); s.renderer = t.GetComponentInChildren<MeshRenderer>(true);
            Need(s.filter && s.filter.sharedMesh && s.renderer, "Screen without content quad " + s.id);
            screens.Add(s);
        }

        // a screen failure never takes the 0.5.3 analog instruments down: the screens are dropped (art quads restored, dark)
        void ScreensFail(string what, Exception e)
        {
            TU160RuntimePlugin.Log.LogError("Tu-160 screens " + what + "; screens stay dark: " + e);
            try { ScreensDestroy(); } catch { }
            screens.Clear();
        }

        void BindScreens(Aircraft a)
        {
            if (screens.Count == 0) return;
            try { BindScreensCore(); }
            catch (Exception e) { ScreensFail("did not bind", e); }
        }

        void BindScreensCore()
        {
            var keys = TU160ScreenAtlas.PlanKeys; planParts = new UnitPart[keys.Length];
            for (int i = 1; i < keys.Length; i++)
            {
                Need(partSets.TryGetValue("plan:" + keys[i], out var set) && set.Length == 1, "Damage page part missing: " + keys[i]);
                planParts[i] = set[0];
            }
            if (!EnsureScreenMaterial())
            {
                TU160RuntimePlugin.Log.LogError("Tu-160 screens: no usable unlit vertex-colour shader (Sprites/Default, UI/Default); screens stay dark");
                screens.Clear(); return;
            }
            int[] every = { 1, 2, 4, 2, 2, 4 };
            for (int i = 0; i < screens.Count; i++)
            {
                var s = screens[i];
                s.every = every[s.page]; s.phase = i % s.every;
                s.original = s.filter.sharedMesh; s.originalMat = s.renderer.sharedMaterial;
                s.mesh = new Mesh { name = s.id + "_Live" }; s.mesh.MarkDynamic(); owned.Add(s.mesh);
                s.bounds = new Bounds(Vector3.zero, new Vector3(s.w, s.h, .01f));
                s.mesh.bounds = s.bounds;
                s.filter.sharedMesh = s.mesh; s.renderer.sharedMaterial = screenMat;
                s.renderer.shadowCastingMode = ShadowCastingMode.Off; s.renderer.receiveShadows = false;
            }
            TU160RuntimePlugin.Log.LogInfo("Tu-160 screens bound: " + screens.Count + " (" + string.Join(", ", screens.ConvertAll(s => s.id).ToArray()) + "), shader " + screenShader + ", " + (keys.Length - 1) + " damage-page parts");
        }

        static bool EnsureScreenMaterial()
        {
            if (screenMat) return true;
            if (screenTried) return false;
            screenTried = true;
            // QA escape: environment variable TU160_SCREENS_SHADER (e.g. "UI/Default") is tried first
            Shader sh = null; string which = null; var forced = Environment.GetEnvironmentVariable("TU160_SCREENS_SHADER");
            foreach (var name in new[] { forced, "Sprites/Default", "UI/Default" })
            {
                if (string.IsNullOrEmpty(name)) continue;
                var s = Shader.Find(name); if (s && s.isSupported) { sh = s; which = name; break; }
            }
            if (!sh) return false;
            // atlas: 4-bit coverage, run-length coded (see tu160_screen_atlas.py); row 0 of the data = top of the texture
            var data = Convert.FromBase64String(TU160ScreenAtlas.Data);
            int w = TU160ScreenAtlas.Width, h = TU160ScreenAtlas.Height, n = w * h, p = 0;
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
            screenTex = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "TU160_ScreenAtlas", filterMode = FilterMode.Trilinear, anisoLevel = 4, wrapMode = TextureWrapMode.Clamp };
            screenTex.SetPixels32(px); screenTex.Apply(true, true);
            screenMat = new Material(sh) { name = "TU160_Screens", mainTexture = screenTex, color = Color.white };
            // Sprites/Default: renderer colour / flip at their neutral values for a plain MeshRenderer; UI/Default: depth test
            // LessEqual (its ZTest is [unity_GUIZTestMode]) and no alpha-texture add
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
            d.Sweep = val[(int)S.Sweep]; d.FuelT = val[(int)S.FuelT]; d.FuelKg = val[(int)S.FuelKg]; d.FuelLevel = aircraft.GetFuelLevel();
            d.GroundKmh = val[(int)S.GroundKmh]; d.Drift = val[(int)S.Drift]; d.BearingRel = val[(int)S.BearingRel];
            d.BearingValid = val[(int)S.BearingValid] > .5f && airbase;
            if (d.BearingValid) { var v = airbase.position - tf.position; v.y = 0f; d.AirbaseKm = v.magnitude / 1000f; } else d.AirbaseKm = float.NaN;
            d.Hyd1 = val[(int)S.Hyd1]; d.Hyd2 = val[(int)S.Hyd2];
            var gs = aircraft.gearState;
            d.Gear = gs == LandingGear.GearState.LockedExtended ? 1 : gs == LandingGear.GearState.Extending || gs == LandingGear.GearState.Retracting ? 2 : 0;
            d.LegNose = gearNose; d.LegL = gearL; d.LegR = gearR;
            d.Sweeping = lights[(int)Lt.Sweeping]; d.Brake = lights[(int)Lt.Brake];
            for (int i = 0; i < 4; i++)
            {
                d.Rpm[i] = rpm[i]; d.Egt[i] = egt[i]; d.OilP[i] = oilP[i]; d.OilT[i] = oilT[i]; d.FuelP[i] = fuelP[i];
                d.EngValid[i] = engValid[i]; d.EngFailed[i] = engFailed[i]; d.EngDamaged[i] = engDamaged[i];
            }
            var w = d.Warn;
            w[ScreenData.WFire] = lights[(int)Lt.Fire]; w[ScreenData.WEngFail] = lights[(int)Lt.EngFail]; w[ScreenData.WLowAlt] = lights[(int)Lt.LowAlt];
            w[ScreenData.WGear] = lights[(int)Lt.Gear]; w[ScreenData.WAoACrit] = lights[(int)Lt.AoACrit]; w[ScreenData.WOverG] = lights[(int)Lt.OverG];
            w[ScreenData.WCabinDmg] = lights[(int)Lt.CabinDmg]; w[ScreenData.WHydFail] = lights[(int)Lt.HydFail]; w[ScreenData.WFuelLow] = lights[(int)Lt.FuelLow];
            w[ScreenData.WWingDmg] = lights[(int)Lt.WingDmg]; w[ScreenData.WTailDmg] = lights[(int)Lt.TailDmg]; w[ScreenData.WFuseDmg] = lights[(int)Lt.FuseDmg];
            w[ScreenData.WFuelLeak] = lights[(int)Lt.FuelLeak]; w[ScreenData.WEngDmg] = lights[(int)Lt.EngDmg]; w[ScreenData.WSweeping] = lights[(int)Lt.Sweeping];
            w[ScreenData.WBrake] = lights[(int)Lt.Brake];
            for (int i = 1; i < planParts.Length; i++)
            {
                var p = planParts[i]; bool gone = !p || p.IsDetached();
                d.PartGone[i] = gone; d.PartHp[i] = gone ? 0f : p.hitPoints;
            }
        }

        // 20 Hz tick (Refresh): new data, mark the screens that are due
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

        // every frame (LateUpdate): build due screens, PFDs first, within the frame budget
        void PumpScreens()
        {
            if (screens.Count == 0 || dead || !sd.Valid || !(probe && probe.enabled)) return;
            screenWatch.Reset(); screenWatch.Start();
            int n = screens.Count, built = 0;
            try
            {
                for (int pass = 0; pass < 2; pass++)
                    for (int k = 0; k < n; k++)
                    {
                        var s = screens[(screenNext + k) % n];
                        if (!s.due || (s.page == TU160ScreenPages.Pfd) != (pass == 0)) continue;
                        if (built > 0 && screenWatch.Elapsed.TotalMilliseconds >= ScreenBudgetMs) { pass = 2; break; }
                        BuildScreen(s); s.due = false; built++;
                    }
                screenNext = (screenNext + 1) % n;
            }
            catch (Exception e) { ScreensFail("stopped", e); }
            screenWatch.Stop(); double ms = screenWatch.Elapsed.TotalMilliseconds; screenMs += ms; if (ms > screenPeak) screenPeak = ms;
        }

        void BuildScreen(Mfd s)
        {
            var c = canvas;
            TU160ScreenPages.Draw(c, s.page, sd);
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
            try { foreach (var s in screens) if (s.mesh) { BuildScreen(s); s.due = false; } }
            catch (Exception e) { ScreensFail("stopped", e); }
        }

        void LogScreens()
        {
            if (screens.Count == 0) return;
            var d = sd; var ic = CultureInfo.InvariantCulture;
            int frames = screenFrame0 < 0 ? 0 : Math.Max(1, Time.frameCount - screenFrame0);
            var sb = new StringBuilder(2048);
            sb.Append("TU160_SCREENS t=").Append(Time.time.ToString("F1", ic)).Append(dead ? " DEAD" : "").Append(" shader=").Append(screenShader)
              .Append(" screens=").Append(screens.Count).Append(" builds=").Append(screenBuilds).Append(" cost=").Append((frames > 0 ? screenMs / frames : 0).ToString("0.0000", ic)).Append("ms/frame peak=").Append(screenPeak.ToString("0.0000", ic)).Append("ms")
              .Append(" verts=");
            foreach (var s in screens) sb.Append(s.id).Append(':').Append(s.verts).Append(' ');
            void Q(string k, float native, int shown) => sb.Append(k).Append('=').Append(native.ToString("0.###", ic)).Append('/').Append(d.Shown[shown].ToString("0.###", ic)).Append(' ');
            sb.Append("| native/shown ");
            Q("spd", d.SpeedKmh, ScreenData.SSpd); Q("alt", d.AltM, ScreenData.SAlt); Q("hdg", d.Heading, ScreenData.SHdg); Q("pitch", d.Pitch, ScreenData.SPitch);
            Q("roll", d.Roll, ScreenData.SRoll); Q("vsi", d.ClimbMs, ScreenData.SVsi); Q("mach", d.Mach, ScreenData.SMach); Q("g", d.G, ScreenData.SG);
            Q("gmax", d.GMax, ScreenData.SGMax); Q("aoa", d.AoA, ScreenData.SAoA); Q("gs", d.GroundKmh, ScreenData.SGs); Q("drift", d.Drift, ScreenData.SDrift);
            Q("brg", d.BearingValid ? d.BearingRel : float.NaN, ScreenData.SBrg); Q("distKm", d.AirbaseKm, ScreenData.SDist); Q("fuelT", d.FuelT, ScreenData.SFuel);
            Q("fuelKg", d.FuelKg, ScreenData.SFuelKg); Q("sweep", d.Sweep, ScreenData.SSweep); Q("hyd1", d.Hyd1, ScreenData.SHyd1); Q("hyd2", d.Hyd2, ScreenData.SHyd2);
            for (int i = 0; i < 4; i++) { Q("rpm" + (i + 1), d.Rpm[i], ScreenData.SRpm + i); Q("egt" + (i + 1), d.Egt[i], ScreenData.SEgt + i); }
            sb.Append("gear=").Append(d.Gear).Append(" legs=").Append(d.LegNose ? 'N' : '-').Append(d.LegL ? 'L' : '-').Append(d.LegR ? 'R' : '-');
            sb.Append(" | CAS active=").Append(d.CasActive).Append(':');
            for (int i = 0; i < d.CasCount; i++) sb.Append(' ').Append(WarnKey[d.CasShown[i]]);
            sb.Append(" | DMG");
            int intact = 0; var keys = TU160ScreenAtlas.PlanKeys;
            for (int i = 1; i < keys.Length; i++)
            {
                if (d.PartState[i] == ScreenData.PIntact) { intact++; continue; }
                sb.Append(' ').Append(keys[i]).Append('=').Append(d.PartState[i] == ScreenData.PDamaged ? "dmg" : d.PartState[i] == ScreenData.PCritical ? "crit" : "gone")
                  .Append('(').Append(d.PartHp[i].ToString("0", ic)).Append(')');
            }
            sb.Append(" intact=").Append(intact).Append('/').Append(keys.Length - 1);
            sb.Append(" | ENG");
            for (int i = 0; i < 4; i++) sb.Append(' ').Append(i + 1).Append(':').Append(!d.EngValid[i] ? "off" : d.EngFailed[i] ? "fire" : d.EngDamaged[i] ? "dmg" : "ok");
            TU160RuntimePlugin.Log.LogInfo(sb.ToString());
            screenMs = 0; screenPeak = 0; screenFrame0 = Time.frameCount;
        }

        void ScreensDestroy()
        {
            foreach (var s in screens)
            {
                if (s.filter && s.original && s.filter.sharedMesh == s.mesh) s.filter.sharedMesh = s.original;
                if (s.renderer && s.originalMat && s.renderer.sharedMaterial == screenMat) s.renderer.sharedMaterial = s.originalMat;
            }
        }
    }
}
