// SU34Instruments (RUNTIME.md feature 10; port of Tu-160 TU160Instruments.cs 0.5.3 / 0.6.0): functional cockpit needles, standby ADI ball,
// counters, lamps and the data of the runtime screens (SU34Screens.cs, partial class), visual only, gated to key SU34.
//
// The builder leaves one pivot Transform per live piece under SU34Names.InstrumentRoot ("SU34_Instruments", a child of the cockpit part's
// visual) whose NAME carries the calibration: "SU34I|kind|id|source|engine|wrap|rest|v:a,v:a,...|extra" (COCKPIT.md; one spec shared with
// the art generator). No runtime component is serialized in the prefab; a gated postfix on Unit.InitializeUnit attaches this reader to the
// cockpit part. Writes only the pivots' local rotation / scale, owned per-instance meshes (ADI ball, counter digits, screens) and owned
// per-aircraft material copies. A needle turns about its panel normal: localRotation = base orientation (kept at bind) x Euler(0, 0, -deg).
// Updates at 20 Hz while the cockpit set is drawn (or the debug log is due), no per-frame allocation; a destroyed / detached cockpit, a
// disabled aircraft or ejected crew parks every needle, darkens every light and blanks the screens.
// NO PART NAMES: engines are the native IEngine list ordered left to right by root-frame x; gear legs by position (nose = foremost, mains by
// side); damage groups and hydraulic sides come from the generated numeric plan (SU34Names.Plan*), bound to live parts by root-frame centre.
// Native readings (public, read-only): speed km/h = Aircraft.speed x 3.6; Mach = speed / LevelInfo.GetSpeedOfSound(height); altitude =
// GlobalPosition().y; climb = CockpitRB().velocity.y; heading = eulerAngles.y; g = (accel + up) . aircraft up, lightly smoothed; AoA from the
// cockpit body velocity; fuel = GetFuelQuantity / GetFuelLevel; RPM = IEngine.GetRPMRatio; engine fire = IEngine.OnEngineDisable; engine
// damage = IEngine.OnEngineDamage; tank fire / rupture = FuelTank.UpdateStatus (postfix observer); gear = Aircraft.gearState; brake =
// GetInputs().brake; part damage = UnitPart.hitPoints / IsDetached; bearing = nearest friendly airbase (once a second).
// GAME APPROXIMATIONS (SU34InstrumentLogic; the game simulates no gas temperature, oil or hydraulics; README Limitations): EGT, oil
// pressure / temperature, fuel pressure, hydraulic systems 1 (left engine pump) / 2 (right engine pump) less 25 % per lost control surface
// of that side.
// Debug: [Debug] LogInstruments (default false) or env SU34_LOG_INSTRUMENTS=1 logs every 2 s one "SU34_INSTRUMENTS" line (native value,
// displayed value, pivot angle, lit lights) and one "SU34_SCREENS" line.
// R1 fix C3 (transactional bind): every node is parsed and validated (SU34NodeSpec) and its mesh / renderer resolved BEFORE anything changes;
// a malformed node is skipped with a WarnOnce while the others bind; each piece applies its changes in its own try (undone on failure);
// every original shared material / mesh is recorded once (SU34SwapLedger) and restored before OnDestroy frees the owned glow materials
// and meshes. A screen error only darkens that screen (SU34Screens.cs), never the needles.
// R1 fix C2: damage-plan centres leave out colliders under a spawned weapon mount (Hardpoint.spawnedPrefab) or of another unit (stores),
// so the loadout cannot move a part off its plan item.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SU34Runtime
{
    // R4 (R2a): the instrument enums live in SU34RuntimeLogic.cs (offline-tested name lists without the Count sentinel)
    using Kind = SU34GaugeKind;
    using S = SU34GaugeSource;
    using Lt = SU34GaugeLight;
    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class SU34Patch_InstrumentsInit
    {
        static bool Prepare() { SU34Instruments.EnsureConfig(); return true; }

        static void Postfix(Unit __instance)
        {
            try
            {
                // every unit spawn runs this: the cheapest test first
                if (!(__instance is Aircraft a) || !SU34Plugin.IsOwned(a) || a.cockpit == null) return;
                if (!SU34Plugin.On(SU34Instruments.InstrumentsSwitch) && !SU34Plugin.On(SU34Instruments.ScreensSwitch)) return;
                if (a.cockpit.GetComponent<SU34Instruments>() != null) return;
                var root = SU34Instruments.FindRoot(a.cockpit.transform);
                if (root == null) { SU34Log.InfoOnce("instruments:noroot", "instruments: no " + SU34Names.InstrumentRoot + " metadata under the cockpit part; static panel kept."); return; }
                var reader = a.cockpit.gameObject.AddComponent<SU34Instruments>();
                try { reader.Bind(a, root); }
                catch (Exception e) { SU34Log.Error("instruments did not bind; static panel kept: " + e); UnityEngine.Object.Destroy(reader); }
            }
            catch (Exception e) { SU34Log.WarnOnce("instruments:init", "instruments skipped: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(FuelTank), nameof(FuelTank.UpdateStatus))]
    static class SU34Patch_InstrumentsTankStatus
    {
        static void Postfix(FuelTank __instance, bool ruptured, bool onFire)
        {
            if (__instance != null && SU34Instruments.Tanks.Count > 0 && SU34Instruments.Tanks.TryGetValue(__instance, out var r) && r != null) r.OnTank(ruptured, onFire);
        }
    }

    public sealed partial class SU34Instruments : MonoBehaviour
    {
        internal static readonly Dictionary<FuelTank, SU34Instruments> Tanks = new Dictionary<FuelTank, SU34Instruments>();
        internal static ConfigEntry<bool> InstrumentsSwitch, ScreensSwitch, LogConfig;
        internal static ConfigEntry<string> ShaderConfig;
        static bool configDone, logEnv;

        internal static void EnsureConfig()
        {
            if (configDone) return;
            configDone = true;
            InstrumentsSwitch = SU34Plugin.BindSwitch("Features", "Instruments", true, "Cockpit needles, standby ADI, counters and lamps driven from native values.");
            ScreensSwitch = SU34Plugin.BindSwitch("Features", "Screens", true, "Runtime MFD and standby pages (ND, DMG, ENG/SYS, CAS, STBY; PFD where a face asks for it). Off = dark glass.");
            LogConfig = SU34Plugin.BindSwitch("Debug", "LogInstruments", false, "Log the instruments and screens (native value, displayed value, pivot angle, lit lights) every 2 s.");
            ShaderConfig = SU34Plugin.Instance != null ? SU34Plugin.Instance.Config.Bind("Debug", "ScreensShader", "", "Shader tried first for the screens (QA; empty = Sprites/Default, then UI/Default).") : null;
            logEnv = Environment.GetEnvironmentVariable("SU34_LOG_INSTRUMENTS") == "1";
        }


        sealed class Piece
        {
            public Kind kind; public string id, sourceName; public int source = -1, light = -1, engine; public float wrap, rest; public float[] pv, pa;
            public Transform pivot; public Quaternion baseRot = Quaternion.identity; public MeshFilter filter; public Mesh original, mesh; public float angle = float.NaN, value = float.NaN, shown = float.NaN;
            public int on = -1, digit = -2;
            public float rb, window, z0, z1, lastPitch = float.NaN, lastRoll = float.NaN; public Vector2 sky, earth, white, orange; public Label[] labels;
            public int place, blank; public bool lead; public float hw, hh, du, dv; public Vector2 uv0; public readonly Vector2[] uv = new Vector2[4];
        }
        struct Label { public int q; public bool sky; public Vector2 a, b; }
        struct P4 { public float x, y, u, v; public P4(float x, float y, float u, float v) { this.x = x; this.y = y; this.u = u; this.v = v; } }

        const int ME = ScreenData.MaxEngines;
        readonly List<Piece> pieces = new List<Piece>();
        readonly List<Mesh> owned = new List<Mesh>();
        Material glow, lampGlow;
        /// <summary>C3: original shared materials / meshes of every renderer / filter the instruments and screens change.</summary>
        readonly SU34SwapLedger<Renderer, Material> matLedger = new SU34SwapLedger<Renderer, Material>();
        readonly SU34SwapLedger<MeshFilter, Mesh> meshLedger = new SU34SwapLedger<MeshFilter, Mesh>();
        int skippedNodes;
        readonly float[] val = new float[(int)S.Count];
        readonly float[] rpm = new float[ME], thr = new float[ME], egt = new float[ME], oilP = new float[ME], oilT = new float[ME], fuelP = new float[ME], pump = new float[ME];
        readonly bool[] engValid = new bool[ME], engFailed = new bool[ME], engDamaged = new bool[ME], lights = new bool[(int)Lt.Count];
        readonly IEngine[] engines = new IEngine[ME]; readonly UnitPart[] engineParts = new UnitPart[ME];
        readonly Action[] onDisable = new Action[ME], onDamage = new Action[ME];
        int engineCount;
        UnitPart[] planParts = new UnitPart[0];
        LandingGear gearNose, gearL, gearR; FuelTank[] tanks = new FuelTank[0];
        Aircraft aircraft; UnitPart cockpitPart; Renderer probe; Transform airbase; float nextAirbase, nextRefresh, nextLog, gMax = 1f, gSmooth = float.NaN;
        bool ready, dead, tankFire, tankLeak, reported;
        readonly List<Vector3> bv = new List<Vector3>(1024); readonly List<Vector3> bn = new List<Vector3>(1024);
        readonly List<Vector2> bu = new List<Vector2>(1024); readonly List<int> bt = new List<int>(2048);
        readonly P4[] clipA = new P4[160], clipB = new P4[160]; readonly P4[] disc = new P4[48];

        internal static Transform FindRoot(Transform t)
        {
            if (t.name == SU34Names.InstrumentRoot) return t;
            for (int i = 0; i < t.childCount; i++) { var r = FindRoot(t.GetChild(i)); if (r != null) return r; }
            return null;
        }

        static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        static void Need(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        void SkipNode(string name, string why)
        {
            skippedNodes++;
            SU34Log.WarnOnce("instruments:node:" + name, "instruments: node '" + name + "' skipped (" + why + "); the other pieces bind.");
        }

        bool OursMat(Material m) => m != null && (m == glow || m == lampGlow || (screenMat != null && m == screenMat));
        bool OursMesh(Mesh m) => m != null && owned.Contains(m);
        static Material GetMat(Renderer r) => r != null ? r.sharedMaterial : null;
        static void SetMat(Renderer r, Material m) { if (r != null) r.sharedMaterial = m; }
        static Mesh GetMesh(MeshFilter f) => f != null ? f.sharedMesh : null;
        static void SetMesh(MeshFilter f, Mesh m) { if (f != null) f.sharedMesh = m; }

        /// <summary>Undo one piece / screen: original mesh and material back (only where ours is still shown).</summary>
        void UndoTarget(MeshFilter f, Renderer r)
        {
            try { meshLedger.Restore(f, GetMesh, SetMesh, OursMesh); } catch (Exception) { }
            try { matLedger.Restore(r, GetMat, SetMat, OursMat); } catch (Exception) { }
        }

        void RestoreAllTargets()
        {
            int a = meshLedger.RestoreAll(GetMesh, SetMesh, OursMesh, out int fm), b = matLedger.RestoreAll(GetMat, SetMat, OursMat, out int fr);
            if (fm + fr > 0) SU34Log.WarnOnce("instruments:restore", $"instruments: {fm + fr} originals could not be restored ({a} meshes, {b} materials restored).");
        }

        internal void Bind(Aircraft a, Transform root)
        {
            aircraft = a; cockpitPart = a.cockpit;
            bool instOn = SU34Plugin.On(InstrumentsSwitch), scrOn = SU34Plugin.On(ScreensSwitch);
            // phase 1 (C3): parse + validate every node and resolve its mesh / renderer; nothing in the cockpit changes here
            var good = new List<KeyValuePair<Transform, SU34NodeSpec>>(root.childCount);
            for (int i = 0; i < root.childCount; i++)
            {
                var t = root.GetChild(i);
                var spec = SU34NodeNames.Parse(t.name, SU34Names.InstrumentPrefix, out string err);   // R4: lists without the Count sentinel
                if (spec == null) { SkipNode(t.name, err); continue; }
                if (spec.Screen ? !scrOn : !instOn) continue;
                good.Add(new KeyValuePair<Transform, SU34NodeSpec>(t, spec));
            }
            // phase 2: apply node by node; a failing node is undone and skipped
            foreach (var kv in good)
            {
                var t = kv.Key; var spec = kv.Value;
                var filter = t.GetComponentInChildren<MeshFilter>(true); var r = t.GetComponentInChildren<MeshRenderer>(true);
                if (filter == null || filter.sharedMesh == null || r == null) { SkipNode(t.name, spec.Screen ? "screen without content quad" : "piece without mesh"); continue; }
                if (spec.Screen) { screens.Add(new Mfd { id = spec.Id, pivot = t, w = spec.W, h = spec.H, page = spec.Page, filter = filter, renderer = r }); continue; }
                var pc = new Piece { id = spec.Id, sourceName = spec.SourceName, engine = spec.Engine, wrap = spec.Wrap, rest = spec.Rest, pivot = t, baseRot = t.localRotation,
                    kind = (Kind)spec.Kind, light = spec.Light, source = spec.Source, pv = spec.Pv, pa = spec.Pa, filter = filter };
                try
                {
                    if (pc.kind == Kind.Ball) ParseBall(pc, spec);
                    if (pc.kind == Kind.Annun) glow = Emissive(r, glow, true, 8f);
                    if (pc.kind == Kind.Lamp || pc.kind == Kind.Digit) lampGlow = Emissive(r, lampGlow, false, 3f);
                    if (pc.kind == Kind.Digit) ParseDigit(pc, spec);
                }
                catch (Exception e) { UndoTarget(filter, r); SkipNode(t.name, "apply failed: " + e.Message); continue; }
                if (probe == null) probe = r;
                pieces.Add(pc);
            }
            if (pieces.Count == 0 && screens.Count == 0) { RestoreAllTargets(); throw new InvalidOperationException("No usable instrument pieces and no screens (" + skippedNodes + " nodes skipped)"); }
            BindEngines(a);
            BindGear(a);
            BindPlan(a);
            tanks = a.GetFuelTanks().ToArray(); foreach (var t in tanks) if (t != null) Tanks[t] = this;
            BindScreens();
            ready = true; SetDead(); dead = false;
            SU34Log.Info("instruments bound: " + pieces.Count + " pieces, " + screens.Count + " screens, " + skippedNodes + " nodes skipped, " + engineCount + " engines (design " + SU34Names.EngineCount +
                "), gear " + (gearNose != null ? "N" : "-") + (gearL != null ? "L" : "-") + (gearR != null ? "R" : "-") + ", tanks " + tanks.Length + ".");
        }

        // engines: the native IEngine list, ordered left to right by root-frame x (no names); gauge / page index 0 = left
        void BindEngines(Aircraft a)
        {
            var list = new List<KeyValuePair<float, IEngine>>();
            if (a.engineStates != null)
                foreach (var e in a.engineStates)
                {
                    if (e == null || !(e is Component c) || c == null) continue;
                    list.Add(new KeyValuePair<float, IEngine>(a.transform.InverseTransformPoint(c.transform.position).x, e));
                }
            list.Sort((x, y) => x.Key.CompareTo(y.Key));
            engineCount = Math.Min(list.Count, ME);
            if (list.Count != SU34Names.EngineCount) SU34Log.WarnOnce("instruments:engines", $"instruments: {list.Count} native engines, design {SU34Names.EngineCount}.");
            for (int i = 0; i < engineCount; i++)
            {
                var e = list[i].Value; engines[i] = e; engineParts[i] = (e as Component).GetComponentInParent<UnitPart>();
                int k = i; onDisable[k] = () => engFailed[k] = true; onDamage[k] = () => engDamaged[k] = true;
                e.OnEngineDisable += onDisable[k]; e.OnEngineDamage += onDamage[k];
            }
        }

        void BindGear(Aircraft a)
        {
            var legs = new List<LandingGear>();
            foreach (var p in a.partLookup) if (p != null && p.parentUnit == a) foreach (var g in p.GetComponentsInChildren<LandingGear>(true)) if (!legs.Contains(g)) legs.Add(g);
            if (legs.Count < 3) { SU34Log.WarnOnce("instruments:gear", "instruments: " + legs.Count + " gear legs (expected 3); gear lamps use what exists."); }
            float zmax = float.MinValue;
            foreach (var g in legs) { var lp = a.transform.InverseTransformPoint(g.transform.position); if (lp.z > zmax) { zmax = lp.z; gearNose = g; } }
            float xmin = float.MaxValue, xmax = float.MinValue;
            foreach (var g in legs)
            {
                if (g == gearNose) continue;
                float x = a.transform.InverseTransformPoint(g.transform.position).x;
                if (x < xmin) { xmin = x; gearL = g; }
                if (x > xmax) { xmax = x; gearR = g; }
            }
            if (gearL == gearR && legs.Count > 1) gearR = null;
        }

        // damage-page plan: live parts bound to the generated plan items by root-frame centre (SU34PlanLogic.Bind; no names)
        void BindPlan(Aircraft a)
        {
            var live = new List<UnitPart>();
            foreach (var p in a.partLookup) if (p != null && p.parentUnit == a && !live.Contains(p)) live.Add(p);
            // C2: spawned weapon mounts (Hardpoint.spawnedPrefab) and their stores are loadout-dependent: their colliders never move a centre
            var mountRoots = new HashSet<Transform>();
            var wm = a.weaponManager;
            if (wm != null && wm.hardpointSets != null && SU34Contacts.HardpointSpawnedPrefab != null)
                foreach (var set in wm.hardpointSets)
                {
                    if (set?.hardpoints == null) continue;
                    foreach (var hp in set.hardpoints) { var go = hp != null ? SU34Contacts.HardpointSpawnedPrefab(hp) : null; if (go != null) mountRoots.Add(go.transform); }
                }
            var centres = new float[live.Count * 3];
            var scratch = new float[12];
            var cols = new List<Collider>(64);
            var boxes = new List<SU34Aabb>(64); var skip = new List<bool>(64);
            int skippedCols = 0;
            for (int i = 0; i < live.Count; i++)
            {
                boxes.Clear(); skip.Clear();
                cols.Clear(); live[i].GetComponentsInChildren(true, cols);
                foreach (var c in cols)
                {
                    if (c == null || c is WheelCollider || c.GetComponentInParent<UnitPart>(true) != live[i] || c.GetComponentInParent<LandingGear>(true) != null) continue;
                    bool mount = UnderAny(c.transform, mountRoots, live[i].transform);
                    if (!mount) { var u = c.GetComponentInParent<Unit>(true); mount = u != null && u != a; }
                    if (mount) skippedCols++;
                    boxes.Add(mount ? SU34Aabb.Empty : RootBox(a.transform, c, scratch)); skip.Add(mount);
                }
                Vector3 ctr = SU34PlanCentreLogic.Centre(boxes, skip, out float cx, out float cy, out float cz) ? new Vector3(cx, cy, cz)
                    : a.transform.InverseTransformPoint(live[i].transform.position);
                centres[i * 3] = ctr.x; centres[i * 3 + 1] = ctr.y; centres[i * 3 + 2] = ctr.z;
            }
            var map = SU34PlanLogic.Bind(centres, SU34Names.PlanCentres, SU34Config.Cockpit.PlanBindMaxDistance, out int bound);
            planParts = new UnitPart[SU34Names.PlanCount];
            for (int i = 0; i < map.Length && i < planParts.Length; i++) planParts[i] = map[i] >= 0 ? live[map[i]] : null;
            if (skippedCols > 0) SU34Log.Verbose($"damage plan: {skippedCols} mount / store colliders left out of the part centres ({mountRoots.Count} spawned mounts).");
            if (bound != SU34Names.PlanCount || bound != live.Count)
                SU34Log.WarnOnce("instruments:plan", $"damage plan: {bound} of {SU34Names.PlanCount} plan items bound to {live.Count} live parts (unbound items draw dark; bundle and design differ).");
        }

        /// <summary>True when t is (under) one of the roots, walking up to (not past) stop.</summary>
        static bool UnderAny(Transform t, HashSet<Transform> roots, Transform stop)
        {
            if (roots.Count == 0) return false;
            for (var x = t; x != null; x = x.parent)
            {
                if (roots.Contains(x)) return true;
                if (x == stop) return false;
            }
            return false;
        }

        /// <summary>Root-frame AABB of a collider from its local shape (same mapping as SU34Contacts).</summary>
        internal static SU34Aabb RootBox(Transform root, Collider c, float[] a)
        {
            Vector3 min, max; Matrix4x4 m;
            switch (c)
            {
                case BoxCollider b: min = b.center - b.size * 0.5f; max = b.center + b.size * 0.5f; m = root.worldToLocalMatrix * c.transform.localToWorldMatrix; break;
                case SphereCollider sp: { var r = new Vector3(sp.radius, sp.radius, sp.radius); min = sp.center - r; max = sp.center + r; m = root.worldToLocalMatrix * c.transform.localToWorldMatrix; break; }
                case CapsuleCollider cap:
                {
                    var e = new Vector3(cap.radius, cap.radius, cap.radius); float h = Mathf.Max(cap.height * 0.5f, cap.radius);
                    if (cap.direction == 0) e.x = h; else if (cap.direction == 1) e.y = h; else e.z = h;
                    min = cap.center - e; max = cap.center + e; m = root.worldToLocalMatrix * c.transform.localToWorldMatrix; break;
                }
                case MeshCollider mc when mc.sharedMesh != null: { var mb = mc.sharedMesh.bounds; min = mb.min; max = mb.max; m = root.worldToLocalMatrix * c.transform.localToWorldMatrix; break; }
                default: { var wb = c.bounds; min = wb.min; max = wb.max; m = root.worldToLocalMatrix; break; }
            }
            a[0] = m.m00; a[1] = m.m01; a[2] = m.m02; a[3] = m.m03; a[4] = m.m10; a[5] = m.m11; a[6] = m.m12; a[7] = m.m13; a[8] = m.m20; a[9] = m.m21; a[10] = m.m22; a[11] = m.m23;
            return SU34Aabb.FromLocalBox(min.x, min.y, min.z, max.x, max.y, max.z, a);
        }

        Material Emissive(MeshRenderer r, Material made, bool baseAsEmission, float intensity)
        {
            var src = r.sharedMaterial;
            if (src == null || src == made) return made;
            matLedger.Record(r, src);   // C3: original back on undo / destroy
            if (made == null)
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

        void ParseBall(Piece pc, SU34NodeSpec spec)
        {
            var v = spec.Ball;
            pc.rb = v[0]; pc.window = v[1]; pc.z0 = v[2]; pc.z1 = v[3];
            pc.sky = new Vector2(v[4], v[5]); pc.earth = new Vector2(v[6], v[7]); pc.white = new Vector2(v[8], v[9]); pc.orange = new Vector2(v[10], v[11]);
            int nl = spec.LabelQ != null ? spec.LabelQ.Length : 0; pc.labels = new Label[nl];
            for (int i = 0; i < nl; i++)
            {
                var u = spec.LabelUv;
                pc.labels[i] = new Label { sky = spec.LabelSky[i], q = spec.LabelQ[i], a = new Vector2(u[i * 4], u[i * 4 + 1]), b = new Vector2(u[i * 4 + 2], u[i * 4 + 3]) };
            }
            for (int i = 0; i < disc.Length; i++) { float t = i * 2f * Mathf.PI / disc.Length; disc[i] = new P4(pc.rb * Mathf.Cos(t), pc.rb * Mathf.Sin(t), 0, 0); }
            pc.original = pc.filter.sharedMesh; pc.mesh = new Mesh { name = pc.id + "_Live" }; pc.mesh.MarkDynamic(); owned.Add(pc.mesh);
            meshLedger.Record(pc.filter, pc.original); pc.filter.sharedMesh = pc.mesh;
            BuildBall(pc, 0f, 0f);
        }

        void ParseDigit(Piece pc, SU34NodeSpec spec)
        {
            pc.place = spec.Place; pc.hw = spec.Hw; pc.hh = spec.Hh; pc.uv0 = new Vector2(spec.U0, spec.V0);
            pc.du = spec.Du; pc.dv = spec.Dv; pc.blank = spec.Blank; pc.lead = spec.Lead;
            pc.original = pc.filter.sharedMesh;
            var m = new Mesh { name = pc.id + "_Live" }; m.MarkDynamic();
            m.vertices = new[] { new Vector3(-pc.hw, -pc.hh, 0), new Vector3(pc.hw, -pc.hh, 0), new Vector3(pc.hw, pc.hh, 0), new Vector3(-pc.hw, pc.hh, 0) };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.uv = new Vector2[4]; m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            pc.mesh = m; owned.Add(m); meshLedger.Record(pc.filter, pc.original); pc.filter.sharedMesh = m; SetDigit(pc, pc.blank);
        }

        internal void OnTank(bool ruptured, bool onFire) { if (ruptured) tankLeak = true; if (onFire) tankFire = true; }

        void LateUpdate()
        {
            if (ready) PumpScreens();
            if (!ready || Time.time < nextRefresh) return;
            nextRefresh = Time.time + SU34Config.Cockpit.RefreshPeriod;
            bool log = (logEnv || (LogConfig != null && LogConfig.Value)) && Time.time >= nextLog;
            bool drawn = probe != null ? probe.enabled : AnyScreenDrawn();
            if (!drawn && !log) return;      // cockpit set not drawn (exterior view, other aircraft)
            try { Refresh(); if (log) { nextLog = Time.time + 2f; Log(); } }   // screen errors are caught inside (ScreensFail / DropScreen): needles keep running
            catch (Exception e) { if (!reported) { reported = true; SU34Log.Error("instruments stopped: " + e); } SetDead(); ready = false; }
        }

        static bool Lost(UnitPart p, float hp) => p == null || p.IsDetached() || p.hitPoints < hp;

        bool GroupLost(int group, float hp)
        {
            var g = SU34Names.PlanGroup;
            for (int i = 0; i < planParts.Length; i++) if (g[i] == group && planParts[i] != null && Lost(planParts[i], hp)) return true;
            return false;
        }

        int ControlLost(int side, float hp)
        {
            int n = 0; var c = SU34Names.PlanControl; var s = SU34Names.PlanSide;
            for (int i = 0; i < planParts.Length; i++) if (c[i] && s[i] == side && planParts[i] != null && Lost(planParts[i], hp)) n++;
            return n;
        }

        void Refresh()
        {
            if (aircraft == null || cockpitPart == null || cockpitPart.IsDetached() || aircraft.disabled || aircraft.HasEjected() || aircraft.CockpitRB() == null) { if (!dead) SetDead(); return; }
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
            if (speed > 10f && cockpitPart.rb != null) { var lv = cockpitPart.transform.InverseTransformDirection(cockpitPart.rb.velocity); aoa = Mathf.Atan2(lv.y, lv.z) * -57.29578f; }
            val[(int)S.AoA] = aoa;
            float fuelKg = aircraft.GetFuelQuantity();
            val[(int)S.FuelT] = fuelKg / 1000f; val[(int)S.FuelKg] = fuelKg;
            var hv = new Vector2(vel.x, vel.z); float gs = hv.magnitude;
            val[(int)S.GroundKmh] = gs * 3.6f;
            val[(int)S.Drift] = gs > 5f ? Mathf.DeltaAngle(heading, Mathf.Atan2(vel.x, vel.z) * Mathf.Rad2Deg) : 0f;
            if (Time.time >= nextAirbase)
            {
                nextAirbase = Time.time + 1f; airbase = null;
                var hq = aircraft.NetworkHQ;
                if (hq != null && hq.TryGetNearestAirbase(tf.position, out var ab) && ab != null && ab.center != null) airbase = ab.center;
            }
            if (airbase != null) { var d = airbase.position - tf.position; val[(int)S.BearingRel] = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg - heading, 360f); }
            else val[(int)S.BearingRel] = float.NaN;
            val[(int)S.Valid] = 1f; val[(int)S.BearingValid] = airbase != null ? 1f : 0f;
            bool anyFire = false, anyFail = false, anyDmg = false;
            for (int i = 0; i < engineCount; i++)
            {
                var e = engines[i]; var ec = e as Component;
                engValid[i] = ec != null && engineParts[i] != null && !engineParts[i].IsDetached();
                float r = engValid[i] ? e.GetRPMRatio() : float.NaN; float mt = engValid[i] ? e.GetMaxThrust() : 0f;
                float t = engValid[i] && mt > 1f ? Mathf.Clamp01(e.GetThrust() / mt) : 0f;
                rpm[i] = engValid[i] ? r * 100f : float.NaN; thr[i] = t;
                bool running = engValid[i] && !engFailed[i] && r >= .05f;
                egt[i] = SU34InstrumentLogic.Egt(engValid[i], engFailed[i], r, t);
                oilP[i] = SU34InstrumentLogic.OilP(running, r, engDamaged[i]);
                oilT[i] = SU34InstrumentLogic.OilT(running, r);
                fuelP[i] = SU34InstrumentLogic.FuelP(running, r, fuelKg > 0f);
                pump[i] = SU34InstrumentLogic.Pump(running, r);
                anyFire |= engFailed[i]; anyFail |= engFailed[i] || !engValid[i]; anyDmg |= engDamaged[i] && !engFailed[i];
            }
            float pumpL = 0f, pumpR = 0f;
            for (int i = 0; i < engineCount; i++) { if (i < (engineCount + 1) / 2) pumpL = Mathf.Max(pumpL, pump[i]); if (i >= engineCount / 2) pumpR = Mathf.Max(pumpR, pump[i]); }
            val[(int)S.Hyd1] = SU34InstrumentLogic.Hyd(pumpL, ControlLost(-1, 50f));
            val[(int)S.Hyd2] = SU34InstrumentLogic.Hyd(pumpR, ControlLost(1, 50f));
            var gearState = aircraft.gearState; bool down = gearState == LandingGear.GearState.LockedExtended;
            float ralt = aircraft.radarAlt, climb = vel.y;
            lights[(int)Lt.GearNose] = down && gearNose != null; lights[(int)Lt.GearL] = down && gearL != null; lights[(int)Lt.GearR] = down && gearR != null;
            lights[(int)Lt.Fire] = anyFire || tankFire;
            lights[(int)Lt.HydFail] = val[(int)S.Hyd1] < 100f || val[(int)S.Hyd2] < 100f;
            lights[(int)Lt.Gear] = !down && ralt < 300f && speed < SU34Config.Cockpit.GearWarnSpeed && climb < 1f;
            lights[(int)Lt.FuelLow] = aircraft.GetFuelLevel() < SU34Config.Cockpit.FuelLowLevel;
            lights[(int)Lt.LowAlt] = !down && speed > 30f && (ralt < 100f || (ralt < 600f && climb < -2f && ralt / -climb < 6f));
            lights[(int)Lt.EngFail] = anyFail;
            lights[(int)Lt.WingDmg] = GroupLost(0, 60f) || GroupLost(1, 60f);
            lights[(int)Lt.TailDmg] = GroupLost(3, 60f);
            lights[(int)Lt.FuseDmg] = GroupLost(2, 60f) || GroupLost(7, 60f);
            lights[(int)Lt.CabinDmg] = GroupLost(4, 80f) || Lost(cockpitPart, 80f);
            lights[(int)Lt.AoACrit] = aoa > SU34Config.Cockpit.AoACriticalDeg && speed > 30f;
            lights[(int)Lt.FuelLeak] = tankLeak;
            lights[(int)Lt.EngDmg] = anyDmg;
            var inputs = aircraft.GetInputs(); lights[(int)Lt.Brake] = inputs != null && inputs.brake > .1f;
            lights[(int)Lt.OverG] = g > SU34Config.Cockpit.OverGPositive || g < SU34Config.Cockpit.OverGNegative;
            float pitch = -Mathf.DeltaAngle(0f, tf.eulerAngles.x), roll = -Mathf.DeltaAngle(0f, tf.eulerAngles.z);
            foreach (var pc in pieces) Apply(pc, pitch, roll);
            UpdateScreens(pitch, roll);
        }

        float Value(Piece pc)
        {
            int e = pc.engine; bool ok = e >= 0 && e < engineCount;
            switch ((S)pc.source)
            {
                case S.RPM: return ok ? rpm[e] : float.NaN;
                case S.EGT: return ok ? egt[e] : float.NaN;
                case S.OilP: return ok && engValid[e] ? oilP[e] : float.NaN;
                case S.OilT: return ok && engValid[e] ? oilT[e] : float.NaN;
                case S.FuelP: return ok && engValid[e] ? fuelP[e] : float.NaN;
                case S.EngineValid: return ok && engValid[e] ? 1f : 0f;
                default: return val[pc.source];
            }
        }

        void Apply(Piece pc, float pitch, float roll)
        {
            switch (pc.kind)
            {
                case Kind.Needle:
                case Kind.Card:
                {
                    float v = Value(pc); float a = SU34InstrumentLogic.Calibrate(pc.pv, pc.pa, pc.wrap, v);
                    pc.value = v; pc.shown = a;
                    if (float.IsNaN(a)) a = pc.rest;
                    if (float.IsNaN(pc.angle) || Mathf.Abs(Mathf.DeltaAngle(a, pc.angle)) > .01f) { pc.angle = a; pc.pivot.localRotation = pc.baseRot * Quaternion.Euler(0f, 0f, -(a - pc.rest)); }
                    break;
                }
                case Kind.Flag: SetOn(pc, Value(pc) < .5f); break;
                case Kind.Lamp: SetOn(pc, pc.light == (int)Lt.FireEngine ? pc.engine >= 0 && pc.engine < engineCount && engFailed[pc.engine] : lights[pc.light]); break;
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

        // ---- ADI ball (standby): clip to the ball n-gon, roll counter-clockwise for a right bank (Tu-160 geometry)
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
            for (int i = 1; i < n - 1; i++) { bt.Add(o); bt.Add(o + i + 1); bt.Add(o + i); }
        }

        void Rect(float x0, float y0, float x1, float y1, Vector2 ua, Vector2 ub, float rb, float c, float s, float z)
        {
            if (y1 < -rb || y0 > rb) return;
            clipA[0] = new P4(x0, y0, ua.x, ua.y); clipA[1] = new P4(x1, y0, ub.x, ua.y); clipA[2] = new P4(x1, y1, ub.x, ub.y); clipA[3] = new P4(x0, y1, ua.x, ub.y);
            int n = ClipDisc(4, rb);
            n = ClipHalf(clipA, n, clipB, 0f, -1f, -LadderTop * rb); Array.Copy(clipB, clipA, n);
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
            var sb = new StringBuilder(4096); var ic = CultureInfo.InvariantCulture;
            sb.Append("SU34_INSTRUMENTS t=").Append(Time.time.ToString("F1", ic)).Append(dead ? " DEAD" : "");
            foreach (var pc in pieces)
            {
                if (pc.kind == Kind.Lamp || pc.kind == Kind.Annun || pc.kind == Kind.Flag) continue;
                sb.Append(" | ").Append(pc.id).Append(' ').Append(pc.sourceName).Append('=').Append(pc.value.ToString("0.###", ic));
                if (pc.kind == Kind.Ball) sb.Append(" pitch/roll");
                else if (pc.kind == Kind.Digit) sb.Append(" digit=").Append(pc.digit == pc.blank ? "_" : pc.digit.ToString(ic));
                else sb.Append(" deg=").Append(pc.shown.ToString("0.#", ic)).Append(" pivotZ=").Append((Quaternion.Inverse(pc.baseRot) * pc.pivot.localRotation).eulerAngles.z.ToString("0.#", ic));
            }
            sb.Append(" | LIT:");
            for (int i = 0; i < (int)Lt.Count; i++) if (lights[i]) sb.Append(' ').Append(((Lt)i).ToString());
            for (int i = 0; i < engineCount; i++) if (engFailed[i]) sb.Append(" FireEngine").Append(i + 1);
            sb.Append(" | FLAGS:");
            foreach (var pc in pieces) if (pc.kind == Kind.Flag && pc.on == 1) sb.Append(' ').Append(pc.id);
            SU34Log.Info(sb.ToString());
            try { LogScreens(); } catch (Exception e) { ScreensFail("log failed", e); }
        }

        void OnDestroy()
        {
            for (int i = 0; i < engineCount; i++)
                if (engines[i] is Component c && c != null) { if (onDisable[i] != null) engines[i].OnEngineDisable -= onDisable[i]; if (onDamage[i] != null) engines[i].OnEngineDamage -= onDamage[i]; }
            foreach (var t in tanks) if (t != null && Tanks.TryGetValue(t, out var r) && r == this) Tanks.Remove(t);
            // C3: every original mesh / material back BEFORE the owned meshes and glow materials are destroyed (no renderer keeps a dead material)
            RestoreAllTargets();
            foreach (var m in owned) if (m != null) Destroy(m);
            if (glow != null) Destroy(glow);
            if (lampGlow != null) Destroy(lampGlow);
        }
    }
}
