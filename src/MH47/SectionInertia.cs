using System;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// Least moments of inertia of the sections that carry others. The solver of the game passes a load from body to body, one joint after the other and from nothing in
    /// every step; what it has not passed on after Flight.PositionPasses opens the joints until the error itself brings the rest. Here a rotor hangs on each end of a chain
    /// of light, short sections 12 m long. Heavier turning, not more passes, is the cure (Source/QA/rotors.py, "seams": an offline copy of the solver with the masses of
    /// the flown aircraft). Masses stay. A section that has come off gets its own tensor back and tumbles as it should.
    /// </summary>
    internal static class SectionInertia
    {
        // kg m^2 about x (pitch), y (yaw), z (roll). A larger value of the contact hull stays. Setting a tensor ends its automatic calculation, so what the body
        // holds in the frame of the spawn stays for good, before fuel and stores.
        static Vector3 Least(string part)
        {
            switch (part)
            {
                // Three turning blades: half the polar moment of the rotor (13,400) across the mast. The game's own damping of the hub (157 kN m per rad/s) needs it, too.
                case "hub_F": case "hub_A":     return new Vector3(6500f, 9000f, 6500f);
                case "pylon_F": case "pylon_A": return new Vector3(2500f, 2500f, 1500f);
                case "cabin_F":                 return new Vector3(6000f, 6000f, 3000f);
                case "fuselage_R":              return new Vector3(4000f, 4000f, 2500f);
                case "tail":                    return new Vector3(4000f, 4000f, 2500f);
                case "floor":                   return new Vector3(4000f, 4000f, 1500f);
                case "floor_R":                 return new Vector3(1000f, 1000f, 500f);
                case "cockpit":                 return new Vector3(1200f, 1200f, 900f);
                case "tank_L": case "tank_R": case "sponson_L": case "sponson_R": return new Vector3(900f, 900f, 300f);
                case "engine_L": case "engine_R": return new Vector3(300f, 300f, 120f);
            }
            return Vector3.zero;
        }
        static readonly Action<UnitPart> Loose = Release;

        /// <summary>For an attached section with a Rigidbody of its own. May be called again: the table is a floor, not a sum.</summary>
        internal static void Raise(UnitPart p)
        {
            var least = Least(p.name);
            if (least == Vector3.zero) return;
            // The principal axes of these hulls lie within some degrees of the axes of the aircraft; the order of the three values is theirs.
            p.rb.inertiaTensor = Vector3.Max(p.rb.inertiaTensor, least);
            p.OnDetach -= Loose;
            p.OnDetach += Loose;
        }
        // The game calls this for the torn section and for all that hangs on it.
        static void Release(UnitPart p)
        {
            p.OnDetach -= Loose;
            if (p.rb && p.rb.gameObject == p.gameObject) p.rb.ResetInertiaTensor();
        }
    }
}
