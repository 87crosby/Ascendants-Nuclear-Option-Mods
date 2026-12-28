// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "J15", Donor = "Fighter1";
    const float Bank = 0f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "gun_20mm_internal|||AAM2_single|AAM2_single||AAM1_single";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Native Patrol", Disabled = false, Slots = "gun_20mm_internal|||AAM2_single|AAM2_single||AAM1_single" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
