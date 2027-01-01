using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;

namespace ArmoryRuntime
{
    // Unified Armory West catalog (built directly into Armory 2.1.0, not a separate submod):
    // 16 bespoke weapons analogous to the real-world arsenals of the B-21 Raider, B-52 Stratofortress,
    // and F-15EX Eagle II — each with its own sculpted 3D model (embedded in Armory.West.models),
    // authentic native Nuclear Option seeker, vanilla/Armory naming, and tailored custom flight logic.
    internal static class ArmoryWest
    {
        internal sealed class MountSpec
        {
            internal readonly string Key;          // Registered mount jsonKey (bomber/bay-only mounts end in _internal)
            internal readonly string DonorKey;     // Native donor WeaponMount key to clone rack/pylon geometry from
            internal readonly string LabelSuffix;  // Optional suffix e.g. "(bay)" or "(rotary)"

            internal MountSpec(string key, string donorKey, string labelSuffix = null)
            {
                Key = key;
                DonorKey = donorKey;
                LabelSuffix = labelSuffix;
            }
        }

        internal sealed class WestSpec
        {
            internal readonly string Key;           // Mesh key in Armory.West.models (e.g. "SPECTRE")
            internal readonly string Name;          // Vanilla/Armory display name (e.g. "ALM-C580 Spectre")
            internal readonly string ShortName;     // HUD short name
            internal readonly string Code;          // Tactical map code
            internal readonly string Description;   // Encyclopedia & loadout description
            internal readonly string FlightDonor;   // Primary native mount providing flight prefab & MissileDefinition
            internal readonly float TorqueMult;
            internal readonly float TurnMult;
            internal readonly float ThrustMult;
            internal readonly float BurnMult;
            internal readonly float TopSpeedOverride;
            internal readonly float FlareRejection;
            internal readonly float RangeMax;
            internal readonly float ArmorTier;
            internal readonly float BlastOverride;  // >0 sets blastYield / blastDamage
            internal readonly float PierceOverride; // >0 sets pierceDamage
            internal readonly bool StealthNoWarn;   // true suppresses missile-warning broadcast during stealth cruise
            internal readonly bool HomeOnJam;       // true enables ARHSeeker.homeOnJam
            internal readonly bool NuclearFlag;     // true ensures WeaponInfo.nuclear = true
            internal readonly MountSpec[] Mounts;

            internal WestSpec(
                string key, string name, string shortName, string code, string description,
                string flightDonor,
                float torqueMult, float turnMult, float thrustMult, float burnMult,
                float topSpeedOverride, float flareRejection, float rangeMax, float armorTier,
                float blastOverride, float pierceOverride,
                bool stealthNoWarn, bool homeOnJam, bool nuclearFlag,
                params MountSpec[] mounts)
            {
                Key = key;
                Name = name;
                ShortName = shortName;
                Code = code;
                Description = description;
                FlightDonor = flightDonor;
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
                Mounts = mounts;
            }
        }

        internal static readonly WestSpec[] Specs =
        {
            // ---- Group 1: F-15EX Air Dominance & SEAD (5) ----
            new WestSpec(
                "SIDEARM", "IRM-S8 Sidearm", "IRM-S8", "IRMS8",
                "High-off-boresight imaging-infrared air-to-air missile (AIM-9X Block II class). Combines jet-vane TVC snap-turn agility, 128x128 IIR focal-plane array IRCCM with flare-blanking coast, and 2-way LOAL datalink re-acquisition.",
                "AAM3_single",
                1.08f, 1.10f, 1.10f, 1.10f, -1f, 28f, 15000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_SIDEARM", "AAM3_single"),
                new MountSpec("ARMORY_WEST_SIDEARM_x2", "AAM3_double"),
                new MountSpec("ARMORY_WEST_SIDEARM_bay_internal", "AAM3_single_internal", "(bay)"),
                new MountSpec("ARMORY_WEST_SIDEARM_bay3_internal", "AAM3_triple_internal_flat", "(bay)")),

            new WestSpec(
                "LANCER", "AAM-40 Lancer", "AAM-40", "AAM40",
                "Two-way datalink medium-long active-radar BVR missile (AIM-120D-3 AMRAAM F3R class). Features F3R digital ECCM, Doppler chaff discrimination, passive Home-on-Jam against radar jammers, and a high-energy phased loft.",
                "AAM2_single",
                1.06f, 1.08f, 1.18f, 1.22f, -1f, -1f, 65000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: true, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_LANCER", "AAM2_single"),
                new MountSpec("ARMORY_WEST_LANCER_x2", "AAM2_double"),
                new MountSpec("ARMORY_WEST_LANCER_x3", "AAM2_triple"),
                new MountSpec("ARMORY_WEST_LANCER_bay2_internal", "AAM2_double_internal", "(bay)")),

            new WestSpec(
                "JAVELIN", "AAM-50 Javelin", "AAM-50", "AAM50",
                "Next-generation stealth-bay long-range active-radar missile (AIM-260A JATM class). Wingless low-drag fuselage with second-pulse kick inside 20 km, GaN AESA burn-through, passive Home-on-Jam, DRFM/chaff rejection, 2-way datalink, and dual-mode terminal IIR backup.",
                "AAM4_single",
                1.06f, 1.10f, 1.28f, 1.22f, 1580f, -1f, 98000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: true, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_JAVELIN", "AAM4_single"),
                new MountSpec("ARMORY_WEST_JAVELIN_x2", "AAM4_double"),
                new MountSpec("ARMORY_WEST_JAVELIN_bay2_internal", "AAM4_double_internal_compact", "(bay)")),

            new WestSpec(
                "GUNSLINGER", "AAM-74 Gunslinger", "AAM-74", "AAM74",
                "Very-long-range air-launched fleet-defense interceptor (AIM-174B / SM-6 Block IB class). Stratospheric loft above 32 km with high-power Aegis-networked burn-through, passive Home-on-Jam against EW jammers, and Doppler chaff/DRFM rejection.",
                "AAM4_single",
                1.38f, 1.38f, 1.40f, 1.28f, 1720f, -1f, 135000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: true, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_GUNSLINGER", "AAM4_single"),
                new MountSpec("ARMORY_WEST_GUNSLINGER_x2", "AAM4_double")),

            new WestSpec(
                "SHRIKE", "ARAD-188 Shrike-ER", "ARAD-188", "ARAD188",
                "Extended-range supersonic anti-radiation missile (AGM-88G AARGM-ER class). Lofts above 12 km, switches to dual-mode mmW/INS homing if enemy radars shut down, and weaves past terminal CIWS.",
                "ARM1_single",
                1.12f, 1.08f, 1.18f, 1.22f, -1f, -1f, 92000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_SHRIKE", "ARM1_single"),
                new MountSpec("ARMORY_WEST_SHRIKE_x2", "ARM1_double"),
                new MountSpec("ARMORY_WEST_SHRIKE_bay4_internal", "ARM1_internalx4", "(bay)")),

            // ---- Group 2: Stand-Off Stealth Cruise, Anti-Ship & EW Decoy (4) ----
            new WestSpec(
                "SPECTRE", "ALM-C580 Spectre", "ALM-C580", "ALMC580",
                "Low-observable stand-off stealth cruise missile (AGM-158B/D JASSM-ER/XR class). Skims terrain at 18 m with suppressed warning signature, weaves inside 6 km, and executes a 185 m hardened-target pop-up penetration dive.",
                "CruiseMissile1_internal",
                1.08f, 1.06f, 1.06f, 1.20f, 295f, -1f, 150000f, 9f, -1f, -1f,
                stealthNoWarn: true, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_SPECTRE", "AShM1_single"),
                new MountSpec("ARMORY_WEST_SPECTRE_bay1_internal", "CruiseMissile1_internal", "(bay)"),
                new MountSpec("ARMORY_WEST_SPECTRE_bay2_internal", "CruiseMissile1_internalx2", "(bay)"),
                new MountSpec("ARMORY_WEST_SPECTRE_bay4_internal", "CruiseMissile1_internalx4", "(bay)"),
                new MountSpec("ARMORY_WEST_SPECTRE_bay6_internal", "CruiseMissile1_internalx6", "(bay)")),

            new WestSpec(
                "SEAWRAITH", "AShM-258 Sea-Wraith", "AShM-258", "ASHM258",
                "Autonomous stealth anti-ship cruise missile (AGM-158C LRASM class). Skims waves at 6 m with suppressed warning, autonomously searches 6 km for surviving high-value warships if its primary target sinks, and weaves past CIWS.",
                "AShM1_single",
                1.08f, 1.06f, 1.05f, 1.18f, 290f, -1f, 140000f, 9f, -1f, -1f,
                stealthNoWarn: true, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_SEAWRAITH", "AShM1_single"),
                new MountSpec("ARMORY_WEST_SEAWRAITH_x2", "AShM1x2"),
                new MountSpec("ARMORY_WEST_SEAWRAITH_bay4_internal", "AShM1_internalx4_stack", "(bay)"),
                new MountSpec("ARMORY_WEST_SEAWRAITH_bay6_internal", "AShM1_internalx6", "(bay)")),

            new WestSpec(
                "SENTINEL", "ALND-8 Sentinel (150kt)", "ALND-8", "ALND8",
                "Strategic stealth nuclear cruise missile (AGM-181A LRSO class) for B-21 and B-52 bays. Cruises at 22 m AGL with 8 reactive radar-jammer bursts against interceptors before climbing to a 320 m optimal nuclear airburst.",
                "CruiseMissile20kt_internalx2",
                1.06f, 1.04f, 1.06f, 1.25f, 295f, -1f, 180000f, -1f, 150000000f, -1f,
                stealthNoWarn: true, homeOnJam: false, nuclearFlag: true,
                new MountSpec("ARMORY_WEST_SENTINEL_bay2_internal", "CruiseMissile20kt_internalx2", "(bay)")),

            new WestSpec(
                "PHANTOM", "ALM-D60 Phantom", "ALM-D60", "ALMD60",
                "Stand-in electronic-warfare decoy and jammer missile (ADM-160C MALD-J class). Broadcasts wide-area 14 km radar jamming pulses and enters a 70-second racetrack loiter orbit over enemy SAM nets to blind radars and soak interceptors.",
                "AShM2_single",
                1.14f, 1.12f, 0.96f, 1.45f, 240f, -1f, 110000f, 1f, 8f, 50f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_PHANTOM", "AShM2_single"),
                new MountSpec("ARMORY_WEST_PHANTOM_x2", "AShM2_double"),
                new MountSpec("ARMORY_WEST_PHANTOM_bay6_internal", "AShM2_internalx8", "(bay)")),

            // ---- Group 3: Hypersonic Strike (2) ----
            new WestSpec(
                "ARROWHEAD", "AGV-8 Arrowhead", "AGV-8", "AGV8",
                "Air-launched hypersonic boost-glide missile (AGM-183A ARRW class). Boosts steeply into a 18-26 km Mach 6+ stratospheric glide corridor with asymmetric S-maneuvers before a near-vertical hypersonic terminal plunge.",
                "BallisticMissile1_single",
                1.08f, 1.08f, 1.18f, 1.10f, 2250f, -1f, 180000f, 10f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_ARROWHEAD", "BallisticMissile1_single"),
                new MountSpec("ARMORY_WEST_ARROWHEAD_bay2_internal", "BallisticMissile1_internalx2", "(bay)")),

            new WestSpec(
                "SCRAMJET", "AHM-9 Scramjet", "AHM-9", "AHM9",
                "Air-breathing hypersonic scramjet cruise missile (HACM class). Climbs rapidly to a 9 km high-altitude Mach 5 cruise corridor above medium SAM ceilings, jinks inside 18 km, and plunges onto high-value bunkers or warships.",
                "AShM3_single",
                1.38f, 1.38f, 1.38f, 1.35f, 1580f, -1f, 145000f, 9.5f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_SCRAMJET", "AShM3_single"),
                new MountSpec("ARMORY_WEST_SCRAMJET_bay4_internal", "AShM3_internalx4_stack", "(bay)")),

            // ---- Group 4: B-21 / B-52 / F-15EX Precision Munitions, Bunker Busters & Strategic Nuclear (5) ----
            new WestSpec(
                "HAMMERHEAD", "GPO-14P Hammerhead", "GPO-14P", "GPO14P",
                "Ultra-heavy deep-earth bunker-buster penetrator (GBU-57A/B MOP class). Extends release stand-off then verticalizes sharply past 80 degrees to punch through reinforced concrete shelters and hardened airbase hangars.",
                "bomb_penetrator1_mount",
                1.06f, 1.04f, 1.00f, 1.00f, -1f, -1f, 22000f, 10f, 2400f, 9500f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_HAMMERHEAD", "bomb_penetrator1_mount"),
                new MountSpec("ARMORY_WEST_HAMMERHEAD_bay1_internal", "bomb_demolition_internal", "(bay)"),
                new MountSpec("ARMORY_WEST_HAMMERHEAD_bay4_internal", "bomb_penetrator1_internalx4", "(bay)")),

            new WestSpec(
                "VALKYRIE", "GPO-N12 Valkyrie (50kt)", "GPO-N12", "GPON12",
                "Precision-guided nuclear gravity bomb (B61-12 / B61-13 class). Uses an active Tail-Kit Assembly (TKA) for crosswind-compensated glide trim and an optimal 180 m nuclear airburst.",
                "nuclearBomb1_internal",
                1.14f, 1.12f, 1.00f, 1.00f, -1f, -1f, 24000f, -1f, 50000000f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: true,
                new MountSpec("ARMORY_WEST_VALKYRIE", "nuclearBomb1_external"),
                new MountSpec("ARMORY_WEST_VALKYRIE_bay1_internal", "nuclearBomb1_internal", "(bay)"),
                new MountSpec("ARMORY_WEST_VALKYRIE_bay2_internal", "nuclearBomb1_internalx2", "(bay)"),
                new MountSpec("ARMORY_WEST_VALKYRIE_bay4_internal", "nuclearBomb1_internalx4_stack", "(bay)")),

            new WestSpec(
                "STORMBREAKER", "PAB-110LR Stormbreaker", "PAB-110LR", "PAB110S",
                "Compact tri-mode all-weather small-diameter glide bomb (GBU-53/B StormBreaker SDB-II class). Sustains 45 km diamond-back wing glides, tracks moving armor via mmW/datalink, and autonomously re-acquires nearby hostiles if its target dies.",
                "bomb_glide1_quad",
                1.16f, 1.14f, 1.00f, 1.00f, -1f, -1f, 45000f, 8.5f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_STORMBREAKER_x4", "bomb_glide1_quad"),
                new MountSpec("ARMORY_WEST_STORMBREAKER_bay4_internal", "bomb_glide1_quad_inernal", "(bay)"),
                new MountSpec("ARMORY_WEST_STORMBREAKER_bay6_internal", "bomb_glide1_six_inernal", "(bay)")),

            new WestSpec(
                "GLIDEDART", "AGM-154 Glide-Dart", "AGM-154", "AGM154",
                "Extended-range powered stealth glide weapon (AGM-154C-1 JSOW-ER class). Turbojet sustain maintains 240 m/s cruise energy across 55 km stand-off glides with terrain clearance and a steep Broach-style hardened-target plunge.",
                "bomb_250_glide_single",
                1.12f, 1.08f, 1.00f, 1.00f, -1f, -1f, 55000f, 8.5f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_GLIDEDART", "bomb_250_glide_single"),
                new MountSpec("ARMORY_WEST_GLIDEDART_x2", "bomb_250_glide_double"),
                new MountSpec("ARMORY_WEST_GLIDEDART_bay8_internal", "bomb_250_glide_internalx8", "(bay)"),
                new MountSpec("ARMORY_WEST_GLIDEDART_rotary10_internal", "bomb_250_glide_rotaryx10", "(rotary)")),

            new WestSpec(
                "HAILSTORM", "CBO-450 Hailstorm", "CBO-450", "CBO450",
                "Wind-corrected sensor-fuzed anti-armor cluster dispenser (CBU-105 WCMD-SFW class). Actively trims against crosswinds into the optimal 650 m dispense window over enemy armored columns.",
                "bomb_cluster1_single",
                1.14f, 1.10f, 1.00f, 1.00f, -1f, -1f, 22000f, -1f, -1f, -1f,
                stealthNoWarn: false, homeOnJam: false, nuclearFlag: false,
                new MountSpec("ARMORY_WEST_HAILSTORM", "bomb_cluster1_single"),
                new MountSpec("ARMORY_WEST_HAILSTORM_bay1_internal", "bomb_cluster1_single_internal", "(bay)"),
                new MountSpec("ARMORY_WEST_HAILSTORM_bay2_internal", "bomb_cluster1_dual_internal", "(bay)")),
        };

        // Non-Western, helicopter, prop, and cargo aircraft excluded from automatic Armory West attachment.
        // FB48 is also skipped here because FB48.StoreCatalog automatically imports all non-_internal ARMORY_WEST_* rows.
        static readonly HashSet<string> ExcludedAircraft = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "J20", "J35", "J10C", "J15", "J36", "H6K", "H20", "Y20",
            "SU34", "SU35", "SU47", "SU57", "MIG31BM", "MIG35", "TU160", "TU95", "IL76",
            "KA52", "MI28", "MI26", "MI8",
            "Z9", "Z10", "Z11", "Z19", "Z20", "Z21",
            "MR35", "STU53", "FB62", "PALA36", "OA190", "CI109",
            "HC74", "HC77", "MC36", "FB48",
            "AttackHelo1", "UtilityHelo1", "QuadVTOL1", "QuadVTOL2", "SmallProp1", "Trainer1",
            "COIN", "COINJ", "VTOLTrainer1",
        };

        static bool IsExcludedAircraft(string key)
        {
            if (ExcludedAircraft.Contains(key)) return true;
            string low = key.ToLowerInvariant();
            return low.Contains("mig") || low.Contains("pala") || low.Contains("helo") ||
                   low.Contains("helicopter") || low.Contains("prop") || low.Contains("cargo");
        }

        internal static int Install(ArmoryCatalog catalog)
        {
            var art = EastMeshArt.LoadWest(Specs.Select(s => s.Key));
            var mountMap = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            var donorToWest = new Dictionary<WeaponMount, List<WeaponMount>>();
            int loaded = 0;

            foreach (var spec in Specs)
            {
                try
                {
                    catalog.Group(() =>
                    {
                        BuildFamily(catalog, art[spec.Key], spec, mountMap, donorToWest);
                    });
                    loaded++;
                }
                catch (Exception ex)
                {
                    catalog.Log($"[Armory West] Reverted {spec.Key}: {ex}");
                }
            }

            int attachedAircraft = AttachToWesternAircraft(catalog, donorToWest, mountMap);
            catalog.Log($"[Armory West] Ready: {loaded}/{Specs.Length} families ({mountMap.Count} mounts) attached across {attachedAircraft} Western aircraft.");
            return loaded;
        }

        static void BuildFamily(
            ArmoryCatalog catalog,
            EastMeshArt artModel,
            WestSpec spec,
            Dictionary<string, WeaponMount> mountMap,
            Dictionary<WeaponMount, List<WeaponMount>> donorToWest)
        {
            string unitKey = "ARMORY_WEST_" + spec.Key + "_UNIT";
            if (Encyclopedia.Lookup.ContainsKey(unitKey))
                throw new InvalidOperationException("Duplicate West unit key " + unitKey);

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
            identity.PrefabHash = catalog.ClaimHash("local.armory.west/", unitKey);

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
                if (ir) ArmoryCatalog.IrFlareRej.SetValue(ir, Mathf.Max((float)ArmoryCatalog.IrFlareRej.GetValue(ir), spec.FlareRejection));
                ArmoryCatalog.MissileGLimit.SetValue(missile, (float)ArmoryCatalog.MissileGLimit.GetValue(missile) * 1.18f);
            }
            if (spec.HomeOnJam)
            {
                var arh = flight.GetComponent<ARHSeeker>();
                if (arh)
                {
                    ArmoryCatalog.ArhHomeOnJam.SetValue(arh, true);
                    float jt = (float)ArmoryCatalog.ArhJamTol.GetValue(arh);
                    ArmoryCatalog.ArhJamTol.SetValue(arh, Mathf.Max(jt, spec.Key == "GUNSLINGER" ? 1.00f : (spec.Key == "JAVELIN" ? 0.95f : 0.90f)));
                    // Widen datalink & active gimbal cones so high-altitude lofts NEVER trigger DatalinkMode lock-loss!
                    ArmoryCatalog.ArhMaxDatalinkAng.SetValue(arh, 180f);
                    float curTrack = (float)ArmoryCatalog.ArhMaxTrackAng.GetValue(arh);
                    ArmoryCatalog.ArhMaxTrackAng.SetValue(arh, Mathf.Max(curTrack, spec.Key == "LANCER" ? 72f : 75f));
                    float curPersev = (float)ArmoryCatalog.ArhLockPersev.GetValue(arh);
                    ArmoryCatalog.ArhLockPersev.SetValue(arh, Mathf.Max(curPersev, spec.Key == "GUNSLINGER" ? 8.0f : (spec.Key == "JAVELIN" ? 7.0f : 6.0f)));
                    // Scale active terminal range & seeker radarParameters.maxRange to match BVR / VLRAAM envelope
                    float wantTerm = spec.Key == "GUNSLINGER" ? 36000f : (spec.Key == "JAVELIN" ? 28000f : 20000f);
                    float wantRadar = spec.Key == "GUNSLINGER" ? 48000f : (spec.Key == "JAVELIN" ? 36000f : 28000f);
                    float curTerm = (float)ArmoryCatalog.ArhTermRange.GetValue(arh);
                    ArmoryCatalog.ArhTermRange.SetValue(arh, Mathf.Max(curTerm, wantTerm));
                    var rp = (RadarParams)ArmoryCatalog.ArhRadarParams.GetValue(arh);
                    if (rp.maxRange < wantRadar) { rp.maxRange = wantRadar; ArmoryCatalog.ArhRadarParams.SetValue(arh, rp); }
                    ArmoryCatalog.MissileGLimit.SetValue(missile, (float)ArmoryCatalog.MissileGLimit.GetValue(missile) * (spec.Key == "GUNSLINGER" ? 1.48f : 1.15f));
                }
            }
            if (spec.Key == "SHRIKE")
            {
                var arm = flight.GetComponent<ARMSeeker>();
                if (arm)
                {
                    ArmoryCatalog.ArmLoft.SetValue(arm, 0.58f);
                    ArmoryCatalog.ArmInertialDrift.SetValue(arm, 0.05f);
                }
            }
            else if (spec.Key == "SPECTRE")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm)
                {
                    ArmoryCatalog.CruiseAlt.SetValue(cm, 18f);
                    ArmoryCatalog.CruiseTermRange.SetValue(cm, 6000f);
                }
            }
            else if (spec.Key == "SEAWRAITH")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm)
                {
                    ArmoryCatalog.CruiseAlt.SetValue(cm, 8.0f);
                    ArmoryCatalog.CruiseTermRange.SetValue(cm, 6500f);
                }
            }
            else if (spec.Key == "SENTINEL")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm)
                {
                    ArmoryCatalog.CruiseAlt.SetValue(cm, 22f);
                    ArmoryCatalog.CruiseTermRange.SetValue(cm, 6500f);
                }
            }
            else if (spec.Key == "PHANTOM")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm)
                {
                    ArmoryCatalog.CruiseAlt.SetValue(cm, 450f);
                    ArmoryCatalog.CruiseTermRange.SetValue(cm, 8000f);
                }
                info.jammer = true;
            }
            else if (spec.Key == "HAMMERHEAD")
            {
                // Deep bunker penetration fuse delay
                ArmoryCatalog.MissileImpactFuseDelay.SetValue(missile, 0.045f);
            }
            else if (spec.Key == "VALKYRIE")
            {
                var ob = flight.GetComponent<OpticalSeekerBomb>();
                if (ob) ArmoryCatalog.OptBombAirburst.SetValue(ob, 180f);
            }
            else if (spec.Key == "STORMBREAKER")
            {
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    ArmoryCatalog.OptSearchRad.SetValue(opt, 18000f);
                }
            }
            else if (spec.Key == "GLIDEDART")
            {
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    ArmoryCatalog.OptTerrain.SetValue(opt, true);
                }
            }
            else if (spec.Key == "SCRAMJET")
            {
                ArmoryCatalog.MissileGLimit.SetValue(missile, 28f);
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    ArmoryCatalog.OptTerrain.SetValue(opt, false);
                    ArmoryCatalog.OptLoft.SetValue(opt, 0.10f);
                    ArmoryCatalog.OptMaxSpeed.SetValue(opt, 160f);
                    ArmoryCatalog.OptSearchRad.SetValue(opt, 35000f);
                    ArmoryCatalog.SetField(opt, "selfDestructAtSpeed", 80f);
                    var ta = ArmoryCatalog.OptTopAttack.GetValue(opt) as TopAttack;
                    if (ta != null) ta.Amount = 0f;
                }
            }

            // Fit bespoke 3D model on flight prefab
            WestDisplay.Flight(spec.Key, artModel.Fit(flight.transform, false));
            def.unitPrefab = flight;
            catalog.RegisterDefinition(unitKey, def);

            // Build each carrier mount cleanly from its own native donor geometry
            int builtMounts = 0;
            foreach (var ms in spec.Mounts)
            {
                if (!Encyclopedia.WeaponLookup.TryGetValue(ms.DonorKey, out var src) || !src || !src.prefab)
                {
                    catalog.Log($"[Armory West] Skipping optional mount {ms.Key}: donor {ms.DonorKey} not found.");
                    continue;
                }
                if (Encyclopedia.WeaponLookup.ContainsKey(ms.Key))
                    throw new InvalidOperationException("Duplicate West mount key " + ms.Key);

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
                WestDisplay.Mounted(ms.Key, mountPrefab.transform, mountViews);

                var row = catalog.Copy(src);
                row.name = row.jsonKey = ms.Key;
                row.info = info;
                row.prefab = mountPrefab;
                row.mountName = FormatMountName(spec.Name, row.ammo, ms.LabelSuffix);
                catalog.RegisterMount(ms.Key, row);

                mountMap[ms.Key] = row;
                if (!donorToWest.TryGetValue(src, out var list))
                    donorToWest[src] = list = new List<WeaponMount>();
                list.Add(row);
                builtMounts++;
            }

            if (builtMounts == 0)
                throw new InvalidOperationException("No carrier mounts built for " + spec.Key);

            catalog.Log($"[Armory West] {spec.Key} -> {spec.Name} ({spec.ShortName}) mounts={builtMounts} id={identity.PrefabHash:X8}");
        }

        static string FormatMountName(string baseName, int ammo, string suffix)
        {
            string count = ammo > 1 ? " x" + ammo : "";
            return string.IsNullOrEmpty(suffix) ? baseName + count : baseName + count + " " + suffix;
        }

        static int AttachToWesternAircraft(
            ArmoryCatalog catalog,
            Dictionary<WeaponMount, List<WeaponMount>> donorToWest,
            Dictionary<string, WeaponMount> mountMap)
        {
            int count = 0;
            foreach (var def in catalog.Book.aircraft)
            {
                if (!def || !def.unitPrefab || string.IsNullOrEmpty(def.jsonKey)) continue;
                if (IsExcludedAircraft(def.jsonKey)) continue;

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
                            // Snapshot existing donor mounts so we append each matching Armory West option once
                            var snapshot = opts.ToArray();
                            foreach (var existing in snapshot)
                            {
                                if (!existing || !donorToWest.TryGetValue(existing, out var westOpts)) continue;
                                foreach (var w in westOpts)
                                {
                                    if (opts.Contains(w)) continue;
                                    opts.Add(w);
                                    addedOnAc++;
                                    var capturedOpts = opts;
                                    var capturedW = w;
                                    catalog.RevertWith(() => capturedOpts.Remove(capturedW));
                                }
                            }
                        }

                        // Append optional Armory West showcase presets on Darkreach (B-21/B-52 stand-in)
                        // and Multirole1 / Ifrit (F-15EX stand-in), validated per-set so vanilla presets stay intact.
                        if (def.jsonKey == "Darkreach")
                            AppendPresets(catalog, def, sets, mountMap, DarkreachPresets);
                        else if (def.jsonKey == "Multirole1")
                            AppendPresets(catalog, def, sets, mountMap, IfritPresets);
                    });

                    if (addedOnAc > 0)
                    {
                        count++;
                        catalog.Log($"[Armory West] Attached {addedOnAc} options to {def.jsonKey} ({def.unitName}).");
                    }
                }
                catch (Exception ex)
                {
                    catalog.Log($"[Armory West] Failed attaching to {def.jsonKey}: {ex}");
                }
            }
            return count;
        }

        // Dynamic preset recipes: each slot tries preferred West mount keys in order (or falls back to the slot's default weapon)
        sealed class PresetRecipe
        {
            internal readonly string Name;
            internal readonly float Fuel;
            internal readonly string[][] SlotPreferences; // indexed by hardpointSet index (skipping guns)
            internal PresetRecipe(string name, float fuel, params string[][] slotPrefs)
            {
                Name = name;
                Fuel = fuel;
                SlotPreferences = slotPrefs;
            }
        }

        static readonly PresetRecipe[] DarkreachPresets =
        {
            new PresetRecipe("Raider Strategic (LRSO + JASSM)", 0.80f,
                new[] { "ARMORY_WEST_SENTINEL_bay2_internal", "ARMORY_WEST_SPECTRE_bay4_internal" },
                new[] { "ARMORY_WEST_SPECTRE_bay4_internal", "ARMORY_WEST_SPECTRE_bay6_internal", "ARMORY_WEST_SPECTRE_bay2_internal" },
                new[] { "ARMORY_WEST_VALKYRIE_bay4_internal", "ARMORY_WEST_VALKYRIE_bay2_internal", "ARMORY_WEST_HAMMERHEAD_bay1_internal" }),
            new PresetRecipe("Raider Bunker Buster (MOP + SDB-II)", 0.78f,
                new[] { "ARMORY_WEST_HAMMERHEAD_bay4_internal", "ARMORY_WEST_HAMMERHEAD_bay1_internal" },
                new[] { "ARMORY_WEST_GLIDEDART_rotary10_internal", "ARMORY_WEST_GLIDEDART_bay8_internal", "ARMORY_WEST_STORMBREAKER_bay6_internal" },
                new[] { "ARMORY_WEST_HAMMERHEAD_bay1_internal", "ARMORY_WEST_HAILSTORM_bay2_internal" }),
            new PresetRecipe("BUFF Maritime & Decoy (LRASM + MALD)", 0.80f,
                new[] { "ARMORY_WEST_SEAWRAITH_bay4_internal", "ARMORY_WEST_SEAWRAITH_bay6_internal" },
                new[] { "ARMORY_WEST_PHANTOM_bay6_internal", "ARMORY_WEST_SEAWRAITH_bay4_internal" },
                new[] { "ARMORY_WEST_ARROWHEAD_bay2_internal", "ARMORY_WEST_SCRAMJET_bay4_internal" }),
            new PresetRecipe("BUFF Hypersonic Strike (ARRW + HACM)", 0.78f,
                new[] { "ARMORY_WEST_SCRAMJET_bay4_internal", "ARMORY_WEST_SPECTRE_bay4_internal" },
                new[] { "ARMORY_WEST_SCRAMJET_bay4_internal", "ARMORY_WEST_PHANTOM_bay6_internal" },
                new[] { "ARMORY_WEST_ARROWHEAD_bay2_internal", "ARMORY_WEST_HAMMERHEAD_bay1_internal" }),
        };

        static readonly PresetRecipe[] IfritPresets =
        {
            new PresetRecipe("Eagle EX Air Dominance", 0.72f,
                new[] { "ARMORY_WEST_JAVELIN_bay2_internal", "ARMORY_WEST_LANCER_bay2_internal", "ARMORY_WEST_SIDEARM_bay_internal" },
                new[] { "ARMORY_WEST_GUNSLINGER_x2", "ARMORY_WEST_GUNSLINGER", "ARMORY_WEST_JAVELIN_x2", "ARMORY_WEST_LANCER_x2" },
                new[] { "ARMORY_WEST_LANCER_x3", "ARMORY_WEST_LANCER_x2", "ARMORY_WEST_JAVELIN_x2", "ARMORY_WEST_LANCER" },
                new[] { "ARMORY_WEST_SIDEARM_x2", "ARMORY_WEST_SIDEARM", "ARMORY_WEST_LANCER" }),
            new PresetRecipe("Eagle EX Stand-Off Strike", 0.76f,
                new[] { "ARMORY_WEST_JAVELIN_bay2_internal", "ARMORY_WEST_LANCER_bay2_internal" },
                new[] { "ARMORY_WEST_SPECTRE", "ARMORY_WEST_SCRAMJET", "ARMORY_WEST_GLIDEDART_x2" },
                new[] { "ARMORY_WEST_STORMBREAKER_x4", "ARMORY_WEST_SHRIKE_x2", "ARMORY_WEST_SHRIKE" },
                new[] { "ARMORY_WEST_SIDEARM_x2", "ARMORY_WEST_SIDEARM" }),
            new PresetRecipe("Eagle EX SEAD & MALD-J", 0.74f,
                new[] { "ARMORY_WEST_LANCER_bay2_internal", "ARMORY_WEST_JAVELIN_bay2_internal" },
                new[] { "ARMORY_WEST_PHANTOM_x2", "ARMORY_WEST_PHANTOM", "ARMORY_WEST_SHRIKE_x2" },
                new[] { "ARMORY_WEST_SHRIKE_x2", "ARMORY_WEST_SHRIKE", "ARMORY_WEST_GLIDEDART_x2" },
                new[] { "ARMORY_WEST_SIDEARM_x2", "ARMORY_WEST_SIDEARM" }),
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

            // Identify if set 0 is an internal fixed cannon (keep it on every fighter preset)
            bool set0IsGun = sets.Length > 0 && sets[0]?.weaponOptions != null &&
                             sets[0].weaponOptions.Any(w => w != null && w.info != null && !w.info.missile && !w.info.bomb);
            WeaponMount defaultGun = set0IsGun ? sets[0].weaponOptions.FirstOrDefault(w => w != null) : null;

            foreach (var r in recipes)
            {
                if (existingNames.Contains(r.Name)) continue;
                var weapons = new List<WeaponMount>(sets.Length);
                int westSlotsFilled = 0;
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
                                westSlotsFilled++;
                                break;
                            }
                        }
                    }
                    // If the specific preference didn't match this set, pick ANY compatible West option from all preferences for this recipe
                    if (picked == null && opts != null)
                    {
                        foreach (var grp in r.SlotPreferences)
                        {
                            foreach (var candKey in grp)
                            {
                                if (mountMap.TryGetValue(candKey, out var m) && opts.Contains(m))
                                {
                                    picked = m;
                                    westSlotsFilled++;
                                    break;
                                }
                            }
                            if (picked != null) break;
                        }
                    }
                    weapons.Add(picked);
                    prefIdx++;
                }

                if (westSlotsFilled > 0)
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
                catalog.Log($"[Armory West] Added {added.Count} presets to {def.jsonKey}.");
            }
        }
    }
}
