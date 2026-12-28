using UnityEngine;

namespace Z11
{
    // Point the stabilised sight at the selected target. The yoke turns in
    // azimuth and carries the ball, which looks out through the slot of the drum.
    // The rim of the slot leaves little room above the horizon.
    public sealed class SightBall : MonoBehaviour
    {
        public Transform yoke, ball;
        public UnitPart part;
        Aircraft aircraft;
        float azimuth, elevation;

        void Start() => aircraft = GetComponentInParent<Aircraft>(true) ?? (part ? part.parentUnit as Aircraft : null);

        void LateUpdate()
        {
            if (!aircraft || aircraft.disabled || !part || part.IsDetached()) return;
            float wantAzimuth = 0f, wantElevation = 0f;
            var targets = aircraft.weaponManager ? aircraft.weaponManager.GetTargetList() : null;
            if (targets != null && targets.Count > 0 && targets[0])
            {
                var d = part.transform.InverseTransformDirection(targets[0].transform.position-yoke.position);
                if (d.sqrMagnitude > 1f)
                {
                    wantAzimuth = Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg;
                    wantElevation = Mathf.Clamp(-Mathf.Atan2(d.y,new Vector2(d.x,d.z).magnitude)*Mathf.Rad2Deg,-8f,80f);
                }
            }
            float step = 110f*Time.deltaTime;
            azimuth = Mathf.MoveTowardsAngle(azimuth,wantAzimuth,step);
            elevation = Mathf.MoveTowards(elevation,wantElevation,step);
            yoke.localRotation = Quaternion.AngleAxis(azimuth,Vector3.up);
            ball.localRotation = Quaternion.AngleAxis(elevation,Vector3.right);
        }
    }
}
