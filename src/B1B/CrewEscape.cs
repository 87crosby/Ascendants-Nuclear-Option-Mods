using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace B1B
{
    /// <summary>
    /// Crew of four: pilot, copilot, offensive officer (aft right), defensive officer (aft left) at the eye points of
    /// Cockpit.g.cs. All are native Pilot components; the game launches them from the last to the first, half a second
    /// apart, so the aft pair leaves before the front pair. Native code moves the bodies, seats and parachutes. This
    /// component adds the four roof hatches, our seats on the native ones and a path that clears the hatch frames.
    /// It sits on the cockpit part, which can already have left the aircraft when a crew member goes.
    /// </summary>
    public sealed class CrewEscape : MonoBehaviour
    {
        // The game waits .25 s after the hatch call, then launches crew 3, 2, 1, 0 at steps of about .5 s.
        internal const float HatchLead = .05f, Step = .5f;
        // Path of each seat through its hatch, degrees aft and degrees to the right of vertical. Best clearance found
        // against the modelled hatch frames (Design/lanes/finish.md); index pilot, copilot, OSO, DSO.
        static readonly float[] Lean = { 14f, 14f, 5f, 5f }, Cant = { -10f, 10f, 0f, 0f };
        // The heels of the native figure are 1.134 m under the eye. FloorTop = cabin_rig.FLOOR. cabin_seat.sit() raises our seat by the same rule.
        internal const float FloorTop = .57f, HeelDrop = 1.134f;
        internal const float KickUp = 14f, KickOut = 3f;        // m/s on the hatch, on top of the speed of the cabin
        internal const float HatchDrag = .35f;

        public Aircraft aircraft;
        public UnitPart cabin;
        public Transform[] hatches, seats;
        public Pilot[] crew;
        float start;
        static bool hooked;

        internal static CrewEscape Configure(Aircraft a, UnitPart cockpit)
        {
            if (a.pilots.Length != 1) throw new InvalidOperationException("B-1B donor crew layout changed");
            var eyes = new[] { Cockpit.PilotEye, Cockpit.CopilotEye, Cockpit.OsoEye, Cockpit.DsoEye };
            var names = new[] { "pilot", "B1B_Copilot", "B1B_OSO", "B1B_DSO" };
            var first = a.pilots[0];
            // The camera point rides on the head of the native figure, so aligning it puts the whole figure in its seat.
            first.transform.position += a.transform.TransformPoint(eyes[0]) - a.cockpitViewPoint.position;
            var crew = new Pilot[eyes.Length];
            crew[0] = first;
            for (int i = 1; i < crew.Length; i++)
            {
                var clone = crew[i] = Instantiate(first, first.transform.parent, false);
                clone.name = names[i];
                clone.transform.position += a.transform.TransformVector(eyes[i] - eyes[0]);
                // The aft eye points are 24 mm lower than the figure needs: raise it until the heels stand on the floor.
                clone.transform.position += a.transform.up * Mathf.Max(0f, FloorTop + HeelDrop - eyes[i].y);
                if (clone.aircraft != a || clone.GetUnitPart() != cockpit || !clone.pilotCollider || clone.pilotCollider == first.pilotCollider ||
                    !clone.pilotCollider.transform.IsChildOf(clone.transform))
                    throw new InvalidOperationException("B-1B crew references did not remap for " + names[i]);
            }
            if (!a.cockpitViewPoint.IsChildOf(first.transform)) throw new InvalidOperationException("B-1B camera left the pilot");
            for (int i = 0; i < crew.Length; i++)
            {
                crew[i].exitDirection = eyes[i].x < 0f ? Pilot.ExitDirection.Left : Pilot.ExitDirection.Right;
                var stock = crew[i].transform.Find("EjectionSeat");
                if (!stock) throw new InvalidOperationException("B-1B donor seat is missing");
                stock.gameObject.SetActive(false);
            }
            a.pilots = crew;

            var rig = cockpit.gameObject.AddComponent<CrewEscape>();
            rig.aircraft = a; rig.cabin = cockpit; rig.crew = crew;
            rig.hatches = Enumerable.Range(0, 4).Select(i => Rigging.Node("B1B_Hatch_" + i)).ToArray();
            rig.seats = Enumerable.Range(0, 4).Select(i => Rigging.Node("B1B_Seat_" + i)).ToArray();

            // The native canopy stays as an empty body: it gives the first bang and is part of the network call.
            var lid = a.GetComponentInChildren<Canopy>(true);
            lid.transform.position = rig.hatches[3].position;
            lid.ejectionCollider.enabled = false;
            var ghost = lid.gameObject.AddComponent<SphereCollider>();
            ghost.radius = .05f; ghost.isTrigger = true; ghost.enabled = false;
            lid.ejectionCollider = ghost;
            Fields.Set(lid, "glassRenderers", Array.Empty<Renderer>());
            if (!hooked) { Install(new Harmony("local.b1b.crew")); hooked = true; }
            return rig;
        }

        void Awake()
        {
            enabled = false;
            if (aircraft) aircraft.onEject += Arm;
        }

        void OnDestroy()
        {
            if (aircraft) aircraft.onEject -= Arm;
        }

        // Called on every client together with the native canopy, airborne only. A parked crew leaves through the belly.
        void Arm()
        {
            start = Time.time;
            enabled = true;
        }

        void Update()
        {
            float t = Time.time - start;
            for (int i = 3; i >= 0; i--)
                if (t >= HatchLead + Step * (3 - i) && !crew[i].dead) Blow(i);
            if (t > HatchLead + Step * 3f) enabled = false;
        }

        // Free flight of a jettisoned hatch. It touches nothing, so it needs no collider and no network state.
        void Blow(int i)
        {
            var hatch = hatches[i];
            if (!hatch) return;
            hatches[i] = null;
            float side = crew[i].exitDirection == Pilot.ExitDirection.Left ? -1f : 1f;
            var frame = cabin.transform;
            var velocity = cabin.rb ? cabin.rb.GetPointVelocity(hatch.position) : Vector3.zero;
            var spin = cabin.rb ? cabin.rb.angularVelocity : Vector3.zero;
            hatch.SetParent(null, true);
            var body = hatch.gameObject.AddComponent<Rigidbody>();
            body.detectCollisions = false;
            body.mass = 35f; body.drag = HatchDrag; body.angularDrag = .3f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.centerOfMass = new Vector3(0f, 0f, .55f);              // the origin is the hinge at the aft edge
            body.inertiaTensor = new Vector3(4f, 7f, 4f);
            body.velocity = velocity + frame.up * KickUp + frame.right * (side * KickOut);
            body.angularVelocity = spin + frame.TransformDirection(new Vector3(-5.5f, side * 1.4f, -side * 2.2f));
            Destroy(hatch.gameObject, 9f);
        }

        void IgnoreOwnHulls(Collider released)
        {
            if (!aircraft || !released || !released.enabled || !released.gameObject.activeInHierarchy || !aircraft.TryGetComponent<HullContacts>(out var hulls)) return;
            foreach (var hull in hulls.shapes)
                if (hull && hull != released && hull.enabled && hull.gameObject.activeInHierarchy &&
                    (hull is MeshCollider || hull is BoxCollider || hull is CapsuleCollider || hull is SphereCollider))
                    Physics.IgnoreCollision(released, hull);
        }

        static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(CrewEscape), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(EjectionSeat), nameof(EjectionSeat.Fire)), prefix: Hook(nameof(Launch)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(EjectionSeat), nameof(EjectionSeat.BailOut)), prefix: Hook(nameof(BailOut)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PilotDismounted), nameof(PilotDismounted.SetCollidable)), postfix: Hook(nameof(LeaveRail)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Aircraft), nameof(Aircraft.SetCockpitRenderers)), postfix: Hook(nameof(CabinView)));
        }

        static void HideStockShell(EjectionSeat native)
        {
            if (native.TryGetComponent<MeshRenderer>(out var renderer)) renderer.forceRenderingOff = true;
        }

        static void Launch(EjectionSeat __instance, UnitPart __0)
        {
            if (!__0 || !__0.TryGetComponent<CrewEscape>(out var rig)) return;
            var pilot = __instance.GetComponentInParent<PilotDismounted>();
            if (!pilot || pilot.pilotNumber.Index >= rig.seats.Length) return;
            rig.Blow(pilot.pilotNumber.Index);        // already gone, unless the call for the hatches came late or not at all
            HideStockShell(__instance);
            var seat = rig.seats[pilot.pilotNumber.Index];
            if (!seat) return;
            // The new body stands exactly where the seated figure was. Our seat joins the native one, which keeps
            // the particles, sound, rail motion, separation, parachute and clean-up.
            rig.seats[pilot.pilotNumber.Index] = null;
            seat.SetParent(__instance.transform, true);
            float aft = Mathf.Tan(Lean[pilot.pilotNumber.Index] * Mathf.Deg2Rad), right = Mathf.Tan(Cant[pilot.pilotNumber.Index] * Mathf.Deg2Rad);
            var rail = new Vector3(right, 1f, -aft);
            pilot.gameObject.AddComponent<ExitAlignment>().Begin(rig.transform, seat, __instance.transform, rail);
            Fields.Get<Transform>(__instance, "nozzle").localRotation = Quaternion.FromToRotation(Vector3.up, rail);
            if (pilot.rb && !pilot.rb.isKinematic && __0.rb) pilot.rb.velocity = __0.rb.GetPointVelocity(pilot.transform.position);
        }

        // A crew that leaves on the ground drops an empty native seat into the cabin, where ours already stands.
        static void BailOut(EjectionSeat __instance)
        {
            var pilot = __instance.GetComponentInParent<PilotDismounted>();
            if (pilot && pilot.cockpitPart && pilot.cockpitPart.TryGetComponent<CrewEscape>(out _)) HideStockShell(__instance);
        }

        // At the end of the rail the native code turns on the body and seat colliders, inside our convex cabin hull.
        static void LeaveRail(PilotDismounted __instance, bool __0)
        {
            var part = __instance.cockpitPart;
            if (!__0 || !part || !part.TryGetComponent<CrewEscape>(out var rig)) return;
            foreach (var collider in __instance.GetComponentsInChildren<Collider>()) rig.IgnoreOwnHulls(collider);
        }

        // The game hides every figure in the cockpit view. The other three stay in their seats.
        static void CabinView(Aircraft __instance, bool __0)
        {
            if (!__0 || !__instance.cockpit || !__instance.cockpit.TryGetComponent<CrewEscape>(out var rig)) return;
            for (int i = 1; i < rig.crew.Length; i++)
                if (!rig.crew[i].ejected && !rig.crew[i].dead) rig.crew[i].TogglePilotVisibility(true);
        }
    }

    /// <summary>
    /// After the native rail (1.5 m) the airflow takes the body aft within one frame, through the hatch frame. The drawn
    /// seat, figure and flames stay on the line of the rails until the seat pan is clear of the roof, then blend into the
    /// free flight. Body, nozzle force, camera, collisions and parachute stay with the game.
    /// </summary>
    [DefaultExecutionOrder(12000)]
    public sealed class ExitAlignment : MonoBehaviour
    {
        internal const float Hold = 2.05f, Free = 5.2f, Level = .4f, Outboard = 1.1f;         // metres of rise over the seated position

        sealed class Art
        {
            public readonly Transform node;
            readonly Vector3 position;
            readonly Quaternion rotation;
            public Art(Transform part) { node = part; position = part.localPosition; rotation = part.localRotation; }
            public Vector3 World => node.parent.TransformPoint(position);
            public Quaternion Orientation => node.parent.rotation * rotation;
            public void Restore() { if (node) node.SetLocalPositionAndRotation(position, rotation); }
        }

        readonly List<Art> group = new List<Art>(6);
        Transform cabin, carrier;
        Art shell;
        Vector3 origin, rail;                                   // rail = travel per metre of rise, cabin axes
        Quaternion axes;
        float timeout, high;

        internal void Begin(Transform frame, Transform seat, Transform native, Vector3 path)
        {
            cabin = frame; carrier = native; rail = path;
            shell = new Art(seat); group.Add(shell);
            origin = cabin.InverseTransformPoint(seat.position);
            axes = Quaternion.Inverse(cabin.rotation) * seat.rotation;
            var body = transform.Find("pilot");
            if (body) group.Add(new Art(body));
            foreach (var name in new[] { "flamesL", "flamesR", "smokeL", "smokeR" })
            {
                var part = native.Find(name);
                if (part) group.Add(new Art(part));
            }
            timeout = Time.time + 1.5f;
        }

        void LateUpdate()
        {
            if (!cabin || !carrier || !carrier.IsChildOf(transform) || shell == null || !shell.node || Time.time > timeout) { End(); return; }
            Vector3 start = cabin.TransformPoint(origin), at = shell.World;
            // Only the rise counts: the lag behind a fast aircraft must not look like travel along the leaning rail.
            high = Mathf.Max(high, Vector3.Dot(at - start, cabin.up));
            if (high >= Free) { End(); return; }
            float weight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Hold, Free, high));
            // Straight up along the side console first, outboard only when the pan is level with its top.
            var way = new Vector3(rail.x * Mathf.InverseLerp(Level, Outboard, high), rail.y, rail.z);
            Vector3 target = Vector3.Lerp(at, start + cabin.TransformDirection(way) * high, weight);
            var correction = Quaternion.Slerp(Quaternion.identity, cabin.rotation * axes * Quaternion.Inverse(shell.Orientation), weight);
            // Always from the uncorrected local pose. Every member is on its own branch, so the shift is applied once.
            foreach (var art in group)
                if (art.node && art.node.parent)
                    art.node.SetPositionAndRotation(target + correction * (art.World - at), correction * art.Orientation);
        }

        void End() { enabled = false; Destroy(this); }
        void OnDisable() { foreach (var art in group) art.Restore(); }
    }
}
