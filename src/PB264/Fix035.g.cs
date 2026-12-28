// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "PB264", Donor = "QuadVTOL1";
    const float Bank = 135f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "|bomb_500_internalx6|bomb_500_internalx6|||turret_20mm_rotary|";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "General Purpose", Disabled = true, Slots = "|bomb_500_internalx6|bomb_500_internalx6|||turret_20mm_rotary|" },
        new Preset { Index = 1, Name = "Carpet Bombing", Disabled = true, Slots = "bomb_250_internalx18|||||turret_20mm_rotary|" },
        new Preset { Index = 2, Name = "Bunker Busting", Disabled = true, Slots = "|bomb_penetrator1_internalx4|bomb_penetrator1_internalx4|||turret_20mm_rotary|" },
        new Preset { Index = 3, Name = "Demolition", Disabled = true, Slots = "bomb_demolition_internal|||||turret_20mm_rotary|" },
        new Preset { Index = 4, Name = "Anti-Ship", Disabled = true, Slots = "|AShM3_internalx4_stack|AShM3_internalx4_stack|||turret_20mm_rotary|" },
        new Preset { Index = 5, Name = "Stand-off Strike", Disabled = true, Slots = "|CruiseMissile1_internalx4|CruiseMissile1_internalx4|||turret_20mm_rotary|" },
        new Preset { Index = 6, Name = "Defence Suppression", Disabled = true, Slots = "|ARM1_internalx4|bomb_500_internalx6|||turret_20mm_rotary|" },
        new Preset { Index = 7, Name = "General Purpose (no laser)", Disabled = false, Slots = "|bomb_500_internalx6|bomb_500_internalx6|||turret_20mm_rotary|" },
        new Preset { Index = 8, Name = "Carpet Bombing (no laser)", Disabled = false, Slots = "bomb_250_internalx18|||||turret_20mm_rotary|" },
        new Preset { Index = 9, Name = "Bunker Busting (no laser)", Disabled = false, Slots = "|bomb_penetrator1_internalx4|bomb_penetrator1_internalx4|||turret_20mm_rotary|" },
        new Preset { Index = 10, Name = "Demolition (no laser)", Disabled = false, Slots = "bomb_demolition_internal|||||turret_20mm_rotary|" },
        new Preset { Index = 11, Name = "Anti-Ship (no laser)", Disabled = false, Slots = "|AShM3_internalx4_stack|AShM3_internalx4_stack|||turret_20mm_rotary|" },
        new Preset { Index = 12, Name = "Stand-off Strike (no laser)", Disabled = false, Slots = "|CruiseMissile1_internalx4|CruiseMissile1_internalx4|||turret_20mm_rotary|" },
        new Preset { Index = 13, Name = "Defence Suppression (no laser)", Disabled = false, Slots = "|ARM1_internalx4|bomb_500_internalx6|||turret_20mm_rotary|" },
        new Preset { Index = 14, Name = "Heavy Bombing (24 x GPO-500)", Disabled = false, Slots = "|||||turret_20mm_rotary|bomb_500_internalx6" },
        new Preset { Index = 15, Name = "Tactical Nuclear (8 x GPO-N 1.5kt)", Disabled = false, Slots = "|nuclearBomb1_internalx4_stack|nuclearBomb1_internalx4_stack|||turret_20mm_rotary|" },
        new Preset { Index = 16, Name = "Strategic Nuclear (8 x GPO-N 250kt)", Disabled = false, Slots = "|nuclearBomb1_strategic_internalx4_stack|nuclearBomb1_strategic_internalx4_stack|||turret_20mm_rotary|" },
        new Preset { Index = 17, Name = "Nuclear Stand-off (4 x ALND-4 20kt)", Disabled = false, Slots = "|CruiseMissile20kt_internalx2|CruiseMissile20kt_internalx2|||turret_20mm_rotary|" },
        new Preset { Index = 18, Name = "Nuclear Ballistic (2 x Piledriver 20kt)", Disabled = false, Slots = "BallisticMissile1_tacNuke_internalx2|||||turret_20mm_rotary|" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
