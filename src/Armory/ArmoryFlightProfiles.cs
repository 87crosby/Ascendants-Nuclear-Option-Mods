using System;
using System.Collections.Generic;

namespace ArmoryRuntime
{
    internal enum FlightArchetype
    {
        None = 0,
        // Core Armory
        RamrodBallistic,
        SkewerBoostGlide,
        LongbowVlraam,
        FangIrccm,
        CoreBodkinSead,          // ARAD-150 Bodkin
        CoreHarrowMirv,          // BRM-16 Harrow MIRV Bus
        CoreGlaiveMAesa,         // AAM-31M Glaive-M (R-77M Izdeliye 180 AESA)
        CoreGlaiveArh,           // AAM-31 Glaive (R-77-1)
        // Armory North (5 helicopter weapons)
        NorthAtakaFlat,          // AGM-120 Spindle
        NorthKhrizantemaDual,    // AGM-123 Bellthorn
        NorthLmurMitl,           // AGM-305 Lodestar
        NorthVikhrSpiral,        // AGM-127 Whorl
        NorthVerbaIr,            // IRM-S1V Midge
        // Armory East IR AAMs (7)
        EastIrHobsTvc,           // IRM-S5 Wren, IRM-S6 Kite
        EastIrDogfight,          // IRM-S3 Lark
        EastIrSprint,            // IRM-S7 Swift
        EastIrMediumLoft,        // MMR-S5 Rill, MMR-S4 Comet, MMR-S6 Finch
        // Armory East ARH AAMs (7)
        EastArhDualPulse,        // AAM-33 Cirrus, AAM-34 Torrent
        EastArhRamjet,           // AAM-62 Aurora, AAM-52 Nimbus
        EastArhVlraam,           // AAM-60 Tempest
        EastArhMedium,           // AAM-28 Squall, AAM-35 Vega
        // Armory East Strike / ARM / Cruise / AShM (7)
        EastAgmStandOff,         // AGM-88 Petrel
        EastAgmTopAttack,        // AGM-78 Heron
        EastAgmLowSprint,        // AGM-74 Grebe
        EastArmSead,             // ARAD-137 Ibis
        EastCruiseStealth,       // ALM-C320 Osprey
        EastAshmSupersonicSprint,// AShM-246 Manta
        EastAshmPopUp,           // AShM-158 Cormorant
        // Armory East Glide & Precision Bombs (6)
        EastGlidePlunge,         // PAB-250LR Tern, GPO-500GK Kestrel, PAB-250G Pearl, PAB-100LR Firefly
        EastGlideDispenser,      // GBM-500LR Lotus
        EastBombBallistic,       // PAB-250 Pebble
        // Armory West — B-21 Raider / B-52 / F-15EX (16)
        WestAim9xLoal,           // IRM-S8 Sidearm (AIM-9X Block II)
        WestAmraamD3,            // AAM-40 Lancer (AIM-120D-3)
        WestJatmDualPulse,       // AAM-50 Javelin (AIM-260A JATM)
        WestSm6Vlraam,           // AAM-74 Gunslinger (AIM-174B / SM-6)
        WestAargmEr,             // ARAD-188 Shrike-ER (AGM-88G AARGM-ER)
        WestJassmStealth,        // ALM-C580 Spectre (AGM-158B/D JASSM-ER)
        WestLrasmAutonomous,     // AShM-258 Sea-Wraith (AGM-158C LRASM)
        WestLrsoNuclear,         // ALND-8 Sentinel (AGM-181A LRSO, 150kt)
        WestMaldDecoy,           // ALM-D60 Phantom (ADM-160C MALD-J)
        WestArrwBoostGlide,      // AGV-8 Arrowhead (AGM-183A ARRW)
        WestHacmScramjet,        // AHM-9 Scramjet (HACM)
        WestMopPenetrator,       // GPO-14P Hammerhead (GBU-57A/B MOP)
        WestB61Guided,           // GPO-N12 Valkyrie (B61-12 / B61-13, 50kt)
        WestSdb2TriMode,         // PAB-110LR Stormbreaker (GBU-53/B SDB-II)
        WestJsowEr,              // AGM-154 Glide-Dart (AGM-154C-1 JSOW-ER)
        WestCbu105Wcmd,          // CBO-450 Hailstorm (CBU-105 WCMD-SFW)
        // Armory Europe — MBDA / Diehl / Saab / Kongsberg / Safran (18)
        EuroMeteorRamjet,        // AAM-55 Meteor (MBDA Meteor ducted ramjet)
        EuroIrisTHobs,           // IRM-S9 Iris (Diehl IRIS-T HOBS TVC + anti-missile)
        EuroAsraamSprint,        // IRM-S10 Dart (MBDA AIM-132 ASRAAM wingless Mach 3.5+)
        EuroMicaRfTvc,           // AAM-36 Mamba-R (MBDA MICA RF / NG TVC BVR/WVR)
        EuroMicaIrSilent,        // MMR-S8 Mamba-I (MBDA MICA IR silent BVR + LOAL)
        EuroBrimstoneSalvo,      // AGM-58 Brimstone (MBDA Brimstone 3 salvo mmW)
        EuroSpear3MiniCruise,    // AGM-140 Spear (MBDA SPEAR 3 95 km mini-cruise)
        EuroAasmHammer,          // PAB-250R Hammer (Safran AASM Hammer rocket-boosted glide)
        EuroSpearEwJammer,       // ALM-D40 Banshee (MBDA SPEAR-EW stand-in DRFM jammer)
        EuroScalpBroach,         // ALM-C550 Storm (MBDA Storm Shadow / SCALP-EG BROACH)
        EuroTaurusMephisto,      // ALM-C600 Taurus (Taurus KEPD 350 MEPHISTO)
        EuroAlarmLoiter,         // ARAD-170 Alarm (MBDA ALARM loitering SEAD)
        EuroAsmpaRamjetNuke,     // ALND-9 Valiant (MBDA ASMPA-R Mach 3+ 300kt ramjet)
        EuroExocetWaveSkim,      // AShM-139 Exocet (MBDA Exocet AM39 ultra-low wave-skimmer)
        EuroNsmJsmJink,          // AShM-185 Strike-N (Kongsberg NSM / JSM passive CIWS jinker)
        EuroRbs15Gungnir,        // AShM-215 Gungnir (Saab RBS-15 Mk4 Gungnir SAP pop-up)
        EuroAkeronMitl,          // AGM-130 Akeron (MBDA Akeron LP / PARS 3 LR MITL + top-attack)
        EuroMistralAtam,         // IRM-S2 Mistral (MBDA Mistral 3 ATAM Mach 2.7 helo AAM)
        // Armory West Gap Expansion — US Operational & 2026 In-Development (23)
        WestHellfireLaser,       // AGM-114R Hellfire (SAL top-attack loft)
        WestLongbowMmw,          // AGM-114L Longbow (all-weather mmW fire-and-forget + salvo re-acq)
        WestJagmMr,              // AGM-179 JAGM-MR (16 km tri-mode dual-thrust + re-acq)
        WestSpikeNlosMitl,       // AGM-169 Spike-NLOS (32 km MITL EO standoff + roof plunge)
        WestApkwsLaser,          // AGR-20F APKWS-II (70 mm laser-guided rocket + C-UAS proxy)
        WestMaverickDirect,      // AGM-65K Maverick (heavy direct-fire tactical AGM)
        WestStingerAtas,         // FIM-92 Stinger-ATAS (helo IR/UV self-defense AAM)
        WestAltiusLoiter,        // AUM-700 Altius (45 km Launched Effects loitering hunter-killer + MITL)
        WestEramCruise,          // AGM-188A Rusty Dagger (low-cost ERAM 85 km terrain cruise)
        WestBarracudaSwarm,      // AGM-189A Barracuda (Anduril FAMM 115 km autonomous swarm cruise)
        WestSlamErMitl,          // AGM-84K SLAM-ER (130 km MITL EO standoff cruise)
        WestHarpoonSkim,         // AShM-84 Harpoon (4.5 m sea-skim + 115 m terminal bunt pop-up)
        WestQuicksinkMaritime,   // GBU-31Q Quicksink (2,000 lb anti-ship moving-warship JDAM)
        WestSiawStandIn,         // ARAD-187 SiAW (F-35 bay Mach 3.8+ stand-in SEAD/DEAD + mmW)
        WestPoweredJdam,         // PAB-250P Powered-JDAM (85 km mini-turbojet stand-off glide)
        WestSdb1Glide,           // PAB-110 SDB-I (55 km high-L/D flat glide + roof plunge)
        WestGbu72Penetrator,     // GPO-2200P GBU-72 (5,000 lb deep-earth bunker buster)
        WestPavewayLaser,        // PAB-500L Paveway-III (low-level lifting-wing laser penetrator)
        WestPeregrineSacm,       // AAM-38 Peregrine (half-size high-density BVR + hard-kill proxy)
        WestAflrwUltra,          // AAM-90 Longshot (190 km stratospheric Mach 5.5 extreme-range A2A)
        WestAim9xBlk3,           // IRM-S11 Sidearm-III (24 km lofting LOAL IIR + anti-missile proxy)
        WestMakoHypersonic,      // AHM-7 Mako (F-35 bay Mach 5.2+ depressed hypersonic spear)
        WestB83Strategic,        // GPO-N83 Megaton (high-yield strategic nuclear gravity bomb)
        // Armory East Gap Expansion — China PLAAF / PLANAF / Helo / 2025 Parade (21)
        EastJl1NuclearAlbm,      // ALBM-1 JingLei (250kt nuclear strategic ALBM + 10 ECM bursts)
        EastYj21Asbm,            // AShM-321 Eagle-21 (Mach 7+ air-launched anti-ship ballistic missile)
        EastYj17Waverider,       // AGV-17 Waverider (triangular HGV lifting-body skip-glide + ECM)
        EastYj19Scramjet,        // AHM-19 Scramjet (Mach 5.5 air-breathing hypersonic cruise)
        EastYj20Biconical,       // AGV-20 Biconical (stacked biconical MaRV hypersonic penetrator)
        EastYj15Ramjet,          // AShM-215 Carrier-Ram (Mach 2.8 hi-lo carrier ramjet AShM)
        EastYj12HeavyRamjet,     // AShM-312 Condor (Mach 3.5 quad-intake heavy hi-lo ramjet AShM)
        EastCm400Aeroballistic,  // AGM-400 Meteor-S (Mach 4.2 tactical aeroballistic ship/SAM killer)
        EastAkd10Laser,          // AGM-110 Blue-Arrow (Z-10/Z-21 SAL Hellfire-class ATGM)
        EastAkd9Light,           // AGM-109 Dart-9 (Z-19/Z-9 lightweight flat laser ATGM)
        EastBa21DualMode,        // AGM-121 Sky-Arrow (18 km dual-mode mmW+SAL fire-and-forget ATGM)
        EastCm502Mitl,           // AGM-502 Skylark (30 km helo MITL EO standoff missile)
        EastTy90HeloAam,         // IRM-90 Sky-Swallow (purpose-built helo AAM + 18 m rod proxy)
        EastYj9LightAshm,        // AShM-9 Sea-Dart (25 km naval helo wave-skimming AShM)
        EastCj20Cruise,          // ALM-C200 Long-Sword (175 km H-6K strategic conventional ALCM)
        EastCj20Nuke,            // ALND-20 Long-Sword-N (200kt stealth nuclear ALCM + 8 ECM)
        EastKd63Mitl,            // ALM-C630 Hawk-Eye (130 km H-6K heavy MITL EO standoff missile)
        EastGb1000Penetrator,    // GPO-1000GK Cloud-Arrow (1,000 kg heavy glide penetrator)
        EastPl16BayBvr,          // AAM-38 Razor (PL-16 folded-fin 6-pack bay dual-pulse BVR)
        EastEwDecoy,             // ALM-D80 Mirage (15 km DRFM Chinese stand-in EW jammer decoy)
        EastCh901Loiter,         // AUM-901 Swarm-Bee (40 km anti-radar/armor loitering drone + MITL)
    }

    internal sealed class IrCcmSpec
    {
        internal readonly float BaseRejection;        // IRSeeker.flareRejectionBase
        internal readonly float ExtraRejection;       // IRSeeker.flareRejectionExtra (ramps up in terminal flight)
        internal readonly float RampStart;            // IRSeeker.extraRejectionStartTime (s)
        internal readonly float RampEnd;              // IRSeeker.extraRejectionEndTime (s)
        internal readonly float DazzleDecay;          // Per-second IFOV dazzle clearance
        internal readonly float BgRejection;          // 0..1 sun & sky background glare rejection
        internal readonly bool ImagingFpa;            // Multi-pixel FPA close-in spatial gate + skin-heat floor
        internal readonly bool FlareBlanking;         // Refuses to snap onto decelerating flares; coasts & re-acquires
        internal readonly bool LoalDatalink;          // 2-way LOAL datalink steering & post-blank re-acquisition
        internal readonly float PosError;             // IRSeeker.positionalError (m)
        internal readonly float DriftRate;            // IRSeeker.driftRate (m/s during coast)
        internal readonly bool StealthNoWarn;         // Passive-IR ambush with no missile-launch warning

        internal IrCcmSpec(
            float baseRej, float extraRej, float rampStart, float rampEnd,
            float dazzleDecay, float bgRej, bool imagingFpa, bool flareBlanking, bool loalDatalink,
            float posError, float driftRate, bool stealthNoWarn = false)
        {
            BaseRejection = baseRej;
            ExtraRejection = extraRej;
            RampStart = rampStart;
            RampEnd = rampEnd;
            DazzleDecay = dazzleDecay;
            BgRejection = bgRej;
            ImagingFpa = imagingFpa;
            FlareBlanking = flareBlanking;
            LoalDatalink = loalDatalink;
            PosError = posError;
            DriftRate = driftRate;
            StealthNoWarn = stealthNoWarn;
        }
    }

    internal sealed class ArhEccmSpec
    {
        internal readonly bool HomeOnJam;             // ARHSeeker.homeOnJam
        internal readonly bool PassiveHoj;            // True passive HOJ against RadarJammer (ecmIntensity) & JammingPod
        internal readonly float ChaffRejection;       // 0..1 Doppler velocity-gate + monopulse chaff discrimination
        internal readonly float JamRejection;         // 0..1 LPI freq-hop + sidelobe blanking + DRFM jammer rejection
        internal readonly bool TwoWayDatalink;        // Resilient 2-way mid-course datalink handoff
        internal readonly float DualModeIrRange;      // >0: passive terminal IIR backup range (m) under total RF blackout
        internal readonly float JamTolerance;         // ARHSeeker.jamTolerance
        internal readonly float LockPerseverance;     // ARHSeeker.lockPerseverance (s)
        internal readonly float HomingLockDelay;      // ARHSeeker.homingLockDelay (s)
        internal readonly float DatalinkError;        // ARHSeeker.datalinkPositionalError (m)
        internal readonly float MinReacquireRange;    // ARHSeeker.minReacquireRange (m)
        internal readonly float MaxSignal;            // RadarParams.maxSignal (GaN AESA burn-through power)
        internal readonly float MinSignal;            // RadarParams.minSignal (stealth sensitivity floor)
        internal readonly float ClutterFactor;        // RadarParams.clutterFactor (STAP look-down clutter rejection)
        internal readonly float DopplerFactor;        // RadarParams.dopplerFactor (closing-rate SNR boost)
        internal readonly float MinTerminalRange;     // >0 ensures ARHSeeker.terminalRange >= value
        internal readonly float MinRadarRange;        // >0 ensures radarParameters.maxRange >= value

        internal ArhEccmSpec(
            bool homeOnJam, bool passiveHoj, float chaffRej, float jamRej,
            bool twoWayDl, float dualModeIrRange,
            float jamTol, float lockPersev, float homingLockDelay, float dlError, float minReacq,
            float maxSig, float minSig, float clutter, float doppler,
            float minTermRange = 0f, float minRadarRange = 0f)
        {
            HomeOnJam = homeOnJam;
            PassiveHoj = passiveHoj;
            ChaffRejection = chaffRej;
            JamRejection = jamRej;
            TwoWayDatalink = twoWayDl;
            DualModeIrRange = dualModeIrRange;
            JamTolerance = jamTol;
            LockPerseverance = lockPersev;
            HomingLockDelay = homingLockDelay;
            DatalinkError = dlError;
            MinReacquireRange = minReacq;
            MaxSignal = maxSig;
            MinSignal = minSig;
            ClutterFactor = clutter;
            DopplerFactor = doppler;
            MinTerminalRange = minTermRange;
            MinRadarRange = minRadarRange;
        }
    }

    internal sealed class FlightProfileSpec
    {
        internal readonly FlightArchetype Archetype;
        internal readonly float FlareRejection;      // IRSeeker floor (>0)
        internal readonly float TvcSnapSeconds;      // IR off-rail snap duration
        internal readonly float TvcTorqueBoost;      // Multiplier during snap
        internal readonly float LoftMinRange;        // Minimum launch range to engage loft (m)
        internal readonly float LoftMaxOffset;       // Maximum vertical loft offset (m)
        internal readonly float LoftHandoffRange;    // Distance where loft fades to 0 (m)
        internal readonly bool CloseRangeEccm;       // Exempt from <5 km ECM reacquisition veto
        internal readonly bool DualPulseKick;        // Second-pulse terminal energy kick
        internal readonly float DualPulseRange;      // Slant distance to trigger second pulse (m)
        internal readonly float CruiseAgl;           // Desired cruise altitude above target/ground (m)
        internal readonly float TerminalDiveRange;   // Distance to enter steep dive / pop-up (m)
        internal readonly float PopUpHeight;         // Terminal pop-up apex (m)
        internal readonly float WeaveAmplitude;      // Lateral weave meters
        internal readonly float WeaveFrequency;      // Radians/s
        internal readonly float SprintTopSpeed;      // Terminal supersonic sprint m/s (Manta)
        internal readonly float GlideSlopeBias;      // Optimal glide pitch factor
        internal readonly float ProxyAirRadius;      // Proximity detonation radius vs Aircraft (m)
        internal readonly IrCcmSpec IrCcm;           // Authentic multi-layer IRCCM profile (optional)
        internal readonly ArhEccmSpec ArhEccm;       // Authentic multi-layer ECCM / AESA profile (optional)

        internal FlightProfileSpec(
            FlightArchetype archetype,
            float flareRejection = 0f, float tvcSnapSeconds = 0f, float tvcTorqueBoost = 1f,
            float loftMinRange = 0f, float loftMaxOffset = 0f, float loftHandoffRange = 0f,
            bool closeRangeEccm = false, bool dualPulseKick = false, float dualPulseRange = 0f,
            float cruiseAgl = 0f, float terminalDiveRange = 0f, float popUpHeight = 0f,
            float weaveAmplitude = 0f, float weaveFrequency = 0f, float sprintTopSpeed = 0f,
            float glideSlopeBias = 0f, float proxyAirRadius = 0f,
            IrCcmSpec irCcm = null, ArhEccmSpec arhEccm = null)
        {
            Archetype = archetype;
            FlareRejection = irCcm != null ? Math.Max(flareRejection, irCcm.BaseRejection) : flareRejection;
            TvcSnapSeconds = tvcSnapSeconds;
            TvcTorqueBoost = tvcTorqueBoost;
            LoftMinRange = loftMinRange;
            LoftMaxOffset = loftMaxOffset;
            LoftHandoffRange = loftHandoffRange;
            CloseRangeEccm = closeRangeEccm;
            DualPulseKick = dualPulseKick;
            DualPulseRange = dualPulseRange;
            CruiseAgl = cruiseAgl;
            TerminalDiveRange = terminalDiveRange;
            PopUpHeight = popUpHeight;
            WeaveAmplitude = weaveAmplitude;
            WeaveFrequency = weaveFrequency;
            SprintTopSpeed = sprintTopSpeed;
            GlideSlopeBias = glideSlopeBias;
            ProxyAirRadius = proxyAirRadius;
            IrCcm = irCcm;
            ArhEccm = arhEccm;
        }
    }

    // Pure, deterministic flight math shared by the runtime and offline unit tests.
    public static class ArmoryFlightProfiles
    {
        internal static readonly Dictionary<string, FlightProfileSpec> ByUnitKey = new Dictionary<string, FlightProfileSpec>(StringComparer.Ordinal)
        {
            // ---- Core Armory ----
            ["TU160_ALBM"] = new FlightProfileSpec(FlightArchetype.RamrodBallistic),
            ["TU160_ALBM_N20"] = new FlightProfileSpec(FlightArchetype.RamrodBallistic),
            ["TU160_HGV"] = new FlightProfileSpec(FlightArchetype.SkewerBoostGlide),
            ["TU160_ARMB"] = new FlightProfileSpec(FlightArchetype.CoreBodkinSead, loftMinRange: 18000f, loftMaxOffset: 10000f, loftHandoffRange: 11000f),
            ["TU160_MIRV"] = new FlightProfileSpec(FlightArchetype.CoreHarrowMirv),
            ["TU160_MIRV_N1"] = new FlightProfileSpec(FlightArchetype.CoreHarrowMirv),
            ["SU35_R37M"] = new FlightProfileSpec(FlightArchetype.LongbowVlraam, loftMinRange: 50000f, loftMaxOffset: 60000f, loftHandoffRange: 30000f, closeRangeEccm: true,
                arhEccm: new ArhEccmSpec(true, true, 0.80f, 0.76f, true, 0f, 0.95f, 14f, 0.20f, 30f, 75f, 16.0f, 0.26f, 0.024f, 0.095f, 30000f, 40000f)),
            ["MR35_AAM58"] = new FlightProfileSpec(FlightArchetype.LongbowVlraam, loftMinRange: 50000f, loftMaxOffset: 60000f, loftHandoffRange: 30000f, closeRangeEccm: true,
                arhEccm: new ArhEccmSpec(true, true, 0.80f, 0.76f, true, 0f, 0.95f, 14f, 0.20f, 30f, 75f, 16.0f, 0.26f, 0.024f, 0.095f, 30000f, 40000f)),
            ["STU53_AAM58"] = new FlightProfileSpec(FlightArchetype.LongbowVlraam, loftMinRange: 50000f, loftMaxOffset: 60000f, loftHandoffRange: 30000f, closeRangeEccm: true,
                arhEccm: new ArhEccmSpec(true, true, 0.80f, 0.76f, true, 0f, 0.95f, 14f, 0.20f, 30f, 75f, 16.0f, 0.26f, 0.024f, 0.095f, 30000f, 40000f)),
            // MIG31BM_R37M keeps loftMinRange=0 so MiG-31BM's own RangeLoft handles its loft without double-lofting, while gaining full Tier 3.5 ECCM/HOJ!
            ["MIG31BM_R37M"] = new FlightProfileSpec(FlightArchetype.LongbowVlraam, loftMinRange: 0f, closeRangeEccm: true,
                arhEccm: new ArhEccmSpec(true, true, 0.80f, 0.76f, true, 0f, 0.95f, 14f, 0.20f, 30f, 75f, 16.0f, 0.26f, 0.024f, 0.095f, 30000f, 40000f)),
            ["ARMORY_R77M"] = new FlightProfileSpec(FlightArchetype.CoreGlaiveMAesa, loftMinRange: 20000f, loftMaxOffset: 13500f, loftHandoffRange: 13000f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 18000f,
                arhEccm: new ArhEccmSpec(true, true, 0.80f, 0.74f, true, 0f, 0.94f, 10f, 0.20f, 32f, 75f, 13.5f, 0.28f, 0.025f, 0.095f, 24000f, 34000f)),
            ["SU35_R771"] = new FlightProfileSpec(FlightArchetype.CoreGlaiveArh,
                arhEccm: new ArhEccmSpec(false, false, 0.20f, 0.15f, false, 0f, 0.85f, 3.5f, 0.50f, 180f, 250f, 5.0f, 0.48f, 0.075f, 0.080f)),
            ["MR35_AAM31"] = new FlightProfileSpec(FlightArchetype.CoreGlaiveArh,
                arhEccm: new ArhEccmSpec(false, false, 0.20f, 0.15f, false, 0f, 0.85f, 3.5f, 0.50f, 180f, 250f, 5.0f, 0.48f, 0.075f, 0.080f)),
            ["STU53_AAM31"] = new FlightProfileSpec(FlightArchetype.CoreGlaiveArh,
                arhEccm: new ArhEccmSpec(false, false, 0.20f, 0.15f, false, 0f, 0.85f, 3.5f, 0.50f, 180f, 250f, 5.0f, 0.48f, 0.075f, 0.080f)),
            ["MIG31BM_R771"] = new FlightProfileSpec(FlightArchetype.CoreGlaiveArh,
                arhEccm: new ArhEccmSpec(false, false, 0.20f, 0.15f, false, 0f, 0.85f, 3.5f, 0.50f, 180f, 250f, 5.0f, 0.48f, 0.075f, 0.080f)),
            ["MR35_IRMS4"] = new FlightProfileSpec(FlightArchetype.FangIrccm, flareRejection: 27f,
                irCcm: new IrCcmSpec(27f, 14f, 2.0f, 6.5f, 0.42f, 0.65f, false, true, false, 1.4f, 70f)),
            ["STU53_IRMS4"] = new FlightProfileSpec(FlightArchetype.FangIrccm, flareRejection: 27f,
                irCcm: new IrCcmSpec(27f, 14f, 2.0f, 6.5f, 0.42f, 0.65f, false, true, false, 1.4f, 70f)),
            ["SU35_R74"] = new FlightProfileSpec(FlightArchetype.FangIrccm, flareRejection: 27f,
                irCcm: new IrCcmSpec(27f, 14f, 2.0f, 6.5f, 0.42f, 0.65f, false, true, false, 1.4f, 70f)),
            ["MIG31BM_R74"] = new FlightProfileSpec(FlightArchetype.FangIrccm, flareRejection: 27f,
                irCcm: new IrCcmSpec(27f, 14f, 2.0f, 6.5f, 0.42f, 0.65f, false, true, false, 1.4f, 70f)),

            // ---- Armory North (5 helicopter weapons) ----
            ["ARMORY_NORTH_SPINDLE_UNIT"] = new FlightProfileSpec(FlightArchetype.NorthAtakaFlat, cruiseAgl: 10f, terminalDiveRange: 800f, proxyAirRadius: 11f),
            ["ARMORY_NORTH_BELLTHORN_UNIT"] = new FlightProfileSpec(FlightArchetype.NorthKhrizantemaDual, cruiseAgl: 75f, terminalDiveRange: 1500f, popUpHeight: 240f),
            ["ARMORY_NORTH_LODESTAR_UNIT"] = new FlightProfileSpec(FlightArchetype.NorthLmurMitl, cruiseAgl: 280f, terminalDiveRange: 1650f),
            ["ARMORY_NORTH_WHORL_UNIT"] = new FlightProfileSpec(FlightArchetype.NorthVikhrSpiral, weaveAmplitude: 14f, weaveFrequency: 5.2f, terminalDiveRange: 750f, proxyAirRadius: 11f),
            ["ARMORY_NORTH_MIDGE_UNIT"] = new FlightProfileSpec(FlightArchetype.NorthVerbaIr, flareRejection: 18f, tvcSnapSeconds: 1.4f, tvcTorqueBoost: 1.35f,
                irCcm: new IrCcmSpec(18f, 10f, 2.0f, 6.0f, 0.25f, 0.60f, false, false, false, 1.0f, 85f)),

            // ---- Armory East IR AAMs (7) ----
            ["ARMORY_J20_WREN_UNIT"] = new FlightProfileSpec(FlightArchetype.EastIrHobsTvc, flareRejection: 28f, tvcSnapSeconds: 1.8f, tvcTorqueBoost: 1.40f,
                irCcm: new IrCcmSpec(28f, 16f, 1.8f, 6.0f, 0.55f, 0.75f, true, true, true, 1.0f, 50f)),
            ["J35_Kite"] = new FlightProfileSpec(FlightArchetype.EastIrHobsTvc, flareRejection: 30f, tvcSnapSeconds: 1.7f, tvcTorqueBoost: 1.35f,
                irCcm: new IrCcmSpec(30f, 18f, 1.8f, 6.0f, 0.58f, 0.76f, true, true, true, 1.0f, 48f)),
            ["ARMORY_EAST_LARK_UNIT"] = new FlightProfileSpec(FlightArchetype.EastIrDogfight, flareRejection: 10f, tvcSnapSeconds: 1.1f, tvcTorqueBoost: 1.22f,
                irCcm: new IrCcmSpec(10f, 2f, 5.0f, 10.0f, 0.0f, 0.0f, false, false, false, 3.0f, 180f)),
            ["ARMORY_EAST_SWIFT_UNIT"] = new FlightProfileSpec(FlightArchetype.EastIrSprint, flareRejection: 18f, tvcSnapSeconds: 1.2f, tvcTorqueBoost: 1.25f,
                irCcm: new IrCcmSpec(18f, 6f, 3.0f, 7.5f, 0.15f, 0.40f, false, false, false, 2.2f, 120f)),
            ["ARMORY_J20_RILL_UNIT"] = new FlightProfileSpec(FlightArchetype.EastIrMediumLoft, flareRejection: 28f, loftMinRange: 11000f, loftMaxOffset: 3200f, loftHandoffRange: 5500f,
                irCcm: new IrCcmSpec(28f, 16f, 2.0f, 6.5f, 0.55f, 0.75f, true, true, true, 1.1f, 52f, stealthNoWarn: true)),
            ["ARMORY_EAST_COMET_UNIT"] = new FlightProfileSpec(FlightArchetype.EastIrMediumLoft, flareRejection: 16f, loftMinRange: 10000f, loftMaxOffset: 2600f, loftHandoffRange: 5000f,
                irCcm: new IrCcmSpec(16f, 6f, 3.0f, 7.5f, 0.15f, 0.40f, false, false, false, 2.2f, 120f)),
            ["ARMORY_EAST_FINCH_UNIT"] = new FlightProfileSpec(FlightArchetype.EastIrMediumLoft, flareRejection: 19f, tvcSnapSeconds: 1.0f, tvcTorqueBoost: 1.18f, loftMinRange: 9500f, loftMaxOffset: 2200f, loftHandoffRange: 4500f,
                irCcm: new IrCcmSpec(19f, 8f, 3.0f, 7.5f, 0.18f, 0.45f, false, false, false, 2.0f, 110f)),

            // ---- Armory East ARH AAMs (7) ----
            ["ARMORY_J20_CIRRUS_UNIT"] = new FlightProfileSpec(FlightArchetype.EastArhDualPulse, loftMinRange: 20000f, loftMaxOffset: 15000f, loftHandoffRange: 13000f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 18000f,
                arhEccm: new ArhEccmSpec(true, true, 0.80f, 0.74f, true, 0f, 0.94f, 10f, 0.20f, 32f, 75f, 13.5f, 0.28f, 0.025f, 0.095f, 24000f, 34000f)),
            ["J35_Torrent"] = new FlightProfileSpec(FlightArchetype.EastArhDualPulse, loftMinRange: 19000f, loftMaxOffset: 14000f, loftHandoffRange: 12500f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 17000f,
                arhEccm: new ArhEccmSpec(true, true, 0.78f, 0.72f, true, 0f, 0.93f, 10f, 0.22f, 35f, 80f, 13.0f, 0.29f, 0.026f, 0.094f, 24000f, 34000f)),
            ["J35_Tempest"] = new FlightProfileSpec(FlightArchetype.EastArhVlraam, loftMinRange: 45000f, loftMaxOffset: 52000f, loftHandoffRange: 28000f, closeRangeEccm: true,
                arhEccm: new ArhEccmSpec(true, true, 0.88f, 0.84f, true, 5500f, 0.97f, 16f, 0.15f, 22f, 50f, 17.5f, 0.22f, 0.018f, 0.100f, 36000f, 48000f)),
            ["ARMORY_J20_AURORA_UNIT"] = new FlightProfileSpec(FlightArchetype.EastArhRamjet, loftMinRange: 26000f, loftMaxOffset: 18000f, loftHandoffRange: 15500f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 22000f, sprintTopSpeed: 1650f,
                arhEccm: new ArhEccmSpec(true, true, 0.88f, 0.83f, true, 5000f, 0.97f, 14f, 0.16f, 25f, 50f, 17.0f, 0.22f, 0.018f, 0.100f, 32000f, 44000f)),
            ["ARMORY_EAST_NIMBUS_UNIT"] = new FlightProfileSpec(FlightArchetype.EastArhRamjet, loftMinRange: 26000f, loftMaxOffset: 18000f, loftHandoffRange: 15500f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 22000f, sprintTopSpeed: 1600f,
                arhEccm: new ArhEccmSpec(true, true, 0.86f, 0.80f, true, 4500f, 0.96f, 12f, 0.18f, 28f, 60f, 16.0f, 0.24f, 0.020f, 0.098f, 32000f, 44000f)),
            ["ARMORY_EAST_SQUALL_UNIT"] = new FlightProfileSpec(FlightArchetype.EastArhMedium, loftMinRange: 18000f, loftMaxOffset: 9500f, loftHandoffRange: 11000f,
                arhEccm: new ArhEccmSpec(false, false, 0.00f, 0.00f, false, 0f, 0.85f, 3.0f, 0.50f, 200f, 250f, 4.0f, 0.50f, 0.080f, 0.080f)),
            ["ARMORY_EAST_VEGA_UNIT"] = new FlightProfileSpec(FlightArchetype.EastArhMedium, loftMinRange: 18000f, loftMaxOffset: 12000f, loftHandoffRange: 11500f, closeRangeEccm: true,
                arhEccm: new ArhEccmSpec(true, false, 0.45f, 0.38f, false, 0f, 0.88f, 5.0f, 0.40f, 110f, 180f, 7.5f, 0.42f, 0.055f, 0.085f)),

            // ---- Armory East Strike / ARM / Cruise / AShM (7) ----
            ["ARMORY_J20_PETREL_UNIT"] = new FlightProfileSpec(FlightArchetype.EastAgmStandOff, cruiseAgl: 1800f, terminalDiveRange: 3400f),
            ["ARMORY_EAST_HERON_UNIT"] = new FlightProfileSpec(FlightArchetype.EastAgmTopAttack, cruiseAgl: 1100f, terminalDiveRange: 2600f, popUpHeight: 420f),
            ["ARMORY_EAST_GREBE_UNIT"] = new FlightProfileSpec(FlightArchetype.EastAgmLowSprint, cruiseAgl: 160f, terminalDiveRange: 1800f),
            ["ARMORY_EAST_IBIS_UNIT"] = new FlightProfileSpec(FlightArchetype.EastArmSead, loftMinRange: 14000f, loftMaxOffset: 11000f, loftHandoffRange: 9000f),
            ["J35_Osprey"] = new FlightProfileSpec(FlightArchetype.EastCruiseStealth, cruiseAgl: 20f, terminalDiveRange: 2100f, popUpHeight: 160f, weaveAmplitude: 240f, weaveFrequency: 1.15f),
            ["ARMORY_EAST_MANTA_UNIT"] = new FlightProfileSpec(FlightArchetype.EastAshmSupersonicSprint, cruiseAgl: 8f, terminalDiveRange: 10000f, weaveAmplitude: 380f, weaveFrequency: 1.55f, sprintTopSpeed: 690f),
            ["ARMORY_EAST_CORMORANT_UNIT"] = new FlightProfileSpec(FlightArchetype.EastAshmPopUp, cruiseAgl: 6f, terminalDiveRange: 2400f, popUpHeight: 155f),

            // ---- Armory East Glide & Precision Bombs (6) ----
            ["ARMORY_J20_TERN_UNIT"] = new FlightProfileSpec(FlightArchetype.EastGlidePlunge, terminalDiveRange: 1800f, glideSlopeBias: 0.14f),
            ["J35_Kestrel"] = new FlightProfileSpec(FlightArchetype.EastGlidePlunge, terminalDiveRange: 2200f, glideSlopeBias: 0.15f),
            ["ARMORY_EAST_PEARL_UNIT"] = new FlightProfileSpec(FlightArchetype.EastGlidePlunge, terminalDiveRange: 1700f, glideSlopeBias: 0.13f),
            ["ARMORY_EAST_FIREFLY_UNIT"] = new FlightProfileSpec(FlightArchetype.EastGlidePlunge, terminalDiveRange: 1600f, glideSlopeBias: 0.17f),
            ["ARMORY_EAST_LOTUS_UNIT"] = new FlightProfileSpec(FlightArchetype.EastGlideDispenser, terminalDiveRange: 2700f, popUpHeight: 380f, glideSlopeBias: 0.14f),
            ["ARMORY_EAST_PEBBLE_UNIT"] = new FlightProfileSpec(FlightArchetype.EastBombBallistic),

            // ---- Armory West — B-21 Raider / B-52 / F-15EX (16) ----
            ["ARMORY_WEST_SIDEARM_UNIT"] = new FlightProfileSpec(FlightArchetype.WestAim9xLoal, flareRejection: 30f, tvcSnapSeconds: 1.1f, tvcTorqueBoost: 1.16f,
                irCcm: new IrCcmSpec(30f, 18f, 1.8f, 6.0f, 0.58f, 0.76f, true, true, true, 1.0f, 48f)),
            ["ARMORY_WEST_LANCER_UNIT"] = new FlightProfileSpec(FlightArchetype.WestAmraamD3, loftMinRange: 18000f, loftMaxOffset: 7500f, loftHandoffRange: 11000f, closeRangeEccm: true,
                arhEccm: new ArhEccmSpec(true, true, 0.74f, 0.72f, true, 0f, 0.93f, 9.0f, 0.24f, 38f, 90f, 12.0f, 0.31f, 0.032f, 0.092f, 20000f, 28000f)),
            ["ARMORY_WEST_JAVELIN_UNIT"] = new FlightProfileSpec(FlightArchetype.WestJatmDualPulse, loftMinRange: 24000f, loftMaxOffset: 13500f, loftHandoffRange: 14000f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 20000f,
                arhEccm: new ArhEccmSpec(true, true, 0.88f, 0.84f, true, 5000f, 0.97f, 14f, 0.14f, 22f, 50f, 16.5f, 0.22f, 0.016f, 0.100f, 28000f, 38000f)),
            ["ARMORY_WEST_GUNSLINGER_UNIT"] = new FlightProfileSpec(FlightArchetype.WestSm6Vlraam, loftMinRange: 32000f, loftMaxOffset: 24000f, loftHandoffRange: 18000f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 26000f,
                arhEccm: new ArhEccmSpec(true, true, 0.86f, 0.84f, true, 0f, 0.97f, 14f, 0.18f, 25f, 60f, 18.0f, 0.24f, 0.020f, 0.098f, 36000f, 48000f)),
            ["ARMORY_WEST_SHRIKE_UNIT"] = new FlightProfileSpec(FlightArchetype.WestAargmEr, loftMinRange: 12000f, loftMaxOffset: 14000f, loftHandoffRange: 8500f, weaveAmplitude: 140f, weaveFrequency: 1.9f),
            ["ARMORY_WEST_SPECTRE_UNIT"] = new FlightProfileSpec(FlightArchetype.WestJassmStealth, cruiseAgl: 18f, terminalDiveRange: 2400f, popUpHeight: 185f, weaveAmplitude: 260f, weaveFrequency: 1.25f),
            ["ARMORY_WEST_SEAWRAITH_UNIT"] = new FlightProfileSpec(FlightArchetype.WestLrasmAutonomous, cruiseAgl: 6f, terminalDiveRange: 6500f, popUpHeight: 65f, weaveAmplitude: 310f, weaveFrequency: 1.40f),
            ["ARMORY_WEST_SENTINEL_UNIT"] = new FlightProfileSpec(FlightArchetype.WestLrsoNuclear, cruiseAgl: 22f, terminalDiveRange: 2600f, popUpHeight: 320f, weaveAmplitude: 220f, weaveFrequency: 1.05f),
            ["ARMORY_WEST_PHANTOM_UNIT"] = new FlightProfileSpec(FlightArchetype.WestMaldDecoy, cruiseAgl: 450f, terminalDiveRange: 7500f, weaveAmplitude: 2600f, weaveFrequency: 0.085f),
            ["ARMORY_WEST_ARROWHEAD_UNIT"] = new FlightProfileSpec(FlightArchetype.WestArrwBoostGlide),
            ["ARMORY_WEST_SCRAMJET_UNIT"] = new FlightProfileSpec(FlightArchetype.WestHacmScramjet, cruiseAgl: 9200f, terminalDiveRange: 5500f, weaveAmplitude: 520f, weaveFrequency: 1.15f, sprintTopSpeed: 1580f),
            ["ARMORY_WEST_HAMMERHEAD_UNIT"] = new FlightProfileSpec(FlightArchetype.WestMopPenetrator, terminalDiveRange: 2200f, glideSlopeBias: 0.08f),
            ["ARMORY_WEST_VALKYRIE_UNIT"] = new FlightProfileSpec(FlightArchetype.WestB61Guided, popUpHeight: 180f, glideSlopeBias: 0.11f),
            ["ARMORY_WEST_STORMBREAKER_UNIT"] = new FlightProfileSpec(FlightArchetype.WestSdb2TriMode, terminalDiveRange: 1600f, glideSlopeBias: 0.19f),
            ["ARMORY_WEST_GLIDEDART_UNIT"] = new FlightProfileSpec(FlightArchetype.WestJsowEr, cruiseAgl: 320f, terminalDiveRange: 2400f, sprintTopSpeed: 245f, glideSlopeBias: 0.16f),
            ["ARMORY_WEST_HAILSTORM_UNIT"] = new FlightProfileSpec(FlightArchetype.WestCbu105Wcmd, terminalDiveRange: 1800f, popUpHeight: 650f, glideSlopeBias: 0.10f),

            // ---- Armory Europe — MBDA / Diehl / Saab / Kongsberg / Safran (18) ----
            ["ARMORY_EURO_METEOR_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroMeteorRamjet, loftMinRange: 20000f, loftMaxOffset: 14000f, loftHandoffRange: 14000f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 22000f, sprintTopSpeed: 1540f,
                arhEccm: new ArhEccmSpec(true, true, 0.88f, 0.84f, true, 0f, 0.97f, 14f, 0.15f, 22f, 50f, 17.0f, 0.23f, 0.016f, 0.100f, 30000f, 42000f)),
            ["ARMORY_EURO_IRIST_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroIrisTHobs, flareRejection: 36f, tvcSnapSeconds: 1.25f, tvcTorqueBoost: 1.18f, proxyAirRadius: 18f,
                irCcm: new IrCcmSpec(36f, 24f, 1.5f, 5.5f, 0.72f, 0.82f, true, true, true, 0.8f, 38f)),
            ["ARMORY_EURO_ASRAAM_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroAsraamSprint, flareRejection: 28f, tvcSnapSeconds: 0.85f, tvcTorqueBoost: 1.14f, loftMinRange: 10000f, loftMaxOffset: 2200f, loftHandoffRange: 4800f,
                irCcm: new IrCcmSpec(28f, 18f, 1.8f, 6.0f, 0.56f, 0.75f, true, true, true, 1.0f, 50f)),
            ["ARMORY_EURO_MICA_RF_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroMicaRfTvc, tvcSnapSeconds: 1.15f, tvcTorqueBoost: 1.16f, loftMinRange: 16000f, loftMaxOffset: 8500f, loftHandoffRange: 10000f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 16000f,
                arhEccm: new ArhEccmSpec(true, true, 0.82f, 0.76f, true, 0f, 0.95f, 10f, 0.18f, 30f, 65f, 14.0f, 0.26f, 0.022f, 0.096f, 22000f, 32000f)),
            ["ARMORY_EURO_MICA_IR_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroMicaIrSilent, flareRejection: 34f, tvcSnapSeconds: 1.15f, tvcTorqueBoost: 1.16f, loftMinRange: 10000f, loftMaxOffset: 3400f, loftHandoffRange: 5500f,
                irCcm: new IrCcmSpec(34f, 22f, 1.8f, 6.0f, 0.68f, 0.80f, true, true, true, 0.9f, 42f, stealthNoWarn: true)),
            ["ARMORY_EURO_BRIMSTONE_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroBrimstoneSalvo, cruiseAgl: 95f, terminalDiveRange: 1400f, popUpHeight: 195f),
            ["ARMORY_EURO_SPEAR3_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroSpear3MiniCruise, cruiseAgl: 140f, terminalDiveRange: 2200f, weaveAmplitude: 180f, weaveFrequency: 1.35f, sprintTopSpeed: 285f),
            ["ARMORY_EURO_HAMMER_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroAasmHammer, cruiseAgl: 1600f, terminalDiveRange: 2100f, sprintTopSpeed: 380f, glideSlopeBias: 0.14f),
            ["ARMORY_EURO_SPEAR_EW_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroSpearEwJammer, cruiseAgl: 500f, terminalDiveRange: 7500f, weaveAmplitude: 2400f, weaveFrequency: 0.095f),
            ["ARMORY_EURO_SCALP_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroScalpBroach, cruiseAgl: 18f, terminalDiveRange: 2500f, popUpHeight: 210f, weaveAmplitude: 250f, weaveFrequency: 1.20f),
            ["ARMORY_EURO_TAURUS_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroTaurusMephisto, cruiseAgl: 16f, terminalDiveRange: 2800f, popUpHeight: 260f, weaveAmplitude: 280f, weaveFrequency: 1.28f),
            ["ARMORY_EURO_ALARM_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroAlarmLoiter, loftMinRange: 10000f, loftMaxOffset: 15000f, loftHandoffRange: 7500f, weaveAmplitude: 1100f, weaveFrequency: 0.34f),
            ["ARMORY_EURO_ASMPA_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroAsmpaRamjetNuke, cruiseAgl: 4200f, terminalDiveRange: 11500f, popUpHeight: 260f, weaveAmplitude: 320f, weaveFrequency: 1.05f, sprintTopSpeed: 1050f),
            ["ARMORY_EURO_EXOCET_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroExocetWaveSkim, cruiseAgl: 3.5f, terminalDiveRange: 4500f, sprintTopSpeed: 315f),
            ["ARMORY_EURO_NSM_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroNsmJsmJink, cruiseAgl: 5f, terminalDiveRange: 6800f, popUpHeight: 16f, weaveAmplitude: 340f, weaveFrequency: 1.85f),
            ["ARMORY_EURO_RBS15_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroRbs15Gungnir, cruiseAgl: 6f, terminalDiveRange: 2200f, popUpHeight: 135f, weaveAmplitude: 260f, weaveFrequency: 1.30f),
            ["ARMORY_EURO_AKERON_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroAkeronMitl, cruiseAgl: 160f, terminalDiveRange: 1250f, popUpHeight: 210f),
            ["ARMORY_EURO_MISTRAL_UNIT"] = new FlightProfileSpec(FlightArchetype.EuroMistralAtam, flareRejection: 26f, tvcSnapSeconds: 0.55f, tvcTorqueBoost: 1.05f,
                irCcm: new IrCcmSpec(26f, 14f, 1.5f, 5.0f, 0.45f, 0.70f, true, true, false, 0.9f, 55f)),

            // ---- Armory West Gap Expansion — US Operational & 2026 In-Development (23) ----
            ["ARMORY_WEST_HELLFIRE_R_UNIT"] = new FlightProfileSpec(FlightArchetype.WestHellfireLaser, cruiseAgl: 85f, terminalDiveRange: 1200f, popUpHeight: 140f),
            ["ARMORY_WEST_HELLFIRE_L_UNIT"] = new FlightProfileSpec(FlightArchetype.WestLongbowMmw, cruiseAgl: 95f, terminalDiveRange: 1450f, popUpHeight: 210f),
            ["ARMORY_WEST_JAGM_MR_UNIT"] = new FlightProfileSpec(FlightArchetype.WestJagmMr, cruiseAgl: 160f, terminalDiveRange: 1550f, popUpHeight: 320f, sprintTopSpeed: 480f),
            ["ARMORY_WEST_SPIKE_NLOS_UNIT"] = new FlightProfileSpec(FlightArchetype.WestSpikeNlosMitl, cruiseAgl: 340f, terminalDiveRange: 1700f, popUpHeight: 240f, sprintTopSpeed: 235f),
            ["ARMORY_WEST_APKWS_UNIT"] = new FlightProfileSpec(FlightArchetype.WestApkwsLaser, proxyAirRadius: 14f),
            ["ARMORY_WEST_MAVERICK_UNIT"] = new FlightProfileSpec(FlightArchetype.WestMaverickDirect, cruiseAgl: 120f, terminalDiveRange: 1800f),
            ["ARMORY_WEST_STINGER_UNIT"] = new FlightProfileSpec(FlightArchetype.WestStingerAtas, flareRejection: 22f, tvcSnapSeconds: 0.50f, tvcTorqueBoost: 1.05f, proxyAirRadius: 12f,
                irCcm: new IrCcmSpec(22f, 10f, 2.0f, 6.0f, 0.28f, 0.65f, false, false, false, 1.0f, 85f)),
            ["ARMORY_WEST_ALTIUS_UNIT"] = new FlightProfileSpec(FlightArchetype.WestAltiusLoiter, cruiseAgl: 340f, terminalDiveRange: 4200f, weaveAmplitude: 1300f, weaveFrequency: 0.34f, sprintTopSpeed: 195f),
            ["ARMORY_WEST_RUSTY_DAGGER_UNIT"] = new FlightProfileSpec(FlightArchetype.WestEramCruise, cruiseAgl: 55f, terminalDiveRange: 2200f, popUpHeight: 175f, weaveAmplitude: 210f, weaveFrequency: 1.35f, sprintTopSpeed: 240f),
            ["ARMORY_WEST_BARRACUDA_UNIT"] = new FlightProfileSpec(FlightArchetype.WestBarracudaSwarm, cruiseAgl: 35f, terminalDiveRange: 2200f, popUpHeight: 145f, weaveAmplitude: 240f, weaveFrequency: 1.30f, sprintTopSpeed: 265f),
            ["ARMORY_WEST_SLAM_ER_UNIT"] = new FlightProfileSpec(FlightArchetype.WestSlamErMitl, cruiseAgl: 120f, terminalDiveRange: 2300f, popUpHeight: 185f, sprintTopSpeed: 275f),
            ["ARMORY_WEST_HARPOON_UNIT"] = new FlightProfileSpec(FlightArchetype.WestHarpoonSkim, cruiseAgl: 4.5f, terminalDiveRange: 2300f, popUpHeight: 115f, sprintTopSpeed: 280f),
            ["ARMORY_WEST_QUICKSINK_UNIT"] = new FlightProfileSpec(FlightArchetype.WestQuicksinkMaritime, terminalDiveRange: 1800f, glideSlopeBias: 0.14f),
            ["ARMORY_WEST_SIAW_UNIT"] = new FlightProfileSpec(FlightArchetype.WestSiawStandIn, loftMinRange: 11000f, loftMaxOffset: 13500f, loftHandoffRange: 8000f, weaveAmplitude: 140f, weaveFrequency: 2.0f),
            ["ARMORY_WEST_PJDAM_UNIT"] = new FlightProfileSpec(FlightArchetype.WestPoweredJdam, cruiseAgl: 320f, terminalDiveRange: 2100f, sprintTopSpeed: 235f, glideSlopeBias: 0.15f),
            ["ARMORY_WEST_SDB1_UNIT"] = new FlightProfileSpec(FlightArchetype.WestSdb1Glide, terminalDiveRange: 1500f, glideSlopeBias: 0.21f),
            ["ARMORY_WEST_GBU72_UNIT"] = new FlightProfileSpec(FlightArchetype.WestGbu72Penetrator, terminalDiveRange: 2100f, glideSlopeBias: 0.10f),
            ["ARMORY_WEST_PAVEWAY_UNIT"] = new FlightProfileSpec(FlightArchetype.WestPavewayLaser, terminalDiveRange: 1500f, glideSlopeBias: 0.14f),
            ["ARMORY_WEST_PEREGRINE_UNIT"] = new FlightProfileSpec(FlightArchetype.WestPeregrineSacm, tvcSnapSeconds: 0.85f, tvcTorqueBoost: 1.15f, loftMinRange: 15000f, loftMaxOffset: 7500f, loftHandoffRange: 9500f, closeRangeEccm: true, proxyAirRadius: 22f,
                arhEccm: new ArhEccmSpec(true, true, 0.86f, 0.82f, true, 4500f, 0.96f, 12f, 0.10f, 20f, 40f, 15.0f, 0.24f, 0.016f, 0.100f, 20000f, 28000f)),
            ["ARMORY_WEST_AFLRW_UNIT"] = new FlightProfileSpec(FlightArchetype.WestAflrwUltra, loftMinRange: 30000f, loftMaxOffset: 34000f, loftHandoffRange: 22000f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 30000f, sprintTopSpeed: 1850f,
                arhEccm: new ArhEccmSpec(true, true, 0.90f, 0.85f, true, 6000f, 0.97f, 18f, 0.14f, 20f, 50f, 18.0f, 0.22f, 0.015f, 0.100f, 42000f, 56000f)),
            ["ARMORY_WEST_AIM9X_BLK3_UNIT"] = new FlightProfileSpec(FlightArchetype.WestAim9xBlk3, flareRejection: 36f, tvcSnapSeconds: 1.15f, tvcTorqueBoost: 1.16f, loftMinRange: 10500f, loftMaxOffset: 2400f, loftHandoffRange: 4800f, proxyAirRadius: 16f,
                irCcm: new IrCcmSpec(36f, 24f, 1.5f, 5.5f, 0.72f, 0.82f, true, true, true, 0.8f, 38f)),
            ["ARMORY_WEST_MAKO_UNIT"] = new FlightProfileSpec(FlightArchetype.WestMakoHypersonic, cruiseAgl: 11200f, terminalDiveRange: 6500f, weaveAmplitude: 560f, weaveFrequency: 1.30f, sprintTopSpeed: 1750f),
            ["ARMORY_WEST_B83_UNIT"] = new FlightProfileSpec(FlightArchetype.WestB83Strategic, popUpHeight: 450f, glideSlopeBias: 0.08f),

            // ---- Armory East Gap Expansion — China PLAAF / PLANAF / Helo / 2025 Parade (21) ----
            ["ARMORY_EAST_JL1_UNIT"] = new FlightProfileSpec(FlightArchetype.EastJl1NuclearAlbm, popUpHeight: 380f, sprintTopSpeed: 2450f),
            ["ARMORY_EAST_YJ21_UNIT"] = new FlightProfileSpec(FlightArchetype.EastYj21Asbm, sprintTopSpeed: 2350f),
            ["ARMORY_EAST_YJ17_UNIT"] = new FlightProfileSpec(FlightArchetype.EastYj17Waverider, sprintTopSpeed: 2280f),
            ["ARMORY_EAST_YJ19_UNIT"] = new FlightProfileSpec(FlightArchetype.EastYj19Scramjet, cruiseAgl: 10800f, terminalDiveRange: 6200f, weaveAmplitude: 540f, weaveFrequency: 1.25f, sprintTopSpeed: 1820f),
            ["ARMORY_EAST_YJ20_UNIT"] = new FlightProfileSpec(FlightArchetype.EastYj20Biconical, sprintTopSpeed: 2380f),
            ["ARMORY_EAST_YJ15_UNIT"] = new FlightProfileSpec(FlightArchetype.EastYj15Ramjet, cruiseAgl: 3400f, terminalDiveRange: 14500f, popUpHeight: 18f, weaveAmplitude: 280f, weaveFrequency: 1.35f, sprintTopSpeed: 940f),
            ["ARMORY_EAST_YJ12_UNIT"] = new FlightProfileSpec(FlightArchetype.EastYj12HeavyRamjet, cruiseAgl: 5200f, terminalDiveRange: 18500f, popUpHeight: 14f, weaveAmplitude: 340f, weaveFrequency: 1.50f, sprintTopSpeed: 1160f),
            ["ARMORY_EAST_CM400AKG_UNIT"] = new FlightProfileSpec(FlightArchetype.EastCm400Aeroballistic, cruiseAgl: 13500f, terminalDiveRange: 7500f, weaveAmplitude: 420f, weaveFrequency: 1.40f, sprintTopSpeed: 1380f),
            ["ARMORY_EAST_AKD10_UNIT"] = new FlightProfileSpec(FlightArchetype.EastAkd10Laser, cruiseAgl: 75f, terminalDiveRange: 1100f, popUpHeight: 120f),
            ["ARMORY_EAST_AKD9_UNIT"] = new FlightProfileSpec(FlightArchetype.EastAkd9Light, cruiseAgl: 22f, terminalDiveRange: 750f),
            ["ARMORY_EAST_BA21_UNIT"] = new FlightProfileSpec(FlightArchetype.EastBa21DualMode, cruiseAgl: 160f, terminalDiveRange: 1550f, popUpHeight: 280f, sprintTopSpeed: 490f),
            ["ARMORY_EAST_CM502KG_UNIT"] = new FlightProfileSpec(FlightArchetype.EastCm502Mitl, cruiseAgl: 310f, terminalDiveRange: 1650f, popUpHeight: 230f, sprintTopSpeed: 245f),
            ["ARMORY_EAST_TY90_UNIT"] = new FlightProfileSpec(FlightArchetype.EastTy90HeloAam, flareRejection: 22f, tvcSnapSeconds: 0.55f, tvcTorqueBoost: 1.06f, proxyAirRadius: 18f,
                irCcm: new IrCcmSpec(22f, 10f, 2.0f, 6.0f, 0.28f, 0.55f, false, false, false, 1.0f, 85f)),
            ["ARMORY_EAST_YJ9_UNIT"] = new FlightProfileSpec(FlightArchetype.EastYj9LightAshm, cruiseAgl: 12f, terminalDiveRange: 1600f, sprintTopSpeed: 290f),
            ["ARMORY_EAST_CJ20_UNIT"] = new FlightProfileSpec(FlightArchetype.EastCj20Cruise, cruiseAgl: 20f, terminalDiveRange: 2500f, popUpHeight: 190f, weaveAmplitude: 250f, weaveFrequency: 1.15f, sprintTopSpeed: 285f),
            ["ARMORY_EAST_CJ20N_UNIT"] = new FlightProfileSpec(FlightArchetype.EastCj20Nuke, cruiseAgl: 22f, terminalDiveRange: 2600f, popUpHeight: 340f, weaveAmplitude: 230f, weaveFrequency: 1.10f, sprintTopSpeed: 290f),
            ["ARMORY_EAST_KD63_UNIT"] = new FlightProfileSpec(FlightArchetype.EastKd63Mitl, cruiseAgl: 180f, terminalDiveRange: 2400f, popUpHeight: 190f, sprintTopSpeed: 270f),
            ["ARMORY_EAST_GB1000_UNIT"] = new FlightProfileSpec(FlightArchetype.EastGb1000Penetrator, terminalDiveRange: 2200f, glideSlopeBias: 0.15f),
            ["ARMORY_EAST_PL16_UNIT"] = new FlightProfileSpec(FlightArchetype.EastPl16BayBvr, loftMinRange: 22000f, loftMaxOffset: 12000f, loftHandoffRange: 14500f, closeRangeEccm: true, dualPulseKick: true, dualPulseRange: 22000f, sprintTopSpeed: 1660f,
                arhEccm: new ArhEccmSpec(true, true, 0.88f, 0.82f, true, 4500f, 0.96f, 15f, 0.15f, 25f, 50f, 16.0f, 0.24f, 0.018f, 0.100f, 32000f, 44000f)),
            ["ARMORY_EAST_EAST_EW_UNIT"] = new FlightProfileSpec(FlightArchetype.EastEwDecoy, cruiseAgl: 480f, terminalDiveRange: 7500f, weaveAmplitude: 2500f, weaveFrequency: 0.090f),
            ["ARMORY_EAST_CH901_UNIT"] = new FlightProfileSpec(FlightArchetype.EastCh901Loiter, cruiseAgl: 330f, terminalDiveRange: 4400f, weaveAmplitude: 1350f, weaveFrequency: 0.36f, sprintTopSpeed: 190f),
        };

        internal static bool TryGet(string unitKey, out FlightProfileSpec spec)
        {
            if (string.IsNullOrEmpty(unitKey)) { spec = null; return false; }
            return ByUnitKey.TryGetValue(unitKey, out spec);
        }

        public static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float Smooth(float v) { v = Clamp01(v); return v * v * (3f - 2f * v); }

        // ---- Ramrod (preserved 1.1.0 math) ----
        public static bool LongRamrodArc(float range) => Finite(range) && range >= 70000f;
        public static float RamrodBoostBias(float range) => LongRamrodArc(range) ? Math.Max(1f, Math.Min(2.1f, 3.2f - range / 60000f)) : 1f;
        public static float RamrodNearLoft(float progress, float range) => range < 18000f ? 0f : range * 0.35f * (1f - Smooth((progress - 0.30f) / 0.35f));
        public static float RamrodCoast(float progress, float range, float altitude)
        {
            if (range < 18000f || altitude < 3500f) return 0f;
            return (1f - Smooth((progress - 0.57f) / 0.18f)) * Smooth((altitude - 3500f) / 3500f);
        }

        // ---- Skewer (preserved 1.1.0 math) ----
        public static float SkewerGlideHeight(float range) => Math.Max(5000f, Math.Min(15000f, range * 0.15f));
        public static float SkewerHeight(float progress, float launchHeight, float glideHeight)
        {
            if (progress < 0.22f) return launchHeight + (glideHeight - launchHeight) * Smooth(progress / 0.22f);
            if (progress < 0.60f) return glideHeight;
            return glideHeight * Clamp01((1f - progress) / 0.40f);
        }
        public static float SkewerWeave(float age, float distance, float seed)
        {
            float envelope = Smooth((30000f - distance) / 10000f) * Smooth((distance - 8000f) / 6000f);
            return 1100f * envelope * (float)Math.Sin(age * 0.75f + seed + 0.45f * Math.Sin(age * 0.31f));
        }

        // ---- Unified ARH / Longbow / East / West Phased Loft ----
        public static float PhasedArhLoft(float launchRange, float progress, float currentTargetRange,
            float threshold, float maxOffset, float handoffRange)
        {
            if (!Finite(launchRange) || !Finite(progress) || !Finite(currentTargetRange)) return 0f;
            if (launchRange <= threshold || progress >= 0.55f || currentTargetRange <= handoffRange) return 0f;
            float t = Clamp01((progress - 0.18f) / 0.37f);
            float fade = 1f - Smooth(t);
            float terminalBand = Math.Max(4000f, handoffRange * 0.35f);
            float terminal = Smooth((currentTargetRange - handoffRange) / terminalBand);
            float rampSpan = Math.Max(10000f, threshold * 0.5f);
            float strength = Clamp01((launchRange - threshold) / rampSpan);
            // Keep loft elevation bounded below ~19 deg of current slant range so high-Mach BVR missiles
            // never stall, drop datalink lock, or dive below target altitude on terminal handoff.
            float peak = Math.Min(maxOffset, Math.Min(launchRange * 0.30f, currentTargetRange * 0.34f));
            return peak * strength * fade * terminal;
        }

        // ---- Medium-Range IR Stealth Loft (Rill / Comet / Finch) ----
        public static float MediumIrLoft(float launchRange, float progress, float currentTargetRange,
            float minRange, float maxOffset, float handoffRange)
        {
            if (!Finite(launchRange) || launchRange <= minRange || progress >= 0.60f || currentTargetRange <= handoffRange) return 0f;
            float arch = (float)Math.Sin(Math.PI * Clamp01(progress / 0.60f));
            float strength = Clamp01((launchRange - minRange) / 8000f);
            float terminal = Smooth((currentTargetRange - handoffRange) / 2500f);
            return maxOffset * strength * arch * terminal;
        }

        // ---- Anti-Radiation SEAD Loft (ARAD-137 Ibis) ----
        public static float SeadLoftOffset(float launchRange, float progress, float currentTargetRange,
            float minRange, float maxOffset, float handoffRange)
        {
            if (!Finite(launchRange) || launchRange <= minRange || progress >= 0.62f || currentTargetRange <= handoffRange) return 0f;
            float arch = Smooth(progress / 0.25f) * (1f - Smooth((progress - 0.32f) / 0.30f));
            float strength = Clamp01((launchRange - minRange) / 20000f);
            float terminal = Smooth((currentTargetRange - handoffRange) / 4000f);
            return Math.Min(maxOffset, launchRange * 0.28f) * strength * arch * terminal;
        }

        // ---- Vikhr-M Helical Beam-Riding Spiral (AGM-127 Whorl) ----
        public static void VikhrSpiralOffset(float age, float distance, float seed, float maxRadius, float omega, out float rightOffset, out float upOffset)
        {
            if (!Finite(age) || !Finite(distance) || distance < 450f || age < 0.35f)
            {
                rightOffset = upOffset = 0f;
                return;
            }
            // Opens smoothly after clearing the launcher tube, then damps tightly onto the beam center before impact.
            float onset = Smooth((age - 0.35f) / 0.55f);
            float taper = Smooth((distance - 450f) / 2600f);
            float radius = maxRadius * onset * (0.18f + 0.82f * taper);
            float phase = age * omega + seed;
            rightOffset = radius * (float)Math.Cos(phase);
            upOffset = radius * (float)Math.Sin(phase);
        }

        // ---- Ataka Flat Pop-Clear + Low Supersonic Dash (AGM-120 Spindle) ----
        public static float AtakaVerticalBias(float age, float distance)
        {
            if (age < 0.85f) return 11f * (1f - Smooth((age - 0.25f) / 0.60f));
            return distance > 1200f ? 2.5f : 0f;
        }

        // ---- Speed- & Range-Aware ATGM Top-Attack Curve (Marshal, Outrider, Cinder, Jackdaw, Bellthorn, Warpath, Magpie) ----
        // Scales pop-up height smoothly on close 1.5-5 km helicopter shots and initiates terminal roof dive
        // with >=2.15 s of flight time remaining so high-speed ATGMs (460-580 m/s) always pitch down cleanly onto roof armor.
        public static float AtgmTopAttackOffset(float distance, float launchRange, float speed, float cruiseAgl, float terminalRange, float popHeight)
        {
            if (!Finite(distance)) return 0f;
            float effSpeed = Finite(speed) && speed > 120f ? speed : 420f;
            float diveEnd = Math.Max(700f, Math.Min(1150f, effSpeed * 1.95f));
            if (distance <= diveEnd) return 0f;

            float effRange = Finite(launchRange) && launchRange > 500f ? launchRange : 6000f;
            float popStart = Math.Max(terminalRange, diveEnd + 650f);
            float safePop = Math.Min(popHeight, Math.Min(effRange * 0.055f, diveEnd * 0.28f));
            float safeCruise = Math.Min(cruiseAgl, effRange * 0.042f);

            if (distance <= popStart)
            {
                float bump = (float)Math.Sin(Math.PI * Clamp01((distance - diveEnd) / Math.Max(200f, popStart - diveEnd)));
                return safePop * bump;
            }
            float blend = Smooth((distance - popStart) / 1100f);
            return safeCruise * blend + safePop * 0.25f * (1f - blend);
        }

        // Backward-compatible wrapper for offline flight-math tests
        public static float KhrizantemaVerticalOffset(float distance, float cruiseAgl, float terminalRange, float popHeight)
            => AtgmTopAttackOffset(distance, 8000f, 420f, cruiseAgl, terminalRange, popHeight);

        // ---- LMUR / Akeron / Spike-NLOS / CM-502KG / SLAM-ER Cruise Altitude Envelope ----
        public static float LmurCruiseHeight(float age, float horizontalDist, float launchRange, float baseCruiseAgl, float diveRange)
            => LmurCruiseHeight(age, horizontalDist, launchRange, 260f, baseCruiseAgl, diveRange);

        public static float LmurCruiseHeight(float age, float horizontalDist, float launchRange, float speed, float baseCruiseAgl, float diveRange)
        {
            float effSpeed = Finite(speed) && speed > 80f ? speed : 260f;
            float diveEnd = Math.Max(780f, Math.Min(1150f, effSpeed * 3.0f));
            if (!Finite(horizontalDist) || horizontalDist <= diveEnd) return 0f;
            // Adaptive cruise ceiling: lower on 2.5-5 km helicopter shots so missile dives cleanly onto the target roof
            float effRange = Finite(launchRange) && launchRange > 500f ? launchRange : 8000f;
            float cruise = Math.Max(95f, Math.Min(480f, baseCruiseAgl * (0.55f + 0.65f * Clamp01(effRange / 14000f))));
            cruise = Math.Min(cruise, effRange * 0.042f);
            if (age < 1.8f) return Math.Max(cruise * 0.55f, 70f);
            float effDiveStart = Math.Max(diveRange, diveEnd + 550f);
            if (horizontalDist < effDiveStart)
                return cruise * Smooth((horizontalDist - diveEnd) / Math.Max(250f, effDiveStart - diveEnd));
            return cruise;
        }

        // ---- Cruise / Anti-Ship Terminal Weave & Pop-Up (Osprey, Manta, Cormorant) ----
        public static float TerminalSeaWeave(float age, float distance, float seed, float amplitude, float frequency, float minDist, float maxDist)
        {
            if (amplitude <= 0f || distance < minDist || distance > maxDist) return 0f;
            float env = Smooth((maxDist - distance) / 1500f) * Smooth((distance - minDist) / 900f);
            return amplitude * env * (float)Math.Sin(age * frequency + seed + 0.35f * Math.Sin(age * frequency * 0.47f));
        }

        public static float TerminalPopUpBunt(float distance, float popHeight, float diveEnd, float popStart)
        {
            if (popHeight <= 0f || distance <= diveEnd || distance >= popStart) return 0f;
            float u = Clamp01((distance - diveEnd) / Math.Max(100f, popStart - diveEnd));
            return popHeight * (float)Math.Sin(Math.PI * u);
        }

        // ---- Glide Bomb Energy-Conserving Glide Offset (Tern, Kestrel, Pearl, Firefly, Lotus) ----
        public static float GlideBombVerticalBias(float horizontalDist, float heightAboveTarget, float diveRange, float slopeBias, float dispenserHeight)
        {
            if (!Finite(horizontalDist) || horizontalDist <= 350f) return 0f;
            if (dispenserHeight > 0f)
            {
                // Submunition dispenser (Lotus): arrive cleanly above target before 2.5 km dispense zone
                float blend = Smooth((horizontalDist - 2100f) / 1500f);
                return dispenserHeight * (0.65f + 0.35f * blend) + horizontalDist * slopeBias * 0.55f * blend;
            }
            if (horizontalDist <= diveRange)
                return 0f; // Crisp steep terminal plunge directly onto target
            float excess = horizontalDist - diveRange;
            float glideStretch = Math.Min(heightAboveTarget * 0.52f + 180f, excess * slopeBias);
            return Math.Max(0f, glideStretch) * Smooth(excess / 1400f);
        }

        // ---- Armory West: ARRW Stratospheric Hypersonic Boost-Glide (AGV-8 Arrowhead) ----
        public static float ArrwGlideHeight(float range) => Math.Max(12000f, Math.Min(26000f, range * 0.22f));
        public static float ArrwHeight(float progress, float launchHeight, float glideHeight)
        {
            if (progress < 0.18f) return launchHeight + (glideHeight - launchHeight) * Smooth(progress / 0.18f);
            if (progress < 0.64f) return glideHeight * (1f - 0.14f * Smooth((progress - 0.18f) / 0.46f));
            return glideHeight * 0.86f * Clamp01((1f - progress) / 0.36f);
        }
        public static float ArrwWeave(float age, float distance, float seed)
        {
            float envelope = Smooth((38000f - distance) / 10000f) * Smooth((distance - 7000f) / 5500f);
            return 1350f * envelope * (float)Math.Sin(age * 0.88f + seed + 0.55f * Math.Sin(age * 0.37f));
        }

        // ---- Armory West: HACM High-Altitude Scramjet Cruise (AHM-9 Scramjet) ----
        public static float HacmScramjetHeight(float flatDist, float launchRange, float baseCruiseAgl, float diveRange)
        {
            if (!Finite(flatDist) || flatDist <= 1400f) return 0f;
            float cruise = Math.Max(4500f, Math.Min(11500f, baseCruiseAgl * (0.55f + 0.60f * Clamp01(launchRange / 40000f))));
            if (flatDist <= diveRange)
                return cruise * Smooth((flatDist - 1400f) / Math.Max(500f, diveRange - 1400f));
            return cruise;
        }

        // ---- Armory West: MALD-J Loitering Racetrack Orbit Offset (ALM-D60 Phantom) ----
        public static void MaldOrbitOffset(float orbitAge, float seed, float radius, float omega, out float dx, out float dz)
        {
            if (!Finite(orbitAge) || radius <= 0f) { dx = dz = 0f; return; }
            float theta = orbitAge * omega + seed;
            // Slightly elongated racetrack ellipse (1.25x major axis)
            dx = radius * 1.25f * (float)Math.Cos(theta);
            dz = radius * 0.85f * (float)Math.Sin(theta);
        }

        // ---- Armory West: GBU-57 MOP Terminal Verticalization Offset (GPO-14P Hammerhead) ----
        public static float MopVerticalizeBias(float flatDist, float heightAboveTarget, float diveRange)
        {
            if (!Finite(flatDist) || flatDist <= 280f) return 0f;
            if (flatDist > diveRange)
            {
                float excess = flatDist - diveRange;
                return Math.Min(heightAboveTarget * 0.34f + 120f, excess * 0.08f) * Smooth(excess / 1000f);
            }
            // Pull nose up slightly until right over the bunker roof, then plunge near-vertically inside 450 m
            return Math.Min(heightAboveTarget * 0.22f, 260f) * Smooth((flatDist - 420f) / Math.Max(200f, diveRange - 420f));
        }

        // ---- Armory West: B61-12/13 Tail-Kit Precision Glide Trim (GPO-N12 Valkyrie) ----
        public static float B61TailKitBias(float flatDist, float heightAboveTarget, float slopeBias)
        {
            if (!Finite(flatDist) || flatDist <= 650f || heightAboveTarget <= 250f) return 0f;
            float stretch = Math.Min(heightAboveTarget * 0.28f, (flatDist - 650f) * slopeBias);
            return Math.Max(0f, stretch) * Smooth((flatDist - 650f) / 1200f);
        }

        // ---- Armory Europe: ALARM Loitering Holding Circle over Silenced SAM Site ----
        public static void AlarmLoiterOrbit(float loiterAge, float seed, float radius, float omega, out float dx, out float dz)
        {
            if (!Finite(loiterAge) || radius <= 0f) { dx = dz = 0f; return; }
            float theta = loiterAge * omega + seed;
            dx = radius * (float)Math.Cos(theta);
            dz = radius * (float)Math.Sin(theta);
        }

        // ---- Armory Europe: ASMPA-R Mach 3+ Supersonic Ramjet Penetration Corridor ----
        public static float AsmpaSupersonicHeight(float flatDist, float launchRange, float baseCruiseAgl, float diveRange, float airburstHeight)
        {
            if (!Finite(flatDist)) return airburstHeight;
            if (flatDist <= 2800f) return airburstHeight;
            float cruise = Math.Max(1600f, Math.Min(6500f, baseCruiseAgl * (0.45f + 0.65f * Clamp01(launchRange / 45000f))));
            if (flatDist <= diveRange)
                return airburstHeight + (cruise - airburstHeight) * Smooth((flatDist - 2800f) / Math.Max(500f, diveRange - 2800f));
            return cruise;
        }
    }
}
