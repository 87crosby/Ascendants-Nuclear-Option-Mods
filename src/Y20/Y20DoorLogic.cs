// Y20DoorLogic (R0b): pure decisions of the Y-20 rear cargo doors (CargoRamp + Clamshell_L/R + CentreDoor) and the air-drop
// guard. No Unity or game types: compiled into the DLL and the logic test. Rear-only reduction of HC-74 0.6.0 HC74DoorLogic
// (no front ramp / visor / Rapid Dragon / pallets on the Y-20, U2).
//
// Gates (config [Doors] / [Airdrop]; R1a D34: defaults are the design's runtime.doors, generated into Y20Names.Door*):
//   ground  : weight on wheels (or radarAlt <= GroundRadarAlt) and speed <= GroundMaxSpeed (20 m/s, HC-74 auto-close speed).
//   air     : the air-drop envelope: IAS AirdropMinIas..AirdropMaxIas (Y-20 drop speeds 260-400 km/h = 72-111 m/s, REF), radarAlt >=
//             AirdropMinRadarAlt (100 m) and |AoA| <= AirdropMaxAoa (8 deg; drop AoA ~ 3-5 deg level flight).
//   close   : never while a released unit is inside the hold / ramp volume (HC-77 ground-unload fix); auto-close in flight when IAS >
//             AutoCloseIas (design auto_close_ms, 121), and on the ground when speed > GroundMaxSpeed.
//   toasts  : HC-74 0.6.0 HC74DoorGates texts ("Rear doors: OPEN" / "CLOSED", "too fast", "too low"); Y20DoorLogic.ToastFor.
using System;

namespace Y20Runtime
{
    public struct Y20DoorInputs
    {
        public bool WeightOnWheels;
        public float RadarAlt, Speed, Ias, AoaDeg;
        public bool UnitInside;
    }

    public sealed class Y20DoorSettings
    {
        public float GroundRadarAlt = 2f, GroundMaxSpeed = Y20Names.DoorGroundMaxMs;
        public float AirdropMinIas = Y20Names.DoorAirOpenMinMs, AirdropMaxIas = Y20Names.DoorAirOpenMaxMs, AirdropMinRadarAlt = Y20Names.DoorAirMinRadarAltM,
            AirdropMaxAoa = Y20Names.DoorAirMaxAoaDeg, AutoCloseIas = Y20Names.DoorAutoCloseMs;
    }

    public enum Y20DoorGate { Ok, GroundTooFast, AirTooSlow, AirTooFast, AirTooLow, AirAoa, NotFinite }

    public enum Y20DoorAction { None, Open, Close, Refused, CloseDeferred }

    public static class Y20DoorLogic
    {
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        public static bool OnGround(Y20DoorSettings s, in Y20DoorInputs i) => i.WeightOnWheels || (Finite(i.RadarAlt) && i.RadarAlt <= s.GroundRadarAlt);

        /// <summary>Air-drop envelope (also the in-flight door gate). Ok only when every value is finite and inside its band.</summary>
        public static Y20DoorGate AirdropGate(Y20DoorSettings s, in Y20DoorInputs i)
        {
            if (!Finite(i.Ias) || !Finite(i.RadarAlt) || !Finite(i.AoaDeg)) return Y20DoorGate.NotFinite;
            if (i.Ias < s.AirdropMinIas) return Y20DoorGate.AirTooSlow;
            if (i.Ias > s.AirdropMaxIas) return Y20DoorGate.AirTooFast;
            if (i.RadarAlt < s.AirdropMinRadarAlt) return Y20DoorGate.AirTooLow;
            if (Math.Abs(i.AoaDeg) > s.AirdropMaxAoa) return Y20DoorGate.AirAoa;
            return Y20DoorGate.Ok;
        }

        /// <summary>May the rear doors open now.</summary>
        public static Y20DoorGate CanOpen(Y20DoorSettings s, in Y20DoorInputs i)
        {
            if (OnGround(s, i))
            {
                if (!Finite(i.Speed)) return Y20DoorGate.NotFinite;
                return i.Speed <= s.GroundMaxSpeed ? Y20DoorGate.Ok : Y20DoorGate.GroundTooFast;
            }
            return AirdropGate(s, i);
        }

        /// <summary>Key press: open when closed and the gate passes; close when open unless a unit is inside (then deferred).</summary>
        public static Y20DoorAction Toggle(Y20DoorSettings s, in Y20DoorInputs i, bool open)
        {
            if (!open) return CanOpen(s, i) == Y20DoorGate.Ok ? Y20DoorAction.Open : Y20DoorAction.Refused;
            return i.UnitInside ? Y20DoorAction.CloseDeferred : Y20DoorAction.Close;
        }

        /// <summary>Automatic close of open doors (never with a unit inside; HC-77 ground-unload rule).</summary>
        public static bool AutoClose(Y20DoorSettings s, in Y20DoorInputs i, bool open)
        {
            if (!open || i.UnitInside) return false;
            if (OnGround(s, i)) return Finite(i.Speed) && i.Speed > s.GroundMaxSpeed;
            return Finite(i.Ias) && i.Ias > s.AutoCloseIas;
        }

        // ---- HC-74 0.6.0 toasts (HC74DoorGates; RV9): shown by Y20AircraftController.Toast on the local player's aircraft only.
        public const string ToastRearOpen = "Rear doors: OPEN", ToastRearClosed = "Rear doors: CLOSED";
        public const string ToastWaiting = "Doors: waiting for cargo";
        public const string ToastAutoCloseAir = "Rear doors: too fast (closing)", ToastAutoCloseGround = "Rear doors: closing (ground speed)";

        /// <summary>Refusal toast of a gate (HC-74 wording with the live limit), null for Ok.</summary>
        public static string ToastFor(Y20DoorSettings s, Y20DoorGate g)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            switch (g)
            {
                case Y20DoorGate.Ok: return null;
                case Y20DoorGate.GroundTooFast: return "Rear doors: too fast (ground speed > " + s.GroundMaxSpeed.ToString("0", c) + " m/s)";
                case Y20DoorGate.AirTooFast: return "Rear doors: too fast (IAS > " + s.AirdropMaxIas.ToString("0", c) + " m/s)";
                case Y20DoorGate.AirTooSlow: return "Rear doors: too slow (IAS < " + s.AirdropMinIas.ToString("0", c) + " m/s)";
                case Y20DoorGate.AirTooLow: return "Rear doors: too low (< " + s.AirdropMinRadarAlt.ToString("0", c) + " m AGL)";
                case Y20DoorGate.AirAoa: return "Rear doors: AoA too high (> " + s.AirdropMaxAoa.ToString("0", c) + " deg)";
                default: return "Rear doors: no air data";
            }
        }

        /// <summary>A cargo release (native UnitCargo.Fire) is allowed: on the ground with the ramp open, or inside the air-drop envelope.</summary>
        public static bool ReleaseAllowed(Y20DoorSettings s, in Y20DoorInputs i, bool rampOpen) =>
            rampOpen && (OnGround(s, i) ? (Finite(i.Speed) && i.Speed <= s.GroundMaxSpeed) : AirdropGate(s, i) == Y20DoorGate.Ok);

        /// <summary>HC-77 0.3.3 ground-unload fix: keep a server-owned ground vehicle awake (resetStationary) while it occupies the open /
        /// unlatched ramp, so native TryAttachToSurface cannot snap it through the ramp collider.</summary>
        public static bool ShouldKeepAwake(bool rampActive, bool vehicleEnabled, bool vehicleAlive, bool isServer, bool inside) =>
            rampActive && vehicleAlive && isServer && inside && vehicleEnabled;

        /// <summary>Hold / ramp volume in the aircraft root frame (x right, y up, z forward): |x| &lt;= HalfWidth + r, floor .. floor + height,
        /// from the ramp toe (z min) to the hold front (z max). Y-20 hold 3.45 W x 3.40 H, 20 m floor + ramp (brief s1).</summary>
        public static bool InsideHold(float x, float y, float z, float r, float halfWidth, float floorY, float height, float zAft, float zFront, float margin)
        {
            if (!Finite(x) || !Finite(y) || !Finite(z) || !Finite(r)) return false;
            return Math.Abs(x) - r < halfWidth + margin && y + r > floorY - 3f - margin && y - r < floorY + height + margin
                && z + r > zAft - margin && z - r < zFront + margin;
        }
    }
}
