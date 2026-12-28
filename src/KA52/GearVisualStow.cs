using UnityEngine;

namespace Ka52
{
    [DefaultExecutionOrder(4000)]
    public sealed class GearVisualStow : MonoBehaviour
    {
        public Transform bearing, nativeWheel, wheelArt, legArt;
        public Vector3 deployedArm, deployedAxleInWheel, stowedAxleInBearing, legInsetInBearing;
        public Quaternion deployedLegRotation;
        public float foldDegrees;

        internal static GearVisualStow Install(Transform hinge, Transform wheel, Transform aircraft,
                                                string owner, float side, float travel)
        {
            var stow = hinge.gameObject.AddComponent<GearVisualStow>();
            stow.bearing = hinge.parent;
            stow.nativeWheel = wheel;
            stow.foldDegrees = travel;
            stow.deployedArm = hinge.InverseTransformPoint(wheel.position);
            stow.wheelArt = Child(hinge, owner + "_visualWheel");
            stow.legArt = Child(hinge, owner + "_visualLeg");
            stow.wheelArt.SetPositionAndRotation(wheel.position, wheel.rotation);

            // Local Y follows the strut so the rendered linkage keeps its two
            // physical endpoints when the wheel compresses on its suspension.
            var arm = (wheel.position - hinge.position).normalized;
            stow.legArt.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(aircraft.forward, arm), arm);
            stow.deployedLegRotation = stow.legArt.localRotation;
            if (side != 0f)
            {
                stow.deployedAxleInWheel = wheel.InverseTransformDirection(aircraft.right * side);
                var flankNormal = aircraft.TransformDirection(new Vector3(side, -.08f, -.16f).normalized);
                stow.stowedAxleInBearing = stow.bearing.InverseTransformDirection(flankNormal);
                // The outboard face stays visible and the leg meets the inboard
                // side of the hub. The trunnion stays on its bearing.
                stow.legInsetInBearing = stow.bearing.InverseTransformDirection(aircraft.right * (-side * .080f));
            }
            return stow;
        }

        static Transform Child(Transform parent, string name)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }

        void LateUpdate()
        {
            // Native breakage carries the last visual pose with the loose hinge.
            if (!nativeWheel || transform.parent != bearing || !bearing) return;
            var rotation = nativeWheel.rotation;
            var target = nativeWheel.position;
            wheelArt.position = target;
            if (stowedAxleInBearing.sqrMagnitude > 0f)
            {
                float angle = Quaternion.Angle(Quaternion.identity, transform.localRotation);
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.2f * foldDegrees, foldDegrees, angle));
                var outward = nativeWheel.TransformDirection(deployedAxleInWheel);
                var normal = bearing.TransformDirection(stowedAxleInBearing);
                rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(outward, normal), blend) * rotation;
                target += bearing.TransformDirection(legInsetInBearing) * blend;
            }
            wheelArt.rotation = rotation;
            var arm = transform.InverseTransformPoint(target);
            legArt.localRotation = Quaternion.FromToRotation(deployedArm, arm) * deployedLegRotation;
            legArt.localScale = new Vector3(1f, arm.magnitude / deployedArm.magnitude, 1f);
        }
    }
}
