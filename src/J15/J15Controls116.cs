using System;
using UnityEngine;

namespace J15.Runtime
{
    // Purely visual followers. The original Cockpit owns both native pivots.
    // All three meshes in each family follow one pose even during LOD changes.
    internal sealed class J15Controls116 : MonoBehaviour
    {
        static readonly string[] Family = {
            "Cockpit116_GearLever", "Cockpit116_PedalL", "Cockpit116_PedalR",
            "Cockpit116_ToeL", "Cockpit116_ToeR", "Cockpit108_Throttle"
        };
        // StaticLOD's local axes are the cockpit axes. Its origin in the
        // aircraft is (0,.65,5.8). Selector axle at (-323, -166, 4) mm in the J-15 panel frame.
        static readonly Vector3 GearPivot = new Vector3(-.323f, -.24423f, .43907f);
        static readonly Vector3 ToePivot = new Vector3(0, -.536f, .613f);
        readonly Transform[] moving = new Transform[6 * 3];
        Aircraft owner;
        Transform throttlePivot;
        float selector;
        bool bound;

        internal static void Bind(Aircraft a)
        {
            if (!Plugin.Owned(a) || !a.cockpit) return;
            try
            {
                var driver = a.GetComponent<J15Controls116>() ?? a.gameObject.AddComponent<J15Controls116>();
                if (driver.bound && driver.moving[0] && driver.throttlePivot) return;
                driver.Setup(a);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Cockpit controls unavailable, native controls retained. " + e);
            }
        }

        void Setup(Aircraft a)
        {
            bound = false;
            Array.Clear(moving, 0, moving.Length);
            throttlePivot = null;
            var cockpit = a.cockpit.transform;
            Transform visuals = cockpit.Find("J15_Visual_cockpit/Cockpit108_StaticLOD");
            throttlePivot = cockpit.Find("J15_ThrottlePivot");
            var throttle = throttlePivot ? throttlePivot.Find("Cockpit108_ThrottleLOD") : null;
            if (!visuals || !throttle) return;
            for (int slot = 0; slot < Family.Length; slot++)
            for (int lod = 0; lod < 3; lod++)
            {
                var parent = slot == 5 ? throttle : visuals;
                string suffix = lod == 0 ? "" : "__J15_LOD" + lod;
                Transform t = parent.Find(Family[slot] + suffix);
                if (!t)
                {
                    if (slot != 0 || lod != 0)
                        Plugin.Log.LogWarning("Missing J-15 cockpit control " + Family[slot] + suffix);
                    return;  // Older bundles keep the native pivot animations.
                }
                moving[slot*3+lod] = t;
            }
            owner = a;
            selector = GearUp(a) ? 1f : 0f;
            bound = true;
            LateUpdate();
        }

        static bool GearUp(Aircraft a)
        {
            var state = a.gearState;
            return state == LandingGear.GearState.Retracting || state == LandingGear.GearState.LockedRetracted
                || (state == LandingGear.GearState.Uninitialized && !a.gearDeployed);
        }

        void Pose(int slot, Vector3 offset, Quaternion rotation)
        {
            for (int i = slot * 3; i < slot * 3 + 3; i++)
            {
                var t = moving[i];
                if (!t) continue;
                t.localPosition = offset;
                t.localRotation = rotation;
            }
        }

        void LateUpdate()
        {
            if (!bound || !owner || !owner.cockpit || !throttlePivot) return;
            var inputs = owner.GetInputs();
            if (inputs == null) return;
            float yaw = Mathf.Clamp(inputs.yaw, -1f, 1f);
            float brake = Mathf.Clamp01(inputs.brake);
            float throttle = Mathf.Clamp01(inputs.throttle);
            if (float.IsNaN(yaw) || float.IsNaN(brake) || float.IsNaN(throttle)) return;

            // The short selector throw follows the commanded direction. Gear
            // locks are indicated separately by the cockpit annunciators.
            selector = Mathf.MoveTowards(selector, GearUp(owner) ? 1f : 0f, 6f * Time.deltaTime);
            Quaternion gear = Quaternion.AngleAxis(46f * selector, Vector3.right);
            Pose(0, GearPivot - gear * GearPivot, gear);
            Vector3 travel = Vector3.forward * (.039f * yaw);
            Pose(1, -travel, Quaternion.identity);
            Pose(2, travel, Quaternion.identity);
            // The game reports one wheel-brake axis. Both toe pads pivot
            // about their common hinge height on their respective carriages.
            Quaternion toe = Quaternion.AngleAxis(13f * brake, Vector3.right);
            Vector3 arc = ToePivot - toe * ToePivot;
            Pose(3, arc - travel, toe);
            Pose(4, arc + travel, toe);
            // Apply the carriage translation in console space, compensating
            // for the native rotation already applied by Cockpit.
            Vector3 slide = new Vector3(0f, -.006f * throttle, .122f * throttle);
            Pose(5, Quaternion.Inverse(throttlePivot.localRotation) * slide, Quaternion.identity);
        }
    }
}
