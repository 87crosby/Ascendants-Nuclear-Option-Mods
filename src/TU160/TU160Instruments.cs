// TU160 0.5.3: functional cockpit instruments and damage / warning lights (visual only, gated to key "TU160").
//
// The editor (Source/Editor/TU160Instruments.cs) leaves one pivot Transform per live piece under "TU160_Instruments" (a child of
// the cockpit part's visual) whose NAME carries the calibration from the single specification in tu160_cockpit.py
// (INST_DIALS / adi_ball / ANN_L / ANN_R): "TU160I|kind|id|source|engine|wrap|rest|v:a,v:a,...|extra". No runtime component is
// serialized in the prefab; a narrowly gated postfix on native Unit.InitializeUnit attaches this reader to the cockpit part.
// Writes: only the pivots' local rotation / scale, two kinds of owned per-instance meshes (ADI ball, counter digits) and two
// owned per-aircraft material copies (annunciator overlays; lamps and counter digits).
// 0.5.3 QA fixes: (1) a needle / card turns about its panel normal: localRotation = the editor's base orientation (kept at bind)
// x Euler(0, 0, -deg); writing the bare Euler rotation had dropped the panel tilt (main panels 20 deg, rear panels 13 deg), so
// needles swung in the aircraft's vertical plane and dipped behind the dial faces. (2) The game's build has no URP Lit variant
// for the cockpit material's keyword set with _EMISSION, so the bundled TU160_CockpitGlow never glowed; the overlays get a copy
// with the keyword set of the native tac screen material (_EMISSION, _SPECULARHIGHLIGHTS_OFF; no normal / metal / AO maps),
// emission map = base map x 8, which renders lit in game (QA 0.5.3). The live lamps and counter digits get a copy of the cockpit
// material with the same keyword set (its own emission map: lit lenses, green digits), so they glow at dusk too.
// Renderer enable flags stay native (Aircraft.SetCockpitRenderers); lamps / flags are switched by pivot scale 0 / 1.
// Updates at 20 Hz while the cockpit set is drawn, no per-frame allocation; a destroyed / detached cockpit, a disabled
// aircraft or ejected crew parks every needle, darkens every light and shows the OFF flags.
//
// Native readings (public, read-only): speed km/h = Aircraft.speed x 3.6 (the game's own speed, as the HUD); Mach = speed /
// LevelInfo.GetSpeedOfSound(height); altitude = GlobalPosition().y (sea datum, m); climb = CockpitRB().velocity.y; heading =
// transform.eulerAngles.y; pitch / roll = native BasicFlightInstruments conventions; g = normal load factor from the native
// Aircraft.accel (kinematic acceleration in g, LocalSimFixedUpdate; Aircraft.gForce is its magnitude without gravity, 0 in level
// flight, so it is not used): n = (accel + up) . aircraft up, lightly smoothed (GMax: largest since spawn); AoA = native
// BasicFlightInstruments formula; wing sweep = SwingWingController.GetWingAngle mapped over its own
// limits onto 20-65 deg; fuel = GetFuelQuantity / GetFuelLevel; engine RPM = IEngine.GetRPMRatio; engine failure =
// IEngine.OnEngineDisable (the game reports it as "ENGINE n FIRE"), engine damage = IEngine.OnEngineDamage; fuel-tank fire /
// rupture = FuelTank.UpdateStatus (postfix observer); gear = Aircraft.gearState + the leg's LandingGear still present; brakes =
// GetInputs().brake; part damage = UnitPart.hitPoints / IsDetached; bearing = nearest friendly airbase
// (FactionHQ.TryGetNearestAirbase, refreshed once a second); drift / ground speed from the velocity vector.
// GAME APPROXIMATIONS (the game simulates no gas temperature, oil or hydraulics; documented in PATCH-README):
//   EGT  = 300 + 420 r^2 + 120 t degC (r = RPM ratio, t = thrust / max thrust), below the 300 stop when r < 0.05, 900 (pegged,
//          red) while the engine is failed ("ENGINE n FIRE").
//   oil pressure / oil temperature / fuel pressure (normalised 0..1) = 0.25 + 0.70 r (x 0.6 once damaged) / 0.30 + 0.55 r /
//          0.35 + 0.55 r while the engine runs (r >= 0.05), 0 (0.15 temperature) when stopped or failed.
//   hydraulic system 1 (engines 1-2) / 2 (engines 3-4) = 210 kgf/cm2 x max(pump) x max(0, 1 - 0.25 n), pump = clamp01(r / 0.5)
//          of a running engine, n = control surfaces of that side lost (hit points < 50 or detached).
// Never reads or writes anything about weapons. Debug: [Debug] LogInstruments (tu160.runtime.cfg, default false) or the
// environment variable TU160_LOG_INSTRUMENTS=1 (QA runs) logs every 2 s each piece's native value, displayed value and pivot
// angle, the lit lights and the shown OFF flags (one "TU160_INSTRUMENTS" line).
// 0.6.0 glass cockpit: the pilots' main-panel dials, both annunciator strips and the centre engine dials / fuel counter are
// screens; "screen" nodes are bound and drawn by TU160Screens.cs (partial class) from the values computed here.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    [HarmonyPatch(typeof(Unit), "InitializeUnit")]
    static class TU160InstrumentsInit
    {
        static void Postfix(Unit __instance)
        {
            try
            {
                if (!(__instance is Aircraft a) || !TU160RuntimePlugin.Owned(a) || !a.cockpit) return;
                if (a.cockpit.GetComponent<TU160Instruments>()) return;
                var root = TU160Instruments.FindRoot(a.cockpit.transform);
                if (!root) { TU160RuntimePlugin.Log.LogWarning("Tu-160 instruments: no TU160_Instruments metadata"); return; }
                var reader = a.cockpit.gameObject.AddComponent<TU160Instruments>();
                try { reader.Bind(a, root); }
                catch (Exception e) { TU160RuntimePlugin.Log.LogError("Tu-160 instruments did not bind; static panel kept: " + e); UnityEngine.Object.Destroy(reader); }
            }
            catch (Exception e) { TU160RuntimePlugin.Log.LogWarning("Tu-160 instruments skipped: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(FuelTank), "UpdateStatus")]
    static class TU160InstrumentsTankStatus
    {
        static void Postfix(FuelTank __instance, bool ruptured, bool onFire)
        {
            if (__instance != null && TU160Instruments.Tanks.TryGetValue(__instance, out var r) && r) r.OnTank(ruptured, onFire);
        }
    }

    public sealed partial class TU160Instruments : MonoBehaviour
    {
        internal const string RootName = "TU160_Instruments";
        internal static readonly Dictionary<FuelTank, TU160Instruments> Tanks = new Dictionary<FuelTank, TU160Instruments>();
        static ConfigEntry<bool> logConfig; static bool configTried, logEnv;

        enum Kind { Needle, Card, Ball, Flag, Lamp, Annun, Digit }
        // value sources (S) and light states (L); names = the specification's source strings
        enum S { SpeedKmh, Mach, AltM, ClimbMs, G, GMax, AoA, Sweep, FuelT, Hyd1, Hyd2, RPM, EGT, OilP, OilT, FuelP, Heading, BearingRel, Drift, GroundKmh, FuelKg, Attitude, Valid, BearingValid, EngineValid, Count }
        enum Lt { GearNose, GearL, GearR, FireEngine, Fire, HydFail, Gear, FuelLow, LowAlt, EngFail, Sweeping, WingDmg, TailDmg, AoACrit, FuseDmg, FuelLeak, EngDmg, Brake, OverG, CabinDmg, Count }

        sealed class Piece
        {
            public Kind kind; public string id, sourceName; public int source = -1, light = -1, engine; public float wrap, rest; public float[] pv, pa;
            public Transform pivot; public Quaternion baseRot = Quaternion.identity; public MeshFilter filter; public Mesh original, mesh; public float angle = float.NaN, value = float.NaN, shown = float.NaN;
            public int on = -1, digit = -2;
            // ball
            public float rb, window, z0, z1, lastPitch = float.NaN, lastRoll = float.NaN; public Vector2 sky, earth, white, orange; public Label[] labels;
            // digit
            public int place, blank; public bool lead; public float hw, hh, du, dv; public Vector2 uv0; public readonly Vector2[] uv = new Vector2[4];
        }
        struct Label { public int q; public bool sky; public Vector2 a, b; }
        struct P4 { public float x, y, u, v; public P4(float x, float y, float u, float v) { this.x = x; this.y = y; this.u = u; this.v = v; } }

        readonly List<Piece> pieces = new List<Piece>();
        readonly List<Mesh> owned = new List<Mesh>();
        Material glow, lampGlow;
        readonly float[] val = new float[(int)S.Count];
        readonly float[] rpm = new float[4], thr = new float[4], egt = new float[4], oilP = new float[4], oilT = new float[4], fuelP = new float[4];
        readonly float[] pump = new float[4];
        readonly bool[] engValid = new bool[4], engFailed = new bool[4], engDamaged = new bool[4], lights = new bool[(int)Lt.Count];
        readonly IEngine[] engines = new IEngine[4]; readonly UnitPart[] engineParts = new UnitPart[4];
        readonly Action[] onDisable = new Action[4], onDamage = new Action[4];
        readonly Dictionary<string, UnitPart[]> partSets = new Dictionary<string, UnitPart[]>();
        LandingGear gearNose, gearL, gearR; SwingWingController swing; FuelTank[] tanks = new FuelTank[0];
        Aircraft aircraft; UnitPart cockpitPart; Renderer probe; Transform airbase; float nextAirbase, nextRefresh, nextLog, gMax = 1f, gSmooth = float.NaN, lastSweep = float.NaN, sweepUntil;
        bool ready, dead, tankFire, tankLeak, reported;
        // scratch for the ball (no per-frame allocation)
        readonly List<Vector3> bv = new List<Vector3>(1024); readonly List<Vector3> bn = new List<Vector3>(1024);
        readonly List<Vector2> bu = new List<Vector2>(1024); readonly List<int> bt = new List<int>(2048);
        readonly P4[] clipA = new P4[160], clipB = new P4[160]; readonly P4[] disc = new P4[48];

        internal static Transform FindRoot(Transform t)
        {
            if (t.name == RootName) return t;
            for (int i = 0; i < t.childCount; i++) { var r = FindRoot(t.GetChild(i)); if (r) return r; }
            return null;
        }

        static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        static void Need(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        internal void Bind(Aircraft a, Transform root)
        {
            aircraft = a; cockpitPart = a.cockpit;
            for (int i = 0; i < root.childCount; i++)
            {
                var t = root.GetChild(i); var f = t.name.Split('|');
                Need(f.Length >= 2 && f[0] == "TU160I", "Unrecognized instrument node " + t.name);
                if (f[1] == "parts")
                {
                    var names = f[3].Split(','); var set = new List<UnitPart>();
                    foreach (var n in names) foreach (var p in a.partLookup) if (p && p.name == n) { set.Add(p); break; }
                    Need(set.Count == names.Length, "Instrument part set incomplete: " + f[2]);
                    partSets[f[2]] = set.ToArray(); continue;
                }
                if (f[1] == "screen") { BindScreen(t, f); continue; }
                Need(f.Length >= 9, "Short instrument node " + t.name);
                var pc = new Piece { id = f[2], sourceName = f[3], engine = int.Parse(f[4], CultureInfo.InvariantCulture), wrap = F(f[5]), rest = F(f[6]), pivot = t, baseRot = t.localRotation };
                pc.kind = (Kind)Enum.Parse(typeof(Kind), f[1], true);
                if (pc.kind == Kind.Lamp || pc.kind == Kind.Annun) pc.light = (int)(Lt)Enum.Parse(typeof(Lt), f[3]);
                else pc.source = (int)(S)Enum.Parse(typeof(S), f[3]);
                if (f[7].Length > 0)
                {
                    var kv = f[7].Split(','); pc.pv = new float[kv.Length]; pc.pa = new float[kv.Length];
                    for (int k = 0; k < kv.Length; k++) { var p = kv[k].Split(':'); pc.pv[k] = F(p[0]); pc.pa[k] = F(p[1]); }
                }
                pc.filter = t.GetComponentInChildren<MeshFilter>(true); var r = t.GetComponentInChildren<MeshRenderer>(true);
                Need(pc.filter && pc.filter.sharedMesh && r, "Instrument piece without mesh " + pc.id);
                if (!probe) probe = r;
                if (pc.kind == Kind.Ball) ParseBall(pc, f[8]);
                if (pc.kind == Kind.Annun) glow = Emissive(r, glow, true, 8f);
                if (pc.kind == Kind.Lamp || pc.kind == Kind.Digit) lampGlow = Emissive(r, lampGlow, false, 3f);
                if (pc.kind == Kind.Digit) ParseDigit(pc, f[8]);
                pieces.Add(pc);
            }
            Need(pieces.Count > 0, "No instrument pieces");
            foreach (var key in new[] { "wing", "tail", "fuse", "cabin", "hydL", "hydR" }) Need(partSets.ContainsKey(key), "Missing part set " + key);
            // engines: the four native Turbofans, gauge i = "engine<i+1>" (1 = left outer ... 4 = right outer)
            foreach (var e in a.engineStates)
            {
                if (e == null || !(e is Component c) || !c) continue;
                int n = c.name.Length == 7 && c.name.StartsWith("engine", StringComparison.Ordinal) ? c.name[6] - '1' : -1;
                if (n < 0 || n > 3) continue;
                engines[n] = e; engineParts[n] = c.GetComponentInParent<UnitPart>();
                int k = n; onDisable[k] = () => engFailed[k] = true; onDamage[k] = () => engDamaged[k] = true;
                e.OnEngineDisable += onDisable[k]; e.OnEngineDamage += onDamage[k];
            }
            for (int i = 0; i < 4; i++) Need(engines[i] != null && engineParts[i], "Engine " + (i + 1) + " not found");
            // gear legs by position (nose = foremost, mains by side)
            var legs = new List<LandingGear>();
            foreach (var p in a.partLookup) if (p) foreach (var g in p.GetComponentsInChildren<LandingGear>(true)) if (!legs.Contains(g)) legs.Add(g);
            Need(legs.Count == 3, "Expected three gear legs, got " + legs.Count);
            float zmax = float.MinValue;
            foreach (var g in legs) { var lp = a.transform.InverseTransformPoint(g.transform.position); if (lp.z > zmax) { zmax = lp.z; gearNose = g; } }
            foreach (var g in legs) if (g != gearNose) { if (a.transform.InverseTransformPoint(g.transform.position).x < 0) gearL = g; else gearR = g; }
            Need(gearL && gearR, "Main gear sides not resolved");
            foreach (var p in a.partLookup) if (p && !swing) swing = p.GetComponentInChildren<SwingWingController>(true);
            tanks = a.GetFuelTanks().ToArray(); foreach (var t in tanks) if (t) Tanks[t] = this;
            if (!configTried)
            {
                configTried = true;
                logEnv = Environment.GetEnvironmentVariable("TU160_LOG_INSTRUMENTS") == "1";
                try { if (BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("tu160.runtime", out var info) && info.Instance is BaseUnityPlugin pl) logConfig = pl.Config.Bind("Debug", "LogInstruments", false, "Log the Tu-160 cockpit instruments (native value, displayed value, pivot angle, lit lights) every 2 s"); }
                catch (Exception e) { TU160RuntimePlugin.Log.LogWarning("Tu-160 instruments: debug config unavailable: " + e.Message); }
            }
            BindScreens(a);
            ready = true; SetDead(); dead = false;
            TU160RuntimePlugin.Log.LogInfo("Tu-160 instruments bound: " + pieces.Count + " pieces, swing " + (swing ? "yes" : "no") + ", tanks " + tanks.Length);
        }

        // one owned copy per aircraft of a piece's material with an emission keyword set the game's shader build has (the native tac
        // screen's: _EMISSION, _SPECULARHIGHLIGHTS_OFF); baseAsEmission: emission map = base map (annunciator cells painted unlit)
        static Material Emissive(MeshRenderer r, Material made, bool baseAsEmission, float intensity)
        {
            var src = r.sharedMaterial;
            if (!src || src == made) return made;
            if (!made)
            {
                made = new Material(src) { name = src.name + "_Live" };
                foreach (var k in new[] { "_METALLICSPECGLOSSMAP", "_NORMALMAP", "_OCCLUSIONMAP" }) made.DisableKeyword(k);
                made.EnableKeyword("_EMISSION"); made.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                if (made.HasProperty("_SpecularHighlights")) made.SetFloat("_SpecularHighlights", 0f);
                if (made.HasProperty("_Smoothness")) made.SetFloat("_Smoothness", .3f);
                if (made.HasProperty("_Metallic")) made.SetFloat("_Metallic", 0f);
                if (baseAsEmission && made.HasProperty("_BaseMap") && made.HasProperty("_EmissionMap")) made.SetTexture("_EmissionMap", made.GetTexture("_BaseMap"));
                if (made.HasProperty("_EmissionColor")) made.SetColor("_EmissionColor", new Color(intensity, intensity, intensity, 1f));
                made.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            r.sharedMaterial = made;
            return made;
        }

        void ParseBall(Piece pc, string x)
        {
            var g = x.Split(';'); var v = g[0].Split(',');
            pc.rb = F(v[0]); pc.window = F(v[1]); pc.z0 = F(v[2]); pc.z1 = F(v[3]);
            pc.sky = new Vector2(F(v[4]), F(v[5])); pc.earth = new Vector2(F(v[6]), F(v[7])); pc.white = new Vector2(F(v[8]), F(v[9])); pc.orange = new Vector2(F(v[10]), F(v[11]));
            var ls = g[1].Split('/'); pc.labels = new Label[ls.Length];
            for (int i = 0; i < ls.Length; i++)
            {
                var l = ls[i].Split(':');
                pc.labels[i] = new Label { sky = l[0] == "sky", q = int.Parse(l[1], CultureInfo.InvariantCulture), a = new Vector2(F(l[2]), F(l[3])), b = new Vector2(F(l[4]), F(l[5])) };
            }
            for (int i = 0; i < disc.Length; i++) { float t = i * 2f * Mathf.PI / disc.Length; disc[i] = new P4(pc.rb * Mathf.Cos(t), pc.rb * Mathf.Sin(t), 0, 0); }
            pc.original = pc.filter.sharedMesh; pc.mesh = new Mesh { name = pc.id + "_Live" }; pc.mesh.MarkDynamic(); owned.Add(pc.mesh); pc.filter.sharedMesh = pc.mesh;
            BuildBall(pc, 0f, 0f);
        }

        void ParseDigit(Piece pc, string x)
        {
            var v = x.Split(',');
            pc.place = int.Parse(v[0], CultureInfo.InvariantCulture); pc.hw = F(v[1]); pc.hh = F(v[2]); pc.uv0 = new Vector2(F(v[3]), F(v[4]));
            pc.du = F(v[5]); pc.dv = F(v[6]); pc.blank = int.Parse(v[7], CultureInfo.InvariantCulture); pc.lead = v[8] == "1";
            pc.original = pc.filter.sharedMesh;
            var m = new Mesh { name = pc.id + "_Live" }; m.MarkDynamic();
            m.vertices = new[] { new Vector3(-pc.hw, -pc.hh, 0), new Vector3(pc.hw, -pc.hh, 0), new Vector3(pc.hw, pc.hh, 0), new Vector3(-pc.hw, pc.hh, 0) };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.uv = new Vector2[4]; m.triangles = new[] { 0, 2, 1, 0, 3, 2 };     // front face toward the pilot (local -z)
            pc.mesh = m; owned.Add(m); pc.filter.sharedMesh = m; SetDigit(pc, pc.blank);
        }

        internal void OnTank(bool ruptured, bool onFire) { if (ruptured) tankLeak = true; if (onFire) tankFire = true; }

        void LateUpdate()
        {
            if (ready) PumpScreens();
            if (!ready || Time.time < nextRefresh) return;
            nextRefresh = Time.time + .015f;
            bool log = (logEnv || (logConfig != null && logConfig.Value)) && Time.time >= nextLog;
            if (!(probe && probe.enabled) && !log) return;      // cockpit set not drawn (exterior view, other aircraft)
            try { Refresh(); if (log) { nextLog = Time.time + 2f; Log(); } }
            catch (Exception e) { if (!reported) { reported = true; TU160RuntimePlugin.Log.LogError("Tu-160 instruments stopped: " + e); } SetDead(); ready = false; }
        }

        static bool Lost(UnitPart p, float hp) => !p || p.IsDetached() || p.hitPoints < hp;
        bool AnyLost(string set, float hp) { foreach (var p in partSets[set]) if (Lost(p, hp)) return true; return false; }
        int CountLost(string set, float hp) { int n = 0; foreach (var p in partSets[set]) if (Lost(p, hp)) n++; return n; }

        void Refresh()
        {
            if (!aircraft || !cockpitPart || cockpitPart.IsDetached() || aircraft.disabled || aircraft.HasEjected() || !aircraft.CockpitRB()) { if (!dead) SetDead(); return; }
            dead = false;
            var rb = aircraft.CockpitRB(); var vel = rb.velocity; var tf = aircraft.transform;
            float speed = aircraft.speed, height = aircraft.GlobalPosition().y, heading = tf.eulerAngles.y;
            float sos = LevelInfo.GetSpeedOfSound(height);
            val[(int)S.SpeedKmh] = speed * 3.6f;
            val[(int)S.Mach] = sos > 1f ? speed / sos : float.NaN;
            val[(int)S.AltM] = height;
            val[(int)S.ClimbMs] = vel.y;
            val[(int)S.Heading] = heading;
            float n = Vector3.Dot(aircraft.accel + Vector3.up, tf.up);
            gSmooth = float.IsNaN(gSmooth) || float.IsNaN(n) ? n : gSmooth + (n - gSmooth) * (1f - Mathf.Exp(-14f * Mathf.Max(Time.deltaTime, .015f)));
            float g = gSmooth; val[(int)S.G] = g; if (g > gMax) gMax = g; val[(int)S.GMax] = gMax;
            float aoa = 0f;
            if (speed > 10f) { var lv = cockpitPart.transform.InverseTransformDirection(cockpitPart.rb.velocity); aoa = Mathf.Atan2(lv.y, lv.z) * -57.29578f; }
            val[(int)S.AoA] = aoa;
            float sweep = float.NaN;
            if (swing)
            {
                float lo = swing.GetLowerAngleLimit(), hi = swing.GetUpperAngleLimit(), w = swing.GetWingAngle();
                sweep = hi > lo + 1f ? 20f + 45f * Mathf.Clamp01((w - lo) / (hi - lo)) : 20f + w;
            }
            val[(int)S.Sweep] = sweep;
            if (!float.IsNaN(sweep)) { if (!float.IsNaN(lastSweep) && Mathf.Abs(sweep - lastSweep) > .02f) sweepUntil = Time.time + .5f; lastSweep = sweep; }
            float fuelKg = aircraft.GetFuelQuantity();
            val[(int)S.FuelT] = fuelKg / 1000f; val[(int)S.FuelKg] = fuelKg;
            var hv = new Vector2(vel.x, vel.z); float gs = hv.magnitude;
            val[(int)S.GroundKmh] = gs * 3.6f;
            val[(int)S.Drift] = gs > 5f ? Mathf.DeltaAngle(heading, Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg) : 0f;
            if (Time.time >= nextAirbase)
            {
                nextAirbase = Time.time + 1f; airbase = null;
                var hq = aircraft.NetworkHQ;
                if (hq != null && hq.TryGetNearestAirbase(tf.position, out var ab) && ab && ab.center) airbase = ab.center;
            }
            if (airbase) { var d = airbase.position - tf.position; val[(int)S.BearingRel] = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg - heading, 360f); }
            else val[(int)S.BearingRel] = float.NaN;
            val[(int)S.Valid] = 1f; val[(int)S.BearingValid] = airbase ? 1f : 0f;
            // engines
            bool anyFire = false, anyFail = false, anyDmg = false;
            for (int i = 0; i < 4; i++)
            {
                var e = engines[i]; var ec = e as Component;
                engValid[i] = ec && engineParts[i] && !engineParts[i].IsDetached();
                float r = engValid[i] ? e.GetRPMRatio() : float.NaN; float mt = engValid[i] ? e.GetMaxThrust() : 0f;
                float t = engValid[i] && mt > 1f ? Mathf.Clamp01(e.GetThrust() / mt) : 0f;
                rpm[i] = engValid[i] ? r * 100f : float.NaN; thr[i] = t;
                bool running = engValid[i] && !engFailed[i] && r >= .05f;
                egt[i] = !engValid[i] ? float.NaN : engFailed[i] ? 900f : r < .05f ? 0f : 300f + 420f * r * r + 120f * t;
                oilP[i] = running ? Mathf.Clamp01(.25f + .70f * r) * (engDamaged[i] ? .6f : 1f) : 0f;
                oilT[i] = running ? Mathf.Clamp01(.30f + .55f * r) : .15f;
                fuelP[i] = running && fuelKg > 0f ? Mathf.Clamp01(.35f + .55f * r) : 0f;
                pump[i] = running ? Mathf.Clamp01(r / .5f) : 0f;
                anyFire |= engFailed[i]; anyFail |= engFailed[i] || !engValid[i]; anyDmg |= engDamaged[i] && !engFailed[i];
            }
            val[(int)S.Hyd1] = 210f * Mathf.Max(pump[0], pump[1]) * Mathf.Max(0f, 1f - .25f * CountLost("hydL", 50f));
            val[(int)S.Hyd2] = 210f * Mathf.Max(pump[2], pump[3]) * Mathf.Max(0f, 1f - .25f * CountLost("hydR", 50f));
            // lights
            var gearState = aircraft.gearState; bool down = gearState == LandingGear.GearState.LockedExtended;
            float ralt = aircraft.radarAlt, climb = vel.y;
            lights[(int)Lt.GearNose] = down && gearNose; lights[(int)Lt.GearL] = down && gearL; lights[(int)Lt.GearR] = down && gearR;
            lights[(int)Lt.Fire] = anyFire || tankFire;
            lights[(int)Lt.HydFail] = val[(int)S.Hyd1] < 100f || val[(int)S.Hyd2] < 100f;
            lights[(int)Lt.Gear] = !down && ralt < 300f && speed < 111.1f && climb < 1f;
            lights[(int)Lt.FuelLow] = aircraft.GetFuelLevel() < .15f;
            lights[(int)Lt.LowAlt] = !down && speed > 30f && (ralt < 100f || (ralt < 600f && climb < -2f && ralt / -climb < 6f));
            lights[(int)Lt.EngFail] = anyFail;
            lights[(int)Lt.Sweeping] = Time.time < sweepUntil;
            lights[(int)Lt.WingDmg] = AnyLost("wing", 60f);
            lights[(int)Lt.TailDmg] = AnyLost("tail", 60f);
            lights[(int)Lt.FuseDmg] = AnyLost("fuse", 60f);
            lights[(int)Lt.CabinDmg] = AnyLost("cabin", 80f);
            lights[(int)Lt.AoACrit] = aoa > 14f && speed > 30f;
            lights[(int)Lt.FuelLeak] = tankLeak;
            lights[(int)Lt.EngDmg] = anyDmg;
            var inputs = aircraft.GetInputs(); lights[(int)Lt.Brake] = inputs != null && inputs.brake > .1f;
            lights[(int)Lt.OverG] = g > 2.5f || g < -.5f;
            float pitch = -Mathf.DeltaAngle(0f, tf.eulerAngles.x), roll = -Mathf.DeltaAngle(0f, tf.eulerAngles.z);
            foreach (var pc in pieces) Apply(pc, pitch, roll);
            UpdateScreens(pitch, roll);
        }

        float Value(Piece pc)
        {
            int e = pc.engine;
            switch ((S)pc.source)
            {
                case S.RPM: return e >= 0 && e < 4 ? rpm[e] : float.NaN;
                case S.EGT: return e >= 0 && e < 4 ? egt[e] : float.NaN;
                case S.OilP: return e >= 0 && e < 4 && engValid[e] ? oilP[e] : float.NaN;
                case S.OilT: return e >= 0 && e < 4 && engValid[e] ? oilT[e] : float.NaN;
                case S.FuelP: return e >= 0 && e < 4 && engValid[e] ? fuelP[e] : float.NaN;
                case S.EngineValid: return e >= 0 && e < 4 && engValid[e] ? 1f : 0f;
                default: return val[pc.source];
            }
        }

        // piecewise-linear calibration with scale-end stops (wrap: modulo the period) - the same as tu160_cockpit.inst_angle
        internal static float Calibrate(float[] pv, float[] pa, float wrap, float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v) || pv == null || pv.Length < 2) return float.NaN;
            if (wrap > 0f) v = pv[0] + Mathf.Repeat(v - pv[0], wrap);
            bool rising = pv[pv.Length - 1] >= pv[0];
            int n = pv.Length;
            if (rising ? v <= pv[0] : v >= pv[0]) return pa[0];
            if (rising ? v >= pv[n - 1] : v <= pv[n - 1]) return pa[n - 1];
            for (int i = 1; i < n; i++)
                if (rising ? v <= pv[i] : v >= pv[i]) { float t = (v - pv[i - 1]) / (pv[i] - pv[i - 1]); return pa[i - 1] + t * (pa[i] - pa[i - 1]); }
            return pa[n - 1];
        }

        void Apply(Piece pc, float pitch, float roll)
        {
            switch (pc.kind)
            {
                case Kind.Needle:
                case Kind.Card:
                {
                    float v = Value(pc); float a = Calibrate(pc.pv, pc.pa, pc.wrap, v);
                    pc.value = v; pc.shown = a;
                    if (float.IsNaN(a)) a = pc.rest;
                    if (float.IsNaN(pc.angle) || Mathf.Abs(Mathf.DeltaAngle(a, pc.angle)) > .01f) { pc.angle = a; pc.pivot.localRotation = pc.baseRot * Quaternion.Euler(0f, 0f, -(a - pc.rest)); }
                    break;
                }
                case Kind.Flag: SetOn(pc, Value(pc) < .5f); break;
                case Kind.Lamp: SetOn(pc, pc.light == (int)Lt.FireEngine ? pc.engine >= 0 && pc.engine < 4 && engFailed[pc.engine] : lights[pc.light]); break;
                case Kind.Annun: SetOn(pc, lights[pc.light]); break;
                case Kind.Digit:
                {
                    float v = Value(pc); pc.value = v;
                    int d = pc.blank;
                    if (!float.IsNaN(v))
                    {
                        int iv = (int)Mathf.Clamp(Mathf.Floor(v), 0f, 999999f); int p10 = 1; for (int i = 0; i < pc.place; i++) p10 *= 10;
                        d = pc.lead && iv < p10 ? pc.blank : iv / p10 % 10;
                    }
                    SetDigit(pc, d); break;
                }
                case Kind.Ball:
                    pc.value = pitch; pc.shown = roll;
                    if (float.IsNaN(pc.lastPitch) || Mathf.Abs(pitch - pc.lastPitch) > .05f || Mathf.Abs(Mathf.DeltaAngle(roll, pc.lastRoll)) > .05f) BuildBall(pc, pitch, roll);
                    break;
            }
        }

        static void SetOn(Piece pc, bool on)
        {
            int s = on ? 1 : 0; if (pc.on == s) return;
            pc.on = s; pc.pivot.localScale = on ? Vector3.one : Vector3.zero;
        }

        static void SetDigit(Piece pc, int d)
        {
            if (pc.digit == d) return; pc.digit = d;
            float u0 = pc.uv0.x + d * pc.du, v0 = pc.uv0.y;
            pc.uv[0] = new Vector2(u0, v0); pc.uv[1] = new Vector2(u0 + pc.du, v0); pc.uv[2] = new Vector2(u0 + pc.du, v0 + pc.dv); pc.uv[3] = new Vector2(u0, v0 + pc.dv);
            pc.mesh.uv = pc.uv;
        }

        void SetDead()
        {
            dead = true;
            foreach (var pc in pieces)
            {
                switch (pc.kind)
                {
                    case Kind.Needle: case Kind.Card: pc.angle = pc.rest; pc.shown = float.NaN; pc.pivot.localRotation = pc.baseRot; break;
                    case Kind.Flag: SetOn(pc, true); break;
                    case Kind.Lamp: case Kind.Annun: SetOn(pc, false); break;
                    case Kind.Digit: SetDigit(pc, pc.blank); break;
                }
            }
            ScreensDead();
        }

        // ---- ADI ball: the same geometry as tu160_cockpit.adi_ball (clip to the ball n-gon, roll counter-clockwise for a right bank)
        const float LadderTop = .82f;
        int ClipHalf(P4[] src, int n, P4[] dst, float nx, float ny, float off)
        {
            int m = 0; if (n == 0) return 0;
            var a = src[n - 1]; float da = a.x * nx + a.y * ny - off;
            for (int i = 0; i < n; i++)
            {
                var b = src[i]; float db = b.x * nx + b.y * ny - off;
                if ((da >= 0) != (db >= 0) && m < dst.Length) { float t = da / (da - db); dst[m++] = new P4(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.u + (b.u - a.u) * t, a.v + (b.v - a.v) * t); }
                if (db >= 0 && m < dst.Length) dst[m++] = b;
                a = b; da = db;
            }
            return m;
        }

        int ClipDisc(int n, float rb)
        {
            float inner = rb * Mathf.Cos(Mathf.PI / disc.Length); bool inside = true;
            for (int i = 0; i < n; i++) inside &= clipA[i].x * clipA[i].x + clipA[i].y * clipA[i].y <= inner * inner;
            if (inside) return n;
            for (int i = 0; i < disc.Length && n >= 3; i++)
            {
                var a = disc[i]; var b = disc[(i + 1) % disc.Length]; float nx = -(b.y - a.y), ny = b.x - a.x;
                n = ClipHalf(clipA, n, clipB, nx, ny, nx * a.x + ny * a.y);
                Array.Copy(clipB, clipA, n);
            }
            return n;
        }

        void Emit(int n, float z, float c, float s)
        {
            if (n < 3) return; int o = bv.Count;
            for (int i = 0; i < n; i++) { var p = clipA[i]; bv.Add(new Vector3(p.x * c - p.y * s, p.x * s + p.y * c, -z)); bn.Add(Vector3.back); bu.Add(new Vector2(p.u, p.v)); }
            for (int i = 1; i < n - 1; i++) { bt.Add(o); bt.Add(o + i + 1); bt.Add(o + i); }       // front face toward the pilot (local -z)
        }

        void Rect(float x0, float y0, float x1, float y1, Vector2 ua, Vector2 ub, float rb, float c, float s, float z)
        {
            if (y1 < -rb || y0 > rb) return;
            clipA[0] = new P4(x0, y0, ua.x, ua.y); clipA[1] = new P4(x1, y0, ub.x, ua.y); clipA[2] = new P4(x1, y1, ub.x, ub.y); clipA[3] = new P4(x0, y1, ua.x, ub.y);
            int n = ClipDisc(4, rb);
            n = ClipHalf(clipA, n, clipB, 0f, -1f, -LadderTop * rb); Array.Copy(clipB, clipA, n);     // below the bank index (tu160_cockpit.ADI_LADDER_TOP)
            Emit(n, z, c, s);
        }

        void BuildBall(Piece pc, float pitch, float roll)
        {
            float rb = pc.rb, k = rb / pc.window, p = Mathf.Clamp(pitch, -90f, 90f), yh = -p * k;
            float rr = roll * Mathf.Deg2Rad, c = Mathf.Cos(rr), s = Mathf.Sin(rr);
            bv.Clear(); bn.Clear(); bu.Clear(); bt.Clear();
            for (int i = 0; i < disc.Length; i++) clipB[i] = new P4(disc[i].x, disc[i].y, pc.sky.x, pc.sky.y);
            Emit(ClipHalf(clipB, disc.Length, clipA, 0f, 1f, yh), pc.z0, c, s);
            for (int i = 0; i < disc.Length; i++) clipB[i] = new P4(disc[i].x, disc[i].y, pc.earth.x, pc.earth.y);
            Emit(ClipHalf(clipB, disc.Length, clipA, 0f, -1f, -yh), pc.z0, c, s);
            float th = .030f * rb;
            Rect(-rb, yh - th / 2, rb, yh + th / 2, pc.white, pc.white, rb, c, s, pc.z1);
            for (int q = -85; q <= 85; q += 5)
            {
                if (q == 0) continue;
                float y = yh + q * k, hw = q % 10 == 0 ? .28f * rb : .14f * rb;
                Rect(-hw, y - .009f * rb, hw, y + .009f * rb, pc.white, pc.white, rb, c, s, pc.z1);
                if (q % 10 != 0 || Mathf.Abs(q) > 80) continue;
                float lw = .20f * rb, lh = .12f * rb;
                foreach (var l in pc.labels)
                {
                    if (l.q != Mathf.Abs(q) || l.sky != (q > 0)) continue;
                    for (int sx = -1; sx <= 1; sx += 2) { float cx = sx * (hw + .05f * rb + lw / 2); Rect(cx - lw / 2, y - lh / 2, cx + lw / 2, y + lh / 2, l.a, l.b, rb, c, s, pc.z1); }
                }
            }
            clipA[0] = new P4(0f, .97f * rb, pc.orange.x, pc.orange.y); clipA[1] = new P4(-.06f * rb, .84f * rb, pc.orange.x, pc.orange.y); clipA[2] = new P4(.06f * rb, .84f * rb, pc.orange.x, pc.orange.y);
            Emit(3, pc.z1, c, s);
            var m = pc.mesh; m.Clear(); m.SetVertices(bv); m.SetNormals(bn); m.SetUVs(0, bu); m.SetTriangles(bt, 0);
            pc.lastPitch = pitch; pc.lastRoll = roll;
        }

        void Log()
        {
            var sb = new StringBuilder(4096);
            sb.Append("TU160_INSTRUMENTS t=").Append(Time.time.ToString("F1", CultureInfo.InvariantCulture)).Append(dead ? " DEAD" : "");
            foreach (var pc in pieces)
            {
                if (pc.kind == Kind.Lamp || pc.kind == Kind.Annun || pc.kind == Kind.Flag) continue;
                sb.Append(" | ").Append(pc.id).Append(' ').Append(pc.sourceName).Append('=').Append(pc.value.ToString("0.###", CultureInfo.InvariantCulture));
                if (pc.kind == Kind.Ball) sb.Append(" pitch/roll");
                else if (pc.kind == Kind.Digit) sb.Append(" digit=").Append(pc.digit == pc.blank ? "_" : pc.digit.ToString(CultureInfo.InvariantCulture));
                else sb.Append(" deg=").Append(pc.shown.ToString("0.#", CultureInfo.InvariantCulture)).Append(" pivotZ=").Append((Quaternion.Inverse(pc.baseRot) * pc.pivot.localRotation).eulerAngles.z.ToString("0.#", CultureInfo.InvariantCulture));
            }
            sb.Append(" | LIT:");
            for (int i = 0; i < (int)Lt.Count; i++) if (lights[i]) sb.Append(' ').Append(((Lt)i).ToString());
            for (int i = 0; i < 4; i++) if (engFailed[i]) sb.Append(" FireEngine").Append(i + 1);
            sb.Append(" | FLAGS:");
            foreach (var pc in pieces) if (pc.kind == Kind.Flag && pc.on == 1) sb.Append(' ').Append(pc.id);
            TU160RuntimePlugin.Log.LogInfo(sb.ToString());
            LogScreens();
        }

        void OnDestroy()
        {
            for (int i = 0; i < 4; i++)
                if (engines[i] is Component c && c) { if (onDisable[i] != null) engines[i].OnEngineDisable -= onDisable[i]; if (onDamage[i] != null) engines[i].OnEngineDamage -= onDamage[i]; }
            foreach (var t in tanks) if (t && Tanks.TryGetValue(t, out var r) && r == this) Tanks.Remove(t);
            foreach (var pc in pieces) if (pc.filter && pc.original && pc.filter.sharedMesh == pc.mesh) pc.filter.sharedMesh = pc.original;
            ScreensDestroy();
            foreach (var m in owned) if (m) Destroy(m);
            if (glow) Destroy(glow);
            if (lampGlow) Destroy(lampGlow);
        }
    }
}
