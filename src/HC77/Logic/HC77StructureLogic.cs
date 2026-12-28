using System;

namespace HC77Runtime.Logic
{
    // Same six profiles as HC-74 0.6.1. The split roof and canted fins carry the spine loads.
    // Game damage profiles for the 109-piece HC-77. Retain independent control-surface,
    // panel and spar failures. Values are absolute so re-entering complex physics is safe.
    internal static class HC77StructureLogic
    {
        internal readonly struct Profile
        {
            internal readonly float PierceArmor, PierceTolerance, BlastArmor, BlastTolerance;
            internal readonly float Structural, Integrity;
            internal Profile(float armor, float pierce, float shielding, float blast, float structural, float integrity)
            {
                PierceArmor = armor; PierceTolerance = pierce; BlastArmor = shielding; BlastTolerance = blast;
                Structural = structural; Integrity = integrity;
            }
        }

        static readonly Profile Root = new Profile(30, 36, 150, 6, -150, -1000000);
        static readonly Profile Spine = new Profile(24, 24, 150, 7, -150, -240);
        static readonly Profile Spar = new Profile(20, 18, 140, 7, -100, -170);
        static readonly Profile Panel = new Profile(18, 14, 120, 8, -40, -120);
        static readonly Profile Control = new Profile(15, 12, 110, 6, -25, -100);
        static readonly Profile Engine = new Profile(14, 12, 100, 5, -100, -140);

        static bool Starts(string key, string prefix) => key.StartsWith(prefix, StringComparison.Ordinal);
        internal static Profile For(string key)
        {
            // Fragmenting the common root notifies all branches at once. As on the stock
            // airframes the root holds the graph, while its separable sections can fail.
            if (key == "root") return Root;
            if (Starts(key, "keel_") || key == "roof_A" || key == "roof_A_aft" ||
                key == "aft_crown" || key == "aft_crown_aft" || key == "fin_L" || key == "fin_R" ||
                key == "roof_F1" || key == "roof_F1_aft" || key == "roof_F2" || key == "roof_F2_fwd" ||
                key == "wing_inner_L" || key == "wing_inner_R")
                return Spine;
            if (Starts(key, "flap_") || Starts(key, "rudder_") ||
                Starts(key, "aileron_") || Starts(key, "elevator_")) return Control;
            if (Starts(key, "nacelle_") || Starts(key, "pylon_")) return Engine;
            if (Starts(key, "wing_") || Starts(key, "tailplane_") || Starts(key, "sponson_") ||
                key == "cockpit" || key == "tailcone" || key == "front_ramp" || key == "ramp") return Spar;
            return Panel;
        }

        // Shorten only load paths. The original tensor still owns damage propagation.
        // Keep light trim panels on their local carrier and both ramp hinges untouched.
        internal static bool Brace(string key)
        {
            switch (key)
            {
                case "roof_A_aft": case "aft_crown_aft": case "aft_crown":
                case "fin_L": case "fin_R":
                case "tailplane_L": case "tailplane_R":
                case "wing_mid_L": case "wing_mid_R": case "wing_outer_L": case "wing_outer_R":
                case "wing_outboard_L": case "wing_outboard_R": case "wing_tip_L": case "wing_tip_R":
                // Keep the nose gear, visor surround and forward fuselage on the
                // cockpit's physical support. Long chains flex under gear and turn loads.
                case "cockpit": case "keel_F": case "keel_B1":
                case "roof_F1": case "roof_F1_aft": case "roof_F2_fwd":
                case "fwd_side_L": case "fwd_side_R":
                case "fwd_side_up_L": case "fwd_side_up_R":
                case "wall_FL_lo": case "wall_FL_up": case "wall_FR_lo": case "wall_FR_up":
                    return true;
                default: return false;
            }
        }
    }
}
