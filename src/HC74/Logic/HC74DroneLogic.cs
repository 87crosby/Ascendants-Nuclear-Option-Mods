// HC74DroneLogic: numbers of the drone release (HC74Drones). Unity z = 33.0042 - station; the lip of the open ramp is at station 63.88 (z -30.88).
using System;

namespace HC74Runtime.Logic
{
    public static class HC74DroneLogic
    {
        public const float LipZ = -30.88f;
        /// <summary>The folded drone is 9.05 m long (nose +4.53, tail -4.52 from its origin) and 2.94 m wide.</summary>
        public const float HalfLength = 4.53f;
        /// <summary>Origin of the drone at the release: nose 1 m behind the lip.</summary>
        public const float ReleaseZ = LipZ - HalfLength - 1f;
        public const float MaxSpeed = 8f, Acceleration = 2.5f;
        /// <summary>Doors-ready time on a peer that does not simulate the aircraft (worst value of the doors table, 2.62 s, rounded up).</summary>
        public const float RemoteDoorDelay = 3f;
        public const float GiveUpAfter = 15f;

        public static float NextSpeed(float speed, float dt) => Math.Min(MaxSpeed, speed + Acceleration * dt);
        public static float RailLength(float z) => Math.Max(0f, z - ReleaseZ);
        /// <summary>WeaponStation sorts by rising priority: the lowest z (furthest aft) fires first.</summary>
        public static int Priority(float z) => (int)Math.Round((z - ReleaseZ) * 10f);
        /// <summary>A load at <paramref name="other"/> lies between a load at <paramref name="mine"/> and the ramp.</summary>
        public static bool InTheWay(float mine, float other) => other < mine - 1f;
        /// <summary>Seconds from the open doors to the release for a drone that starts at z.</summary>
        public static float RailSeconds(float z)
        {
            float s = RailLength(z), up = MaxSpeed * MaxSpeed / (2f * Acceleration);
            return s < up ? (float)Math.Sqrt(2f * s / Acceleration) : MaxSpeed / Acceleration + (s - up) / MaxSpeed;
        }
    }
}
