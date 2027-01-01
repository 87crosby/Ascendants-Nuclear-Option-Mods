using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;

namespace ArmoryRuntime
{
    // Unified Armory East Gap Expansion (Armory 2.6.0):
    // 21 bespoke Chinese PLAAF / PLANAF / PLAGF Helicopter & September 2025 Parade weapons:
    //   - Hypersonic, Aeroballistic & Heavy Anti-Ship (8): JL-1 (250kt nuclear ALBM), YJ-21/21E ASBM,
    //     YJ-17 Waverider HGV, YJ-19 Scramjet, YJ-20 Biconical, YJ-15 Carrier Ramjet, YJ-12 Quad-Ramjet, CM-400AKG
    //   - Chinese Attack Helicopter Arsenal (6): AKD-10 (BA-7), AKD-9, Blue Arrow 21 (18 km dual-mode),
    //     CM-502KG (30 km MITL), TY-90 (purpose-built helo AAM), YJ-9 (light naval helo AShM)
    //   - Strategic Cruise, Nuclear, Penetrator, Next-Gen BVR & EW/Loiter (7): CJ-20, CJ-20N (200kt stealth nuke),
    //     KD-63 (heavy MITL), GB-1000 Cloud-Arrow, PL-16 (6-pack bay BVR), ALM-D80 Mirage EW Decoy, CH-901 Loiter Drone
    internal static class ArmoryEastGap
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
            internal readonly bool BomberOnly;
            internal readonly MountSpec[] Mounts;

            internal GapSpec(
                string key, string name, string shortName, string code, string description,
                string flightDonor, float displayLength,
                float torqueMult, float turnMult, float thrustMult, float burnMult,
                float topSpeedOverride, float flareRejection, float rangeMax, float armorTier,
                float blastOverride, float pierceOverride,
                bool stealthNoWarn, bool homeOnJam, bool nuclearFlag,
                bool heloCompatible, bool bomberOnly,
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
                BomberOnly = bomberOnly;
                Mounts = mounts;
            }
        }

        internal static readonly GapSpec[] Specs =
        {
            // ---- Group E1: Chinese Hypersonic, Aeroballistic & Heavy Anti-Ship Strike (8) ----
            new GapSpec(
                "JL1", "ALBM-1 Monsoon (250kt)", "ALBM-1", "ALBM1",
                "Strategic nuclear air-launched ballistic missile (JingLei-1 / CH-AS-X-13 class, H-6N nuclear triad). Boosts into a 35-55 km Mach 7+ ballistic arc with 10 reactive SAM-jammer bursts and a 380 m 250 kt nuclear airburst.",
                "BallisticMissile1_single", 7.20f,
                1.08f, 1.08f, 1.24f, 1.16f, 2450f, -1f, 220000f, 10.0f, 250000000f, -1f,
                false, false, true, heloCompatible: false, bomberOnly: true,
                new MountSpec("ARMORY_EAST_JL1", "BallisticMissile1_single"),
                new MountSpec("ARMORY_EAST_JL1_bay2_internal", "BallisticMissile1_internalx2", "(bay)")),

            new GapSpec(
                "YJ21", "AShM-321 Shearwater", "AShM-321", "ASHM321",
                "Air-launched hypersonic anti-ship and strike ballistic missile (YJ-21 / KD-21 / YJ-21E class). Climbs into a 24-38 km Mach 7+ quasi-ballistic arc, tracks moving warships via datalink, weaves past Aegis, and slams vertically onto carrier decks.",
                "BallisticMissile1_single", 5.80f,
                1.10f, 1.10f, 1.22f, 1.14f, 2350f, -1f, 190000f, 10.0f, 1250f, 8800f,
                false, false, false, heloCompatible: false, bomberOnly: false,
                new MountSpec("ARMORY_EAST_YJ21", "BallisticMissile1_single"),
                new MountSpec("ARMORY_EAST_YJ21_bay2_internal", "BallisticMissile1_internalx2", "(bay)")),

            new GapSpec(
                "YJ17", "AGV-17 Waverider", "AGV-17", "AGV17",
                "Waverider hypersonic glide anti-ship missile (YJ-17 class, DF-17 lineage). Boosts to 18-24 km for a wide-weaving lifting-body skip-glide with 8 reactive ECM bursts and moving-warship terminal tracking.",
                "BallisticMissile1_single", 5.40f,
                1.12f, 1.12f, 1.20f, 1.12f, 2280f, -1f, 180000f, 10.0f, 1050f, 7600f,
                false, false, false, heloCompatible: false, bomberOnly: false,
                new MountSpec("ARMORY_EAST_YJ17", "BallisticMissile1_single"),
                new MountSpec("ARMORY_EAST_YJ17_bay2_internal", "BallisticMissile1_internalx2", "(bay)")),

            new GapSpec(
                "YJ19", "AHM-19 Scramjet", "AHM-19", "AHM19",
                "Air-breathing hypersonic scramjet anti-ship and strike cruise missile (YJ-19 class). Climbs to an 11 km Mach 5.5 (1,820 m/s) sustained scramjet cruise corridor, tracks moving fleets, and jinks violently inside 18 km.",
                "AShM3_single", 5.10f,
                1.42f, 1.42f, 1.44f, 1.40f, 1820f, -1f, 160000f, 10.0f, 920f, 6800f,
                false, false, false, heloCompatible: false, bomberOnly: false,
                new MountSpec("ARMORY_EAST_YJ19", "AShM3_single"),
                new MountSpec("ARMORY_EAST_YJ19_bay4_internal", "AShM3_internalx4_stack", "(bay)")),

            new GapSpec(
                "YJ20", "AGV-20 Biconical", "AGV-20", "AGV20",
                "Biconical maneuvering hypersonic penetrator (YJ-20 class). High-loft 32 km aeroballistic arc transitioning into a biconical Mach 7 pull-up/pull-down terminal weave and catastrophic vertical penetration strike.",
                "BallisticMissile1_single", 5.20f,
                1.10f, 1.10f, 1.24f, 1.14f, 2380f, -1f, 185000f, 10.0f, 1150f, 9200f,
                false, false, false, heloCompatible: false, bomberOnly: false,
                new MountSpec("ARMORY_EAST_YJ20", "BallisticMissile1_single"),
                new MountSpec("ARMORY_EAST_YJ20_bay2_internal", "BallisticMissile1_internalx2", "(bay)")),

            new GapSpec(
                "YJ15", "AShM-215 Carrier-Ram", "AShM-215C", "ASHM215C",
                "Compact carrier-borne supersonic ramjet anti-ship missile (YJ-15 class for J-15 / J-35). Hi-lo Mach 2.8 ramjet cruise at 3.4 km dropping to an 18 m supersonic wave-skimming weave with 5 km autonomous warship re-acquisition.",
                "AShM1_single", 4.45f,
                1.26f, 1.24f, 1.55f, 1.25f, 940f, -1f, 130000f, 9.2f, 680f, 4400f,
                false, false, false, heloCompatible: false, bomberOnly: false,
                new MountSpec("ARMORY_EAST_YJ15", "AShM1_single"),
                new MountSpec("ARMORY_EAST_YJ15_x2", "AShM1x2"),
                new MountSpec("ARMORY_EAST_YJ15_light", "AShM2_single"),
                new MountSpec("ARMORY_EAST_YJ15_bay4_internal", "AShM1_internalx4_stack", "(bay)")),

            new GapSpec(
                "YJ12", "AShM-312 Frigatebird", "AShM-312", "ASHM312",
                "Heavy quad-intake Mach 3.5 supersonic ramjet carrier-killer (YJ-12 class for H-6K / J-15). Cruises at 5.2 km and 1,160 m/s before plunging into a blistering 14 m supersonic corkscrew sea-skim with 6 km autonomous ship search.",
                "AShM1_single", 6.10f,
                1.26f, 1.24f, 1.72f, 1.28f, 1160f, -1f, 155000f, 9.8f, 1180f, 6200f,
                false, false, false, heloCompatible: false, bomberOnly: false,
                new MountSpec("ARMORY_EAST_YJ12", "AShM1_single"),
                new MountSpec("ARMORY_EAST_YJ12_x2", "AShM1x2"),
                new MountSpec("ARMORY_EAST_YJ12_bay4_internal", "AShM1_internalx4_stack", "(bay)")),

            new GapSpec(
                "CM400AKG", "AGM-410 Stormcrow", "AGM-410", "AGM410",
                "Mach 4+ tactical air-launched anti-ship and SEAD aeroballistic missile (CM-400AKG class for J-10C / J-15). Climbs steeply to 13.5 km at 1,380 m/s before plunging past 65 degrees with high-speed terminal jink.",
                "AShM3_single", 4.80f,
                1.42f, 1.42f, 1.36f, 1.30f, 1380f, -1f, 110000f, 9.6f, 620f, 5400f,
                false, false, false, heloCompatible: false, bomberOnly: false,
                new MountSpec("ARMORY_EAST_CM400AKG", "AShM3_single"),
                new MountSpec("ARMORY_EAST_CM400AKG_light", "AShM1_single")),

            // ---- Group E2: Chinese Attack Helicopter Arsenal (6) ----
            new GapSpec(
                "AKD10", "AGM-110 Magpie", "AGM-110", "AGM110",
                "Standard Chinese laser-guided helicopter anti-tank missile (AKD-10 / BA-7 class for Z-10 / Z-21). Supersonic Mach 1.3 mild loft delivers tandem-HEAT armor penetration out to 9 km.",
                "Rocket2_4Pod", 1.72f,
                1.00f, 1.00f, 1.00f, 1.00f, 440f, -1f, 9000f, 8.6f, 18f, 3300f,
                false, false, false, heloCompatible: true, bomberOnly: false,
                new MountSpec("ARMORY_EAST_AKD10_x4", "AGM1_quad"),
                new MountSpec("ARMORY_EAST_AKD10_x2", "AGM1_double"),
                new MountSpec("ARMORY_EAST_AKD10", "AGM1_single")),

            new GapSpec(
                "AKD9", "AGM-107 Dunlin", "AGM-107", "AGM107",
                "Lightweight scout-helicopter laser-guided anti-armor missile (AKD-9 / BA-9 class for Z-19 / Z-9). Rapid off-rail acceleration and flat sprint profile for pop-up ambush attacks out to 7 km.",
                "Rocket2_4Pod", 1.45f,
                1.00f, 1.00f, 1.00f, 1.00f, 410f, -1f, 7500f, 8.2f, 14f, 2800f,
                false, false, false, heloCompatible: true, bomberOnly: false,
                new MountSpec("ARMORY_EAST_AKD9_x4", "AGM1_quad"),
                new MountSpec("ARMORY_EAST_AKD9_x2", "AGM1_double"),
                new MountSpec("ARMORY_EAST_AKD9", "AGM1_single")),

            new GapSpec(
                "BA21", "AGM-121 Jackdaw", "AGM-121", "AGM121",
                "Extended-range dual-mode mmW radar and SAL helicopter anti-armor missile (Blue Arrow 21 / BA-21 class for Z-10ME / Z-21). Reaches 18 km fire-and-forget with 2 km autonomous salvo re-acquisition and steep roof plunge.",
                "AGM1_single", 1.92f,
                1.35f, 1.35f, 1.24f, 1.50f, 490f, -1f, 18000f, 9.2f, 28f, 3900f,
                false, false, false, heloCompatible: true, bomberOnly: false,
                new MountSpec("ARMORY_EAST_BA21_x4", "AGM1_quad"),
                new MountSpec("ARMORY_EAST_BA21_x2", "AGM1_double"),
                new MountSpec("ARMORY_EAST_BA21", "AGM1_single")),

            new GapSpec(
                "CM502KG", "AGM-502 Skylark", "AGM-502", "AGM502",
                "Long-range Man-in-the-Loop (MITL) electro-optical helicopter standoff missile (CM-502KG / CM-501GA class). Cruises 30 km over ridgelines with full HUD [Shift+T], Tactical Map [RMB], and Live EO Nose Camera [\\] control.",
                "AGM_heavy_single", 2.05f,
                1.14f, 1.12f, 1.05f, 3.40f, 245f, -1f, 30000f, 9.0f, 125f, 3300f,
                false, false, false, heloCompatible: true, bomberOnly: false,
                new MountSpec("ARMORY_EAST_CM502KG_x4", "AGM1_quad"),
                new MountSpec("ARMORY_EAST_CM502KG_x2", "AGM1_double"),
                new MountSpec("ARMORY_EAST_CM502KG", "AGM_heavy_single")),

            new GapSpec(
                "TY90", "IRM-S14 Fantail", "IRM-S14", "IRMS14",
                "Purpose-built helicopter air-to-air missile (TY-90 Tian Yan-90 class for Z-10 / Z-19 / Z-21). Features 0.05 s canard steering, Mach 2.5 sprint, dual-band IRCCM with sun/dazzle rejection, and an 18 m continuous-rod proximity fuze.",
                "IRMS1_double", 1.86f,
                1.00f, 1.00f, 1.00f, 1.00f, 850f, 22f, 9000f, -1f, -1f, -1f,
                false, false, false, heloCompatible: true, bomberOnly: false,
                new MountSpec("ARMORY_EAST_TY90_x2", "IRMS1_double"),
                new MountSpec("ARMORY_EAST_TY90_wing", "AAM1_single")),

            new GapSpec(
                "YJ9", "AShM-92 Avocet", "AShM-92", "ASHM92",
                "Compact naval helicopter sea-skimming anti-ship missile (YJ-9 class for Z-9D / Z-20F / Z-10). Drops to 6 m wave-top skimming at 290 m/s out to 25 km with 3.5 km autonomous patrol-craft and warship re-acquisition.",
                "AGM_heavy_single", 2.55f,
                1.12f, 1.10f, 1.10f, 3.20f, 290f, -1f, 25000f, 8.6f, 210f, 2900f,
                false, false, false, heloCompatible: true, bomberOnly: false,
                new MountSpec("ARMORY_EAST_YJ9_x2", "AGM1_double"),
                new MountSpec("ARMORY_EAST_YJ9", "AGM_heavy_single")),

            // ---- Group E3: Strategic Cruise, Nuclear, Penetrator, Next-Gen BVR & EW/Loiter (7) ----
            new GapSpec(
                "CJ20", "ALM-C200 Greylag", "ALM-C200", "ALMC200",
                "Long-range strategic land-attack cruise missile (CJ-20 / KD-20 class for H-6K / H-20). Skims terrain at 20 m AGL across 175 km with 4-point ridge clearance, terminal weave, and a 190 m penetrator pop-up strike.",
                "CruiseMissile1_internal", 6.20f,
                1.08f, 1.06f, 1.08f, 1.28f, 285f, -1f, 175000f, 9.4f, 920f, 4800f,
                false, false, false, heloCompatible: false, bomberOnly: true,
                new MountSpec("ARMORY_EAST_CJ20", "AShM1_single"),
                new MountSpec("ARMORY_EAST_CJ20_bay2_internal", "CruiseMissile1_internalx2", "(bay)"),
                new MountSpec("ARMORY_EAST_CJ20_bay4_internal", "CruiseMissile1_internalx4", "(bay)")),

            new GapSpec(
                "CJ20N", "ALND-20 Greylag-N (200kt)", "ALND-20", "ALND20",
                "Low-observable strategic nuclear cruise missile (CJ-20N / H-20 stealth nuclear ALCM class). Cruises 190 km at 22 m AGL with suppressed warning signature, 8 reactive SAM-jammer bursts, and an optimal 340 m 200 kt nuclear airburst.",
                "CruiseMissile20kt_internalx2", 6.10f,
                1.08f, 1.06f, 1.08f, 1.30f, 290f, -1f, 190000f, -1f, 200000000f, -1f,
                true, false, true, heloCompatible: false, bomberOnly: true,
                new MountSpec("ARMORY_EAST_CJ20N", "AShM1_single"),
                new MountSpec("ARMORY_EAST_CJ20N_bay2_internal", "CruiseMissile20kt_internalx2", "(bay)")),

            new GapSpec(
                "KD63", "ALM-C630 Hawk-Eye", "ALM-C630", "ALMC630",
                "Heavy bomber Man-in-the-Loop (MITL) electro-optical standoff missile (KD-63 / YJ-63 class for H-6K). Cruises 130 km with ridge clearance and live EO Nose Camera [\\] / Map [RMB] steering for heavy bridge, bunker, and ship strikes.",
                "AGM_heavy_single", 6.40f,
                1.08f, 1.06f, 1.14f, 4.20f, 270f, -1f, 130000f, 9.5f, 880f, 5200f,
                false, false, false, heloCompatible: false, bomberOnly: true,
                new MountSpec("ARMORY_EAST_KD63", "AShM1_single"),
                new MountSpec("ARMORY_EAST_KD63_bay2_internal", "CruiseMissile1_internalx2", "(bay)")),

            new GapSpec(
                "GB1000", "GPO-1000GK Boulder", "GPO-1000GK", "GPO1000GK",
                "Heavy 1,000 kg precision glide bunker-buster (GB-1000 / LS-6-1000 Cloud Arrow class). High-L/D wing kit extends 48 km glides before verticalizing past 80 degrees to crush hardened hangars and bunkers.",
                "bomb_250_glide_single", 4.15f,
                1.10f, 1.08f, 1.00f, 1.00f, -1f, -1f, 48000f, 10.0f, 1400f, 6800f,
                false, false, false, heloCompatible: false, bomberOnly: false,
                new MountSpec("ARMORY_EAST_GB1000", "bomb_500_glide_single"),
                new MountSpec("ARMORY_EAST_GB1000_pen", "bomb_penetrator1_mount"),
                new MountSpec("ARMORY_EAST_GB1000_bay4_internal", "bomb_penetrator1_internalx4", "(bay)")),

            new GapSpec(
                "PL16", "AAM-38 Razor", "AAM-38R", "AAM38",
                "Next-generation folded-fin high-density stealth-bay dual-mode BVR missile (PL-16 class for J-20 / J-35 / J-36 6-pack carriage). Second-pulse Mach 5+ kick inside 22 km, GaN AESA burn-through, passive Home-on-Jam, DRFM/chaff rejection, 2-way datalink, and terminal IIR backup.",
                "AAM4_single", 3.55f,
                1.25f, 1.28f, 1.32f, 1.24f, 1660f, -1f, 115000f, -1f, -1f, -1f,
                false, true, false, heloCompatible: false, bomberOnly: false,
                new MountSpec("ARMORY_EAST_PL16_bay3_internal", "AAM4_triple_internal", "(bay)"),
                new MountSpec("ARMORY_EAST_PL16_bay2_internal", "AAM2_double_internal", "(bay)"),
                new MountSpec("ARMORY_EAST_PL16_x2", "AAM2_double"),
                new MountSpec("ARMORY_EAST_PL16", "AAM2_single")),

            new GapSpec(
                "EAST_EW", "ALM-D80 Mirage", "ALM-D80", "MIRAGE",
                "Chinese stand-in DRFM electronic-warfare decoy and jammer missile (MALD-J / SPEAR-EW class). Projects 15 km wide-area radar jamming pulses and holds a 75 s racetrack orbit over hostile SAM nets to blind enemy IADS.",
                "AShM2_single", 3.40f,
                1.14f, 1.12f, 0.96f, 1.50f, 245f, -1f, 115000f, 1f, 8f, 50f,
                false, false, false, heloCompatible: false, bomberOnly: false,
                new MountSpec("ARMORY_EAST_EAST_EW", "AShM2_single"),
                new MountSpec("ARMORY_EAST_EAST_EW_x2", "AShM2_double"),
                new MountSpec("ARMORY_EAST_EAST_EW_bay_internal", "AShM2_internal_single", "(bay)"),
                new MountSpec("ARMORY_EAST_EAST_EW_bay8_internal", "AShM2_internalx8", "(bay)")),

            new GapSpec(
                "CH901", "AUM-901 Swarm-Bee", "AUM-901", "AUM901",
                "Air-launched anti-radiation and anti-armor loitering munition (CH-901 / ASN-301 class). Cruises 40 km, orbits 50 s prioritizing emitting radars within 6 km or armor within 5 km, and supports full MITL live EO camera [\\] control.",
                "AGM_heavy_single", 1.80f,
                1.14f, 1.12f, 1.00f, 3.60f, 190f, -1f, 40000f, 8.4f, 105f, 2300f,
                false, false, false, heloCompatible: true, bomberOnly: false,
                new MountSpec("ARMORY_EAST_CH901_x2", "AGM1_double"),
                new MountSpec("ARMORY_EAST_CH901_x4", "AGM1_quad"),
                new MountSpec("ARMORY_EAST_CH901", "AGM_heavy_single")),
        };

        static Dictionary<string, WeaponMount> builtMountMap;

        internal static int Install(ArmoryCatalog catalog)
        {
            var art = EastMeshArt.LoadEastGap(Specs.Select(s => s.Key));
            builtMountMap = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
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
                    catalog.Log($"[Armory EastGap] Reverted {spec.Key}: {ex}");
                }
            }

            catalog.Log($"[Armory EastGap] Registered {loaded}/{Specs.Length} Chinese gap families ({builtMountMap.Count} mounts).");
            return loaded;
        }

        static void BuildFamily(ArmoryCatalog catalog, EastMeshArt artModel, GapSpec spec)
        {
            string unitKey = "ARMORY_EAST_" + spec.Key + "_UNIT";
            if (Encyclopedia.Lookup.ContainsKey(unitKey))
                throw new InvalidOperationException("Duplicate EastGap unit key " + unitKey);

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
            identity.PrefabHash = catalog.ClaimHash("local.armory.eastgap/", unitKey);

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
                    throw new InvalidOperationException("Duplicate EastGap mount key " + ms.Key);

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
                builtMounts++;
            }

            if (builtMounts == 0)
                throw new InvalidOperationException("No carrier mounts built for " + spec.Key);
        }

        static void ConfigureSeekerAndAero(GapSpec spec, GameObject flight, Missile missile, WeaponInfo info, MissileSeeker seeker)
        {
            if (spec.Key == "JL1")
            {
                // Copy genuine nuclear fireball/shockwave warhead effects from CruiseMissile20kt_internalx2 onto JL-1
                var nukeMount = ArmoryCatalog.Find("CruiseMissile20kt_internalx2");
                var nukeMissile = nukeMount?.info?.weaponPrefab?.GetComponent<Missile>();
                var fWarhead = HarmonyLib.AccessTools.Field(typeof(Missile), "warhead");
                if (nukeMissile != null && fWarhead != null)
                {
                    var srcWh = fWarhead.GetValue(nukeMissile);
                    var dstWh = fWarhead.GetValue(missile);
                    if (srcWh != null && dstWh != null)
                    {
                        foreach (var fn in new[] { "airEffect", "armorEffect", "terrainEffect", "waterSurfaceEffect", "underwaterEffect", "fizzleEffect" })
                        {
                            var ef = HarmonyLib.AccessTools.Field(srcWh.GetType(), fn);
                            if (ef != null) ef.SetValue(dstWh, ef.GetValue(srcWh));
                        }
                    }
                }
            }
            if (spec.Key == "TY90")
            {
                // Low-drag proven helo-AAM aero for TY-90 Sky Swallow (Mach 2.5, 18 m continuous-rod proxy)
                ArmoryCatalog.MissileMass.SetValue(missile, 16f);
                ArmoryCatalog.MissileTorque.SetValue(missile, 3.6f);
                ArmoryCatalog.MissileGLimit.SetValue(missile, 30f);
                ArmoryCatalog.MissileMaxTurn.SetValue(missile, 42f);
                ArmoryCatalog.MissileFinArea.SetValue(missile, 0.032f);
                ArmoryCatalog.SetField(missile, "PIDFactors", new PIDFactors(1f, 0f, 0.12f));
                ArmoryCatalog.TuneMotor(missile, 0, thrust: 5400f, burnTime: 3.4f, fuelMass: 6.0f, topSpeed: 850f);
                var ir = flight.GetComponent<IRSeeker>();
                if (ir)
                {
                    ArmoryCatalog.IrFlareRej.SetValue(ir, 22f);
                    ArmoryCatalog.SetField(ir, "guidanceDelay", 0.05f);
                    ArmoryCatalog.SetField(ir, "topSpeed", 850f);
                }
                if (seeker) ArmoryCatalog.SeekerProxyFuse.SetValue(seeker, true);
            }
            else if (spec.Key == "AKD10" || spec.Key == "AKD9")
            {
                info.laserGuided = true;
                info.missile = true;
                var laser = flight.GetComponent<LaserSeeker>();
                if (laser)
                {
                    ArmoryCatalog.LaserMaxAngle.SetValue(laser, 72f);
                    ArmoryCatalog.LaserError.SetValue(laser, 0.002f);
                    ArmoryCatalog.LaserDelay.SetValue(laser, 0.12f);
                    ArmoryCatalog.LaserMaxSpeed.SetValue(laser, 115f);
                    ArmoryCatalog.SetField(laser, "selfDestructAtSpeed", 55f);
                }
                bool light = spec.Key == "AKD9";
                ArmoryCatalog.MissileMass.SetValue(missile, light ? 28f : 46f);
                ArmoryCatalog.MissileTorque.SetValue(missile, light ? 5.2f : 4.8f);
                ArmoryCatalog.MissileGLimit.SetValue(missile, 24f);
                ArmoryCatalog.MissileMaxTurn.SetValue(missile, light ? 40f : 36f);
                ArmoryCatalog.MissileFinArea.SetValue(missile, light ? 0.085f : 0.085f);
                ArmoryCatalog.TuneMotor(missile, 0, thrust: light ? 6400f : 8200f, burnTime: light ? 4.8f : 7.2f, fuelMass: light ? 12f : 22f, topSpeed: light ? 420f : 450f);
                if (laser) ArmoryCatalog.SetField(laser, "selfDestructAtSpeed", 45f);
                var req = info.targetRequirements; req.maxSpeed = 115f; req.lineOfSight = true; info.targetRequirements = req;
            }
            else if (spec.Key == "PL16")
            {
                ArmoryCatalog.MissileGLimit.SetValue(missile, 38f);
                var arh = flight.GetComponent<ARHSeeker>();
                if (arh)
                {
                    ArmoryCatalog.ArhHomeOnJam.SetValue(arh, true);
                    ArmoryCatalog.ArhMaxDatalinkAng.SetValue(arh, 180f);
                    ArmoryCatalog.ArhMaxTrackAng.SetValue(arh, 75f);
                    ArmoryCatalog.ArhJamTol.SetValue(arh, 0.92f);
                    ArmoryCatalog.ArhLockPersev.SetValue(arh, 15f);
                    ArmoryCatalog.ArhTermRange.SetValue(arh, 32000f);
                    var rpObj = ArmoryCatalog.ArhRadarParams.GetValue(arh);
                    if (rpObj != null)
                    {
                        var fMax = rpObj.GetType().GetField("maxRange");
                        if (fMax != null) fMax.SetValue(rpObj, 42000f);
                        ArmoryCatalog.ArhRadarParams.SetValue(arh, rpObj);
                    }
                }
            }
            else if (spec.Key == "YJ15" || spec.Key == "YJ12" || spec.Key == "CJ20" || spec.Key == "CJ20N" || spec.Key == "EAST_EW")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm)
                {
                    float alt = spec.Key == "EAST_EW" ? 480f : (spec.Key == "YJ15" ? 18f : (spec.Key == "YJ12" ? 14f : (spec.Key == "CJ20N" ? 22f : 20f)));
                    ArmoryCatalog.CruiseAlt.SetValue(cm, alt);
                    ArmoryCatalog.CruiseTermRange.SetValue(cm, (spec.Key == "YJ15" || spec.Key == "YJ12") ? 18000f : 7500f);
                }
            }
            else if (spec.Key == "YJ19" || spec.Key == "CM400AKG" || spec.Key == "BA21" || spec.Key == "CM502KG" ||
                     spec.Key == "YJ9" || spec.Key == "KD63" || spec.Key == "GB1000" || spec.Key == "CH901")
            {
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    bool terrain = spec.Key == "CM502KG" || spec.Key == "KD63" || spec.Key == "CH901" || spec.Key == "YJ9";
                    ArmoryCatalog.OptTerrain.SetValue(opt, terrain);
                    ArmoryCatalog.OptSearchRad.SetValue(opt, Math.Min(35000f, spec.RangeMax));
                    ArmoryCatalog.OptSearchAng.SetValue(opt, 65f);
                    ArmoryCatalog.OptMaxSpeed.SetValue(opt, (spec.Key == "YJ19" || spec.Key == "CM400AKG") ? 180f : 120f);
                    ArmoryCatalog.SetField(opt, "selfDestructAtSpeed", (spec.Key == "YJ19" || spec.Key == "CM400AKG") ? 80f : 50f);
                    if (spec.Key == "CM502KG" || spec.Key == "KD63" || spec.Key == "CH901" || spec.Key == "YJ19" || spec.Key == "CM400AKG" || spec.Key == "YJ9" || spec.Key == "BA21")
                    {
                        var ta = ArmoryCatalog.OptTopAttack.GetValue(opt) as TopAttack;
                        if (ta != null) ta.Amount = 0f;
                    }
                    if (spec.Key == "BA21" || spec.Key == "YJ9")
                    {
                        ArmoryCatalog.OptLoft.SetValue(opt, 0.05f);
                        var jk = ArmoryCatalog.OptJink.GetValue(opt) as JinkEvasion;
                        if (jk != null) jk.amount = 0f;
                        if (spec.Key == "BA21") ArmoryCatalog.MissileGLimit.SetValue(missile, 26f);
                    }
                }
                if (spec.Key == "CH901")
                {
                    // 3-minute quiet electric pusher endurance for loitering hunter-killer orbits
                    ArmoryCatalog.TuneMotor(missile, 0, thrust: 3400f, burnTime: 180f, fuelMass: 24f, topSpeed: 205f);
                }
                if (spec.Key == "YJ9")
                {
                    // Authentic 95 s turbojet anti-ship endurance (reaches 25 km sea-skimming without early burnout)
                    ArmoryCatalog.TuneMotor(missile, 0, thrust: 6800f, burnTime: 95f, fuelMass: 45f, topSpeed: 290f);
                }
                if (spec.Key == "YJ19" || spec.Key == "CM400AKG")
                {
                    ArmoryCatalog.MissileGLimit.SetValue(missile, 28f);
                }
                if (spec.Key == "CM502KG" || spec.Key == "KD63" || spec.Key == "CH901" || spec.Key == "YJ9")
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

        // Runs at priority = -200 strictly AFTER every Chinese aircraft & helicopter mod has finished building its menus
        internal static void LateAttach(ArmoryCatalog catalog)
        {
            if (builtMountMap == null || builtMountMap.Count == 0) return;
            int acCount = 0;

            foreach (var def in catalog.Book.aircraft)
            {
                if (!def || !def.unitPrefab || string.IsNullOrEmpty(def.jsonKey)) continue;
                var wm = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                var sets = wm?.hardpointSets;
                if (sets == null || sets.Length == 0) continue;

                string k = def.jsonKey;
                int added = 0;

                try
                {
                    if (k == "H6K")
                    {
                        for (int i = 0; i < sets.Length; i++)
                        {
                            if (i == 0) added += AppendKeys(sets[i], "ARMORY_EAST_JL1", "ARMORY_EAST_YJ21", "ARMORY_EAST_YJ17", "ARMORY_EAST_YJ20", "ARMORY_EAST_YJ19", "ARMORY_EAST_YJ12", "ARMORY_EAST_CJ20", "ARMORY_EAST_CJ20N", "ARMORY_EAST_KD63", "ARMORY_EAST_GB1000", "ARMORY_EAST_EAST_EW");
                            else added += AppendKeys(sets[i], "ARMORY_EAST_YJ21", "ARMORY_EAST_YJ17", "ARMORY_EAST_YJ19", "ARMORY_EAST_YJ12", "ARMORY_EAST_YJ15", "ARMORY_EAST_CJ20", "ARMORY_EAST_CJ20N", "ARMORY_EAST_KD63", "ARMORY_EAST_GB1000", "ARMORY_EAST_EAST_EW", "ARMORY_EAST_CH901_x2");
                        }
                        AppendPresets(def, sets, H6kPresets);
                    }
                    else if (k == "H20")
                    {
                        for (int i = 0; i < sets.Length; i++)
                            added += AppendKeys(sets[i], "ARMORY_EAST_CJ20N_bay2_internal", "ARMORY_EAST_CJ20_bay4_internal", "ARMORY_EAST_JL1_bay2_internal", "ARMORY_EAST_YJ21_bay2_internal", "ARMORY_EAST_YJ17_bay2_internal", "ARMORY_EAST_YJ20_bay2_internal", "ARMORY_EAST_YJ19_bay4_internal", "ARMORY_EAST_YJ12_bay4_internal", "ARMORY_EAST_GB1000_bay4_internal", "ARMORY_EAST_EAST_EW_bay8_internal");
                        AppendPresets(def, sets, H20Presets);
                    }
                    else if (k == "J20")
                    {
                        for (int i = 0; i < sets.Length; i++)
                        {
                            if (IsGunSet(sets[i])) continue;
                            if (i == 1 || i == 2)
                                added += AppendKeys(sets[i], "ARMORY_EAST_PL16_bay3_internal", "ARMORY_EAST_PL16_bay2_internal", "ARMORY_EAST_EAST_EW_bay_internal");
                            else if (i >= 4)
                                added += AppendKeys(sets[i], "ARMORY_EAST_PL16_x2", "ARMORY_EAST_PL16", "ARMORY_EAST_YJ15", "ARMORY_EAST_CM400AKG", "ARMORY_EAST_GB1000", "ARMORY_EAST_EAST_EW", "ARMORY_EAST_CH901_x2");
                        }
                        AppendPresets(def, sets, J20GapPresets);
                    }
                    else if (k == "J35")
                    {
                        for (int i = 0; i < sets.Length; i++)
                        {
                            if (IsGunSet(sets[i])) continue;
                            if (i <= 2)
                                added += AppendKeys(sets[i], "ARMORY_EAST_PL16_bay2_internal", "ARMORY_EAST_EAST_EW_bay_internal");
                            else if (i >= 4)
                                added += AppendKeys(sets[i], "ARMORY_EAST_PL16_x2", "ARMORY_EAST_PL16", "ARMORY_EAST_YJ15", "ARMORY_EAST_YJ15_light", "ARMORY_EAST_CM400AKG", "ARMORY_EAST_GB1000", "ARMORY_EAST_EAST_EW", "ARMORY_EAST_CH901_x2");
                        }
                    }
                    else if (k == "J36")
                    {
                        for (int i = 0; i < sets.Length; i++)
                        {
                            if (i < 2)
                                added += AppendKeys(sets[i], "ARMORY_EAST_PL16", "ARMORY_EAST_PL16_x2", "ARMORY_EAST_YJ19", "ARMORY_EAST_YJ15", "ARMORY_EAST_CM400AKG", "ARMORY_EAST_GB1000", "ARMORY_EAST_EAST_EW");
                        }
                        AppendPresets(def, sets, J36GapPresets);
                    }
                    else if (k == "J15")
                    {
                        for (int i = 0; i < sets.Length; i++)
                        {
                            if (IsGunSet(sets[i])) continue;
                            added += AppendKeys(sets[i], "ARMORY_EAST_PL16", "ARMORY_EAST_PL16_x2", "ARMORY_EAST_YJ15", "ARMORY_EAST_YJ12", "ARMORY_EAST_YJ21", "ARMORY_EAST_CM400AKG", "ARMORY_EAST_GB1000", "ARMORY_EAST_EAST_EW", "ARMORY_EAST_CH901_x2");
                        }
                        AppendPresets(def, sets, J15GapPresets);
                    }
                    else if (k == "J10C")
                    {
                        for (int i = 1; i < sets.Length; i++)
                        {
                            if (i == 1) added += AppendKeys(sets[i], "ARMORY_EAST_PL16", "ARMORY_EAST_EAST_EW", "ARMORY_EAST_CH901_x2");
                            else if (i == 2) added += AppendKeys(sets[i], "ARMORY_EAST_PL16", "ARMORY_EAST_YJ21", "ARMORY_EAST_CM400AKG", "ARMORY_EAST_YJ15_light", "ARMORY_EAST_GB1000", "ARMORY_EAST_EAST_EW");
                            else if (i == 3) added += AppendKeys(sets[i], "ARMORY_EAST_PL16", "ARMORY_EAST_EAST_EW", "ARMORY_EAST_CH901_x2");
                        }
                        AppendPresets(def, sets, J10cGapPresets);
                    }
                    else if (k == "Z10" || k == "Z21")
                    {
                        for (int i = 1; i < sets.Length; i++)
                            added += AppendKeys(sets[i], "ARMORY_EAST_BA21_x4", "ARMORY_EAST_AKD10_x4", "ARMORY_EAST_CM502KG_x4", "ARMORY_EAST_CM502KG_x2", "ARMORY_EAST_YJ9_x2", "ARMORY_EAST_CH901_x2", "ARMORY_EAST_TY90_x2");
                        AppendPresets(def, sets, k == "Z21" ? Z21GapPresets : Z10GapPresets);
                    }
                    else if (k == "Z19" || k == "Z9" || k == "Z11" || k == "Z20")
                    {
                        for (int i = 0; i < sets.Length; i++)
                        {
                            if (IsGunSet(sets[i])) continue;
                            added += AppendKeys(sets[i], "ARMORY_EAST_AKD9_x4", "ARMORY_EAST_AKD10_x4", "ARMORY_EAST_BA21_x2", "ARMORY_EAST_CM502KG_x2", "ARMORY_EAST_YJ9_x2", "ARMORY_EAST_CH901_x2", "ARMORY_EAST_TY90_x2");
                        }
                        if (k == "Z19") AppendPresets(def, sets, Z19GapPresets);
                    }

                    if (added > 0) acCount++;
                }
                catch (Exception ex)
                {
                    catalog.Log($"[Armory EastGap] Failed attaching to {k}: {ex}");
                }
            }

            catalog.Log($"[Armory EastGap] Late-attached Chinese gap arsenal across {acCount} PLAAF/PLANAF/PLAGF platforms.");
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

        static readonly PresetRecipe[] H6kPresets =
        {
            new PresetRecipe("H-6K Nuclear Triad (Monsoon + Greylag-N)", 0.78f,
                new[] { "ARMORY_EAST_JL1" },
                new[] { "ARMORY_EAST_CJ20N" },
                new[] { "ARMORY_EAST_EAST_EW" }),
            new PresetRecipe("H-6K Carrier Killer (Shearwater + Frigatebird)", 0.78f,
                new[] { "ARMORY_EAST_YJ21" },
                new[] { "ARMORY_EAST_YJ12" },
                new[] { "ARMORY_EAST_YJ12" }),
            new PresetRecipe("H-6K Hypersonic Parade (Waverider + Scramjet + Biconical)", 0.76f,
                new[] { "ARMORY_EAST_YJ20" },
                new[] { "ARMORY_EAST_YJ17" },
                new[] { "ARMORY_EAST_YJ19" }),
            new PresetRecipe("H-6K Stand-Off MITL (Hawk-Eye + Greylag)", 0.75f,
                new[] { "ARMORY_EAST_KD63" },
                new[] { "ARMORY_EAST_CJ20" },
                new[] { "ARMORY_EAST_EAST_EW" }),
        };

        static readonly PresetRecipe[] H20Presets =
        {
            new PresetRecipe("H-20 Stealth Nuclear (Greylag-N)", 0.80f,
                new[] { "ARMORY_EAST_CJ20N_bay2_internal" },
                new[] { "ARMORY_EAST_CJ20N_bay2_internal" }),
            new PresetRecipe("H-20 Hypersonic Strike (Waverider + Scramjet)", 0.78f,
                new[] { "ARMORY_EAST_YJ17_bay2_internal" },
                new[] { "ARMORY_EAST_YJ19_bay4_internal" }),
            new PresetRecipe("H-20 Deep Penetrator (Boulder + Mirage EW)", 0.76f,
                new[] { "ARMORY_EAST_GB1000_bay4_internal" },
                new[] { "ARMORY_EAST_EAST_EW_bay8_internal" }),
        };

        static readonly PresetRecipe[] J20GapPresets =
        {
            new PresetRecipe("J-20 6-Pack Razor Dominance", 0.74f,
                new[] { "ARMORY_EAST_PL16_bay3_internal", "ARMORY_EAST_PL16_bay2_internal" },
                new[] { "ARMORY_EAST_PL16_bay3_internal", "ARMORY_EAST_PL16_bay2_internal" }),
        };

        static readonly PresetRecipe[] J36GapPresets =
        {
            new PresetRecipe("J-36 Hypersonic & Razor", 0.76f,
                new[] { "ARMORY_EAST_YJ19" },
                new[] { "ARMORY_EAST_PL16_x2", "ARMORY_EAST_PL16" }),
        };

        static readonly PresetRecipe[] J15GapPresets =
        {
            new PresetRecipe("J-15 Carrier Ramjet Strike (Carrier-Ram + Razor)", 0.76f,
                new[] { "ARMORY_EAST_YJ15" },
                new[] { "ARMORY_EAST_YJ15" },
                new[] { "ARMORY_EAST_PL16_x2", "ARMORY_EAST_PL16" }),
        };

        static readonly PresetRecipe[] J10cGapPresets =
        {
            new PresetRecipe("J-10C Anti-Ship Aeroballistic (Shearwater + Razor)", 0.74f,
                new[] { "ARMORY_EAST_EAST_EW" },
                new[] { "ARMORY_EAST_YJ21", "ARMORY_EAST_CM400AKG" },
                new[] { "ARMORY_EAST_PL16" }),
        };

        static readonly PresetRecipe[] Z10GapPresets =
        {
            new PresetRecipe("Z-10 Jackdaw & Fantail", 0.62f,
                new[] { "ARMORY_EAST_BA21_x4" },
                new[] { "ARMORY_EAST_TY90_x2" }),
            new PresetRecipe("Z-10 Skylark MITL & Swarm-Bee", 0.64f,
                new[] { "ARMORY_EAST_CM502KG_x4", "ARMORY_EAST_CM502KG_x2" },
                new[] { "ARMORY_EAST_CH901_x2" }),
            new PresetRecipe("Z-10 Anti-Armor (Magpie + Fantail)", 0.60f,
                new[] { "ARMORY_EAST_AKD10_x4" },
                new[] { "ARMORY_EAST_TY90_x2" }),
        };

        static readonly PresetRecipe[] Z21GapPresets =
        {
            new PresetRecipe("Z-21 Heavy Strike (Jackdaw + Skylark)", 0.64f,
                new[] { "ARMORY_EAST_BA21_x4" },
                new[] { "ARMORY_EAST_CM502KG_x4", "ARMORY_EAST_CM502KG_x2" }),
            new PresetRecipe("Z-21 Naval & Swarm (Avocet + Swarm-Bee)", 0.66f,
                new[] { "ARMORY_EAST_YJ9_x2" },
                new[] { "ARMORY_EAST_CH901_x2" }),
        };

        static readonly PresetRecipe[] Z19GapPresets =
        {
            new PresetRecipe("Z-19 Scout (Dunlin + Fantail)", 0.64f,
                new[] { "ARMORY_EAST_AKD9_x4" },
                new[] { "ARMORY_EAST_TY90_x2" }),
        };

        static void AppendPresets(AircraftDefinition def, HardpointSet[] sets, PresetRecipe[] recipes)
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
                parameters.StandardLoadouts = originals.Concat(added).ToArray();
        }
    }
}
