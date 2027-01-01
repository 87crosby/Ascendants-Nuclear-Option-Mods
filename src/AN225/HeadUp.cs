using System;
using System.IO;
using System.Linq;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AN225
{
    /// <summary>
    /// Gauges of the head-up display and the helmet: throttle, speed, altitude, climb, Mach, angle of attack, load, fuel, gear, weapon, countermeasures,
    /// radar warning, bearing and clock. The game keeps them in two prefabs per aircraft, one for the flat display and one for the solid one.
    /// The set of the Darkreach fits: plain throttle with an air brake at idle. The transport of the game has one gauge more, but it reads a lever for
    /// reverse thrust that this aircraft does not have: its reversers work by themselves. Same method as on the BSO-1.
    /// </summary>
    static class HeadUp
    {
        internal const string Source = "Darkreach";
        internal const float AngleFrom = 30f;           // m/s, no wild angle figure while taxiing
        internal const float ApproachAngle = 3.6f, ApproachRange = 2.5f;      // angle of attack on final from verify_balance.py

        internal static void Install(Encyclopedia catalog, AircraftParameters own, GameObject holder)
        {
            var stock = catalog.aircraft.FirstOrDefault(d => d && d.jsonKey == Source);
            var from = stock ? stock.aircraftParameters : null;
            if (!from || !from.HUDExtras || !from.physicalHUDExtras) throw new InvalidDataException("no head-up gauges on the " + Source);
            // Private copies in the inactive library: nothing of the stock aircraft changes and nothing wakes up here.
            var flat = Object.Instantiate(from.HUDExtras, holder.transform, false);
            var solid = Object.Instantiate(from.physicalHUDExtras, holder.transform, false);
            flat.name = "AN225_HUDExtras";
            solid.name = "AN225_PhysicalHUDExtras";
            Each<AoADisplay>(flat, g => Fields.Set(g, "velocityThreshold", AngleFrom));
            Each<PhysicalAoADisplay>(solid, g => Fields.Set(g, "velocityThreshold", AngleFrom));
            Each<AoAIndexer>(flat, g => { Fields.Set(g, "targetAoA", ApproachAngle); Fields.Set(g, "AoARange", ApproachRange); });
            Each<PhysicalAoAIndexer>(solid, g => { Fields.Set(g, "targetAoA", ApproachAngle); Fields.Set(g, "aoaRange", ApproachRange); });
            own.HUDExtras = flat;
            own.physicalHUDExtras = solid;
        }
        static void Each<T>(GameObject set, Action<T> work) where T : Component
        {
            var all = set.GetComponentsInChildren<T>(true);
            if (all.Length == 0) throw new InvalidDataException(set.name + " has no " + typeof(T).Name);
            foreach (var gauge in all) work(gauge);
        }
    }
}
