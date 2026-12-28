using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace YF23
{
    /// <summary>
    /// One pilot on one seat under one lid. The game does the ejection: Canopy throws the lid, .25 s later a new body
    /// (PilotDismounted) with the stock seat runs 1.5 m up a rail, then flies free, drops the seat and opens the parachute.
    /// This component makes the stock parts fit: the lid flies off as one body around its own mass centre, our seat rides on
    /// the native one along the modelled rails, and neither the lid nor the pilot pushes against our own hulls.
    /// It sits on the cockpit part, which can already have left the aircraft when the pilot goes.
    /// </summary>
    public sealed class PilotSeat : MonoBehaviour
    {
        internal const string LidNode = "YF23_Canopy", SeatNode = "YF23_Seat";
        // Origin of the flying lid, aircraft frame: volume centre of its hull (0, 1.021, 6.967) and 30 mm ahead of it. Canopy.cs pushes
        // at this point along its up axis, so the front rises first, away from the hinge at the rear, and the tail end clears the head rest.
        // The hull is made from the LOD2 mesh of the lid (Model.LidHull): work the centre out again when cabin_shell.py changes the lid.
        internal static readonly Vector3 LidCentre = new Vector3(0f, 1.021f, 6.997f);

        public Aircraft aircraft;
        public UnitPart cabin;
        public Canopy lid;
        public Transform seat;
        public Vector3 rail;                    // travel per metre of rise, cabin axes
        static bool hooked;

        internal static PilotSeat Configure(Aircraft a, UnitPart cockpit)
        {
            if (a.pilots.Length != 1) throw new InvalidOperationException("One pilot expected, donor has " + a.pilots.Length);
            var pilot = a.pilots[0];
            if (pilot.GetUnitPart() != cockpit || !pilot.HasEjectionSeat()) throw new InvalidOperationException("The donor pilot is not on an ejection seat in the cockpit part");
            if (!a.cockpitViewPoint.IsChildOf(pilot.transform)) throw new InvalidOperationException("The cockpit camera is not on the pilot");
            // The camera point rides on the head of the native figure, so aligning it puts the whole figure in its seat.
            pilot.transform.position += a.transform.TransformPoint(Cockpit.PilotEye) - a.cockpitViewPoint.position;
            var stock = pilot.transform.Find("EjectionSeat") ?? throw new InvalidOperationException("The donor seat is missing");
            stock.gameObject.SetActive(false);
            SeatedPose.Install(a, pilot, cockpit.transform);

            var rig = cockpit.gameObject.AddComponent<PilotSeat>();
            rig.aircraft = a; rig.cabin = cockpit;
            rig.lid = Lid(a, cockpit);
            rig.seat = Rigging.Node(SeatNode);
            var run = cockpit.transform.InverseTransformDirection(a.transform.TransformDirection(RigFrames.Row(SeatNode).slide));
            if (run.y < .5f) throw new InvalidOperationException("The seat rails do not point up");
            rig.rail = run / run.y;
            if (!hooked) { Hook(new Harmony("local.yf23.seat")); hooked = true; }
            return rig;
        }

        // Native carrier (Canopy, its collider) = the body that flies off, a child of the cockpit part in aircraft axes.
        // The hinge frame and its node with the art hang under it. Canopy.cs writes only the local angle of the node.
        static Canopy Lid(Aircraft a, UnitPart cockpit)
        {
            var all = a.GetComponentsInChildren<Canopy>(true);
            if (all.Length != 1) throw new InvalidOperationException("One canopy expected, donor has " + all.Length);
            var lid = all[0];
            var row = RigFrames.Row(LidNode);
            if (row.full <= 0f) throw new InvalidOperationException("The rear-hinged lid opens with a positive angle about an axis to port, the rig has " + row.full);
            var node = Rigging.Node(LidNode);
            var hinges = Fields.Get<Array>(lid, "canopyHinges");
            if (hinges.Length != 1) throw new InvalidOperationException("One canopy hinge expected, donor has " + hinges.Length);
            var body = lid.transform;
            body.SetParent(cockpit.transform, false);
            body.localScale = Vector3.one;
            body.SetPositionAndRotation(a.transform.TransformPoint(LidCentre), a.transform.rotation);
            node.parent.SetParent(body, true);
            var hinge = hinges.GetValue(0);
            Fields.Set(hinge, "transform", node);
            Fields.Set(hinge, "hingeAngle", row.full);
            Fields.Set(lid, "glassRenderers", Array.Empty<Renderer>());     // Weathering shows the cracks, for every aircraft and not only the own one
            Fields.Set(lid, "forcePosition", Vector3.zero);
            lid.ejectionTransform = body;
            lid.attachedPart = (AeroPart)cockpit;
            return lid;
        }

        /// <summary>The native release collider in the shape of our lid. Off until the lid flies.</summary>
        internal void Shape(Mesh hull)
        {
            if (!(lid.ejectionCollider is MeshCollider shell)) throw new InvalidOperationException("The donor lid has no mesh collider");
            shell.enabled = false;
            shell.sharedMesh = null; shell.convex = true; shell.isTrigger = false;
            shell.sharedMesh = hull;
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

        // Airborne only, on every client, in the same call that releases the lid. The native code switches the collider on at the
        // start of the next physics step; the pairs are taken out in the same step, before the solver sees them.
        void Arm() => enabled = true;
        void FixedUpdate()
        {
            if (lid && lid.ejectionCollider && !lid.ejectionCollider.enabled) return;
            enabled = false;
            if (lid) PassOwnHulls(lid.ejectionCollider);
        }

        void PassOwnHulls(Collider released)
        {
            if (!aircraft || !released || !released.enabled || !released.gameObject.activeInHierarchy || !aircraft.TryGetComponent<HullContacts>(out var hulls)) return;
            foreach (var hull in hulls.shapes)
                if (hull && hull != released && hull.enabled && hull.gameObject.activeInHierarchy &&
                    (hull is MeshCollider || hull is BoxCollider || hull is CapsuleCollider || hull is SphereCollider))
                    Physics.IgnoreCollision(released, hull);
        }

        static void Hook(Harmony harmony)
        {
            HarmonyMethod Own(string name) => new HarmonyMethod(typeof(PilotSeat), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(EjectionSeat), nameof(EjectionSeat.Fire)), prefix: Own(nameof(Launch)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(EjectionSeat), nameof(EjectionSeat.BailOut)), prefix: Own(nameof(StepOut)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PilotDismounted), nameof(PilotDismounted.SetCollidable)), postfix: Own(nameof(LeaveRail)));
        }

        static void HideStockShell(EjectionSeat native)
        {
            if (native.TryGetComponent<MeshRenderer>(out var renderer)) renderer.forceRenderingOff = true;
        }

        static void Launch(EjectionSeat __instance, UnitPart __0)
        {
            if (!__0 || !__0.TryGetComponent<PilotSeat>(out var rig)) return;
            HideStockShell(__instance);
            // The gate: never through a closed lid, also where the call for the lid came late. A lid that already flies ignores this.
            if (rig.lid && rig.lid.transform.IsChildOf(rig.transform)) rig.lid.Eject();
            var own = rig.seat;
            if (!own) return;
            // The new body stands exactly where the seated figure was. Our seat joins the native one, which keeps the particles,
            // the sound, the rail motion, the separation, the parachute and the clean-up. The guide beams stay on the bulkhead.
            rig.seat = null;
            own.SetParent(__instance.transform, true);
            Fields.Get<Transform>(__instance, "nozzle").localRotation = Quaternion.FromToRotation(Vector3.up, rig.rail);
            var pilot = __instance.GetComponentInParent<PilotDismounted>();
            if (pilot && pilot.rb && !pilot.rb.isKinematic && __0.rb) pilot.rb.velocity = __0.rb.GetPointVelocity(pilot.transform.position);
        }

        // A pilot who climbs out on the ground leaves the native seat in the cabin, where ours already stands.
        static void StepOut(EjectionSeat __instance)
        {
            var pilot = __instance.GetComponentInParent<PilotDismounted>();
            if (pilot && pilot.cockpitPart && pilot.cockpitPart.TryGetComponent<PilotSeat>(out _)) HideStockShell(__instance);
        }

        // At the end of the rail the native code turns on the body and seat colliders, inside our convex cabin hull.
        static void LeaveRail(PilotDismounted __instance, bool __0)
        {
            var part = __instance.cockpitPart;
            if (!__0 || !part || !part.TryGetComponent<PilotSeat>(out var rig)) return;
            foreach (var collider in __instance.GetComponentsInChildren<Collider>()) rig.PassOwnHulls(collider);
        }
    }

    /// <summary>
    /// The stock figure sits upright with its heels 1.13 m under the eye; the floor of this cabin is .93 m under it, over the nose
    /// wheel. Knees and elbows are bent once at build time so that the boots stand at the pedals and the hands lie on side
    /// stick and throttle. The Animator writes its seated pose every frame, so the ten local rotations are put back after it.
    /// </summary>
    public sealed class SeatedPose : MonoBehaviour
    {
        // Ankles and wrists in the aircraft frame, left then right, and where the joint between bends to.
        static readonly Vector3[] Ankle = { new Vector3(-.195f, .225f, 7.770f), new Vector3(.195f, .225f, 7.770f) };
        static readonly Vector3[] Wrist = { new Vector3(-.390f, .610f, 7.180f), new Vector3(.403f, .600f, 7.270f) };

        public Pilot pilot;
        public Renderer figure;
        public Transform[] bones;               // legs first
        public Quaternion[] turns;
        public int legs;

        internal static void Install(Aircraft a, Pilot pilot, Transform cabin)
        {
            Transform Bone(string name) => pilot.GetComponentsInChildren<Transform>(true).Single(t => t.name == name);
            var pose = pilot.gameObject.AddComponent<SeatedPose>();
            pose.pilot = pilot;
            pose.figure = pilot.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            var leg = new[] { "thigh_L", "shin_L", "foot_L", "thigh_R", "shin_R", "foot_R" };
            var arm = new[] { "upperarm_L", "forearm_L", "hand_L", "upperarm_R", "forearm_R", "hand_R" };
            pose.bones = leg.Concat(arm).Select(Bone).ToArray();
            pose.legs = leg.Length;
            for (int side = 0; side < 2; side++)
            {
                Bend(pose.bones, side * 3, a.transform.TransformPoint(Ankle[side]), a.transform.TransformDirection(new Vector3(side == 0 ? -.15f : .15f, 1f, .2f)));
                Bend(pose.bones, 6 + side * 3, a.transform.TransformPoint(Wrist[side]), a.transform.TransformDirection(new Vector3(side == 0 ? -.35f : .35f, -1f, -.5f)));
            }
            pose.turns = pose.bones.Select(b => b.localRotation).ToArray();
        }

        // Two bones, one target: the end keeps its direction in space, the joint moves towards the pole.
        static void Bend(Transform[] chain, int i, Vector3 target, Vector3 pole)
        {
            Transform root = chain[i], mid = chain[i + 1], end = chain[i + 2];
            var keep = end.rotation;
            float upper = Vector3.Distance(root.position, mid.position), lower = Vector3.Distance(mid.position, end.position);
            var way = target - root.position;
            float reach = way.magnitude;
            if (reach > upper + lower - .002f || reach < Mathf.Abs(upper - lower) + .002f)
                throw new InvalidOperationException($"The pilot cannot reach with {root.name}: {reach:0.000} m, bones {upper:0.000} + {lower:0.000}");
            way /= reach;
            pole = (pole - way * Vector3.Dot(pole, way)).normalized;
            float along = (upper * upper + reach * reach - lower * lower) / (2f * reach);
            var joint = root.position + way * along + pole * Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
            root.rotation = Quaternion.FromToRotation(mid.position - root.position, joint - root.position) * root.rotation;
            mid.rotation = Quaternion.FromToRotation(end.position - mid.position, target - mid.position) * mid.rotation;
            end.rotation = keep;
        }

        void LateUpdate()
        {
            if (!figure || !figure.isVisible) return;
            int n = pilot.dead ? legs : bones.Length;       // the arms of a dead pilot fall as the game wants
            for (int i = 0; i < n; i++) bones[i].localRotation = turns[i];
        }
    }
}
