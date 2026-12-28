// J20CockpitLogic: pure helpers of the cockpit drivers (J20Cockpit.cs). Pure C# (no Unity or game type): compiled into the plugin
// AND the offline logic test.
using System;

namespace J20Runtime
{
    public static class J20CockpitLogic
    {
        /// <summary>The native tac-screen keyword set (skill cockpit-displays.md "Lit materials"; PB-264 0.2.4 IL1-IL3): a bundled or copied
        /// material renders lit and emissive only with exactly a keyword set the game's own materials use.</summary>
        public static string[] NativeTacKeywords() => new[] { "_EMISSION", "_SPECULARHIGHLIGHTS_OFF" };

        /// <summary>True when the keyword list is exactly {_EMISSION, _SPECULARHIGHLIGHTS_OFF} (any order, no extra, no duplicate).</summary>
        public static bool IsNativeTacKeywordSet(string[] keywords)
        {
            if (keywords == null || keywords.Length != 2) return false;
            bool e = false, s = false;
            foreach (var k in keywords)
            {
                if (k == "_EMISSION" && !e) e = true;
                else if (k == "_SPECULARHIGHLIGHTS_OFF" && !s) s = true;
                else return false;
            }
            return e && s;
        }

        /// <summary>Corner of the cockpit atlas that holds only printed legends (Source/legends.py).</summary>
        public const float LegendMinU = .79f, LegendMaxV = .36f;

        /// <summary>Separate the legend quads from the rest of the console by their atlas position. False when nothing matches.</summary>
        public static bool SplitLegends(int[] triangles, float[] u, float[] v, out int[] rest, out int[] legends)
        {
            rest = legends = null;
            if (triangles == null || u == null || v == null || u.Length != v.Length || triangles.Length % 3 != 0) return false;
            var a = new System.Collections.Generic.List<int>(triangles.Length);
            var b = new System.Collections.Generic.List<int>();
            for (int i = 0; i < triangles.Length; i += 3)
            {
                bool printed = true;
                for (int k = 0; k < 3; k++)
                {
                    int n = triangles[i + k];
                    if (n < 0 || n >= u.Length) return false;
                    printed &= u[n] > LegendMinU && v[n] < LegendMaxV;
                }
                var to = printed ? b : a;
                for (int k = 0; k < 3; k++) to.Add(triangles[i + k]);
            }
            if (a.Count == 0 || b.Count == 0) return false;
            rest = a.ToArray();
            legends = b.ToArray();
            return true;
        }

        /// <summary>0 in daylight, 1 at night, with a ramp at dawn (05:30 to 07:00) and dusk (16:30 to 18:12).</summary>
        public static float Darkness(float hour)
        {
            if (float.IsNaN(hour) || float.IsInfinity(hour)) return 0f;
            hour %= 24f;
            if (hour < 0f) hour += 24f;
            float dawn = (7f - hour) / 1.5f, dusk = (hour - 16.5f) / 1.7f;
            float d = dawn > dusk ? dawn : dusk;
            return d < 0f ? 0f : d > 1f ? 1f : d;
        }

        /// <summary>Damage-page state of a part: 0 intact (hp >= 99.5), 1 damaged, 2 critical (hp < 30, the jam threshold band), 3 gone.</summary>
        public static int PartState(bool detached, float hitPoints)
        {
            if (detached || float.IsNaN(hitPoints) || hitPoints <= 0f) return 3;
            if (hitPoints < 30f) return 2;
            if (hitPoints < 99.5f) return 1;
            return 0;
        }

        public static bool SameGrid(J20ScreenGrid a, J20ScreenGrid b)
        {
            for (int i = 0; i < a.Ch.Length; i++) if (a.Ch[i] != b.Ch[i] || a.Col[i] != b.Col[i]) return false;
            return true;
        }
    }
}
