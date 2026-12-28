// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "IL76", Donor = "CargoJet1";
    const float Bank = 135f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "||||";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Ferry: empty hold, full fuel", Disabled = false, Slots = "||||" },
        new Preset { Index = 1, Name = "Munitions: 2 x munitions container", Disabled = false, Slots = "cargo:MunitionsContainer1,MunitionsContainer1||||" },
        new Preset { Index = 2, Name = "Supply: naval supply + munitions container", Disabled = false, Slots = "cargo:MunitionsContainer1,NavalSupplyContainer1||||" },
        new Preset { Index = 3, Name = "Fuel: 2 x fuel container 3x1", Disabled = false, Slots = "cargo:FuelContainer3,FuelContainer3||||" },
        new Preset { Index = 4, Name = "Ground units: UGV dozer + SAM UGV", Disabled = false, Slots = "cargo:UGV1_SAM,UGVDozer1||||" },
        new Preset { Index = 5, Name = "Armour: IFV + munitions container (collider fit)", Disabled = false, Slots = "cargo:MunitionsContainer1,6x6_1_IFV||||" },
        new Preset { Index = 6, Name = "Pallets: naval pallet + small munitions pallets", Disabled = false, Slots = "cargo:MunitionsPallet2,MunitionsPallet2,MunitionsPallet2,MunitionsPallet2,NavalPallet1||||" },
    };
    static readonly int[] Retired = { 1, 2, 3, 4 };
    static readonly Hold[] Holds =
    {
        new Hold { Set = 0, Name = "Cargo Hold", Size = new Vector3(3.45f, 3.4f, 20f), Mass = 52000f, At = new Vector3(0f, -1.9f, -2.34f), Yaw = 0f, Not = new byte[] {  }, Parts = new string[] {  }, From = new float[] {  } },
    };
}
