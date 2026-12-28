// PALA36SkinBind: 0.3.0 skin shader binding, runtime side (visual only; DESIGN-PLAN-030 v2 section 6, INTERFACE-030 section 11).
// Port of the Tu-160 0.7.0 runtime skin binding (TU160SkinBind.cs) to the PALA36 plugin.
//
// The 0.3.0 bundle draws every skin renderer with the owned two-sided shader "PALA36/Airframe" (materials PALA36_Airframe_Skin /
// SkinFar / SkinDoor / SkinFarDoor) and the render-only internal airframe ("Airframe_*" renderers, PALA36_Airframe_Structure,
// _Structure 1, layer 14, in no damage list). The builder also leaves a disabled holder renderer "PALA36SKIN|materials|native" under
// the root carrying PALA36_Skin (the native AircraftSkin copy), so the bundle ships the native material and Blueprinter rebinds its
// placeholder shader to the game's.
// A key-gated postfix on native Unit.InitializeUnit binds the skin once per aircraft:
//   - skin renderers: renderers whose shared material runs PALA36/Airframe (and are not Airframe_* / the holder), plus every renderer
//     of a part's native damage list (UnitPart.damageMaterial.renderers, found through partLookup: AeroParts are unparented at runtime;
//     this also finds the skin after an earlier aircraft swapped the shared assets to native). Airframe: names starting "Airframe_";
//   - NATIVE fallback when [Skin] Shader = native (or env PALA36_SKIN_SHADER=native), or when the owned shader is unsupported (missing,
//     error shader, !isSupported): every PALA36/Airframe skin material (the shared assets once per session, and this aircraft's own
//     instances) gets the holder's shader; every property keeps its value by name; the airframe renderers are switched off. A build made
//     with PALA36_SKIN=native has no PALA36/Airframe materials and is left untouched;
//   - [Skin] InnerFace = always | damaged: _InnerFaceMinHP 101 (back faces drawn at HP 100) or 99.999 (only on damaged parts);
//   - [Skin] GlossMode = auto | 0 | 1: auto keeps the material's baked _GlossMode (0 = the 0.2.3 gloss law); 0 / 1 override it (1 = the
//     matte panel-detail surface, P50 R5; LiveryData Glossiness stays 0.5);
//   - one log line per InitializeUnit: "MC-31 skin bound: shader=... innerFace=... glossMode=... skinRenderers=n airframeRenderers=n
//     fallback=none|config|unsupported cullPoll=n cullSlots=n airframe=on|off" (INTERFACE-030 section 11; QA parses it; the last three
//     fields are r031).
//   - [Skin] Airframe = on | off: off hides the Airframe_* renderers (performance lever; the openings then show the far inner face only).
//   - r031 (DM-16; port of the MC-36 0.7.0 MC36SkinBind cull rule): _Cull follows the material HP. A per-aircraft poll (PALA36SkinCull,
//     LateUpdate, every PALA36Config.Skin.CullPollInterval s, >= 4 Hz) writes _Cull 0 (Off) on each material instance with _OpenEnabled 1
//     while its _HitPoints is below its _InnerFaceMinHP, and 2 (Back) otherwise, so HP 100 never pays for two faces with InnerFace =
//     damaged (always: _InnerFaceMinHP 101, so the cull stays Off). Selected by _OpenEnabled on the material, never by renderer name;
//     _OpenEnabled 0 materials (SkinFar, doors, closed parts), the native skin and the structure (_Structure 1) are never touched.
//     A detached forward sponson draws its own inner sheet so its ribs remain visible against the skin at full HP.
//     Other parts retain the standard threshold (InnerFaceAfterBreak is off). Public static
//     Refresh(Renderer) applies the rule at once (QA forced-HP path, which writes _HitPoints directly, so no damage event fires).
// Env PALA36_SKIN_SHADER / PALA36_SKIN_INNERFACE / PALA36_SKIN_GLOSSMODE / PALA36_SKIN_AIRFRAME override the [Skin] keys for one process
// (private QA harness only; the config is the user setting). Nothing here writes _HitPoints, a damage list, a collider or a mass, and
// nothing resolves a part by a hierarchical path.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace PALA36Runtime
{
    [HarmonyPatch(typeof(Unit), "InitializeUnit")]
    static class PALA36Patch_SkinBindInit
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Unit __instance)
        {
            try
            {
                if (!(__instance is Aircraft a) || !PALA36Plugin.IsOwned(a)) return;
                PALA36SkinBind.Bind(a);
            }
            catch (Exception e) { PALA36Log.WarnOnce("skin:bind", "skin bind skipped (the skin stays as built): " + e.GetType().Name + ": " + e.Message); }
        }
    }

    public static class PALA36SkinBind
    {
        static readonly int IdStructure = Shader.PropertyToID("_Structure");
        static readonly int IdInnerFaceMinHP = Shader.PropertyToID("_InnerFaceMinHP");
        static readonly int IdGlossMode = Shader.PropertyToID("_GlossMode");
        static readonly int IdOpenEnabled = Shader.PropertyToID("_OpenEnabled");
        static readonly int IdHitPoints = Shader.PropertyToID("_HitPoints");
        static readonly int IdCull = Shader.PropertyToID("_Cull");
        static readonly List<Material> scratch = new List<Material>();
        /// <summary>UnitPart.damageMaterial is protected: the native damage list (the renderers whose _HitPoints the game writes).</summary>
        static readonly AccessTools.FieldRef<UnitPart, DamageMaterial> DamageMaterialOf = PALA36Reflect.Field<UnitPart, DamageMaterial>("damageMaterial");

        static ConfigEntry<string> cfgShader, cfgInnerFace, cfgGloss, cfgAirframe;
        static bool configTried, sharedSwapDone, sharedSettingsDone;
        static readonly HashSet<int> bound = new HashSet<int>();

        /// <summary>Bind the [Skin] entries (once; called from PALA36Plugin.Awake and again lazily here).</summary>
        internal static void BindConfig(ConfigFile cfg)
        {
            if (configTried) return;
            configTried = true;
            try
            {
                if (cfg == null) return;
                cfgShader = cfg.Bind("Skin", "Shader", PALA36Config.Skin.ShaderDefault, new ConfigDescription(
                    "MC-31 skin shader: auto = the bundled two-sided PALA36/Airframe (openings over structure, primer inner face, internal airframe) " +
                    "when the game can run it; native = the game's AircraftSkin (the 0.2.3 look, no openings, internal airframe hidden).",
                    new AcceptableValueList<string>("auto", "native")));
                cfgInnerFace = cfg.Bind("Skin", "InnerFace", PALA36Config.Skin.InnerFaceDefault, new ConfigDescription(
                    "Inner (back) face of the skin: always = drawn on every part (healthy structure tint at full health); damaged = only on damaged parts (cheaper).",
                    new AcceptableValueList<string>("always", "damaged")));
                cfgGloss = cfg.Bind("Skin", "GlossMode", PALA36Config.Skin.GlossModeDefault, new ConfigDescription(
                    "Gloss law of the skin shader: auto = as built (the 0.2.3 gloss); 0 = the native law; 1 = the matte panel-detail surface (painted smoothness).",
                    new AcceptableValueList<string>("auto", "0", "1")));
                cfgAirframe = cfg.Bind("Skin", "Airframe", PALA36Config.Skin.AirframeDefault, new ConfigDescription(
                    "Render-only internal airframe seen through damage openings: on, or off (performance lever).",
                    new AcceptableValueList<string>("on", "off")));
            }
            catch (Exception e) { PALA36Log.WarnOnce("skin:config", "skin config unavailable, defaults used: " + e.Message); }
        }

        static string Setting(string env, ConfigEntry<string> entry, string fallback, string[] allowed, out string source)
        {
            string v = null;
            try { v = Environment.GetEnvironmentVariable(env); } catch { }
            if (!string.IsNullOrEmpty(v))
            {
                v = v.Trim().ToLowerInvariant();
                if (Array.IndexOf(allowed, v) >= 0) { source = "env"; return v; }
                PALA36Log.WarnOnce("skin:env:" + env, env + "=" + v + " is not one of " + string.Join("|", allowed) + "; ignored.");
            }
            if (entry != null && !string.IsNullOrEmpty(entry.Value))
            {
                v = entry.Value.Trim().ToLowerInvariant();
                if (Array.IndexOf(allowed, v) >= 0) { source = "cfg"; return v; }
            }
            source = "default";
            return fallback;
        }

        static readonly string[] ShaderValues = { "auto", "native" };
        static readonly string[] InnerValues = { "always", "damaged" };
        static readonly string[] GlossValues = { "auto", "0", "1" };
        static readonly string[] AirframeValues = { "on", "off" };

        static bool IsOwnedShader(Material m) => m != null && m.shader != null && m.shader.name == PALA36Config.Skin.ShaderName;
        static bool IsEngine080(Material m) => m != null && m.shader != null && m.shader.name == "PALA36/Engine080";
        /// <summary>An owned skin material (PALA36/Airframe, _Structure 0); the Structure material (_Structure 1) is never swapped.</summary>
        static bool IsSkin(Material m) => IsOwnedShader(m) && (!m.HasProperty(IdStructure) || m.GetFloat(IdStructure) < .5f);
        static bool IsStructure(Material m) => IsOwnedShader(m) && m.HasProperty(IdStructure) && m.GetFloat(IdStructure) >= .5f;
        /// <summary>A material whose back face is gated by HP: _OpenEnabled 1, has _Cull and _HitPoints, not structure (DM-16).</summary>
        public static bool IsCullGated(Material m) =>
            m != null && m.HasProperty(IdOpenEnabled) && m.GetFloat(IdOpenEnabled) > .5f && m.HasProperty(IdCull) && m.HasProperty(IdHitPoints)
            && !(m.HasProperty(IdStructure) && m.GetFloat(IdStructure) >= .5f);
        /// <summary>The HP below which the material draws its inner face: its own _InnerFaceMinHP (101 always, 99.999 damaged).</summary>
        static float InnerMinHp(Material m) => m.HasProperty(IdInnerFaceMinHP) ? m.GetFloat(IdInnerFaceMinHP) : PALA36Config.Skin.InnerFaceMinHpDamaged;
        /// <summary>_Cull for a material HP: 0 (Off, inner face reachable) below its inner-face HP, 2 (Back) otherwise.</summary>
        public static float CullFor(float hitPoints, float innerFaceMinHp) => hitPoints < innerFaceMinHp ? PALA36Config.Skin.CullOff : PALA36Config.Skin.CullBack;

        /// <summary>Apply the cull rule to every _OpenEnabled 1 material currently on the renderer (shared or instanced; never instantiates).
        /// Returns the number of materials whose _Cull changed. Public for the QA forced-HP path.</summary>
        public static int Refresh(Renderer r) => Refresh(r, false);

        internal static int Refresh(Renderer r, bool openInner)
        {
            if (r == null) return 0;
            int changed = 0;
            lock (scratch)
            {
                scratch.Clear();
                r.GetSharedMaterials(scratch);
                if (openInner)
                {
                    for (int i = 0; i < scratch.Count; i++)
                    {
                        var m = scratch[i];
                        if (!IsSkin(m) || !IsCullGated(m) || !m.HasProperty(IdInnerFaceMinHP)
                            || InnerMinHp(m) == PALA36Config.Skin.InnerFaceMinHpAlways) continue;
                        // Use this renderer's instances for the override. A replacement from a livery change is picked up next poll.
                        scratch.Clear();
                        r.GetMaterials(scratch);
                        foreach (var instance in scratch)
                            if (IsSkin(instance) && IsCullGated(instance) && instance.HasProperty(IdInnerFaceMinHP))
                                instance.SetFloat(IdInnerFaceMinHP, PALA36Config.Skin.InnerFaceMinHpAlways);
                        break;
                    }
                }
                for (int i = 0; i < scratch.Count; i++)
                {
                    var m = scratch[i];
                    if (!IsCullGated(m)) continue;
                    float want = CullFor(m.GetFloat(IdHitPoints), InnerMinHp(m));
                    if (m.GetFloat(IdCull) != want) { m.SetFloat(IdCull, want); changed++; }
                }
                scratch.Clear();
            }
            return changed;
        }

        /// <summary>InnerFaceAfterBreak (off by default, contract skinCull): every _OpenEnabled 1 material instance of the renderer draws its inner face at any HP. Writes per-renderer
        /// instances only (r.materials; the native livery / damage code already instanced them), never a shared asset.</summary>
        internal static int OpenInnerFace(Renderer r)
        {
            if (r == null) return 0;
            bool any = false;
            foreach (var m in r.sharedMaterials) if (IsCullGated(m) && m.HasProperty(IdInnerFaceMinHP)) { any = true; break; }
            if (!any) return 0;
            int n = 0;
            foreach (var m in r.materials)
                if (IsCullGated(m) && m.HasProperty(IdInnerFaceMinHP)) { m.SetFloat(IdInnerFaceMinHP, PALA36Config.Skin.InnerFaceMinHpAlways); n++; }
            Refresh(r);
            return n;
        }
        static bool IsAirframe(Renderer r) => r != null && r.name.StartsWith(PALA36Config.Skin.AirframePrefix, StringComparison.Ordinal);

        internal static void Bind(Aircraft a)
        {
            if (a == null || !bound.Add(a.GetInstanceID())) return;
            BindConfig(PALA36Plugin.Instance != null ? PALA36Plugin.Instance.Config : null);
            string shaderSetting = Setting(PALA36Config.Skin.EnvShader, cfgShader, PALA36Config.Skin.ShaderDefault, ShaderValues, out string shaderSrc);
            string innerSetting = Setting(PALA36Config.Skin.EnvInnerFace, cfgInnerFace, PALA36Config.Skin.InnerFaceDefault, InnerValues, out string innerSrc);
            string glossSetting = Setting(PALA36Config.Skin.EnvGlossMode, cfgGloss, PALA36Config.Skin.GlossModeDefault, GlossValues, out string glossSrc);
            string airframeSetting = Setting(PALA36Config.Skin.EnvAirframe, cfgAirframe, PALA36Config.Skin.AirframeDefault, AirframeValues, out string airframeSrc);
            bool damagedOnly = innerSetting == "damaged";
            float innerMinHP = damagedOnly ? PALA36Config.Skin.InnerFaceMinHpDamaged : PALA36Config.Skin.InnerFaceMinHpAlways;
            float glossOverride = glossSetting == "0" ? 0f : glossSetting == "1" ? 1f : float.NaN;

            // every renderer of the aircraft: the root's children (holder, LOD groups) and every part's (unparented at runtime)
            var renderers = new HashSet<Renderer>(a.GetComponentsInChildren<Renderer>(true));
            var damageListed = new HashSet<Renderer>();
            var parts = a.partLookup;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (p == null || p.parentUnit != a) continue;
                    foreach (var r in p.GetComponentsInChildren<Renderer>(true)) renderers.Add(r);
                    var dm = DamageMaterialOf != null ? DamageMaterialOf(p) : null;
                    var dl = dm != null ? dm.renderers : null;
                    if (dl != null) foreach (var r in dl) if (r != null) damageListed.Add(r);
                }
            }
            Renderer holder = null;
            var airframe = new List<Renderer>();
            var skin = new HashSet<Renderer>();
            foreach (var r in renderers)
            {
                if (r == null) continue;
                if (r.name == PALA36Names.SkinHolder) { holder = r; continue; }
                if (IsAirframe(r)) { airframe.Add(r); continue; }
                bool owned = false;
                foreach (var m in r.sharedMaterials) if (IsOwnedShader(m)) { owned = true; break; }
                if (owned || damageListed.Contains(r)) skin.Add(r);
            }
            // this aircraft's skin materials (shared or already instanced: sharedMaterials never instantiates)
            var mats = new List<Material>();
            foreach (var r in skin) foreach (var m in r.sharedMaterials) if (m != null && !mats.Contains(m)) mats.Add(m);
            var custom = new List<Material>();
            foreach (var m in mats) if (IsSkin(m)) custom.Add(m);
            Shader skinShader = custom.Count > 0 ? custom[0].shader : null;
            Shader nativeShader = holder != null && holder.sharedMaterials.Length > 0 && holder.sharedMaterials[0] != null ? holder.sharedMaterials[0].shader : null;

            // a PALA36_SKIN=native build (or a 0.2.3 bundle): skin already on the native shader, no airframe, no holder needed
            bool allNative = mats.Count > 0;
            foreach (var m in mats)
                if (!(m != null && m.shader != null && (nativeShader != null ? m.shader == nativeShader : m.shader.name != PALA36Config.Skin.ShaderName && m.shader.isSupported)))
                { allNative = false; break; }
            bool airframeBuild = custom.Count > 0 || airframe.Count > 0 || (mats.Count > 0 && !allNative);
            bool unsupported = airframeBuild && (custom.Count == 0 || skinShader == null || !skinShader.isSupported);
            bool wantNative = airframeBuild && (shaderSetting == "native" || unsupported);
            string fallback = !wantNative ? "none" : unsupported ? "unsupported" : "config";
            string shaderReported;
            string note = null;
            int swapped = 0, airframeOff = 0, set = 0, gatedRenderers = 0, gatedMaterials = 0;
            bool ownedInUse = airframeBuild;   // false: native skin in use (no cull poll, no airframe lever)

            if (!airframeBuild)
            {
                shaderReported = "native";
                note = "native build (no " + PALA36Config.Skin.ShaderName + " materials)";
            }
            else if (wantNative)
            {
                if (nativeShader == null || !nativeShader.isSupported)
                {
                    // nothing usable to fall back to: leave the skin as built (logged), never hide the airframe without a skin swap
                    shaderReported = skinShader != null ? skinShader.name : PALA36Config.Skin.ShaderName;
                    note = "native requested but the holder " + PALA36Names.SkinHolder + (holder != null ? " has no usable shader" : " is missing") + ": skin left as built";
                }
                else
                {
                    // the shared assets once per session (later instances copy them), then this aircraft's own materials
                    if (!sharedSwapDone)
                    {
                        sharedSwapDone = true;
                        foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (IsSkin(m)) { m.shader = nativeShader; swapped++; }
                    }
                    // damage-list renderers carry skin materials (and 0.4.0 Engine080 PBR materials, which keep PALA36/Engine080)
                    foreach (var m in mats) if (m != null && m.shader != nativeShader && !IsStructure(m) && !IsEngine080(m)) { m.shader = nativeShader; swapped++; }
                    foreach (var r in airframe) if (r != null && r.enabled) { r.enabled = false; airframeOff++; }
                    shaderReported = "native";
                    ownedInUse = false;
                }
            }
            else
            {
                shaderReported = PALA36Config.Skin.ShaderName;
                // inner face and gloss on every PALA36/Airframe skin material in use (the shared assets once per session, then instances)
                var targets = new HashSet<Material>(custom);
                if (!sharedSettingsDone)
                {
                    sharedSettingsDone = true;
                    foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (IsSkin(m)) targets.Add(m);
                }
                foreach (var m in targets)
                {
                    if (m == null) continue;
                    if (m.HasProperty(IdInnerFaceMinHP)) m.SetFloat(IdInnerFaceMinHP, innerMinHP);
                    if (!float.IsNaN(glossOverride) && m.HasProperty(IdGlossMode)) m.SetFloat(IdGlossMode, glossOverride);
                    set++;
                }
            }
            if (ownedInUse && custom.Count > 0)
            {
                if (airframeSetting == "off") foreach (var r in airframe) if (r != null && r.enabled) { r.enabled = false; airframeOff++; }
                // cull poll: renderers that carry an _OpenEnabled 1 material (selected by material, never by name)
                var poll = new List<Renderer>();
                foreach (var r in skin)
                {
                    bool any = false;
                    foreach (var m in r.sharedMaterials) if (IsCullGated(m)) { any = true; gatedMaterials++; }
                    if (any) { poll.Add(r); gatedRenderers++; }
                }
                if (poll.Count > 0)
                {
                    var cull = a.gameObject.GetComponent<PALA36SkinCull>();
                    if (cull == null) cull = a.gameObject.AddComponent<PALA36SkinCull>();
                    cull.Init(a, poll);
                }
            }
            // effective gloss mode: the override, else the baked value of the first owned skin material (0 when none)
            float glossEff = !float.IsNaN(glossOverride) ? glossOverride
                : custom.Count > 0 && custom[0] != null && custom[0].HasProperty(IdGlossMode) ? custom[0].GetFloat(IdGlossMode) : 0f;
            string glossReported = shaderReported == "native" ? "0" : (glossEff >= .5f ? "1" : "0");
            PALA36Plugin.Log?.LogInfo("MC-31 skin bound: shader=" + shaderReported + " innerFace=" + (damagedOnly ? "damaged" : "always")
                + " glossMode=" + glossReported + " skinRenderers=" + skin.Count + " airframeRenderers=" + airframe.Count + " fallback=" + fallback
                + " cullPoll=" + gatedRenderers + " cullSlots=" + gatedMaterials + " airframe=" + (airframeOff > 0 ? "off" : "on"));
            PALA36Log.Verbose("skin detail: settings shader=" + shaderSetting + "(" + shaderSrc + ") innerFace=" + innerSetting + "(" + innerSrc + ") glossMode="
                + glossSetting + "(" + glossSrc + ") airframe=" + airframeSetting + "(" + airframeSrc + "); materials " + mats.Count + " (" + custom.Count + " owned), swapped " + swapped + ", set " + set
                + ", airframe hidden " + airframeOff + ", holder " + (holder != null ? "present" : "absent") + (note != null ? "; " + note : ""));
            if (note != null && airframeBuild) PALA36Log.WarnOnce("skin:note", note);
        }

        /// <summary>Forget an aircraft (instance ids are not reused within a session; kept small for long sessions).</summary>
        internal static void Forget(Aircraft a) { if (a != null) bound.Remove(a.GetInstanceID()); }
    }

    /// <summary>Per-aircraft HP-driven cull poll (LateUpdate, every PALA36Config.Skin.CullPollInterval s).
    /// 0.4.0 upgrade (ported from MC-36 0.8.0): once ANY UnitPart on this aircraft is damaged (hitPoints &lt; 99.999)
    /// or detached (IsDetached()), every _OpenEnabled 1 skin material on this aircraft switches to _Cull = 0 and
    /// _InnerFaceMinHP = 101 so intact neighbor panels (sponsons, forward cheeks, cargo walls, nose) are never
    /// see-through from inside through a damaged or detached adjacent panel. Shared assets are cloned once per
    /// damaged aircraft (destroyed in OnDestroy) so other intact MC-31s keep _Cull = 2 at 100% HP.</summary>
    public sealed class PALA36SkinCull : MonoBehaviour
    {
        static readonly int IdHitPoints = Shader.PropertyToID("_HitPoints");
        static readonly int IdCull = Shader.PropertyToID("_Cull");
        static readonly int IdInnerFaceMinHP = Shader.PropertyToID("_InnerFaceMinHP");
        const string CloneTag = " (PALA36Cull)";

        readonly List<Renderer> renderers = new List<Renderer>();
        readonly List<Material> scratch = new List<Material>();
        readonly Dictionary<Material, Material> sharedClones = new Dictionary<Material, Material>();
        readonly HashSet<Material> ownClones = new HashSet<Material>();
        Aircraft aircraft;
        float next;
        int writes;
        bool broken;

        /// <summary>_Cull writes since spawn (diagnostics).</summary>
        public int Writes => writes;
        /// <summary>True once an own part has left the aircraft and the inner faces were opened.</summary>
        public bool Broken => broken;

        internal void Init(Aircraft a, List<Renderer> list)
        {
            aircraft = a;
            renderers.Clear();
            renderers.AddRange(list);
            next = 0f;
        }

        bool IsAnyPartDamagedOrDetached(out bool anyDetached)
        {
            anyDetached = false;
            bool damaged = false;
            var lookup = aircraft != null ? aircraft.partLookup : null;
            if (lookup != null)
            {
                for (int i = 0; i < lookup.Count; i++)
                {
                    var p = lookup[i];
                    if (p == null) { anyDetached = true; damaged = true; continue; }
                    if (p.parentUnit != aircraft) continue;
                    if (p.IsDetached()) { anyDetached = true; damaged = true; }
                    else if (p.hitPoints < PALA36Config.Skin.InnerFaceMinHpDamaged) damaged = true;
                }
            }
            if (damaged) return true;
            // Also inspect _HitPoints directly on cull-gated skin materials (covers QA forced-HP tests)
            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                scratch.Clear();
                r.GetSharedMaterials(scratch);
                for (int j = 0; j < scratch.Count; j++)
                {
                    var m = scratch[j];
                    if (PALA36SkinBind.IsCullGated(m) && m.GetFloat(IdHitPoints) < PALA36Config.Skin.InnerFaceMinHpDamaged)
                    {
                        scratch.Clear();
                        return true;
                    }
                }
            }
            scratch.Clear();
            return false;
        }

        bool IsAlreadyInstanced(Material m) =>
            ownClones.Contains(m) || (m.name != null && (m.name.EndsWith("(Instance)", StringComparison.Ordinal) || m.name.EndsWith(CloneTag, StringComparison.Ordinal)));

        int ApplyToRenderer(Renderer r, bool aircraftDamaged)
        {
            int changed = 0;
            scratch.Clear();
            r.GetSharedMaterials(scratch);
            bool swapped = false;
            for (int i = 0; i < scratch.Count; i++)
            {
                var m = scratch[i];
                if (!PALA36SkinBind.IsCullGated(m)) continue;
                if (aircraftDamaged)
                {
                    if (!IsAlreadyInstanced(m))
                    {
                        if (!sharedClones.TryGetValue(m, out var clone) || clone == null)
                        {
                            clone = new Material(m) { name = m.name + CloneTag };
                            sharedClones[m] = clone;
                            ownClones.Add(clone);
                        }
                        scratch[i] = clone;
                        m = clone;
                        swapped = true;
                    }
                    if (m.GetFloat(IdCull) != PALA36Config.Skin.CullOff)
                    {
                        m.SetFloat(IdCull, PALA36Config.Skin.CullOff);
                        changed++;
                    }
                    if (m.HasProperty(IdInnerFaceMinHP) && m.GetFloat(IdInnerFaceMinHP) < PALA36Config.Skin.InnerFaceMinHpAlways)
                    {
                        m.SetFloat(IdInnerFaceMinHP, PALA36Config.Skin.InnerFaceMinHpAlways);
                        changed++;
                    }
                }
                else
                {
                    float minHp = m.HasProperty(IdInnerFaceMinHP) ? m.GetFloat(IdInnerFaceMinHP) : PALA36Config.Skin.InnerFaceMinHpDamaged;
                    float want = PALA36SkinBind.CullFor(m.GetFloat(IdHitPoints), minHp);
                    if (m.GetFloat(IdCull) != want)
                    {
                        m.SetFloat(IdCull, want);
                        changed++;
                    }
                }
            }
            if (swapped) r.sharedMaterials = scratch.ToArray();
            scratch.Clear();
            return changed;
        }

        /// <summary>The same, scaled time frozen or not (the QA freezes frames): apply now.</summary>
        public void PollNow()
        {
            bool aircraftDamaged = IsAnyPartDamagedOrDetached(out bool anyDetached);
            if (anyDetached && !broken)
            {
                broken = true;
                PALA36Log.Verbose($"skin: an own part left MC-31 #{(aircraft != null ? aircraft.GetInstanceID() : 0)}; aircraft-wide two-sided primer active.");
            }
            if (PALA36Config.Skin.InnerFaceAfterBreak && anyDetached)
            {
                for (int i = 0; i < renderers.Count; i++) PALA36SkinBind.OpenInnerFace(renderers[i]);
            }
            for (int i = renderers.Count - 1; i >= 0; i--)
            {
                var r = renderers[i];
                if (r == null) { renderers.RemoveAt(i); continue; }
                writes += ApplyToRenderer(r, aircraftDamaged);
            }
        }

        void LateUpdate()
        {
            if (Time.time < next) return;
            next = Time.time + PALA36Config.Skin.CullPollInterval;
            try { PollNow(); }
            catch (Exception e)
            {
                PALA36Log.WarnOnce("skin:cull", "skin cull poll stopped (skin keeps its last _Cull): " + e.Message);
                enabled = false;
            }
        }

        void OnDestroy()
        {
            foreach (var clone in ownClones) if (clone != null) Destroy(clone);
            ownClones.Clear();
            sharedClones.Clear();
        }
    }
}
