using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Z19
{
    /// <summary>
    /// Damage look of one part. The outside skin on the native shader is driven by the game (UnitPart.ApplyDamage writes _HitPoints);
    /// here it only gets the clean shared material back after a repair and a worn edge beside a lost section. Hardware, glass,
    /// cowls and doors follow the health of the part.
    /// </summary>
    public sealed class PartDamageVisual : MonoBehaviour
    {
        internal const float Intact = 99.99f, TornHealth = 78f;     // skin next to a tear never looks better than this
        internal const float CowlAjar = 85f, CowlGone = 48f, RearDoorAjar = 75f, RearDoorGone = 32f, FrontDoorAjar = 70f, FrontDoorGone = 15f;
        static readonly int HitPoints = Shader.PropertyToID("_HitPoints");

        /// <summary>A hinged group: cowl or door. It opens with falling health, then leaves the aircraft.</summary>
        sealed class Panel
        {
            internal Transform hinge;
            internal Renderer[] renderers;
            internal Vector3 place;
            internal Quaternion rest;
            internal float side, ajar, gone, swing, slip;
            internal bool lost;
        }

        UnitPart owner;
        UnitPart[] cabins = Array.Empty<UnitPart>();        // the canopy also shows hits on both cockpits
        UnitPart[] carried = Array.Empty<UnitPart>();       // sections whose first joint holds them on this part
        DamageVisualSync set;
        Material[] shared = Array.Empty<Material>();        // stays valid when the aircraft object goes first
        Renderer[] skin = Array.Empty<Renderer>();
        readonly List<(Renderer renderer, Material[] states)> surfaces = new List<(Renderer, Material[])>();
        readonly List<Renderer> glassRenderers = new List<Renderer>();
        readonly List<Panel> panels = new List<Panel>();
        float previousHealth = float.NaN, shownSkin = 100f;
        bool previousDetached, previousTorn, settled;
        int previousStage = -1, previousGlassStage = -1;

        /// <summary>Health the outside skin shows now (100 = clean shared material). For tests.</summary>
        public float ShownHitPoints => shownSkin;

        internal static int Stage(float hp, bool broken) => hp <= 25f ? 3 : hp <= 55f ? 2 : hp <= 85f || broken ? 1 : 0;
        internal static int GlassStage(float hp, bool detached) => detached || hp <= 45f ? 2 : hp <= 80f ? 1 : 0;
        internal static float CabinHealth(float hp, bool detached) => detached ? 0f : hp < 60f ? hp + 15f : 100f;
        internal static float SkinHealth(float hp, bool torn) => torn ? Mathf.Min(hp, TornHealth) : hp;

        internal void Bind(UnitPart part, DamageVisualSync visuals, IEnumerable<UnitPart> all, UnitPart cabin)
        {
            owner = part;
            set = visuals; shared = visuals.skins;
            if (part.name == "canopyframe") cabins = all.Where(p => p && (p == cabin || p.name == "cockpit_F")).ToArray();
            carried = all.Where(p => p && p != part && p is AeroPart a && a.Joints != null && a.Joints.Length > 0 && a.Joints[0].connectedPart == part).ToArray();
            // A part without paint lists its own hidden stock renderer (UnitPart.Awake). Its material belongs to the game: never touch it.
            if (set.Native) skin = Fields.Get<DamageMaterial>(part, "damageMaterial")?.renderers.Where(r => r && r.name.Contains("_Paint_")).ToArray() ?? skin;
            var hinged = new Dictionary<Transform, List<Renderer>>();
            foreach (var renderer in part.GetComponentsInChildren<MeshRenderer>(true))
            {
                // Adjacent native parts can still be nested in the simple-physics hierarchy.
                if (renderer.GetComponentInParent<UnitPart>(true) != part) continue;
                string name = renderer.name;
                if (name.Contains("_Z19_Ext_Glass_")) glassRenderers.Add(renderer);
                else if (name.Contains("_Paint_")) { if (!set.Native) surfaces.Add((renderer, set.LitStages)); }
                else if (name.Contains("_Palette_")) surfaces.Add((renderer, set.palette));
                var hinge = renderer.transform.parent;
                if (!hinge || !hinge.name.StartsWith("Z19_Hinge_", StringComparison.Ordinal)) continue;
                if (!hinged.TryGetValue(hinge, out var list)) hinged[hinge] = list = new List<Renderer>();
                list.Add(renderer);
            }
            foreach (var pair in hinged)
            {
                bool cowl = pair.Key.name.Contains("Cowl"), front = pair.Key.name.EndsWith("DoorL", StringComparison.Ordinal);
                panels.Add(new Panel
                {
                    hinge = pair.Key, renderers = pair.Value.ToArray(), place = pair.Key.localPosition, rest = pair.Key.localRotation,
                    // Both cockpit doors are on the starboard side.
                    side = cowl && pair.Key.name.EndsWith("L", StringComparison.Ordinal) ? -1f : 1f,
                    ajar = cowl ? CowlAjar : front ? FrontDoorAjar : RearDoorAjar, gone = cowl ? CowlGone : front ? FrontDoorGone : RearDoorGone,
                    swing = cowl ? 22f : front ? 20f : 18f, slip = cowl ? .038f : 0f
                });
            }
            owner.onApplyDamage += Damaged;
            owner.OnDetach += Changed;
            foreach (var c in cabins) c.onApplyDamage += CabinDamaged;
            Repaint();          // also covers a livery chosen before this part was found
            settled = true;
        }

        void OnDestroy()
        {
            if (owner)
            {
                owner.onApplyDamage -= Damaged;
                owner.OnDetach -= Changed;
            }
            foreach (var c in cabins) if (c) c.onApplyDamage -= CabinDamaged;
            // ApplyDamage gave each renderer a private copy. The game only collects those a native livery touched.
            foreach (var r in skin)
                if (r && r.sharedMaterial && Array.IndexOf(shared, r.sharedMaterial) < 0) Destroy(r.sharedMaterial);
        }

        void Damaged(UnitPart.OnApplyDamage hit) => Refresh();
        void CabinDamaged(UnitPart.OnApplyDamage hit) => Refresh();
        void Changed(UnitPart part) => Refresh();

        internal void OnRepaired()
        {
            previousStage = previousGlassStage = -1;
            previousHealth = float.NaN;
            foreach (var p in panels) p.lost = false;
            Refresh();
        }

        /// <summary>The livery changed: exchange the paint of clean and damaged skin alike.</summary>
        internal void Repaint()
        {
            foreach (var r in skin)
            {
                if (!r) continue;
                var own = r.sharedMaterial;
                if (set.IsShared(own)) { r.sharedMaterial = set.CleanSkin; continue; }
                own.SetTexture("_Basecolor", set.CleanSkin.GetTexture("_Basecolor"));
                own.SetTexture("_Livery", set.CleanSkin.GetTexture("_Livery"));
            }
            for (int i = 0; i < surfaces.Count; i++)
                if (surfaces[i].renderer && surfaces[i].renderer.name.Contains("_Paint_")) surfaces[i] = (surfaces[i].renderer, set.LitStages);
            previousStage = -1;
            previousHealth = float.NaN;
            Refresh();
        }

        internal void Refresh()
        {
            if (!owner) return;
            float hp = owner.hitPoints;
            bool detached = owner.IsDetached(), torn = detached;
            foreach (var p in carried) torn |= p && p.IsDetached();
            ShowGlass(hp, detached);
            if (hp == previousHealth && detached == previousDetached && torn == previousTorn) return;
            previousHealth = hp; previousDetached = detached; previousTorn = torn;
            ShowSkin(SkinHealth(hp, torn));
            int stage = Stage(hp, torn);
            if (stage != previousStage)
            {
                foreach (var s in surfaces)
                    if (s.renderer && s.states != null && s.states.Length > 0) s.renderer.sharedMaterial = s.states[Mathf.Min(stage, s.states.Length - 1)];
                previousStage = stage;
            }
            foreach (var p in panels) Show(p, hp, detached);
        }

        void ShowSkin(float hp)
        {
            bool clean = hp >= Intact;
            foreach (var r in skin)
            {
                if (!r) continue;
                var own = r.sharedMaterial;
                bool shared = set.IsShared(own);
                if (clean)
                {
                    // Repair does not write _HitPoints.
                    if (shared) continue;
                    r.sharedMaterial = set.CleanSkin;
                    Destroy(own);
                }
                else if (shared) r.material.SetFloat(HitPoints, hp);
                else if (own.GetFloat(HitPoints) != hp) own.SetFloat(HitPoints, hp);
            }
            shownSkin = clean ? 100f : hp;
        }

        void ShowGlass(float hp, bool detached)
        {
            if (glassRenderers.Count == 0 || set.glass == null || set.glass.Length < 3) return;
            // All panes share one stage, so the worse of the two cockpits counts.
            foreach (var c in cabins) if (c) hp = Mathf.Min(hp, CabinHealth(c.hitPoints, c.IsDetached()));
            int stage = GlassStage(hp, detached);
            if (stage == previousGlassStage) return;
            foreach (var r in glassRenderers) if (r) r.sharedMaterial = set.glass[stage];
            previousGlassStage = stage;
        }

        void Show(Panel p, float hp, bool detached)
        {
            bool gone = hp <= p.gone;
            if (gone && !p.lost && settled && p.hinge) LoosePanel.Release(p.hinge, p.renderers, owner, p.side, set);
            p.lost = gone;
            foreach (var r in p.renderers) if (r) r.forceRenderingOff = gone;
            if (!p.hinge || gone) return;
            float open = Mathf.Clamp01((p.ajar - hp) / (p.ajar - p.gone));
            if (detached) open = Mathf.Max(open, .35f);
            // The hinge line runs along the top edge, so the free lower edge swings outboard and up.
            p.hinge.localRotation = p.rest * Quaternion.AngleAxis(p.side * p.swing * open, Vector3.forward);
            p.hinge.localPosition = p.place + p.rest * Vector3.right * (p.side * p.slip * open);
        }
    }

    /// <summary>A cowl or door that has torn off: the same meshes on a small free body for a few seconds. It touches nothing.</summary>
    public sealed class LoosePanel : MonoBehaviour
    {
        const float Life = 9f;
        internal static void Release(Transform hinge, Renderer[] pieces, UnitPart from, float side, DamageVisualSync set)
        {
            if (!from.rb || !from.parentUnit || from.parentUnit.displayDetail < 1f || Time.timeScale <= 0f) return;
            var body = new GameObject("Z19_LoosePanel");
            body.transform.SetPositionAndRotation(hinge.position, hinge.rotation);
            var bounds = new Bounds();
            foreach (var piece in pieces)
            {
                // The nearest level only. A few seconds later the panel is far away and gone.
                if (!piece || !piece.name.EndsWith("_0", StringComparison.Ordinal) || !piece.TryGetComponent<MeshFilter>(out var filter)) continue;
                var copy = new GameObject(piece.name) { layer = piece.gameObject.layer };
                copy.transform.SetPositionAndRotation(piece.transform.position, piece.transform.rotation);
                copy.transform.SetParent(body.transform, true);
                copy.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var look = piece.sharedMaterial;
                if (!set.IsShared(look) && set.Native && piece.name.Contains("_Paint_"))
                {
                    // The damaged skin of the part belongs to the part and goes with its repair. The panel takes its own copy.
                    look = new Material(look);
                    Destroy(look, Life + .1f);
                }
                copy.AddComponent<MeshRenderer>().sharedMaterial = look;
                if (bounds.size == Vector3.zero) bounds = piece.bounds; else bounds.Encapsulate(piece.bounds);
            }
            if (body.transform.childCount == 0) { Destroy(body); return; }
            var rb = body.AddComponent<Rigidbody>();
            rb.mass = 9f; rb.linearDamping = .55f; rb.angularDamping = .4f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.centerOfMass = body.transform.InverseTransformPoint(bounds.center);
            var frame = from.transform;
            rb.linearVelocity = from.rb.GetPointVelocity(hinge.position) + frame.right * (side * 3.2f) + frame.up * 1.4f;
            rb.angularVelocity = frame.TransformDirection(new Vector3(2.1f, side * 1.3f, side * 5.2f));
            Destroy(body, Life);
        }
    }

    /// <summary>Owns the finishes of one aircraft and gives every part its PartDamageVisual. Unity remaps the flat arrays on each clone.</summary>
    public sealed class DamageVisualSync : MonoBehaviour
    {
        public Material[] skins, stages, palette, glass;    // skins = clean paint per livery. stages = Lit fallback, four per livery, else empty
        public int livery;
        readonly Dictionary<UnitPart, PartDamageVisual> visuals = new Dictionary<UnitPart, PartDamageVisual>();
        Material[] litStages;
        Aircraft aircraft;
        float nextRefresh, nextBind;

        internal bool Native => stages == null || stages.Length == 0;
        internal Material CleanSkin => skins[livery];
        internal Material[] LitStages => litStages ??= Native ? Array.Empty<Material>() : stages.Skip(livery * 4).Take(4).ToArray();
        internal bool IsShared(Material m) => !m || Array.IndexOf(skins, m) >= 0;

        void Start()
        {
            aircraft = GetComponent<Aircraft>();
            if (aircraft) ApplyLivery(aircraft.NetworkLiveryKey.Index);
        }

        /// <summary>0 = PLA Woodland (default), 1 = PLA Dark Green. Anything else, such as a Workshop key, shows the default.</summary>
        internal void ApplyLivery(int index)
        {
            if (skins == null || skins.Length == 0) return;
            livery = index > 0 && index < skins.Length ? index : 0;
            litStages = null;
            if (visuals.Count == 0)
                foreach (var renderer in GetComponentsInChildren<MeshRenderer>(true))
                    if (renderer.name.Contains("_Paint_")) renderer.sharedMaterial = CleanSkin;
            foreach (var visual in visuals.Values) if (visual) visual.Repaint();
        }

        void BindParts()
        {
            // Complex physics moves the parts out of the aircraft hierarchy. The part list of the game stays complete.
            var parts = aircraft.GetAllParts();
            if (parts == null) return;
            foreach (var part in parts)
            {
                if (!part || visuals.ContainsKey(part)) continue;
                var visual = part.GetComponent<PartDamageVisual>() ?? part.gameObject.AddComponent<PartDamageVisual>();
                visual.Bind(part, this, parts, aircraft.cockpit);
                visuals.Add(part, visual);
            }
        }

        void LateUpdate()
        {
            float now = Time.unscaledTime;
            if (now < nextRefresh || !aircraft) return;
            nextRefresh = now + .15f;
            if (now >= nextBind) { nextBind = now + 1f; BindParts(); }
            foreach (var visual in visuals.Values) if (visual) visual.Refresh();
        }
    }
}
