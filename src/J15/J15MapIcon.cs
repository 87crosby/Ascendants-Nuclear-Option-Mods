// Runtime104 (J-15 0.1.100): own map icon. The aircraft definition was copied from a stock donor,
// so Blueprinter resolves its mapIcon placeholder (mapIcon_revoker_PLACEHOLDER) to the
// FS-12 Revoker's sprite. This source carries the aircraft's own icon: its top-down
// planform rasterized from the shipped bundle's LOD0 render meshes (gear and gear
// doors left out, nose up), 256 x 256, white with coverage in alpha, the longest
// dimension filling 252 px. The whole square is the sprite rect because every
// consumer (UnitMapIcon, AircraftSelectionButton, UnitBrowserRow, TargetListSelector,
// ReserveReport, InfoPanel_Faction) stretches the sprite to a square Image.
// Generated from the built J-15 mesh assembly by symbols.py.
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

namespace J15.Runtime
{
    internal static class MapIcon
    {
        internal const string Key="J15";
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
                    Plugin.Log.LogInfo("J-15 map icon: own planform "+texture.width+"x"+texture.height+" "+texture.format+", "+texture.mipmapCount+" mips, readable "+texture.isReadable+", sprite rect "+sprite.rect.width+"x"+sprite.rect.height+", replaces "+(previous?previous.name:"(none)")+".");
                }
                else if(reapplied++<3)Plugin.Log.LogWarning("J-15 map icon had been replaced by "+(previous?previous.name:"(none)")+"; own icon re-applied.");
                return true;
            }
            catch(Exception e)
            {
                failed=true;
                Plugin.Log.LogError("J-15 map icon not applied; the stock icon stays: "+e);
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
            Plugin.Log.LogWarning("J-15 map icon: Encyclopedia.AfterLoad() not found; the stock icon stays.");
            return false;
        }
        static void Postfix()
        {
            try{MapIcon.Arm();}
            catch(Exception e){Plugin.Log.LogError("J-15 map icon watch not started; the stock icon stays: "+e);}
        }
    }
}
