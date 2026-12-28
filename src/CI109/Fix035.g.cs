// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "CI109", Donor = "COIN";
    const float Bank = 0f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "12.7mm_internal|autocannon_27mm_internal|RocketPod1_single";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Clean patrol", Disabled = false, Slots = "12.7mm_internal|autocannon_27mm_internal|" },
        new Preset { Index = 1, Name = "Light bombs", Disabled = false, Slots = "12.7mm_internal|autocannon_27mm_internal|bomb_125_single" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
