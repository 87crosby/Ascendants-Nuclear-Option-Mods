using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    /// <summary>Puts the game's target camera where the own hull does not hide the selected target: under the nose, and under the tail for
    /// targets behind. The game creates its camera on these mounts when the aircraft's owner starts.</summary>
    [HarmonyPatch(typeof(TargetCam), nameof(TargetCam.Initialize))]
    static class TargetCameraPlaces
    {
        // Aircraft frame, metres.
        static readonly Vector3 Front = new Vector3(0f, -.35f, 12.5f), Rear = new Vector3(0f, -.55f, -31f);

        static void Prefix(TargetCam __instance, UnitPart ___attachedPart, Transform ___camMountForward, Transform ___camMountRear)
        {
            var aircraft = ___attachedPart ? ___attachedPart.parentUnit as Aircraft : null;
            if (!aircraft || !aircraft.definition || aircraft.definition.jsonKey != "TU95") return;
            if (___camMountForward) ___camMountForward.position = aircraft.transform.TransformPoint(Front);
            if (___camMountRear && ___camMountRear != ___camMountForward) ___camMountRear.position = aircraft.transform.TransformPoint(Rear);
        }
    }
}
