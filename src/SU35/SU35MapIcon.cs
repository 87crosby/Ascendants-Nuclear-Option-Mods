// Runtime104 (Su-35 0.1.100): own map icon. The aircraft definition was copied from a stock donor,
// so Blueprinter resolves its mapIcon placeholder (mapIcon_revoker_PLACEHOLDER) to the
// FS-12 Revoker's sprite. This source carries the aircraft's own icon: its top-down
// planform rasterized from the shipped bundle's LOD0 render meshes (gear and gear
// doors left out, nose up), 256 x 256, white with coverage in alpha, the longest
// dimension filling 252 px. The whole square is the sprite rect because every
// consumer (UnitMapIcon, AircraftSelectionButton, UnitBrowserRow, TargetListSelector,
// ReserveReport, InfoPanel_Faction) stretches the sprite to a square Image.
// PNG: SU35_mapIcon.png, 6675 bytes, SHA256 0748379911616F7CCAFA377D404FC5C5860A1DADDE6BCADB6A4FFB111DFFA7DE (made by
// MiG-31/Validation/Revision082/Tools/make_map_icons.py; this file by make_icon_source.py).
//
// Timing: Blueprinter resolves placeholders (patch phase) before it registers the
// mod definitions in Encyclopedia.Lookup (ops phase), once per session after the
// game's Encyclopedia.AfterLoad; nothing writes mapIcon afterwards and every reader
// builds its Image in a mission or editor scene. An AfterLoad postfix therefore
// starts a watcher that assigns the icon in the frame the definition is registered;
// every scene load re-checks it. Only this aircraft's definition is touched (never the
// shared stock sprite), and on any failure the stock icon stays.
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SU35.Runtime
{
    internal static class MapIcon
    {
        internal const string Key="SU35";
        const string Png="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";
        static Sprite sprite;
        static bool armed,failed,applied;
        static int reapplied;

        // Once per session, from the Encyclopedia.AfterLoad postfix.
        internal static void Arm()
        {
            if(armed)return;
            armed=true;
            SceneManager.sceneLoaded+=OnSceneLoaded;
            var host=new GameObject(Key+".MapIcon");
            host.hideFlags=HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<MapIconWatch>();
        }

        static void OnSceneLoaded(Scene scene,LoadSceneMode mode){Apply();}

        // True when nothing is left to wait for: the definition carries the icon,
        // the icon is not used on this host, or it could not be built.
        internal static bool Apply()
        {
            if(failed)return true;
            try
            {
                if(GameManager.IsHeadless||SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null)return true;
                var lookup=Encyclopedia.Lookup;
                if(lookup==null||!lookup.TryGetValue(Key,out var unit)||!(unit is AircraftDefinition definition))return false;
                if(sprite!=null&&definition.mapIcon==sprite)return true;
                if(sprite==null)sprite=Build();
                var previous=definition.mapIcon;
                definition.mapIcon=sprite;
                var texture=sprite.texture;
                if(!applied)
                {
                    applied=true;
                    Plugin.Log.LogInfo("Su-35 map icon: own planform "+texture.width+"x"+texture.height+" "+texture.format+", "+texture.mipmapCount+" mips, readable "+texture.isReadable+", sprite rect "+sprite.rect.width+"x"+sprite.rect.height+", replaces "+(previous?previous.name:"(none)")+".");
                }
                else if(reapplied++<3)Plugin.Log.LogWarning("Su-35 map icon had been replaced by "+(previous?previous.name:"(none)")+"; own icon re-applied.");
                return true;
            }
            catch(Exception e)
            {
                failed=true;
                Plugin.Log.LogError("Su-35 map icon not applied; the stock icon stays: "+e);
                return true;
            }
        }

        // Decode the PNG, then copy it into a texture created with a mip chain, so the
        // mips do not depend on how LoadImage treats the target texture.
        static Sprite Build()
        {
            var decoded=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try
            {
                if(!ImageConversion.LoadImage(decoded,Convert.FromBase64String(Png),false))throw new InvalidOperationException("embedded PNG did not decode");
                if(decoded.width!=256||decoded.height!=256)throw new InvalidOperationException("embedded PNG is "+decoded.width+"x"+decoded.height);
                var pixels=decoded.GetPixels32();
                for(int i=0;i<pixels.Length;i++){pixels[i].r=255;pixels[i].g=255;pixels[i].b=255;}
                var texture=new Texture2D(256,256,TextureFormat.RGBA32,true,false){name=Key+"_mapIcon",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,anisoLevel=1,hideFlags=HideFlags.DontUnloadUnusedAsset};
                texture.SetPixels32(pixels);
                texture.Apply(true,true);
                var s=Sprite.Create(texture,new Rect(0f,0f,256f,256f),new Vector2(.5f,.5f),100f,0u,SpriteMeshType.FullRect);
                s.name=Key+"_mapIcon";
                s.hideFlags=HideFlags.DontUnloadUnusedAsset;
                return s;
            }
            finally{UnityEngine.Object.Destroy(decoded);}
        }
    }

    // Polls Encyclopedia.Lookup each frame until the definition is registered (about
    // 13 s after the main menu appears), then disables itself. Ten minutes without a
    // registration (Blueprinter failed) also stop it; scene loads still re-check.
    internal sealed class MapIconWatch:MonoBehaviour
    {
        float started;
        void Awake(){started=Time.realtimeSinceStartup;}
        void Update(){if(MapIcon.Apply()||Time.realtimeSinceStartup-started>600f)enabled=false;}
    }

    // A missing target leaves the class unpatched (Prepare returns false) instead of
    // throwing, so PatchAll still applies every other patch class.
    [HarmonyPatch]
    internal static class MapIconArm
    {
        static MethodBase TargetMethod()=>AccessTools.Method(typeof(Encyclopedia),"AfterLoad",Type.EmptyTypes);
        static bool Prepare(MethodBase original)
        {
            if(original!=null||TargetMethod()!=null)return true;
            Plugin.Log.LogWarning("Su-35 map icon: Encyclopedia.AfterLoad() not found; the stock icon stays.");
            return false;
        }
        static void Postfix()
        {
            try{MapIcon.Arm();}
            catch(Exception e){Plugin.Log.LogError("Su-35 map icon watch not started; the stock icon stays: "+e);}
        }
    }
}
