using UnityEngine;

namespace Z19
{
    /// <summary>
    /// The sensor turret under the nose follows the selected target: the yoke turns in azimuth and carries the ball, which
    /// turns in elevation. Without a target the windows look down into their parked pose, as on the parked aircraft.
    /// Only the picture moves. Camera and laser look out of the nose part itself.
    /// </summary>
    public sealed class SightBall : MonoBehaviour
    {
        // Elevation of the drawn windows (nose.py STOW) and the reach of the ball inside the yoke.
        const float Stowed = -78f, Highest = 12f, Rate = 110f;
        public Transform yoke, ball;
        public UnitPart part;
        public Aircraft aircraft;
        float azimuth, elevation = Stowed;

        void LateUpdate()
        {
            if (!aircraft || aircraft.disabled || !part || part.IsDetached()) return;
            float wantAzimuth = 0f, wantElevation = Stowed;
            var targets = aircraft.weaponManager ? aircraft.weaponManager.GetTargetList() : null;
            if (targets != null && targets.Count > 0 && targets[0])
            {
                var d = part.transform.InverseTransformDirection(targets[0].transform.position - yoke.position);
                if (d.sqrMagnitude > 1f)
                {
                    wantAzimuth = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                    wantElevation = Mathf.Clamp(Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, -90f, Highest);
                }
            }
            float step = Rate * Time.deltaTime;
            azimuth = Mathf.MoveTowardsAngle(azimuth, wantAzimuth, step);
            elevation = Mathf.MoveTowards(elevation, wantElevation, step);
            yoke.localRotation = Quaternion.AngleAxis(azimuth, Vector3.up);
            ball.localRotation = Quaternion.AngleAxis(Stowed - elevation, Vector3.right);
        }
    }
}
