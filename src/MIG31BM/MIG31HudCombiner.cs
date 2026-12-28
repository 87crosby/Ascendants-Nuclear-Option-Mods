// MiG-only optical aperture presentation. Native HUD telemetry, positions,
// scales, UVs, active states and materials remain owned by the game.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace MIG31.Runtime
{
    internal sealed class OpticalApertureGraphic : MaskableGraphic
    {
        // Passive observers can inspect these fields without calling the helper.
        internal readonly Vector2[] LocalCorners = new Vector2[4];
        internal bool ApertureValid;
        internal int UpdatedFrame = -1;

        internal void SetAperture(Vector2[] corners, bool valid)
        {
            bool changed = ApertureValid != valid;
            for (int i = 0; i < 4; ++i)
            {
                Vector2 value = valid ? corners[i] : Vector2.zero;
                changed |= !LocalCorners[i].Equals(value);
                LocalCorners[i] = value;
            }
            ApertureValid = valid;
            UpdatedFrame = Time.frameCount;
            if (changed) SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper helper)
        {
            helper.Clear();
            if (!ApertureValid) return;
            UIVertex vertex = UIVertex.simpleVert;
            vertex.color = Color.white;
            for (int i = 0; i < 4; ++i)
            {
                vertex.position = LocalCorners[i];
                helper.AddVert(vertex);
            }
            helper.AddTriangle(0, 1, 2);
            helper.AddTriangle(2, 3, 0);
        }
    }

    internal sealed class HudCombiner : MonoBehaviour
    {
        static HudCombiner instance;
        static readonly FieldInfo CanvasField = AccessTools.Field(typeof(FlightHud), "canvas");
        static readonly FieldInfo AircraftField = AccessTools.Field(typeof(FlightHud), "aircraft");
        static readonly FieldInfo CockpitField = AccessTools.Field(typeof(FlightHud), "cockpitTransform");
        static readonly FieldInfo PitchField = AccessTools.Field(typeof(FlightHud), "pitchCompassCenter");
        static readonly int[] StencilProperties = {
            Shader.PropertyToID("_Stencil"), Shader.PropertyToID("_StencilComp"),
            Shader.PropertyToID("_StencilOp"), Shader.PropertyToID("_StencilReadMask"),
            Shader.PropertyToID("_StencilWriteMask"), Shader.PropertyToID("_ColorMask"),
            Shader.PropertyToID("_UseUIAlphaClip")
        };

        Plugin plugin;
        Binding binding;
        Aircraft failedAircraft;
        FlightHud failedHud;
        bool reported;
        internal bool Ready => binding != null;
        internal Aircraft BoundAircraft => binding == null ? null : binding.Aircraft;
        internal FlightHud BoundHud => binding == null ? null : binding.Hud;
        internal bool Faulted { get; private set; }
        internal int LastUpdateFrame { get; private set; } = -1;

        internal static void Enable(Plugin owner)
        {
            if (!owner) return;
            if (!instance) instance = owner.gameObject.AddComponent<HudCombiner>();
            instance.plugin = owner;
            instance.failedAircraft = null;
            instance.failedHud = null;
            instance.reported = false;
            instance.Faulted = false;
            instance.enabled = true;
        }

        internal static void Disable(Plugin owner)
        {
            if (!instance || instance.plugin != owner) return;
            instance.Restore();
            instance.enabled = false;
        }

        internal static void Dispose(Plugin owner)
        {
            if (!instance || instance.plugin != owner) return;
            HudCombiner old = instance;
            instance = null;
            old.Restore();
            old.enabled = false;
            Destroy(old);
        }

        internal static void BeforeCameraChange()
        {
            if (instance) instance.Restore();
        }

        internal static void BeforeHudDestroyed(FlightHud hud)
        {
            if (instance && instance.binding != null && instance.binding.Hud == hud)
                instance.Restore();
        }

        internal static void AfterCamera(CameraStateManager manager)
        {
            if (instance && instance.isActiveAndEnabled) instance.Tick(manager);
        }

        void Update()
        {
            // Camera LateUpdate cannot run after its owner is disabled/destroyed.
            // This independent lifetime check restores an existing attachment.
            if (binding != null && (!plugin || !plugin.isActiveAndEnabled ||
                !binding.Manager || !binding.Manager.isActiveAndEnabled ||
                !binding.Hud || !binding.Hud.isActiveAndEnabled ||
                !binding.Canvas || !binding.Canvas.isActiveAndEnabled)) Restore();
        }

        void OnEnable() { Canvas.preWillRenderCanvases += BeforeCanvasRender; }
        // Release the masks while the HUD Canvas can still accept its children.
        void OnApplicationQuit() { enabled = false; }
        void OnDisable() { Canvas.preWillRenderCanvases -= BeforeCanvasRender; Restore(); }
        void OnDestroy() { Canvas.preWillRenderCanvases -= BeforeCanvasRender; Restore(); if (instance == this) instance = null; }

        void BeforeCanvasRender()
        {
            // FloatingOrigin moves every scene root, including the overlay Canvas.
            // Its temporary shifted rect can reject the null-camera screen ray in
            // Camera LateUpdate. Refresh after that phase, before the native UI
            // registry handles willRenderCanvases and rebuilds the dirty graphics.
            // No forced Canvas update, native transform write or render request.
            if (binding != null && isActiveAndEnabled && plugin && plugin.isActiveAndEnabled)
                Tick(binding.Manager);
        }

        void Tick(CameraStateManager manager)
        {
            Aircraft aircraft = null;
            FlightHud hud = null;
            try
            {
                if (!plugin || !plugin.isActiveAndEnabled || !manager || !manager.isActiveAndEnabled ||
                    manager.currentState != manager.cockpitState || !manager.mainCamera ||
                    !manager.mainCamera.isActiveAndEnabled || !manager.cockpitCamRender ||
                    !manager.cockpitCamRender.isActiveAndEnabled)
                { Restore(); return; }
                aircraft = manager.followingUnit as Aircraft;
                if (!aircraft || aircraft.definition == null || aircraft.definition.jsonKey != "MIG31BM" ||
                    !GameManager.GetLocalAircraft(out var local) || local != aircraft ||
                    !aircraft.cockpit || !aircraft.cockpit.rb || !aircraft.cockpitViewPoint ||
                    !manager.cameraPivot || manager.cameraPivot.parent != aircraft.cockpitViewPoint)
                { Restore(); return; }
                hud = SceneSingleton<FlightHud>.i;
                if (!hud || !hud.isActiveAndEnabled) { Restore(); return; }
                if (failedAircraft == aircraft && failedHud == hud) { Restore(); return; }
                if (CanvasField == null || AircraftField == null || CockpitField == null || PitchField == null)
                    throw new InvalidOperationException("Native FlightHud field contract changed");
                Canvas canvas = CanvasField.GetValue(hud) as Canvas;
                if (!canvas || !canvas.isActiveAndEnabled ||
                    AircraftField.GetValue(hud) as Aircraft != aircraft ||
                    CockpitField.GetValue(hud) as Transform != aircraft.cockpit.transform ||
                    !hud.LegacyHUDVisible)   // 0.35: the 3D HUD is on (F8 switches) and these native elements are hidden
                { Restore(); return; }
                if (binding == null || binding.Manager != manager || binding.Aircraft != aircraft ||
                    binding.Hud != hud || binding.Canvas != canvas || binding.Camera != manager.mainCamera)
                {
                    Restore();
                    binding = new Binding(manager, aircraft, hud, canvas);
                    binding.Attach();
                }
                binding.Refresh();
                LastUpdateFrame = Time.frameCount;
            }
            catch (Exception error)
            {
                failedAircraft = aircraft;
                failedHud = hud;
                Faulted = true;
                Restore();
                if (!reported)
                {
                    reported = true;
                    Plugin.Log?.LogError("MiG-31 optical aperture restored native HUD after a presentation fault: " + error);
                }
            }
        }

        void Restore()
        {
            Binding old = binding;
            binding = null;
            if (old != null) old.Restore();
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(Vector2 value) => Finite(value.x) && Finite(value.y);
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        sealed class Binding
        {
            internal readonly CameraStateManager Manager;
            internal readonly Aircraft Aircraft;
            internal readonly FlightHud Hud;
            internal readonly Canvas Canvas;
            internal readonly Camera Camera;
            readonly RectTransform center;
            readonly MeshFilter pane;
            readonly Mesh paneMesh;
            readonly Renderer paneRenderer;
            readonly Vector3[] localCorners;
            readonly Vector2[] screenCorners = new Vector2[4];
            readonly RootMask[] masks = new RootMask[3];

            internal Binding(CameraStateManager manager, Aircraft aircraft, FlightHud hud, Canvas canvas)
            {
                Manager = manager; Aircraft = aircraft; Hud = hud; Canvas = canvas; Camera = manager.mainCamera;
                center = hud.GetHUDCenter() as RectTransform;
                GameObject pitch = PitchField.GetValue(hud) as GameObject;
                if (canvas.renderMode != RenderMode.ScreenSpaceOverlay || !center ||
                    !pitch || !hud.waterline || !hud.velocityVector ||
                    pitch.transform.parent != center || hud.waterline.transform.parent != center ||
                    hud.velocityVector.transform.parent != canvas.transform)
                    throw new InvalidOperationException("Surveyed three-root optical HUD hierarchy changed");
                masks[0] = new RootMask("MIG31_OpticalMask_Pitch", pitch.transform as RectTransform, canvas, 2);
                masks[1] = new RootMask("MIG31_OpticalMask_Waterline", hud.waterline.rectTransform, canvas, 1);
                masks[2] = new RootMask("MIG31_OpticalMask_Velocity", hud.velocityVector.rectTransform, canvas, 1);
                MeshFilter[] filters = aircraft.cockpit.GetComponentsInChildren<MeshFilter>(true);
                for (int i = 0; i < filters.Length; ++i)
                {
                    if (filters[i].name != "BM_F_HUD_Combiner") continue;
                    if (pane) throw new InvalidOperationException("More than one primary HUD combiner");
                    pane = filters[i];
                }
                if (!pane || pane.GetComponentInParent<UnitPart>() != aircraft.cockpit || !pane.sharedMesh)
                    throw new InvalidOperationException("Owned primary HUD combiner missing");
                paneMesh = pane.sharedMesh;
                paneRenderer = pane.GetComponent<Renderer>();
                if (!paneRenderer || paneMesh.triangles.Length != 6)
                    throw new InvalidOperationException("HUD combiner renderer/triangles changed");
                var unique = new List<Vector3>(4);
                Vector3[] vertices = paneMesh.vertices;
                for (int i = 0; i < vertices.Length; ++i)
                {
                    if (!Finite(vertices[i])) throw new InvalidOperationException("Nonfinite HUD combiner vertex");
                    if (!unique.Contains(vertices[i])) unique.Add(vertices[i]);
                }
                if (unique.Count != 4) throw new InvalidOperationException("Expected four actual HUD combiner corners");
                unique.Sort((a, b) => a.y.Equals(b.y) ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
                if (!(unique[0].x < unique[1].x && unique[2].x < unique[3].x && unique[1].y < unique[2].y))
                    throw new InvalidOperationException("HUD combiner corner orientation changed");
                localCorners = new[] { unique[0], unique[1], unique[3], unique[2] };
            }

            internal void Attach()
            {
                for (int i = 0; i < masks.Length; ++i) masks[i].Attach();
            }

            internal void Refresh()
            {
                if (!pane || pane.sharedMesh != paneMesh || !paneRenderer || !center ||
                    Hud.GetHUDCenter() != center || Canvas.renderMode != RenderMode.ScreenSpaceOverlay ||
                    pane.GetComponentInParent<UnitPart>() != Aircraft.cockpit)
                    throw new InvalidOperationException("Owned HUD presentation binding changed");
                bool valid = paneRenderer.enabled && pane.gameObject.activeInHierarchy;
                for (int i = 0; i < 4; ++i)
                {
                    Vector3 point = Camera.WorldToScreenPoint(pane.transform.TransformPoint(localCorners[i]));
                    valid &= Finite(point) && point.z > Camera.nearClipPlane;
                    screenCorners[i] = new Vector2(point.x, point.y);
                }
                // An inverted, degenerate or near-plane-crossing aperture is
                // empty. No native active state or global Canvas is changed.
                for (int i = 0; i < 4 && valid; ++i)
                    valid &= Cross(screenCorners[(i + 1) % 4] - screenCorners[i],
                        screenCorners[(i + 2) % 4] - screenCorners[(i + 1) % 4]) > 0f;
                for (int i = 0; i < masks.Length; ++i) masks[i].Refresh(screenCorners, valid);
            }

            internal void Restore()
            {
                // Separate wrappers occupy their original sibling slots, so
                // restoring one cannot reorder an excluded native HUD branch.
                for (int i = masks.Length - 1; i >= 0; --i) masks[i]?.Restore();
            }
        }

        sealed class RootMask
        {
            readonly string name;
            readonly RectTransform root;
            readonly RectTransform parent;
            readonly Canvas canvas;
            readonly MaskableGraphic[] graphics;
            readonly Material[] checkedMaterials;
            readonly Vector2[] local = new Vector2[4];
            RectTransform wrapper;
            OpticalApertureGraphic aperture;
            Mask mask;

            internal RootMask(string name, RectTransform root, Canvas canvas, int graphicCount)
            {
                this.name = name; this.root = root; this.canvas = canvas;
                parent = root ? root.parent as RectTransform : null;
                if (!root || !parent || parent.GetComponent<LayoutGroup>() || parent.GetComponent<ContentSizeFitter>() ||
                    root.GetComponentsInChildren<Canvas>(true).Length != 0)
                    throw new InvalidOperationException("Optical root requires its original undriven Canvas frame: " + name);
                Graphic[] found = root.GetComponentsInChildren<Graphic>(true);
                if (found.Length != graphicCount)
                    throw new InvalidOperationException("Surveyed optical graphic count changed: " + name);
                graphics = new MaskableGraphic[found.Length];
                checkedMaterials = new Material[found.Length];
                for (int i = 0; i < found.Length; ++i)
                {
                    graphics[i] = found[i] as MaskableGraphic;
                    CheckGraphic(i);
                }
                Transform stop = MaskUtilities.FindRootSortOverrideCanvas(root);
                if (MaskUtilities.GetStencilDepth(root, stop) >= 8)
                    throw new InvalidOperationException("No stencil depth available for optical aperture");
            }

            void CheckGraphic(int index)
            {
                MaskableGraphic graphic = graphics[index];
                if (!graphic || !graphic.maskable || graphic.canvas != canvas)
                    throw new InvalidOperationException("Native optical Graphic no longer maskable in owned Canvas: " + name);
                Material material = graphic.material;
                if (!material) throw new InvalidOperationException("Native optical material missing");
                if (material == checkedMaterials[index]) return;
                for (int i = 0; i < StencilProperties.Length; ++i)
                    if (!material.HasProperty(StencilProperties[i]))
                        throw new InvalidOperationException("Native optical material lacks a stencil property: " + name);
                checkedMaterials[index] = material;
            }

            internal void Attach()
            {
                int slot = root.GetSiblingIndex();
                var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
                wrapper = (RectTransform)go.transform;
                go.SetActive(false);
                go.layer = root.gameObject.layer;
                wrapper.SetParent(parent, false);
                wrapper.anchorMin = Vector2.zero;
                wrapper.anchorMax = Vector2.one;
                wrapper.pivot = parent.pivot;
                wrapper.sizeDelta = Vector2.zero;
                wrapper.anchoredPosition3D = Vector3.zero;
                wrapper.localRotation = Quaternion.identity;
                wrapper.localScale = Vector3.one;
                wrapper.SetSiblingIndex(slot);
                aperture = go.AddComponent<OpticalApertureGraphic>();
                aperture.raycastTarget = false;
                mask = go.AddComponent<Mask>();
                mask.showMaskGraphic = false;
                go.SetActive(true);
                // The wrapper has exactly the same local coordinate system
                // and rect as the original parent. Retain the live local data.
                ReparentInSameFrame(root, wrapper);
            }

            bool IdentityFrame()
            {
                return wrapper && parent && wrapper.parent == parent &&
                    wrapper.anchorMin.Equals(Vector2.zero) && wrapper.anchorMax.Equals(Vector2.one) &&
                    wrapper.pivot.Equals(parent.pivot) && wrapper.sizeDelta.Equals(Vector2.zero) &&
                    wrapper.anchoredPosition3D.Equals(Vector3.zero) &&
                    wrapper.localScale.Equals(Vector3.one) && wrapper.localRotation.Equals(Quaternion.identity);
            }

            internal void Refresh(Vector2[] screen, bool valid)
            {
                if (!root || !IdentityFrame() || root.parent != wrapper || wrapper.childCount != 1 || !mask || !mask.enabled ||
                    !aperture || !aperture.enabled || !wrapper.gameObject.activeSelf)
                    throw new InvalidOperationException("Owned optical wrapper changed: " + name);
                for (int i = 0; i < graphics.Length; ++i) CheckGraphic(i);
                for (int i = 0; i < 4 && valid; ++i)
                    valid &= RectTransformUtility.ScreenPointToLocalPointInRectangle(wrapper, screen[i], null, out local[i]) && Finite(local[i]);
                aperture.SetAperture(local, valid);
            }

            internal void Restore()
            {
                if (!wrapper) return;
                if (mask) mask.enabled = false;
                if (root && parent && root.parent == wrapper)
                {
                    int slot = wrapper.GetSiblingIndex();
                    if (IdentityFrame()) ReparentInSameFrame(root, parent);
                    else root.SetParent(parent, true); // Preserve current pose on an unexpected external frame change.
                    if (!root || root.parent != parent) return;
                    root.SetSiblingIndex(slot);
                }
                // Never destroy surviving native children with an owned wrapper.
                // A valid original parent is required to detach them; during
                // scene teardown Unity already owns their destruction.
                // Unity can reject SetParent without throwing during scene teardown.
                // Leave such a hierarchy to the scene instead of retrying indefinitely.
                for (int i = wrapper.childCount - 1; i >= 0; --i)
                {
                    if (!parent) return;
                    var child = wrapper.GetChild(i);
                    child.SetParent(parent, true);
                    if (child && child.parent == wrapper) return;
                }
                if (wrapper.childCount != 0) return;
                wrapper.gameObject.SetActive(false);
                wrapper.SetParent(null, false);
                Destroy(wrapper.gameObject);
                wrapper = null;
                aperture = null;
                mask = null;
            }

            static void ReparentInSameFrame(RectTransform item, RectTransform next)
            {
                Vector2 anchorMin = item.anchorMin, anchorMax = item.anchorMax, pivot = item.pivot, size = item.sizeDelta;
                Vector3 position = item.anchoredPosition3D, scale = item.localScale;
                Quaternion rotation = item.localRotation;
                item.SetParent(next, false);
                item.anchorMin = anchorMin; item.anchorMax = anchorMax; item.pivot = pivot;
                item.sizeDelta = size; item.anchoredPosition3D = position;
                item.localRotation = rotation; item.localScale = scale;
            }
        }
    }

    [HarmonyPatch(typeof(CameraStateManager), "LateUpdate")]
    internal static class HudCombinerCameraFrame
    {
        static void Postfix(CameraStateManager __instance) => HudCombiner.AfterCamera(__instance);
    }

    [HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.SwitchState))]
    internal static class HudCombinerCameraSwitch
    {
        static void Prefix() => HudCombiner.BeforeCameraChange();
    }

    [HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.SetFollowingUnit))]
    internal static class HudCombinerFollowSwitch
    {
        static void Prefix() => HudCombiner.BeforeCameraChange();
    }

    [HarmonyPatch(typeof(FlightHud), "OnDestroy")]
    internal static class HudCombinerHudDestroyed
    {
        static void Prefix(FlightHud __instance) => HudCombiner.BeforeHudDestroyed(__instance);
    }
}
