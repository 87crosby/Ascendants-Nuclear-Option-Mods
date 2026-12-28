using UnityEngine;

namespace FS72
{
    // The native dismounted pilot carries its own seat. Suppress the installed
    // upholstery at actual departure, independently of camera and LOD selection.
    internal sealed class SeatVisibility : MonoBehaviour
    {
        public Pilot pilot;
        public MeshRenderer[] layers;

        void LateUpdate()
        {
            if (!pilot || !pilot.ejected) return;
            foreach (var layer in layers)
                if (layer) layer.forceRenderingOff = true;
            enabled = false;
        }
    }
}
