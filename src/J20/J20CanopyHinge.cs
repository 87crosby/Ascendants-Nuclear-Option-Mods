// Game 0.35 opens the canopy of every aircraft that starts on the ground and closes it after a moment. The bundle's hinge entry
// turns the empty node J20_Visual_Canopy, while frame and glass hang on J20_Canopy_Hinge. Point the entry at the real hinge once,
// on the prefab, right after Blueprinter has built it.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace J20Runtime
{
    [HarmonyPatch]
    static class J20Patch_CanopyHinge
    {
        const string Moving = "J20_Canopy_Hinge";

        static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("Blueprinter.PatchRunner"), "ApplyAllOps");

        static void Postfix(Encyclopedia __0)
        {
            try
            {
                var def = __0.aircraft.FirstOrDefault(d => d != null && d.jsonKey == J20Config.DefinitionKey && d.unitPrefab != null);
                if (def == null) return;
                int turned = 0;
                foreach (var canopy in def.unitPrefab.GetComponentsInChildren<Canopy>(true))
                {
                    var hinge = canopy.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == Moving);
                    var entries = J20Reflect.FieldInfo(typeof(Canopy), "canopyHinges")?.GetValue(canopy) as Array;
                    if (hinge == null || entries == null) continue;
                    foreach (var entry in entries)
                    {
                        var target = J20Reflect.FieldInfo(entry.GetType(), "transform");
                        if (target == null || !(target.GetValue(entry) is Transform old) || old.childCount > 0) continue;
                        target.SetValue(entry, hinge);
                        turned++;
                    }
                }
                if (turned == 1) J20Log.Info("canopy hinge set to " + Moving + ".");
                else J20Log.Warn($"canopy hinge: {turned} entries changed, expected 1. The canopy may stay shut on the ground.");
            }
            catch (Exception e) { J20Log.WarnOnce("canopy-hinge", "canopy hinge not set; the canopy stays shut on the ground: " + e); }
        }
    }
}
