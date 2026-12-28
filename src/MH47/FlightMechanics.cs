using System;
using System.Collections.Generic;
using UnityEngine;

namespace MH47
{
    internal static partial class Flight
    {
        /// <summary>Donor actuators that would fight the MH-47 for the same area, transform or drag. A tandem steers with its rotors alone: the pusher fans of the
        /// UH-90 with their controller and all its movable surfaces go. The donor lane takes most of them off; what is left goes here.</summary>
        static void RemoveDonorActuators(Aircraft a)
        {
            void Drop<T>() where T : Component
            {
                foreach (var c in a.GetComponentsInChildren<T>(true)) UnityEngine.Object.DestroyImmediate(c);
            }
            Drop<CompoundHeloController>();
            Drop<DuctedFan>();
            Drop<ControlSurfacePhysics>();
            Drop<ControlSurface>();
            Drop<HighLiftDevice>();
            Drop<Airbrake>();
            foreach (var s in a.GetComponentsInChildren<RotorShaft>(true))
                if (Array.IndexOf(new[] { "hub_F", "hub_A" }, s.name) < 0) throw new InvalidOperationException("MH-47: a rotor shaft is left on " + s.name);
        }
    }
}
