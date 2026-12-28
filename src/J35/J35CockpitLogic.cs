// J35CockpitLogic: pure helpers of the cockpit drivers (J35Cockpit.cs). Pure C# (no Unity or game type): compiled into the plugin
// AND the offline logic test.
using System;

namespace J35Runtime
{
    public static class J35CockpitLogic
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

        /// <summary>Damage-page state of a part: 0 intact (hp >= 99.5), 1 damaged, 2 critical (hp < 30, the jam threshold band), 3 gone.</summary>
        public static int PartState(bool detached, float hitPoints)
        {
            if (detached || float.IsNaN(hitPoints) || hitPoints <= 0f) return 3;
            if (hitPoints < 30f) return 2;
            if (hitPoints < 99.5f) return 1;
            return 0;
        }

        public static bool SameGrid(J35ScreenGrid a, J35ScreenGrid b)
        {
            for (int i = 0; i < a.Ch.Length; i++) if (a.Ch[i] != b.Ch[i] || a.Col[i] != b.Col[i]) return false;
            return true;
        }
    }
}
