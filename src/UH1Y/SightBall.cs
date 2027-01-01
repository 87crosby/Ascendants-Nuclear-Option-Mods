using UnityEngine;

namespace UH1Y
{
    // Point the stabilised sight at the selected target. The yoke turns in
    // azimuth and carries the ball, which turns in elevation. The bearing ring
    // above it leaves no room to look above the horizon.
    public sealed class SightBall : MonoBehaviour
    {
        public Transform yoke, ball;
        public UnitPart part;
        public TargetDetector detector;
        Aircraft aircraft;
        float azimuth, elevation;

        void Start()
        {
            aircraft = GetComponentInParent<Aircraft>(true) ?? (part ? part.parentUnit as Aircraft : null);
            if(part)part.OnDetach += Detached;
        }
        void Detached(UnitPart _) { if(detector)detector.activated=false; }
        void OnDestroy() { if(part)part.OnDetach -= Detached; }

        void LateUpdate()
        {
            if (!aircraft || aircraft.disabled || !part || part.IsDetached()) return;
            float wantAzimuth = 0f, wantElevation = 0f;
            var targets = aircraft.weaponManager ? aircraft.weaponManager.GetTargetList() : null;
            if (targets != null && targets.Count > 0 && targets[0])
            {
                // The native optic frames the group centre when several contacts
                // are selected. Follow the same ray rather than the first unit.
                var aim = aircraft.targetCam ? aircraft.targetCam.GetCamMount() : null;
                var world = aim ? aim.forward * 100f : targets[0].transform.position-yoke.position;
                var d = part.transform.InverseTransformDirection(world);
                if (d.sqrMagnitude > 1f)
                {
                    wantAzimuth = Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg;
                    wantElevation = Mathf.Clamp(-Mathf.Atan2(d.y,new Vector2(d.x,d.z).magnitude)*Mathf.Rad2Deg,0f,90f);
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
