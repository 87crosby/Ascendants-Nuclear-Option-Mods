// HC77DroneBayLogic (round R8, game 0.35): pure decisions of HC77DroneBay. No Unity or game types: compiled into the DLL and into the T1 tests.
// The drones are the game's own Q-4D mounts (WeaponMount UCAV1_internal_A2A / UCAV1_internal_A2G, one MountedUnit each), two side by side per
// bay. The C-75 drops them through belly doors; this aircraft has none, so they leave over the open rear ramp: straight back along the hold,
// then towards the centre line (the rear opening narrows from 3.3 to 2.1 m half width) and 0.45 m down over the lowered ramp (the tail
// cone's lower lip is as high as the folded wing tips).
// Folded drone measured from the game's prefab: 2.93 m wide, 2.18 m high, 9.02 m long, 0.65 to 2.83 m above its hardpoint;
// the places are therefore 0.55 m under the floor line (as on the HC-74), so the drone rests 0.1 m above the floor. Path checked against
// the aircraft's drawn parts (rounds/R8-brief.md): 0.22 m to the hold, 0.46 m to the ramp side walls, 0.65 m above the ramp, 0.15 m between two
// neighbours.
// Frame: metres aft of the ramp hinge along the hold ("aft"), x to starboard, y up from the drone's hardpoint.
using System;
using System.Collections.Generic;

namespace HC77Runtime.Logic
{
    /// <summary>The way of one drone from its bay to the release point behind the ramp.</summary>
    public static class HC77DronePath
    {
        /// <summary>Sideways shift to the centre line: from / to (m aft of the hinge).</summary>
        public const float ShiftFrom = 1.6f, ShiftTo = 10.6f;
        /// <summary>Dip over the lowered ramp: from / to (m aft of the hinge) and depth (m).</summary>
        public const float DipFrom = 4.6f, DipTo = 10.6f, DipM = 0.45f;
        /// <summary>Release point of the drone's centre (m aft of the hinge): its nose is 0.5 m behind the ramp end.</summary>
        public const float ReleaseAft = 17.2f;
        /// <summary>Speed along the path (m/s) and the look-ahead of the steering (m).</summary>
        public const float SpeedMps = 8f, LookAheadM = 0.5f;

        static float Smooth(float t) { t = t < 0f ? 0f : t > 1f ? 1f : t; return t * t * (3f - 2f * t); }

        /// <summary>Sideways position (m) of a drone whose bay is at slotX, when its centre is at aft.</summary>
        public static float X(float slotX, float aft) => slotX * (1f - Smooth((aft - ShiftFrom) / (ShiftTo - ShiftFrom)));

        /// <summary>Height change (m, down is negative) against the bay position.</summary>
        public static float Y(float aft) => -DipM * Smooth((aft - DipFrom) / (DipTo - DipFrom));

        /// <summary>Path length (m) from the bay to the release point: the native rail length.</summary>
        public static float Length(float slotX, float slotAft)
        {
            const float step = 0.05f;
            float len = 0f, x = X(slotX, slotAft), y = Y(slotAft);
            for (float a = slotAft; a < ReleaseAft;)
            {
                float b = Math.Min(a + step, ReleaseAft), nx = X(slotX, b), ny = Y(b);
                len += (float)Math.Sqrt((b - a) * (b - a) + (nx - x) * (nx - x) + (ny - y) * (ny - y));
                a = b; x = nx; y = ny;
            }
            return len;
        }

        /// <summary>Unit direction (x starboard, y up, aft) from the present position towards the path half a metre further on: follows the
        /// curve and takes back what the frame time adds.</summary>
        public static void Direction(float slotX, float x, float y, float aft, out float dx, out float dy, out float dAft)
        {
            float a = aft + LookAheadM;
            dx = X(slotX, a) - x; dy = Y(a) - y; dAft = LookAheadM;
            float n = (float)Math.Sqrt(dx * dx + dy * dy + dAft * dAft);
            dx /= n; dy /= n; dAft /= n;
        }
    }

    public enum HC77DroneState { Stowed, Sliding, Gone }

    /// <summary>One drone place: id (the mount), sideways position and distance aft of the hinge (negative = in the hold).</summary>
    public struct HC77DroneSlot
    {
        public int Id;
        public float X, Aft;
        public HC77DroneState State;
    }

    public struct HC77DroneInputs
    {
        public bool OnGround, LandingLatched, RampOpen;
        public float RadarAlt, Ias;
        public double Now, LastRelease;
    }

    public enum HC77DroneVerdict { Release, OpenRamp, Wait, Refuse }

    public static class HC77DroneRules
    {
        /// <summary>The game locks a new drone's flight controls for 4 s (MountedUnit.RailLaunch): in free fall that is 78 m; with the carrier's
        /// sink rate and the pull-out 200 m is the lowest release.</summary>
        public const float MinRadarAlt = 200f;
        /// <summary>The Q-4D stalls at 72 m/s (260 km/h).</summary>
        public const float MinIas = 80f;
        /// <summary>Time between two releases (s): the wings of the first unfold in 2 s and it is a full length behind.</summary>
        public const float IntervalS = 3f;
        /// <summary>A press waits this long for the ramp (s); then it is dropped.</summary>
        public const float RampWaitS = 15f;
        /// <summary>The ramp is held this long after the last drone has left (s), and this long for the next press while drones are left: above
        /// 135 m/s the automatic close would otherwise shut and re-open it between two drones.</summary>
        public const float ClearS = 1.5f, NextS = 8f;
        public static float HoldAfter(int stowed) => stowed > 0 ? NextS : ClearS;

        public const string ToastGround = "Drones: in flight only", ToastLatched = "Drones: rear doors closed for landing",
            ToastOrder = "Drones: release the rear ones first", ToastOpening = "Drones: opening rear ramp", ToastNext = "Drones: next one when the ramp is clear", ToastTimeout = "Drones: rear ramp did not open";

        public static HC77DroneVerdict Check(IReadOnlyList<HC77DroneSlot> slots, int next, in HC77DroneInputs i, out string reason)
        {
            reason = null;
            int k = -1;
            for (int n = 0; n < slots.Count; n++) if (slots[n].Id == next) k = n;
            if (k < 0 || slots[k].State != HC77DroneState.Stowed) return HC77DroneVerdict.Wait;
            if (i.OnGround) { reason = ToastGround; return HC77DroneVerdict.Refuse; }
            if (i.LandingLatched) { reason = ToastLatched; return HC77DroneVerdict.Refuse; }
            if (i.RadarAlt < MinRadarAlt) { reason = $"Drones: too low (< {MinRadarAlt:0} m AGL)"; return HC77DroneVerdict.Refuse; }
            if (i.Ias < MinIas) { reason = $"Drones: too slow (IAS < {MinIas:0} m/s)"; return HC77DroneVerdict.Refuse; }
            // another station can hold a drone behind this one on the same side (air-to-air and air-to-ground drones are two stations)
            for (int n = 0; n < slots.Count; n++)
                if (n != k && slots[n].State == HC77DroneState.Stowed && slots[n].X * slots[k].X > 0f && slots[n].Aft > slots[k].Aft + 1f)
                { reason = ToastOrder; return HC77DroneVerdict.Refuse; }
            if (i.Now - i.LastRelease < IntervalS) return HC77DroneVerdict.Wait;
            if (i.RampOpen) return HC77DroneVerdict.Release;
            // No speed limit, as for cargo drops and on the C-75: the game's AI flies its drone runs at full throttle, and the 125 m/s of
            // HC77DoorGates.CanOpenRear belong to the door key. While a drone slides the game keeps the ramp in its opening state.
            reason = ToastOpening;
            for (int n = 0; n < slots.Count; n++) if (slots[n].State == HC77DroneState.Sliding) reason = ToastNext;
            return HC77DroneVerdict.OpenRamp;
        }

        /// <summary>Firing order inside a station: rearmost first, then port before starboard. The native sort goes by the distance from the
        /// aircraft's origin, which would take the forward bay before the middle one.</summary>
        public static int Compare(float aftA, float xA, float aftB, float xB)
        {
            if (Math.Abs(aftA - aftB) > 1f) return aftB.CompareTo(aftA);
            return xA.CompareTo(xB);
        }
    }
}

namespace HC77Runtime.Logic
{
    /// <summary>The three drone bays. Game 0.35 carries all cargo in one hold (hardpoint set 0), so the old cargo bays 2, 3 and 4 (sets 1, 2, 3; each still
    /// has its floor part and the rear doors) are free: two drones side by side fit in each. Bay 1 is too narrow.</summary>
    public static class HC77DroneLayout
    {
        public struct Bay
        {
            public int Set; public string Name;
            /// <summary>Hardpoint sets that share the room or the way out: cargo holds 0 and 10, the nose hold 4 (bays 1 and 2 only) and the pallets 6 to 9.</summary>
            public byte[] Not;
        }

        /// <summary>Half the distance between two drones (m): 0.36 m between the folded wings, 0.2 m to the hold walls.</summary>
        public const float SideM = 1.65f;
        /// <summary>The game's mount holds the drone 0.65 m over its hardpoint: the places are this much lower than the old cargo hardpoint (m).</summary>
        public const float DownM = 0.55f;
        public const int Sets = 11;
        /// <summary>HardpointIndex of the first drone place: the aircraft's own hardpoints have 0 to 10.</summary>
        public const int FirstIndex = 11;
        public static readonly string[] Mounts = { "UCAV1_internal_A2A", "UCAV1_internal_A2G" };
        public static readonly string[] Presets = { "Drones: air combat (6 x Q-4D)", "Drones: ground attack (6 x Q-4D)" };

        public static readonly Bay[] Bays =
        {
            new Bay { Set = 1, Name = "Drone Bay Front (2 x Q-4D)", Not = new byte[] { 0, 4, 6, 7, 8, 9, 10 } },
            new Bay { Set = 2, Name = "Drone Bay Middle (2 x Q-4D)", Not = new byte[] { 0, 6, 7, 8, 9, 10 } },
            new Bay { Set = 3, Name = "Drone Bay Rear (2 x Q-4D)", Not = new byte[] { 0, 6, 7, 8, 9, 10 } },
        };
    }
}
