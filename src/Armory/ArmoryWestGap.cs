using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;

namespace ArmoryRuntime
{
    // Unified Armory West Gap Expansion (Armory 2.6.0):
    // 23 bespoke US operational & 2025-2026 in-development weapon analogs closing every US gap:
    //   - Helicopter & Tactical Precision (8): Hellfire-R, Hellfire-L Longbow, JAGM-MR, Spike-NLOS (MITL),
    //     APKWS-II (laser + C-UAS), Maverick, Stinger-ATAS, ALTIUS-700M (Loitering + MITL)
    //   - Affordable Mass Cruise & Maritime (5): AGM-188A Rusty Dagger, AGM-189A Barracuda-500M (lugged + Rapid Dragon),
    //     AGM-84K SLAM-ER (MITL), AGM-84D Harpoon, GBU-31Q Quicksink
    //   - Stealth Stand-In SEAD, Guided Bombs & Penetrators (5): SiAW, Powered-JDAM, GBU-39 SDB-I, GBU-72, Paveway-III
    //   - Next-Gen A2A, Compact Hypersonic & Megaton Strategic Nuclear (5): Peregrine/SACM, AFLRW Longshot,
    //     AIM-9X Block III, Lockheed Mako, B83-1 Megaton
    internal static class ArmoryWestGap
    {
        internal sealed class MountSpec
        {
            internal readonly string Key;
            internal readonly string DonorKey;
            internal readonly string LabelSuffix;
            internal MountSpec(string key, string donorKey, string labelSuffix = null)
            {
                Key = key;
                DonorKey = donorKey;
                LabelSuffix = labelSuffix;
            }
        }

        internal sealed class GapSpec
        {
            internal readonly string Key;
            internal readonly string Name;
            internal readonly string ShortName;
            internal readonly string Code;
            internal readonly string Description;
            internal readonly string FlightDonor;
            internal readonly float DisplayLength;
            internal readonly float TorqueMult;
            internal readonly float TurnMult;
            internal readonly float ThrustMult;
            internal readonly float BurnMult;
            internal readonly float TopSpeedOverride;
            internal readonly float FlareRejection;
            internal readonly float RangeMax;
            internal readonly float ArmorTier;
            internal readonly float BlastOverride;
            internal readonly float PierceOverride;
            internal readonly bool StealthNoWarn;
            internal readonly bool HomeOnJam;
            internal readonly bool NuclearFlag;
            internal readonly bool HeloCompatible;
            internal readonly bool FixedWingCompatible;
            internal readonly MountSpec[] Mounts;

            internal GapSpec(
                string key, string name, string shortName, string code, string description,
                string flightDonor, float displayLength,
                float torqueMult, float turnMult, float thrustMult, float burnMult,
                float topSpeedOverride, float flareRejection, float rangeMax, float armorTier,
                float blastOverride, float pierceOverride,
                bool stealthNoWarn, bool homeOnJam, bool nuclearFlag,
                bool heloCompatible, bool fixedWingCompatible,
                params MountSpec[] mounts)
            {
                Key = key;
                Name = name;
                ShortName = shortName;
                Code = code;
                Description = description;
                FlightDonor = flightDonor;
                DisplayLength = displayLength;
                TorqueMult = torqueMult;
                TurnMult = turnMult;
                ThrustMult = thrustMult;
                BurnMult = burnMult;
                TopSpeedOverride = topSpeedOverride;
                FlareRejection = flareRejection;
                RangeMax = rangeMax;
                ArmorTier = armorTier;
                BlastOverride = blastOverride;
                PierceOverride = pierceOverride;
                StealthNoWarn = stealthNoWarn;
                HomeOnJam = homeOnJam;
                NuclearFlag = nuclearFlag;
                HeloCompatible = heloCompatible;
                FixedWingCompatible = fixedWingCompatible;
                Mounts = mounts;
            }
        }

        internal static readonly GapSpec[] Specs =
        {
            // ---- Group W1: US Helicopter, CAS & Tactical Precision (8) ----
            new GapSpec(
                "HELLFIRE_R", "AGM-52 Warpath", "AGM-52", "AGM52",
                "Multi-purpose semi-active laser-guided anti-armor missile (AGM-114R Romeo class). Lofts cleanly over cover into a Mach 1.3 top-attack plunge onto armor, bunkers, and patrol craft.",
                "Rocket2_4Pod", 1.63f,
                1.00f, 1.00f, 1.00f, 1.00f, 450f, -1f, 10000f, 8.8f, 18f, 3400f,
                false, false, false, heloCompatible: true, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_HELLFIRE_R_x4", "AGM1_quad"),
                new MountSpec("ARMORY_WEST_HELLFIRE_R_x2", "AGM1_double"),
                new MountSpec("ARMORY_WEST_HELLFIRE_R", "AGM1_single")),

            new GapSpec(
                "HELLFIRE_L", "AGM-53 Outrider", "AGM-53", "AGM53",
                "Fire-and-forget millimeter-wave radar anti-armor missile (AGM-114L Longbow Hellfire class). Holds lock through smoke and clutter, pops into a 210 m roof plunge, and autonomously re-acquires adjacent armor if its target dies.",
                "AGM1_single", 1.76f,
                1.35f, 1.35f, 1.16f, 1.20f, 460f, -1f, 10500f, 9.0f, 18f, 3600f,
                false, false, false, heloCompatible: true, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_HELLFIRE_L_x4", "AGM1_quad"),
                new MountSpec("ARMORY_WEST_HELLFIRE_L_x2", "AGM1_double"),
                new MountSpec("ARMORY_WEST_HELLFIRE_L", "AGM1_single")),

            new GapSpec(
                "JAGM_MR", "AGM-56 Marshal", "AGM-56", "AGM56",
                "Extended-range tri-mode (mmW/SAL/IIR) air-to-ground missile (AGM-179 JAGM-MR class). Dual-thrust motor reaches 16 km with moving-armor and fast-boat tracking, 2.2 km autonomous salvo re-acquisition, and steep roof-piercing dive.",
                "AGM1_single", 1.85f,
                1.35f, 1.35f, 1.24f, 1.45f, 480f, -1f, 16000f, 9.2f, 26f, 3900f,
                false, false, false, heloCompatible: true, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_JAGM_MR_x4", "AGM1_quad"),
                new MountSpec("ARMORY_WEST_JAGM_MR_x2", "AGM1_double"),
                new MountSpec("ARMORY_WEST_JAGM_MR", "AGM1_single")),

            new GapSpec(
                "SPIKE_NLOS", "AGM-91 Overwatch", "AGM-91", "AGM91",
                "Long-range Man-in-the-Loop (MITL) electro-optical standoff missile (AH-64E Spike NLOS class). Cruises 32 km over ridgelines with live HUD [Shift+T], Tactical Map [RMB], and EO Nose Camera [\\] steering into a roof plunge.",
                "AGM_heavy_single", 1.67f,
                1.14f, 1.12f, 1.05f, 3.40f, 235f, -1f, 32000f, 9.0f, 95f, 3200f,
                false, false, false, heloCompatible: true, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_SPIKE_NLOS_x4", "AGM1_quad"),
                new MountSpec("ARMORY_WEST_SPIKE_NLOS_x2", "AGM1_double"),
                new MountSpec("ARMORY_WEST_SPIKE_NLOS", "AGM_heavy_single")),

            new GapSpec(
                "APKWS", "AGR-22 Tracer", "AGR-22", "AGR22",
                "Laser-guided 70 mm precision rocket with counter-UAS proximity fuze (AGR-20F APKWS II / FALCO class). High-velocity Mach 2.0 laser sprint accurate against light armor, SAM launchers, helicopters, and drones.",
                "Rocket2_4Pod", 1.87f,
                1.00f, 1.00f, 1.00f, 1.00f, 700f, -1f, 8500f, 6.5f, 12f, 1450f,
                false, false, false, heloCompatible: true, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_APKWS_pod4", "Rocket2_4Pod"),
                new MountSpec("ARMORY_WEST_APKWS_pod6", "AGM2_6Pod"),
                new MountSpec("ARMORY_WEST_APKWS_quad", "AGM1_quad")),

            new GapSpec(
                "MAVERICK", "AGM-85 Stampede", "AGM-85", "AGM85",
                "Heavyweight electro-optical tactical air-to-ground missile (AGM-65K Maverick class). Delivers a massive 136 kg penetrating blast-fragmentation warhead on a high-impulse direct arc out to 24 km.",
                "AGM_heavy_single", 2.49f,
                1.08f, 1.06f, 1.16f, 1.25f, 410f, -1f, 24000f, 9.5f, 280f, 4400f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_MAVERICK", "AGM_heavy_single"),
                new MountSpec("ARMORY_WEST_MAVERICK_x2", "AGM_heavyx2"),
                new MountSpec("ARMORY_WEST_MAVERICK_light", "AGM1_single")),

            new GapSpec(
                "STINGER", "IRM-S13 Spur", "IRM-S13", "IRMS13",
                "Dual-band IR/UV helicopter air-to-air self-defense missile (FIM-92J/K Stinger ATAS class). Instant 0.05 s off-rail snap steering, Mach 2.4 sprint, 2-color UV/IR rosette IRCCM with sun/glare rejection, and 12 m proximity fuze.",
                "IRMS1_double", 1.52f,
                1.00f, 1.00f, 1.00f, 1.00f, 820f, 20f, 7500f, -1f, -1f, -1f,
                false, false, false, heloCompatible: true, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_STINGER_x2", "IRMS1_double"),
                new MountSpec("ARMORY_WEST_STINGER_wing", "AAM1_single")),

            new GapSpec(
                "ALTIUS", "AUM-70 Buzzard", "AUM-70", "AUM70",
                "Air-launched loitering munition (US Army Launched Effects / ALTIUS-700M class). Cruises 45 km over terrain, orbits to hunt hostile armor and SAMs within 5 km, and supports full MITL live EO camera [\\] & Map [RMB] control.",
                "AGM_heavy_single", 1.95f,
                1.14f, 1.12f, 1.00f, 3.60f, 195f, -1f, 45000f, 8.5f, 110f, 2400f,
                false, false, false, heloCompatible: true, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_ALTIUS_x2", "AGM1_double"),
                new MountSpec("ARMORY_WEST_ALTIUS_x4", "AGM1_quad"),
                new MountSpec("ARMORY_WEST_ALTIUS", "AGM_heavy_single"),
                new MountSpec("ARMORY_WEST_ALTIUS_bay4_internal", "bomb_glide1_quad_inernal", "(bay)")),

            // ---- Group W2: US Affordable Mass Cruise & Maritime Strike (5) ----
            new GapSpec(
                "RUSTY_DAGGER", "ALM-C180 Bowie", "ALM-C180", "ALMC180",
                "Affordable-mass 500 lb standoff cruise missile (Zone 5 ERAM / AGM-188A class). Skims ridges at 45 m AGL across 85 km with terminal weave and high-density fighter or Rapid Dragon pallet carriage.",
                "AShM2_single", 2.95f,
                1.12f, 1.10f, 1.05f, 1.30f, 240f, -1f, 85000f, 8.5f, 340f, 2600f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_RUSTY_DAGGER", "AShM2_single"),
                new MountSpec("ARMORY_WEST_RUSTY_DAGGER_x2", "AShM2_double"),
                new MountSpec("ARMORY_WEST_RUSTY_DAGGER_bay_internal", "AShM2_internal_single", "(bay)"),
                new MountSpec("ARMORY_WEST_RUSTY_DAGGER_bay8_internal", "AShM2_internalx8", "(bay)"),
                new MountSpec("ARMORY_WEST_RUSTY_DAGGER_PalletB1", "HC74_MATTOCK_PalletB1", "(pallet)"),
                new MountSpec("ARMORY_WEST_RUSTY_DAGGER_PalletB2", "HC74_MATTOCK_PalletB2", "(pallet)"),
                new MountSpec("ARMORY_WEST_RUSTY_DAGGER_PalletB3", "HC74_MATTOCK_PalletB3", "(pallet)"),
                new MountSpec("ARMORY_WEST_RUSTY_DAGGER_PalletB4", "HC74_MATTOCK_PalletB4", "(pallet)")),

            new GapSpec(
                "BARRACUDA", "ALM-C190 Posse", "ALM-C190", "ALMC190",
                "Autonomous hyper-scale modular cruise missile (Anduril Barracuda-500M / FAMM class). Cruises 115 km at 35 m AGL, autonomously re-targets surviving hostiles within 4.5 km in swarm salvos, and supports Rapid Dragon pallets.",
                "AShM2_single", 3.55f,
                1.12f, 1.10f, 1.08f, 1.35f, 265f, -1f, 115000f, 8.8f, 420f, 3000f,
                true, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_BARRACUDA", "AShM2_single"),
                new MountSpec("ARMORY_WEST_BARRACUDA_x2", "AShM2_double"),
                new MountSpec("ARMORY_WEST_BARRACUDA_heavy", "AShM1_single"),
                new MountSpec("ARMORY_WEST_BARRACUDA_bay_internal", "AShM2_internal_single", "(bay)"),
                new MountSpec("ARMORY_WEST_BARRACUDA_bay4_internal", "CruiseMissile1_internalx4", "(bay)"),
                new MountSpec("ARMORY_WEST_BARRACUDA_bay8_internal", "AShM2_internalx8", "(bay)"),
                new MountSpec("ARMORY_WEST_BARRACUDA_PalletB1", "HC74_MATTOCK_PalletB1", "(pallet)"),
                new MountSpec("ARMORY_WEST_BARRACUDA_PalletB2", "HC74_MATTOCK_PalletB2", "(pallet)"),
                new MountSpec("ARMORY_WEST_BARRACUDA_PalletB3", "HC74_MATTOCK_PalletB3", "(pallet)"),
                new MountSpec("ARMORY_WEST_BARRACUDA_PalletB4", "HC74_MATTOCK_PalletB4", "(pallet)")),

            new GapSpec(
                "SLAM_ER", "ALM-C370 Highwayman", "ALM-C370", "ALMC370",
                "Long-range Man-in-the-Loop (MITL) standoff land and maritime cruise missile (AGM-84K SLAM-ER class). Cruises 130 km with 4-point ridge clearance and live EO Nose Camera [\\] / Map [RMB] aimpoint selection.",
                "AGM_heavy_single", 4.37f,
                1.10f, 1.08f, 1.15f, 4.20f, 275f, -1f, 130000f, 9.2f, 520f, 4200f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_SLAM_ER", "AShM1_single"),
                new MountSpec("ARMORY_WEST_SLAM_ER_x2", "AShM1x2"),
                new MountSpec("ARMORY_WEST_SLAM_ER_bay2_internal", "CruiseMissile1_internalx2", "(bay)"),
                new MountSpec("ARMORY_WEST_SLAM_ER_bay4_internal", "CruiseMissile1_internalx4", "(bay)")),

            new GapSpec(
                "HARPOON", "AShM-110 Grapnel", "AShM-110", "ASHM110",
                "Combat-proven sea-skimming anti-ship missile (AGM-84D Harpoon class). Skims waves at 4.5 m across 110 km, autonomously re-acquires surviving warships within 5 km, and executes a 115 m terminal pop-up bunt onto the deck.",
                "AShM1_single", 3.84f,
                1.10f, 1.08f, 1.08f, 1.20f, 280f, -1f, 110000f, 8.8f, 580f, 3400f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_HARPOON", "AShM1_single"),
                new MountSpec("ARMORY_WEST_HARPOON_x2", "AShM1x2"),
                new MountSpec("ARMORY_WEST_HARPOON_light", "AShM2_single"),
                new MountSpec("ARMORY_WEST_HARPOON_bay4_internal", "AShM1_internalx4_stack", "(bay)")),

            new GapSpec(
                "QUICKSINK", "PAB-900M Keelhaul", "PAB-900M", "PAB900M",
                "Low-cost 2,000 lb anti-ship precision bomb (AFRL QUICKSINK class). Tracks moving warships via maritime seeker/datalink, re-acquires nearby ships within 4 km, and plunges into the waterline to snap warship keels.",
                "bomb_250_glide_single", 3.88f,
                1.14f, 1.10f, 1.00f, 1.00f, -1f, -1f, 28000f, 10.0f, 1450f, 6200f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_QUICKSINK", "bomb_500_glide_single"),
                new MountSpec("ARMORY_WEST_QUICKSINK_pen", "bomb_penetrator1_mount"),
                new MountSpec("ARMORY_WEST_QUICKSINK_bay4_internal", "bomb_penetrator1_internalx4", "(bay)"),
                new MountSpec("ARMORY_WEST_QUICKSINK_bay2_internal", "bomb_250_glide_internalx2", "(bay)")),

            // ---- Group W3: Stealth Stand-In SEAD, Guided Bombs & Penetrators (5) ----
            new GapSpec(
                "SIAW", "ARAD-187 Bushwhacker", "ARAD-187", "ARAD187",
                "Internal-bay stealth stand-in strike missile (Northrop Grumman SiAW class). Mach 3.8+ sprint hunts relocatable SAMs, missile TELs, and jammers, seamlessly switching to active mmW tracking on radar shutdown with CIWS weave.",
                "ARM1_single", 3.92f,
                1.14f, 1.10f, 1.24f, 1.26f, -1f, -1f, 85000f, 9.0f, 260f, 3400f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_SIAW", "ARM1_single"),
                new MountSpec("ARMORY_WEST_SIAW_x2", "ARM1_double"),
                new MountSpec("ARMORY_WEST_SIAW_bay2_internal", "ARM1_internalx2", "(bay)"),
                new MountSpec("ARMORY_WEST_SIAW_bay4_internal", "ARM1_internalx4", "(bay)")),

            new GapSpec(
                "PJDAM", "PAB-250P Drifter", "PAB-250P", "PAB250P",
                "Turbojet-extended 500 lb standoff precision glide bomb (Boeing PJDAM / JDAM-ER class). Sustains 235 m/s powered cruise across 85 km at 320 m AGL before pitching into an 80-degree bunker plunge.",
                "bomb_250_glide_single", 2.65f,
                1.12f, 1.08f, 1.00f, 1.00f, 235f, -1f, 85000f, 8.8f, -1f, -1f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_PJDAM", "bomb_250_glide_single"),
                new MountSpec("ARMORY_WEST_PJDAM_x2", "bomb_250_glide_double"),
                new MountSpec("ARMORY_WEST_PJDAM_bay2_internal", "bomb_250_glide_internalx2", "(bay)"),
                new MountSpec("ARMORY_WEST_PJDAM_bay8_internal", "bomb_250_glide_internalx8", "(bay)")),

            new GapSpec(
                "SDB1", "PAB-110 Flint", "PAB-110", "PAB110",
                "High-L/D stealth small-diameter glide bomb (GBU-39/B SDB-I class). Diamond-back wings stretch energy-conserving standoff glides out to 55 km before executing an 80-degree hardened-shelter penetration dive.",
                "bomb_glide1_quad", 1.80f,
                1.14f, 1.12f, 1.00f, 1.00f, -1f, -1f, 55000f, 8.8f, -1f, 3400f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_SDB1_x4", "bomb_glide1_quad"),
                new MountSpec("ARMORY_WEST_SDB1_x3", "bomb_glide1_triple"),
                new MountSpec("ARMORY_WEST_SDB1_bay4_internal", "bomb_glide1_quad_inernal", "(bay)"),
                new MountSpec("ARMORY_WEST_SDB1_bay6_internal", "bomb_glide1_six_inernal", "(bay)")),

            new GapSpec(
                "GBU72", "GPO-2200P Motherlode", "GPO-2200P", "GPO2200P",
                "Advanced 5,000 lb deep-earth bunker-buster penetrator (GBU-72/B / GBU-28 class). Bridges 2,000 lb bombs and 30,000 lb super-heavy penetrators with aggressive >82-degree terminal verticalization through reinforced shelters.",
                "bomb_penetrator1_mount", 5.65f,
                1.08f, 1.06f, 1.00f, 1.00f, -1f, -1f, 26000f, 10.0f, 1600f, 7800f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_GBU72", "bomb_penetrator1_mount"),
                new MountSpec("ARMORY_WEST_GBU72_bay1_internal", "bomb_demolition_internal", "(bay)"),
                new MountSpec("ARMORY_WEST_GBU72_bay4_internal", "bomb_penetrator1_internalx4", "(bay)")),

            new GapSpec(
                "PAVEWAY", "PAB-500L Plumbline", "PAB-500L", "PAB500L",
                "Low-level laser-guided penetrating bomb (GBU-24 Paveway III class). Large folding wings extend standoff laser-spot glides from low or medium altitude into a surgical hardened-target dive.",
                "Rocket2_4Pod", 4.32f,
                1.00f, 1.00f, 1.00f, 1.00f, 340f, -1f, 22000f, 9.5f, 820f, 5200f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_PAVEWAY", "bomb_250_glide_single"),
                new MountSpec("ARMORY_WEST_PAVEWAY_x2", "bomb_250_glide_double"),
                new MountSpec("ARMORY_WEST_PAVEWAY_bay2_internal", "bomb_250_glide_internalx2", "(bay)")),

            // ---- Group W4: Next-Gen A2A, Compact Hypersonic & Megaton Strategic Nuclear (5) ----
            new GapSpec(
                "PEREGRINE", "AAM-32 Snapshot", "AAM-32", "AAM32",
                "Half-size high-density stealth-bay multi-mode active-radar and hard-kill self-defense missile (Peregrine / CUDA / SACM class). Instant TVC snap, GaN AESA burn-through, passive Home-on-Jam, DRFM/chaff rejection, dual-mode terminal IIR backup, and 22 m proximity intercept.",
                "AAM2_single", 1.85f,
                1.18f, 1.18f, 1.16f, 1.14f, 1400f, -1f, 52000f, -1f, -1f, -1f,
                false, true, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_PEREGRINE_x3", "AAM2_triple"),
                new MountSpec("ARMORY_WEST_PEREGRINE_x2", "AAM2_double"),
                new MountSpec("ARMORY_WEST_PEREGRINE", "AAM2_single"),
                new MountSpec("ARMORY_WEST_PEREGRINE_bay3_internal", "AAM3_triple_internal_flat", "(bay)"),
                new MountSpec("ARMORY_WEST_PEREGRINE_bay2_internal", "AAM2_double_internal", "(bay)")),

            new GapSpec(
                "AFLRW", "AAM-90 Horizon", "AAM-90", "AAM90",
                "Extreme-range two-stage air-to-air HVAA killer (USAF AFLRW 1,000 nm class). Climbs above 35 km at Mach 5.5+ with GaN AESA burn-through, passive Home-on-Jam, sidelobe-blanking DRFM/chaff rejection, 2-way datalink, and dual-mode terminal IIR backup across 190 km.",
                "AAM4_single", 5.40f,
                1.45f, 1.45f, 1.52f, 1.42f, 1850f, -1f, 190000f, -1f, -1f, -1f,
                false, true, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_AFLRW", "AAM4_single"),
                new MountSpec("ARMORY_WEST_AFLRW_x2", "AAM4_double"),
                new MountSpec("ARMORY_WEST_AFLRW_bay2_internal", "AAM4_double_internal_compact", "(bay)")),

            new GapSpec(
                "AIM9X_BLK3", "IRM-S11 Quickdraw", "IRM-S11", "IRMS11",
                "Extended-range next-generation dogfight missile (AIM-9X Block III class). Combines 0.05 s TVC HOBS, 24 km kinetic loft, dual-band FPA imaging IRCCM with flare-blanking coast, 180-degree LOAL datalink, and 16 m anti-missile proximity intercept.",
                "AAM3_single", 3.12f,
                1.10f, 1.12f, 1.20f, 1.18f, 1220f, 32f, 24000f, -1f, -1f, -1f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_AIM9X_BLK3", "AAM3_single"),
                new MountSpec("ARMORY_WEST_AIM9X_BLK3_x2", "AAM3_double"),
                new MountSpec("ARMORY_WEST_AIM9X_BLK3_bay_internal", "AAM3_single_internal", "(bay)"),
                new MountSpec("ARMORY_WEST_AIM9X_BLK3_bay3_internal", "AAM3_triple_internal_flat", "(bay)")),

            new GapSpec(
                "MAKO", "AHM-7 Thunderhead", "AHM-7", "AHM7",
                "Compact F-35 internal-bay multi-mission hypersonic missile (Lockheed Martin Mako class). Boosts rapidly into an 11 km Mach 5.2+ depressed hypersonic dash with aggressive S-jink evasion and 4 km autonomous re-acquisition.",
                "AShM3_single", 3.96f,
                1.42f, 1.42f, 1.48f, 1.38f, 1750f, -1f, 120000f, 10.0f, 480f, 6200f,
                false, false, false, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_MAKO", "AShM3_single"),
                new MountSpec("ARMORY_WEST_MAKO_light", "AShM2_single"),
                new MountSpec("ARMORY_WEST_MAKO_bay_internal", "AShM2_internal_single", "(bay)"),
                new MountSpec("ARMORY_WEST_MAKO_bay4_internal", "AShM3_internalx4_stack", "(bay)")),

            new GapSpec(
                "B83", "GPO-N20 Megaton (1.2MT)", "GPO-N20", "GPON20",
                "High-yield strategic thermonuclear gravity bomb (B83-1 1.2 MT class). Delivers strategic megaton-class blast yield at an optimal 450 m thermonuclear airburst with precision terminal glide trim.",
                "nuclearBomb1_internal", 3.67f,
                1.10f, 1.08f, 1.00f, 1.00f, -1f, -1f, 24000f, -1f, 1200000000f, -1f,
                false, false, true, heloCompatible: false, fixedWingCompatible: true,
                new MountSpec("ARMORY_WEST_B83", "nuclearBomb1_external"),
                new MountSpec("ARMORY_WEST_B83_bay1_internal", "nuclearBomb1_internal", "(bay)"),
                new MountSpec("ARMORY_WEST_B83_bay2_internal", "nuclearBomb1_internalx2", "(bay)"),
                new MountSpec("ARMORY_WEST_B83_bay4_internal", "nuclearBomb1_internalx4_stack", "(bay)")),
        };

        static readonly HashSet<string> AlwaysExcludedAircraft = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "J20", "J35", "J10C", "J15", "J36", "H6K", "H20", "Y20",
            "SU34", "SU35", "SU47", "SU57", "MIG31BM", "MIG35", "TU160", "TU95", "IL76",
            "KA52", "MI28", "MI26", "MI8",
            "Z9", "Z10", "Z11", "Z19", "Z20", "Z21",
            "MR35", "STU53", "FB62", "PALA36", "OA190", "CI109",
            "MC36", "PB264", "C21", "KC46", "SA2", "HC87",
            "UtilityHelo1", "QuadVTOL2", "Trainer1", "VTOLTrainer1",
        };

        static readonly HashSet<string> HeloLightAircraft = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AttackHelo1", "AH64E", "AH31_Kukri", "AH31Kukri", "QuadVTOL1", "SmallProp1",
            "COIN", "COINJ", "MH60X", "MV75", "MH47", "AT99",
        };

        static Dictionary<string, WeaponMount> builtMountMap;
        static Dictionary<WeaponMount, List<WeaponMount>> builtDonorToWest;
        static Dictionary<WeaponMount, GapSpec> builtMountToSpec;

        internal static int Install(ArmoryCatalog catalog)
        {
            var art = EastMeshArt.LoadWestGap(Specs.Select(s => s.Key));
            builtMountMap = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            builtDonorToWest = new Dictionary<WeaponMount, List<WeaponMount>>();
            builtMountToSpec = new Dictionary<WeaponMount, GapSpec>();
            int loaded = 0;

            foreach (var spec in Specs)
            {
                try
                {
                    catalog.Group(() => BuildFamily(catalog, art[spec.Key], spec));
                    loaded++;
                }
                catch (Exception ex)
                {
                    catalog.Log($"[Armory WestGap] Reverted {spec.Key}: {ex}");
                }
            }

            catalog.Log($"[Armory WestGap] Registered {loaded}/{Specs.Length} US gap families ({builtMountMap.Count} mounts).");
            return loaded;
        }

        static void BuildFamily(ArmoryCatalog catalog, EastMeshArt artModel, GapSpec spec)
        {
            string unitKey = "ARMORY_WEST_" + spec.Key + "_UNIT";
            if (Encyclopedia.Lookup.ContainsKey(unitKey))
                throw new InvalidOperationException("Duplicate WestGap unit key " + unitKey);

            var flightDonorMount = ArmoryCatalog.Find(spec.FlightDonor);
            var origFlight = flightDonorMount.info.weaponPrefab;
            var origDef = origFlight.GetComponent<Missile>().definition as MissileDefinition;
            if (!origDef || origDef.unitPrefab != origFlight)
                throw new InvalidOperationException("Invalid flight donor for " + spec.Key);

            var def = catalog.Copy(origDef);
            var flight = catalog.Template(origFlight, unitKey);
            var identity = flight.GetComponent<NetworkIdentity>();
            if (!identity) throw new InvalidOperationException("No NetworkIdentity on " + unitKey);
            identity.ClearSceneId();
            identity.PrefabHash = catalog.ClaimHash("local.armory.westgap/", unitKey);

            def.name = def.jsonKey = unitKey;
            def.unitName = spec.Name;
            def.code = spec.Code;
            def.description = spec.Description;

            var info = catalog.Copy(flightDonorMount.info);
            info.name = unitKey + "_Info";
            info.weaponName = spec.Name;
            info.shortName = spec.ShortName;
            info.description = spec.Description;
            info.weaponPrefab = flight;
            if (spec.NuclearFlag) info.nuclear = true;
            if (spec.ArmorTier > 0f) info.armorTierEffectiveness = spec.ArmorTier;
            if (spec.BlastOverride > 0f) info.blastDamage = spec.BlastOverride;
            if (spec.PierceOverride > 0f) info.pierceDamage = spec.PierceOverride;
            if (spec.TopSpeedOverride > 0f) info.maxSpeed = spec.TopSpeedOverride;
            if (spec.RangeMax > 0f)
            {
                var req = info.targetRequirements;
                req.maxRange = spec.RangeMax;
                info.targetRequirements = req;
            }

            var missile = flight.GetComponent<Missile>();
            missile.definition = def;
            missile.unitName = spec.Name;
            ArmoryCatalog.MissileInfoField.SetValue(missile, info);
            if (spec.BlastOverride > 0f) ArmoryCatalog.MissileBlast.SetValue(missile, spec.BlastOverride);
            if (spec.PierceOverride > 0f) ArmoryCatalog.MissilePierce.SetValue(missile, spec.PierceOverride);
            ArmoryCatalog.MissileTorque.SetValue(missile, (float)ArmoryCatalog.MissileTorque.GetValue(missile) * spec.TorqueMult);
            ArmoryCatalog.MissileMaxTurn.SetValue(missile, (float)ArmoryCatalog.MissileMaxTurn.GetValue(missile) * spec.TurnMult);
            if (spec.ThrustMult != 1f || spec.BurnMult != 1f || spec.TopSpeedOverride > 0f)
                ArmoryCatalog.ScaleMotors(missile, spec.ThrustMult, spec.BurnMult, spec.TopSpeedOverride);

            var seeker = flight.GetComponent<MissileSeeker>();
            if (seeker && spec.StealthNoWarn) ArmoryCatalog.SeekerWarning.SetValue(seeker, false);

            ConfigureSeekerAndAero(spec, flight, missile, info, seeker);

            var flightDisplay = artModel.Fit(flight.transform, false);
            ApplyFlightLength(flightDisplay, spec.DisplayLength);
            def.unitPrefab = flight;
            catalog.RegisterDefinition(unitKey, def);

            int builtMounts = 0;
            foreach (var ms in spec.Mounts)
            {
                if (!Encyclopedia.WeaponLookup.TryGetValue(ms.DonorKey, out var src) || !src || !src.prefab)
                    continue;
                if (Encyclopedia.WeaponLookup.ContainsKey(ms.Key))
                    throw new InvalidOperationException("Duplicate WestGap mount key " + ms.Key);

                var mountPrefab = catalog.Template(src.prefab, ms.Key);
                var children = mountPrefab.GetComponentsInChildren<Weapon>(true);
                if (children.Length == 0 || children.Any(c => !(c is MountedMissile)))
                    continue;

                var mountViews = new List<Transform>();
                foreach (var child in children)
                {
                    child.info = info;
                    mountViews.Add(artModel.Fit(child.transform, true));
                }
                if (mountViews.Count > 1) artModel.Match(mountViews);
                WestDisplay.Seated(ms.Key, mountPrefab.transform, mountViews);

                var row = catalog.Copy(src);
                row.name = row.jsonKey = ms.Key;
                row.info = info;
                row.prefab = mountPrefab;
                row.mountName = FormatMountName(spec.Name, row.ammo, ms.LabelSuffix);
                catalog.RegisterMount(ms.Key, row);

                builtMountMap[ms.Key] = row;
                builtMountToSpec[row] = spec;
                if (!builtDonorToWest.TryGetValue(src, out var list))
                    builtDonorToWest[src] = list = new List<WeaponMount>();
                list.Add(row);
                builtMounts++;
            }

            if (builtMounts == 0)
                throw new InvalidOperationException("No carrier mounts built for " + spec.Key);
        }

        static void ConfigureSeekerAndAero(GapSpec spec, GameObject flight, Missile missile, WeaponInfo info, MissileSeeker seeker)
        {
            if (spec.Key == "STINGER")
            {
                // Low-drag Midge/Mistral-proven aero so Stinger ATAS never stalls on crisp off-axis turns
                ArmoryCatalog.MissileMass.SetValue(missile, 10.5f);
                ArmoryCatalog.MissileTorque.SetValue(missile, 3.3f);
                ArmoryCatalog.MissileGLimit.SetValue(missile, 30f);
                ArmoryCatalog.MissileMaxTurn.SetValue(missile, 40f);
                ArmoryCatalog.MissileFinArea.SetValue(missile, 0.032f);
                ArmoryCatalog.SetField(missile, "PIDFactors", new PIDFactors(1f, 0f, 0.12f));
                ArmoryCatalog.TuneMotor(missile, 0, thrust: 4400f, burnTime: 3.1f, fuelMass: 4.5f, topSpeed: 820f);
                var ir = flight.GetComponent<IRSeeker>();
                if (ir)
                {
                    ArmoryCatalog.IrFlareRej.SetValue(ir, 20f);
                    ArmoryCatalog.SetField(ir, "guidanceDelay", 0.05f);
                    ArmoryCatalog.SetField(ir, "topSpeed", 820f);
                }
                if (seeker) ArmoryCatalog.SeekerProxyFuse.SetValue(seeker, true);
            }
            else if (spec.Key == "AIM9X_BLK3")
            {
                var ir = flight.GetComponent<IRSeeker>();
                if (ir)
                {
                    ArmoryCatalog.IrFlareRej.SetValue(ir, 32f);
                    ArmoryCatalog.SetField(ir, "guidanceDelay", 0.05f);
                    ArmoryCatalog.SetField(ir, "topSpeed", 1220f);
                }
                if (seeker) ArmoryCatalog.SeekerProxyFuse.SetValue(seeker, true);
            }
            else if (spec.Key == "HELLFIRE_R" || spec.Key == "APKWS" || spec.Key == "PAVEWAY")
            {
                info.laserGuided = true;
                info.missile = true;
                var laser = flight.GetComponent<LaserSeeker>();
                if (laser)
                {
                    ArmoryCatalog.LaserMaxAngle.SetValue(laser, 72f);
                    ArmoryCatalog.LaserError.SetValue(laser, spec.Key == "PAVEWAY" ? 0.0005f : 0.002f);
                    ArmoryCatalog.LaserDelay.SetValue(laser, spec.Key == "PAVEWAY" ? 0.35f : 0.12f);
                    ArmoryCatalog.LaserMaxSpeed.SetValue(laser, spec.Key == "APKWS" ? 360f : 120f);
                    ArmoryCatalog.SetField(laser, "selfDestructAtSpeed", spec.Key == "PAVEWAY" ? 45f : 45f);
                }
                if (spec.Key == "HELLFIRE_R")
                {
                    ArmoryCatalog.MissileMass.SetValue(missile, 48f);
                    ArmoryCatalog.MissileTorque.SetValue(missile, 4.8f);
                    ArmoryCatalog.MissileGLimit.SetValue(missile, 24f);
                    ArmoryCatalog.MissileMaxTurn.SetValue(missile, 36f);
                    ArmoryCatalog.MissileFinArea.SetValue(missile, 0.085f);
                    ArmoryCatalog.TuneMotor(missile, 0, thrust: 8400f, burnTime: 7.4f, fuelMass: 22f, topSpeed: 460f);
                    var req = info.targetRequirements; req.maxSpeed = 120f; req.lineOfSight = true; info.targetRequirements = req;
                }
                else if (spec.Key == "APKWS")
                {
                    ArmoryCatalog.MissileMass.SetValue(missile, 16f);
                    ArmoryCatalog.MissileTorque.SetValue(missile, 4.2f);
                    ArmoryCatalog.MissileGLimit.SetValue(missile, 26f);
                    ArmoryCatalog.MissileMaxTurn.SetValue(missile, 40f);
                    ArmoryCatalog.MissileFinArea.SetValue(missile, 0.055f);
                    ArmoryCatalog.TuneMotor(missile, 0, thrust: 6800f, burnTime: 3.0f, fuelMass: 7f, topSpeed: 710f);
                    if (seeker) ArmoryCatalog.SeekerProxyFuse.SetValue(seeker, true);
                    var req = info.targetRequirements; req.maxSpeed = 360f; req.lineOfSight = true; info.targetRequirements = req;
                }
                else if (spec.Key == "PAVEWAY")
                {
                    info.overHorizon = true;
                    ArmoryCatalog.MissileMass.SetValue(missile, 420f);
                    ArmoryCatalog.MissileTorque.SetValue(missile, 6.5f);
                    ArmoryCatalog.MissileGLimit.SetValue(missile, 16f);
                    ArmoryCatalog.MissileMaxTurn.SetValue(missile, 26f);
                    ArmoryCatalog.MissileFinArea.SetValue(missile, 0.92f);
                    ArmoryCatalog.TuneMotor(missile, 0, thrust: 1800f, burnTime: 0.4f, fuelMass: 2f, topSpeed: 340f);
                    var req = info.targetRequirements; req.maxSpeed = 80f; req.lineOfSight = false; info.targetRequirements = req;
                }
            }
            else if (spec.Key == "PEREGRINE" || spec.Key == "AFLRW")
            {
                if (spec.Key == "AFLRW") ArmoryCatalog.MissileGLimit.SetValue(missile, 45f);
                var arh = flight.GetComponent<ARHSeeker>();
                if (arh)
                {
                    ArmoryCatalog.ArhHomeOnJam.SetValue(arh, true);
                    ArmoryCatalog.ArhMaxDatalinkAng.SetValue(arh, 180f);
                    ArmoryCatalog.ArhMaxTrackAng.SetValue(arh, 75f);
                    ArmoryCatalog.ArhJamTol.SetValue(arh, spec.Key == "AFLRW" ? 0.94f : 0.90f);
                    ArmoryCatalog.ArhLockPersev.SetValue(arh, spec.Key == "AFLRW" ? 18f : 12f);
                    ArmoryCatalog.ArhTermRange.SetValue(arh, spec.Key == "AFLRW" ? 42000f : 18000f);
                    if (spec.Key == "PEREGRINE") ArmoryCatalog.SetField(arh, "guidanceDelay", 0.05f);
                    var rpObj = ArmoryCatalog.ArhRadarParams.GetValue(arh);
                    if (rpObj != null)
                    {
                        var rpType = rpObj.GetType();
                        var fMax = rpType.GetField("maxRange");
                        if (fMax != null) fMax.SetValue(rpObj, spec.Key == "AFLRW" ? 56000f : 26000f);
                        ArmoryCatalog.ArhRadarParams.SetValue(arh, rpObj);
                    }
                }
                if (seeker && spec.Key == "PEREGRINE") ArmoryCatalog.SeekerProxyFuse.SetValue(seeker, true);
            }
            else if (spec.Key == "SIAW")
            {
                var arm = flight.GetComponent<ARMSeeker>();
                if (arm)
                {
                    ArmoryCatalog.ArmLoft.SetValue(arm, 0.58f);
                    ArmoryCatalog.ArmInertialDrift.SetValue(arm, 0.008f);
                }
            }
            else if (spec.Key == "RUSTY_DAGGER" || spec.Key == "BARRACUDA" || spec.Key == "HARPOON")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm)
                {
                    float alt = spec.Key == "HARPOON" ? 8.0f : (spec.Key == "BARRACUDA" ? 35f : 45f);
                    ArmoryCatalog.CruiseAlt.SetValue(cm, alt);
                    ArmoryCatalog.CruiseTermRange.SetValue(cm, spec.Key == "HARPOON" ? 7500f : 6500f);
                }
            }
            else if (spec.Key == "B83" || spec.Key == "GBU72")
            {
                var ob = flight.GetComponent<OpticalSeekerBomb>();
                if (ob && spec.Key == "B83")
                    ArmoryCatalog.OptBombAirburst.SetValue(ob, 450f);
                if (spec.Key == "GBU72")
                    ArmoryCatalog.MissileImpactFuseDelay.SetValue(missile, 0.14f);
            }
            else
            {
                // OpticalSeeker weapons: Longbow, JAGM-MR, Spike-NLOS, Maverick, Altius, SLAM-ER, Quicksink, PJDAM, SDB1, Mako
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    bool terrain = spec.Key == "SPIKE_NLOS" || spec.Key == "ALTIUS" || spec.Key == "SLAM_ER" || spec.Key == "PJDAM";
                    ArmoryCatalog.OptTerrain.SetValue(opt, terrain);
                    ArmoryCatalog.OptSearchRad.SetValue(opt, Math.Min(35000f, spec.RangeMax));
                    ArmoryCatalog.OptSearchAng.SetValue(opt, 65f);
                    ArmoryCatalog.OptMaxSpeed.SetValue(opt, spec.Key == "MAKO" ? 180f : 120f);
                    ArmoryCatalog.SetField(opt, "selfDestructAtSpeed", spec.Key == "MAKO" ? 80f : 50f);
                    if (spec.Key == "SPIKE_NLOS" || spec.Key == "ALTIUS" || spec.Key == "SLAM_ER" || spec.Key == "MAKO" || spec.Key == "HELLFIRE_L" || spec.Key == "JAGM_MR")
                    {
                        var ta = ArmoryCatalog.OptTopAttack.GetValue(opt) as TopAttack;
                        if (ta != null) ta.Amount = 0f;
                    }
                    if (spec.Key == "HELLFIRE_L" || spec.Key == "JAGM_MR")
                    {
                        ArmoryCatalog.OptLoft.SetValue(opt, 0.05f);
                        var jk = ArmoryCatalog.OptJink.GetValue(opt) as JinkEvasion;
                        if (jk != null) jk.amount = 0f;
                        ArmoryCatalog.MissileGLimit.SetValue(missile, 26f);
                    }
                }
                if (spec.Key == "ALTIUS")
                {
                    // 3-minute quiet pusher-prop electric endurance for loitering hunter-killer orbits
                    ArmoryCatalog.TuneMotor(missile, 0, thrust: 3400f, burnTime: 180f, fuelMass: 24f, topSpeed: 205f);
                }
                if (spec.Key == "MAKO")
                {
                    ArmoryCatalog.MissileGLimit.SetValue(missile, 28f);
                }
                if (spec.Key == "SPIKE_NLOS" || spec.Key == "ALTIUS" || spec.Key == "SLAM_ER")
                {
                    info.overHorizon = true;
                    var req = info.targetRequirements; req.lineOfSight = false; info.targetRequirements = req;
                }
            }
        }

        static void ApplyFlightLength(Transform display, float targetLength)
        {
            if (!display || targetLength <= 0.1f) return;
            var parent = display.parent.lossyScale;
            if (Mathf.Min(Mathf.Abs(parent.x), Mathf.Min(Mathf.Abs(parent.y), Mathf.Abs(parent.z))) < 0.0001f) return;
            var mf = display.GetComponent<MeshFilter>();
            if (!mf || !mf.sharedMesh) return;
            var center = mf.sharedMesh.bounds.center;
            var pivot = display.localPosition + Vector3.Scale(center, display.localScale);
            display.localScale = new Vector3(targetLength / Mathf.Abs(parent.x), targetLength / Mathf.Abs(parent.y), targetLength / Mathf.Abs(parent.z));
            display.localPosition = pivot - Vector3.Scale(center, display.localScale);
        }

        static string FormatMountName(string baseName, int ammo, string suffix)
        {
            string count = ammo > 1 ? " x" + ammo : "";
            return string.IsNullOrEmpty(suffix) ? baseName + count : baseName + count + " " + suffix;
        }

        static bool IsAlwaysExcluded(string key)
        {
            if (AlwaysExcludedAircraft.Contains(key)) return true;
            string low = key.ToLowerInvariant();
            return low.Contains("mig") || low.Contains("pala") || low.Contains("tanker");
        }

        static bool IsHeloOrLight(string key)
        {
            if (HeloLightAircraft.Contains(key)) return true;
            string low = key.ToLowerInvariant();
            return low.Contains("helo") || low.Contains("helicopter") || low.Contains("prop");
        }

        // Runs at priority = -200 AFTER Priority.Last aircraft store hooks (AH64E, F35A, B21, B52H, B1B, MV75, MH60X, etc.)
        internal static void LateAttach(ArmoryCatalog catalog)
        {
            if (builtMountMap == null || builtMountMap.Count == 0) return;
            int acCount = 0;

            foreach (var def in catalog.Book.aircraft)
            {
                if (!def || !def.unitPrefab || string.IsNullOrEmpty(def.jsonKey)) continue;
                if (IsAlwaysExcluded(def.jsonKey)) continue;

                var wm = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                var sets = wm?.hardpointSets;
                if (sets == null || sets.Length == 0) continue;

                bool heloOnly = IsHeloOrLight(def.jsonKey);
                int added = 0;

                try
                {
                    // 1. Donor-matched attachment across all compatible US/Western aircraft & Rapid Dragon transports
                    foreach (var set in sets)
                    {
                        var opts = set?.weaponOptions;
                        if (opts == null || opts.Count == 0) continue;
                        var snapshot = opts.ToArray();
                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var existing in snapshot)
                        {
                            if (!existing || !builtDonorToWest.TryGetValue(existing, out var westOpts)) continue;
                            foreach (var w in westOpts)
                            {
                                if (opts.Contains(w) || !builtMountToSpec.TryGetValue(w, out var spec)) continue;
                                if (heloOnly && !spec.HeloCompatible) continue;
                                if (!heloOnly && !spec.FixedWingCompatible) continue;
                                bool isBay = w.jsonKey.EndsWith("_internal", StringComparison.Ordinal);
                                string sig = spec.Key + "|" + w.ammo + "|" + (isBay ? "B" : "E");
                                if (!seen.Add(sig)) continue;
                                opts.Add(w);
                                added++;
                            }
                        }
                    }

                    // 2. Explicit custom-bay / custom-pylon wiring for installed US mods whose sets use custom mount keys
                    if (def.jsonKey == "AH64E" && sets.Length >= 5)
                    {
                        added += AppendKeys(sets[1], "ARMORY_WEST_HELLFIRE_L_x4", "ARMORY_WEST_HELLFIRE_R_x4", "ARMORY_WEST_JAGM_MR_x4", "ARMORY_WEST_SPIKE_NLOS_x4", "ARMORY_WEST_APKWS_pod4", "ARMORY_WEST_ALTIUS_x2");
                        added += AppendKeys(sets[2], "ARMORY_WEST_HELLFIRE_L_x4", "ARMORY_WEST_HELLFIRE_R_x4", "ARMORY_WEST_JAGM_MR_x4", "ARMORY_WEST_SPIKE_NLOS_x2", "ARMORY_WEST_APKWS_pod4", "ARMORY_WEST_ALTIUS_x2");
                        added += AppendKeys(sets[3], "ARMORY_WEST_HELLFIRE_L_x4", "ARMORY_WEST_HELLFIRE_R_x4", "ARMORY_WEST_JAGM_MR_x4", "ARMORY_WEST_SPIKE_NLOS_x2", "ARMORY_WEST_APKWS_pod4", "ARMORY_WEST_ALTIUS_x2");
                        added += AppendKeys(sets[4], "ARMORY_WEST_STINGER_x2");
                        AppendPresets(catalog, def, sets, ApachePresets);
                    }
                    else if ((def.jsonKey == "MH60X" || def.jsonKey == "MV75" || def.jsonKey == "MH47") && sets.Length >= 2)
                    {
                        for (int i = 0; i < sets.Length; i++)
                        {
                            if (IsGunSet(sets[i])) continue;
                            added += AppendKeys(sets[i], "ARMORY_WEST_HELLFIRE_L_x4", "ARMORY_WEST_HELLFIRE_R_x4", "ARMORY_WEST_JAGM_MR_x4", "ARMORY_WEST_SPIKE_NLOS_x2", "ARMORY_WEST_APKWS_pod4", "ARMORY_WEST_ALTIUS_x2", "ARMORY_WEST_STINGER_x2");
                        }
                    }
                    else if (def.jsonKey == "B21" && sets.Length >= 2)
                    {
                        for (int i = 0; i < sets.Length; i++)
                            added += AppendKeys(sets[i], "ARMORY_WEST_BARRACUDA_bay4_internal", "ARMORY_WEST_RUSTY_DAGGER_bay8_internal", "ARMORY_WEST_SLAM_ER_bay2_internal", "ARMORY_WEST_HARPOON_bay4_internal", "ARMORY_WEST_QUICKSINK_bay4_internal", "ARMORY_WEST_MAKO_bay4_internal", "ARMORY_WEST_GBU72_bay4_internal", "ARMORY_WEST_SDB1_bay6_internal", "ARMORY_WEST_PJDAM_bay8_internal", "ARMORY_WEST_B83_bay2_internal", "ARMORY_WEST_AFLRW_bay2_internal");
                        AppendPresets(catalog, def, sets, B21GapPresets);
                    }
                    else if ((def.jsonKey == "B52H" || def.jsonKey == "B1B") && sets.Length >= 2)
                    {
                        for (int i = 0; i < sets.Length; i++)
                        {
                            if (IsGunSet(sets[i])) continue;
                            added += AppendKeys(sets[i], "ARMORY_WEST_BARRACUDA_bay4_internal", "ARMORY_WEST_RUSTY_DAGGER_bay8_internal", "ARMORY_WEST_SLAM_ER_bay4_internal", "ARMORY_WEST_HARPOON_bay4_internal", "ARMORY_WEST_QUICKSINK_bay4_internal", "ARMORY_WEST_MAKO_bay4_internal", "ARMORY_WEST_GBU72_bay4_internal", "ARMORY_WEST_SDB1_bay6_internal", "ARMORY_WEST_PJDAM_bay8_internal", "ARMORY_WEST_B83_bay4_internal", "ARMORY_WEST_AFLRW_bay2_internal");
                        }
                    }
                    else if (def.jsonKey == "F35A" && sets.Length >= 2)
                    {
                        for (int i = 0; i < sets.Length; i++)
                        {
                            if (IsGunSet(sets[i])) continue;
                            bool isBay = (sets[i].name ?? "").IndexOf("bay", StringComparison.OrdinalIgnoreCase) >= 0 || i <= 2;
                            if (isBay)
                                added += AppendKeys(sets[i], "ARMORY_WEST_SIAW_bay2_internal", "ARMORY_WEST_MAKO_bay_internal", "ARMORY_WEST_PEREGRINE_bay2_internal", "ARMORY_WEST_SDB1_bay4_internal", "ARMORY_WEST_PJDAM_bay2_internal", "ARMORY_WEST_QUICKSINK_bay2_internal", "ARMORY_WEST_BARRACUDA_bay_internal", "ARMORY_WEST_RUSTY_DAGGER_bay_internal", "ARMORY_WEST_AIM9X_BLK3_bay_internal");
                            else
                                added += AppendKeys(sets[i], "ARMORY_WEST_SIAW", "ARMORY_WEST_MAKO", "ARMORY_WEST_PEREGRINE_x2", "ARMORY_WEST_AIM9X_BLK3", "ARMORY_WEST_BARRACUDA", "ARMORY_WEST_RUSTY_DAGGER", "ARMORY_WEST_QUICKSINK", "ARMORY_WEST_PJDAM", "ARMORY_WEST_PAVEWAY", "ARMORY_WEST_SDB1_x4", "ARMORY_WEST_SLAM_ER", "ARMORY_WEST_HARPOON");
                        }
                    }

                    // 3. Stock showcase presets
                    if (def.jsonKey == "AttackHelo1") AppendPresets(catalog, def, sets, StockHeloUsPresets);
                    else if (def.jsonKey == "Multirole1") AppendPresets(catalog, def, sets, IfritUsGapPresets);
                    else if (def.jsonKey == "Darkreach") AppendPresets(catalog, def, sets, DarkreachUsGapPresets);

                    if (added > 0) acCount++;
                }
                catch (Exception ex)
                {
                    catalog.Log($"[Armory WestGap] Failed attaching to {def.jsonKey}: {ex}");
                }
            }

            catalog.Log($"[Armory WestGap] Late-attached US gap arsenal across {acCount} aircraft/helicopters.");
        }

        static bool IsGunSet(HardpointSet set) =>
            set?.weaponOptions != null && set.weaponOptions.Any(w => w != null && w.info != null && !w.info.missile && !w.info.bomb);

        static int AppendKeys(HardpointSet set, params string[] keys)
        {
            var opts = set?.weaponOptions;
            if (opts == null) return 0;
            int n = 0;
            foreach (var k in keys)
            {
                if (builtMountMap.TryGetValue(k, out var m) && m && !opts.Contains(m))
                {
                    opts.Add(m);
                    n++;
                }
            }
            return n;
        }

        sealed class PresetRecipe
        {
            internal readonly string Name;
            internal readonly float Fuel;
            internal readonly string[][] SlotPreferences;
            internal PresetRecipe(string name, float fuel, params string[][] slotPrefs)
            { Name = name; Fuel = fuel; SlotPreferences = slotPrefs; }
        }

        static readonly PresetRecipe[] ApachePresets =
        {
            new PresetRecipe("US Apache Outrider & Tracer", 0.65f,
                new[] { "ARMORY_WEST_HELLFIRE_L_x4" },
                new[] { "ARMORY_WEST_APKWS_pod4" },
                new[] { "ARMORY_WEST_APKWS_pod4" },
                new[] { "ARMORY_WEST_STINGER_x2" }),
            new PresetRecipe("US Apache Overwatch & Marshal", 0.65f,
                new[] { "ARMORY_WEST_SPIKE_NLOS_x4", "ARMORY_WEST_SPIKE_NLOS_x2" },
                new[] { "ARMORY_WEST_JAGM_MR_x4" },
                new[] { "ARMORY_WEST_JAGM_MR_x4" },
                new[] { "ARMORY_WEST_STINGER_x2" }),
            new PresetRecipe("US Apache Launched Effects (Buzzard)", 0.68f,
                new[] { "ARMORY_WEST_ALTIUS_x2" },
                new[] { "ARMORY_WEST_HELLFIRE_R_x4" },
                new[] { "ARMORY_WEST_HELLFIRE_R_x4" },
                new[] { "ARMORY_WEST_STINGER_x2" }),
        };

        static readonly PresetRecipe[] StockHeloUsPresets =
        {
            new PresetRecipe("US Apache Outrider & Overwatch", 0.72f,
                new[] { "ARMORY_WEST_SPIKE_NLOS_x4", "ARMORY_WEST_SPIKE_NLOS_x2", "ARMORY_WEST_HELLFIRE_L_x4" },
                new[] { "ARMORY_WEST_JAGM_MR_x4", "ARMORY_WEST_HELLFIRE_L_x4", "ARMORY_WEST_APKWS_pod4" },
                new[] { "ARMORY_WEST_STINGER_x2", "ARMORY_WEST_STINGER_wing" }),
            new PresetRecipe("US Helo Launched Effects (Buzzard)", 0.74f,
                new[] { "ARMORY_WEST_ALTIUS_x4", "ARMORY_WEST_ALTIUS_x2", "ARMORY_WEST_ALTIUS" },
                new[] { "ARMORY_WEST_HELLFIRE_R_x4", "ARMORY_WEST_APKWS_pod4" },
                new[] { "ARMORY_WEST_STINGER_x2", "ARMORY_WEST_STINGER_wing" }),
        };

        static readonly PresetRecipe[] IfritUsGapPresets =
        {
            new PresetRecipe("US Next-Gen Air Dominance (Horizon + Snapshot)", 0.74f,
                new[] { "ARMORY_WEST_PEREGRINE_bay3_internal", "ARMORY_WEST_PEREGRINE_bay2_internal", "ARMORY_WEST_AFLRW_bay2_internal", "ARMORY_WEST_AIM9X_BLK3_bay_internal" },
                new[] { "ARMORY_WEST_AFLRW_x2", "ARMORY_WEST_AFLRW", "ARMORY_WEST_AFLRW_bay2_internal" },
                new[] { "ARMORY_WEST_PEREGRINE_x3", "ARMORY_WEST_PEREGRINE_x2", "ARMORY_WEST_PEREGRINE" },
                new[] { "ARMORY_WEST_AIM9X_BLK3_x2", "ARMORY_WEST_AIM9X_BLK3", "ARMORY_WEST_AIM9X_BLK3_bay3_internal" }),
            new PresetRecipe("US Stand-In Hypersonic (Thunderhead + Bushwhacker)", 0.76f,
                new[] { "ARMORY_WEST_PEREGRINE_bay2_internal", "ARMORY_WEST_SIAW_bay2_internal", "ARMORY_WEST_MAKO_bay_internal", "ARMORY_WEST_AIM9X_BLK3_bay_internal" },
                new[] { "ARMORY_WEST_MAKO", "ARMORY_WEST_MAKO_light", "ARMORY_WEST_SLAM_ER" },
                new[] { "ARMORY_WEST_SIAW_x2", "ARMORY_WEST_SIAW", "ARMORY_WEST_BARRACUDA_x2" },
                new[] { "ARMORY_WEST_AIM9X_BLK3_x2", "ARMORY_WEST_AIM9X_BLK3" }),
            new PresetRecipe("US Maritime Keelhaul & Grapnel", 0.76f,
                new[] { "ARMORY_WEST_PEREGRINE_bay2_internal", "ARMORY_WEST_QUICKSINK_bay2_internal" },
                new[] { "ARMORY_WEST_HARPOON", "ARMORY_WEST_HARPOON_light", "ARMORY_WEST_SLAM_ER" },
                new[] { "ARMORY_WEST_QUICKSINK", "ARMORY_WEST_PJDAM_x2", "ARMORY_WEST_PJDAM" },
                new[] { "ARMORY_WEST_AIM9X_BLK3_x2", "ARMORY_WEST_AIM9X_BLK3" }),
        };

        static readonly PresetRecipe[] DarkreachUsGapPresets =
        {
            new PresetRecipe("US Affordable Mass (Posse + Bowie)", 0.80f,
                new[] { "ARMORY_WEST_BARRACUDA_bay4_internal", "ARMORY_WEST_BARRACUDA_bay8_internal" },
                new[] { "ARMORY_WEST_RUSTY_DAGGER_bay8_internal", "ARMORY_WEST_PJDAM_bay8_internal" },
                new[] { "ARMORY_WEST_MAKO_bay4_internal", "ARMORY_WEST_GBU72_bay4_internal" }),
            new PresetRecipe("US Strategic Megaton (Megaton + Highwayman)", 0.80f,
                new[] { "ARMORY_WEST_B83_bay2_internal", "ARMORY_WEST_B83_bay4_internal", "ARMORY_WEST_B83_bay1_internal" },
                new[] { "ARMORY_WEST_SLAM_ER_bay4_internal", "ARMORY_WEST_SLAM_ER_bay2_internal" },
                new[] { "ARMORY_WEST_QUICKSINK_bay4_internal", "ARMORY_WEST_GBU72_bay4_internal" }),
        };

        static readonly PresetRecipe[] B21GapPresets =
        {
            new PresetRecipe("B-21 Thunderhead & Posse", 0.78f,
                new[] { "ARMORY_WEST_MAKO_bay4_internal" },
                new[] { "ARMORY_WEST_BARRACUDA_bay4_internal" }),
            new PresetRecipe("B-21 Megaton", 0.80f,
                new[] { "ARMORY_WEST_B83_bay2_internal" },
                new[] { "ARMORY_WEST_B83_bay2_internal" }),
            new PresetRecipe("B-21 Keelhaul Maritime", 0.78f,
                new[] { "ARMORY_WEST_QUICKSINK_bay4_internal" },
                new[] { "ARMORY_WEST_HARPOON_bay4_internal" }),
        };

        static void AppendPresets(ArmoryCatalog catalog, AircraftDefinition def, HardpointSet[] sets, PresetRecipe[] recipes)
        {
            var parameters = def.aircraftParameters;
            if (parameters == null) return;
            var originals = parameters.StandardLoadouts ?? Array.Empty<StandardLoadout>();
            var existingNames = new HashSet<string>(originals.Where(x => x != null).Select(x => x.Name), StringComparer.Ordinal);
            var added = new List<StandardLoadout>();

            bool set0IsGun = sets.Length > 0 && IsGunSet(sets[0]);
            WeaponMount defaultGun = set0IsGun ? sets[0].weaponOptions.FirstOrDefault(w => w != null) : null;

            foreach (var r in recipes)
            {
                if (existingNames.Contains(r.Name)) continue;
                var weapons = new List<WeaponMount>(sets.Length);
                int filled = 0, prefIdx = 0;

                for (int i = 0; i < sets.Length; i++)
                {
                    if (i == 0 && set0IsGun) { weapons.Add(defaultGun); continue; }
                    var opts = sets[i]?.weaponOptions;
                    WeaponMount picked = null;
                    if (opts != null && prefIdx < r.SlotPreferences.Length)
                    {
                        foreach (var ck in r.SlotPreferences[prefIdx])
                        {
                            if (builtMountMap.TryGetValue(ck, out var m) && opts.Contains(m))
                            { picked = m; filled++; break; }
                        }
                    }
                    if (picked == null && opts != null)
                    {
                        foreach (var grp in r.SlotPreferences)
                        {
                            foreach (var ck in grp)
                            {
                                if (builtMountMap.TryGetValue(ck, out var m) && opts.Contains(m))
                                { picked = m; filled++; break; }
                            }
                            if (picked != null) break;
                        }
                    }
                    weapons.Add(picked);
                    prefIdx++;
                }

                if (filled > 0)
                {
                    added.Add(new StandardLoadout
                    {
                        Name = r.Name,
                        FuelRatio = r.Fuel,
                        disabled = false,
                        loadout = Loads035.Row(weapons),
                    });
                }
            }

            if (added.Count > 0)
            {
                parameters.StandardLoadouts = originals.Concat(added).ToArray();
                catalog.Log($"[Armory WestGap] Added {added.Count} presets to {def.jsonKey}.");
            }
        }
    }
}
