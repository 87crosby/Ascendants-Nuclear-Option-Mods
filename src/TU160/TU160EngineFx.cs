// TU160 0.6.3: engine / afterburner effects, runtime side (visual only, gated to key "TU160").
//
// The editor (Source/Editor/TU160EngineFx.cs) leaves under every nozzle a "TU160_FX" root with disabled layer renderers named
// "TU160FX|<layer>|<engine>|<lod>" (core / envelope with LOD0 + LOD1, diamonds, liner, lip, far), a disabled holder
// "TU160FX|materials|<layers>" carrying the native-keyword fallback materials, and on the inner nozzle of each nacelle a
// disabled point light "TU160FX|light|<side>" and an inactive smoke emitter "TU160FX|smoke|<side>". A narrowly gated postfix on
// native Unit.InitializeUnit (as TU160Instruments) adds this driver to the aircraft. It never writes a JetNozzle / Turbofan
// value (thrust, fuel, smoothing, throttle points, IR, thrust transform and failure effect stay native); the one exception is
// the optional [EngineFx] NativeFlameScale (default 1 = untouched), which scales the two VISUAL Afterburner fields
// flameBrightness / nozzleGlowBrightness once at bind.
//
// Inputs (read only): Afterburner.afterburnerAmount of the native JetNozzle (the game's own smoothed 0..1 afterburner, through a
// compiled field getter; if that fails the native formula is rebuilt from the throttle and RPM with the Afterburner's own
// throttleStart / throttleEnd / smoothing), IEngine.GetRPMRatio (idle 0.33, max 1.0), IEngine.OnEngineDisable, the nozzles
// part's IsDetached, Aircraft.disabled / airDensity / radarAlt / speed, the sun's elevation (RenderSettings.sun).
// Per engine, each frame (LateUpdate, no allocation):
//   dry  d = clamp01((rpm - 0.33) / 0.67)
//   heat (liner thermal state) -> 0.08 + 0.5 d^3 + ab, up with tau 1.2 s, down 3 s (8 s once failed / detached / off)
//   core, envelope = ab x ignition overshoot (1.3 -> 1 over 0.15 s when ab rises through 0.05) x brightness
//   diamonds = smoothstep(0.85, 1, rpm) x ab x brightness       (no flame and no diamonds at idle or maximum dry power)
//   liner = 0.18 + 0.82 clamp01(heat) (dull red at idle, red-orange at max dry, yellow-orange in afterburner), lip from heat 0.3
//   far = ab x brightness; light = ab x 4.0 (warm, range 26 m)
//   brightness = Brightness x lerp(NightScale, 1, day), day = smoothstep(-0.10, 0.20, sun elevation sine)
//   lengths: core 0.5 + 0.5 ab, envelope (0.6 + 0.4 ab)(1 + 0.3 (1 - density)), shock-cell spacing 1 + 0.35 (1 - density)
// Per camera (RenderPipelineManager.beginCameraRendering, so QA capture cameras get their own level): effective distance =
// distance x tan(fov / 2) / tan(30 deg) x LodDistanceScale; core / envelope LOD0 < 450 m, LOD1 < 3000 m (fading from 2200),
// diamonds < 600 m, lip < 800 m, liner < 1200 m, far glow 150 m - 14 km (turned to the camera, at least 5 px, brighter from
// behind), light < 300 m. Renderers below 0.002 intensity are switched off; property blocks are pushed only when a value
// changes. A failed engine, a detached / destroyed nozzles part or a disabled aircraft switches that engine's layers off (the
// liner cools); the driver's OnDestroy switches everything off (debris keeps no plume).
// Shader: the bundled "TU160/EngineFx"; if it is missing, unsupported, or env TU160_ENGINEFX_SHADER=fallback, every layer gets
// its fallback material (owned clone of the native additive rocketExhaust1, Particles/Unlit keyword set) driven through
// _BaseColor / _EmissionColor with the same heat ramp (RampKeys = tu160_engine_fx_textures.RAMP_KEYS).
// Config (BepInEx/config/tu160.runtime.cfg, [EngineFx]): Enabled, Quality (0 off, 1 low: LOD1 only, no diamonds / lights,
// 2 full), Brightness, NightScale, Lights, Smoke (default false; world-space smoke on the custom simulation space
// Datum.origin, emitted only above 85 % RPM below 6 km), SoftDepth, NativeFlameScale, LodDistanceScale. Env TU160_ENGINEFX=0
// disables, TU160_LOG_ENGINEFX=1 (or [Debug] LogEngineFx) logs one "TU160_ENGINEFX" line every 2 s.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace TU160Runtime
{
    [HarmonyPatch(typeof(Unit), "InitializeUnit")]
    static class TU160EngineFxInit
    {
        static void Postfix(Unit __instance)
        {
            try
            {
                if (!(__instance is Aircraft a) || !TU160RuntimePlugin.Owned(a) || a.GetComponent<TU160EngineFx>()) return;
                TU160EngineFx.Attach(a);
            }
            catch (Exception e) { TU160RuntimePlugin.Log.LogWarning("Tu-160 engine fx skipped: " + e.Message); }
        }
    }

    public sealed class TU160EngineFx : MonoBehaviour
    {
        internal const string RootName = "TU160_FX";
        // QA hook (Validation/QA/src/TU160QA.EngineFx.cs sets it by reflection): -1 = the config's Quality
        public static int QualityOverride = -1;
        static readonly List<TU160EngineFx> Active = new List<TU160EngineFx>();
        static bool hooked, configTried, envLog, envOff, envFallback; static int cameraErrors;
        static ConfigEntry<bool> cfgEnabled, cfgLights, cfgSmoke, cfgSoftDepth, cfgLog;
        static ConfigEntry<int> cfgQuality; static ConfigEntry<float> cfgBrightness, cfgNight, cfgNative, cfgLodScale;
        static Func<object, float> abGetter; static Type burnerType; static FieldInfo abField;
        static readonly MaterialPropertyBlock Mpb = new MaterialPropertyBlock();
        static readonly int IdIntensity = Shader.PropertyToID("_Intensity"), IdTemp = Shader.PropertyToID("_Temp"), IdPhase = Shader.PropertyToID("_Phase"),
            IdFade = Shader.PropertyToID("_Fade"), IdDepthFade = Shader.PropertyToID("_DepthFade"), IdExposure = Shader.PropertyToID("_Exposure"),
            IdTint = Shader.PropertyToID("_Tint"), IdBaseColor = Shader.PropertyToID("_BaseColor"), IdEmission = Shader.PropertyToID("_EmissionColor");
        // heat ramp (temperature, linear RGB) = Source/Art/tu160_engine_fx_textures.py RAMP_KEYS
        static readonly float[] RampT = { 0f, .15f, .30f, .45f, .60f, .75f, .88f, 1f };
        static readonly Color[] RampC = { new Color(0f, 0f, 0f), new Color(.090f, .004f, 0f), new Color(.420f, .035f, .004f), new Color(1f, .140f, .012f),
            new Color(1f, .300f, .040f), new Color(1f, .520f, .140f), new Color(1f, .760f, .380f), new Color(1f, .930f, .760f) };
        static float dayCache = 1f; static int dayFrame = -1; static float nextSunSearch; static Light sunLight;

        enum K { Core, Envelope, Diamonds, Liner, Lip, Far, Count }          // layer kinds (values)
        enum R { Core0, Core1, Env0, Env1, Diamonds, Liner, Lip, Far, Count } // renderers
        static readonly K[] KindOf = { K.Core, K.Core, K.Envelope, K.Envelope, K.Diamonds, K.Liner, K.Lip, K.Far };
        static readonly string[] KindName = { "core", "envelope", "diamonds", "liner", "lip", "far" };

        sealed class Engine
        {
            public int index; public JetNozzle nozzle; public IEngine engine; public Component engineComp; public UnitPart part; public bool partBound; public object burner; public Transform root;
            public readonly Renderer[] r = new Renderer[(int)R.Count]; public readonly bool[] shown = new bool[(int)R.Count];
            public readonly float[] pushedI = new float[(int)R.Count], pushedT = new float[(int)R.Count], pushedF = new float[(int)R.Count];
            public readonly float[] I = new float[(int)K.Count], T = new float[(int)K.Count];
            public readonly Material[] fallback = new Material[(int)K.Count]; public readonly float[] exposure = new float[(int)K.Count]; public readonly Color[] tint = new Color[(int)K.Count];
            public Transform core0, core1, env0, env1, diamonds, far; public float coreLen = 1f, envLen = 1f, cellLen = 1f;
            public float ab, prevAb, heat, ignite = -10f, phase, lightI, smokeAcc; public bool failed;
            public Light light; public ParticleSystem smoke; public Action onDisable;
            public float abStart = .9f, abEnd = 1f, abSmoothing = 2f;
        }

        readonly Engine[] engines = new Engine[4];
        Aircraft aircraft; bool ready, useFallback; string shaderName = "?"; float nextLog; int layerCount;

        internal static void Attach(Aircraft a)
        {
            Config();
            if (envOff || (cfgEnabled != null && !cfgEnabled.Value)) return;
            var fx = a.gameObject.AddComponent<TU160EngineFx>();
            try { fx.Bind(a); }
            catch (Exception e) { TU160RuntimePlugin.Log.LogError("Tu-160 engine fx did not bind; native afterburner only: " + e); fx.ready = false; Destroy(fx); }
        }

        static void Config()
        {
            if (configTried) return; configTried = true;
            envOff = Environment.GetEnvironmentVariable("TU160_ENGINEFX") == "0";
            envLog = Environment.GetEnvironmentVariable("TU160_LOG_ENGINEFX") == "1";
            envFallback = string.Equals(Environment.GetEnvironmentVariable("TU160_ENGINEFX_SHADER"), "fallback", StringComparison.OrdinalIgnoreCase);
            try
            {
                if (BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("tu160.runtime", out var info) && info.Instance is BaseUnityPlugin pl)
                {
                    var c = pl.Config;
                    cfgEnabled = c.Bind("EngineFx", "Enabled", true, "Tu-160 engine / afterburner effect layers (off: the reshaped native flame only)");
                    cfgQuality = c.Bind("EngineFx", "Quality", 2, "0 off, 1 low (far meshes only, no shock diamonds or lights), 2 full");
                    cfgBrightness = c.Bind("EngineFx", "Brightness", .85f, "Overall plume brightness multiplier");
                    cfgNight = c.Bind("EngineFx", "NightScale", .35f, "Plume brightness at night relative to day (bloom is stronger in the dark)");
                    cfgLights = c.Bind("EngineFx", "Lights", true, "Warm afterburner light, one per nacelle, within 300 m of the camera");
                    cfgSmoke = c.Bind("EngineFx", "Smoke", false, "Faint engine smoke at high power below 6 km");
                    cfgSoftDepth = c.Bind("EngineFx", "SoftDepth", true, "Soft plume edges against the scene (needs the camera depth texture)");
                    cfgNative = c.Bind("EngineFx", "NativeFlameScale", 1f, "Multiplier on the game's own afterburner flame / nozzle glow brightness (1 = as built)");
                    cfgLodScale = c.Bind("EngineFx", "LodDistanceScale", 1f, "Scales every effect detail-level distance");
                    cfgLog = c.Bind("Debug", "LogEngineFx", false, "Log the Tu-160 engine effect state every 2 s");
                }
            }
            catch (Exception e) { TU160RuntimePlugin.Log.LogWarning("Tu-160 engine fx: config unavailable, defaults used: " + e.Message); }
        }
        static int Quality() => QualityOverride >= 0 ? QualityOverride : cfgQuality != null ? Mathf.Clamp(cfgQuality.Value, 0, 2) : 2;
        static float Cfg(ConfigEntry<float> c, float d) => c != null ? c.Value : d;
        static bool Cfg(ConfigEntry<bool> c, bool d) => c != null ? c.Value : d;

        void Bind(Aircraft a)
        {
            aircraft = a;
            // 0.6.3 QA fix: in flight the parts are not children of the Aircraft transform (complex physics unparents them), so
            // collect nozzles through partLookup as TU160Instruments does; the hierarchy search alone found none ("missing nozzle1")
            var nozzleList = new List<JetNozzle>(a.GetComponentsInChildren<JetNozzle>(true));
            if (a.partLookup != null) foreach (var pt in a.partLookup) if (pt) foreach (var n in pt.GetComponentsInChildren<JetNozzle>(true)) if (n && !nozzleList.Contains(n)) nozzleList.Add(n);
            var nozzles = nozzleList;
            var partField = AccessTools.Field(typeof(JetNozzle), "part"); var burnersField = AccessTools.Field(typeof(JetNozzle), "afterburners");
            Need(partField != null && burnersField != null, "JetNozzle fields part / afterburners");
            Material customProbe = null;
            for (int i = 0; i < 4; i++)
            {
                var e = new Engine { index = i, phase = (i * .37f + .11f) % 1f };
                foreach (var n in nozzles) if (n && n.name == "nozzle" + (i + 1)) { e.nozzle = n; break; }
                Need(e.nozzle, "nozzle" + (i + 1));
                e.root = e.nozzle.transform.Find(RootName); Need(e.root, "TU160_FX under nozzle" + (i + 1) + " (bundle older than 0.6.3?)");
                e.part = partField.GetValue(e.nozzle) as UnitPart; e.partBound = e.part != null;
                var arr = burnersField.GetValue(e.nozzle) as Array; Need(arr != null && arr.Length == 1, "one afterburner on nozzle" + (i + 1));
                e.burner = arr.GetValue(0); BindBurner(e);
                foreach (var en in a.engineStates)
                    if (en is Component c && c && c.name == "engine" + (i + 1)) { e.engine = en; e.engineComp = c; }
                Need(e.engine != null, "engine" + (i + 1));
                Material[] fb = null; string[] order = null;
                foreach (Transform ch in e.root)
                {
                    var f = ch.name.Split('|'); if (f.Length < 3 || f[0] != "TU160FX") continue;
                    if (f[1] == "materials") { var hr = ch.GetComponent<Renderer>(); if (hr) fb = hr.sharedMaterials; order = f[2].Split(','); continue; }
                    if (f[1] == "light") { e.light = ch.GetComponent<Light>(); continue; }
                    if (f[1] == "smoke") { e.smoke = ch.GetComponent<ParticleSystem>(); continue; }
                    int lod = f.Length > 3 && f[3] == "1" ? 1 : 0; var rr = ch.GetComponent<Renderer>(); if (!rr) continue;
                    int slot = f[1] == "core" ? (lod == 0 ? (int)R.Core0 : (int)R.Core1) : f[1] == "envelope" ? (lod == 0 ? (int)R.Env0 : (int)R.Env1)
                        : f[1] == "diamonds" ? (int)R.Diamonds : f[1] == "liner" ? (int)R.Liner : f[1] == "lip" ? (int)R.Lip : f[1] == "far" ? (int)R.Far : -1;
                    if (slot < 0) continue;
                    e.r[slot] = rr; rr.enabled = false; layerCount++;
                    if (!customProbe) customProbe = rr.sharedMaterial;
                }
                for (int s = 0; s < (int)R.Count; s++) Need(e.r[s], "layer " + (R)s + " on nozzle" + (i + 1));
                e.core0 = e.r[(int)R.Core0].transform; e.core1 = e.r[(int)R.Core1].transform; e.env0 = e.r[(int)R.Env0].transform; e.env1 = e.r[(int)R.Env1].transform;
                e.diamonds = e.r[(int)R.Diamonds].transform; e.far = e.r[(int)R.Far].transform;
                Need(fb != null && order != null && fb.Length == order.Length, "fallback materials on nozzle" + (i + 1));
                for (int s = 0; s < order.Length; s++) { int kk = Array.IndexOf(KindName, order[s]); if (kk >= 0) e.fallback[kk] = fb[s]; }
                for (int s = 0; s < (int)R.Count; s++)
                {
                    var m = e.r[s].sharedMaterial; int kk = (int)KindOf[s];
                    e.exposure[kk] = m && m.HasProperty(IdExposure) ? m.GetFloat(IdExposure) : 1f;
                    e.tint[kk] = m && m.HasProperty(IdTint) ? m.GetColor(IdTint) : Color.white;
                }
                engines[i] = e;
                // 0.6.3 review: subscribe only after every check for this engine passed; the handler tolerates an empty slot
                int k = i; e.onDisable = () => { var x = engines[k]; if (x != null) x.failed = true; }; e.engine.OnEngineDisable += e.onDisable;
            }
            // shader choice: bundled custom shader if the game can run it, else the native-keyword fallback clones
            var sh = customProbe ? customProbe.shader : null;
            useFallback = envFallback || !sh || sh.name != "TU160/EngineFx" || !sh.isSupported;
            shaderName = useFallback ? "fallback Particles/Unlit (" + (envFallback ? "forced" : sh ? sh.name + (sh.isSupported ? "" : " unsupported") : "no shader") + ")" : sh.name;
            if (useFallback)
                foreach (var e in engines) for (int s = 0; s < (int)R.Count; s++) { var fm = e.fallback[(int)KindOf[s]]; Need(fm, "fallback material " + KindName[(int)KindOf[s]]); e.r[s].sharedMaterial = fm; }
            float nat = Cfg(cfgNative, 1f);
            if (Mathf.Abs(nat - 1f) > 1e-3f) foreach (var e in engines) ScaleNative(e, nat);
            if (Cfg(cfgSmoke, false)) foreach (var e in engines) StartSmoke(e);
            if (!hooked) { hooked = true; RenderPipelineManager.beginCameraRendering += OnBeginCamera; }
            Active.Add(this); ready = true;
            TU160RuntimePlugin.Log.LogInfo("Tu-160 engine fx bound: shader " + shaderName + ", " + layerCount + " layers, quality " + Quality() + ", ab reader " + (abGetter != null ? "field" : "formula")
                + ", lights " + Cfg(cfgLights, true) + ", smoke " + Cfg(cfgSmoke, false));
        }

        static void Need(bool ok, string what) { if (!ok) throw new InvalidOperationException("missing " + what); }

        static void BindBurner(Engine e)
        {
            var t = e.burner.GetType();
            if (burnerType != t)
            {
                burnerType = t; abGetter = null; abField = t.GetField("afterburnerAmount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (abField != null && abField.FieldType == typeof(float))
                {
                    try
                    {
                        var dm = new DynamicMethod("TU160FxAfterburnerAmount", typeof(float), new[] { typeof(object) }, typeof(TU160EngineFx).Module, true);
                        var il = dm.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Castclass, t); il.Emit(OpCodes.Ldfld, abField); il.Emit(OpCodes.Ret);
                        abGetter = (Func<object, float>)dm.CreateDelegate(typeof(Func<object, float>));
                        abGetter(e.burner);
                    }
                    catch (Exception x) { abGetter = null; TU160RuntimePlugin.Log.LogWarning("Tu-160 engine fx: afterburner getter not compiled, native formula used: " + x.Message); }
                }
            }
            float F(string n, float d) { var f = t.GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); return f != null && f.FieldType == typeof(float) ? (float)f.GetValue(e.burner) : d; }
            e.abStart = F("throttleStart", .9f); e.abEnd = F("throttleEnd", 1f); e.abSmoothing = F("smoothing", 2f);
        }

        static void ScaleNative(Engine e, float k)
        {
            foreach (string n in new[] { "flameBrightness", "nozzleGlowBrightness" })
            {
                var f = burnerType.GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null && f.FieldType == typeof(float)) f.SetValue(e.burner, (float)f.GetValue(e.burner) * Mathf.Max(0f, k));
            }
        }

        void StartSmoke(Engine e)
        {
            if (!e.smoke || !Datum.origin) return;
            var main = e.smoke.main; main.simulationSpace = ParticleSystemSimulationSpace.Custom; main.customSimulationSpace = Datum.origin;
            var em = e.smoke.emission; em.rateOverTime = 0f;
            e.smoke.gameObject.SetActive(true); var pr = e.smoke.GetComponent<Renderer>(); if (pr) pr.enabled = true; e.smoke.Play();
        }

        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }
        static Color Ramp(float t)
        {
            t = Mathf.Clamp01(t);
            for (int i = 1; i < RampT.Length; i++) if (t <= RampT[i]) return Color.Lerp(RampC[i - 1], RampC[i], (t - RampT[i - 1]) / (RampT[i] - RampT[i - 1]));
            return RampC[RampC.Length - 1];
        }

        static float Day()
        {
            if (dayFrame == Time.frameCount) return dayCache;
            dayFrame = Time.frameCount;
            var sun = RenderSettings.sun ? RenderSettings.sun : sunLight;
            if (!sun && Time.unscaledTime >= nextSunSearch)
            {
                nextSunSearch = Time.unscaledTime + 10f; float best = 0f;
                foreach (var l in FindObjectsOfType<Light>()) if (l && l.type == LightType.Directional && l.intensity > best) { best = l.intensity; sunLight = l; }
                sun = sunLight;
            }
            dayCache = !sun ? 1f : sun.intensity < .05f || !sun.isActiveAndEnabled ? 0f : Smooth(-.10f, .20f, -sun.transform.forward.y);
            return dayCache;
        }

        void LateUpdate()
        {
            if (!ready) return;
            if (!aircraft) { Destroy(this); return; }
            int q = Quality();
            float now = Time.time, dt = Time.deltaTime;
            bool dead = aircraft.disabled;
            float dens = Mathf.Clamp(aircraft.airDensity, .3f, 1f);
            float bright = Cfg(cfgBrightness, .85f) * Mathf.Lerp(Cfg(cfgNight, .35f), 1f, Day());   // 0.6.3 QA: 1.0/0.6 blew out side and night views; 0.7 too dim from behind
            for (int i = 0; i < 4; i++)
            {
                var e = engines[i]; if (e == null) continue;
                bool alive = !dead && !e.failed && (!e.partBound || (e.part && !e.part.IsDetached())) && e.engineComp && e.root;
                float rpm = alive ? e.engine.GetRPMRatio() : 0f, ab = 0f;
                if (alive)
                {
                    if (abGetter != null) ab = abGetter(e.burner);
                    else
                    {
                        var inp = aircraft.GetInputs(); float target = rpm > .85f && inp != null ? Mathf.Clamp01((inp.throttle - e.abStart) / Mathf.Max(1e-3f, e.abEnd - e.abStart)) : 0f;
                        e.ab = Mathf.Lerp(e.ab, target, Mathf.Clamp01(e.abSmoothing * dt)); ab = e.ab;
                    }
                }
                ab = Mathf.Clamp01(ab); e.ab = ab;
                if (ab > .05f && e.prevAb <= .05f) e.ignite = now;
                e.prevAb = ab;
                float over = 1f + .3f * Mathf.Clamp01(1f - (now - e.ignite) / .15f);
                float dry = Mathf.Clamp01((rpm - .33f) / .67f);
                float heatTarget = alive && rpm > .05f ? .08f + .5f * dry * dry * dry + ab : 0f;
                float tau = heatTarget > e.heat ? 1.2f : alive ? 3f : 8f;
                e.heat += (heatTarget - e.heat) * (1f - Mathf.Exp(-dt / tau));
                float h = Mathf.Clamp01(e.heat);
                e.I[(int)K.Core] = ab * over * bright; e.T[(int)K.Core] = .80f + .12f * ab;
                e.I[(int)K.Envelope] = ab * over * bright; e.T[(int)K.Envelope] = .72f + .08f * ab;   // 0.6.3 QA: .60 read pink against blue sky
                e.I[(int)K.Diamonds] = q >= 2 ? Smooth(.85f, 1f, rpm) * Smooth(.5f, 1f, ab) * bright : 0f;   // 0.6.3 QA: cells only near full burner e.T[(int)K.Diamonds] = .96f;
                e.I[(int)K.Liner] = e.heat > .01f ? (.06f + .94f * h * h) * Mathf.Lerp(1f, .25f, Day() * (1f - ab)) : 0f;   // 0.6.3 QA: was a saturated red disc by day; full in afterburner e.T[(int)K.Liner] = .22f + .28f * h + .30f * ab;
                e.I[(int)K.Lip] = Mathf.Clamp01((e.heat - .3f) / .7f); e.T[(int)K.Lip] = .30f + .35f * ab;
                e.I[(int)K.Far] = ab * bright; e.T[(int)K.Far] = .80f;
                // plume lengths (layer frames scale in z about the exit)
                SetLen(e.core0, e.core1, ref e.coreLen, .5f + .5f * ab);
                SetLen(e.env0, e.env1, ref e.envLen, (.6f + .4f * ab) * (1f + .3f * (1f - dens)));
                SetLen(e.diamonds, null, ref e.cellLen, (1f + .35f * (1f - dens)) * (.6f + .4f * ab));   // 0.6.3 QA: cells stay inside the shortened envelope
                e.lightI = Cfg(cfgLights, true) && q >= 2 ? ab * 4f * bright : 0f;
                if (e.smoke && e.smoke.gameObject.activeSelf) Smoke(e, rpm, alive, dt);
            }
            if ((envLog || Cfg(cfgLog, false)) && now >= nextLog) { nextLog = now + 2f; TU160RuntimePlugin.Log.LogInfo(QaState()); }
        }

        static void SetLen(Transform a, Transform b, ref float cur, float want)
        {
            if (Mathf.Abs(want - cur) < .003f) return;
            cur = want; var s = new Vector3(1f, 1f, want);
            if (a) a.localScale = s; if (b) b.localScale = s;
        }

        void Smoke(Engine e, float rpm, bool alive, float dt)
        {
            if (!Datum.origin) return;
            float alt = aircraft.radarAlt, rate = alive ? 6f * Smooth(.85f, 1f, rpm) * (1f - Smooth(2500f, 6000f, alt)) : 0f;
            e.smokeAcc += rate * dt; if (e.smokeAcc < 1f) return;
            int n = (int)e.smokeAcc; e.smokeAcc -= n;
            var p = new ParticleSystem.EmitParams { position = Datum.origin.InverseTransformPoint(e.smoke.transform.position), velocity = aircraft.rb ? aircraft.rb.velocity * .15f : Vector3.zero, applyShapeToPosition = false };
            e.smoke.Emit(p, n);
        }

        // ------------------------------------------------------------------------------------------------ per camera
        static void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (!cam || (cam.cameraType != CameraType.Game && cam.cameraType != CameraType.SceneView)) return;
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                var fx = Active[i]; if (!fx) { Active.RemoveAt(i); continue; }
                try { fx.ForCamera(cam); }
                catch (Exception e) { if (cameraErrors++ < 3) TU160RuntimePlugin.Log.LogError("Tu-160 engine fx stopped: " + e); fx.AllOff(); fx.ready = false; Active.RemoveAt(i); }
            }
        }

        void ForCamera(Camera cam)
        {
            if (!ready || !aircraft) return;
            int q = Quality();
            if (q == 0) { AllOff(); return; }
            var ct = cam.transform; Vector3 cp = ct.position;
            float zoom = cam.orthographic ? 1f : Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad) / .57735f;
            float lod = Mathf.Max(.1f, Cfg(cfgLodScale, 1f));
            bool soft = Cfg(cfgSoftDepth, true), lights = Cfg(cfgLights, true) && q >= 2;
            for (int i = 0; i < 4; i++)
            {
                var e = engines[i]; if (e == null || !e.root) continue;
                Vector3 np = e.root.position; float dRaw = Vector3.Distance(cp, np), d = dRaw * zoom / lod;
                float plumeFade = 1f - Smooth(2200f, 3000f, d);
                bool near = d < 450f && q >= 2, mid = !near && d < 3000f;
                Show(e, R.Core0, near, 1f, soft); Show(e, R.Core1, mid, plumeFade, soft);
                Show(e, R.Env0, near, 1f, soft); Show(e, R.Env1, mid, plumeFade, soft);
                Show(e, R.Diamonds, d < 600f && q >= 2, 1f, soft);
                Show(e, R.Lip, d < 800f, 1f, soft); Show(e, R.Liner, d < 1200f, 1f, soft);
                float farFade = Smooth(150f, 450f, d) * (1f - Smooth(10000f, 14000f, d));
                if (e.I[(int)K.Far] > .002f && farFade > .01f && e.far)
                {
                    Vector3 fp = e.far.position, to = fp - cp;
                    if (to.sqrMagnitude > 1e-4f) e.far.rotation = Quaternion.LookRotation(to, ct.up);
                    float px = cam.orthographic ? 0f : 2f * dRaw * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad) * 5f / Mathf.Max(240, cam.pixelHeight);
                    float size = Mathf.Max(2.4f * (.6f + .4f * e.ab), px);
                    if (Mathf.Abs(e.far.localScale.x - size) > size * .01f) e.far.localScale = new Vector3(size, size, 1f);
                    float behind = Mathf.Clamp01(Vector3.Dot((cp - np).normalized, -e.root.forward) * .5f + .5f);
                    Show(e, R.Far, true, farFade * Mathf.Lerp(.35f, 1f, behind), soft);
                }
                else Show(e, R.Far, false, 0f, soft);
                if (e.light)
                {
                    bool on = lights && e.lightI > .02f && dRaw < 300f;
                    if (on && Mathf.Abs(e.light.intensity - e.lightI) > .02f) e.light.intensity = e.lightI;
                    if (e.light.enabled != on) e.light.enabled = on;
                }
            }
        }

        void Show(Engine e, R slot, bool allowed, float fade, bool soft)
        {
            int s = (int)slot; var r = e.r[s]; if (!r) return;
            int k = (int)KindOf[s]; float I = e.I[k] * fade;
            bool on = allowed && I > .002f;
            if (on && (Mathf.Abs(e.pushedI[s] - I) > .003f || Mathf.Abs(e.pushedT[s] - e.T[k]) > .003f || !e.shown[s] || e.pushedF[s] != (soft ? 1f : 0f)))
            {
                Mpb.Clear();
                if (useFallback)
                {
                    // Particles/Unlit additive: out = (map.rgb x _BaseColor.rgb x vc.rgb + _EmissionColor) x map.a x vc.a
                    Color c = Ramp(e.T[k]) * e.tint[k] * (e.exposure[k] * I); c.a = 1f;
                    Mpb.SetColor(IdEmission, c); Mpb.SetColor(IdBaseColor, new Color(.25f * I, .25f * I, .25f * I, 1f));
                }
                else
                {
                    Mpb.SetFloat(IdIntensity, I); Mpb.SetFloat(IdTemp, e.T[k]); Mpb.SetFloat(IdPhase, e.phase); Mpb.SetFloat(IdFade, 1f);
                    if (!soft) Mpb.SetFloat(IdDepthFade, 0f);
                }
                r.SetPropertyBlock(Mpb);
                e.pushedI[s] = I; e.pushedT[s] = e.T[k]; e.pushedF[s] = soft ? 1f : 0f;
            }
            if (e.shown[s] != on) { e.shown[s] = on; r.enabled = on; }
        }

        void AllOff()
        {
            foreach (var e in engines)
            {
                if (e == null) continue;
                for (int s = 0; s < (int)R.Count; s++) { if (e.r[s]) e.r[s].enabled = false; e.shown[s] = false; }
                if (e.light) e.light.enabled = false;
            }
        }

        // one line for the log / QA harness (TU160QA.EngineFx.cs reads it by reflection)
        public string QaState()
        {
            var sb = new StringBuilder(256);
            sb.Append("TU160_ENGINEFX t=").Append(Time.time.ToString("F1", CultureInfo.InvariantCulture)).Append(" shader=").Append(shaderName).Append(" q=").Append(Quality())
              .Append(" day=").Append(Day().ToString("F2", CultureInfo.InvariantCulture));
            foreach (var e in engines)
            {
                if (e == null) continue;
                sb.Append(" | e").Append(e.index + 1).Append(e.failed ? " FAILED" : "").Append(e.part && e.part.IsDetached() ? " DETACHED" : "")
                  .Append(" rpm=").Append(e.engine != null && e.engineComp ? e.engine.GetRPMRatio().ToString("F3", CultureInfo.InvariantCulture) : "-")
                  .Append(" ab=").Append(e.ab.ToString("F3", CultureInfo.InvariantCulture)).Append(" heat=").Append(e.heat.ToString("F3", CultureInfo.InvariantCulture));
                for (int k = 0; k < (int)K.Count; k++) sb.Append(' ').Append(KindName[k]).Append('=').Append(e.I[k].ToString("F3", CultureInfo.InvariantCulture));
                sb.Append(" len=").Append(e.coreLen.ToString("F2", CultureInfo.InvariantCulture)).Append('/').Append(e.envLen.ToString("F2", CultureInfo.InvariantCulture))
                  .Append(" light=").Append(e.light ? (e.light.enabled ? e.light.intensity.ToString("F2", CultureInfo.InvariantCulture) : "off") : "-").Append(" shown=");
                for (int s = 0; s < (int)R.Count; s++) sb.Append(e.shown[s] ? '1' : '0');
            }
            return sb.ToString();
        }

        void OnDestroy()
        {
            Active.Remove(this);
            AllOff();
            foreach (var e in engines)
            {
                if (e == null) continue;
                if (e.engineComp && e.onDisable != null) e.engine.OnEngineDisable -= e.onDisable;
                if (e.smoke) { e.smoke.Stop(true, ParticleSystemStopBehavior.StopEmitting); }
            }
        }
    }
}
