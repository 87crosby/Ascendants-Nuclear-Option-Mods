// Runtime104 (MiG-35 0.1.100): own map icon. The aircraft definition was copied from a stock donor,
// so Blueprinter resolves its mapIcon placeholder (mapIcon_revoker_PLACEHOLDER) to the
// FS-12 Revoker's sprite. This source carries the aircraft's own icon: its top-down
// planform rasterized from the shipped bundle's LOD0 render meshes (gear and gear
// doors left out, nose up), 256 x 256, white with coverage in alpha, the longest
// dimension filling 252 px. The whole square is the sprite rect because every
// consumer (UnitMapIcon, AircraftSelectionButton, UnitBrowserRow, TargetListSelector,
// ReserveReport, InfoPanel_Faction) stretches the sprite to a square Image.
// Generated from the built MiG-35 mesh assembly by symbols.py.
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

namespace MIG35.Runtime
{
    internal static class MapIcon
    {
        internal const string Key="MIG35";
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
                    Plugin.Log.LogInfo("MiG-35 map icon: own planform "+texture.width+"x"+texture.height+" "+texture.format+", "+texture.mipmapCount+" mips, readable "+texture.isReadable+", sprite rect "+sprite.rect.width+"x"+sprite.rect.height+", replaces "+(previous?previous.name:"(none)")+".");
                }
                else if(reapplied++<3)Plugin.Log.LogWarning("MiG-35 map icon had been replaced by "+(previous?previous.name:"(none)")+"; own icon re-applied.");
                return true;
            }
            catch(Exception e)
            {
                failed=true;
                Plugin.Log.LogError("MiG-35 map icon not applied; the stock icon stays: "+e);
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
            Plugin.Log.LogWarning("MiG-35 map icon: Encyclopedia.AfterLoad() not found; the stock icon stays.");
            return false;
        }
        static void Postfix()
        {
            try{MapIcon.Arm();}
            catch(Exception e){Plugin.Log.LogError("MiG-35 map icon watch not started; the stock icon stays: "+e);}
        }
    }
}
