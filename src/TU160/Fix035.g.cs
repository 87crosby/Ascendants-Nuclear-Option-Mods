// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "TU160", Donor = "FastBomber1";
    const float Bank = 135f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "AShM3_internalx4_stack|AShM3_internalx4_stack|";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Long-range cruise missiles", Disabled = true, Slots = "||" },
        new Preset { Index = 1, Name = "Strategic nuclear cruise missiles", Disabled = true, Slots = "||" },
        new Preset { Index = 2, Name = "Medium cruise missiles", Disabled = true, Slots = "||" },
        new Preset { Index = 3, Name = "Saturation strike", Disabled = true, Slots = "||" },
        new Preset { Index = 4, Name = "Aeroballistic strike", Disabled = true, Slots = "||" },
        new Preset { Index = 5, Name = "Aeroballistic, nuclear", Disabled = true, Slots = "||" },
        new Preset { Index = 6, Name = "SEAD", Disabled = true, Slots = "||" },
        new Preset { Index = 7, Name = "Anti-ship", Disabled = true, Slots = "||" },
        new Preset { Index = 8, Name = "Land-attack cruise missiles (Gaff-L)", Disabled = true, Slots = "||" },
        new Preset { Index = 9, Name = "Tactical cruise missiles", Disabled = true, Slots = "||" },
        new Preset { Index = 10, Name = "Glide bombs", Disabled = true, Slots = "||" },
        new Preset { Index = 11, Name = "Heavy glide bombs", Disabled = true, Slots = "||" },
        new Preset { Index = 12, Name = "Cruise missiles (native, release below 6 km)", Disabled = false, Slots = "CruiseMissile1_internalx4|CruiseMissile1_internalx4|" },
        new Preset { Index = 13, Name = "Nuclear cruise missiles (native, release below 6 km)", Disabled = false, Slots = "CruiseMissile20kt_internalx2|CruiseMissile20kt_internalx2|" },
        new Preset { Index = 14, Name = "Free-fall bombs (native)", Disabled = false, Slots = "bomb_500_internalx6|bomb_500_internalx6|" },
        new Preset { Index = 15, Name = "Strategic nuclear bombs (native)", Disabled = false, Slots = "nuclearBomb1_strategic_internalx4_stack|nuclearBomb1_strategic_internalx4_stack|" },
        new Preset { Index = 16, Name = "Ballistic missiles (native)", Disabled = false, Slots = "||BallisticMissile1_internalx2" },
        new Preset { Index = 17, Name = "Ballistic strike (Harrow x2)", Disabled = true, Slots = "||" },
        new Preset { Index = 18, Name = "Ballistic strike, nuclear (Harrow 16 x 1kt x2)", Disabled = true, Slots = "||" },
        new Preset { Index = 19, Name = "Ballistic strike (Skewer x10)", Disabled = true, Slots = "||" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
