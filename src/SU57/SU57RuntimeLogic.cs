// SU57RuntimeLogic: the pure decision logic of the Su-57 runtime features, with no Unity or game type, so that the offline console
// test (tools/logic-test) compiles this exact file. Each Unity-side feature reads native state, calls one of these functions and
// writes the result back; everything that can be wrong in the arithmetic is tested here.
//   * SU57Aabb                      root-frame AABBs and their proximity (generic own-part contact exclusion)
//   * SU57MassCenterLogic           which SU57_MassCenter_<key> child frame binds to a part
//   * SU57RootInertiaLogic          explicit root inertia tensor: validity, apply / skip decision, drift test, the +60 s log timer
//   * SU57ContactLogic              the configurable contact margin (clamp, NaN fallback) and the generic own-pair rule
//   * SU57KeyRules                  part-key pattern lists ("LEVCON;LEFlap"), the vapour-point table ("name>OwnerKey;...")
//   * SU57JamLogic                  wing-mechanization jam: a surface stops where it stands once its own part is damaged or detached
using System;
using System.Collections.Generic;
using System.Globalization;

namespace SU57Runtime
{
    /// <summary>Axis-aligned box in one frame (the aircraft root frame for own-part contacts).</summary>
    public struct SU57Aabb
    {
        public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public bool Valid;

        public static SU57Aabb Empty => new SU57Aabb { MinX = float.PositiveInfinity, MinY = float.PositiveInfinity, MinZ = float.PositiveInfinity,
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
        public static SU57Aabb FromLocalBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ, float[] m)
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
        public static bool Near(in SU57Aabb a, in SU57Aabb b, float margin)
        {
            if (!a.Valid || !b.Valid) return false;
            return a.MinX - margin <= b.MaxX && b.MinX - margin <= a.MaxX
                && a.MinY - margin <= b.MaxY && b.MinY - margin <= a.MaxY
                && a.MinZ - margin <= b.MaxZ && b.MinZ - margin <= a.MaxZ;
        }
    }

    public static class SU57MassCenterLogic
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
    public enum SU57RootInertiaSkip
    {
        None,
        /// <summary>[Features] RootInertia = false.</summary>
        SwitchOff,
        /// <summary>The design carries no explicit tensor (SU57Names.RootInertiaExplicit false, design &lt;= 1.3).</summary>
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

    public static class SU57RootInertiaLogic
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
        public static SU57RootInertiaSkip Decide(bool switchOn, bool designExplicit, bool designValid, bool simulatedHere, bool simplePhysics,
            bool complexReached)
        {
            if (!switchOn) return SU57RootInertiaSkip.SwitchOff;
            if (!designExplicit) return SU57RootInertiaSkip.DesignAutomatic;
            if (!designValid) return SU57RootInertiaSkip.DesignInvalid;
            if (!simulatedHere) return SU57RootInertiaSkip.NotSimulated;
            if (simplePhysics) return SU57RootInertiaSkip.SimplePhysics;
            if (!complexReached) return SU57RootInertiaSkip.NotComplexYet;
            return SU57RootInertiaSkip.None;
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

    /// <summary>Own-part contact exclusion rules (MiG-31BM 0.1.53 generic module; skill runtime-companion.md).</summary>
    public static class SU57ContactLogic
    {
        public const float DefaultMargin = 0.1f;
        public const float MinMargin = 0.01f;
        public const float MaxMargin = 0.5f;

        /// <summary>The configured margin clamped to [0.01, 0.5] m; NaN or infinity falls back to 0.1 m (Mathf.Clamp passes NaN
        /// through, which would disable every exclusion: MiG-31 R083 review fix).</summary>
        public static float ResolveMargin(float configured)
        {
            if (float.IsNaN(configured) || float.IsInfinity(configured)) return DefaultMargin;
            if (configured < MinMargin) return MinMargin;
            if (configured > MaxMargin) return MaxMargin;
            return configured;
        }

        /// <summary>The generic rule: a collider pair of two DIFFERENT bodies of the own aircraft is excluded when either collider moves
        /// relative to the airframe (canopy, mounted store) or their root-frame AABBs come within the margin. Jointed pairs are
        /// included (a tensor can zero one link while both parts stay attached, Su-35 Runtime106). No part name or count enters.</summary>
        public static bool WantPair(bool sameBody, bool movableA, bool movableB, in SU57Aabb a, in SU57Aabb b, float margin)
        {
            if (sameBody) return false;
            if (movableA || movableB) return true;
            return SU57Aabb.Near(a, b, margin);
        }

        /// <summary>Indices (i, j), i &lt; j, of every wanted pair (offline reference of SU57Contacts.Rebuild, which runs the same
        /// predicate in place).</summary>
        public static List<KeyValuePair<int, int>> Pairs(int[] body, bool[] movable, SU57Aabb[] boxes, float margin)
        {
            var list = new List<KeyValuePair<int, int>>();
            int n = boxes.Length;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (WantPair(body[i] == body[j], movable[i], movable[j], boxes[i], boxes[j], margin)) list.Add(new KeyValuePair<int, int>(i, j));
            return list;
        }
    }

    /// <summary>Part-key lists and the vapour-point table read from the BepInEx config.</summary>
    public static class SU57KeyRules
    {
        static readonly char[] ListSep = { ';', ',' };

        /// <summary>"LEVCON; LEFlap" -> {"LEVCON", "LEFlap"} (trimmed, empty entries dropped, order kept, duplicates dropped).</summary>
        public static string[] ParseList(string text)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text)) return result.ToArray();
            foreach (var raw in text.Split(ListSep))
            {
                var s = raw.Trim();
                if (s.Length > 0 && !result.Contains(s)) result.Add(s);
            }
            return result.ToArray();
        }

        /// <summary>True when the part key matches a pattern: "*" matches every key; otherwise the key equals the pattern or starts
        /// with it followed by '_' or an upper-case letter ("LEFlap" matches LEFlapIn_L and LEFlapOut_R; "LEVCON" matches LEVCON_L;
        /// "Wing" matches "WingOuter_L" but not "Wingman"). Ordinal, case-sensitive.</summary>
        public static bool Matches(string key, string[] patterns)
        {
            if (key == null || patterns == null) return false;
            for (int i = 0; i < patterns.Length; i++)
            {
                var p = patterns[i];
                if (string.IsNullOrEmpty(p)) continue;
                if (p == "*") return true;
                if (string.Equals(key, p, StringComparison.Ordinal)) return true;
                if (key.Length > p.Length && key.StartsWith(p, StringComparison.Ordinal))
                {
                    char c = key[p.Length];
                    if (c == '_' || (c >= 'A' && c <= 'Z')) return true;
                }
            }
            return false;
        }

        /// <summary>"wingtipvortex_L>WingOuter_L; wingtipvortex_R>WingOuter_R" -> (point name, owner key) rows. A malformed row (no
        /// '>', an empty side, a repeated point name) is skipped and reported in <paramref name="errors"/>.</summary>
        public static List<KeyValuePair<string, string>> ParseOwnerTable(string text, List<string> errors)
        {
            var rows = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrEmpty(text)) return rows;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in text.Split(ListSep))
            {
                var s = raw.Trim();
                if (s.Length == 0) continue;
                int k = s.IndexOf('>');
                string name = k > 0 ? s.Substring(0, k).Trim() : "";
                string owner = k >= 0 ? s.Substring(k + 1).Trim() : "";
                if (name.Length == 0 || owner.Length == 0 || owner.IndexOf('>') >= 0) { errors?.Add("malformed row '" + s + "'"); continue; }
                if (!seen.Add(name)) { errors?.Add("repeated point '" + name + "'"); continue; }
                rows.Add(new KeyValuePair<string, string>(name, owner));
            }
            return rows;
        }
    }

    /// <summary>Wing mechanization jam (LEVCON / LE flaps): native ControlSurface and HighLiftDevice keep moving on a damaged part; the
    /// runtime stops a surface where it stands once its OWN part is below the jam threshold or detached (MiG-31 R083 slat rule; FS-41
    /// animated surfaces stop below 30 HP).</summary>
    public static class SU57JamLogic
    {
        public const float DefaultJamHitPoints = 30f;

        /// <summary>Operable = attached and hit points at or above the threshold. NaN hit points count as damaged.</summary>
        public static bool Operable(bool attached, float hitPoints, float jamBelow)
        {
            if (!attached) return false;
            if (float.IsNaN(hitPoints)) return false;
            return hitPoints >= jamBelow;
        }

        /// <summary>A jam is latched: once jammed, a surface stays jammed until a native repair (AeroPart.Repair: HP 100, attached)
        /// re-evaluates it. Returns the new jammed state.</summary>
        public static bool Step(bool wasJammed, bool attached, float hitPoints, float jamBelow, bool repaired)
        {
            if (repaired) return !Operable(attached, hitPoints, jamBelow);
            if (wasJammed) return true;
            return !Operable(attached, hitPoints, jamBelow);
        }

        /// <summary>The configured threshold clamped to [0, 100]; NaN or infinity falls back to the default 30.</summary>
        public static float ResolveThreshold(float configured)
        {
            if (float.IsNaN(configured) || float.IsInfinity(configured)) return DefaultJamHitPoints;
            return configured < 0f ? 0f : configured > 100f ? 100f : configured;
        }
    }

    /// <summary>First-stage engine fan rotor spin logic (FanRotor_L / FanRotor_R on the forward engine nacelles).
    /// Driven from native Turbojet.GetRPMRatio() with smooth spool-up/coast-down and airspeed windmilling when shut down
    /// while the nacelle stays attached; coasts to 0 when the nacelle detaches. Pure math for offline LogicTest.</summary>
    public static class SU57FanSpinLogic
    {
        /// <summary>Full-MIL (rpmRatio = 1.0) angular speed in deg/s. Chosen away from 60 Hz 22-blade stroboscopic multiples
        /// (981.8 deg/s = 1 blade/frame, 490.9 = 0.5) so both the 22 fan blades and the helical spinner read smoothly.</summary>
        public const float MilDegPerSec = 1340f;
        /// <summary>Upper clamp (deg/s) if an engine reports rpmRatio > 1.0 (e.g. afterburner overshoot).</summary>
        public const float MaxDegPerSec = 1540f;
        /// <summary>Visual floor for a running engine. Avoid repeating the 22-blade pattern at common refresh rates.</summary>
        public const float IdleDegPerSec = 316f;
        /// <summary>Airspeed windmilling factor (deg/s per m/s TAS) and cap (deg/s) for a shut-down attached engine in flight.</summary>
        public const float WindmillDegPerSecPerMs = 2.8f;
        public const float WindmillMaxDegPerSec = 320f;
        /// <summary>Exponential spool-up / coast-down time constants (seconds).</summary>
        public const float SpoolUpTau = 0.35f;
        public const float CoastDownTau = 1.40f;
        /// <summary>Maximum integration step (seconds) so a frame hitch never jumps the rotor unpredictably.</summary>
        public const float MaxStepDt = 0.25f;

        static float CleanNonNeg(float v, float max)
        {
            if (float.IsNaN(v) || float.IsInfinity(v) || v <= 0f) return 0f;
            return v > max ? max : v;
        }

        /// <summary>Spin sign about local +Z so the 3D twisted chrome leading edges slice forward into oncoming airflow on both sides
        /// (+1 on the starboard rotor, -1 on the X-mirrored port rotor).</summary>
        public static float SpinSign(bool isRightSide) => isRightSide ? 1f : -1f;

        /// <summary>Target rotor angular speed (deg/s, non-negative).</summary>
        public static float ComputeTargetDegPerSec(bool attached, bool engineEnabled, float rpmRatio, float airspeedMs)
        {
            if (!attached) return 0f;
            float rpm = CleanNonNeg(rpmRatio, 1.5f);
            float ias = CleanNonNeg(airspeedMs, 1000f);
            float powered = engineEnabled && !float.IsNaN(rpmRatio) && !float.IsInfinity(rpmRatio)
                ? Math.Max(IdleDegPerSec, Math.Min(MaxDegPerSec, rpm * MilDegPerSec)) : 0f;
            float windmill = Math.Min(WindmillMaxDegPerSec, ias * WindmillDegPerSecPerMs);
            return powered > windmill ? powered : windmill;
        }

        // Visual only. The effect follows the game's own lit flame, including its fade.
        public static float FlameLength(float burn, float ripple)
        {
            float b = CleanNonNeg(burn, 1f);
            return b <= 0 ? 0f : (.34f + .60f * b) * (1f + .040f * SU57CockpitLogic.Travel(ripple));
        }

        public static float CoreHeat(float rpm, float burn)
        {
            float r = CleanNonNeg(rpm, 1f);
            // Sixteen transparent nozzle faces overlap straight aft. Reduce the
            // burner contribution independently of the dry metal temperature.
            return .15f + 1.65f * r * r * r + 9f * CleanNonNeg(burn, 1f);
        }

        /// <summary>Smoothly step current angular speed (deg/s) toward target over dt seconds.</summary>
        public static float StepSpeed(float currentDegPerSec, float targetDegPerSec, float dt)
        {
            float cur = CleanNonNeg(currentDegPerSec, MaxDegPerSec);
            float tgt = CleanNonNeg(targetDegPerSec, MaxDegPerSec);
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return cur;
            float step = dt > MaxStepDt ? MaxStepDt : dt;
            float tau = tgt >= cur ? SpoolUpTau : CoastDownTau;
            float alpha = 1f - (float)Math.Exp(-step / tau);
            float next = cur + (tgt - cur) * alpha;
            return next < 0.05f && tgt == 0f ? 0f : next;
        }

        /// <summary>Advance rotation angle (deg) by degPerSec * dt and wrap cleanly into [0, 360).</summary>
        public static float AdvanceAngle(float angleDeg, float degPerSec, float dt)
        {
            float ang = (float.IsNaN(angleDeg) || float.IsInfinity(angleDeg)) ? 0f : angleDeg;
            float spd = CleanNonNeg(degPerSec, MaxDegPerSec);
            float step = (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) ? 0f : (dt > MaxStepDt ? MaxStepDt : dt);
            float next = (ang + spd * step) % 360f;
            return next < 0f ? next + 360f : next;
        }
    }
}
