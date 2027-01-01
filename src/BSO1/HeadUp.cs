using System;
using System.IO;
using System.Linq;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BSO1
{
    /// <summary>
    /// Gauges of the head-up display and the helmet: throttle, speed, altitude, climb, Mach, angle of attack, load, fuel, gear, weapon, countermeasures,
    /// radar warning, bearing and clock. The game keeps them in two prefabs per aircraft, one for the flat display and one for the solid one.
    /// The set of the Darkreach fits: plain throttle with an air brake at idle and nothing of a fighter (the donor's throttle shows an afterburner).
    /// Its limits are those of a subsonic bomber and are set here.
    /// </summary>
    static class HeadUp
    {
        internal const string Source = "Darkreach";
        internal const float OverspeedFrom = 580f;      // m/s, as on both supersonic stock jets. Level flight ends at about 515
        internal const float AngleFrom = 30f;           // m/s, no wild angle figure while taxiing
        internal const float ApproachAngle = 7f, ApproachRange = 2.5f;      // final approach flown at 7.3, touchdown at 6.8 degrees

        internal static void Install(Encyclopedia catalog, AircraftParameters own, GameObject holder)
        {
            var stock = catalog.aircraft.FirstOrDefault(d => d && d.jsonKey == Source);
            var from = stock ? stock.aircraftParameters : null;
            if (!from || !from.HUDExtras || !from.physicalHUDExtras) throw new InvalidDataException("no head-up gauges on the " + Source);
            // Private copies in the inactive library: nothing of the stock aircraft changes and nothing wakes up here.
            var flat = Object.Instantiate(from.HUDExtras, holder.transform, false);
            var solid = Object.Instantiate(from.physicalHUDExtras, holder.transform, false);
            flat.name = "BSO1_HUDExtras";
            solid.name = "BSO1_PhysicalHUDExtras";
            Each<SpeedGauge>(flat, g => Fields.Set(g, "overspeedThreshold", OverspeedFrom));
            Each<PhysicalSpeedGauge>(solid, g => Fields.Set(g, "overspeedThreshold", OverspeedFrom));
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
