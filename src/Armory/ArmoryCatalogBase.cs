using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ArmoryRuntime
{
    // Shared transactional catalog helper for Armory East and Armory North runtime registrations.
    // Every group prepares private copies and rolls back cleanly in reverse order on any error.
    internal sealed class ArmoryCatalog
    {
        internal static readonly FieldInfo MissileInfoField = AccessTools.Field(typeof(Missile), "info");
        internal static readonly FieldInfo MissileTorque = AccessTools.Field(typeof(Missile), "torque");
        internal static readonly FieldInfo MissileGLimit = AccessTools.Field(typeof(Missile), "gLimit");
        internal static readonly FieldInfo MissileMaxTurn = AccessTools.Field(typeof(Missile), "maxTurnRate");
        internal static readonly FieldInfo MissileFinArea = AccessTools.Field(typeof(Missile), "finArea");
        internal static readonly FieldInfo MissileMass = AccessTools.Field(typeof(Missile), "mass");
        internal static readonly FieldInfo MissileBlast = AccessTools.Field(typeof(Missile), "blastYield");
        internal static readonly FieldInfo MissilePierce = AccessTools.Field(typeof(Missile), "pierceDamage");
        internal static readonly FieldInfo MissileMotors = AccessTools.Field(typeof(Missile), "motors");
        internal static readonly FieldInfo MissileSeekerField = AccessTools.Field(typeof(Missile), "seeker");

        internal static readonly Type MotorType = AccessTools.Inner(typeof(Missile), "Motor");
        internal static readonly FieldInfo MotorThrust = AccessTools.Field(MotorType, "thrust");
        internal static readonly FieldInfo MotorBurnTime = AccessTools.Field(MotorType, "burnTime");
        internal static readonly FieldInfo MotorFuelMass = AccessTools.Field(MotorType, "fuelMass");
        internal static readonly FieldInfo MotorTopSpeed = AccessTools.Field(MotorType, "topSpeed");
        internal static readonly FieldInfo MotorDelay = AccessTools.Field(MotorType, "delayTimer");
        internal static readonly FieldInfo MotorTvc = AccessTools.Field(MotorType, "thrustVectoring");

        internal static readonly FieldInfo SeekerProxyFuse = AccessTools.Field(typeof(MissileSeeker), "proximityFuse");
        internal static readonly FieldInfo SeekerWarning = AccessTools.Field(typeof(MissileSeeker), "triggerMissileWarning");
        internal static readonly FieldInfo IrFlareRej = AccessTools.Field(typeof(IRSeeker), "flareRejectionBase");
        internal static readonly FieldInfo IrFlareRejExtra = AccessTools.Field(typeof(IRSeeker), "flareRejectionExtra");
        internal static readonly FieldInfo IrExtraStart = AccessTools.Field(typeof(IRSeeker), "extraRejectionStartTime");
        internal static readonly FieldInfo IrExtraEnd = AccessTools.Field(typeof(IRSeeker), "extraRejectionEndTime");
        internal static readonly FieldInfo IrPosError = AccessTools.Field(typeof(IRSeeker), "positionalError");
        internal static readonly FieldInfo IrDriftRate = AccessTools.Field(typeof(IRSeeker), "driftRate");
        internal static readonly FieldInfo ArhLoft = AccessTools.Field(typeof(ARHSeeker), "loftAmount");
        internal static readonly FieldInfo ArhTermRange = AccessTools.Field(typeof(ARHSeeker), "terminalRange");
        internal static readonly FieldInfo ArhJamTol = AccessTools.Field(typeof(ARHSeeker), "jamTolerance");
        internal static readonly FieldInfo ArhHomeOnJam = AccessTools.Field(typeof(ARHSeeker), "homeOnJam");
        internal static readonly FieldInfo ArhHomingDelay = AccessTools.Field(typeof(ARHSeeker), "homingLockDelay");
        internal static readonly FieldInfo ArhDatalinkErr = AccessTools.Field(typeof(ARHSeeker), "datalinkPositionalError");
        internal static readonly FieldInfo ArhMinReacq = AccessTools.Field(typeof(ARHSeeker), "minReacquireRange");
        internal static readonly FieldInfo ArhMaxDatalinkAng = AccessTools.Field(typeof(ARHSeeker), "maxDatalinkAngle");
        internal static readonly FieldInfo ArhMaxTrackAng = AccessTools.Field(typeof(ARHSeeker), "maxTrackingAngle");
        internal static readonly FieldInfo ArhLockPersev = AccessTools.Field(typeof(ARHSeeker), "lockPerseverance");
        internal static readonly FieldInfo ArhRadarParams = AccessTools.Field(typeof(ARHSeeker), "radarParameters");
        internal static readonly FieldInfo ArmLoft = AccessTools.Field(typeof(ARMSeeker), "loftAmount");
        internal static readonly FieldInfo ArmInertialDrift = AccessTools.Field(typeof(ARMSeeker), "inertialDrift");
        internal static readonly FieldInfo OptBombAirburst = AccessTools.Field(typeof(OpticalSeekerBomb), "airburstHeight");
        internal static readonly FieldInfo OptBombAltFuse = AccessTools.Field(typeof(OpticalSeekerBomb), "altitudeFuseHeight");
        internal static readonly FieldInfo MissileImpactFuseDelay = AccessTools.Field(typeof(Missile), "impactFuseDelay");
        internal static readonly FieldInfo OptDatalink = AccessTools.Field(typeof(OpticalSeeker), "useDatalink");
        internal static readonly FieldInfo OptTerrain = AccessTools.Field(typeof(OpticalSeeker), "terrainAvoidance");
        internal static readonly FieldInfo OptLoft = AccessTools.Field(typeof(OpticalSeeker), "loftAmount");
        internal static readonly FieldInfo OptMaxSpeed = AccessTools.Field(typeof(OpticalSeeker), "maxTargetSpeed");
        internal static readonly FieldInfo OptSearchRad = AccessTools.Field(typeof(OpticalSeeker), "searchRadius");
        internal static readonly FieldInfo OptSearchAng = AccessTools.Field(typeof(OpticalSeeker), "searchAngle");
        internal static readonly FieldInfo OptTopAttack = AccessTools.Field(typeof(OpticalSeeker), "topAttack");
        internal static readonly FieldInfo OptJink = AccessTools.Field(typeof(OpticalSeeker), "jinkEvasion");
        internal static readonly FieldInfo CruiseAlt = AccessTools.Field(typeof(OpticalSeekerCruiseMissile), "altitudeTarget");
        internal static readonly FieldInfo CruiseTermRange = AccessTools.Field(typeof(OpticalSeekerCruiseMissile), "terminalRange");
        internal static readonly FieldInfo CruiseTopAttack = AccessTools.Field(typeof(OpticalSeekerCruiseMissile), "topAttack");
        internal static readonly FieldInfo CruiseJink = AccessTools.Field(typeof(OpticalSeekerCruiseMissile), "jinkEvasion");
        internal static readonly FieldInfo CruiseTermBoost = AccessTools.Field(typeof(OpticalSeekerCruiseMissile), "terminalBoost");
        internal static readonly FieldInfo LaserMaxAngle = AccessTools.Field(typeof(LaserSeeker), "maxSeekerAngle");
        internal static readonly FieldInfo LaserMaxSpeed = AccessTools.Field(typeof(LaserSeeker), "maxTargetSpeed");
        internal static readonly FieldInfo LaserError = AccessTools.Field(typeof(LaserSeeker), "errorRate");
        internal static readonly FieldInfo LaserDelay = AccessTools.Field(typeof(LaserSeeker), "guidanceDelay");

        internal static readonly FieldInfo MountedRailDir = AccessTools.Field(typeof(MountedMissile), "railDirection");
        internal static readonly FieldInfo MountedRailLen = AccessTools.Field(typeof(MountedMissile), "railLength");
        internal static readonly FieldInfo MountedRailSpd = AccessTools.Field(typeof(MountedMissile), "railSpeed");
        internal static readonly FieldInfo MountedRailDel = AccessTools.Field(typeof(MountedMissile), "railDelay");
        internal static readonly FieldInfo MountedBayDoors = AccessTools.Field(typeof(MountedMissile), "bayDoors");

        internal readonly Encyclopedia Book;
        internal readonly Transform Library;
        readonly HashSet<int> ids = new HashSet<int>();
        readonly Stack<Action> undo = new Stack<Action>();
        internal readonly Action<string> Log;

        internal ArmoryCatalog(Encyclopedia book, Action<string> log)
        {
            Book = book;
            Log = log;
            var root = new GameObject("Armory.Unified.Templates");
            root.SetActive(false);
            Object.DontDestroyOnLoad(root);
            Library = root.transform;
            foreach (var d in Encyclopedia.Lookup.Values)
            {
                if (!d || !d.unitPrefab) continue;
                var id = d.unitPrefab.GetComponent<NetworkIdentity>();
                if (id) ids.Add(id.PrefabHash);
            }
        }

        internal void Group(Action build)
        {
            try { build(); undo.Clear(); }
            catch { while (undo.Count > 0) undo.Pop()(); throw; }
        }

        internal void RevertWith(Action action) => undo.Push(action);

        internal T Copy<T>(T original) where T : ScriptableObject
        {
            var value = Object.Instantiate(original);
            undo.Push(() => Object.Destroy(value));
            return value;
        }

        internal GameObject Template(GameObject original, string key)
        {
            var value = Object.Instantiate(original, Library, false);
            undo.Push(() => Object.Destroy(value));
            value.name = key;
            value.SetActive(true);
            return value;
        }

        internal void Index(INetworkDefinition item)
        {
            item.LookupIndex = Book.IndexLookup.Count;
            Book.IndexLookup.Add(item);
            undo.Push(() => Book.IndexLookup.RemoveAt(Book.IndexLookup.Count - 1));
        }

        internal int ClaimHash(string namespacePrefix, string key)
        {
            int hash = StableId(namespacePrefix, key);
            if (hash == 0 || !ids.Add(hash))
                throw new InvalidOperationException("Prefab ID conflict " + namespacePrefix + key);
            undo.Push(() => ids.Remove(hash));
            return hash;
        }

        internal static int StableId(string namespacePrefix, string key)
        {
            unchecked
            {
                uint hash = 2166136261u;
                string full = namespacePrefix + key;
                for (int i = 0; i < full.Length; i++)
                    hash = (hash ^ full[i]) * 16777619u;
                return (int)hash;
            }
        }

        internal static WeaponMount Find(string key)
        {
            if (!Encyclopedia.WeaponLookup.TryGetValue(key, out var src) || !src || !src.prefab ||
                !src.info || !src.info.weaponPrefab)
                throw new InvalidOperationException("Missing game row " + key);
            return src;
        }

        internal void RegisterDefinition(string unitKey, MissileDefinition def)
        {
            def.CacheMass();
            Encyclopedia.Lookup.Add(unitKey, def);
            Book.missiles.Add(def);
            undo.Push(() => { Book.missiles.Remove(def); Encyclopedia.Lookup.Remove(unitKey); });
            Index(def);
        }

        internal void RegisterMount(string rowKey, WeaponMount row)
        {
            Encyclopedia.WeaponLookup.Add(rowKey, row);
            Book.weaponMounts.Add(row);
            undo.Push(() => { Book.weaponMounts.Remove(row); Encyclopedia.WeaponLookup.Remove(rowKey); });
            Index(row);
        }

        internal static void TuneMotor(Missile m, int stage, float thrust = -1f, float burnTime = -1f, float fuelMass = -1f, float topSpeed = -1f, float tvc = -1f)
        {
            var arr = MissileMotors.GetValue(m) as Array;
            if (arr == null || stage < 0 || stage >= arr.Length) return;
            var motor = arr.GetValue(stage);
            if (motor == null) return;
            if (thrust > 0f) MotorThrust.SetValue(motor, thrust);
            if (burnTime > 0f) MotorBurnTime.SetValue(motor, burnTime);
            if (fuelMass > 0f) MotorFuelMass.SetValue(motor, fuelMass);
            if (topSpeed > 0f) MotorTopSpeed.SetValue(motor, topSpeed);
            if (tvc >= 0f) MotorTvc.SetValue(motor, tvc);
        }

        internal static void ScaleMotors(Missile m, float thrustMult, float burnMult, float topSpeedOverride = -1f)
        {
            var arr = MissileMotors.GetValue(m) as Array;
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                var motor = arr.GetValue(i);
                if (motor == null) continue;
                if (thrustMult > 0f) MotorThrust.SetValue(motor, (float)MotorThrust.GetValue(motor) * thrustMult);
                if (burnMult > 0f) MotorBurnTime.SetValue(motor, (float)MotorBurnTime.GetValue(motor) * burnMult);
                if (topSpeedOverride > 0f) MotorTopSpeed.SetValue(motor, topSpeedOverride);
            }
        }

        internal static void SetField(object target, string fieldName, object value)
        {
            if (target == null) return;
            var f = AccessTools.Field(target.GetType(), fieldName);
            if (f != null) f.SetValue(target, value);
        }

        // Nuclear Option's Missile.UserCode_RpcDetonate skips DamageEffects.BlastFrag whenever
        // blastYield > 200 kg TNT, relying solely on Shockwave components inside warhead.*Effect.
        // Ensure every Armory heavy-HE (>200 kg) and nuclear weapon carries authentic Shockwave effects!
        internal static void AuditAndFixHeavyWarheads(Encyclopedia book, Action<string> log)
        {
            if (book == null || Encyclopedia.Lookup == null || Encyclopedia.WeaponLookup == null) return;
            var fWarhead = AccessTools.Field(typeof(Missile), "warhead");
            if (fWarhead == null) return;

            Missile FindRefMissile(string mountKey)
            {
                if (Encyclopedia.WeaponLookup.TryGetValue(mountKey, out var wm) && wm && wm.info && wm.info.weaponPrefab)
                    return wm.info.weaponPrefab.GetComponent<Missile>();
                return null;
            }

            var refHe = FindRefMissile("bomb_penetrator1_mount") ?? FindRefMissile("CruiseMissile1_internal");
            var refNuke20 = FindRefMissile("CruiseMissile20kt_internalx2");
            Missile refNuke250 = null;
            if (Encyclopedia.Lookup.TryGetValue("nuclearBomb1_strategic", out var nb250) && nb250 && nb250.unitPrefab)
                refNuke250 = nb250.unitPrefab.GetComponent<Missile>();
            if (!refNuke250) refNuke250 = refNuke20;

            bool HasShockwave(GameObject go) => go != null && go.GetComponentInChildren<Shockwave>(true) != null;
            string[] effectFields = { "airEffect", "armorEffect", "terrainEffect", "waterSurfaceEffect", "underwaterEffect", "fizzleEffect" };

            int fixedHe = 0, fixedNuke = 0;
            foreach (var kv in Encyclopedia.Lookup)
            {
                if (!(kv.Value is MissileDefinition md) || !md.unitPrefab) continue;
                string k = kv.Key;
                if (!k.StartsWith("ARMORY_", StringComparison.Ordinal) &&
                    !k.StartsWith("TU160_", StringComparison.Ordinal) &&
                    !k.StartsWith("J35_", StringComparison.Ordinal))
                    continue;
                var m = md.unitPrefab.GetComponent<Missile>();
                if (!m) continue;
                float blast = (float)MissileBlast.GetValue(m);
                if (blast <= 200f) continue;

                var wh = fWarhead.GetValue(m);
                if (wh == null) continue;
                var wt = wh.GetType();
                var wi = m.GetWeaponInfo();
                bool isNuke = (wi != null && wi.nuclear) || blast >= 500000f;

                if (isNuke)
                {
                    var srcM = (blast >= 100000000f && refNuke250 != null) ? refNuke250 : refNuke20;
                    if (!srcM) continue;
                    var srcWh = fWarhead.GetValue(srcM);
                    if (srcWh == null) continue;
                    var airE = wt.GetField("airEffect", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(wh) as GameObject;
                    var terE = wt.GetField("terrainEffect", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(wh) as GameObject;
                    bool wantUpgrade = !HasShockwave(airE) || !HasShockwave(terE) ||
                        (blast >= 100000000f && airE != null && airE.name.IndexOf("250kt", StringComparison.OrdinalIgnoreCase) < 0) ||
                        (blast >= 20000000f && airE != null && airE.name.IndexOf("1kt", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (wantUpgrade)
                    {
                        foreach (var fn in effectFields)
                        {
                            var ef = AccessTools.Field(wt, fn);
                            if (ef != null) ef.SetValue(wh, ef.GetValue(srcWh));
                        }
                        fixedNuke++;
                    }
                }
                else if (refHe != null)
                {
                    var airE = AccessTools.Field(wt, "airEffect")?.GetValue(wh) as GameObject;
                    var armE = AccessTools.Field(wt, "armorEffect")?.GetValue(wh) as GameObject;
                    var terE = AccessTools.Field(wt, "terrainEffect")?.GetValue(wh) as GameObject;
                    if (!HasShockwave(airE) || !HasShockwave(armE) || !HasShockwave(terE))
                    {
                        var srcWh = fWarhead.GetValue(refHe);
                        if (srcWh != null)
                        {
                            foreach (var fn in effectFields)
                            {
                                var ef = AccessTools.Field(wt, fn);
                                if (ef != null) ef.SetValue(wh, ef.GetValue(srcWh));
                            }
                            fixedHe++;
                        }
                    }
                }
            }
            if (fixedHe > 0 || fixedNuke > 0)
                log?.Invoke($"[Armory Warheads] Upgraded Shockwave effects on {fixedHe} heavy-HE and {fixedNuke} nuclear weapons.");
        }

        // Single-source-of-truth prefab CCM calibration for ALL Armory air-to-air missiles (Core + East + North + West + Europe + Gap):
        // sets native 0.35.4 IRSeeker ramp-up IRCCM & FPA precision fields and calibrated AESA RadarParams / ECCM / HOJ fields.
        internal static void ApplyAamCounterCountermeasures(Encyclopedia book, Action<string> log)
        {
            if (book == null || Encyclopedia.Lookup == null) return;
            int irCount = 0, arhCount = 0;
            foreach (var kv in ArmoryFlightProfiles.ByUnitKey)
            {
                var spec = kv.Value;
                if (spec == null || (spec.IrCcm == null && spec.ArhEccm == null)) continue;
                if (!Encyclopedia.Lookup.TryGetValue(kv.Key, out var ud) || !(ud is MissileDefinition md) || !md.unitPrefab)
                    continue;
                var go = md.unitPrefab;
                if (spec.IrCcm != null)
                {
                    var ir = go.GetComponent<IRSeeker>();
                    if (ir)
                    {
                        var c = spec.IrCcm;
                        IrFlareRej?.SetValue(ir, c.BaseRejection);
                        IrFlareRejExtra?.SetValue(ir, c.ExtraRejection);
                        IrExtraStart?.SetValue(ir, c.RampStart);
                        IrExtraEnd?.SetValue(ir, c.RampEnd);
                        if (c.PosError > 0f) IrPosError?.SetValue(ir, c.PosError);
                        if (c.DriftRate > 0f) IrDriftRate?.SetValue(ir, c.DriftRate);
                        if (c.StealthNoWarn) SeekerWarning?.SetValue(ir, false);
                        irCount++;
                    }
                }
                if (spec.ArhEccm != null)
                {
                    var arh = go.GetComponent<ARHSeeker>();
                    if (arh)
                    {
                        var e = spec.ArhEccm;
                        ArhHomeOnJam?.SetValue(arh, e.HomeOnJam);
                        ArhJamTol?.SetValue(arh, e.JamTolerance);
                        ArhLockPersev?.SetValue(arh, e.LockPerseverance);
                        ArhHomingDelay?.SetValue(arh, e.HomingLockDelay);
                        ArhDatalinkErr?.SetValue(arh, e.DatalinkError);
                        ArhMinReacq?.SetValue(arh, e.MinReacquireRange);
                        if (e.TwoWayDatalink || e.HomeOnJam)
                        {
                            ArhMaxDatalinkAng?.SetValue(arh, 180f);
                            float curTrack = ArhMaxTrackAng != null ? (float)ArhMaxTrackAng.GetValue(arh) : 60f;
                            ArhMaxTrackAng?.SetValue(arh, Mathf.Max(curTrack, 75f));
                        }
                        if (e.MinTerminalRange > 0f && ArhTermRange != null)
                        {
                            float curTerm = (float)ArhTermRange.GetValue(arh);
                            ArhTermRange.SetValue(arh, Mathf.Max(curTerm, e.MinTerminalRange));
                        }
                        if (ArhRadarParams != null)
                        {
                            var rp = (RadarParams)ArhRadarParams.GetValue(arh);
                            if (e.MinRadarRange > 0f && rp.maxRange < e.MinRadarRange) rp.maxRange = e.MinRadarRange;
                            rp.maxSignal = e.MaxSignal;
                            rp.minSignal = e.MinSignal;
                            rp.clutterFactor = e.ClutterFactor;
                            rp.dopplerFactor = e.DopplerFactor;
                            ArhRadarParams.SetValue(arh, rp);
                        }
                        arhCount++;
                    }
                }
            }
            log?.Invoke($"[Armory CCM] Calibrated authentic counter-countermeasures on {irCount} IR and {arhCount} ARH air-to-air missiles.");
        }
    }
}
