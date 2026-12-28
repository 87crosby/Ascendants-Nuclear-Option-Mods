using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace ArmoryRuntime
{
    internal static class SkewerStageVisual
    {
        const string ArtRoot = "TU160W_Art_M11_Skewer";
        static readonly string[] BoosterParts = { "M11_Skewer_Body", "M11_Skewer_Fin0",
            "M11_Skewer_Fin1", "M11_Skewer_Fin2", "M11_Skewer_Fin3" };
        static readonly ConditionalWeakTable<object, Missile> owners = new ConditionalWeakTable<object, Missile>();
        static FieldInfo motors;

        internal static void Install(Harmony harmony)
        {
            try
            {
                var type = AccessTools.Inner(typeof(Missile), "Motor");
                var activate = AccessTools.Method(type, "Activate", new[] { typeof(Missile) });
                var burnout = AccessTools.Method(type, "Burnout", new[] { typeof(bool) });
                motors = AccessTools.Field(typeof(Missile), "motors");
                if (type == null || activate == null || burnout == null || motors?.FieldType.GetElementType() != type)
                    throw new MissingMemberException("Missile first-stage callbacks");
                harmony.Patch(burnout, postfix: new HarmonyMethod(typeof(SkewerStageVisual), nameof(AfterBurnout)));
                harmony.Patch(activate, postfix: new HarmonyMethod(typeof(SkewerStageVisual), nameof(AfterIgnition)));
            }
            catch (Exception e) { ArmoryPlugin.Log.LogWarning("Skewer booster visual unavailable: " + e.Message); }
        }

        static void AfterIgnition(object __instance, Missile missile)
        {
            if (!missile || !missile.definition || missile.definition.jsonKey != "TU160_HGV") return;
            var stages = (Array)motors.GetValue(missile);
            if (stages == null || stages.Length == 0 || !ReferenceEquals(stages.GetValue(0), __instance)) return;
            owners.Remove(__instance);
            owners.Add(__instance, missile);
        }

        static void AfterBurnout(object __instance, bool forceStopEffects)
        {
            if (!owners.TryGetValue(__instance, out Missile missile)) return;
            owners.Remove(__instance);
            if (!forceStopEffects && missile && !missile.disabled)
            {
                try { Separate(missile); }
                catch (Exception e) { ArmoryPlugin.Log.LogWarning("Skewer booster visual failed: " + e.Message); }
            }
        }

        static void Separate(Missile missile)
        {
            var art = missile.transform.Find(ArtRoot);
            if (!art || !missile.rb) return;
            var renderers = new MeshRenderer[BoosterParts.Length];
            var meshes = new MeshFilter[BoosterParts.Length];
            for (int i = 0; i < BoosterParts.Length; i++)
            {
                var part = art.Find(BoosterParts[i]);
                if (!part || !part.TryGetComponent(out renderers[i]) || !part.TryGetComponent(out meshes[i])
                    || !meshes[i].sharedMesh || !renderers[i].enabled) return;
            }

            // Copy only the rendered parts. The original fin pivots stay available to the native animation.
            var spent = new GameObject("Skewer spent booster");
            UnityEngine.Object.Destroy(spent, 10f);
            spent.transform.SetParent(art, false);
            for (int i = 0; i < renderers.Length; i++)
            {
                var source = renderers[i];
                var part = new GameObject(source.name) { layer = source.gameObject.layer };
                part.transform.SetParent(spent.transform, false);
                part.transform.localPosition = source.transform.localPosition;
                part.transform.localRotation = source.transform.localRotation;
                part.transform.localScale = source.transform.localScale;
                part.AddComponent<MeshFilter>().sharedMesh = meshes[i].sharedMesh;
                var copy = part.AddComponent<MeshRenderer>();
                copy.sharedMaterials = source.sharedMaterials;
                copy.shadowCastingMode = source.shadowCastingMode;
                copy.receiveShadows = source.receiveShadows;
            }
            spent.transform.SetParent(null, true);
            var debris = spent.AddComponent<Rigidbody>();
            debris.detectCollisions = false;
            debris.interpolation = missile.rb.interpolation;
            debris.centerOfMass = spent.transform.InverseTransformPoint(renderers[0].bounds.center);
            debris.velocity = missile.rb.velocity - art.forward * 3f;
            debris.drag = 0.15f;
            debris.angularVelocity = art.right * 0.45f;
            foreach (var source in renderers) source.enabled = false;
        }
    }
}
