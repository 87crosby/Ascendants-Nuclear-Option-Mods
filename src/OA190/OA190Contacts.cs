// OA190Contacts: own-part contact exclusion and door / bail-out clearance (ported from the Tu-160 runtime pattern,
// TU160Runtime.cs TU160ContactExclusion + CanopyEjectPatch, and made incremental per skill runtime-companion.md).
//
// Why: native PartJoint (AeroPart.CreateJoints, enableCollision = false) suppresses contacts only between directly jointed
// bodies. In complex physics every OA-190 part is its own Rigidbody, so neighbouring hulls that touch but are not jointed
// (fuselage sections, wing panels and fillets, mount colliders, the prop-disc strike trigger against the own cowl) fight each other. design.json runtime.components.OA190ContactExclusion / OA190HatchEjectClearance.
//
// How (per skill runtime-companion.md "Manage collision-ignore pairs"):
//   * Local complex physics only. In simple physics (remote copies) all parts share the root body, so there are no own
//     contacts: the feature idles and keeps no state (restore once, then idle).
//   * Full pass only on lifecycle triggers (complex physics start, loadout change, rearm, AeroPart.Repair, census change);
//     between triggers a census every 2 s compares the own collider set, and a bounded backstop re-asserts 256 tracked pairs
//     per step (PhysX drops ignore flags when a collider is re-enabled or gets a new body).
//   * Pairs are pruned by ROOT-FRAME AABB proximity (0.1 m; OA190Aabb, generic for any part set) except for colliders that move
//     relative to the airframe (mounts, the canopy), which pair with every hull. Detached parts are released by world bounds.
//   * Never claims a pair something else already ignores. Wheel colliders (LandingGear) stay native.
//   * On UnitPart.onPartDetached / onParentDetached the part's pairs are released: immediately if the hulls are clear,
//     otherwise once they have separated (restoring an overlapping pair makes PhysX launch the part).
//   * Clearance (all modes but Preview): a jettisoned Canopy and an in-flight bail-out pilot are cleared against every own
//     collider (door: full pass when its ejection collider activates, then bounded re-assert for 3 s; pilot: 3 s window,
//     design.json OA190HatchEjectClearance); these pairs are never restored (the door is debris destroyed after 10 s).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace OA190Runtime
{
    public sealed class OA190Contacts : OA190Feature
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

        static readonly AccessTools.FieldRef<Hardpoint, GameObject> HardpointSpawnedPrefab = OA190Reflect.Field<Hardpoint, GameObject>("spawnedPrefab");
        static readonly AccessTools.FieldRef<PilotDismounted, Collider> PilotColliderOf = OA190Reflect.Field<PilotDismounted, Collider>("pilotCollider");

        List<Pair> pairs = new List<Pair>(1024);
        List<Pair> scratchPairs = new List<Pair>(1024);
        HashSet<long> keys = new HashSet<long>();
        HashSet<long> scratchKeys = new HashSet<long>();
        readonly List<Pair> pending = new List<Pair>(64);
        readonly List<Collider> colliders = new List<Collider>(256);
        readonly List<UnitPart> owners = new List<UnitPart>(256);
        readonly List<bool> movable = new List<bool>(256);
        /// <summary>Root-frame AABB of each collected collider (b1: pruning in the aircraft root frame, so a banked or pitched
        /// aircraft does not inflate world AABBs and pair distant hulls).</summary>
        readonly List<OA190Aabb> bounds = new List<OA190Aabb>(256);
        readonly float[] matrixScratch = new float[12];
        readonly List<Collider> buffer = new List<Collider>(64);
        readonly HashSet<Collider> seen = new HashSet<Collider>();
        /// <summary>Colliders Collect deliberately leaves out (nested-part, wheel): the census ignores them as well, so a gear
        /// cycle (LandingGear toggles its collider) does not force a full rebuild.</summary>
        readonly HashSet<Collider> excluded = new HashSet<Collider>();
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
        public int PendingReleaseCount => pending.Count;
        public int ColliderCount => colliders.Count;
        public int ReassertedCount => reasserted;
        public int RebuildCount => rebuilds;

        public OA190Contacts(OA190AircraftController owner) : base(owner, "ContactExclusion")
        {
            detachHandler = OnPartDetached;
        }

        bool ExclusionOn => owner.Mode == OA190SimMode.Local && OA190Plugin.On(OA190Plugin.ContactExclusion);
        bool ClearanceOn => owner.Mode != OA190SimMode.Preview && owner.Mode != OA190SimMode.None;

        public override bool Enabled => ExclusionOn || canopies.Count > 0;

        /// <summary>Request a full pass at the next FixedUpdate (cheap; idempotent).</summary>
        public void MarkDirty(string reason)
        {
            if (!dirty) dirtyReason = reason;
            dirty = true;
        }

        protected internal override void OnModeChanged(OA190SimMode previous, OA190SimMode current)
        {
            if (current == OA190SimMode.Local)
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

        static bool Near(in Bounds a, in Bounds b, float margin)
        {
            return a.min.x - margin <= b.max.x && b.min.x - margin <= a.max.x
                && a.min.y - margin <= b.max.y && b.min.y - margin <= a.max.y
                && a.min.z - margin <= b.max.z && b.min.z - margin <= a.max.z;
        }

        /// <summary>The collider's AABB in the aircraft root frame, from its local shape (box / sphere / capsule / mesh bounds) mapped
        /// by root.worldToLocal x collider.localToWorld (OA190Aabb.FromLocalBox, exact for the 8 local corners); other collider types
        /// use their world bounds mapped the same way.</summary>
        OA190Aabb RootBox(Collider c)
        {
            var root = Aircraft != null ? Aircraft.transform : null;
            if (root == null) return OA190Aabb.Empty;
            Vector3 min, max;
            Matrix4x4 m;
            switch (c)
            {
                case BoxCollider b: min = b.center - b.size * 0.5f; max = b.center + b.size * 0.5f; m = root.worldToLocalMatrix * c.transform.localToWorldMatrix; break;
                case SphereCollider sp: { var r = new Vector3(sp.radius, sp.radius, sp.radius); min = sp.center - r; max = sp.center + r; m = root.worldToLocalMatrix * c.transform.localToWorldMatrix; break; }
                case CapsuleCollider cap:
                {
                    var e = new Vector3(cap.radius, cap.radius, cap.radius);
                    float h = Mathf.Max(cap.height * 0.5f, cap.radius);
                    if (cap.direction == 0) e.x = h; else if (cap.direction == 1) e.y = h; else e.z = h;
                    min = cap.center - e; max = cap.center + e; m = root.worldToLocalMatrix * c.transform.localToWorldMatrix; break;
                }
                case MeshCollider mc when mc.sharedMesh != null: { var mb = mc.sharedMesh.bounds; min = mb.min; max = mb.max; m = root.worldToLocalMatrix * c.transform.localToWorldMatrix; break; }
                default: { var wb = c.bounds; min = wb.min; max = wb.max; m = root.worldToLocalMatrix; break; }
            }
            var a = matrixScratch;
            a[0] = m.m00; a[1] = m.m01; a[2] = m.m02; a[3] = m.m03;
            a[4] = m.m10; a[5] = m.m11; a[6] = m.m12; a[7] = m.m13;
            a[8] = m.m20; a[9] = m.m21; a[10] = m.m22; a[11] = m.m23;
            return OA190Aabb.FromLocalBox(min.x, min.y, min.z, max.x, max.y, max.z, a);
        }

        bool IsOwnedAttached(UnitPart p) => p != null && p.parentUnit == Aircraft && !p.IsDetached();

        void Collect()
        {
            colliders.Clear(); owners.Clear(); movable.Clear(); bounds.Clear(); seen.Clear(); excluded.Clear();
            var a = Aircraft;
            var lookup = a.partLookup;
            if (lookup == null) return;
            // OA-190: no hinged part carries colliders that move relative to the airframe except the canopy (Canopy) and mounts
            // (MountedCargo), which pair with every hull below.
            for (int i = 0; i < lookup.Count; i++)
            {
                var part = lookup[i];
                if (!IsOwnedAttached(part)) continue;
                buffer.Clear();
                part.GetComponentsInChildren(true, buffer);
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
                    bool moves = c.GetComponentInParent<UnitCargo>(true) != null || c.GetComponentInParent<Canopy>(true) != null;
                    Add(c, part, moves);
                }
            }
            CollectMountBodies();
        }

        void Add(Collider c, UnitPart part, bool moves)
        {
            colliders.Add(c); owners.Add(part); movable.Add(moves);
            bounds.Add(Usable(c) ? RootBox(c) : OA190Aabb.Empty);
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
                        Add(c, mountPart, false);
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
                    if (!movable[i] && !movable[j] && !OA190Aabb.Near(bounds[i], bounds[j], OA190Config.Contacts.PruneMargin)) continue;
                    long key = KeyOf(a, b);
                    if (keys.Contains(key))
                    {
                        if (!Physics.GetIgnoreCollision(a, b)) { Physics.IgnoreCollision(a, b, true); reasserted++; }
                    }
                    else if (Physics.GetIgnoreCollision(a, b)) { foreign++; continue; } // someone else's pair: never claim it
                    else { Physics.IgnoreCollision(a, b, true); claimedNew++; }
                    if (scratchKeys.Add(key)) scratchPairs.Add(new Pair { A = a, B = b, PA = owners[i], PB = owners[j], Key = key });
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
            nextCensus = Time.time + OA190Config.Contacts.CensusInterval;
            bool verbose = OA190Plugin.VerboseLogging != null && OA190Plugin.VerboseLogging.Value;
            if (loggedSummary && !verbose) return;   // the message is only built when it will be logged
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            string msg = $"contact exclusion on {owner.DisplayName}: {pairs.Count} pairs ({claimedNew} new, {foreign} foreign skipped) over {n} colliders, " +
                         $"{ms:F2} ms (trigger: {dirtyReason}).";
            if (!loggedSummary) { loggedSummary = true; OA190Log.Info(msg); }
            else OA190Log.Verbose(msg);
        }

        void SubscribeDetach()
        {
            var lookup = Aircraft.partLookup;
            if (lookup == null) return;
            for (int i = 0; i < lookup.Count; i++)
            {
                var p = lookup[i];
                if (p == null || p.parentUnit != Aircraft || !subscribed.Add(p)) continue;
                p.OnDetach += detachHandler;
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
            nextCensus = Time.time + OA190Config.Contacts.CensusInterval;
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
            int steps = Math.Min(OA190Config.Contacts.BackstopPairsPerStep, count);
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

        void OnPartDetached(UnitPart part)
        {
            try
            {
                if (part == null || pairs.Count == 0) return;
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
            catch (Exception e) { OA190Log.WarnOnce("contacts:detach", "detach release failed: " + e.Message); }
        }

        /// <summary>Restore a released pair: at once if both colliders are usable and clear, later (pending) if they still
        /// overlap. A pair with an inactive or disabled collider is dropped WITHOUT a Physics call: Unity refuses
        /// IgnoreCollision on inactive colliders (error log), and PhysX already lost the flag when the collider was deactivated
        /// (fired cargo, despawn).</summary>
        void QueueRelease(Pair p)
        {
            if (p.A == null || p.B == null || !Usable(p.A) || !Usable(p.B)) return;
            if (!Near(p.A.bounds, p.B.bounds, OA190Config.Contacts.ReleaseMargin)) Physics.IgnoreCollision(p.A, p.B, false);
            else pending.Add(p);
        }

        void ProcessPending()
        {
            int count = pending.Count;
            if (count == 0) return;
            int steps = Math.Min(OA190Config.Contacts.ReleaseChecksPerStep, count);
            for (int s = 0; s < steps && pending.Count > 0; s++)
            {
                if (pendingCursor >= pending.Count) pendingCursor = 0;
                var p = pending[pendingCursor];
                if (p.A == null || p.B == null || !Usable(p.A) || !Usable(p.B)) { pending.RemoveAt(pendingCursor); continue; }   // flag already gone natively
                if (!Near(p.A.bounds, p.B.bounds, OA190Config.Contacts.ReleaseMargin))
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
            if (kept > 0) OA190Log.Verbose($"{owner.DisplayName}: {kept} overlapping pairs left ignored on release.");
        }

        /// <summary>Config switch toggled at runtime: release the pairs when turned off, rebuild when turned on.</summary>
        public void ApplySwitch()
        {
            if (Failed) return;
            if (!OA190Plugin.On(OA190Plugin.ContactExclusion)) ReleaseTracked();
            else MarkDirty("switch on");
        }

        static bool TryRestore(Pair p)
        {
            if (p.A == null || p.B == null || !Usable(p.A) || !Usable(p.B)) return true;   // inactive: no Physics call (see QueueRelease)
            if (Near(p.A.bounds, p.B.bounds, OA190Config.Contacts.ReleaseMargin)) return false;
            Physics.IgnoreCollision(p.A, p.B, false);
            return true;
        }

        // ------------------------------------------------------------------------------------------------------------
        // door / canopy and bail-out clearance (OA190HatchEjectClearance)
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
            if (canopy == null || !ClearanceOn || !OA190Plugin.On(OA190Plugin.HatchEjectClearance)) return;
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
                Until = Time.time + OA190Config.Contacts.CanopyClearanceWindow,
                ArmBy = Time.time + OA190Config.Contacts.CanopyArmMaxDelay,
            });
            OA190Log.Verbose($"{owner.DisplayName}: door {canopy.name} jettison clearance armed ({mine.Count} door colliders x {own.Count} own, {n} pairs now).");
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
                int steps = Math.Min(OA190Config.Contacts.BackstopPairsPerStep, total);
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

        /// <summary>PilotDismounted.SetCollidable(true) postfix for an in-flight bail-out from an OA-190 (no ejection seats:
        /// design.json crew_cockpit.pilots[].ejectionSeat null; exits Left / Right).</summary>
        internal void OnBailOutCollidable(PilotDismounted pilot)
        {
            if (pilot == null || !ClearanceOn || !OA190Plugin.On(OA190Plugin.BailOutClearance)) return;
            if (Aircraft.radarAlt <= OA190Config.Contacts.BailOutMinRadarAlt) return;   // ground bail-out stays native
            var mine = new List<Collider>(4);
            var set = new HashSet<Collider>();
            var pc = PilotColliderOf != null ? PilotColliderOf(pilot) : null;
            if (pc != null && set.Add(pc)) mine.Add(pc);
            AddColliders(pilot, mine, set);
            var own = CollectOwnForClearance();
            int n = IgnoreAll(mine, own);
            // keep re-asserting for BailOutClearanceWindow (design.json OA190HatchEjectClearance: "for 3 s after an in-flight
            // bail-out"), bounded per step like the door watch
            canopies.Add(new CanopyWatch
            {
                Owner = pilot, Canopy = null, Colliders = mine, Own = own, Armed = true,
                Until = Time.time + OA190Config.Contacts.BailOutClearanceWindow,
            });
            OA190Log.Verbose($"{owner.DisplayName}: bail-out clearance for pilot {pilot.pilotNumber}: {n} pairs, watched {OA190Config.Contacts.BailOutClearanceWindow:F0} s.");
        }
    }

    // ---- patches ------------------------------------------------------------------------------------------------------

    /// <summary>Canopy.Eject (public, void): arm the door clearance for OA-190 doors (Tu-160 CanopyEjectPatch pattern).</summary>
    [HarmonyPatch(typeof(Canopy), nameof(Canopy.Eject))]
    static class OA190Patch_CanopyEject
    {
        // Always applied: the HatchEjectClearance switch is read in the body (OnCanopyEject), so it can be turned on in game.
        static bool Prepare() => true;

        static void Prefix(Canopy __instance)
        {
            try
            {
                if (!OA190Plugin.On(OA190Plugin.HatchEjectClearance)) return;
                if (__instance == null || __instance.attachedPart == null) return;
                if (!(__instance.attachedPart.parentUnit is Aircraft a) || !OA190Plugin.IsOwned(a)) return;
                OA190AircraftController.Get(a)?.Contacts?.OnCanopyEject(__instance);
            }
            catch (Exception e) { OA190Log.WarnOnce("clearance:canopy", "door clearance skipped (native jettison continues): " + e.Message); }
        }
    }

    /// <summary>PilotDismounted.SetCollidable(bool) (public): clear an in-flight bail-out against the own airframe.</summary>
    [HarmonyPatch(typeof(PilotDismounted), nameof(PilotDismounted.SetCollidable))]
    static class OA190Patch_PilotSetCollidable
    {
        // Always applied: the BailOutClearance switch is read in the body, so it can be turned on in game.
        static bool Prepare() => true;

        static void Postfix(PilotDismounted __instance, bool enabled)
        {
            if (!enabled || __instance == null || !OA190Plugin.On(OA190Plugin.BailOutClearance)) return;
            try
            {
                var cockpit = __instance.cockpitPart;
                if (cockpit == null || !(cockpit.parentUnit is Aircraft a) || !OA190Plugin.IsOwned(a)) return;
                OA190AircraftController.Get(a)?.Contacts?.OnBailOutCollidable(__instance);
            }
            catch (Exception e) { OA190Log.WarnOnce("clearance:bailout", "bail-out clearance skipped: " + e.Message); }
        }
    }
}
