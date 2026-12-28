// HC74DismountSpot: crew dismount / bail-out spot outboard of the fuselage (air) or beside the crew / service door (ground) instead of
// the native fuselage-shoulder placement (lane runtime-A2, R3; design.json crew_cockpit.bailout.runtime_spot; config "crew"; patch #18).
//
// Native: PilotDismounted.FindDismountSpot(Aircraft) (private, PilotDismounted.cs:518-538) steps sideways from the cockpit part; the
// caller then linecasts 20 m down and lands 1.3 m above the hit (PilotDismounted.cs:453-461, LocalSim only). Postfix (replace __result)
// for owned aircraft: the spot of HC74DismountLogic in the aircraft root frame (air s 7.5967 |x| 5.4, ground s 10.8 |x| 4.7491, side =
// the pilot's exit direction, Pilot.cs:40), converted to world. The design drift check puts the air spot 1.50 m clear of every part AABB
// (wall_FL_lo / wall_FR_lo) at 60-80 m/s [V view crew_cockpit.bailout drift_check]. The own-hull collision exclusion for the next
// crew.pilot_collision_exclusion_s (5 s) is HC74Contacts (PilotDismounted.SetCollidable postfix).
// Switch: [Features] DismountSpot (default on).
using System;
using BepInEx.Configuration;
using HarmonyLib;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    public static class HC74DismountSpot
    {
        internal static ConfigEntry<bool> Switch;

        internal static void EnsureSwitch()
        {
            if (Switch != null) return;
            Switch = HC74Plugin.BindSwitch("Features", "DismountSpot", true,
                "Crew bail-out / dismount spot outboard of the fuselage (air) or beside the crew door (ground) instead of the native fuselage-shoulder spot. Off = native.");
        }

        /// <summary>Spots placed this session (tests / telemetry).</summary>
        public static int PlacedCount { get; private set; }

        /// <summary>The runtime spot in world space, or null (native).</summary>
        internal static Vector3? Spot(Aircraft aircraft, int pilotNumber)
        {
            var cfg = HC74Plugin.ConfigFor(aircraft);
            if (cfg == null) return null;
            var s = HC74DismountLogic.Settings.From(cfg);
            bool exitLeft = aircraft.pilots != null && pilotNumber >= 0 && pilotNumber < aircraft.pilots.Length && aircraft.pilots[pilotNumber] != null
                && aircraft.pilots[pilotNumber].exitDirection == Pilot.ExitDirection.Left;
            var c = HC74AircraftController.Get(aircraft);
            bool? wow = c != null && c.Mode == HC74SimMode.Local && c.Propulsion != null ? c.Propulsion.WeightOnWheels : (bool?)null;
            bool ground = HC74DismountLogic.OnGround(s, wow, aircraft.gearDeployed, aircraft.radarAlt);
            return aircraft.transform.TransformPoint(HC74DismountLogic.SpotRoot(s, ground, exitLeft));
        }

        internal static void Placed() => PlacedCount++;
    }

    /// <summary>#18 PilotDismounted.FindDismountSpot(Aircraft) (private, PilotDismounted.cs:518): replace the result for owned aircraft.</summary>
    [HarmonyPatch(typeof(PilotDismounted), "FindDismountSpot", new[] { typeof(Aircraft) })]
    static class HC74Patch_P18_FindDismountSpot
    {
        static bool Prepare() { HC74DismountSpot.EnsureSwitch(); return true; }

        static void Postfix(PilotDismounted __instance, Aircraft aircraft, ref Vector3 __result)
        {
            try
            {
                if (!HC74Plugin.On(HC74DismountSpot.Switch) || __instance == null || !HC74Plugin.IsOwned(aircraft)) return;
                var spot = HC74DismountSpot.Spot(aircraft, __instance.pilotNumber.Index);
                if (!spot.HasValue) return;
                __result = spot.Value;
                HC74DismountSpot.Placed();
            }
            catch (Exception e) { HC74Log.WarnOnce("dismount:patch", "dismount spot not replaced (native spot used): " + e.Message); }
        }
    }
}
