// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "TU95", Donor = "QuadVTOL1";
    const float Bank = 135f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "bomb_500_rotaryx6|bomb_500_single|bomb_500_single|turret_20mm_rotary|";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "MSM strategic: 8 x Mattock, 6 x Hatchet", Disabled = true, Slots = "|||turret_20mm_rotary|" },
        new Preset { Index = 1, Name = "Strategic nuclear: 8 x ALND-6", Disabled = true, Slots = "|||turret_20mm_rotary|" },
        new Preset { Index = 2, Name = "Cruise missiles: 6 x Hatchet internal", Disabled = true, Slots = "|||turret_20mm_rotary|" },
        new Preset { Index = 3, Name = "Saturation: 6 x Hatchet-D, 8 x Mattock", Disabled = true, Slots = "|||turret_20mm_rotary|" },
        new Preset { Index = 4, Name = "Anti-ship: 6 x Gaff internal, 4 x Gaff", Disabled = true, Slots = "|||turret_20mm_rotary|" },
        new Preset { Index = 5, Name = "Land attack: 6 x Gaff-L, 4 x GPO-1500GK", Disabled = true, Slots = "|||turret_20mm_rotary|" },
        new Preset { Index = 6, Name = "Cruise missiles (native): 4 x ALM-C450 internal", Disabled = false, Slots = "CruiseMissile1_internalx4|||turret_20mm_rotary|" },
        new Preset { Index = 7, Name = "Nuclear cruise missiles (native): 2 x ALND-4 internal", Disabled = false, Slots = "CruiseMissile20kt_internalx2|||turret_20mm_rotary|" },
        new Preset { Index = 8, Name = "Anti-ship (native): 4 x Tusko-B", Disabled = false, Slots = "|AShM3_single|AShM3_single|turret_20mm_rotary|" },
        new Preset { Index = 9, Name = "Land attack (native): 2 x ALM-C450, 4 x 500 kg", Disabled = false, Slots = "CruiseMissile1_internalx2|bomb_500_single|bomb_500_single|turret_20mm_rotary|" },
        new Preset { Index = 10, Name = "Free-fall: 6 x 500 kg drum, 4 x 500 kg", Disabled = false, Slots = "bomb_500_rotaryx6|bomb_500_single|bomb_500_single|turret_20mm_rotary|" },
        new Preset { Index = 11, Name = "Ferry: full fuel, tail gun", Disabled = false, Slots = "|||turret_20mm_rotary|" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
