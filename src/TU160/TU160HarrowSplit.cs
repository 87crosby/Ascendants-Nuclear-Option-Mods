// Tu-160 runtime companion, 0.6.1: BRM-16 Harrow target split, pure C# (no Unity or game types, so it is unit-tested offline;
// Art/_work/v061/lane/tests). Used by TU160HarrowTargets.cs at the native SubmunitionDispenser.AssignSubmunitionTargets point.
// Target assignment only: which unit each warhead is handed. No guidance, seeker or trajectory value is read or changed.
using System;
using System.Collections.Generic;

namespace TU160Runtime
{
    static class TU160HarrowSplit
    {
        internal const string ModeSplit = "split", ModeOwn = "own-target", ModeNative = "native";

        /// Warheads per target for n valid targets in assignment order: floor(total / n) each and one more for the first
        /// (total mod n); with more targets than warheads the first `total` get one each and the rest none.
        /// 16: n 1 -> 16; 2 -> 8 8; 3 -> 6 5 5; 4 -> 4 x 4; 5 -> 4 3 3 3 3; 8 -> 2 x 8; 12 -> 2 2 2 2 then 1 x 8; 16 -> 1 x 16.
        internal static int[] Counts(int total, int n)
        {
            if (n <= 0) return new int[0];
            var c = new int[n];
            if (total <= 0) return c;
            if (n >= total) { for (int i = 0; i < total; i++) c[i] = 1; return c; }
            int q = total / n, r = total % n;
            for (int i = 0; i < n; i++) c[i] = q + (i < r ? 1 : 0);
            return c;
        }

        internal sealed class Plan
        {
            public string mode = ModeNative;
            public int selected;                                          // distinct units in the snapshot
            public int duplicates;                                        // repeated snapshot entries (the AI list repeats a unit per attack)
            public bool ownSelected;                                      // the carrier's own target is one of the selected units
            public readonly List<long> order = new List<long>();          // valid targets in assignment order
            public int[] counts = new int[0];                             // warheads per order entry (0 = more than `total` valid)
            public readonly List<KeyValuePair<long, string>> dropped = new List<KeyValuePair<long, string>>();   // selected but not valid at release
            public readonly List<long> sequence = new List<long>();       // `total` entries, one per warhead, group after group
            public int Valid => order.Count;
        }

        /// snapshot: the selected units' keys in the game's list order (may repeat a unit; may or may not hold the carrier's own
        /// target); own: the carrier's own target key or -1; invalid(key): null when the unit is a valid target now, else the
        /// reason; total: warheads to hand out.
        /// Order: the carrier's own target first when it is selected (the only target certainly inside the warheads' reach, so it
        /// gets the extra warheads first), then the other selected units in list order. Dropped units' warheads are re-split
        /// over the remaining valid ones because the split is computed on the valid set.
        /// Fallbacks: no valid selected unit -> all on the carrier's own target when that one is valid (mode own-target),
        /// otherwise mode native (the caller leaves the native dispenser untouched).
        internal static Plan Build(IList<long> snapshot, long own, Func<long, string> invalid, int total)
        {
            var p = new Plan();
            var distinct = new List<long>();
            if (snapshot != null)
                foreach (var k in snapshot) { if (distinct.Contains(k)) p.duplicates++; else distinct.Add(k); }
            p.selected = distinct.Count;
            if (own >= 0 && distinct.Remove(own)) { distinct.Insert(0, own); p.ownSelected = true; }
            string ownWhy = null; bool ownChecked = false;
            foreach (var k in distinct)
            {
                string why = invalid(k);
                if (k == own) { ownWhy = why; ownChecked = true; }
                if (why == null) p.order.Add(k); else p.dropped.Add(new KeyValuePair<long, string>(k, why));
            }
            if (total <= 0) { p.order.Clear(); p.mode = ModeNative; return p; }
            if (p.order.Count == 0)
            {
                if (own >= 0 && !ownChecked) ownWhy = invalid(own);
                if (own >= 0 && ownWhy == null) { p.order.Add(own); p.mode = ModeOwn; }
                else { p.mode = ModeNative; return p; }
            }
            else p.mode = ModeSplit;
            p.counts = Counts(total, p.order.Count);
            for (int i = 0; i < p.order.Count; i++)
                for (int j = 0; j < p.counts[i]; j++) p.sequence.Add(p.order[i]);
            return p;
        }

        /// "6/5/5" style summary of the counts given (entries with 0 are summarised as "+N none").
        internal static string CountsText(int[] counts)
        {
            if (counts == null || counts.Length == 0) return "-";
            var parts = new List<string>(); int zero = 0;
            foreach (var c in counts) { if (c > 0) parts.Add(c.ToString()); else zero++; }
            string s = string.Join("/", parts.ToArray());
            return zero > 0 ? s + " (+" + zero + " selected beyond " + Sum(counts) + ": none)" : s;
        }

        static int Sum(int[] a) { int s = 0; foreach (var x in a) s += x; return s; }
    }
}
