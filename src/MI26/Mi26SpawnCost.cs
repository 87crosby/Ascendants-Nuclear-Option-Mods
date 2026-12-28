using System.Diagnostics;
using System.Globalization;
using UnityEngine;

namespace Mi26
{
    // RULINGS-F5 F5-8 (FX-16): one Stopwatch per spawn hook. LOGFORMAT:
    //   MI26_SPAWNCOST {"t":s,"who":"player|ai","unitId":"..","hook":"<name>","ms":f,"budgetMs":50|null}
    // Hooks (all on the spawned instance, frame of the spawn unless noted): complexPhysics (Aircraft.SetComplexPhysics postfix:
    // HullContacts.Bind + Mi26ComPin), paint (DamageVisualSync.Start -> ApplyLivery, the contract paint/finish path,
    // art.paint.runtime <= 50 ms per finish set; also logged on a livery switch as hook "liverySwitch"), damageSystems
    // (Mi26DamageSystems.Start), cockpitScreens (FlightDisplays.Start rebuild), cockpitGauges (AnalogInstruments.Start
    // rebuild), cockpitAtlas (AnalogInstruments.CreateAtlas, first cockpit-view frame), selfTestAtSpawn (one frame later).
    // budgetMs is set only on the paint hooks (the only hooks with a contract budget); the case-17 MAJOR compares the
    // whole spawn frame with the stock AttackHelo1 twin (RULINGS-F5 F5-8), these lines say where the Mi-26's own time goes.
    internal static class SpawnCost
    {
        internal const float PaintBudgetMs = 50f;   // airframe.json art.paint.runtime ("<= 50 ms per finish set")

        internal static void Log(string hook, Stopwatch sw, Unit unit, bool paintBudget = false)
        {
            if (sw == null) return;
            sw.Stop();
            Log(hook, sw.Elapsed.TotalMilliseconds, unit, paintBudget);
        }

        internal static void Log(string hook, double ms, Unit unit, bool paintBudget = false)
        {
            try
            {
                if (!unit) return;
                Plugin.Log("MI26_SPAWNCOST {\"t\":" + Time.time.ToString("0.###", CultureInfo.InvariantCulture) + "," + Plugin.WhoFields(unit) +
                    ",\"hook\":\"" + hook + "\",\"ms\":" + ms.ToString("0.###", CultureInfo.InvariantCulture) +
                    ",\"budgetMs\":" + (paintBudget ? PaintBudgetMs.ToString("0", CultureInfo.InvariantCulture) : "null") + "}");
            }
            catch { }
        }
    }
}
