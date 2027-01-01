// PB264PayloadSystem: hooks Blueprinter.PatchRunner:ApplyAllOps strictly AFTER Armory (Priority.Last,
// HarmonyAfter("local.armory")) so all Stock 0.35.4 + all installed Armory 2.7.2 weapon packs are available.
// Registers certified topological mounts, populates Sets 0-2 with zero duplicate dropdown labels, updates presets
// & DefaultPlayerLoadout cleanly via Game035.Row (DebugCopyRuntimeToInspector), and applies 88 t overload scaling
// while keeping light/normal (25-56 t) flight & landing speeds mathematically invariant.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace PB264Runtime
{
    [HarmonyPatch, HarmonyAfter("local.armory")]
    internal static class PB264PayloadSystem
    {
        const float TargetMaxWeightKg = 88000f;
        const float MainGearSpringRate = 2280000f;
        const float MainGearDampingRate = 258000f;

        static readonly FieldInfo FLandingGearSpring = AccessTools.Field(typeof(LandingGear), "springRate");
        static readonly FieldInfo FLandingGearDamping = AccessTools.Field(typeof(LandingGear), "dampingRate");

        static bool applied;

        static MethodBase TargetMethod() => AccessTools.Method("Blueprinter.PatchRunner:ApplyAllOps");
        static bool Prepare() => TargetMethod() != null;

        [HarmonyPriority(Priority.Last)]
        static void Postfix(Encyclopedia __0)
        {
            if (applied) return;
            try
            {
                var book = __0;
                if (book == null) return;
                if (Encyclopedia.Lookup == null || !Encyclopedia.Lookup.TryGetValue(PB264Names.DefinitionKey, out var unit) ||
                    !(unit is AircraftDefinition def) || def.unitPrefab == null)
                    return;

                var wm = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                var sets = wm?.hardpointSets;
                if (sets == null || sets.Length < 5) return;

                applied = true;

                // 1. Preserve original bundle bay mount keys in LoadoutGuard so old saved missions still load cleanly.
                for (int s = 0; s < 3; s++)
                {
                    var opts = sets[s]?.weaponOptions;
                    if (opts == null) continue;
                    for (int i = 0; i < opts.Count; i++)
                    {
                        var m = opts[i];
                        if (m != null && !string.IsNullOrEmpty(m.jsonKey))
                            PB264LoadoutGuard.RegisterLegacyOffered(s, m.jsonKey);
                    }
                }

                // 2. Build & register all Stock + installed Armory certified topological mounts.
                var built = PB264PayloadBuilder.RegisterAll(book, out int nStock, out int nArmory, out int nSkip);
                if (built.Count == 0)
                {
                    PB264Log.Warn("no packed bay mounts built; leaving native bay options intact.");
                    return;
                }

                // 3. Populate Sets 0 (Full), 1 (Forward), and 2 (Aft) with clean, ordered, duplicate-free options.
                var fullOpts = new List<WeaponMount> { null };
                var halfOpts = new List<WeaponMount> { null };
                var seenFull = new HashSet<string>(StringComparer.Ordinal);
                var seenHalf = new HashSet<string>(StringComparer.Ordinal);

                var specs = PB264PayloadCatalog.Mounts;
                for (int i = 0; i < specs.Length; i++)
                {
                    var spec = specs[i];
                    if (!built.TryGetValue(spec.Key, out var m) || m == null) continue;
                    string label = m.mountName ?? m.jsonKey;
                    if (spec.Zone == 0)
                    {
                        if (!seenFull.Add(label))
                        {
                            m.mountName = label + " [" + spec.Code + "]";
                            seenFull.Add(m.mountName);
                        }
                        fullOpts.Add(m);
                    }
                    else
                    {
                        if (!seenHalf.Add(label))
                        {
                            m.mountName = label + " [" + spec.Code + "]";
                            seenHalf.Add(m.mountName);
                        }
                        halfOpts.Add(m);
                    }
                }

                sets[PB264Names.SetFull].weaponOptions = fullOpts;
                sets[PB264Names.SetFwd].weaponOptions = new List<WeaponMount>(halfOpts);
                sets[PB264Names.SetAft].weaponOptions = new List<WeaponMount>(halfOpts);

                // 4. Scale overload MTOW envelope & landing gear while keeping 25-56 t handling invariant.
                ApplyOverloadEnvelope(def);

                // 5. Upgrade StandardLoadouts & DefaultPlayerLoadout to topologically packed bays + Armory showcase presets.
                ApplyUpgradedPresets(def, sets, built);

                PB264Log.Info(
                    $"topological payloads active: {built.Count} mounts ({nStock} stock, {nArmory} Armory, {nSkip} optional/absent skipped) " +
                    $"-> Full Bay {fullOpts.Count - 1} options, Half Bays {halfOpts.Count - 1} options, MTOW {def.aircraftInfo.maxWeight:F0} kg.");
            }
            catch (Exception e)
            {
                PB264Log.Error("PB264PayloadSystem failed; leaving bay options native: " + e);
            }
        }

        static void ApplyOverloadEnvelope(AircraftDefinition def)
        {
            if (def.aircraftInfo != null && def.aircraftInfo.maxWeight > 1000f && def.aircraftInfo.maxWeight < TargetMaxWeightKg - 100f)
            {
                float oldMax = def.aircraftInfo.maxWeight;
                def.aircraftInfo.maxWeight = TargetMaxWeightKg;
                if (def.aircraftParameters != null && def.aircraftParameters.landingSpeed > 10f)
                {
                    // Native landing speed scales as landingSpeed * sqrt(m / maxWeight): scaling landingSpeed by
                    // sqrt(newMax / oldMax) keeps 25-56 t approach speeds mathematically identical!
                    def.aircraftParameters.landingSpeed *= Mathf.Sqrt(TargetMaxWeightKg / oldMax);
                }
            }

            if (FLandingGearSpring != null && FLandingGearDamping != null)
            {
                foreach (var lg in def.unitPrefab.GetComponentsInChildren<LandingGear>(true))
                {
                    if (lg == null) continue;
                    string n = lg.gameObject.name;
                    if (n == PB264Names.MainGearObjects[0] || n == PB264Names.MainGearObjects[1])
                    {
                        FLandingGearSpring.SetValue(lg, MainGearSpringRate);
                        FLandingGearDamping.SetValue(lg, MainGearDampingRate);
                    }
                }
            }
        }

        static void ApplyUpgradedPresets(AircraftDefinition def, HardpointSet[] sets, Dictionary<string, WeaponMount> built)
        {
            var p = def.aircraftParameters;
            if (p == null || sets.Length < 6) return;

            bool has7 = sets.Length == 7;
            var dorsal = sets[PB264Names.SetLaserDorsal]?.weaponOptions?.FirstOrDefault(m => m != null && m.jsonKey == PB264LaserContract.MountDorsal);
            var ventral = sets[PB264Names.SetLaserVentral]?.weaponOptions?.FirstOrDefault(m => m != null && m.jsonKey == PB264LaserContract.MountVentral);
            var turret = sets[PB264TailTurretLogic.SetIndex]?.weaponOptions?.FirstOrDefault(m => m != null && m.jsonKey == PB264TailTurretLogic.MountKey);

            WeaponMount Pick(string code) => built.TryGetValue(PB264PayloadBuilder.MountPrefix + code, out var m) ? m : null;

            Loadout MakeRow(WeaponMount s0, WeaponMount s1, WeaponMount s2, bool lasers)
            {
                var arr = new List<WeaponMount>(has7 ? 7 : 6)
                {
                    s0, s1, s2,
                    lasers ? dorsal : null,
                    lasers ? ventral : null,
                    turret
                };
                if (has7) arr.Add(null);
                return Game035.Row(arr);
            }

            var list = new List<StandardLoadout>();
            void AddPreset(string name, float fuel, WeaponMount s0, WeaponMount s1, WeaponMount s2, bool lasers, bool disabled = false)
            {
                if (s0 == null && s1 == null && s2 == null) return;
                list.Add(new StandardLoadout
                {
                    Name = name,
                    FuelRatio = fuel,
                    disabled = disabled,
                    loadout = MakeRow(s0, s1, s2, lasers),
                });
            }

            bool hasLasers = dorsal != null && ventral != null;

            // Core Stock Topologically Packed Presets (active with OR without Armory!)
            var gpo500H = Pick("HALF_GPO500");
            var gpo500F = Pick("FULL_GPO500");
            var pab250F = Pick("FULL_PAB250");
            var pab80F = Pick("FULL_PAB80LR");
            var augerH = Pick("HALF_GPO2P");
            var demoF = Pick("FULL_DEMO");
            var tuskoH = Pick("HALF_TUSKOB");
            var cruiseH = Pick("HALF_ALMC450");
            var aradH = Pick("HALF_ARAD116");
            var gponTacH = Pick("HALF_GPON_TAC_X2") ?? Pick("HALF_GPON_TAC");
            var gponStratH = Pick("HALF_GPON_STRAT_X2") ?? Pick("HALF_GPON_STRAT");
            var gponStratF = Pick("FULL_GPON_STRAT");
            var alnd4H = Pick("HALF_ALND4_X1") ?? Pick("HALF_ALND4");
            var alnd4F = Pick("FULL_ALND4");
            var pileNukeF = Pick("FULL_PILE_NUKE_X2") ?? Pick("FULL_PILE_NUKE");
            var pileF = Pick("FULL_PILEDRIVER");

            AddPreset("General Purpose (60 x GPO-500)", 0.80f, null, gpo500H, gpo500H, hasLasers);
            AddPreset("Carpet Bombing (128 x PAB-250)", 0.78f, pab250F, null, null, hasLasers);
            AddPreset("Precision Glide Swarm (128 x PAB-80LR)", 0.82f, pab80F, null, null, hasLasers);
            AddPreset("Bunker Busting (24 x GPO-2P Auger)", 0.80f, null, augerH, augerH, hasLasers);
            AddPreset("Demolition (10t Blockbuster)", 0.85f, demoF, null, null, hasLasers);
            AddPreset("Anti-Ship (Tusko-B Salvo)", 0.80f, null, tuskoH, tuskoH, hasLasers);
            AddPreset("Stand-off Strike (ALM-C450)", 0.80f, null, cruiseH, cruiseH, hasLasers);
            AddPreset("SEAD Strike (ARAD-116 + GPO-500)", 0.80f, null, aradH, gpo500H, hasLasers);
            AddPreset("Ballistic Strike (6 x Piledriver)", 0.82f, pileF, null, null, hasLasers);
            AddPreset("Tactical Nuclear (4 x GPO-N 1.5kt)", 0.82f, null, gponTacH, gponTacH, hasLasers);
            AddPreset("Strategic Nuclear (4 x GPO-N 250kt)", 0.82f, null, gponStratH, gponStratH, hasLasers);
            AddPreset("Maximum Nuclear (60 x GPO-N 250kt)", 0.78f, gponStratF, null, null, hasLasers);
            AddPreset("Nuclear Stand-off (ALND-4 20kt)", 0.82f, alnd4F ?? null, alnd4F == null ? alnd4H : null, alnd4F == null ? alnd4H : null, hasLasers);
            AddPreset("Nuclear Ballistic (Piledriver 20kt)", 0.82f, pileNukeF, null, null, hasLasers);

            // Showcase Armory 2.7.2 Presets (automatically added whenever Armory is installed!)
            var spectreF = Pick("FULL_W_SPECTRE");
            var hammerheadF = Pick("FULL_W_HAMMERHEAD");
            var stormF = Pick("FULL_W_STORMBREAKER");
            var sentinelF = Pick("FULL_W_SENTINEL");
            var b83F = Pick("FULL_WG_B83");
            var barracudaF = Pick("FULL_WG_BARRACUDA");
            var scalpf = Pick("FULL_EU_SCALP");
            var asmpaF = Pick("FULL_EU_ASMPA");
            var skewerF = Pick("FULL_C_SKEWER");
            var mattockN = Pick("FULL_C_ALND6");
            var harrowN = Pick("FULL_C_HARROW_N1");
            var yj21F = Pick("FULL_EG_YJ21");
            var jl1F = Pick("FULL_EG_JL1");

            AddPreset("Armory Stealth Cruise (ALM-C580 Spectre)", 0.80f, spectreF, null, null, hasLasers);
            AddPreset("Armory Deep Penetrator (GPO-14P Hammerhead)", 0.80f, hammerheadF, null, null, hasLasers);
            AddPreset("Armory Glide Swarm (128 x Stormbreaker)", 0.82f, stormF, null, null, hasLasers);
            AddPreset("Armory Mass Cruise (ALM-C190 Posse)", 0.80f, barracudaF, null, null, hasLasers);
            AddPreset("Armory Euro Stand-off (ALM-C550 Revenant)", 0.80f, scalpf, null, null, hasLasers);
            AddPreset("Armory Hypersonic Strike (AGV-5 Skewer)", 0.76f, skewerF, null, null, hasLasers);
            AddPreset("Armory Hypersonic Anti-Ship (AShM-321)", 0.80f, yj21F, null, null, hasLasers);
            AddPreset("Armory Nuclear Cruise (ALND-8 Sentinel 150kt)", 0.80f, sentinelF, null, null, hasLasers);
            AddPreset("Armory Thermonuclear (GPO-N20 1.2MT)", 0.80f, b83F, null, null, hasLasers);
            AddPreset("Armory Supersonic Nuclear (ALND-9 300kt)", 0.80f, asmpaF, null, null, hasLasers);
            AddPreset("Armory Strategic ALCM (ALND-6 250kt)", 0.76f, mattockN, null, null, hasLasers);
            AddPreset("Armory MIRV Strike (BRM-16 Harrow 16x1kt)", 0.85f, harrowN, null, null, hasLasers);
            AddPreset("Armory Nuclear ALBM (ALBM-1 Monsoon 250kt)", 0.85f, jl1F, null, null, hasLasers);

            if (list.Count > 0)
            {
                p.StandardLoadouts = list.ToArray();
                p.DefaultPlayerLoadout = MakeRow(null, gpo500H ?? gpo500F, gpo500H, hasLasers);
                if (gpo500H == null && gpo500F != null)
                    p.DefaultPlayerLoadout = MakeRow(gpo500F, null, null, hasLasers);
            }
        }
    }
}
