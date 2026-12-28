// SU34RuntimeLogic: the pure decision logic of the Su-34 runtime 0.1.0, with no Unity or game type, so that the offline console test
// (tools/logic-test) compiles this exact file. Each Unity-side feature reads native state, calls one of these functions and writes the
// result back; everything that can be wrong in the arithmetic is tested offline.
//   * SU34Aabb                 root-frame AABBs and their proximity (own-part contact exclusion)
//   * SU34ContactLogic         the [Physics] AttachedContactMargin clamp
//   * SU34MassCenterLogic      which SU34_MassCenter_ child frame binds to a part
//   * SU34RootInertiaLogic     explicit root inertia tensor: validity, apply / skip decision, drift test, the +60 s log timer
//   * SU34StepCost             3,000-step mean / max of the per-step runtime cost
//   * SU34InstrumentLogic      needle calibration (piecewise linear with stops / wrap), game approximations (EGT, oil, fuel, hydraulics)
//   * SU34PlanLogic            binding live parts to damage-page plan items by nearest root-frame centre (no part names), part state
//   * SU34PedCycleLogic        the pedestal display's ENG/SYS <-> DMG page cycle
//   R1 fix round (2026-12-01):
//   * SU34PairSweep / SU34SweepStats   C5 contact full pass over precomputed managed arrays, with cost counters
//   * SU34ReleaseGate          C4 ejection-clearance colliders: their pairs are never released
//   * SU34SwapLedger           C3 original shared materials / meshes, restored on a failed node / screen and before OnDestroy frees ours
//   * SU34NodeSpec             C3 instrument / screen node parsed and validated before anything is touched (malformed node = skipped)
//   * SU34PlanCentreLogic      C2 live part centre without weapon-mount / store colliders
//   R2a (2026-12-01):
//   * SU34PairSweep            R3 the sweep break is the SAME float expression as SU34Aabb.Near (keys[c] - margin > bi.MaxX), so exact-margin
//                              gaps give the same candidate set as the brute force (0.1.0 fix: bi.MaxX + margin rounded differently)
//   * SU34GaugeKind / SU34GaugeSource / SU34GaugeLight + SU34NodeNames   R4 the instrument enums live here and the node name lists leave
//                              out the 'Count' sentinel (a node naming source / light 'Count' indexed past the value arrays at refresh)
//   R8 (2026-12-03, D166):
//   * SU34TargetCamFaceLogic   the runtime TargetCam face: emission factor (native TacScreen rule as the fallback), source, stop rule, tick
// The CI-109 prop / supercharger / take-off / trim / AI rocket-swap logic was removed with those features (RUNTIME.md section 2).
using System;
using System.Collections.Generic;
using System.Globalization;

namespace SU34Runtime
{
    /// <summary>Axis-aligned box in one frame (the aircraft root frame for own-part contacts).</summary>
    public struct SU34Aabb
    {
        public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public bool Valid;

        public static SU34Aabb Empty => new SU34Aabb { MinX = float.PositiveInfinity, MinY = float.PositiveInfinity, MinZ = float.PositiveInfinity,
            MaxX = float.NegativeInfinity, MaxY = float.NegativeInfinity, MaxZ = float.NegativeInfinity, Valid = false };

        public void Encapsulate(float x, float y, float z)
        {
            if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z)) return;
            if (x < MinX) MinX = x; if (x > MaxX) MaxX = x;
            if (y < MinY) MinY = y; if (y > MaxY) MaxY = y;
            if (z < MinZ) MinZ = z; if (z > MaxZ) MaxZ = z;
            Valid = true;
        }

        /// <summary>The AABB, in the target frame, of a local box [min, max] mapped by the 3x4 affine matrix m (row-major:
        /// m[0..3] = row x, m[4..7] = row y, m[8..11] = row z; column 3 = translation). Exact for the 8 corners.</summary>
        public static SU34Aabb FromLocalBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ, float[] m)
        {
            var b = Empty;
            if (m == null || m.Length < 12) return b;
            for (int i = 0; i < 8; i++)
            {
                float x = (i & 1) == 0 ? minX : maxX, y = (i & 2) == 0 ? minY : maxY, z = (i & 4) == 0 ? minZ : maxZ;
                b.Encapsulate(m[0] * x + m[1] * y + m[2] * z + m[3], m[4] * x + m[5] * y + m[6] * z + m[7], m[8] * x + m[9] * y + m[10] * z + m[11]);
            }
            return b;
        }

        /// <summary>True when the boxes overlap or are within margin on every axis. Invalid boxes are never near.</summary>
        public static bool Near(in SU34Aabb a, in SU34Aabb b, float margin)
        {
            if (!a.Valid || !b.Valid) return false;
            return a.MinX - margin <= b.MaxX && b.MinX - margin <= a.MaxX
                && a.MinY - margin <= b.MaxY && b.MinY - margin <= a.MaxY
                && a.MinZ - margin <= b.MaxZ && b.MinZ - margin <= a.MaxZ;
        }
    }

    public static class SU34MassCenterLogic
    {
        /// <summary>Index of the child frame that binds to a part: the child named prefix + partKey wins; otherwise the part's single
        /// child that starts with the prefix; -1 when there is none, or several and none named for the part (keep native).</summary>
        public static int Select(string partKey, string prefix, string[] childNames, out int candidates)
        {
            candidates = 0;
            int exact = -1, single = -1;
            if (childNames == null || string.IsNullOrEmpty(prefix)) return -1;
            for (int i = 0; i < childNames.Length; i++)
            {
                var n = childNames[i];
                if (n == null || !n.StartsWith(prefix, StringComparison.Ordinal)) continue;
                candidates++;
                if (single < 0) single = i;
                if (partKey != null && exact < 0 && string.Equals(n, prefix + partKey, StringComparison.Ordinal)) exact = i;
            }
            return exact >= 0 ? exact : candidates == 1 ? single : -1;
        }
    }

    /// <summary>Why a root-inertia hook did not write (None = it writes).</summary>
    public enum SU34RootInertiaSkip
    {
        None,
        /// <summary>[Features] RootInertia = false.</summary>
        SwitchOff,
        /// <summary>The design carries no explicit tensor (SU34Names.RootInertiaExplicit false, design &lt;= 1.3).</summary>
        DesignAutomatic,
        /// <summary>The generated values are not a valid tensor (never for a generator output; defensive).</summary>
        DesignInvalid,
        /// <summary>Simple physics: the root body is the merged aircraft and native ResetInertiaTensor (Aircraft.cs:1374) is right.</summary>
        SimplePhysics,
        /// <summary>Not simulated here (remote copy): the network drives the body.</summary>
        NotSimulated,
        /// <summary>No root Rigidbody, or SetComplexPhysics has not run for this aircraft yet (prefab state: parts still merged).</summary>
        NotComplexYet,
    }

    public static class SU34RootInertiaLogic
    {
        /// <summary>Rotation norm tolerance (|q| within 1e-3 of 1).</summary>
        public const float RotationNormTol = 1e-3f;

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        /// <summary>A tensor PhysX accepts: every principal moment finite and &gt; 0, rotation finite with |q| = 1 (within 1e-3).</summary>
        public static bool Valid(float ix, float iy, float iz, float qx, float qy, float qz, float qw)
        {
            if (!Finite(ix) || !Finite(iy) || !Finite(iz) || !(ix > 0f) || !(iy > 0f) || !(iz > 0f)) return false;
            if (!Finite(qx) || !Finite(qy) || !Finite(qz) || !Finite(qw)) return false;
            double n = Math.Sqrt((double)qx * qx + (double)qy * qy + (double)qz * qz + (double)qw * qw);
            return Math.Abs(n - 1.0) <= RotationNormTol;
        }

        /// <summary>Principal moments of a real rigid body satisfy the triangle inequalities (warn-only: PhysX does not require it).</summary>
        public static bool Realisable(float ix, float iy, float iz) => ix + iy >= iz && iy + iz >= ix && ix + iz >= iy;

        /// <summary>The hook decision, in priority order: switch, design mode, design validity, simulated here, simple physics, complex
        /// physics reached (the first SetComplexPhysics postfix for this aircraft has run and the root body exists).</summary>
        public static SU34RootInertiaSkip Decide(bool switchOn, bool designExplicit, bool designValid, bool simulatedHere, bool simplePhysics,
            bool complexReached)
        {
            if (!switchOn) return SU34RootInertiaSkip.SwitchOff;
            if (!designExplicit) return SU34RootInertiaSkip.DesignAutomatic;
            if (!designValid) return SU34RootInertiaSkip.DesignInvalid;
            if (!simulatedHere) return SU34RootInertiaSkip.NotSimulated;
            if (simplePhysics) return SU34RootInertiaSkip.SimplePhysics;
            if (!complexReached) return SU34RootInertiaSkip.NotComplexYet;
            return SU34RootInertiaSkip.None;
        }

        /// <summary>True when the current principal moments differ from the wanted ones by more than relTol (relative, per axis) or are
        /// not finite: the hook (or the per-step backstop) then writes the design tensor again.</summary>
        public static bool Differs(float cx, float cy, float cz, float wx, float wy, float wz, float relTol)
        {
            return Off(cx, wx, relTol) || Off(cy, wy, relTol) || Off(cz, wz, relTol);
        }

        static bool Off(float c, float w, float relTol)
        {
            if (!Finite(c)) return true;
            float scale = Math.Max(Math.Abs(w), 1e-6f);
            return Math.Abs(c - w) > relTol * scale;
        }

        /// <summary>True when two rotations differ by more than angleTolDeg (q and -q are the same rotation).</summary>
        public static bool RotationDiffers(float ax, float ay, float az, float aw, float bx, float by, float bz, float bw, float angleTolDeg)
        {
            if (!Finite(ax) || !Finite(ay) || !Finite(az) || !Finite(aw)) return true;
            double na = Math.Sqrt((double)ax * ax + (double)ay * ay + (double)az * az + (double)aw * aw);
            double nb = Math.Sqrt((double)bx * bx + (double)by * by + (double)bz * bz + (double)bw * bw);
            if (!(na > 1e-9) || !(nb > 1e-9)) return true;
            double dot = Math.Abs(((double)ax * bx + (double)ay * by + (double)az * bz + (double)aw * bw) / (na * nb));
            if (dot > 1.0) dot = 1.0;
            double angleDeg = 2.0 * Math.Acos(dot) * 180.0 / Math.PI;
            return angleDeg > angleTolDeg;
        }

        /// <summary>The one-time "+delay s" log is due: an apply happened (firstApply &gt;= 0), not yet logged, delay elapsed.</summary>
        public static bool LogDue(float now, float firstApply, float delay, bool alreadyLogged) =>
            !alreadyLogged && firstApply >= 0f && Finite(now) && now - firstApply >= delay;

        /// <summary>"(a, b, c)" with invariant culture, 4 significant decimals trimmed (log lines and QA strings).</summary>
        public static string Format(float x, float y, float z) =>
            "(" + F(x) + ", " + F(y) + ", " + F(z) + ")";

        public static string Format(float x, float y, float z, float w) =>
            "(" + F(x) + ", " + F(y) + ", " + F(z) + ", " + F(w) + ")";

        static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
    }

    public static class SU34ContactLogic
    {
        /// <summary>RUNTIME.md section 5: clamp to [min, max]; NaN or infinite gives def.</summary>
        public static float ClampMargin(float v, float def, float min, float max)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return def;
            return v < min ? min : v > max ? max : v;
        }
    }

    /// <summary>Mean / max of a per-step cost over a fixed window (Stopwatch ticks in, ms out). No allocation.</summary>
    public sealed class SU34StepCost
    {
        public const int Window = 3000;
        long sum, max; int n;
        public double LastMeanMs { get; private set; } = double.NaN;
        public double LastMaxMs { get; private set; } = double.NaN;
        public int Windows { get; private set; }

        /// <summary>Adds one step; true when a window just closed (LastMeanMs / LastMaxMs updated).</summary>
        public bool Add(long ticks)
        {
            if (ticks < 0) ticks = 0;
            sum += ticks; if (ticks > max) max = ticks; n++;
            if (n < Window) return false;
            double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            LastMeanMs = sum * f / n; LastMaxMs = max * f; Windows++;
            sum = 0; max = 0; n = 0;
            return true;
        }
    }

    public static class SU34InstrumentLogic
    {
        /// <summary>Piecewise-linear calibration with scale-end stops (wrap &gt; 0: value taken modulo the period from pv[0]); NaN for a
        /// non-finite value or a short table. Same as the Tu-160 / cockpit generator inst_angle.</summary>
        public static float Calibrate(float[] pv, float[] pa, float wrap, float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v) || pv == null || pa == null || pv.Length < 2 || pa.Length != pv.Length) return float.NaN;
            if (wrap > 0f) { float r = (v - pv[0]) % wrap; if (r < 0f) r += wrap; v = pv[0] + r; }
            bool rising = pv[pv.Length - 1] >= pv[0];
            int n = pv.Length;
            if (rising ? v <= pv[0] : v >= pv[0]) return pa[0];
            if (rising ? v >= pv[n - 1] : v <= pv[n - 1]) return pa[n - 1];
            for (int i = 1; i < n; i++)
                if (rising ? v <= pv[i] : v >= pv[i]) { float t = (v - pv[i - 1]) / (pv[i] - pv[i - 1]); return pa[i - 1] + t * (pa[i] - pa[i - 1]); }
            return pa[n - 1];
        }

        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

        /// <summary>GAME APPROXIMATION (Tu-160 0.5.3; the game simulates no gas temperature): EGT degC from the RPM ratio r and the thrust
        /// fraction t; NaN when the engine is invalid, 900 while failed (fire), 0 below r 0.05.</summary>
        public static float Egt(bool valid, bool failed, float r, float t) => !valid ? float.NaN : failed ? 900f : r < .05f ? 0f : 300f + 420f * r * r + 120f * t;
        /// <summary>GAME APPROXIMATION: normalised oil pressure (x 0.6 once damaged), oil temperature, fuel pressure, hydraulic pump.</summary>
        public static float OilP(bool running, float r, bool damaged) => running ? Clamp01(.25f + .70f * r) * (damaged ? .6f : 1f) : 0f;
        public static float OilT(bool running, float r) => running ? Clamp01(.30f + .55f * r) : .15f;
        public static float FuelP(bool running, float r, bool fuel) => running && fuel ? Clamp01(.35f + .55f * r) : 0f;
        public static float Pump(bool running, float r) => running ? Clamp01(r / .5f) : 0f;
        /// <summary>GAME APPROXIMATION: hydraulic system pressure (kgf/cm2) = 210 x pump x max(0, 1 - 0.25 x control surfaces of that side lost).</summary>
        public static float Hyd(float pump, int lostSurfaces) => 210f * pump * Math.Max(0f, 1f - .25f * lostSurfaces);
    }

    public static class SU34PlanLogic
    {
        public const int PIntact = 0, PDamaged = 1, PCritical = 2, PGone = 3;

        /// <summary>Damage-page part state from hit points (Tu-160 thresholds).</summary>
        public static int StateOf(float hp, bool gone) => gone || hp <= 0f ? PGone : hp < 30f ? PCritical : hp < 95f ? PDamaged : PIntact;

        /// <summary>Binds live parts (root-frame centres, 3 floats each) to plan items (centres, 3 floats each): greedy one-to-one by
        /// ascending distance, only pairs within maxDist. Returns, per plan item, the live index or -1. No part names involved.</summary>
        public static int[] Bind(float[] live, float[] plan, float maxDist, out int bound)
        {
            int nl = live != null ? live.Length / 3 : 0, np = plan != null ? plan.Length / 3 : 0;
            var result = new int[np];
            for (int i = 0; i < np; i++) result[i] = -1;
            bound = 0;
            if (nl == 0 || np == 0) return result;
            var pairs = new List<KeyValuePair<float, int>>(nl * np);
            float max2 = maxDist * maxDist;
            for (int p = 0; p < np; p++)
                for (int l = 0; l < nl; l++)
                {
                    float dx = live[l * 3] - plan[p * 3], dy = live[l * 3 + 1] - plan[p * 3 + 1], dz = live[l * 3 + 2] - plan[p * 3 + 2];
                    float d2 = dx * dx + dy * dy + dz * dz;
                    if (!(d2 <= max2)) continue;
                    pairs.Add(new KeyValuePair<float, int>(d2, p * nl + l));
                }
            pairs.Sort((a, b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Value.CompareTo(b.Value));
            var usedLive = new bool[nl];
            foreach (var kv in pairs)
            {
                int p = kv.Value / nl, l = kv.Value % nl;
                if (result[p] >= 0 || usedLive[l]) continue;
                result[p] = l; usedLive[l] = true; bound++;
            }
            return result;
        }
    }

    public static class SU34PedCycleLogic
    {
        public const int EngSys = 0, Dmg = 1;

        /// <summary>The pedestal page: DMG for holdSeconds after the worst damage state rose (lastRise), else ENG/SYS when nothing is damaged,
        /// else alternating every cycleSeconds (ENG/SYS first).</summary>
        public static int Page(float now, float lastRise, bool anyDamaged, float cycleSeconds, float holdSeconds)
        {
            if (!float.IsNaN(lastRise) && now - lastRise >= 0f && now - lastRise < holdSeconds) return Dmg;
            if (!anyDamaged || !(cycleSeconds > 0f)) return EngSys;
            double k = Math.Floor(now / cycleSeconds);
            return (long)k % 2 == 0 ? EngSys : Dmg;
        }
    }

    // ================================================================================================================================
    // R1 fix round (2026-12-01): C2 plan centres without mounts, C3 transactional instrument bind, C4 clearance release gate, C5 sweep cost
    // ================================================================================================================================

    /// <summary>Counters of one contact-exclusion full pass (SU34Contacts.Rebuild). NativeCalls is a MODEL of the Unity calls the pass makes:
    /// PrecomputeCallsPerCollider per collected collider (null / enabled / gameObject / activeInHierarchy / attachedRigidbody, read once in
    /// Collect) plus one Physics.GetIgnoreCollision per candidate pair plus the IgnoreCollision writes the Unity side adds (Writes).</summary>
    public struct SU34SweepStats
    {
        public int Colliders, Usable, Examined, SameBody, Far, Candidates, Writes;
        public long NativeCalls => (long)Colliders * SU34PairSweep.PrecomputeCallsPerCollider + Candidates + Writes;

        public override string ToString() => "colliders " + Colliders + " (usable " + Usable + "), pairs examined " + Examined + ", same body " + SameBody +
            ", far " + Far + ", candidates " + Candidates + ", writes " + Writes + ", native calls ~" + NativeCalls;
    }

    /// <summary>Reusable buffers of SU34PairSweep (one per SU34Contacts; no allocation once grown).</summary>
    public sealed class SU34SweepScratch
    {
        internal float[] Keys = new float[256];
        internal int[] Index = new int[256];
        internal void Ensure(int n)
        {
            if (Keys.Length >= n) return;
            int m = Math.Max(n, Keys.Length * 2);
            Keys = new float[m]; Index = new int[m];
        }
    }

    /// <summary>C5: the managed part of the contact-exclusion full pass. Every per-collider native value (usable, rigidbody id, instance id,
    /// root-frame box) is read ONCE in Collect; this pass touches only managed arrays, so the Unity side makes native calls only for the
    /// candidate pairs it returns (near hulls, or any pair with a moving collider). Static hulls are paired by sort-and-sweep on the root-frame
    /// min x (O(n log n + k) instead of n^2 / 2 pair tests); moving colliders (canopy, mounts) pair with every usable collider, as in 0.1.0.
    /// The 0.1.0 loop made ~5 native calls per examined pair (n^2 / 2 pairs).</summary>
    public static class SU34PairSweep
    {
        /// <summary>Native reads per collider in Collect (null test, enabled, gameObject, activeInHierarchy, attachedRigidbody).</summary>
        public const int PrecomputeCallsPerCollider = 5;
        /// <summary>Native calls per examined pair of the 0.1.0 loop (Usable(b) 4 + attachedRigidbody 1), for the comparison in the log / test.</summary>
        public const int OldCallsPerExaminedPair = 5;

        /// <summary>Order-independent pair key from two instance ids.</summary>
        public static long Key(int idA, int idB)
        {
            int x = idA, y = idB;
            if (x > y) { int t = x; x = y; y = t; }
            return ((long)x << 32) | (uint)y;
        }

        static void Emit(List<int> outPairs, int i, int j)
        {
            if (i < j) { outPairs.Add(i); outPairs.Add(j); } else { outPairs.Add(j); outPairs.Add(i); }
        }

        /// <summary>Writes candidate pairs (i, j), i &lt; j, as two ints each into outPairs (cleared first; each pair once). A pair is a candidate
        /// when both colliders are usable, their bodies differ (body id 0 = no rigidbody; two body-less colliders count as one body, as in
        /// 0.1.0), and either one moves relative to the airframe or their root-frame boxes are valid and within margin. Same set as the 0.1.0
        /// all-pairs loop (logic-test T11 compares against a brute-force reference).</summary>
        public static SU34SweepStats Sweep(int n, List<bool> usable, List<int> body, List<bool> movable, List<SU34Aabb> bounds, float margin, List<int> outPairs,
            SU34SweepScratch scratch)
        {
            var st = new SU34SweepStats { Colliders = n };
            outPairs.Clear();
            scratch.Ensure(n);
            var keys = scratch.Keys; var idx = scratch.Index;
            int m = 0;
            for (int i = 0; i < n; i++)
            {
                if (!usable[i]) continue;
                st.Usable++;
                if (movable[i]) continue;
                var bi = bounds[i];
                if (!bi.Valid) continue;          // never near anything; still paired by the moving colliders below
                keys[m] = bi.MinX; idx[m] = i; m++;
            }
            Array.Sort(keys, idx, 0, m);
            // static x static: sort-and-sweep on min x. R3: the break is the x half of SU34Aabb.Near written as the SAME float expression
            // (bj.MinX - margin <= bi.MaxX); keys[c] - margin is monotone in keys[c], so once it exceeds bi.MaxX no later key is near.
            for (int a = 0; a < m; a++)
            {
                int i = idx[a]; var bi = bounds[i]; int bodyI = body[i];
                for (int c = a + 1; c < m; c++)
                {
                    if (keys[c] - margin > bi.MaxX) break;
                    int j = idx[c];
                    st.Examined++;
                    if (body[j] == bodyI) { st.SameBody++; continue; }
                    if (!SU34Aabb.Near(bi, bounds[j], margin)) { st.Far++; continue; }
                    st.Candidates++;
                    Emit(outPairs, i, j);
                }
            }
            // moving x every usable collider (a moving pair once: from its lower index)
            for (int i = 0; i < n; i++)
            {
                if (!usable[i] || !movable[i]) continue;
                int bodyI = body[i];
                for (int j = 0; j < n; j++)
                {
                    if (j == i || !usable[j] || (movable[j] && j < i)) continue;
                    st.Examined++;
                    if (body[j] == bodyI) { st.SameBody++; continue; }
                    st.Candidates++;
                    Emit(outPairs, i, j);
                }
            }
            return st;
        }
    }

    /// <summary>What to do with a tracked ignore pair that is being given up (detach, rebuild, switch off).</summary>
    public enum SU34ReleaseAction
    {
        /// <summary>Leave the pair ignored for good and stop tracking it (an ejection-clearance collider is involved: hatch / seat / crew).</summary>
        KeepIgnored,
        /// <summary>Stop tracking without a Physics call (a collider is gone, inactive or disabled: PhysX already dropped the flag).</summary>
        Drop,
        /// <summary>Restore the contact now (the hulls are clear).</summary>
        Restore,
        /// <summary>Keep ignoring until the hulls separate (restoring an overlapping pair makes PhysX launch the part).</summary>
        Wait,
    }

    /// <summary>C4: the colliders of every ejection-clearance watch (hatch, seat, crew). A pair that contains one is NEVER restored by the contact
    /// exclusion's release paths (detach, rebuild, switch off, pending), during the clearance window or after it: the hatch is debris.</summary>
    public sealed class SU34ReleaseGate<T> where T : class
    {
        readonly HashSet<T> held = new HashSet<T>();
        /// <summary>Protected colliders.</summary>
        public int Count => held.Count;
        /// <summary>Release requests refused so far (QA counter).</summary>
        public int Refused { get; private set; }

        public bool Protect(T c) => c != null && held.Add(c);
        public bool IsProtected(T c) => c != null && held.Count > 0 && held.Contains(c);

        /// <summary>The release decision for a pair: protected first (no Physics call ever), then usability, then overlap.</summary>
        public SU34ReleaseAction Classify(T a, T b, bool bothUsable, bool overlapping)
        {
            if (IsProtected(a) || IsProtected(b)) { Refused++; return SU34ReleaseAction.KeepIgnored; }
            if (a == null || b == null || !bothUsable) return SU34ReleaseAction.Drop;
            return overlapping ? SU34ReleaseAction.Wait : SU34ReleaseAction.Restore;
        }

        /// <summary>Forgets protected entries the caller reports as destroyed (Unity: collider == null). Returns how many were removed.</summary>
        public int Prune(Predicate<T> dead) => held.RemoveWhere(dead);

        public void Clear() => held.Clear();
    }

    /// <summary>C3: remembers the original value (shared material / shared mesh) of every target the instruments change, once per target, so
    /// a failed node, a failed screen, ScreensFail and OnDestroy put the originals back BEFORE the owned materials / meshes are destroyed.</summary>
    public sealed class SU34SwapLedger<TTarget, TValue> where TTarget : class where TValue : class
    {
        readonly List<TTarget> targets = new List<TTarget>();
        readonly List<TValue> originals = new List<TValue>();
        public int Count => targets.Count;

        int IndexOf(TTarget t) { for (int i = 0; i < targets.Count; i++) if (ReferenceEquals(targets[i], t)) return i; return -1; }

        /// <summary>Records the target's original value; a second record of the same target keeps the first original. False for null / known.</summary>
        public bool Record(TTarget t, TValue original)
        {
            if (t == null || IndexOf(t) >= 0) return false;
            targets.Add(t); originals.Add(original);
            return true;
        }

        public bool Has(TTarget t) => t != null && IndexOf(t) >= 0;

        /// <summary>Puts the original back on one target when it still shows one of OUR values (ours(current)); someone else's later change
        /// is left alone. The target is forgotten either way. True when the original was written.</summary>
        public bool Restore(TTarget t, Func<TTarget, TValue> get, Action<TTarget, TValue> set, Func<TValue, bool> ours)
        {
            int i = t != null ? IndexOf(t) : -1;
            if (i < 0) return false;
            var orig = originals[i];
            targets.RemoveAt(i); originals.RemoveAt(i);
            var cur = get(t);
            if (cur == null || !ours(cur)) return false;
            set(t, orig);
            return true;
        }

        /// <summary>Restores every target (each one guarded: one failing target never stops the others). Returns written count; failures out.</summary>
        public int RestoreAll(Func<TTarget, TValue> get, Action<TTarget, TValue> set, Func<TValue, bool> ours, out int failures)
        {
            int n = 0; failures = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                try
                {
                    var cur = get(targets[i]);
                    if (cur != null && ours(cur)) { set(targets[i], originals[i]); n++; }
                }
                catch (Exception) { failures++; }
            }
            targets.Clear(); originals.Clear();
            return n;
        }
    }

    // R4 (R2a): the instrument enums (formerly private in SU34Instruments) live here so the offline test parses nodes with the SAME name lists.
    // Order is load-bearing (value / light arrays are indexed by them); Count is a sentinel, never a node name.
    public enum SU34GaugeKind { Needle, Card, Ball, Flag, Lamp, Annun, Digit }
    public enum SU34GaugeSource { SpeedKmh, Mach, AltM, ClimbMs, G, GMax, AoA, FuelT, Hyd1, Hyd2, RPM, EGT, OilP, OilT, FuelP, Heading, BearingRel, Drift, GroundKmh, FuelKg, Attitude, Valid, BearingValid, EngineValid, Count }
    public enum SU34GaugeLight { GearNose, GearL, GearR, FireEngine, Fire, HydFail, Gear, FuelLow, LowAlt, EngFail, WingDmg, TailDmg, AoACrit, FuseDmg, FuelLeak, EngDmg, Brake, OverG, CabinDmg, Count }

    /// <summary>R4: the node name lists SU34NodeSpec.Parse resolves against. Sources / Lights stop BEFORE the Count sentinel, so a node naming
    /// 'Count' is rejected as unknown (0.1.0 used Enum.GetNames, which accepted it: index == array length -> IndexOutOfRange at refresh).</summary>
    public static class SU34NodeNames
    {
        public static readonly string[] Kinds = Enum.GetNames(typeof(SU34GaugeKind));
        public static readonly string[] Sources = WithoutSentinel(typeof(SU34GaugeSource), (int)SU34GaugeSource.Count);
        public static readonly string[] Lights = WithoutSentinel(typeof(SU34GaugeLight), (int)SU34GaugeLight.Count);
        public static readonly int[] LampKinds = { (int)SU34GaugeKind.Lamp, (int)SU34GaugeKind.Annun };
        public const int BallKind = (int)SU34GaugeKind.Ball, DigitKind = (int)SU34GaugeKind.Digit;

        /// <summary>The enum's names in value order for values 0 .. count - 1 (the trailing Count sentinel left out).</summary>
        public static string[] WithoutSentinel(Type enumType, int count)
        {
            var r = new string[count];
            for (int i = 0; i < count; i++) r[i] = Enum.GetName(enumType, i);
            return r;
        }

        public static SU34NodeSpec Parse(string name, string prefix, out string error) =>
            SU34NodeSpec.Parse(name, prefix, Kinds, Sources, Lights, LampKinds, BallKind, DigitKind, out error);
    }

    /// <summary>C3: one instrument / screen metadata node ("SU34I|kind|id|source|engine|wrap|rest|v:a,v:a,...|extra", COCKPIT.md) parsed and
    /// validated completely BEFORE anything in the cockpit is touched. Parse never throws: a malformed node returns null with the reason and is
    /// skipped (WarnOnce) while every other node binds.</summary>
    public sealed class SU34NodeSpec
    {
        public string Name, Id, SourceName;
        public bool Screen;
        /// <summary>Index into the caller's kind list (SU34Instruments.Kind order); -1 for a screen.</summary>
        public int Kind = -1;
        /// <summary>Index into the caller's source list (gauges) or light list (lamps / annunciators); -1 when not used.</summary>
        public int Source = -1, Light = -1, Engine;
        public float Wrap, Rest;
        public float[] Pv, Pa;
        // screen: face size and page
        public float W, H; public int Page = -1;
        // ball: rb, window, z0, z1, sky uv, earth uv, white uv, orange uv (12 floats) and labels (sky flag, pitch q, uv a, uv b)
        public float[] Ball; public bool[] LabelSky; public int[] LabelQ; public float[] LabelUv;
        // digit: place, half size, uv origin, uv step, blank digit, leading blank
        public int Place, Blank; public bool Lead; public float Hw, Hh, U0, V0, Du, Dv;

        static bool Fl(string s, out float v) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v);
        static bool In(string s, out int v) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

        static int Find(string[] list, string s, bool ignoreCase)
        {
            if (list == null || s == null) return -1;
            for (int i = 0; i < list.Length; i++) if (string.Equals(list[i], s, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return i;
            return -1;
        }

        /// <summary>Parses one node name. kinds = gauge kind names (case-insensitive), sources / lights = value and light names (exact), lampKinds
        /// = the kind indices that take a light instead of a source, ballKind / digitKind = the kinds with an extra field.</summary>
        public static SU34NodeSpec Parse(string name, string prefix, string[] kinds, string[] sources, string[] lights, int[] lampKinds, int ballKind, int digitKind,
            out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrEmpty(name)) { error = "empty node name"; return null; }
                var f = name.Split('|');
                if (f.Length < 2 || f[0] != prefix) { error = "unrecognized node (prefix)"; return null; }
                var s = new SU34NodeSpec { Name = name };
                if (f[1] == "screen")
                {
                    if (f.Length < 9) { error = "short screen node (" + f.Length + " fields, 9 needed)"; return null; }
                    s.Screen = true; s.Id = f[2];
                    var x = f[8].Split(',');
                    if (x.Length != 3) { error = "screen node without size w,h,page"; return null; }
                    if (!Fl(x[0], out s.W) || !Fl(x[1], out s.H)) { error = "screen size not a number"; return null; }
                    s.Page = SU34ScreenPages.PageOf(x[2]);
                    if (s.Page < 0) { error = "unknown screen page " + x[2]; return null; }
                    if (!SU34ScreenPages.FaceFits(s.Page, s.W, s.H)) { error = "screen size " + s.W + " x " + s.H + " does not fit page " + x[2]; return null; }
                    return s;
                }
                if (f.Length < 9) { error = "short instrument node (" + f.Length + " fields, 9 needed)"; return null; }
                s.Id = f[2]; s.SourceName = f[3];
                s.Kind = Find(kinds, f[1], true);
                if (s.Kind < 0) { error = "unknown kind " + f[1]; return null; }
                if (!In(f[4], out s.Engine)) { error = "engine index not an integer: " + f[4]; return null; }
                if (!Fl(f[5], out s.Wrap) || !Fl(f[6], out s.Rest)) { error = "wrap / rest not a number"; return null; }
                if (lampKinds != null && Array.IndexOf(lampKinds, s.Kind) >= 0)
                {
                    s.Light = Find(lights, f[3], false);
                    if (s.Light < 0 || f[3] == "Count") { s.Light = -1; error = "unknown light " + f[3]; return null; }
                }
                else
                {
                    s.Source = Find(sources, f[3], false);
                    if (s.Source < 0 || f[3] == "Count") { s.Source = -1; error = "unknown source " + f[3]; return null; }
                }
                if (f[7].Length > 0)
                {
                    var kv = f[7].Split(','); s.Pv = new float[kv.Length]; s.Pa = new float[kv.Length];
                    for (int k = 0; k < kv.Length; k++)
                    {
                        var p = kv[k].Split(':');
                        if (p.Length != 2 || !Fl(p[0], out s.Pv[k]) || !Fl(p[1], out s.Pa[k])) { error = "calibration pair " + (k + 1) + " malformed"; return null; }
                    }
                }
                if (s.Kind == ballKind && !ParseBall(s, f[8], out error)) return null;
                if (s.Kind == digitKind && !ParseDigit(s, f[8], out error)) return null;
                return s;
            }
            catch (Exception e) { error = "parse error " + e.GetType().Name; return null; }
        }

        static bool ParseBall(SU34NodeSpec s, string x, out string error)
        {
            error = null;
            var g = x.Split(';'); var v = g[0].Split(',');
            if (v.Length < 12) { error = "ball extra has " + v.Length + " numbers, 12 needed"; return false; }
            s.Ball = new float[12];
            for (int i = 0; i < 12; i++) if (!Fl(v[i], out s.Ball[i])) { error = "ball number " + (i + 1) + " malformed"; return false; }
            if (!(s.Ball[0] > 0f) || !(s.Ball[1] > 0f)) { error = "ball radius / window must be > 0"; return false; }
            var ls = g.Length > 1 && g[1].Length > 0 ? g[1].Split('/') : new string[0];
            s.LabelSky = new bool[ls.Length]; s.LabelQ = new int[ls.Length]; s.LabelUv = new float[ls.Length * 4];
            for (int i = 0; i < ls.Length; i++)
            {
                var l = ls[i].Split(':');
                if (l.Length < 6 || !In(l[1], out s.LabelQ[i])) { error = "ball label " + (i + 1) + " malformed"; return false; }
                s.LabelSky[i] = l[0] == "sky";
                for (int k = 0; k < 4; k++) if (!Fl(l[2 + k], out s.LabelUv[i * 4 + k])) { error = "ball label " + (i + 1) + " uv malformed"; return false; }
            }
            return true;
        }

        static bool ParseDigit(SU34NodeSpec s, string x, out string error)
        {
            error = null;
            var v = x.Split(',');
            if (v.Length < 9) { error = "digit extra has " + v.Length + " fields, 9 needed"; return false; }
            if (!In(v[0], out s.Place) || !Fl(v[1], out s.Hw) || !Fl(v[2], out s.Hh) || !Fl(v[3], out s.U0) || !Fl(v[4], out s.V0) || !Fl(v[5], out s.Du)
                || !Fl(v[6], out s.Dv) || !In(v[7], out s.Blank)) { error = "digit extra malformed"; return false; }
            if (s.Place < 0 || s.Place > 6 || s.Blank < 0 || s.Blank > 10) { error = "digit place / blank out of range"; return false; }
            s.Lead = v[8] == "1";
            return true;
        }
    }

    public static class SU34PlanCentreLogic
    {
        /// <summary>C2: the root-frame centre of a live part from its collider boxes, leaving out the boxes flagged skip (colliders under a
        /// spawned weapon mount / store: loadout-dependent, they moved part centres off the plan). False when no box is left (the caller then
        /// uses the part transform).</summary>
        public static bool Centre(List<SU34Aabb> boxes, List<bool> skip, out float x, out float y, out float z)
        {
            var box = SU34Aabb.Empty;
            for (int i = 0; i < boxes.Count; i++)
            {
                if (skip != null && i < skip.Count && skip[i]) continue;
                var b = boxes[i];
                if (!b.Valid) continue;
                box.Encapsulate(b.MinX, b.MinY, b.MinZ); box.Encapsulate(b.MaxX, b.MaxY, b.MaxZ);
            }
            x = y = z = float.NaN;
            if (!box.Valid) return false;
            x = (box.MinX + box.MaxX) * .5f; y = (box.MinY + box.MaxY) * .5f; z = (box.MinZ + box.MaxZ) * .5f;
            return true;
        }
    }

    /// <summary>R8 D166: where the TargetCam face emission comes from on one driver tick.</summary>
    public enum SU34FaceSource { Black, TacScreen, Rule }

    /// <summary>R8 D166 (SU34TargetCamFace.cs): the pure rules of the runtime TargetCam face. The builder saves SU34_TargetCamFace with no
    /// RenderTexture and black emission (Blueprinter cannot patch a material texture slot); the runtime puts an instance SU34_TargetCamFace_Live
    /// (emission map = the TargetCam camera's targetTexture) on TargetCam.targetScreenRenderer and drives its _EmissionColor every Period s.</summary>
    public static class SU34TargetCamFaceLogic
    {
        /// <summary>The built face material (SU34StatusUiTacScreen.TargetCamFaceMaterial) and the runtime instance name the QA harness reads.</summary>
        public const string BuiltMaterial = "SU34_TargetCamFace", LiveMaterial = "SU34_TargetCamFace_Live";
        /// <summary>Driver period (s) = native TacScreen.Update's own 0.05 s cadence (TacScreen.cs:268-273).</summary>
        public const float Period = 0.05f;

        /// <summary>True when a renderer's material is the built face (bound once per TargetCam; a "(Instance)" copy made by any
        /// renderer.material read counts too).</summary>
        public static bool IsBuiltFace(string materialName) =>
            materialName != null && (materialName == BuiltMaterial || materialName == BuiltMaterial + " (Instance)");

        /// <summary>Native TacScreen.Update emission factor (TacScreen.cs:274-283): 2 by day, 0.5 when timeOfDay &lt; 6 or &gt; 18, divided by 5
        /// without post-processing (LevelInfo.PostProcessing disabled, e.g. night vision). _EmissionColor = Color.white x factor.</summary>
        public static float RuleFactor(float timeOfDay, bool postProcessing)
        {
            float n = 2f;
            if (timeOfDay < 6f || timeOfDay > 18f) n = .5f;
            if (!postProcessing) n /= 5f;
            return n;
        }

        /// <summary>Camera off: black. Camera on: the aircraft TacScreen.screenMaterial _EmissionColor when it can be read (the value native
        /// TacScreen.Update drives), else the rule.</summary>
        public static SU34FaceSource Source(bool camOn, bool tacReadable) => !camOn ? SU34FaceSource.Black : tacReadable ? SU34FaceSource.TacScreen : SU34FaceSource.Rule;

        /// <summary>Scalar emission factor of one tick (tacValue = the TacScreen emission r channel when readable).</summary>
        public static float Factor(bool camOn, bool tacReadable, float tacValue, float timeOfDay, bool postProcessing)
        {
            switch (Source(camOn, tacReadable && !float.IsNaN(tacValue) && !float.IsInfinity(tacValue)))
            {
                case SU34FaceSource.Black: return 0f;
                case SU34FaceSource.TacScreen: return tacValue;
                default: return RuleFactor(timeOfDay, postProcessing);
            }
        }

        /// <summary>Stop rule: keep driving only while the TargetCam is alive, the renderer exists and still carries OUR live material
        /// (native TargetCam_OnDetach puts GameAssets.BSOD on it and destroys the TargetCam, TargetCam.cs:176-185).</summary>
        public static bool KeepDriving(bool targetCamAlive, bool rendererAlive, bool rendererShowsLive) => targetCamAlive && rendererAlive && rendererShowsLive;

        /// <summary>A tick is due every Period s (a clock that went backwards, e.g. a level reload, is due at once).</summary>
        public static bool Due(float now, float last, float period) => float.IsNaN(last) || now < last || now - last >= period;
    }

    /// <summary>Su-34 0.1.4 AI-only takeoff and landing flight assist (SU34AiFlightAssist.cs): pure, zero-Unity arithmetic tested offline in LogicTest.
    /// Signs match Unity left-handed aircraft frame and decompiled Nuclear Option ControlsFilter / AutopilotPlane:
    ///   * pitchDeg: nose up positive = asin(clamp(forward.y, -1, 1)) * Rad2Deg.
    ///   * pitchRateDeg: nose up positive = -localAngularVelocity.x * Rad2Deg (ControlsFilter.cs:241, 263).
    ///   * inputs.pitch: negative = pull stick aft (nose up); positive = push stick forward (nose down).
    ///   * bankDeg: right wing down positive = atan2(-right.y, up.y) * Rad2Deg.
    ///   * rollRateDeg: right roll positive = -localAngularVelocity.z * Rad2Deg; inputs.roll &gt; 0 rolls right.</summary>
    public static class SU34AiFlightLogic
    {
        const double Rad2Deg = 180.0 / Math.PI;

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        static float Clamp1(float v) => v < -1f ? -1f : v > 1f ? 1f : v;

        /// <summary>Pitch angle (deg, nose up positive) from forward.y.</summary>
        public static float PitchDeg(float forwardY) => Finite(forwardY) ? (float)(Math.Asin(Clamp(forwardY, -1f, 1f)) * Rad2Deg) : float.NaN;

        /// <summary>Pitch rate q (deg/s, nose up positive) from localAngularVelocity.x (rad/s).</summary>
        public static float PitchRateDeg(float localAngularVelocityX) => Finite(localAngularVelocityX) ? (float)(-localAngularVelocityX * Rad2Deg) : float.NaN;

        /// <summary>Bank angle (deg, right wing down positive) from right.y and up.y.</summary>
        public static float BankDeg(float rightY, float upY) => (Finite(rightY) && Finite(upY)) ? (float)(Math.Atan2(-rightY, upY) * Rad2Deg) : float.NaN;

        /// <summary>Roll rate p (deg/s, right roll positive) from localAngularVelocity.z (rad/s).</summary>
        public static float RollRateDeg(float localAngularVelocityZ) => Finite(localAngularVelocityZ) ? (float)(-localAngularVelocityZ * Rad2Deg) : float.NaN;

        /// <summary>Linear fade: 1 at or below start, 0 at or above end, linear between; 0 for non-finite inputs.</summary>
        public static float Fade(float x, float start, float end)
        {
            if (!Finite(x) || !Finite(start) || !Finite(end)) return 0f;
            if (x >= end) return 0f;
            if (x <= start || !(end > start)) return 1f;
            return 1f - (x - start) / (end - start);
        }

        /// <summary>Minimum rotation IAS (m/s) scaled with sqrt(mass / refMass), floored at minRotSpeed.</summary>
        public static float MinRotationSpeed(float takeoffSpeed, float massKg, float refMassKg, float speedFactor, float minRotSpeed)
        {
            float vTo = Finite(takeoffSpeed) && takeoffSpeed > 40f ? takeoffSpeed : 106f;
            float m = Finite(massKg) ? Clamp(massKg, 18000f, 50000f) : refMassKg;
            float refM = Finite(refMassKg) && refMassKg > 1000f ? refMassKg : 36000f;
            float v = speedFactor * vTo * (float)Math.Sqrt(m / refM);
            return v > minRotSpeed ? v : minRotSpeed;
        }

        /// <summary>Pre-FBW takeoff pitch command (negative = nose up, positive = nose down). Guards early rotation below vRotMin,
        /// enforces a smooth tailstrike ceiling at lowCapDeg below lowAltM (tailstrike = 13.2 deg), and calms climbout to climbCapDeg up to climbAltM.</summary>
        public static float TakeoffPitch(float rawPitch, float radarAlt, float ias, float pitchDeg, float pitchRateDeg,
            float vRotMin, float lowAltM, float lowCapDeg, float climbAltM, float climbCapDeg)
        {
            if (!Finite(rawPitch) || !Finite(radarAlt) || !Finite(ias) || !Finite(pitchDeg) || !Finite(pitchRateDeg)) return rawPitch;
            float p = Clamp1(rawPitch);
            if (radarAlt < 1f && ias < vRotMin && p < 0f)
                p = 0f;
            if (radarAlt < lowAltM)
            {
                if (pitchDeg > lowCapDeg - 2.5f && p < 0f)
                    p *= Clamp01((lowCapDeg - pitchDeg) / 2.5f);
                if (pitchDeg > lowCapDeg || (pitchDeg > lowCapDeg - 1.5f && pitchRateDeg > 4f))
                {
                    float push = Math.Max(0f, (pitchDeg - lowCapDeg) * 0.12f + Math.Max(0f, pitchRateDeg - 2f) * 0.03f);
                    float capPush = push > 0.35f ? 0.35f : push;
                    if (p < capPush) p = capPush;
                }
            }
            else if (radarAlt < climbAltM)
            {
                if (pitchDeg > climbCapDeg - 2f && p < 0f)
                    p *= Clamp01((climbCapDeg - pitchDeg) / 2f);
            }
            return Clamp1(p);
        }

        /// <summary>Pre-FBW stabilized-approach flare and tailstrike pitch guard: cushions sink rates steeper than 3.0 m/s below flareAltM
        /// while strictly preventing nose-up pulls past maxFlarePitchDeg below 10 m AGL.</summary>
        public static float ApproachPitch(float rawPitch, float radarAlt, float vertSpeedMs, float pitchDeg, float flareAltM, float maxFlarePitchDeg)
        {
            if (!Finite(rawPitch) || !Finite(radarAlt) || !Finite(vertSpeedMs) || !Finite(pitchDeg)) return rawPitch;
            float p = Clamp1(rawPitch);
            if (radarAlt < flareAltM && vertSpeedMs < -3.0f && pitchDeg < maxFlarePitchDeg - 1.0f)
            {
                float flareAdd = Math.Min(0.35f, (-vertSpeedMs - 2.5f) * 0.08f);
                if (p > -flareAdd) p = -flareAdd;
            }
            if (radarAlt < 10f && pitchDeg > maxFlarePitchDeg - 1.0f && p < 0f)
                p *= Clamp01((maxFlarePitchDeg - pitchDeg) / 1.0f);
            return Clamp1(p);
        }

        /// <summary>Pre-FBW landing rollout derotation pitch: smoothly lowers the nose at -2.5 deg/s (-1.0 deg/s below 1.5 deg) until
        /// the nose wheel contacts, then keeps gentle neutral/down pressure [0, 0.15].</summary>
        public static float RolloutPitch(float rawPitch, float pitchDeg, float pitchRateDeg, bool noseOnGround)
        {
            if (!Finite(rawPitch) || !Finite(pitchDeg) || !Finite(pitchRateDeg)) return rawPitch;
            if (!noseOnGround)
            {
                float qTgt = pitchDeg > 1.5f ? -2.5f : -1.0f;
                return Clamp((pitchRateDeg - qTgt) * 0.06f, -0.20f, 0.35f);
            }
            return Clamp(rawPitch, 0f, 0.15f);
        }

        /// <summary>True when a flared main-wheel touchdown should transition Stabilized_Approach -> Touched_Down (native checks radarAlt &lt; 0.1 m,
        /// which misses clean flared touchdowns where root radarAlt is 0.22..0.36 m).</summary>
        public static bool ShouldSwitchTouchedDown(bool mainOnGround, float radarAlt, float ias, float adjLandingSpeed)
        {
            if (!mainOnGround || !Finite(radarAlt) || !Finite(ias)) return false;
            float adj = Finite(adjLandingSpeed) && adjLandingSpeed > 50f ? adjLandingSpeed : 100f;
            return radarAlt < 0.85f && ias < adj + 45f;
        }

        /// <summary>Pattern throttle cap in Joining_Pattern so the aircraft arrives on final near approach speed rather than cornerSpeed + dist*0.02.</summary>
        public static float PatternThrottleCap(float ias, float adjLandingSpeed, float cruiseThrottle)
        {
            float maxT = Finite(cruiseThrottle) ? Clamp01(cruiseThrottle) : 0.88f;
            if (!Finite(ias)) return maxT;
            float adj = Finite(adjLandingSpeed) && adjLandingSpeed > 50f ? adjLandingSpeed : 100f;
            float target = adj + 45f;
            return Clamp(0.55f - (ias - target) * 0.03f, 0f, maxT);
        }

        /// <summary>Rollout brake ramp: gentle 0.25 initial braking while on main wheels only (first 0.3 s), ramping smoothly to 1.0.</summary>
        public static float RolloutBrake(float timeOnGround, bool noseOnGround)
        {
            if (!Finite(timeOnGround) || timeOnGround < 0f) return 0.25f;
            if (timeOnGround > 0.3f || noseOnGround) return Clamp01(Math.Max(0.25f, timeOnGround * 1.5f));
            return 0.25f;
        }

        /// <summary>Wings-level post-FBW roll hold command: -rollGain * bankDeg - rateGain * rollRateDeg.</summary>
        public static float RollCommand(float bankDeg, float rollRateDeg, float rollGain, float rateGain) =>
            -rollGain * bankDeg - rateGain * rollRateDeg;

        /// <summary>Blends post-FBW roll with wings-level command by weight w in [0, 1].</summary>
        public static float BlendRoll(float nativeRoll, float command, float weight)
        {
            if (!Finite(command)) return nativeRoll;
            float n = Finite(nativeRoll) ? nativeRoll : 0f;
            float w = Finite(weight) ? Clamp01(weight) : 0f;
            if (w >= 1f) return Clamp1(command);
            return Clamp1(n + w * (Clamp1(command) - n));
        }
    }

    /// <summary>Pure decision logic for the 0.1.5 player takeoff anti-flip stability guard (SU34TakeoffStability.cs).
    /// Prevents full-stick takeoff pitch backflips/tailstrikes (FBW pitchAdjuster runway windup + 2.0/s unwind lag),
    /// high-speed nose-wheel steering rollover flips, and immediate liftoff wingtip/roll flips while strictly inert
    /// once gear retracts or the aircraft climbs above 14 m AGL / 130 m/s.</summary>
    public static class SU34TakeoffStabilityLogic
    {
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        static float Clamp1(float v) => v < -1f ? -1f : v > 1f ? 1f : v;

        /// <summary>True when the takeoff anti-flip envelope is active (gear not locked retracted, below maxAlt and maxIas).</summary>
        public static bool Active(bool gearDeployed, bool onGround, float radarAlt, float ias, float maxAltM, float maxIasMs) =>
            gearDeployed && Finite(radarAlt) && Finite(ias) && ias < maxIasMs && (onGround || radarAlt < maxAltM);

        /// <summary>Mass-scaled safe rotation speed (m/s): 60 m/s light (24 t) -> 76 m/s heavy (39.5 t).</summary>
        public static float SafeRotSpeed(float massKg, float refMassKg, float refSpeedMs, float minMs, float maxMs)
        {
            float m = Finite(massKg) ? Clamp(massKg, 18000f, 50000f) : refMassKg;
            float rm = Finite(refMassKg) && refMassKg > 1000f ? refMassKg : 31000f;
            return Clamp(refSpeedMs * (float)Math.Sqrt(m / rm), minMs, maxMs);
        }

        /// <summary>High-speed ground-roll steering attenuation: 1.0 at or below startMs, tapering smoothly to minScale at endMs.</summary>
        public static float GroundYaw(float rawYaw, bool onGround, float ias, float startMs, float endMs, float minScale)
        {
            if (!onGround || !Finite(rawYaw) || !Finite(ias)) return rawYaw;
            if (ias <= startMs || !(endMs > startMs)) return Clamp1(rawYaw);
            float t = Clamp01((ias - startMs) / (endMs - startMs));
            float scale = 1f - (1f - Clamp01(minScale)) * t;
            return Clamp1(rawYaw * scale);
        }

        /// <summary>Pre-FBW takeoff pitch envelope (negative = nose up, positive = nose down). Never interferes with nose-down push.</summary>
        public static float PrePitch(float rawPitch, bool onGround, float radarAlt, float ias, float throttle, float vRotMs,
            float pitchDeg, float pitchRateDeg, float aoaDeg, float groundAltM, float maxAltM, float groundCapDeg, float liftoffAoACapDeg,
            float climbAoAGainDeg, float preRotBandMs, float preRotMaxPull, float takeoffThr)
        {
            if (!Finite(rawPitch) || !Finite(radarAlt) || !Finite(ias) || !Finite(pitchDeg) || !Finite(pitchRateDeg) || !Finite(aoaDeg))
                return rawPitch;
            float p = Clamp1(rawPitch);
            if (p >= 0f) return p;

            if (onGround || radarAlt < groundAltM)
            {
                if (onGround && Finite(throttle) && throttle > takeoffThr && ias < vRotMs)
                {
                    float frac = Clamp01((ias - (vRotMs - preRotBandMs)) / Math.Max(preRotBandMs, 1f)) * preRotMaxPull;
                    return Math.Max(p, -frac);
                }
                float effP = pitchDeg + 0.50f * Math.Max(0f, pitchRateDeg);
                if (effP >= groundCapDeg)
                    return Math.Min(0.35f, (effP - groundCapDeg) * 0.14f);
                if (effP > groundCapDeg - 3.5f)
                    return Math.Max(p, -Clamp01((groundCapDeg - effP) / 3.5f));
                return p;
            }

            float tAlt = Clamp01((radarAlt - groundAltM) / Math.Max(maxAltM - groundAltM, 1f));
            float aoaCap = liftoffAoACapDeg + climbAoAGainDeg * tAlt;
            float effA = aoaDeg + 0.45f * Math.Max(0f, pitchRateDeg);
            if (effA >= aoaCap)
                return Math.Min(0.45f, (effA - aoaCap) * 0.12f);
            if (effA > aoaCap - 4.0f)
                return Math.Max(p, -Clamp01((aoaCap - effA) / 4.0f));
            return p;
        }

        /// <summary>Post-FBW instant stabilator anti-backflip clamp (eliminates FlyByWire 2.0/s pitchAdjuster unwind lag).</summary>
        public static float PostPitch(float fbwPitch, bool onGround, float radarAlt, float pitchDeg, float pitchRateDeg, float aoaDeg,
            float groundAltM, float maxAltM, float groundCapDeg, float liftoffAoACapDeg, float climbAoAGainDeg)
        {
            if (!Finite(fbwPitch) || !Finite(radarAlt) || !Finite(pitchDeg) || !Finite(pitchRateDeg) || !Finite(aoaDeg))
                return fbwPitch;
            float p = Clamp1(fbwPitch);
            if (onGround || radarAlt < groundAltM)
            {
                float effP = pitchDeg + 0.48f * Math.Max(0f, pitchRateDeg);
                if (effP > groundCapDeg)
                    return Clamp1(Math.Max(p, Math.Min(0.65f, (effP - groundCapDeg) * 0.22f)));
                if (effP > groundCapDeg - 2.0f && p < 0f)
                    return Math.Max(p, -Clamp01((groundCapDeg - effP) / 2.0f));
                return p;
            }

            float tAlt = Clamp01((radarAlt - groundAltM) / Math.Max(maxAltM - groundAltM, 1f));
            float aoaCap = liftoffAoACapDeg + climbAoAGainDeg * tAlt;
            float effA = aoaDeg + 0.45f * Math.Max(0f, pitchRateDeg);
            if (effA > aoaCap)
                return Clamp1(Math.Max(p, Math.Min(0.70f, (effA - aoaCap) * 0.20f)));
            if (effA > aoaCap - 3.0f && p < 0f)
                return Math.Max(p, -Clamp01((aoaCap - effA) / 3.0f));
            return p;
        }

        /// <summary>Smoothly unwinds FlyByWire.pitchAdjuster toward clamped post-FBW pitch so no nose-up integrator windup persists.</summary>
        public static float SyncAdjuster(float adjuster, float clampedPitch, float dt)
        {
            if (!Finite(adjuster) || !Finite(clampedPitch) || !Finite(dt) || dt <= 0f) return adjuster;
            if (clampedPitch <= adjuster) return adjuster;
            return Clamp1(adjuster + (clampedPitch - adjuster) * Clamp01(6f * dt));
        }

        /// <summary>Post-FBW runway &amp; immediate-liftoff roll-flip damping (soft bank ceiling + roll-rate damping, fading out by endAltM).</summary>
        public static float PostRoll(float fbwRoll, bool onGround, float radarAlt, float bankDeg, float rollRateDeg,
            float startAltM, float endAltM, float softBankDeg, float bankGain, float rateDamp)
        {
            if (!Finite(fbwRoll) || !Finite(radarAlt) || !Finite(bankDeg) || !Finite(rollRateDeg)) return fbwRoll;
            float w = onGround ? 1f : SU34AiFlightLogic.Fade(radarAlt, startAltM, endAltM);
            if (!(w > 0f)) return Clamp1(fbwRoll);
            float excessBank = Math.Abs(bankDeg) > softBankDeg ? Math.Sign(bankDeg) * (Math.Abs(bankDeg) - softBankDeg) : 0f;
            float corr = -excessBank * bankGain - rollRateDeg * rateDamp;
            return Clamp1(fbwRoll + w * corr);
        }
    }
}
