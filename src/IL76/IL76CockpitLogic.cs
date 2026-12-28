// IL76CockpitLogic: pure helpers of the cockpit B drivers (IL76Cockpit.cs). Pure C# (no Unity or game type): compiled into the plugin
// AND the offline logic test. Every derivation the pages show is here, named, and tested (Source/Art/cockpit/SCREEN-PAGES.md "Data").
using System;

namespace IL76Runtime
{
    public static class IL76CockpitLogic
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

        public static bool SameGrid(IL76ScreenGrid a, IL76ScreenGrid b)
        {
            if (a.Ch.Length != b.Ch.Length) return false;
            for (int i = 0; i < a.Ch.Length; i++) if (a.Ch[i] != b.Ch[i] || a.Col[i] != b.Col[i]) return false;
            return true;
        }

        // ------------------------------------------------------------------ tick schedule (contract sec. 4)
        /// <summary>20 Hz tick: dials every tick; PFD pages every 2nd tick (10 Hz); ONE other page per tick, round-robin (4 others -> 5 Hz
        /// each, >= 3 Hz). Returns the index of the other page to build this tick (-1 when there is none) and advances the cursor.</summary>
        public static int NextOther(int[] kinds, ref int cursor)
        {
            if (kinds == null || kinds.Length == 0) return -1;
            for (int n = 0; n < kinds.Length; n++)
            {
                int i = ((cursor % kinds.Length) + kinds.Length) % kinds.Length;
                cursor = i + 1;
                if (kinds[i] != IL76ScreenPages.Pfd) return i;
            }
            return -1;
        }

        public static bool PfdTick(int tick) => (tick & 1) == 0;

        /// <summary>ADI card (pitch) rebuilds alternate between the commander (owner 0, even ticks) and the co-pilot (owner 1, odd ticks):
        /// 10 Hz each; the roll pivot still turns every tick.</summary>
        public static bool AdiCardTick(int tick, int owner) => (tick & 1) == (owner & 1);

        // ------------------------------------------------------------------ engines
        /// <summary>R0b DERIVED N2 display ratio from N1 (two-spool PS-90A: N2 leads N1 at low power; the game models one rotor). 0 when stopped.</summary>
        public static float N2FromN1(float n1)
        {
            if (float.IsNaN(n1) || !(n1 > .01f)) return 0f;
            float n = n1 > 1.1f ? 1.1f : n1;
            return .58f + .42f * n;
        }

        /// <summary>R0b DERIVED EGT ratio (1 = take-off limit): idle ~0.55, rises with spool and N1; 0 when stopped.</summary>
        public static float EgtRatio(float spool, float n1)
        {
            if (float.IsNaN(spool) || float.IsNaN(n1) || !(n1 > .01f)) return 0f;
            float s = spool < 0f ? 0f : spool > 1f ? 1f : spool;
            return .55f + .45f * s;
        }

        /// <summary>Splits a measured total fuel flow over the engines by their native turbine power (power-weighted share; engines that
        /// are not valid get 0). Writes out[i] (kg/h); returns the summed share (= total when any engine has power, else 0).</summary>
        public static float SplitFuelFlow(float totalKgH, float[] power, bool[] valid, float[] outKgH)
        {
            float sum = 0f;
            for (int i = 0; i < outKgH.Length; i++) { outKgH[i] = 0f; if (valid[i] && power[i] > 0f && !float.IsNaN(power[i])) sum += power[i]; }
            if (!(sum > 0f) || float.IsNaN(totalKgH) || totalKgH <= 0f) return 0f;
            float s = 0f;
            for (int i = 0; i < outKgH.Length; i++) if (valid[i] && power[i] > 0f && !float.IsNaN(power[i])) { outKgH[i] = totalKgH * power[i] / sum; s += outKgH[i]; }
            return s;
        }

        // ------------------------------------------------------------------ fuel
        /// <summary>Sums tank fuel (kg) per group: tankGroup[i] in 0..groupKg.Length-1 (others count only in the total). Returns the total of
        /// every tank (the SYS page total must equal the sum of the groups when every tank has a group).</summary>
        public static float SumFuelGroups(float[] tankKg, int[] tankGroup, int count, float[] groupKg)
        {
            for (int g = 0; g < groupKg.Length; g++) groupKg[g] = 0f;
            float total = 0f;
            for (int i = 0; i < count; i++)
            {
                float kg = tankKg[i];
                if (float.IsNaN(kg) || kg < 0f) kg = 0f;
                total += kg;
                int g = tankGroup[i];
                if (g >= 0 && g < groupKg.Length) groupKg[g] += kg;
            }
            return total;
        }

        /// <summary>Endurance (minutes) at the current flow; NaN without a flow.</summary>
        public static float EnduranceMinutes(float fuelKg, float flowKgH) => flowKgH > 1f && fuelKg >= 0f ? fuelKg / flowKgH * 60f : float.NaN;

        /// <summary>Time en route (minutes) at the current ground speed; NaN below 20 km/h.</summary>
        public static float EnrouteMinutes(float rangeKm, float groundKmh) => groundKmh > 20f && rangeKm >= 0f ? rangeKm / groundKmh * 60f : float.NaN;

        // ------------------------------------------------------------------ bay doors
        /// <summary>Bay door state from the native BayDoor.openAmount values: -1 none, 0 shut (all &lt;= 0.02), 1 open (all &gt;= 0.98),
        /// 2 moving (anything else). NaN entries are skipped.</summary>
        public static int DoorState(float[] open, int count)
        {
            int n = 0; bool allShut = true, allOpen = true;
            for (int i = 0; i < count; i++)
            {
                float a = open[i];
                if (float.IsNaN(a)) continue;
                n++;
                if (a > .02f) allShut = false;
                if (a < .98f) allOpen = false;
            }
            return n == 0 ? -1 : allShut ? 0 : allOpen ? 1 : 2;
        }

        // ------------------------------------------------------------------ navigation
        /// <summary>True bearing (deg, 0..360, 0 = +z north, 90 = +x east) from (x0, z0) to (x1, z1) in the game's global frame.</summary>
        public static float Bearing(float x0, float z0, float x1, float z1)
        {
            double b = Math.Atan2(x1 - x0, z1 - z0) * 180.0 / Math.PI;
            return IL76InstrumentMath.Wrap((float)b, 360f);
        }

        /// <summary>Horizontal range (km) between two global positions.</summary>
        public static float RangeKm(float x0, float z0, float x1, float z1) => (float)(Math.Sqrt((x1 - x0) * (double)(x1 - x0) + (z1 - z0) * (double)(z1 - z0)) / 1000.0);
    }

    /// <summary>Measured total fuel flow (kg/h) from the native fuel quantity: an exponential average of -dFuel/dt over samples at least
    /// 0.25 s apart (time constant 3 s). A refuel (fuel up by more than 1 kg) or a gap of more than 5 s restarts it; a leak counts as flow
    /// (it is fuel leaving the tanks).</summary>
    public sealed class IL76FuelFlowMeter
    {
        public const float MinDt = .25f, MaxDt = 5f, Tau = 3f;
        float lastT = float.NaN, lastKg = float.NaN;
        public float KgH { get; private set; } = float.NaN;

        public void Reset() { lastT = lastKg = KgH = float.NaN; }

        public float Update(float t, float fuelKg)
        {
            if (float.IsNaN(t) || float.IsNaN(fuelKg) || float.IsInfinity(fuelKg)) return KgH;
            if (float.IsNaN(lastT) || t - lastT > MaxDt || t < lastT || fuelKg > lastKg + 1f) { lastT = t; lastKg = fuelKg; KgH = float.NaN; return KgH; }
            float dt = t - lastT;
            if (dt < MinDt) return KgH;
            float rate = Math.Max(0f, (lastKg - fuelKg) / dt * 3600f);
            float a = (float)(1.0 - Math.Exp(-dt / Tau));
            KgH = float.IsNaN(KgH) ? rate : KgH + (rate - KgH) * a;
            lastT = t; lastKg = fuelKg;
            return KgH;
        }
    }
}
