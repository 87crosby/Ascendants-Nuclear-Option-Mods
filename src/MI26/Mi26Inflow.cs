using UnityEngine;

namespace Mi26
{
    // RotorShaft.Awake sets rotorDiskArea = pi * bladeLength^2 (RotorShaft.cs:260), dropping the hinge offset.
    // Restore the real disc (pi * tipRadius^2) after Awake so inflow per unit tip speed matches the donor (DESIGN 3.1).
    [DefaultExecutionOrder(Mi26Constants.MainRotor.InflowFix.ExecutionOrder)]
    public sealed class Mi26Inflow : MonoBehaviour
    {
        public RotorShaft shaft;
        internal static float DiskArea => Mathf.PI * Mi26Constants.MainRotor.TipRadius * Mi26Constants.MainRotor.TipRadius;

        void Start()
        {
            if (!shaft) shaft = GetComponent<RotorShaft>();
            if (shaft) Fields.Set(shaft, "rotorDiskArea", DiskArea);
        }
    }
}
