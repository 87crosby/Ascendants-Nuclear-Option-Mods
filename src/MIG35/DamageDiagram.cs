using System;
using UnityEngine;
using UnityEngine.UI;
using HarmonyLib;

namespace MIG35.Runtime
{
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
                    throw new InvalidOperationException("MIG35 status atlas");
                var colors=decoded.GetPixels32();
                var alpha=new byte[colors.Length];
                for(int i=0;i<alpha.Length;i++) alpha[i]=colors[i].a;
                atlas=new Texture2D(decoded.width,decoded.height,TextureFormat.Alpha8,false);
                atlas.name="MIG35 components";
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
                if (background) background.sprite=ImageFor(55);
                if (background) EngineMarks.Add(__instance,null,324,324,18.886f,153.3f);
                int count=0;
                foreach(var image in __instance.GetComponentsInChildren<Image>(true))
                {
                    int idx=Array.IndexOf(Outline.Parts,image.name);
                    if (idx<0) continue;
                    image.sprite=ImageFor(idx);
                    count++;
                }
                Plugin.Log.LogInfo("MiG-35 status diagram bound "+count+" regions.");
            }
            catch(Exception e) { Plugin.Log.LogError(e); }
        }
    }
}
