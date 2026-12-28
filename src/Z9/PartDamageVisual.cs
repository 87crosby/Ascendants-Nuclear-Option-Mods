using System;
using System.Collections.Generic;
using UnityEngine;

namespace Z9
{
    public sealed class PartDamageVisual : MonoBehaviour
    {
        UnitPart owner;
        UnitPart linkedCabin;
        readonly List<(Renderer renderer, Material[] states)> surfaces = new List<(Renderer, Material[])>();
        readonly List<Renderer> glassRenderers = new List<Renderer>();
        readonly List<Renderer> covers = new List<Renderer>();
        readonly List<Renderer> doorLRenderers = new List<Renderer>();
        readonly List<Renderer> doorRRenderers = new List<Renderer>();

        Material[] glassStates;
        Transform cowlHinge, doorHingeL, doorHingeR;
        Vector3 cowlRestPos, doorLRest, doorRRest;
        Quaternion cowlRestRot;
        float cowlSide;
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

                if (name.Contains("_Z9_Ext_Glass_") && glass != null && glass.Length >= 3)
                {
                    glassRenderers.Add(renderer);
                }
                else
                {
                    Material[] states = name.Contains("_Paint_") ? paint : name.Contains("_Palette_") ? palette : null;
                    if (states != null) surfaces.Add((renderer, states));
                }

                if (name.Contains("_CowlCover_"))
                {
                    covers.Add(renderer);
                    if (!cowlHinge && renderer.transform.parent && renderer.transform.parent.name == "Z9_CowlHinge")
                    {
                        cowlHinge = renderer.transform.parent;
                        cowlRestRot = cowlHinge.localRotation;
                        cowlRestPos = cowlHinge.localPosition;
                        cowlSide = name.StartsWith("EngineL_", StringComparison.Ordinal) ? -1f : 1f;
                    }
                }
                else if (name.Contains("_DoorL_"))
                {
                    doorLRenderers.Add(renderer);
                    if (!doorHingeL && renderer.transform.parent && renderer.transform.parent.name == "Z9_DoorHingeL")
                    {
                        doorHingeL = renderer.transform.parent;
                        doorLRest = doorHingeL.localPosition;
                    }
                }
                else if (name.Contains("_DoorR_"))
                {
                    doorRRenderers.Add(renderer);
                    if (!doorHingeR && renderer.transform.parent && renderer.transform.parent.name == "Z9_DoorHingeR")
                    {
                        doorHingeR = renderer.transform.parent;
                        doorRRest = doorHingeR.localPosition;
                    }
                }
            }

            if (surfaces.Count == 0 && glassRenderers.Count == 0) return;
            owner.onApplyDamage += Damaged;
            owner.OnDetach += Detached;
            if (linkedCabin) linkedCabin.onApplyDamage += LinkedCabinDamaged;
            Refresh();
        }

        void OnDestroy()
        {
            if (owner)
            {
                owner.onApplyDamage -= Damaged;
                owner.OnDetach -= Detached;
            }
            if (linkedCabin) linkedCabin.onApplyDamage -= LinkedCabinDamaged;
        }

        void Damaged(UnitPart.OnApplyDamage hit) => UpdateVisuals(hit.hitPoints, hit.detached || owner.IsDetached());
        void Detached(UnitPart part) => UpdateVisuals(part ? part.hitPoints : 0f, true);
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
            foreach (var c in covers) if (c) c.forceRenderingOff = false;
            foreach (var d in doorLRenderers) if (d) d.forceRenderingOff = false;
            foreach (var d in doorRRenderers) if (d) d.forceRenderingOff = false;
            if (cowlHinge)
            {
                cowlHinge.localRotation = cowlRestRot;
                cowlHinge.localPosition = cowlRestPos;
            }
            if (doorHingeL) { doorHingeL.localPosition = doorLRest; doorHingeL.localRotation = Quaternion.identity; }
            if (doorHingeR) { doorHingeR.localPosition = doorRRest; doorHingeR.localRotation = Quaternion.identity; }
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
            int stage = (detached || hp <= 25f) ? 3 : hp <= 55f ? 2 : hp <= 85f ? 1 : 0;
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

            // 3-stage glazing damage, visible from inside and outside
            if (glassRenderers.Count > 0 && glassStates != null && glassStates.Length >= 3)
            {
                int gStage = (detached || glassHp <= 45f) ? 2 : glassHp <= 80f ? 1 : 0;
                if (gStage != previousGlassStage)
                {
                    var gMat = glassStates[gStage];
                    foreach (var gr in glassRenderers)
                        if (gr) gr.sharedMaterial = gMat;
                    previousGlassStage = gStage;
                }
            }

            // Engine nacelle outboard service cover: hinges ajar (<85 HP) -> blows off (<=48 HP) exposing the internal core.
            if (covers.Count > 0)
            {
                bool coverGone = detached || hp <= 48f;
                foreach (var cover in covers) if (cover) cover.forceRenderingOff = coverGone;
                if (cowlHinge && !coverGone)
                {
                    float looseness = Mathf.Clamp01((85f - hp) / 37f);
                    cowlHinge.localRotation = cowlRestRot * Quaternion.AngleAxis(cowlSide * 22f * looseness, Vector3.forward);
                    cowlHinge.localPosition = cowlRestPos + cowlRestRot * Vector3.right * (cowlSide * .038f * looseness);
                }
            }

            // A hit cabin door loses its latch, swings ajar on its front hinges and sags as those give way.
            Swing(doorLRenderers, doorHingeL, doorLRest, -1f, hp, detached);
            Swing(doorRRenderers, doorHingeR, doorRRest, 1f, hp, detached);
        }

        static void Swing(List<Renderer> door, Transform hinge, Vector3 rest, float side, float hp, bool detached)
        {
            if (door.Count == 0) return;
            // The leaf stays on its part and falls with it once the joint breaks. Hiding it made the door vanish.
            if (!hinge || detached) return;
            float open = Mathf.Clamp01((80f - hp) / 45f), sag = Mathf.Clamp01((40f - hp) / 40f);
            hinge.localPosition = rest + new Vector3(side * .012f * Mathf.Clamp01(open * 6f), -.02f * sag, 0f);
            hinge.localRotation = Quaternion.Euler(-2.0f * sag, -side * 14f * open, 0f);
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

        internal void ApplyLivery(int index)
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
                            if (part.name.StartsWith("tail_") || part.name.StartsWith("weaponbay_") || part.name.StartsWith("engine_"))
                                (part.GetComponent<Breakup>() ?? part.gameObject.AddComponent<Breakup>()).Bind(part);
                            visuals.Add(part, visual);
                        }
                }
            }
            foreach (var visual in visuals.Values) if (visual) visual.Refresh();
        }
    }
}
