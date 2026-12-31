using System;
using UnityEngine;
using UnityEngine.UI;
using HarmonyLib;

namespace J15.Runtime
{
    internal static class Deck
    {
        // Add while inactive so native Awake sees the four serialized pivots.
        internal static void Bind(Aircraft a)
        {
            Transform pivot = a.transform.Find("J15_TailBoom/J15_HookHinge");
            if (!pivot)
                foreach (var part in a.partLookup)
                    if (part && part.name=="J15_TailBoom") pivot=part.transform.Find("J15_HookHinge");
            if (!pivot || pivot.GetComponent<TailHook>()) return;
            var arm = pivot.Find("J15_HookArm");
            var end = arm.Find("J15_HookEnd");
            var cast = end.Find("J15_HookCast");
            if (!cast) throw new InvalidOperationException("J-15 hook transform missing");
            pivot.gameObject.SetActive(false);
            try
            {
                var hook = pivot.gameObject.AddComponent<TailHook>();
                void Field(string name, object value) => AccessTools.Field(typeof(TailHook), name).SetValue(hook,value);
                Field("hinge",pivot);
                Field("hook",arm);
                Field("castPoint",cast);
                hook.hookEnd = end;
                hook.unitPart = pivot.GetComponentInParent<UnitPart>(true);
                Field("mass",75f);
                Field("stowedAngle",0f);
                Field("deployedAngle",-61f);
            }
            finally { pivot.gameObject.SetActive(true); }
            Plugin.Log.LogInfo("J-15 deck hook bound.");
        }
    }

    [HarmonyPatch(typeof(StatusDisplay), "Initialize")]
    internal static class DamageDiagram
    {
        static readonly Sprite[] tiles = new Sprite[56];
        static Texture2D atlas;
        static Sprite ImageFor(int index)
        {
            if (!atlas)
            {
                var decoded=new Texture2D(2,2,TextureFormat.RGBA32,false);
                if (!ImageConversion.LoadImage(decoded,Convert.FromBase64String(Outline.Images),false))
                    throw new InvalidOperationException("J15 status atlas");
                var colors=decoded.GetPixels32();
                var alpha=new byte[colors.Length];
                for(int i=0;i<alpha.Length;i++) alpha[i]=colors[i].a;
                atlas=new Texture2D(decoded.width,decoded.height,TextureFormat.Alpha8,false);
                atlas.name="J15 components";
                atlas.LoadRawTextureData(alpha);
                atlas.Apply(false,true);
                UnityEngine.Object.Destroy(decoded);
            }
            if (!tiles[index])
                tiles[index]=Sprite.Create(atlas,new Rect(index%8*256,(6-index/8)*256,256,256),
                    new Vector2(.5f,.5f),100f,0,SpriteMeshType.FullRect);
            return tiles[index];
        }

        static void Prefix(StatusDisplay __instance, Aircraft aircraft)
        {
            if (!Plugin.Owned(aircraft)) return;
            try
            {
                var background=(Image)AccessTools.Field(typeof(StatusDisplay),"aircraftBackground").GetValue(__instance);
                if (background) EngineMarks.Add(__instance,null,324,324,15.281f,145.4f);
                if (background) background.sprite=ImageFor(55);
                int count=0;
                foreach(var image in __instance.GetComponentsInChildren<Image>(true))
                {
                    int idx=Array.IndexOf(Outline.Parts,image.name);
                    if (idx<0) continue;
                    image.sprite=ImageFor(idx);
                    count++;
                }
                Plugin.Log.LogInfo("J-15 status diagram bound "+count+" regions.");
            }
            catch(Exception e) { Plugin.Log.LogError(e); }
        }
    }
}
