using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;

namespace ArmoryRuntime
{
    // Unified Armory East catalog (merged from Armory.J20 0.3.0 into Armory 2.0.0).
    // Preserves all 27 original East meshes and all saved J20 / J35 / ARMORY_EAST_* keys,
    // updates display names to vanilla/Armory conventions, aligns every missile's seeker &
    // motor/warhead specs to its analog, and pairs each weapon with custom flight logic.
    internal static class ArmoryEast
    {
        internal sealed class EastSpec
        {
            internal readonly string Key;           // Mesh key in Armory.East.models (e.g. "RILL")
            internal readonly string Name;          // Vanilla/Armory display name (e.g. "MMR-S5 Rill")
            internal readonly string ShortName;     // HUD short name (e.g. "MMR-S5")
            internal readonly string Code;          // Short map code (e.g. "MMRS5")
            internal readonly string Description;   // Full encyclopedia & loadout description
            internal readonly float TorqueMult;
            internal readonly float TurnMult;
            internal readonly float ThrustMult;
            internal readonly float BurnMult;
            internal readonly float TopSpeedOverride;
            internal readonly float FlareRejection; // >0 sets IRSeeker.flareRejection floor
            internal readonly float RangeMax;       // >0 updates targetRequirements.maxRange
            internal readonly float ArmorTier;      // >0 updates armorTierEffectiveness
            internal readonly string[] Bindings;    // Donor mount keys (or J35 target mount keys)

            internal EastSpec(
                string key, string name, string shortName, string code, string description,
                float torqueMult, float turnMult, float thrustMult, float burnMult,
                float topSpeedOverride, float flareRejection, float rangeMax, float armorTier,
                params string[] bindings)
            {
                Key = key;
                Name = name;
                ShortName = shortName;
                Code = code;
                Description = description;
                TorqueMult = torqueMult;
                TurnMult = turnMult;
                ThrustMult = thrustMult;
                BurnMult = burnMult;
                TopSpeedOverride = topSpeedOverride;
                FlareRejection = flareRejection;
                RangeMax = rangeMax;
                ArmorTier = armorTier;
                Bindings = bindings;
            }
        }

        // Order corresponds to the six J20 internal/side menu templates in InstallJ20.
        internal static readonly EastSpec[] J20Specs =
        {
            new EastSpec("RILL", "MMR-S5 Rill", "MMR-S5", "MMRS5",
                "Medium-range passive imaging-infrared air-to-air missile carried three per bay. Silent ambush loft with zero radar warning, IIR focal-plane array flare-blanking coast, and 2-way LOAL datalink.",
                1.14f, 0.96f, 1.08f, 1.12f, -1f, 20f, 24000f, -1f),
            new EastSpec("CIRRUS", "AAM-33 Cirrus", "AAM-33", "AAM33",
                "Dual-pulse AESA active-radar BVR air-to-air missile (PL-15 class) carried three per bay. Second-pulse kick inside 18 km, AESA burn-through, passive Home-on-Jam, Doppler chaff rejection, and 2-way datalink.",
                1.05f, 1.10f, 1.10f, 1.18f, -1f, -1f, 65000f, -1f),
            new EastSpec("AURORA", "AAM-62 Aurora", "AAM-62", "AAM62",
                "Next-generation ramjet AESA active-radar interceptor (PL-21 class) carried three per bay. Sustained high-Mach ramjet cruise with GaN AESA burn-through, passive Home-on-Jam, DRFM/chaff rejection, and dual-mode terminal IIR backup.",
                1.32f, 1.32f, 1.28f, 1.20f, 1650f, -1f, 95000f, -1f),
            new EastSpec("WREN", "IRM-S5 Wren", "IRM-S5", "IRMS5",
                "High-off-boresight imaging-infrared dogfight missile (PL-10 class) for internal side bays. Combines off-rail TVC snap-turn agility, multi-element IIR flare-blanking coast, and 2-way LOAL datalink.",
                1.22f, 1.25f, 1.08f, 1.05f, -1f, 24f, 12000f, -1f),
            new EastSpec("PETREL", "AGM-88 Petrel", "AGM-88", "AGM88",
                "Internal-bay stand-off electro-optical strike missile. Cruises on a medium-altitude lofted arc with datalink updates before diving steeply onto hardened targets.",
                1.02f, 1.05f, 1.12f, 1.25f, -1f, -1f, 38000f, 8f),
            new EastSpec("TERN", "PAB-250LR Tern", "PAB-250LR", "PAB250T",
                "Internal-bay 250 kg precision glide bomb (LS-6-250 class). Holds an energy-conserving flat glide slope before pitching into a steep terminal plunge.",
                1.05f, 1.04f, 1.00f, 1.00f, -1f, -1f, 35000f, -1f),
        };

        // Five J35 families upgraded in place (preserves all J35_* keys and saved presets).
        internal static readonly EastSpec[] J35Specs =
        {
            new EastSpec("KITE", "IRM-S6 Kite", "IRM-S6", "IRMS6",
                "Naval high-off-boresight imaging-infrared missile (PL-10E class). Crisp off-rail TVC snap turn with IIR focal-plane array flare-blanking coast, sun rejection, and 2-way LOAL datalink.",
                1.18f, 1.12f, 1.06f, 1.06f, -1f, 26f, 13000f, -1f,
                "J35_Kite_side", "J35_Kite_single"),
            new EastSpec("TORRENT", "AAM-34 Torrent", "AAM-34", "AAM34",
                "Dual-pulse AESA active-radar BVR missile (PL-15E class) for bay pairs and wing rails. Phased mid-course loft, second-pulse terminal kick, AESA burn-through, passive Home-on-Jam, and Doppler chaff rejection.",
                1.12f, 1.08f, 1.06f, 1.12f, -1f, -1f, 65000f, -1f,
                "J35_Torrent_bay2", "J35_Torrent_single"),
            new EastSpec("TEMPEST", "AAM-60 Tempest", "AAM-60", "AAM60",
                "Very-long-range dual-mode AESA/IIR interceptor (PL-17 class). High-altitude range loft above 45 km with extreme AESA burn-through, passive Home-on-Jam, DRFM/chaff rejection, and terminal IIR backup to hunt AWACS and EW aircraft.",
                0.98f, 1.08f, 1.04f, 1.04f, -1f, -1f, 120000f, -1f,
                "J35_Tempest_bay1", "J35_Tempest_single"),
            new EastSpec("OSPREY", "ALM-C320 Osprey", "ALM-C320", "ALMC320",
                "Low-observable internal-bay cruise missile (AKF-98A class). Skims terrain at 20 m with map-waypoint support, terminal weave evasion, and a final pop-up strike.",
                1.05f, 1.04f, 1.04f, 1.05f, 285f, -1f, 120000f, -1f,
                "J35_Osprey_bay2"),
            new EastSpec("KESTREL", "GPO-500GK Kestrel", "GPO-500GK", "GPO500K",
                "Heavy 500 kg internal-bay precision glide bomb (LS-6-500 class). Sustains a flat high-L/D stand-off glide before plunging steeply onto fortified structures.",
                1.12f, 1.08f, 1.00f, 1.00f, -1f, -1f, 42000f, -1f,
                "J35_Kestrel_bay2"),
        };

        // Twelve single-item rows available to J-20, J-35, and future aircraft via ARMORY_EAST_<KEY>.
        internal static readonly EastSpec[] FutureSpecs =
        {
            new EastSpec("LARK", "IRM-S3 Lark", "IRM-S3", "IRMS3",
                "Lightweight short-range infrared air-to-air missile (PL-5EII class). High initial acceleration and a tight turning circle for close-in engagements.",
                1.04f, 1.12f, 1.04f, 0.96f, -1f, 10f, 9500f, -1f, "AAM3_single"),
            new EastSpec("SWIFT", "IRM-S7 Swift", "IRM-S7", "IRMS7",
                "High-impulse all-aspect infrared dogfight missile (PL-8B class). Burns hot for high closing speed against fleeing fighters with upgraded IRCCM.",
                1.16f, 1.06f, 1.14f, 1.08f, -1f, 18f, 14000f, -1f, "AAM3_single"),
            new EastSpec("COMET", "MMR-S4 Comet", "MMR-S4", "MMRS4",
                "Medium-range high-sprint infrared air-to-air missile. Lofts mildly beyond 10 km for fast passive-IR intercepts without triggering radar warnings.",
                1.10f, 1.14f, 1.10f, 1.10f, -1f, 16f, 22000f, -1f, "AAM1_single"),
            new EastSpec("SQUALL", "AAM-28 Squall", "AAM-28", "AAM28",
                "Workhorse medium-range active-radar BVR missile (PL-12 class). Uses a steady mid-course loft above 18 km for reliable beyond-visual-range reach.",
                0.96f, 1.00f, 1.02f, 1.05f, -1f, -1f, 45000f, -1f, "AAM2_single"),
            new EastSpec("VEGA", "AAM-35 Vega", "AAM-35", "AAM35",
                "Enhanced dual-stage active-radar BVR missile (PL-12A class). Steeper energy-conserving loft, upgraded jam resistance, and agile terminal intercept.",
                1.08f, 1.06f, 1.08f, 1.14f, -1f, -1f, 55000f, -1f, "AAM2_single"),
            new EastSpec("NIMBUS", "AAM-52 Nimbus", "AAM-52", "AAM52",
                "Sustained-Mach ramjet AESA active-radar interceptor (PL-21 class). High-altitude ramjet cruise with GaN AESA burn-through, passive Home-on-Jam, DRFM/chaff rejection, and dual-mode terminal IIR backup.",
                1.32f, 1.32f, 1.26f, 1.18f, 1600f, -1f, 90000f, -1f, "AAM4_single"),
            new EastSpec("HERON", "AGM-78 Heron", "AGM-78", "AGM78",
                "Stand-off electro-optical tactical air-to-ground missile (KD-88 class). Glides on a shallow terrain-clearing loft with datalink updates and top-attack terminal dive.",
                0.96f, 0.98f, 1.08f, 1.30f, -1f, -1f, 42000f, 8f, "AGM_heavy_single"),
            new EastSpec("MANTA", "AShM-246 Manta", "AShM-246", "ASHM246",
                "Heavy anti-ship cruise missile (YJ-18 class). Cruises subsonic 8 m over the waves, then ignites a supersonic terminal sprint with high-G evasive weaving inside 10 km.",
                1.04f, 1.02f, 1.15f, 1.00f, -1f, -1f, 120000f, -1f, "AShM1_single"),
            new EastSpec("IBIS", "ARAD-137 Ibis", "ARAD-137", "ARAD137",
                "Supersonic anti-radiation missile (YJ-91 / LD-10 class). Lofts steeply into thin air for a fast SEAD dive and holds emitter coordinates in INS memory if the radar shuts off.",
                1.10f, 1.06f, 1.12f, 1.12f, -1f, -1f, 75000f, -1f, "ARM1_single"),
            new EastSpec("CORMORANT", "AShM-158 Cormorant", "AShM-158", "ASHM158",
                "Low-altitude sea-skimming anti-ship missile (YJ-83J class). Approaches 6 m above the water before executing a terminal pop-up bunt dive onto warship decks.",
                1.10f, 1.00f, 1.06f, 1.05f, -1f, -1f, 90000f, -1f, "AShM2_single"),
            new EastSpec("PEARL", "PAB-250G Pearl", "PAB-250G", "PAB250P",
                "Agile 250 kg wing-mounted precision glide bomb (FT-9 class). Higher lift and fin authority for off-axis glide turns onto moving convoys and a crisp terminal plunge.",
                1.18f, 1.10f, 1.00f, 1.00f, -1f, -1f, 36000f, -1f, "bomb_250_glide_single"),
            new EastSpec("LOTUS", "GBM-500LR Lotus", "GBM-500LR", "GBM500L",
                "Stand-off 500 kg cluster glide munition (Tianlei-500 class). Holds an optimal high-altitude glide corridor to dispense its submunitions cleanly over armored formations.",
                0.96f, 1.00f, 1.00f, 1.00f, -1f, -1f, 45000f, -1f, "bomb_500_glide_single"),
        };

        // Four paired/triple packs appended to compatible J-35 and J-20 external wing menus.
        internal static readonly EastSpec[] PackSpecs =
        {
            new EastSpec("FINCH", "MMR-S6 Finch", "MMR-S6", "MMRS6",
                "Dual-rail medium-short infrared air-to-air missile pair. Nimble all-aspect heat-seeker with tight lead damping and dual-band IRCCM for multi-bandit escorts.",
                1.08f, 1.06f, 1.05f, 1.06f, -1f, 19f, 20000f, -1f, "AAM1_double"),
            new EastSpec("GREBE", "AGM-74 Grebe", "AGM-74", "AGM74",
                "Dual-mount medium-heavy tactical strike pair (AKD-21 class). Low-altitude terrain-avoiding approach transitioning into a crisp terminal dive against SAMs and convoys.",
                1.00f, 1.04f, 1.06f, 1.15f, -1f, -1f, 28000f, 8f, "AGM_heavyx2"),
            new EastSpec("FIREFLY", "PAB-100LR Firefly", "PAB-100LR", "PAB100F",
                "Triple rack of compact 100 kg small-diameter glide bombs (GB-100 class). High-aspect elytra wings sustain long flat glides into near-vertical top-attack plunges.",
                1.08f, 1.06f, 1.00f, 1.00f, -1f, -1f, 34000f, -1f, "bomb_glide1_triple"),
            new EastSpec("PEBBLE", "PAB-250 Pebble", "PAB-250", "PAB250P",
                "Triple rack of 250 kg optically guided precision free-fall bombs (LT-2 / TG-250 class). Pure unpowered ballistic drop with fine terminal optical trim.",
                1.00f, 1.00f, 1.00f, 1.00f, -1f, -1f, 14000f, -1f, "bomb_250_triple"),
        };

        internal static IEnumerable<EastSpec> AllSpecs => J20Specs.Concat(J35Specs).Concat(FutureSpecs).Concat(PackSpecs);

        internal static int Install(ArmoryCatalog catalog)
        {
            var art = EastMeshArt.Load(AllSpecs.Select(s => s.Key));
            int loaded = 0;

            void Publish(string group, int count, Action build)
            {
                try { catalog.Group(build); loaded += count; }
                catch (Exception ex) { catalog.Log($"[Armory East] Reverted {group} group: {ex}"); }
            }

            if (Encyclopedia.Lookup.TryGetValue("J20", out var j20Unit) && j20Unit is AircraftDefinition j20)
                Publish("J20", J20Specs.Length, () => InstallJ20(catalog, art, j20));

            if (Encyclopedia.WeaponLookup.ContainsKey("J35_Torrent_bay2"))
            {
                Publish("J35", J35Specs.Length, () =>
                {
                    foreach (var spec in J35Specs)
                        BuildFamily(catalog, art, spec, null, spec.Bindings.Select(ArmoryCatalog.Find).ToArray());
                });
            }

            foreach (var spec in FutureSpecs)
                Publish(spec.Key, 1, () => AddSingleOrPack(catalog, art, spec, attachToJ20AndJ35: true));

            foreach (var spec in PackSpecs)
                Publish(spec.Key, 1, () => AddSingleOrPack(catalog, art, spec, attachToJ20AndJ35: true));

            catalog.Log($"[Armory East] Ready: {loaded} families with original art, vanilla/Armory naming, and analog specs.");
            return loaded;
        }

        static WeaponMount BuildFamily(ArmoryCatalog catalog, Dictionary<string, EastMeshArt> art, EastSpec spec, string newKey, params WeaponMount[] sources)
        {
            bool replace = newKey == null;
            var artModel = art[spec.Key];
            var first = sources[0];
            var original = first.info.weaponPrefab;
            var originalDef = original.GetComponent<Missile>().definition as MissileDefinition;
            if (!originalDef || originalDef.unitPrefab != original || sources.Any(r => r.info.weaponPrefab != original))
                throw new InvalidOperationException("Inconsistent game templates for " + spec.Key);

            string unitKey = replace ? originalDef.jsonKey : newKey + "_UNIT";
            if (replace && Encyclopedia.Lookup[unitKey] != originalDef)
                throw new InvalidOperationException("Unexpected Armory family " + unitKey);
            if (!replace && (Encyclopedia.WeaponLookup.ContainsKey(newKey) || Encyclopedia.Lookup.ContainsKey(unitKey)))
                throw new InvalidOperationException("Duplicate game key " + newKey);

            var def = replace ? originalDef : catalog.Copy(originalDef);
            var flight = catalog.Template(original, unitKey);
            var identity = flight.GetComponent<NetworkIdentity>();
            if (!identity) throw new InvalidOperationException("No prefab identity on " + unitKey);
            identity.ClearSceneId();
            if (!replace)
            {
                // Preserve exact Armory East deterministic hash namespace for saved-mission & MP stability.
                identity.PrefabHash = catalog.ClaimHash("local.armory.j20/", unitKey);
                def.name = def.jsonKey = unitKey;
            }
            def.unitName = spec.Name;
            def.code = spec.Code;
            def.description = spec.Description;

            var info = catalog.Copy(first.info);
            info.name = unitKey + "_Info";
            info.weaponName = spec.Name;
            info.shortName = spec.ShortName;
            info.description = spec.Description;
            info.weaponPrefab = flight;
            if (spec.ArmorTier > 0f) info.armorTierEffectiveness = spec.ArmorTier;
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
            if (spec.ThrustMult != 1f || spec.BurnMult != 1f || spec.TopSpeedOverride > 0f)
                ArmoryCatalog.ScaleMotors(missile, spec.ThrustMult, spec.BurnMult, spec.TopSpeedOverride);

            // Apply analog-appropriate seeker baseline tuning directly on the private template.
            if (spec.FlareRejection > 0f)
            {
                var ir = flight.GetComponent<IRSeeker>();
                if (ir) ArmoryCatalog.IrFlareRej.SetValue(ir, Mathf.Max((float)ArmoryCatalog.IrFlareRej.GetValue(ir), spec.FlareRejection));
            }
            if (spec.Key == "MANTA")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm)
                {
                    ArmoryCatalog.CruiseAlt.SetValue(cm, 8f);
                    ArmoryCatalog.CruiseTermRange.SetValue(cm, 10000f);
                    var tb = ArmoryCatalog.CruiseTermBoost.GetValue(cm) as TerminalBoost;
                    if (tb != null)
                    {
                        tb.Amount = 1.65f;
                        ArmoryCatalog.SetField(tb, "minRange", 1500f);
                        ArmoryCatalog.SetField(tb, "maxRange", 10000f);
                    }
                    var jk = ArmoryCatalog.CruiseJink.GetValue(cm) as JinkEvasion;
                    if (jk != null)
                    {
                        jk.amount = 420f;
                        ArmoryCatalog.SetField(jk, "period", 2.4f);
                        ArmoryCatalog.SetField(jk, "minRange", 800f);
                        ArmoryCatalog.SetField(jk, "maxRange", 8500f);
                        ArmoryCatalog.SetField(jk, "flat", true);
                    }
                }
            }
            else if (spec.Key == "CORMORANT")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm)
                {
                    ArmoryCatalog.CruiseAlt.SetValue(cm, 8.0f);
                    ArmoryCatalog.CruiseTermRange.SetValue(cm, 5500f);
                    var ta = ArmoryCatalog.CruiseTopAttack.GetValue(cm) as TopAttack;
                    if (ta != null)
                    {
                        ta.Amount = 0.55f;
                        ta.probability = 1f;
                        ArmoryCatalog.SetField(ta, "minRange", 600f);
                        ArmoryCatalog.SetField(ta, "maxRange", 2800f);
                        ArmoryCatalog.SetField(ta, "armorSelective", false);
                    }
                }
            }
            else if (spec.Key == "OSPREY")
            {
                var cm = flight.GetComponent<OpticalSeekerCruiseMissile>();
                if (cm)
                {
                    ArmoryCatalog.CruiseAlt.SetValue(cm, 20f);
                    var jk = ArmoryCatalog.CruiseJink.GetValue(cm) as JinkEvasion;
                    if (jk != null)
                    {
                        jk.amount = 240f;
                        ArmoryCatalog.SetField(jk, "period", 3.0f);
                        ArmoryCatalog.SetField(jk, "minRange", 900f);
                        ArmoryCatalog.SetField(jk, "maxRange", 5500f);
                        ArmoryCatalog.SetField(jk, "flat", true);
                    }
                    var ta = ArmoryCatalog.CruiseTopAttack.GetValue(cm) as TopAttack;
                    if (ta != null)
                    {
                        ta.Amount = 0.45f;
                        ta.probability = 1f;
                        ArmoryCatalog.SetField(ta, "minRange", 500f);
                        ArmoryCatalog.SetField(ta, "maxRange", 2200f);
                        ArmoryCatalog.SetField(ta, "armorSelective", false);
                    }
                }
            }
            else if (spec.Key == "IBIS")
            {
                var arm = flight.GetComponent<ARMSeeker>();
                if (arm) ArmoryCatalog.ArmLoft.SetValue(arm, 0.55f);
            }
            else if (spec.Key == "VEGA" || spec.Key == "CIRRUS" || spec.Key == "TORRENT" || spec.Key == "AURORA" || spec.Key == "NIMBUS" || spec.Key == "TEMPEST" || spec.Key == "SQUALL")
            {
                var arh = flight.GetComponent<ARHSeeker>();
                if (arh)
                {
                    ArmoryCatalog.ArhMaxDatalinkAng.SetValue(arh, 180f);
                    float curTrack = (float)ArmoryCatalog.ArhMaxTrackAng.GetValue(arh);
                    ArmoryCatalog.ArhMaxTrackAng.SetValue(arh, Mathf.Max(curTrack, 75f));
                    if (spec.Key == "AURORA" || spec.Key == "NIMBUS" || spec.Key == "TEMPEST" || spec.Key == "CIRRUS" || spec.Key == "TORRENT")
                    {
                        ArmoryCatalog.ArhHomeOnJam.SetValue(arh, true);
                        float curPersev = (float)ArmoryCatalog.ArhLockPersev.GetValue(arh);
                        ArmoryCatalog.ArhLockPersev.SetValue(arh, Mathf.Max(curPersev, 8f));
                        float wantTerm = (spec.Key == "TEMPEST") ? 36000f : ((spec.Key == "AURORA" || spec.Key == "NIMBUS") ? 32000f : 24000f);
                        float wantRadar = (spec.Key == "TEMPEST") ? 48000f : ((spec.Key == "AURORA" || spec.Key == "NIMBUS") ? 44000f : 34000f);
                        float curTerm = (float)ArmoryCatalog.ArhTermRange.GetValue(arh);
                        ArmoryCatalog.ArhTermRange.SetValue(arh, Mathf.Max(curTerm, wantTerm));
                        var rpObj = ArmoryCatalog.ArhRadarParams.GetValue(arh);
                        if (rpObj != null)
                        {
                            var fMax = rpObj.GetType().GetField("maxRange");
                            if (fMax != null && (float)fMax.GetValue(rpObj) < wantRadar)
                            {
                                fMax.SetValue(rpObj, wantRadar);
                                ArmoryCatalog.ArhRadarParams.SetValue(arh, rpObj);
                            }
                        }
                    }
                    if (spec.Key == "VEGA" || spec.Key == "CIRRUS" || spec.Key == "TORRENT" || spec.Key == "AURORA" || spec.Key == "NIMBUS")
                    {
                        float jt = (float)ArmoryCatalog.ArhJamTol.GetValue(arh);
                        ArmoryCatalog.ArhJamTol.SetValue(arh, Mathf.Max(jt, spec.Key == "AURORA" || spec.Key == "NIMBUS" ? 0.92f : (spec.Key == "VEGA" ? 0.85f : 0.82f)));
                        if (spec.Key == "AURORA" || spec.Key == "NIMBUS")
                            ArmoryCatalog.MissileGLimit.SetValue(missile, 42f);
                    }
                }
            }

            var views = new List<Transform> { artModel.Fit(flight.transform, false) };
            if (replace) catalog.RevertWith(() => def.unitPrefab = original);
            def.unitPrefab = flight;
            if (!replace) catalog.RegisterDefinition(unitKey, def);

            WeaponMount result = null;
            var layouts = new List<(string key, Transform root, List<Transform> parts)>();
            foreach (var src in sources)
            {
                string rowKey = newKey ?? src.jsonKey;
                var mount = catalog.Template(src.prefab, rowKey);
                var children = mount.GetComponentsInChildren<Weapon>(true);
                if (children.Length == 0 || children.Any(c => !(c is MountedMissile)))
                    throw new InvalidOperationException("Unexpected mount hierarchy " + rowKey);
                var parts = new List<Transform>(children.Length);
                foreach (var child in children)
                {
                    child.info = info;
                    parts.Add(artModel.Fit(child.transform, true));
                }
                views.AddRange(parts);
                layouts.Add((rowKey, mount.transform, parts));
                var row = replace ? src : catalog.Copy(src);
                if (replace)
                {
                    var oldInfo = row.info;
                    var oldPrefab = row.prefab;
                    var oldMountName = row.mountName;
                    catalog.RevertWith(() => { row.prefab = oldPrefab; row.info = oldInfo; row.mountName = oldMountName; });
                }
                else
                {
                    row.name = row.jsonKey = rowKey;
                }
                row.info = info;
                row.prefab = mount;
                row.mountName = FormatMountName(spec.Name, row.ammo, rowKey);
                if (!replace) catalog.RegisterMount(rowKey, row);
                result = row;
            }
            artModel.Match(views);
            WestDisplay.Flight(spec.Key, views[0]);
            foreach (var layout in layouts)
                WestDisplay.Mounted(layout.key, layout.root, layout.parts);
            catalog.Log($"[Armory East] {spec.Key} -> {spec.Name} ({spec.ShortName}) rows={sources.Length} id={identity.PrefabHash:X8}");
            return result;
        }

        static string FormatMountName(string baseName, int ammo, string rowKey)
        {
            string count = ammo > 1 ? " x" + ammo : "";
            if (rowKey.EndsWith("_side", StringComparison.Ordinal)) return baseName + " (side)";
            if (rowKey.EndsWith("_bay1", StringComparison.Ordinal) || rowKey.EndsWith("_bay2", StringComparison.Ordinal))
                return baseName + count + " (bay)";
            return baseName + count;
        }

        static void AddSingleOrPack(ArmoryCatalog catalog, Dictionary<string, EastMeshArt> art, EastSpec spec, bool attachToJ20AndJ35)
        {
            var template = ArmoryCatalog.Find(spec.Bindings.Single());
            var row = BuildFamily(catalog, art, spec, "ARMORY_EAST_" + spec.Key, template);
            if (!attachToJ20AndJ35) return;

            // Offer on compatible external wing hardpoint sets (sets 4..6) of J35 & J20
            // whenever the matching native base mount is already accepted there. Never edits saved presets.
            foreach (var acKey in new[] { "J35", "J20" })
            {
                if (!Encyclopedia.Lookup.TryGetValue(acKey, out var unit) ||
                    !(unit is AircraftDefinition aircraft) || !aircraft.unitPrefab) continue;
                var sets = aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true)?.hardpointSets;
                if (sets == null) continue;
                for (int i = 4; i < sets.Length; i++)
                {
                    var rows = sets[i]?.weaponOptions;
                    if (rows == null || !rows.Contains(template) || rows.Contains(row)) continue;
                    rows.Add(row);
                    var capturedRows = rows;
                    catalog.RevertWith(() => capturedRows.Remove(row));
                }
            }
        }

        static void InstallJ20(ArmoryCatalog catalog, Dictionary<string, EastMeshArt> art, AircraftDefinition def)
        {
            var sets = def.unitPrefab.GetComponentInChildren<WeaponManager>(true)?.hardpointSets;
            var p = def.aircraftParameters;
            var originals = p.StandardLoadouts;
            var templates = new[] { "Air Superiority", "Escort", "Stand-off Strike", "Glide Strike", "Swing Role" }
                .Select(n => originals.SingleOrDefault(s => s.Name == n + " (native)")).ToArray();
            if (sets == null || sets.Length != 7 || templates.Any(t => t?.loadout?.mounts.Count != 7))
                throw new InvalidOperationException("Unrecognized J20 preset layout");

            var air = templates[0].loadout.mounts[1].WeaponMount;
            var source = new[]
            {
                ArmoryCatalog.Find("AAM1_internalx3"),
                air,
                ArmoryCatalog.Find("AAM4_triple_internal"),
                templates[0].loadout.mounts[3].WeaponMount,
                templates[2].loadout.mounts[1].WeaponMount,
                templates[3].loadout.mounts[1].WeaponMount
            };
            if (source.Distinct().Count() != 6 || source.Any(m => !m || !sets.Any(s => s.weaponOptions.Contains(m))))
                throw new InvalidOperationException("Unexpected J20 source rows");

            var rows = new WeaponMount[source.Length];
            for (int i = 0; i < source.Length; ++i)
            {
                var spec = J20Specs[i];
                var row = rows[i] = BuildFamily(catalog, art, spec, "ARMORY_J20_" + spec.Key, source[i]);
                foreach (var set in sets.Where(s => s.weaponOptions.Contains(source[i])))
                {
                    set.weaponOptions.Add(row);
                    var captured = set.weaponOptions;
                    catalog.RevertWith(() => captured.Remove(row));
                }
            }

            var variants = new List<StandardLoadout>();
            foreach (var pair in new[] { (0, 0), (0, 1), (0, 2), (1, 0), (2, 4), (3, 5), (4, 1) })
            {
                var template = templates[pair.Item1];
                int n = pair.Item2;
                var data = new List<WeaponMount>();
                foreach (var m in template.loadout.Weapons())
                {
                    int index = Array.IndexOf(source, m);
                    if (index == 1) index = n <= 2 ? n : 1;
                    var choice = index < 0 ? m : rows[index];
                    if (choice != m && !sets[data.Count].weaponOptions.Contains(choice))
                        throw new InvalidOperationException("Incompatible J20 preset slot in " + template.Name);
                    data.Add(choice);
                }
                variants.Add(new StandardLoadout
                {
                    Name = J20Specs[n].Name + " / " + template.Name.Replace(" (native)", ""),
                    FuelRatio = template.FuelRatio,
                    loadout = Loads035.Row(data),
                    disabled = template.disabled
                });
            }
            catalog.RevertWith(() => p.StandardLoadouts = originals);
            p.StandardLoadouts = originals.Concat(variants).ToArray();
        }
    }
}
