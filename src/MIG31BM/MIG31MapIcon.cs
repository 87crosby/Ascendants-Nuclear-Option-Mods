// R082 (MiG-31BM 0.1.51): own map icon. The aircraft definition was copied from a stock donor,
// so Blueprinter resolves its mapIcon placeholder (mapIcon_revoker_PLACEHOLDER) to the
// FS-12 Revoker's sprite. This source carries the aircraft's own icon: its top-down
// planform rasterized from the shipped bundle's LOD0 render meshes (gear and gear
// doors left out, nose up), 256 x 256, white with coverage in alpha, the longest
// dimension filling 252 px. The whole square is the sprite rect because every
// consumer (UnitMapIcon, AircraftSelectionButton, UnitBrowserRow, TargetListSelector,
// ReserveReport, InfoPanel_Faction) stretches the sprite to a square Image.
// PNG: MIG31BM_mapIcon.png, 6077 bytes, SHA256 4D3F3D73C8FDC4FAA37AFA7E12C75B85CFF19166B433E062A4046F8F724D9ABF (made by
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

namespace MIG31.Runtime
{
    internal static class MapIcon
    {
        internal const string Key="MIG31BM";
        const string Png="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"
            +"YII=";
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
                MIG31Intake.Register(definition.unitPrefab);
                if(sprite!=null&&definition.mapIcon==sprite)return true;
                if(sprite==null)sprite=Build();
                var previous=definition.mapIcon;
                definition.mapIcon=sprite;
                var texture=sprite.texture;
                if(!applied)
                {
                    applied=true;
                    Plugin.Log.LogInfo("MiG-31BM map icon: own planform "+texture.width+"x"+texture.height+" "+texture.format+", "+texture.mipmapCount+" mips, readable "+texture.isReadable+", sprite rect "+sprite.rect.width+"x"+sprite.rect.height+", replaces "+(previous?previous.name:"(none)")+".");
                }
                else if(reapplied++<3)Plugin.Log.LogWarning("MiG-31BM map icon had been replaced by "+(previous?previous.name:"(none)")+"; own icon re-applied.");
                return true;
            }
            catch(Exception e)
            {
                failed=true;
                Plugin.Log.LogError("MiG-31BM map icon not applied; the stock icon stays: "+e);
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
            Plugin.Log.LogWarning("MiG-31BM map icon: Encyclopedia.AfterLoad() not found; the stock icon stays.");
            return false;
        }
        static void Postfix()
        {
            try{MapIcon.Arm();}
            catch(Exception e){Plugin.Log.LogError("MiG-31BM map icon watch not started; the stock icon stays: "+e);}
        }
    }
}
