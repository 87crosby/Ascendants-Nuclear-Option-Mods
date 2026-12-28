using UnityEngine;

namespace Z9
{
    // LandingGear owns folding, steering, wheel spin and suspension travel. This poses the visible legs from it.
    // Every link hangs from the native hinge, so a leg torn off stays together and never stretches back to the aircraft.
    // The cylinder (Arm) swings with the hinge. The sliding tube (Piston) and the wheel move along the raked leg axis.
    // The jack keeps one end on the airframe: Strut is its cylinder, Axle is its rod.
    [DefaultExecutionOrder(-1000)]
    public sealed class GearVisuals : MonoBehaviour
    {
        public Transform bearing, nativeHub, nativeWheel, wheel, strut, piston, axle;
        // Hinge space with the leg down. The jack anchor is in the space of the fixed bearing.
        public Vector3 centre, up, slide, lug, jack;
        public Quaternion level;
        public float foldDegrees;
        public bool steered;

        static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent,false);
            return t;
        }

        internal static void Bind(Airframe frame, Transform root, string owner, Transform hinge, Transform hub, Transform nativeWheel, float foldDegrees)
        {
            var g = hinge.gameObject.AddComponent<GearVisuals>();
            bool nose = owner == "GearN";
            float side = owner == "GearL" ? -1f : 1f;
            Vector3 Local(Vector3 art) => hinge.InverseTransformPoint(frame.World(art));
            g.bearing = hinge.parent; g.nativeHub = hub; g.nativeWheel = nativeWheel;
            g.foldDegrees = foldDegrees; g.steered = nose;
            g.level = Quaternion.Inverse(hinge.rotation)*root.rotation;
            g.up = hinge.InverseTransformDirection(root.up);
            var axleArt = nose ? Dims.WheelN : Dims.Mirror(Dims.WheelR,side);
            var top = nose ? Dims.GearNose : Dims.Mirror(Dims.GearMain,side);
            // The main leg stands inboard of its wheel.
            var foot = nose ? axleArt : axleArt+Vector3.left*(side*.112f);
            g.centre = Local(axleArt);
            g.slide = hinge.InverseTransformDirection(root.TransformDirection((top-foot).normalized));
            g.lug = Local(top+(foot-top)*(nose ? .34f : .36f)+Vector3.back*(nose ? .045f : .055f));
            g.jack = g.bearing.InverseTransformPoint(frame.World(nose ? Dims.JackNose : Dims.Mirror(Dims.JackMain,side)));

            frame.links.Add(owner+".Arm",Child(hinge,owner+"_Arm"));
            frame.links.Add(owner+".Strut",g.strut = Child(hinge,owner+"_Strut"));
            frame.links.Add(owner+".Piston",g.piston = Child(hinge,owner+"_Piston"));
            frame.links.Add(owner+".Axle",g.axle = Child(hinge,owner+"_Axle"));
            g.wheel = Child(hinge,owner+"_Tyre");
            // The meshes are authored with the leg down under normal load.
            g.Pose(0f,0f,0f);
        }

        void Pose(float rise, float steer, float spin)
        {
            var turn = Quaternion.AngleAxis(steer,slide);
            var at = centre+slide*(rise/Vector3.Dot(slide,up));
            piston.localPosition = at;
            piston.localRotation = turn;
            wheel.localPosition = at;
            wheel.localRotation = turn*level*Quaternion.AngleAxis(spin,Vector3.right);
            var fixedEnd = transform.InverseTransformPoint(bearing.TransformPoint(jack));
            // Local X is the fold axis, square to the plane in which the jack swings.
            var along = Quaternion.LookRotation(lug-fixedEnd,Vector3.right);
            strut.localPosition = fixedEnd;
            strut.localRotation = along;
            axle.localPosition = lug;
            axle.localRotation = along;
        }

        void Pose()
        {
            // A broken leg keeps its last pose.
            if (!bearing || transform.parent != bearing || !nativeHub || !nativeWheel) return;
            float fold = Mathf.Clamp01(Quaternion.Angle(Quaternion.identity,transform.localRotation)/foldDegrees);
            // The leg shortens to its resting length as it folds, to fit the well.
            float rise = Vector3.Dot(transform.InverseTransformPoint(nativeHub.position)-centre,up)*(1f-Mathf.SmoothStep(0f,1f,fold*3f));
            float steer = steered ? Mathf.DeltaAngle(0f,nativeHub.localEulerAngles.y)*(1f-Mathf.SmoothStep(0f,1f,fold*3f)) : 0f;
            var roll = nativeWheel.localRotation;
            Pose(rise,steer,2f*Mathf.Atan2(roll.x,roll.w)*Mathf.Rad2Deg);
        }

        // The native suspension steps in FixedUpdate. Cover previews and spawning
        // too, before any late camera pass.
        void OnEnable() { if (wheel) Pose(); }
        void Update() => Pose();
        void LateUpdate() => Pose();
    }
}
