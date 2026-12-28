// HC74AircraftController.B1: lane runtime-B1 (R4) part of the controller: the Rapid Dragon feature. Hook S1 (R3-rt-interfaces (a)):
// the integrator's Initialize calls AddLaneB1Features after A1 / A2 (the release guard and the doors exist by then).
using System.Collections.Generic;

namespace HC74Runtime
{
    public sealed partial class HC74AircraftController
    {
        /// <summary>Rapid Dragon module sequence (B1); use <see cref="HC74RapidDragon.For"/> for the running instance.</summary>
        public HC74RapidDragon RapidDragon { get; private set; }

        /// <summary>Q-4D drones over the rear ramp (game 0.35).</summary>
        public HC74Drones Drones { get; private set; }

        partial void AddLaneB1Features(List<HC74Feature> features)
        {
            HC74B1Switches.EnsureInitialized();
            RapidDragon = new HC74RapidDragon(this);
            features.Add(RapidDragon);
            Drones = new HC74Drones(this);
            features.Add(Drones);
        }
    }
}
