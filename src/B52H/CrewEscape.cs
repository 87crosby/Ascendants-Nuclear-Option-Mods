using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace B52H
{
    // Lives on the cockpit part, which may already have its own rigidbody and
    // have left the aircraft hierarchy by the time PilotDismounted is created.
    public sealed class CrewEscape : MonoBehaviour
    {
        public Aircraft aircraft;
        public Canopy canopy;
        public Transform seat;
        float timeout;

        internal static void Configure(Aircraft a, Canopy lid, Pilot pilot, Dictionary<string,Transform> nodes)
        {
            var rig = pilot.GetUnitPart().gameObject.AddComponent<CrewEscape>();
            rig.aircraft = a;
            rig.canopy = lid;

            // Keep the game's real Canopy on its original hinge. Its transform
            // is the release point used by Canopy.EjectionSequence for both
            // GetPointVelocity and MovePosition. Only the roof panel rides it.
            var hatch = lid.transform;
            hatch.name = "B52H_EscapeHatch";
            nodes[hatch.name] = hatch;
            var hinge = nodes["canopyHinge"];
            hinge.SetPositionAndRotation(a.transform.TransformPoint(-.44f,1.71f,17.39f),a.transform.rotation);
            hatch.SetPositionAndRotation(a.transform.TransformPoint(-.44f,1.76f,18.26f),a.transform.rotation);
            foreach (var joint in Fields.Get<Array>(lid,"canopyHinges"))
                Fields.Set(joint,"hingeAngle",-68f);
            lid.ejectionCollider.enabled = false;
            var shape = hatch.gameObject.AddComponent<BoxCollider>();
            shape.enabled = false;
            shape.size = new Vector3(.84f,.085f,1.5f);
            lid.ejectionCollider = shape;
            lid.ejectionTransform = hatch;
            lid.mass = 22f;
            Fields.Set(lid,"ejectionForce",new Vector3(0,3300,-760));
            Fields.Set(lid,"fireTime",.08f);

            // The seated pilot carries a separate static stock seat. Keep the
            // native character, animation and view point clear of both shells.
            var old = pilot.transform.Find("EjectionSeat");
            if (old) old.gameObject.SetActive(false);
            var seat = rig.seat = new GameObject("B52H_PilotSeat").transform;
            nodes[seat.name] = seat;
            seat.SetParent(rig.transform,false);
            seat.SetPositionAndRotation(a.transform.TransformPoint(-.44f,.11f,18.26f),a.transform.rotation);
        }

        void Awake()
        {
            enabled = false;
            aircraft.onEject += Arm;
        }

        void OnDestroy()
        {
            if (aircraft) aircraft.onEject -= Arm;
        }

        void Arm()
        {
            // The native RPC invokes this after scheduling the canopy and
            // before the pilot launch. A landed exit only opens the hinge.
            timeout = Time.time + 2f;
            enabled = true;
            if (aircraft.TryGetComponent<PilotControls>(out var controls) && controls.stick)
                StartCoroutine(ClearColumn(controls.stick));
        }

        static IEnumerator ClearColumn(Transform stick)
        {
            // Fold the yoke into the footwell during the delay between hatch
            // and seat. Only its visual pivot moves, leaving control inputs alone.
            var start = stick.localPosition;
            float t = 0f;
            while (stick && t < 1f)
            {
                t = Mathf.Min(1f,t+Time.deltaTime/.16f);
                stick.localPosition = start + new Vector3(0,-.28f,.355f) * Mathf.SmoothStep(0,1,t);
                yield return null;
            }
        }

        void FixedUpdate()
        {
            // The native fixed-step continuation creates the detached body
            // before this callback, so clear contacts before the first solve.
            if (!canopy || Time.time > timeout) { enabled = false; return; }
            if (!canopy.ejectionCollider.enabled || !canopy.TryGetComponent<Rigidbody>(out var body)) return;
            enabled = false;
            IgnoreOwnHulls(canopy.ejectionCollider);
            var source = canopy.attachedPart.rb;
            var panel = canopy.transform;
            // Add an outward kick and tumble to the inherited point velocity.
            // The native force still supplies the rest of the upward motion.
            body.velocity += panel.up * 4.5f - panel.right * 4.8f;
            body.angularVelocity = (source ? source.angularVelocity : Vector3.zero) +
                panel.TransformDirection(-2.1f,1.2f,1.4f);
            body.drag = .33f;
            body.angularDrag = .42f;
        }

        void IgnoreOwnHulls(Collider released)
        {
            if (!aircraft || !released || !released.enabled || !released.gameObject.activeInHierarchy) return;
            var hulls = aircraft.GetComponent<HullContacts>();
            if (!hulls) return;
            foreach (var hull in hulls.shapes)
                if (hull && hull.enabled && hull.gameObject.activeInHierarchy && hull != released &&
                    (hull is MeshCollider || hull is BoxCollider || hull is CapsuleCollider || hull is SphereCollider))
                    Physics.IgnoreCollision(released,hull);
        }

        internal static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(CrewEscape),name);
            harmony.Patch(AccessTools.Method(typeof(EjectionSeat),nameof(EjectionSeat.Fire)),prefix:Hook(nameof(Launch)));
            harmony.Patch(AccessTools.Method(typeof(EjectionSeat),nameof(EjectionSeat.BailOut)),prefix:Hook(nameof(BailOut)));
            harmony.Patch(AccessTools.Method(typeof(PilotDismounted),nameof(PilotDismounted.SetCollidable)),
                postfix:Hook(nameof(LeaveRail)));
        }

        static void HideStockShell(EjectionSeat native)
        {
            if (native.TryGetComponent<MeshRenderer>(out var renderer)) renderer.forceRenderingOff = true;
        }

        static void Launch(EjectionSeat __instance, UnitPart __0)
        {
            if (!__0 || !__0.TryGetComponent<CrewEscape>(out var rig) || !rig.seat) return;
            var pilot = __instance.GetComponentInParent<PilotDismounted>();
            if (!pilot || pilot.pilotNumber.Index != 0) return;
            // The spawned pilot already occupies the seated pilot's pose.
            // Transfer the entire LOD hierarchy before native Fire moves it.
            // Native particles, sound, rail motion, seat separation, parachute
            // and debris lifetime all continue with this same EjectionSeat.
            HideStockShell(__instance);
            var track = pilot.gameObject.AddComponent<ExitAlignment>();
            rig.seat.SetParent(__instance.transform,true);
            track.Begin(rig.transform,rig.seat,__instance.transform);
            var nozzle = Fields.Get<Transform>(__instance,"nozzle");
            if (nozzle) nozzle.localRotation = Quaternion.identity;
            if (pilot.rb && !pilot.rb.isKinematic && __0.rb)
                pilot.rb.velocity = __0.rb.GetPointVelocity(pilot.transform.position);
        }

        static void BailOut(EjectionSeat __instance)
        {
            // Native ground exits leave an empty seat attached to the cockpit.
            // The modeled seat is already there and must not be duplicated.
            var pilot = __instance.GetComponentInParent<PilotDismounted>();
            if (pilot && pilot.cockpitPart && pilot.cockpitPart.TryGetComponent<CrewEscape>(out _))
                HideStockShell(__instance);
        }

        static void LeaveRail(PilotDismounted __instance, bool __0)
        {
            // FirePhysics enables both colliders at the end of the rail.
            // The convex cockpit hull spans the open hatch at this instant.
            var part = __instance.cockpitPart;
            if (!__0 || !part || !part.TryGetComponent<CrewEscape>(out var rig) ||
                !rig.seat || !rig.seat.IsChildOf(__instance.transform)) return;
            foreach (var collider in __instance.GetComponentsInChildren<Collider>())
                rig.IgnoreOwnHulls(collider);
        }
    }

    // After native rail release, one fixed step of interpolation can already
    // put a fast-moving aircraft several metres ahead of its pilot. Align the
    // artwork to the opening until the bottom of the seat clears the sill.
    // The pilot body, nozzle, camera, collisions and chute stay game-owned.
    [DefaultExecutionOrder(12000)]
    public sealed class ExitAlignment : MonoBehaviour
    {
        sealed class Art
        {
            public readonly Transform node;
            readonly Vector3 position;
            readonly Quaternion rotation;
            public Art(Transform part)
            {
                node=part;
                position=part.localPosition;
                rotation=part.localRotation;
            }
            public Vector3 World => node.parent.TransformPoint(position);
            public Quaternion Orientation => node.parent.rotation*rotation;
            public void Restore()
            {
                if (node) node.SetLocalPositionAndRotation(position,rotation);
            }
        }

        readonly List<Art> group=new List<Art>(6);
        Transform cabin,carrier;
        Art shell;
        Vector3 origin;
        Quaternion axes;
        float timeout,high;

        internal void Begin(Transform frame, Transform seat, Transform native)
        {
            cabin=frame;
            carrier=native;
            shell=new Art(seat);
            group.Add(shell);
            origin=cabin.InverseTransformPoint(seat.position);
            axes=Quaternion.Inverse(cabin.rotation)*seat.rotation;
            var body=transform.Find("pilot");
            if (body) group.Add(new Art(body));
            foreach (var name in new[]{"flamesL","flamesR","smokeL","smokeR"})
            {
                var part=native.Find(name);
                if (part) group.Add(new Art(part));
            }
            timeout=Time.time+1.5f;
        }

        void LateUpdate()
        {
            if (!cabin || !carrier || !carrier.IsChildOf(transform) || shell==null ||
                !shell.node || Time.time>timeout) { End(); return; }
            Vector3 start=cabin.TransformPoint(origin);
            Quaternion upright=cabin.rotation*axes;
            Vector3 basePoint=shell.World;
            Vector3 up=upright*Vector3.up;
            high=Mathf.Max(high,Vector3.Dot(basePoint-start,up));
            if (high>=5.2f) { End(); return; }

            float weight=1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(2.05f,5.2f,high));
            Vector3 target=Vector3.Lerp(basePoint,start+up*high,weight);
            var correction=Quaternion.Slerp(Quaternion.identity,upright*Quaternion.Inverse(shell.Orientation),weight);
            // Always start from the uncorrected local pose. Every member is a
            // sibling or on its own branch, so the correction is applied once.
            foreach (var art in group)
                if (art.node && art.node.parent)
                    art.node.SetPositionAndRotation(target+correction*(art.World-basePoint),correction*art.Orientation);
        }

        void End() { enabled=false; Destroy(this); }
        void OnDisable() { foreach (var art in group) art.Restore(); }
    }
}
