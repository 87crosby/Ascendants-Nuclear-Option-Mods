// PALA36Contacts: own-part contact exclusion and door / bail-out clearance (ported from the Tu-160 runtime pattern,
// TU160Runtime.cs TU160ContactExclusion + CanopyEjectPatch, and made incremental per skill runtime-companion.md).
//
// Why: native PartJoint (AeroPart.CreateJoints, enableCollision = false) suppresses contacts only between directly jointed
// bodies. In complex physics every PALA-36 part is its own Rigidbody, so neighbouring hulls that touch but are not jointed
// (wall panels, sponsons, ramp sides, the hinged ramp, mount colliders, prop-disc strike triggers against the own wing and
// nacelle) fight each other. design.json runtime.components.PALA36ContactExclusion / PALA36HatchEjectClearance.
//
// How (per skill runtime-companion.md "Manage collision-ignore pairs"):
//   * Local complex physics only. In simple physics (remote copies) all parts share the root body, so there are no own
//     contacts: the feature idles and keeps no state (restore once, then idle).
//   * Full pass only on lifecycle triggers (complex physics start, loadout change, rearm, AeroPart.Repair, census change);
//     between triggers a census every 2 s compares the own collider set, and a bounded backstop re-asserts 256 tracked pairs
//     per step (PhysX drops ignore flags when a collider is re-enabled or gets a new body).
//   * r015 (MC-36 r060 joint graph + review-r060 R2, DECISIONS.md P40.3): a part jointed off its transform parent keeps its old carrier as
//     PartJoint.tensor; every (part, tensor) pair of attached own parts is ignored WITHOUT the proximity prune below (design.json
//     PALA36ContactExclusion.tensor_pairs_r015), so the former joint pairs never collide even if their bounds were read apart.
//   * Pairs are pruned by bounds proximity (0.1 m, design.json PALA36ContactExclusion.rule) except for colliders that move
//     relative to the hold (the hinged ramp, cargo mounts on rails, door/canopy colliders), which pair with every hull.
//   * 0.3.0 (P50, DESIGN-PLAN-030 v2 section 6, INTERFACE-030 section 11):
//       - the proximity prune uses ROOT-FRAME bounds (each collider's local bounds carried into the aircraft root frame; MiG R083 rule):
//         attached parts sit in prefab pose there, so the pair set does not depend on the attitude at a rebuild (world AABBs of rotated
//         hulls gave 2-3x more pairs). The margin is the BepInEx entry [Physics] AttachedContactMargin (0.1 m, clamped 0.01-0.5);
//       - release on break: Harmony prefixes on UnitPart.OnJointBreak, SpawnFragments, Detach and RemoveFromUnit (TU160Runtime.cs
//         pattern) release the part's pairs through the same overlap-safe deferred restore; a released part stays out of the pair set
//         until AeroPart.Repair. OnJointBreak keeps the pairs while a live link to the attachment parent still holds (a secondary
//         tensor release); with the 0.3.0 graph (one PartJoint per part) a break always releases;
//       - the tensor-pair rule is kept: every (part, PartJoint.tensor) pair of attached own parts is ignored without the prune (0.3.0:
//         a tensor on every link);
//       - one log line per spawn: "MC-31 contacts: pairs=n tensorPairs=n buildMs=f" (+ hullPairs / colliders / movablePairs / margin);
//         the A02 gate compares hullPairs with Validation/r030/qa/pairs030.py. No part names or counts are coded here.
//   * Never claims a pair something else already ignores. Wheel colliders (LandingGear) stay native.
//   * On UnitPart.onPartDetached / onParentDetached the part's pairs are released: immediately if the hulls are clear,
//     otherwise once they have separated (restoring an overlapping pair makes PhysX launch the part).
//   * Clearance (all modes but Preview): a jettisoned Canopy and an in-flight bail-out pilot are cleared against every own
//     collider (door: full pass when its ejection collider activates, then bounded re-assert for 3 s; pilot: 3 s window,
//     design.json PALA36HatchEjectClearance); these pairs are never restored (the door is debris destroyed after 10 s).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace PALA36Runtime
{
    public sealed class PALA36Contacts : PALA36Feature
    {
        struct Pair
        {
            public Collider A, B;
            public UnitPart PA, PB;
            public long Key;
        }

        struct CanopyWatch
        {
            /// <summary>The door (Canopy) or bail-out pilot (PilotDismounted) being cleared; the watch ends when it is destroyed.</summary>
            public Component Owner;
            /// <summary>Set for a door: its ejection collider decides when the full pass runs. Null for a bail-out pilot.</summary>
            public Canopy Canopy;
            public float Until;
            public List<Collider> Colliders;
            public List<Collider> Own;
            /// <summary>True once the full door x airframe pass ran after the ejection collider became active.</summary>
            public bool Armed;
            /// <summary>Round-robin position (door index x own count + own index) of the bounded re-assert after arming.</summary>
            public int Cursor;
            /// <summary>Arm at the latest by this time even if the ejection collider stays inactive (native path where the part
            /// itself is the ejected body: Canopy.EjectionSequence then calls CreateRB instead of enabling ejectionCollider).</summary>
            public float ArmBy;
        }

        static readonly AccessTools.FieldRef<Hardpoint, GameObject> HardpointSpawnedPrefab = PALA36Reflect.Field<Hardpoint, GameObject>("spawnedPrefab");
        /// <summary>r015 R2: AeroPart.joints (protected PartJoint[]), read for the (part, tensor) former joint pairs.</summary>
        static readonly AccessTools.FieldRef<AeroPart, PartJoint[]> AeroPartJoints = PALA36Reflect.Field<AeroPart, PartJoint[]>("joints");
        static readonly AccessTools.FieldRef<PilotDismounted, Collider> PilotColliderOf = PALA36Reflect.Field<PilotDismounted, Collider>("pilotCollider");

        List<Pair> pairs = new List<Pair>(1024);
        List<Pair> scratchPairs = new List<Pair>(1024);
        HashSet<long> keys = new HashSet<long>();
        HashSet<long> scratchKeys = new HashSet<long>();
        readonly List<Pair> pending = new List<Pair>(64);
        readonly List<Collider> colliders = new List<Collider>(256);
        readonly List<UnitPart> owners = new List<UnitPart>(256);
        readonly List<bool> movable = new List<bool>(256);
        readonly List<Bounds> bounds = new List<Bounds>(256);
        /// <summary>0.3.0: true for a part's own hull (non-trigger convex MeshCollider of a part in partLookup; not a mount body).</summary>
        readonly List<bool> hull = new List<bool>(256);
        /// <summary>0.3.0: parts released by a break hook (instance ids); left out of the pair set until AeroPart.Repair.</summary>
        readonly HashSet<int> released = new HashSet<int>();
        int hullPairs, movablePairs;
        readonly List<Collider> buffer = new List<Collider>(64);
        readonly HashSet<Collider> seen = new HashSet<Collider>();
        /// <summary>Colliders Collect deliberately leaves out (nested-part, wheel): the census ignores them as well, so a gear
        /// cycle (LandingGear toggles its collider) does not force a full rebuild.</summary>
        readonly HashSet<Collider> excluded = new HashSet<Collider>();
        /// <summary>r015 R2: unordered (part, PartJoint.tensor) pairs of attached own parts (part instance-id keys), paired without the proximity prune.</summary>
        readonly HashSet<long> tensorParts = new HashSet<long>();
        int tensorPairsClaimed;
        readonly HashSet<UnitPart> subscribed = new HashSet<UnitPart>();
        readonly List<UnitPart> subscribedList = new List<UnitPart>();
        readonly List<CanopyWatch> canopies = new List<CanopyWatch>(2);
        readonly Action<UnitPart> detachHandler;

        bool dirty = true;
        string dirtyReason = "spawn";
        float nextCensus;
        int censusCount, censusHash;
        int backstopCursor, pendingCursor;
        int reasserted, rebuilds;
        bool loggedSummary;

        /// <summary>Tracked ignored pairs (state for QA/telemetry).</summary>
        public int PairCount => pairs.Count;
        /// <summary>r015 R2: (part, tensor) part pairs found on the last full pass.</summary>
        public int TensorPartPairCount => tensorParts.Count;
        public int PendingReleaseCount => pending.Count;
        public int ColliderCount => colliders.Count;
        public int ReassertedCount => reasserted;
        public int RebuildCount => rebuilds;
        /// <summary>0.3.0: tracked pairs between two part hulls (the quantity pairs030.py predicts).</summary>
        public int HullPairCount => hullPairs;
        /// <summary>0.3.0: tracked pairs with a moving collider (ramp, cargo mount, door), which skip the prune.</summary>
        public int MovablePairCount => movablePairs;
        /// <summary>0.3.0: parts released by a break hook and not repaired.</summary>
        public int ReleasedPartCount => released.Count;
        /// <summary>0.3.0: the prune margin of the last rebuild (m).</summary>
        public float LastMargin { get; private set; }
        /// <summary>0.3.0: duration of the last full pass (ms).</summary>
        public double LastBuildMs { get; private set; }

        public PALA36Contacts(PALA36AircraftController owner) : base(owner, "ContactExclusion")
        {
            detachHandler = OnPartDetached;
        }

        bool ExclusionOn => owner.Mode == PALA36SimMode.Local && PALA36Plugin.On(PALA36Plugin.ContactExclusion);
        bool ClearanceOn => owner.Mode != PALA36SimMode.Preview && owner.Mode != PALA36SimMode.None;

        public override bool Enabled => ExclusionOn || canopies.Count > 0;

        /// <summary>Request a full pass at the next FixedUpdate (cheap; idempotent).</summary>
        public void MarkDirty(string reason)
        {
            if (!dirty) dirtyReason = reason;
            dirty = true;
        }

        protected internal override void OnModeChanged(PALA36SimMode previous, PALA36SimMode current)
        {
            if (current == PALA36SimMode.Local)
            {
                // SetComplexPhysics postfix: bodies and joints exist now; apply before the next physics step (Tu-160 pattern)
                MarkDirty("complex physics");
                if (ExclusionOn) Rebuild();
                return;
            }
            // Simple physics / preview: parts share one body (or the preview ignores collisions by layer); drop state, idle.
            pairs.Clear(); keys.Clear(); pending.Clear();
            dirty = true; dirtyReason = "complex physics";
        }

        protected override void FixedStep(float dt)
        {
            if (ExclusionOn)
            {
                if (dirty) Rebuild();
                else if (Time.time >= nextCensus) Census();
                Backstop();
                ProcessPending();
            }
            if (canopies.Count > 0) ProcessCanopies();
        }

        // ------------------------------------------------------------------------------------------------------------
        // collection
        // ------------------------------------------------------------------------------------------------------------
        static bool Usable(Collider c) => c != null && c.enabled && c.gameObject.activeInHierarchy;

        static long KeyOf(Collider a, Collider b)
        {
            int x = a.GetInstanceID(), y = b.GetInstanceID();
            if (x > y) { int t = x; x = y; y = t; }
            return ((long)x << 32) | (uint)y;
        }

        static long PartKeyOf(UnitPart a, UnitPart b)
        {
            int x = a.GetInstanceID(), y = b.GetInstanceID();
            if (x > y) { int t = x; x = y; y = t; }
            return ((long)x << 32) | (uint)y;
        }

        /// <summary>r015 R2: the (part, tensor) pairs of the joint graph (MC-36 r060 W: aft body + fin jointed to the keel, tensored on their old carrier).</summary>
        void CollectTensorPairs()
        {
            tensorParts.Clear();
            if (AeroPartJoints == null) return;
            var lookup = Aircraft.partLookup;
            for (int i = 0; i < lookup.Count; i++)
            {
                var ap = lookup[i] as AeroPart;
                if (ap == null || !IsOwnedAttached(ap)) continue;
                var js = AeroPartJoints(ap);
                if (js == null) continue;
                for (int k = 0; k < js.Length; k++)
                {
                    var pj = js[k];
                    if (pj == null || pj.tensor == null || pj.tensor == ap || !IsOwnedAttached(pj.tensor)) continue;
                    tensorParts.Add(PartKeyOf(ap, pj.tensor));
                }
            }
        }

        static bool Near(in Bounds a, in Bounds b, float margin)
        {
            return a.min.x - margin <= b.max.x && b.min.x - margin <= a.max.x
                && a.min.y - margin <= b.max.y && b.min.y - margin <= a.max.y
                && a.min.z - margin <= b.max.z && b.min.z - margin <= a.max.z;
        }

        bool IsOwnedAttached(UnitPart p) => p != null && p.parentUnit == Aircraft && !p.IsDetached();

        /// <summary>0.3.0: the collider's bounds in the aircraft root frame (its local bounds, 8 corners carried by
        /// root.worldToLocal x collider.localToWorld). Mesh / box / sphere / capsule use their own local bounds; anything else falls
        /// back to the world AABB's corners (conservative).</summary>
        static Bounds RootBounds(Collider c, Matrix4x4 worldToRoot)
        {
            Bounds local; bool haveLocal = true;
            switch (c)
            {
                case MeshCollider mc when mc.sharedMesh != null: local = mc.sharedMesh.bounds; break;
                case BoxCollider bc: local = new Bounds(bc.center, bc.size); break;
                case SphereCollider sc: local = new Bounds(sc.center, Vector3.one * (2f * sc.radius)); break;
                case CapsuleCollider cc:
                {
                    var size = Vector3.one * (2f * cc.radius);
                    size[Mathf.Clamp(cc.direction, 0, 2)] = Mathf.Max(cc.height, 2f * cc.radius);
                    local = new Bounds(cc.center, size); break;
                }
                default: local = c.bounds; haveLocal = false; break;
            }
            Matrix4x4 m = haveLocal ? worldToRoot * c.transform.localToWorldMatrix : worldToRoot;
            Vector3 ctr = local.center, ext = local.extents;
            var b = new Bounds(m.MultiplyPoint3x4(ctr - ext), Vector3.zero);
            for (int k = 1; k < 8; k++)
            {
                var corner = new Vector3((k & 1) != 0 ? ext.x : -ext.x, (k & 2) != 0 ? ext.y : -ext.y, (k & 4) != 0 ? ext.z : -ext.z);
                b.Encapsulate(m.MultiplyPoint3x4(ctr + corner));
            }
            return b;
        }

        static bool Finite(in Bounds b) =>
            !(float.IsNaN(b.center.x) || float.IsNaN(b.center.y) || float.IsNaN(b.center.z) || float.IsInfinity(b.extents.x) || float.IsInfinity(b.extents.y) || float.IsInfinity(b.extents.z));

        /// <summary>0.3.0: a part hinged to another body of the aircraft (the cargo ramp's HingeJoint) moves relative to the hold.</summary>
        static bool Hinged(UnitPart part)
        {
            var h = part.GetComponent<HingeJoint>();
            return h != null && h.connectedBody != null && h.connectedBody != part.rb;
        }

        void Collect()
        {
            colliders.Clear(); owners.Clear(); movable.Clear(); bounds.Clear(); hull.Clear(); seen.Clear(); excluded.Clear();
            var a = Aircraft;
            var lookup = a.partLookup;
            if (lookup == null) return;
            worldToRoot = a.transform.worldToLocalMatrix;
            UnitPart rampPart = owner.Parts.Find(PALA36Names.Ramp);
            for (int i = 0; i < lookup.Count; i++)
            {
                var part = lookup[i];
                if (!IsOwnedAttached(part) || released.Contains(part.GetInstanceID())) continue;
                buffer.Clear();
                part.GetComponentsInChildren(true, buffer);
                bool partMoves = part == rampPart || Hinged(part);
                for (int k = 0; k < buffer.Count; k++)
                {
                    var c = buffer[k];
                    if (c == null || !seen.Add(c)) continue;
                    // nested part (collected with its own part) / wheel (stays native): remembered so the census skips them too
                    if (c.GetComponentInParent<UnitPart>(true) != part || c.GetComponentInParent<LandingGear>(true) != null)
                    {
                        excluded.Add(c);
                        continue;
                    }
                    bool moves = partMoves || c.GetComponentInParent<UnitCargo>(true) != null || c.GetComponentInParent<Canopy>(true) != null;
                    Add(c, part, moves, c is MeshCollider mc && mc.convex && !c.isTrigger);
                }
            }
            CollectMountBodies();
            CollectTensorPairs();
        }

        Matrix4x4 worldToRoot = Matrix4x4.identity;

        void Add(Collider c, UnitPart part, bool moves, bool isHull)
        {
            colliders.Add(c); owners.Add(part); movable.Add(moves); hull.Add(isHull);
            bounds.Add(Usable(c) ? RootBounds(c, worldToRoot) : default);
        }

        /// <summary>Mounts with their own body (a radar mount's AeroPart gets CreateRB + CreateJoints in Hardpoint.SpawnMount
        /// and leaves the part hierarchy): found through the private Hardpoint.spawnedPrefab.</summary>
        void CollectMountBodies()
        {
            var wm = Aircraft.weaponManager;
            if (wm == null || wm.hardpointSets == null || HardpointSpawnedPrefab == null) return;
            for (int s = 0; s < wm.hardpointSets.Length; s++)
            {
                var set = wm.hardpointSets[s];
                if (set?.hardpoints == null) continue;
                for (int h = 0; h < set.hardpoints.Count; h++)
                {
                    var hp = set.hardpoints[h];
                    if (hp == null) continue;
                    GameObject go = HardpointSpawnedPrefab(hp);
                    if (go == null) continue;
                    var mountPart = go.GetComponent<UnitPart>();
                    if (mountPart == null || mountPart.rb == null || mountPart.rb == Aircraft.rb) continue;
                    buffer.Clear();
                    go.GetComponentsInChildren(true, buffer);
                    for (int k = 0; k < buffer.Count; k++)
                    {
                        var c = buffer[k];
                        if (c == null || !seen.Add(c)) continue;
                        Add(c, mountPart, false, false);
                    }
                }
            }
        }

        // ------------------------------------------------------------------------------------------------------------
        // full pass (lifecycle triggers only)
        // ------------------------------------------------------------------------------------------------------------
        void Rebuild()
        {
            long t0 = Stopwatch.GetTimestamp();     // no allocation (static)
            dirty = false;
            rebuilds++;
            Collect();
            scratchPairs.Clear(); scratchKeys.Clear();
            int n = colliders.Count, claimedNew = 0, foreign = 0;
            tensorPairsClaimed = 0; hullPairs = 0; movablePairs = 0;
            float margin = PALA36Config.Contacts.PruneMargin;
            LastMargin = margin;
            for (int i = 0; i < n; i++)
            {
                var a = colliders[i];
                if (!Usable(a)) continue;
                var ra = a.attachedRigidbody;
                for (int j = i + 1; j < n; j++)
                {
                    var b = colliders[j];
                    if (!Usable(b)) continue;
                    var rb = b.attachedRigidbody;
                    if (ra == rb) continue;                 // one compound body never collides with itself
                    bool tensorPair = tensorParts.Count > 0 && owners[i] != owners[j] && tensorParts.Contains(PartKeyOf(owners[i], owners[j]));
                    bool anyMoves = movable[i] || movable[j];
                    if (!anyMoves && !tensorPair && (!Finite(bounds[i]) || !Finite(bounds[j]) || !Near(bounds[i], bounds[j], margin))) continue;
                    if (tensorPair) tensorPairsClaimed++;
                    long key = KeyOf(a, b);
                    if (keys.Contains(key))
                    {
                        if (!Physics.GetIgnoreCollision(a, b)) { Physics.IgnoreCollision(a, b, true); reasserted++; }
                    }
                    else if (Physics.GetIgnoreCollision(a, b)) { foreign++; continue; } // someone else's pair: never claim it
                    else { Physics.IgnoreCollision(a, b, true); claimedNew++; }
                    if (scratchKeys.Add(key))
                    {
                        scratchPairs.Add(new Pair { A = a, B = b, PA = owners[i], PB = owners[j], Key = key });
                        if (hull[i] && hull[j]) hullPairs++;
                        if (anyMoves) movablePairs++;
                    }
                }
            }
            // pairs we held that are no longer wanted (mount removed, part repaired elsewhere...): release like a detach
            for (int i = 0; i < pairs.Count; i++)
            {
                var p = pairs[i];
                if (!scratchKeys.Contains(p.Key)) QueueRelease(p);
            }
            var t = pairs; pairs = scratchPairs; scratchPairs = t; scratchPairs.Clear();
            var tk = keys; keys = scratchKeys; scratchKeys = tk; scratchKeys.Clear();
            SubscribeDetach();
            TakeCensus(out censusCount, out censusHash);
            nextCensus = Time.time + PALA36Config.Contacts.CensusInterval;
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            LastBuildMs = ms;
            if (!loggedSummary)
            {
                // once per spawn (one PALA36Contacts per aircraft instance); exact prefix parsed by the QA (INTERFACE-030 section 11)
                loggedSummary = true;
                var ic = System.Globalization.CultureInfo.InvariantCulture;
                PALA36Plugin.Log?.LogInfo("MC-31 contacts: pairs=" + pairs.Count + " tensorPairs=" + tensorParts.Count + " buildMs=" + ms.ToString("F2", ic)
                    + " hullPairs=" + hullPairs + " colliders=" + n + " movablePairs=" + movablePairs + " margin=" + margin.ToString("0.###", ic));
            }
            bool verbose = PALA36Plugin.VerboseLogging != null && PALA36Plugin.VerboseLogging.Value;
            if (!verbose) return;   // the detail message is only built when it will be logged
            PALA36Log.Verbose($"contact exclusion on {owner.DisplayName}: {pairs.Count} pairs ({claimedNew} new, {foreign} foreign skipped, {tensorPairsClaimed} on {tensorParts.Count} tensor part pairs, " +
                              $"{hullPairs} hull pairs, {movablePairs} moving) over {n} colliders, margin {margin:0.###} m (root frame), {released.Count} released parts, {ms:F2} ms (trigger: {dirtyReason}).");
        }

        void SubscribeDetach()
        {
            var lookup = Aircraft.partLookup;
            if (lookup == null) return;
            for (int i = 0; i < lookup.Count; i++)
            {
                var p = lookup[i];
                if (p == null || p.parentUnit != Aircraft || !subscribed.Add(p)) continue;
                p.OnDetach += detachHandler;               // 0.35: runs for a break and for a parent that goes
                subscribedList.Add(p);
            }
        }

        void UnsubscribeDetach()
        {
            for (int i = 0; i < subscribedList.Count; i++)
            {
                var p = subscribedList[i];
                if (p == null) continue;
                p.OnDetach -= detachHandler;
            }
            subscribedList.Clear(); subscribed.Clear();
        }

        /// <summary>Cheap signature of the own collider set: count and enabled-weighted instance-id sum over the same colliders
        /// Collect pairs (parts minus the excluded nested-part / wheel colliders, plus the mount bodies). New colliders are
        /// counted, so they trigger a rebuild.</summary>
        void TakeCensus(out int count, out int hash)
        {
            count = 0; hash = 17;
            var lookup = Aircraft.partLookup;
            if (lookup == null) return;
            for (int i = 0; i < lookup.Count; i++)
            {
                var part = lookup[i];
                if (!IsOwnedAttached(part)) continue;
                buffer.Clear();
                part.GetComponentsInChildren(true, buffer);
                for (int k = 0; k < buffer.Count; k++)
                {
                    var c = buffer[k];
                    if (c == null || excluded.Contains(c)) continue;
                    count++;
                    unchecked { hash = hash * 31 + (Usable(c) ? c.GetInstanceID() : ~c.GetInstanceID()); }
                }
            }
            // mount bodies (radar mounts with their own rigidbody, outside the part hierarchy)
            var wm = Aircraft.weaponManager;
            if (wm == null || wm.hardpointSets == null || HardpointSpawnedPrefab == null) return;
            for (int s = 0; s < wm.hardpointSets.Length; s++)
            {
                var set = wm.hardpointSets[s];
                if (set?.hardpoints == null) continue;
                for (int h = 0; h < set.hardpoints.Count; h++)
                {
                    var hp = set.hardpoints[h];
                    GameObject go = hp != null ? HardpointSpawnedPrefab(hp) : null;
                    if (go == null) continue;
                    var mountPart = go.GetComponent<UnitPart>();
                    if (mountPart == null || mountPart.rb == null || mountPart.rb == Aircraft.rb) continue;
                    count++;
                    unchecked { hash = hash * 31 + go.GetInstanceID(); }
                }
            }
        }

        void Census()
        {
            nextCensus = Time.time + PALA36Config.Contacts.CensusInterval;
            TakeCensus(out int count, out int hash);
            if (count != censusCount || hash != censusHash) MarkDirty("collider set changed");
        }

        // ------------------------------------------------------------------------------------------------------------
        // per-step bounded work
        // ------------------------------------------------------------------------------------------------------------
        void Backstop()
        {
            int count = pairs.Count;
            if (count == 0) return;
            int steps = Math.Min(PALA36Config.Contacts.BackstopPairsPerStep, count);
            for (int s = 0; s < steps; s++)
            {
                if (backstopCursor >= count) backstopCursor = 0;
                var p = pairs[backstopCursor++];
                if (p.A == null || p.B == null) { MarkDirty("collider destroyed"); continue; }
                if (!Usable(p.A) || !Usable(p.B)) continue;
                if (!Physics.GetIgnoreCollision(p.A, p.B))
                {
                    Physics.IgnoreCollision(p.A, p.B, true);
                    reasserted++;
                }
            }
        }

        void OnPartDetached(UnitPart part) => ReleasePart(part, "detach event");

        /// <summary>0.3.0: release every tracked pair of the part (break hooks and detach events; idempotent). Pairs whose colliders still
        /// overlap stay ignored until they separate (pending); the part stays out of the pair set until AeroPart.Repair.</summary>
        internal void ReleasePart(UnitPart part, string why)
        {
            try
            {
                if (part == null || part.parentUnit != Aircraft) return;
                released.Add(part.GetInstanceID());
                if (pairs.Count == 0) return;
                // one compaction pass (O(pairs)) instead of RemoveAt per pair: cascading breaks raise this for many parts
                int write = 0, count = pairs.Count;
                for (int read = 0; read < count; read++)
                {
                    var p = pairs[read];
                    if (p.PA == part || p.PB == part)
                    {
                        keys.Remove(p.Key);
                        QueueRelease(p);
                        continue;
                    }
                    if (write != read) pairs[write] = p;
                    write++;
                }
                if (write < count) pairs.RemoveRange(write, count - write);
                backstopCursor = 0;
            }
            catch (Exception e) { PALA36Log.WarnOnce("contacts:detach", "release (" + why + ") failed: " + e.Message); }
        }

        /// <summary>0.3.0: OnJointBreak keeps the pairs when the broken joint was a link released by its tensor (break force zeroed)
        /// while another live link to the attachment parent still carries a positive rating (TU160Runtime.cs SecondaryRelease).</summary>
        internal void OnJointBreak(UnitPart part)
        {
            if (part == null || part.parentUnit != Aircraft) return;
            if (part is AeroPart ap && AeroPartJoints != null)
            {
                var js = AeroPartJoints(ap);
                if (js != null && js.Length > 1)
                {
                    bool releasedByTensor = false, parentHolds = false;
                    var parent = AttachParent(part);
                    for (int k = 0; k < js.Length; k++)
                    {
                        var pj = js[k]; var j = pj != null ? pj.joint : null;
                        if (j == null) continue;
                        if (pj.tensor != null && !(j.breakForce > 0f)) releasedByTensor = true;
                        if (parent != null && pj.connectedPart == parent && j.breakForce > 0f && j.breakTorque > 0f) parentHolds = true;
                    }
                    if (releasedByTensor && parentHolds) return;
                }
            }
            ReleasePart(part, "joint break");
        }

        /// <summary>UnitPart.attachInfo.parentPart (protected; reflected once, logged once when missing).</summary>
        static System.Reflection.FieldInfo attachInfoField, parentPartField;
        static UnitPart AttachParent(UnitPart part)
        {
            try
            {
                if (attachInfoField == null) attachInfoField = PALA36Reflect.FieldInfo(typeof(UnitPart), "attachInfo");
                var ai = attachInfoField != null ? attachInfoField.GetValue(part) : null;
                if (ai == null) return null;
                if (parentPartField == null) parentPartField = PALA36Reflect.FieldInfo(ai.GetType(), "ParentPart");
                return parentPartField != null ? parentPartField.GetValue(ai) as UnitPart : null;
            }
            catch { return null; }
        }

        /// <summary>0.3.0: AeroPart.Repair: the part may pair again; full pass at the next step.</summary>
        internal void OnPartRepaired(UnitPart part)
        {
            if (part != null) released.Remove(part.GetInstanceID());
            MarkDirty("part repaired");
        }

        /// <summary>Restore a released pair: at once if both colliders are usable and clear, later (pending) if they still
        /// overlap. A pair with an inactive or disabled collider is dropped WITHOUT a Physics call: Unity refuses
        /// IgnoreCollision on inactive colliders (error log), and PhysX already lost the flag when the collider was deactivated
        /// (fired cargo, despawn).</summary>
        void QueueRelease(Pair p)
        {
            if (p.A == null || p.B == null || !Usable(p.A) || !Usable(p.B)) return;
            if (!Near(p.A.bounds, p.B.bounds, PALA36Config.Contacts.ReleaseMargin)) Physics.IgnoreCollision(p.A, p.B, false);
            else pending.Add(p);
        }

        void ProcessPending()
        {
            int count = pending.Count;
            if (count == 0) return;
            int steps = Math.Min(PALA36Config.Contacts.ReleaseChecksPerStep, count);
            for (int s = 0; s < steps && pending.Count > 0; s++)
            {
                if (pendingCursor >= pending.Count) pendingCursor = 0;
                var p = pending[pendingCursor];
                if (p.A == null || p.B == null || !Usable(p.A) || !Usable(p.B)) { pending.RemoveAt(pendingCursor); continue; }   // flag already gone natively
                if (!Near(p.A.bounds, p.B.bounds, PALA36Config.Contacts.ReleaseMargin))
                {
                    Physics.IgnoreCollision(p.A, p.B, false);
                    pending.RemoveAt(pendingCursor);
                }
                else pendingCursor++;
            }
        }

        protected override void RestoreNative()
        {
            UnsubscribeDetach();
            ReleaseTracked();
            canopies.Clear();
            released.Clear();
        }

        /// <summary>Restore every tracked pair whose colliders are clear; overlapping ones stay ignored (restoring them makes
        /// PhysX launch the part).</summary>
        void ReleaseTracked()
        {
            int kept = 0;
            for (int i = 0; i < pairs.Count; i++) { if (!TryRestore(pairs[i])) kept++; }
            for (int i = 0; i < pending.Count; i++) { if (!TryRestore(pending[i])) kept++; }
            pairs.Clear(); keys.Clear(); pending.Clear();
            dirty = true; dirtyReason = "switch";
            if (kept > 0) PALA36Log.Verbose($"{owner.DisplayName}: {kept} overlapping pairs left ignored on release.");
        }

        /// <summary>Config switch toggled at runtime: release the pairs when turned off, rebuild when turned on.</summary>
        public void ApplySwitch()
        {
            if (Failed) return;
            if (!PALA36Plugin.On(PALA36Plugin.ContactExclusion)) ReleaseTracked();
            else MarkDirty("switch on");
        }

        static bool TryRestore(Pair p)
        {
            if (p.A == null || p.B == null || !Usable(p.A) || !Usable(p.B)) return true;   // inactive: no Physics call (see QueueRelease)
            if (Near(p.A.bounds, p.B.bounds, PALA36Config.Contacts.ReleaseMargin)) return false;
            Physics.IgnoreCollision(p.A, p.B, false);
            return true;
        }

        // ------------------------------------------------------------------------------------------------------------
        // door / canopy and bail-out clearance (PALA36HatchEjectClearance)
        // ------------------------------------------------------------------------------------------------------------
        /// <summary>Every collider of the own airframe (any mode; allocates - lifecycle events only). Wheels included: a
        /// jettisoned door must not hit them either.</summary>
        List<Collider> CollectOwnForClearance()
        {
            var list = new List<Collider>(128);
            var set = new HashSet<Collider>();
            var lookup = Aircraft.partLookup;
            if (lookup != null)
            {
                for (int i = 0; i < lookup.Count; i++)
                {
                    var part = lookup[i];
                    if (!IsOwnedAttached(part)) continue;
                    buffer.Clear();
                    part.GetComponentsInChildren(true, buffer);
                    for (int k = 0; k < buffer.Count; k++) if (buffer[k] != null && set.Add(buffer[k])) list.Add(buffer[k]);
                }
            }
            buffer.Clear();
            Aircraft.GetComponentsInChildren(true, buffer);   // root and anything still parented to it (simple physics)
            for (int k = 0; k < buffer.Count; k++) if (buffer[k] != null && set.Add(buffer[k])) list.Add(buffer[k]);
            return list;
        }

        static void AddColliders(Component root, List<Collider> into, HashSet<Collider> set)
        {
            if (root == null) return;
            var tmp = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < tmp.Length; i++) if (tmp[i] != null && set.Add(tmp[i])) into.Add(tmp[i]);
        }

        static int IgnoreAll(List<Collider> mine, List<Collider> own)
        {
            int n = 0;
            for (int i = 0; i < mine.Count; i++)
            {
                var c = mine[i];
                if (!Usable(c)) continue;
                for (int j = 0; j < own.Count; j++)
                {
                    var o = own[j];
                    if (o == c || !Usable(o)) continue;
                    if (!Physics.GetIgnoreCollision(c, o)) { Physics.IgnoreCollision(c, o, true); n++; }
                }
            }
            return n;
        }

        /// <summary>Canopy.Eject prefix: clear the door's colliders against the own airframe now and for the next few steps
        /// (native enables Canopy.ejectionCollider one FixedUpdate later, after a UniTask yield; this controller's FixedUpdate
        /// runs after that continuation and before the step's physics).</summary>
        internal void OnCanopyEject(Canopy canopy)
        {
            if (canopy == null || !ClearanceOn || !PALA36Plugin.On(PALA36Plugin.HatchEjectClearance)) return;
            var mine = new List<Collider>(8);
            var set = new HashSet<Collider>();
            if (canopy.ejectionCollider != null && set.Add(canopy.ejectionCollider)) mine.Add(canopy.ejectionCollider);
            AddColliders(canopy.ejectionTransform, mine, set);
            AddColliders(canopy, mine, set);
            var own = CollectOwnForClearance();
            own.RemoveAll(set.Contains);
            int n = IgnoreAll(mine, own);
            canopies.Add(new CanopyWatch
            {
                Owner = canopy, Canopy = canopy, Colliders = mine, Own = own,
                Until = Time.time + PALA36Config.Contacts.CanopyClearanceWindow,
                ArmBy = Time.time + PALA36Config.Contacts.CanopyArmMaxDelay,
            });
            PALA36Log.Verbose($"{owner.DisplayName}: door {canopy.name} jettison clearance armed ({mine.Count} door colliders x {own.Count} own, {n} pairs now).");
        }

        /// <summary>Per step: one full door x airframe pass as soon as the ejection collider is active (native Canopy enables it
        /// and adds the door rigidbody one FixedUpdate after Eject), then a bounded round-robin re-assert of
        /// BackstopPairsPerStep pairs (PhysX may drop a flag when the collider gets its new body) until the window ends.</summary>
        void ProcessCanopies()
        {
            float now = Time.time;
            for (int i = canopies.Count - 1; i >= 0; i--)
            {
                var w = canopies[i];
                if (w.Owner == null || now > w.Until) { canopies.RemoveAt(i); continue; }
                if (!w.Armed)
                {
                    var ec = w.Canopy != null ? w.Canopy.ejectionCollider : null;
                    if (ec != null && !Usable(ec) && now < w.ArmBy) continue;   // not released yet: the Eject-time pass still holds
                    IgnoreAll(w.Colliders, w.Own);
                    w.Armed = true;
                    w.Cursor = 0;
                    canopies[i] = w;
                    continue;
                }
                int ownCount = w.Own.Count, total = w.Colliders.Count * ownCount;
                if (total == 0) continue;
                int steps = Math.Min(PALA36Config.Contacts.BackstopPairsPerStep, total);
                for (int s = 0; s < steps; s++)
                {
                    if (w.Cursor >= total) w.Cursor = 0;
                    var c = w.Colliders[w.Cursor / ownCount];
                    var o = w.Own[w.Cursor % ownCount];
                    w.Cursor++;
                    if (c == o || !Usable(c) || !Usable(o)) continue;
                    if (!Physics.GetIgnoreCollision(c, o)) Physics.IgnoreCollision(c, o, true);
                }
                canopies[i] = w;
            }
        }

        /// <summary>PilotDismounted.SetCollidable(true) postfix for an in-flight bail-out from an PALA-36 (no ejection seats:
        /// design.json crew_cockpit.pilots[].ejectionSeat null; exits Left / Right).</summary>
        internal void OnBailOutCollidable(PilotDismounted pilot)
        {
            if (pilot == null || !ClearanceOn || !PALA36Plugin.On(PALA36Plugin.BailOutClearance)) return;
            if (Aircraft.radarAlt <= PALA36Config.Contacts.BailOutMinRadarAlt) return;   // ground bail-out stays native
            var mine = new List<Collider>(4);
            var set = new HashSet<Collider>();
            var pc = PilotColliderOf != null ? PilotColliderOf(pilot) : null;
            if (pc != null && set.Add(pc)) mine.Add(pc);
            AddColliders(pilot, mine, set);
            var own = CollectOwnForClearance();
            int n = IgnoreAll(mine, own);
            // keep re-asserting for BailOutClearanceWindow (design.json PALA36HatchEjectClearance: "for 3 s after an in-flight
            // bail-out"), bounded per step like the door watch
            canopies.Add(new CanopyWatch
            {
                Owner = pilot, Canopy = null, Colliders = mine, Own = own, Armed = true,
                Until = Time.time + PALA36Config.Contacts.BailOutClearanceWindow,
            });
            PALA36Log.Verbose($"{owner.DisplayName}: bail-out clearance for pilot {pilot.pilotNumber}: {n} pairs, watched {PALA36Config.Contacts.BailOutClearanceWindow:F0} s.");
        }
    }

    // ---- patches ------------------------------------------------------------------------------------------------------

    /// <summary>Canopy.Eject (public, void): arm the door clearance for PALA-36 doors (Tu-160 CanopyEjectPatch pattern).</summary>
    [HarmonyPatch(typeof(Canopy), nameof(Canopy.Eject))]
    static class PALA36Patch_CanopyEject
    {
        // Always applied: the HatchEjectClearance switch is read in the body (OnCanopyEject), so it can be turned on in game.
        static bool Prepare() => true;

        static void Prefix(Canopy __instance)
        {
            try
            {
                if (!PALA36Plugin.On(PALA36Plugin.HatchEjectClearance)) return;
                if (__instance == null || __instance.attachedPart == null) return;
                if (!(__instance.attachedPart.parentUnit is Aircraft a) || !PALA36Plugin.IsOwned(a)) return;
                PALA36AircraftController.Get(a)?.Contacts?.OnCanopyEject(__instance);
            }
            catch (Exception e) { PALA36Log.WarnOnce("clearance:canopy", "door clearance skipped (native jettison continues): " + e.Message); }
        }
    }

    /// <summary>0.3.0 release hooks (TU160Runtime.cs :850-856 pattern): a part that breaks, fragments, detaches or leaves the unit
    /// releases its contact pairs before native code moves it (overlap-safe deferred restore). Gated to owned aircraft.</summary>
    static class PALA36ContactRelease
    {
        internal static PALA36Contacts For(UnitPart part)
        {
            if (part == null || !(part.parentUnit is Aircraft a) || !PALA36Plugin.IsOwned(a)) return null;
            return PALA36AircraftController.Get(a)?.Contacts;
        }
    }

    [HarmonyPatch(typeof(UnitPart), "OnJointBreak")]
    static class PALA36Patch_ContactsJointBreak
    {
        static void Prefix(UnitPart __instance)
        {
            try { PALA36ContactRelease.For(__instance)?.OnJointBreak(__instance); }
            catch (Exception e) { PALA36Log.WarnOnce("contacts:hook:joint", "joint-break release skipped: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.SpawnFragments))]
    static class PALA36Patch_ContactsFragments
    {
        static void Prefix(UnitPart __instance)
        {
            try { PALA36ContactRelease.For(__instance)?.ReleasePart(__instance, "fragments"); }
            catch (Exception e) { PALA36Log.WarnOnce("contacts:hook:frag", "fragment release skipped: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.Break))]
    static class PALA36Patch_ContactsDetach
    {
        static void Prefix(UnitPart __instance)
        {
            try { PALA36ContactRelease.For(__instance)?.ReleasePart(__instance, "detach"); }
            catch (Exception e) { PALA36Log.WarnOnce("contacts:hook:detach", "detach release skipped: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.RemoveFromUnit))]
    static class PALA36Patch_ContactsRemove
    {
        static void Prefix(UnitPart __instance)
        {
            try { PALA36ContactRelease.For(__instance)?.ReleasePart(__instance, "removed from unit"); }
            catch (Exception e) { PALA36Log.WarnOnce("contacts:hook:remove", "removal release skipped: " + e.Message); }
        }
    }

    /// <summary>PilotDismounted.SetCollidable(bool) (public): clear an in-flight bail-out against the own airframe.</summary>
    [HarmonyPatch(typeof(PilotDismounted), nameof(PilotDismounted.SetCollidable))]
    static class PALA36Patch_PilotSetCollidable
    {
        // Always applied: the BailOutClearance switch is read in the body, so it can be turned on in game.
        static bool Prepare() => true;

        static void Postfix(PilotDismounted __instance, bool enabled)
        {
            if (!enabled || __instance == null || !PALA36Plugin.On(PALA36Plugin.BailOutClearance)) return;
            try
            {
                var cockpit = __instance.cockpitPart;
                if (cockpit == null || !(cockpit.parentUnit is Aircraft a) || !PALA36Plugin.IsOwned(a)) return;
                PALA36AircraftController.Get(a)?.Contacts?.OnBailOutCollidable(__instance);
            }
            catch (Exception e) { PALA36Log.WarnOnce("clearance:bailout", "bail-out clearance skipped: " + e.Message); }
        }
    }
}
