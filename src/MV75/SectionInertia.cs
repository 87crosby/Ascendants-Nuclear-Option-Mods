using System;
using UnityEngine;

namespace MV75
{
    /// <summary>
    /// Least moments of inertia of the sections that carry others. The solver of the game passes a load from body to body, one joint after the other and
    /// from nothing in every step; what it has not passed on after Flight.PositionPasses opens the joints until the error itself brings the rest. The lift of a
    /// rotor has to cross six joints, and a wing panel that weighs little and turns easily hardly passes a bending moment on: in the smoke flights the
    /// panels stood up to 23 mm away from their places with 80 kN on a rotor. Heavier turning, not more passes, is the cure: an offline copy of the solver (block
    /// Gauss-Seidel, the masses of the flown aircraft) goes from 16.8 to 3.5 mm with this table. Masses stay. The whole aircraft turns 1.8 % (pitch),
    /// 1.5 % (yaw) and 3.3 % (roll) heavier. A section that has come off gets its own tensor back and tumbles as it should.
    /// </summary>
    internal static class SectionInertia
    {
        // kg m^2 about x (pitch), y (yaw), z (roll). A larger value of the contact hull stays. Setting a tensor ends its automatic calculation, so what the body
        // holds in the frame of the spawn stays for good, before fuel and stores: the axes that need no help carry the value of the flown aircraft here.
        // With 1 instead (a body that has no shapes yet) the flaps would open by 27 to 116 mm (same solver copy).
        static Vector3 Least(string part)
        {
            switch (part)
            {
                case "wingbox":                 return new Vector3(450f, 1000f, 1500f);     // with 98 the pull at 2.6 g turned it on the body: joint face 9.9 mm in the full pass
                case "wing1_L": case "wing1_R": return new Vector3(95f, 1000f, 1500f);
                case "wing2_L": case "wing2_R": return new Vector3(200f, 700f, 1000f);      // its axes stand 5 degrees off: with 50 the lift of the rotor pitches it, nacelle 9.0 mm
                case "engine_L": case "engine_R": return new Vector3(800f, 880f, 700f);
                case "fuselage_R":              return new Vector3(600f, 600f, 300f);      // carries the tail and its wheel
                case "tail":                    return new Vector3(600f, 600f, 110f);
                case "cabin_F":                 return new Vector3(500f, 500f, 400f);      // carries the main legs, cockpit and nose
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
