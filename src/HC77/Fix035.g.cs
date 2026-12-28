// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "HC77", Donor = "CargoJet1";
    const float Bank = 135f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "||||||||||";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Mechanized infantry (4 x AFV6)", Disabled = false, Slots = "cargo:6x6_1_AA,6x6_1_AT,6x6_1_IFV,6x6_1_APC||||||||||" },
        new Preset { Index = 1, Name = "Fuel resupply (4 x 10,000 L)", Disabled = false, Slots = "cargo:FuelContainer3,FuelContainer3,FuelContainer3,FuelContainer3||||||||||" },
        new Preset { Index = 2, Name = "Rapid deployment (light)", Disabled = false, Slots = "cargo:FuelContainer1,FuelContainer1,FuelContainer1,FuelContainer1,MunitionsContainer1,LightTruck1_AT,UGV1_SAM||||||||||" },
        new Preset { Index = 3, Name = "Logistics (4 x MC36 27 t containers)", Disabled = false, Slots = "cargo:MC36_MunitionsContainer27T_Unit,MC36_MunitionsContainer27T_Unit,MC36_MunitionsContainer27T_Unit,MC36_MunitionsContainer27T_Unit||||||||||" },
        new Preset { Index = 4, Name = "Air defence battery", Disabled = false, Slots = "cargo:LightTruck1_AA,MC36_AAGunContainer,MC36_LRSAMLauncher_Unit,MC36_RadarContainer1||||||||||" },
        new Preset { Index = 5, Name = "Heavy supply (HC74 twin containers)", Disabled = false, Slots = "cargo:MunitionsContainer1,MunitionsContainer1,MunitionsContainer1,MunitionsContainer1,MunitionsContainer1,MunitionsContainer1,MunitionsContainer1,MunitionsContainer1||||||||||" },
        new Preset { Index = 6, Name = "Radar site (HC74 HLT-R)", Disabled = false, Slots = "cargo:HLT-R,MC36_RadarContainer1,MunitionsContainer1||||||||||" },
        new Preset { Index = 7, Name = "Nose drive-off: AFV6 APC (bay 2)", Disabled = false, Slots = "||||cargo:6x6_1_APC||||||" },
        new Preset { Index = 8, Name = "Nose drive-off: LCV25 AT (bay 1)", Disabled = false, Slots = "||||cargo:LightTruck1_AT||||||" },
        new Preset { Index = 9, Name = "Rapid Dragon: ALM-C450 x32", Disabled = true, Slots = "||||||||||" },
        new Preset { Index = 10, Name = "Rapid Dragon: AGM-99 x96", Disabled = true, Slots = "||||||||||" },
        new Preset { Index = 11, Name = "Rapid Dragon: GBM-500LR x96", Disabled = true, Slots = "||||||||||" },
        new Preset { Index = 12, Name = "Rapid Dragon: PAB-250 x144", Disabled = true, Slots = "||||||||||" },
        new Preset { Index = 13, Name = "Rapid Dragon: Demolition Bomb x4", Disabled = true, Slots = "||||||||||" },
        new Preset { Index = 14, Name = "Rapid Dragon: ALM-C400 Mattock x16", Disabled = true, Slots = "||||||||||" },
        new Preset { Index = 15, Name = "Rapid Dragon: ALM-C410 Hatchet x32", Disabled = true, Slots = "||||||||||" },
        new Preset { Index = 16, Name = "Rapid Dragon: ALM-C310 Chisel x96", Disabled = true, Slots = "||||||||||" },
        new Preset { Index = 17, Name = "Rapid Dragon: GPO-1500GK x24", Disabled = true, Slots = "||||||||||" },
    };
    static readonly int[] Retired = { 5 };          // HC-77 R8: 1, 2, 3 are drone bays (HC77DroneSets), not hidden
    static readonly Hold[] Holds =
    {
        new Hold { Set = 0, Name = "Cargo Hold (rear ramp)", Size = new Vector3(5.9f, 4.3f, 42f), Mass = 120000f, At = new Vector3(0f, -1.29f, 2.604f), Yaw = 0f, Not = new byte[] { 4, 6, 7, 8, 9, 10 }, Parts = new string[] { "keel_B1", "keel_B2", "keel_B3", "keel_B4" }, From = new float[] { 13.1f, 2.6f, -7.9f } },
        new Hold { Set = 4, Name = "Nose Exit (front half, ground only)", Size = new Vector3(5.9f, 4.3f, 21f), Mass = 80000f, At = new Vector3(0f, -1.29f, 13.104f), Yaw = 180f, Not = new byte[] { 0, 6, 7, 8, 9 }, Parts = new string[] { "keel_B1", "keel_B2", "keel_B3", "keel_B4" }, From = new float[] { 13.1f, 2.6f, -7.9f } },
        new Hold { Set = 10, Name = "Aft Half (rear ramp)", Size = new Vector3(5.9f, 4.3f, 21f), Mass = 80000f, At = new Vector3(0f, -1.29f, -7.896f), Yaw = 0f, Not = new byte[] { 0, 6, 7, 8, 9 }, Parts = new string[] { "keel_B1", "keel_B2", "keel_B3", "keel_B4" }, From = new float[] { 13.1f, 2.6f, -7.9f } },
    };
}
