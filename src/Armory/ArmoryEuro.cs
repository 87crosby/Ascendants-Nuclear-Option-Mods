using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;

namespace ArmoryRuntime
{
    // Unified Armory Europe catalog (built directly into Armory 2.5.0, not a separate submod):
    // 18 bespoke weapons analogous to the modern European arsenal (MBDA, Diehl, Saab, Kongsberg, Safran) —
    // each with its own sculpted 3D model (embedded fallback Armory.Euro.models + full PBR textures in Armory.Art.bin),
    // authentic native Nuclear Option seeker, vanilla/Armory naming, and tailored real-life flight mechanics.
    internal static class ArmoryEuro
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

        internal sealed class EuroSpec
        {
            internal readonly string Key;
            internal readonly string Name;
            internal readonly string ShortName;
            internal readonly string Code;
            internal readonly string Description;
            internal readonly string FlightDonor;
            internal readonly float DisplayLength;     // Target visual length in metres on flight prefabs & open singles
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
            internal readonly bool HeloCompatible;     // Also attaches to Western/stock attack helicopters & light CAS
            internal readonly MountSpec[] Mounts;

            internal EuroSpec(
                string key, string name, string shortName, string code, string description,
                string flightDonor, float displayLength,
                float torqueMult, float turnMult, float thrustMult, float burnMult,
                float topSpeedOverride, float flareRejection, float rangeMax, float armorTier,
                float blastOverride, float pierceOverride,
                bool stealthNoWarn, bool homeOnJam, bool nuclearFlag, bool heloCompatible,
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
                Mounts = mounts;
            }
        }

        internal static readonly EuroSpec[] Specs =
        {
            // ---- Group 1: European Air-to-Air Dominance (5) ----
            new EuroSpec(
                "METEOR", "AAM-55 Halberd", "AAM-55", "AAM55",
                "Throttleable ducted-ramjet beyond-visual-range active-radar missile (MBDA Meteor / MLU class). Sustains Mach 4+ ramjet energy into a 22 km NEZ throttle-up with GaN AESA burn-through, passive Home-on-Jam, Doppler chaff/DRFM rejection, and networked 2-way datalink.",
                "AAM4_single", 3.67f,
                1.38f, 1.38f, 1.26f, 1.25f, 1540f, -1f, 115000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: true, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_METEOR", "AAM2_single"),
                new MountSpec("ARMORY_EURO_METEOR_x2", "AAM2_double"),
                new MountSpec("ARMORY_EURO_METEOR_bay2_internal", "AAM2_double_internal", "(bay)"),
                new MountSpec("ARMORY_EURO_METEOR_heavy", "AAM4_single"),
                new MountSpec("ARMORY_EURO_METEOR_heavy_x2", "AAM4_double"),
                new MountSpec("ARMORY_EURO_METEOR_heavy_bay2_internal", "AAM4_double_internal_compact", "(bay)")),

            new EuroSpec(
                "IRIST", "IRM-S9 Falchion", "IRM-S9", "IRMS9",
                "Extreme off-boresight thrust-vectored imaging-IR dogfight and anti-missile weapon (Diehl IRIS-T / FCAAM class). Features 0.05 s TVC steering, scanning FPA silhouette-matching IRCCM with flare-blanking coast, 180-degree LOAL datalink, and anti-missile proximity intercept.",
                "AAM3_single", 2.94f,
                1.10f, 1.12f, 1.10f, 1.08f, -1f, 30f, 18000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_IRIST", "AAM3_single"),
                new MountSpec("ARMORY_EURO_IRIST_x2", "AAM3_double"),
                new MountSpec("ARMORY_EURO_IRIST_bay_internal", "AAM3_single_internal", "(bay)"),
                new MountSpec("ARMORY_EURO_IRIST_bay3_internal", "AAM3_triple_internal_flat", "(bay)")),

            new EuroSpec(
                "ASRAAM", "IRM-S10 Dart", "IRM-S10", "IRMS10",
                "Wingless high-impulse imaging-IR interceptor (MBDA AIM-132 ASRAAM Block 6 class). Mach 3.6+ kinetic loft out to 24 km with 128x128 FPA imaging IRCCM, flare-blanking coast, and 2-way LOAL datalink.",
                "AAM3_single", 2.90f,
                1.06f, 1.08f, 1.24f, 1.20f, 1260f, 26f, 24000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_ASRAAM", "AAM3_single"),
                new MountSpec("ARMORY_EURO_ASRAAM_x2", "AAM3_double"),
                new MountSpec("ARMORY_EURO_ASRAAM_bay_internal", "AAM3_single_internal", "(bay)")),

            new EuroSpec(
                "MICA_RF", "AAM-37 Estoc-R", "AAM-37", "AAM37",
                "Dual-role WVR/BVR thrust-vectored AESA active-radar missile (MBDA MICA RF / MICA NG class). Immediate off-rail TVC agility, 62 km dual-pulse BVR reach, MICA NG AESA burn-through, passive Home-on-Jam, and Doppler chaff/DRFM rejection.",
                "AAM2_single", 3.10f,
                1.14f, 1.16f, 1.14f, 1.14f, -1f, -1f, 62000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: true, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_MICA_RF", "AAM2_single"),
                new MountSpec("ARMORY_EURO_MICA_RF_x2", "AAM2_double"),
                new MountSpec("ARMORY_EURO_MICA_RF_x3", "AAM2_triple"),
                new MountSpec("ARMORY_EURO_MICA_RF_bay2_internal", "AAM2_double_internal", "(bay)")),

            new EuroSpec(
                "MICA_IR", "MMR-S8 Estoc-I", "MMR-S8", "MMRS8",
                "Silent beyond-visual-range matrix imaging-IR missile with TVC and LOAL datalink (MBDA MICA IR / MICA NG class). Ambush-lofts out to 36 km with zero radar warning, matrix FPA flare-blanking IRCCM, and 2-way LOAL re-acquisition.",
                "AAM1_single", 3.10f,
                1.14f, 1.16f, 1.14f, 1.18f, -1f, 27f, 36000f, -1f, -1f, -1f,
                stealthNoWarn: true, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_MICA_IR", "AAM1_single"),
                new MountSpec("ARMORY_EURO_MICA_IR_x2", "AAM1_double"),
                new MountSpec("ARMORY_EURO_MICA_IR_bay3_internal", "AAM1_internalx3", "(bay)")),

            // ---- Group 2: European Tactical Anti-Armor, Mini-Cruise & EW (4) ----
            new EuroSpec(
                "BRIMSTONE", "AGM-58 Cinder", "AGM-58", "AGM58",
                "Supersonic multi-mode mmW/SAL anti-armor salvo missile (MBDA Brimstone 3 class). Tracks fast-moving vehicles and patrol craft, climbs into a roof-piercing top-attack plunge, and autonomously re-acquires adjacent armor if its primary target dies.",
                "AGM1_single", 1.80f,
                1.38f, 1.38f, 1.22f, 1.25f, 580f, -1f, 24000f, 9.0f, 18f, 3600f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: true,
                new MountSpec("ARMORY_EURO_BRIMSTONE", "AGM1_single"),
                new MountSpec("ARMORY_EURO_BRIMSTONE_x2", "AGM1_double"),
                new MountSpec("ARMORY_EURO_BRIMSTONE_x3", "bomb_glide1_triple"),
                new MountSpec("ARMORY_EURO_BRIMSTONE_x4", "AGM1_quad"),
                new MountSpec("ARMORY_EURO_BRIMSTONE_bay4_internal", "bomb_glide1_quad_inernal", "(bay)")),

            new EuroSpec(
                "SPEAR3", "AGM-140 Bardiche", "AGM-140", "AGM140",
                "Compact turbojet-powered network-enabled stand-off mini-cruise missile (MBDA SPEAR 3 class). Carried in quad packs, cruises 95 km at 140 m AGL with moving-target datalink, autonomous 2.5 km re-acquisition, and terminal CIWS weave.",
                "bomb_glide1_quad", 1.85f,
                1.14f, 1.10f, 1.00f, 1.00f, 285f, -1f, 95000f, 8.5f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_SPEAR3_x3", "bomb_glide1_triple"),
                new MountSpec("ARMORY_EURO_SPEAR3_x4", "bomb_glide1_quad"),
                new MountSpec("ARMORY_EURO_SPEAR3_bay4_internal", "bomb_glide1_quad_inernal", "(bay)"),
                new MountSpec("ARMORY_EURO_SPEAR3_bay6_internal", "bomb_glide1_six_inernal", "(bay)")),

            new EuroSpec(
                "HAMMER", "PAB-250R Trebuchet", "PAB-250R", "PAB250R",
                "Rocket-boosted modular stand-off precision munition (Safran AASM Hammer class). Fires a solid tail rocket right after release so even low-altitude jets can lob it up and over SAM rings to 55 km before a vertical 85-degree bunker plunge.",
                "bomb_250_glide_single", 3.10f,
                1.12f, 1.08f, 1.00f, 1.00f, 380f, -1f, 55000f, 9.0f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_HAMMER", "bomb_250_glide_single"),
                new MountSpec("ARMORY_EURO_HAMMER_x2", "bomb_250_glide_double"),
                new MountSpec("ARMORY_EURO_HAMMER_bay2_internal", "bomb_250_glide_internalx2", "(bay)"),
                new MountSpec("ARMORY_EURO_HAMMER_bay8_internal", "bomb_250_glide_internalx8", "(bay)")),

            new EuroSpec(
                "SPEAR_EW", "ALM-D40 Banshee", "ALM-D40", "ALMD40",
                "Compact stand-in digital DRFM electronic-warfare jammer missile (MBDA SPEAR-EW class). Loiters for 80 seconds in a racetrack orbit over enemy IADS, projecting 16 km wide-area radar jamming to blind SAM nets and soak interceptors.",
                "AShM2_single", 1.85f,
                1.14f, 1.12f, 0.96f, 1.50f, 250f, -1f, 110000f, 1f, 8f, 50f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_SPEAR_EW", "AShM2_single"),
                new MountSpec("ARMORY_EURO_SPEAR_EW_x2", "AShM2_double"),
                new MountSpec("ARMORY_EURO_SPEAR_EW_bay_internal", "AShM2_internal_single", "(bay)"),
                new MountSpec("ARMORY_EURO_SPEAR_EW_bay8_internal", "AShM2_internalx8", "(bay)")),

            // ---- Group 3: European Heavy Stealth Cruise, SEAD & Supersonic Nuclear (4) ----
            new EuroSpec(
                "SCALP", "ALM-C550 Revenant", "ALM-C550", "ALMC550",
                "Low-observable deep-strike stealth cruise missile (MBDA Storm Shadow / SCALP-EG class). Hugs terrain at 18 m AGL with suppressed warning, weaves inside 6.2 km, and executes a 210 m tandem bunker-busting pop-up steep dive.",
                "CruiseMissile1_internal", 4.95f,
                1.08f, 1.06f, 1.06f, 1.22f, 295f, -1f, 150000f, 9.5f, -1f, 5200f,
                stealthNoWarn: true, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_SCALP", "AShM1_single"),
                new MountSpec("ARMORY_EURO_SCALP_bay1_internal", "CruiseMissile1_internal", "(bay)"),
                new MountSpec("ARMORY_EURO_SCALP_bay2_internal", "CruiseMissile1_internalx2", "(bay)"),
                new MountSpec("ARMORY_EURO_SCALP_bay4_internal", "CruiseMissile1_internalx4", "(bay)"),
                new MountSpec("ARMORY_EURO_SCALP_bay6_internal", "CruiseMissile1_internalx6", "(bay)")),

            new EuroSpec(
                "TAURUS", "ALM-C600 Juggernaut", "ALM-C600", "ALMC600",
                "Heavy stealth bridge-and-bunker cruise missile with void-sensing penetrator (Taurus KEPD 350 class). Skims terrain at 16 m AGL across 165 km before pulling into a 260 m high-angle deep-penetration smash.",
                "CruiseMissile1_internal", 4.95f,
                1.08f, 1.06f, 1.08f, 1.28f, 305f, -1f, 165000f, 10.0f, 1600f, 6800f,
                stealthNoWarn: true, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_TAURUS", "AShM1_single"),
                new MountSpec("ARMORY_EURO_TAURUS_bay1_internal", "CruiseMissile1_internal", "(bay)"),
                new MountSpec("ARMORY_EURO_TAURUS_bay2_internal", "CruiseMissile1_internalx2", "(bay)"),
                new MountSpec("ARMORY_EURO_TAURUS_bay4_internal", "CruiseMissile1_internalx4", "(bay)")),

            new EuroSpec(
                "ALARM", "ARAD-170 Vigil", "ARAD-170", "ARAD170",
                "Loitering anti-radiation SEAD missile (MBDA ALARM class). Climbs into a steep 15 km SEAD arc; if the target radar shuts down, circles in an elevated loiter holding pattern over the site and plunges the instant any radar within 12 km re-emits or commits via INS.",
                "ARM1_single", 4.24f,
                1.12f, 1.10f, 1.14f, 1.32f, -1f, -1f, 90000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_ALARM", "ARM1_single"),
                new MountSpec("ARMORY_EURO_ALARM_x2", "ARM1_double"),
                new MountSpec("ARMORY_EURO_ALARM_bay2_internal", "ARM1_internalx2", "(bay)"),
                new MountSpec("ARMORY_EURO_ALARM_bay4_internal", "ARM1_internalx4", "(bay)")),

            new EuroSpec(
                "ASMPA", "ALND-9 Valiant (300kt)", "ALND-9", "ALND9",
                "Supersonic liquid-ramjet pre-strategic nuclear stand-off missile (MBDA ASMPA-R class). Screams across 175 km at Mach 3.2+ (1,050 m/s) with 6 reactive SAM-jammer bursts before executing a precision 340 m 300 kt nuclear airburst.",
                "CruiseMissile20kt_internalx2", 5.20f,
                1.08f, 1.08f, 1.65f, 1.25f, 1050f, -1f, 175000f, -1f, 300000000f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: true, heloCompatible: false,
                new MountSpec("ARMORY_EURO_ASMPA", "AShM3_single"),
                new MountSpec("ARMORY_EURO_ASMPA_bay2_internal", "CruiseMissile20kt_internalx2", "(bay)")),

            // ---- Group 4: European Maritime Anti-Ship Arsenal (3) ----
            new EuroSpec(
                "EXOCET", "AShM-139 Sailfish", "AShM-139", "ASHM139",
                "Combat-proven high-subsonic sea-skimming anti-ship missile (MBDA Exocet AM39 class). Drops to ultra-low 3.5 m wave-top skimming inside radar horizons, re-acquires nearby warships within 4.5 km if needed, and punches straight into the waterline hull.",
                "AShM1_single", 4.69f,
                1.10f, 1.08f, 1.12f, 1.15f, 315f, -1f, 90000f, 8.5f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_EXOCET", "AShM1_single"),
                new MountSpec("ARMORY_EURO_EXOCET_x2", "AShM1x2"),
                new MountSpec("ARMORY_EURO_EXOCET_light", "AShM2_single"),
                new MountSpec("ARMORY_EURO_EXOCET_bay4_internal", "AShM1_internalx4_stack", "(bay)")),

            new EuroSpec(
                "NSM", "AShM-185 Fjord", "AShM-185", "ASHM185",
                "Passive imaging-IR stealth anti-ship and land-attack missile (Kongsberg NSM / JSM class). Skims waves at 5 m with zero radar warning, autonomously hunts warships within 5.5 km, and executes violent dual-axis high-G terminal CIWS corkscrew jinks.",
                "AShM2_single", 3.96f,
                1.16f, 1.14f, 1.08f, 1.24f, 295f, -1f, 135000f, 8.5f, -1f, -1f,
                stealthNoWarn: true, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_NSM", "AShM2_single"),
                new MountSpec("ARMORY_EURO_NSM_x2", "AShM2_double"),
                new MountSpec("ARMORY_EURO_NSM_bay_internal", "AShM2_internal_single", "(bay)"),
                new MountSpec("ARMORY_EURO_NSM_heavy", "AShM1_single"),
                new MountSpec("ARMORY_EURO_NSM_bay4_internal", "AShM1_internalx4_stack", "(bay)")),

            new EuroSpec(
                "RBS15", "AShM-225 Kraken", "AShM-225", "ASHM225",
                "Heavy long-range all-weather semi-armor-piercing anti-ship missile (Saab RBS-15 Mk4 Gungnir class). Cruises 150 km at 6 m over the waves with 6 km autonomous warship search, terminal weaving, and a sudden 135 m deck-slam pop-up.",
                "AShM1_single", 4.35f,
                1.08f, 1.06f, 1.08f, 1.25f, 300f, -1f, 150000f, 9.5f, 1150f, 4600f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: false,
                new MountSpec("ARMORY_EURO_RBS15", "AShM1_single"),
                new MountSpec("ARMORY_EURO_RBS15_x2", "AShM1x2"),
                new MountSpec("ARMORY_EURO_RBS15_bay6_internal", "AShM1_internalx6", "(bay)")),

            // ---- Group 5: European Helicopter & Light-Attack Precision Arsenal (2) ----
            new EuroSpec(
                "AKERON", "AGM-138 Arbalest", "AGM-138", "AGM138",
                "Next-generation European fire-and-forget and Man-in-the-Loop (MITL) anti-armor missile (MBDA Akeron LP / PARS 3 LR class). Cruises at 160 m AGL into a tank-roof plunge with full HUD [Shift+T], Map [RMB], and Live EO Nose Camera [\\] retargeting.",
                "AGM_heavy_single", 1.80f,
                1.14f, 1.12f, 1.05f, 3.20f, 285f, -1f, 20000f, 9.0f, 140f, 3200f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: true,
                new MountSpec("ARMORY_EURO_AKERON", "AGM1_single"),
                new MountSpec("ARMORY_EURO_AKERON_x2", "AGM1_double"),
                new MountSpec("ARMORY_EURO_AKERON_x4", "AGM1_quad"),
                new MountSpec("ARMORY_EURO_AKERON_heavy", "AGM_heavy_single"),
                new MountSpec("ARMORY_EURO_AKERON_heavy_x2", "AGM_heavyx2")),

            new EuroSpec(
                "MISTRAL", "IRM-S12 Sirocco", "IRM-S12", "IRMS12",
                "Mach 2.7 helicopter and light-attack matrix imaging-IR air-to-air missile (MBDA Mistral 3 ATAM class). Features 0.05 s instant canard steering, 930 m/s sprint speed, tungsten proximity warhead, and matrix FPA flare-blanking IRCCM.",
                "IRMS1_double", 1.86f,
                1.00f, 1.00f, 1.00f, 1.00f, 930f, 22f, 8500f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false, heloCompatible: true,
                new MountSpec("ARMORY_EURO_MISTRAL_x2", "IRMS1_double"),
                new MountSpec("ARMORY_EURO_MISTRAL_wing", "AAM1_single"),
                new MountSpec("ARMORY_EURO_MISTRAL_wing_x2", "AAM1_double")),
        };

        // Eastern / PALA / Russian / Chinese / dedicated transport aircraft excluded from Armory Europe attachment.
        static readonly HashSet<string> AlwaysExcludedAircraft = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "J20", "J35", "J10C", "J15", "J36", "H6K", "H20", "Y20",
            "SU34", "SU35", "SU47", "SU57", "MIG31BM", "MIG35", "TU160", "TU95", "IL76",
            "KA52", "MI28", "MI26", "MI8",
            "Z9", "Z10", "Z11", "Z19", "Z20", "Z21",
            "MR35", "STU53", "FB62", "PALA36", "OA190", "CI109",
            "HC74", "HC77", "HC87", "MC36", "PB264", "C21", "KC46", "SA2",
            "UtilityHelo1", "QuadVTOL2", "Trainer1", "VTOLTrainer1",
            "MH47", "MH60X", "MV75", "AT99",
        };

        // Attack helicopters & light CAS aircraft that receive ONLY helicopter-compatible Euro weapons (Brimstone, Akeron, Mistral)
        static readonly HashSet<string> HeloLightAircraft = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AttackHelo1", "AH64E", "AH31Kukri", "QuadVTOL1", "SmallProp1", "COIN", "COINJ",
        };

        static bool IsAlwaysExcluded(string key)
        {
            if (AlwaysExcludedAircraft.Contains(key)) return true;
            string low = key.ToLowerInvariant();
            return low.Contains("mig") || low.Contains("pala") || low.Contains("cargo") || low.Contains("tanker");
        }

        static bool IsHeloOrLight(string key)
        {
            if (HeloLightAircraft.Contains(key)) return true;
            string low = key.ToLowerInvariant();
            return low.Contains("helo") || low.Contains("helicopter") || low.Contains("prop");
        }

        internal static int Install(ArmoryCatalog catalog)
        {
            var art = EastMeshArt.LoadEuro(Specs.Select(s => s.Key));
            var mountMap = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            var mountToSpec = new Dictionary<WeaponMount, EuroSpec>();
            var donorToEuro = new Dictionary<WeaponMount, List<WeaponMount>>();
            int loaded = 0;

            foreach (var spec in Specs)
            {
                try
                {
                    catalog.Group(() =>
                    {
                        BuildFamily(catalog, art[spec.Key], spec, mountMap, mountToSpec, donorToEuro);
                    });
                    loaded++;
                }
                catch (Exception ex)
                {
                    catalog.Log($"[Armory Europe] Reverted {spec.Key}: {ex}");
                }
            }

            int attachedAircraft = AttachToEuropeanAircraft(catalog, donorToEuro, mountToSpec, mountMap);
            catalog.Log($"[Armory Europe] Ready: {loaded}/{Specs.Length} families ({mountMap.Count} mounts) attached across {attachedAircraft} aircraft.");
            return loaded;
        }

        static void BuildFamily(
            ArmoryCatalog catalog,
            EastMeshArt artModel,
            EuroSpec spec,
            Dictionary<string, WeaponMount> mountMap,
            Dictionary<WeaponMount, EuroSpec> mountToSpec,
            Dictionary<WeaponMount, List<WeaponMount>> donorToEuro)
        {
            string unitKey = "ARMORY_EURO_" + spec.Key + "_UNIT";
            if (Encyclopedia.Lookup.ContainsKey(unitKey))
                throw new InvalidOperationException("Duplicate Euro unit key " + unitKey);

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
            identity.PrefabHash = catalog.ClaimHash("local.armory.euro/", unitKey);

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
                if (spec.Key == "SPEAR3" || spec.Key == "HAMMER" || spec.Key == "AKERON")
                {
                    req.lineOfSight = false;
                    info.overHorizon = true;
                }
                if (spec.Key == "BRIMSTONE" || spec.Key == "AKERON" || spec.Key == "SPEAR3")
                    req.maxSpeed = Mathf.Max(req.maxSpeed, 120f);
                info.targetRequirements = req;
            }

            var missile = flight.GetComponent<Missile>();
            missile.definition = def;
            missile.unitName = spec.Name;
            ArmoryCatalog.MissileInfoField.SetValue(missile, info);
            ArmoryCatalog.MissileTorque.SetValue(missile, (float)ArmoryCatalog.MissileTorque.GetValue(missile) * spec.TorqueMult);
            ArmoryCatalog.MissileMaxTurn.SetValue(missile, (float)ArmoryCatalog.MissileMaxTurn.GetValue(missile) * spec.TurnMult);
            if (spec.BlastOverride > 0f) ArmoryCatalog.MissileBlast.SetValue(missile, spec.BlastOverride);
            if (spec.PierceOverride > 0f) ArmoryCatalog.MissilePierce.SetValue(missile, spec.PierceOverride);
            if (spec.ThrustMult != 1f || spec.BurnMult != 1f || spec.TopSpeedOverride > 0f)
                ArmoryCatalog.ScaleMotors(missile, spec.ThrustMult, spec.BurnMult, spec.TopSpeedOverride);

            // Analog-specific seeker tuning
            var baseSeeker = flight.GetComponent<MissileSeeker>();
            if (baseSeeker && spec.StealthNoWarn)
                ArmoryCatalog.SeekerWarning.SetValue(baseSeeker, false);

            if (spec.FlareRejection > 0f)
            {
                var ir = flight.GetComponent<IRSeeker>();
                if (ir)
                {
                    ArmoryCatalog.IrFlareRej.SetValue(ir, Mathf.Max((float)ArmoryCatalog.IrFlareRej.GetValue(ir), spec.FlareRejection));
                    if (spec.Key == "MISTRAL")
                    {
                        // Low-drag high-Mach Mistral 3 ATAM aero & AAM1/AAM3 instant steering (prevents induced-drag stall in tight off-axis turns!)
                        ArmoryCatalog.SetField(missile, "PIDFactors", new PIDFactors(1f, 0f, 0.12f));
                        ArmoryCatalog.SetField(ir, "guidanceDelay", 0.05f);
                        ArmoryCatalog.SeekerProxyFuse.SetValue(ir, true);
                        ArmoryCatalog.MissileTorque.SetValue(missile, 3.4f);
                        ArmoryCatalog.MissileGLimit.SetValue(missile, 30f);
                        ArmoryCatalog.MissileMaxTurn.SetValue(missile, 40f);
                        ArmoryCatalog.MissileFinArea.SetValue(missile, 0.032f);
                        ArmoryCatalog.TuneMotor(missile, 0, thrust: 4800f, burnTime: 3.4f, fuelMass: 5.8f, topSpeed: 930f);
                    }
                    else if (spec.Key == "IRIST")
                    {
                        ArmoryCatalog.SetField(missile, "PIDFactors", new PIDFactors(1f, 0f, 0.12f));
                        ArmoryCatalog.SetField(ir, "guidanceDelay", 0.05f);
                        ArmoryCatalog.SeekerProxyFuse.SetValue(ir, true);
                    }
                }
                if (spec.Key != "MISTRAL")
                {
                    float gBoost = (spec.Key == "IRIST" || spec.Key == "MICA_IR") ? 1.22f : 1.16f;
                    ArmoryCatalog.MissileGLimit.SetValue(missile, (float)ArmoryCatalog.MissileGLimit.GetValue(missile) * gBoost);
                }
            }

            if (spec.HomeOnJam)
            {
                var arh = flight.GetComponent<ARHSeeker>();
                if (arh)
                {
                    ArmoryCatalog.ArhHomeOnJam.SetValue(arh, true);
                    float jt = (float)ArmoryCatalog.ArhJamTol.GetValue(arh);
                    ArmoryCatalog.ArhJamTol.SetValue(arh, Mathf.Max(jt, spec.Key == "METEOR" ? 0.96f : 0.92f));
                    // Wide datalink & active gimbal cones so high-altitude lofts never drop lock
                    ArmoryCatalog.ArhMaxDatalinkAng.SetValue(arh, 180f);
                    float curTrack = (float)ArmoryCatalog.ArhMaxTrackAng.GetValue(arh);
                    ArmoryCatalog.ArhMaxTrackAng.SetValue(arh, Mathf.Max(curTrack, 75f));
                    float curPersev = (float)ArmoryCatalog.ArhLockPersev.GetValue(arh);
                    ArmoryCatalog.ArhLockPersev.SetValue(arh, Mathf.Max(curPersev, spec.Key == "METEOR" ? 7.5f : 6.5f));
                    float wantTerm = spec.Key == "METEOR" ? 30000f : 22000f;
                    float wantRadar = spec.Key == "METEOR" ? 42000f : 30000f;
                    float curTerm = (float)ArmoryCatalog.ArhTermRange.GetValue(arh);
                    ArmoryCatalog.ArhTermRange.SetValue(arh, Mathf.Max(curTerm, wantTerm));
                    var rp = (RadarParams)ArmoryCatalog.ArhRadarParams.GetValue(arh);
                    if (rp.maxRange < wantRadar) { rp.maxRange = wantRadar; ArmoryCatalog.ArhRadarParams.SetValue(arh, rp); }
                    ArmoryCatalog.MissileGLimit.SetValue(missile, (float)ArmoryCatalog.MissileGLimit.GetValue(missile) * (spec.Key == "METEOR" ? 1.48f : (spec.Key == "MICA_RF" ? 1.25f : 1.20f)));
                }
            }

            if (spec.Key == "ALARM")
            {
                var arm = flight.GetComponent<ARMSeeker>();
                if (arm)
                {
                    ArmoryCatalog.ArmLoft.SetValue(arm, 0.62f);
                    ArmoryCatalog.ArmInertialDrift.SetValue(arm, 0.04f);
                }
            }
            else if (spec.Key == "SCALP")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm) { ArmoryCatalog.CruiseAlt.SetValue(cm, 18f); ArmoryCatalog.CruiseTermRange.SetValue(cm, 6200f); }
                ArmoryCatalog.MissileImpactFuseDelay.SetValue(missile, 0.035f);
            }
            else if (spec.Key == "TAURUS")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm) { ArmoryCatalog.CruiseAlt.SetValue(cm, 16f); ArmoryCatalog.CruiseTermRange.SetValue(cm, 6500f); }
                ArmoryCatalog.MissileImpactFuseDelay.SetValue(missile, 0.050f);
            }
            else if (spec.Key == "SPEAR_EW")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm) { ArmoryCatalog.CruiseAlt.SetValue(cm, 500f); ArmoryCatalog.CruiseTermRange.SetValue(cm, 8000f); }
                info.jammer = true;
            }
            else if (spec.Key == "ASMPA")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm) { ArmoryCatalog.CruiseAlt.SetValue(cm, 5500f); ArmoryCatalog.CruiseTermRange.SetValue(cm, 7500f); }
            }
            else if (spec.Key == "EXOCET")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm) { ArmoryCatalog.CruiseAlt.SetValue(cm, 7.5f); ArmoryCatalog.CruiseTermRange.SetValue(cm, 5500f); }
            }
            else if (spec.Key == "NSM")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm) { ArmoryCatalog.CruiseAlt.SetValue(cm, 8.0f); ArmoryCatalog.CruiseTermRange.SetValue(cm, 7500f); }
            }
            else if (spec.Key == "RBS15")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm) { ArmoryCatalog.CruiseAlt.SetValue(cm, 8.0f); ArmoryCatalog.CruiseTermRange.SetValue(cm, 7800f); }
            }
            else if (spec.Key == "BRIMSTONE")
            {
                ArmoryCatalog.MissileGLimit.SetValue(missile, 26f);
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    ArmoryCatalog.OptTerrain.SetValue(opt, false);
                    ArmoryCatalog.OptLoft.SetValue(opt, 0.05f);
                    ArmoryCatalog.OptSearchRad.SetValue(opt, 18000f);
                    ArmoryCatalog.OptMaxSpeed.SetValue(opt, 120f);
                    ArmoryCatalog.SetField(opt, "selfDestructAtSpeed", 50f);
                    var ta = ArmoryCatalog.OptTopAttack.GetValue(opt) as TopAttack;
                    if (ta != null) ta.Amount = 0f;
                    var jk = ArmoryCatalog.OptJink.GetValue(opt) as JinkEvasion;
                    if (jk != null) jk.amount = 0f;
                }
            }
            else if (spec.Key == "SPEAR3")
            {
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    ArmoryCatalog.OptTerrain.SetValue(opt, true);
                    ArmoryCatalog.OptSearchRad.SetValue(opt, 25000f);
                    ArmoryCatalog.OptMaxSpeed.SetValue(opt, 110f);
                }
            }
            else if (spec.Key == "HAMMER")
            {
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    ArmoryCatalog.OptTerrain.SetValue(opt, false);
                }
            }
            else if (spec.Key == "AKERON")
            {
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    ArmoryCatalog.OptTerrain.SetValue(opt, true);
                    ArmoryCatalog.OptLoft.SetValue(opt, 0.10f);
                    ArmoryCatalog.OptSearchRad.SetValue(opt, 20000f);
                    ArmoryCatalog.OptSearchAng.SetValue(opt, 65f);
                    ArmoryCatalog.OptMaxSpeed.SetValue(opt, 120f);
                    ArmoryCatalog.SetField(opt, "selfDestructAtSpeed", 50f);
                    var ta = ArmoryCatalog.OptTopAttack.GetValue(opt) as TopAttack;
                    if (ta != null) ta.Amount = 0f; // Custom MITL + top-attack profile handles dive directly
                    var jk = ArmoryCatalog.OptJink.GetValue(opt) as JinkEvasion;
                    if (jk != null) jk.amount = 0f;
                }
            }

            // Fit bespoke 3D model on flight prefab and apply clean true-proportion display length
            var flightDisplay = artModel.Fit(flight.transform, false);
            ApplyFlightLength(flightDisplay, spec.DisplayLength);
            def.unitPrefab = flight;
            catalog.RegisterDefinition(unitKey, def);

            // Build each carrier mount cleanly from its own native donor geometry
            int builtMounts = 0;
            foreach (var ms in spec.Mounts)
            {
                if (!Encyclopedia.WeaponLookup.TryGetValue(ms.DonorKey, out var src) || !src || !src.prefab)
                {
                    catalog.Log($"[Armory Europe] Skipping optional mount {ms.Key}: donor {ms.DonorKey} not found.");
                    continue;
                }
                if (Encyclopedia.WeaponLookup.ContainsKey(ms.Key))
                    throw new InvalidOperationException("Duplicate Euro mount key " + ms.Key);

                var mountPrefab = catalog.Template(src.prefab, ms.Key);
                var children = mountPrefab.GetComponentsInChildren<Weapon>(true);
                if (children.Length == 0 || children.Any(c => !(c is MountedMissile)))
                    throw new InvalidOperationException("Unexpected mount hierarchy " + ms.Key);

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

                mountMap[ms.Key] = row;
                mountToSpec[row] = spec;
                if (!donorToEuro.TryGetValue(src, out var list))
                    donorToEuro[src] = list = new List<WeaponMount>();
                list.Add(row);
                builtMounts++;
            }

            if (builtMounts == 0)
                throw new InvalidOperationException("No carrier mounts built for " + spec.Key);

            catalog.Log($"[Armory Europe] {spec.Key} -> {spec.Name} ({spec.ShortName}) mounts={builtMounts} id={identity.PrefabHash:X8}");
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
            display.localScale = new Vector3(
                targetLength / Mathf.Abs(parent.x),
                targetLength / Mathf.Abs(parent.y),
                targetLength / Mathf.Abs(parent.z));
            display.localPosition = pivot - Vector3.Scale(center, display.localScale);
        }

        static string FormatMountName(string baseName, int ammo, string suffix)
        {
            string count = ammo > 1 ? " x" + ammo : "";
            return string.IsNullOrEmpty(suffix) ? baseName + count : baseName + count + " " + suffix;
        }

        static int AttachToEuropeanAircraft(
            ArmoryCatalog catalog,
            Dictionary<WeaponMount, List<WeaponMount>> donorToEuro,
            Dictionary<WeaponMount, EuroSpec> mountToSpec,
            Dictionary<string, WeaponMount> mountMap)
        {
            int count = 0;
            foreach (var def in catalog.Book.aircraft)
            {
                if (!def || !def.unitPrefab || string.IsNullOrEmpty(def.jsonKey)) continue;
                if (IsAlwaysExcluded(def.jsonKey)) continue;

                bool heloOnly = IsHeloOrLight(def.jsonKey);
                var wm = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                var sets = wm?.hardpointSets;
                if (sets == null || sets.Length == 0) continue;

                int addedOnAc = 0;
                try
                {
                    catalog.Group(() =>
                    {
                        foreach (var set in sets)
                        {
                            var opts = set?.weaponOptions;
                            if (opts == null || opts.Count == 0) continue;
                            var snapshot = opts.ToArray();
                            // Deduplicate within each hardpoint set by (EuroSpec, ammo, isInternal)
                            // so stations accepting both AAM2 and AAM4 (or AShM1 and AShM2) never show duplicate menu rows.
                            var seenInSet = new HashSet<string>(StringComparer.Ordinal);
                            foreach (var existing in snapshot)
                            {
                                if (!existing || !donorToEuro.TryGetValue(existing, out var euroOpts)) continue;
                                foreach (var e in euroOpts)
                                {
                                    if (opts.Contains(e)) continue;
                                    if (!mountToSpec.TryGetValue(e, out var spec)) continue;
                                    if (heloOnly && !spec.HeloCompatible) continue;
                                    bool isBay = e.jsonKey.EndsWith("_internal", StringComparison.Ordinal);
                                    string sig = spec.Key + "|" + e.ammo + "|" + (isBay ? "B" : "E");
                                    if (!seenInSet.Add(sig)) continue;
                                    opts.Add(e);
                                    addedOnAc++;
                                    var capturedOpts = opts;
                                    var capturedE = e;
                                    catalog.RevertWith(() => capturedOpts.Remove(capturedE));
                                }
                            }
                        }

                        // Append optional Armory Europe showcase presets cleanly onto stock combat platforms
                        if (def.jsonKey == "Multirole1")
                            AppendPresets(catalog, def, sets, mountMap, MultiroleEuroPresets);
                        else if (def.jsonKey == "Fighter1")
                            AppendPresets(catalog, def, sets, mountMap, FighterEuroPresets);
                        else if (def.jsonKey == "SmallFighter1")
                            AppendPresets(catalog, def, sets, mountMap, StealthEuroPresets);
                        else if (def.jsonKey == "AttackHelo1")
                            AppendPresets(catalog, def, sets, mountMap, HeloEuroPresets);
                    });

                    if (addedOnAc > 0)
                    {
                        count++;
                        catalog.Log($"[Armory Europe] Attached {addedOnAc} options to {def.jsonKey} ({def.unitName}).");
                    }
                }
                catch (Exception ex)
                {
                    catalog.Log($"[Armory Europe] Failed attaching to {def.jsonKey}: {ex}");
                }
            }
            return count;
        }

        sealed class PresetRecipe
        {
            internal readonly string Name;
            internal readonly float Fuel;
            internal readonly string[][] SlotPreferences;
            internal PresetRecipe(string name, float fuel, params string[][] slotPrefs)
            {
                Name = name;
                Fuel = fuel;
                SlotPreferences = slotPrefs;
            }
        }

        static readonly PresetRecipe[] MultiroleEuroPresets =
        {
            new PresetRecipe("Eurofighter Air Superiority", 0.72f,
                new[] { "ARMORY_EURO_METEOR_bay2_internal", "ARMORY_EURO_METEOR_heavy_bay2_internal", "ARMORY_EURO_IRIST_bay_internal" },
                new[] { "ARMORY_EURO_METEOR_heavy_x2", "ARMORY_EURO_METEOR_x2", "ARMORY_EURO_METEOR_heavy", "ARMORY_EURO_METEOR" },
                new[] { "ARMORY_EURO_METEOR_x2", "ARMORY_EURO_MICA_RF_x3", "ARMORY_EURO_MICA_RF_x2" },
                new[] { "ARMORY_EURO_IRIST_x2", "ARMORY_EURO_ASRAAM_x2", "ARMORY_EURO_IRIST" }),
            new PresetRecipe("Rafale Omnirole Strike", 0.76f,
                new[] { "ARMORY_EURO_MICA_RF_bay2_internal", "ARMORY_EURO_METEOR_bay2_internal" },
                new[] { "ARMORY_EURO_SCALP", "ARMORY_EURO_ASMPA", "ARMORY_EURO_HAMMER_x2" },
                new[] { "ARMORY_EURO_HAMMER_x2", "ARMORY_EURO_HAMMER", "ARMORY_EURO_MICA_IR_x2" },
                new[] { "ARMORY_EURO_MICA_IR_x2", "ARMORY_EURO_MICA_RF_x2", "ARMORY_EURO_IRIST_x2" }),
            new PresetRecipe("Euro SEAD & Maritime", 0.76f,
                new[] { "ARMORY_EURO_METEOR_bay2_internal", "ARMORY_EURO_MICA_RF_bay2_internal" },
                new[] { "ARMORY_EURO_EXOCET", "ARMORY_EURO_NSM_heavy", "ARMORY_EURO_RBS15" },
                new[] { "ARMORY_EURO_ALARM_x2", "ARMORY_EURO_SPEAR_EW_x2", "ARMORY_EURO_ALARM" },
                new[] { "ARMORY_EURO_IRIST_x2", "ARMORY_EURO_ASRAAM_x2", "ARMORY_EURO_IRIST" }),
        };

        static readonly PresetRecipe[] FighterEuroPresets =
        {
            new PresetRecipe("Gripen E BVR & Maritime", 0.74f,
                new[] { "ARMORY_EURO_RBS15", "ARMORY_EURO_NSM_heavy", "ARMORY_EURO_METEOR_x2" },
                new[] { "ARMORY_EURO_METEOR_x2", "ARMORY_EURO_METEOR", "ARMORY_EURO_MICA_RF_x2" },
                new[] { "ARMORY_EURO_IRIST_x2", "ARMORY_EURO_IRIST", "ARMORY_EURO_ASRAAM" }),
            new PresetRecipe("Tornado Deep Strike", 0.78f,
                new[] { "ARMORY_EURO_TAURUS", "ARMORY_EURO_SCALP", "ARMORY_EURO_ALARM_x2" },
                new[] { "ARMORY_EURO_ALARM_x2", "ARMORY_EURO_BRIMSTONE_x3", "ARMORY_EURO_ALARM" },
                new[] { "ARMORY_EURO_ASRAAM_x2", "ARMORY_EURO_ASRAAM", "ARMORY_EURO_IRIST" }),
        };

        static readonly PresetRecipe[] StealthEuroPresets =
        {
            new PresetRecipe("Euro Stealth Strike (Bardiche + Fjord)", 0.74f,
                new[] { "ARMORY_EURO_SPEAR3_bay4_internal", "ARMORY_EURO_NSM_bay_internal", "ARMORY_EURO_METEOR_bay2_internal" },
                new[] { "ARMORY_EURO_METEOR_bay2_internal", "ARMORY_EURO_ASRAAM_bay_internal", "ARMORY_EURO_IRIST_bay_internal" },
                new[] { "ARMORY_EURO_SPEAR3_x4", "ARMORY_EURO_NSM", "ARMORY_EURO_ASRAAM" }),
        };

        static readonly PresetRecipe[] HeloEuroPresets =
        {
            new PresetRecipe("Euro Tiger Anti-Armor (MITL)", 0.75f,
                new[] { "ARMORY_EURO_AKERON_x4", "ARMORY_EURO_AKERON_x2", "ARMORY_EURO_AKERON_heavy_x2", "ARMORY_EURO_BRIMSTONE_x4" },
                new[] { "ARMORY_EURO_BRIMSTONE_x4", "ARMORY_EURO_BRIMSTONE_x2", "ARMORY_EURO_AKERON_x2" },
                new[] { "ARMORY_EURO_MISTRAL_x2", "ARMORY_EURO_MISTRAL_wing_x2", "ARMORY_EURO_MISTRAL_wing" }),
        };

        static void AppendPresets(
            ArmoryCatalog catalog,
            AircraftDefinition def,
            HardpointSet[] sets,
            Dictionary<string, WeaponMount> mountMap,
            PresetRecipe[] recipes)
        {
            var parameters = def.aircraftParameters;
            if (parameters == null) return;
            var originals = parameters.StandardLoadouts ?? Array.Empty<StandardLoadout>();
            var existingNames = new HashSet<string>(originals.Where(x => x != null).Select(x => x.Name), StringComparer.Ordinal);
            var added = new List<StandardLoadout>();

            bool set0IsGun = sets.Length > 0 && sets[0]?.weaponOptions != null &&
                             sets[0].weaponOptions.Any(w => w != null && w.info != null && !w.info.missile && !w.info.bomb);
            WeaponMount defaultGun = set0IsGun ? sets[0].weaponOptions.FirstOrDefault(w => w != null) : null;

            foreach (var r in recipes)
            {
                if (existingNames.Contains(r.Name)) continue;
                var weapons = new List<WeaponMount>(sets.Length);
                int euroSlotsFilled = 0;
                int prefIdx = 0;

                for (int i = 0; i < sets.Length; i++)
                {
                    if (i == 0 && set0IsGun)
                    {
                        weapons.Add(defaultGun);
                        continue;
                    }
                    var opts = sets[i]?.weaponOptions;
                    WeaponMount picked = null;
                    if (opts != null && prefIdx < r.SlotPreferences.Length)
                    {
                        foreach (var candKey in r.SlotPreferences[prefIdx])
                        {
                            if (mountMap.TryGetValue(candKey, out var m) && opts.Contains(m))
                            {
                                picked = m;
                                euroSlotsFilled++;
                                break;
                            }
                        }
                    }
                    if (picked == null && opts != null)
                    {
                        foreach (var grp in r.SlotPreferences)
                        {
                            foreach (var candKey in grp)
                            {
                                if (mountMap.TryGetValue(candKey, out var m) && opts.Contains(m))
                                {
                                    picked = m;
                                    euroSlotsFilled++;
                                    break;
                                }
                            }
                            if (picked != null) break;
                        }
                    }
                    weapons.Add(picked);
                    prefIdx++;
                }

                if (euroSlotsFilled > 0)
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
                catalog.RevertWith(() => parameters.StandardLoadouts = originals);
                parameters.StandardLoadouts = originals.Concat(added).ToArray();
                catalog.Log($"[Armory Europe] Added {added.Count} presets to {def.jsonKey}.");
            }
        }
    }
}
