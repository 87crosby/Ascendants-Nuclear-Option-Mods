// MC36SkinBind: runtime side of the 0.7.0 owned skin shader "MC36/Airframe" (visual only, MC-36 aircraft only; DESIGN-PLAN v6
// sections 2 / 3.2, r080 contract parts070.json runtimeRules.skinCull; port of W\Tu-160\Source\Runtime\TU160SkinBind.cs).
//
// The 0.7.0 bundle draws the opening owners with MC36_Airframe_Skin (_OpenEnabled 1, two-sided primer inner face, structure-backed
// openings, uv2 damage maps), doors / cores / control surfaces / the ramp with MC36_Airframe_SkinClosed (_OpenEnabled 0, one-sided),
// LOD2 with SkinFar (_OpenEnabled 0), option renderers and mounts with the native MC36_Skin, and the render-only generated airframe
// ("Airframe_*" renderers, MC36_Airframe_Structure, _Structure 1, in no damage list). The builder assigns every material; this file
// never assigns one. It does three things, once per aircraft from a postfix on native Unit.InitializeUnit:
//   * NATIVE fallback when env MC36_SKIN_SHADER=native, [Skin] Shader = native, or the owned shader is not supported: a shader-only
//     swap of every MC36/Airframe skin material (the shared assets once per session, then this aircraft's instances) to the
//     AircraftSkin shader of the disabled holder renderer "MC36SKIN|materials|native"; every property keeps its value by name
//     (safe: the native slots _BasecolorDmg / _NormalDmg keep the 0.6.2 UV0 maps); the Airframe_* renderers are switched off.
//   * [Skin] InnerFace = damaged -> _InnerFaceMinHP 99.999; [Skin] Airframe = off hides Airframe_*; [Skin] GlossScale writes
//     _GlossScale where the shader has it; [Skin] Finish = matte is data-only (U3 undecided): inert unless the bundle has _Matte.
//   * Cull from the material HP (fix-r1 V3 / PR4, fix-r3 VR3-2): a per-aircraft poll (LateUpdate, every
//     MC36Config.Skin.CullPollInterval s, >= 4 Hz) sets _Cull 0 (Off) on each material instance with _OpenEnabled 1 while its
//     _HitPoints < 99.999 and 2 (Back) otherwise. Selected by _OpenEnabled on the material, never by renderer name; SkinClosed,
//     SkinFar (_OpenEnabled 0), MC36_Skin (no _OpenEnabled) and the structure (_Structure 1) are never touched. HP 100 never
//     pays for two faces. Public static Refresh(Renderer) applies the same rule at once (QA forced-HP path, which writes
//     _HitPoints directly, so no damage event fires).
// One log line per aircraft starting "SkinBind active" (the smoke case checks it). Nothing here writes _HitPoints, a damage list,
// a collider or a mass.
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace MC36Runtime
{
    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class MC36Patch_SkinBindInit
    {
        static void Postfix(Unit __instance)
        {
            try
            {
                if (!(__instance is Aircraft a) || !MC36Plugin.IsOwned(a)) return;
                MC36SkinBind.Bind(a);
            }
            catch (Exception e) { MC36Log.WarnOnce("skin:bind", "skin bind skipped (skin stays as built): " + e.Message); }
        }
    }

    public static class MC36SkinBind
    {
        static readonly int IdStructure = Shader.PropertyToID("_Structure"), IdOpenEnabled = Shader.PropertyToID("_OpenEnabled"),
            IdHitPoints = Shader.PropertyToID("_HitPoints"), IdCull = Shader.PropertyToID("_Cull"),
            IdInnerFaceMinHP = Shader.PropertyToID("_InnerFaceMinHP"), IdGlossScale = Shader.PropertyToID("_GlossScale"),
            IdMatte = Shader.PropertyToID("_Matte");
        static readonly HashSet<int> bound = new HashSet<int>();
        static readonly List<Material> scratch = new List<Material>();
        static bool sharedSwapDone, sharedSettingsDone;

        /// <summary>True for an owned skin material (MC36/Airframe, not the generated structure).</summary>
        public static bool IsOwnedSkin(Material m) =>
            m != null && m.shader != null && m.shader.name == MC36Config.Skin.ShaderName && !(m.HasProperty(IdStructure) && m.GetFloat(IdStructure) >= .5f);

        /// <summary>True for a material whose back face is gated by HP: _OpenEnabled 1, has _Cull and _HitPoints, not structure.</summary>
        public static bool IsCullGated(Material m) =>
            m != null && m.HasProperty(IdOpenEnabled) && m.GetFloat(IdOpenEnabled) > .5f && m.HasProperty(IdCull) && m.HasProperty(IdHitPoints)
            && !(m.HasProperty(IdStructure) && m.GetFloat(IdStructure) >= .5f);

        /// <summary>_Cull for a material HP: 0 (Off, inner face reachable) while damaged, 2 (Back) at HP 100.</summary>
        public static float CullFor(float hitPoints) => hitPoints < MC36Config.Skin.InnerFaceMinHP ? MC36Config.Skin.CullOff : MC36Config.Skin.CullBack;

        /// <summary>Apply the cull rule to every _OpenEnabled 1 material currently on the renderer (shared or instanced; never
        /// instantiates). Returns the number of materials whose _Cull changed. Public for the QA forced-HP path.</summary>
        public static int Refresh(Renderer r)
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
                    float want = CullFor(m.GetFloat(IdHitPoints));
                    if (m.GetFloat(IdCull) != want) { m.SetFloat(IdCull, want); changed++; }
                }
                scratch.Clear();
            }
            return changed;
        }

        static string Setting(string env, BepInEx.Configuration.ConfigEntry<string> entry, string fallback, out string source)
        {
            var e = string.IsNullOrEmpty(env) ? null : Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrEmpty(e)) { source = "env " + env; return e.Trim().ToLowerInvariant(); }
            source = entry != null ? "cfg" : "default";
            return entry != null && !string.IsNullOrEmpty(entry.Value) ? entry.Value.Trim().ToLowerInvariant() : fallback;
        }

        internal static void Bind(Aircraft a)
        {
            if (a == null || !bound.Add(a.GetInstanceID())) return;
            string shaderSetting = Setting(MC36Config.Skin.EnvShader, MC36Plugin.SkinShader, "owned", out string shaderSrc);
            string airframeSetting = Setting(null, MC36Plugin.SkinAirframe, "on", out string airframeSrc);
            string innerSetting = Setting(null, MC36Plugin.SkinInnerFace, "damaged", out _);
            string finishSetting = Setting(null, MC36Plugin.SkinFinish, "current", out _);
            float glossScale = MC36Plugin.SkinGlossScale != null ? MC36Plugin.SkinGlossScale.Value : 1f;

            // every renderer of the aircraft: the root's children (holder, LOD groups) and every part's (unparented at runtime)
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
                if (r.name == MC36Config.Skin.HolderName) holder = r;
                else if (r.name.StartsWith(MC36Config.Skin.StructurePrefix, StringComparison.Ordinal)) structure.Add(r);
                else skinRenderers.Add(r);
            }
            // this aircraft's owned skin materials (shared or already instanced: sharedMaterials never instantiates)
            var owned = new List<Material>();
            var ownedSet = new HashSet<Material>();
            foreach (var r in skinRenderers)
                foreach (var m in r.sharedMaterials)
                    if (IsOwnedSkin(m) && ownedSet.Add(m)) owned.Add(m);
            Shader skinShader = owned.Count > 0 ? owned[0].shader : null;
            Shader nativeShader = holder != null && holder.sharedMaterials.Length > 0 && holder.sharedMaterials[0] != null ? holder.sharedMaterials[0].shader : null;
            bool ownedBuild = owned.Count > 0 || structure.Count > 0;
            bool unsupported = ownedBuild && (skinShader == null || !skinShader.isSupported);
            bool wantNative = ownedBuild && (shaderSetting == "native" || unsupported);
            bool airframeOff = airframeSetting == "off";
            string mode;
            int swapped = 0, structOff = 0, set = 0;
            if (!ownedBuild) mode = "native build (no " + MC36Config.Skin.ShaderName + " materials)";
            else if (wantNative)
            {
                if (nativeShader == null || !nativeShader.isSupported)
                {
                    wantNative = false;
                    mode = "native requested (" + (unsupported ? "owned shader unsupported" : shaderSrc) + ") but the holder " + MC36Config.Skin.HolderName
                         + (holder != null ? " has no usable shader" : " is missing") + ": skin left as built";
                }
                else
                {
                    if (!sharedSwapDone)
                    {
                        sharedSwapDone = true;
                        foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (IsOwnedSkin(m)) { m.shader = nativeShader; swapped++; }
                    }
                    foreach (var m in owned) if (m != null && m.shader != nativeShader) { m.shader = nativeShader; swapped++; }
                    mode = "native " + nativeShader.name + " (" + (unsupported ? MC36Config.Skin.ShaderName + (skinShader != null ? " unsupported" : " missing") : shaderSrc) + ")";
                }
            }
            else mode = MC36Config.Skin.ShaderName;
            if (ownedBuild && (wantNative || airframeOff))
                foreach (var r in structure) if (r != null && r.enabled) { r.enabled = false; structOff++; }

            // inner face / gloss / finish on every owned skin material still in use (shared assets once per session, then instances)
            string glossNote = "", finishNote = finishSetting;
            if (ownedBuild && !wantNative)
            {
                IEnumerable<Material> targets = owned;
                if (!sharedSettingsDone)
                {
                    sharedSettingsDone = true;
                    var all = new List<Material>(owned);
                    foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (IsOwnedSkin(m) && !ownedSet.Contains(m)) all.Add(m);
                    targets = all;
                }
                int glossSet = 0, matteSet = 0;
                foreach (var m in targets)
                {
                    if (m == null) continue;
                    if (innerSetting == "damaged" && m.HasProperty(IdInnerFaceMinHP)) m.SetFloat(IdInnerFaceMinHP, MC36Config.Skin.InnerFaceMinHP);
                    if (m.HasProperty(IdGlossScale)) { m.SetFloat(IdGlossScale, glossScale); glossSet++; }
                    if (finishSetting == "matte" && m.HasProperty(IdMatte)) { m.SetFloat(IdMatte, 1f); matteSet++; }
                    set++;
                }
                var ic0 = CultureInfo.InvariantCulture;
                glossNote = glossSet > 0 ? glossScale.ToString("0.###", ic0) : glossScale.ToString("0.###", ic0) + " (no _GlossScale in this shader: inert)";
                if (finishSetting == "matte" && matteSet == 0) finishNote = "matte requested, no matte data in this bundle (U3): current finish kept";
            }

            // cull poll: renderers that currently carry an _OpenEnabled 1 material (selected by material, never by name)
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
                    var cull = a.gameObject.GetComponent<MC36SkinCull>();
                    if (cull == null) cull = a.gameObject.AddComponent<MC36SkinCull>();
                    cull.Init(a, poll);
                }
            }
            var ic = CultureInfo.InvariantCulture;
            MC36Log.Info("SkinBind active on MC-36 #" + a.GetInstanceID() + ": shader " + mode + ", " + (wantNative ? swapped + " materials swapped" : set + " owned skin materials set")
                + ", inner face " + innerSetting + ", gloss scale " + (glossNote.Length > 0 ? glossNote : glossScale.ToString("0.###", ic)) + ", finish " + finishNote
                + ", cull poll " + gated + " renderers / " + gatedMats + " _OpenEnabled 1 slots every " + MC36Config.Skin.CullPollInterval.ToString("0.###", ic) + " s (aircraft-wide 0.8.0)"
                + ", airframe " + airframeSetting + " (" + airframeSrc + "; " + structure.Count + " structure renderers" + (structOff > 0 ? ", " + structOff + " hidden" : "") + ")"
                + ", holder " + (holder != null ? "present" : "absent") + ", shader setting " + shaderSetting + " (" + shaderSrc + ").");
        }
    }

    /// <summary>Per-aircraft HP-driven cull poll (LateUpdate, every MC36Config.Skin.CullPollInterval s).
    /// 0.8.0 fix: once ANY AeroPart on this aircraft is damaged (hitPoints &lt; 99.999) or detached (IsDetached()),
    /// every _OpenEnabled 1 skin material on this aircraft switches to _Cull = 0 and _InnerFaceMinHP = 101 so intact
    /// neighbor panels (sponsons, forward cheeks, cargo walls, nose) are never see-through from inside through a
    /// damaged or detached adjacent panel. Shared assets are cloned once per damaged aircraft so other intact MC-36s
    /// keep _Cull = 2 with zero extra cost at 100% HP.</summary>
    public sealed class MC36SkinCull : MonoBehaviour
    {
        static readonly int IdHitPoints = Shader.PropertyToID("_HitPoints"), IdCull = Shader.PropertyToID("_Cull"),
            IdInnerFaceMinHP = Shader.PropertyToID("_InnerFaceMinHP");
        const float ExposedInnerFaceMinHP = 101f;
        const string CloneTag = " (MC36Cull)";

        Aircraft aircraft;
        readonly List<Renderer> renderers = new List<Renderer>();
        readonly List<Material> scratch = new List<Material>();
        readonly Dictionary<Material, Material> sharedClones = new Dictionary<Material, Material>();
        readonly HashSet<Material> ownClones = new HashSet<Material>();
        float next;
        int writes;

        /// <summary>_Cull writes since spawn (diagnostics).</summary>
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
                    if (p.hitPoints < MC36Config.Skin.InnerFaceMinHP || p.IsDetached()) return true;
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
                    if (MC36SkinBind.IsCullGated(m) && m.GetFloat(IdHitPoints) < MC36Config.Skin.InnerFaceMinHP)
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
                if (!MC36SkinBind.IsCullGated(m)) continue;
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
                    if (m.GetFloat(IdCull) != MC36Config.Skin.CullOff) { m.SetFloat(IdCull, MC36Config.Skin.CullOff); changed++; }
                    if (m.HasProperty(IdInnerFaceMinHP) && m.GetFloat(IdInnerFaceMinHP) < ExposedInnerFaceMinHP) { m.SetFloat(IdInnerFaceMinHP, ExposedInnerFaceMinHP); changed++; }
                }
                else
                {
                    float want = MC36SkinBind.CullFor(m.GetFloat(IdHitPoints));
                    if (m.GetFloat(IdCull) != want) { m.SetFloat(IdCull, want); changed++; }
                    if (m.HasProperty(IdInnerFaceMinHP) && m.GetFloat(IdInnerFaceMinHP) != MC36Config.Skin.InnerFaceMinHP) { m.SetFloat(IdInnerFaceMinHP, MC36Config.Skin.InnerFaceMinHP); changed++; }
                }
            }
            if (swapped) r.sharedMaterials = scratch.ToArray();
            scratch.Clear();
            return changed;
        }

        void LateUpdate()
        {
            if (Time.time < next) return;
            next = Time.time + MC36Config.Skin.CullPollInterval;
            try
            {
                bool aircraftDamaged = IsAnyPartDamagedOrDetached();
                for (int i = renderers.Count - 1; i >= 0; i--)
                {
                    var r = renderers[i];
                    if (r == null) { renderers.RemoveAt(i); continue; }
                    writes += ApplyToRenderer(r, aircraftDamaged);
                }
            }
            catch (Exception e)
            {
                MC36Log.WarnOnce("skin:cull", "skin cull poll stopped (skin keeps its last _Cull): " + e.Message);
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
