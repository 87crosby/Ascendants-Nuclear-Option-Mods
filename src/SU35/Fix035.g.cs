// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "SU35", Donor = "Fighter1";
    const float Bank = 0f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "|AAM2_double_internal|AAM1_double|AAM1_double|AAM1_double|AAM1_double|AAM2_single";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Su-35S Air Superiority", Disabled = true, Slots = "||||||" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
