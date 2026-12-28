// HC77AircraftController, lane runtime-A2 part (R3-rt seam S1: the controller is a partial class and calls AddLaneA2Features after
// lane A1). Adds the A2 features in step order: the reverser after Propulsion (it reads WeightOnWheels and the engine binding of the
// same step), high lift before the ground spoilers (the spoilers write the hosts' wing area last), mass features (event-driven).
using System.Collections.Generic;

namespace HC77Runtime
{
    public sealed partial class HC77AircraftController
    {
        public HC77ThrustReverser ThrustReverser { get; private set; }
        public HC77HighLift HighLift { get; private set; }
        public HC77GroundSpoilers GroundSpoilers { get; private set; }
        public HC77MassFix MassFix { get; private set; }
        public HC77MassOverrides MassOverrides { get; private set; }

        partial void AddLaneA2Features(List<HC77Feature> features)
        {
            ThrustReverser = new HC77ThrustReverser(this);
            HighLift = new HC77HighLift(this);
            GroundSpoilers = new HC77GroundSpoilers(this);
            MassFix = new HC77MassFix(this);
            MassOverrides = new HC77MassOverrides(this);
            features.Add(ThrustReverser);
            features.Add(HighLift);
            features.Add(GroundSpoilers);
            features.Add(MassFix);
            features.Add(MassOverrides);
        }
    }
}
