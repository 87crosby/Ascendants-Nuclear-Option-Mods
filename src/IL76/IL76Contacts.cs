// IL76Contacts: generic own-part contact exclusion and ejection clearance (Tu-160 / CI-109 incremental module, with the MiG-31BM
// 0.1.53 generic rule: no part names, no part counts, root-frame AABBs within a configurable margin, jointed pairs included,
// restored on detach; and the Su-35 Runtime107 EjectionClearance: canopy armed from Aircraft.StartEjectionSequence, seat and pilot
// cleared in the PilotDismounted.SetCollidable postfix).
//
// Why: native PartJoint (AeroPart.CreateJoints, enableCollision = false) suppresses contacts only between directly jointed
// bodies, and only while that joint exists (a tensor can zero one link while both parts stay attached through others). In complex
// physics every Il-76 part is its own Rigidbody, so neighbouring hulls that touch (body sections, intakes / nacelles, wing panels,
// LEVCON and LE flaps on their carriers, mounts) fight each other. design.json runtime.components.contactExclusion
// ("generic root-frame AABB, margin 0.1 m").
//
// How (per skill runtime-companion.md "Manage collision-ignore pairs"):
//   * Local complex physics only. In simple physics (remote copies) all parts share the root body, so there are no own
//     contacts: the feature idles and keeps no state (restore once, then idle).
//   * Full pass only on lifecycle triggers (complex physics start, loadout change, rearm, AeroPart.Repair, census change);
//     between triggers a census every 2 s compares the own collider set, and a bounded backstop re-asserts 256 tracked pairs
//     per step (PhysX drops ignore flags when a collider is re-enabled or gets a new body).
//   * Pairs are pruned by ROOT-FRAME AABB proximity (config [Physics] AttachedContactMargin, default 0.1 m, clamped 0.01-0.5, NaN ->
//     0.1; IL76ContactLogic.WantPair, generic for any part set) except for colliders that move relative to the airframe (mounts, the
//     canopy), which pair with every hull. Jointed pairs are included. Detached parts are released by world bounds.
//   * Never claims a pair something else already ignores. Wheel colliders (LandingGear) stay native.
//   * On UnitPart.onPartDetached / onParentDetached the part's pairs are released: immediately if the hulls are clear,
//     otherwise once they have separated (restoring an overlapping pair makes PhysX launch the part).
//   * Ejection clearance (all modes but Preview; switch [Features] EjectionClearance): every own Canopy is armed from the
//     Aircraft.StartEjectionSequence prefix and from Canopy.Eject (RpcJettisonCanopy, Aircraft.cs:2794); a full canopy x airframe pass
//     runs when its ejection collider activates (or at the latest CanopyArmMaxDelay later: a canopy that is its own part takes the
//     native CreateRB route, Canopy.cs:108-114), then a bounded re-assert for CanopyClearanceWindow. The seat (PilotDismounted.ejectionSeat,
//     its colliders while not detached) and the pilot collider are cleared in the SetCollidable(true) postfix that EjectionSeat.FirePhysics
//     calls at the 1.5 m rail end (EjectionSeat.cs:98-99). Ground bail-outs (radar altitude <= 2 m) stay native. These pairs are never
//     restored (the canopy is debris; the seat and pilot leave).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace IL76Runtime
{
    public sealed class IL76Contacts : IL76Feature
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

        static readonly AccessTools.FieldRef<Hardpoint, GameObject> HardpointSpawnedPrefab = IL76Reflect.Field<Hardpoint, GameObject>("spawnedPrefab");
        static readonly AccessTools.FieldRef<PilotDismounted, Collider> PilotColliderOf = IL76Reflect.Field<PilotDismounted, Collider>("pilotCollider");
        static readonly AccessTools.FieldRef<PilotDismounted, EjectionSeat> SeatOf = IL76Reflect.Field<PilotDismounted, EjectionSeat>("ejectionSeat");
        static readonly AccessTools.FieldRef<PilotDismounted, bool> SeatDetachedOf = IL76Reflect.Field<PilotDismounted, bool>("seatDetachedLocal");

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
        readonly List<IL76Aabb> bounds = new List<IL76Aabb>(256);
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
        /// <summary>Pairs that were jointed at the last rebuild (included since Su-35 Runtime106; counted for the log only).</summary>
        public int JointedPairCount { get; private set; }
        /// <summary>The margin used by the last rebuild (m).</summary>
        public float LastMargin { get; private set; } = IL76Config.Contacts.PruneMargin;

        public IL76Contacts(IL76AircraftController owner) : base(owner, "ContactExclusion")
        {
            detachHandler = OnPartDetached;
        }

        bool ExclusionOn => owner.Mode == IL76SimMode.Local && IL76Plugin.On(IL76Plugin.ContactExclusion);
        bool ClearanceOn => owner.Mode != IL76SimMode.Preview && owner.Mode != IL76SimMode.None && IL76Plugin.On(IL76Plugin.EjectionClearance);

        public override bool Enabled => ExclusionOn || canopies.Count > 0;

        /// <summary>Request a full pass at the next FixedUpdate (cheap; idempotent).</summary>
        public void MarkDirty(string reason)
        {
            if (!dirty) dirtyReason = reason;
            dirty = true;
        }

        protected internal override void OnModeChanged(IL76SimMode previous, IL76SimMode current)
        {
            if (current == IL76SimMode.Local)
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
        /// by root.worldToLocal x collider.localToWorld (IL76Aabb.FromLocalBox, exact for the 8 local corners); other collider types
        /// use their world bounds mapped the same way.</summary>
        IL76Aabb RootBox(Collider c)
        {
            var root = Aircraft != null ? Aircraft.transform : null;
            if (root == null) return IL76Aabb.Empty;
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
            return IL76Aabb.FromLocalBox(min.x, min.y, min.z, max.x, max.y, max.z, a);
        }

        bool IsOwnedAttached(UnitPart p) => p != null && p.parentUnit == Aircraft && !p.IsDetached();

        void Collect()
        {
            colliders.Clear(); owners.Clear(); movable.Clear(); bounds.Clear(); seen.Clear(); excluded.Clear();
            var a = Aircraft;
            var lookup = a.partLookup;
            if (lookup == null) return;
            // Colliders that move relative to the airframe (a Canopy, a MountedCargo store) pair with every hull; hinged parts
            // (LEVCON, LE flaps, control surfaces) are parts with their own bodies and are pruned by their AABBs like any other.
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
            bounds.Add(Usable(c) ? RootBox(c) : IL76Aabb.Empty);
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
            float margin = IL76Plugin.ContactMargin;
            LastMargin = margin;
            int n = colliders.Count, claimedNew = 0, foreign = 0, jointed = 0;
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
                    // generic rule (IL76ContactLogic.WantPair, unit-tested): different bodies; movable colliders pair with every hull;
                    // otherwise root-frame AABBs within the margin. One compound body never collides with itself.
                    if (!IL76ContactLogic.WantPair(ra == rb, movable[i], movable[j], bounds[i], bounds[j], margin)) continue;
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
                        if (Jointed(owners[i], owners[j])) jointed++;
                    }
                }
            }
            // pairs we held that are no longer wanted (mount removed, part repaired elsewhere...): release like a detach
            for (int i = 0; i < pairs.Count; i++)
            {
                var p = pairs[i];
                if (!scratchKeys.Contains(p.Key)) QueueRelease(p);
            }
            JointedPairCount = jointed;
            var t = pairs; pairs = scratchPairs; scratchPairs = t; scratchPairs.Clear();
            var tk = keys; keys = scratchKeys; scratchKeys = tk; scratchKeys.Clear();
            SubscribeDetach();
            TakeCensus(out censusCount, out censusHash);
            nextCensus = Time.time + IL76Config.Contacts.CensusInterval;
            bool verbose = IL76Plugin.VerboseLogging != null && IL76Plugin.VerboseLogging.Value;
            if (loggedSummary && !verbose) return;   // the message is only built when it will be logged
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            string msg = $"contact exclusion on {owner.DisplayName}: {pairs.Count} collider pairs within {margin.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} m " +
                         $"({jointed} on jointed parts, {claimedNew} new, {foreign} foreign skipped) over {n} colliders, {ms:F2} ms (trigger: {dirtyReason}).";
            if (!loggedSummary) { loggedSummary = true; IL76Log.Info(msg); }
            else IL76Log.Verbose(msg);
        }

        /// <summary>True when the two parts share a native PartJoint (either direction). Log only: jointed pairs are excluded too.</summary>
        static bool Jointed(UnitPart a, UnitPart b)
        {
            return JointedOneWay(a, b) || JointedOneWay(b, a);
        }

        static bool JointedOneWay(UnitPart a, UnitPart b)
        {
            if (!(a is AeroPart aa) || b == null) return false;
            var joints = aa.Joints;
            if (joints == null) return false;
            for (int i = 0; i < joints.Length; i++)
            {
                var j = joints[i];
                if (j != null && j.connectedPart == b) return true;
            }
            return false;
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
            nextCensus = Time.time + IL76Config.Contacts.CensusInterval;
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
            int steps = Math.Min(IL76Config.Contacts.BackstopPairsPerStep, count);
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
            catch (Exception e) { IL76Log.WarnOnce("contacts:detach", "detach release failed: " + e.Message); }
        }

        /// <summary>Restore a released pair: at once if both colliders are usable and clear, later (pending) if they still
        /// overlap. A pair with an inactive or disabled collider is dropped WITHOUT a Physics call: Unity refuses
        /// IgnoreCollision on inactive colliders (error log), and PhysX already lost the flag when the collider was deactivated
        /// (fired cargo, despawn).</summary>
        void QueueRelease(Pair p)
        {
            if (p.A == null || p.B == null || !Usable(p.A) || !Usable(p.B)) return;
            if (!Near(p.A.bounds, p.B.bounds, IL76Config.Contacts.ReleaseMargin)) Physics.IgnoreCollision(p.A, p.B, false);
            else pending.Add(p);
        }

        void ProcessPending()
        {
            int count = pending.Count;
            if (count == 0) return;
            int steps = Math.Min(IL76Config.Contacts.ReleaseChecksPerStep, count);
            for (int s = 0; s < steps && pending.Count > 0; s++)
            {
                if (pendingCursor >= pending.Count) pendingCursor = 0;
                var p = pending[pendingCursor];
                if (p.A == null || p.B == null || !Usable(p.A) || !Usable(p.B)) { pending.RemoveAt(pendingCursor); continue; }   // flag already gone natively
                if (!Near(p.A.bounds, p.B.bounds, IL76Config.Contacts.ReleaseMargin))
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
            if (kept > 0) IL76Log.Verbose($"{owner.DisplayName}: {kept} overlapping pairs left ignored on release.");
        }

        // ------------------------------------------------------------------------------------------------------------
        // fix013 leaf-collider gate (IL76LeafColliderGate): a leaf hull is disabled while its door is open. Unity drops the PhysX
        // ignore flags of a disabled collider and Rebuild prunes its pairs (Usable), so the gate snapshots the partners before the
        // disable and hands them back here on re-enable (verifier correction a: no 2 s census gap, no 'foreign' pairs).
        // ------------------------------------------------------------------------------------------------------------

        /// <summary>Append every tracked ignore partner of collider c (and the partner's part). Read-only.</summary>
        internal int CollectPartners(Collider c, List<Collider> partners, List<UnitPart> partnerOwners)
        {
            if (c == null || partners == null || partnerOwners == null) return 0;
            int n = 0;
            for (int i = 0; i < pairs.Count; i++)
            {
                var p = pairs[i];
                if (p.A == c && p.B != null) { partners.Add(p.B); partnerOwners.Add(p.PB); n++; }
                else if (p.B == c && p.A != null) { partners.Add(p.A); partnerOwners.Add(p.PA); n++; }
            }
            return n;
        }

        /// <summary>Collider c (owned by part pc) was re-enabled: ignore it against each usable partner at once. attached = true: the
        /// pairs are tracked again like Rebuild's own (keys + pairs, so the next Rebuild re-asserts instead of skipping them as foreign).
        /// attached = false (the leaf just detached): the pairs go to the release queue and are restored once the hulls are clear,
        /// the same rule OnPartDetached applies. Returns the number of pairs set.</summary>
        internal int ReclaimPairs(Collider c, UnitPart pc, List<Collider> partners, List<UnitPart> partnerOwners, bool attached)
        {
            if (!Usable(c) || partners == null || partnerOwners == null) return 0;
            int n = 0;
            for (int i = 0; i < partners.Count; i++)
            {
                var b = partners[i];
                if (b == null || b == c || !Usable(b)) continue;   // a still-disabled partner (other leaf) re-claims this pair itself
                Physics.IgnoreCollision(c, b, true);
                n++;
                var p = new Pair { A = c, B = b, PA = pc, PB = i < partnerOwners.Count ? partnerOwners[i] : null, Key = KeyOf(c, b) };
                if (!attached) { pending.Add(p); continue; }
                if (keys.Add(p.Key)) pairs.Add(p);
            }
            return n;
        }

        /// <summary>Config switch toggled at runtime: release the pairs when turned off, rebuild when turned on.</summary>
        public void ApplySwitch()
        {
            if (Failed) return;
            if (!IL76Plugin.On(IL76Plugin.ContactExclusion)) ReleaseTracked();
            else MarkDirty("switch on");
        }

        static bool TryRestore(Pair p)
        {
            if (p.A == null || p.B == null || !Usable(p.A) || !Usable(p.B)) return true;   // inactive: no Physics call (see QueueRelease)
            if (Near(p.A.bounds, p.B.bounds, IL76Config.Contacts.ReleaseMargin)) return false;
            Physics.IgnoreCollision(p.A, p.B, false);
            return true;
        }

        // ------------------------------------------------------------------------------------------------------------
        // ejection clearance: canopy, seat and pilot ([Features] EjectionClearance)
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
            if (canopy == null || !ClearanceOn) return;
            for (int i = 0; i < canopies.Count; i++) if (canopies[i].Canopy == canopy) return;   // already armed (StartEjectionSequence, then Eject)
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
                Until = Time.time + IL76Config.Contacts.CanopyClearanceWindow,
                ArmBy = Time.time + IL76Config.Contacts.CanopyArmMaxDelay,
            });
            IL76Log.Info($"{owner.DisplayName}: canopy {canopy.name} clearance armed ({mine.Count} canopy colliders x {own.Count} own, {n} pairs now).");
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
                int steps = Math.Min(IL76Config.Contacts.BackstopPairsPerStep, total);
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

        /// <summary>Aircraft.StartEjectionSequence prefix (Su-35 Runtime107 pattern): arm every own canopy before the sequence fires it.</summary>
        internal void OnEjectionStart()
        {
            if (!ClearanceOn) return;
            var lookup = Aircraft.partLookup;
            var found = new List<Canopy>(2);
            Aircraft.GetComponentsInChildren(true, found);
            if (lookup != null)
            {
                var tmp = new List<Canopy>(2);
                for (int i = 0; i < lookup.Count; i++)
                {
                    var part = lookup[i];
                    if (part == null || part.parentUnit != Aircraft) continue;
                    tmp.Clear();
                    part.GetComponentsInChildren(true, tmp);
                    for (int k = 0; k < tmp.Count; k++) if (tmp[k] != null && !found.Contains(tmp[k])) found.Add(tmp[k]);
                }
            }
            for (int i = 0; i < found.Count; i++) OnCanopyEject(found[i]);
        }

        /// <summary>PilotDismounted.SetCollidable(true) postfix: the ejection seat reached its 1.5 m rail end (EjectionSeat.FirePhysics
        /// enables the seat collider, then calls SetCollidable) or an in-flight bail-out. The pilot collider and, while the seat is
        /// still attached to the pilot, the seat's colliders are cleared against every own collider (Su-35 Runtime107 SeatClearance).</summary>
        internal void OnBailOutCollidable(PilotDismounted pilot)
        {
            if (pilot == null || !ClearanceOn) return;
            if (Aircraft.radarAlt <= IL76Config.Contacts.BailOutMinRadarAlt) return;   // ground bail-out stays native
            var mine = new List<Collider>(4);
            var set = new HashSet<Collider>();
            var pc = PilotColliderOf != null ? PilotColliderOf(pilot) : null;
            if (pc != null && set.Add(pc)) mine.Add(pc);
            AddColliders(pilot, mine, set);
            var seat = SeatOf != null ? SeatOf(pilot) : null;
            bool seatDetached = SeatDetachedOf != null && SeatDetachedOf(pilot);
            if (seat != null && !seatDetached) AddColliders(seat, mine, set);
            var own = CollectOwnForClearance();
            int n = IgnoreAll(mine, own);
            // keep re-asserting for BailOutClearanceWindow after the rail end or an in-flight
            // bail-out, bounded per step like the canopy watch
            canopies.Add(new CanopyWatch
            {
                Owner = pilot, Canopy = null, Colliders = mine, Own = own, Armed = true,
                Until = Time.time + IL76Config.Contacts.BailOutClearanceWindow,
            });
            IL76Log.Info($"{owner.DisplayName}: seat / pilot {pilot.pilotNumber} clears its airframe: {n} collider pairs, watched {IL76Config.Contacts.BailOutClearanceWindow:F0} s.");
        }
    }

    // ---- patches ------------------------------------------------------------------------------------------------------

    /// <summary>Aircraft.StartEjectionSequence (public, void; Aircraft.cs:2061-2075): arm every own canopy (Su-35 Runtime107).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
    static class IL76Patch_StartEjection
    {
        static bool Prepare() => true;

        static void Prefix(Aircraft __instance)
        {
            try
            {
                if (!IL76Plugin.On(IL76Plugin.EjectionClearance) || !IL76Plugin.IsOwned(__instance)) return;
                IL76AircraftController.Get(__instance)?.Contacts?.OnEjectionStart();
            }
            catch (Exception e) { IL76Log.WarnOnce("clearance:start", "ejection clearance not armed (native ejection continues): " + e.Message); }
        }
    }

    /// <summary>Canopy.Eject (public, void; called by Aircraft.RpcJettisonCanopy, Aircraft.cs:2794): arm that canopy's clearance.</summary>
    [HarmonyPatch(typeof(Canopy), nameof(Canopy.Eject))]
    static class IL76Patch_CanopyEject
    {
        // Always applied: the EjectionClearance switch is read in the body, so it can be turned on in game.
        static bool Prepare() => true;

        static void Prefix(Canopy __instance)
        {
            try
            {
                if (!IL76Plugin.On(IL76Plugin.EjectionClearance)) return;
                if (__instance == null || __instance.attachedPart == null) return;
                if (!(__instance.attachedPart.parentUnit is Aircraft a) || !IL76Plugin.IsOwned(a)) return;
                IL76AircraftController.Get(a)?.Contacts?.OnCanopyEject(__instance);
            }
            catch (Exception e) { IL76Log.WarnOnce("clearance:canopy", "door clearance skipped (native jettison continues): " + e.Message); }
        }
    }

    /// <summary>PilotDismounted.SetCollidable(bool) (public): clear an in-flight bail-out against the own airframe.</summary>
    [HarmonyPatch(typeof(PilotDismounted), nameof(PilotDismounted.SetCollidable))]
    static class IL76Patch_PilotSetCollidable
    {
        // Always applied: the EjectionClearance switch is read in the body, so it can be turned on in game.
        static bool Prepare() => true;

        static void Postfix(PilotDismounted __instance, bool enabled)
        {
            if (!enabled || __instance == null || !IL76Plugin.On(IL76Plugin.EjectionClearance)) return;
            try
            {
                var cockpit = __instance.cockpitPart;
                if (cockpit == null || !(cockpit.parentUnit is Aircraft a) || !IL76Plugin.IsOwned(a)) return;
                IL76AircraftController.Get(a)?.Contacts?.OnBailOutCollidable(__instance);
            }
            catch (Exception e) { IL76Log.WarnOnce("clearance:bailout", "seat / pilot clearance skipped (native collisions kept): " + e.Message); }
        }
    }

    /// <summary>PilotDismounted.FindDismountSpot(Aircraft) (private, PilotDismounted.cs:518-538): airborne forward-cockpit bail-out
    /// exits downward at the Il-76 escape hatch station (fit x 4.50-5.36, IL76Names.BailOutHatch*) instead of sideways towards the inboard intakes.
    /// Ground / low-speed bail-outs and aft cabins (local z &lt;= 0, e.g. the tail gunner) stay 100 % native. Generic: zero part-name literals.
    /// fix014 (0.1.6): side from the load factor, offset and push RADIAL to the fuselage axis, radial distance sized to clear the
    /// rolling T-tail (IL76Config.Contacts.BailOutTail*) by the time the crew drift aft to it.</summary>
    [HarmonyPatch(typeof(PilotDismounted), "FindDismountSpot", new[] { typeof(Aircraft) })]
    static class IL76Patch_PilotFindDismountSpot
    {
        static bool Prepare() => true;

        /// <summary>fix014b: true when native PilotDismounted.Setup's down linecast from spot (PilotDismounted.cs:454, same length and mask)
        /// hits nothing, so the crew start where this patch puts them.</summary>
        static bool NativeDownClear(Vector3 spot) =>
            !Physics.Linecast(spot, spot - Vector3.up * IL76Config.Contacts.BailOutNativeDownCastM, (int)PhysicsLayers.OnlySolid);

        static void Postfix(PilotDismounted __instance, Aircraft aircraft, ref Vector3 __result)
        {
            if (__instance == null || aircraft == null || !IL76Plugin.On(IL76Plugin.EjectionClearance)) return;
            if (!IL76Plugin.IsOwned(aircraft)) return;
            try
            {
                var cockpit = __instance.cockpitPart;
                if (cockpit == null) return;
                float localZ = aircraft.transform.InverseTransformPoint(cockpit.transform.position).z;
                if (!IL76BailoutLogic.UseVentral(aircraft.speed, aircraft.radarAlt, localZ,
                    IL76Config.Contacts.BailOutVentralMinSpeed, IL76Config.Contacts.BailOutVentralMinRadarAlt)) return;
                var tf = aircraft.transform;
                Vector3 up = tf.up, fwd = tf.forward;
                // fix014 (0.1.6): escape side from the load factor (Aircraft.accel is in g, IL76Cockpit G read-out), made RADIAL
                // (perpendicular to the fuselage axis), placed far enough out to clear the rolling T-tail when the crew drift aft to it.
                Vector3 acc = aircraft.accel;
                float nz = Vector3.Dot(acc + Vector3.up, up);
                IL76BailoutLogic.EscapeSide(nz, up.x, up.y, up.z, IL76Config.Contacts.BailOutNzMin, IL76Config.Contacts.BailOutUprightMinUpY,
                    out float dx, out float dy, out float dz);
                IL76BailoutLogic.RadialDir(dx, dy, dz, fwd.x, fwd.y, fwd.z, up.x, up.y, up.z, IL76Config.Contacts.BailOutRadialMinFrac,
                    out float rx, out float ry, out float rz);
                var radial = new Vector3(rx, ry, rz);
                bool exitLeft = aircraft.pilots != null && __instance.pilotNumber.Index < aircraft.pilots.Length
                    && aircraft.pilots[__instance.pilotNumber.Index].exitDirection == Pilot.ExitDirection.Left;
                float maxR = Mathf.Min(IL76Config.Contacts.BailOutRadialMaxM, IL76Config.Contacts.BailOutRadialMaxAltFrac * aircraft.radarAlt);
                // fix014b (review): native Setup linecasts BailOutNativeDownCastM straight down from the returned spot (terrain and the own
                // airframe) and moves the crew to the hit + 1.3 m (PilotDismounted.cs:453-456). Keep the spot above that over the ground
                // (root height above ground = radarAlt + spawnOffset.y, Aircraft.CheckRadarAlt) and off the airframe's world-down shadow.
                float rootH = aircraft.radarAlt + (aircraft.definition != null ? aircraft.definition.spawnOffset.y : 0f);
                float minClear = IL76Config.Contacts.BailOutNativeDownCastM + IL76Config.Contacts.BailOutGroundMarginM;
                Vector3 right = tf.right;
                float r, rMin, stationZ;
                Vector3 sideOff;
                // belly exit = the Il-76 escape hatch station (generated from the design), pushed further down when the speed needs it;
                // any other side = the cockpit station on the fuselage axis, offset radially (old keel-derived drop as the minimum).
                bool belly = Vector3.Dot(radial, -up) >= IL76Config.Contacts.BailOutBellyMinDot;
                if (belly && IL76BailoutLogic.HatchExitLocal(exitLeft, IL76Config.Contacts.BailOutVentralSideM, IL76Names.BailOutHatchKeelY,
                        IL76Config.Contacts.BailOutHatchClearanceM, IL76Names.BailOutHatchZ, IL76Names.BailOutHatchHalfLengthM, out float hx, out float hy, out float hz))
                {
                    rMin = -hy;
                    r = IL76BailoutLogic.ExitRadius(aircraft.speed, hz, IL76Config.Contacts.BailOutTailStationZ, IL76Config.Contacts.BailOutTailRadiusM,
                        IL76Config.Contacts.BailOutTailMarginM, IL76Config.Contacts.BailOutVentralDownSpeed, IL76Config.Contacts.BailOutAdverseAccel, IL76Config.Contacts.BailOutAdverseWindowS,
                        IL76Config.Contacts.BailOutDriftK, IL76Config.Contacts.BailOutDriftA0, rMin, maxR);
                    r = IL76BailoutLogic.GroundCapRadius(rootH + right.y * hx + fwd.y * hz, -up.y, minClear, rMin, r);
                    hy = -Mathf.Max(-hy, Mathf.Sqrt(Mathf.Max(0f, r * r - hx * hx)));
                    __result = tf.TransformPoint(new Vector3(hx, hy, hz));
                    radial = -up;
                    stationZ = hz;
                    sideOff = right * hx;
                }
                else
                {
                    float side = IL76BailoutLogic.SideOffset(exitLeft, IL76Config.Contacts.BailOutVentralSideM);
                    Vector3 cl = tf.InverseTransformPoint(cockpit.transform.position);
                    float drop = Mathf.Max(IL76Config.Contacts.BailOutVentralDropM, cl.y - IL76Names.BailOutHatchKeelY + IL76Config.Contacts.BailOutHatchClearanceM);
                    rMin = Mathf.Abs(cl.y) + drop;
                    r = IL76BailoutLogic.ExitRadius(aircraft.speed, cl.z, IL76Config.Contacts.BailOutTailStationZ, IL76Config.Contacts.BailOutTailRadiusM,
                        IL76Config.Contacts.BailOutTailMarginM, IL76Config.Contacts.BailOutVentralDownSpeed, IL76Config.Contacts.BailOutAdverseAccel, IL76Config.Contacts.BailOutAdverseWindowS,
                        IL76Config.Contacts.BailOutDriftK, IL76Config.Contacts.BailOutDriftA0, rMin, maxR);
                    // stagger perpendicular to the radial direction (never along it, so it cannot reduce the radial distance)
                    Vector3 lateral = right - radial * Vector3.Dot(right, radial);
                    lateral = lateral.sqrMagnitude > 0.09f ? lateral.normalized : fwd;
                    sideOff = lateral * side;
                    stationZ = cl.z;
                    r = IL76BailoutLogic.GroundCapRadius(rootH + fwd.y * cl.z + sideOff.y, radial.y, minClear, rMin, r);
                    __result = tf.TransformPoint(new Vector3(0f, 0f, cl.z)) + radial * r + sideOff;
                }
                // fix014b (review): the same down linecast as native Setup. Blocked (roof exit over the canopy, inverted belly exit, sloped
                // ground) -> tilt the radial about the axis (same radial distance, exit side first), then step the radius in towards the
                // 0.1.3 placement; if nothing clears, keep the designed spot (native relocates it, as in 0.1.3) and say so in the log.
                string guard = "clear";
                if (!NativeDownClear(__result))
                {
                    guard = "native relocates";
                    Vector3 station = tf.TransformPoint(new Vector3(0f, 0f, stationZ));
                    Vector3 toward = exitLeft ? -right : right;
                    bool found = false;
                    foreach (float deg in IL76Config.Contacts.BailOutTiltDeg)
                    {
                        for (int s = 0; s < 2 && !found; s++)
                        {
                            Vector3 sv = s == 0 ? toward : -toward;
                            if (!IL76BailoutLogic.TiltToward(radial.x, radial.y, radial.z, fwd.x, fwd.y, fwd.z, sv.x, sv.y, sv.z, deg * Mathf.Deg2Rad,
                                out float tx, out float ty, out float tz)) continue;
                            var dir = new Vector3(tx, ty, tz);
                            float rr = IL76BailoutLogic.GroundCapRadius(rootH + fwd.y * stationZ, dir.y, minClear, rMin, r);
                            Vector3 cand = station + dir * rr;
                            if (!NativeDownClear(cand)) continue;
                            __result = cand; radial = dir; r = rr; found = true;
                            guard = $"tilted {(s == 0 ? "exit side" : "other side")} {deg:0} deg";
                        }
                        if (found) break;
                    }
                    for (float rr = r - IL76Config.Contacts.BailOutRadiusStepM; !found && rr > rMin - 1e-3f; rr -= IL76Config.Contacts.BailOutRadiusStepM)
                    {
                        float rs = Mathf.Max(rMin, rr);
                        Vector3 cand = station + radial * rs + sideOff;
                        if (!NativeDownClear(cand)) continue;
                        __result = cand; r = rs; found = true;
                        guard = "radius stepped in";
                    }
                }
                if (__instance.rb != null)
                    __instance.rb.linearVelocity += radial * IL76Config.Contacts.BailOutVentralDownSpeed - Vector3.up * IL76Config.Contacts.BailOutNativeUpSpeed;
                IL76Log.Info($"ventral bail-out on {IL76Names.DisplayName} #{aircraft.GetInstanceID()}: pilot {__instance.pilotNumber} " +
                    $"(side {(exitLeft ? "L" : "R")}, {(belly ? "hatch" : "radial")}, r {r:0.0} m, nz {nz:0.00}, speed {aircraft.speed:0.#} m/s, radarAlt {aircraft.radarAlt:0.#} m, down cast {guard}).");
            }
            catch (Exception e) { IL76Log.WarnOnce("clearance:ventral", "ventral bail-out placement skipped (native spot kept): " + e.Message); }
        }
    }
}
