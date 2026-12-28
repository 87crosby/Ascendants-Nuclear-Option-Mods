// CI-109 joint-load probe, pure bookkeeping (DECISIONS L31, r4-review M-2). No UnityEngine / game types in this file: it is
// compiled into CI109.Runtime AND into the offline unit test (tools/jointload-test, `dotnet run`), so the test exercises the exact
// code the plugin runs. The Unity side (joint discovery, native reads, hotkey, CSV file) is CI109JointLoadProbe.cs.
//
// Rating: AeroPart.CreateJoints (AeroPart.cs:355-375) creates one FixedJoint per PartJoint with breakForce / breakTorque =
// PartJoint.breakForce / breakTorque x 10, so a joint's ratio is |Joint.currentForce| / (PartJoint.breakForce x 10) and the torque
// equivalent. The authored rating is used, not the live FixedJoint value: Part_OnTensorBreak (AeroPart.cs:236-263) zeroes the live
// value when the joint's tensor breaks, and that event is reported as state "zeroed" instead. Read-only: nothing here or in the probe
// writes a joint, a rigidbody or any native value.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CI109Runtime
{
    /// <summary>Peak load of one native part joint over one window (window-relative times in seconds).</summary>
    public sealed class CI109JointPeak
    {
        public string Part, Partner, Tensor;
        /// <summary>Index in AeroPart.joints; 0 = the primary (native Awake rates attachmentStrength on joints[0]), others secondary.</summary>
        public int Index;
        /// <summary>Native FixedJoint break values (PartJoint x 10).</summary>
        public float RatingForce, RatingTorque;

        public float PeakForce, PeakTorque;
        public float PeakForceRatio = float.NaN, PeakTorqueRatio = float.NaN;
        public float TimePeakForce = -1f, TimePeakTorque = -1f;
        public float LoadAtPeakForce = float.NaN, LoadAtPeakTorque = float.NaN;
        public int Samples;
        /// <summary>Window time the live break values were found zeroed (tensor broke, AeroPart.cs:242-243), or -1.</summary>
        public float ZeroedAt = -1f;
        /// <summary>Window time the joint was found gone (PhysX break or AeroPart.BreakAllJoints), or -1.</summary>
        public float GoneAt = -1f;

        public bool IsPrimary => Index == 0;
        public string Link => Index == 0 ? "primary" : "secondary";

        public CI109JointPeak(string part, string partner, string tensor, int index, float authoredBreakForce, float authoredBreakTorque)
        {
            Part = part ?? ""; Partner = partner ?? ""; Tensor = tensor ?? ""; Index = index;
            RatingForce = authoredBreakForce * CI109JointLoadLogic.NativeBreakScale;
            RatingTorque = authoredBreakTorque * CI109JointLoadLogic.NativeBreakScale;
        }

        /// <summary>One sample: the joint's currentForce / currentTorque vectors at window time <paramref name="t"/> and the aircraft
        /// load factor <paramref name="n"/>. Ties keep the earlier time.</summary>
        public void Observe(float fx, float fy, float fz, float tx, float ty, float tz, float t, float n)
        {
            float f = CI109JointLoadLogic.Magnitude(fx, fy, fz);
            float q = CI109JointLoadLogic.Magnitude(tx, ty, tz);
            if (float.IsNaN(f) || float.IsNaN(q)) return;
            Samples++;
            if (Samples == 1 || f > PeakForce)
            {
                PeakForce = f; TimePeakForce = t; LoadAtPeakForce = n;
                PeakForceRatio = CI109JointLoadLogic.Ratio(f, RatingForce);
            }
            if (Samples == 1 || q > PeakTorque)
            {
                PeakTorque = q; TimePeakTorque = t; LoadAtPeakTorque = n;
                PeakTorqueRatio = CI109JointLoadLogic.Ratio(q, RatingTorque);
            }
        }

        public void MarkZeroed(float t) { if (ZeroedAt < 0f) ZeroedAt = t; }
        public void MarkGone(float t) { if (GoneAt < 0f) GoneAt = t; }

        /// <summary>The larger of the two ratios (NaN when neither is rated).</summary>
        public float PeakRatio => CI109JointLoadLogic.Max(PeakForceRatio, PeakTorqueRatio);

        /// <summary>Time of <see cref="PeakRatio"/> (force wins a tie), or -1.</summary>
        public float TimePeak
        {
            get
            {
                if (float.IsNaN(PeakForceRatio) && float.IsNaN(PeakTorqueRatio)) return -1f;
                if (float.IsNaN(PeakTorqueRatio)) return TimePeakForce;
                if (float.IsNaN(PeakForceRatio)) return TimePeakTorque;
                return PeakTorqueRatio > PeakForceRatio ? TimePeakTorque : TimePeakForce;
            }
        }

        public float LoadAtPeak
        {
            get
            {
                if (float.IsNaN(PeakForceRatio) && float.IsNaN(PeakTorqueRatio)) return float.NaN;
                if (float.IsNaN(PeakTorqueRatio)) return LoadAtPeakForce;
                if (float.IsNaN(PeakForceRatio)) return LoadAtPeakTorque;
                return PeakTorqueRatio > PeakForceRatio ? LoadAtPeakTorque : LoadAtPeakForce;
            }
        }

        /// <summary>ok | zeroed | gone | gone-zeroed | unrated | no-samples.</summary>
        public string State
        {
            get
            {
                if (GoneAt >= 0f) return ZeroedAt >= 0f ? "gone-zeroed" : "gone";
                if (ZeroedAt >= 0f) return "zeroed";
                if (Samples == 0) return "no-samples";
                if (float.IsNaN(PeakForceRatio) && float.IsNaN(PeakTorqueRatio)) return "unrated";
                return "ok";
            }
        }

        /// <summary>New window: clear peaks and samples; identity and ratings stay. A gone joint stays gone (time 0 = gone since the
        /// window start, with its zeroed flag); a live zeroed joint is found again at its first sample of the new window.</summary>
        public void ResetWindow()
        {
            bool wasGone = GoneAt >= 0f, wasZeroed = ZeroedAt >= 0f;
            PeakForce = PeakTorque = 0f;
            PeakForceRatio = PeakTorqueRatio = float.NaN;
            TimePeakForce = TimePeakTorque = -1f;
            LoadAtPeakForce = LoadAtPeakTorque = float.NaN;
            Samples = 0;
            GoneAt = wasGone ? 0f : -1f;
            ZeroedAt = wasGone && wasZeroed ? 0f : -1f;
        }
    }

    /// <summary>Window summary for the log line.</summary>
    public struct CI109JointLoadSummary
    {
        public int Joints, Sampled, OverFlag, Zeroed, Gone;
        public float MaxRatio;
        public int MaxIndex;   // index into the list, -1 when nothing is rated
    }

    public static class CI109JointLoadLogic
    {
        /// <summary>AeroPart.CreateJoints multiplies the authored PartJoint break values by 10 (AeroPart.cs:367-368).</summary>
        public const float NativeBreakScale = 10f;
        public const float StandardGravity = 9.81f;
        /// <summary>DAMAGE-1.4 section 7: every primary and secondary &lt;= 0.35 of break in a limit-g pull.</summary>
        public const float DefaultFlagRatio = 0.35f;

        public static float Magnitude(float x, float y, float z) => (float)Math.Sqrt((double)x * x + (double)y * y + (double)z * z);

        /// <summary>value / rating; 0 for an unbreakable joint (rating +inf); NaN when the rating is 0, negative or NaN.</summary>
        public static float Ratio(float value, float rating)
        {
            if (float.IsNaN(rating) || float.IsNaN(value) || rating <= 0f) return float.NaN;
            if (float.IsPositiveInfinity(rating)) return 0f;
            return value / rating;
        }

        /// <summary>Max ignoring NaN (NaN only when both are NaN).</summary>
        public static float Max(float a, float b)
        {
            if (float.IsNaN(a)) return b;
            if (float.IsNaN(b)) return a;
            return a >= b ? a : b;
        }

        /// <summary>Load factor n = |dv/dt - g| / 9.81 from one step's velocity change (gravity vector g, m/s2). Level flight = 1.</summary>
        public static float LoadFactor(float dvx, float dvy, float dvz, float dt, float gx, float gy, float gz)
        {
            if (!(dt > 0f)) return float.NaN;
            return Magnitude(dvx / dt - gx, dvy / dt - gy, dvz / dt - gz) / StandardGravity;
        }

        /// <summary>The timed window has run out (windowSeconds &lt;= 0 = hotkey only).</summary>
        public static bool WindowDue(float now, float windowStart, float windowSeconds) => windowSeconds > 0f && now - windowStart >= windowSeconds;

        public static CI109JointLoadSummary Summarize(IList<CI109JointPeak> rows, float flagRatio)
        {
            var s = new CI109JointLoadSummary { MaxRatio = float.NaN, MaxIndex = -1 };
            if (rows == null) return s;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r == null) continue;
                s.Joints++;
                if (r.Samples > 0) s.Sampled++;
                if (r.ZeroedAt >= 0f) s.Zeroed++;
                if (r.GoneAt >= 0f) s.Gone++;
                float p = r.PeakRatio;
                if (float.IsNaN(p)) continue;
                if (p > flagRatio) s.OverFlag++;
                if (s.MaxIndex < 0 || p > s.MaxRatio) { s.MaxRatio = p; s.MaxIndex = i; }
            }
            return s;
        }

        public const string CsvHeader = "window,part,partner,link,index,tensor,peak_force_ratio,peak_torque_ratio,peak_ratio,t_peak_s,n_at_peak," +
                                        "over_flag,peak_force,rating_force,t_peak_force_s,peak_torque,rating_torque,t_peak_torque_s,samples,state,t_zeroed_s,t_gone_s";

        /// <summary>One CSV row (invariant culture; NaN, unset times and the peaks of an unsampled row = empty cell).</summary>
        public static string CsvRow(CI109JointPeak p, int window, float flagRatio)
        {
            var sb = new StringBuilder(192);
            float pr = p.PeakRatio;
            sb.Append(window.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(Csv(p.Part)).Append(',').Append(Csv(p.Partner)).Append(',').Append(p.Link).Append(',')
              .Append(p.Index.ToString(CultureInfo.InvariantCulture)).Append(',').Append(Csv(p.Tensor)).Append(',')
              .Append(Num(p.PeakForceRatio)).Append(',').Append(Num(p.PeakTorqueRatio)).Append(',').Append(Num(pr)).Append(',')
              .Append(Time(p.TimePeak)).Append(',').Append(Num(p.LoadAtPeak, "0.00")).Append(',')
              .Append(float.IsNaN(pr) ? "" : (pr > flagRatio ? "1" : "0")).Append(',')
              .Append(p.Samples > 0 ? Num(p.PeakForce, "0.###") : "").Append(',').Append(Num(p.RatingForce, "0.###")).Append(',').Append(Time(p.TimePeakForce)).Append(',')
              .Append(p.Samples > 0 ? Num(p.PeakTorque, "0.###") : "").Append(',').Append(Num(p.RatingTorque, "0.###")).Append(',').Append(Time(p.TimePeakTorque)).Append(',')
              .Append(p.Samples.ToString(CultureInfo.InvariantCulture)).Append(',').Append(p.State).Append(',')
              .Append(Time(p.ZeroedAt)).Append(',').Append(Time(p.GoneAt));
            return sb.ToString();
        }

        /// <summary>Whole file: header, then rows in list order, LF line ends.</summary>
        public static string Csv(IList<CI109JointPeak> rows, int window, float flagRatio)
        {
            var sb = new StringBuilder(CsvHeader.Length + 200 * (rows != null ? rows.Count : 0));
            sb.Append(CsvHeader).Append('\n');
            if (rows != null) for (int i = 0; i < rows.Count; i++) if (rows[i] != null) sb.Append(CsvRow(rows[i], window, flagRatio)).Append('\n');
            return sb.ToString();
        }

        public static string Num(float v, string format = "0.0000")
        {
            if (float.IsNaN(v)) return "";
            if (float.IsPositiveInfinity(v)) return "inf";
            if (float.IsNegativeInfinity(v)) return "-inf";
            return v.ToString(format, CultureInfo.InvariantCulture);
        }

        static string Time(float t) => t < 0f ? "" : t.ToString("0.000", CultureInfo.InvariantCulture);

        /// <summary>RFC 4180 cell: quoted when it holds a comma, quote or line break.</summary>
        public static string Csv(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }
}
