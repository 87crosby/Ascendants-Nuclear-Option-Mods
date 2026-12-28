// TU160 0.7.0: skin shader binding, runtime side (visual only, gated to key "TU160"; DESIGN-PLAN section 6, DESIGN-visual 2).
//
// The 0.7.0 bundle draws every skin renderer (LOD0 / LOD1: TU160_Airframe_Skin, LOD2: TU160_Airframe_SkinFar) with the owned
// two-sided shader "TU160/Airframe" (primer inner face, opening map) and the render-only internal airframe ("Airframe_*"
// renderers, layer 14, TU160_Airframe_Structure, _Structure 1, in no damage list). The editor also leaves a disabled holder
// renderer "TU160SKIN|materials|native" under the root (layer 14, no mesh) carrying TU160_Skin_Native, the 0.6.4 FastBomber1_skin
// copy, so the bundle ships the native AircraftSkin material and Blueprinter rebinds its placeholder shader to the game's.
// A narrowly gated postfix on native Unit.InitializeUnit (as TU160EngineFx / TU160Instruments) binds the skin once per aircraft:
//   - skin renderers = every renderer in a part's native damage list (damageMaterial.renderers, found through partLookup because
//     AeroParts are unparented at runtime); structure renderers = renderers named "Airframe_*";
//   - NATIVE fallback when env TU160_SKIN_SHADER=native, or [Skin] Shader = native, or the skin shader is not a supported
//     "TU160/Airframe" (missing, error shader, !isSupported): every TU160/Airframe-skin material (the shared assets once per
//     session, and this aircraft's already-instanced ones) gets the holder's shader; every property keeps its value by name and
//     the onset alpha is >= 0.54, so the native clip lerp(0.52, a, d) < 0.5 never opens a hole; the structure renderers are
//     switched off. A build made with TU160_SKIN=native has no TU160/Airframe materials and is left untouched;
//   - [Skin] InnerFace = always | damaged: _InnerFaceMinHP 101 (back faces always drawn) or 99.999 (only on damaged parts; the
//     performance lever);
//   - [Skin] GlossMode = auto | 0 | 1: auto keeps the material's baked _GlossMode; 0 / 1 override it (the G1 gloss A/B);
//   - one log line: "Tu-160 skin bound: shader X, N materials, inner face Y" (+ gloss mode, structure renderers, source).
// Env TU160_SKIN_INNERFACE and TU160_SKIN_GLOSSMODE override the two [Skin] keys for one process (private QA harness only;
// the config is the user setting). Nothing here writes _HitPoints, a damage list, a collider or a mass.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    [HarmonyPatch(typeof(Unit), "InitializeUnit")]
    static class TU160SkinBindInit
    {
        static void Postfix(Unit __instance)
        {
            try
            {
                if (!(__instance is Aircraft a) || !TU160RuntimePlugin.Owned(a)) return;
                TU160SkinBind.Bind(a);
            }
            catch (Exception e) { TU160RuntimePlugin.Log.LogWarning("Tu-160 skin bind skipped: " + e.Message); }
        }
    }

    static class TU160SkinBind
    {
        internal const string ShaderName = "TU160/Airframe";
        internal const string HolderName = "TU160SKIN|materials|native";
        internal const string StructurePrefix = "Airframe_";
        static readonly int IdStructure = Shader.PropertyToID("_Structure"), IdInnerFaceMinHP = Shader.PropertyToID("_InnerFaceMinHP"),
            IdGlossMode = Shader.PropertyToID("_GlossMode");
        // UnitPart.damageMaterial is protected: the native damage list (the renderers whose _HitPoints the game writes)
        static readonly AccessTools.FieldRef<UnitPart, DamageMaterial> DamageMaterialOf = AccessTools.FieldRefAccess<UnitPart, DamageMaterial>("damageMaterial");
        static ConfigEntry<string> cfgShader, cfgInnerFace, cfgGloss;
        static bool configTried, sharedDone;
        static readonly HashSet<int> bound = new HashSet<int>();

        static void BindConfig()
        {
            if (configTried) return; configTried = true;
            try
            {
                var cfg = TU160RuntimePlugin.Cfg; if (cfg == null) return;
                cfgShader = cfg.Bind("Skin", "Shader", "auto", new ConfigDescription("Tu-160 skin shader: auto = the bundled two-sided TU160/Airframe (openings, primer inner face, internal airframe) when the game can run it; native = the game's AircraftSkin (0.6.4 look, no openings, airframe hidden)", new AcceptableValueList<string>("auto", "native")));
                cfgInnerFace = cfg.Bind("Skin", "InnerFace", "damaged", new ConfigDescription("Inner (primer) face of the skin: always = drawn on every part; damaged = only on damaged parts (cheaper)", new AcceptableValueList<string>("always", "damaged")));
                cfgGloss = cfg.Bind("Skin", "GlossMode", "auto", new ConfigDescription("Gloss term of the skin shader: auto = as built; 0 = smoothness from the metallic map alone; 1 = also scaled by the livery glossiness (comparison setting)", new AcceptableValueList<string>("auto", "0", "1")));
            }
            catch (Exception e) { TU160RuntimePlugin.Log.LogWarning("Tu-160 skin: config unavailable, defaults used: " + e.Message); }
        }
        static string Setting(string env, ConfigEntry<string> entry, string fallback, out string source)
        {
            var e = Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrEmpty(e)) { source = "env " + env; return e.Trim().ToLowerInvariant(); }
            source = entry != null ? "cfg" : "default";
            return entry != null && !string.IsNullOrEmpty(entry.Value) ? entry.Value.Trim().ToLowerInvariant() : fallback;
        }
        static bool IsSkin(Material m) => m && m.shader && m.shader.name == ShaderName && m.HasProperty(IdStructure) && m.GetFloat(IdStructure) < .5f;

        internal static void Bind(Aircraft a)
        {
            if (!a || !bound.Add(a.GetInstanceID())) return;
            BindConfig();
            string shaderSetting = Setting("TU160_SKIN_SHADER", cfgShader, "auto", out string shaderSrc);
            string innerSetting = Setting("TU160_SKIN_INNERFACE", cfgInnerFace, "damaged", out string innerSrc);
            string glossSetting = Setting("TU160_SKIN_GLOSSMODE", cfgGloss, "auto", out string glossSrc);
            bool damagedOnly = innerSetting == "damaged";
            float innerMinHP = damagedOnly ? 99.999f : 101f;
            float gloss = glossSetting == "0" ? 0f : glossSetting == "1" ? 1f : float.NaN;

            // every renderer of the aircraft: the root's children (holder, LOD groups) and every part's (unparented at runtime)
            var renderers = new HashSet<Renderer>(a.GetComponentsInChildren<Renderer>(true));
            var skin = new HashSet<Renderer>(); var parts = a.partLookup ?? new List<UnitPart>();
            foreach (var p in parts)
            {
                if (!p) continue;
                foreach (var r in p.GetComponentsInChildren<Renderer>(true)) renderers.Add(r);
                var dm = DamageMaterialOf(p); var dl = dm != null ? dm.renderers : null;
                if (dl != null) foreach (var r in dl) if (r) skin.Add(r);
            }
            Renderer holder = null; var structure = new List<Renderer>();
            foreach (var r in renderers)
            {
                if (!r) continue;
                if (r.name == HolderName) holder = r;
                else if (r.name.StartsWith(StructurePrefix, StringComparison.Ordinal)) structure.Add(r);
            }
            // this aircraft's skin materials (shared or already instanced: sharedMaterials never instantiates)
            var mats = new List<Material>();
            foreach (var r in skin) foreach (var m in r.sharedMaterials) if (m && !mats.Contains(m)) mats.Add(m);
            var custom = mats.Where(IsSkin).ToList();
            Shader skinShader = custom.Count > 0 ? custom[0].shader : mats.Count > 0 && mats[0] ? mats[0].shader : null;
            Shader nativeShader = holder && holder.sharedMaterials.Length > 0 && holder.sharedMaterials[0] ? holder.sharedMaterials[0].shader : null;
            // a TU160_SKIN=native build (or a pre-0.7.0 bundle): skin already on the native shader, no airframe
            bool allNative = mats.Count > 0 && mats.All(m => m && m.shader && (nativeShader ? m.shader == nativeShader : m.shader.name != ShaderName && m.shader.isSupported));
            bool airframeBuild = custom.Count > 0 || structure.Count > 0 || (mats.Count > 0 && !allNative);
            bool unsupported = airframeBuild && (custom.Count == 0 || !skinShader || !skinShader.isSupported);
            bool wantNative = airframeBuild && (shaderSetting == "native" || unsupported);
            string mode;
            int swapped = 0, structOff = 0;
            if (!airframeBuild)
            {
                mode = "native build (no " + ShaderName + " materials)";
            }
            else if (wantNative)
            {
                if (!nativeShader || !nativeShader.isSupported)
                {
                    mode = "native requested (" + (unsupported ? "skin shader unsupported" : shaderSrc) + ") but the holder " + HolderName + (holder ? " has no usable shader" : " is missing") + ": skin left as built";
                }
                else
                {
                    // the shared assets once per session (later instances copy them), and this aircraft's own materials
                    if (!sharedDone)
                    {
                        sharedDone = true;
                        foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (IsSkin(m)) { m.shader = nativeShader; swapped++; }
                    }
                    // damage-list renderers carry only skin materials; a broken shader may no longer report its name or properties
                    foreach (var m in mats) if (m && m.shader != nativeShader && !(m.shader && m.shader.name == ShaderName && m.HasProperty(IdStructure) && m.GetFloat(IdStructure) >= .5f)) { m.shader = nativeShader; swapped++; }
                    foreach (var r in structure) if (r && r.enabled) { r.enabled = false; structOff++; }
                    mode = "native " + nativeShader.name + " (" + (unsupported ? "TU160/Airframe " + (skinShader ? skinShader.name + (skinShader.isSupported ? "" : " unsupported") : "missing") : shaderSrc) + ")";
                }
            }
            else mode = ShaderName;
            // inner face and gloss on every TU160/Airframe skin material still in use (shared assets once per session, then instances)
            int set = 0;
            if (airframeBuild && !wantNative)
            {
                IEnumerable<Material> targets = custom;
                if (!sharedSettingsDone) { sharedSettingsDone = true; targets = targets.Concat(Resources.FindObjectsOfTypeAll<Material>().Where(IsSkin)); }
                foreach (var m in targets.Distinct())
                {
                    if (!m) continue;
                    if (m.HasProperty(IdInnerFaceMinHP)) m.SetFloat(IdInnerFaceMinHP, innerMinHP);
                    if (!float.IsNaN(gloss) && m.HasProperty(IdGlossMode)) m.SetFloat(IdGlossMode, gloss);
                    set++;
                }
            }
            var ic = CultureInfo.InvariantCulture;
            TU160RuntimePlugin.Log.LogInfo("Tu-160 skin bound: shader " + mode + ", " + (wantNative ? swapped : set) + " materials, inner face " + (damagedOnly ? "damaged" : "always")
                + " (" + innerSrc + "), gloss mode " + (float.IsNaN(gloss) ? "as built" : gloss.ToString("0", ic)) + " (" + glossSrc + "), " + skin.Count + " skin renderers, "
                + structure.Count + " structure renderers" + (structOff > 0 ? " (" + structOff + " hidden)" : "") + ", holder " + (holder ? "present" : "absent") + ", shader setting " + shaderSetting + " (" + shaderSrc + ")");
        }
        static bool sharedSettingsDone;
    }
}
