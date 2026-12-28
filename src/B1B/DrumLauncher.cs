using UnityEngine;

namespace B1B
{
    /// <summary>
    /// Rotary launcher. Round k hangs at 6 o'clock after k steps, its root is turned with it so that "down" of the round is
    /// always away from the drum. The native rotary code turns the carrier one step after every launch; delay and speed
    /// come from the frame simulation in Source/pack_payloads.py (round gone before the drum moves, drum at rest before
    /// the next round moves, 30 to 144 frames a second).
    /// </summary>
    internal static class DrumLauncher
    {
        internal static Transform Carrier(Transform mount)
        {
            var drum = new GameObject("B1B_Drum").transform;
            drum.SetParent(mount, false);
            return drum;
        }
        /// <summary>The timing was worked out for the fire interval the weapon has today. Say so if that ever changes.</summary>
        internal static void Verify(PackedMount spec, WeaponInfo info)
        {
            float needed = spec.TurnDelay + spec.Step / spec.TurnSpeed - spec.Delay;
            if (info.fireInterval < needed)
                Debug.LogError("[B-1B] " + spec.Key + ": fire interval " + info.fireInterval + " s is shorter than the drum needs (" + needed + " s).");
        }
        internal static void Connect(MountedMissile round, Transform drum, PackedMount spec)
        {
            Fields.Set(round, "rotaryTransform", drum);
            Fields.Set(round, "rotaryDegrees", -spec.Step);
            Fields.Set(round, "rotarySpeed", spec.TurnSpeed);
            Fields.Set(round, "rotaryDelay", spec.TurnDelay);
        }
    }
}
