// Cockpit motion and input for the two side displays. The center screen belongs to the game.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SU57Runtime
{
    public sealed partial class SU57Cockpit
    {
        Transform pedals, gear;
        Quaternion pedalRest, gearRest;
        float gearPosition;
        bool initializedLever;

        void BindControls(Dictionary<string,Transform> names)
        {
            // Select the moving row's parent, never its common cockpit ancestor.
            if (names.TryGetValue("Pedals_Cockpit", out var feet) && feet.parent &&
                feet.parent.name.EndsWith("Pedals_Pivot", StringComparison.Ordinal))
            { pedals = feet.parent; pedalRest = pedals.localRotation; }
            if (names.TryGetValue("GearLever_Cockpit", out var lever) && lever.parent &&
                lever.parent.name.EndsWith("GearLever_Pivot", StringComparison.Ordinal))
            { gear = lever.parent; gearRest = gear.localRotation; }
            if (!pedals || !gear) SU57Log.Warn("Cockpit control binding incomplete: pedals=" + (bool)pedals + " gear=" + (bool)gear);
        }

        void MoveControls()
        {
            if (Dead()) { ResetControls(); return; }
            if (pedals)
                pedals.localRotation = pedalRest * Quaternion.AngleAxis(SU57CockpitLogic.PedalAngle(aircraft.GetInputs().yaw), Vector3.up);
            if (!gear || aircraft.gearState == LandingGear.GearState.Uninitialized) return;
            float down = aircraft.gearState == LandingGear.GearState.LockedExtended ||
                         aircraft.gearState == LandingGear.GearState.Extending ? 1f : 0f;
            gearPosition = initializedLever ? Mathf.MoveTowards(gearPosition, down, 5f * Time.deltaTime) : down;
            initializedLever = true;
            gear.localRotation = gearRest * Quaternion.AngleAxis(-48f * gearPosition, Vector3.right);
        }

        void ResetControls()
        {
            if (pedals) pedals.localRotation = pedalRest;
            if (gear) gear.localRotation = gearRest;
            initializedLever = false;
        }

        bool pointerActive, panelInputFailed;
        MaterialPropertyBlock level;
        // CursorManager aggregates requests as flags. Only release this mod's own bit.
        const CursorFlags PanelCursor = (CursorFlags)(1 << 24);

        void ReleasePointer()
        {
            if (!pointerActive) return;
            pointerActive = false;
            CursorManager.SetFlag(PanelCursor, false);
        }

        static bool Intersect(Screen s, Ray ray, float depth, out Vector2 uv)
        {
            var tr = s.filter.transform;
            var origin = tr.InverseTransformPoint(ray.origin) - s.centre;
            var dir = tr.InverseTransformVector(ray.direction);
            var n = Vector3.Cross(s.right, s.up).normalized;
            float den = Vector3.Dot(dir, n);
            uv = Vector2.zero;
            if (den < .001f) return false;
            float t = (depth - Vector3.Dot(origin, n)) / den;
            if (!(t > 0f && t < 2f)) return false;
            var hit = origin + t * dir;
            uv = new Vector2(Vector3.Dot(hit, s.right), Vector3.Dot(hit, s.up));
            return true;
        }

        void ClickSide(Camera camera)
        {
            var ray = camera.ScreenPointToRay(Input.mousePosition);
            foreach (var s in screens)
            {
                if (!s.filter || !s.renderer || !s.renderer.enabled || !s.renderer.gameObject.activeInHierarchy ||
                    !Intersect(s, ray, 0f, out var p)) continue;
                // The bezel buttons sit slightly closer to the pilot than the glass.
                if ((Mathf.Abs(p.x) >= s.w*.5f || Mathf.Abs(p.y) >= s.h*.5f) &&
                    !Intersect(s, ray, -.0072f, out p)) continue;
                int action = SU57CockpitLogic.SideKey(p.x,p.y);
                if (action < 0) continue;
                SideSelect(s,action);
                return;
            }
        }

        void SideSelect(Screen s, int action)
        {
            if (!s.renderer || action < 0 || action > 9) return;
            if (action >= 5)
            {
                // One renderer only. Never mutate the screen material shared between aircraft.
                if (level == null) level = new MaterialPropertyBlock();
                float value = (action-4)*.25f;
                s.renderer.GetPropertyBlock(level);
                if (s.renderer.sharedMaterial == litMat)
                    level.SetColor("_EmissionColor", Color.white * (value * SU57CockpitConfig.EmissionValue));
                else level.SetColor("_Color", new Color(value,value,value,1f));
                s.renderer.SetPropertyBlock(level);
                return;
            }
            s.page = action == 4 ? (s.page+1) % SU57ScreenPages.Names.Length : action;
            BuildScreen(s); nextTick = 0;
        }

        void HandlePanel()
        {
            if (!Input.GetKey(KeyCode.RightAlt) || !Application.isFocused || !GameManager.flightControlsEnabled ||
                Time.timeScale <= 0f || !GameManager.IsLocalAircraft(aircraft) || !CockpitDrawn() || Dead())
            { ReleasePointer(); return; }
            var manager = SceneSingleton<CameraStateManager>.i;
            if (!manager || manager.followingUnit != aircraft || manager.currentState != manager.cockpitState
                || !manager.cockpitCamRender || (CursorManager.GetFlags() & ~PanelCursor) != CursorFlags.None
                || RadialMenuMain.IsInUse() || DynamicMap.mapMaximized)
            { ReleasePointer(); return; }
            // The virtual joystick needs mouse deltas for steering. Keep both page shortcuts available.
            if (PlayerSettings.virtualJoystickEnabled) ReleasePointer();
            else if (!pointerActive) { pointerActive = true; CursorManager.SetFlag(PanelCursor, true); }
            foreach (var s in screens)
                if (Input.GetKeyDown(s.id == "UFD" ? KeyCode.Alpha5 : KeyCode.Alpha6))
                { SideSelect(s,4); return; }
            if (pointerActive && Cursor.visible && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(2)))
                ClickSide(manager.cockpitCamRender);
        }

        void OnDisable()
        {
            ReleasePointer();
            ResetControls();
        }
    }
}
