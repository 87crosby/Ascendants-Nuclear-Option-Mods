// HC77AircraftController.B1: lane runtime-B1 (R4) part of the controller: the Rapid Dragon feature. Hook S1 (R3-rt-interfaces (a)):
// the integrator's Initialize calls AddLaneB1Features after A1 / A2 (the release guard and the doors exist by then).
using System.Collections.Generic;

namespace HC77Runtime
{
    public sealed partial class HC77AircraftController
    {
        /// <summary>Rapid Dragon module sequence (B1); use <see cref="HC77RapidDragon.For"/> for the running instance.</summary>
        public HC77RapidDragon RapidDragon { get; private set; }

        partial void AddLaneB1Features(List<HC77Feature> features)
        {
            HC77B1Switches.EnsureInitialized();
            RapidDragon = new HC77RapidDragon(this);
            features.Add(RapidDragon);
        }
    }
}
