// made by D:/NO35/tools/fixgen.py from the 0.34.6 bundle; the code is in Fix035.cs
using UnityEngine;

internal static partial class Fix035
{
    internal const string Key = "SU34", Donor = "Fighter1";
    const float Bank = 0f;          // 0.34.6 preventInvertedFlight = 135 degrees; 0 = no limit
    const string Player = "gun_20mm_internal||bomb_500_single|bomb_500_single|bomb_500_single||AAM3_single|";
    static readonly Preset[] Presets =
    {
        new Preset { Index = 0, Name = "Strike: 6 x GPO-500, 2 x Fang, Khibiny", Disabled = true, Slots = "||bomb_500_single|bomb_500_single|bomb_500_single|||" },
        new Preset { Index = 1, Name = "Strike: 12 x PAB-250, 2 x Fang, Khibiny", Disabled = true, Slots = "|||bomb_250_triple|bomb_250_triple|||" },
        new Preset { Index = 2, Name = "Glide strike: 4 x GPO-500GK, 2 x Fang, Khibiny", Disabled = true, Slots = "|||||||" },
        new Preset { Index = 3, Name = "Heavy glide strike: 3 x GPO-1500GK, 2 x Fang", Disabled = true, Slots = "|||||||" },
        new Preset { Index = 4, Name = "Bunker strike: 3 x GPO-2P Auger, 2 x Fang, Khibiny", Disabled = true, Slots = "|bomb_penetrator1|||bomb_penetrator1|||" },
        new Preset { Index = 5, Name = "SEAD: 2 x Bodkin, 2 x ARAD-116, jammer pod, Khibiny", Disabled = true, Slots = "|JammingPod1|||ARM1_single|||" },
        new Preset { Index = 6, Name = "Anti-ship: 4 x AGM-99, 2 x Glaive-M, 2 x Fang", Disabled = true, Slots = "|||AShM2_single|AShM2_single|||" },
        new Preset { Index = 7, Name = "Heavy anti-ship: 2 x Gaff, 2 x Tusko-B, 2 x Fang", Disabled = true, Slots = "|||AShM3_single||||" },
        new Preset { Index = 8, Name = "Stand-off strike: 3 x Chisel, 2 x Glaive-M, 2 x Fang", Disabled = true, Slots = "|||||||" },
        new Preset { Index = 9, Name = "Escort: 8 x Glaive-M, 4 x Fang", Disabled = true, Slots = "|||||||" },
        new Preset { Index = 10, Name = "CAS: 24 x AGR-24, 6 x PAB-250, 2 x Fang", Disabled = true, Slots = "|||bomb_250_triple|Rocket2_4Pod|Rocket2_4Pod|Rocket2_4Pod|" },
        new Preset { Index = 11, Name = "Ferry: full fuel, 2 x Glaive-M, 2 x Fang", Disabled = true, Slots = "|||||||" },
        new Preset { Index = 12, Name = "Strike (native)", Disabled = false, Slots = "gun_20mm_internal||bomb_500_single|bomb_500_single|bomb_500_single||AAM3_single|" },
        new Preset { Index = 13, Name = "Bunker strike (native)", Disabled = false, Slots = "gun_20mm_internal|bomb_penetrator1|||bomb_penetrator1||AAM3_single|" },
        new Preset { Index = 14, Name = "Glide strike (native)", Disabled = false, Slots = "gun_20mm_internal|||bomb_500_glide_single|bomb_500_glide_single||AAM3_single|" },
        new Preset { Index = 15, Name = "SEAD (native)", Disabled = false, Slots = "gun_20mm_internal|JammingPod1||ARM1_single|ARM1_single|AAM2_single|AAM3_single|" },
        new Preset { Index = 16, Name = "Anti-ship (native)", Disabled = false, Slots = "gun_20mm_internal|||AShM2_single|AShM2_single|AAM2_single|AAM3_single|" },
        new Preset { Index = 17, Name = "Escort (native)", Disabled = false, Slots = "gun_20mm_internal||AAM2_single|AAM2_single|AAM2_single|AAM2_single|AAM3_single|AAM3_single" },
        new Preset { Index = 18, Name = "CAS (native)", Disabled = false, Slots = "gun_20mm_internal|||bomb_250_triple|Rocket2_4Pod|Rocket2_4Pod|Rocket2_4Pod|AAM3_single" },
        new Preset { Index = 19, Name = "Aeroballistic strike: 3 x Ramrod ALBM, 4 x Glaive-M, Khibiny", Disabled = true, Slots = "|||||||" },
        new Preset { Index = 20, Name = "Hypersonic strike: 3 x Skewer HGV, 4 x Glaive-M, Khibiny", Disabled = true, Slots = "|||||||" },
        new Preset { Index = 21, Name = "Deep cruise strike: 5 x Hatchet, 2 x Longbow, Khibiny", Disabled = true, Slots = "|||||||" },
        new Preset { Index = 22, Name = "Heavy air superiority: 4 x Longbow, 8 x Glaive-M, 4 x Fang", Disabled = true, Slots = "|||||||" },
    };
    static readonly int[] Retired = { };
    static readonly Hold[] Holds =
    {
    };
}
