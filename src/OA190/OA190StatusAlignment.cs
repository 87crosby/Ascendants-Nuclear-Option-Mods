using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace OA190Runtime
{
    // The bundled prefab places full-size part images at centered anchors,
    // then adds the background's local center a second time. Correct that legacy
    // layout once on the local HUD clone after the native code has parented it.
    [HarmonyPatch(typeof(StatusDisplay), nameof(StatusDisplay.Initialize), new[] { typeof(Aircraft) })]
    internal static class OA190StatusAlignment
    {
        static readonly AccessTools.FieldRef<StatusDisplay, Image> Background =
            OA190Reflect.Field<StatusDisplay, Image>("aircraftBackground");
        static readonly AccessTools.FieldRef<StatusDisplay, List<PartStatusDisplay>> Parts =
            OA190Reflect.Field<StatusDisplay, List<PartStatusDisplay>>("statusDisplays");

        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        internal static void Postfix(StatusDisplay __instance, Aircraft __0)
        {
            try
            {
                if (!OA190Plugin.IsOwned(__0) || !__instance || Background == null || Parts == null) return;
                var background = Background(__instance);
                var parts = Parts(__instance);
                if (!background || parts == null) return;

                var frame = background.rectTransform;
                var rect = frame.rect;
                var center = new Vector2(.5f, .5f);
                if (rect.center == Vector2.zero) return;
                int count = 0;
                foreach (var part in parts)
                {
                    var image = part?.partImage;
                    if (!image) continue;
                    var layer = image.rectTransform;
                    // Leave corrected bundles, cropped layers and other HUD layouts alone.
                    if (layer.parent != frame || layer.anchorMin != center || layer.anchorMax != center ||
                        layer.pivot != center || layer.sizeDelta != rect.size || layer.anchoredPosition != rect.center) continue;
                    layer.anchoredPosition = Vector2.zero;
                    count++;
                }
                if (count > 0) OA190Log.InfoOnce("status-alignment", $"Aligned {count} damage layers to the status silhouette.");
            }
            catch (Exception e)
            {
                OA190Log.WarnOnce("status-alignment-error", "Could not align the status display: " + e.Message);
            }
        }
    }
}
