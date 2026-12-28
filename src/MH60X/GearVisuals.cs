using UnityEngine;

namespace MH60X
{
    // LandingGear owns steering, wheel spin and suspension travel. Only the four
    // visual links are posed here. All of them hang from the breakaway hinge, so
    // a leg torn off stays together and never stretches back to the aircraft.
    [DefaultExecutionOrder(-1000)]
    public sealed class GearVisuals : MonoBehaviour
    {
        public Transform wheel, arm, strut, piston, axle;
        public bool tail;
        // Fixed pins in hinge space. The lug rides with the hub on the main legs
        // and with the swinging fork on the tail leg.
        public Vector3 pin, top, knee, lug;
        public float armLength;

        static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent,false);
            return t;
        }

        internal static void Bind(Airframe frame, Transform root, string owner, Transform hinge, Transform wheel)
        {
            var g = hinge.gameObject.AddComponent<GearVisuals>();
            g.wheel = wheel;
            g.tail = owner == "GearN";
            float side = owner == "GearL" ? -1f : 1f;
            Vector3 Local(Vector3 art) => hinge.InverseTransformPoint(frame.World(art));

            // Authored ground stance. The meshes bind to these poses, then follow
            // the unloaded or compressed hub.
            var hub = g.tail ? new Vector3(0f,.20f,-7.43f) : new Vector3(side*1.35f,.33f,1.38f);
            g.knee = g.tail ? Vector3.zero : new Vector3(-side*.165f,0f,0f);
            g.pin = Local(g.tail ? new Vector3(0f,.86f,-7.09f) : new Vector3(side*1.17f,.76f,2.42f));
            g.top = Local(g.tail ? new Vector3(0f,.88f,-7.39f) : new Vector3(side*1.215f,1.12f,1.22f));
            foreach (var motion in new[] { "Arm", "Strut", "Piston", "Axle" })
            {
                var node = Child(hinge,owner+"_"+motion);
                frame.links.Add(owner+"."+motion,node);
                if (motion == "Arm") g.arm = node;
                else if (motion == "Strut") g.strut = node;
                else if (motion == "Piston") g.piston = node;
                else g.axle = node;
            }
            var centre = Local(hub);
            g.armLength = (centre+g.knee-g.pin).magnitude;
            if (g.tail)
            {
                // Lower eye of the damper, on the fork 42 percent up from the hub.
                g.Fork(centre,Vector3.right);
                g.lug = Quaternion.Inverse(g.arm.localRotation)*(Local(new Vector3(0f,.5072f,-7.3072f))-g.pin);
            }
            else g.lug = new Vector3(-side*.145f,.115f,0f);
            g.Pose(centre,Vector3.right);
        }

        // Read the spin axis, not the wheel's rolling direction. This includes the
        // mirrored donor hub on the right. The native hub moves straight up and
        // down. The wheel hangs on a trailing arm, so carry it along the true arc.
        void HubPose(out Vector3 centre, out Vector3 axis)
        {
            centre = Vector3.zero;
            axis = wheel.localRotation*Vector3.right;
            for (var p=wheel.parent; p && p!=transform; p=p.parent)
            {
                var scale = p.localScale;
                centre = p.localPosition + p.localRotation*Vector3.Scale(scale,centre);
                axis = p.localRotation*Vector3.Scale(scale,axis);
            }
            if (axis.x < 0f) axis = -axis;
            var end = centre+knee-pin;
            float run = armLength*armLength-end.x*end.x-end.y*end.y;
            if (run > 1e-4f) centre.z -= end.z+Mathf.Sqrt(run);
        }

        void Fork(Vector3 centre, Vector3 axis)
        {
            var span = centre+knee-pin;
            // The tail fork twists about its own length to stay square to a
            // steered wheel. The main beams only swing.
            arm.localPosition = pin;
            arm.localRotation = Quaternion.LookRotation(span,Vector3.Cross(span,tail ? axis : Vector3.right));
            arm.localScale = new Vector3(1f,1f,span.magnitude/armLength);
        }

        void Pose(Vector3 centre, Vector3 axis)
        {
            Fork(centre,axis);
            axle.localPosition = centre;
            axle.localRotation = Quaternion.FromToRotation(Vector3.right,axis);
            var end = tail ? pin+arm.localRotation*Vector3.Scale(arm.localScale,lug) : centre+lug;
            strut.localPosition = top;
            strut.localRotation = Quaternion.LookRotation(end-top,Vector3.right);
            piston.localPosition = end;
            piston.localRotation = Quaternion.LookRotation(top-end,Vector3.right);
        }

        void Pose()
        {
            if (!wheel || !wheel.IsChildOf(transform)) return;
            HubPose(out var centre,out var axis);
            wheel.position = transform.TransformPoint(centre);
            Pose(centre,axis);
        }

        // The native suspension steps in FixedUpdate. Cover previews and spawning
        // too, before any late camera pass.
        void OnEnable() => Pose();
        void Update() => Pose();
        void LateUpdate() => Pose();
    }
}
