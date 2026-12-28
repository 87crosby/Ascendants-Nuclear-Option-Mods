// IL76DoorLogic (R0b): pure decisions of the Il-76 rear cargo doors (CargoRamp + Clamshell_L/R + CentreDoor) and the air-drop
// guard. No Unity or game types: compiled into the DLL and the logic test. Rear-only reduction of HC-74 0.6.0 HC74DoorLogic
// (no front ramp / visor / Rapid Dragon / pallets on the Il-76, U2).
//
// Gates (config [Doors] / [Airdrop]; R1a D34: defaults are the design's runtime.doors, generated into IL76Names.Door*):
//   ground  : weight on wheels (or radarAlt <= GroundRadarAlt) and speed <= GroundMaxSpeed (20 m/s, HC-74 auto-close speed).
//   air     : the air-drop envelope: IAS AirdropMinIas..AirdropMaxIas (Il-76 drop speeds 260-400 km/h = 72-111 m/s, REF), radarAlt >=
//             AirdropMinRadarAlt (100 m) and |AoA| <= AirdropMaxAoa (8 deg; drop AoA ~ 3-5 deg level flight).
//   close   : never while a released unit is inside the hold / ramp volume (HC-77 ground-unload fix); auto-close in flight when IAS >
//             AutoCloseIas (design auto_close_ms, 121), and on the ground when speed > GroundMaxSpeed.
//   toasts  : HC-74 0.6.0 HC74DoorGates texts ("Rear doors: OPEN" / "CLOSED", "too fast", "too low"); IL76DoorLogic.ToastFor.
using System;

namespace IL76Runtime
{
    public struct IL76DoorInputs
    {
        public bool WeightOnWheels;
        public float RadarAlt, Speed, Ias, AoaDeg;
        public bool UnitInside;
    }

    public sealed class IL76DoorSettings
    {
        public float GroundRadarAlt = 2f, GroundMaxSpeed = IL76Names.DoorGroundMaxMs;
        public float AirdropMinIas = IL76Names.DoorAirOpenMinMs, AirdropMaxIas = IL76Names.DoorAirOpenMaxMs, AirdropMinRadarAlt = IL76Names.DoorAirMinRadarAltM,
            AirdropMaxAoa = IL76Names.DoorAirMaxAoaDeg, AutoCloseIas = IL76Names.DoorAutoCloseMs;
    }

    public enum IL76DoorGate { Ok, GroundTooFast, AirTooSlow, AirTooFast, AirTooLow, AirAoa, NotFinite }

    public enum IL76DoorAction { None, Open, Close, Refused, CloseDeferred }

    public static class IL76DoorLogic
    {
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        public static bool OnGround(IL76DoorSettings s, in IL76DoorInputs i) => i.WeightOnWheels || (Finite(i.RadarAlt) && i.RadarAlt <= s.GroundRadarAlt);

        /// <summary>Air-drop envelope (also the in-flight door gate). Ok only when every value is finite and inside its band.</summary>
        public static IL76DoorGate AirdropGate(IL76DoorSettings s, in IL76DoorInputs i)
        {
            if (!Finite(i.Ias) || !Finite(i.RadarAlt) || !Finite(i.AoaDeg)) return IL76DoorGate.NotFinite;
            if (i.Ias < s.AirdropMinIas) return IL76DoorGate.AirTooSlow;
            if (i.Ias > s.AirdropMaxIas) return IL76DoorGate.AirTooFast;
            if (i.RadarAlt < s.AirdropMinRadarAlt) return IL76DoorGate.AirTooLow;
            if (Math.Abs(i.AoaDeg) > s.AirdropMaxAoa) return IL76DoorGate.AirAoa;
            return IL76DoorGate.Ok;
        }

        /// <summary>May the rear doors open now.</summary>
        public static IL76DoorGate CanOpen(IL76DoorSettings s, in IL76DoorInputs i)
        {
            if (OnGround(s, i))
            {
                if (!Finite(i.Speed)) return IL76DoorGate.NotFinite;
                return i.Speed <= s.GroundMaxSpeed ? IL76DoorGate.Ok : IL76DoorGate.GroundTooFast;
            }
            return AirdropGate(s, i);
        }

        /// <summary>Key press: open when closed and the gate passes; close when open unless a unit is inside (then deferred).</summary>
        public static IL76DoorAction Toggle(IL76DoorSettings s, in IL76DoorInputs i, bool open)
        {
            if (!open) return CanOpen(s, i) == IL76DoorGate.Ok ? IL76DoorAction.Open : IL76DoorAction.Refused;
            return i.UnitInside ? IL76DoorAction.CloseDeferred : IL76DoorAction.Close;
        }

        /// <summary>Automatic close of open doors (never with a unit inside; HC-77 ground-unload rule).</summary>
        public static bool AutoClose(IL76DoorSettings s, in IL76DoorInputs i, bool open)
        {
            if (!open || i.UnitInside) return false;
            if (OnGround(s, i)) return Finite(i.Speed) && i.Speed > s.GroundMaxSpeed;
            return Finite(i.Ias) && i.Ias > s.AutoCloseIas;
        }

        // ---- HC-74 0.6.0 toasts (HC74DoorGates; RV9): shown by IL76AircraftController.Toast on the local player's aircraft only.
        public const string ToastRearOpen = "Rear doors: OPEN", ToastRearClosed = "Rear doors: CLOSED";
        public const string ToastWaiting = "Doors: waiting for cargo";
        public const string ToastAutoCloseAir = "Rear doors: too fast (closing)", ToastAutoCloseGround = "Rear doors: closing (ground speed)";

        /// <summary>Refusal toast of a gate (HC-74 wording with the live limit), null for Ok.</summary>
        public static string ToastFor(IL76DoorSettings s, IL76DoorGate g)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            switch (g)
            {
                case IL76DoorGate.Ok: return null;
                case IL76DoorGate.GroundTooFast: return "Rear doors: too fast (ground speed > " + s.GroundMaxSpeed.ToString("0", c) + " m/s)";
                case IL76DoorGate.AirTooFast: return "Rear doors: too fast (IAS > " + s.AirdropMaxIas.ToString("0", c) + " m/s)";
                case IL76DoorGate.AirTooSlow: return "Rear doors: too slow (IAS < " + s.AirdropMinIas.ToString("0", c) + " m/s)";
                case IL76DoorGate.AirTooLow: return "Rear doors: too low (< " + s.AirdropMinRadarAlt.ToString("0", c) + " m AGL)";
                case IL76DoorGate.AirAoa: return "Rear doors: AoA too high (> " + s.AirdropMaxAoa.ToString("0", c) + " deg)";
                default: return "Rear doors: no air data";
            }
        }

        /// <summary>A cargo release (native MountedCargo.Fire) is allowed: on the ground with the ramp open, or inside the air-drop envelope.</summary>
        public static bool ReleaseAllowed(IL76DoorSettings s, in IL76DoorInputs i, bool rampOpen) =>
            rampOpen && (OnGround(s, i) ? (Finite(i.Speed) && i.Speed <= s.GroundMaxSpeed) : AirdropGate(s, i) == IL76DoorGate.Ok);

        /// <summary>HC-77 0.3.3 ground-unload fix: keep a server-owned ground vehicle awake (resetStationary) while it occupies the open /
        /// unlatched ramp, so native TryAttachToSurface cannot snap it through the ramp collider.</summary>
        public static bool ShouldKeepAwake(bool rampActive, bool vehicleEnabled, bool vehicleAlive, bool isServer, bool inside) =>
            rampActive && vehicleAlive && isServer && inside && vehicleEnabled;

        /// <summary>Hold / ramp volume in the aircraft root frame (x right, y up, z forward): |x| &lt;= HalfWidth + r, floor .. floor + height,
        /// from the ramp toe (z min) to the hold front (z max). Il-76 hold 3.45 W x 3.40 H, 20 m floor + ramp (brief s1).</summary>
        public static bool InsideHold(float x, float y, float z, float r, float halfWidth, float floorY, float height, float zAft, float zFront, float margin)
        {
            if (!Finite(x) || !Finite(y) || !Finite(z) || !Finite(r)) return false;
            return Math.Abs(x) - r < halfWidth + margin && y + r > floorY - 3f - margin && y - r < floorY + height + margin
                && z + r > zAft - margin && z - r < zFront + margin;
        }
    }
}
