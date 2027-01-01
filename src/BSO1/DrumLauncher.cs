using UnityEngine;

namespace BSO1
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
            var drum = new GameObject("BSO1_Drum").transform;
            drum.SetParent(mount, false);
            return drum;
        }
        /// <summary>The timing was worked out for the fire interval the weapon has today. Say so if that ever changes.</summary>
        internal static void Verify(PackedMount spec, WeaponInfo info)
        {
            float needed = spec.TurnDelay + spec.Step / spec.TurnSpeed - spec.Delay;
            if (info.fireInterval < needed)
                Debug.LogError("[BSO-1] " + spec.Key + ": fire interval " + info.fireInterval + " s is shorter than the drum needs (" + needed + " s).");
        }
        internal static void Connect(MountedMissile round, Transform drum, PackedMount spec)
        {
            Fields.Set(round, "rotaryTransform", drum);
            Fields.Set(round, "rotaryDegrees", -spec.Step);
            Fields.Set(round, "rotarySpeed", spec.TurnSpeed);
            Fields.Set(round, "rotaryDelay", spec.TurnDelay);
        }
    }

    /// <summary>What holds the drum: a trunnion in the end wall of the bay and a yoke in the frame between the two stations. Drawn for a front station,
    /// turned round in a rear one. It does not turn with the drum.</summary>
    public sealed class DrumSupport : MonoBehaviour
    {
        void Awake()
        {
            var station = transform.parent ? transform.parent.parent : null;        // BSO1_Station_0..3 / mount / this
            if (station && (station.name.EndsWith("_1") || station.name.EndsWith("_3"))) transform.localRotation = Quaternion.Euler(0, 180, 0);
        }
    }
}
