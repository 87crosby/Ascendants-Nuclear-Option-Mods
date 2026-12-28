// HC74AircraftController, lane runtime-A2 part (R3-rt seam S1: the controller is a partial class and calls AddLaneA2Features after
// lane A1). Adds the A2 features in step order: the reverser after Propulsion (it reads WeightOnWheels and the engine binding of the
// same step), high lift before the ground spoilers (the spoilers write the hosts' wing area last), mass features (event-driven).
using System.Collections.Generic;

namespace HC74Runtime
{
    public sealed partial class HC74AircraftController
    {
        public HC74ThrustReverser ThrustReverser { get; private set; }
        public HC74HighLift HighLift { get; private set; }
        public HC74GroundSpoilers GroundSpoilers { get; private set; }
        public HC74MassFix MassFix { get; private set; }
        public HC74MassOverrides MassOverrides { get; private set; }

        partial void AddLaneA2Features(List<HC74Feature> features)
        {
            ThrustReverser = new HC74ThrustReverser(this);
            HighLift = new HC74HighLift(this);
            GroundSpoilers = new HC74GroundSpoilers(this);
            MassFix = new HC74MassFix(this);
            MassOverrides = new HC74MassOverrides(this);
            features.Add(ThrustReverser);
            features.Add(HighLift);
            features.Add(GroundSpoilers);
            features.Add(MassFix);
            features.Add(MassOverrides);
        }
    }
}
