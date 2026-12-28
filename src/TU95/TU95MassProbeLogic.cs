// TU95MassProbeLogic: pure helpers of the QA mass probe and mass levers (TU95MassProbe.cs; R1a, skill heavy-aircraft.md "Do these at
// the first build", DECISIONS L15 m7). No UnityEngine / game types: compiled into TU95.Runtime AND the offline logic test.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace TU95Runtime
{
    public static class TU95MassProbeLogic
    {
        /// <summary>Largest |delta| one mass lever may apply (kg). A typo such as 50000 instead of 500 is refused, not flown.</summary>
        public const float MaxLeverKg = 20000f;

        /// <summary>Parses "Key:+kg;Key:-kg" (also ',' separators, spaces ignored). Unknown syntax, non-finite or |value| above
        /// <paramref name="maxAbs"/> goes to <paramref name="errors"/> and is skipped. A key may repeat (deltas add up in order).</summary>
        public static List<KeyValuePair<string, float>> ParseLevers(string text, float maxAbs, List<string> errors)
        {
            var list = new List<KeyValuePair<string, float>>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (var raw in text.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var item = raw.Trim();
                if (item.Length == 0) continue;
                int c = item.IndexOf(':');
                if (c <= 0 || c == item.Length - 1) { errors?.Add("lever '" + item + "': expected Key:value"); continue; }
                var key = item.Substring(0, c).Trim();
                var num = item.Substring(c + 1).Trim();
                if (!float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || float.IsNaN(v) || float.IsInfinity(v))
                { errors?.Add("lever '" + item + "': value not a finite number"); continue; }
                if (Math.Abs(v) > maxAbs) { errors?.Add("lever '" + item + "': |value| > " + maxAbs.ToString(CultureInfo.InvariantCulture)); continue; }
                if (key.Length == 0) { errors?.Add("lever '" + item + "': empty key"); continue; }
                list.Add(new KeyValuePair<string, float>(key, v));
            }
            return list;
        }

        /// <summary>Tank ratio levers "Key:0.6" use the same parser with a 0..1 range.</summary>
        public static List<KeyValuePair<string, float>> ParseRatios(string text, List<string> errors)
        {
            var raw = ParseLevers(text, 1f, errors);
            var list = new List<KeyValuePair<string, float>>();
            foreach (var kv in raw)
            {
                if (kv.Value < 0f) { errors?.Add("tank ratio '" + kv.Key + "': negative"); continue; }
                list.Add(kv);
            }
            return list;
        }

        /// <summary>Mass-weighted centre of several bodies. xyz holds 3 floats per body. Returns the total mass (0 when empty or
        /// non-positive; the centre is then NaN).</summary>
        public static float Combine(float[] mass, float[] xyz, int count, out float cx, out float cy, out float cz)
        {
            double m = 0, x = 0, y = 0, z = 0;
            for (int i = 0; i < count; i++)
            {
                double mi = mass[i];
                if (!(mi > 0) || double.IsInfinity(mi)) continue;
                m += mi; x += mi * xyz[3 * i]; y += mi * xyz[3 * i + 1]; z += mi * xyz[3 * i + 2];
            }
            if (!(m > 0)) { cx = cy = cz = float.NaN; return 0f; }
            cx = (float)(x / m); cy = (float)(y / m); cz = (float)(z / m);
            return (float)m;
        }

        /// <summary>Solver iteration lever: 0 = native; otherwise clamped to 4..255 (PhysX range used by the skill's solver ladder 32/40/64).</summary>
        public static int ResolveSolver(int configured) => configured <= 0 ? 0 : Math.Max(4, Math.Min(255, configured));

        /// <summary>Nose share of the gear load (0..1) from the two load sums; NaN when both are non-positive.</summary>
        public static float NoseShare(float noseLoad, float mainLoad)
        {
            float t = Math.Max(0f, noseLoad) + Math.Max(0f, mainLoad);
            return t > 0f ? Math.Max(0f, noseLoad) / t : float.NaN;
        }

        public static string F(float v) => float.IsNaN(v) ? "null" : v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
