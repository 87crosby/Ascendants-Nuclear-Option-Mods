// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "MIG31BM", Donor = "Fighter1";
    const float Bank = 0f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "||||";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Interceptor: 4 Longbow / 2 Glaive / 2 Fang", Disabled = true, Slots = "||||" },
        new Preset { Index = 1, Name = "Radar interceptor: 4 Longbow / 4 Glaive", Disabled = true, Slots = "||||" },
        new Preset { Index = 2, Name = "Training: internal cannon", Disabled = true, Slots = "||||" },
        new Preset { Index = 3, Name = "Heavy interceptor: 8 Longbow / 2 Fang", Disabled = true, Slots = "||||" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
