// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "PALA36", Donor = "QuadVTOL1";
    const float Bank = 135f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "AGM_heavy_triple||||||||";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Force Reconnaissance", Disabled = false, Slots = "AGM_heavy_triple|cargo:6x6_1_AT,UGV1_grenade|||||||" },
        new Preset { Index = 1, Name = "Anti-Ship", Disabled = false, Slots = "AShM2_double||||AShM2_internalx8||||" },
        new Preset { Index = 2, Name = "Airborne Early Warning", Disabled = false, Slots = "ARM1_double||||bomb_250_glide_internalx18|PALA36_Rotodome|||" },
        new Preset { Index = 3, Name = "Heavy Bomber", Disabled = true, Slots = "bomb_250_triple||||||||" },
        new Preset { Index = 4, Name = "Arad", Disabled = false, Slots = "ARM1_double||||AShM3_internalx4_flat||||" },
        new Preset { Index = 5, Name = "Distributed Resupply", Disabled = false, Slots = "AGM_heavy_triple|cargo:MunitionsPallet2,MunitionsPallet2,MunitionsPallet2,MunitionsPallet2,MunitionsPallet2,MunitionsPallet2,MunitionsPallet2,MunitionsPallet2|||||||" },
        new Preset { Index = 6, Name = "Light Armour Delivery", Disabled = false, Slots = "|cargo:6x6_1_AA,6x6_1_IFV|||||||" },
        new Preset { Index = 7, Name = "Base Repair", Disabled = false, Slots = "|cargo:UGVDozer1,UGVDozer1|||||||" },
        new Preset { Index = 8, Name = "Armoured Support", Disabled = false, Slots = "AGM_heavy_triple|cargo:6x6_1_AT,LightTruck1_AT|||||||" },
        new Preset { Index = 9, Name = "LCV-25s", Disabled = false, Slots = "AGM_heavy_triple|cargo:LightTruck1_AT,LightTruck1_AA|||||||" },
        new Preset { Index = 10, Name = "IFVs", Disabled = false, Slots = "|cargo:6x6_1_IFV,6x6_1_IFV|||||||" },
        new Preset { Index = 11, Name = "Mortar Team", Disabled = false, Slots = "AGM_heavy_triple|cargo:MC36_MortarCarrier,MC36_MortarCarrier|||||||" },
        new Preset { Index = 12, Name = "Heavy Repair", Disabled = false, Slots = "|cargo:UGVDozer1,UGVDozer1,UGVDozer1|||||||" },
        new Preset { Index = 13, Name = "Gunship - Howitzer", Disabled = true, Slots = "AGM_heavy_triple||||||||" },
        new Preset { Index = 14, Name = "Gunship - Railgun", Disabled = true, Slots = "AGM_heavy_triple||||||||" },
        new Preset { Index = 15, Name = "Demolition", Disabled = false, Slots = "AGM_heavy_triple||||bomb_demolition_internal||||" },
        new Preset { Index = 16, Name = "Tusko", Disabled = false, Slots = "AShM2_double||||AShM3_internalx4_flat||||" },
    };
    static readonly int[] Retired = { 2, 3 };
    static readonly Hold[] Holds =
    {
        new Hold { Set = 1, Name = "Cargo Hold", Size = new Vector3(3.6f, 3.65f, 19.96f), Mass = 40500f, At = new Vector3(0f, -1.24f, 1.77f), Yaw = 0f, Not = new byte[] { 4, 5, 6, 7 }, Parts = new string[] {  }, From = new float[] {  } },
    };
}
