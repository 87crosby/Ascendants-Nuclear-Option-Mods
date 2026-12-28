// IL76SkinBind (D75, 0.1.4): aircraft-wide dynamic double-sided cull for IL76/Airframe skins.
//
// The saved prefab builds IL76_Skin with _Cull 0 (double-sided, satisfying builder I-7 read-back).
// At runtime, once a Il-76 spawns into a mission:
//   * While EVERY AeroPart is intact (hitPoints >= 99.999 and not detached), this aircraft's IL76_Skin instances
//     keep _Cull 2 (Back), avoiding double-sided overdraw on healthy bombers.
//   * The instant ANY part on this aircraft is damaged (hitPoints < 99.999) or detaches (IsDetached()),
//     every IL76_Skin material on this aircraft switches to _Cull 0 (Off) so looking through a torn skin breach
//     or into the open end of an intact neighbor part beside a detached section always meets the shadowed
//     olive-primer inner hull face rather than an invisible back-culled void.
//
// Shared material assets are cloned once per aircraft so intact bombers in the same mission never lose _Cull 2.
// Strictly gated on IL76Plugin.IsOwned(aircraft) && [Features] DynamicDamageCull.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace IL76Runtime
{
    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class IL76Patch_SkinBindInit
    {
        static bool Prepare()
        {
            IL76SkinBind.EnsureInitialized();
            return true;
        }

        static void Postfix(Unit __instance)
        {
            try
            {
                if (!(__instance is Aircraft a) || !IL76Plugin.IsOwned(a)) return;
                IL76SkinBind.Bind(a);
            }
            catch (Exception e) { IL76Log.WarnOnce("skin:bind", "skin bind skipped (skin stays as built): " + e.Message); }
        }
    }

    public static class IL76SkinBind
    {
        public const string AirframeShaderName = "IL76/Airframe";
        public const float InnerFaceMinHP = 99.999f;
        public const float CullPollInterval = 0.15f;
        public const float CullOff = 0f;
        public const float CullBack = 2f;

        public static ConfigEntry<bool> Switch;
        static bool initialized;

        static readonly int IdHoleEnabled = Shader.PropertyToID("_HoleEnabled");
        static readonly int IdHitPoints = Shader.PropertyToID("_HitPoints");
        static readonly int IdCull = Shader.PropertyToID("_Cull");
        static readonly int IdUseLivery = Shader.PropertyToID("_UseLivery");
        static readonly HashSet<int> bound = new HashSet<int>();

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = IL76Plugin.BindSwitch("Features", "DynamicDamageCull", true,
                "Il-76 only (D75): keeps IL76_Skin back-face culled (_Cull 2) while 100 % intact and switches aircraft-wide to " +
                "double-sided (_Cull 0) as soon as any part takes damage or detaches so broken ends and holes always show solid primed interiors.");
        }

        /// <summary>True for a IL76/Airframe perforating exterior skin material (not IL76_Airframe_Structure and not IL76_Decal).</summary>
        public static bool IsPerforatingSkin(Material m) =>
            m != null && m.shader != null && m.shader.name == AirframeShaderName
            && m.HasProperty(IdHoleEnabled) && m.GetFloat(IdHoleEnabled) > 0.5f
            && m.HasProperty(IdCull) && m.HasProperty(IdHitPoints)
            && (!m.HasProperty(IdUseLivery) || m.GetFloat(IdUseLivery) > 0.5f)
            && (m.name == null || !m.name.StartsWith("IL76_Decal", StringComparison.Ordinal));

        internal static void Bind(Aircraft a)
        {
            EnsureInitialized();
            if (a == null || !IL76Plugin.On(Switch) || !bound.Add(a.GetInstanceID())) return;
            if (!a.networked) return; // keep preview / hangar renders as built

            var renderers = new HashSet<Renderer>(a.GetComponentsInChildren<Renderer>(true));
            var parts = a.partLookup;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (p == null) continue;
                    foreach (var r in p.GetComponentsInChildren<Renderer>(true))
                        if (r != null) renderers.Add(r);
                }
            }

            var poll = new List<Renderer>();
            int slots = 0;
            foreach (var r in renderers)
            {
                if (r == null) continue;
                var sm = r.sharedMaterials;
                bool any = false;
                for (int i = 0; i < sm.Length; i++)
                {
                    if (IsPerforatingSkin(sm[i])) { any = true; slots++; }
                }
                if (any) poll.Add(r);
            }

            if (poll.Count == 0) return;
            var cull = a.gameObject.GetComponent<IL76SkinCull>() ?? a.gameObject.AddComponent<IL76SkinCull>();
            cull.Init(a, poll);
            IL76Log.Info("SkinBind (D75) active on Il-76 #" + a.GetInstanceID() + ": " + poll.Count + " skin renderers / " + slots +
                " perforating slots polled every " + CullPollInterval.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " s (aircraft-wide cull).");
        }
    }

    public sealed class IL76SkinCull : MonoBehaviour
    {
        static readonly int IdHitPoints = Shader.PropertyToID("_HitPoints");
        static readonly int IdCull = Shader.PropertyToID("_Cull");
        const string CloneTag = " (IL76Cull)";

        Aircraft aircraft;
        readonly List<Renderer> renderers = new List<Renderer>();
        readonly List<Material> scratch = new List<Material>();
        readonly Dictionary<Material, Material> sharedClones = new Dictionary<Material, Material>();
        readonly HashSet<Material> ownClones = new HashSet<Material>();
        float nextPoll;
        bool lastDamaged;
        bool initializedCull;
        int writes;

        public int Writes => writes;

        internal void Init(Aircraft a, List<Renderer> list)
        {
            aircraft = a;
            renderers.Clear();
            renderers.AddRange(list);
            nextPoll = 0f;
            initializedCull = false;
            lastDamaged = false;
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
                    if (p.hitPoints < IL76SkinBind.InnerFaceMinHP || p.IsDetached()) return true;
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
                    if (IL76SkinBind.IsPerforatingSkin(m) && m.GetFloat(IdHitPoints) < IL76SkinBind.InnerFaceMinHP)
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

        void ApplyAll(bool damaged)
        {
            float want = damaged ? IL76SkinBind.CullOff : IL76SkinBind.CullBack;
            for (int i = 0; i < renderers.Count; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                scratch.Clear();
                r.GetSharedMaterials(scratch);
                bool swapped = false;
                for (int j = 0; j < scratch.Count; j++)
                {
                    var m = scratch[j];
                    if (!IL76SkinBind.IsPerforatingSkin(m)) continue;
                    if (!IsAlreadyInstanced(m))
                    {
                        if (!sharedClones.TryGetValue(m, out var clone) || clone == null)
                        {
                            clone = new Material(m) { name = m.name + CloneTag };
                            sharedClones[m] = clone;
                            ownClones.Add(clone);
                        }
                        scratch[j] = clone;
                        m = clone;
                        swapped = true;
                    }
                    if (m.GetFloat(IdCull) != want)
                    {
                        m.SetFloat(IdCull, want);
                        writes++;
                    }
                }
                if (swapped) r.sharedMaterials = scratch.ToArray();
                scratch.Clear();
            }
        }

        void LateUpdate()
        {
            if (aircraft == null) return;
            float now = Time.unscaledTime;
            if (initializedCull && now < nextPoll) return;
            nextPoll = now + IL76SkinBind.CullPollInterval;

            bool damaged = IsAnyPartDamagedOrDetached();
            if (!initializedCull || damaged != lastDamaged)
            {
                initializedCull = true;
                lastDamaged = damaged;
                ApplyAll(damaged);
            }
            else if (damaged)
            {
                // Native UnitPart.TakeDamage replaces sharedMaterial with a fresh Material instance on first hit;
                // ensure any newly instanced damaged material keeps _Cull = 0.
                ApplyAll(true);
            }
        }

        void OnDestroy()
        {
            foreach (var clone in ownClones)
                if (clone != null) Destroy(clone);
            ownClones.Clear();
            sharedClones.Clear();
        }
    }
}
