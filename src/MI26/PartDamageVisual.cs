using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mi26
{
    public sealed class PartDamageVisual : MonoBehaviour
    {
        UnitPart owner;
        UnitPart linkedCabin;
        readonly List<(Renderer renderer, Material[] states)> surfaces = new List<(Renderer, Material[])>();
        readonly List<Renderer> glassRenderers = new List<Renderer>();

        Material[] glassStates;
        float previousHealth = float.NaN;
        bool previousDetached;
        int previousStage = -1;
        int previousGlassStage = -1;

        internal void Bind(UnitPart part, Material[] paint, Material[] palette, Material[] glass, UnitPart cabinPart = null)
        {
            owner = part;
            linkedCabin = (part && part.name == "canopyframe") ? cabinPart : null;
            glassStates = glass;

            foreach (var renderer in part.GetComponentsInChildren<MeshRenderer>(true))
            {
                // Adjacent native parts can still be nested in the simple-physics hierarchy.
                var nearest = renderer.GetComponentInParent<UnitPart>(true);
                if (!nearest || nearest.transform != part.transform) continue;
                string name = renderer.name;

                if (name.Contains("_" + Model.GlassMaterial + "_") && glass != null && glass.Length >= 3)
                {
                    glassRenderers.Add(renderer);
                }
                else
                {
                    Material[] states = name.Contains("_Paint_") ? paint : name.Contains("_Palette_") ? palette : null;
                    if (states != null) surfaces.Add((renderer, states));
                }

                // Mi-26: doors, ramp and clamshells never show as open holes (art.damageStages.doorsNeverOpenHoles);
                // the Ka-52 cowl-cover and gull-door hinges are retired.
            }

            if (surfaces.Count == 0 && glassRenderers.Count == 0) return;
            owner.onApplyDamage += Damaged;
            owner.OnDetach += Detached;
            owner.onJointBroken += Loosened;
            if (linkedCabin) linkedCabin.onApplyDamage += LinkedCabinDamaged;
            Refresh();
        }

        void OnDestroy()
        {
            if (owner)
            {
                owner.onApplyDamage -= Damaged;
                owner.OnDetach -= Detached;
                owner.onJointBroken -= Loosened;
            }
            if (linkedCabin) linkedCabin.onApplyDamage -= LinkedCabinDamaged;
        }

        void Damaged(UnitPart.OnApplyDamage hit) => UpdateVisuals(hit.hitPoints, hit.detached || owner.IsDetached());
        void Detached(UnitPart part) => UpdateVisuals(part ? part.hitPoints : 0f, true);
        // 0.35 counts a torn-off part as lost only after half a metre AND ten degrees of turn against its parent (AeroPart.CheckAttachment;
        // 0.34: the distance alone), and a panel without lift falls level: give it a slow tumble.
        bool tumbling;
        void Loosened(UnitPart part)
        {
            if (!tumbling && isActiveAndEnabled && part is AeroPart ap) StartCoroutine(Tumble(ap));
        }

        System.Collections.IEnumerator Tumble(AeroPart part)
        {
            tumbling = true;
            bool held = true;
            // the joints of one part give way a few steps apart, and a broken one exists for the rest of its step
            for (float end = Time.fixedTime + 2f; held && Time.fixedTime < end;)
            {
                yield return new WaitForFixedUpdate();
                if (!part || !part.rb || part.IsDetached()) break;
                held = false;
                foreach (var joint in part.Joints ?? Array.Empty<PartJoint>()) if (joint != null && joint.joint) held = true;
            }
            tumbling = false;
            if (held || !part || !part.rb || part.IsDetached() || !part.parentUnit || part.rb == part.parentUnit.rb || part.rb.isKinematic) yield break;
            float side = part.parentUnit.transform.InverseTransformPoint(part.transform.position).x < 0f ? -1f : 1f;
            part.rb.angularVelocity += part.transform.TransformDirection(new Vector3(1f, side * .45f, side * .3f)) * (part.rb.mass < 150f ? 1.7f : .5f);
        }

        void LinkedCabinDamaged(UnitPart.OnApplyDamage hit) => Refresh();

        internal void Refresh()
        {
            if (owner && (surfaces.Count != 0 || glassRenderers.Count != 0))
                UpdateVisuals(owner.hitPoints, owner.IsDetached());
        }

        internal void OnRepaired()
        {
            previousStage = -1;
            previousGlassStage = -1;
            previousHealth = float.NaN;
            previousDetached = false;
            Refresh();
        }

        internal void SetPaint(Material[] nextPaint)
        {
            if (nextPaint == null || nextPaint.Length < 4) return;
            for (int i = 0; i < surfaces.Count; i++)
                if (surfaces[i].renderer && surfaces[i].renderer.name.Contains("_Paint_"))
                    surfaces[i] = (surfaces[i].renderer, nextPaint);
            previousStage = -1;
            previousHealth = float.NaN;
            Refresh();
        }

        void UpdateVisuals(float hp, bool detached)
        {
            float glassHp = hp;
            if (linkedCabin)
            {
                if (linkedCabin.IsDetached()) glassHp = Mathf.Min(glassHp, 0f);
                else if (linkedCabin.hitPoints < 60f) glassHp = Mathf.Min(glassHp, linkedCabin.hitPoints + 15f);
            }

            if (hp == previousHealth && detached == previousDetached && glassRenderers.Count == 0) return;
            previousHealth = hp;
            previousDetached = detached;

            // 4-stage progressive airframe damage: 0=Intact, 1=Scuffed, 2=Bullet-Riddled/Scorched, 3=Charred/Critical
            var st = Mi26Constants.Art.DamageStages.Hp;
            int stage = (detached || hp <= st[2]) ? 3 : hp <= st[1] ? 2 : hp <= st[0] ? 1 : 0;
            if (stage != previousStage)
            {
                foreach (var surface in surfaces)
                {
                    if (!surface.renderer) continue;
                    int idx = Mathf.Clamp(stage, 0, surface.states.Length - 1);
                    surface.renderer.sharedMaterial = surface.states[idx];
                }
                previousStage = stage;
            }

            // 3-stage armored canopy glass cracking (visible from BOTH pilot-eye cockpit and exterior!)
            if (glassRenderers.Count > 0 && glassStates != null && glassStates.Length >= 3)
            {
                var gs = Mi26Constants.Art.DamageStages.GlassHp;
                int gStage = (detached || glassHp <= gs[1]) ? 2 : glassHp <= gs[0] ? 1 : 0;
                if (gStage != previousGlassStage)
                {
                    var gMat = glassStates[gStage];
                    foreach (var gr in glassRenderers)
                        if (gr) gr.sharedMaterial = gMat;
                    previousGlassStage = gStage;
                }
            }

        }
    }

    public sealed class DamageVisualSync : MonoBehaviour
    {
        public Material[] paintGrey, paintCamo, paint, palette, glass;
        readonly Dictionary<UnitPart, PartDamageVisual> visuals = new Dictionary<UnitPart, PartDamageVisual>();
        Aircraft aircraft;
        UnitPart cabinPart;
        float nextRefresh, nextBind;

        void Start()
        {
            aircraft = GetComponent<Aircraft>();
            if (aircraft)
            {
                cabinPart = aircraft.cockpit;
                ApplyLivery(aircraft.NetworkLiveryKey.Index);
            }
        }

        bool spawnLogged;

        // RULINGS-F5 F5-8: the paint/finish path (art.paint.runtime: <= 50 ms per finish set at spawn and livery switch) is
        // timed per call: hook "paint" on the first call on this instance (spawn), "liverySwitch" afterwards (MI26_SPAWNCOST, budgetMs 50).
        internal void ApplyLivery(int index)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            ApplyLiveryInner(index);
            if (aircraft || (aircraft = GetComponent<Aircraft>()))
            {
                string hook = spawnLogged ? "liverySwitch" : "paint";
                spawnLogged = true;
                SpawnCost.Log(hook, sw, aircraft, paintBudget: true);
            }
        }

        void ApplyLiveryInner(int index)
        {
            var chosen = (index == 1 && paintCamo != null && paintCamo.Length >= 4) ? paintCamo : paintGrey;
            if (chosen == null || chosen.Length < 4) return;
            paint = chosen;
            foreach (var renderer in GetComponentsInChildren<MeshRenderer>(true))
                if (renderer && renderer.name.Contains("_Paint_"))
                    renderer.sharedMaterial = paint[0];
            foreach (var visual in visuals.Values)
                if (visual) visual.SetPaint(paint);
        }

        void LateUpdate()
        {
            float now = Time.unscaledTime;
            if (now < nextRefresh || !aircraft) return;
            nextRefresh = now + .15f;
            if (now >= nextBind)
            {
                nextBind = now + 1f;
                // Complex physics moves native UnitParts outside the aircraft hierarchy.
                // Bind every active UnitPart so each panel tracks its own health independently.
                var parts = aircraft.GetAllParts();
                if (parts != null)
                {
                    if (!cabinPart) cabinPart = aircraft.cockpit;
                    foreach (var part in parts)
                        if (part && !visuals.ContainsKey(part))
                        {
                            var visual = part.GetComponent<PartDamageVisual>() ?? part.gameObject.AddComponent<PartDamageVisual>();
                            visual.Bind(part, paint, palette, glass, cabinPart);
                            visuals.Add(part, visual);
                        }
                }
            }
            foreach (var visual in visuals.Values) if (visual) visual.Refresh();
        }
    }
}
