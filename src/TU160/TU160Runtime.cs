// TU160 runtime companion (ships beside TU160.nobp). Gated to aircraft whose definition key is "TU160";
// every other aircraft is left fully native.
//
// Contact exclusion (0.7.0, DESIGN-PLAN section 5): native PartJoint suppresses contacts only between the two bodies of a live
// joint. 0.7.0 splits the airframe into 63 parts joined by 60 star PartJoints (each released by a tensor on its anatomical
// carrier) plus the two native swing hinges, so neighbouring hulls of parts that are NOT jointed to each other touch along every
// cut. TU160ContactExclusion is a port of the MiG-31BM R083 AttachedContactExclusions (itself the Su-35 Runtime106 generic
// own-part exclusion): every pair of own AeroParts with their own bodies, jointed pairs included, owns the collider pairs whose
// root-frame bounds come within AttachedContactMargin (BepInEx/config/tu160.runtime.cfg [Physics], default 0.1 m, clamped
// 0.01-0.5, NaN -> 0.1). The pairs stay ignored while both parts are natively attached and are released when either part
// breaks or detaches (UnitPart.Detach, SpawnFragments, OnJointBreak, RemoveFromUnit); an interface whose hulls still overlap at
// release stays frozen until no member overlaps (hull members only). Incremental refresh, a 256-pair-per-step backstop for flags
// PhysX drops, idle (native flags restored) in simple physics. The 0.6.4 rule (all pairs, re-applied every 2 s, never released)
// is gone.
// Tu-160 additions to the port:
//  - every collider on a part's own body: the part GameObject's hulls, the turbofan capsules (the native engine damage
//    colliders on the Turbofan children of the engines parts) and pilot capsules while not ejected;
//  - swept swing-wing bounds: a collider on a SwingWingController rotator part or on a part attached below it (native attachment
//    chain: complex physics unparents the parts), paired with a collider outside that subtree, uses the union of its bounds
//    rotated about the rotator's anchor axis over minAngle..maxAngle (display 20-65 deg) in 5 deg steps from the wing's measured
//    angle. Load-bearing: at 53-65 deg wing1 overlaps the outer engine (engines2) hull by up to 0.055 m. Pairs inside one swing
//    subtree use rest bounds;
//  - the ejection hatches (Canopy colliders) stay excluded from every own collider and are never released, as in 0.6.4, and
//    Canopy.Eject still excludes them from every part as they leave.
//
// Drum re-sync (0.3.0, weapons SPEC 8.3 P2): after a partial rearm every rotary drum of a TU160 weapon station is turned so
// that its next round sits at the bottom (native MountedMissile.Rearm resets the drum to its first position).
// Terrain look-ahead (0.3.0, P3): Tu-160 cruise missiles (TU160_* keys only) raise their native terrain-following aim point so
// the path to it clears every sampled ridge; native missiles are untouched.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    [BepInPlugin("tu160.runtime", "Tu-160 runtime companion", Version)]
    public sealed class TU160RuntimePlugin : BaseUnityPlugin
    {
        internal const string Version = "0.8.3";
        internal const string Key = "TU160";
        internal static ManualLogSource Log;
        // 0.7.0: the plugin's config (BepInEx/config/tu160.runtime.cfg), read by TU160SkinBind ([Skin]) and the contact exclusion ([Physics])
        internal static ConfigFile Cfg;
        void Awake()
        {
            Log = Logger; Cfg = Config;
            try
            {
                float margin = Config.Bind("Physics", "AttachedContactMargin", 0.1f,
                    "Bounds gap in metres below which two hulls of different Tu-160 parts are kept from colliding while both parts are attached " +
                    "(0.1 = 0.7.0 default, the same value as the other complex-physics aircraft mods; clamped to 0.01-0.5).").Value;
                // Mathf.Clamp passes NaN through, and a NaN margin makes every bounds test fail (no exclusions at all)
                TU160ContactExclusion.Margin = float.IsNaN(margin) ? 0.1f : Mathf.Clamp(margin, 0.01f, 0.5f);
            }
            catch (Exception e) { TU160ContactExclusion.Margin = 0.1f; Log.LogWarning("Tu-160 contact margin config unreadable, 0.1 m used: " + e.Message); }
            try
            {
                Joints035.Install(new Harmony("tu160.runtime"), "TU160");
                Fix035.Install(new Harmony("tu160.runtime"), Logger);
                new Harmony("tu160.runtime").PatchAll(typeof(TU160RuntimePlugin).Assembly);
                LargeHangar.Install(new Harmony("tu160.runtime"), m => Log.LogWarning(m));
                Log.LogInfo("Tu-160 runtime " + Version + " active: own-part contact exclusion within " +
                    TU160ContactExclusion.Margin.ToString("0.###", CultureInfo.InvariantCulture) + " m, swing wings swept over their whole range");
            }
            catch (Exception e) { Log.LogError("Tu-160 runtime failed to patch; aircraft stays native: " + e); }
        }
        void OnDestroy() { try { TU160ContactExclusion.DisposeAll(); } catch { } try { TU160FanSpin.DisposeAll(); } catch { } try { TU160AiLanding.DisposeAll(); } catch { } }
        internal static bool Owned(Aircraft a) => a != null && a.definition != null && a.definition.jsonKey == Key;
    }

    // Port of MiG-31 R083 AttachedContactExclusions (MiG-31/Source/Runtime/MIG31Runtime.cs.pending), Tu-160 key, plus the
    // turbofan capsules, the swept swing-wing bounds and the 0.6.4 hatch rule (see the file header).
    public sealed class TU160ContactExclusion : MonoBehaviour
    {
        // Per-side bounds gap (m). TU160RuntimePlugin.Awake reads it from the config.
        internal static float Margin = 0.1f;
        // swept swing-wing envelope step (deg)
        const float SweepStep = 5f;
        sealed class OwnerPair
        {
            public Component a, b; public Rigidbody ra, rb;
            // nativeParent: the two parts share a native PartJoint (either direction).
            public bool eligible, releaseAllowed, nativeParent, bodiesValid, intakeCohort;
            // 0: attached/unarmed; 1: frozen interface waiting for clearance;
            // 2: released or cancelled, never rearmed while still broken.
            public int cohortState, cohortSize;
            public readonly List<ContactPair> cohort = new List<ContactPair>();
            // this owner's pairs, and the state they were last applied for. A steady attached owner is not revisited every physics step.
            public readonly List<ContactPair> pairs = new List<ContactPair>();
            public bool initialized, lastBodiesValid, lastEligible, lastReleaseAllowed, dirty, transient, swept;
        }
        sealed class ColliderSnapshot
        {
            public Collider collider; public Rigidbody body; public bool exists, active;
            public Rigidbody lastBody; public bool lastExists, lastActive;
            public readonly List<OwnerPair> owners = new List<OwnerPair>();
        }
        sealed class ContactPair
        {
            public Collider a, b; public ColliderSnapshot stateA, stateB;
            public OwnerPair owners; public bool captured, previous, applied, releasePending;
        }
        // one SwingWingController rotator: its part (wing1_X), anchor (hinge axis = anchor.forward) and range; the reference pose is
        // taken while the wing is kinematic (no HingeJoint yet: simple physics, or the SetComplexPhysics postfix before the first
        // Animate), where its pose is exactly the rotator's currentAngle
        sealed class SwingRotor
        {
            public Component part; public Transform anchor; public float min, max, current = float.NaN, refAngle = float.NaN, sign = 1f;
            public Quaternion refRel = Quaternion.identity; public int index;
        }
        readonly List<OwnerPair> owners = new List<OwnerPair>();
        readonly List<ContactPair> contacts = new List<ContactPair>();
        readonly Dictionary<Collider, ColliderSnapshot> colliderSnapshots = new Dictionary<Collider, ColliderSnapshot>();
        readonly HashSet<int> broken = new HashSet<int>();
        readonly HashSet<int> removed = new HashSet<int>();
        readonly HashSet<Component> repairRequests = new HashSet<Component>();
        readonly Dictionary<Component, HashSet<int>> brokenJointIdentities = new Dictionary<Component, HashSet<int>>();
        readonly Dictionary<Collider, Bounds> overlapBounds = new Dictionary<Collider, Bounds>();
        readonly Dictionary<Collider, Rigidbody> cohortColliderBodies = new Dictionary<Collider, Rigidbody>();
        readonly Dictionary<Component, SwingRotor> rotors = new Dictionary<Component, SwingRotor>();
        Aircraft aircraft; SwingWingController swingController;
        bool ready, reportedFailure;
        Action fixedStep; int verifyCursor; bool idle;
        // Applied attached pairs re-checked per physics step by the backstop.
        const int VerifyPerStep = 256;
        // Passive diagnostics (read by the private QA harness): cumulative counts do not reset during rebuilds.
        public int PendingSeparationPairs => contacts.Count(p => p.releasePending);
        public int ArmedSeparationPairCount { get; private set; }
        public int SeparatedReleaseCount { get; private set; }
        public int OriginalIgnoredParentPairs => contacts.Count(p => p.owners.nativeParent && p.captured && p.previous);
        public int PendingReattachmentParts => repairRequests.Count;
        public int VerifiedReattachmentCount { get; private set; }
        public int LastPenetrationQueryCount { get; private set; }
        public int LastBoundsRejectionCount { get; private set; }
        public int PendingIntakeInterfaces => owners.Count(p => p.intakeCohort && p.cohortState == 1);
        public int ArmedIntakeInterfaceCount { get; private set; }
        public int SeparatedIntakeInterfaceCount { get; private set; }
        public int CancelledIntakeInterfaceCount { get; private set; }
        public int RestoredDroppedPairs { get; private set; }
        public int ContactPairCount => contacts.Count;
        public int OwnerPairCount => owners.Count;
        public int SweptPairCount { get; private set; }
        public int HatchPairCount { get; private set; }
        public int RebuildCount { get; private set; }
        public float LastBuildMs { get; private set; }
        public string LastSweepNote { get; private set; }
        internal static void DisposeAll()
        {
            foreach (var filter in UnityEngine.Object.FindObjectsOfType<TU160ContactExclusion>(true))
            {
                filter.Guarded(filter.RestoreAll); filter.ready = false; UnityEngine.Object.Destroy(filter);
            }
        }
        // Member lookups are cached per type: these run on every physics step.
        static readonly Dictionary<Type, Dictionary<string, FieldInfo>> fieldCache = new Dictionary<Type, Dictionary<string, FieldInfo>>();
        static FieldInfo Field(Type type, string name)
        {
            if (!fieldCache.TryGetValue(type, out var fields)) fieldCache.Add(type, fields = new Dictionary<string, FieldInfo>());
            if (!fields.TryGetValue(name, out var field)) fields.Add(name, field = AccessTools.Field(type, name));
            return field;
        }
        static object Read(object value, string name) => value == null ? null : Field(value.GetType(), name)?.GetValue(value);
        static float Num(object value, string name) => Read(value, name) is float f ? f : float.NaN;
        static bool Owned(Component value) => value is Aircraft a && a && a.gameObject.scene.IsValid() && TU160RuntimePlugin.Owned(a);
        static bool Local(Component value) => Owned(value) && ((Aircraft)value).LocalSim;
        static bool Complex(Component value) => Read(value, "simplePhysics") is bool simple && !simple;
        static Rigidbody Body(Component part) => part is UnitPart unit ? unit.rb : Read(part, "rb") as Rigidbody;
        static Component ParentUnit(Component part) => part is UnitPart unit ? unit.parentUnit : Read(part, "parentUnit") as Component;
        static bool TryDetached(Component part, out bool detached)
        {
            if (part is UnitPart unit) { detached = unit.IsDetached(); return true; }
            detached = false; return false;
        }
        static long PartKey(Component a, Component b)
        {
            long x = a.GetInstanceID(), y = b.GetInstanceID();
            return x < y ? (x << 32) ^ (y & 0xffffffffL) : (y << 32) ^ (x & 0xffffffffL);
        }
        static TU160ContactExclusion Existing(Component part)
        {
            var unit = part is Aircraft ? part : ParentUnit(part);
            return Owned(unit) ? unit.GetComponent<TU160ContactExclusion>() : null;
        }
        static void Synchronize(Component unit)
        {
            if (!Owned(unit)) return;
            var a = (Aircraft)unit;
            var filter = a.GetComponent<TU160ContactExclusion>();
            // the swing reference pose is taken in simple physics too (kinematic wings), before complex physics starts
            if (!Local(a) || !Complex(a)) { if (filter) filter.Guarded(filter.RefreshRotors); return; }
            if (!filter) filter = a.gameObject.AddComponent<TU160ContactExclusion>();
            filter.aircraft = a;
            filter.Guarded(filter.Rebuild);
        }
        // one chain walk per part per refresh. The owner loop asks about the same 63 parts for a few hundred owner pairs; the
        // results depend only on native state and the break latches, which do not change inside one owner loop.
        // Values: 1 false, 2 true (attached); release: 1 invalid chain, 2 valid and undamaged, 3 valid and damaged.
        readonly Dictionary<Component, int> attachedMemo = new Dictionary<Component, int>();
        readonly Dictionary<Component, int> releaseMemo = new Dictionary<Component, int>();
        void ClearChainMemo() { attachedMemo.Clear(); releaseMemo.Clear(); }
        bool Attached(Component part) => AttachedAt(part, 0);
        bool AttachedAt(Component part, int depth)
        {
            // Transform ancestry is deliberately irrelevant after CreateRB. Follow the native attachment chain, including a broken ancestor.
            if (!part || depth >= 24) return false;
            if (attachedMemo.TryGetValue(part, out int known)) return known == 2;
            bool value = AttachedStep(part, depth);
            attachedMemo[part] = value ? 2 : 1;
            return value;
        }
        bool AttachedStep(Component part, int depth)
        {
            if (ParentUnit(part) != aircraft || broken.Contains(part.GetInstanceID()) || removed.Contains(part.GetInstanceID())) return false;
            if (!TryDetached(part, out bool state) || state) return false;
            if (part.gameObject == aircraft.gameObject) return true;
            var attach = Read(part, "attachInfo");
            if (attach == null || !(Read(attach, "Broken") is bool fromParent) || fromParent) return false;
            return AttachedAt(Read(attach, "ParentPart") as Component, depth + 1);
        }
        bool ReleaseChain(Component part, out bool damaged)
        {
            int value = ReleaseAt(part, 0);
            damaged = value == 3; return value >= 2;
        }
        int ReleaseAt(Component part, int depth)
        {
            if (!part || depth >= 24) return 1;
            if (releaseMemo.TryGetValue(part, out int known)) return known;
            int value = ReleaseStep(part, depth);
            releaseMemo[part] = value;
            return value;
        }
        int ReleaseStep(Component part, int depth)
        {
            if (ParentUnit(part) != aircraft || removed.Contains(part.GetInstanceID())) return 1;
            if (!TryDetached(part, out bool state)) return 1;
            bool damaged = state || broken.Contains(part.GetInstanceID());
            if (part.gameObject == aircraft.gameObject) return damaged ? 3 : 2;
            var attach = Read(part, "attachInfo");
            if (attach == null || !(Read(attach, "Broken") is bool fromParent)) return 1;
            damaged |= fromParent;
            int up = ReleaseAt(Read(attach, "ParentPart") as Component, depth + 1);
            if (up == 1) return 1;
            return damaged || up == 3 ? 3 : 2;
        }
        bool PhysicallyAttachedChain(Component part, HashSet<Component> registered)
        {
            // Repair restores native health/pose, not joints. Do not consult our break latches here: only the current native chain can clear them.
            for (int depth = 0; part && depth < 24; depth++)
            {
                if (!registered.Contains(part) || ParentUnit(part) != aircraft) return false;
                if (!TryDetached(part, out bool state) || state) return false;
                var body = Body(part);
                if (!body) return false;
                if (part.gameObject == aircraft.gameObject) return body == Body(aircraft);
                var attach = Read(part, "attachInfo");
                if (attach == null || !(Read(attach, "Broken") is bool fromParent) || fromParent) return false;
                var parent = Read(attach, "ParentPart") as Component;
                if (!parent || !Complex(part) || body.gameObject != part.gameObject || body == Body(parent)) return false;
                // the swing wing hangs on its glove through the native hinge (movingJoints), not a PartJoint
                if (rotors.ContainsKey(part))
                {
                    var hinge = part.GetComponent<HingeJoint>();
                    if (!hinge || hinge.connectedBody != Body(parent) || !(hinge.breakForce > 0f)) return false;
                    part = parent; continue;
                }
                var joints = Read(part, "joints") as System.Collections.IEnumerable;
                if (joints == null) return false;
                bool linked = false;
                foreach (var specification in joints)
                {
                    var connected = Read(specification, "connectedPart") as Component;
                    var joint = Read(specification, "joint") as Joint;
                    if (!connected || !registered.Contains(connected) || ParentUnit(connected) != aircraft
                        || !joint || joint.gameObject != part.gameObject || joint.GetComponent<Rigidbody>() != body
                        || !joint.connectedBody || joint.connectedBody != Body(connected) || joint.enableCollision
                        || !(joint.breakForce > 0f) || !(joint.breakTorque > 0f)) return false;
                    // Unity removes a broken joint after OnJointBreak. A synchronous Repair listener cannot resurrect that joint.
                    if (brokenJointIdentities.TryGetValue(part, out var previous) && previous.Contains(joint.GetInstanceID())) return false;
                    linked = true;
                }
                // 0.7.0 star links: a part's one PartJoint ends on its link target, which is not always its transform parent (the
                // attachment chain); a live link of its own is required, the chain itself is checked one level up
                if (!linked) return false;
                part = parent;
            }
            return false;
        }
        void ReconcileRepairs()
        {
            if (repairRequests.Count == 0) return;
            var lookup = aircraft.partLookup;
            if (lookup == null) return;
            var registered = new HashSet<Component>(lookup.Where(p => p).Cast<Component>());
            foreach (var part in repairRequests.ToArray())
            {
                if (!part) { repairRequests.Remove(part); continue; }
                if (!PhysicallyAttachedChain(part, registered)) continue;
                broken.Remove(part.GetInstanceID()); removed.Remove(part.GetInstanceID());
                brokenJointIdentities.Remove(part);
                repairRequests.Remove(part); VerifiedReattachmentCount++;
            }
        }
        static ulong PairKey(Collider a, Collider b) => ((ulong)(uint)a.GetInstanceID() << 32) | (uint)b.GetInstanceID();
        static Bounds TransformBounds(Collider collider)
        {
            // Collider.bounds may lag a Repair transform write until the next native physics sync. Bound the source hull at the
            // same current transform pose used by the penetration query.
            if (!(collider is MeshCollider mesh) || !mesh.sharedMesh) return collider.bounds;
            return Box(mesh.sharedMesh.bounds, collider.transform.localToWorldMatrix);
        }
        static Bounds Box(Bounds local, Matrix4x4 matrix)
        {
            var x = matrix.MultiplyVector(new Vector3(local.extents.x, 0f, 0f));
            var y = matrix.MultiplyVector(new Vector3(0f, local.extents.y, 0f));
            var z = matrix.MultiplyVector(new Vector3(0f, 0f, local.extents.z));
            var extents = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x),
                Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
            return new Bounds(matrix.MultiplyPoint3x4(local.center), extents * 2f);
        }
        // a collider's AABB in another frame (the aircraft root): mesh hulls from their local mesh bounds, other shapes from their world AABB
        static Bounds RootBounds(Collider collider, Matrix4x4 toRoot)
        {
            if (collider is MeshCollider mesh && mesh.sharedMesh) return Box(mesh.sharedMesh.bounds, toRoot * collider.transform.localToWorldMatrix);
            return Box(collider.bounds, toRoot);
        }
        Bounds CurrentBounds(MeshCollider collider)
        {
            if (!overlapBounds.TryGetValue(collider, out var bounds)) { bounds = TransformBounds(collider); overlapBounds.Add(collider, bounds); }
            return bounds;
        }
        bool TryOverlapConvex(ContactPair pair, out bool overlap)
        {
            overlap = false;
            if (!Active(pair.a) || !Active(pair.b) || !(pair.a is MeshCollider a) || !(pair.b is MeshCollider b)
                || !a.convex || !b.convex || !a.sharedMesh || !b.sharedMesh) return false;
            // A disjoint current world AABB proves separation. Read each collider's bounds only once in this synchronous Refresh pass.
            if (!CurrentBounds(a).Intersects(CurrentBounds(b))) { LastBoundsRejectionCount++; return true; }
            // Uses the current native shapes/transforms, with no inflation, movement, broadphase query, global settings or time threshold.
            LastPenetrationQueryCount++;
            overlap = Physics.ComputePenetration(a, a.transform.position, a.transform.rotation,
                b, b.transform.position, b.transform.rotation, out var direction, out var distance) && distance > 0f;
            return true;
        }
        static bool Ejected(Component pilot) => Read(pilot, "ejected") is bool ejected && ejected;
        static Collider[] PartColliders(Component part, Rigidbody body)
        {
            // Keep carried weapons, detached/ejected bodies, triggers, wheels, hatches and other descendants out. Kept: the part's
            // own hulls, pilot capsules (physical cockpit occupants) while not ejected, and the turbofan capsules (Tu-160: the native
            // engine damage collider sits on the Turbofan child of the engines parts).
            return part.GetComponentsInChildren<Collider>(true).Where(c => c && !c.isTrigger && c.GetType().Name != "WheelCollider" && c.attachedRigidbody == body &&
                (c.gameObject == part.gameObject
                 || c.GetComponents<Component>().Any(p => p && p.GetType().Name == "Turbofan")
                 || c.GetComponents<Component>().Any(p => p && p.GetType().Name == "Pilot" && Read(p, "unitPart") as Component == part && !Ejected(p)))).ToArray();
        }
        ColliderSnapshot SnapshotFor(Collider collider)
        {
            if (!colliderSnapshots.TryGetValue(collider, out var state)) { state = new ColliderSnapshot { collider = collider }; colliderSnapshots.Add(collider, state); }
            return state;
        }
        void RefreshColliderSnapshots()
        {
            // Every value is reread in this synchronous Refresh. No body or activity state survives into the next refresh.
            foreach (var state in colliderSnapshots.Values)
            {
                var collider = state.collider; state.exists = collider;
                state.body = state.exists ? collider.attachedRigidbody : null;
                state.active = state.exists && collider.enabled && collider.gameObject.activeInHierarchy;
                // Reactivation may discard Unity's transient pair state: revisit every owner of a collider whose existence, body or activity changed.
                if (state.exists != state.lastExists || state.body != state.lastBody || state.active != state.lastActive)
                    foreach (var owner in state.owners) owner.dirty = true;
                state.lastExists = state.exists; state.lastBody = state.body; state.lastActive = state.active;
            }
        }

        // ---------------------------------------------------------------- swing wings (Tu-160)
        void RefreshRotors()
        {
            if (!aircraft) aircraft = GetComponent<Aircraft>();
            if (!aircraft) return;
            if (!swingController) swingController = aircraft.GetComponentInChildren<SwingWingController>(true);
            if (!swingController && aircraft.partLookup != null)
                foreach (var p in aircraft.partLookup) if (p && (swingController = p.GetComponentInChildren<SwingWingController>(true))) break;
            if (!swingController || !(Read(swingController, "rotators") is Array array)) return;
            int index = 0;
            foreach (var r in array)
            {
                var part = Read(r, "part") as Component; var anchor = Read(r, "anchor") as Transform;
                if (!part || !anchor) continue;
                if (!rotors.TryGetValue(part, out var s)) rotors.Add(part, s = new SwingRotor { part = part });
                s.anchor = anchor; s.index = index++;
                s.min = Num(r, "minAngle"); s.max = Num(r, "maxAngle"); s.current = Num(r, "currentAngle");
                // kinematic wing (no hinge joint yet): its pose is exactly the rotator's current angle
                if (!part.GetComponent<HingeJoint>() && !float.IsNaN(s.current))
                {
                    s.refAngle = s.current; s.refRel = Quaternion.Inverse(aircraft.transform.rotation) * part.transform.rotation;
                }
            }
        }
        // the wing's angle in rotator degrees, measured from the kinematic reference pose (falls back to the native currentAngle)
        float RotorAngle(SwingRotor s, Vector3 axisRoot, out bool measured)
        {
            measured = false;
            if (float.IsNaN(s.refAngle) || !s.part) return s.current;
            var rel = Quaternion.Inverse(aircraft.transform.rotation) * s.part.transform.rotation;
            (rel * Quaternion.Inverse(s.refRel)).ToAngleAxis(out float angle, out Vector3 axis);
            if (float.IsNaN(angle) || !Finite(axis)) return s.current;
            if (angle > 180f) angle -= 360f;
            measured = true;
            return s.refAngle + s.sign * angle * Vector3.Dot(axis.normalized, axisRoot);
        }
        Bounds SweptBounds(Collider collider, Matrix4x4 toRoot, SwingRotor s, Vector3 pivot, Vector3 axis, float angle)
        {
            var bounds = RootBounds(collider, toRoot);
            float lo = Mathf.Min(s.min, s.max), hi = Mathf.Max(s.min, s.max);
            for (float target = lo; ; target = Mathf.Min(hi, target + SweepStep))
            {
                var turn = Matrix4x4.Translate(pivot) * Matrix4x4.Rotate(Quaternion.AngleAxis(s.sign * (target - angle), axis)) * Matrix4x4.Translate(-pivot);
                bounds.Encapsulate(RootBounds(collider, turn * toRoot));
                if (target >= hi) break;
            }
            return bounds;
        }
        int SubtreeOf(Component part)
        {
            // the native attachment chain (attachInfo.parentPart = the transform parent at Awake; complex physics unparents the parts)
            var p = part;
            for (int depth = 0; p && depth < 24; depth++)
            {
                if (rotors.TryGetValue(p, out var s)) return s.index;
                p = Read(Read(p, "attachInfo"), "ParentPart") as Component;
            }
            foreach (var s in rotors.Values) if (s.part && part.transform.IsChildOf(s.part.transform)) return s.index;   // simple physics
            return -1;
        }

        struct Candidate { public Collider collider; public Bounds bounds, outer; public int part, sub; public float key; public int order; }
        bool namesLogged;
        void Rebuild()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var previousOwners = owners.ToArray();
            foreach (var owner in previousOwners)
                if (!owner.a || !owner.b || !owner.ra || !owner.rb || Body(owner.a) != owner.ra || Body(owner.b) != owner.rb)
                    CancelIntakeCohort(owner);
            // Preserve an in-progress separation across an unrelated rebuild. Any pair not present in the new owned graph is restored below.
            var pending = contacts.Where(p => p.releasePending && p.a && p.b).ToDictionary(p => PairKey(p.a, p.b));
            foreach (var contact in contacts) if (!contact.releasePending) Restore(contact);
            contacts.Clear(); owners.Clear(); colliderSnapshots.Clear(); ClearChainMemo(); ready = false;
            try
            {
                if (!Local(aircraft) || !Complex(aircraft)) return;
                var lookup = aircraft.partLookup;
                if (lookup == null) throw new InvalidOperationException("Native part lookup missing");
                RefreshRotors();
                // every own AeroPart that has its own body. Instance order makes each owner pair (a, b) and each collider pair canonical.
                var parts = lookup.Where(p => p && p is AeroPart && p.parentUnit == aircraft).Cast<Component>().Distinct()
                    .Where(p => Body(p) is Rigidbody body && body && body.gameObject == p.gameObject)
                    .OrderBy(p => p.GetInstanceID()).ToArray();
                var bodies = parts.Select(Body).ToArray();
                var index = new Dictionary<Component, int>();
                for (int i = 0; i < parts.Length; i++) index[parts[i]] = i;
                // Native PartJoints in either direction (plus the swing hinges). Jointed pairs are excluded like any other pair; the
                // flag feeds the log and diagnostics only.
                var jointed = new HashSet<long>();
                foreach (var part in parts)
                {
                    if (Read(part, "joints") is System.Collections.IEnumerable specifications)
                        foreach (var specification in specifications)
                            if (Read(specification, "connectedPart") is Component connected && connected && connected != part && index.ContainsKey(connected))
                                jointed.Add(PartKey(part, connected));
                    var hinge = part.GetComponent<HingeJoint>();
                    if (hinge && hinge.connectedBody) foreach (var other in parts) if (other != part && Body(other) == hinge.connectedBody) jointed.Add(PartKey(part, other));
                }
                // Bounds in the aircraft root frame: attached parts sit in their prefab pose there, so the kept set does not depend on
                // the attitude at the rebuild (world AABBs of rotated hulls grow by up to 2-3x in pair count).
                var toRoot = aircraft.transform.worldToLocalMatrix;
                // swing subtrees and their swept envelopes
                var sub = parts.Select(SubtreeOf).ToArray();
                var pivots = new Dictionary<int, (SwingRotor s, Vector3 pivot, Vector3 axis, float angle, bool measured)>();
                foreach (var s in rotors.Values)
                {
                    if (!s.part || !s.anchor || float.IsNaN(s.min) || float.IsNaN(s.max)) continue;
                    var pivot = toRoot.MultiplyPoint3x4(s.anchor.position); var axis = toRoot.MultiplyVector(s.anchor.forward).normalized;
                    if (!Finite(pivot) || !Finite(axis) || axis.sqrMagnitude < .5f) continue;
                    // increasing rotator angle sweeps the wing aft (displayAngleMin = spread): pick the rotation sense that moves an
                    // outboard point aft
                    var tip = new Vector3((pivot.x < 0f ? -1f : 1f) * 10f, 0f, 0f);
                    s.sign = (Quaternion.AngleAxis(SweepStep, axis) * tip).z < tip.z ? 1f : -1f;
                    float angle = RotorAngle(s, axis, out bool measured);
                    if (float.IsNaN(angle)) angle = s.min;
                    pivots[s.index] = (s, pivot, axis, angle, measured);
                }
                var candidates = new List<Candidate>();
                var colliderPart = new Dictionary<Collider, int>();
                int sweptColliders = 0;
                for (int i = 0; i < parts.Length; i++)
                    foreach (var collider in PartColliders(parts[i], bodies[i]))
                        if (!colliderPart.ContainsKey(collider))
                        {
                            // A disabled box or capsule reports an empty AABB at the world origin; only hulls (mesh bounds) are placed while inactive.
                            if (!(collider is MeshCollider hull && hull.sharedMesh) && !Active(collider)) continue;
                            var bounds = RootBounds(collider, toRoot);
                            // A nonfinite hull cannot be ordered by the sweep; it keeps native contacts.
                            if (!Finite(bounds.min) || !Finite(bounds.max)) continue;
                            var outer = bounds; int s = sub[i];
                            if (s >= 0 && pivots.TryGetValue(s, out var pv))
                            {
                                outer = SweptBounds(collider, toRoot, pv.s, pv.pivot, pv.axis, pv.angle);
                                if (!Finite(outer.min) || !Finite(outer.max)) { outer = bounds; s = -1; } else sweptColliders++;
                            }
                            else s = -1;
                            colliderPart.Add(collider, i);
                            candidates.Add(new Candidate { collider = collider, bounds = bounds, outer = outer, part = i, sub = s, order = candidates.Count });
                        }
                // Sweep and prune along the axis with the widest spread of hull centres, on the outer (swept) bounds; only pairs whose
                // intervals overlap on that axis reach the full bounds test, which uses the swept bounds only across a subtree border.
                int axisIndex = SweepAxis(candidates);
                for (int i = 0; i < candidates.Count; i++) { var c = candidates[i]; c.key = c.outer.min[axisIndex]; candidates[i] = c; }
                candidates.Sort((x, y) => x.key < y.key ? -1 : x.key > y.key ? 1 : x.order.CompareTo(y.order));
                var byKey = new Dictionary<long, OwnerPair>();
                var previous = new Dictionary<long, OwnerPair>();
                foreach (var owner in previousOwners) if (owner.a && owner.b) previous[PartKey(owner.a, owner.b)] = owner;
                int sweptPairs = 0;
                for (int i = 0; i < candidates.Count; i++)
                {
                    var x = candidates[i];
                    var reachBox = x.outer; reachBox.Expand(2f * Margin);
                    float reach = reachBox.max[axisIndex];
                    for (int j = i + 1; j < candidates.Count && candidates[j].key <= reach; j++)
                    {
                        var y = candidates[j];
                        if (x.part == y.part || bodies[x.part] == bodies[y.part]) continue;
                        bool across = x.sub != y.sub;
                        var near = across && x.sub >= 0 ? x.outer : x.bounds; near.Expand(2f * Margin);
                        var other = across && y.sub >= 0 ? y.outer : y.bounds;
                        if (!near.Intersects(other)) continue;
                        if (across && (x.sub >= 0 || y.sub >= 0))
                        {
                            var restNear = x.bounds; restNear.Expand(2f * Margin);
                            if (!restNear.Intersects(y.bounds)) sweptPairs++;   // kept only because of the swept rule
                        }
                        bool forward = x.part < y.part;
                        int pa = forward ? x.part : y.part, pb = forward ? y.part : x.part;
                        var owner = OwnerFor(parts[pa], parts[pb], bodies[pa], bodies[pb], jointed, byKey, previous);
                        if (across && (x.sub >= 0 || y.sub >= 0)) owner.swept = true;
                        AddContact(owner, forward ? x.collider : y.collider, forward ? y.collider : x.collider, pending);
                    }
                }
                // A frozen interface keeps every member it armed with, even once the separating part has left the margin.
                foreach (var contact in pending.Values.ToArray())
                {
                    var old = contact.owners;
                    if (old == null || !old.a || !old.b || !index.TryGetValue(old.a, out int pa) || !index.TryGetValue(old.b, out int pb) || pa >= pb) continue;
                    if (!colliderPart.TryGetValue(contact.a, out int ca) || ca != pa || !colliderPart.TryGetValue(contact.b, out int cb) || cb != pb) continue;
                    AddContact(OwnerFor(parts[pa], parts[pb], bodies[pa], bodies[pb], jointed, byKey, previous), contact.a, contact.b, pending);
                }
                foreach (var owner in owners)
                    if (owner.intakeCohort && owner.cohortState == 1 && owner.cohort.Count != owner.cohortSize) CancelIntakeCohort(owner);
                foreach (var contact in contacts)
                {
                    contact.owners.pairs.Add(contact);
                    if (!contact.stateA.owners.Contains(contact.owners)) contact.stateA.owners.Add(contact.owners);
                    if (!contact.stateB.owners.Contains(contact.owners)) contact.stateB.owners.Add(contact.owners);
                }
                // 0.6.4 hatch rule: every ejection hatch collider ignores every own collider (never released)
                int hatchPairs = 0;
                var hatches = parts.SelectMany(p => p.GetComponentsInChildren<Canopy>(true)).Concat(aircraft.GetComponentsInChildren<Canopy>(true))
                    .Where(c => c).Distinct().SelectMany(c => c.GetComponents<Collider>()).Where(c => c && !c.isTrigger).Distinct().ToArray();
                foreach (var h in hatches) foreach (var c in colliderPart.Keys) if (c && c != h) { if (!Physics.GetIgnoreCollision(h, c)) Physics.IgnoreCollision(h, c, true); hatchPairs++; }
                SweptPairCount = sweptPairs; HatchPairCount = hatchPairs;
                verifyCursor = 0; idle = false;
                ready = true; Refresh(true);
                LastBuildMs = (float)watch.Elapsed.TotalMilliseconds; RebuildCount++;
                var ic = CultureInfo.InvariantCulture;
                LastSweepNote = string.Join("; ", pivots.Values.OrderBy(v => v.s.index).Select(v => v.s.part.name + " " + v.s.min.ToString("0.#", ic) + "-" + v.s.max.ToString("0.#", ic)
                    + " deg from " + v.angle.ToString("0.#", ic) + (v.measured ? " (measured)" : " (native)")).ToArray());
                TU160RuntimePlugin.Log?.LogInfo("Tu-160 attached contact exclusions: " + owners.Count + " owner pairs (" + owners.Count(p => p.nativeParent) + " jointed, "
                    + owners.Count(p => p.swept) + " across a swing subtree) across " + parts.Length + " parts, " + contacts.Count + " collider pairs within "
                    + Margin.ToString("0.###", ic) + " m of " + candidates.Count + " colliders (" + sweptColliders + " swept: " + sweptPairs + " pairs kept by the swept rule; "
                    + LastSweepNote + "), " + hatchPairs + " hatch pairs; native attachment and original flags retained ("
                    + LastBuildMs.ToString("0.0", ic) + " ms, rebuild " + RebuildCount + ").");
                if (!namesLogged)
                {
                    namesLogged = true;
                    TU160RuntimePlugin.Log?.LogInfo("Tu-160 attached contact owner pairs: " + string.Join(", ", owners.Select(p => p.a.name + "/" + p.b.name + (p.nativeParent ? "*" : "")
                        + (p.swept ? "~" : "") + " " + p.pairs.Count).OrderBy(s => s, StringComparer.Ordinal)) + " (* jointed, ~ swing subtree border).");
                }
            }
            finally { foreach (var contact in pending.Values) Restore(contact); }
        }
        static bool Finite(Vector3 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        static int SweepAxis(List<Candidate> candidates)
        {
            if (candidates.Count == 0) return 0;
            Vector3 low = candidates[0].outer.center, high = low;
            foreach (var candidate in candidates) { low = Vector3.Min(low, candidate.outer.center); high = Vector3.Max(high, candidate.outer.center); }
            var spread = high - low;
            return spread.x >= spread.y && spread.x >= spread.z ? 0 : spread.y >= spread.z ? 1 : 2;
        }
        OwnerPair OwnerFor(Component a, Component b, Rigidbody ra, Rigidbody rb, HashSet<long> jointed, Dictionary<long, OwnerPair> byKey, Dictionary<long, OwnerPair> previous)
        {
            long key = PartKey(a, b);
            if (byKey.TryGetValue(key, out var pair)) return pair;
            // An earlier owner of the same two bodies carries its frozen-interface state.
            if (!previous.TryGetValue(key, out pair) || pair.a != a || pair.b != b || pair.ra != ra || pair.rb != rb)
                pair = new OwnerPair { a = a, b = b, ra = ra, rb = rb, intakeCohort = true };
            pair.nativeParent = jointed.Contains(key); pair.swept = false;
            pair.cohort.Clear(); pair.pairs.Clear();
            byKey.Add(key, pair); owners.Add(pair);
            return pair;
        }
        void AddContact(OwnerPair owner, Collider ca, Collider cb, Dictionary<ulong, ContactPair> pending)
        {
            ulong key = PairKey(ca, cb);
            if (pending.TryGetValue(key, out var contact) && contact.a == ca && contact.b == cb)
            {
                contact.owners = owner; contact.stateA = SnapshotFor(ca); contact.stateB = SnapshotFor(cb);
                contacts.Add(contact); pending.Remove(key);
                if (owner.intakeCohort && owner.cohortState == 1) owner.cohort.Add(contact);
            }
            else contacts.Add(new ContactPair { a = ca, b = cb, owners = owner, stateA = SnapshotFor(ca), stateB = SnapshotFor(cb) });
        }
        static bool Active(Collider value) => value && value.enabled && value.gameObject.activeInHierarchy;
        static void Restore(ContactPair pair)
        {
            if (pair.applied && pair.a && pair.b) Physics.IgnoreCollision(pair.a, pair.b, pair.previous);
            pair.applied = false; pair.releasePending = false;
        }
        void CancelIntakeCohort(OwnerPair owner)
        {
            if (owner.cohortState == 1) CancelledIntakeInterfaceCount++;
            foreach (var pair in owner.cohort) Restore(pair);
            owner.cohort.Clear(); owner.cohortSize = 0; owner.cohortState = 2;
        }
        void RestoreAll()
        {
            foreach (var owner in owners) if (owner.intakeCohort) CancelIntakeCohort(owner);
            foreach (var pair in contacts) Restore(pair);
        }
        static bool ConvexHull(Collider value) => value is MeshCollider mesh && mesh.convex && mesh.sharedMesh;
        bool ValidCohortCollider(Collider value, Rigidbody expected)
        {
            if (!value || !expected) return false;
            if (!cohortColliderBodies.TryGetValue(value, out var body))
            {
                body = Active(value) && value is MeshCollider mesh && mesh.convex && mesh.sharedMesh ? value.attachedRigidbody : null;
                cohortColliderBodies.Add(value, body);
            }
            return body && body == expected;
        }
        void RefreshIntakeCohort(OwnerPair owner)
        {
            if (owner.eligible)
            {
                // After verified reattachment, recapture only flags that were actually restored. Never capture our own temporary ignore.
                if (owner.cohortState == 2)
                    foreach (var pair in owner.pairs) if (!pair.applied) pair.captured = false;
                owner.cohort.Clear(); owner.cohortSize = 0; owner.cohortState = 0; return;
            }
            if (!owner.bodiesValid || !owner.releaseAllowed) { CancelIntakeCohort(owner); return; }
            if (owner.cohortState == 2) return;
            if (owner.cohortState == 0)
            {
                // only convex hull members freeze (a turbofan or pilot capsule is restored at release, the per-pair rule)
                owner.cohort.AddRange(owner.pairs.Where(p => p.applied && p.captured && !p.previous && ConvexHull(p.a) && ConvexHull(p.b)));
                if (owner.cohort.Count == 0) { owner.cohortState = 2; return; }
                owner.cohortSize = owner.cohort.Count; owner.cohortState = 1;
                foreach (var pair in owner.cohort) pair.releasePending = true;
                ArmedIntakeInterfaceCount++; ArmedSeparationPairCount += owner.cohortSize;
            }
            bool overlap = false;
            foreach (var pair in owner.cohort)
            {
                // Unsupported/inactive/replaced members cancel the interface; that fail-open path is not geometric separation evidence.
                if (!ValidCohortCollider(pair.a, owner.ra) || !ValidCohortCollider(pair.b, owner.rb)) { CancelIntakeCohort(owner); return; }
                // Once one witness overlaps, no further penetration queries are needed; still validate every frozen member's identity.
                if (!overlap && !TryOverlapConvex(pair, out overlap)) { CancelIntakeCohort(owner); return; }
            }
            if (overlap) return;
            foreach (var pair in owner.cohort) Restore(pair);
            SeparatedReleaseCount += owner.cohortSize; SeparatedIntakeInterfaceCount++;
            owner.cohort.Clear(); owner.cohortSize = 0; owner.cohortState = 2;
        }
        void Refresh() => Refresh(true);
        // full: every pair (events, rebuild). Otherwise (each physics step) only owners whose state changed or that are mid-separation are revisited.
        void Refresh(bool full)
        {
            if (!ready) return;
            // Simple physics or a remote copy: restore once, then stay idle until local complex physics returns, which re-applies every pair.
            // While the game keeps the aircraft as one body the flags stay as they are: the separate bodies live until the end of the frame, and flags restored
            // before that let the overlapping hulls push each other out of place. Only what has come off meets its neighbours again.
            if (!Local(aircraft)) { if (!idle) { RestoreAll(); idle = true; } return; }
            if (!Complex(aircraft))
            {
                if (idle && !full) return;
                idle = true; ClearChainMemo();
                foreach (var owner in owners)
                    if (!Attached(owner.a) || !Attached(owner.b)) { if (owner.intakeCohort) CancelIntakeCohort(owner); foreach (var pair in owner.pairs) Restore(pair); }
                return;
            }
            if (idle) { idle = false; full = true; }
            overlapBounds.Clear(); cohortColliderBodies.Clear(); LastPenetrationQueryCount = 0; LastBoundsRejectionCount = 0;
            ReconcileRepairs();
            // Attachment is an owner property, not a collider property. Cache it once per refresh (and once per part for the many owner pairs).
            ClearChainMemo();
            foreach (var owner in owners)
            {
                owner.bodiesValid = owner.a && owner.b && owner.ra && owner.rb && Body(owner.a) == owner.ra && Body(owner.b) == owner.rb;
                owner.eligible = owner.bodiesValid && Attached(owner.a) && Attached(owner.b);
                owner.releaseAllowed = !owner.eligible && ReleaseChain(owner.a, out var aBroken) && ReleaseChain(owner.b, out var bBroken) && (aBroken || bBroken);
                if (full || !owner.initialized || owner.bodiesValid != owner.lastBodiesValid || owner.eligible != owner.lastEligible
                    || owner.releaseAllowed != owner.lastReleaseAllowed) owner.dirty = true;
                owner.lastBodiesValid = owner.bodiesValid; owner.lastEligible = owner.eligible;
                owner.lastReleaseAllowed = owner.releaseAllowed; owner.initialized = true;
            }
            RefreshColliderSnapshots();
            foreach (var owner in owners) if (owner.intakeCohort) RefreshIntakeCohort(owner);
            foreach (var owner in owners)
            {
                // A steady attached owner keeps its flags: PhysX holds them until a collider or body changes, which marks the owner dirty above.
                if (!owner.dirty && !owner.transient) continue;
                owner.dirty = false; owner.transient = false;
                foreach (var pair in owner.pairs)
                {
                    RefreshPair(owner, pair);
                    if (!owner.eligible && (pair.applied || pair.releasePending)) owner.transient = true;
                }
            }
        }
        void RefreshPair(OwnerPair owner, ContactPair pair)
        {
            if (owner.intakeCohort && !owner.eligible)
            {
                if (owner.cohortState == 1 && pair.releasePending)
                {
                    if (!Physics.GetIgnoreCollision(pair.a, pair.b)) Physics.IgnoreCollision(pair.a, pair.b, true);
                }
                else Restore(pair);
                return;
            }
            bool valid = pair.stateA.exists && pair.stateB.exists && owner.bodiesValid && pair.stateA.body == owner.ra && pair.stateB.body == owner.rb;
            if (!owner.eligible || !valid)
            {
                // Only retain an existing override. Once restored, applied is false and a later recontact cannot re-arm this latch.
                if (valid && owner.releaseAllowed && pair.applied && pair.captured && !pair.previous && TryOverlapConvex(pair, out var overlap))
                {
                    if (overlap)
                    {
                        if (!pair.releasePending) ArmedSeparationPairCount++;
                        pair.releasePending = true;
                        if (!Physics.GetIgnoreCollision(pair.a, pair.b)) Physics.IgnoreCollision(pair.a, pair.b, true);
                        return;
                    }
                    if (pair.releasePending) SeparatedReleaseCount++;
                }
                Restore(pair); return;
            }
            pair.releasePending = false;
            if (!pair.stateA.active || !pair.stateB.active) return;
            if (!pair.captured) { pair.previous = Physics.GetIgnoreCollision(pair.a, pair.b); pair.captured = true; }
            // Reactivation may discard Unity's transient pair state.
            if (!Physics.GetIgnoreCollision(pair.a, pair.b)) Physics.IgnoreCollision(pair.a, pair.b, true);
            pair.applied = true;
        }
        void VerifyIgnored()
        {
            // Bounded backstop: a slice of the applied attached pairs per step, so a flag PhysX dropped without a visible collider
            // change is restored within one full sweep.
            int n = Mathf.Min(VerifyPerStep, contacts.Count);
            for (int i = 0; i < n; i++)
            {
                if (verifyCursor >= contacts.Count) verifyCursor = 0;
                var pair = contacts[verifyCursor++];
                if (!pair.applied || !pair.owners.eligible || !pair.stateA.active || !pair.stateB.active || !pair.a || !pair.b) continue;
                if (!Physics.GetIgnoreCollision(pair.a, pair.b)) { Physics.IgnoreCollision(pair.a, pair.b, true); RestoredDroppedPairs++; }
            }
        }
        void Guarded(Action action)
        {
            try { action(); }
            catch (Exception error)
            {
                RestoreAll(); ready = false;
                if (!reportedFailure) { reportedFailure = true; TU160RuntimePlugin.Log?.LogError("Tu-160 attached contact setup restored native collision flags: " + error); }
            }
        }
        void FixedUpdate()
        {
            if (!ready) return;
            if (!aircraft) { Destroy(this); return; }
            if (fixedStep == null) fixedStep = FixedStep;
            Guarded(fixedStep);
        }
        void FixedStep()
        {
            if (Local(aircraft) && Complex(aircraft) && BodiesChanged()) Rebuild();
            else { Refresh(false); if (!idle) VerifyIgnored(); }
        }
        bool BodiesChanged()
        {
            foreach (var p in owners) if (p.a && p.b && (Body(p.a) != p.ra || Body(p.b) != p.rb)) return true;
            return false;
        }
        void Break(Component part)
        {
            if (!part) return; repairRequests.Remove(part); broken.Add(part.GetInstanceID()); Guarded(Refresh);
        }
        void JointBreak(Component part)
        {
            if (!part) return;
            var joints = Read(part, "joints") as System.Collections.IEnumerable;
            if (joints != null && SecondaryRelease(part, joints)) return;
            if (joints != null) brokenJointIdentities[part] = new HashSet<int>(joints.Cast<object>()
                .Select(p => Read(p, "joint") as Joint).Where(j => j).Select(j => j.GetInstanceID()));
            Break(part);
        }
        // OnJointBreak fires for any joint on the part. A link released by its tensor (native zeroes the link's break force) while
        // another live link to the attachment parent still carries a positive rating keeps the part attached and its exclusions. The
        // 0.7.0 star graph has one PartJoint per part, so a tensor release there always latches the break.
        static bool SecondaryRelease(Component part, System.Collections.IEnumerable joints)
        {
            var parent = Read(Read(part, "attachInfo"), "ParentPart") as Component;
            bool released = false, parentHolds = false;
            foreach (var spec in joints)
            {
                var joint = Read(spec, "joint") as Joint; if (!joint) continue;
                if (Read(spec, "tensor") as Component && !(joint.breakForce > 0f)) released = true;
                if (parent && Read(spec, "connectedPart") as Component == parent && joint.breakForce > 0f && joint.breakTorque > 0f) parentHolds = true;
            }
            return released && parentHolds;
        }
        void Repair(Component part)
        {
            Guarded(() =>
            {
                // repairing a healthy part must not release its pending overlap with a part that is still broken
                if (part && (broken.Contains(part.GetInstanceID()) || removed.Contains(part.GetInstanceID()))) repairRequests.Add(part);
                Refresh();
            });
        }
        void Remove(Component part)
        {
            if (!part) return; repairRequests.Remove(part); removed.Add(part.GetInstanceID()); broken.Add(part.GetInstanceID()); Guarded(Refresh);
        }
        void OnDisable() { RestoreAll(); }
        void OnDestroy() { RestoreAll(); contacts.Clear(); owners.Clear(); colliderSnapshots.Clear(); repairRequests.Clear(); brokenJointIdentities.Clear(); overlapBounds.Clear(); cohortColliderBodies.Clear(); }

        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
        static class AfterComplex { static void Postfix(Aircraft __instance) { try { Synchronize(__instance); } catch (Exception e) { TU160RuntimePlugin.Log?.LogWarning("Tu-160 contact exclusion skipped: " + e.Message); } } }
        [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
        static class AfterInitialization { static void Postfix(Unit __instance) { try { if (__instance is Aircraft a) Synchronize(a); } catch (Exception e) { TU160RuntimePlugin.Log?.LogWarning("Tu-160 contact exclusion skipped: " + e.Message); } } }
        [HarmonyPatch(typeof(UnitPart), "OnJointBreak")]
        static class OnNativeJointBreak { static void Prefix(UnitPart __instance) { var f = Existing(__instance); if (f) f.JointBreak(__instance); } }
        [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.SpawnFragments))]
        static class OnNativeFragment { static void Prefix(UnitPart __instance) { var f = Existing(__instance); if (f) f.Break(__instance); } }
        [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.Break))]
        static class OnNativeDetach { static void Prefix(UnitPart __instance) { var f = Existing(__instance); if (f) f.Break(__instance); } }
        [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.RemoveFromUnit))]
        static class OnNativeRemoval { static void Prefix(UnitPart __instance) { var f = Existing(__instance); if (f) f.Remove(__instance); } }
        [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
        static class AfterNativeRepair { static void Postfix(AeroPart __instance) { var f = Existing(__instance); if (f) f.Repair(__instance); } }
    }

    [HarmonyPatch(typeof(Canopy), nameof(Canopy.Eject))]
    static class CanopyEjectPatch
    {
        static void Prefix(Canopy __instance)
        {
            try
            {
                var a = __instance.GetComponentInParent<Aircraft>();
                if (!a) foreach (var u in UnityEngine.Object.FindObjectsOfType<Aircraft>()) if (TU160RuntimePlugin.Owned(u) && u.partLookup != null && u.partLookup.Any(p => p && __instance.transform.IsChildOf(p.transform))) { a = u; break; }
                if (!TU160RuntimePlugin.Owned(a)) return;
                var own = __instance.GetComponents<Collider>();
                foreach (var p in a.partLookup) if (p) foreach (var c in p.GetComponentsInChildren<Collider>(true)) foreach (var o in own) if (c && o && c != o) Physics.IgnoreCollision(c, o, true);
            }
            catch (Exception e) { TU160RuntimePlugin.Log.LogWarning("Tu-160 hatch exclusion skipped: " + e.Message); }
        }
    }

    // P2 drum re-sync (weapons SPEC 8.3; triggered by QA case wpn-b2-partial-rearm). Native MountedMissile.Rearm resets its
    // rotary drum to identity whenever one round on it is reloaded, and WeaponStation.Rearm reloads the most recently fired
    // rounds first. After a PARTIAL rearm the next round to fire on a drum is then not at the bottom (it leaves the drum
    // sideways or upward through the bay roof). Postfix: turn each drum so that its next loaded round sits at the bottom.
    // Loaded rounds always form the tail of the station's firing order, so per drum that is the loaded round fired first.
    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.Rearm))]
    static class DrumResyncPatch
    {
        static void Postfix(WeaponStation __instance)
        {
            try
            {
                if (__instance == null || __instance.Weapons == null || __instance.Weapons.Count == 0 || !(__instance.Weapons[0] is MountedMissile first)) return;
                if (!(first.attachedUnit is Aircraft a) || !TU160RuntimePlugin.Owned(a)) return;
                var done = new HashSet<Transform>();
                foreach (var w in __instance.Weapons)
                {
                    if (!(w is MountedMissile mm) || !mm) continue;
                    var rack = Traverse.Create(mm).Field("rotaryTransform").GetValue<Transform>();
                    if (!rack || done.Contains(rack) || mm.GetAmmoLoaded() != 1) continue;
                    done.Add(rack);   // the first loaded round of this drum in firing order
                    var p = mm.transform.parent == rack ? mm.transform.localPosition : rack.InverseTransformPoint(mm.transform.position);
                    float phi = Mathf.Atan2(p.y, p.x) * Mathf.Rad2Deg;    // the bottom is -90
                    rack.localRotation = Quaternion.Euler(0f, 0f, -(phi + 90f));
                }
            }
            catch (Exception e) { TU160RuntimePlugin.Log.LogWarning("Tu-160 drum re-sync skipped: " + e.Message); }
        }
    }

    // P3 terrain look-ahead (weapons build 2; triggered by the ALND-6 terrain strikes of QA runs 20261110-202304 and -222634).
    // The native OpticalSeekerCruiseMissile.TerrainWaypoint (called every 0.5 s before terminal mode) samples the ground at ONE
    // point 6 s ahead and aims altitudeTarget above it; its only obstacle test is one Linecast to that aim point, which then
    // blends the steering vector 10 % per call toward straight up. On a steep ridge with lower ground behind it the aim point
    // sits below the crest, so the missile flies into the slope (the build-1 "non-terrain obstacle" was the terrain tile itself:
    // an unarmed round that hits terrain is stopped without detonating and self-destructs later with hitTerrain false).
    // Postfix, TU160_ cruise rounds only: sample the ground at 16 points on the way to the aim point and raise the aim point
    // so that the straight line to it passes altitudeTarget above every sample. It only ever RAISES the aim (never steepens the
    // opening dive); terminal mode is untouched. Offline check on the in-game ground profile of the failing path
    // (Design/weapons/spec/sim/terrain/tsim.py): minimum clearance at 50 m cruise 1.8-22 m native law -> 42-45 m with this
    // look-ahead; in game on that path 42.4-45.8 m for Mattock, ALND-6, Hatchet and Gaff-L (QA runs 20261111-0103..-0134).
    [HarmonyPatch(typeof(OpticalSeekerCruiseMissile), nameof(OpticalSeekerCruiseMissile.TerrainWaypoint))]
    static class TerrainLookAheadPatch
    {
        const int Samples = 16;
        static readonly AccessTools.FieldRef<MissileSeeker, Missile> MissileOf = AccessTools.FieldRefAccess<MissileSeeker, Missile>("missile");
        static readonly AccessTools.FieldRef<OpticalSeekerCruiseMissile, float> AltitudeTargetOf = AccessTools.FieldRefAccess<OpticalSeekerCruiseMissile, float>("altitudeTarget");
        static int warnings;
        static void Postfix(OpticalSeekerCruiseMissile __instance, ref GlobalPosition __result)
        {
            try
            {
                var m = MissileOf(__instance);
                if (m == null || m.definition == null || m.definition.jsonKey == null || !m.definition.jsonKey.StartsWith("TU160_", StringComparison.Ordinal)) return;
                float alt = AltitudeTargetOf(__instance);
                Vector3 p = m.transform.position, aim = __result.ToLocalPosition(), h = aim - p; h.y = 0f;
                float length = h.magnitude; if (length < 1f) return;
                Vector3 dir = h / length; float slope = (aim.y - p.y) / length; bool raised = false;
                int mask = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ExclusionZonesMask; float sea = Datum.LocalSeaY;
                for (int k = 1; k <= Samples; k++)
                {
                    float s = length * k / Samples; Vector3 q = p + dir * s;
                    float ground = Physics.Linecast(new Vector3(q.x, sea + 5000f, q.z), new Vector3(q.x, sea - 5000f, q.z), out var hit, mask) ? Mathf.Max(hit.point.y, sea) : sea;
                    float need = (ground + alt - p.y) / s;
                    if (need > slope) { slope = need; raised = true; }
                }
                if (raised) { aim.y = p.y + slope * length; __result = aim.ToGlobalPosition(); }
            }
            catch (Exception e) { if (warnings++ < 3) TU160RuntimePlugin.Log.LogWarning("Tu-160 terrain look-ahead skipped: " + e.Message); }
        }
    }
}
