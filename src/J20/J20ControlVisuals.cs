// Display flight controls without writing to any aerodynamic, collision or job transform.
// Cockpit.Update in the host uses the filtered (servo) inputs. Capture the hand input before FBW.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace J20Runtime
{
    internal sealed class J20ControlVisuals : J20Feature
    {
        // The servo writes restingRotation * Rx(currentPitch + currentRoll + currentYaw).
        // Interpolate its finished samples on the child renderers only. The residual
        // is zero at a stationary deflection, even on an already-rotated swept hinge.
        sealed class Surface
        {
            internal readonly UnitPart Part;
            internal readonly ControlSurface Native;
            internal readonly Transform Main, Upper, Lower;
            internal readonly List<Leaf> Leaves = new List<Leaf>();
            Quaternion rest;
            float angle, split, sampledAt;
            bool sampled, frozen;
            readonly float tailDirection;
            readonly bool foreplane;
            float open;
            internal float AirbrakeOpening(float now, float step) =>
                sampled && !frozen && Part && !Part.IsDetached() && now-sampledAt < 3*step ? open : 0f;

            internal sealed class Leaf
            {
                internal readonly Transform Mesh, Carrier;
                readonly Vector3 position;
                readonly Quaternion rotation;
                internal readonly int Sign;
                float shown, previous, sampleTime;
                float lastOffset;
                bool started;
                internal Leaf(Transform mesh, Transform upper, Transform lower)
                {
                    Mesh = mesh;
                    Carrier = mesh.parent;
                    position = mesh.localPosition;
                    rotation = mesh.localRotation;
                    Sign = Carrier == upper ? 1 : Carrier == lower ? -1 : 0;
                }

                internal void Draw(float actual, float correction, float now, float step, float fraction, bool hold)
                {
                    if (!Mesh || !Carrier) return;
                    float target = actual + correction;
                    if (!started || hold || now - sampleTime > 3f * step)
                    {
                        previous = shown = target;
                        sampleTime = now;
                        started = true;
                    }
                    else if (sampleTime != now)
                    {
                        previous = shown;
                        shown = target;
                        sampleTime = now;
                    }
                    float offset = correction + Mathf.DeltaAngle(target, Mathf.LerpAngle(previous, shown, fraction));
                    if (Mathf.Abs(offset - lastOffset) < .0001f) return;
                    lastOffset = offset;
                    var q = Quaternion.AngleAxis(offset, Vector3.right);
                    Mesh.localRotation = q * rotation;
                    if (position.sqrMagnitude > 1e-12f) Mesh.localPosition = q * position;
                }

                internal void Clear()
                {
                    if (!Mesh) return;
                    Mesh.localPosition = position;
                    Mesh.localRotation = rotation;
                    lastOffset = 0;
                    started = false;
                }
            }

            internal Surface(UnitPart part, ControlSurface surface, Transform main, Transform upper, Transform lower)
            {
                foreplane = part.name == "J20_LEVCON_L" || part.name == "J20_LEVCON_R";
                tailDirection = part.name == "J20_Fin_L" ? -1f : part.name == "J20_Fin_R" ? 1f : 0f;
                Part = part; Native = surface; Main = main; Upper = upper; Lower = lower;
                rest = surface ? main.localRotation : Quaternion.identity;
                foreach (var r in main.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var t = r.transform;
                    if (t == main || r.GetComponent<Collider>() || t.childCount != 0) continue;
                    if (t.parent != main && t.parent != upper && t.parent != lower &&
                        !t.parent.name.StartsWith("flaperon_hinge_", StringComparison.Ordinal)) continue;
                    Leaves.Add(new Leaf(t, upper, lower));
                }
            }

            // ControlJobSettings.FinishJob completes both native handles before this callback.
            internal void Sample()
            {
                if (J20WingMechanization.SurfaceJob == null) return;
                var job = J20WingMechanization.SurfaceJob(Native);
                if (!job.IsCreated) return;
                ref var fields = ref job.Ref();
                frozen = fields.IsDetached;
                rest = fields.restingRotation;
                angle = fields.currentPitch + fields.currentRoll + fields.currentYaw;
                split = fields.splitAmount;
                open = fields.maxSplit > 0 ? Mathf.Clamp01(split / fields.maxSplit) : 0;
                sampledAt = Time.fixedTime;
                sampled = true;
            }

            internal void Draw(float now, float step, float fraction, float brake, float rollout)
            {
                if (!Main || !Part) return;
                if (Part.IsDetached())
                {
                    foreach (var leaf in Leaves) leaf.Clear();
                    return;
                }
                var delta = Quaternion.Inverse(rest) * Main.localRotation;
                float current = Mathf.DeltaAngle(0, delta.eulerAngles.x);
                bool fresh = sampled && !frozen && now - sampledAt < 2 * step;
                float servoDelta = fresh ? Mathf.DeltaAngle(current, angle) : 0;
                // The two canard hinge axes run left to right. The two fin axes
                // both run upward, so the toe-in displacement is mirrored.
                // Cosmetic offsets remain local to rendering children.
                if (!frozen && (foreplane || tailDirection!=0)) {
                    float travel = foreplane ? Mathf.Lerp(22f,55f,rollout) : tailDirection*Mathf.Lerp(14f,23f,rollout);
                    float limit = foreplane ? 60f : 29f;
                    servoDelta += brake * (Mathf.Clamp(current + servoDelta + travel, -limit, limit) - current - servoDelta);
                }
                // Middle elevon renderers share the main hinge, an independent droop
                // stage and opposing split-brake leaves, all on the same local X axis.
                float droop = Upper && Upper.parent ? Mathf.DeltaAngle(0, Upper.parent.localEulerAngles.x) : 0;
                float top = Upper ? Mathf.DeltaAngle(0, Upper.localEulerAngles.x) : 0;
                float bottom = Lower ? Mathf.DeltaAngle(0, Lower.localEulerAngles.x) : 0;
                foreach (var leaf in Leaves)
                {
                    float blade = leaf.Sign > 0 ? top : leaf.Sign < 0 ? bottom : 0;
                    float splitDelta = fresh ? leaf.Sign * split - blade : 0;
                    leaf.Draw(current + droop + blade, servoDelta + splitDelta, now, step, fraction, frozen);
                }
            }
        }

        readonly List<Surface> surfaces = new List<Surface>();
        static readonly Dictionary<ControlSurface, Surface> active = new Dictionary<ControlSurface, Surface>();
        Surface leftSplit, rightSplit;
        float brakeTravel;
        Transform stick;
        MeshRenderer detailed, simple, exterior;
        UnitPart cockpit;
        Vector2 command, handle;
        float handTime = -100f;
        bool bound;
        public override bool Enabled => !Failed && (owner.Mode == J20SimMode.Local || owner.Mode == J20SimMode.Remote);

        internal J20ControlVisuals(J20AircraftController owner) : base(owner, "ControlVisuals") { }

        void Bind()
        {
            if (Aircraft.partLookup == null) return;
            foreach (var part in Aircraft.partLookup)
            {
                if (!part || part.parentUnit != Aircraft) continue;
                var c = part.GetComponent<ControlSurface>();
                if (c)
                {
                    c.GetJobTransforms(out var main, out var upper, out var lower);
                    if (!main) continue;
                    var surface = new Surface(part, c, main, upper, lower);
                    if (upper && lower) {
                        if (part.name.EndsWith("_L",StringComparison.Ordinal)) leftSplit=surface;
                        if (part.name.EndsWith("_R",StringComparison.Ordinal)) rightSplit=surface;
                    }
                    active[c] = surface;
                    surfaces.Add(surface);
                }
                else if (part.GetComponent<HighLiftDevice>())
                {
                    foreach (var t in part.GetComponentsInChildren<Transform>(true))
                        if (t.name.StartsWith("leFlapHinge_", StringComparison.Ordinal) && t.GetComponentInParent<UnitPart>() == part)
                            surfaces.Add(new Surface(part, null, t, null, null));
                }
                var pivot = part.transform.Find("J20_Stick_Pivot");
                if (pivot)
                {
                    cockpit = part;
                    stick = pivot;
                    detailed = pivot.GetComponentInChildren<MeshRenderer>(true);
                    foreach (var r in part.GetComponentsInChildren<MeshRenderer>(true))
                        if (r.name == "CockpitSimple_Cockpit") simple = r;
                }
            }
            bound = true;
            if (detailed && simple)
            {
                var source = detailed.GetComponent<MeshFilter>();
                if (source && source.sharedMesh)
                {
                    var g = new GameObject("J20_External_Stick");
                    g.layer = simple.gameObject.layer;
                    g.transform.SetParent(stick, false);
                    g.transform.localPosition = detailed.transform.localPosition;
                    g.transform.localRotation = detailed.transform.localRotation;
                    g.transform.localScale = detailed.transform.localScale;
                    g.AddComponent<MeshFilter>().sharedMesh = source.sharedMesh;
                    exterior = g.AddComponent<MeshRenderer>();
                    exterior.enabled = false;
                    exterior.sharedMaterials = detailed.sharedMaterials;
                    exterior.shadowCastingMode = simple.shadowCastingMode;
                }
            }
            J20Log.Verbose("J20 controls: " + surfaces.Count + " primary/high-lift pivots, stick " + (stick != null) + ", external " + (exterior != null));
        }

        protected override void FrameStep(float dt)
        {
            if (!bound) Bind();
            float step = Mathf.Max(.0001f, Time.fixedDeltaTime);
            float now = Time.fixedTime, fraction = Mathf.Clamp01((Time.time - now) / step);
            // Native split brakes open at idle. A yaw input may open one leaf
            // pair, so only their common travel can deploy this animation.
            float both = leftSplit!=null && rightSplit!=null
                ? Mathf.Min(leftSplit.AirbrakeOpening(now,step),rightSplit.AirbrakeOpening(now,step)) : 0f;
            var controls = Aircraft.GetInputs();
            float demand = Mathf.Max(both,controls==null ? 0f : Mathf.Clamp01(controls.brake));
            float speed = Aircraft.speed;
            float rollout = 1f - Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(85f,185f,speed));
            float targetBrake = Aircraft.disabled ? 0 : demand*Mathf.InverseLerp(6,28,speed);
            brakeTravel = Mathf.MoveTowards(brakeTravel,targetBrake,Mathf.Max(dt,0)*(targetBrake>brakeTravel ? 1.52f : 1.96f));
            float eased = Mathf.SmoothStep(0,1,brakeTravel);
            foreach (var s in surfaces) s.Draw(now, step, fraction, eased, rollout);
            if (!stick || !cockpit || cockpit.IsDetached()) return;
            if (exterior) exterior.enabled = simple && simple.enabled && simple.isVisible && !simple.forceRenderingOff &&
                detailed && !detailed.enabled;
            var axes = Aircraft.GetInputs();
            if (axes == null) return;
            var input = owner.IsLocalPlayer && Time.fixedTime - handTime < 3 * step
                ? command : new Vector2(axes.pitch, axes.roll);
            var target = Vector2.ClampMagnitude(input, 1f);
            handle = Vector2.MoveTowards(handle, target, 9f * dt);
            stick.localRotation = Quaternion.Euler(12f * handle.x, 0f, -11f * handle.y);
        }

        protected override void RestoreNative()
        {
            foreach (var s in surfaces) foreach (var leaf in s.Leaves) leaf.Clear();
            if (stick) stick.localRotation = Quaternion.identity;
            ReleaseOnTeardown();
        }

        protected override void ReleaseOnTeardown()
        {
            foreach (var s in surfaces) if (!ReferenceEquals(s.Native, null)) active.Remove(s.Native);
            surfaces.Clear();
            leftSplit=rightSplit=null;
            brakeTravel=0;
            if (exterior) UnityEngine.Object.Destroy(exterior.gameObject);
            bound = false;
        }

        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
        static class HandInput
        {
            static void Prefix(Aircraft __instance)
            {
                var c = J20AircraftController.Get(__instance);
                if (c == null || c.Controls == null || c.Controls.Failed || !c.IsLocalSim) return;
                var axes = __instance.GetInputs();
                if (axes == null) return;
                c.Controls.handTime = Time.fixedTime;
                c.Controls.command = new Vector2(axes.pitch, axes.roll);
            }
        }

        [HarmonyPatch(typeof(ControlSurface), nameof(ControlSurface.ApplyJobFields))]
        static class FinishedServo
        {
            static void Postfix(ControlSurface __instance)
            {
                if (active.TryGetValue(__instance, out var surface))
                {
                    try { surface.Sample(); }
                    catch (Exception e)
                    {
                        active.Remove(__instance);
                        J20Log.WarnOnce("J20-ServoSample", "Native surface sampling unavailable. " + e.Message);
                    }
                }
            }
        }
    }
}
