using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace ArmoryRuntime
{
    // Unified flight & guidance engine for ALL Armory weapons:
    //   - Core Armory: Ramrod ballistic coast, Skewer boost-glide & ECM, Longbow Loft & ECCM, Fang IRCCM
    //   - Armory North: Ataka flat supersonic, Khrizantema all-weather roof-attack, LMUR LOAL+MITL,
    //                   Vikhr-M helical laser beam-rider, Verba 3-band IRCCM snap-turn
    //   - Armory East: all 27 IR / ARH / ARM / AGM / Cruise / AShM / Glide / Bomb profiles
    //
    // Preserves exact Harmony IDs "local.longbow.eccm" and "local.longbow.loft" so MiG-31BM's
    // [HarmonyBefore("local.longbow.eccm")] and ARHSeeker.Seek transpilers compose seamlessly.
    public static class ArmoryFlightSystem
    {
        internal sealed class FlightState
        {
            internal FlightProfileSpec Spec;
            internal GlobalPosition Launch;
            internal Vector3 Direction;
            internal float Range;
            internal float Progress;
            internal float Seed;
            internal float NextScan;
            internal float JamUntil;
            internal float SideOffset;
            internal float LastLoft;
            internal float BaseTorque;
            internal float BaseTurn;
            internal float BaseTopSpeed;
            internal float BaseThrust;
            internal int Charges = 16;
            internal int Bursts;
            internal int JamEvents;
            internal bool Failed;
            internal bool Terminal;
            internal bool Impact;
            internal bool SprintActive;
            internal bool SnapApplied;
            internal bool SnapRestored;
            internal bool TargetLostNotified;
            internal float OrbitStart;
            internal float LastMemoryTime;
            internal GlobalPosition MemoryPos;
            internal Vector3 MemoryVel;
            internal bool HasMemory;
            internal Unit LockedTarget;
            internal string Phase = "launch";
            internal float FlareBlankUntil;
            internal int FlaresRejected;
            internal int FlareBlankCount;
        }

        internal static bool EnableCoreProfiles = true;
        internal static bool EnableEastNorthProfiles = true;
        internal static bool EnableSkewerEcm = true;
        internal static bool EnableIrccm = true;
        internal static bool EnableEccm = true;

        static ManualLogSource log;
        static readonly ConditionalWeakTable<Missile, FlightState> States = new ConditionalWeakTable<Missile, FlightState>();
        static readonly ConditionalWeakTable<ARHSeeker, ArhFlight> ArhStates = new ConditionalWeakTable<ARHSeeker, ArhFlight>();

        sealed class ArhFlight
        {
            internal Missile Missile;
            internal FlightProfileSpec Spec;
            internal Unit Target;
            internal GlobalPosition Launch;
            internal Vector3 Direction;
            internal float HorizontalRange;
            internal float LaunchRange;
            internal float Progress;
            internal float Offset;
            internal float Seed;
            internal bool HasSpec;
            internal bool LoftAttempted;
            internal bool Eligible;
            internal bool HandedOff;
            internal bool DualPulseTriggered;
            internal float DualPulseEnd;
            internal float SavedThrust;
            internal float BaseTorque;
            internal float BaseTurn;
            internal bool SnapApplied;
            internal bool SnapRestored;
            internal float LastEvalStamp = -1f;
            internal bool HojActive;
            internal bool DualIrActive;
            internal int HojTicks;
            internal int DualIrTicks;
            internal int ChaffRejected;
            internal int PodJamsRejected;
            internal float LastPodJamTime = -99f;
            internal Unit LastPodJammer;
        }

        // Cached fast reflection accessors (validated once at Install)
        static AccessTools.FieldRef<Missile, GlobalPosition> Aimpoint;
        static AccessTools.FieldRef<Missile, Unit> MissileTarget;
        static AccessTools.FieldRef<Missile, Vector3> TargetVelocity;
        static AccessTools.FieldRef<Missile, float> GLimit;
        static AccessTools.FieldRef<Missile, float> TurnRate;
        static AccessTools.FieldRef<Missile, float> Torque;
        static AccessTools.FieldRef<Missile, float> FinArea;
        static AccessTools.FieldRef<Missile, AnimationCurve> Lift;
        static FieldInfo MotorsField;
        static FieldInfo MotorThrustField;
        static FieldInfo MotorTopSpeedField;

        static AccessTools.FieldRef<IRSeeker, float> IrFlareRejection;
        static AccessTools.FieldRef<IRSeeker, float> IrFlareRejectionCurrent;
        static AccessTools.FieldRef<IRSeeker, GlobalPosition> IrKnownPos;
        static AccessTools.FieldRef<IRSeeker, Vector3> IrKnownVel;
        static AccessTools.FieldRef<IRSeeker, bool> IrAchievedLock;
        static AccessTools.FieldRef<IRSeeker, float> IrDazzleAmount;
        static AccessTools.FieldRef<IRSeeker, IRSource> IrTargetField;
        static AccessTools.FieldRef<IRSeeker, float> IrMaxLead;
        static AccessTools.FieldRef<IRSeeker, float> IrTopSpeed;
        static AccessTools.FieldRef<IRSeeker, Missile> SeekerMissile;
        static AccessTools.FieldRef<MissileSeeker, Unit> SeekerTarget;
        static Func<IRSeeker, Vector3, float> IrAspectCoef;
        static Func<IRSeeker, float, float> IrRangeCoef;
        static Func<IRSeeker, Vector3, float> IrBgBrightness;
        static Action<IRSeeker> IrLoseLock;

        static AccessTools.FieldRef<ARHSeeker, float> ArhGuidanceDelay;
        static AccessTools.FieldRef<ARHSeeker, GlobalPosition> ArhKnownPos;
        static AccessTools.FieldRef<ARHSeeker, Vector3> ArhKnownVel;
        static AccessTools.FieldRef<ARHSeeker, bool> ArhHomeOnJam;
        static AccessTools.FieldRef<ARHSeeker, float> ArhJamTolerance;
        static AccessTools.FieldRef<ARHSeeker, float> ArhJamAccum;
        static AccessTools.FieldRef<ARHSeeker, bool> ArhIsJammed;
        static AccessTools.FieldRef<ARHSeeker, bool> ArhRadarLock;
        static AccessTools.FieldRef<ARHSeeker, float> ArhReturnStrength;
        static AccessTools.FieldRef<ARHSeeker, float> ArhTimeWithoutReturn;
        static AccessTools.FieldRef<ARHSeeker, RadarParams> ArhRadarParams;
        static AccessTools.FieldRef<ARHSeeker, float> ArhMaxTrackAng;
        static AccessTools.FieldRef<ARHSeeker, float> ArhTermRange;
        static AccessTools.FieldRef<ARHSeeker, float> ArhLastActiveAttempt;

        static AccessTools.FieldRef<ARMSeeker, GlobalPosition> ArmKnownPos;
        static AccessTools.FieldRef<ARMSeeker, Vector3> ArmKnownVel;
        static AccessTools.FieldRef<ARMSeeker, Radar> ArmTargetedRadar;

        static AccessTools.FieldRef<LaserSeeker, GlobalPosition> LaserKnownPos;
        static AccessTools.FieldRef<LaserSeeker, Vector3> LaserKnownVel;
        static AccessTools.FieldRef<LaserSeeker, bool> LaserHasLock;

        static AccessTools.FieldRef<OpticalSeeker, GlobalPosition> OptKnownPos;
        static AccessTools.FieldRef<OpticalSeeker, Vector3> OptKnownVel;
        static AccessTools.FieldRef<OpticalSeeker, bool> OptHasVisual;
        static AccessTools.FieldRef<OpticalSeeker, Transform> OptTargetTransform;

        static AccessTools.FieldRef<OpticalSeekerBomb, GlobalPosition> OptBombKnownPos;
        static AccessTools.FieldRef<OpticalSeekerBomb, Vector3> OptBombKnownVel;
        static AccessTools.FieldRef<OpticalSeekerBomb, float> OptBombAirburst;

        static AccessTools.FieldRef<OpticalSeekerCruiseMissile, GlobalPosition> CruiseKnownPos;
        static AccessTools.FieldRef<OpticalSeekerCruiseMissile, GlobalPosition> CruiseAimPos;
        static AccessTools.FieldRef<OpticalSeekerCruiseMissile, bool> CruiseTerminalMode;

        static AccessTools.FieldRef<BallisticMissileGuidance, GlobalPosition> BallisticKnownPos;
        static AccessTools.FieldRef<BallisticMissileGuidance, float> BallisticArmDelay;
        static AccessTools.FieldRef<SubmunitionDispenser, Missile> DispenserMissile;
        static AccessTools.FieldRef<SubmunitionDispenser, float> DispenserDist;

        static Harmony eccmHarmony;
        static Harmony loftHarmony;

        internal static void Install(Harmony mainHarmony, ManualLogSource logger)
        {
            log = logger;
            try
            {
                Aimpoint = AccessTools.FieldRefAccess<Missile, GlobalPosition>("aimPoint");
                MissileTarget = AccessTools.FieldRefAccess<Missile, Unit>("target");
                TargetVelocity = AccessTools.FieldRefAccess<Missile, Vector3>("targetVel");
                GLimit = AccessTools.FieldRefAccess<Missile, float>("gLimit");
                TurnRate = AccessTools.FieldRefAccess<Missile, float>("maxTurnRate");
                Torque = AccessTools.FieldRefAccess<Missile, float>("torque");
                FinArea = AccessTools.FieldRefAccess<Missile, float>("finArea");
                Lift = AccessTools.FieldRefAccess<Missile, AnimationCurve>("liftCurve");
                MotorsField = AccessTools.Field(typeof(Missile), "motors");
                var motorType = MotorsField.FieldType.GetElementType();
                MotorThrustField = AccessTools.Field(motorType, "thrust");
                MotorTopSpeedField = AccessTools.Field(motorType, "topSpeed");

                SeekerMissile = AccessTools.FieldRefAccess<IRSeeker, Missile>("missile");
                SeekerTarget = AccessTools.FieldRefAccess<MissileSeeker, Unit>("targetUnit");
                IrFlareRejection = AccessTools.FieldRefAccess<IRSeeker, float>("flareRejectionBase");
                IrFlareRejectionCurrent = AccessTools.FieldRefAccess<IRSeeker, float>("flareRejectionCurrent");
                IrKnownPos = AccessTools.FieldRefAccess<IRSeeker, GlobalPosition>("knownPos");
                IrKnownVel = AccessTools.FieldRefAccess<IRSeeker, Vector3>("knownVel");
                IrAchievedLock = AccessTools.FieldRefAccess<IRSeeker, bool>("achievedLock");
                IrDazzleAmount = AccessTools.FieldRefAccess<IRSeeker, float>("dazzleAmount");
                IrTargetField = AccessTools.FieldRefAccess<IRSeeker, IRSource>("IRTarget");
                IrMaxLead = AccessTools.FieldRefAccess<IRSeeker, float>("maxLead");
                IrTopSpeed = AccessTools.FieldRefAccess<IRSeeker, float>("topSpeed");
                IrAspectCoef = (Func<IRSeeker, Vector3, float>)Delegate.CreateDelegate(
                    typeof(Func<IRSeeker, Vector3, float>), AccessTools.Method(typeof(IRSeeker), "AspectCoef"));
                IrRangeCoef = (Func<IRSeeker, float, float>)Delegate.CreateDelegate(
                    typeof(Func<IRSeeker, float, float>), AccessTools.Method(typeof(IRSeeker), "RangeCoef"));
                IrBgBrightness = (Func<IRSeeker, Vector3, float>)Delegate.CreateDelegate(
                    typeof(Func<IRSeeker, Vector3, float>), AccessTools.Method(typeof(IRSeeker), "BackgroundBrightness"));
                IrLoseLock = (Action<IRSeeker>)Delegate.CreateDelegate(
                    typeof(Action<IRSeeker>), AccessTools.Method(typeof(IRSeeker), "LoseLock"));

                ArhGuidanceDelay = AccessTools.FieldRefAccess<ARHSeeker, float>("guidanceDelay");
                ArhKnownPos = AccessTools.FieldRefAccess<ARHSeeker, GlobalPosition>("knownPos");
                ArhKnownVel = AccessTools.FieldRefAccess<ARHSeeker, Vector3>("knownVel");
                ArhHomeOnJam = AccessTools.FieldRefAccess<ARHSeeker, bool>("homeOnJam");
                ArhJamTolerance = AccessTools.FieldRefAccess<ARHSeeker, float>("jamTolerance");
                ArhJamAccum = AccessTools.FieldRefAccess<ARHSeeker, float>("jamAccumulation");
                ArhIsJammed = AccessTools.FieldRefAccess<ARHSeeker, bool>("isJammed");
                ArhRadarLock = AccessTools.FieldRefAccess<ARHSeeker, bool>("radarLockEstablished");
                ArhReturnStrength = AccessTools.FieldRefAccess<ARHSeeker, float>("returnStrength");
                ArhTimeWithoutReturn = AccessTools.FieldRefAccess<ARHSeeker, float>("timeWithoutReturn");
                ArhRadarParams = AccessTools.FieldRefAccess<ARHSeeker, RadarParams>("radarParameters");
                ArhMaxTrackAng = AccessTools.FieldRefAccess<ARHSeeker, float>("maxTrackingAngle");
                ArhTermRange = AccessTools.FieldRefAccess<ARHSeeker, float>("terminalRange");
                ArhLastActiveAttempt = AccessTools.FieldRefAccess<ARHSeeker, float>("lastActiveTrackAttempt");

                ArmKnownPos = AccessTools.FieldRefAccess<ARMSeeker, GlobalPosition>("knownPos");
                ArmKnownVel = AccessTools.FieldRefAccess<ARMSeeker, Vector3>("knownVel");
                ArmTargetedRadar = AccessTools.FieldRefAccess<ARMSeeker, Radar>("targetedRadar");

                LaserKnownPos = AccessTools.FieldRefAccess<LaserSeeker, GlobalPosition>("knownPos");
                LaserKnownVel = AccessTools.FieldRefAccess<LaserSeeker, Vector3>("knownVel");
                LaserHasLock = AccessTools.FieldRefAccess<LaserSeeker, bool>("hasLock");

                OptKnownPos = AccessTools.FieldRefAccess<OpticalSeeker, GlobalPosition>("knownPos");
                OptKnownVel = AccessTools.FieldRefAccess<OpticalSeeker, Vector3>("knownVel");
                OptHasVisual = AccessTools.FieldRefAccess<OpticalSeeker, bool>("hasVisual");
                OptTargetTransform = AccessTools.FieldRefAccess<OpticalSeeker, Transform>("targetTransform");

                OptBombKnownPos = AccessTools.FieldRefAccess<OpticalSeekerBomb, GlobalPosition>("knownPos");
                OptBombKnownVel = AccessTools.FieldRefAccess<OpticalSeekerBomb, Vector3>("knownVel");
                OptBombAirburst = AccessTools.FieldRefAccess<OpticalSeekerBomb, float>("airburstHeight");

                CruiseKnownPos = AccessTools.FieldRefAccess<OpticalSeekerCruiseMissile, GlobalPosition>("knownPos");
                CruiseAimPos = AccessTools.FieldRefAccess<OpticalSeekerCruiseMissile, GlobalPosition>("aimPos");
                CruiseTerminalMode = AccessTools.FieldRefAccess<OpticalSeekerCruiseMissile, bool>("terminalMode");

                BallisticKnownPos = AccessTools.FieldRefAccess<BallisticMissileGuidance, GlobalPosition>("knownPos");
                BallisticArmDelay = AccessTools.FieldRefAccess<BallisticMissileGuidance, float>("armDelay");
                DispenserMissile = AccessTools.FieldRefAccess<SubmunitionDispenser, Missile>("missile");
                DispenserDist = AccessTools.FieldRefAccess<SubmunitionDispenser, float>("dispenseDistance");

                // Patch IRSeeker, ARMSeeker, LaserSeeker, OpticalSeeker, OpticalSeekerCruiseMissile, BallisticMissileGuidance
                mainHarmony.Patch(AccessTools.Method(typeof(IRSeeker), nameof(IRSeeker.Initialize)),
                    prefix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(IrInitPrefix)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(IrInitPostfix)));
                mainHarmony.Patch(AccessTools.Method(typeof(IRSeeker), nameof(IRSeeker.Seek)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(IrSeekPostfix)));
                mainHarmony.Patch(AccessTools.Method(typeof(IRSeeker), "IRSeeker_OnTargetFlare"),
                    prefix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(IrOnTargetFlarePrefix)));

                // Next-gen ARH ECCM patches (Doppler chaff discrimination, sidelobe blanking/DRFM jammer filtering, passive HOJ & dual-mode IIR backup)
                mainHarmony.Patch(AccessTools.Method(typeof(ARHSeeker), "ARHSeeker_OnChaff"),
                    prefix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(ArhOnChaffPrefix)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(ArhOnChaffPostfix)));
                mainHarmony.Patch(AccessTools.Method(typeof(ARHSeeker), "ARHSeeker_OnJam"),
                    prefix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(ArhOnJamPrefix)));
                mainHarmony.Patch(AccessTools.Method(typeof(ARHSeeker), "GetRadarReturn"),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(ArhGetRadarReturnPostfix)));

                mainHarmony.Patch(AccessTools.Method(typeof(ARMSeeker), nameof(ARMSeeker.Initialize)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(ArmInitPostfix)));
                mainHarmony.Patch(AccessTools.Method(typeof(ARMSeeker), nameof(ARMSeeker.Seek)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(ArmSeekPostfix)));

                mainHarmony.Patch(AccessTools.Method(typeof(LaserSeeker), nameof(LaserSeeker.Initialize)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(LaserInitPostfix)));
                mainHarmony.Patch(AccessTools.Method(typeof(LaserSeeker), nameof(LaserSeeker.Seek)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(LaserSeekPostfix)));

                mainHarmony.Patch(AccessTools.Method(typeof(OpticalSeeker), nameof(OpticalSeeker.Initialize)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(OptInitPostfix)));
                mainHarmony.Patch(AccessTools.Method(typeof(OpticalSeeker), nameof(OpticalSeeker.Seek)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(OptSeekPostfix)));

                mainHarmony.Patch(AccessTools.Method(typeof(OpticalSeekerBomb), nameof(OpticalSeekerBomb.Initialize)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(OptBombInitPostfix)));
                mainHarmony.Patch(AccessTools.Method(typeof(OpticalSeekerBomb), nameof(OpticalSeekerBomb.Seek)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(OptBombSeekPostfix)));

                mainHarmony.Patch(AccessTools.Method(typeof(OpticalSeekerCruiseMissile), nameof(OpticalSeekerCruiseMissile.Initialize)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(CruiseInitPostfix)));
                mainHarmony.Patch(AccessTools.Method(typeof(OpticalSeekerCruiseMissile), nameof(OpticalSeekerCruiseMissile.Seek)),
                    prefix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(CruiseSeekPrefix)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(CruiseSeekPostfix)));

                mainHarmony.Patch(AccessTools.Method(typeof(BallisticMissileGuidance), nameof(BallisticMissileGuidance.Initialize)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(BallisticInitPostfix)));
                mainHarmony.Patch(AccessTools.Method(typeof(BallisticMissileGuidance), nameof(BallisticMissileGuidance.Seek)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(BallisticSeekPostfix)));

                var dispCheck = AccessTools.Method(typeof(SubmunitionDispenser), "TargetApproachCheck");
                if (dispCheck != null)
                    mainHarmony.Patch(dispCheck, prefix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(DispenserCheckPrefix)));

                // Preserve exact Harmony IDs for seamless composition with MiG-31BM's MIG31LongbowEccm & MIG31LongbowLoft
                eccmHarmony = new Harmony("local.longbow.eccm");
                eccmHarmony.Patch(AccessTools.Method(typeof(ARHSeeker), "GetRadarReturn"),
                    transpiler: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(EccmTranspiler)));

                loftHarmony = new Harmony("local.longbow.loft");
                loftHarmony.Patch(AccessTools.Method(typeof(ARHSeeker), "Seek"),
                    prefix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(ArhBeforeSeek)),
                    postfix: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(ArhAfterSeek)),
                    transpiler: new HarmonyMethod(typeof(ArmoryFlightSystem), nameof(ArhLoftTranspiler)));

                log.LogInfo($"[Armory Flight] Unified flight system active for {ArmoryFlightProfiles.ByUnitKey.Count} weapon families (Core + East + North + West + Europe + Longbow ECCM/Loft + IRCCM).");
            }
            catch (Exception ex)
            {
                eccmHarmony?.UnpatchSelf();
                loftHarmony?.UnpatchSelf();
                log.LogError("[Armory Flight] Install failed: " + ex);
            }
        }

        internal static void Uninstall()
        {
            eccmHarmony?.UnpatchSelf();
            loftHarmony?.UnpatchSelf();
        }

        internal static void RefreshDescriptions()
        {
            if (Encyclopedia.WeaponLookup == null) return;
            foreach (var pair in Encyclopedia.WeaponLookup)
            {
                var mount = pair.Value;
                if (!mount || !mount.info) continue;
                if (EnableCoreProfiles && pair.Key == "TU160_HGV_bay5")
                    mount.info.description = "A hypersonic boost-glide missile carried five per bay. Climbs under rocket power, glides at altitude, then descends with alternating terminal maneuvers that fade near impact. " +
                        (EnableSkewerEcm ? "Carries a finite supply of automatic radar-jammer bursts against incoming radar-guided missiles. " : "") + "Penetrating high-explosive warhead.";
                if (EnableCoreProfiles && (pair.Key == "TU160_ALBM_bay12" || pair.Key == "TU160_ALBM_N20_bay12" || pair.Key == "TU160_ALBM_N20_bay2"))
                    if (!mount.info.description.Contains("Armory flight profile:"))
                        mount.info.description += " Armory flight profile: a steeper boost and extended ballistic coast on long shots, then a late terminal dive; closer shots use a lighter loft.";
                if (EnableEccm && pair.Key.StartsWith("ARMORY_R77M", StringComparison.Ordinal))
                    if (!mount.info.description.Contains("AESA ECCM"))
                        mount.info.description += " Upgraded next-gen AESA ECCM: GaN burn-through, passive Home-on-Jam, Doppler chaff rejection, and two-way datalink.";
                if (EnableEccm && (pair.Key.Contains("AAM58") || pair.Key.Contains("R37M")))
                    if (!mount.info.description.Contains("Home-on-Jam"))
                        mount.info.description += " Equipped with high-power AESA ECCM, passive Home-on-Jam, and Doppler chaff rejection.";
                if (EnableIrccm && (pair.Key.Contains("IRMS4") || pair.Key.Contains("R74")))
                    if (!mount.info.description.Contains("flare-blanking"))
                        mount.info.description += " Equipped with dual-band IRCCM, sun glare rejection, and kinematic flare-blanking coast.";
            }
        }

        static bool Owned(Missile m) => m && m.LocalSim && m.gameObject.scene.IsValid() && !m.disabled && m.rb && m.definition;
        static bool Finite(Vector3 v) => ArmoryFlightProfiles.Finite(v.x) && ArmoryFlightProfiles.Finite(v.y) && ArmoryFlightProfiles.Finite(v.z);

        // Closest-Point-of-Approach (CPA) proximity fuzing: never detonate prematurely 18-22 m ahead of a
        // target while still closing head-on; trigger either on direct contact (<=6.5 m) or exact CPA pass.
        static bool ShouldProxyDetonate(Missile m, Unit target, float radius, out Vector3 delta)
        {
            delta = Vector3.zero;
            if (!m || !target || target.disabled || radius <= 0f || !m.IsArmed()) return false;
            delta = target.GlobalPosition() - m.GlobalPosition();
            if (!Finite(delta)) return false;
            float dist = delta.magnitude;
            if (dist > radius) return false;
            if (dist <= 6.5f) return true;
            Vector3 mVel = m.rb ? m.rb.linearVelocity : m.transform.forward * m.speed;
            Vector3 tVel = target.rb ? target.rb.linearVelocity : Vector3.zero;
            return Vector3.Dot(mVel - tVel, delta) <= 0f;
        }

        // Unified ridge-clearing ATGM top-attack steering shared by Marshal, Outrider, Cinder, Jackdaw, Bellthorn, Warpath, Magpie
        static void ApplyAtgmTopAttack(Missile m, GlobalPosition known, Vector3 knownVel, FlightState f, bool isLaser, string phaseCruise, string phasePop, string phaseDive)
        {
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float dist = delta.magnitude;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);
            float flatDist = flat.magnitude;
            float vOff = ArmoryFlightProfiles.AtgmTopAttackOffset(dist, f.Range, m.speed, f.Spec.CruiseAgl, f.Spec.TerminalDiveRange, f.Spec.PopUpHeight);

            if (vOff > 0.5f)
            {
                GlobalPosition aim = known;
                aim.y = known.y + vOff;

                // Vault smoothly over intervening ridgelines on low-altitude helicopter launches without pushing nose up late
                float effSpeed = m.speed > 120f ? m.speed : 420f;
                float diveEnd = Mathf.Clamp(effSpeed * 1.95f, 700f, 1150f);
                if (flatDist > diveEnd + 100f)
                {
                    Vector3 fwd = flat / flatDist;
                    float lookAhead = Mathf.Clamp(effSpeed * 2.1f, 300f, Mathf.Min(1100f, flatDist - diveEnd * 0.45f));
                    if (lookAhead > 120f)
                    {
                        float ridgeY = SampleRidgeHeight(m.GlobalPosition(), fwd, lookAhead, known.y);
                        float expectedY = Mathf.Lerp(m.GlobalPosition().y, aim.y, Mathf.Clamp01(lookAhead / flatDist));
                        if (ridgeY + 65f > expectedY)
                        {
                            GlobalPosition wp = m.GlobalPosition() + fwd * lookAhead;
                            wp.y = Mathf.Max(ridgeY + 90f, aim.y);
                            m.SetAimpoint(wp, knownVel);
                            f.Phase = phaseCruise;
                            return;
                        }
                    }
                }

                m.SetAimpoint(aim, knownVel);
                float popStart = Mathf.Max(f.Spec.TerminalDiveRange, diveEnd + 650f);
                f.Phase = dist <= popStart ? phasePop : phaseCruise;
            }
            else
            {
                // Even during terminal dive (>420 m out), check per-point LOS against the straight dive ray so an
                // intervening hill crest is vaulted cleanly without ever false-triggering on flat terrain.
                if (flatDist > 420f)
                {
                    Vector3 fwd = flat / flatDist;
                    float[] ts = { 0.28f, 0.50f, 0.70f };
                    float worstDeficit = 0f, bestT = 0f, bestH = 0f;
                    for (int k = 0; k < ts.Length; k++)
                    {
                        float t = ts[k];
                        float h = SampleGroundHeight(m.GlobalPosition() + fwd * (flatDist * t), known.y);
                        float lineY = Mathf.Lerp(m.GlobalPosition().y, known.y, t);
                        float deficit = (h + 18f) - lineY;
                        if (deficit > worstDeficit) { worstDeficit = deficit; bestT = t; bestH = h; }
                    }
                    if (worstDeficit > 0f)
                    {
                        GlobalPosition clearWp = m.GlobalPosition() + fwd * Mathf.Clamp(flatDist * bestT, 200f, 550f);
                        clearWp.y = Mathf.Max(bestH + 45f, m.GlobalPosition().y + 15f);
                        m.SetAimpoint(clearWp, knownVel);
                        f.Phase = phasePop;
                        return;
                    }
                }

                // Direct roof plunge: for OpticalSeeker, preserve native gravity-drop compensation (SendTargetInfo);
                // for LaserSeeker (which has no native gravity lead), add exact ballistic gravity compensation.
                if (isLaser)
                {
                    float ttt = dist / Mathf.Max(m.speed, 65f);
                    GlobalPosition gravAim = known + Vector3.up * Mathf.Min(110f, 4.905f * ttt * ttt);
                    m.SetAimpoint(gravAim, knownVel);
                }
                f.Phase = phaseDive;
            }
        }

        static bool EnabledFor(FlightProfileSpec spec)
        {
            if (spec == null) return false;
            switch (spec.Archetype)
            {
                case FlightArchetype.RamrodBallistic:
                case FlightArchetype.SkewerBoostGlide:
                case FlightArchetype.LongbowVlraam:
                case FlightArchetype.CoreGlaiveMAesa:
                case FlightArchetype.CoreGlaiveArh:
                    return EnableCoreProfiles;
                case FlightArchetype.FangIrccm:
                    return EnableIrccm;
                default:
                    return EnableEastNorthProfiles;
            }
        }

        static FlightState InitState(Missile m, GlobalPosition targetPos)
        {
            if (!Owned(m) || !ArmoryFlightProfiles.TryGet(m.definition.jsonKey, out var spec) || !EnabledFor(spec))
                return null;
            States.Remove(m);
            var launch = m.GlobalPosition();
            Vector3 delta = targetPos - launch;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);
            float range = flat.magnitude;
            var f = new FlightState
            {
                Spec = spec,
                Launch = launch,
                Direction = range > 1f ? flat / range : m.transform.forward,
                Range = Math.Max(range, 100f),
                Seed = (m.persistentID.Id % 127) * 0.37f,
                BaseTorque = Torque(m),
                BaseTurn = TurnRate(m),
                MemoryPos = targetPos,
                HasMemory = Finite(delta),
                LastMemoryTime = Time.time,
            };
            var motors = MotorsField.GetValue(m) as Array;
            if (motors != null && motors.Length > 0 && motors.GetValue(0) != null)
            {
                f.BaseThrust = (float)MotorThrustField.GetValue(motors.GetValue(0));
                f.BaseTopSpeed = (float)MotorTopSpeedField.GetValue(motors.GetValue(0));
            }
            States.Add(m, f);
            return f;
        }

        // =========================================================================
        // 1. IR SEEKER (Fang, Verba Midge, Wren, Kite, Lark, Swift, Rill, Comet, Finch, Sidearm, Quickdraw, IRIS-T, ASRAAM, MICA-IR, Mistral, Stinger, TY-90)
        // =========================================================================
        static void IrInitPrefix(IRSeeker __instance)
        {
            var m = SeekerMissile(__instance);
            if (!Owned(m) || !ArmoryFlightProfiles.TryGet(m.definition.jsonKey, out var spec) || !EnabledFor(spec)) return;
            if (EnableIrccm && spec.FlareRejection > 0f)
                IrFlareRejection(__instance) = Mathf.Max(IrFlareRejection(__instance), spec.FlareRejection);
        }

        static void IrInitPostfix(IRSeeker __instance)
        {
            var m = SeekerMissile(__instance);
            var f = InitState(m, IrKnownPos(__instance));
            if (f == null) return;
            f.LockedTarget = SeekerTarget(__instance);
            if (f.Spec.TvcSnapSeconds > 0f && f.Spec.TvcTorqueBoost > 1f)
            {
                Torque(m) = f.BaseTorque * f.Spec.TvcTorqueBoost;
                TurnRate(m) = f.BaseTurn * Mathf.Min(1.18f, f.Spec.TvcTorqueBoost);
                f.SnapApplied = true;
                f.Phase = "tvc-snap";
            }
        }

        // Authentic multi-layer IRCCM flare evaluation:
        //   - Multi-spectral sun/background glare rejection (2-color UV/IR & IIR seekers)
        //   - IIR Focal-Plane Array (FPA) close-range pixel spatial discrimination + aerodynamic skin-heat floor
        //   - Kinematic/Spatial Flare-Blanking Gate: modern/next-gen IIR seekers refuse to chase decelerating flares,
        //     instead entering a brief inertial/LOAL coast while the flare clears the IFOV before re-acquiring the aircraft.
        static bool IrOnTargetFlarePrefix(IRSeeker __instance, IRSource source)
        {
            if (!EnableIrccm) return true;
            var m = SeekerMissile(__instance);
            if (!Owned(m) || !States.TryGetValue(m, out var f) || f.Failed || f.Spec == null || f.Spec.IrCcm == null)
                return true;
            var ccm = f.Spec.IrCcm;
            if (ccm.DazzleDecay <= 0f && ccm.BgRejection <= 0f && !ccm.ImagingFpa && !ccm.FlareBlanking)
                return true;

            try
            {
                if (m.targetID.NotValid || source == null || source.transform == null)
                    return false;

                var curIr = IrTargetField(__instance);
                if (curIr == null || curIr.transform == null)
                {
                    // Currently in flare-blanking coast: continuous dense flares modestly extend blanking without NRE
                    if (Time.time < f.FlareBlankUntil)
                        f.FlareBlankUntil = Mathf.Min(f.FlareBlankUntil + 0.10f, Time.time + 1.6f);
                    return false;
                }
                if (curIr.flare) return false;

                Vector3 mPos = __instance.transform.position;
                Vector3 tPos = curIr.transform.position;
                float dist = FastMath.Distance(mPos, tPos);
                float rangeCoef = IrRangeCoef(__instance, dist);
                Vector3 toTarget = FastMath.NormalizedDirection(mPos, tPos);
                Vector3 flareToTarget = FastMath.NormalizedDirection(source.transform.position, tPos);
                float angleFactor = Mathf.Clamp01(1f - Mathf.Abs(Vector3.Dot(toTarget, flareToTarget)));

                float aspectCoef = IrAspectCoef(__instance, toTarget);
                if (ccm.ImagingFpa)
                    aspectCoef = Mathf.Max(aspectCoef, 0.45f); // LWIR/MWIR FPA tracks heated airframe skin even head-on/beam

                float bgBrightness = Mathf.Clamp01(IrBgBrightness(__instance, toTarget)) * 2f * (1f - ccm.BgRejection);
                float targetThreshold = (curIr.intensity * (1f + aspectCoef)) / Mathf.Max(0.05f, rangeCoef + bgBrightness);

                float effRej = Mathf.Max(1f, IrFlareRejectionCurrent(__instance));
                if (ccm.ImagingFpa)
                {
                    // Inside 3.5 km, the aircraft spans multiple FPA pixels and separates sharply from point-source flares
                    float fpaResBonus = 1f + 0.85f * ArmoryFlightProfiles.Clamp01((3500f - dist) / 2500f);
                    effRej *= fpaResBonus;
                }

                float dazzle = IrDazzleAmount(__instance) + (1f + angleFactor) / effRej;
                IrDazzleAmount(__instance) = dazzle;
                f.FlaresRejected++;

                if (dazzle > targetThreshold)
                {
                    if (ccm.FlareBlanking)
                    {
                        // Refuse to lock onto the decelerating flare: blank FOV temporarily and coast on INS/LOAL
                        IrTargetField(__instance) = null;
                        f.FlareBlankUntil = Time.time + (ccm.LoalDatalink ? 0.90f : 1.15f);
                        f.FlareBlankCount++;
                        IrDazzleAmount(__instance) = targetThreshold * 0.55f;
                        f.Phase = "irccm-flare-blank";
                    }
                    else
                    {
                        IrLoseLock(__instance);
                        IrTargetField(__instance) = source;
                        f.Phase = "ir-spoofed";
                    }
                }
                return false;
            }
            catch (Exception ex)
            {
                log?.LogError("[Armory IRCCM] Flare evaluation error: " + ex);
                return true;
            }
        }

        static void IrSeekPostfix(IRSeeker __instance)
        {
            var m = SeekerMissile(__instance);
            if (!Owned(m) || !States.TryGetValue(m, out var f) || f.Failed) return;
            try
            {
                var ccm = EnableIrccm ? f.Spec.IrCcm : null;

                // Continuous IFOV dazzle decay once flares leave the seeker's instantaneous field of view
                if (ccm != null && ccm.DazzleDecay > 0f)
                {
                    float d = IrDazzleAmount(__instance);
                    if (d > 0f)
                        IrDazzleAmount(__instance) = Mathf.Max(0f, d - ccm.DazzleDecay * Time.fixedDeltaTime);
                }

                // Relax TVC snap boost cleanly once off-rail turn window completes
                if (f.SnapApplied && !f.SnapRestored && m.timeSinceSpawn >= f.Spec.TvcSnapSeconds)
                {
                    Torque(m) = f.BaseTorque;
                    TurnRate(m) = f.BaseTurn;
                    f.SnapRestored = true;
                    if (f.Phase == "tvc-snap") f.Phase = "ir-track";
                }

                // Anti-missile & close-in CPA proximity intercept (IRIS-T, AIM-9X Blk III, Stinger ATAS, TY-90 Sky Swallow)
                bool supportsIrProxy = f.Spec.Archetype == FlightArchetype.EuroIrisTHobs ||
                                       f.Spec.Archetype == FlightArchetype.WestAim9xBlk3 ||
                                       f.Spec.Archetype == FlightArchetype.WestStingerAtas ||
                                       f.Spec.Archetype == FlightArchetype.EastTy90HeloAam;
                if (supportsIrProxy && f.Spec.ProxyAirRadius > 0f)
                {
                    var tgt = SeekerTarget(__instance) ?? f.LockedTarget;
                    if (tgt != null && (tgt is Missile || tgt is Aircraft) &&
                        ShouldProxyDetonate(m, tgt, f.Spec.ProxyAirRadius, out Vector3 d))
                    {
                        f.Phase = "ir-proxy-intercept";
                        m.Detonate(-d.normalized, false, false);
                        return;
                    }
                }

                bool blanked = Time.time < f.FlareBlankUntil;
                if (blanked)
                {
                    f.Phase = "irccm-flare-blank";
                }

                // 2-Way LOAL datalink & post-blanking re-acquisition (AIM-9X Blk II/III, IRIS-T, ASRAAM, MICA-IR NG, PL-10/E, Rill)
                bool supportsLoal = (ccm != null && ccm.LoalDatalink) ||
                                    f.Spec.Archetype == FlightArchetype.WestAim9xLoal ||
                                    f.Spec.Archetype == FlightArchetype.WestAim9xBlk3 ||
                                    f.Spec.Archetype == FlightArchetype.EuroIrisTHobs ||
                                    f.Spec.Archetype == FlightArchetype.EuroAsraamSprint ||
                                    f.Spec.Archetype == FlightArchetype.EuroMicaIrSilent;
                if (!blanked && supportsLoal && m.timeSinceSpawn >= 0.20f)
                {
                    var curIr = IrTargetField(__instance);
                    if (curIr == null || curIr.transform == null)
                    {
                        var target = SeekerTarget(__instance) ?? f.LockedTarget;
                        if (target != null && !target.disabled && m.NetworkHQ != null &&
                            m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition hqPos))
                        {
                            Vector3 vel = target.rb ? target.rb.velocity : Vector3.zero;
                            Vector3 mVel = m.timeSinceSpawn >= 2.0f && m.rb ? m.rb.velocity : m.transform.forward * Math.Max(m.speed, IrTopSpeed(__instance));
                            Vector3 lead = TargetCalc.GetLeadVectorWithAccel(hqPos, m.GlobalPosition(), vel, mVel, Vector3.zero, Math.Max(1f, IrMaxLead(__instance)));
                            IrKnownPos(__instance) = hqPos;
                            IrKnownVel(__instance) = vel;
                            GlobalPosition aim = hqPos + lead;
                            aim.y = Mathf.Max(0f, aim.y);
                            m.SetAimpoint(aim, vel);
                            f.Phase = "loal-datalink";

                            float reacquireCone = (f.Spec.Archetype == FlightArchetype.EuroIrisTHobs || f.Spec.Archetype == FlightArchetype.WestAim9xBlk3) ? 75f : 68f;
                            Vector3 toTgt = target.transform.position - m.transform.position;
                            if (toTgt.sqrMagnitude > 1f && Vector3.Angle(m.transform.forward, toTgt) <= reacquireCone &&
                                target.HasIRSignature() && TargetCalc.LineOfSight(m.transform, target.transform, 100f))
                            {
                                var src = target.GetIRSource();
                                if (src != null && !src.flare)
                                {
                                    IrTargetField(__instance) = src;
                                    SeekerTarget(__instance) = target;
                                    m.SetTarget(target);
                                    f.Phase = f.FlareBlankCount > 0 ? "irccm-reacquired" : "loal-locked";
                                }
                            }
                        }
                    }
                    else if (f.SnapRestored && !curIr.flare && f.Phase != "irccm-reacquired")
                    {
                        f.Phase = "ir-track";
                    }
                }
                else if (!blanked && ccm != null && ccm.FlareBlanking && !supportsLoal && m.timeSinceSpawn >= 0.25f)
                {
                    // Pure onboard optical re-acquisition after flare-blanking coast (Fang R-74M2, Mistral 3) — NO external datalink
                    var curIr = IrTargetField(__instance);
                    if (curIr == null || curIr.transform == null)
                    {
                        var target = SeekerTarget(__instance) ?? f.LockedTarget;
                        if (target != null && !target.disabled && target.HasIRSignature())
                        {
                            float opticalCone = ccm.ImagingFpa ? 52f : 45f;
                            Vector3 toTgt = target.transform.position - m.transform.position;
                            if (toTgt.sqrMagnitude > 1f && Vector3.Angle(m.transform.forward, toTgt) <= opticalCone &&
                                TargetCalc.LineOfSight(m.transform, target.transform, 100f))
                            {
                                var src = target.GetIRSource();
                                if (src != null && !src.flare)
                                {
                                    IrTargetField(__instance) = src;
                                    SeekerTarget(__instance) = target;
                                    m.SetTarget(target);
                                    f.Phase = "irccm-reacquired";
                                }
                            }
                        }
                    }
                }

                // Medium-range IR stealth / kinetic loft (Rill, Comet, Finch, ASRAAM, MICA-IR, AIM-9X Blk III)
                bool supportsIrLoft = f.Spec.Archetype == FlightArchetype.EastIrMediumLoft ||
                                      f.Spec.Archetype == FlightArchetype.EuroAsraamSprint ||
                                      f.Spec.Archetype == FlightArchetype.EuroMicaIrSilent ||
                                      f.Spec.Archetype == FlightArchetype.WestAim9xBlk3;
                if (!blanked && supportsIrLoft && m.timeSinceSpawn >= 0.45f)
                {
                    var known = IrKnownPos(__instance);
                    Vector3 delta = known - m.GlobalPosition();
                    if (!Finite(delta)) return;
                    float dist = delta.magnitude;
                    f.Progress = Math.Max(f.Progress, ArmoryFlightProfiles.Clamp01(Vector3.Dot(m.GlobalPosition() - f.Launch, f.Direction) / f.Range));
                    float loft = ArmoryFlightProfiles.MediumIrLoft(f.Range, f.Progress, dist,
                        f.Spec.LoftMinRange, f.Spec.LoftMaxOffset, f.Spec.LoftHandoffRange);
                    f.LastLoft = loft;
                    if (loft > 1f)
                    {
                        var aim = Aimpoint(m);
                        aim.y += loft;
                        m.SetAimpoint(aim, TargetVelocity(m));
                        f.Phase = "ir-loft";
                    }
                    else if (f.Phase != "loal-datalink" && f.Phase != "loal-locked" && f.Phase != "irccm-reacquired")
                    {
                        f.Phase = "ir-terminal";
                    }
                }
            }
            catch (Exception ex) { f.Failed = true; log?.LogError("[Armory Flight] IR step failed: " + ex); }
        }

        // =========================================================================
        // 2. ARH SEEKER (Core, East, West, Europe, Gap — Loft, Dual-Pulse, Ramjet & Next-Gen ECCM)
        // =========================================================================
        static ArhFlight GetOrCreateArhFlight(ARHSeeker seeker)
        {
            if (seeker == null) return null;
            if (ArhStates.TryGetValue(seeker, out var existing)) return existing;
            var m = seeker.GetComponent<Missile>();
            var flight = new ArhFlight { Missile = m };
            if (Owned(m) && ArmoryFlightProfiles.TryGet(m.definition.jsonKey, out var spec) && EnabledFor(spec))
            {
                flight.Spec = spec;
                flight.HasSpec = true;
                flight.Seed = (m.persistentID.Id % 127) * 0.37f;
                flight.BaseTorque = Torque(m);
                flight.BaseTurn = TurnRate(m);
                var motors = MotorsField.GetValue(m) as Array;
                if (motors != null && motors.Length > 0 && motors.GetValue(motors.Length - 1) != null)
                    flight.SavedThrust = (float)MotorThrustField.GetValue(motors.GetValue(motors.Length - 1));
            }
            ArhStates.Add(seeker, flight);
            return flight;
        }

        public static float GetGateIntensity(IRadarReturn target, ARHSeeker seeker)
        {
            var m = seeker.GetComponent<Missile>();
            if (m != null && m.definition != null && ArmoryFlightProfiles.TryGet(m.definition.jsonKey, out var spec)
                && EnabledFor(spec) && spec.CloseRangeEccm && EnableEccm)
                return 0f;
            return target.GetECMIntensity();
        }

        // Doppler Velocity-Gate & Monopulse Chaff Discrimination:
        // Stationary blooming chaff clouds separate rapidly in Doppler shift from a moving aircraft unless the aircraft
        // executes a true 90-degree beam/notch. Scales chaff jam accumulation realistically by ECCM tier & radial speed.
        static void ArhOnChaffPrefix(ARHSeeker __instance, out float __state)
        {
            __state = __instance != null ? ArhJamAccum(__instance) : 0f;
        }

        static void ArhOnChaffPostfix(ARHSeeker __instance, RadarChaff source, float __state)
        {
            if (!EnableEccm || __instance == null) return;
            var flight = GetOrCreateArhFlight(__instance);
            if (flight == null || !flight.HasSpec || flight.Spec.ArhEccm == null) return;
            float rej = flight.Spec.ArhEccm.ChaffRejection;
            if (rej <= 0f) return;

            float after = ArhJamAccum(__instance);
            float delta = after - __state;
            if (delta <= 0f) return;

            // Pulse-Doppler velocity gate: strong rejection when target has high radial closing/opening speed,
            // opening up realistically when target executes a perpendicular 90-degree notch (|vRad| < 35 m/s).
            float notchScale = 1.0f;
            var target = SeekerTarget(__instance);
            if (target != null && target.rb != null)
            {
                Vector3 toTgt = target.transform.position - __instance.transform.position;
                if (toTgt.sqrMagnitude > 1f)
                {
                    float vRad = Mathf.Abs(Vector3.Dot(toTgt.normalized, target.rb.linearVelocity));
                    notchScale = Mathf.Lerp(1.0f, 0.35f, ArmoryFlightProfiles.Clamp01((vRad - 25f) / 65f));
                }
            }
            float attenuated = delta * (1f - rej) * notchScale;
            ArhJamAccum(__instance) = Mathf.Clamp01(__state + attenuated);
            flight.ChaffRejected++;
        }

        // LPI Frequency-Hopping, Beam-Referenced Pencil-Beam Sidelobe Blanking, DRFM Rejection & Escort-Hijack Immunity:
        static bool ArhOnJamPrefix(ARHSeeker __instance, Unit.JamEventArgs e)
        {
            if (!EnableEccm || __instance == null || e.jammingUnit == null) return true;
            var flight = GetOrCreateArhFlight(__instance);
            if (flight == null || !flight.HasSpec || flight.Spec.ArhEccm == null) return true;
            var eccm = flight.Spec.ArhEccm;
            if (eccm.JamRejection <= 0f && !eccm.PassiveHoj) return true;

            var m = flight.Missile;
            if (!Owned(m)) return true;

            Vector3 toJammer = e.jammingUnit.GlobalPosition() - m.GlobalPosition();
            if (!Finite(toJammer) || toJammer.sqrMagnitude < 1f) return false;
            float gimbalAngle = Vector3.Angle(toJammer, m.transform.forward);
            if (gimbalAngle > ArhMaxTrackAng(__instance)) return false;

            var curTarget = SeekerTarget(__instance);
            float sidelobeFactor = 1f;
            // Beam-referenced AESA sidelobe blanking: an electronically steered pencil beam points at the tracked target,
            // nulling off-beam standoff escort jammers even when the missile is lofting or pulling lead!
            if (curTarget != null && !curTarget.disabled && curTarget != e.jammingUnit)
            {
                Vector3 toTarget = curTarget.GlobalPosition() - m.GlobalPosition();
                float offBeam = toTarget.sqrMagnitude > 1f ? Vector3.Angle(toTarget, toJammer) : gimbalAngle;
                float mainLobe = eccm.JamRejection >= 0.80f ? 8f : (eccm.JamRejection >= 0.70f ? 10f : (eccm.JamRejection >= 0.60f ? 13f : 20f));
                if (offBeam > mainLobe)
                    sidelobeFactor = eccm.JamRejection >= 0.80f ? 0.05f : (eccm.JamRejection >= 0.70f ? 0.08f : 0.12f);
            }

            float atten = e.jamAmount * (1f - eccm.JamRejection) * sidelobeFactor;
            ArhJamAccum(__instance) = Mathf.Min(1.05f, ArhJamAccum(__instance) + atten);
            m.RecordDamage(e.jammingUnit.persistentID, 0.01f);
            flight.LastPodJamTime = Time.time;
            flight.LastPodJammer = e.jammingUnit;
            flight.PodJamsRejected++;

            if (ArhJamAccum(__instance) < ArhJamTolerance(__instance))
                return false;

            if (!ArhHomeOnJam(__instance))
                return false;

            var rp = ArhRadarParams(__instance);
            bool hasActiveReturn = ArhReturnStrength(__instance) >= rp.minSignal;
            bool hasTwoWayDl = eccm.TwoWayDatalink && curTarget != null && !curTarget.disabled &&
                               m.NetworkHQ != null && m.NetworkHQ.IsTargetPositionAccurate(curTarget, 2000f);

            // Never let a standoff escort jammer hijack an AESA / 2-way datalink missile off a live tracked primary target!
            if (curTarget != null && !curTarget.disabled && curTarget != e.jammingUnit &&
                (hasActiveReturn || hasTwoWayDl))
            {
                return false;
            }

            // Legitimate Home-on-Jam acquisition: either the primary target itself is blasting JammingPod pulses
            // or the primary track is completely lost and the seeker switches cleanly onto the jamming emitter.
            if (curTarget != e.jammingUnit)
            {
                SeekerTarget(__instance) = e.jammingUnit;
                m.SetTarget(e.jammingUnit);
            }
            ArhKnownPos(__instance) = e.jammingUnit.GlobalPosition();
            if (e.jammingUnit.rb) ArhKnownVel(__instance) = e.jammingUnit.rb.linearVelocity;

            // Avoid stock radarLockEstablished=false thrash every 0.2 s while homing inside terminal range
            if (toJammer.magnitude <= ArhTermRange(__instance))
                ArhRadarLock(__instance) = true;
            if (!hasActiveReturn)
            {
                flight.HojActive = true;
                flight.HojTicks++;
            }
            return false;
        }

        // True Passive Home-on-Jam (vs Aircraft RadarJammer ecmIntensity & JammingPod) + Dual-Mode Terminal IIR Backup:
        // Strictly respects Earth horizon and terrain occlusion!
        static void ArhGetRadarReturnPostfix(ARHSeeker __instance, ref float __result)
        {
            if (!EnableEccm || __instance == null) return;
            var flight = GetOrCreateArhFlight(__instance);
            if (flight == null || !flight.HasSpec || flight.Spec.ArhEccm == null) return;
            var eccm = flight.Spec.ArhEccm;
            if (!eccm.PassiveHoj && eccm.DualModeIrRange <= 0f) return;

            var m = flight.Missile;
            if (!Owned(m)) return;
            var rp = ArhRadarParams(__instance);
            float stamp = ArhLastActiveAttempt(__instance);

            if (stamp == flight.LastEvalStamp)
            {
                // Cached tick inside the 0.5 s radar interval: preserve current passive/dual-mode return if active
                if ((flight.HojActive || flight.DualIrActive) && __result < rp.minSignal)
                    __result = rp.minSignal + (flight.DualIrActive ? 0.45f : 0.35f);
                return;
            }

            flight.LastEvalStamp = stamp;
            flight.HojActive = false;
            flight.DualIrActive = false;

            // Healthy active radar burn-through (>= minSignal) needs no passive fallback
            if (__result >= rp.minSignal) return;

            var target = SeekerTarget(__instance);
            if (target == null || target.disabled) return;

            GlobalPosition mPos = m.GlobalPosition();
            GlobalPosition tPos = target.GlobalPosition();
            Vector3 delta = tPos - mPos;
            if (!Finite(delta)) return;
            float dist = delta.magnitude;
            if (dist > rp.maxRange) return;

            float angle = Vector3.Angle(m.transform.forward, target.transform.position - m.transform.position);
            if (angle > ArhMaxTrackAng(__instance)) return;

            // Strictly enforce Earth radar horizon and terrain line-of-sight (never override genuine -1f occlusion!)
            float horizon = Mathf.Sqrt(1.2742E7f * Mathf.Max(0f, mPos.y)) + Mathf.Sqrt(1.2742E7f * Mathf.Max(0f, tPos.y));
            if (horizon < dist || !TargetCalc.LineOfSight(m.transform, target.transform, 10f)) return;

            // 1. Passive Home-on-Jam: when active radar is blinded by heavy RadarJammer (ret - ecm < minSignal, often negative!)
            //    or JammingPod pulses, lock passively onto the target's RF emission!
            if (eccm.PassiveHoj)
            {
                float targetEcm = (target is IRadarReturn rr) ? rr.GetECMIntensity() : 0f;
                bool podJammedByTarget = Time.time < flight.LastPodJamTime + 2.5f && flight.LastPodJammer == target;
                if (targetEcm > 0.5f || podJammedByTarget)
                {
                    __result = rp.minSignal + 0.35f;
                    flight.HojActive = true;
                    flight.HojTicks++;
                    ArhTimeWithoutReturn(__instance) = 0f;
                    return;
                }
            }

            // 2. Dual-Mode Terminal IIR Backup (Peregrine, AIM-260A JATM, PL-16, PL-17, PL-21, AFLRW):
            //    Inside close terminal range, if RF is completely blacked out (stealth + notch + clutter + chaff),
            //    passive imaging-IR terminal homing takes over as long as the target has LOS and IR signature!
            if (eccm.DualModeIrRange > 0f && dist <= eccm.DualModeIrRange && target.HasIRSignature())
            {
                __result = rp.minSignal + 0.45f;
                flight.DualIrActive = true;
                flight.DualIrTicks++;
                ArhTimeWithoutReturn(__instance) = 0f;
            }
        }

        public static IEnumerable<CodeInstruction> EccmTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = instructions.ToList();
            var source = AccessTools.Method(typeof(IRadarReturn), nameof(IRadarReturn.GetECMIntensity));
            if (list.Count(i => i.Calls(source)) != 1)
                throw new InvalidOperationException("ARHSeeker ECM gate changed: expected 1 GetECMIntensity call.");
            var hook = AccessTools.Method(typeof(ArmoryFlightSystem), nameof(GetGateIntensity));
            foreach (var ins in list)
            {
                if (!ins.Calls(source)) { yield return ins; continue; }
                var load = new CodeInstruction(OpCodes.Ldarg_0);
                load.labels.AddRange(ins.labels);
                load.blocks.AddRange(ins.blocks);
                yield return load;
                yield return new CodeInstruction(OpCodes.Call, hook);
            }
        }

        public static void ArhBeforeSeek(ARHSeeker __instance)
        {
            var flight = GetOrCreateArhFlight(__instance);
            if (flight == null || !flight.HasSpec || flight.LoftAttempted) return;
            var m = flight.Missile;
            var spec = flight.Spec;
            if (!Owned(m)) { flight.LoftAttempted = true; return; }

            var target = SeekerTarget(__instance);
            if (target != null && flight.Target == null) flight.Target = target;

            if ((spec.Archetype == FlightArchetype.EuroMicaRfTvc || spec.Archetype == FlightArchetype.WestPeregrineSacm) &&
                !flight.SnapApplied && spec.TvcSnapSeconds > 0f && spec.TvcTorqueBoost > 1f)
            {
                Torque(m) = flight.BaseTorque * spec.TvcTorqueBoost;
                TurnRate(m) = flight.BaseTurn * Mathf.Min(1.18f, spec.TvcTorqueBoost);
                flight.SnapApplied = true;
            }

            if (spec.LoftMinRange <= 0f)
            {
                flight.LoftAttempted = true;
                return;
            }
            if (!(target is Aircraft) || m.targetID.Id != target.persistentID.Id || m.NetworkHQ == null ||
                !m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition known))
                return;

            var launch = m.GlobalPosition();
            Vector3 delta = known - launch;
            float range = delta.magnitude;
            delta.y = 0f;
            if (!ArmoryFlightProfiles.Finite(range) || range <= 0f || delta.magnitude < 1f) return;
            flight.Target = target;
            flight.Launch = launch;
            flight.Direction = delta.normalized;
            flight.HorizontalRange = delta.magnitude;
            flight.LaunchRange = range;
            flight.Eligible = true;
            flight.LoftAttempted = true;
            if (spec.Archetype == FlightArchetype.LongbowVlraam || spec.Archetype == FlightArchetype.EastArhVlraam ||
                spec.Archetype == FlightArchetype.WestAflrwUltra)
                ArhGuidanceDelay(__instance) = 0f;
        }

        public static float ReplaceArhLoft(float nativeOffset, ARHSeeker seeker)
        {
            if (!ArhStates.TryGetValue(seeker, out var flight) || !flight.Eligible) return nativeOffset;
            if (flight.Target == null || SeekerTarget(seeker) != flight.Target ||
                flight.Missile.targetID.Id != flight.Target.persistentID.Id || flight.Missile.disabled)
            {
                flight.HandedOff = true;
                return nativeOffset;
            }
            // Below loft threshold or after clean handoff, preserve native gravity-drop compensation!
            if (flight.HandedOff || flight.LaunchRange <= flight.Spec.LoftMinRange)
                return flight.Offset = nativeOffset;

            Vector3 travelled = flight.Missile.GlobalPosition() - flight.Launch;
            float progress = Vector3.Dot(travelled, flight.Direction) / flight.HorizontalRange;
            flight.Progress = Math.Max(flight.Progress, ArmoryFlightProfiles.Clamp01(progress));
            float dist = (ArhKnownPos(seeker) - flight.Missile.GlobalPosition()).magnitude;
            float loft = ArmoryFlightProfiles.PhasedArhLoft(flight.LaunchRange, flight.Progress, dist,
                flight.Spec.LoftMinRange, flight.Spec.LoftMaxOffset, flight.Spec.LoftHandoffRange);
            if (loft <= 0f)
            {
                flight.HandedOff = true;
                return flight.Offset = nativeOffset;
            }
            // Smooth onset over first 2 s off the rail so booster accelerates before pitching up into thin air
            float onset = ArmoryFlightProfiles.Smooth((flight.Missile.timeSinceSpawn - 0.5f) / 1.8f);
            float blended = Mathf.Max(nativeOffset, loft * onset);
            return flight.Offset = blended;
        }

        public static void ArhAfterSeek(ARHSeeker __instance)
        {
            if (!ArhStates.TryGetValue(__instance, out var flight) || !flight.HasSpec || flight.Spec == null) return;
            var m = flight.Missile;
            if (!Owned(m)) return;

            // Relax MICA-RF / Peregrine off-rail TVC dogfight boost cleanly once snap window ends
            if (flight.SnapApplied && !flight.SnapRestored && m.timeSinceSpawn >= flight.Spec.TvcSnapSeconds)
            {
                Torque(m) = flight.BaseTorque;
                TurnRate(m) = flight.BaseTurn;
                flight.SnapRestored = true;
            }

            var target = SeekerTarget(__instance) ?? flight.Target;
            float dist = (ArhKnownPos(__instance) - m.GlobalPosition()).magnitude;

            // Two-way networked datalink resilience: if active radar was momentarily blanked mid-course while
            // friendly HQ/AWACS still maintains an accurate track, keep knownPos refreshed cleanly.
            if (EnableEccm && flight.Spec.ArhEccm != null && flight.Spec.ArhEccm.TwoWayDatalink &&
                !ArhRadarLock(__instance) && target != null && !target.disabled && m.NetworkHQ != null &&
                m.NetworkHQ.IsTargetPositionAccurate(target, 1500f) &&
                m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition hqPos))
            {
                ArhKnownPos(__instance) = hqPos;
                if (target.rb) ArhKnownVel(__instance) = target.rb.linearVelocity;
            }

            // Realistic passive angle-only Home-on-Jam angular jitter: HOJ tracks jammer bearing reliably but
            // lacks active range-rate precision until AESA burn-through takes back over!
            if (EnableEccm && flight.HojActive && dist > 600f)
            {
                float jitterMag = Mathf.Min(35f, 5f + dist * 0.0011f);
                float t = Time.time * 2.2f + flight.Seed;
                Vector3 right = Vector3.Cross(Vector3.up, m.transform.forward);
                if (right.sqrMagnitude < 0.01f) right = m.transform.right;
                right.Normalize();
                Vector3 up = Vector3.Cross(m.transform.forward, right).normalized;
                GlobalPosition hojAim = Aimpoint(m) + (right * Mathf.Sin(t) + up * Mathf.Cos(t * 0.73f)) * jitterMag;
                hojAim.y = Mathf.Max(0f, hojAim.y);
                m.SetAimpoint(hojAim, TargetVelocity(m) * 0.65f);
            }

            // Peregrine / SACM hard-kill anti-missile & close-in CPA proximity intercept
            if (flight.Spec.Archetype == FlightArchetype.WestPeregrineSacm && flight.Spec.ProxyAirRadius > 0f)
            {
                if (target != null && (target is Missile || target is Aircraft) &&
                    ShouldProxyDetonate(m, target, flight.Spec.ProxyAirRadius, out Vector3 d))
                {
                    m.Detonate(-d.normalized, false, false);
                    return;
                }
            }

            if (!flight.Eligible) return;

            // MBDA Meteor, PL-21 Aurora/Nimbus ramjets & AFLRW extreme-range upper-atmosphere cruise sustain
            if (flight.Spec.Archetype == FlightArchetype.EuroMeteorRamjet && m.timeSinceSpawn > 4.0f && m.rb)
            {
                float wantCruise = flight.DualPulseTriggered ? 1480f : 1280f;
                if (!m.EngineOn() && m.speed < wantCruise)
                    m.rb.AddForce(m.transform.forward * (m.rb.mass * (flight.DualPulseTriggered ? 88f : 56f)), ForceMode.Force);
            }
            else if (flight.Spec.Archetype == FlightArchetype.EastArhRamjet && m.timeSinceSpawn > 4.0f && m.rb)
            {
                float top = flight.Spec.SprintTopSpeed > 100f ? flight.Spec.SprintTopSpeed : 1600f;
                float wantCruise = flight.DualPulseTriggered ? top * 0.94f : top * 0.84f;
                if (m.speed < wantCruise)
                    m.rb.AddForce(m.transform.forward * (m.rb.mass * (flight.DualPulseTriggered ? 78f : 52f)), ForceMode.Force);
            }
            else if (flight.Spec.Archetype == FlightArchetype.WestAflrwUltra && m.timeSinceSpawn > 5.0f && m.rb)
            {
                float wantCruise = flight.DualPulseTriggered ? 1820f : 1580f;
                if (!m.EngineOn() && m.speed < wantCruise)
                    m.rb.AddForce(m.transform.forward * (m.rb.mass * (flight.DualPulseTriggered ? 95f : 64f)), ForceMode.Force);
            }

            if (!flight.Spec.DualPulseKick) return;
            // Second-pulse / Meteor NEZ throttle-up: Missile.ApplyTerminalBoost takes RAW NEWTONS (not a multiplier!).
            if (!flight.DualPulseTriggered && m.timeSinceSpawn > 5.0f && dist <= flight.Spec.DualPulseRange && dist > 1500f)
            {
                flight.DualPulseTriggered = true;
                flight.DualPulseEnd = Time.time + (flight.Spec.Archetype == FlightArchetype.EuroMeteorRamjet || flight.Spec.Archetype == FlightArchetype.WestAflrwUltra ? 8.0f : 3.8f);
                if (m.EngineOn() && flight.SavedThrust > 500f)
                    m.ApplyTerminalBoost(flight.SavedThrust * (flight.Spec.Archetype == FlightArchetype.EuroMeteorRamjet || flight.Spec.Archetype == FlightArchetype.WestAflrwUltra ? 1.42f : 1.38f));
            }
            if (flight.DualPulseTriggered && Time.time < flight.DualPulseEnd && m.rb &&
                flight.Spec.Archetype != FlightArchetype.EuroMeteorRamjet &&
                flight.Spec.Archetype != FlightArchetype.WestAflrwUltra)
            {
                float targetSprint = flight.Spec.SprintTopSpeed > 100f ? flight.Spec.SprintTopSpeed * 0.92f : 1350f;
                if (!m.EngineOn() && m.speed < targetSprint)
                    m.rb.AddForce(m.transform.forward * (m.rb.mass * 78f), ForceMode.Force);
            }
        }

        public static IEnumerable<CodeInstruction> ArhLoftTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = instructions.ToList();
            var source = AccessTools.Method(typeof(Mathf), "Min", new[] { typeof(float), typeof(float) });
            if (list.Count(i => i.Calls(source)) != 1)
                throw new InvalidOperationException("ARHSeeker.Seek changed: expected 1 Mathf.Min(float,float).");
            var hook = AccessTools.Method(typeof(ArmoryFlightSystem), nameof(ReplaceArhLoft));
            foreach (var ins in list)
            {
                yield return ins;
                if (!ins.Calls(source)) continue;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, hook);
            }
        }

        // =========================================================================
        // 3. ARM SEEKER (ARAD-137 Ibis — SEAD loft + radar-shutdown INS memory)
        // =========================================================================
        static void ArmInitPostfix(ARMSeeker __instance)
        {
            var m = __instance.GetComponent<Missile>();
            InitState(m, ArmKnownPos(__instance));
        }

        static void ArmSeekPostfix(ARMSeeker __instance)
        {
            var m = __instance.GetComponent<Missile>();
            if (!Owned(m) || !States.TryGetValue(m, out var f) || f.Failed) return;
            bool isIbis = f.Spec.Archetype == FlightArchetype.EastArmSead || f.Spec.Archetype == FlightArchetype.CoreBodkinSead;
            bool isShrike = f.Spec.Archetype == FlightArchetype.WestAargmEr || f.Spec.Archetype == FlightArchetype.WestSiawStandIn;
            bool isAlarm = f.Spec.Archetype == FlightArchetype.EuroAlarmLoiter;
            if (!isIbis && !isShrike && !isAlarm) return;
            try
            {
                var radar = ArmTargetedRadar(__instance);
                var target = SeekerTarget(__instance);
                var known = ArmKnownPos(__instance);
                if (radar != null && radar.gameObject.activeInHierarchy)
                {
                    f.MemoryPos = known;
                    f.MemoryVel = ArmKnownVel(__instance);
                    f.HasMemory = true;
                    f.LastMemoryTime = Time.time;
                    f.OrbitStart = 0f;
                    f.Phase = "arm-track";
                }
                else if (isAlarm && f.HasMemory)
                {
                    // Debounce momentary search-radar sweep gaps (< 2.5 s) before switching into ALARM loiter mode!
                    float silentFor = Time.time - f.LastMemoryTime;
                    if (silentFor < 2.5f)
                    {
                        known = f.MemoryPos;
                        ArmKnownPos(__instance) = f.MemoryPos;
                        ArmKnownVel(__instance) = f.MemoryVel;
                        f.Phase = "arm-ins-memory";
                    }
                    else
                    {
                        // MBDA ALARM loiter mode: scan for ANY emitting hostile radar within 12 km of site;
                        // while genuinely silenced, hold elevated circular loiter for up to 22 s before committing via INS dive!
                        if (Time.time >= f.NextScan)
                        {
                            f.NextScan = Time.time + 0.6f;
                            var activeRadar = FindActiveHostileRadar(m, f.MemoryPos, 12000f);
                            if (activeRadar != null)
                            {
                                ArmTargetedRadar(__instance) = activeRadar;
                                var ru = activeRadar.GetComponentInParent<Unit>();
                                if (ru != null) { SeekerTarget(__instance) = ru; m.SetTarget(ru); }
                                known = activeRadar.transform.position.ToGlobalPosition();
                                f.MemoryPos = known;
                                f.LastMemoryTime = Time.time;
                                ArmKnownPos(__instance) = known;
                                f.OrbitStart = 0f;
                                f.Phase = "alarm-reacquired";
                                radar = activeRadar;
                            }
                        }

                        if (radar == null)
                        {
                            Vector3 memDelta = f.MemoryPos - m.GlobalPosition();
                            float memFlat = new Vector3(memDelta.x, 0f, memDelta.z).magnitude;
                            if (f.OrbitStart <= 0f) f.OrbitStart = Time.time;
                            float loiterAge = Time.time - f.OrbitStart;
                            if (loiterAge < 22f && memFlat > 1800f && m.timeSinceSpawn < 85f)
                            {
                                ArmoryFlightProfiles.AlarmLoiterOrbit(loiterAge, f.Seed,
                                    f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, out float ox, out float oz);
                                f.SideOffset = ox;
                                var holdPt = f.MemoryPos + new Vector3(ox, 0f, oz);
                                holdPt.y = Mathf.Max(f.MemoryPos.y + 3800f, m.GlobalPosition().y);
                                ArmKnownPos(__instance) = f.MemoryPos;
                                m.SetAimpoint(holdPt, Vector3.zero);
                                f.Phase = "alarm-loiter";
                                return;
                            }
                            known = f.MemoryPos;
                            ArmKnownPos(__instance) = f.MemoryPos;
                            ArmKnownVel(__instance) = f.MemoryVel;
                            f.Phase = "alarm-ins-dive";
                        }
                    }
                }
                else if (isShrike && target != null && !target.disabled && m.NetworkHQ != null &&
                         m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition mmwTrack))
                {
                    // AGM-88G AARGM-ER dual-mode mmW terminal seeker: tracks moving SAMs even after radar shutdown!
                    known = mmwTrack;
                    f.MemoryPos = mmwTrack;
                    f.MemoryVel = target.rb ? target.rb.velocity : f.MemoryVel;
                    f.HasMemory = true;
                    ArmKnownPos(__instance) = mmwTrack;
                    ArmKnownVel(__instance) = f.MemoryVel;
                    f.Phase = "arm-mmw-track";
                }
                else if (f.HasMemory)
                {
                    // Target radar shut down! Hold memorized INS coordinates so ARM still kills the emitter.
                    known = f.MemoryPos;
                    ArmKnownPos(__instance) = f.MemoryPos;
                    ArmKnownVel(__instance) = f.MemoryVel;
                    f.Phase = "arm-ins-memory";
                }

                Vector3 delta = known - m.GlobalPosition();
                if (!Finite(delta)) return;
                float dist = delta.magnitude;
                f.Progress = Math.Max(f.Progress, ArmoryFlightProfiles.Clamp01(Vector3.Dot(m.GlobalPosition() - f.Launch, f.Direction) / f.Range));
                float extraLoft = ArmoryFlightProfiles.SeadLoftOffset(f.Range, f.Progress, dist,
                    f.Spec.LoftMinRange, f.Spec.LoftMaxOffset, f.Spec.LoftHandoffRange);
                f.LastLoft = extraLoft;
                var aim = (radar != null || !f.HasMemory) ? Aimpoint(m) : f.MemoryPos;
                if (extraLoft > 1f)
                {
                    aim.y += extraLoft;
                    if (radar != null) f.Phase = "arm-sead-loft";
                }
                // AARGM-ER / SiAW terminal CIWS-evading weave between 9.5 km and 2.6 km (tapers to zero with >=1.7 s left at Mach 4+)
                if (isShrike && f.Spec.WeaveAmplitude > 0f && dist > 2600f && dist < 9500f)
                {
                    Vector3 flat = new Vector3(delta.x, 0f, delta.z);
                    Vector3 fwd = flat.sqrMagnitude > 1f ? flat.normalized : m.transform.forward;
                    Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
                    float weave = ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, dist, f.Seed,
                        f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 2600f, 9500f);
                    f.SideOffset = weave;
                    aim += right * weave;
                }
                m.SetAimpoint(aim, f.MemoryVel);
            }
            catch (Exception ex) { f.Failed = true; log?.LogError("[Armory Flight] ARM step failed: " + ex); }
        }

        // =========================================================================
        // 4. LASER SEEKER (AGM-127 Whorl — Vikhr-M supersonic helical beam-rider)
        // =========================================================================
        static void LaserInitPostfix(LaserSeeker __instance)
        {
            var m = __instance.GetComponent<Missile>();
            Unit initTarget = SeekerTarget(__instance);
            if (initTarget == null && m != null && m.targetID.IsValid)
                UnitRegistry.TryGetUnit(m.targetID, out initTarget);
            GlobalPosition initPos = initTarget != null ? initTarget.GlobalPosition() : LaserKnownPos(__instance);
            var f = InitState(m, initPos);
            if (f != null) f.LockedTarget = initTarget;
        }

        static void LaserSeekPostfix(LaserSeeker __instance)
        {
            var m = __instance.GetComponent<Missile>();
            if (!Owned(m) || !States.TryGetValue(m, out var f) || f.Failed) return;
            try
            {
                var target = SeekerTarget(__instance) ?? f.LockedTarget;

                // Support both live player LaserDesignator AND buddy-lasing / JTAC / AI designation for HQ-tracked targets
                if (!LaserHasLock(__instance) && target != null && !target.disabled)
                {
                    GlobalPosition buddyPos = default;
                    bool got = (m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out buddyPos));
                    if (!got) buddyPos = target.GlobalPosition();
                    Vector3 buddyVel = target.rb ? target.rb.velocity : Vector3.zero;
                    LaserHasLock(__instance) = true;
                    LaserKnownPos(__instance) = buddyPos;
                    LaserKnownVel(__instance) = buddyVel;
                    SeekerTarget(__instance) = target;
                    if (m.targetID.Id == 0) m.SetTarget(target);
                    if (m.timeSinceSpawn >= 0.15f)
                        m.SetAimpoint(buddyPos, buddyVel);
                }

                var known = LaserKnownPos(__instance);
                Vector3 delta = known - m.GlobalPosition();
                if (!Finite(delta)) return;
                float dist = delta.magnitude;

                // Anti-helicopter / C-UAS CPA proximity detonation (Vikhr-M & APKWS-II FALCO)
                if (f.Spec.ProxyAirRadius > 0f && target != null && (target is Aircraft || target is Missile) &&
                    ShouldProxyDetonate(m, target, f.Spec.ProxyAirRadius, out Vector3 proxyDelta))
                {
                    f.Phase = "laser-proxy-detonate";
                    m.Detonate(-proxyDelta.normalized, false, false);
                    return;
                }

                if (f.Spec.Archetype == FlightArchetype.NorthVikhrSpiral)
                {
                    // Signature damped helical spiral around the laser corridor
                    ArmoryFlightProfiles.VikhrSpiralOffset(m.timeSinceSpawn, dist, f.Seed,
                        f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, out float rightOff, out float upOff);
                    f.SideOffset = rightOff;
                    if (Mathf.Abs(rightOff) > 0.05f || Mathf.Abs(upOff) > 0.05f)
                    {
                        Vector3 fwd = dist > 1f ? delta / dist : m.transform.forward;
                        Vector3 right = Vector3.Cross(Vector3.up, fwd);
                        if (right.sqrMagnitude < 1e-4f) right = Vector3.right; else right.Normalize();
                        Vector3 up = Vector3.Cross(fwd, right).normalized;
                        var aim = Aimpoint(m) + right * rightOff + up * upOff;
                        m.SetAimpoint(aim, LaserKnownVel(__instance));
                        f.Phase = LaserHasLock(__instance) ? "beam-spiral" : "beam-coast";
                    }
                    else f.Phase = "beam-terminal";
                }
                else if (f.Spec.Archetype == FlightArchetype.WestHellfireLaser || f.Spec.Archetype == FlightArchetype.EastAkd10Laser)
                {
                    // Hellfire-R / AKD-10 laser top-attack ballistic loft over cover with ridge clearance
                    if (m.timeSinceSpawn < 0.35f) return;
                    ApplyAtgmTopAttack(m, known, LaserKnownVel(__instance), f, isLaser: true, "laser-loft", "laser-top-pop", "laser-roof-dive");
                }
                else if (f.Spec.Archetype == FlightArchetype.EastAkd9Light)
                {
                    // AKD-9 scout-helo flat rapid sprint
                    float vBias = ArmoryFlightProfiles.AtakaVerticalBias(m.timeSinceSpawn, dist);
                    var aim = known;
                    if (vBias > 0.1f)
                    {
                        aim.y = Mathf.Max(aim.y, m.GlobalPosition().y * 0.25f + known.y * 0.75f + vBias);
                        f.Phase = "akd9-flat-sprint";
                    }
                    else f.Phase = "akd9-terminal";
                    m.SetAimpoint(aim, LaserKnownVel(__instance));
                }
                else if (f.Spec.Archetype == FlightArchetype.WestApkwsLaser)
                {
                    m.SetAimpoint(known, LaserKnownVel(__instance));
                    f.Phase = "apkws-laser-sprint";
                }
                else if (f.Spec.Archetype == FlightArchetype.WestPavewayLaser)
                {
                    // GBU-24 Paveway III lifting-wing low-level laser glide bomb
                    if (m.timeSinceSpawn < 0.5f) return;
                    float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
                    float heightAbove = Mathf.Max(0f, m.GlobalPosition().y - known.y);
                    float bias = ArmoryFlightProfiles.GlideBombVerticalBias(flatDist, heightAbove, f.Spec.TerminalDiveRange, f.Spec.GlideSlopeBias, 0f);
                    var aim = known;
                    if (bias > 1f)
                    {
                        aim.y += bias;
                        f.Phase = "paveway-laser-glide";
                    }
                    else f.Phase = "paveway-laser-dive";
                    m.SetAimpoint(aim, LaserKnownVel(__instance));
                }
            }
            catch (Exception ex) { f.Failed = true; log?.LogError("[Armory Flight] Laser step failed: " + ex); }
        }

        // =========================================================================
        // 5. OPTICAL SEEKER (Ramrod, Spindle, Bellthorn, Lodestar MITL, Petrel, Heron, Grebe, Glide Bombs)
        // =========================================================================
        static void OptInitPostfix(OpticalSeeker __instance)
        {
            var m = __instance.GetComponent<Missile>();
            var f = InitState(m, OptKnownPos(__instance));
            if (f == null) return;
            f.LockedTarget = SeekerTarget(__instance);
            if (f.Spec.Archetype == FlightArchetype.NorthLmurMitl ||
                f.Spec.Archetype == FlightArchetype.EuroAkeronMitl ||
                f.Spec.Archetype == FlightArchetype.WestSpikeNlosMitl ||
                f.Spec.Archetype == FlightArchetype.WestAltiusLoiter ||
                f.Spec.Archetype == FlightArchetype.WestSlamErMitl ||
                f.Spec.Archetype == FlightArchetype.EastCm502Mitl ||
                f.Spec.Archetype == FlightArchetype.EastKd63Mitl ||
                f.Spec.Archetype == FlightArchetype.EastCh901Loiter)
                ArmoryMitl.RegisterLaunch(m, __instance, f);
        }

        static void OptSeekPostfix(OpticalSeeker __instance)
        {
            var m = __instance.GetComponent<Missile>();
            if (!Owned(m) || !States.TryGetValue(m, out var f) || f.Failed) return;
            try
            {
                switch (f.Spec.Archetype)
                {
                    case FlightArchetype.RamrodBallistic:
                        if (m.timeSinceSpawn >= 1.1f) StepRamrod(m, OptKnownPos(__instance), f);
                        break;
                    case FlightArchetype.NorthAtakaFlat:
                        StepAtaka(m, __instance, f);
                        break;
                    case FlightArchetype.NorthKhrizantemaDual:
                        StepKhrizantema(m, __instance, f);
                        break;
                    case FlightArchetype.NorthLmurMitl:
                        StepLodestar(m, __instance, f);
                        break;
                    case FlightArchetype.EastAgmStandOff:
                    case FlightArchetype.EastAgmTopAttack:
                    case FlightArchetype.EastAgmLowSprint:
                        StepEastAgm(m, __instance, f);
                        break;
                    case FlightArchetype.EastGlidePlunge:
                    case FlightArchetype.EastGlideDispenser:
                        StepGlideBomb(m, __instance, f);
                        break;
                    case FlightArchetype.WestHacmScramjet:
                        StepHighSpeedHypersonic(m, __instance, f);
                        break;
                    case FlightArchetype.WestMopPenetrator:
                        StepMopPenetrator(m, __instance, f);
                        break;
                    case FlightArchetype.WestSdb2TriMode:
                        StepSdb2TriMode(m, __instance, f);
                        break;
                    case FlightArchetype.WestJsowEr:
                        StepJsowEr(m, __instance, f);
                        break;
                    case FlightArchetype.WestCbu105Wcmd:
                        StepCbu105Wcmd(m, __instance, f);
                        break;
                    case FlightArchetype.EuroBrimstoneSalvo:
                        StepEuroBrimstone(m, __instance, f);
                        break;
                    case FlightArchetype.EuroSpear3MiniCruise:
                        StepEuroSpear3(m, __instance, f);
                        break;
                    case FlightArchetype.EuroAasmHammer:
                        StepEuroHammer(m, __instance, f);
                        break;
                    case FlightArchetype.EuroAkeronMitl:
                    case FlightArchetype.WestSpikeNlosMitl:
                    case FlightArchetype.WestSlamErMitl:
                    case FlightArchetype.EastCm502Mitl:
                    case FlightArchetype.EastKd63Mitl:
                        StepLodestar(m, __instance, f);
                        break;
                    case FlightArchetype.WestLongbowMmw:
                    case FlightArchetype.WestJagmMr:
                    case FlightArchetype.EastBa21DualMode:
                        StepMmwSalvoAtgm(m, __instance, f);
                        break;
                    case FlightArchetype.WestMaverickDirect:
                        StepEastAgm(m, __instance, f);
                        break;
                    case FlightArchetype.WestAltiusLoiter:
                    case FlightArchetype.EastCh901Loiter:
                        StepHunterKillerLoiter(m, __instance, f);
                        break;
                    case FlightArchetype.WestQuicksinkMaritime:
                        StepQuicksinkMaritime(m, __instance, f);
                        break;
                    case FlightArchetype.WestPoweredJdam:
                        StepJsowEr(m, __instance, f);
                        break;
                    case FlightArchetype.WestSdb1Glide:
                        StepGlideBomb(m, __instance, f);
                        break;
                    case FlightArchetype.EastGb1000Penetrator:
                        StepMopPenetrator(m, __instance, f);
                        break;
                    case FlightArchetype.WestMakoHypersonic:
                    case FlightArchetype.EastYj19Scramjet:
                    case FlightArchetype.EastCm400Aeroballistic:
                        StepHighSpeedHypersonic(m, __instance, f);
                        break;
                    case FlightArchetype.EastYj9LightAshm:
                        StepYj9LightAshm(m, __instance, f);
                        break;
                }
            }
            catch (Exception ex) { f.Failed = true; log?.LogError("[Armory Flight] Optical step failed: " + ex); }
        }

        static void StepRamrod(Missile m, GlobalPosition known, FlightState f)
        {
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta) || !Finite(m.rb.velocity)) return;
            f.Progress = Math.Max(f.Progress, ArmoryFlightProfiles.Clamp01(Vector3.Dot(m.GlobalPosition() - f.Launch, f.Direction) / f.Range));
            GlobalPosition native = Aimpoint(m);
            if (!ArmoryFlightProfiles.LongRamrodArc(f.Range))
            {
                native.y = Mathf.Max(native.y, known.y + ArmoryFlightProfiles.RamrodNearLoft(f.Progress, f.Range));
                m.SetAimpoint(native, TargetVelocity(m));
                f.Phase = f.Progress < 0.65f ? "loft" : "terminal";
                return;
            }
            if (m.EngineOn())
            {
                f.Phase = "boost-arc";
                native.y = known.y + Mathf.Max(0f, native.y - known.y) * ArmoryFlightProfiles.RamrodBoostBias(f.Range);
                m.SetAimpoint(native, TargetVelocity(m));
                return;
            }
            float blend = f.Terminal ? 0f : ArmoryFlightProfiles.RamrodCoast(f.Progress, f.Range, m.GlobalPosition().y - known.y);
            if (blend <= 0f) { f.Terminal = true; f.Phase = "terminal"; return; }
            f.Phase = "ballistic-coast";
            GlobalPosition coast = m.GlobalPosition() + m.rb.velocity * 10f;
            m.SetAimpoint(native + (coast - native) * blend, TargetVelocity(m));
        }

        static void StepAtaka(Missile m, OpticalSeeker seeker, FlightState f)
        {
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float dist = delta.magnitude;
            var target = SeekerTarget(seeker);

            // CPA proximity burst vs low-flying helicopters
            if (f.Spec.ProxyAirRadius > 0f && target is Aircraft &&
                ShouldProxyDetonate(m, target, f.Spec.ProxyAirRadius, out Vector3 proxyDelta))
            {
                f.Phase = "proxy-detonate";
                m.Detonate(-proxyDelta.normalized, false, false);
                return;
            }

            float vBias = ArmoryFlightProfiles.AtakaVerticalBias(m.timeSinceSpawn, dist);
            var aim = Aimpoint(m);
            if (vBias > 0.1f)
            {
                aim.y = Mathf.Max(aim.y, m.GlobalPosition().y * 0.35f + known.y * 0.65f + vBias);
                m.SetAimpoint(aim, TargetVelocity(m));
                f.Phase = m.timeSinceSpawn < 0.85f ? "pop-clear" : "flat-dash";
            }
            else
            {
                f.Phase = "terminal";
            }
        }

        static void StepKhrizantema(Missile m, OpticalSeeker seeker, FlightState f)
        {
            var target = SeekerTarget(seeker);
            // All-weather dual-mode mmW channel: hold lock cleanly through smoke or momentary visual obstruction
            if (target != null && !target.disabled)
            {
                if (!OptHasVisual(seeker) && m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition tracked))
                {
                    OptKnownPos(seeker) = tracked;
                    if (target.rb) OptKnownVel(seeker) = target.rb.velocity;
                    f.MemoryPos = tracked;
                    f.HasMemory = true;
                }
            }
            var known = OptKnownPos(seeker);
            if (m.timeSinceSpawn < 0.45f) return;
            ApplyAtgmTopAttack(m, known, TargetVelocity(m), f, isLaser: false, "mmw-cruise", "top-attack-pop", "roof-dive");
        }

        static void StepLodestar(Missile m, OpticalSeeker seeker, FlightState f)
        {
            // Check if MITL manual steering or retargeting is active for this LMUR
            if (ArmoryMitl.TryGetGuidanceOverride(m, seeker, out GlobalPosition mitlAim, out Vector3 mitlVel, out string mitlPhase))
            {
                if (Finite(mitlAim - m.GlobalPosition()))
                {
                    m.SetAimpoint(mitlAim, mitlVel);
                    f.Phase = mitlPhase;
                    return;
                }
            }

            // Autonomous LOAL / target-loss fallback reacquisition
            var target = SeekerTarget(seeker);
            if (target == null || target.disabled)
            {
                if (!f.TargetLostNotified)
                {
                    f.TargetLostNotified = true;
                    ArmoryMitl.NotifyTargetLost(m);
                }
                // Periodically scan for a new hostile near the last known target position (2.5 km search cone)
                if (Time.time >= f.NextScan)
                {
                    f.NextScan = Time.time + 0.6f;
                    var replacement = FindNearestHostile(m, OptKnownPos(seeker), 2500f);
                    if (replacement != null)
                        ApplyRetarget(m, seeker, replacement, "auto-reacquire");
                }
            }
            else
            {
                f.TargetLostNotified = false;
                if (m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition tracked))
                {
                    OptKnownPos(seeker) = tracked;
                    if (target.rb) OptKnownVel(seeker) = target.rb.velocity;
                }
            }

            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
            float cruiseY = ArmoryFlightProfiles.LmurCruiseHeight(m.timeSinceSpawn, flatDist, f.Range, m.speed, f.Spec.CruiseAgl, f.Spec.TerminalDiveRange);

            if (cruiseY > 2f)
            {
                // Sustain assist for long-range MITL missiles (Akeron, Spike-NLOS, SLAM-ER, CM-502KG, KD-63) over hilly terrain
                bool needsSustain = f.Spec.Archetype == FlightArchetype.EuroAkeronMitl ||
                                    f.Spec.Archetype == FlightArchetype.WestSpikeNlosMitl ||
                                    f.Spec.Archetype == FlightArchetype.WestSlamErMitl ||
                                    f.Spec.Archetype == FlightArchetype.EastCm502Mitl ||
                                    f.Spec.Archetype == FlightArchetype.EastKd63Mitl;
                float wantSpd = f.Spec.SprintTopSpeed > 50f ? f.Spec.SprintTopSpeed : 250f;
                if (needsSustain && !m.EngineOn() && flatDist > 1200f && m.rb && m.speed < wantSpd)
                {
                    m.rb.AddForce(m.transform.forward * (m.rb.mass * 20f), ForceMode.Force);
                    f.SprintActive = true;
                }
                // Multi-point ridge clearance so LOAL / Akeron / LMUR shots climb smoothly over steep ridgelines
                float lookAhead = Mathf.Clamp(m.speed * 3.2f, 350f, Mathf.Min(1300f, flatDist));
                Vector3 fwd = flatDist > 1f ? new Vector3(delta.x / flatDist, 0f, delta.z / flatDist) : m.transform.forward;
                float ridgeY = SampleRidgeHeight(m.GlobalPosition(), fwd, lookAhead, known.y);
                float ridgeMargin = flatDist < 2200f ? Mathf.Min(cruiseY, 110f) : Mathf.Max(140f, Mathf.Min(cruiseY, 220f));
                GlobalPosition wp = m.GlobalPosition() + fwd * lookAhead;
                wp.y = Mathf.Max(known.y + cruiseY, ridgeY + ridgeMargin);
                m.SetAimpoint(wp, TargetVelocity(m));
                f.Phase = m.timeSinceSpawn < 1.8f ? "lmur-climb" : (flatDist < f.Spec.TerminalDiveRange ? "lmur-dive-entry" : "lmur-cruise");
            }
            else
            {
                // Preserve native OpticalSeeker gravity-compensated terminal dive onto targetTransform
                f.Phase = "lmur-terminal";
            }
        }

        static void StepEastAgm(Missile m, OpticalSeeker seeker, FlightState f)
        {
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
            if (m.timeSinceSpawn < 0.8f) return;

            if (f.Spec.Archetype == FlightArchetype.EastAgmStandOff)
            {
                // AGM-88 Petrel: lofted stand-off cruise arc, then steep bunker-piercing plunge
                if (flatDist > f.Spec.TerminalDiveRange)
                {
                    float targetH = Mathf.Min(f.Spec.CruiseAgl, flatDist * 0.16f);
                    var aim = Aimpoint(m);
                    aim.y = Mathf.Max(aim.y, known.y + targetH);
                    m.SetAimpoint(aim, TargetVelocity(m));
                    f.Phase = "standoff-cruise";
                }
                else
                {
                    f.Phase = "bunker-plunge";
                }
            }
            else if (f.Spec.Archetype == FlightArchetype.EastAgmTopAttack)
            {
                // AGM-78 Heron: medium loft + crisp top-attack pop-and-dive
                float pop = ArmoryFlightProfiles.TerminalPopUpBunt(flatDist, f.Spec.PopUpHeight, 600f, f.Spec.TerminalDiveRange);
                float cruise = flatDist > f.Spec.TerminalDiveRange ? Mathf.Min(f.Spec.CruiseAgl, flatDist * 0.10f) : 0f;
                float addY = Mathf.Max(pop, cruise);
                if (addY > 1f)
                {
                    var aim = Aimpoint(m);
                    aim.y = Mathf.Max(aim.y, known.y + addY);
                    m.SetAimpoint(aim, TargetVelocity(m));
                    f.Phase = pop > 1f ? "top-attack" : "eo-cruise";
                }
                else f.Phase = "terminal";
            }
            else
            {
                // AGM-74 Grebe: low terrain-clearing tactical sprint
                if (flatDist > f.Spec.TerminalDiveRange)
                {
                    float groundY = SampleGroundHeight(m.GlobalPosition() + m.transform.forward * 450f, known.y);
                    var aim = Aimpoint(m);
                    aim.y = Mathf.Max(known.y + f.Spec.CruiseAgl, groundY + 95f);
                    m.SetAimpoint(aim, TargetVelocity(m));
                    f.Phase = "low-sprint";
                }
                else f.Phase = "terminal";
            }
        }

        static void StepGlideBomb(Missile m, OpticalSeeker seeker, FlightState f)
        {
            if (m.timeSinceSpawn < 1.2f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
            float heightAbove = Mathf.Max(0f, m.GlobalPosition().y - known.y);
            float bias = ArmoryFlightProfiles.GlideBombVerticalBias(flatDist, heightAbove,
                f.Spec.TerminalDiveRange, f.Spec.GlideSlopeBias,
                f.Spec.Archetype == FlightArchetype.EastGlideDispenser ? f.Spec.PopUpHeight : 0f);
            if (bias > 1f)
            {
                var aim = Aimpoint(m);
                aim.y += bias;
                m.SetAimpoint(aim, TargetVelocity(m));
                f.Phase = f.Spec.Archetype == FlightArchetype.EastGlideDispenser ? "dispenser-glide" : "energy-glide";
            }
            else
            {
                f.Phase = "steep-plunge";
            }
        }

        // ---- Armory West Optical Seeker Profiles (HACM, MOP, StormBreaker SDB-II, JSOW-ER, CBU-105) ----
        static void StepHacmScramjet(Missile m, OpticalSeeker seeker, FlightState f)
        {
            if (m.timeSinceSpawn < 0.7f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);
            float flatDist = flat.magnitude;
            float cruiseH = ArmoryFlightProfiles.HacmScramjetHeight(flatDist, f.Range, f.Spec.CruiseAgl, f.Spec.TerminalDiveRange);

            // Sustained Mach 5 scramjet cruise assist once above booster burnout if airspeed dips
            if (m.timeSinceSpawn > 3.0f && !m.EngineOn() && flatDist > 1200f && m.rb && m.speed < f.Spec.SprintTopSpeed * 0.92f)
            {
                m.rb.AddForce(m.transform.forward * (m.rb.mass * 38f), ForceMode.Force);
                f.SprintActive = true;
            }

            Vector3 fwd = flatDist > 1f ? flat / flatDist : m.transform.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            float weave = ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, flatDist, f.Seed,
                f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 2200f, 18000f);
            f.SideOffset = weave;

            if (cruiseH > 20f || Mathf.Abs(weave) > 1f)
            {
                float ahead = Mathf.Min(flatDist, Mathf.Clamp(m.speed * 3.5f, 1200f, 6500f));
                GlobalPosition wp = m.GlobalPosition() + fwd * ahead + right * weave;
                wp.y = known.y + cruiseH;
                m.SetAimpoint(wp, TargetVelocity(m));
                f.Phase = flatDist <= f.Spec.TerminalDiveRange ? "scramjet-dive" : (m.GlobalPosition().y < known.y + cruiseH * 0.7f ? "scramjet-climb" : "scramjet-cruise");
            }
            else
            {
                f.Phase = "scramjet-impact";
            }
        }

        static void StepMopPenetrator(Missile m, OpticalSeeker seeker, FlightState f)
        {
            if (m.timeSinceSpawn < 0.9f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
            float heightAbove = Mathf.Max(0f, m.GlobalPosition().y - known.y);
            float bias = ArmoryFlightProfiles.MopVerticalizeBias(flatDist, heightAbove, f.Spec.TerminalDiveRange);
            if (bias > 1f)
            {
                var aim = Aimpoint(m);
                aim.y += bias;
                m.SetAimpoint(aim, TargetVelocity(m));
                f.Phase = flatDist > f.Spec.TerminalDiveRange ? "mop-standoff" : "mop-verticalize";
            }
            else
            {
                f.Phase = "mop-bunker-impact";
            }
        }

        static void StepSdb2TriMode(Missile m, OpticalSeeker seeker, FlightState f)
        {
            var target = SeekerTarget(seeker);
            // All-weather tri-mode mmW + datalink tracking of moving vehicles/boats
            if (target != null && !target.disabled)
            {
                if (m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition tracked))
                {
                    OptKnownPos(seeker) = tracked;
                    if (target.rb) OptKnownVel(seeker) = target.rb.velocity;
                }
            }
            else if (Time.time >= f.NextScan && m.timeSinceSpawn > 2.0f)
            {
                // Autonomous StormBreaker target-loss re-acquisition (1.5 km search for surviving hostiles)
                f.NextScan = Time.time + 0.6f;
                var replacement = FindNearestHostile(m, OptKnownPos(seeker), 1500f);
                if (replacement != null)
                {
                    SeekerTarget(seeker) = replacement;
                    OptTargetTransform(seeker) = replacement.maxRadius > 20f ? replacement.GetRandomPart() : replacement.transform;
                    OptKnownPos(seeker) = replacement.GlobalPosition();
                    OptKnownVel(seeker) = replacement.rb ? replacement.rb.velocity : Vector3.zero;
                    m.SetTarget(replacement);
                    f.Phase = "sdb2-reacquired";
                }
            }

            if (m.timeSinceSpawn < 1.0f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
            float heightAbove = Mathf.Max(0f, m.GlobalPosition().y - known.y);
            float bias = ArmoryFlightProfiles.GlideBombVerticalBias(flatDist, heightAbove,
                f.Spec.TerminalDiveRange, f.Spec.GlideSlopeBias, 0f);
            if (bias > 1f)
            {
                var aim = Aimpoint(m);
                aim.y += bias;
                m.SetAimpoint(aim, TargetVelocity(m));
                f.Phase = "sdb2-trimode-glide";
            }
            else
            {
                f.Phase = "sdb2-roof-dive";
            }
        }

        static void StepJsowEr(Missile m, OpticalSeeker seeker, FlightState f)
        {
            if (m.timeSinceSpawn < 1.1f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
            float heightAbove = Mathf.Max(0f, m.GlobalPosition().y - known.y);

            // JSOW-ER turbojet sustain assist during extended stand-off glide (keeps 235+ m/s cruise energy)
            if (flatDist > f.Spec.TerminalDiveRange && m.rb && m.speed < f.Spec.SprintTopSpeed)
            {
                m.rb.AddForce(m.transform.forward * (m.rb.mass * 16f), ForceMode.Force);
                f.SprintActive = true;
            }

            if (flatDist > f.Spec.TerminalDiveRange)
            {
                float groundY = SampleGroundHeight(m.GlobalPosition() + m.transform.forward * 550f, known.y);
                float bias = ArmoryFlightProfiles.GlideBombVerticalBias(flatDist, heightAbove,
                    f.Spec.TerminalDiveRange, f.Spec.GlideSlopeBias, 0f);
                var aim = Aimpoint(m);
                aim.y = Mathf.Max(aim.y + bias, groundY + f.Spec.CruiseAgl);
                m.SetAimpoint(aim, TargetVelocity(m));
                f.Phase = "jsow-er-cruise";
            }
            else
            {
                f.Phase = "jsow-broach-dive";
            }
        }

        static void StepCbu105Wcmd(Missile m, OpticalSeeker seeker, FlightState f)
        {
            if (m.timeSinceSpawn < 0.8f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
            float heightAbove = Mathf.Max(0f, m.GlobalPosition().y - known.y);
            // WCMD wind-compensated steering cleanly over the 650 m optimal sensor-fuzed dispense point
            float bias = ArmoryFlightProfiles.GlideBombVerticalBias(flatDist, heightAbove,
                f.Spec.TerminalDiveRange, f.Spec.GlideSlopeBias, f.Spec.PopUpHeight);
            if (bias > 1f)
            {
                var aim = Aimpoint(m);
                aim.y += bias;
                m.SetAimpoint(aim, TargetVelocity(m));
                f.Phase = "wcmd-align";
            }
            else
            {
                f.Phase = "wcmd-dispense";
            }
        }

        // ---- Armory Europe Optical Seeker Profiles (Brimstone 3, SPEAR 3, AASM Hammer) ----
        static void StepEuroBrimstone(Missile m, OpticalSeeker seeker, FlightState f)
        {
            var target = SeekerTarget(seeker);
            if (target != null && !target.disabled)
            {
                if (m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition tracked))
                {
                    OptKnownPos(seeker) = tracked;
                    if (target.rb) OptKnownVel(seeker) = target.rb.velocity;
                }
            }
            else if (Time.time >= f.NextScan && m.timeSinceSpawn > 1.2f)
            {
                // Brimstone 3 salvo deconfliction: if primary target dies, immediately acquire adjacent armor/boat within 1.8 km
                f.NextScan = Time.time + 0.45f;
                var replacement = FindNearestHostile(m, OptKnownPos(seeker), 1800f);
                if (replacement != null)
                {
                    SeekerTarget(seeker) = replacement;
                    OptTargetTransform(seeker) = replacement.maxRadius > 20f ? replacement.GetRandomPart() : replacement.transform;
                    OptKnownPos(seeker) = replacement.GlobalPosition();
                    OptKnownVel(seeker) = replacement.rb ? replacement.rb.velocity : Vector3.zero;
                    m.SetTarget(replacement);
                    f.Phase = "brimstone-reacquire";
                }
            }

            if (m.timeSinceSpawn < 0.45f) return;
            var known = OptKnownPos(seeker);
            ApplyAtgmTopAttack(m, known, TargetVelocity(m), f, isLaser: false, "brimstone-mmw-sprint", "brimstone-top-pop", "brimstone-roof-dive");
        }

        static void StepEuroSpear3(Missile m, OpticalSeeker seeker, FlightState f)
        {
            var target = SeekerTarget(seeker);
            if (target != null && !target.disabled)
            {
                if (m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition tracked))
                {
                    OptKnownPos(seeker) = tracked;
                    if (target.rb) OptKnownVel(seeker) = target.rb.velocity;
                }
            }
            else if (Time.time >= f.NextScan && m.timeSinceSpawn > 2.0f)
            {
                f.NextScan = Time.time + 0.6f;
                var replacement = FindNearestHostile(m, OptKnownPos(seeker), 2500f);
                if (replacement != null)
                {
                    SeekerTarget(seeker) = replacement;
                    OptTargetTransform(seeker) = replacement.maxRadius > 20f ? replacement.GetRandomPart() : replacement.transform;
                    OptKnownPos(seeker) = replacement.GlobalPosition();
                    OptKnownVel(seeker) = replacement.rb ? replacement.rb.velocity : Vector3.zero;
                    m.SetTarget(replacement);
                    f.Phase = "spear3-reacquire";
                }
            }

            if (m.timeSinceSpawn < 0.9f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);
            float flatDist = flat.magnitude;

            // SPEAR 3 compact turbojet sustain keeps 285 m/s cruise across 95 km stand-off
            if (flatDist > 850f && m.rb && m.speed < f.Spec.SprintTopSpeed)
            {
                m.rb.AddForce(m.transform.forward * (m.rb.mass * 19f), ForceMode.Force);
                f.SprintActive = true;
            }

            Vector3 fwd = flatDist > 1f ? flat / flatDist : m.transform.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            float weave = ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, flatDist, f.Seed,
                f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 900f, 6500f);
            f.SideOffset = weave;

            if (flatDist > f.Spec.TerminalDiveRange)
            {
                float ahead = Mathf.Min(flatDist, Mathf.Clamp(m.speed * 3.6f, 450f, 1500f));
                float ridgeY = SampleRidgeHeight(m.GlobalPosition(), fwd, ahead, known.y);
                // Damp weave slightly while vaulting steep ridges so SPEAR 3 never clips a mountainside
                float safeWeave = ridgeY > m.GlobalPosition().y - 60f ? weave * 0.25f : weave;
                GlobalPosition wp = m.GlobalPosition() + fwd * ahead + right * safeWeave;
                wp.y = Mathf.Max(known.y + f.Spec.CruiseAgl, ridgeY + 185f);
                m.SetAimpoint(wp, TargetVelocity(m));
                f.Phase = Mathf.Abs(safeWeave) > 1f ? "spear3-weave" : "spear3-turbojet-cruise";
            }
            else
            {
                f.Phase = "spear3-terminal-dive";
            }
        }

        static void StepEuroHammer(Missile m, OpticalSeeker seeker, FlightState f)
        {
            if (m.timeSinceSpawn < 0.5f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
            float heightAbove = Mathf.Max(0f, m.GlobalPosition().y - known.y);

            // Safran AASM Hammer solid rocket booster burn (0.5 s - 8.0 s) lets low-altitude jets lob over SAM rings!
            if (m.timeSinceSpawn <= 8.0f && flatDist > 1600f && m.rb && m.speed < f.Spec.SprintTopSpeed)
            {
                m.rb.AddForce(m.transform.forward * (m.rb.mass * 28f), ForceMode.Force);
                f.SprintActive = true;
            }

            if (m.timeSinceSpawn <= 8.0f && flatDist > f.Spec.TerminalDiveRange * 1.4f && heightAbove < f.Spec.CruiseAgl)
            {
                var aim = Aimpoint(m);
                aim.y = Mathf.Max(aim.y, known.y + Mathf.Min(f.Spec.CruiseAgl, flatDist * 0.22f));
                m.SetAimpoint(aim, TargetVelocity(m));
                f.Phase = "hammer-rocket-climb";
                return;
            }

            float bias = ArmoryFlightProfiles.MopVerticalizeBias(flatDist, heightAbove, f.Spec.TerminalDiveRange);
            if (bias > 1f)
            {
                var aim = Aimpoint(m);
                aim.y += bias;
                m.SetAimpoint(aim, TargetVelocity(m));
                f.Phase = flatDist > f.Spec.TerminalDiveRange ? "hammer-glide" : "hammer-verticalize";
            }
            else
            {
                f.Phase = "hammer-85deg-impact";
            }
        }

        // ---- Armory 2.6.0 West/East Gap Optical Seeker Profiles ----
        static void StepMmwSalvoAtgm(Missile m, OpticalSeeker seeker, FlightState f)
        {
            // AGM-114L Longbow, AGM-179 JAGM-MR, Blue Arrow 21 (all-weather mmW track + salvo re-acquisition + roof plunge)
            var target = SeekerTarget(seeker);
            if (target != null && !target.disabled)
            {
                if (m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition tracked))
                {
                    OptKnownPos(seeker) = tracked;
                    if (target.rb) OptKnownVel(seeker) = target.rb.velocity;
                }
            }
            else if (Time.time >= f.NextScan && m.timeSinceSpawn > 1.2f)
            {
                f.NextScan = Time.time + 0.45f;
                float r = f.Spec.Archetype == FlightArchetype.WestLongbowMmw ? 1800f : 2200f;
                var replacement = FindNearestHostile(m, OptKnownPos(seeker), r);
                if (replacement != null)
                {
                    SeekerTarget(seeker) = replacement;
                    OptTargetTransform(seeker) = replacement.maxRadius > 20f ? replacement.GetRandomPart() : replacement.transform;
                    OptKnownPos(seeker) = replacement.GlobalPosition();
                    OptKnownVel(seeker) = replacement.rb ? replacement.rb.velocity : Vector3.zero;
                    m.SetTarget(replacement);
                    f.Phase = "mmw-salvo-reacquire";
                }
            }

            if (m.timeSinceSpawn < 0.45f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float dist = delta.magnitude;

            // Dual-thrust sustain assist on 16-18 km JAGM-MR and Blue Arrow 21
            if (f.Spec.SprintTopSpeed > 100f && !m.EngineOn() && dist > 900f && m.rb && m.speed < f.Spec.SprintTopSpeed * 0.85f)
            {
                m.rb.AddForce(m.transform.forward * (m.rb.mass * 24f), ForceMode.Force);
                f.SprintActive = true;
            }

            ApplyAtgmTopAttack(m, known, TargetVelocity(m), f, isLaser: false, "mmw-sprint", "mmw-roof-pop", "mmw-roof-dive");
        }

        static void StepHunterKillerLoiter(Missile m, OpticalSeeker seeker, FlightState f)
        {
            // ALTIUS-700M & CH-901 Swarm-Bee: MITL-capable hunter-killer loitering munitions!
            if (ArmoryMitl.TryGetGuidanceOverride(m, seeker, out GlobalPosition mitlAim, out Vector3 mitlVel, out string mitlPhase))
            {
                if (Finite(mitlAim - m.GlobalPosition()))
                {
                    m.SetAimpoint(mitlAim, mitlVel);
                    f.Phase = mitlPhase;
                    return;
                }
            }

            bool isCh901 = f.Spec.Archetype == FlightArchetype.EastCh901Loiter;
            var target = SeekerTarget(seeker);
            if (target != null && !target.disabled && m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition tracked))
            {
                OptKnownPos(seeker) = tracked;
                if (target.rb) OptKnownVel(seeker) = target.rb.velocity;
            }
            else if (Time.time >= f.NextScan && m.timeSinceSpawn > 1.5f)
            {
                f.NextScan = Time.time + 0.6f;
                Unit found = null;
                if (isCh901)
                {
                    var rad = FindActiveHostileRadar(m, OptKnownPos(seeker), 6000f);
                    if (rad != null) found = rad.GetComponentInParent<Unit>();
                }
                if (found == null) found = FindNearestHostile(m, OptKnownPos(seeker), 5000f);
                if (found != null)
                {
                    ApplyRetarget(m, seeker, found, isCh901 ? "ch901-hunt" : "altius-hunt");
                    target = found;
                }
            }

            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);
            float flatDist = flat.magnitude;

            // Quiet electric/mini-turbojet loiter sustain keeps 190-195 m/s across 40-45 km & loiter orbits
            if (flatDist > 550f && m.rb && m.speed < f.Spec.SprintTopSpeed)
            {
                m.rb.AddForce(m.transform.forward * (m.rb.mass * 19f), ForceMode.Force);
                f.SprintActive = true;
            }

            if (f.OrbitStart <= 0f && flatDist <= f.Spec.TerminalDiveRange)
                f.OrbitStart = Time.time;

            float orbitAge = f.OrbitStart > 0f ? Time.time - f.OrbitStart : 0f;
            float maxOrbit = (target != null && !target.disabled) ? 5.5f : (isCh901 ? 50f : 45f);
            if (f.OrbitStart > 0f && orbitAge < maxOrbit && m.timeSinceSpawn < 110f)
            {
                ArmoryFlightProfiles.MaldOrbitOffset(orbitAge, f.Seed, f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, out float ox, out float oz);
                f.SideOffset = ox;
                var orbitPt = known + new Vector3(ox, 0f, oz);
                float groundY = SampleGroundHeight(orbitPt, known.y);
                orbitPt.y = Mathf.Max(known.y + f.Spec.CruiseAgl, groundY + 240f);
                m.SetAimpoint(orbitPt, Vector3.zero);
                f.Phase = isCh901 ? "ch901-loiter-hunt" : "altius-loiter-hunt";
                return;
            }

            if (flatDist > 1350f)
            {
                Vector3 fwd = flatDist > 1f ? flat / flatDist : m.transform.forward;
                float ahead = Mathf.Min(flatDist, Mathf.Clamp(m.speed * 3.5f, 400f, 1300f));
                float ridgeY = SampleRidgeHeight(m.GlobalPosition(), fwd, ahead, known.y);
                GlobalPosition wp = m.GlobalPosition() + fwd * ahead;
                wp.y = Mathf.Max(known.y + f.Spec.CruiseAgl, ridgeY + 170f);
                m.SetAimpoint(wp, TargetVelocity(m));
                f.Phase = isCh901 ? "ch901-ingress" : "altius-ingress";
            }
            else
            {
                f.Phase = isCh901 ? "ch901-terminal-dive" : "altius-terminal-dive";
            }
        }

        static void StepQuicksinkMaritime(Missile m, OpticalSeeker seeker, FlightState f)
        {
            // GBU-31Q Quicksink: 2,000 lb anti-ship JDAM tracking moving warships + 4 km warship re-acquisition
            var target = SeekerTarget(seeker);
            if (target != null && !target.disabled)
            {
                if (m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition tracked))
                {
                    OptKnownPos(seeker) = tracked;
                    if (target.rb) OptKnownVel(seeker) = target.rb.velocity;
                }
            }
            else if (Time.time >= f.NextScan && m.timeSinceSpawn > 1.5f)
            {
                f.NextScan = Time.time + 0.5f;
                var ship = FindBestHostileShip(m, OptKnownPos(seeker), 4000f) ?? FindNearestHostile(m, OptKnownPos(seeker), 2500f);
                if (ship != null)
                {
                    SeekerTarget(seeker) = ship;
                    OptTargetTransform(seeker) = ship.maxRadius > 20f ? ship.GetRandomPart() : ship.transform;
                    OptKnownPos(seeker) = ship.GlobalPosition();
                    OptKnownVel(seeker) = ship.rb ? ship.rb.velocity : Vector3.zero;
                    m.SetTarget(ship);
                    f.Phase = "quicksink-ship-reacquire";
                }
            }

            if (m.timeSinceSpawn < 0.9f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
            float heightAbove = Mathf.Max(0f, m.GlobalPosition().y - known.y);
            float bias = ArmoryFlightProfiles.GlideBombVerticalBias(flatDist, heightAbove, f.Spec.TerminalDiveRange, f.Spec.GlideSlopeBias, 0f);
            if (bias > 1f)
            {
                var aim = Aimpoint(m);
                aim.y += bias;
                m.SetAimpoint(aim, TargetVelocity(m));
                f.Phase = "quicksink-maritime-glide";
            }
            else f.Phase = "quicksink-keel-strike";
        }

        static void StepHighSpeedHypersonic(Missile m, OpticalSeeker seeker, FlightState f)
        {
            // Lockheed Mako, YJ-19 Scramjet, CM-400AKG: Mach 4.2-5.5+ high-altitude dash + moving-ship tracking + jink
            var target = SeekerTarget(seeker);
            if (target != null && !target.disabled)
            {
                if (m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition tracked))
                {
                    OptKnownPos(seeker) = tracked;
                    if (target.rb) OptKnownVel(seeker) = target.rb.velocity;
                }
            }
            else if (Time.time >= f.NextScan && m.timeSinceSpawn > 2.0f)
            {
                f.NextScan = Time.time + 0.5f;
                var replacement = FindBestHostileShip(m, OptKnownPos(seeker), 4500f) ?? FindNearestHostile(m, OptKnownPos(seeker), 4000f);
                if (replacement != null)
                {
                    SeekerTarget(seeker) = replacement;
                    OptTargetTransform(seeker) = replacement.maxRadius > 20f ? replacement.GetRandomPart() : replacement.transform;
                    OptKnownPos(seeker) = replacement.GlobalPosition();
                    OptKnownVel(seeker) = replacement.rb ? replacement.rb.velocity : Vector3.zero;
                    m.SetTarget(replacement);
                }
            }

            if (m.timeSinceSpawn < 0.7f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);
            float flatDist = flat.magnitude;
            float heightAbove = Mathf.Max(0f, m.GlobalPosition().y - known.y);
            Vector3 fwd = flatDist > 1f ? flat / flatDist : m.transform.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

            // Range-scaled hypersonic cruise ceiling so 16-25 km launches stay in a flyable <=22 deg dive corridor
            // while 50-160 km shots climb all the way to 11-13.5 km Mach 5+ cruise altitude!
            float maxCeiling = Mathf.Min(f.Spec.CruiseAgl, Mathf.Max(2200f, f.Range * 0.24f));
            float diveStart = Mathf.Max(f.Spec.TerminalDiveRange, maxCeiling * 2.5f);
            float alignDot = Vector3.Dot(m.transform.forward, delta.normalized);

            if (m.timeSinceSpawn > 2.2f && flatDist > 3800f && alignDot > 0.35f && m.rb && m.speed < f.Spec.SprintTopSpeed * 0.94f)
            {
                m.rb.AddForce(m.transform.forward * (m.rb.mass * 55f), ForceMode.Force);
                f.SprintActive = true;
            }

            if (flatDist <= 4200f || flatDist <= heightAbove * 1.55f || f.Impact)
            {
                f.Impact = true;
                f.SideOffset = 0f;
                m.SetAimpoint(known, TargetVelocity(m));
                f.Phase = "hyper-impact";
                return;
            }

            float cruiseH = flatDist <= diveStart
                ? maxCeiling * ArmoryFlightProfiles.Smooth((flatDist - 4200f) / Mathf.Max(1000f, diveStart - 4200f))
                : maxCeiling;
            float weave = ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, flatDist, f.Seed,
                f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 4500f, 18000f);
            f.SideOffset = weave;

            float ahead = Mathf.Min(flatDist, Mathf.Clamp(m.speed * 2.6f, 1200f, 5200f));
            GlobalPosition wp = m.GlobalPosition() + fwd * ahead + right * weave;
            wp.y = known.y + cruiseH;
            m.SetAimpoint(wp, TargetVelocity(m));
            f.Phase = flatDist <= diveStart ? "hyper-terminal-dive" : "hyper-cruise";
        }

        static void StepYj9LightAshm(Missile m, OpticalSeeker seeker, FlightState f)
        {
            // YJ-9 Light Naval Helicopter AShM: drops to 6 m sea-skim at 290 m/s with 3.5 km ship re-acquisition
            var target = SeekerTarget(seeker);
            if (target != null && !target.disabled)
            {
                if (m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition tracked))
                {
                    OptKnownPos(seeker) = tracked;
                    if (target.rb) OptKnownVel(seeker) = target.rb.velocity;
                }
            }
            else if (Time.time >= f.NextScan && m.timeSinceSpawn > 1.5f)
            {
                f.NextScan = Time.time + 0.5f;
                var ship = FindBestHostileShip(m, OptKnownPos(seeker), 3500f) ?? FindNearestHostile(m, OptKnownPos(seeker), 2500f);
                if (ship != null)
                {
                    SeekerTarget(seeker) = ship;
                    OptTargetTransform(seeker) = ship.maxRadius > 20f ? ship.GetRandomPart() : ship.transform;
                    OptKnownPos(seeker) = ship.GlobalPosition();
                    OptKnownVel(seeker) = ship.rb ? ship.rb.velocity : Vector3.zero;
                    m.SetTarget(ship);
                }
            }

            if (m.timeSinceSpawn < 0.6f) return;
            var known = OptKnownPos(seeker);
            Vector3 delta = known - m.GlobalPosition();
            if (!Finite(delta)) return;
            Vector3 flat = new Vector3(delta.x, 0f, delta.z);
            float flatDist = flat.magnitude;

            if (flatDist > 500f && m.rb && m.speed < f.Spec.SprintTopSpeed)
            {
                m.rb.AddForce(m.transform.forward * (m.rb.mass * 22f), ForceMode.Force);
                f.SprintActive = true;
            }

            if (flatDist > f.Spec.TerminalDiveRange)
            {
                Vector3 fwd = flatDist > 1f ? flat / flatDist : m.transform.forward;
                float ahead = Mathf.Min(flatDist, Mathf.Clamp(m.speed * 2.8f, 400f, 1200f));
                float ridgeY = SampleRidgeHeight(m.GlobalPosition(), fwd, ahead, known.y);
                GlobalPosition wp = m.GlobalPosition() + fwd * ahead;
                wp.y = Mathf.Max(known.y + f.Spec.CruiseAgl, Mathf.Max(ridgeY + 24f, 14f));
                m.SetAimpoint(wp, TargetVelocity(m));
                f.Phase = "yj9-wave-skim";
            }
            else f.Phase = "yj9-hull-impact";
        }

        // =========================================================================
        // 5b. OPTICAL SEEKER BOMB (Valkyrie B61-12/13, Hammerhead GBU-57 MOP, Hailstorm CBU-105 WCMD)
        // =========================================================================
        static void OptBombInitPostfix(OpticalSeekerBomb __instance)
        {
            var m = __instance.GetComponent<Missile>();
            var f = InitState(m, OptBombKnownPos(__instance));
            if (f == null) return;
            if ((f.Spec.Archetype == FlightArchetype.WestB61Guided || f.Spec.Archetype == FlightArchetype.WestB83Strategic) && f.Spec.PopUpHeight > 10f)
                OptBombAirburst(__instance) = f.Spec.PopUpHeight;
        }

        static void OptBombSeekPostfix(OpticalSeekerBomb __instance)
        {
            var m = __instance.GetComponent<Missile>();
            if (!Owned(m) || !States.TryGetValue(m, out var f) || f.Failed || m.timeSinceSpawn < 0.8f) return;
            try
            {
                var known = OptBombKnownPos(__instance);
                Vector3 delta = known - m.GlobalPosition();
                if (!Finite(delta)) return;
                float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
                float heightAbove = Mathf.Max(0f, m.GlobalPosition().y - known.y);

                if (f.Spec.Archetype == FlightArchetype.WestB61Guided || f.Spec.Archetype == FlightArchetype.WestB83Strategic)
                {
                    float bias = ArmoryFlightProfiles.B61TailKitBias(flatDist, heightAbove, f.Spec.GlideSlopeBias);
                    if (bias > 1f)
                    {
                        var aim = Aimpoint(m);
                        aim.y += bias;
                        m.SetAimpoint(aim, OptBombKnownVel(__instance));
                        f.Phase = f.Spec.Archetype == FlightArchetype.WestB83Strategic ? "b83-strategic-trim" : "b61-tka-trim";
                    }
                    else
                    {
                        f.Phase = f.Spec.Archetype == FlightArchetype.WestB83Strategic ? "b83-airburst-dive" : "b61-airburst-dive";
                    }
                }
                else if (f.Spec.Archetype == FlightArchetype.WestMopPenetrator || f.Spec.Archetype == FlightArchetype.WestGbu72Penetrator)
                {
                    float bias = ArmoryFlightProfiles.MopVerticalizeBias(flatDist, heightAbove, f.Spec.TerminalDiveRange);
                    if (bias > 1f)
                    {
                        var aim = Aimpoint(m);
                        aim.y += bias;
                        m.SetAimpoint(aim, OptBombKnownVel(__instance));
                        f.Phase = flatDist > f.Spec.TerminalDiveRange ? "penetrator-standoff" : "penetrator-verticalize";
                    }
                    else
                    {
                        f.Phase = "penetrator-bunker-impact";
                    }
                }
                else if (f.Spec.Archetype == FlightArchetype.WestCbu105Wcmd)
                {
                    float bias = ArmoryFlightProfiles.GlideBombVerticalBias(flatDist, heightAbove,
                        f.Spec.TerminalDiveRange, f.Spec.GlideSlopeBias, f.Spec.PopUpHeight);
                    if (bias > 1f)
                    {
                        var aim = Aimpoint(m);
                        aim.y += bias;
                        m.SetAimpoint(aim, OptBombKnownVel(__instance));
                        f.Phase = "wcmd-align";
                    }
                    else
                    {
                        f.Phase = "wcmd-dispense";
                    }
                }
            }
            catch (Exception ex) { f.Failed = true; log?.LogError("[Armory Flight] OpticalBomb step failed: " + ex); }
        }

        // =========================================================================
        // 6. CRUISE / ANTI-SHIP SEEKER (Osprey, Manta, Cormorant)
        // =========================================================================
        static void CruiseInitPostfix(OpticalSeekerCruiseMissile __instance)
        {
            var m = __instance.GetComponent<Missile>();
            InitState(m, CruiseKnownPos(__instance));
        }

        // Run autonomous ship re-acquisition BEFORE native Seek() so PreTerminalMode() never self-destructs
        // an anti-ship missile (Sea-Wraith, Exocet, NSM, RBS-15) when its primary warship target sinks mid-flight!
        static void CruiseSeekPrefix(OpticalSeekerCruiseMissile __instance)
        {
            var m = __instance.GetComponent<Missile>();
            if (!Owned(m) || !States.TryGetValue(m, out var f) || f.Failed || m.timeSinceSpawn < 1.5f) return;
            float radius = 0f;
            bool shipOnly = true;
            string phaseTag = null;
            switch (f.Spec.Archetype)
            {
                case FlightArchetype.WestLrasmAutonomous: radius = 6000f; phaseTag = "lrasm-auto-reacquire"; break;
                case FlightArchetype.EuroExocetWaveSkim:  radius = 4500f; phaseTag = "exocet-reacquire"; break;
                case FlightArchetype.EuroNsmJsmJink:      radius = 5500f; phaseTag = "nsm-auto-reacquire"; break;
                case FlightArchetype.EuroRbs15Gungnir:    radius = 6000f; phaseTag = "rbs15-reacquire"; break;
                case FlightArchetype.WestHarpoonSkim:     radius = 5000f; phaseTag = "harpoon-reacquire"; break;
                case FlightArchetype.EastYj15Ramjet:      radius = 5000f; phaseTag = "yj15-reacquire"; break;
                case FlightArchetype.EastYj12HeavyRamjet: radius = 6000f; phaseTag = "yj12-reacquire"; break;
                case FlightArchetype.WestBarracudaSwarm:  radius = 4500f; shipOnly = false; phaseTag = "barracuda-swarm-retarget"; break;
                default: return;
            }
            var target = SeekerTarget(__instance);
            if ((target == null || target.disabled) && Time.time >= f.NextScan)
            {
                f.NextScan = Time.time + 0.5f;
                var best = shipOnly ? FindBestHostileShip(m, CruiseKnownPos(__instance), radius)
                                    : FindNearestHostile(m, CruiseKnownPos(__instance), radius);
                if (best != null)
                {
                    SeekerTarget(__instance) = best;
                    CruiseKnownPos(__instance) = best.GlobalPosition();
                    m.SetTarget(best);
                    f.Phase = phaseTag;
                }
            }
        }

        static void CruiseSeekPostfix(OpticalSeekerCruiseMissile __instance)
        {
            var m = __instance.GetComponent<Missile>();
            if (!Owned(m) || !States.TryGetValue(m, out var f) || f.Failed || m.timeSinceSpawn < 1.5f) return;
            try
            {
                var known = CruiseKnownPos(__instance);
                Vector3 delta = known - m.GlobalPosition();
                if (!Finite(delta)) return;
                float dist = new Vector3(delta.x, 0f, delta.z).magnitude;
                Vector3 fwd = dist > 1f ? new Vector3(delta.x / dist, 0f, delta.z / dist) : m.transform.forward;
                Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

                if (f.Spec.Archetype == FlightArchetype.EastAshmSupersonicSprint)
                {
                    // AShM-246 Manta (YJ-18): ignite supersonic terminal sprint + sea-skimming weave inside 10 km!
                    if (!f.SprintActive && dist <= f.Spec.TerminalDiveRange)
                    {
                        f.SprintActive = true;
                        var motors = MotorsField.GetValue(m) as Array;
                        if (motors != null)
                        {
                            for (int i = 0; i < motors.Length; i++)
                            {
                                var mot = motors.GetValue(i);
                                if (mot == null) continue;
                                MotorTopSpeedField.SetValue(mot, f.Spec.SprintTopSpeed);
                                MotorThrustField.SetValue(mot, (float)MotorThrustField.GetValue(mot) * 3.0f);
                            }
                        }
                        if (f.BaseThrust > 50f) m.ApplyTerminalBoost(f.BaseThrust * 3.0f);
                    }
                    float weave = ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, dist, f.Seed,
                        f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 750f, 8800f);
                    f.SideOffset = weave;
                    if (Mathf.Abs(weave) > 1f)
                    {
                        var aim = Aimpoint(m) + right * weave;
                        m.SetAimpoint(aim, TargetVelocity(m));
                    }
                    f.Phase = f.SprintActive ? "supersonic-sprint" : "sea-skim";
                }
                else if (f.Spec.Archetype == FlightArchetype.EastAshmPopUp ||
                         f.Spec.Archetype == FlightArchetype.WestHarpoonSkim)
                {
                    // AShM-158 Cormorant & AGM-84D Harpoon: ultra-low sea-skim -> terminal pop-up bunt onto warship deck
                    float pop = ArmoryFlightProfiles.TerminalPopUpBunt(dist, f.Spec.PopUpHeight, 620f, f.Spec.TerminalDiveRange);
                    if (pop > 1f)
                    {
                        var aim = Aimpoint(m);
                        aim.y = Mathf.Max(aim.y, known.y + pop);
                        m.SetAimpoint(aim, TargetVelocity(m));
                        f.Phase = f.Spec.Archetype == FlightArchetype.WestHarpoonSkim ? "harpoon-bunt-popup" : "popup-bunt";
                    }
                    else f.Phase = dist <= 620f ? "deck-dive" : "sea-skim";
                }
                else if (f.Spec.Archetype == FlightArchetype.EastCruiseStealth ||
                         f.Spec.Archetype == FlightArchetype.WestJassmStealth ||
                         f.Spec.Archetype == FlightArchetype.EuroScalpBroach ||
                         f.Spec.Archetype == FlightArchetype.EuroTaurusMephisto ||
                         f.Spec.Archetype == FlightArchetype.WestEramCruise ||
                         f.Spec.Archetype == FlightArchetype.WestBarracudaSwarm ||
                         f.Spec.Archetype == FlightArchetype.EastCj20Cruise)
                {
                    // Osprey / Spectre / Storm / Taurus / Rusty Dagger / Barracuda / CJ-20
                    float ridgeY = SampleRidgeHeight(m.GlobalPosition(), fwd, Mathf.Min(dist, 1200f), known.y);
                    bool climbingRidge = dist > 450f && ridgeY > m.GlobalPosition().y - 45f;
                    float weave = (climbingRidge || !CruiseTerminalMode(__instance)) ? 0f : ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, dist, f.Seed,
                        f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 900f, 6500f);
                    float pop = ArmoryFlightProfiles.TerminalPopUpBunt(dist, f.Spec.PopUpHeight, 480f, f.Spec.TerminalDiveRange);
                    f.SideOffset = weave;
                    if (Mathf.Abs(weave) > 1f || pop > 1f || climbingRidge)
                    {
                        var aim = Aimpoint(m) + right * weave;
                        if (climbingRidge) aim.y = Mathf.Max(aim.y, ridgeY + 135f);
                        if (pop > 1f) aim.y = Mathf.Max(aim.y, known.y + pop);
                        m.SetAimpoint(aim, TargetVelocity(m));
                    }
                    f.Phase = pop > 1f ? "popup-strike" : (Mathf.Abs(weave) > 1f ? "stealth-weave" : "terrain-skim");
                }
                else if (f.Spec.Archetype == FlightArchetype.EastYj15Ramjet ||
                         f.Spec.Archetype == FlightArchetype.EastYj12HeavyRamjet)
                {
                    // YJ-15 (Mach 2.8) & YJ-12 (Mach 3.5) Hi-Lo supersonic ramjet anti-ship carrier-killers!
                    if (dist > 600f && m.rb && m.speed < f.Spec.SprintTopSpeed * 0.96f && Vector3.Dot(m.transform.forward, fwd) > 0.35f)
                    {
                        m.rb.AddForce(m.transform.forward * (m.rb.mass * 72f), ForceMode.Force);
                        f.SprintActive = true;
                    }
                    float wantH = ArmoryFlightProfiles.AsmpaSupersonicHeight(dist, f.Range, f.Spec.CruiseAgl, f.Spec.TerminalDiveRange, f.Spec.PopUpHeight);
                    float weave = CruiseTerminalMode(__instance)
                        ? ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, dist, f.Seed,
                            f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 1400f, f.Spec.TerminalDiveRange)
                        : 0f;
                    f.SideOffset = weave;
                    if (dist > 1800f)
                    {
                        float ahead = Mathf.Min(dist, Mathf.Clamp(m.speed * 2.5f, 900f, 3600f));
                        GlobalPosition wp = m.GlobalPosition() + fwd * ahead + right * weave;
                        wp.y = known.y + wantH;
                        m.SetAimpoint(wp, TargetVelocity(m));
                    }
                    f.Phase = dist <= f.Spec.TerminalDiveRange ? "ramjet-supersonic-skim" : "ramjet-hi-cruise";
                }
                else if (f.Spec.Archetype == FlightArchetype.EuroExocetWaveSkim)
                {
                    // AShM-139 Exocet AM39: high-subsonic 315 m/s ultra-low 3.5 m wave-top skimming into the waterline hull
                    var target = SeekerTarget(__instance);
                    if ((target == null || target.disabled) && Time.time >= f.NextScan)
                    {
                        f.NextScan = Time.time + 0.7f;
                        var bestShip = FindBestHostileShip(m, known, 4500f);
                        if (bestShip != null)
                        {
                            SeekerTarget(__instance) = bestShip;
                            CruiseKnownPos(__instance) = bestShip.GlobalPosition();
                            known = bestShip.GlobalPosition();
                            m.SetTarget(bestShip);
                            f.Phase = "exocet-reacquire";
                        }
                    }
                    if (dist > 600f && m.rb && m.speed < f.Spec.SprintTopSpeed)
                    {
                        m.rb.AddForce(m.transform.forward * (m.rb.mass * 14f), ForceMode.Force);
                        f.SprintActive = true;
                    }
                    f.Phase = dist < 12000f ? "exocet-wave-skim" : "exocet-cruise";
                }
                else if (f.Spec.Archetype == FlightArchetype.EuroNsmJsmJink)
                {
                    // AShM-185 Strike-N (Kongsberg NSM / JSM): passive-IIR stealth + violent dual-axis CIWS corkscrew evasion
                    var target = SeekerTarget(__instance);
                    if ((target == null || target.disabled) && Time.time >= f.NextScan)
                    {
                        f.NextScan = Time.time + 0.7f;
                        var bestShip = FindBestHostileShip(m, known, 5500f);
                        if (bestShip != null)
                        {
                            SeekerTarget(__instance) = bestShip;
                            CruiseKnownPos(__instance) = bestShip.GlobalPosition();
                            known = bestShip.GlobalPosition();
                            m.SetTarget(bestShip);
                            f.Phase = "nsm-auto-reacquire";
                        }
                    }
                    float weave = CruiseTerminalMode(__instance)
                        ? ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, dist, f.Seed,
                            f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 550f, f.Spec.TerminalDiveRange)
                        : 0f;
                    float hop = Mathf.Abs(weave) > 5f ? f.Spec.PopUpHeight * (0.5f + 0.5f * Mathf.Sin(m.timeSinceSpawn * 2.4f + f.Seed)) : 0f;
                    f.SideOffset = weave;
                    if (Mathf.Abs(weave) > 1f)
                    {
                        var aim = Aimpoint(m) + right * weave;
                        if (hop > 1f) aim.y = Mathf.Max(aim.y, known.y + f.Spec.CruiseAgl + hop);
                        m.SetAimpoint(aim, TargetVelocity(m));
                    }
                    f.Phase = Mathf.Abs(weave) > 1f ? "nsm-ciws-corkscrew" : "nsm-passive-skim";
                }
                else if (f.Spec.Archetype == FlightArchetype.EuroRbs15Gungnir)
                {
                    // AShM-215 Gungnir (Saab RBS-15 Mk4): heavy SAP sea-skimmer + weave + sudden 135 m terminal deck-slam pop-up
                    var target = SeekerTarget(__instance);
                    if ((target == null || target.disabled) && Time.time >= f.NextScan)
                    {
                        f.NextScan = Time.time + 0.7f;
                        var bestShip = FindBestHostileShip(m, known, 6000f);
                        if (bestShip != null)
                        {
                            SeekerTarget(__instance) = bestShip;
                            CruiseKnownPos(__instance) = bestShip.GlobalPosition();
                            known = bestShip.GlobalPosition();
                            m.SetTarget(bestShip);
                            f.Phase = "rbs15-reacquire";
                        }
                    }
                    // Only apply lateral weave once OpticalSeekerCruiseMissile is in TerminalMode (aiming at target,
                    // not a short 200 m PreTerminalMode terrain waypoint!) so heavy sea-skimmers never bleed-stall.
                    float weave = CruiseTerminalMode(__instance)
                        ? ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, dist, f.Seed,
                            f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 1400f, 6800f)
                        : 0f;
                    float pop = ArmoryFlightProfiles.TerminalPopUpBunt(dist, f.Spec.PopUpHeight, 520f, f.Spec.TerminalDiveRange);
                    f.SideOffset = weave;
                    if (Mathf.Abs(weave) > 1f || pop > 1f)
                    {
                        var aim = Aimpoint(m) + right * weave;
                        if (pop > 1f) aim.y = Mathf.Max(aim.y, known.y + pop);
                        m.SetAimpoint(aim, TargetVelocity(m));
                    }
                    f.Phase = pop > 1f ? "rbs15-deck-popup" : (Mathf.Abs(weave) > 1f ? "rbs15-weave" : "rbs15-sea-skim");
                }
                else if (f.Spec.Archetype == FlightArchetype.EuroAsmpaRamjetNuke)
                {
                    // ALND-9 Valiant (MBDA ASMPA-R): Mach 3.2+ (1,050 m/s) supersonic ramjet sustain + 6 ECM bursts + 340 m 300 kt airburst
                    ReactiveCountermeasures(m, f, maxCharges: 6);
                    if (dist > 600f && m.rb && m.speed < f.Spec.SprintTopSpeed * 0.96f)
                    {
                        m.rb.AddForce(m.transform.forward * (m.rb.mass * 68f), ForceMode.Force);
                        f.SprintActive = true;
                    }
                    float wantH = ArmoryFlightProfiles.AsmpaSupersonicHeight(dist, f.Range, f.Spec.CruiseAgl, f.Spec.TerminalDiveRange, f.Spec.PopUpHeight);
                    float weave = ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, dist, f.Seed,
                        f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 1200f, 14000f);
                    f.SideOffset = weave;
                    float ahead = Mathf.Min(dist, Mathf.Clamp(m.speed * 3.0f, 1000f, 5500f));
                    GlobalPosition wp = m.GlobalPosition() + fwd * ahead + right * weave;
                    wp.y = known.y + wantH;
                    m.SetAimpoint(wp, TargetVelocity(m));

                    float altAbove = m.GlobalPosition().y - known.y;
                    if (m.IsArmed() && dist < 240f && altAbove >= 120f && altAbove <= 360f)
                    {
                        f.Phase = "asmpa-300kt-airburst";
                        m.Detonate(Vector3.down, false, false);
                        return;
                    }
                    f.Phase = dist <= f.Spec.TerminalDiveRange ? "asmpa-terminal-dash" : "asmpa-mach3-ramjet";
                }
                else if (f.Spec.Archetype == FlightArchetype.WestLrasmAutonomous)
                {
                    // AShM-258 Sea-Wraith (LRASM): autonomous enemy-ship search & threat re-acquisition + CIWS S-weave
                    var target = SeekerTarget(__instance);
                    if ((target == null || target.disabled) && Time.time >= f.NextScan)
                    {
                        f.NextScan = Time.time + 0.7f;
                        var bestShip = FindBestHostileShip(m, known, 6000f);
                        if (bestShip != null)
                        {
                            SeekerTarget(__instance) = bestShip;
                            CruiseKnownPos(__instance) = bestShip.GlobalPosition();
                            known = bestShip.GlobalPosition();
                            m.SetTarget(bestShip);
                            f.Phase = "lrasm-auto-reacquire";
                        }
                    }
                    float weave = ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, dist, f.Seed,
                        f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 650f, f.Spec.TerminalDiveRange);
                    float skiff = ArmoryFlightProfiles.TerminalPopUpBunt(dist, f.Spec.PopUpHeight, 450f, 1600f);
                    f.SideOffset = weave;
                    if (Mathf.Abs(weave) > 1f || skiff > 1f)
                    {
                        var aim = Aimpoint(m) + right * weave;
                        if (skiff > 1f) aim.y = Mathf.Max(aim.y, known.y + skiff);
                        m.SetAimpoint(aim, TargetVelocity(m));
                    }
                    f.Phase = skiff > 1f ? "lrasm-hull-strike" : (Mathf.Abs(weave) > 1f ? "lrasm-ciws-weave" : "lrasm-sea-skim");
                }
                else if (f.Spec.Archetype == FlightArchetype.WestLrsoNuclear ||
                         f.Spec.Archetype == FlightArchetype.EastCj20Nuke)
                {
                    // ALND-8 Sentinel (LRSO 150kt) & ALND-20 Long-Sword-N (CJ-20N 200kt): stealth skim + 8 ECM bursts + nuclear airburst
                    ReactiveCountermeasures(m, f, maxCharges: 8);
                    float ridgeY = SampleRidgeHeight(m.GlobalPosition(), fwd, Mathf.Min(dist, 1200f), known.y);
                    bool climbingRidge = dist > 1200f && ridgeY > m.GlobalPosition().y - 45f;
                    float weave = (climbingRidge || !CruiseTerminalMode(__instance)) ? 0f : ArmoryFlightProfiles.TerminalSeaWeave(m.timeSinceSpawn, dist, f.Seed,
                        f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, 900f, 6500f);
                    float pop = ArmoryFlightProfiles.TerminalPopUpBunt(dist, f.Spec.PopUpHeight, 250f, f.Spec.TerminalDiveRange);
                    f.SideOffset = weave;
                    if (Mathf.Abs(weave) > 1f || pop > 1f || climbingRidge)
                    {
                        var aim = Aimpoint(m) + right * weave;
                        if (climbingRidge) aim.y = Mathf.Max(aim.y, ridgeY + 135f);
                        if (pop > 1f) aim.y = Mathf.Max(aim.y, known.y + pop);
                        m.SetAimpoint(aim, TargetVelocity(m));
                    }
                    // Precision strategic airburst right over target at optimal height
                    if (m.IsArmed() && dist < 185f && m.GlobalPosition().y - known.y >= 130f)
                    {
                        f.Phase = f.Spec.Archetype == FlightArchetype.EastCj20Nuke ? "cj20n-airburst" : "lrso-airburst";
                        m.Detonate(Vector3.down, false, false);
                        return;
                    }
                    f.Phase = pop > 1f ? "nuke-airburst-climb" : (Mathf.Abs(weave) > 1f ? "nuke-stealth-weave" : "nuke-terrain-skim");
                }
                else if (f.Spec.Archetype == FlightArchetype.WestMaldDecoy ||
                         f.Spec.Archetype == FlightArchetype.EuroSpearEwJammer ||
                         f.Spec.Archetype == FlightArchetype.EastEwDecoy)
                {
                    // ALM-D60 Phantom (MALD-J), ALM-D40 Banshee (SPEAR-EW) & ALM-D80 Mirage (Chinese EW Decoy)
                    bool isSpearEw = f.Spec.Archetype == FlightArchetype.EuroSpearEwJammer;
                    bool isEastEw = f.Spec.Archetype == FlightArchetype.EastEwDecoy;
                    float jamRad = isSpearEw ? 16000f : (isEastEw ? 15000f : 14000f);
                    float jamPow = isSpearEw ? 0.72f : (isEastEw ? 0.68f : 0.65f);
                    MaldWideAreaJamming(m, f, jamRad, jamPow);
                    if (f.OrbitStart <= 0f && dist <= f.Spec.TerminalDiveRange)
                        f.OrbitStart = Time.time;

                    float orbitDur = isSpearEw ? 80f : (isEastEw ? 75f : 70f);
                    if (f.OrbitStart > 0f && Time.time - f.OrbitStart < orbitDur)
                    {
                        ArmoryFlightProfiles.MaldOrbitOffset(Time.time - f.OrbitStart, f.Seed,
                            f.Spec.WeaveAmplitude, f.Spec.WeaveFrequency, out float ox, out float oz);
                        f.SideOffset = ox;
                        var orbitPt = known + new Vector3(ox, 0f, oz);
                        float groundY = SampleGroundHeight(orbitPt, known.y);
                        orbitPt.y = Mathf.Max(known.y + f.Spec.CruiseAgl, groundY + 260f);
                        m.SetAimpoint(orbitPt, Vector3.zero);
                        f.Phase = isEastEw ? "east-ew-orbit-jam" : (isSpearEw ? "spear-ew-orbit-jam" : "mald-orbit-jam");
                    }
                    else if (f.OrbitStart <= 0f)
                    {
                        float groundY = SampleGroundHeight(m.GlobalPosition() + fwd * 600f, known.y);
                        var aim = Aimpoint(m);
                        aim.y = Mathf.Max(known.y + f.Spec.CruiseAgl, groundY + 260f);
                        m.SetAimpoint(aim, TargetVelocity(m));
                        f.Phase = isEastEw ? "east-ew-ingress-jam" : (isSpearEw ? "spear-ew-ingress-jam" : "mald-ingress-jam");
                    }
                    else
                    {
                        f.Phase = isEastEw ? "east-ew-terminal" : (isSpearEw ? "spear-ew-terminal" : "mald-terminal");
                    }
                }
            }
            catch (Exception ex) { f.Failed = true; log?.LogError("[Armory Flight] Cruise step failed: " + ex); }
        }

        // =========================================================================
        // 7. BALLISTIC GUIDANCE (Skewer, ARRW, JL-1 Nuclear ALBM, YJ-21 ASBM, YJ-17 Waverider, YJ-20 Biconical)
        // =========================================================================
        static bool IsCustomBallistic(FlightArchetype a) =>
            a == FlightArchetype.SkewerBoostGlide || a == FlightArchetype.WestArrwBoostGlide ||
            a == FlightArchetype.EastJl1NuclearAlbm || a == FlightArchetype.EastYj21Asbm ||
            a == FlightArchetype.EastYj17Waverider || a == FlightArchetype.EastYj20Biconical;

        static void BallisticInitPostfix(BallisticMissileGuidance __instance)
        {
            var m = __instance.GetComponent<Missile>();
            var f = InitState(m, BallisticKnownPos(__instance));
            if (f == null) return;
            if (f.Spec.Archetype == FlightArchetype.CoreHarrowMirv)
            {
                f.LockedTarget = SeekerTarget(__instance);
                BallisticArmDelay(__instance) = 4f;
                m.DeployFins();
                m.SetTorque(2.2f, 24f);
                TurnRate(m) = 24f;
                f.Phase = "mirv-boost";
                return;
            }
            if (!IsCustomBallistic(f.Spec.Archetype)) return;
            if (f.Range < 1000f) { States.Remove(m); return; }
            f.LockedTarget = SeekerTarget(__instance);
            BallisticArmDelay(__instance) = 4f;
            float thrust = 128000f, topSpd = f.Spec.SprintTopSpeed > 100f ? f.Spec.SprintTopSpeed : 2250f;
            float liftScale = 2.8f, fin = 2.8f, turn = 30f, gLim = 18f;
            switch (f.Spec.Archetype)
            {
                case FlightArchetype.SkewerBoostGlide:   thrust = 112000f; topSpd = 2100f; liftScale = 2.5f; fin = 2.5f; turn = 28f; gLim = 16f; break;
                case FlightArchetype.WestArrwBoostGlide: thrust = 132000f; topSpd = 2250f; break;
                case FlightArchetype.EastJl1NuclearAlbm: thrust = 148000f; topSpd = 2450f; liftScale = 2.4f; break;
                case FlightArchetype.EastYj21Asbm:       thrust = 142000f; topSpd = 2350f; turn = 34f; gLim = 20f; break;
                case FlightArchetype.EastYj17Waverider:  thrust = 136000f; topSpd = 2280f; liftScale = 3.2f; fin = 3.1f; turn = 36f; gLim = 22f; break;
                case FlightArchetype.EastYj20Biconical:  thrust = 145000f; topSpd = 2380f; turn = 32f; gLim = 20f; break;
            }
            var motors = MotorsField.GetValue(m) as Array;
            if (motors != null)
            {
                foreach (var motor in motors)
                {
                    MotorThrustField.SetValue(motor, thrust);
                    MotorTopSpeedField.SetValue(motor, topSpd);
                }
            }
            FinArea(m) = fin;
            m.DeployFins();
            m.SetTorque(2f, turn);
            GLimit(m) = gLim;
            TurnRate(m) = turn;
            var keys = Lift(m).keys;
            for (int i = 0; i < keys.Length; i++) { keys[i].value *= liftScale; keys[i].inTangent *= liftScale; keys[i].outTangent *= liftScale; }
            Lift(m) = new AnimationCurve(keys);
        }

        static void BallisticSeekPostfix(BallisticMissileGuidance __instance)
        {
            var m = __instance.GetComponent<Missile>();
            if (!Owned(m) || !States.TryGetValue(m, out var f) || f.Failed || m.timeSinceSpawn < 1.1f) return;
            var arch = f.Spec.Archetype;
            if (arch == FlightArchetype.CoreHarrowMirv)
            {
                // Guide BRM-16 Harrow on a range-scaled ballistic arc (10-38 km apogee) so both 22-45 km tactical
                // and 80-150 km strategic launches accelerate cleanly to Mach 4-6+ and pitch onto the target before RV split!
                var mKnown = BallisticKnownPos(__instance);
                Vector3 mDelta = mKnown - m.GlobalPosition();
                Vector3 mFlat = new Vector3(mDelta.x, 0f, mDelta.z);
                if (!Finite(mDelta) || !Finite(m.rb.linearVelocity)) return;
                f.Progress = Math.Max(f.Progress, ArmoryFlightProfiles.Clamp01(Vector3.Dot(m.GlobalPosition() - f.Launch, f.Direction) / f.Range));
                float mDist = mFlat.magnitude;
                Vector3 mFwd = mDist > 1f ? mFlat / mDist : f.Direction;
                float apogee = Mathf.Clamp(f.Range * 0.42f, 9500f, 38000f);
                if (f.Progress < 0.44f && mDist > 9000f)
                {
                    float ahead = Mathf.Min(mDist, Mathf.Clamp(m.speed * 5f, 3000f, 10000f));
                    float climbFrac = ArmoryFlightProfiles.Smooth(f.Progress / 0.44f);
                    float wantY = mKnown.y + Mathf.Lerp(Mathf.Max(0f, f.Launch.y - mKnown.y), apogee, climbFrac);
                    GlobalPosition wp = m.GlobalPosition() + mFwd * ahead;
                    wp.y = wantY;
                    m.SetAimpoint(wp, TargetVelocity(m));
                    f.Phase = "mirv-boost";
                }
                else
                {
                    // Align plunging MIRV bus straight at target so all 16 unpowered RVs eject down the dive corridor
                    m.SetAimpoint(mKnown, TargetVelocity(m));
                    f.Phase = "mirv-align";
                }
                return;
            }
            if (!IsCustomBallistic(arch)) return;
            try
            {
                // Live moving-warship datalink tracking for YJ-21 ASBM and YJ-17 Waverider!
                if (arch == FlightArchetype.EastYj21Asbm || arch == FlightArchetype.EastYj17Waverider)
                {
                    var tgt = SeekerTarget(__instance) ?? f.LockedTarget;
                    if (tgt != null && !tgt.disabled && m.NetworkHQ != null && m.NetworkHQ.TryGetKnownPosition(tgt, out GlobalPosition tracked))
                    {
                        BallisticKnownPos(__instance) = tracked;
                    }
                    else if ((tgt == null || tgt.disabled) && Time.time >= f.NextScan)
                    {
                        f.NextScan = Time.time + 0.6f;
                        var ship = FindBestHostileShip(m, BallisticKnownPos(__instance), 6000f);
                        if (ship != null)
                        {
                            SeekerTarget(__instance) = ship;
                            f.LockedTarget = ship;
                            BallisticKnownPos(__instance) = ship.GlobalPosition();
                            m.SetTarget(ship);
                        }
                    }
                }

                var known = BallisticKnownPos(__instance);
                Vector3 delta = known - m.GlobalPosition();
                Vector3 flat = new Vector3(delta.x, 0f, delta.z);
                if (!Finite(delta) || !Finite(m.rb.velocity)) return;
                f.Progress = Math.Max(f.Progress, ArmoryFlightProfiles.Clamp01(Vector3.Dot(m.GlobalPosition() - f.Launch, f.Direction) / f.Range));
                float distance = flat.magnitude;
                bool isSkewer = arch == FlightArchetype.SkewerBoostGlide;
                bool isWaverider = arch == FlightArchetype.EastYj17Waverider;
                bool isJl1 = arch == FlightArchetype.EastJl1NuclearAlbm;
                float termDist = isSkewer ? 35000f : 38000f;
                float impactDist = isSkewer ? 8000f : 6500f;
                if (distance < termDist || f.Progress >= 0.65f) f.Terminal = true;
                if (distance < impactDist || f.Progress >= 0.90f) f.Impact = true;
                f.Phase = f.Terminal ? "hyper-weave" : (m.EngineOn() ? "boost" : "hyper-glide");
                Vector3 forward = distance > 1f ? flat / distance : f.Direction;
                Vector3 right = Vector3.Cross(Vector3.up, forward);
                float ahead = Mathf.Min(distance, Mathf.Clamp(m.speed * 6f, 3500f, 12000f));
                float p = Mathf.Min(1f, f.Progress + ahead / f.Range);
                float glideCeil = isSkewer ? ArmoryFlightProfiles.SkewerGlideHeight(f.Range)
                                           : (isJl1 || arch == FlightArchetype.EastYj20Biconical || arch == FlightArchetype.EastYj21Asbm)
                                             ? Math.Max(14000f, Math.Min(38000f, f.Range * 0.30f))
                                             : ArmoryFlightProfiles.ArrwGlideHeight(f.Range);
                float h = isSkewer
                    ? ArmoryFlightProfiles.SkewerHeight(p, Mathf.Max(0f, f.Launch.y - known.y), glideCeil)
                    : ArmoryFlightProfiles.ArrwHeight(p, Mathf.Max(0f, f.Launch.y - known.y), glideCeil);
                GlobalPosition point = m.GlobalPosition() + forward * ahead;
                point.y = known.y + h;
                if (m.EngineOn() && !f.Terminal && f.Progress < 0.22f)
                {
                    float arc = ArmoryFlightProfiles.Smooth((known.y + glideCeil - m.GlobalPosition().y) / 4000f);
                    point.y = Mathf.Max(point.y, m.GlobalPosition().y + ahead * (isSkewer ? 0.80f : 0.94f) * arc);
                    if (arc > 0.1f) f.Phase = "boost-arc";
                }
                if (f.Terminal) point = known;
                float weaveMult = isWaverider ? 1.32f : 1.0f;
                f.SideOffset = f.Terminal && !f.Impact
                    ? (isSkewer ? ArmoryFlightProfiles.SkewerWeave(m.timeSinceSpawn, distance, f.Seed)
                                : ArmoryFlightProfiles.ArrwWeave(m.timeSinceSpawn, distance, f.Seed) * weaveMult)
                    : 0f;
                point += right * f.SideOffset;
                if (f.Impact) { point = known; f.Phase = "impact"; }
                if (Finite(point - m.GlobalPosition())) m.SetAimpoint(point, TargetVelocity(m));

                // Prevent Mach 5-7 hypersonic penetrators (Skewer / ARRW / YJ-21 / YJ-20) from glancing/bouncing off dirt at CPA
                if (f.Impact && m.IsArmed() && !isJl1)
                {
                    float slant = delta.magnitude;
                    if (slant <= 18f && (slant <= 7f || Vector3.Dot(m.rb.linearVelocity, delta) <= 0f))
                    {
                        m.Detonate(Vector3.down, false, true);
                        return;
                    }
                }

                if (isSkewer) ReactiveCountermeasures(m, f, maxCharges: 16);
                else if (isJl1) ReactiveCountermeasures(m, f, maxCharges: 10);
                else if (isWaverider) ReactiveCountermeasures(m, f, maxCharges: 8);

                // JL-1 250 kt nuclear strategic airburst detonation directly over target
                if (isJl1 && m.IsArmed() && distance < 210f && m.GlobalPosition().y - known.y <= 320f)
                {
                    f.Phase = "jl1-250kt-airburst";
                    m.Detonate(Vector3.down, false, false);
                }
            }
            catch (Exception ex) { f.Failed = true; log?.LogError("[Armory Flight] Ballistic boost-glide step failed: " + ex); }
        }

        // Prevent BRM-16 Harrow MIRV buses from prematurely dispensing unpowered RVs 3 s after launch
        // on 20-35 km medium-range shots before the booster has climbed, accelerated, and aligned down the dive corridor.
        static bool DispenserCheckPrefix(SubmunitionDispenser __instance)
        {
            if (DispenserMissile == null || DispenserDist == null) return true;
            var m = DispenserMissile(__instance);
            if (!Owned(m) || !States.TryGetValue(m, out var f) || f.Spec.Archetype != FlightArchetype.CoreHarrowMirv)
                return true;
            if (m.timeSinceSpawn < 8f || f.Progress < 0.44f) return false;
            if (m.EngineOn() && m.speed < 620f) return false;
            if (m.targetID.TryGetUnit(out var tgt) && tgt != null)
            {
                Vector3 d = tgt.GlobalPosition() - m.GlobalPosition();
                float dist = d.magnitude;
                float effDispense = Mathf.Min(DispenserDist(__instance), Mathf.Max(10500f, f.Range * 0.56f));
                if (dist > effDispense) return false;
                if (d.sqrMagnitude > 1f && Vector3.Angle(m.transform.forward, d) > 45f && dist > 8500f) return false;
            }
            f.Phase = "mirv-dispense";
            return true;
        }

        static void ReactiveCountermeasures(Missile m, FlightState f, int maxCharges)
        {
            if (f.Bursts == 0 && f.Charges > maxCharges) f.Charges = maxCharges;
            if (!EnableSkewerEcm || (f.Charges <= 0 && Time.time >= f.JamUntil) || m.timeSinceSpawn < 3f || Time.time < f.NextScan) return;
            f.NextScan = Time.time + 0.5f;
            bool fired = false;
            int count = Math.Min(UnitRegistry.allUnits.Count, 4096), affected = 0;
            for (int i = 0; i < count && affected < 8; i++)
            {
                var incoming = UnitRegistry.allUnits[i] as Missile;
                if (!incoming || incoming.disabled || incoming == m || incoming.targetID != m.persistentID || incoming.NetworkHQ == m.NetworkHQ) continue;
                if (!FastMath.InRange(incoming.GlobalPosition(), m.GlobalPosition(), 14000f)) continue;
                string seeker = incoming.GetSeekerType();
                if (seeker != "ARH" && seeker != "SARH") continue;
                if (Time.time >= f.JamUntil && !fired) { f.Charges--; f.Bursts++; f.JamUntil = Time.time + 1.5f; fired = true; }
                incoming.Jam(new Unit.JamEventArgs { jammingUnit = m, jamAmount = 0.45f });
                affected++; f.JamEvents++;
            }
        }

        static void MaldWideAreaJamming(Missile m, FlightState f, float radius = 14000f, float jamStrength = 0.65f)
        {
            if (m.timeSinceSpawn < 2.5f || Time.time < f.NextScan) return;
            f.NextScan = Time.time + 0.6f;
            int count = Math.Min(UnitRegistry.allUnits.Count, 4096), affected = 0;
            for (int i = 0; i < count && affected < 8; i++)
            {
                var u = UnitRegistry.allUnits[i];
                if (!u || u.disabled || u == m) continue;
                if (m.NetworkHQ != null && u.NetworkHQ == m.NetworkHQ) continue;
                if (u.NetworkHQ == null) continue;
                if (!FastMath.InRange(u.GlobalPosition(), m.GlobalPosition(), radius)) continue;
                if (u is Missile ms)
                {
                    string st = ms.GetSeekerType();
                    if (st != "ARH" && st != "SARH") continue;
                }
                u.Jam(new Unit.JamEventArgs { jammingUnit = m, jamAmount = jamStrength });
                affected++;
                f.JamEvents++;
            }
            if (affected > 0) f.Bursts++;
        }

        static Radar FindActiveHostileRadar(Missile m, GlobalPosition center, float maxRadius)
        {
            if (!m) return null;
            Radar best = null;
            float bestSq = maxRadius * maxRadius;
            int count = Math.Min(UnitRegistry.allUnits.Count, 4096);
            for (int i = 0; i < count; i++)
            {
                var u = UnitRegistry.allUnits[i];
                if (!u || u.disabled || u == m || u is Missile) continue;
                if (m.NetworkHQ != null && u.NetworkHQ == m.NetworkHQ) continue;
                if (u.NetworkHQ == null) continue;
                float sq = (u.GlobalPosition() - center).sqrMagnitude;
                if (sq >= bestSq) continue;
                var r = u.radar as Radar;
                if (r != null && r.activated && r.gameObject.activeInHierarchy)
                {
                    bestSq = sq;
                    best = r;
                }
            }
            return best;
        }

        static Unit FindBestHostileShip(Missile m, GlobalPosition center, float maxRadius)
        {
            if (!m) return null;
            Unit best = null;
            float bestScore = -1f;
            float maxSq = maxRadius * maxRadius;
            int count = Math.Min(UnitRegistry.allUnits.Count, 4096);
            for (int i = 0; i < count; i++)
            {
                var u = UnitRegistry.allUnits[i];
                if (!u || u.disabled || u == m || !(u is Ship)) continue;
                if (m.NetworkHQ != null && u.NetworkHQ == m.NetworkHQ) continue;
                if (u.NetworkHQ == null) continue;
                float sq = (u.GlobalPosition() - center).sqrMagnitude;
                if (sq > maxSq) continue;
                // Prioritize higher-tonnage warships (carriers/cruisers/destroyers) near the search center
                float score = (u.definition != null ? u.definition.mass : 1000f) / (1f + sq * 1e-6f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = u;
                }
            }
            return best;
        }

        // =========================================================================
        // Helpers shared with ArmoryMitl (mid-flight retargeting & terrain sampling)
        // =========================================================================
        internal static bool ApplyRetarget(Missile m, OpticalSeeker seeker, Unit newTarget, string source)
        {
            if (!m || !seeker || !newTarget || newTarget.disabled) return false;
            SeekerTarget(seeker) = newTarget;
            OptTargetTransform(seeker) = newTarget.maxRadius > 20f ? newTarget.GetRandomPart() : newTarget.transform;
            var pos = newTarget.GlobalPosition();
            var vel = newTarget.rb ? newTarget.rb.velocity : Vector3.zero;
            OptKnownPos(seeker) = pos;
            OptKnownVel(seeker) = vel;
            OptHasVisual(seeker) = true;
            m.SetTarget(newTarget);
            m.SetAimpoint(pos, vel);
            if (States.TryGetValue(m, out var f))
            {
                f.LockedTarget = newTarget;
                f.TargetLostNotified = false;
                f.Phase = "retargeted-" + source;
            }
            log?.LogInfo($"[Armory LMUR] Retargeted ({source}) -> {newTarget.unitName} ({newTarget.persistentID})");
            return true;
        }

        internal static void ApplyWaypoint(Missile m, OpticalSeeker seeker, GlobalPosition waypoint)
        {
            if (!m || !seeker) return;
            SeekerTarget(seeker) = null;
            OptTargetTransform(seeker) = null;
            OptKnownPos(seeker) = waypoint;
            OptKnownVel(seeker) = Vector3.zero;
            OptHasVisual(seeker) = false;
            m.SetTarget(null);
            m.SetAimpoint(waypoint, Vector3.zero);
        }

        internal static Unit FindNearestHostile(Missile m, GlobalPosition center, float maxRadius)
        {
            if (!m) return null;
            Unit best = null;
            float bestSq = maxRadius * maxRadius;
            int count = Math.Min(UnitRegistry.allUnits.Count, 4096);
            for (int i = 0; i < count; i++)
            {
                var u = UnitRegistry.allUnits[i];
                if (!u || u.disabled || u == m || u is Missile) continue;
                if (m.NetworkHQ != null && u.NetworkHQ == m.NetworkHQ) continue;
                if (u.NetworkHQ == null) continue;
                Vector3 d = u.GlobalPosition() - center;
                float sq = d.sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = u;
                }
            }
            return best;
        }

        internal static float SampleGroundHeight(GlobalPosition gp, float fallbackY)
        {
            Vector3 local = gp.ToLocalPosition();
            if (Physics.Raycast(new Vector3(local.x, local.y + 1800f, local.z), Vector3.down, out RaycastHit hit, 4500f, ~0, QueryTriggerInteraction.Ignore))
                return hit.point.ToGlobalPosition().y;
            return Math.Max(0f, fallbackY);
        }

        internal static float SampleRidgeHeight(GlobalPosition pos, Vector3 fwd, float lookAhead, float fallbackY)
        {
            float maxH = Math.Max(0f, fallbackY);
            if (lookAhead < 50f) return maxH;
            float[] fracs = { 0.22f, 0.50f, 0.80f, 1.00f };
            for (int i = 0; i < fracs.Length; i++)
            {
                float h = SampleGroundHeight(pos + fwd * (lookAhead * fracs[i]), 0f);
                if (h > maxH) maxH = h;
            }
            return maxH;
        }

        internal static Unit GetTarget(Missile m) => m && MissileTarget != null ? MissileTarget(m) : null;

        // Read-only diagnostic snapshot for QA tests
        public static string Snapshot(Missile m)
        {
            if (!m) return "{\"phase\":\"none\"}";
            if (States.TryGetValue(m, out var f))
            {
                var ir = m.GetComponent<IRSeeker>();
                float daz = ir != null ? IrDazzleAmount(ir) : 0f;
                bool onFlare = ir != null && IrTargetField(ir) != null && IrTargetField(ir).flare;
                return "{" + string.Format(CultureInfo.InvariantCulture,
                    "\"archetype\":\"{0}\",\"phase\":\"{1}\",\"progress\":{2:R},\"loft\":{3:R},\"sideOffset\":{4:R},\"sprint\":{5},\"jamEvents\":{6},\"flaresRej\":{7},\"flareBlanks\":{8},\"dazzle\":{9:F2},\"onFlare\":{10},\"failed\":{11}",
                    f.Spec.Archetype, f.Phase, f.Progress, f.LastLoft, f.SideOffset,
                    f.SprintActive ? "true" : "false", f.JamEvents,
                    f.FlaresRejected, f.FlareBlankCount, daz, onFlare ? "true" : "false",
                    f.Failed ? "true" : "false") + "}";
            }
            var arh = m.GetComponent<ARHSeeker>();
            if (arh && ArhStates.TryGetValue(arh, out var af) && af.HasSpec)
            {
                string phase = af.DualIrActive ? "eccm-dual-ir" : (af.HojActive ? "eccm-hoj" : (af.HandedOff ? "handoff" : (af.Offset > 0f ? "loft" : "direct")));
                return "{" + string.Format(CultureInfo.InvariantCulture,
                    "\"archetype\":\"{0}\",\"phase\":\"{1}\",\"progress\":{2:R},\"loft\":{3:R},\"dualPulse\":{4},\"hoj\":{5},\"hojTicks\":{6},\"dualIr\":{7},\"dualIrTicks\":{8},\"chaffRej\":{9},\"podJamsRej\":{10},\"jamAccum\":{11:F2},\"isJammed\":{12}",
                    af.Spec.Archetype, phase, af.Progress, af.Offset, af.DualPulseTriggered ? "true" : "false",
                    af.HojActive ? "true" : "false", af.HojTicks,
                    af.DualIrActive ? "true" : "false", af.DualIrTicks,
                    af.ChaffRejected, af.PodJamsRejected,
                    ArhJamAccum(arh), ArhIsJammed(arh) ? "true" : "false") + "}";
            }
            return "{\"phase\":\"native\"}";
        }
    }
}
