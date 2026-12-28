// HC77SkinBind: runtime side of HC-77 0.4.0 owned battle-damage shader "HC77/Airframe" (visual only, HC-77 only).
// Mirrors MC36SkinBind + MC36SkinCull (MC-36 0.7.0 / 0.8.0):
//   * Binds per-aircraft on Unit.InitializeUnit (P26) and guarantees aircraft-wide two-sided zinc-chromate primer
//     inner faces (_Cull = 0, _InnerFaceMinHP = 101) whenever ANY part on that HC-77 is damaged or detached.
//   * Zero extra cost at 100 HP (_Cull = 2 back-face culled). Shared assets are cloned once per damaged aircraft so
//     other intact HC-77s keep _Cull = 2.
//   * Supports [Skin] Shader = owned|native (env HC77_SKIN_SHADER overrides), [Skin] Airframe = on|off, [Skin] GlossScale.
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    /// <summary>P26: Unit.InitializeUnit postfix: binds HC77/Airframe skin settings and attaches HC77SkinCull on HC-77 aircraft.</summary>
    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class HC77Patch_P26_SkinBindInit
    {
        static void Postfix(Unit __instance)
        {
            try
            {
                if (!(__instance is Aircraft a) || !HC77Plugin.IsOwned(a)) return;
                HC77SkinBind.Bind(a);
            }
            catch (Exception e) { HC77Log.WarnOnce("skin:bind", "skin bind skipped (skin stays as built): " + e.Message); }
        }
    }

    public static class HC77SkinBind
    {
        static readonly int IdStructure = Shader.PropertyToID("_Structure");
        static readonly int IdOpenEnabled = Shader.PropertyToID("_OpenEnabled");
        static readonly int IdHitPoints = Shader.PropertyToID("_HitPoints");
        static readonly int IdCull = Shader.PropertyToID("_Cull");
        static readonly int IdInnerFaceMinHP = Shader.PropertyToID("_InnerFaceMinHP");
        static readonly int IdGlossScale = Shader.PropertyToID("_GlossScale");
        static readonly HashSet<int> bound = new HashSet<int>();
        static readonly List<Material> scratch = new List<Material>();
        static bool sharedSwapDone, sharedSettingsDone;

        public static bool IsOwnedSkin(Material m) =>
            m != null && m.shader != null && m.shader.name == HC77Config.Skin.ShaderName
            && !(m.HasProperty(IdStructure) && m.GetFloat(IdStructure) >= 0.5f);

        public static bool IsCullGated(Material m) =>
            m != null && m.HasProperty(IdOpenEnabled) && m.GetFloat(IdOpenEnabled) > 0.5f
            && m.HasProperty(IdCull) && m.HasProperty(IdHitPoints)
            && !(m.HasProperty(IdStructure) && m.GetFloat(IdStructure) >= 0.5f);

        public static int Refresh(Renderer r, bool aircraftDamaged = false)
        {
            if (r == null) return 0;
            int changed = 0;
            lock (scratch)
            {
                scratch.Clear();
                r.GetSharedMaterials(scratch);
                for (int i = 0; i < scratch.Count; i++)
                {
                    var m = scratch[i];
                    if (!IsCullGated(m)) continue;
                    float want = HC77DamageVisualLogic.CullFor(m.GetFloat(IdHitPoints), aircraftDamaged, HC77Config.Skin.InnerFaceMinHP);
                    if (m.GetFloat(IdCull) != want) { m.SetFloat(IdCull, want); changed++; }
                }
                scratch.Clear();
            }
            return changed;
        }

        static string ReadSetting(string env, BepInEx.Configuration.ConfigEntry<string> entry, string fallback, out string source)
        {
            var e = string.IsNullOrEmpty(env) ? null : Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrEmpty(e)) { source = "env " + env; return e.Trim().ToLowerInvariant(); }
            source = entry != null ? "cfg" : "default";
            return HC77DamageVisualLogic.NormalizeSetting(null, entry?.Value, fallback);
        }

        internal static void Bind(Aircraft a)
        {
            if (a == null || !bound.Add(a.GetInstanceID())) return;
            string shaderSetting = ReadSetting(HC77Config.Skin.EnvShader, HC77Plugin.SkinShader, "owned", out string shaderSrc);
            string airframeSetting = ReadSetting(null, HC77Plugin.SkinAirframe, "on", out string airframeSrc);
            float glossScale = HC77Plugin.SkinGlossScale != null ? HC77Plugin.SkinGlossScale.Value : 1f;

            var renderers = new HashSet<Renderer>(a.GetComponentsInChildren<Renderer>(true));
            var parts = a.partLookup;
            if (parts != null)
                foreach (var p in parts)
                    if (p != null) foreach (var r in p.GetComponentsInChildren<Renderer>(true)) renderers.Add(r);

            Renderer holder = null;
            var structure = new List<Renderer>();
            var skinRenderers = new List<Renderer>();
            foreach (var r in renderers)
            {
                if (r == null) continue;
                if (r.name == HC77Config.Skin.HolderName) holder = r;
                else if (r.name.StartsWith(HC77Config.Skin.StructurePrefix, StringComparison.Ordinal)) structure.Add(r);
                else skinRenderers.Add(r);
            }

            var owned = new List<Material>();
            var ownedSet = new HashSet<Material>();
            foreach (var r in skinRenderers)
                foreach (var m in r.sharedMaterials)
                    if (IsOwnedSkin(m) && ownedSet.Add(m)) owned.Add(m);

            Shader skinShader = owned.Count > 0 ? owned[0].shader : null;
            Shader nativeShader = holder != null && holder.sharedMaterials.Length > 0 && holder.sharedMaterials[0] != null
                ? holder.sharedMaterials[0].shader : null;
            bool ownedBuild = owned.Count > 0 || structure.Count > 0;
            bool supported = skinShader != null && skinShader.isSupported;
            bool wantNative = HC77DamageVisualLogic.ShouldUseNativeFallback(ownedBuild, shaderSetting, supported);
            bool airframeOff = airframeSetting == "off";
            string mode;
            int swapped = 0, structOff = 0, set = 0;

            if (!ownedBuild) mode = "native build (no " + HC77Config.Skin.ShaderName + " materials)";
            else if (wantNative)
            {
                if (nativeShader == null || !nativeShader.isSupported)
                {
                    wantNative = false;
                    mode = "native requested but holder " + HC77Config.Skin.HolderName + " unavailable: skin left as built";
                }
                else
                {
                    if (!sharedSwapDone)
                    {
                        sharedSwapDone = true;
                        foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                            if (IsOwnedSkin(m)) { m.shader = nativeShader; swapped++; }
                    }
                    foreach (var m in owned)
                        if (m != null && m.shader != nativeShader) { m.shader = nativeShader; swapped++; }
                    mode = "native " + nativeShader.name + " (" + (!supported ? "owned unsupported" : shaderSrc) + ")";
                }
            }
            else mode = HC77Config.Skin.ShaderName;

            if (ownedBuild && (wantNative || airframeOff))
                foreach (var r in structure) if (r != null && r.enabled) { r.enabled = false; structOff++; }

            if (ownedBuild && !wantNative)
            {
                IEnumerable<Material> targets = owned;
                if (!sharedSettingsDone)
                {
                    sharedSettingsDone = true;
                    var all = new List<Material>(owned);
                    foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                        if (IsOwnedSkin(m) && !ownedSet.Contains(m)) all.Add(m);
                    targets = all;
                }
                foreach (var m in targets)
                {
                    if (m == null) continue;
                    if (m.HasProperty(IdInnerFaceMinHP)) m.SetFloat(IdInnerFaceMinHP, HC77Config.Skin.InnerFaceMinHP);
                    if (m.HasProperty(IdGlossScale)) m.SetFloat(IdGlossScale, glossScale);
                    set++;
                }
            }

            int gated = 0, gatedMats = 0;
            var poll = new List<Renderer>();
            if (ownedBuild && !wantNative)
            {
                foreach (var r in skinRenderers)
                {
                    bool any = false;
                    foreach (var m in r.sharedMaterials) if (IsCullGated(m)) { any = true; gatedMats++; }
                    if (any) { poll.Add(r); gated++; }
                }
                if (poll.Count > 0)
                {
                    var cull = a.gameObject.GetComponent<HC77SkinCull>();
                    if (cull == null) cull = a.gameObject.AddComponent<HC77SkinCull>();
                    cull.Init(a, poll);
                }
            }
            var ic = CultureInfo.InvariantCulture;
            HC77Log.Info("SkinBind active on HC-77 #" + a.GetInstanceID() + ": shader " + mode
                + ", " + (wantNative ? swapped + " swapped" : set + " owned skin mats set")
                + ", gloss " + glossScale.ToString("0.###", ic)
                + ", cull poll " + gated + " renderers / " + gatedMats + " slots (aircraft-wide 0.4.0)"
                + ", airframe " + airframeSetting + " (" + airframeSrc + "; " + structure.Count + " renderers"
                + (structOff > 0 ? ", " + structOff + " hidden" : "") + ").");
        }
    }

    /// <summary>Aircraft-wide HP-driven two-sided cull poll on HC-77 (zero cost at 100 HP; two-sided primer inner face
    /// on all openable skin panels once any part on this aircraft is damaged or detached).</summary>
    public sealed class HC77SkinCull : MonoBehaviour
    {
        static readonly int IdHitPoints = Shader.PropertyToID("_HitPoints");
        static readonly int IdCull = Shader.PropertyToID("_Cull");
        static readonly int IdInnerFaceMinHP = Shader.PropertyToID("_InnerFaceMinHP");
        const string CloneTag = " (HC77Cull)";

        Aircraft aircraft;
        readonly List<Renderer> renderers = new List<Renderer>();
        readonly List<Material> scratch = new List<Material>();
        readonly Dictionary<Material, Material> sharedClones = new Dictionary<Material, Material>();
        readonly HashSet<Material> ownClones = new HashSet<Material>();
        float next;
        int writes;

        public int Writes => writes;

        internal void Init(Aircraft a, List<Renderer> list)
        {
            aircraft = a;
            renderers.Clear();
            renderers.AddRange(list);
            next = 0f;
        }

        bool IsAnyPartDamagedOrDetached()
        {
            if (aircraft != null && aircraft.partLookup != null)
            {
                var lookup = aircraft.partLookup;
                for (int i = 0; i < lookup.Count; i++)
                {
                    var p = lookup[i];
                    if (p == null) return true;
                    if (p.hitPoints < HC77Config.Skin.InnerFaceMinHP || p.IsDetached()) return true;
                }
            }
            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                scratch.Clear();
                r.GetSharedMaterials(scratch);
                for (int j = 0; j < scratch.Count; j++)
                {
                    var m = scratch[j];
                    if (HC77SkinBind.IsCullGated(m) && m.GetFloat(IdHitPoints) < HC77Config.Skin.InnerFaceMinHP)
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
                if (!HC77SkinBind.IsCullGated(m)) continue;
                float wantCull = HC77DamageVisualLogic.CullFor(m.GetFloat(IdHitPoints), aircraftDamaged, HC77Config.Skin.InnerFaceMinHP);
                float wantMinHp = HC77DamageVisualLogic.InnerFaceMinHpFor(aircraftDamaged, HC77Config.Skin.InnerFaceMinHP);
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
                }
                if (m.GetFloat(IdCull) != wantCull) { m.SetFloat(IdCull, wantCull); changed++; }
                if (m.HasProperty(IdInnerFaceMinHP) && m.GetFloat(IdInnerFaceMinHP) != wantMinHp) { m.SetFloat(IdInnerFaceMinHP, wantMinHp); changed++; }
            }
            if (swapped) r.sharedMaterials = scratch.ToArray();
            scratch.Clear();
            return changed;
        }

        void LateUpdate()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + HC77Config.Skin.CullPollInterval;
            bool damaged = IsAnyPartDamagedOrDetached();
            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                if (r != null) writes += ApplyToRenderer(r, damaged);
            }
        }

        void OnDestroy()
        {
            foreach (var clone in ownClones)
                if (clone != null) Destroy(clone);
            ownClones.Clear();
            sharedClones.Clear();
            renderers.Clear();
        }
    }
}
