// Tu-160 runtime companion, 0.6.3: BRM-16 Harrow release rules, pure C# (no Unity or game types, so they are unit-tested offline;
// Art/_work/v063/lanes/harrow/tests). Used by TU160HarrowRelease.cs. Release bookkeeping only: no guidance, seeker, trajectory or
// weapon value is read or changed here.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TU160Runtime
{
    static class TU160HarrowReleaseRules
    {
        internal const float MaxTargetSpeed = 60f;
        internal const string ModeHeld = "held", ModeNone = "none";
        internal const string LoopNative = "native", LoopMod = "mod", LoopNone = "none";

        /// env TU160_HARROW_OWNSIDE: unset or anything else -> own-side units the shooter chose get warheads (0.6.3 default);
        /// "0", "false", "off" or "no" (any case) -> 0.6.1 rule (own side dropped).
        internal static bool OwnSideEnabled(string env)
        {
            if (env == null) return true;
            string v = env.Trim().ToLowerInvariant();
            return !(v == "0" || v == "false" || v == "off" || v == "no");
        }

        /// Why the native filter of SubmunitionDispenser.AssignSubmunitionTargets (decompiled L136) drops a unit the grid query
        /// found, or null when it keeps it. Native drops on any of: own faction, Scenery, Missile, speed > 60 m/s, out of
        /// detectionRange of the aimed unit (the order only picks the label).
        internal static string NativeDrop(bool ownSide, bool scenery, bool missile, float speed, bool outOfRange)
        {
            if (ownSide) return "own side";
            if (scenery) return "scenery";
            if (missile) return "missile";
            if (speed > MaxTargetSpeed) return "faster than 60 m/s";
            if (outOfRange) return "out of range";
            return null;
        }

        /// Warheads a release now would hand out. A planned list (mode split / own-target) gives every station one. The native list
        /// gives every station one while at least one kept unit is in line of sight (the native loop cycles its list and only drops
        /// the units it cannot see). Otherwise none: the native loop is skipped and the carrier is switched off with every station
        /// still on it, which the player sees as a self-destruct at separation.
        internal static int Preview(int stations, string planMode, int nativeVisible)
        {
            if (stations <= 0) return 0;
            if (planMode != null && planMode != TU160HarrowSplit.ModeNative) return stations;
            return nativeVisible > 0 ? stations : 0;
        }

        /// The planned list goes to the mod-owned loop when the native loop would drop part of it: some planned unit is on the
        /// shooter's own side (the native own-faction filter applies to every list, including the injected one).
        internal static bool NeedsModLoop(string planMode, int ownSidePlanned) =>
            planMode != null && planMode != TU160HarrowSplit.ModeNative && ownSidePlanned > 0;

        /// Planned units on the shooter's own side, counted once each.
        internal static int CountOwnSide(IList<long> order, Func<long, bool> ownSide)
        {
            if (order == null || ownSide == null) return 0;
            int n = 0; var seen = new HashSet<long>();
            foreach (var k in order) if (seen.Add(k) && ownSide(k)) n++;
            return n;
        }

        // ---------------------------------------------------------------- hold (fix A)
        internal sealed class Hold
        {
            public bool held, logged;
            public int ticks, lifts;
            public float since = -1f, lastLift = -1f;
            public float HeldSeconds(float now) => since < 0f ? 0f : (held ? now : (lastLift >= 0f ? lastLift : now)) - since;
        }
        internal enum HoldAction { Release, HoldFirst, HoldAgain, Lift }

        /// One native release check that would release now (window open, native gate passing): preview -> action.
        /// Release / Lift let the native check run; HoldFirst (log once) / HoldAgain skip it for this 1-s tick.
        internal static HoldAction Step(Hold h, int preview, float now)
        {
            if (preview > 0)
            {
                if (!h.held) return HoldAction.Release;
                h.held = false; h.lifts++; h.lastLift = now;
                return HoldAction.Lift;
            }
            h.ticks++;
            if (!h.held) { h.held = true; if (h.since < 0f) h.since = now; }
            if (!h.logged) { h.logged = true; return HoldAction.HoldFirst; }
            return HoldAction.HoldAgain;
        }

        // ---------------------------------------------------------------- spawn walk (fix C)
        /// The native spawn loop's walk over its list (SubmunitionDispenser.AssignSubmunitionTargets L144-170), one Step per
        /// ejectInterval: the index wraps to 0 at the end; an entry in line of sight gets station `assigned` (then assigned + 1);
        /// an entry out of sight is removed; the index moves on either way (so after a removal the native loop skips the entry
        /// that slid into the slot until it wraps). `visible` must also return false for a destroyed unit (the native loop would
        /// throw there and never switch the carrier off).
        internal sealed class Walk<T> where T : class
        {
            public readonly List<T> list;
            public readonly int stations;
            public int assigned, index, dropped;
            public Walk(List<T> list, int stations) { this.list = list ?? new List<T>(); this.stations = stations; }
            public bool Done => assigned >= stations || list.Count == 0;
            /// station index handed to `unit`, or -1 when the entry was dropped (unit = null)
            public int Step(Func<T, bool> visible, out T unit)
            {
                if (index >= list.Count) index = 0;
                unit = list[index];
                int station = -1;
                if (unit != null && visible(unit)) { station = assigned; assigned++; }
                else { list.RemoveAt(index); unit = null; dropped++; }
                index++;
                return station;
            }
        }

        // ---------------------------------------------------------------- log text (fix B and the hold line)
        internal static string Tally(IEnumerable<string> reasons)
        {
            if (reasons == null) return "";
            var order = new List<string>(); var n = new Dictionary<string, int>();
            foreach (var r in reasons) { string k = r ?? "?"; if (!n.ContainsKey(k)) { n[k] = 0; order.Add(k); } n[k]++; }
            var sb = new StringBuilder();
            for (int i = 0; i < order.Count; i++) sb.Append(i == 0 ? "" : ", ").Append(n[order[i]]).Append(' ').Append(order[i]);
            return sb.ToString();
        }

        internal static string Js(string s) => s == null ? "null" : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        internal sealed class Result
        {
            public string key;
            public uint id;
            public int released, stations;
            public string mode;                       // split / own-target / native (a release ran), held, none
            public string loop = LoopNone;            // native / mod / none
            public int ownSide;
            public bool held; public float heldSeconds; public int heldTicks, lifts;
            public string noRelease;                  // why no release ran (last gate state), when none ran
            public bool detonated, armed, duringRelease;
            public string end;                        // disabled / destroyed
            public float age;
            public readonly List<KeyValuePair<long, int>> targets = new List<KeyValuePair<long, int>>();
        }

        /// The mode reported for a carrier: the plan mode when a release ran, "held" when the last release check was held,
        /// otherwise "none".
        internal static string ResultMode(bool releaseRan, string planMode, bool heldAtEnd) =>
            releaseRan ? (string.IsNullOrEmpty(planMode) ? TU160HarrowSplit.ModeNative : planMode) : (heldAtEnd ? ModeHeld : ModeNone);

        /// "Tu-160 Harrow release result: carrier #135 (TU160_MIRV) released 16 of 16, mode split, detonated no, ..." plus " | {json}"
        internal static string ResultLine(Result r)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder("Tu-160 Harrow release result: carrier #");
            sb.Append(r.id).Append(" (").Append(r.key ?? "?").Append(") released ").Append(r.released).Append(" of ").Append(r.stations)
              .Append(", mode ").Append(r.mode ?? ModeNone).Append(", detonated ").Append(r.detonated ? "yes" : "no");
            if (r.detonated) sb.Append(r.armed ? " (armed)" : " (not armed)");
            if (r.detonated && r.duringRelease) sb.Append(" DURING THE RELEASE");
            if (r.loop == LoopMod) sb.Append(", own-side release loop (").Append(r.ownSide).Append(" own-side target").Append(r.ownSide == 1 ? "" : "s").Append(')');
            if (r.heldTicks > 0) sb.Append(string.Format(ci, ", held {0:F0} s ({1} check{2}{3})", r.heldSeconds, r.heldTicks, r.heldTicks == 1 ? "" : "s",
                                                         r.lifts > 0 ? ", then released" : ", never released"));
            if (!string.IsNullOrEmpty(r.noRelease)) sb.Append(", no release: ").Append(r.noRelease);
            sb.Append(", ").Append(r.end ?? "?").Append(string.Format(ci, " at age {0:F1} s", r.age));
            sb.Append(" | {\"carrier\":").Append(r.id).Append(",\"key\":").Append(Js(r.key)).Append(",\"released\":").Append(r.released)
              .Append(",\"stations\":").Append(r.stations).Append(",\"mode\":").Append(Js(r.mode ?? ModeNone)).Append(",\"loop\":").Append(Js(r.loop ?? LoopNone))
              .Append(",\"ownSide\":").Append(r.ownSide).Append(",\"held\":").Append(r.held ? "true" : "false")
              .Append(",\"heldS\":").Append(r.heldSeconds.ToString("F1", ci)).Append(",\"heldTicks\":").Append(r.heldTicks).Append(",\"lifts\":").Append(r.lifts)
              .Append(",\"noRelease\":").Append(Js(string.IsNullOrEmpty(r.noRelease) ? null : r.noRelease))
              .Append(",\"detonated\":").Append(r.detonated ? "true" : "false").Append(",\"armed\":").Append(r.armed ? "true" : "false")
              .Append(",\"duringRelease\":").Append(r.duringRelease ? "true" : "false").Append(",\"end\":").Append(Js(r.end))
              .Append(",\"age\":").Append(r.age.ToString("F1", ci)).Append(",\"targets\":{");
            for (int i = 0; i < r.targets.Count; i++) sb.Append(i == 0 ? "" : ",").Append('"').Append(r.targets[i].Key).Append("\":").Append(r.targets[i].Value);
            sb.Append("}}");
            return sb.ToString();
        }
    }
}
