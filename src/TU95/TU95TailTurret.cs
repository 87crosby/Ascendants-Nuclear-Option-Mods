// TU95TailTurret (D74, 0.1.3): makes the Tu-95's own 3D tail turret (UKU-9A-502 spherical cupola + twin GSh-23 barrels) be the plane's
// working tail turret while keeping native `turret_20mm_rotary` on hardpoint set 3 for 100 % Armory 1.9.0 / 1.10.0 compatibility.
//
// How it works (TU95 only; Local, Remote AND Preview modes; switch [Features] TailTurretVisual default ON):
//   1) On Hardpoint.SpawnMount of a turret mount on an owned Tu-95 (and via lazy scan if SpawnMount ran before controller attach):
//        * Disables all MeshRenderer / SkinnedMeshRenderer on the spawned vanilla turret prefab (keeps ParticleSystemRenderer for muzzle flash/smoke)
//          and clears ColorableMount renderer arrays so livery updates never touch hidden vanilla meshes.
//        * Aligns the spawned turret pivot to TU95_Turret_Yaw (facing straight aft), moves the gun elevation transform to TU95_Turret_Pitch
//          (replacing the belly turret's -0.342 m drop), retunes traverseRange = 70 deg, minElevation = -45 deg, maxElevation = +50 deg,
//          re-orients the single firing cone straight aft (72 deg half-angle, removing the belly turret's 90 deg upward exclusion cone), and
//          sets Gun.spinRate = 0 (leaving spinTransform intact so native recoil/spin checks never NRE).
//        * Aligns Gun.muzzles[0] (and its child muzzleFlash/muzzleSmoke particles) to the exact 3D left/right GSh-23 barrel tips.
//   2) On Gun.SpawnBullet (Prefix): alternates Gun.muzzles[0].localPosition between TU95_Turret_Muzzle_L and TU95_Turret_Muzzle_R so tracers
//      and muzzle flashes fire alternately from both 3D GSh-23 barrels at exact vanilla ROF and ammo.
//   3) Every FixedStep and FrameStep (LateUpdate): copies the live Turret yaw and elevationTransform pitch rotations onto TU95_Turret_Yaw and
//      TU95_Turret_Pitch relative to their authored aft-facing rest poses.
//   4) On Hardpoint.RemoveMount (or feature disable/restore): unbinds cleanly and centers the 3D turret straight aft.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    public sealed class TU95TailTurret : TU95Feature
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        const string YawMarkerName = "TU95_Turret_Yaw";
        const string PitchMarkerName = "TU95_Turret_Pitch";
        const string MuzzleLMarkerName = "TU95_Turret_Muzzle_L";
        const string MuzzleRMarkerName = "TU95_Turret_Muzzle_R";

        const float TraverseRangeDeg = 70f;
        const float MinElevationDeg = -45f;
        const float MaxElevationDeg = 50f;
        const float FiringConeAngleDeg = 72f;

        static readonly AccessTools.FieldRef<Turret, float> TraverseRangeField = TU95Reflect.Field<Turret, float>("traverseRange");
        static readonly AccessTools.FieldRef<Turret, float> MinElevationField = TU95Reflect.Field<Turret, float>("minElevation");
        static readonly AccessTools.FieldRef<Turret, float> MaxElevationField = TU95Reflect.Field<Turret, float>("maxElevation");
        static readonly AccessTools.FieldRef<Turret, Transform> ElevationTransformField = TU95Reflect.Field<Turret, Transform>("elevationTransform");
        static readonly AccessTools.FieldRef<Turret, FiringCone[]> FiringConesField = TU95Reflect.Field<Turret, FiringCone[]>("firingCones");
        static readonly AccessTools.FieldRef<Turret, float> TraverseAngleField = TU95Reflect.Field<Turret, float>("traverseAngle");
        static readonly AccessTools.FieldRef<Turret, float> ElevationAngleField = TU95Reflect.Field<Turret, float>("elevationAngle");

        static readonly AccessTools.FieldRef<FiringCone, Transform> ConeTransformField = TU95Reflect.Field<FiringCone, Transform>("transform");
        static readonly AccessTools.FieldRef<FiringCone, float> ConeAngleField = TU95Reflect.Field<FiringCone, float>("coneAngle");
        static readonly AccessTools.FieldRef<FiringCone, bool> ConeExclusionField = TU95Reflect.Field<FiringCone, bool>("exclusion");

        static readonly AccessTools.FieldRef<Gun, Transform[]> GunMuzzlesField = TU95Reflect.Field<Gun, Transform[]>("muzzles");
        static readonly AccessTools.FieldRef<Gun, float> GunSpinRateField = TU95Reflect.Field<Gun, float>("spinRate");

        static readonly AccessTools.FieldRef<ColorableMount, Renderer[]> ColorableRenderersField = TU95Reflect.Field<ColorableMount, Renderer[]>("colorableRenderers");
        static readonly AccessTools.FieldRef<ColorableMount, Renderer[]> SkinnableRenderersField = TU95Reflect.Field<ColorableMount, Renderer[]>("skinnableRenderers");

        static readonly Dictionary<Gun, TU95TailTurret> boundGuns = new Dictionary<Gun, TU95TailTurret>();

        // ---- QA telemetry (reflection) -----------------------------------------------------------------------------------
        public bool Bound => boundTurret != null && yawFrame != null && pitchFrame != null;
        public int HiddenRendererCount { get; private set; }
        public long ShotsAlternated { get; private set; }
        public float LastYawDeg { get; private set; }
        public float LastPitchDeg { get; private set; }

        Transform yawFrame, pitchFrame;
        Transform turretHostPart;
        Quaternion yawRestLocal = Quaternion.identity;
        Quaternion pitchRestLocal = Quaternion.identity;
        Vector3 pitchOffsetInYaw = new Vector3(0f, 0f, 0.16f);
        Vector3 muzzleLocalL = new Vector3(0.12f, 0f, 0.82f);
        Vector3 muzzleLocalR = new Vector3(-0.12f, 0f, 0.82f);
        bool framesSearched;

        GameObject boundRoot;
        Turret boundTurret;
        Transform boundElevation;
        Gun boundGun;
        Transform boundMuzzle;
        bool barrelToggle;
        float nextScanTime;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = TU95Plugin.BindSwitch("Features", "TailTurretVisual", true,
                "Tu-95 only (D74): hides the vanilla rotary turret mesh on hardpoint 3 and drives the Tu-95's own 3D tail cupola and twin GSh-23 " +
                "barrels from the live turret, with alternating left/right barrel muzzles and full aft-hemisphere firing cones. Active in flight and hangar preview.");
        }

        public TU95TailTurret(TU95AircraftController owner) : base(owner, "TailTurret") { EnsureInitialized(); }

        // Active in Local, Remote (networked turret pose), AND Preview (hangar/encyclopedia: vanilla rotary mesh stays hidden).
        public override bool Enabled => owner.Mode != TU95SimMode.None && TU95Plugin.On(Switch);

        internal static int HideVanillaMeshes(GameObject mountRoot)
        {
            if (mountRoot == null) return 0;
            int hidden = 0;
            var mrs = mountRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                if (mrs[i] != null) { mrs[i].enabled = false; hidden++; }
            }
            var smrs = mountRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < smrs.Length; i++)
            {
                if (smrs[i] != null) { smrs[i].enabled = false; hidden++; }
            }
            var cm = mountRoot.GetComponent<ColorableMount>();
            if (cm != null)
            {
                if (ColorableRenderersField != null) ColorableRenderersField(cm) = Array.Empty<Renderer>();
                if (SkinnableRenderersField != null) SkinnableRenderersField(cm) = Array.Empty<Renderer>();
            }
            return hidden;
        }

        void EnsureFrames()
        {
            if (framesSearched) return;
            framesSearched = true;
            var a = Aircraft;
            if (a == null) return;

            // Locate TU95_Turret_Yaw across owned parts (works in simple and complex physics without any part-name literal).
            if (a.partLookup != null)
            {
                foreach (var p in a.partLookup)
                {
                    if (p == null) continue;
                    var t = FindChildByName(p.transform, YawMarkerName);
                    if (t != null) { yawFrame = t; turretHostPart = p.transform; break; }
                }
            }
            if (yawFrame == null) yawFrame = FindChildByName(a.transform, YawMarkerName);
            if (yawFrame == null)
            {
                TU95Log.WarnOnce("tailturret:noframes", "tail turret (D74): " + YawMarkerName + " not found in prefab; 3D turret articulation inactive.");
                return;
            }
            if (turretHostPart == null) turretHostPart = yawFrame.parent;

            yawRestLocal = yawFrame.localRotation;
            pitchFrame = FindChildByName(yawFrame, PitchMarkerName);
            if (pitchFrame != null)
            {
                pitchRestLocal = pitchFrame.localRotation;
                pitchOffsetInYaw = yawFrame.InverseTransformPoint(pitchFrame.position);
                var mzL = FindChildByName(pitchFrame, MuzzleLMarkerName);
                var mzR = FindChildByName(pitchFrame, MuzzleRMarkerName);
                if (mzL != null) muzzleLocalL = pitchFrame.InverseTransformPoint(mzL.position);
                if (mzR != null) muzzleLocalR = pitchFrame.InverseTransformPoint(mzR.position);
            }
        }

        static Transform FindChildByName(Transform root, string targetName)
        {
            if (root == null) return null;
            int n = root.childCount;
            for (int i = 0; i < n; i++)
            {
                var c = root.GetChild(i);
                if (c == null) continue;
                if (string.Equals(c.name, targetName, StringComparison.Ordinal)) return c;
                var sub = FindChildByName(c, targetName);
                if (sub != null) return sub;
            }
            return null;
        }

        internal void BindSpawned(GameObject mountRoot)
        {
            if (Failed || !TU95Plugin.On(Switch) || mountRoot == null) return;
            try
            {
                Unbind(resetPose: false);
                EnsureFrames();
                HiddenRendererCount = HideVanillaMeshes(mountRoot);

                var turret = mountRoot.GetComponentInChildren<Turret>(true);
                if (turret == null) return;
                var gun = mountRoot.GetComponentInChildren<Gun>(true);

                boundRoot = mountRoot;
                boundTurret = turret;
                boundGun = gun;

                // Align the spawned turret root to TU95_Turret_Yaw rest pose (facing straight aft along TailTurret).
                if (yawFrame != null && yawFrame.parent != null)
                {
                    Quaternion restWorldRot = yawFrame.parent.rotation * yawRestLocal;
                    mountRoot.transform.SetPositionAndRotation(yawFrame.position, restWorldRot);
                    turret.transform.localPosition = Vector3.zero;
                    turret.transform.localRotation = Quaternion.identity;
                }

                // Resolve elevation transform (Turret.Awake sets it to gun.transform when serialized null).
                Transform elev = ElevationTransformField != null ? ElevationTransformField(turret) : null;
                if (elev == null && gun != null)
                {
                    elev = gun.transform;
                    if (ElevationTransformField != null) ElevationTransformField(turret) = elev;
                }
                boundElevation = elev;

                if (elev != null)
                {
                    elev.localPosition = pitchOffsetInYaw;
                    elev.localRotation = Quaternion.identity;
                }
                if (TraverseAngleField != null) TraverseAngleField(turret) = 0f;
                if (ElevationAngleField != null) ElevationAngleField(turret) = 0f;

                // Retune from belly-turret limits (-60..+10 deg, 90 deg upward exclusion) to full aft tail-turret hemisphere (-45..+50 deg, +-70 deg).
                if (TraverseRangeField != null) TraverseRangeField(turret) = TraverseRangeDeg;
                if (MinElevationField != null) MinElevationField(turret) = MinElevationDeg;
                if (MaxElevationField != null) MaxElevationField(turret) = MaxElevationDeg;

                if (FiringConesField != null)
                {
                    var cones = FiringConesField(turret);
                    FiringCone mainCone = null;
                    if (cones != null)
                    {
                        for (int i = 0; i < cones.Length; i++)
                        {
                            if (cones[i] == null) continue;
                            bool excl = ConeExclusionField != null && ConeExclusionField(cones[i]);
                            if (!excl) { mainCone = cones[i]; break; }
                        }
                        if (mainCone == null && cones.Length > 0) mainCone = cones[0];
                    }
                    if (mainCone != null)
                    {
                        var ct = ConeTransformField != null ? ConeTransformField(mainCone) : null;
                        if (ct != null)
                        {
                            ct.localPosition = Vector3.zero;
                            ct.localRotation = Quaternion.identity;
                        }
                        if (ConeAngleField != null) ConeAngleField(mainCone) = FiringConeAngleDeg;
                        if (ConeExclusionField != null) ConeExclusionField(mainCone) = false;
                        FiringConesField(turret) = new[] { mainCone };
                    }
                }

                // Align gun muzzles and stop rotary spin (keep spinTransform non-null for native safety).
                if (gun != null)
                {
                    if (GunSpinRateField != null) GunSpinRateField(gun) = 0f;
                    var muzzles = GunMuzzlesField != null ? GunMuzzlesField(gun) : null;
                    if (muzzles != null && muzzles.Length > 0 && muzzles[0] != null)
                    {
                        boundMuzzle = muzzles[0];
                        boundMuzzle.localPosition = muzzleLocalL;
                        boundMuzzle.localRotation = Quaternion.identity;
                    }
                    boundGuns[gun] = this;
                }

                SyncPose();
                TU95Log.Info("tail turret (D74) bound on " + owner.DisplayName + ": hid " + HiddenRendererCount +
                    " vanilla renderers, limits yaw +-" + TraverseRangeDeg + " deg / elev " + MinElevationDeg + "..+" + MaxElevationDeg + " deg.");
            }
            catch (Exception e) { Fail(e); }
        }

        internal void Unbind(bool resetPose)
        {
            if (boundGun != null) boundGuns.Remove(boundGun);
            boundRoot = null;
            boundTurret = null;
            boundElevation = null;
            boundGun = null;
            boundMuzzle = null;
            if (resetPose)
            {
                if (yawFrame != null) yawFrame.localRotation = yawRestLocal;
                if (pitchFrame != null) pitchFrame.localRotation = pitchRestLocal;
                LastYawDeg = 0f;
                LastPitchDeg = 0f;
            }
        }

        internal static void OnGunSpawnBullet(Gun gun)
        {
            if (gun == null) return;
            if (!boundGuns.TryGetValue(gun, out var feature) || feature == null || feature.Failed) return;
            var mz = feature.boundMuzzle;
            if (mz == null) return;
            feature.barrelToggle = !feature.barrelToggle;
            mz.localPosition = feature.barrelToggle ? feature.muzzleLocalL : feature.muzzleLocalR;
            feature.ShotsAlternated++;
        }

        void TryLazyBind()
        {
            if (boundTurret != null || Time.unscaledTime < nextScanTime) return;
            nextScanTime = Time.unscaledTime + 0.5f;
            EnsureFrames();
            if (turretHostPart == null) return;
            var turret = turretHostPart.GetComponentInChildren<Turret>(true);
            if (turret != null && turret.transform.parent != null)
            {
                BindSpawned(turret.transform.parent.gameObject);
            }
        }

        void SyncPose()
        {
            if (boundTurret == null) return;
            if (boundRoot == null || boundElevation == null)
            {
                Unbind(resetPose: true);
                return;
            }
            if (yawFrame != null)
            {
                Quaternion yawDelta = boundTurret.transform.localRotation;
                yawFrame.localRotation = yawRestLocal * yawDelta;
                LastYawDeg = Mathf.DeltaAngle(0f, yawDelta.eulerAngles.y);
            }
            if (pitchFrame != null)
            {
                Quaternion pitchDelta = boundElevation.localRotation;
                pitchFrame.localRotation = pitchRestLocal * pitchDelta;
                LastPitchDeg = -Mathf.DeltaAngle(0f, pitchDelta.eulerAngles.x);
            }
        }

        protected internal override void OnModeChanged(TU95SimMode previous, TU95SimMode current)
        {
            if (current != TU95SimMode.None && TU95Plugin.On(Switch))
            {
                nextScanTime = 0f;
                TryLazyBind();
            }
        }

        protected override void FixedStep(float dt)
        {
            if (boundTurret == null) TryLazyBind();
            SyncPose();
        }

        protected override void FrameStep(float dt)
        {
            if (boundTurret == null) TryLazyBind();
            SyncPose();
        }

        protected override void RestoreNative() => Unbind(resetPose: true);

        protected override void ReleaseOnTeardown()
        {
            if (boundGun != null) boundGuns.Remove(boundGun);
            boundRoot = null;
            boundTurret = null;
            boundElevation = null;
            boundGun = null;
            boundMuzzle = null;
        }
    }

    /// <summary>Hardpoint.SpawnMount Postfix: hides vanilla rotary turret meshes immediately (hangar preview &amp; live) and binds 3D tail turret.</summary>
    [HarmonyPatch(typeof(Hardpoint), nameof(Hardpoint.SpawnMount))]
    static class TU95Patch_TailTurretSpawnMount
    {
        static bool Prepare()
        {
            TU95TailTurret.EnsureInitialized();
            return true;
        }

        static void Postfix(Aircraft aircraft, NuclearOption.SavedMission.Loadout.Mount mount, GameObject __result)
        {
            WeaponMount weaponMount = mount.WeaponMount;
            if (__result == null || weaponMount == null || !weaponMount.turret) return;
            if (!TU95Plugin.IsOwned(aircraft) || !TU95Plugin.On(TU95TailTurret.Switch)) return;
            try
            {
                var ctrl = TU95AircraftController.Get(aircraft);
                if (ctrl != null && ctrl.TailTurret != null) ctrl.TailTurret.BindSpawned(__result);
                else TU95TailTurret.HideVanillaMeshes(__result);
            }
            catch (Exception e) { TU95Log.WarnOnce("tailturret:spawn", "tail turret SpawnMount hook failed: " + e.Message); }
        }
    }

    /// <summary>Hardpoint.RemoveMount Prefix: unbinds and recenters the 3D tail turret when the turret mount is removed.</summary>
    [HarmonyPatch(typeof(Hardpoint), nameof(Hardpoint.RemoveMount))]
    static class TU95Patch_TailTurretRemoveMount
    {
        static bool Prepare()
        {
            TU95TailTurret.EnsureInitialized();
            return true;
        }

        static void Prefix(Hardpoint __instance)
        {
            if (__instance == null || __instance.part == null) return;
            var wm = __instance.GetMount().WeaponMount;
            if (wm == null || !wm.turret) return;
            if (!(__instance.part.parentUnit is Aircraft a) || !TU95Plugin.IsOwned(a)) return;
            try { TU95AircraftController.Get(a)?.TailTurret?.Unbind(resetPose: true); }
            catch (Exception e) { TU95Log.WarnOnce("tailturret:remove", "tail turret RemoveMount hook failed: " + e.Message); }
        }
    }

    /// <summary>Gun.SpawnBullet Prefix: alternates muzzle and flash between the left and right 3D GSh-23 barrels on bound Tu-95 tail turrets.</summary>
    [HarmonyPatch(typeof(Gun), "SpawnBullet")]
    static class TU95Patch_TailTurretSpawnBullet
    {
        static bool Prepare()
        {
            TU95TailTurret.EnsureInitialized();
            return true;
        }

        static void Prefix(Gun __instance)
        {
            TU95TailTurret.OnGunSpawnBullet(__instance);
        }
    }
}
