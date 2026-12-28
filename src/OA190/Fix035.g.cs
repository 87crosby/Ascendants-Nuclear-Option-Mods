// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "OA190", Donor = "COIN";
    const float Bank = 0f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "12.7mm_internal|autocannon_27mm_internal|autocannon_27mm_internal|";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Fighter", Disabled = false, Slots = "12.7mm_internal|autocannon_27mm_internal|autocannon_27mm_internal|" },
        new Preset { Index = 1, Name = "Escort", Disabled = false, Slots = "12.7mm_internal|autocannon_27mm_internal|autocannon_27mm_internal|AAM3_single" },
        new Preset { Index = 2, Name = "Light bombs", Disabled = false, Slots = "12.7mm_internal|autocannon_27mm_internal|autocannon_27mm_internal|bomb_125_double" },
        new Preset { Index = 3, Name = "Anti-armour", Disabled = false, Slots = "12.7mm_internal|autocannon_27mm_internal|autocannon_27mm_internal|ATGM1_quad" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
