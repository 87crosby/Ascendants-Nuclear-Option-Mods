// SU34Contacts: own-part contact exclusion and door / bail-out clearance (ported from the Tu-160 runtime pattern,
// TU160Runtime.cs TU160ContactExclusion + CanopyEjectPatch, and made incremental per skill runtime-companion.md).
//
// Why: native PartJoint (AeroPart.CreateJoints, enableCollision = false) suppresses contacts only between directly jointed
// bodies. In complex physics every Su-34 part is its own Rigidbody, so neighbouring hulls that touch but are not jointed
// (fuselage sections, wing panels and slats, cheeks and LERX, nacelles, mount colliders) fight each other (RUNTIME.md features 4-5).
//
// How (per skill runtime-companion.md "Manage collision-ignore pairs"):
//   * Local complex physics only. In simple physics (remote copies) all parts share the root body, so there are no own
//     contacts: the feature idles and keeps no state (restore once, then idle).
//   * Full pass only on lifecycle triggers (complex physics start, loadout change, rearm, AeroPart.Repair, census change);
//     between triggers a census every 2 s compares the own collider set, and a bounded backstop re-asserts 256 tracked pairs
//     per step (PhysX drops ignore flags when a collider is re-enabled or gets a new body).
//   * Pairs are pruned by ROOT-FRAME AABB proximity ([Physics] AttachedContactMargin, default 0.1 m; jointed pairs included, Su-35 rule;
//     SU34Aabb, generic for any part set) except for colliders that move
//     relative to the airframe (mounts, the canopy), which pair with every hull. Detached parts are released by world bounds.
//   * Never claims a pair something else already ignores. Wheel colliders (LandingGear) stay native.
//   * On UnitPart.onPartDetached / onParentDetached the part's pairs are released: immediately if the hulls are clear,
//     otherwise once they have separated (restoring an overlapping pair makes PhysX launch the part).
//   * Ejection clearance (all modes but Preview; [Features] EjectionClearance): the two roof hatches (Canopy.Eject prefix plus the Su-35
//     StartEjectionSequence watcher) and the two K-36DM seats with their crew (PilotDismounted.SetCollidable postfix) are cleared against
//     every own collider (hatch: full pass when its ejection collider activates, then bounded re-assert for 3 s; seat: 3 s window); a
//     seatless bail-out only in flight. These pairs are never restored (the hatch is debris). WSO first, pilot ~0.5 s later (native).
//   * R1 fix C4: every clearance collider (hatch, seat, crew) joins an SU34ReleaseGate; no exclusion release path (detach, rebuild,
//     pending, switch off) ever restores a pair that contains one, during the clearance window or after it.
//   * R1 fix C5: Collect reads every per-collider native value once (usable, instance id, rigidbody id, root-frame box); the O(n^2) pass
//     (SU34PairSweep, sort-and-sweep on root-frame x) runs on managed arrays; Physics.GetIgnoreCollision is called only for candidate pairs. Each pass records
//     SU34SweepStats and its time; the maximum is kept (RebuildMaxMs) and logged.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace SU34Runtime
{
    public sealed class SU34Contacts : SU34Feature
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

        internal static readonly AccessTools.FieldRef<Hardpoint, GameObject> HardpointSpawnedPrefab = SU34Reflect.Field<Hardpoint, GameObject>("spawnedPrefab");
        static readonly AccessTools.FieldRef<PilotDismounted, Collider> PilotColliderOf = SU34Reflect.Field<PilotDismounted, Collider>("pilotCollider");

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
        readonly List<SU34Aabb> bounds = new List<SU34Aabb>(256);
        /// <summary>C5: per collected collider, read once in Collect: usable, instance id, attached rigidbody instance id (0 = none).</summary>
        readonly List<bool> usable = new List<bool>(256);
        readonly List<int> ids = new List<int>(256);
        readonly List<int> bodies = new List<int>(256);
        readonly List<int> candidates = new List<int>(2048);
        readonly SU34SweepScratch sweepScratch = new SU34SweepScratch();
        /// <summary>C4: ejection-clearance colliders; pairs containing one are never released.</summary>
        readonly SU34ReleaseGate<Collider> clearanceGate = new SU34ReleaseGate<Collider>();
        SU34SweepStats lastSweep;
        double lastRebuildMs, maxRebuildMs;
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
        /// <summary>C5 cost report: last / worst full-pass time (ms) and the last pass's counters.</summary>
        public double RebuildLastMs => lastRebuildMs;
        public double RebuildMaxMs => maxRebuildMs;
        public SU34SweepStats LastSweep => lastSweep;
        /// <summary>C4: clearance colliders protected from release, and release requests refused for them.</summary>
        public int ClearanceProtectedCount => clearanceGate.Count;
        public int ClearanceRefusedCount => clearanceGate.Refused;

        public SU34Contacts(SU34AircraftController owner) : base(owner, "ContactExclusion")
        {
            detachHandler = OnPartDetached;
        }

        bool ExclusionOn => owner.Mode == SU34SimMode.Local && SU34Plugin.On(SU34Plugin.ContactExclusion);
        bool ClearanceOn => owner.Mode != SU34SimMode.Preview && owner.Mode != SU34SimMode.None;

        public override bool Enabled => ExclusionOn || canopies.Count > 0 || armedCanopies != null;

        /// <summary>Request a full pass at the next FixedUpdate (cheap; idempotent).</summary>
        public void MarkDirty(string reason)
        {
            if (!dirty) dirtyReason = reason;
            dirty = true;
        }

        protected internal override void OnModeChanged(SU34SimMode previous, SU34SimMode current)
        {
            if (current == SU34SimMode.Local)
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
            if (armedCanopies != null) ProcessArmed();
            if (canopies.Count > 0) ProcessCanopies();
        }

        // ------------------------------------------------------------------------------------------------------------
        // collection
        // ------------------------------------------------------------------------------------------------------------
        static bool Usable(Collider c) => c != null && c.enabled && c.gameObject.activeInHierarchy;

        static bool Near(in Bounds a, in Bounds b, float margin)
        {
            return a.min.x - margin <= b.max.x && b.min.x - margin <= a.max.x
                && a.min.y - margin <= b.max.y && b.min.y - margin <= a.max.y
                && a.min.z - margin <= b.max.z && b.min.z - margin <= a.max.z;
        }

        /// <summary>The collider's AABB in the aircraft root frame, from its local shape (box / sphere / capsule / mesh bounds) mapped
        /// by root.worldToLocal x collider.localToWorld (SU34Aabb.FromLocalBox, exact for the 8 local corners); other collider types
        /// use their world bounds mapped the same way.</summary>
        SU34Aabb RootBox(Collider c)
        {
            var root = Aircraft != null ? Aircraft.transform : null;
            if (root == null) return SU34Aabb.Empty;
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
            return SU34Aabb.FromLocalBox(min.x, min.y, min.z, max.x, max.y, max.z, a);
        }

        bool IsOwnedAttached(UnitPart p) => p != null && p.parentUnit == Aircraft && !p.IsDetached();

        void Collect()
        {
            colliders.Clear(); owners.Clear(); movable.Clear(); bounds.Clear(); seen.Clear(); excluded.Clear();
            usable.Clear(); ids.Clear(); bodies.Clear();
            var a = Aircraft;
            var lookup = a.partLookup;
            if (lookup == null) return;
            // Su-34: no hinged part carries colliders that move relative to the airframe except the canopy (Canopy) and mounts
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
            bool u = Usable(c);
            usable.Add(u);
            ids.Add(c.GetInstanceID());
            var rb = u ? c.attachedRigidbody : null;
            bodies.Add(rb != null ? rb.GetInstanceID() : 0);
            bounds.Add(u ? RootBox(c) : SU34Aabb.Empty);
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
        /// <summary>A full pass at least this long (and the slowest so far) is logged at Info level (C5 cost report).</summary>
        const double SlowRebuildMs = 1.0;

        void Rebuild()
        {
            long t0 = Stopwatch.GetTimestamp();     // no allocation (static)
            dirty = false;
            rebuilds++;
            Collect();
            scratchPairs.Clear(); scratchKeys.Clear();
            int n = colliders.Count, claimedNew = 0, foreign = 0, reassertedNow = 0;
            float margin = SU34Plugin.ContactMargin;
            // C5: managed sweep over the values Collect read once; native calls only for the candidates
            var st = SU34PairSweep.Sweep(n, usable, bodies, movable, bounds, margin, candidates, sweepScratch);
            for (int k = 0; k + 1 < candidates.Count; k += 2)
            {
                int i = candidates[k], j = candidates[k + 1];
                var a = colliders[i]; var b = colliders[j];
                long key = SU34PairSweep.Key(ids[i], ids[j]);
                if (keys.Contains(key))
                {
                    if (!Physics.GetIgnoreCollision(a, b)) { Physics.IgnoreCollision(a, b, true); reasserted++; reassertedNow++; }
                }
                else if (Physics.GetIgnoreCollision(a, b)) { foreign++; continue; } // someone else's pair: never claim it
                else { Physics.IgnoreCollision(a, b, true); claimedNew++; }
                if (scratchKeys.Add(key)) scratchPairs.Add(new Pair { A = a, B = b, PA = owners[i], PB = owners[j], Key = key });
            }
            st.Writes = claimedNew + reassertedNow;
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
            nextCensus = Time.time + SU34Config.Contacts.CensusInterval;
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            lastSweep = st; lastRebuildMs = ms;
            bool newMax = ms > maxRebuildMs;
            if (newMax) maxRebuildMs = ms;
            bool verbose = SU34Plugin.VerboseLogging != null && SU34Plugin.VerboseLogging.Value;
            if (newMax && ms >= SlowRebuildMs)
                SU34Log.Info($"contact exclusion on {owner.DisplayName}: slowest full pass so far {ms:F2} ms ({st}; trigger: {dirtyReason}).");
            if (loggedSummary && !verbose) return;   // the message is only built when it will be logged
            string msg = $"contact exclusion on {owner.DisplayName}: {pairs.Count} pairs ({claimedNew} new, {foreign} foreign skipped) over {n} colliders, " +
                         $"{ms:F2} ms, max {maxRebuildMs:F2} ms ({st}; trigger: {dirtyReason}).";
            if (!loggedSummary) { loggedSummary = true; SU34Log.Info(msg); }
            else SU34Log.Verbose(msg);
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
            nextCensus = Time.time + SU34Config.Contacts.CensusInterval;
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
            int steps = Math.Min(SU34Config.Contacts.BackstopPairsPerStep, count);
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
            catch (Exception e) { SU34Log.WarnOnce("contacts:detach", "detach release failed: " + e.Message); }
        }

        /// <summary>Restore a released pair: at once if both colliders are usable and clear, later (pending) if they still
        /// overlap. A pair with an inactive or disabled collider is dropped WITHOUT a Physics call: Unity refuses
        /// IgnoreCollision on inactive colliders (error log), and PhysX already lost the flag when the collider was deactivated
        /// (fired cargo, despawn).</summary>
        void QueueRelease(Pair p)
        {
            switch (ReleaseActionOf(p))
            {
                case SU34ReleaseAction.Restore: Physics.IgnoreCollision(p.A, p.B, false); break;
                case SU34ReleaseAction.Wait: pending.Add(p); break;
                default: break;   // KeepIgnored (clearance collider, C4) / Drop (no Physics call)
            }
        }

        /// <summary>C4: the one release decision of every path (detach, rebuild, pending, switch off): clearance pairs stay ignored.</summary>
        SU34ReleaseAction ReleaseActionOf(Pair p)
        {
            if (clearanceGate.IsProtected(p.A) || clearanceGate.IsProtected(p.B)) return clearanceGate.Classify(p.A, p.B, false, false);
            bool both = p.A != null && p.B != null && Usable(p.A) && Usable(p.B);
            return clearanceGate.Classify(p.A, p.B, both, both && Near(p.A.bounds, p.B.bounds, SU34Config.Contacts.ReleaseMargin));
        }

        void ProcessPending()
        {
            int count = pending.Count;
            if (count == 0) return;
            int steps = Math.Min(SU34Config.Contacts.ReleaseChecksPerStep, count);
            for (int s = 0; s < steps && pending.Count > 0; s++)
            {
                if (pendingCursor >= pending.Count) pendingCursor = 0;
                var p = pending[pendingCursor];
                var act = ReleaseActionOf(p);
                if (act == SU34ReleaseAction.Wait) { pendingCursor++; continue; }
                if (act == SU34ReleaseAction.Restore) Physics.IgnoreCollision(p.A, p.B, false);
                pending.RemoveAt(pendingCursor);   // restored, dropped (flag already gone natively) or kept ignored for good (clearance, C4)
            }
        }

        protected override void RestoreNative()
        {
            UnsubscribeDetach();
            ReleaseTracked();
            canopies.Clear();
            armedCanopies = null;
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
            if (kept > 0) SU34Log.Verbose($"{owner.DisplayName}: {kept} overlapping pairs left ignored on release.");
        }

        /// <summary>Config switch toggled at runtime: release the pairs when turned off, rebuild when turned on.</summary>
        public void ApplySwitch()
        {
            if (Failed) return;
            if (!SU34Plugin.On(SU34Plugin.ContactExclusion)) ReleaseTracked();
            else MarkDirty("switch on");
        }

        bool TryRestore(Pair p)
        {
            switch (ReleaseActionOf(p))
            {
                case SU34ReleaseAction.Wait: return false;                                   // overlapping: stays ignored
                case SU34ReleaseAction.Restore: Physics.IgnoreCollision(p.A, p.B, false); return true;
                default: return true;   // Drop: inactive, no Physics call (see QueueRelease); KeepIgnored: clearance pair (C4)
            }
        }

        /// <summary>C4: the colliders of a clearance watch join the release gate (kept for the aircraft's life; destroyed ones are pruned).</summary>
        void ProtectClearance(List<Collider> mine)
        {
            for (int i = 0; i < mine.Count; i++) clearanceGate.Protect(mine[i]);
        }

        // ------------------------------------------------------------------------------------------------------------
        // ejection clearance: 2 roof hatches (Canopy) + 2 K-36DM seats (RUNTIME.md feature 5; Su-35 Runtime107 EjectionClearance /
        // ArmEjectionClearance / SeatClearance port + the CI-109 Canopy.Eject prefix)
        // ------------------------------------------------------------------------------------------------------------
        readonly HashSet<Canopy> handledCanopies = new HashSet<Canopy>();
        Canopy[] armedCanopies;
        float armedUntil = -1f;

        /// <summary>Every collider of the own airframe (any mode; allocates - lifecycle events only). Wheel colliders excluded (Su-35 rule),
        /// colliders of another unit (spawned stores) excluded.</summary>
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
                    for (int k = 0; k < buffer.Count; k++) AddOwn(buffer[k], list, set);
                }
            }
            buffer.Clear();
            Aircraft.GetComponentsInChildren(true, buffer);   // root and anything still parented to it (simple physics)
            for (int k = 0; k < buffer.Count; k++) AddOwn(buffer[k], list, set);
            return list;
        }

        void AddOwn(Collider c, List<Collider> list, HashSet<Collider> set)
        {
            if (c == null || c is WheelCollider || !set.Add(c)) return;
            var u = c.GetComponentInParent<Unit>(true);
            if (u != null && u != Aircraft) return;
            list.Add(c);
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

        bool ClearanceSwitch => SU34Plugin.On(SU34Plugin.EjectionClearance);

        /// <summary>Aircraft.StartEjectionSequence prefix (Su-35 ArmEjectionClearance): for EjectionArmWindow seconds every hatch whose
        /// ejection collider becomes active is cleared, even when the native path never calls Canopy.Eject for it.</summary>
        internal void ArmEjection()
        {
            if (!ClearanceOn || !ClearanceSwitch) return;
            var found = new List<Canopy>(4);
            var lookup = Aircraft.partLookup;
            if (lookup != null)
                for (int i = 0; i < lookup.Count; i++)
                {
                    var p = lookup[i];
                    if (p == null || p.parentUnit != Aircraft) continue;
                    foreach (var c in p.GetComponentsInChildren<Canopy>(true)) if (c != null && !found.Contains(c)) found.Add(c);
                }
            foreach (var c in Aircraft.GetComponentsInChildren<Canopy>(true)) if (c != null && !found.Contains(c)) found.Add(c);
            armedCanopies = found.ToArray();
            armedUntil = Time.time + SU34Config.Contacts.EjectionArmWindow;
            if (found.Count != SU34Names.CanopyCount)
                SU34Log.WarnOnce("eject:canopycount", $"ejection clearance armed on {owner.DisplayName} with {found.Count} Canopy components (design {SU34Names.CanopyCount}).");
            SU34Log.Verbose($"{owner.DisplayName}: ejection clearance armed for {SU34Config.Contacts.EjectionArmWindow:F0} s over {found.Count} hatches.");
        }

        void ProcessArmed()
        {
            if (armedCanopies == null) return;
            if (Time.time > armedUntil) { armedCanopies = null; return; }
            for (int i = 0; i < armedCanopies.Length; i++)
            {
                var c = armedCanopies[i];
                if (c == null || handledCanopies.Contains(c)) continue;
                var ec = c.ejectionCollider;
                if (ec == null || !Usable(ec)) continue;
                OnCanopyEject(c);
            }
        }

        /// <summary>Canopy.Eject prefix (and the armed watcher): clear the hatch's colliders against the own airframe now and for the next few
        /// steps (native enables Canopy.ejectionCollider one FixedUpdate later; this controller's FixedUpdate runs after that continuation and
        /// before the step's physics).</summary>
        internal void OnCanopyEject(Canopy canopy)
        {
            if (canopy == null || !ClearanceOn || !ClearanceSwitch || !handledCanopies.Add(canopy)) return;
            var mine = new List<Collider>(8);
            var set = new HashSet<Collider>();
            if (canopy.ejectionCollider != null && set.Add(canopy.ejectionCollider)) mine.Add(canopy.ejectionCollider);
            AddColliders(canopy.ejectionTransform, mine, set);
            AddColliders(canopy, mine, set);
            var own = CollectOwnForClearance();
            own.RemoveAll(set.Contains);
            ProtectClearance(mine);
            int n = IgnoreAll(mine, own);
            canopies.Add(new CanopyWatch
            {
                Owner = canopy, Canopy = canopy, Colliders = mine, Own = own,
                Until = Time.time + SU34Config.Contacts.CanopyClearanceWindow,
                ArmBy = Time.time + SU34Config.Contacts.CanopyArmMaxDelay,
            });
            SU34Log.InfoOnce("eject:hatch:" + owner.DisplayName + ":" + canopy.GetInstanceID(),
                $"{owner.DisplayName}: hatch {canopy.name} clears its airframe ({mine.Count} hatch colliders x {own.Count} own, {n} pairs now).");
        }

        /// <summary>PilotDismounted.SetCollidable(true) postfix: an ejection seat (with its seat colliders) is cleared at any height (K-36DM,
        /// zero-zero); a seatless bail-out only in flight (ground bail-outs stay native). Su-35 SeatClearance port + the CI-109 window.</summary>
        internal void OnCrewCollidable(PilotDismounted pilot, Component seat)
        {
            if (pilot == null || !ClearanceOn || !ClearanceSwitch) return;
            if (seat == null && Aircraft.radarAlt <= SU34Config.Contacts.BailOutMinRadarAlt) return;
            var mine = new List<Collider>(8);
            var set = new HashSet<Collider>();
            var pc = PilotColliderOf != null ? PilotColliderOf(pilot) : null;
            if (pc != null && set.Add(pc)) mine.Add(pc);
            AddColliders(pilot, mine, set);
            if (seat != null) AddColliders(seat, mine, set);
            var own = CollectOwnForClearance();
            own.RemoveAll(set.Contains);
            ProtectClearance(mine);
            int n = IgnoreAll(mine, own);
            canopies.Add(new CanopyWatch
            {
                Owner = pilot, Canopy = null, Colliders = mine, Own = own, Armed = true,
                Until = Time.time + SU34Config.Contacts.SeatClearanceWindow,
            });
            SU34Log.Info($"{owner.DisplayName}: {(seat != null ? "ejection seat" : "bail-out")} of crew {pilot.pilotNumber} clears its airframe: {n} pairs, watched {SU34Config.Contacts.SeatClearanceWindow:F0} s.");
        }

        /// <summary>Per step: one full hatch x airframe pass as soon as the ejection collider is active, then a bounded round-robin re-assert
        /// of BackstopPairsPerStep pairs until the window ends.</summary>
        void ProcessCanopies()
        {
            float now = Time.time;
            for (int i = canopies.Count - 1; i >= 0; i--)
            {
                var w = canopies[i];
                if (w.Owner == null || now > w.Until)
                {
                    canopies.RemoveAt(i);
                    clearanceGate.Prune(c => c == null);   // destroyed debris only; live clearance colliders stay protected (C4)
                    continue;
                }
                if (!w.Armed)
                {
                    var ec = w.Canopy != null ? w.Canopy.ejectionCollider : null;
                    if (ec != null && !Usable(ec) && now < w.ArmBy) continue;
                    IgnoreAll(w.Colliders, w.Own);
                    w.Armed = true;
                    w.Cursor = 0;
                    canopies[i] = w;
                    continue;
                }
                int ownCount = w.Own.Count, total = w.Colliders.Count * ownCount;
                if (total == 0) continue;
                int steps = Math.Min(SU34Config.Contacts.BackstopPairsPerStep, total);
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
    }

    // ---- patches ------------------------------------------------------------------------------------------------------

    /// <summary>Aircraft.StartEjectionSequence (public, void): arm the hatch watcher (Su-35 ArmEjectionClearance). Never skips the original and
    /// does nothing when another prefix already skipped it.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence))]
    static class SU34Patch_ArmEjection
    {
        static void Prefix(Aircraft __instance, bool __runOriginal)
        {
            if (!__runOriginal) return;
            try
            {
                if (!SU34Plugin.On(SU34Plugin.EjectionClearance) || !SU34Plugin.IsOwned(__instance)) return;
                SU34AircraftController.Get(__instance)?.Contacts?.ArmEjection();
            }
            catch (Exception e) { SU34Log.WarnOnce("clearance:arm", "ejection clearance not armed (native ejection continues): " + e.Message); }
        }
    }

    /// <summary>Canopy.Eject (public, void): clear Su-34 hatches against the own airframe.</summary>
    [HarmonyPatch(typeof(Canopy), nameof(Canopy.Eject))]
    static class SU34Patch_CanopyEject
    {
        static void Prefix(Canopy __instance, bool __runOriginal)
        {
            if (!__runOriginal) return;
            try
            {
                if (!SU34Plugin.On(SU34Plugin.EjectionClearance)) return;
                if (__instance == null || __instance.attachedPart == null) return;
                if (!(__instance.attachedPart.parentUnit is Aircraft a) || !SU34Plugin.IsOwned(a)) return;
                SU34AircraftController.Get(a)?.Contacts?.OnCanopyEject(__instance);
            }
            catch (Exception e) { SU34Log.WarnOnce("clearance:canopy", "hatch clearance skipped (native jettison continues): " + e.Message); }
        }
    }

    /// <summary>PilotDismounted.SetCollidable(bool) (public): clear an ejection seat / in-flight bail-out against the own airframe. The aircraft is
    /// resolved through UnitRegistry (Su-35 SeatClearance), else through the cockpit part; skipped after the seat has detached.</summary>
    [HarmonyPatch(typeof(PilotDismounted), nameof(PilotDismounted.SetCollidable))]
    static class SU34Patch_PilotSetCollidable
    {
        static readonly AccessTools.FieldRef<PilotDismounted, EjectionSeat> Seat = SU34Reflect.Field<PilotDismounted, EjectionSeat>("ejectionSeat");
        static readonly AccessTools.FieldRef<PilotDismounted, bool> SeatDetached = SU34Reflect.Field<PilotDismounted, bool>("seatDetachedLocal");

        static void Postfix(PilotDismounted __instance, bool enabled)
        {
            if (!enabled || __instance == null || !SU34Plugin.On(SU34Plugin.EjectionClearance)) return;
            try
            {
                if (SeatDetached != null && SeatDetached(__instance)) return;
                Aircraft a = null;
                if (!UnitRegistry.TryGetUnit<Aircraft>((PersistentID?)__instance.parentUnit, out a) || a == null)
                {
                    var cockpit = __instance.cockpitPart;
                    a = cockpit != null ? cockpit.parentUnit as Aircraft : null;
                }
                if (a == null || !SU34Plugin.IsOwned(a)) return;
                var seat = Seat != null ? Seat(__instance) : null;
                SU34AircraftController.Get(a)?.Contacts?.OnCrewCollidable(__instance, seat);
            }
            catch (Exception e) { SU34Log.WarnOnce("clearance:seat", "seat / bail-out clearance skipped: " + e.Message); }
        }
    }
}
