// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "SU57", Donor = "Multirole1";
    const float Bank = 0f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "autocannon_27mm_internal|AAM2_triple_internal|AAM2_triple_internal|AAM3_single_internal|||";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Air Superiority: 4 x Glaive-M, 2 x Fang", Disabled = true, Slots = "||||||" },
        new Preset { Index = 1, Name = "Long-Range Intercept: 2 x Longbow, 2 x Fang", Disabled = true, Slots = "||||||" },
        new Preset { Index = 2, Name = "Escort: 6 x Glaive-M, 2 x Longbow, 4 x Fang", Disabled = true, Slots = "||||||" },
        new Preset { Index = 3, Name = "Stand-off Strike: 4 x Chisel, 2 x Fang", Disabled = true, Slots = "||||||" },
        new Preset { Index = 4, Name = "Glide Strike: 4 x GPO-500GK, 2 x Fang", Disabled = true, Slots = "||||||" },
        new Preset { Index = 5, Name = "Swing Role: 2 x Glaive-M, 2 x GPO-500GK, 2 x Fang", Disabled = true, Slots = "||||||" },
        new Preset { Index = 6, Name = "Air Superiority (native)", Disabled = false, Slots = "autocannon_27mm_internal|AAM2_triple_internal|AAM2_triple_internal|AAM3_single_internal|||" },
        new Preset { Index = 7, Name = "Escort (native)", Disabled = false, Slots = "autocannon_27mm_internal|AAM2_triple_internal|AAM2_triple_internal|AAM3_single_internal|AAM4_single|AAM1_single|AAM2_single" },
        new Preset { Index = 8, Name = "Stand-off Strike (native)", Disabled = false, Slots = "autocannon_27mm_internal|AGM_heavy_internalx2|AGM_heavy_internalx2|AAM3_single_internal|||" },
        new Preset { Index = 9, Name = "Glide Strike (native)", Disabled = false, Slots = "autocannon_27mm_internal|bomb_250_glide_internalx3|bomb_250_glide_internalx3|AAM3_single_internal|||" },
        new Preset { Index = 10, Name = "Swing Role (native)", Disabled = false, Slots = "autocannon_27mm_internal|AAM2_triple_internal|bomb_250_glide_internalx3|AAM3_single_internal|||" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
