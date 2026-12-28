// OA190RuntimeLogic: the pure decision logic of the OA-190 runtime features, with no Unity or game type, so that the offline console
// test (tools/logic-test) compiles this exact file. Each Unity-side feature reads native state, calls one of these functions and
// writes the result back; everything that can be wrong in the arithmetic is tested here.
//   * OA190SuperchargerLogic   (L10)  power factor and the extra fuel draw
//   * OA190GroundClampLogic    (D25)  pitch-input clamp while only the mains touch
//   * OA190LoadoutGuardLogic   (L4)   AI rocket-pod swap decision
//   * OA190SpawnPresetLogic    (L65)  air-spawn prop state (speed-law blade angle, governed rpm) and the FBW spawn trim table
//   * OA190PropForcePointLogic (L64)  in-plane prop force split, step decision, native imbalance force
//   * OA190Aabb                       root-frame AABBs and their proximity (own-part contact exclusion)
//   * OA190MassCenterLogic     (D9)   which OA190_MassCenter_ child frame binds to a part
//   * OA190RootInertiaLogic    (L55)  explicit root inertia tensor: validity, apply / skip decision, drift test, the +60 s log timer
//   * OA190AiTakeoffLogic      (L70)  AI take-off assist: gate, fades, wings-level roll law, blend; the switched-off power schedule
//   * OA190ReadbackLogic       (L71)  prop-axis inertia of a principal tensor and the angular-velocity torque cap I_ax x w_max / dt
//   * OA190PropTorqueTrimLogic (L79)  prop torque trim: step decision, per-step vector cap, roll / yaw feed-forward, low-pass, handover, blend
using System;
using System.Globalization;

namespace OA190Runtime
{
    public static class OA190SuperchargerLogic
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

    public static class OA190GroundClampLogic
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

    public enum OA190LoadoutAction { Keep, SwapToBombs, SwapToClean }

    public static class OA190LoadoutGuardLogic
    {
        /// <summary>L14 (CI-109 L4): an AI-controlled OA190 (networked, no player) given a guarded store on the carrier set (RocketPod1_single,
        /// gunpod_20mm, bomb_500_single: OA190Names.AiForbiddenWingMounts) swaps to the first AI-safe store (OA190Names.LightBombMounts), or to
        /// clean when none is offered or the HQ restricts every one. Player aircraft, the spawn-menu preview, other sets and other mounts: Keep.</summary>
        public static OA190LoadoutAction Decide(bool networked, bool hasPlayer, int setIndex, int wingSet, string mountKey,
            string[] forbidden, bool bombOffered, bool bombRestricted)
        {
            if (!networked || hasPlayer) return OA190LoadoutAction.Keep;
            if (setIndex != wingSet || string.IsNullOrEmpty(mountKey) || forbidden == null) return OA190LoadoutAction.Keep;
            if (Array.IndexOf(forbidden, mountKey) < 0) return OA190LoadoutAction.Keep;
            return bombOffered && !bombRestricted ? OA190LoadoutAction.SwapToBombs : OA190LoadoutAction.SwapToClean;
        }

        /// <summary>The [Loadout] AIRocketSwap description (CI-109 nit N1): names every guarded store and the AI-safe replacement list.</summary>
        public static string AiSwapDescription(string[] guarded, string[] safe)
        {
            return "OA-190 only (L14; CI-109 L4): an AI-controlled OA-190 given a guarded store on the carrier stations (" + Join(guarded, ", ", "none") +
                ") carries the first AI-safe store the station offers instead (" + Join(safe, " or ", "none") + "), or a clean station when none is offered " +
                "or the HQ restricts it. Guarded: the laser-guided rocket pod (the AI needs a designator), the gun pod and the 500 kg bomb (no AI " +
                "take-off / landing case with them yet). Player loadouts are never changed. Off = native (the AI may carry any of them).";
        }

        /// <summary>The items joined with the separator (config / log text); <paramref name="empty"/> for a null or empty list.</summary>
        public static string Join(string[] items, string separator, string empty)
        {
            if (items == null || items.Length == 0) return empty;
            return string.Join(separator, items);
        }
    }

    public static class OA190SpawnPresetLogic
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
    public enum OA190PropForcePointSkip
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

    public static class OA190PropForcePointLogic
    {
        /// <summary>The step decision, in priority order: switch, simulated here, operable, attached, bodies present, separate bodies.</summary>
        public static OA190PropForcePointSkip Decide(bool switchOn, bool localSim, bool operable, bool attached, bool bodies, bool separateBodies)
        {
            if (!switchOn) return OA190PropForcePointSkip.SwitchOff;
            if (!localSim) return OA190PropForcePointSkip.NotLocalSim;
            if (!operable) return OA190PropForcePointSkip.Inoperable;
            if (!attached) return OA190PropForcePointSkip.Detached;
            if (!bodies) return OA190PropForcePointSkip.NoBody;
            if (!separateBodies) return OA190PropForcePointSkip.MergedBody;
            return OA190PropForcePointSkip.None;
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
    public struct OA190Aabb
    {
        public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        public bool Valid;

        public static OA190Aabb Empty => new OA190Aabb { MinX = float.PositiveInfinity, MinY = float.PositiveInfinity, MinZ = float.PositiveInfinity,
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
        public static OA190Aabb FromLocalBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ, float[] m)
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
        public static bool Near(in OA190Aabb a, in OA190Aabb b, float margin)
        {
            if (!a.Valid || !b.Valid) return false;
            return a.MinX - margin <= b.MaxX && b.MinX - margin <= a.MaxX
                && a.MinY - margin <= b.MaxY && b.MinY - margin <= a.MaxY
                && a.MinZ - margin <= b.MaxZ && b.MinZ - margin <= a.MaxZ;
        }
    }

    public static class OA190MassCenterLogic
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
    public enum OA190RootInertiaSkip
    {
        None,
        /// <summary>[Features] RootInertia = false.</summary>
        SwitchOff,
        /// <summary>The design carries no explicit tensor (OA190Names.RootInertiaExplicit false, design &lt;= 1.3).</summary>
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

    public static class OA190RootInertiaLogic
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
        public static OA190RootInertiaSkip Decide(bool switchOn, bool designExplicit, bool designValid, bool simulatedHere, bool simplePhysics,
            bool complexReached)
        {
            if (!switchOn) return OA190RootInertiaSkip.SwitchOff;
            if (!designExplicit) return OA190RootInertiaSkip.DesignAutomatic;
            if (!designValid) return OA190RootInertiaSkip.DesignInvalid;
            if (!simulatedHere) return OA190RootInertiaSkip.NotSimulated;
            if (simplePhysics) return OA190RootInertiaSkip.SimplePhysics;
            if (!complexReached) return OA190RootInertiaSkip.NotComplexYet;
            return OA190RootInertiaSkip.None;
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
    public enum OA190AiTakeoffSkip
    {
        None,
        /// <summary>[Features] AiTakeoffAssist and [Features] AiTakeoffPowerSchedule are both false.</summary>
        SwitchOff,
        /// <summary>The design carries no runtime.components.AiTakeoffAssist (OA190Names.AiTakeoffAssistInDesign false, design &lt;= 1.5).</summary>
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
    public static class OA190AiTakeoffLogic
    {
        const double Rad2Deg = 180.0 / Math.PI;

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        // Review b4 F2 (0.1.3 fix phase): the enum names as interned literals, indexed by value. OA190AiTakeoffAssist sets LastSkip from this table
        // on every FilterInputs call outside the assist; Enum.ToString there boxed the enum and allocated once per physics step per OA-190. The
        // logic test checks the table against ToString for every value; dll-check R11 checks the shipped IL has no box / constrained. in the feature.
        static readonly string[] SkipNames = { "None", "SwitchOff", "DesignAbsent", "NotLocalSim", "PlayerPilot", "NotTakeoffState", "OutOfEnvelope", "NonFinite" };

        /// <summary>Number of names in the skip table (the logic test compares it with the enum's value count).</summary>
        public static int SkipNameCount => SkipNames.Length;

        /// <summary>The enum name of a skip reason, without boxing or allocation (the same string instance every call); "Unknown" out of range.</summary>
        public static string SkipName(OA190AiTakeoffSkip s)
        {
            int i = (int)s;
            return i >= 0 && i < SkipNames.Length ? SkipNames[i] : "Unknown";
        }

        /// <summary>The step decision, in priority order: switches, design entry, simulated here, AI pilot, take-off state.</summary>
        public static OA190AiTakeoffSkip Decide(bool anySwitchOn, bool designPresent, bool localSim, bool aiPilot, bool takeoffState)
        {
            if (!anySwitchOn) return OA190AiTakeoffSkip.SwitchOff;
            if (!designPresent) return OA190AiTakeoffSkip.DesignAbsent;
            if (!localSim) return OA190AiTakeoffSkip.NotLocalSim;
            if (!aiPilot) return OA190AiTakeoffSkip.PlayerPilot;
            if (!takeoffState) return OA190AiTakeoffSkip.NotTakeoffState;
            return OA190AiTakeoffSkip.None;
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
        /// RPMRatio x sigma x startedAmount (clamped 0..1), times the OA190Supercharger factor (1 when off).</summary>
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
    public static class OA190ReadbackLogic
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

    /// <summary>Why the L79 prop torque trim does not measure this physics step (OA190PropTorqueTrimLogic.Decide, in priority order). Design 1.7
    /// PropTorqueTrim.scope: switch off / not local / merged (and design absent / no body) reset the trim (nothing applied); an inoperable or
    /// detached prop or a non-finite value makes the measured term 0 and the filtered term decays to 0 over the low-pass (OA190PropTorqueTrimLogic.Decays).</summary>
    public enum OA190PropTorqueTrimSkip
    {
        None,
        /// <summary>[Features] PropTorqueTrim = false.</summary>
        SwitchOff,
        /// <summary>The design carries no runtime.components.PropTorqueTrim (OA190Names.PropTorqueTrimInDesign false, design &lt;= 1.6).</summary>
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
    public static class OA190PropTorqueTrimLogic
    {
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        // The enum names as interned literals indexed by value (no Enum.ToString / boxing on the per-step path; dll-check R12 scans the IL).
        static readonly string[] SkipNames = { "None", "SwitchOff", "DesignAbsent", "NotLocalSim", "NoBody", "MergedBody", "Inoperable", "Detached", "NonFinite" };

        /// <summary>Number of names in the skip table (the logic test compares it with the enum's value count).</summary>
        public static int SkipNameCount => SkipNames.Length;

        /// <summary>The enum name of a skip reason without boxing or allocation (the same instance every call); "Unknown" out of range.</summary>
        public static string SkipName(OA190PropTorqueTrimSkip s)
        {
            int i = (int)s;
            return i >= 0 && i < SkipNames.Length ? SkipNames[i] : "Unknown";
        }

        /// <summary>Handover modes (OA190Names.PropTorqueTrimHandoverModeId): 0 none (design absent: weight 0), 1 speedGate (weight =
        /// Ramp(IAS; iasStart, iasEnd), on through the take-off roll), 2 radarAltFade (weight = min(Ramp(IAS), Ramp(radarAlt; altStart, altEnd))).</summary>
        public const int ModeNone = 0, ModeSpeedGate = 1, ModeRadarAltFade = 2;

        /// <summary>The step decision, in priority order: switch, design entry, simulated here, bodies, separate bodies (complex physics),
        /// prop operable, prop part attached.</summary>
        public static OA190PropTorqueTrimSkip Decide(bool switchOn, bool designPresent, bool localSim, bool bodies, bool separateBodies, bool operable, bool attached)
        {
            if (!switchOn) return OA190PropTorqueTrimSkip.SwitchOff;
            if (!designPresent) return OA190PropTorqueTrimSkip.DesignAbsent;
            if (!localSim) return OA190PropTorqueTrimSkip.NotLocalSim;
            if (!bodies) return OA190PropTorqueTrimSkip.NoBody;
            if (!separateBodies) return OA190PropTorqueTrimSkip.MergedBody;
            if (!operable) return OA190PropTorqueTrimSkip.Inoperable;
            if (!attached) return OA190PropTorqueTrimSkip.Detached;
            return OA190PropTorqueTrimSkip.None;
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
        public static bool Decays(OA190PropTorqueTrimSkip s) =>
            s == OA190PropTorqueTrimSkip.Inoperable || s == OA190PropTorqueTrimSkip.Detached || s == OA190PropTorqueTrimSkip.NonFinite;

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

    /// <summary>Pure decision logic for OA190AiLandingAssist (AI-only taildragger flare, anti-bounce rollout pitch, progressive braking,
    /// and damped runway centerline yaw tracking). Signs: pitch input &lt; 0 is nose-up (positive = nose-down), noseUpRateDegS &gt; 0 is
    /// pitching nose-up (-localAngVel.x), yaw input &gt; 0 turns right, yawRateDegS &gt; 0 is turning right (+localAngVel.y).</summary>
    public static class OA190AiLandingLogic
    {
        const float Deg2Rad = (float)(Math.PI / 180.0);

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
        static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

        // AIPilotLandingState.JoinPattern asks for 130 m/s + 20 m/s per km from its moving
        // waypoint. In the 0.1.9 circuit this accelerated the OA-190 from 131 to 148 m/s just
        // before the base turn. Limit the extra power ahead of that turn. Preserve native
        // climb/recovery power and leave the existing final approach speed law in charge.
        public static float PatternThrottle(float native, float speed, float reference, float range,
            bool inbound, float radarAlt, float vs, float bank)
        {
            if (!Finite(native) || !Finite(speed) || !Finite(reference) || !Finite(range) ||
                !Finite(radarAlt) || !Finite(vs) || !Finite(bank) || radarAlt < 75f || range > 8000f ||
                (vs < -12f && (radarAlt < 200f || speed < reference + 55f)) ||
                (Math.Abs(bank) > 55f && speed < reference + 55f)) return native;
            float target = reference + 55f + 0.012f * Math.Max(0f, range - 4000f);
            if (inbound) target = Math.Min(target, reference + 10f + 0.012f * range);
            // The native idle prop drag deploys only at exactly zero throttle.
            float cap = Clamp(0.42f + 0.055f * (target - speed), 0f, 1f);
            return Math.Min(native, cap);
        }

        // JoinPattern follows terrain. On a rising approach this can put its
        // waypoint lower than the final turn, even over a perfectly clear route.
        // Keep the higher native waypoint. Build height gradually on downwind
        // so the pilot need not make up the difference while banked on base.
        public static float BaseWaypointY(float nativeY, float touchdownY, float distance, float cross,
            float track, float speed)
        {
            if (!Finite(nativeY) || !Finite(touchdownY) || !Finite(distance) || !Finite(cross) ||
                !Finite(track) || !Finite(speed) || distance < 300f || distance > 5400f ||
                Math.Abs(cross) < 600f || Math.Abs(cross) > 5100f || speed < 90f) return nativeY;
            bool downwind = Math.Abs(track) > 104f;
            bool baseLeg = distance >= 2450f && Math.Abs(track) >= 32f && cross * track < 0f;
            if (!downwind && !baseLeg) return nativeY;
            // At turn entry the hold is 5% of ~3.5 km. Include room to
            // round out the descent and roll into the turn with a taildragger.
            float floor = 120f + 110f * Clamp01((distance - 300f) / 1400f);
            return Math.Max(nativeY, touchdownY + floor);
        }

        // A lightly loaded aircraft can leave the last turn with too much energy
        // for idle drag to dissipate on final. Keep the prop at idle as it rolls
        // inbound, only above the approach and with ample speed in reserve.
        public static float InboundThrottle(float native, float speed, float reference, float height,
            float radarAlt, float distance, float track, float vs)
        {
            if (!Finite(native) || !Finite(speed) || !Finite(reference) || !Finite(height) ||
                !Finite(radarAlt) || !Finite(distance) || !Finite(track) || !Finite(vs) ||
                reference >= 60f || speed <= reference + 30f || height < 0.05f * distance ||
                radarAlt < 100f || distance < 1650f || distance > 3600f ||
                Math.Abs(track) > 35f || vs < -12f) return native;
            return Math.Min(native, 0f);
        }

        // All distances are metres in the assigned runway frame. A positive distance is
        // before touchdown. Track is the horizontal ground track, independent of crab angle.
        public static bool CanJoinFinal(float distance, float cross, float height, float track, float tas, float reference)
        {
            if (!Finite(distance) || !Finite(cross) || !Finite(height) || !Finite(track) || !Finite(tas) || !Finite(reference)
                || distance < 1500f || distance > 4600f || height < 45f || height > 0.12f * distance + 25f) return false;
            bool straight = Math.Abs(cross) < Math.Min(360f, 0.12f * distance) && Math.Abs(track) < 20f
                && tas < reference + 12f + 0.012f * distance;
            // A normal base leg crosses towards the extended centreline, near the 3 km fix.
            // Do not count the same position outbound, on the far side, or above the circuit.
            bool onBase = Math.Abs(distance - 3000f) < 480f && Math.Abs(cross) < 2000f
                && Math.Abs(track) > 62f && Math.Abs(track) < 110f && cross * track < 0f
                && tas < reference + 71f;
            return straight || onBase;
        }

        // Native reachedFinal requires a direct hit on a 500 m sphere. A shallow intercept
        // can pass it parallel to the runway. Accept the same lateral room along the inbound
        // corridor while retaining enough runway lead for the turn, power reduction and gear.
        public static bool CanTurnInbound(float distance, float cross, float height, float track, float reference = 62f)
        {
            // The heavy aircraft takes longer to roll onto final from a nearly
            // perpendicular base leg. Lead that turn by at most 0.85 s at
            // 108 m/s. Keep the original capture corridor for shallow entries.
            float lead = Finite(reference) && distance > 2450f && distance < 3550f
                ? 92f * Clamp01((reference - 62f) / 2f) * Clamp01((Math.Abs(track) - 72f) / 10f)
                : 0f;
            return Finite(distance) && Finite(cross) && Finite(height) && Finite(track)
                && distance > 1350f && distance < 4650f && height > 35f && height < 0.13f * distance + 30f
                && Math.Abs(cross) < 510f + lead && Math.Abs(track) < 106f
                && (cross * track <= 0f || Math.Abs(track) < 20f || Math.Abs(cross) < 80f);
        }

        /// <summary>Inverted-prevention bank guard during Turning_to_Final: leaves nativeRoll untouched while |bankDeg| &lt;= 76 deg
        /// (preserving normal native base-to-final turns), and opposes further roll past 76 deg so neither left nor right turns roll past
        /// 90 deg inverted and slice off altitude.</summary>
        public static float FinalTurnBankGuard(float nativeRoll, float bankDeg, float rollRateDegS)
        {
            if (!Finite(nativeRoll) || !Finite(bankDeg) || !Finite(rollRateDegS)) return nativeRoll;
            float ab = Math.Abs(bankDeg);
            if (ab <= 76f) return nativeRoll;
            float sign = bankDeg > 0f ? 1f : -1f;
            float excess = ab - 76f;
            float outwardRate = sign * rollRateDegS;
            float maxInto = Clamp(0.25f - 0.12f * excess - 0.020f * outwardRate, -0.85f, 0.25f);
            if (sign > 0f) return nativeRoll > maxInto ? maxInto : nativeRoll;
            return nativeRoll < -maxInto ? -maxInto : nativeRoll;
        }

        /// <summary>Smooth, critically-damped AI flare pitch input in Stabilized_Approach below 9.5 m radarAlt (blended over 9.5..7.0 m).
        /// Arrests steep native glideslope sink (-3.5..-4.2 m/s) smoothly toward -1.35 m/s at wheel contact without mid-flare pitch
        /// oscillation, always flooring positive (nose-down) native FBW fighting to 0 inside the flare.</summary>
        public static float FlarePitch(float nativePitch, float radarAlt, float vs, float pitchDeg, float noseUpRateDegS, float ias,
            float adjLandingSpeed = 62f)
        {
            if (!Finite(nativePitch) || !Finite(radarAlt) || !Finite(vs) || !Finite(pitchDeg) || !Finite(noseUpRateDegS) || !Finite(ias))
                return nativePitch;
            if (radarAlt < 0f || radarAlt >= 9.5f || ias <= 40f) return nativePitch;
            float w = Clamp01((9.5f - radarAlt) / 2.5f);
            // Ramp target sink rate smoothly from -3.25 m/s at 9.5 m down to -1.35 m/s at 0.5 m
            float targetVs = -1.35f - 1.90f * Clamp01((radarAlt - 0.5f) / 9.0f);
            // Light RTB at Vref + 6.4 m/s struck the mains at -2.0 m/s and rebounded
            // onto the tailwheel. Soften the last 5 m only with excess speed in reserve.
            float light = Finite(adjLandingSpeed) ? Clamp01((61f - adjLandingSpeed) / 3f) : 0f;
            if (light > 0f)
                targetVs += 0.50f * light * Clamp01((ias - adjLandingSpeed - 2f) / 3f) * Clamp01((5f - radarAlt) / 2.5f);
            float vsErr = targetVs - vs;                                         // > 0: sinking too fast -> more nose-up (negative pitch input)
            float pitchGuard = pitchDeg > 10.5f ? 0.14f * (pitchDeg - 10.5f) : 0f;
            float delta = Clamp(-0.22f * vsErr + 0.032f * noseUpRateDegS + pitchGuard, -0.55f, 0.12f);
            float basePitch = nativePitch > 0f ? 0f : nativePitch;
            return Clamp(basePitch + w * delta, -0.80f, 0.10f);
        }

        // Native power holds a light aircraft near Vref + 5.4 until the flare,
        // enough to lift the mains again as the tail settles. Shed the last
        // metre per second progressively, retaining the existing low-speed floor.
        public static float FinalThrottle(float native, float radarAlt, float speed, float reference)
        {
            if (!Finite(radarAlt) || !Finite(speed) || !Finite(reference)) return native;
            float light = Clamp01((61f - reference) / 3f);
            float margin = 8f - 3.7f * light * Clamp01((36f - radarAlt) / 12f);
            return speed > reference + margin ? 0f : native;
        }

        /// <summary>Minimum throttle floor while airborne on short final (2..10 m) so the flare does not bleed airspeed below the
        /// native adjustedLandingSpeed gate; returns 0 below 2 m or above adjSpeed + 2.5 m/s.</summary>
        public static float FlareThrottleFloor(float radarAlt, float ias, float adjLandingSpeed)
        {
            if (!Finite(radarAlt) || !Finite(ias) || !Finite(adjLandingSpeed)) return 0f;
            if (radarAlt < 2.0f || radarAlt > 10.0f) return 0f;
            float deficit = (adjLandingSpeed + 2.5f) - ias;
            if (!(deficit > 0f)) return 0f;
            return Clamp(deficit * 0.12f, 0f, 0.35f);
        }

        // The native 1 m hop limit is below the measured 1.29 m wheel rebound at light
        // mass. Accept a small, aligned skip only immediately after confirmed main contact.
        // Leave space for the remainder of the hop plus a full conservative rollout.
        public static bool CanSettleHop(float elapsed, float agl, float vs, float groundSpeed, float bank,
            float headingError, float cross, float runwayLeft)
        {
            return elapsed >= 0f && elapsed <= 2.5f && agl > 1f && agl <= 2.25f && vs >= -3f && vs <= 2.5f
                && groundSpeed >= 35f && groundSpeed <= 75f && Math.Abs(bank) <= 7f
                && Math.Abs(headingError) <= 8f && Math.Abs(cross) <= 10f && Finite(runwayLeft)
                && runwayLeft > 150f + 0.28f * groundSpeed * groundSpeed;
        }

        public static bool HoldGoAroundGear(float agl, float vs) =>
            Finite(agl) && Finite(vs) && (agl < 20f || (agl < 60f && vs < 1.5f));

        /// <summary>Anti-bounce and early locked-tailwheel-planting pitch control in Touched_Down. Above vPlant = adjLandingSpeed - 9 m/s
        /// holds a 5.5..12.5 deg wheel-landing attitude (kills initial bounce while respecting OA190GroundClampLogic). At and below vPlant
        /// applies firm aft stick (-0.50) to plant the locked-straight tailwheel early while still near zero sideslip.</summary>
        public static float RolloutPitch(float nativePitch, float pitchDeg, float noseUpRateDegS, float ias, float adjLandingSpeed,
            bool anyMainOnGround, bool tailOnGround, float minAttitudeDeg, float clampGain, float clampLookahead)
        {
            if (!Finite(nativePitch) || !Finite(pitchDeg) || !Finite(noseUpRateDegS) || !Finite(ias) || !Finite(adjLandingSpeed)) return nativePitch;
            float vPlant = Clamp(adjLandingSpeed - 9f, 44f, 58f);
            float cmd;
            if (ias > vPlant)
            {
                float t = Clamp01((ias - vPlant) / 6f);                          // 0 at vPlant (12.5 deg), 1 at >= vPlant + 6 (5.5 deg)
                float targetPitch = 12.5f - 7.0f * t;
                // Positive pitch input = nose-down: counter pitch > targetPitch and nose-up kick (noseUpRateDegS > 0)
                // Use the remaining elevator travel against a light, fast main-wheel kick.
                float cap = 0.85f + 0.15f * Clamp01((ias - adjLandingSpeed - 3f) / 3f)
                    * Clamp01((noseUpRateDegS - 5f) / 10f);
                cmd = Clamp(0.16f * (pitchDeg - targetPitch) + 0.032f * noseUpRateDegS, -0.35f, cap);
            }
            else if (ias > 10f)
            {
                cmd = Clamp(Math.Min(nativePitch, -0.50f), -0.65f, 0.20f);
            }
            else
            {
                return nativePitch;
            }
            if (anyMainOnGround && !tailOnGround)
                cmd = OA190GroundClampLogic.Clamp(cmd, pitchDeg, -noseUpRateDegS * Deg2Rad, minAttitudeDeg, clampGain, clampLookahead);
            return Clamp(cmd, -1f, 1f);
        }

        /// <summary>Progressive brake cap in Touched_Down: 0 while airborne (no locked wheels on a hop), 0.80 above 45 m/s (matches P1
        /// braking so speed drops rapidly to tailwheel-plant speed without nose-over), ramping linearly to 0.95 at 25 m/s and below.</summary>
        public static float RolloutBrake(float nativeBrake, float ias, bool anyGearOnGround)
        {
            if (!Finite(nativeBrake) || !Finite(ias) || !anyGearOnGround) return 0f;
            float b = Clamp01(nativeBrake);
            float cap = ias > 45f ? 0.80f : ias > 25f ? 0.80f + (45f - ias) / 20f * 0.15f : 0.95f;
            return b < cap ? b : cap;
        }

        /// <summary>Signed heading error (deg, positive = aircraft nose right of runway direction) from horizontal forward vectors.</summary>
        public static float SignedHeadingErrorDeg(float acFwdX, float acFwdZ, float rwFwdX, float rwFwdZ)
        {
            if (!Finite(acFwdX) || !Finite(acFwdZ) || !Finite(rwFwdX) || !Finite(rwFwdZ)) return float.NaN;
            double al = Math.Sqrt((double)acFwdX * acFwdX + (double)acFwdZ * acFwdZ);
            double rl = Math.Sqrt((double)rwFwdX * rwFwdX + (double)rwFwdZ * rwFwdZ);
            if (!(al > 1e-6) || !(rl > 1e-6)) return float.NaN;
            double ax = acFwdX / al, az = acFwdZ / al, rx = rwFwdX / rl, rz = rwFwdZ / rl;
            // Unity XZ plane (X right, Z forward): runway right unit vector = (rz, -rx) = cross(up=(0,1,0), rw=(rx,0,rz)).
            double dot = ax * rx + az * rz;
            double right = ax * rz - az * rx;
            return (float)(Math.Atan2(right, dot) * 180.0 / Math.PI);
        }

        /// <summary>Updates the rollout yaw trim integrator (seeded from approach yaw at touchdown to preserve idle prop-torque trim
        /// without a step transient). Above 45 m/s floors trim at 0.40 so transient small right errors cannot bleed away idle P-factor trim;
        /// once tailwheel steering unlocks (&lt;= 28 m/s) decays smoothly toward 0 so the steerable tailwheel does not pull right.</summary>
        public static float UpdateRolloutYawTrim(float prevTrim, float hdgErrDeg, float crossErrM, float ias, bool tailUnlocked, float dt)
        {
            float lo = (!tailUnlocked && ias > 45f) ? 0.40f : -0.20f;
            float t = Finite(prevTrim) ? Clamp(prevTrim, lo, 0.85f) : 0f;
            if (!Finite(dt) || !(dt > 0f) || !Finite(ias)) return t;
            if (tailUnlocked)
                return t * (1f - Clamp01(2.5f * dt));
            if (!Finite(hdgErrDeg) || !Finite(crossErrM)) return t;
            float targetHdgErr = Clamp(-0.55f * crossErrM, -6f, 6f);
            float err = hdgErrDeg - targetHdgErr;
            return Clamp(t - 0.05f * err * dt, lo, 0.85f);
        }

        /// <summary>Damped rollout yaw steering along the runway centerline while ias &gt; 14 m/s. Uses full rudder authority (1.0)
        /// with critically damped rate feedback while the AI tailwheel is locked straight (&gt; 28 m/s), and tighter damped authority
        /// (0.40) once tailwheel steering unlocks at &lt;= 28 m/s.</summary>
        public static float RolloutYaw(float nativeYaw, float yawTrim, float hdgErrDeg, float crossErrM, float yawRateDegS,
            float ias, bool tailUnlocked, bool hasRunwayRef)
        {
            if (!Finite(nativeYaw) || !Finite(yawRateDegS) || !Finite(ias) || ias <= 14f) return nativeYaw;
            float trim = Finite(yawTrim) ? Clamp(yawTrim, -0.20f, 0.85f) : 0f;
            float lim = tailUnlocked ? 0.40f : 1.0f;
            if (!hasRunwayRef || !Finite(hdgErrDeg) || !Finite(crossErrM))
                return Clamp(nativeYaw - 0.05f * yawRateDegS, -lim, lim);
            float targetHdgErr = Clamp(-0.55f * crossErrM, -6f, 6f);
            float err = hdgErrDeg - targetHdgErr;
            float kp = tailUnlocked ? 0.055f : 0.10f;
            float kd = tailUnlocked ? 0.050f : 0.14f;
            return Clamp(trim - kp * err - kd * yawRateDegS, -lim, lim);
        }
    }

    /// <summary>Local yaw command to rudder bar rotation. Positive yaw advances the right (+X) foot toward the nose (+Z).</summary>
    public static class OA190PedalLogic
    {
        public static float Command(float yaw, float age)
        {
            // Return to neutral if the pilot stops submitting controls or the device sends an invalid value.
            if (!(age >= 0f && age <= 0.20f) || float.IsNaN(yaw) || float.IsInfinity(yaw)) return 0f;
            return Math.Max(-1f, Math.Min(1f, yaw));
        }

        public static float Step(float angle, float command, float dt)
        {
            if (!(dt > 0f)) return angle;
            float target = -18f * command;
            float next = OA190InstrumentLogic.SmoothApproach(angle, target, 0.032f, dt);
            return Math.Abs(target - next) <= 0.01f ? target : next;
        }
    }

    /// <summary>0.1.9 functional cockpit dials: pure scale, wrapping, thermal/oil/O2 estimation and damping math matching the
    /// exact dial calibrations in Source/Art/tex/oa190_interior_textures.py (DIAL table). Every needle angle is returned in
    /// degrees clockwise from 12 o'clock (0 deg = up, +90 deg = 3 o'clock); OA190Instruments writes
    /// <c>localRotation = baseRot * Quaternion.Euler(0, 0, -angleDeg)</c>.</summary>
    public static class OA190InstrumentLogic
    {
        static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        static float Clamp(float x, float lo, float hi) => x < lo ? lo : x > hi ? hi : x;
        static float Clamp01(float x) => !Finite(x) ? 0f : x < 0f ? 0f : x > 1f ? 1f : x;

        /// <summary>Clamped linear gauge scale (deg CW from 12 o'clock). Non-finite value parks at <paramref name="a0Deg"/>.</summary>
        public static float LinearAngle(float value, float minVal, float maxVal, float a0Deg, float sweepDeg)
        {
            if (!Finite(value) || !Finite(minVal) || !Finite(maxVal) || !(maxVal > minVal)) return a0Deg;
            float f = Clamp01((value - minVal) / (maxVal - minVal));
            return a0Deg + sweepDeg * f;
        }

        /// <summary>Continuous wrapping dial scale (e.g. altimeter, clock). Non-finite value or non-positive period parks at a0Deg.</summary>
        public static float WrapAngle(float value, float period, float a0Deg, float sweepDeg)
        {
            if (!Finite(value) || !Finite(period) || !(period > 0f)) return a0Deg;
            float m = value % period;
            if (m < 0f) m += period;
            return a0Deg + sweepDeg * (m / period);
        }

        /// <summary>First-order exponential smoothing toward <paramref name="target"/> with time constant <paramref name="tau"/> (s).</summary>
        public static float SmoothApproach(float current, float target, float tau, float dt)
        {
            if (!Finite(target)) return Finite(current) ? current : 0f;
            if (!Finite(current) || !Finite(tau) || !(tau > 0f) || !Finite(dt) || !(dt > 0f)) return target;
            float alpha = 1f - (float)Math.Exp(-dt / tau);
            return current + (target - current) * alpha;
        }

        /// <summary>ASI (0..800 km/h, -150..+150 deg). Input in m/s (matches HUD aircraft.speed x 3.6).</summary>
        public static float AsiDeg(float speedMs) => LinearAngle(Finite(speedMs) ? speedMs * 3.6f : 0f, 0f, 800f, -150f, 300f);

        /// <summary>Altimeter long white pointer: 1 full revolution = 1,000 m (each numeral 0..9 = 100 m).</summary>
        public static float AltMetersDeg(float altM) => WrapAngle(Finite(altM) && altM > 0f ? altM : 0f, 1000f, 0f, 360f);

        /// <summary>Altimeter short amber pointer: 1 full revolution = 10,000 m (each numeral 0..9 = 1 km, matching 'KM x1').</summary>
        public static float AltKmDeg(float altM) => WrapAngle(Finite(altM) && altM > 0f ? altM : 0f, 10000f, 0f, 360f);

        /// <summary>Tachometer outer white pointer: prop RPM 0..1600 (-135..+135 deg; OA-190 governed limit 1382.3 RPM).</summary>
        public static float RpmDeg(float propRpm) => LinearAngle(Finite(propRpm) ? propRpm : 0f, 0f, 1600f, -135f, 270f);

        /// <summary>Manifold boost (ATA) normalized fraction 0..1 from live engine running state, power fraction and prop RPM.</summary>
        public static float BoostFrac(bool running, float powerFrac, float propRpm)
        {
            if (!running) return 0f;
            float pf = Clamp01(powerFrac);
            float rpmGate = Clamp01((Finite(propRpm) ? propRpm : 0f) / 350f);
            return rpmGate * (0.14f + 0.86f * pf);
        }

        /// <summary>Boost inner amber pointer: 0..1 over the inner ATA arc (-110..+110 deg).</summary>
        public static float BoostAtaDeg(float boostFrac) => LinearAngle(boostFrac, 0f, 1f, -110f, 220f);

        /// <summary>Target engine temperature (deg C on 0..100 scale): ambient when off, green 48..80 at idle-cruise, amber 80..90
        /// at full combat power, cooled slightly by high-speed ram air, rising into red 92..100 when engine bay is damaged.</summary>
        public static float TargetTempC(bool running, float powerFrac, float speedMs, float altM, float engineHpFrac)
        {
            float altKm = Clamp(Finite(altM) ? altM * 0.001f : 0f, 0f, 12f);
            float ambient = Clamp(18f - 4.5f * altKm, 0f, 25f);
            if (!running) return ambient;
            float pf = Clamp01(powerFrac);
            float cool = 6f * Clamp01(((Finite(speedMs) ? speedMs : 0f) - 55f) / 145f);
            float hp = Finite(engineHpFrac) ? Clamp01(engineHpFrac) : 1f;
            float dmgHeat = 22f * (1f - hp);
            return Clamp(48f + 40f * pf - cool + dmgHeat, ambient, 100f);
        }

        /// <summary>Engine temperature outer white pointer: 0..100 deg C (-120..+120 deg).</summary>
        public static float TempDeg(float tempC) => LinearAngle(tempC, 0f, 100f, -120f, 240f);

        /// <summary>Fuel quantity inner amber pointer: 0..1 fuel fraction over the 5-tick FUEL arc (-95..+95 deg).</summary>
        public static float FuelDeg(float fuelLevel01) => LinearAngle(fuelLevel01, 0f, 1f, -95f, 190f);

        /// <summary>Target oil pressure (bar on 0..10 scale): 0 when stopped, ~3.7 bar idle, ~6.9 bar cruise, ~7.6 bar combat,
        /// falling toward red low (&lt; 2 bar) if the engine stops or sustains heavy damage.</summary>
        public static float TargetOilBar(bool running, float rpmRatio, float powerFrac, float engineHpFrac)
        {
            float rr = Clamp01(rpmRatio);
            float pf = Clamp01(powerFrac);
            float hp = Finite(engineHpFrac) ? Clamp01(engineHpFrac) : 1f;
            if (!running && rr < 0.05f) return 0f;
            float baseBar = running ? (2.2f + 4.4f * rr + 1.0f * pf) : (2.6f * rr);
            return Clamp(baseBar * (0.25f + 0.75f * hp), 0f, 10f);
        }

        /// <summary>Oil pressure white pointer: 0..10 bar (-120..+120 deg).</summary>
        public static float OilDeg(float oilBar) => LinearAngle(oilBar, 0f, 10f, -120f, 240f);

        /// <summary>Cockpit clock minute hand (long white): fractional hour 0..1 -&gt; 0..360 deg.</summary>
        public static float ClockMinuteDeg(float timeOfDayHours) => WrapAngle(Finite(timeOfDayHours) ? timeOfDayHours : 0f, 1f, 0f, 360f);

        /// <summary>Cockpit clock hour hand (short amber): 12-hour dial 0..12 -&gt; 0..360 deg.</summary>
        public static float ClockHourDeg(float timeOfDayHours) => WrapAngle(Finite(timeOfDayHours) ? timeOfDayHours : 0f, 12f, 0f, 360f);

        /// <summary>Oxygen bottle pressure burn rate (bar/s): low demand near sea level, rising smoothly above 3 km altitude.</summary>
        public static float O2BurnRateBarPerSec(float altM)
        {
            float altKm = Clamp(Finite(altM) ? altM * 0.001f : 0f, 0f, 12f);
            float hi = Clamp01((altKm - 3f) / 7f);
            return 0.008f + 0.016f * hi;
        }

        /// <summary>Oxygen pressure white pointer: 0..150 bar (-120..+120 deg).</summary>
        public static float O2Deg(float o2Bar) => LinearAngle(o2Bar, 0f, 150f, -120f, 240f);
    }
}
