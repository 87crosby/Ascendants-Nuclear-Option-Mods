// SU57CockpitLogic: pure helpers of the cockpit drivers (SU57Cockpit.cs). Pure C# (no Unity or game type): compiled into the plugin
// AND the offline logic test.
using System;

namespace SU57Runtime
{
    public static class SU57CockpitLogic
    {
        // Four face charts in the 0.1.6 instrument atlas, verified in read_faces.py.
        public static bool CaptionCorner(float u, float v) =>
            u > .075f && u < .380f && v > .924f && v < .950f;

        // Each wing display has five keys above and below, and four along either side.
        // 0..3 choose the page, 4 cycles it, 5..9 set brightness. No hits beyond the panel.
        public static int SideKey(float x, float y)
        {
            if (!(Math.Abs(x) <= .085f && Math.Abs(y) <= .064f)) return -1;
            if (Math.Abs(x) < .0697f && Math.Abs(y) < .0492f) return 4;
            if (Math.Abs(y) >= .0492f && Math.Abs(x) < .0697f)
            {
                int col = Math.Min(4,(int)((x+.0697f)/.02788f));
                return y > 0 ? col : 5+col;
            }
            if (Math.Abs(x) >= .0697f && Math.Abs(y) < .0492f)
                return Math.Min(3,(int)((.0492f-y)/.0246f));
            return -1;
        }
        public static float Travel(float input) => float.IsNaN(input) || float.IsInfinity(input) ? 0f :
            Math.Max(-1f, Math.Min(1f, input));
        public static float PedalAngle(float yaw) => -9f * Travel(yaw);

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

        /// <summary>Damage-page state of a part: 0 intact (hp >= 99.5), 1 damaged, 2 critical (hp < 30, the jam threshold band), 3 gone.</summary>
        public static int PartState(bool detached, float hitPoints)
        {
            if (detached || float.IsNaN(hitPoints) || hitPoints <= 0f) return 3;
            if (hitPoints < 30f) return 2;
            if (hitPoints < 99.5f) return 1;
            return 0;
        }

    }
}
