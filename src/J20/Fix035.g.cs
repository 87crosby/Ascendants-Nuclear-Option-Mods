// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "J20", Donor = "Multirole1";
    const float Bank = 0f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "autocannon_27mm_internal|AAM2_triple_internal|AAM2_triple_internal|AAM3_single_internal|||";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Air Superiority (native)", Disabled = false, Slots = "autocannon_27mm_internal|AAM2_triple_internal|AAM2_triple_internal|AAM3_single_internal|||" },
        new Preset { Index = 1, Name = "Escort (native)", Disabled = false, Slots = "autocannon_27mm_internal|AAM2_triple_internal|AAM2_triple_internal|AAM3_single_internal|AAM4_single|AAM1_single|AAM2_single" },
        new Preset { Index = 2, Name = "Stand-off Strike (native)", Disabled = false, Slots = "autocannon_27mm_internal|AGM_heavy_internalx2|AGM_heavy_internalx2|AAM3_single_internal|||" },
        new Preset { Index = 3, Name = "Glide Strike (native)", Disabled = false, Slots = "autocannon_27mm_internal|bomb_250_glide_internalx3|bomb_250_glide_internalx3|AAM3_single_internal|||" },
        new Preset { Index = 4, Name = "Swing Role (native)", Disabled = false, Slots = "autocannon_27mm_internal|AAM2_triple_internal|bomb_250_glide_internalx3|AAM3_single_internal|||" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
