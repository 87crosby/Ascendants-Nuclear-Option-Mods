// CI109RuntimeLogic: the pure decision logic of the CI-109 runtime features, with no Unity or game type, so that the offline console
// test (tools/logic-test) compiles this exact file. Each Unity-side feature reads native state, calls one of these functions and
// writes the result back; everything that can be wrong in the arithmetic is tested here.
//   * CI109SuperchargerLogic   (L10)  power factor and the extra fuel draw
//   * CI109GroundClampLogic    (D25)  pitch-input clamp while only the mains touch
//   * CI109LoadoutGuardLogic   (L4)   AI rocket-pod swap decision
//   * CI109SpawnPresetLogic    (L65)  air-spawn prop state (speed-law blade angle, governed rpm) and the FBW spawn trim table
//   * CI109PropForcePointLogic (L64)  in-plane prop force split, step decision, native imbalance force
//   * CI109Aabb                       root-frame AABBs and their proximity (own-part contact exclusion)
//   * CI109MassCenterLogic     (D9)   which CI109_MassCenter_ child frame binds to a part
//   * CI109RootInertiaLogic    (L55)  explicit root inertia tensor: validity, apply / skip decision, drift test, the +60 s log timer
//   * CI109AiTakeoffLogic      (L70)  AI take-off assist: gate, fades, wings-level roll law, blend; the switched-off power schedule
//   * CI109ReadbackLogic       (L71)  prop-axis inertia of a principal tensor and the angular-velocity torque cap I_ax x w_max / dt
//   * CI109PropTorqueTrimLogic (L79)  prop torque trim: step decision, per-step vector cap, roll / yaw feed-forward, low-pass, handover, blend
using System;
using System.Globalization;

namespace CI109Runtime
{
    public static class CI109SuperchargerLogic
    {
        /// <summary>Multiplier on the native currentPower (which already carries sigma = airDensity / 1.225, TurbineEngine.cs:288).
        /// Full rated power while sigma &gt;= sigmaCrit (factor 1/sigma), then the native law scaled to be continuous at sigmaCrit
        /// (factor 1/sigmaCrit). Never below 1 (above sea-level density the native value is kept), 1 for any invalid input.</summary>
        public static float Factor(float sigma, float sigmaCrit)
        {
            if (!(sigma > 0f) || !(sigmaCrit > 0f) || float.IsInfinity(sigma) || float.IsInfinity(sigmaCrit)) return 1f;
            float f = Math.Min(1f, sigma / sigmaCrit) / sigma;
            return f > 1f ? f : 1f;
        }

        /// <summary>Native powerRatio = (P / maxPower)^2 (TurbineEngine.cs:333).</summary>
        public static float PowerRatio(float power, float maxPower)
        {
            if (!(maxPower > 0f)) return 0f;
            float r = power / maxPower;
            return r * r;
        }

        /// <summary>Extra fuel for one native fuel tick (TurbineEngine.cs:334-337 draws powerRatio x maxFuelConsumption once per
        /// second): (ratioNew - ratioNative) x maxFuelConsumption, never negative, 0 for invalid input.</summary>
        public static float ExtraFuel(float ratioNative, float ratioNew, float maxFuelConsumption)
        {
            float x = (ratioNew - ratioNative) * maxFuelConsumption;
            return x > 0f && !float.IsInfinity(x) ? x : 0f;
        }
    }

    public static class CI109GroundClampLogic
    {
        /// <summary>Pitch attitude in degrees, nose-up positive, from the y component of the aircraft's forward unit vector.</summary>
        public static float AttitudeDeg(float forwardY)
        {
            if (float.IsNaN(forwardY)) return 0f;
            if (forwardY > 1f) forwardY = 1f; else if (forwardY < -1f) forwardY = -1f;
            return (float)(Math.Asin(forwardY) * 180.0 / Math.PI);
        }

        /// <summary>True when the clamp acts: gear down, at least one main has weight on wheel, the tailwheel has none.</summary>
        public static bool Active(bool gearDeployed, bool anyMainOnGround, bool tailOnGround) => gearDeployed && anyMainOnGround && !tailOnGround;

        /// <summary>Clamp the (positive = nose-down) pitch input so the attitude does not go below minDeg. margin = attitude - minDeg -
        /// noseDownRate(deg/s) x lookahead; allowed nose-down input = gain x margin (negative below the floor: a nose-up command);
        /// the input is lowered to max(allowed, -1) when it exceeds it, never raised.</summary>
        public static float Clamp(float pitchInput, float attitudeDeg, float noseDownRateRad, float minDeg, float gainPerDeg, float lookahead)
        {
            if (float.IsNaN(pitchInput)) return pitchInput;
            if (float.IsNaN(attitudeDeg) || float.IsNaN(noseDownRateRad)) return pitchInput;
            float rateDeg = noseDownRateRad * (float)(180.0 / Math.PI);
            float margin = attitudeDeg - minDeg - Math.Max(0f, rateDeg) * lookahead;
            float allowed = gainPerDeg * margin;
            if (allowed < -1f) allowed = -1f;
            return pitchInput > allowed ? allowed : pitchInput;
        }
    }

    public enum CI109LoadoutAction { Keep, SwapToBombs, SwapToClean }

    public static class CI109LoadoutGuardLogic
    {
        /// <summary>L4 user ruling: an AI-controlled CI109 (networked, no player) given a forbidden wing mount (RocketPod1) swaps to the
        /// light bombs, or to clean when no bomb option is offered or the HQ restricts it. Player aircraft, the spawn-menu preview,
        /// other sets and other mounts: Keep.</summary>
        public static CI109LoadoutAction Decide(bool networked, bool hasPlayer, int setIndex, int wingSet, string mountKey,
            string[] forbidden, bool bombOffered, bool bombRestricted)
        {
            if (!networked || hasPlayer) return CI109LoadoutAction.Keep;
            if (setIndex != wingSet || string.IsNullOrEmpty(mountKey) || forbidden == null) return CI109LoadoutAction.Keep;
            if (Array.IndexOf(forbidden, mountKey) < 0) return CI109LoadoutAction.Keep;
            return bombOffered && !bombRestricted ? CI109LoadoutAction.SwapToBombs : CI109LoadoutAction.SwapToClean;
        }
    }

    public static class CI109SpawnPresetLogic
    {
        /// <summary>A PropPitch clamped to the blade limits (swapped limits handled; NaN -> min).</summary>
        public static float Pitch(float spawnPitchDeg, float minPitch, float maxPitch)
        {
            if (float.IsNaN(spawnPitchDeg)) return minPitch;
            if (maxPitch < minPitch) { float t = maxPitch; maxPitch = minPitch; minPitch = t; }
            return spawnPitchDeg < minPitch ? minPitch : spawnPitchDeg > maxPitch ? maxPitch : spawnPitchDeg;
        }

        /// <summary>Governed rpm = ratio x rpmLimit (0 for a non-positive limit).</summary>
        public static float Rpm(float ratio, float rpmLimit) => rpmLimit > 0f && ratio > 0f ? ratio * rpmLimit : 0f;

        /// <summary>Angular velocity (rad/s) of an rpm.</summary>
        public static float Omega(float rpm) => rpm * (float)(2.0 * Math.PI / 60.0);

        /// <summary>Transmission.throttlePosition = clamp01(throttle x nominal / max); clamp01(throttle) when max is not positive.</summary>
        public static float ThrottlePosition(float throttle, float nominalPower, float maxPower)
        {
            float v = maxPower > 0f ? throttle * nominalPower / maxPower : throttle;
            if (float.IsNaN(v)) return 0f;
            return v < 0f ? 0f : v > 1f ? 1f : v;
        }

        /// <summary>The native blade-section speed term of the blade law at 0.75 R (ConstantSpeedProp.cs:170-172: currentLength x
        /// rotationRate x 0.75): U = 0.75 x R x omega (m/s).</summary>
        public const float ChordFraction = 0.75f;

        /// <summary>L65 air-spawn blade angle (deg): atan2(vAx, 0.75 R omegaGov) + aoaOffset, clamped to the blade range [min, max]
        /// (swapped limits handled). R &lt;= 0 or omega &lt;= 0 or a non-finite input gives the clamped aoaOffset + 90 deg for vAx &gt; 0
        /// (no rotation: the inflow is axial), the clamped aoaOffset for vAx = 0, and min for NaN.</summary>
        public static float LawPitch(float vAx, float liftRadius, float omegaGov, float aoaOffsetDeg, float minPitch, float maxPitch)
        {
            if (maxPitch < minPitch) { float t = maxPitch; maxPitch = minPitch; minPitch = t; }
            if (float.IsNaN(vAx) || float.IsNaN(aoaOffsetDeg) || float.IsInfinity(aoaOffsetDeg)) return minPitch;
            double u = ChordFraction * (double)liftRadius * omegaGov;
            if (!(u > 0.0) || double.IsInfinity(u)) u = 0.0;
            double inflowDeg = Math.Atan2(float.IsInfinity(vAx) ? Math.Sign(vAx) : vAx, u) * 180.0 / Math.PI;
            double p = inflowDeg + aoaOffsetDeg;
            return p < minPitch ? minPitch : p > maxPitch ? maxPitch : (float)p;
        }

        /// <summary>PropPitch to write for a wanted blade angle (deg): blade angle = PropPitch - bladeAngleOffset (design
        /// ConstantSpeedProp.bladeAngleOffset_deg; the SetPitch delta mechanism, ConstantSpeedProp.cs:700/:732, turns the lift frames by the
        /// PropPitch change; L65: offset 0, blade angle = PropPitch), clamped to the blade range.</summary>
        public static float PropPitchFor(float bladeAngleDeg, float bladeAngleOffsetDeg, float minPitch, float maxPitch) =>
            Pitch(bladeAngleDeg + bladeAngleOffsetDeg, minPitch, maxPitch);

        /// <summary>Piecewise-linear table lookup (speeds ascending; clamped at both ends, never extrapolated). NaN for an empty or
        /// malformed table or a NaN speed.</summary>
        public static float Interp(float[] speeds, float[] values, float speed)
        {
            if (speeds == null || values == null || speeds.Length == 0 || speeds.Length != values.Length || float.IsNaN(speed)) return float.NaN;
            if (speed <= speeds[0]) return values[0];
            int n = speeds.Length;
            if (speed >= speeds[n - 1]) return values[n - 1];
            for (int i = 1; i < n; i++)
            {
                if (speed > speeds[i]) continue;
                float s0 = speeds[i - 1], s1 = speeds[i];
                if (!(s1 > s0)) return values[i];
                float t = (speed - s0) / (s1 - s0);
                return values[i - 1] + t * (values[i] - values[i - 1]);
            }
            return values[n - 1];
        }

        /// <summary>Table lookup speed for a design table given in true airspeed at rhoRef (same dynamic pressure): tas x sqrt(rho / rhoRef);
        /// tas itself when rhoRef or rho is not positive / finite.</summary>
        public static float TrimLookupSpeed(float tas, float rho, float rhoRef)
        {
            if (!(rhoRef > 0f) || !(rho > 0f) || float.IsInfinity(rho) || float.IsInfinity(rhoRef)) return tas;
            return tas * (float)Math.Sqrt(rho / rhoRef);
        }

        /// <summary>L65 FBW spawn trim: the design pitchAdjuster for the spawn speed and mass state (ammo = the gun battery holds
        /// ammo), clamped to the native pitchAdjuster range [-1, 1] (ControlsFilter.cs:272). NaN when the state's table is empty.</summary>
        public static float SpawnTrim(bool ammo, float speed, float[] noAmmoSpeed, float[] noAmmoValue, float[] ammoSpeed, float[] ammoValue)
        {
            float v = ammo ? Interp(ammoSpeed, ammoValue, speed) : Interp(noAmmoSpeed, noAmmoValue, speed);
            if (float.IsNaN(v)) return v;
            return v < -1f ? -1f : v > 1f ? 1f : v;
        }
    }

    /// <summary>Why the prop force point did not act on a step (None = it moved the in-plane force).</summary>
    public enum CI109PropForcePointSkip
    {
        None,
        /// <summary>[Features] PropForcePoint = false.</summary>
        SwitchOff,
        /// <summary>Not simulated here: the native prop applies no force either (ConstantSpeedProp.cs:758 aircraft.LocalSim).</summary>
        NotLocalSim,
        /// <summary>ConstantSpeedProp.IsOperable() false (struck / detached prop): native force kept on the spinner.</summary>
        Inoperable,
        /// <summary>The prop's part is detached from the aircraft (UnitPart.IsDetached).</summary>
        Detached,
        /// <summary>No spinner or root Rigidbody.</summary>
        NoBody,
        /// <summary>Simple physics: the prop part's body is the merged aircraft body, the native force already acts at the CoM.</summary>
        MergedBody,
        /// <summary>Non-finite force or centre of mass (never applied).</summary>
        NonFinite,
    }

    public static class CI109PropForcePointLogic
    {
        /// <summary>The step decision, in priority order: switch, simulated here, operable, attached, bodies present, separate bodies.</summary>
        public static CI109PropForcePointSkip Decide(bool switchOn, bool localSim, bool operable, bool attached, bool bodies, bool separateBodies)
        {
            if (!switchOn) return CI109PropForcePointSkip.SwitchOff;
            if (!localSim) return CI109PropForcePointSkip.NotLocalSim;
            if (!operable) return CI109PropForcePointSkip.Inoperable;
            if (!attached) return CI109PropForcePointSkip.Detached;
            if (!bodies) return CI109PropForcePointSkip.NoBody;
            if (!separateBodies) return CI109PropForcePointSkip.MergedBody;
            return CI109PropForcePointSkip.None;
        }

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        /// <summary>In-plane (normal) part of a force F relative to the prop axis a: Fn = F - (F . a^) a^ (a normalised here). False (Fn
        /// = 0) when a is degenerate or any input is not finite.</summary>
        public static bool Normal(float fx, float fy, float fz, float ax, float ay, float az, out float nx, out float ny, out float nz)
        {
            nx = ny = nz = 0f;
            if (!Finite(fx) || !Finite(fy) || !Finite(fz) || !Finite(ax) || !Finite(ay) || !Finite(az)) return false;
            double l = Math.Sqrt((double)ax * ax + (double)ay * ay + (double)az * az);
            if (!(l > 1e-6)) return false;
            double ux = ax / l, uy = ay / l, uz = az / l;
            double d = fx * ux + fy * uy + fz * uz;
            nx = (float)(fx - d * ux); ny = (float)(fy - d * uy); nz = (float)(fz - d * uz);
            return Finite(nx) && Finite(ny) && Finite(nz);
        }

        /// <summary>The native imbalance force of a struck prop (ConstantSpeedProp.cs:735-745): |sum of the blade centripetal forces| x
        /// (world right sin(angle) + world up cos(angle)). It is a damage effect, not a blade aero force: it stays on the spinner.</summary>
        public static void ImbalanceForce(float centripetalSumMagnitude, float angle, out float x, out float y, out float z)
        {
            x = centripetalSumMagnitude * (float)Math.Sin(angle);
            y = centripetalSumMagnitude * (float)Math.Cos(angle);
            z = 0f;
        }
    }

    /// <summary>Axis-aligned box in one frame (the aircraft root frame for own-part contacts).</summary>
    public struct CI109Aabb
    {
        public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public bool Valid;

        public static CI109Aabb Empty => new CI109Aabb { MinX = float.PositiveInfinity, MinY = float.PositiveInfinity, MinZ = float.PositiveInfinity,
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
        public static CI109Aabb FromLocalBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ, float[] m)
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
        public static bool Near(in CI109Aabb a, in CI109Aabb b, float margin)
        {
            if (!a.Valid || !b.Valid) return false;
            return a.MinX - margin <= b.MaxX && b.MinX - margin <= a.MaxX
                && a.MinY - margin <= b.MaxY && b.MinY - margin <= a.MaxY
                && a.MinZ - margin <= b.MaxZ && b.MinZ - margin <= a.MaxZ;
        }
    }

    public static class CI109MassCenterLogic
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
    public enum CI109RootInertiaSkip
    {
        None,
        /// <summary>[Features] RootInertia = false.</summary>
        SwitchOff,
        /// <summary>The design carries no explicit tensor (CI109Names.RootInertiaExplicit false, design &lt;= 1.3).</summary>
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

    public static class CI109RootInertiaLogic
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
        public static CI109RootInertiaSkip Decide(bool switchOn, bool designExplicit, bool designValid, bool simulatedHere, bool simplePhysics,
            bool complexReached)
        {
            if (!switchOn) return CI109RootInertiaSkip.SwitchOff;
            if (!designExplicit) return CI109RootInertiaSkip.DesignAutomatic;
            if (!designValid) return CI109RootInertiaSkip.DesignInvalid;
            if (!simulatedHere) return CI109RootInertiaSkip.NotSimulated;
            if (simplePhysics) return CI109RootInertiaSkip.SimplePhysics;
            if (!complexReached) return CI109RootInertiaSkip.NotComplexYet;
            return CI109RootInertiaSkip.None;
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

    /// <summary>Why the L70 AI take-off assist did not act on a FilterInputs call (None = it acts this step).</summary>
    public enum CI109AiTakeoffSkip
    {
        None,
        /// <summary>[Features] AiTakeoffAssist and [Features] AiTakeoffPowerSchedule are both false.</summary>
        SwitchOff,
        /// <summary>The design carries no runtime.components.AiTakeoffAssist (CI109Names.AiTakeoffAssistInDesign false, design &lt;= 1.5).</summary>
        DesignAbsent,
        /// <summary>Not simulated here (remote copy, preview): the network or nothing drives the inputs.</summary>
        NotLocalSim,
        /// <summary>A player owns the aircraft (Aircraft.Player != null): never assisted.</summary>
        PlayerPilot,
        /// <summary>The pilot's current state is not AIPilotTakeoffState (taxi, combat, landing, parked, no pilot).</summary>
        NotTakeoffState,
        /// <summary>radarAlt &gt;= maxRadarAlt and IAS &gt;= maxIas (assist weight 0) and the power schedule has nothing to cap: climb-out.</summary>
        OutOfEnvelope,
        /// <summary>Non-finite attitude, rate, height or speed (never written).</summary>
        NonFinite,
    }

    /// <summary>L70 AI take-off assist (design runtime.components.AiTakeoffAssist). Signs: bank = right wing down positive (deg, the QA harness
    /// Bank() = DeltaAngle(0, -eulerAngles.z)), p = right roll positive (deg/s, harness p = -localAngularVelocity.z), ControlInputs.roll &gt; 0
    /// rolls right (the FBW rate damper ControlsFilter.cs:287 / :297 answers a left roll, w_z &gt; 0, with a positive roll input).</summary>
    public static class CI109AiTakeoffLogic
    {
        const double Rad2Deg = 180.0 / Math.PI;

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        // Review b4 F2 (0.1.3 fix phase): the enum names as interned literals, indexed by value. CI109AiTakeoffAssist sets LastSkip from this table
        // on every FilterInputs call outside the assist; Enum.ToString there boxed the enum and allocated once per physics step per CI-109. The
        // logic test checks the table against ToString for every value; dll-check R11 checks the shipped IL has no box / constrained. in the feature.
        static readonly string[] SkipNames = { "None", "SwitchOff", "DesignAbsent", "NotLocalSim", "PlayerPilot", "NotTakeoffState", "OutOfEnvelope", "NonFinite" };

        /// <summary>Number of names in the skip table (the logic test compares it with the enum's value count).</summary>
        public static int SkipNameCount => SkipNames.Length;

        /// <summary>The enum name of a skip reason, without boxing or allocation (the same string instance every call); "Unknown" out of range.</summary>
        public static string SkipName(CI109AiTakeoffSkip s)
        {
            int i = (int)s;
            return i >= 0 && i < SkipNames.Length ? SkipNames[i] : "Unknown";
        }

        /// <summary>The step decision, in priority order: switches, design entry, simulated here, AI pilot, take-off state.</summary>
        public static CI109AiTakeoffSkip Decide(bool anySwitchOn, bool designPresent, bool localSim, bool aiPilot, bool takeoffState)
        {
            if (!anySwitchOn) return CI109AiTakeoffSkip.SwitchOff;
            if (!designPresent) return CI109AiTakeoffSkip.DesignAbsent;
            if (!localSim) return CI109AiTakeoffSkip.NotLocalSim;
            if (!aiPilot) return CI109AiTakeoffSkip.PlayerPilot;
            if (!takeoffState) return CI109AiTakeoffSkip.NotTakeoffState;
            return CI109AiTakeoffSkip.None;
        }

        /// <summary>Linear fade: 1 at or below start, 0 at or above end, linear between (a step at end when end &lt;= start); 0 for NaN.</summary>
        public static float Fade(float x, float start, float end)
        {
            if (float.IsNaN(x) || float.IsNaN(start) || float.IsNaN(end)) return 0f;
            if (x >= end) return 0f;
            if (x <= start || !(end > start)) return 1f;
            return 1f - (x - start) / (end - start);
        }

        /// <summary>Assist weight (L70 "while radarAlt &lt; maxRadarAlt or IAS &lt; maxIas ... faded out over the two fade bands"): the OR of the
        /// two gates is the larger of the two fades, w = max(wAlt, wIas); wAlt = Fade(radarAlt, fadeRadarAlt) while radarAlt &lt; maxRadarAlt
        /// (else 0), wIas likewise. 0 for any non-finite input. w &gt; 0 exactly when radarAlt &lt; maxRadarAlt or IAS &lt; maxIas (fade ends = max).</summary>
        public static float Weight(float radarAlt, float ias, float maxRadarAlt, float altFadeStart, float altFadeEnd, float maxIas, float iasFadeStart, float iasFadeEnd)
        {
            if (!Finite(radarAlt) || !Finite(ias)) return 0f;
            float wa = radarAlt < maxRadarAlt ? Fade(radarAlt, altFadeStart, altFadeEnd) : 0f;
            float wi = ias < maxIas ? Fade(ias, iasFadeStart, iasFadeEnd) : 0f;
            return wa > wi ? wa : wi;
        }

        /// <summary>Bank angle (deg, right wing down positive) from the world y of the aircraft's right and up axes: atan2(-right.y, up.y).
        /// Identical to the harness Bank() (-eulerAngles.z of Unity's Z-X-Y Euler order) for |pitch| &lt; 90 deg.</summary>
        public static float BankDeg(float rightY, float upY)
        {
            if (!Finite(rightY) || !Finite(upY)) return float.NaN;
            return (float)(Math.Atan2(-rightY, upY) * Rad2Deg);
        }

        /// <summary>Roll rate p (deg/s, right roll positive) from the root body's local angular velocity z (rad/s): p = -w_z.</summary>
        public static float RollRateDeg(float localAngularVelocityZ) => (float)(-localAngularVelocityZ * Rad2Deg);

        /// <summary>The L70 wings-level law before the clamp: -rollGainPerDeg x bank - rateGainPerDegS x p.</summary>
        public static float Command(float bankDeg, float rollRateDeg, float rollGainPerDeg, float rateGainPerDegS) =>
            -rollGainPerDeg * bankDeg - rateGainPerDegS * rollRateDeg;

        /// <summary>True when the law saturates (|command| &gt;= 1 before the clamp).</summary>
        public static bool Saturated(float command) => !(Math.Abs(command) < 1f);

        static float Clamp1(float v) => v < -1f ? -1f : v > 1f ? 1f : v;

        /// <summary>The roll input written after the native filter: native + w x (clamp(command, -1, 1) - native), clamped to [-1, 1]
        /// (w = 1: full authority, the native post-FBW roll is replaced; w = 0: native kept). A NaN native counts as 0; a NaN command keeps
        /// the native value.</summary>
        public static float Roll(float nativeRoll, float command, float weight)
        {
            if (float.IsNaN(command)) return nativeRoll;
            float n = Finite(nativeRoll) ? nativeRoll : 0f;
            float w = float.IsNaN(weight) ? 0f : weight < 0f ? 0f : weight > 1f ? 1f : weight;
            if (w >= 1f) return Clamp1(command);                 // full authority: exactly the law
            return Clamp1(n + w * (Clamp1(command) - n));
        }

        // ---- switched-off power schedule (L70 / diag3 S3; [Features] AiTakeoffPowerSchedule, default = design powerSchedule.enabled = false) ----

        /// <summary>ConstantSpeedProp.cs:706 governor term: the prop requests (throttle + 5 (1 - rpmRatio)) x nominalPower.</summary>
        public const float GovernorGain = 5f;

        /// <summary>Shaft-power cap (W) at airspeed: capW up to capToIas, linear from capW to fullW at fullAtIas, no cap (+inf) at and above
        /// fullAtIas (also for a NaN speed or a degenerate band).</summary>
        public static float PowerCapW(float ias, float capW, float capToIas, float fullAtIas, float fullW)
        {
            if (!Finite(ias) || !(capW > 0f) || !(fullAtIas > capToIas) || ias >= fullAtIas) return float.PositiveInfinity;
            if (ias <= capToIas) return capW;
            float t = (ias - capToIas) / (fullAtIas - capToIas);
            float full = fullW > capW ? fullW : capW;
            return capW + t * (full - capW);
        }

        /// <summary>Full-throttle shaft power now (W): the native TurbineEngine.Update law (TurbineEngine.cs:287-296) at throttle 1, maxPower x
        /// RPMRatio x sigma x startedAmount (clamped 0..1), times the CI109Supercharger factor (1 when off).</summary>
        public static float FullPowerW(float maxPower, float rpmRatio, float sigma, float superchargerFactor, float startedAmount)
        {
            float s = startedAmount < 0f ? 0f : startedAmount > 1f ? 1f : startedAmount;
            float p = maxPower * rpmRatio * sigma * superchargerFactor * s;
            return Finite(p) && p > 0f ? p : 0f;
        }

        /// <summary>Throttle cap (0..1) that holds the shaft power at capW in steady state. Native chain: the prop requests (t + 5 (1 - r)) x
        /// nominalPower (ConstantSpeedProp.cs:705-707), the Transmission drives the engine throttle to request / maxPowerOutput (Transmission.cs:63,
        /// SmoothDamp 0.5 s; TurbineEngine.Throttle clamps 0..1), the engine delivers throttle x fullW (TurbineEngine.cs:287-296) and the single
        /// output receives all of it (Transmission.cs:58-61). So t_cap = capW / fullW x maxPowerOutput / nominalPower - 5 (1 - r). 1 (no cap)
        /// when the cap is not below the available power or an input is not usable.</summary>
        public static float ThrottleCap(float capW, float fullW, float maxPowerOutputW, float nominalPowerW, float propRpmRatio)
        {
            if (!(capW < float.PositiveInfinity) || !(fullW > capW) || !(maxPowerOutputW > 0f) || !(nominalPowerW > 0f) || !Finite(propRpmRatio)) return 1f;
            float t = capW / fullW * (maxPowerOutputW / nominalPowerW) - GovernorGain * (1f - propRpmRatio);
            if (float.IsNaN(t)) return 1f;
            return t < 0f ? 0f : t > 1f ? 1f : t;
        }

        /// <summary>The capped throttle input: min(throttle, cap); never raised; NaN throttle kept.</summary>
        public static float ApplyThrottleCap(float throttle, float cap) => float.IsNaN(throttle) || !(throttle > cap) ? throttle : cap;
    }

    /// <summary>L71 record: the complex-physics prop torque cap read back from the spinner body.</summary>
    public static class CI109ReadbackLogic
    {
        /// <summary>Moment of inertia (kg m2) about a unit axis given in the principal frame of a body (rb.inertiaTensor diagonal, the axis
        /// already rotated by Inverse(rb.rotation x rb.inertiaTensorRotation)): sum I_k a_k^2 / |a|^2. NaN for a degenerate axis.</summary>
        public static float AxialInertia(float ix, float iy, float iz, float ax, float ay, float az)
        {
            double n = (double)ax * ax + (double)ay * ay + (double)az * az;
            if (!(n > 1e-12) || double.IsInfinity(n)) return float.NaN;
            return (float)((ix * (double)ax * ax + iy * (double)ay * ay + iz * (double)az * az) / n);
        }

        /// <summary>Largest axial torque (N m) one physics step can pass into a body whose angular speed is clamped to maxAngularVelocity
        /// (rad/s): I_ax x maxAngularVelocity / fixedDeltaTime (diag3 / L71: about 7.5-8.0 kN m on the spinner). NaN for invalid input.</summary>
        public static float TorqueCap(float axialInertia, float maxAngularVelocity, float fixedDeltaTime)
        {
            if (!(axialInertia >= 0f) || !(maxAngularVelocity >= 0f) || !(fixedDeltaTime > 0f)) return float.NaN;
            return axialInertia * maxAngularVelocity / fixedDeltaTime;
        }
    }

    /// <summary>Why the L79 prop torque trim does not measure this physics step (CI109PropTorqueTrimLogic.Decide, in priority order). Design 1.7
    /// PropTorqueTrim.scope: switch off / not local / merged (and design absent / no body) reset the trim (nothing applied); an inoperable or
    /// detached prop or a non-finite value makes the measured term 0 and the filtered term decays to 0 over the low-pass (CI109PropTorqueTrimLogic.Decays).</summary>
    public enum CI109PropTorqueTrimSkip
    {
        None,
        /// <summary>[Features] PropTorqueTrim = false.</summary>
        SwitchOff,
        /// <summary>The design carries no runtime.components.PropTorqueTrim (CI109Names.PropTorqueTrimInDesign false, design &lt;= 1.6).</summary>
        DesignAbsent,
        /// <summary>Not simulated here (remote copy, preview): the network drives the inputs and the native applies no prop force.</summary>
        NotLocalSim,
        /// <summary>No spinner or root Rigidbody.</summary>
        NoBody,
        /// <summary>Simple physics (the prop part's body is the merged aircraft body; no spinner cap).</summary>
        MergedBody,
        /// <summary>ConstantSpeedProp.IsOperable() false (prop strike or prop part detached, ConstantSpeedProp.cs:511 / :594): measured term 0,
        /// the filtered term decays to 0 over the low-pass (no aileron step).</summary>
        Inoperable,
        /// <summary>The prop part is detached (UnitPart.IsDetached): decays like Inoperable.</summary>
        Detached,
        /// <summary>Non-finite torque, cap, airspeed, density or height: decays like Inoperable (never a non-finite input).</summary>
        NonFinite,
    }

    /// <summary>L79 prop torque trim (design runtime.components.PropTorqueTrim): a post-FBW roll / yaw feed-forward that cancels the native
    /// blade torque the airframe receives. Tz / Ty = the axial (aircraft forward, &gt; 0 = left-roll moment, Unity left-handed) and yaw (aircraft
    /// up, &lt; 0 = nose-left) components of the native blade torque after the L71 per-step vector cap; qbar = 0.5 rho |v_rb - wind|^2.
    /// roll += clamp(Tz / (rollPowerM3 x qbar), +-rollClamp) (ControlInputs.roll &gt; 0 rolls right); yaw += clamp(-Ty / (yawPowerM3 x qbar),
    /// +-yawClamp) (ControlInputs.yaw &gt; 0 yaws right: the FBW yaw damper ControlsFilter.cs:280 answers +w_y with a negative input).</summary>
    public static class CI109PropTorqueTrimLogic
    {
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        // The enum names as interned literals indexed by value (no Enum.ToString / boxing on the per-step path; dll-check R12 scans the IL).
        static readonly string[] SkipNames = { "None", "SwitchOff", "DesignAbsent", "NotLocalSim", "NoBody", "MergedBody", "Inoperable", "Detached", "NonFinite" };

        /// <summary>Number of names in the skip table (the logic test compares it with the enum's value count).</summary>
        public static int SkipNameCount => SkipNames.Length;

        /// <summary>The enum name of a skip reason without boxing or allocation (the same instance every call); "Unknown" out of range.</summary>
        public static string SkipName(CI109PropTorqueTrimSkip s)
        {
            int i = (int)s;
            return i >= 0 && i < SkipNames.Length ? SkipNames[i] : "Unknown";
        }

        /// <summary>Handover modes (CI109Names.PropTorqueTrimHandoverModeId): 0 none (design absent: weight 0), 1 speedGate (weight =
        /// Ramp(IAS; iasStart, iasEnd), on through the take-off roll), 2 radarAltFade (weight = min(Ramp(IAS), Ramp(radarAlt; altStart, altEnd))).</summary>
        public const int ModeNone = 0, ModeSpeedGate = 1, ModeRadarAltFade = 2;

        /// <summary>The step decision, in priority order: switch, design entry, simulated here, bodies, separate bodies (complex physics),
        /// prop operable, prop part attached.</summary>
        public static CI109PropTorqueTrimSkip Decide(bool switchOn, bool designPresent, bool localSim, bool bodies, bool separateBodies, bool operable, bool attached)
        {
            if (!switchOn) return CI109PropTorqueTrimSkip.SwitchOff;
            if (!designPresent) return CI109PropTorqueTrimSkip.DesignAbsent;
            if (!localSim) return CI109PropTorqueTrimSkip.NotLocalSim;
            if (!bodies) return CI109PropTorqueTrimSkip.NoBody;
            if (!separateBodies) return CI109PropTorqueTrimSkip.MergedBody;
            if (!operable) return CI109PropTorqueTrimSkip.Inoperable;
            if (!attached) return CI109PropTorqueTrimSkip.Detached;
            return CI109PropTorqueTrimSkip.None;
        }

        /// <summary>L71 per-step vector cap (skeptic correction): the spinner body's angular-velocity clamp limits the whole blade torque vector
        /// it can pass in one step to capNm = I_ax x maxAngularVelocity / fixedDeltaTime, so every component scales by min(1, capNm / |T|).
        /// NaN when an input is not finite or capNm is not &gt; 0.</summary>
        public static float CapScale(float tx, float ty, float tz, float capNm)
        {
            if (!Finite(tx) || !Finite(ty) || !Finite(tz) || !Finite(capNm) || !(capNm > 0f)) return float.NaN;
            double n = Math.Sqrt((double)tx * tx + (double)ty * ty + (double)tz * tz);
            return n <= capNm ? 1f : (float)(capNm / n);
        }

        /// <summary>Wind-corrected airspeed |v - wind| (m/s; the L70 assist's and AIPilotTakeoffState.cs:95's airspeed): skeptic correction, the
        /// game wind (LevelInfo.GetWind) is subtracted from the root body velocity before qbar and the handover speed gate.</summary>
        public static float Airspeed(float vx, float vy, float vz, float windX, float windY, float windZ)
        {
            double x = (double)vx - windX, y = (double)vy - windY, z = (double)vz - windZ;
            return (float)Math.Sqrt(x * x + y * y + z * z);
        }

        /// <summary>Dynamic pressure (Pa) from the air density and the wind-corrected airspeed |v_rb - wind|.</summary>
        public static float Qbar(float rho, float airspeed) => 0.5f * rho * airspeed * airspeed;

        static float Clamp(float v, float c) => v < -c ? -c : v > c ? c : v;

        /// <summary>Roll feed-forward before the low-pass: clamp(Tz / (rollPowerM3 x max(qbar, minQbar)), +-rollClamp). Tz &gt; 0 (left-roll
        /// moment) -&gt; positive (right) roll input. NaN for a non-finite input or a non-positive power.</summary>
        public static float RollFeedForward(float tzNm, float qbar, float rollPowerM3, float rollClamp, float minQbar)
        {
            if (!Finite(tzNm) || !Finite(qbar) || !(rollPowerM3 > 0f) || !(rollClamp >= 0f)) return float.NaN;
            float q = qbar > minQbar ? qbar : minQbar;
            if (!(q > 0f)) return float.NaN;
            return Clamp(tzNm / (rollPowerM3 * q), rollClamp);
        }

        /// <summary>Yaw feed-forward before the low-pass: clamp(-Ty / (yawPowerM3 x max(qbar, minQbar)), +-yawClamp). Ty &lt; 0 (nose-left hub
        /// couple) -&gt; positive (right) yaw input. NaN for a non-finite input or a non-positive power.</summary>
        public static float YawFeedForward(float tyNm, float qbar, float yawPowerM3, float yawClamp, float minQbar)
        {
            if (!Finite(tyNm) || !Finite(qbar) || !(yawPowerM3 > 0f) || !(yawClamp >= 0f)) return float.NaN;
            float q = qbar > minQbar ? qbar : minQbar;
            if (!(q > 0f)) return float.NaN;
            return Clamp(-tyNm / (yawPowerM3 * q), yawClamp);
        }

        /// <summary>True when a skip keeps the trim alive with a zero measured term, so the filtered term decays to 0 (Inoperable, Detached,
        /// NonFinite; design 1.7 scope); false for the reset reasons (state cleared, nothing applied).</summary>
        public static bool Decays(CI109PropTorqueTrimSkip s) =>
            s == CI109PropTorqueTrimSkip.Inoperable || s == CI109PropTorqueTrimSkip.Detached || s == CI109PropTorqueTrimSkip.NonFinite;

        /// <summary>True when the unclamped term reaches the clamp: |T / (power x max(qbar, minQbar))| &gt;= clamp.</summary>
        public static bool AtClamp(float ff, float clamp) => clamp >= 0f && !(Math.Abs(ff) < clamp);

        /// <summary>Exact discrete first-order low-pass gain for one step: 1 - exp(-dt / tau) (1 = no filter for tau &lt;= 0; 0 for dt &lt;= 0). The
        /// runtime filters the clamped roll / yaw terms (L79; the design take-off model and the QA twin do the same).</summary>
        public static float LowPassAlpha(float dt, float tau)
        {
            if (!(dt > 0f)) return 0f;
            if (!(tau > 0f)) return 1f;
            return (float)(1.0 - Math.Exp(-(double)dt / tau));
        }

        /// <summary>One low-pass step: prev + alpha x (x - prev).</summary>
        public static float LowPass(float prev, float x, float alpha) => prev + alpha * (x - prev);

        /// <summary>Ramp: 0 at or below start, 1 at or above end, linear between (a step at end when end &lt;= start); 0 for NaN.</summary>
        public static float Ramp(float x, float start, float end)
        {
            if (float.IsNaN(x) || float.IsNaN(start) || float.IsNaN(end)) return 0f;
            if (x >= end) return 1f;
            if (x <= start || !(end > start)) return 0f;
            return (x - start) / (end - start);
        }

        /// <summary>The handover target weight for this step (0..1): speedGate = Ramp(IAS), radarAltFade = min(Ramp(IAS), Ramp(radarAlt)), none = 0.</summary>
        public static float HandoverTarget(int mode, float ias, float radarAlt, float iasStart, float iasEnd, float altStart, float altEnd)
        {
            if (mode == ModeSpeedGate) return Ramp(ias, iasStart, iasEnd);
            if (mode == ModeRadarAltFade)
            {
                float wi = Ramp(ias, iasStart, iasEnd), wa = Ramp(radarAlt, altStart, altEnd);
                return wi < wa ? wi : wa;
            }
            return 0f;
        }

        /// <summary>L85 tailwheel weight-on-wheels gate: 0 while the tailwheel carries load (LandingGear.WeightOnWheel), else yawTarget.</summary>
        public static float GateTailWheel(float yawTarget, bool tailWheelOnGround) => tailWheelOnGround ? 0f : yawTarget;

        /// <summary>Slew-limited step toward the target: |change| &lt;= ratePerS x dt (no limit when ratePerS &lt;= 0); a NaN target holds prev.</summary>
        public static float Slew(float prev, float target, float ratePerS, float dt)
        {
            if (float.IsNaN(target)) return prev;
            if (!(ratePerS > 0f) || float.IsNaN(prev)) return target;
            float d = target - prev, m = ratePerS * (dt > 0f ? dt : 0f);
            return prev + (d < -m ? -m : d > m ? m : d);
        }

        /// <summary>The input written after the native FBW: clamp(native + term, -1, 1); a NaN term keeps the native value, a NaN native counts as 0.</summary>
        public static float Apply(float native, float term)
        {
            if (!Finite(term)) return native;
            float n = Finite(native) ? native : 0f;
            float v = n + term;
            return v < -1f ? -1f : v > 1f ? 1f : v;
        }
    }

    // ======================================================================================================
    // L91: stochastic full-power engine exhaust flames (pure logic; unit-tested offline in tools/logic-test)
    // ======================================================================================================
    public static class CI109ExhaustFlamesLogic
    {
        public struct PortState
        {
            public uint Rng;
            public bool Active;
            public float Timer;
            public float Duration;
            public float PeakIntensity;
            public float LengthM;
            public float WidthScale;
            public float RollDeg;
            public float FlickerPhase;
            public float FlickerFreq;
            public int Variant;
            public float Intensity;
            public float Heat;
            public float CurrentLengthM;
            public bool JustIgnited;
        }

        static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

        static float Clamp01(float x) => x <= 0f ? 0f : x >= 1f ? 1f : x;

        /// <summary>Xorshift32 PRNG returning a uniform float in [0, 1) without allocation.</summary>
        public static float NextFloat(ref uint state)
        {
            uint x = state == 0u ? 0x6D2B79F5u : state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            state = x;
            return (x & 0x00FFFFFFu) * (1f / 16777216f);
        }

        /// <summary>Full-power drive in [0, 1]. Zero when engine is off, detached, out of fuel, below min RPM/startup, or below
        /// throttleStart. When hasPilotThrottle is true (Local sim), uses min(engineThrottle, pilotThrottle) so transient governor
        /// power boosts during partial-throttle cruise never trigger full-power flames.</summary>
        public static float ComputeDrive(
            bool alive,
            bool operable,
            float currentPowerW,
            float startedAmount,
            float rpmRatio,
            float engineThrottle,
            bool hasPilotThrottle,
            float pilotThrottle,
            float minStarted,
            float minRpm,
            float throttleStart,
            float throttleFull)
        {
            if (!alive || !operable) return 0f;
            if (!Finite(currentPowerW) || !(currentPowerW > 0f)) return 0f;
            if (!Finite(startedAmount) || startedAmount < minStarted) return 0f;
            if (!Finite(rpmRatio) || rpmRatio < minRpm) return 0f;
            float eff = Finite(engineThrottle) ? engineThrottle : 0f;
            if (hasPilotThrottle)
            {
                float pt = Finite(pilotThrottle) ? pilotThrottle : 0f;
                if (pt < eff) eff = pt;
            }
            if (!(throttleFull > throttleStart)) return eff >= throttleStart ? 1f : 0f;
            return Clamp01((eff - throttleStart) / (throttleFull - throttleStart));
        }

        /// <summary>Initializes one exhaust port with a unique non-zero seed and staggered initial wait.</summary>
        public static void InitPort(ref PortState p, int aircraftSeed, int portIndex)
        {
            unchecked
            {
                uint h = (uint)aircraftSeed * 2654435761u ^ ((uint)(portIndex + 1) * 2246822519u) ^ 0x9E3779B9u;
                h ^= h >> 16; h *= 0x85EBCA6Bu; h ^= h >> 13; h *= 0xC2B2AE35u; h ^= h >> 16;
                p.Rng = h == 0u ? (uint)(portIndex + 17) : h;
            }
            p.Active = false;
            p.Timer = 0.02f + NextFloat(ref p.Rng) * 0.24f;
            p.Duration = 0.10f;
            p.PeakIntensity = 0f;
            p.LengthM = 0.25f;
            p.WidthScale = 1f;
            p.RollDeg = NextFloat(ref p.Rng) * 360f;
            p.FlickerPhase = NextFloat(ref p.Rng) * 6.2831853f;
            p.FlickerFreq = 24f;
            p.Variant = portIndex & 3;
            p.Intensity = 0f;
            p.Heat = 0f;
            p.CurrentLengthM = 0f;
            p.JustIgnited = false;
        }

        /// <summary>Immediately clears an exhaust port (engine off / destroyed / feature disabled).</summary>
        public static void ClearPort(ref PortState p)
        {
            p.Active = false;
            p.Timer = 0.03f;
            p.Intensity = 0f;
            p.Heat = 0f;
            p.CurrentLengthM = 0f;
            p.JustIgnited = false;
        }

        /// <summary>Advances one exhaust port by dt seconds under full-power drive [0, 1] and slipstream IAS (m/s).</summary>
        public static void StepPort(ref PortState p, float drive, float iasMps, float dt)
        {
            p.JustIgnited = false;
            if (!Finite(dt) || dt <= 0f) return;
            if (dt > 0.1f) dt = 0.1f;
            float d = Finite(drive) ? Clamp01(drive) : 0f;
            float speed = Finite(iasMps) && iasMps > 0f ? iasMps : 0f;
            if (speed > 260f) speed = 260f;

            if (p.Active)
            {
                // When throttle drops below full power, accelerate fade-out of any in-flight burst.
                float advance = d > 0.01f ? dt : dt * 2.5f;
                p.Timer += advance;
                if (p.Timer >= p.Duration || !(p.Duration > 1e-4f))
                {
                    p.Active = false;
                    p.Intensity = 0f;
                    p.Heat = 0f;
                    p.CurrentLengthM = 0f;
                    // L93 muted cadence: exponential wait (typically 1-2 subtle ports per side active simultaneously).
                    float u = 1f - NextFloat(ref p.Rng) * 0.96f;
                    float wait = 0.055f + (float)(-Math.Log(u)) * 0.22f;
                    if (wait > 0.64f) wait = 0.64f;
                    float rateScale = 0.25f + 0.75f * d;
                    p.Timer = wait / rateScale;
                }
                else
                {
                    float u = p.Timer / p.Duration;
                    // Sharp ignition attack (0..16%), turbulent plateau, natural decay tail (45..100%).
                    float env;
                    if (u < 0.16f) env = u / 0.16f;
                    else if (u < 0.48f) env = 1f - 0.15f * ((u - 0.16f) / 0.32f);
                    else
                    {
                        float t = (u - 0.48f) / 0.52f;
                        env = 0.85f * (1f - t) * (1f - 0.35f * t);
                    }
                    p.FlickerPhase += dt * p.FlickerFreq * 6.2831853f;
                    if (p.FlickerPhase > 628.3185f) p.FlickerPhase -= 628.3185f;
                    float shim = 0.82f + 0.18f * (float)Math.Sin(p.FlickerPhase) + 0.10f * (float)Math.Sin(p.FlickerPhase * 1.73f + 1.1f);
                    float val = p.PeakIntensity * env * shim;
                    if (d < 0.01f) val *= 1f - u;
                    p.Intensity = Clamp01(val);
                    p.Heat = Clamp01(0.30f + 0.70f * p.Intensity);
                    float lenJitter = 0.88f + 0.22f * env * (0.85f + 0.15f * (float)Math.Sin(p.FlickerPhase * 0.65f));
                    p.CurrentLengthM = p.LengthM * lenJitter;
                }
            }
            else
            {
                p.Intensity = 0f;
                p.Heat = 0f;
                p.CurrentLengthM = 0f;
                if (d <= 0.001f)
                {
                    if (p.Timer > 0.12f) p.Timer = 0.12f;
                    return;
                }
                p.Timer -= dt;
                if (p.Timer <= 0f)
                {
                    // Trigger a new random muted fire lick on this stub (L93).
                    p.Active = true;
                    p.JustIgnited = true;
                    p.Timer = 0f;
                    float rDur = NextFloat(ref p.Rng);
                    // Brief natural pops (44-159 ms) instead of prolonged blowtorch jets.
                    p.Duration = 0.044f + (rDur * rDur) * 0.115f;
                    float rPow = NextFloat(ref p.Rng);
                    p.PeakIntensity = (0.42f + 0.46f * rPow) * (0.45f + 0.55f * d);
                    float slipBoost = 1f + 0.0005f * speed;
                    p.LengthM = (0.105f + 0.115f * (0.35f * rPow + 0.65f * NextFloat(ref p.Rng))) * (0.65f + 0.35f * d) * slipBoost;
                    p.WidthScale = 0.72f + 0.26f * NextFloat(ref p.Rng);
                    p.RollDeg = NextFloat(ref p.Rng) * 360f;
                    p.FlickerPhase = NextFloat(ref p.Rng) * 6.2831853f;
                    p.FlickerFreq = 18f + 18f * NextFloat(ref p.Rng);
                    p.Variant = (int)(NextFloat(ref p.Rng) * 4f) & 3;
                    p.Intensity = Clamp01(p.PeakIntensity * 0.52f);
                    p.Heat = Clamp01(0.28f + 0.68f * p.Intensity);
                    p.CurrentLengthM = p.LengthM * 0.74f;
                }
            }
        }
    }

    /// <summary>
    /// Pure, Unity-free, allocation-free calibration, smoothing and indicator logic for the CI-109 functional cockpit dials (L92).
    /// Angle convention: degrees clockwise from 12 o'clock (+up toward +right as viewed by the pilot).
    /// Scale bounds match Source/Art/tex/ci109_interior_textures.py DIAL verbatim.
    /// </summary>
    public static class CI109CockpitDialsLogic
    {
        public struct Telemetry
        {
            public bool Alive;
            public bool EngineOperable;
            public float SpeedMps;          // Aircraft.speed (m/s; HUD displays speed * 3.6 km/h)
            public float AltitudeAslM;      // GlobalY() metres ASL
            public float HeadingDeg;        // Magnetic / world yaw [0, 360)
            public float AoaDeg;            // Aerodynamic angle of attack (deg)
            public float PropRpmRatio;      // ConstantSpeedProp.GetRPMRatio() (0..1+)
            public float EngineRpmRatio;    // TurbineEngine.GetRPMRatio() (0..1+)
            public float PowerRatio;        // currentPower / maxPower (0..1+)
            public float ThrottleInput;     // Pilot throttle lever (0..1)
            public float StartedAmount;     // TurbineEngine.startedAmount (0..1)
            public float FuelFrac;          // Aircraft.GetFuelLevel() (0..1)
            public float FlapPos;           // HighLiftDevice.position (0..1)
            public int GearState;           // 0=Uninit, 1=LockedRetracted, 2=LockedExtended, 3=Retracting, 4=Extending
            public float TimeOfDayHours;    // LevelInfo.timeOfDay [0, 24)
            public float YawInput;          // [-1, 1] for rudder pedals
        }

        public struct State
        {
            public bool Initialized;
            public float SimTime;
            public float CoolantTempC;
            public float O2Bar;
            public float BreathPhase;
            // Smoothed needle angles (deg CW from 12 o'clock)
            public float AngAsi;
            public float AngAltFine;        // 0..1000 m per rev (long white)
            public float AngAltCoarse;      // 0..10000 m per rev (short amber KM x1)
            public float AngRpm;
            public float AngBoost;
            public float AngTemp;
            public float AngFuel;
            public float AngOil;
            public float AngClkMin;
            public float AngClkHr;
            public float AngO2;
            public float SmoothHeadingDeg;
            public float SmoothYaw;
            // Live indicator intensities [0, 1] (0 = dim/off, 1 = bright lit)
            public float GearLit;
            public float FlapLit;
            public float FuelLit;
            public float WarnLit;
            public float FlowLit;
            public float AoaFastLit;        // Top amber V (low AoA / fast)
            public float AoaOnSpeedLit;     // Middle green O (on-speed)
            public float AoaSlowLit;        // Bottom red ^ (high AoA / slow)
            // Computed physical readouts (useful for logs & tests)
            public float ReadoutKmh;
            public float ReadoutAltM;
            public float ReadoutRpm;
            public float ReadoutBoostAta;
            public float ReadoutOilBar;
        }

        static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        static float Clamp01(float x) => x <= 0f ? 0f : x >= 1f ? 1f : x;
        static float Clamp(float x, float lo, float hi) => x <= lo ? lo : x >= hi ? hi : x;
        static float Safe(float x, float fallback = 0f) => Finite(x) ? x : fallback;

        public static float Wrap360(float deg)
        {
            if (!Finite(deg)) return 0f;
            float r = deg % 360f;
            return r < 0f ? r + 360f : r;
        }

        public static float ScaleAngle(float value, float minVal, float maxVal, float startDeg, float sweepDeg)
        {
            if (!Finite(value) || !(maxVal > minVal)) return startDeg;
            float frac = Clamp01((value - minVal) / (maxVal - minVal));
            return startDeg + sweepDeg * frac;
        }

        public static float MoveExp(float cur, float target, float tau, float dt)
        {
            if (!Finite(cur)) return target;
            if (tau <= 1e-4f || dt <= 0f) return target;
            float a = 1f - (float)Math.Exp(-dt / tau);
            return cur + (target - cur) * a;
        }

        public static float MoveExpAngle(float curDeg, float targetDeg, float tau, float dt)
        {
            float c = Wrap360(curDeg);
            float t = Wrap360(targetDeg);
            if (tau <= 1e-4f || dt <= 0f) return t;
            float delta = t - c;
            if (delta > 180f) delta -= 360f;
            else if (delta < -180f) delta += 360f;
            float a = 1f - (float)Math.Exp(-dt / tau);
            return Wrap360(c + delta * a);
        }

        // Exact dial angle formulas matching Source/Art/tex/ci109_interior_textures.py DIAL table.
        public static float AsiAngle(float kmh) => ScaleAngle(kmh, 0f, 800f, -150f, 300f);
        public static float AltFineAngle(float altM) => Wrap360((Math.Max(0f, Safe(altM)) / 1000f) * 360f);
        public static float AltCoarseAngle(float altM) => Wrap360((Math.Max(0f, Safe(altM)) / 10000f) * 360f);
        public static float RpmAngle(float rpm) => ScaleAngle(rpm, 0f, 2800f, -135f, 270f);
        public static float BoostAngle(float ata) => ScaleAngle(ata, 0.6f, 1.8f, -110f, 220f);
        public static float TempAngle(float tempC) => ScaleAngle(tempC, 0f, 100f, -120f, 240f);
        public static float FuelAngle(float fuelFrac) => ScaleAngle(fuelFrac, 0f, 1f, -95f, 190f);
        public static float OilAngle(float bar) => ScaleAngle(bar, 0f, 10f, -120f, 240f);
        public static float O2Angle(float bar) => ScaleAngle(bar, 0f, 150f, -120f, 240f);

        public static void ClockAngles(float hours24, out float minuteDeg, out float hourDeg)
        {
            float h = Safe(hours24);
            h = h % 24f;
            if (h < 0f) h += 24f;
            float fracHour = h - (float)Math.Floor(h);
            minuteDeg = Wrap360(fracHour * 360f);
            hourDeg = Wrap360(((h % 12f) / 12f) * 360f);
        }

        public static void Step(ref State s, in Telemetry tel, float dt)
        {
            if (!Finite(dt) || dt < 0f) dt = 0f;
            if (dt > 0.2f) dt = 0.2f;
            s.SimTime += dt;

            float spdMps = Math.Max(0f, Safe(tel.SpeedMps));
            float kmh = spdMps * 3.6f;
            float altM = Math.Max(0f, Safe(tel.AltitudeAslM));
            float started = Clamp01(Safe(tel.StartedAmount));
            float pwr = Clamp01(Safe(tel.PowerRatio));
            float thr = Clamp01(Safe(tel.ThrottleInput));
            float pRpm = Clamp(Safe(tel.PropRpmRatio), 0f, 1.15f);
            float eRpm = Clamp(Safe(tel.EngineRpmRatio), 0f, 1.15f);
            float fuel = Clamp01(Safe(tel.FuelFrac));
            float flaps = Clamp01(Safe(tel.FlapPos));
            float aoa = Safe(tel.AoaDeg);
            float hdg = Wrap360(tel.HeadingDeg);
            float yaw = Clamp(Safe(tel.YawInput), -1f, 1f);
            bool running = tel.Alive && tel.EngineOperable && started > 0.04f;

            // Physical engine readouts derived from live sim telemetry.
            // Native TurbineEngine + ConstantSpeedProp holds prop RPM near 0.99 at ground idle with flat pitch (0% power),
            // so modulate piston tachometer smoothly from spool-up (0..720 RPM) across idle->cruise->WEP (720..2700 RPM)
            // using engine power & throttle plus any prop overspeed excursion above 1.0.
            float maxSimRpm = pRpm > eRpm ? pRpm : eRpm;
            float spool = Clamp01(maxSimRpm / 0.88f) * started;
            float blendLoad = Clamp01(pwr * 0.82f + thr * 0.18f);
            float loadFrac = pwr > blendLoad ? pwr : blendLoad;
            float rpmCurve = 0.50f * loadFrac + 0.50f * (float)Math.Sqrt(loadFrac);
            float overspeed = spool > 0.80f ? Clamp((pRpm - 1.0f) * 700f, -120f, 100f) : 0f;
            float targetRpm;
            if (!tel.Alive) targetRpm = 0f;
            else if (running) targetRpm = Clamp(spool * (720f + rpmCurve * 1980f) + overspeed, 0f, 2800f);
            else targetRpm = Clamp(pRpm * 900f, 0f, 1200f); // windmilling prop if engine dead in flight
            float rpmNorm = Clamp01(targetRpm / 2700f);
            float targetBoost = running ? Clamp(0.65f + 1.15f * Clamp01(pwr * 0.92f + 0.08f * started), 0.6f, 1.8f) : 0.6f;
            float targetOil = running ? Clamp(started * (2.3f + 4.7f * rpmNorm + 0.9f * pwr), 0f, 9.5f) : 0f;
            float targetTemp = running
                ? Clamp(54f + 41f * pwr - 6.5f * Clamp01(spdMps / 180f), 22f, 98f)
                : 22f;

            if (!s.Initialized)
            {
                s.Initialized = true;
                // Initialize coolant near realistic operating equilibrium (warm airborne or warm idle on runway, ambient if stopped).
                s.CoolantTempC = running ? (spdMps > 20f ? Math.Max(68f, targetTemp) : Math.Max(52f, targetTemp)) : 22f;
                s.O2Bar = 135f;
                s.BreathPhase = 0f;
                s.AngAsi = AsiAngle(kmh);
                s.AngAltFine = AltFineAngle(altM);
                s.AngAltCoarse = AltCoarseAngle(altM);
                s.AngRpm = RpmAngle(targetRpm);
                s.AngBoost = BoostAngle(targetBoost);
                s.AngTemp = TempAngle(s.CoolantTempC);
                s.AngFuel = FuelAngle(fuel);
                s.AngOil = OilAngle(targetOil);
                ClockAngles(tel.TimeOfDayHours, out s.AngClkMin, out s.AngClkHr);
                s.AngO2 = O2Angle(s.O2Bar);
                s.SmoothHeadingDeg = hdg;
                s.SmoothYaw = yaw;
            }
            else
            {
                // First-order thermal & O2 evolution.
                float tempTau = targetTemp > s.CoolantTempC ? 18f : 26f;
                s.CoolantTempC = MoveExp(s.CoolantTempC, targetTemp, tempTau, dt);
                if (tel.Alive)
                {
                    float o2Drain = 0.006f + 0.024f * Clamp01((altM - 1500f) / 6000f);
                    s.O2Bar = Clamp(s.O2Bar - o2Drain * dt, 0f, 150f);
                    s.BreathPhase = (s.BreathPhase + dt * (6.2831853f / 4.2f)) % 6.2831853f;
                }

                float breathRipple = tel.Alive && s.O2Bar > 5f ? (float)Math.Sin(s.BreathPhase) * 1.2f : 0f;
                ClockAngles(tel.TimeOfDayHours, out float clkMinTgt, out float clkHrTgt);

                s.AngAsi = MoveExp(s.AngAsi, AsiAngle(kmh), 0.08f, dt);
                s.AngAltFine = MoveExpAngle(s.AngAltFine, AltFineAngle(altM), 0.08f, dt);
                s.AngAltCoarse = MoveExpAngle(s.AngAltCoarse, AltCoarseAngle(altM), 0.12f, dt);
                s.AngRpm = MoveExp(s.AngRpm, RpmAngle(targetRpm), 0.10f, dt);
                s.AngBoost = MoveExp(s.AngBoost, BoostAngle(targetBoost), 0.12f, dt);
                s.AngTemp = MoveExp(s.AngTemp, TempAngle(s.CoolantTempC), 0.25f, dt);
                s.AngFuel = MoveExp(s.AngFuel, FuelAngle(fuel), 0.20f, dt);
                s.AngOil = MoveExp(s.AngOil, OilAngle(targetOil), 0.14f, dt);
                s.AngClkMin = MoveExpAngle(s.AngClkMin, clkMinTgt, 0.05f, dt);
                s.AngClkHr = MoveExpAngle(s.AngClkHr, clkHrTgt, 0.05f, dt);
                s.AngO2 = MoveExp(s.AngO2, O2Angle(s.O2Bar + breathRipple), 0.15f, dt);
                s.SmoothHeadingDeg = MoveExpAngle(s.SmoothHeadingDeg, hdg, 0.16f, dt);
                s.SmoothYaw = MoveExp(s.SmoothYaw, yaw, 0.06f, dt);
            }

            s.ReadoutKmh = kmh;
            s.ReadoutAltM = altM;
            s.ReadoutRpm = targetRpm;
            s.ReadoutBoostAta = targetBoost;
            s.ReadoutOilBar = targetOil;

            // Live 2x2 advisory annunciators (GEAR, FLAP, FUEL, WARN) + O2 FLOW blinker.
            float blinkSlow = (Math.Sin(s.SimTime * 6.0) >= 0.0) ? 1f : 0.15f;
            float blinkFast = (Math.Sin(s.SimTime * 14.0) >= 0.0) ? 1f : 0.10f;

            // GearState: 1=LockedRetracted, 2=LockedExtended, 3=Retracting, 4=Extending
            if (!tel.Alive) s.GearLit = 0f;
            else if (tel.GearState == 2) s.GearLit = 1f;
            else if (tel.GearState == 3 || tel.GearState == 4) s.GearLit = blinkSlow;
            else s.GearLit = 0f;

            s.FlapLit = tel.Alive && flaps > 0.05f ? 1f : 0f;

            if (!tel.Alive) s.FuelLit = 0f;
            else if (fuel < 0.08f) s.FuelLit = blinkSlow;
            else if (fuel < 0.20f) s.FuelLit = 1f;
            else s.FuelLit = 0f;

            bool engFail = !tel.EngineOperable;
            bool lowOil = (spdMps > 20f || started > 0.5f) && targetOil < 2.0f;
            bool overheat = s.CoolantTempC > 92.5f;
            bool stallWarn = spdMps > 25f && aoa > 16.5f;
            if (!tel.Alive) s.WarnLit = 0f;
            else if (engFail || stallWarn) s.WarnLit = blinkFast;
            else if (lowOil || overheat) s.WarnLit = 1f;
            else s.WarnLit = 0f;

            // O2 FLOW breathing indicator: softly pulses bright on inhalation half-cycle while O2 > 5 bar.
            float inh = 0.5f + 0.5f * (float)Math.Sin(s.BreathPhase);
            s.FlowLit = (tel.Alive && s.O2Bar > 5f) ? (0.18f + 0.82f * inh * inh) : 0f;

            // Left windscreen AoA Indexer Chevron Pod (amber V fast, green O on-speed, red ^ slow/stall).
            if (!tel.Alive || spdMps < 15f)
            {
                s.AoaFastLit = 0f;
                s.AoaOnSpeedLit = 0f;
                s.AoaSlowLit = 0f;
            }
            else if (aoa < 5.5f)
            {
                s.AoaFastLit = 1f; s.AoaOnSpeedLit = 0f; s.AoaSlowLit = 0f;
            }
            else if (aoa < 6.8f)
            {
                s.AoaFastLit = 1f; s.AoaOnSpeedLit = 1f; s.AoaSlowLit = 0f;
            }
            else if (aoa <= 9.2f)
            {
                s.AoaFastLit = 0f; s.AoaOnSpeedLit = 1f; s.AoaSlowLit = 0f;
            }
            else if (aoa <= 10.5f)
            {
                s.AoaFastLit = 0f; s.AoaOnSpeedLit = 1f; s.AoaSlowLit = 1f;
            }
            else
            {
                s.AoaFastLit = 0f; s.AoaOnSpeedLit = 0f;
                s.AoaSlowLit = aoa > 16.0f ? blinkFast : 1f;
            }
        }
    }

    /// <summary>
    /// Pure, Unity-free, allocation-free geometry and floor-rescue math for the L93 spawn-menu preview ground-drop guard
    /// (CI109PreviewGuard.cs; active only in AircraftSelectionMenu preview, zero effect in Local/Remote flight).
    /// </summary>
    public static class CI109PreviewGuardLogic
    {
        static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

        /// <summary>Normalizes a surface normal oriented upward (+Y) and clamps its tilt from vertical to maxTiltDeg.
        /// Returns (0, 1, 0) on zero, degenerate or non-finite input.</summary>
        public static void ClampNormalTilt(float nx, float ny, float nz, float maxTiltDeg, out float ox, out float oy, out float oz)
        {
            ox = 0f; oy = 1f; oz = 0f;
            if (!Finite(nx) || !Finite(ny) || !Finite(nz)) return;
            double len = Math.Sqrt((double)nx * nx + (double)ny * ny + (double)nz * nz);
            if (!(len > 1e-6)) return;
            double x = nx / len, y = ny / len, z = nz / len;
            if (y < 0.0) { x = -x; y = -y; z = -z; }
            double maxRad = (Finite(maxTiltDeg) ? Math.Max(0.0, Math.Min(80.0, (double)maxTiltDeg)) : 20.0) * (Math.PI / 180.0);
            double minY = Math.Cos(maxRad);
            if (y >= minY)
            {
                ox = (float)x; oy = (float)y; oz = (float)z;
                return;
            }
            double horiz = Math.Sqrt(x * x + z * z);
            if (!(horiz > 1e-6)) return;
            double maxHoriz = Math.Sin(maxRad);
            double scale = maxHoriz / horiz;
            ox = (float)(x * scale);
            oy = (float)minY;
            oz = (float)(z * scale);
        }

        /// <summary>Computes the vertical spawn lift (m) applied before SetComplexPhysics so every gear castPoint has safe
        /// headroom above the local surface, bounded to [minLiftM, maxLiftM] (or minLiftM if non-finite).</summary>
        public static float ComputeSpawnLiftM(float maxDeficitM, float minLiftM, float maxLiftM)
        {
            float lo = Finite(minLiftM) ? minLiftM : 0f;
            float hi = Finite(maxLiftM) && maxLiftM >= lo ? maxLiftM : lo;
            if (!Finite(maxDeficitM)) return lo;
            float lift = maxDeficitM > lo ? maxDeficitM : lo;
            return lift > hi ? hi : lift;
        }

        /// <summary>Damped upward support force (N) for a preview gear whose short native Linecast missed while the tire
        /// penetrated below the surface. Strictly >= 0 and capped at springRate * travel * capFactor.</summary>
        public static float SafetySpringForce(float penetrationM, float relVelY, float springRate, float dampingRate, float travel, float capFactor)
        {
            if (!Finite(penetrationM) || !(penetrationM > 0f)) return 0f;
            if (!Finite(springRate) || !(springRate > 0f)) return 0f;
            float damp = Finite(dampingRate) && dampingRate > 0f ? dampingRate : 0f;
            float vy = Finite(relVelY) ? relVelY : 0f;
            float f = springRate * penetrationM - damp * vy;
            if (!(f > 0f) || !Finite(f)) return 0f;
            float tr = Finite(travel) && travel > 0f ? travel : 0.15f;
            float cf = Finite(capFactor) && capFactor > 0f ? capFactor : 1.6f;
            float cap = springRate * tr * cf;
            return f > cap ? cap : f;
        }

        /// <summary>True when the selection preview has sunk below safe ground clearance, is falling unsupported below parked
        /// height, or has tipped abnormally from its rest attitude.</summary>
        public static bool NeedsFloorRescue(float relHeightM, float spawnOffsetY, float relVelY, int groundedCount, float tiltErrDeg, float dropM, float maxTiltErrDeg)
        {
            if (!Finite(relHeightM) || !Finite(spawnOffsetY)) return false;
            float d = Finite(dropM) && dropM > 0f ? dropM : 0.16f;
            if (relHeightM < spawnOffsetY - d) return true;
            if (groundedCount <= 0 && relHeightM < spawnOffsetY - 0.04f && Finite(relVelY) && relVelY < -0.6f) return true;
            float mt = Finite(maxTiltErrDeg) && maxTiltErrDeg > 0f ? maxTiltErrDeg : 22f;
            if (Finite(tiltErrDeg) && tiltErrDeg > mt) return true;
            return false;
        }
    }
}
