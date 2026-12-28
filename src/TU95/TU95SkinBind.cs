// TU95SkinBind (D75, 0.1.4): aircraft-wide dynamic double-sided cull for TU95/Airframe skins.
//
// The saved prefab builds TU95_Skin with _Cull 0 (double-sided, satisfying builder I-7 read-back).
// At runtime, once a Tu-95 spawns into a mission:
//   * While EVERY AeroPart is intact (hitPoints >= 99.999 and not detached), this aircraft's TU95_Skin instances
//     keep _Cull 2 (Back), avoiding double-sided overdraw on healthy bombers.
//   * The instant ANY part on this aircraft is damaged (hitPoints < 99.999) or detaches (IsDetached()),
//     every TU95_Skin material on this aircraft switches to _Cull 0 (Off) so looking through a torn skin breach
//     or into the open end of an intact neighbor part beside a detached section always meets the shadowed
//     olive-primer inner hull face rather than an invisible back-culled void.
//
// Shared material assets are cloned once per aircraft so intact bombers in the same mission never lose _Cull 2.
// Strictly gated on TU95Plugin.IsOwned(aircraft) && [Features] DynamicDamageCull.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class TU95Patch_SkinBindInit
    {
        static bool Prepare()
        {
            TU95SkinBind.EnsureInitialized();
            return true;
        }

        static void Postfix(Unit __instance)
        {
            try
            {
                if (!(__instance is Aircraft a) || !TU95Plugin.IsOwned(a)) return;
                TU95SkinBind.Bind(a);
            }
            catch (Exception e) { TU95Log.WarnOnce("skin:bind", "skin bind skipped (skin stays as built): " + e.Message); }
        }
    }

    public static class TU95SkinBind
    {
        public const string AirframeShaderName = "TU95/Airframe";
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

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = TU95Plugin.BindSwitch("Features", "DynamicDamageCull", true,
                "Tu-95 only (D75): keeps TU95_Skin back-face culled (_Cull 2) while 100 % intact and switches aircraft-wide to " +
                "double-sided (_Cull 0) as soon as any part takes damage or detaches so broken ends and holes always show solid primed interiors.");
        }

        /// <summary>True for a TU95/Airframe perforating exterior skin material (not TU95_Airframe_Structure and not TU95_Decal).</summary>
        public static bool IsPerforatingSkin(Material m) =>
            m != null && m.shader != null && m.shader.name == AirframeShaderName
            && m.HasProperty(IdHoleEnabled) && m.GetFloat(IdHoleEnabled) > 0.5f
            && m.HasProperty(IdCull) && m.HasProperty(IdHitPoints)
            && (!m.HasProperty(IdUseLivery) || m.GetFloat(IdUseLivery) > 0.5f)
            && (m.name == null || !m.name.StartsWith("TU95_Decal", StringComparison.Ordinal));

        internal static void Bind(Aircraft a)
        {
            EnsureInitialized();
            // Keep the binding on this aircraft. A static set of Unity instance
            // IDs survives despawns and can suppress a later aircraft's skin.
            if (a == null || !a.networked || !TU95Plugin.On(Switch)) return;
            if (a.gameObject.GetComponent<TU95SkinCull>() != null) return;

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
            var cull = a.gameObject.AddComponent<TU95SkinCull>();
            cull.Init(a, poll);
            TU95Log.Info("SkinBind (D75) active on Tu-95 #" + a.GetInstanceID() + ": " + poll.Count + " skin renderers / " + slots +
                " perforating slots polled every " + CullPollInterval.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " s (aircraft-wide cull).");
        }
    }

    public sealed class TU95SkinCull : MonoBehaviour
    {
        static readonly int IdHitPoints = Shader.PropertyToID("_HitPoints");
        static readonly int IdCull = Shader.PropertyToID("_Cull");
        const string CloneTag = " (TU95Cull)";

        Aircraft aircraft;
        readonly List<Renderer> renderers = new List<Renderer>();
        readonly List<Material> scratch = new List<Material>();
        readonly Dictionary<Material, Material> sharedClones = new Dictionary<Material, Material>();
        readonly HashSet<Material> ownClones = new HashSet<Material>();
        readonly Dictionary<Material, bool> skinSlots = new Dictionary<Material, bool>();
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

        bool IsSkin(Material m)
        {
            if (m == null) return false;
            // Unity material and shader names allocate strings. Classify once
            // per material, including replacements from damage or re-livery.
            if (skinSlots.TryGetValue(m, out bool skin)) return skin;
            return skinSlots[m] = TU95SkinBind.IsPerforatingSkin(m);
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
                    if (p.hitPoints < TU95SkinBind.InnerFaceMinHP || p.IsDetached()) return true;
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
                    if (IsSkin(m) && m.GetFloat(IdHitPoints) < TU95SkinBind.InnerFaceMinHP)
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
            float want = damaged ? TU95SkinBind.CullOff : TU95SkinBind.CullBack;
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
                    if (!IsSkin(m) || m.GetFloat(IdCull) == want) continue;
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
            nextPoll = now + TU95SkinBind.CullPollInterval;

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
            skinSlots.Clear();
        }
    }
}
