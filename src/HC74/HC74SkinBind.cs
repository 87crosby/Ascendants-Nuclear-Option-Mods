// HC74SkinBind: runtime side of the 0.6.0 owned skin shader "HC74/Airframe" (port of MC36SkinBind.cs).
//
// The 0.6.0 bundle draws opening exterior owners with HC74_Airframe_Skin (_OpenEnabled 1, two-sided zinc-chromate primer
// inner face, structure-backed Voronoi openings, uv2 damage maps), doors / ramps / control surfaces with
// HC74_Airframe_SkinClosed (_OpenEnabled 0, one-sided), LOD2 with HC74_Airframe_SkinFar (_OpenEnabled 0), option renderers
// with native HC74_Skin, and render-only generated internal ribs/spars/bulkheads ("Airframe_*", HC74_Airframe_Structure,
// _Structure 1, outside every damage list).
//
// Once per owned aircraft from a single-kind Postfix on Unit.InitializeUnit:
//   * Native fallback when env HC74_SKIN_SHADER=native, [Skin] Shader = native, or HC74/Airframe is unsupported:
//     swaps every HC74/Airframe skin material's shader to the AircraftSkin shader held by "HC74SKIN|materials|native"
//     and hides Airframe_* renderers.
//   * Aircraft-wide two-sided primer cull poll (HC74SkinCull, LateUpdate every 0.20 s): while ALL parts are intact
//     (HP >= 99.999, none detached), _Cull stays 2 (Back) so intact aircraft pay zero backface cost; as soon as ANY
//     AeroPart on this aircraft is damaged or detached, shared _OpenEnabled 1 materials are cloned once for this
//     aircraft and switched to _Cull = 0, _InnerFaceMinHP = 101 so intact adjacent panels never see-through from inside.
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace HC74Runtime
{
    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class HC74Patch_SkinBindInit
    {
        static void Postfix(Unit __instance)
        {
            try
            {
                if (!(__instance is Aircraft a) || !HC74Plugin.IsOwned(a)) return;
                HC74SkinBind.Bind(a);
            }
            catch (Exception e) { HC74Log.WarnOnce("skin:bind", "skin bind skipped (skin stays as built): " + e.Message); }
        }
    }

    public static class HC74SkinBind
    {
        static readonly int IdStructure = Shader.PropertyToID("_Structure"), IdOpenEnabled = Shader.PropertyToID("_OpenEnabled"),
            IdHitPoints = Shader.PropertyToID("_HitPoints"), IdCull = Shader.PropertyToID("_Cull"),
            IdInnerFaceMinHP = Shader.PropertyToID("_InnerFaceMinHP"), IdGlossScale = Shader.PropertyToID("_GlossScale");
        static readonly HashSet<int> bound = new HashSet<int>();
        static readonly List<Material> scratch = new List<Material>();
        static bool sharedSwapDone, sharedSettingsDone;

        public static bool IsOwnedSkin(Material m) =>
            m != null && m.shader != null && m.shader.name == HC74Config.Skin.ShaderName && !(m.HasProperty(IdStructure) && m.GetFloat(IdStructure) >= .5f);

        public static bool IsCullGated(Material m) =>
            m != null && m.HasProperty(IdOpenEnabled) && m.GetFloat(IdOpenEnabled) > .5f && m.HasProperty(IdCull) && m.HasProperty(IdHitPoints)
            && !(m.HasProperty(IdStructure) && m.GetFloat(IdStructure) >= .5f);

        public static float CullFor(float hitPoints) => hitPoints < HC74Config.Skin.InnerFaceMinHP ? HC74Config.Skin.CullOff : HC74Config.Skin.CullBack;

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
            string shaderSetting = Setting(HC74Config.Skin.EnvShader, HC74Plugin.SkinShader, "owned", out string shaderSrc);
            string airframeSetting = Setting(null, HC74Plugin.SkinAirframe, "on", out string airframeSrc);
            string innerSetting = Setting(null, HC74Plugin.SkinInnerFace, "damaged", out _);
            float glossScale = HC74Plugin.SkinGlossScale != null ? HC74Plugin.SkinGlossScale.Value : 1f;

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
                if (r.name == HC74Config.Skin.HolderName) holder = r;
                else if (r.name.StartsWith(HC74Config.Skin.StructurePrefix, StringComparison.Ordinal)) structure.Add(r);
                else skinRenderers.Add(r);
            }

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

            if (!ownedBuild) mode = "native build (no " + HC74Config.Skin.ShaderName + " materials)";
            else if (wantNative)
            {
                if (nativeShader == null || !nativeShader.isSupported)
                {
                    wantNative = false;
                    mode = "native requested (" + (unsupported ? "owned shader unsupported" : shaderSrc) + ") but holder " + HC74Config.Skin.HolderName + " unavailable: skin kept";
                }
                else
                {
                    if (!sharedSwapDone)
                    {
                        sharedSwapDone = true;
                        foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (IsOwnedSkin(m)) { m.shader = nativeShader; swapped++; }
                    }
                    foreach (var m in owned) if (m != null && m.shader != nativeShader) { m.shader = nativeShader; swapped++; }
                    mode = "native " + nativeShader.name + " (" + (unsupported ? HC74Config.Skin.ShaderName + " unsupported" : shaderSrc) + ")";
                }
            }
            else mode = HC74Config.Skin.ShaderName;

            if (ownedBuild && (wantNative || airframeOff))
                foreach (var r in structure) if (r != null && r.enabled) { r.enabled = false; structOff++; }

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
                foreach (var m in targets)
                {
                    if (m == null) continue;
                    if (innerSetting == "damaged" && m.HasProperty(IdInnerFaceMinHP)) m.SetFloat(IdInnerFaceMinHP, HC74Config.Skin.InnerFaceMinHP);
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
                    var cull = a.gameObject.GetComponent<HC74SkinCull>();
                    if (cull == null) cull = a.gameObject.AddComponent<HC74SkinCull>();
                    cull.Init(a, poll);
                }
            }

            var ic = CultureInfo.InvariantCulture;
            HC74Log.Info("SkinBind active on " + a.name + " #" + a.GetInstanceID() + ": shader " + mode + ", " + (wantNative ? swapped + " swapped" : set + " owned skin mats")
                + ", cull poll " + gated + " renderers / " + gatedMats + " _OpenEnabled 1 slots every " + HC74Config.Skin.CullPollInterval.ToString("0.###", ic) + " s (aircraft-wide 0.6.0)"
                + ", airframe " + airframeSetting + " (" + airframeSrc + "; " + structure.Count + " structure renderers" + (structOff > 0 ? ", " + structOff + " hidden" : "") + ")"
                + ", holder " + (holder != null ? "present" : "absent") + ".");
        }
    }

    public sealed class HC74SkinCull : MonoBehaviour
    {
        static readonly int IdHitPoints = Shader.PropertyToID("_HitPoints"), IdCull = Shader.PropertyToID("_Cull"),
            IdInnerFaceMinHP = Shader.PropertyToID("_InnerFaceMinHP");
        const float ExposedInnerFaceMinHP = 101f;
        const string CloneTag = " (HC74Cull)";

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
                    if (p.hitPoints < HC74Config.Skin.InnerFaceMinHP || p.IsDetached()) return true;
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
                    if (HC74SkinBind.IsCullGated(m) && m.GetFloat(IdHitPoints) < HC74Config.Skin.InnerFaceMinHP)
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
                if (!HC74SkinBind.IsCullGated(m)) continue;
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
                    if (m.GetFloat(IdCull) != HC74Config.Skin.CullOff) { m.SetFloat(IdCull, HC74Config.Skin.CullOff); changed++; }
                    if (m.HasProperty(IdInnerFaceMinHP) && m.GetFloat(IdInnerFaceMinHP) < ExposedInnerFaceMinHP) { m.SetFloat(IdInnerFaceMinHP, ExposedInnerFaceMinHP); changed++; }
                }
                else
                {
                    float want = HC74SkinBind.CullFor(m.GetFloat(IdHitPoints));
                    if (m.GetFloat(IdCull) != want) { m.SetFloat(IdCull, want); changed++; }
                    if (m.HasProperty(IdInnerFaceMinHP) && m.GetFloat(IdInnerFaceMinHP) != HC74Config.Skin.InnerFaceMinHP) { m.SetFloat(IdInnerFaceMinHP, HC74Config.Skin.InnerFaceMinHP); changed++; }
                }
            }
            if (swapped) r.sharedMaterials = scratch.ToArray();
            scratch.Clear();
            return changed;
        }

        void LateUpdate()
        {
            if (HC74Plugin.Quitting || Time.time < next) return;
            next = Time.time + HC74Config.Skin.CullPollInterval;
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
                HC74Log.WarnOnce("skin:cull", "skin cull poll stopped: " + e.Message);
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
