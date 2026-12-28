using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ArmoryRuntime
{
    // Unified Armory North weapon catalog (promoted from display-only Armory.North 0.2.0
    // into five full playable helicopter weapons for Ka-52 and Mi-28N):
    //   1. AGM-120 Spindle  (x8) - 9M120 Ataka-V supersonic flat-arc ATGM
    //   2. AGM-123 Bellthorn (x2) - 9M123 Khrizantema-VM heavy all-weather dual-mode ATGM
    //   3. AGM-305 Lodestar (x1) - Izdeliye 305 / LMUR Man-in-the-Loop (MITL) stand-off missile
    //   4. AGM-127 Whorl    (x6) - 9M127 Vikhr-M Mach 1.8 laser beam-riding spiral ATGM
    //   5. IRM-S1V Midge    (x2) - 9K333 Verba / Igla-S 3-band IRCCM helicopter AAM
    internal static class ArmoryNorth
    {
        internal const string KeySpindle = "ARMORY_NORTH_SPINDLE";
        internal const string KeyBellthorn = "ARMORY_NORTH_BELLTHORN";
        internal const string KeyLodestar = "ARMORY_NORTH_LODESTAR";
        internal const string KeyWhorl = "ARMORY_NORTH_WHORL";
        internal const string KeyMidge = "ARMORY_NORTH_MIDGE";

        internal const string UnitSpindle = KeySpindle + "_UNIT";
        internal const string UnitBellthorn = KeyBellthorn + "_UNIT";
        internal const string UnitLodestar = KeyLodestar + "_UNIT";
        internal const string UnitWhorl = KeyWhorl + "_UNIT";
        internal const string UnitMidge = KeyMidge + "_UNIT";

        internal static readonly string[] ExpectedMeshes =
        {
            "SPINDLE", "BELLTHORN", "LODESTAR_RAIL", "WHORL", "MIDGE",
            "SPINDLE_ROUND", "BELLTHORN_ROUND", "LODESTAR_ROUND", "WHORL_ROUND", "MIDGE_ROUND"
        };

        sealed class NorthSpec
        {
            internal readonly string MountKey, UnitKey, PodMesh, RoundMesh;
            internal readonly string Name, ShortName, Code, Description;
            internal readonly string MountDonor, FlightDonor;
            internal readonly float PodScale, RoundLength;
            // Pod and round length against width. Whorl and Bellthorn were drawn shorter than their class.
            internal readonly float Stretch;
            internal Vector3 PodSize => new Vector3(PodScale, PodScale, PodScale * Stretch);
            internal Vector3 RoundSize => new Vector3(RoundLength, RoundLength, RoundLength * Stretch);
            internal readonly bool ShowMountedRounds; // True for open rail (Lodestar), false for closed canisters
            internal readonly Vector3[] TubeOffsets;  // Exact local positions of each MountedMissile
            internal readonly float RoundMass, EmptyMass, Drag;
            internal readonly float Blast, Pierce, ArmorTier, MaxRange, MinRange, MaxTargetSpeed, FireInterval;
            internal readonly float Torque, GLimit, MaxTurn, FinArea;
            internal readonly float MotorThrust, MotorBurn, MotorFuel, MotorTopSpeed;
            internal readonly bool OverHorizon, LaserGuided, LineOfSight, ProxyFuse;

            internal NorthSpec(
                string mountKey, string podMesh, string roundMesh,
                string name, string shortName, string code, string description,
                string mountDonor, string flightDonor,
                float podScale, float roundLength, bool showMountedRounds, Vector3[] tubeOffsets,
                float roundMass, float emptyMass, float drag,
                float blast, float pierce, float armorTier, float minRange, float maxRange, float maxTargetSpeed, float fireInterval,
                float torque, float gLimit, float maxTurn, float finArea,
                float motorThrust, float motorBurn, float motorFuel, float motorTopSpeed,
                bool overHorizon, bool laserGuided, bool lineOfSight, bool proxyFuse)
            {
                MountKey = mountKey;
                UnitKey = mountKey + "_UNIT";
                PodMesh = podMesh;
                RoundMesh = roundMesh;
                Name = name;
                ShortName = shortName;
                Code = code;
                Description = description;
                MountDonor = mountDonor;
                FlightDonor = flightDonor;
                PodScale = podScale;
                RoundLength = roundLength;
                Stretch = mountKey == KeyWhorl ? 1.28f : mountKey == KeyBellthorn ? 1.14f : 1f;
                ShowMountedRounds = showMountedRounds;
                TubeOffsets = tubeOffsets;
                RoundMass = roundMass;
                EmptyMass = emptyMass;
                Drag = drag;
                Blast = blast;
                Pierce = pierce;
                ArmorTier = armorTier;
                MinRange = minRange;
                MaxRange = maxRange;
                MaxTargetSpeed = maxTargetSpeed;
                FireInterval = fireInterval;
                Torque = torque;
                GLimit = gLimit;
                MaxTurn = maxTurn;
                FinArea = finArea;
                MotorThrust = motorThrust;
                MotorBurn = motorBurn;
                MotorFuel = motorFuel;
                MotorTopSpeed = motorTopSpeed;
                OverHorizon = overHorizon;
                LaserGuided = laserGuided;
                LineOfSight = lineOfSight;
                ProxyFuse = proxyFuse;
            }
        }

        // Exact tube coordinates derived from Art/North020/models.py (preMaxY == 0 -> direct * scale).
        static Vector3[] MakeSpindleTubes(float s)
        {
            float[] xs = { -0.09225f, -0.03075f, 0.03075f, 0.09225f };
            float[] ys = { -0.084f, -0.147f };
            var list = new List<Vector3>(8);
            foreach (float y in ys)
                foreach (float x in xs)
                    list.Add(new Vector3(x * s, y * s, 0.12f));
            return list.ToArray();
        }

        static Vector3[] MakeWhorlTubes(float s)
        {
            float[] xs = { -0.0715f, 0f, 0.0715f };
            float[] ys = { -0.082f, -0.1575f };
            var list = new List<Vector3>(6);
            foreach (float y in ys)
                foreach (float x in xs)
                    list.Add(new Vector3(x * s, y * s, 0.12f));
            return list.ToArray();
        }

        static readonly NorthSpec[] Specs =
        {
            new NorthSpec(
                KeySpindle, "SPINDLE", "SPINDLE_ROUND",
                "AGM-120 Spindle", "AGM-120", "AGM120",
                "Supersonic 8-tube tandem-HEAT anti-armor missile (9M120 Ataka-V class). Pops clear of rotor downwash then sprints flat at Mach 1.6 into armor or low-flying helicopters.",
                "AGM2_6Pod", "AGM2_6Pod",
                2.06f, 1.85f, false, MakeSpindleTubes(2.06f),
                49f, 95f, 0.18f,
                11f, 2700f, 8f, 400f, 8500f, 110f, 0.65f,
                5.5f, 24f, 36f, 0.16f,
                7400f, 3.4f, 17f, 560f,
                overHorizon: false, laserGuided: false, lineOfSight: true, proxyFuse: true),

            new NorthSpec(
                KeyBellthorn, "BELLTHORN", "BELLTHORN_ROUND",
                "AGM-123 Bellthorn", "AGM-123", "AGM123",
                "Heavy twin-canister all-weather supersonic anti-armor missile (9M123 Khrizantema-VM class). Dual-mode tracking holds lock through smoke/terrain clutter before a steep roof-piercing terminal dive.",
                "AGM_heavyx2", "AGM_heavy_single",
                2.24f, 2.04f, false, new[] { new Vector3(-0.058f * 2.24f, -0.121f * 2.24f, 0.14f), new Vector3(0.058f * 2.24f, -0.121f * 2.24f, 0.14f) },
                62f, 65f, 0.16f,
                32f, 4000f, 9f, 500f, 10500f, 95f, 0.85f,
                4.2f, 22f, 30f, 0.24f,
                8400f, 5.2f, 24f, 470f,
                overHorizon: false, laserGuided: false, lineOfSight: true, proxyFuse: false),

            new NorthSpec(
                KeyLodestar, "LODESTAR_RAIL", "LODESTAR_ROUND",
                "AGM-305 Lodestar", "AGM-305", "LMUR",
                "Long-range Man-in-the-Loop (MITL) electro-optical tactical strike missile (Izdeliye 305 / LMUR class). Fire LOAL from cover up to 18 km and retarget mid-flight via HUD [Shift+T], Tactical Map [RMB], or Live EO Nose Camera [\\].",
                "AGM_heavy_single", "AGM_heavy_single",
                2.12f, 2.08f, true, new[] { new Vector3(0f, -0.148f * 2.12f, 0f) },
                105f, 38f, 0.14f,
                165f, 2300f, 9f, 1000f, 18000f, 125f, 1.0f,
                3.2f, 16f, 28f, 0.78f,
                4200f, 68f, 32f, 260f,
                overHorizon: true, laserGuided: false, lineOfSight: false, proxyFuse: false),

            new NorthSpec(
                KeyWhorl, "WHORL", "WHORL_ROUND",
                "AGM-127 Whorl", "AGM-127", "AGM127",
                "Supersonic 6-tube laser beam-riding anti-armor and anti-helicopter missile (9M127 Vikhr-M class). Flies a damped helical spiral corridor at Mach 1.8 with proximity detonation against aerial targets.",
                "AGM2_6Pod", "Rocket2_4Pod",
                2.19f, 2.05f, false, MakeWhorlTubes(2.19f),
                45f, 80f, 0.17f,
                12f, 3400f, 8.5f, 500f, 10500f, 130f, 0.65f,
                3.8f, 25f, 35f, 0.14f,
                10500f, 3.8f, 17f, 620f,
                overHorizon: false, laserGuided: true, lineOfSight: true, proxyFuse: true),

            new NorthSpec(
                KeyMidge, "MIDGE", "MIDGE_ROUND",
                "IRM-S1V Midge", "IRM-S1V", "IRMS1V",
                "Dual-tube 3-band infrared helicopter self-defense missile (9K333 Verba / Igla-S class). Features rapid off-rail snap acquisition and strong 3-band IRCCM against standard flares.",
                "IRMS1_double", "IRMS1_double",
                1.68f, 1.62f, false, new[] { new Vector3(-0.055f * 1.68f, -0.091f * 1.68f, 0.08f), new Vector3(0.055f * 1.68f, -0.091f * 1.68f, 0.08f) },
                11.5f, 24f, 0.08f,
                4.2f, 480f, 2f, 300f, 6500f, 380f, 0.60f,
                3.2f, 28f, 38f, 0.032f,
                3600f, 2.6f, 4.6f, 660f,
                overHorizon: false, laserGuided: false, lineOfSight: true, proxyFuse: true),
        };

        internal static int Install(ArmoryCatalog catalog)
        {
            var art = NorthMeshArt.Load(ExpectedMeshes);
            var mounts = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            int loaded = 0;

            foreach (var spec in Specs)
            {
                try
                {
                    catalog.Group(() =>
                    {
                        var mount = BuildWeapon(catalog, art, spec);
                        mounts[spec.MountKey] = mount;
                    });
                    loaded++;
                }
                catch (Exception ex)
                {
                    catalog.Log($"[Armory North] Reverted {spec.MountKey}: {ex}");
                }
            }

            if (mounts.Count == Specs.Length)
            {
                AttachToHelicopter(catalog, "KA52", mounts, isKa52: true);
                AttachToHelicopter(catalog, "MI28", mounts, isKa52: false);
            }

            catalog.Log($"[Armory North] Ready: {loaded}/{Specs.Length} playable helicopter weapons registered on Ka-52 & Mi-28N.");
            return loaded;
        }

        static WeaponMount BuildWeapon(ArmoryCatalog catalog, Dictionary<string, NorthMeshArt> art, NorthSpec spec)
        {
            if (Encyclopedia.WeaponLookup.ContainsKey(spec.MountKey) || Encyclopedia.Lookup.ContainsKey(spec.UnitKey))
                throw new InvalidOperationException("Duplicate North key " + spec.MountKey);

            var mountDonor = ArmoryCatalog.Find(spec.MountDonor);
            var flightDonor = ArmoryCatalog.Find(spec.FlightDonor);
            var origFlight = flightDonor.info.weaponPrefab;
            var origDef = origFlight.GetComponent<Missile>().definition as MissileDefinition;
            if (!origDef || origDef.unitPrefab != origFlight)
                throw new InvalidOperationException("Invalid flight donor for " + spec.MountKey);

            // 1. Flight definition & flight prefab
            var def = catalog.Copy(origDef);
            var flight = catalog.Template(origFlight, spec.UnitKey);
            var identity = flight.GetComponent<NetworkIdentity>();
            if (!identity) throw new InvalidOperationException("No NetworkIdentity on " + spec.UnitKey);
            identity.ClearSceneId();
            identity.PrefabHash = catalog.ClaimHash("local.armory.north/", spec.UnitKey);

            def.name = def.jsonKey = spec.UnitKey;
            def.unitName = spec.Name;
            def.code = spec.Code;
            def.description = spec.Description;
            def.mass = spec.RoundMass;

            var info = catalog.Copy(flightDonor.info);
            info.name = spec.UnitKey + "_Info";
            info.weaponName = spec.Name;
            info.shortName = spec.ShortName;
            info.description = spec.Description;
            info.weaponPrefab = flight;
            if (spec.MountKey == KeyWhorl && mountDonor.info && mountDonor.info.weaponIcon)
                info.weaponIcon = mountDonor.info.weaponIcon;
            info.blastDamage = spec.Blast;
            info.pierceDamage = spec.Pierce;
            info.armorTierEffectiveness = spec.ArmorTier;
            info.maxSpeed = spec.MotorTopSpeed;
            info.fireInterval = spec.FireInterval;
            info.useWeaponDoors = false;
            info.overHorizon = spec.OverHorizon;
            info.laserGuided = spec.LaserGuided;
            info.missile = true;
            info.bomb = false;
            info.glideBomb = false;
            info.SetMassPerRound(spec.RoundMass);
            var req = info.targetRequirements;
            req.lineOfSight = spec.LineOfSight;
            req.minRange = spec.MinRange;
            req.maxRange = spec.MaxRange;
            req.maxSpeed = spec.MaxTargetSpeed;
            info.targetRequirements = req;

            var missile = flight.GetComponent<Missile>();
            missile.definition = def;
            missile.unitName = spec.Name;
            ArmoryCatalog.MissileInfoField.SetValue(missile, info);
            ArmoryCatalog.MissileMass.SetValue(missile, spec.RoundMass);
            ArmoryCatalog.MissileBlast.SetValue(missile, spec.Blast);
            ArmoryCatalog.MissilePierce.SetValue(missile, spec.Pierce);
            ArmoryCatalog.MissileTorque.SetValue(missile, spec.Torque);
            ArmoryCatalog.MissileGLimit.SetValue(missile, spec.GLimit);
            ArmoryCatalog.MissileMaxTurn.SetValue(missile, spec.MaxTurn);
            ArmoryCatalog.MissileFinArea.SetValue(missile, spec.FinArea);
            ArmoryCatalog.TuneMotor(missile, 0, spec.MotorThrust, spec.MotorBurn, spec.MotorFuel, spec.MotorTopSpeed);

            // Configure native seeker cleanly for each North weapon analog
            var seeker = flight.GetComponent<MissileSeeker>();
            if (seeker) ArmoryCatalog.SeekerProxyFuse.SetValue(seeker, spec.ProxyFuse);

            if (spec.MountKey == KeySpindle)
            {
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    ArmoryCatalog.OptTerrain.SetValue(opt, false);
                    ArmoryCatalog.OptLoft.SetValue(opt, 0.04f);
                    ArmoryCatalog.OptMaxSpeed.SetValue(opt, spec.MaxTargetSpeed);
                    ArmoryCatalog.OptSearchAng.SetValue(opt, 35f);
                }
            }
            else if (spec.MountKey == KeyBellthorn)
            {
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    ArmoryCatalog.OptTerrain.SetValue(opt, true);
                    ArmoryCatalog.OptLoft.SetValue(opt, 0.18f);
                    ArmoryCatalog.OptMaxSpeed.SetValue(opt, spec.MaxTargetSpeed);
                    ArmoryCatalog.OptSearchRad.SetValue(opt, 12000f);
                    ArmoryCatalog.OptSearchAng.SetValue(opt, 45f);
                    var ta = ArmoryCatalog.OptTopAttack.GetValue(opt) as TopAttack;
                    if (ta != null)
                    {
                        ta.Amount = 0.35f;
                        ta.TooCloseRange = 700f;
                        ta.probability = 1f;
                        ArmoryCatalog.SetField(ta, "minRange", 450f);
                        ArmoryCatalog.SetField(ta, "maxRange", 1800f);
                        ArmoryCatalog.SetField(ta, "armorSelective", false);
                    }
                }
            }
            else if (spec.MountKey == KeyLodestar)
            {
                var opt = flight.GetComponent<OpticalSeeker>();
                if (opt)
                {
                    ArmoryCatalog.OptDatalink.SetValue(opt, true);
                    ArmoryCatalog.OptTerrain.SetValue(opt, true);
                    ArmoryCatalog.OptLoft.SetValue(opt, 0.12f);
                    ArmoryCatalog.OptMaxSpeed.SetValue(opt, spec.MaxTargetSpeed);
                    ArmoryCatalog.OptSearchRad.SetValue(opt, 20000f);
                    ArmoryCatalog.OptSearchAng.SetValue(opt, 65f);
                    var ta = ArmoryCatalog.OptTopAttack.GetValue(opt) as TopAttack;
                    if (ta != null) { ta.Amount = 0f; } // Custom MITL + terminal dive handles loft/dive directly
                }
            }
            else if (spec.MountKey == KeyWhorl)
            {
                var laser = flight.GetComponent<LaserSeeker>();
                if (laser)
                {
                    ArmoryCatalog.LaserMaxAngle.SetValue(laser, 45f);
                    ArmoryCatalog.LaserMaxSpeed.SetValue(laser, spec.MaxTargetSpeed);
                    ArmoryCatalog.LaserError.SetValue(laser, 0.08f);
                    ArmoryCatalog.LaserDelay.SetValue(laser, 0.25f);
                }
            }
            else if (spec.MountKey == KeyMidge)
            {
                var ir = flight.GetComponent<IRSeeker>();
                if (ir)
                {
                    ArmoryCatalog.IrFlareRej.SetValue(ir, 16f);
                    // The SAM_IR1 controller delays and damps the turn past the
                    // short-range intercept. Use the game's AAM1 steering response
                    // and AAM3 guidance delay on this clone only. Keep native
                    // collision clearance (tangibleDelay) and lock checks intact.
                    ArmoryCatalog.SetField(missile, "PIDFactors", new PIDFactors(1f, 0f, 0.12f));
                    ArmoryCatalog.SetField(ir, "guidanceDelay", 0.05f);
                }
            }

            // Replace flight missile visual with dedicated North flight round mesh
            NorthMeshArt.ClearDonorRenderers(flight.transform);
            art[spec.RoundMesh].AttachCentered(flight.transform, spec.RoundSize);

            def.unitPrefab = flight;
            catalog.RegisterDefinition(spec.UnitKey, def);

            // 2. Mounted pod / rail prefab with exact tube launch coordinates
            var mountPrefab = catalog.Template(mountDonor.prefab, spec.MountKey);
            NorthMeshArt.ClearDonorRenderers(mountPrefab.transform);
            art[spec.PodMesh].AttachTopFlush(mountPrefab.transform, spec.PodSize);

            var existingChildren = mountPrefab.GetComponentsInChildren<MountedMissile>(true).ToList();
            if (existingChildren.Count == 0)
                throw new InvalidOperationException("Mount donor has no MountedMissile children: " + spec.MountDonor);

            var proto = existingChildren[0];
            // Adjust count of MountedMissile children to exact tube count (e.g. 6 -> 8 for Spindle)
            while (existingChildren.Count < spec.TubeOffsets.Length)
            {
                var extra = Object.Instantiate(proto.gameObject, mountPrefab.transform, false);
                extra.name = $"{spec.MountKey}_Tube{existingChildren.Count}";
                extra.SetActive(true);
                existingChildren.Add(extra.GetComponent<MountedMissile>());
            }
            while (existingChildren.Count > spec.TubeOffsets.Length)
            {
                int last = existingChildren.Count - 1;
                Object.DestroyImmediate(existingChildren[last].gameObject);
                existingChildren.RemoveAt(last);
            }

            for (int i = 0; i < existingChildren.Count; i++)
            {
                var child = existingChildren[i];
                child.transform.SetParent(mountPrefab.transform, false);
                child.transform.localPosition = spec.TubeOffsets[i];
                child.transform.localRotation = Quaternion.identity;
                child.transform.localScale = Vector3.one;
                child.info = info;
                child.ammo = 1;
                // Forward rail launch (RailDirection.forward == 0) straight out of each tube / off APU-305 rail
                ArmoryCatalog.MountedRailDir.SetValue(child, Enum.ToObject(ArmoryCatalog.MountedRailDir.FieldType, 0));
                ArmoryCatalog.MountedRailLen.SetValue(child, spec.ShowMountedRounds ? 1.15f : 1.55f);
                ArmoryCatalog.MountedRailSpd.SetValue(child, spec.ShowMountedRounds ? 18f : 28f);
                ArmoryCatalog.MountedRailDel.SetValue(child, 0f);
                ArmoryCatalog.MountedBayDoors.SetValue(child, Array.Empty<BayDoor>());
                if (spec.ShowMountedRounds)
                    art[spec.RoundMesh].AttachCentered(child.transform, spec.RoundSize);
            }

            // 3. WeaponMount ScriptableObject
            var row = catalog.Copy(mountDonor);
            row.name = row.jsonKey = spec.MountKey;
            row.info = info;
            row.prefab = mountPrefab;
            row.ammo = spec.TubeOffsets.Length;
            row.emptyMass = spec.EmptyMass;
            row.mass = spec.EmptyMass + spec.RoundMass * row.ammo;
            row.drag = spec.Drag;
            row.emptyDrag = spec.Drag * 0.7f;
            row.mountName = row.ammo > 1 ? $"{spec.Name} x{row.ammo}" : spec.Name;
            catalog.RegisterMount(spec.MountKey, row);

            catalog.Log($"[Armory North] {spec.MountKey} -> {row.mountName} ({spec.ShortName}) tubes={row.ammo} id={identity.PrefabHash:X8}");
            return row;
        }

        static void AttachToHelicopter(ArmoryCatalog catalog, string aircraftKey, Dictionary<string, WeaponMount> mounts, bool isKa52)
        {
            if (!Encyclopedia.Lookup.TryGetValue(aircraftKey, out var unit) ||
                !(unit is AircraftDefinition def) || !def.unitPrefab)
            {
                catalog.Log($"[Armory North] {aircraftKey} is not installed; North mounts remain registered in Encyclopedia.");
                return;
            }

            try
            {
                catalog.Group(() =>
                {
                    var wm = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                    var sets = wm?.hardpointSets;
                    if (sets == null || sets.Length < 4)
                        throw new InvalidOperationException($"Unexpected hardpoint layout on {aircraftKey}");

                    var spindle = mounts[KeySpindle];
                    var bellthorn = mounts[KeyBellthorn];
                    var lodestar = mounts[KeyLodestar];
                    var whorl = mounts[KeyWhorl];
                    var midge = mounts[KeyMidge];

                    void AddOption(int setIdx, WeaponMount m)
                    {
                        var opts = sets[setIdx]?.weaponOptions;
                        if (opts == null || opts.Contains(m)) return;
                        opts.Add(m);
                        catalog.RevertWith(() => opts.Remove(m));
                    }

                    // Set 1: Inner wing pylons (both Ka-52 & Mi-28N)
                    AddOption(1, lodestar);
                    AddOption(1, spindle);
                    AddOption(1, bellthorn);
                    AddOption(1, whorl);

                    // Set 2: Mid wing pylons (Ka-52) / Outer-Left pylon (Mi-28N)
                    AddOption(2, lodestar);
                    AddOption(2, spindle);
                    AddOption(2, bellthorn);
                    AddOption(2, whorl);
                    AddOption(2, midge);

                    // Set 3: Outer wing pylons (Ka-52) / Outer-Right pylon (Mi-28N)
                    if (isKa52)
                    {
                        AddOption(3, midge);
                        AddOption(3, whorl);
                    }
                    else
                    {
                        AddOption(3, lodestar);
                        AddOption(3, spindle);
                        AddOption(3, bellthorn);
                        AddOption(3, whorl);
                        AddOption(3, midge);
                    }

                    // Append Armory North combat presets without disturbing any existing presets
                    var parameters = def.aircraftParameters;
                    if (parameters == null) return;
                    var originals = parameters.StandardLoadouts ?? Array.Empty<StandardLoadout>();
                    var gun = sets[0]?.weaponOptions?.FirstOrDefault(w => w != null);

                    StandardLoadout MakePreset(string name, float fuel, WeaponMount s1, WeaponMount s2, WeaponMount s3) =>
                        new StandardLoadout
                        {
                            Name = name,
                            FuelRatio = fuel,
                            disabled = false,
                            loadout = Loads035.Row(new[] { gun, s1, s2, s3 })
                        };

                    var added = isKa52
                        ? new[]
                        {
                            MakePreset("LMUR Stand-Off", 0.78f, lodestar, bellthorn, midge),
                            MakePreset("LMUR Heavy Strike", 0.72f, lodestar, lodestar, midge),
                            MakePreset("Ataka Tank Hunter", 0.78f, spindle, whorl, midge),
                            MakePreset("Khrizantema Heavy AT", 0.78f, bellthorn, spindle, midge),
                        }
                        : new[]
                        {
                            MakePreset("LMUR Stand-Off", 0.75f, lodestar, bellthorn, midge),
                            MakePreset("LMUR Heavy Strike", 0.70f, lodestar, lodestar, lodestar),
                            MakePreset("Ataka Tank Hunter", 0.78f, spindle, whorl, midge),
                            MakePreset("Khrizantema Heavy AT", 0.78f, bellthorn, spindle, midge),
                        };

                    // Avoid duplicates if a preset with the same name already exists
                    var existingNames = new HashSet<string>(originals.Where(x => x != null).Select(x => x.Name), StringComparer.Ordinal);
                    var fresh = added.Where(x => !existingNames.Contains(x.Name)).ToArray();
                    if (fresh.Length > 0)
                    {
                        catalog.RevertWith(() => parameters.StandardLoadouts = originals);
                        parameters.StandardLoadouts = originals.Concat(fresh).ToArray();
                    }
                    catalog.Log($"[Armory North] Attached 5 weapons and {fresh.Length} presets to {aircraftKey}.");
                });
            }
            catch (Exception ex)
            {
                catalog.Log($"[Armory North] Failed attaching to {aircraftKey}: {ex}");
            }
        }
    }
}
