// IL76RuntimeLogic: the pure decision logic of the Il-76 runtime features, with no Unity or game type, so that the offline console
// test (tools/logic-test) compiles this exact file. Each Unity-side feature reads native state, calls one of these functions and
// writes the result back; everything that can be wrong in the arithmetic is tested here.
//   * IL76Aabb                      root-frame AABBs and their proximity (generic own-part contact exclusion)
//   * IL76MassCenterLogic           which IL76_MassCenter_<key> child frame binds to a part
//   * IL76RootInertiaLogic          explicit root inertia tensor: validity, apply / skip decision, drift test, the +60 s log timer
//   * IL76ContactLogic              the configurable contact margin (clamp, NaN fallback) and the generic own-pair rule
//   * IL76KeyRules                  part-key pattern lists ("LEVCON;LEFlap"), the vapour-point table ("name>OwnerKey;...")
//   * IL76JamLogic                  wing-mechanization jam: a surface stops where it stands once its own part is damaged or detached
using System;
using System.Collections.Generic;
using System.Globalization;

namespace IL76Runtime
{
    /// <summary>Axis-aligned box in one frame (the aircraft root frame for own-part contacts).</summary>
    public struct IL76Aabb
    {
        public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public bool Valid;

        public static IL76Aabb Empty => new IL76Aabb { MinX = float.PositiveInfinity, MinY = float.PositiveInfinity, MinZ = float.PositiveInfinity,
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
        public static IL76Aabb FromLocalBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ, float[] m)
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
        public static bool Near(in IL76Aabb a, in IL76Aabb b, float margin)
        {
            if (!a.Valid || !b.Valid) return false;
            return a.MinX - margin <= b.MaxX && b.MinX - margin <= a.MaxX
                && a.MinY - margin <= b.MaxY && b.MinY - margin <= a.MaxY
                && a.MinZ - margin <= b.MaxZ && b.MinZ - margin <= a.MaxZ;
        }
    }

    public static class IL76MassCenterLogic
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
    public enum IL76RootInertiaSkip
    {
        None,
        /// <summary>[Features] RootInertia = false.</summary>
        SwitchOff,
        /// <summary>The design carries no explicit tensor (IL76Names.RootInertiaExplicit false, design &lt;= 1.3).</summary>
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

    public static class IL76RootInertiaLogic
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
        public static IL76RootInertiaSkip Decide(bool switchOn, bool designExplicit, bool designValid, bool simulatedHere, bool simplePhysics,
            bool complexReached)
        {
            if (!switchOn) return IL76RootInertiaSkip.SwitchOff;
            if (!designExplicit) return IL76RootInertiaSkip.DesignAutomatic;
            if (!designValid) return IL76RootInertiaSkip.DesignInvalid;
            if (!simulatedHere) return IL76RootInertiaSkip.NotSimulated;
            if (simplePhysics) return IL76RootInertiaSkip.SimplePhysics;
            if (!complexReached) return IL76RootInertiaSkip.NotComplexYet;
            return IL76RootInertiaSkip.None;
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
    public static class IL76ContactLogic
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
        public static bool WantPair(bool sameBody, bool movableA, bool movableB, in IL76Aabb a, in IL76Aabb b, float margin)
        {
            if (sameBody) return false;
            if (movableA || movableB) return true;
            return IL76Aabb.Near(a, b, margin);
        }

        /// <summary>Indices (i, j), i &lt; j, of every wanted pair (offline reference of IL76Contacts.Rebuild, which runs the same
        /// predicate in place).</summary>
        public static List<KeyValuePair<int, int>> Pairs(int[] body, bool[] movable, IL76Aabb[] boxes, float margin)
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
    public static class IL76KeyRules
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
    public static class IL76JamLogic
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

    /// <summary>Joint solver iteration resolution (IL76JointSolver.cs, MC-36 SetComplexPhysics pattern): cfg value with optional
    /// environment override, range-checked against PhysX [1, 255]. Pure logic for offline unit testing.</summary>
    public static class IL76JointSolverLogic
    {
        public static int Resolve(int configured, bool hasConfig, string envValue, string envName, int defaultValue, int min, int max,
            out string source, out bool envInvalid, out bool outOfRange)
        {
            int n = hasConfig ? configured : defaultValue;
            source = hasConfig ? "cfg" : "default";
            envInvalid = false;
            outOfRange = false;
            if (!string.IsNullOrEmpty(envValue))
            {
                if (int.TryParse(envValue.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int e))
                {
                    n = e;
                    source = "env " + (envName ?? "");
                }
                else
                {
                    envInvalid = true;
                }
            }
            if (n < min || n > max)
            {
                outOfRange = true;
                n = defaultValue;
                source = "default";
            }
            return n;
        }
    }

    /// <summary>Airborne forward-cockpit bail-out decision and geometry (IL76Contacts.cs, D70b; R1a: Il-76 escape hatch fit x 4.50-5.36,
    /// generated IL76Names.BailOutHatch*). Ground bail-outs and aft cabins (local z &lt;= 0) stay native; airborne forward cabins exit
    /// downward at the hatch station, below every part box there and ahead of the inboard engine intakes.</summary>
    public static class IL76BailoutLogic
    {
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        public static bool UseVentral(float speed, float radarAlt, float cockpitLocalZ, float minSpeed, float minRadarAlt)
        {
            if (!Finite(speed) || !Finite(radarAlt) || !Finite(cockpitLocalZ)) return false;
            return speed >= minSpeed && radarAlt > minRadarAlt && cockpitLocalZ > 0f;
        }

        /// <summary>Downward escape unit vector: -aircraftUp when upright (upY &gt; uprightMinUpY), else world down (0, -1, 0).</summary>
        public static void VentralDown(float upX, float upY, float upZ, float uprightMinUpY, out float dx, out float dy, out float dz)
        {
            if (Finite(upX) && Finite(upY) && Finite(upZ) && upY > uprightMinUpY)
            {
                double len = Math.Sqrt((double)upX * upX + (double)upY * upY + (double)upZ * upZ);
                if (len > 1e-6)
                {
                    dx = (float)(-upX / len);
                    dy = (float)(-upY / len);
                    dz = (float)(-upZ / len);
                    return;
                }
            }
            dx = 0f; dy = -1f; dz = 0f;
        }

        /// <summary>Lateral stagger magnitude signed by exit side (left = -sideM, right = +sideM).</summary>
        public static float SideOffset(bool exitLeft, float sideM) => exitLeft ? -sideM : sideM;

        /// <summary>R1a (RV19 / L23): Il-76 escape-hatch exit point in the aircraft root frame (x right, y up, z forward): below the
        /// lowest part box at the hatch station (keelY - clearance), on the hatch centre z, staggered along z inside the hatch span
        /// (left-exit crew forward half, right-exit crew aft half) and sideways by SideOffset. False on any non-finite input.</summary>
        public static bool HatchExitLocal(bool exitLeft, float sideM, float keelY, float clearanceM, float hatchZ, float hatchHalfLengthM,
            out float x, out float y, out float z)
        {
            x = y = z = 0f;
            if (!Finite(sideM) || !Finite(keelY) || !Finite(clearanceM) || !Finite(hatchZ) || !Finite(hatchHalfLengthM)) return false;
            float stagger = 0.5f * Math.Max(0f, hatchHalfLengthM);
            x = SideOffset(exitLeft, sideM);
            y = keelY - Math.Max(0f, clearanceM);
            z = hatchZ + (exitLeft ? stagger : -stagger);
            return true;
        }

        /// <summary>fix014 (0.1.6): radial exit direction = (dx, dy, dz) projected onto the plane normal to the aircraft's longitudinal
        /// axis (fx, fy, fz), so no part of the offset / push is spent along the axis (run 27: at pitch -43 deg ~68 % of world down
        /// pointed along the fuselage). Degenerate (|projection| &lt; minFrac, e.g. world down in a vertical dive) -&gt; -up projected
        /// (the belly side, clear of the engines), then any axis normal. Returns false when the fallback was used or an input is not finite.</summary>
        public static bool RadialDir(float dx, float dy, float dz, float fx, float fy, float fz, float ux, float uy, float uz, float minFrac,
            out float rx, out float ry, out float rz)
        {
            rx = 0f; ry = -1f; rz = 0f;
            if (!Finite(dx) || !Finite(dy) || !Finite(dz) || !Finite(fx) || !Finite(fy) || !Finite(fz)) return false;
            double fl = Math.Sqrt((double)fx * fx + (double)fy * fy + (double)fz * fz);
            if (fl < 1e-6) return false;
            double ax = fx / fl, ay = fy / fl, az = fz / fl;
            if (Perp(dx, dy, dz, ax, ay, az, Math.Max(1e-4f, minFrac), out rx, out ry, out rz)) return true;
            if (Finite(ux) && Finite(uy) && Finite(uz) && Perp(-ux, -uy, -uz, ax, ay, az, 1e-3f, out rx, out ry, out rz)) return false;
            // last resort: any unit normal of the axis
            if (Perp(0f, -1f, 0f, ax, ay, az, 1e-3f, out rx, out ry, out rz)) return false;
            Perp(1f, 0f, 0f, ax, ay, az, 1e-6f, out rx, out ry, out rz);
            return false;
        }

        /// <summary>fix014: escape side from the airframe load factor nz (g along aircraft up, from Aircraft.accel). The airframe
        /// accelerates along +up * nz * g against the falling crew, so the crew separate towards -up (belly) when nz &gt;= nzMin and
        /// towards +up (roof) when nz &lt;= -nzMin; in between (|nz| small, gravity common to both) the old world-down preference.
        /// Non-finite nz -&gt; the old rule (VentralDown with uprightMinUpY). Output is a unit vector (not yet made radial).</summary>
        public static void EscapeSide(float nz, float upX, float upY, float upZ, float nzMin, float uprightMinUpY, out float dx, out float dy, out float dz)
        {
            if (Finite(nz) && Finite(nzMin) && Finite(upX) && Finite(upY) && Finite(upZ))
            {
                double len = Math.Sqrt((double)upX * upX + (double)upY * upY + (double)upZ * upZ);
                if (len > 1e-6 && Math.Abs(nz) >= Math.Max(0f, nzMin))
                {
                    double sgn = nz > 0f ? -1.0 : 1.0;
                    dx = (float)(sgn * upX / len); dy = (float)(sgn * upY / len); dz = (float)(sgn * upZ / len);
                    return;
                }
                if (len > 1e-6) { dx = 0f; dy = -1f; dz = 0f; return; }
            }
            VentralDown(upX, upY, upZ, uprightMinUpY, out dx, out dy, out dz);
        }

        static bool Perp(float vx, float vy, float vz, double ax, double ay, double az, float minLen, out float rx, out float ry, out float rz)
        {
            double vl = Math.Sqrt((double)vx * vx + (double)vy * vy + (double)vz * vz);
            rx = 0f; ry = -1f; rz = 0f;
            if (vl < 1e-9) return false;
            double d = (vx * ax + vy * ay + vz * az);
            double px = vx - d * ax, py = vy - d * ay, pz = vz - d * az;
            double pl = Math.Sqrt(px * px + py * py + pz * pz);
            if (pl < minLen * vl) return false;
            rx = (float)(px / pl); ry = (float)(py / pl); rz = (float)(pz / pl);
            return true;
        }

        /// <summary>fix014: seconds until a bail-out leaving at root z spawnZ drifts aft to stationZ. Relative aft acceleration of the
        /// crew against the airframe a = a0 + k * speed^2 (crew drag, quadratic; calibrated on run 27, D:/IL76-work/fix014/eject),
        /// T = sqrt(2 * (spawnZ - stationZ) / a). Non-finite input, a &lt;= 0 or a station ahead of the spawn -&gt; 0 (the most conservative).</summary>
        public static float TimeToStation(float speed, float spawnZ, float stationZ, float k, float a0)
        {
            if (!Finite(speed) || !Finite(spawnZ) || !Finite(stationZ) || !Finite(k) || !Finite(a0)) return 0f;
            double a = Math.Max(0.0, a0) + Math.Max(0.0, k) * (double)speed * speed;
            double l = spawnZ - stationZ;
            if (a <= 1e-6 || l <= 0.0) return 0f;
            return (float)Math.Sqrt(2.0 * l / a);
        }

        /// <summary>fix014: radial distance from the fuselage axis at which a bail-out is placed so that, with the radial exit speed
        /// radialSpeed, it is outside tailRadius + margin when it drifts aft to the tail station even against an adverse radial
        /// acceleration adverseAccel (an airframe load factor that changes sign after the exit): r = tailRadius + margin -
        /// radialSpeed * T + adverseAccel * (Ta^2 / 2 + Ta * (T - Ta)) (T = TimeToStation, Ta = min(T, adverseWindow): a wrong-side load
        /// factor lasts at most adverseWindow, because the side is chosen from the load factor at the exit; the velocity it leaves keeps
        /// acting until the tail station), clamped to [minR, max(minR, maxR)]. Low speed -&gt; long
        /// drift time -&gt; minR (the old placement). Non-finite tailRadius / margin / radialSpeed / adverseAccel -&gt; max(minR, maxR)
        /// (fail safe outward); non-finite minR -&gt; 0.</summary>
        public static float ExitRadius(float speed, float spawnZ, float stationZ, float tailRadius, float margin, float radialSpeed,
            float adverseAccel, float adverseWindow, float k, float a0, float minR, float maxR)
        {
            float lo = Finite(minR) ? Math.Max(0f, minR) : 0f;
            float hi = Finite(maxR) ? Math.Max(lo, maxR) : lo;
            if (!Finite(tailRadius) || !Finite(margin) || !Finite(radialSpeed) || !Finite(adverseAccel) || !Finite(adverseWindow)) return hi;
            float t = TimeToStation(speed, spawnZ, stationZ, k, a0);
            float ta = Math.Min(t, Math.Max(0f, adverseWindow));
            float r = tailRadius + Math.Max(0f, margin) - Math.Max(0f, radialSpeed) * t + Math.Max(0f, adverseAccel) * (0.5f * ta * ta + ta * (t - ta));
            if (!Finite(r)) return hi;
            return Math.Min(hi, Math.Max(lo, r));
        }

        /// <summary>fix014b (review): largest radial distance r in [minR, maxR] that keeps the dismount spot at least minClear above the
        /// ground, so native PilotDismounted.Setup's 20 m world-down linecast (PilotDismounted.cs:453-456) cannot reach the terrain and move
        /// the crew onto it. baseHeight = height of the spot's base point above the ground (radarAlt + spawnOffset.y + the base point's
        /// world-up offset from the root: Aircraft.CheckRadarAlt subtracts spawnOffset.y), radialUpY = world-up component of the unit
        /// radial direction. Upward / level radial -&gt; maxR. Never below minR (the 0.1.3 placement, at least 25.2 m above the ground behind
        /// the 25 m radarAlt gate when level). Non-finite height / direction / clearance -&gt; minR (fail safe: the 0.1.3 placement).</summary>
        public static float GroundCapRadius(float baseHeight, float radialUpY, float minClear, float minR, float maxR)
        {
            float lo = Finite(minR) ? Math.Max(0f, minR) : 0f;
            float hi = Finite(maxR) ? Math.Max(lo, maxR) : lo;
            if (!Finite(baseHeight) || !Finite(radialUpY) || !Finite(minClear)) return lo;
            if (radialUpY > -1e-4f) return hi;
            float r = (baseHeight - minClear) / -radialUpY;
            if (!Finite(r)) return lo;
            return Math.Min(hi, Math.Max(lo, r));
        }

        /// <summary>fix014b (review): unit radial direction (rx, ry, rz) tilted by angleRad about the fuselage axis (ax, ay, az) towards
        /// the side vector (sx, sy, sz) (its part perpendicular to both the radial and the axis). The result stays perpendicular to the
        /// axis, so the radial distance (and the T-tail clearance sized for it) is unchanged. Used when native Setup's world-down linecast
        /// from the designed spot would hit the own airframe (a roof exit over the canopy). False (output = input) when an input is not
        /// finite or the side vector has no usable perpendicular part.</summary>
        public static bool TiltToward(float rx, float ry, float rz, float ax, float ay, float az, float sx, float sy, float sz, float angleRad,
            out float ox, out float oy, out float oz)
        {
            ox = rx; oy = ry; oz = rz;
            if (!Finite(rx) || !Finite(ry) || !Finite(rz) || !Finite(ax) || !Finite(ay) || !Finite(az)
                || !Finite(sx) || !Finite(sy) || !Finite(sz) || !Finite(angleRad)) return false;
            double al = Math.Sqrt((double)ax * ax + (double)ay * ay + (double)az * az);
            if (al < 1e-6) return false;
            double ux = ax / al, uy = ay / al, uz = az / al;
            // radial made perpendicular to the axis and unit
            double ra = rx * ux + ry * uy + rz * uz;
            double px = rx - ra * ux, py = ry - ra * uy, pz = rz - ra * uz;
            double pl = Math.Sqrt(px * px + py * py + pz * pz);
            if (pl < 1e-6) return false;
            px /= pl; py /= pl; pz /= pl;
            // side part perpendicular to the axis and the radial
            double sa = sx * ux + sy * uy + sz * uz, sp = sx * px + sy * py + sz * pz;
            double nx = sx - sa * ux - sp * px, ny = sy - sa * uy - sp * py, nz = sz - sa * uz - sp * pz;
            double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nl < 1e-3) return false;
            nx /= nl; ny /= nl; nz /= nl;
            double c = Math.Cos(angleRad), s = Math.Sin(angleRad);
            ox = (float)(px * c + nx * s); oy = (float)(py * c + ny * s); oz = (float)(pz * c + nz * s);
            return true;
        }
    }
}
