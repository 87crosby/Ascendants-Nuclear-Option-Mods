// HC74DismountLogic: crew dismount / bail-out spot (patch #18, PilotDismounted.FindDismountSpot, PilotDismounted.cs:518; lane
// runtime-A2, R3).
//
// Native: the spot is the cockpit part position + cockpitPart.right x (n + 1) x side, n = 1..9 alternating sides until a 10 m
// down-linecast is free (PilotDismounted.cs:524-537): on the HC-74 that is beside the fuselage shoulder, inside the roof / wall hulls
// at speed (view crew_cockpit.bailout.drift_check native_spot first_contact roof_F1). The caller then linecasts 20 m down and lands
// 1.3 m above the hit (PilotDismounted.cs:454-456).
// Runtime spot (design.json crew_cockpit.bailout.runtime_spot; config "crew"): air s 7.5967 / |x| 5.4 / z 8.4033, ground s 10.8 /
// |x| 4.7491 / z 1.0; root frame (x, z - Z_FRL, S_AC - s) with frame Z_FRL 4.90, S_AC 33.0042. Side = the pilot's exit direction
// (Left -> -x, port crew door; Right -> +x, starboard service door; native num2, PilotDismounted.cs:526).
// The two z values are not in the config schema (crew block): compiled here from the design [V design.json runtime_spot] and
// reported as a dc-1.8 item.
using UnityEngine;

namespace HC74Runtime.Logic
{
    public static class HC74DismountLogic
    {
        /// <summary>design.json crew_cockpit.bailout.runtime_spot.air.z / ground.z (m, design frame) [V].</summary>
        public const float AirZ = 8.4033f, GroundZ = 1.0f;

        public sealed class Settings
        {
            public float AirStation = 7.5967f, AirXAbs = 5.4f, GroundStation = 10.8f, GroundXAbs = 4.7491f;
            public float PilotExclusion = 5f;
            public float SAc = 33.0042f, ZFrl = 4.9f;
            /// <summary>Radar altitude at or below which the aircraft counts as on the ground when weight on wheels is unknown (the
            /// reverser's radarAlt_max_m) [I].</summary>
            public float GroundRadarAlt = 2f;

            public static Settings From(HC74RuntimeConfig c)
            {
                var s = new Settings();
                var raw = c?.Raw;
                if (raw == null) return s;
                s.AirStation = HC74Json.Float(raw, "crew.dismount_air_station_m", s.AirStation);
                s.AirXAbs = HC74Json.Float(raw, "crew.dismount_air_x_abs_m", s.AirXAbs);
                s.GroundStation = HC74Json.Float(raw, "crew.dismount_ground_station_m", s.GroundStation);
                s.GroundXAbs = HC74Json.Float(raw, "crew.dismount_ground_x_abs_m", s.GroundXAbs);
                s.PilotExclusion = HC74Json.Float(raw, "crew.pilot_collision_exclusion_s", s.PilotExclusion);
                if (c.Frame != null && c.Frame.SAc > 0f) { s.SAc = c.Frame.SAc; s.ZFrl = c.Frame.ZFrl; }
                if (c.Reverser != null && c.Reverser.RadarAltMaxM > 0f) s.GroundRadarAlt = c.Reverser.RadarAltMaxM;
                return s;
            }
        }

        /// <summary>Design (s, x, z) -> aircraft root frame (x, z - Z_FRL, S_AC - s).</summary>
        public static Vector3 ToRoot(Settings s, float station, float x, float z) => new Vector3(x, z - s.ZFrl, s.SAc - station);

        /// <summary>The spot in the aircraft root frame. <paramref name="exitLeft"/> = Pilot.ExitDirection.Left.</summary>
        public static Vector3 SpotRoot(Settings s, bool onGround, bool exitLeft)
        {
            float side = exitLeft ? -1f : 1f;
            return onGround ? ToRoot(s, s.GroundStation, side * s.GroundXAbs, GroundZ) : ToRoot(s, s.AirStation, side * s.AirXAbs, AirZ);
        }

        /// <summary>Ground or air spot: weight on wheels when known, else gear down and radar altitude within the bound.</summary>
        public static bool OnGround(Settings s, bool? weightOnWheels, bool gearDown, float radarAlt) =>
            weightOnWheels ?? (gearDown && radarAlt <= s.GroundRadarAlt);
    }
}
