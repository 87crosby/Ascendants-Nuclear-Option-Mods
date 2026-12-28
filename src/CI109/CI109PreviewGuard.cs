// CI109PreviewGuard (L93): guarantees the CI-109 never falls through the ground in the player spawn menu
// (AircraftSelectionMenu.SpawnPreview).
//
// Why: AircraftSelectionMenu.SpawnPreview puts every part of the preview aircraft onto PhysicsLayers.IgnoreCollisions
// (layer 15, collides with nothing) and enables SetComplexPhysics (41 dynamic Rigidbodies with gravity), relying 100%
// on LandingGear.FixedUpdate's short raycasts. CI-109's authentic taildragger gear has short suspension travel (0.20 m
// mains, 0.15 m tail) and spawns with 7.9 cm initial tail compression (+6.94 cm castPoint headroom, 5.15 m aft of the
// airbase linecast). On any slight slope (>=0.6 deg), unpaved / custom-map airfield floor (terrainMaterial groundDepth
// sink), moving / heaving carrier deck, heavy loadout / 100% fuel, or frame hitch / origin shift, a gear castPoint can
// slip below the surface (Physics.Linecast returns false) or exceed maxCompression (BreakWheel), dropping the entire
// preview aircraft straight through the floor.
//
// Scope: STRICTLY active only for owned CI-109 instances in CI109SimMode.Preview while CameraStateManager.cameraMode ==
// CameraMode.selection (and BepInEx switch [Features] PreviewGuard = true). Zero lines execute in Local/Remote flight,
// hangar spawn, runway/air spawn, takeoff, landing, AI, multiplayer, or EncyclopediaBrowser.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace CI109Runtime
{
    public sealed class CI109PreviewGuard : CI109Feature
    {
        public static ConfigEntry<bool> Switch;

        internal static readonly int SurfaceMask = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask;

        static readonly AccessTools.FieldRef<LandingGear, Aircraft> GearAircraft = CI109Reflect.Field<LandingGear, Aircraft>("aircraft");
        static readonly AccessTools.FieldRef<LandingGear, AeroPart> GearPart = CI109Reflect.Field<LandingGear, AeroPart>("attachedPart");
        static readonly AccessTools.FieldRef<LandingGear, Transform> GearCastPoint = CI109Reflect.Field<LandingGear, Transform>("castPoint");
        static readonly AccessTools.FieldRef<LandingGear, GameObject> GearBumpStop = CI109Reflect.Field<LandingGear, GameObject>("bumpStop");
        static readonly AccessTools.FieldRef<LandingGear, GameObject> GearUnsprung = CI109Reflect.Field<LandingGear, GameObject>("unsprung");
        static readonly AccessTools.FieldRef<LandingGear, float> GearTravel = CI109Reflect.Field<LandingGear, float>("suspensionTravel");
        static readonly AccessTools.FieldRef<LandingGear, float> GearWheelRadius = CI109Reflect.Field<LandingGear, float>("wheelRadius");
        static readonly AccessTools.FieldRef<LandingGear, float> GearSpring = CI109Reflect.Field<LandingGear, float>("springRate");
        static readonly AccessTools.FieldRef<LandingGear, float> GearDamper = CI109Reflect.Field<LandingGear, float>("dampingRate");
        static readonly AccessTools.FieldRef<LandingGear, float> GearMaxComp = CI109Reflect.Field<LandingGear, float>("maxCompression");
        static readonly AccessTools.FieldRef<LandingGear, float> GearComp = CI109Reflect.Field<LandingGear, float>("compressionDistance");
        static readonly AccessTools.FieldRef<LandingGear, float> GearGroundDepth = CI109Reflect.Field<LandingGear, float>("groundDepth");

        static readonly RaycastHit[] StaticRayBuf = new RaycastHit[16];
        readonly RaycastHit[] rayBuf = new RaycastHit[16];
        readonly List<LandingGear> gears = new List<LandingGear>(4);
        readonly List<UnitPart> parts = new List<UnitPart>(48);

        bool cached;
        bool hasSurface;
        GlobalPosition lastSurfaceGlobal;
        Vector3 lastSurfaceNormal = Vector3.up;
        Vector3 lastDeckVel;
        int safetyForceSteps;
        int rescueCount;
        bool loggedActive;

        public CI109PreviewGuard(CI109AircraftController owner) : base(owner, "PreviewGuard")
        {
            EnsureConfig();
        }

        internal static void EnsureConfig()
        {
            if (Switch != null) return;
            Switch = CI109Plugin.BindSwitch("Features", "PreviewGuard", true,
                "CI-109 spawn-menu preview only (L93): seats the AircraftSelectionMenu preview cleanly on any terrain, slope, unpaved strip or carrier deck, prevents wheel breaks and blocks fall-through. Zero effect in flight or hangar spawn.");
        }

        internal static bool IsSelectionPreview(Aircraft a)
        {
            if (a == null || a.networked) return false;
            if (!CI109Plugin.On(Switch)) return false;
            if (CameraStateManager.cameraMode != CameraMode.selection) return false;
            return CI109Plugin.IsOwned(a);
        }

        public override bool Enabled =>
            CI109Plugin.On(Switch) && owner.Mode == CI109SimMode.Preview && CameraStateManager.cameraMode == CameraMode.selection;

        protected internal override void OnModeChanged(CI109SimMode previous, CI109SimMode current)
        {
            if (current == CI109SimMode.Preview)
            {
                cached = false;
                hasSurface = false;
            }
        }

        static Transform ResolveCastPoint(LandingGear g)
        {
            if (g == null) return null;
            Transform cp = GearCastPoint != null ? GearCastPoint(g) : null;
            if (cp != null) return cp;
            GameObject bs = GearBumpStop != null ? GearBumpStop(g) : null;
            return bs != null ? bs.transform : g.transform;
        }

        static bool ProbeSurfaceDown(Vector3 start, float length, Transform ignoreRoot, RaycastHit[] buf, out RaycastHit best)
        {
            best = default;
            int n = Physics.RaycastNonAlloc(start, Vector3.down, buf, length, SurfaceMask, QueryTriggerInteraction.Ignore);
            bool found = false;
            float bestDist = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var c = buf[i].collider;
                if (c == null) continue;
                if (ignoreRoot != null && c.transform.root == ignoreRoot) continue;
                if (buf[i].distance < bestDist)
                {
                    bestDist = buf[i].distance;
                    best = buf[i];
                    found = true;
                }
            }
            return found;
        }

        static Vector3 SurfaceVelocity(RaycastHit hit)
        {
            var col = hit.collider;
            if (col == null) return Vector3.zero;
            var rb = col.attachedRigidbody;
            return rb != null ? rb.GetPointVelocity(hit.point) : Vector3.zero;
        }

        /// <summary>Called in Aircraft.SetComplexPhysics PREFIX while all 41 parts are still children of the root transform.
        /// Aligns the CI-109 preview to the 3-point local surface plane and gives every gear castPoint safe initial headroom.</summary>
        internal static void SeatBeforeComplexPhysics(Aircraft a)
        {
            if (!IsSelectionPreview(a)) return;
            var def = a.definition;
            if (def == null) return;

            Transform rootTf = a.transform;
            Vector3 rootPos = rootTf.position;
            bool hasCenter = ProbeSurfaceDown(rootPos + Vector3.up * CI109Config.PreviewGuard.ProbeAboveM,
                CI109Config.PreviewGuard.ProbeLengthM, rootTf.root, StaticRayBuf, out var centerHit);

            var allGears = a.GetComponentsInChildren<LandingGear>(true);
            int hitCount = 0;
            Vector3[] wheelHits = new Vector3[3];
            for (int i = 0; i < allGears.Length && hitCount < 3; i++)
            {
                var cp = ResolveCastPoint(allGears[i]);
                if (cp == null) continue;
                if (ProbeSurfaceDown(cp.position + Vector3.up * CI109Config.PreviewGuard.ProbeAboveM,
                    CI109Config.PreviewGuard.ProbeLengthM, rootTf.root, StaticRayBuf, out var wh))
                {
                    wheelHits[hitCount++] = wh.point;
                }
            }

            Vector3 rawNormal = hasCenter ? centerHit.normal : Vector3.up;
            if (hitCount == 3)
            {
                Vector3 cross = Vector3.Cross(wheelHits[1] - wheelHits[0], wheelHits[2] - wheelHits[0]);
                if (cross.sqrMagnitude > 1e-4f)
                {
                    if (cross.y < 0f) cross = -cross;
                    rawNormal = cross.normalized;
                }
            }

            CI109PreviewGuardLogic.ClampNormalTilt(rawNormal.x, rawNormal.y, rawNormal.z,
                CI109Config.PreviewGuard.MaxSlopeDeg, out float nx, out float ny, out float nz);
            Vector3 planeNormal = new Vector3(nx, ny, nz);

            // Project aircraft's horizontal forward direction onto the local ground plane, then apply restRotation.
            Vector3 horizFwd = Vector3.ProjectOnPlane(rootTf.forward, Vector3.up);
            if (horizFwd.sqrMagnitude < 1e-4f) horizFwd = Vector3.forward;
            Vector3 fwdOnPlane = Vector3.ProjectOnPlane(horizFwd, planeNormal);
            if (fwdOnPlane.sqrMagnitude < 1e-4f) fwdOnPlane = Vector3.forward;
            Quaternion targetRot = Quaternion.LookRotation(fwdOnPlane.normalized, planeNormal) * Quaternion.Euler(def.restRotation);
            rootTf.rotation = targetRot;

            // Measure each gear's castPoint clearance above the surface under that wheel after tilting,
            // and lift cleanly so every castPoint starts well above ground (~80% of suspensionTravel).
            float maxDeficit = CI109Config.PreviewGuard.MinSpawnLiftM;
            for (int i = 0; i < allGears.Length; i++)
            {
                var g = allGears[i];
                var cp = ResolveCastPoint(g);
                if (cp == null) continue;
                float travel = GearTravel != null ? GearTravel(g) : 0.15f;
                if (travel < 0.05f) travel = 0.15f;
                if (ProbeSurfaceDown(cp.position + Vector3.up * CI109Config.PreviewGuard.ProbeAboveM,
                    CI109Config.PreviewGuard.ProbeLengthM, rootTf.root, StaticRayBuf, out var wh))
                {
                    float curClear = cp.position.y - wh.point.y;
                    float wantClear = travel * CI109Config.PreviewGuard.TargetClearanceFrac;
                    float deficit = wantClear - curClear;
                    if (deficit > maxDeficit) maxDeficit = deficit;
                }
            }

            float lift = CI109PreviewGuardLogic.ComputeSpawnLiftM(maxDeficit,
                CI109Config.PreviewGuard.MinSpawnLiftM, CI109Config.PreviewGuard.MaxSpawnLiftM);
            rootTf.position = rootPos + Vector3.up * lift;
            Physics.SyncTransforms();

            if (hasCenter && a.rb != null && !a.rb.isKinematic)
            {
                Vector3 deckVel = SurfaceVelocity(centerHit);
                a.rb.velocity = deckVel;
                a.rb.angularVelocity = Vector3.zero;
            }

            CI109Log.Verbose($"PreviewGuard seated {a.name} before SetComplexPhysics: lift={lift:F3}m normal=({planeNormal.x:F2},{planeNormal.y:F2},{planeNormal.z:F2}) wheelHits={hitCount}/3");
        }

        /// <summary>Called in LandingGear.BreakWheel PREFIX. Returns false to skip wheel breakage for CI-109 selection previews.</summary>
        internal static bool ShouldAllowBreakWheel(LandingGear g)
        {
            if (g == null || GearAircraft == null) return true;
            var a = GearAircraft(g);
            if (!IsSelectionPreview(a)) return true;
            if (GearComp != null && GearMaxComp != null)
            {
                float mc = GearMaxComp(g);
                if (mc > 0f && GearComp(g) > mc * 0.90f) GearComp(g) = mc * 0.90f;
            }
            CI109Log.InfoOnce("previewguard:breakblocked", "PreviewGuard blocked BreakWheel on CI-109 spawn-menu preview.");
            return false;
        }

        void EnsureCached()
        {
            if (cached) return;
            cached = true;
            gears.Clear();
            parts.Clear();
            var a = Aircraft;
            if (a == null) return;
            if (a.partLookup != null)
            {
                for (int i = 0; i < a.partLookup.Count; i++)
                {
                    var p = a.partLookup[i];
                    if (p == null) continue;
                    parts.Add(p);
                    var pGears = p.GetComponentsInChildren<LandingGear>(true);
                    for (int k = 0; k < pGears.Length; k++)
                    {
                        var g = pGears[k];
                        if (g != null && !gears.Contains(g)) gears.Add(g);
                    }
                }
            }
            if (gears.Count == 0)
            {
                var found = a.GetComponentsInChildren<LandingGear>(true);
                for (int i = 0; i < found.Length; i++) if (found[i] != null) gears.Add(found[i]);
            }
        }

        protected override void FixedStep(float dt)
        {
            var a = Aircraft;
            if (a == null || a.rb == null || a.definition == null) return;
            EnsureCached();

            if (!loggedActive)
            {
                loggedActive = true;
                CI109Log.Verbose($"PreviewGuard active on {owner.DisplayName} ({gears.Count} gears, {parts.Count} parts).");
            }

            Vector3 rootPos = a.transform.position;
            bool gotHit = ProbeSurfaceDown(rootPos + Vector3.up * CI109Config.PreviewGuard.ProbeAboveM,
                CI109Config.PreviewGuard.ProbeLengthM, a.transform.root, rayBuf, out var centerHit);
            if (!gotHit)
            {
                // Deep fallback probe from +12 m above in case a huge frame hitch dropped the preview below the ground collider.
                gotHit = ProbeSurfaceDown(rootPos + Vector3.up * 12.0f, 40.0f, a.transform.root, rayBuf, out centerHit);
            }
            if (gotHit)
            {
                hasSurface = true;
                lastSurfaceGlobal = centerHit.point.ToGlobalPosition();
                CI109PreviewGuardLogic.ClampNormalTilt(centerHit.normal.x, centerHit.normal.y, centerHit.normal.z,
                    CI109Config.PreviewGuard.MaxSlopeDeg, out float nx, out float ny, out float nz);
                lastSurfaceNormal = new Vector3(nx, ny, nz);
                lastDeckVel = SurfaceVelocity(centerHit);
            }

            // 1. Keep preview wheels immune to unpaved soft-ground sink and support any wheel whose short native Linecast missed.
            int groundedCount = 0;
            for (int i = 0; i < gears.Count; i++)
            {
                var g = gears[i];
                if (g == null) continue;
                if (GearGroundDepth != null) GearGroundDepth(g) = 0f;
                if (!g.enabled && a.gearState == LandingGear.GearState.LockedExtended) g.enabled = true;

                float comp = GearComp != null ? GearComp(g) : 0f;
                if (comp > 0.0002f)
                {
                    groundedCount++;
                    continue;
                }

                // Native short Linecast returned no hit: probe from 2.5 m above castPoint to catch wheels that slipped below surface.
                var cp = ResolveCastPoint(g);
                var part = GearPart != null ? GearPart(g) : null;
                var prb = part != null ? part.rb : null;
                if (cp == null || prb == null || prb.isKinematic) continue;

                float travel = GearTravel != null ? GearTravel(g) : 0.15f;
                if (travel < 0.05f) travel = 0.15f;
                if (ProbeSurfaceDown(cp.position + Vector3.up * CI109Config.PreviewGuard.WheelSafetyAboveM,
                    CI109Config.PreviewGuard.WheelSafetyLengthM, a.transform.root, rayBuf, out var wh))
                {
                    float tyreBottomY = cp.position.y - Mathf.Max(0.5f, cp.up.y) * travel;
                    float penetration = wh.point.y - tyreBottomY;
                    if (penetration > 0f)
                    {
                        groundedCount++;
                        Vector3 deckV = SurfaceVelocity(wh);
                        Vector3 relV = prb.GetPointVelocity(wh.point) - deckV;
                        float relVy = Vector3.Dot(relV, wh.normal);
                        float kSpring = GearSpring != null ? GearSpring(g) : 150000f;
                        float kDamp = GearDamper != null ? GearDamper(g) : 25000f;
                        float fN = CI109PreviewGuardLogic.SafetySpringForce(penetration, relVy, kSpring, kDamp, travel,
                            CI109Config.PreviewGuard.SafetySpringCapFactor);
                        if (fN > 0f)
                        {
                            prb.AddForceAtPosition(wh.normal * fN, wh.point);
                            safetyForceSteps++;
                        }

                        // Keep visual tire seated above the ground surface instead of clipping visually beneath it.
                        var unsprung = GearUnsprung != null ? GearUnsprung(g) : null;
                        if (unsprung != null)
                        {
                            float wRad = GearWheelRadius != null ? GearWheelRadius(g) : 0.20f;
                            Vector3 upPos = unsprung.transform.position;
                            float minY = wh.point.y + wRad;
                            if (upPos.y < minY) unsprung.transform.position = new Vector3(upPos.x, minY, upPos.z);
                        }
                    }
                }
            }

            // 2. Airtight anti-fall-through floor rescue (immune to FloatingOrigin shifts, multi-second frame hitches, or transient missing colliders).
            if (!hasSurface) return;
            float surfaceLocalY = lastSurfaceGlobal.ToLocalPosition().y;
            float relHeight = rootPos.y - surfaceLocalY;
            float spawnOffsetY = a.definition.spawnOffset.y;
            float relVelY = a.rb.velocity.y - lastDeckVel.y;

            Vector3 horizFwd = Vector3.ProjectOnPlane(a.transform.forward, Vector3.up);
            if (horizFwd.sqrMagnitude < 1e-4f) horizFwd = Vector3.forward;
            Vector3 fwdOnPlane = Vector3.ProjectOnPlane(horizFwd, lastSurfaceNormal);
            if (fwdOnPlane.sqrMagnitude < 1e-4f) fwdOnPlane = Vector3.forward;
            Quaternion expectedRot = Quaternion.LookRotation(fwdOnPlane.normalized, lastSurfaceNormal) * Quaternion.Euler(a.definition.restRotation);
            float tiltErrDeg = Quaternion.Angle(a.transform.rotation, expectedRot);

            if (CI109PreviewGuardLogic.NeedsFloorRescue(relHeight, spawnOffsetY, relVelY, groundedCount, tiltErrDeg,
                CI109Config.PreviewGuard.FloorRescueDropM, CI109Config.PreviewGuard.MaxTiltErrDeg))
            {
                float targetY = surfaceLocalY + spawnOffsetY + CI109Config.PreviewGuard.FloorRescueClearanceM;
                Vector3 deltaPos = new Vector3(0f, targetY - rootPos.y, 0f);
                Quaternion deltaRot = tiltErrDeg > CI109Config.PreviewGuard.MaxTiltErrDeg
                    ? expectedRot * Quaternion.Inverse(a.transform.rotation)
                    : Quaternion.identity;
                bool rotate = tiltErrDeg > CI109Config.PreviewGuard.MaxTiltErrDeg;
                Vector3 pivot = rootPos;

                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (p == null) continue;
                    Transform pt = p.transform;
                    Vector3 newPos = rotate
                        ? pivot + deltaRot * (pt.position - pivot) + deltaPos
                        : pt.position + deltaPos;
                    Quaternion newRot = rotate ? deltaRot * pt.rotation : pt.rotation;
                    pt.SetPositionAndRotation(newPos, newRot);
                    var prb = p.rb;
                    if (prb != null && !prb.isKinematic)
                    {
                        prb.position = newPos;
                        prb.rotation = newRot;
                        prb.velocity = lastDeckVel;
                        prb.angularVelocity = Vector3.zero;
                    }
                }
                Physics.SyncTransforms();
                rescueCount++;
                if (rescueCount <= 3)
                    CI109Log.Info($"PreviewGuard rescued {owner.DisplayName} from ground drop (relHeight={relHeight:F2}m, tiltErr={tiltErrDeg:F1}deg, grounded={groundedCount}/{gears.Count}, rescues={rescueCount}).");
            }
        }
    }

    /// <summary>Seat CI-109 selection preview onto the 3-point local surface plane BEFORE SetComplexPhysics creates child RBs/joints.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class CI109Patch_PreviewSeatBeforeComplex
    {
        [HarmonyPriority(Priority.High)]
        static void Prefix(Aircraft __instance)
        {
            try { CI109PreviewGuard.SeatBeforeComplexPhysics(__instance); }
            catch (Exception e) { CI109Log.WarnOnce("previewguard:seat", "PreviewGuard SetComplexPhysics prefix failed: " + e.Message); }
        }
    }

    /// <summary>Prevent LandingGear.BreakWheel on CI-109 selection previews (zero effect in Local/Remote flight).</summary>
    [HarmonyPatch(typeof(LandingGear), "BreakWheel")]
    static class CI109Patch_PreviewNoBreakWheel
    {
        static bool Prefix(LandingGear __instance)
        {
            try { return CI109PreviewGuard.ShouldAllowBreakWheel(__instance); }
            catch (Exception e)
            {
                CI109Log.WarnOnce("previewguard:break", "PreviewGuard BreakWheel prefix failed: " + e.Message);
                return true;
            }
        }
    }
}
