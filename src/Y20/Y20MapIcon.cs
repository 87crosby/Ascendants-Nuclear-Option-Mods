// Y20MapIcon: the Y-20's own map icon (port of MiG-31BM 0.1.51 MIG31MapIcon.cs / Su-35 SU35MapIcon.cs; skill runtime-companion.md
// "Override definition fields such as the map icon").
//
// The native placeholder resolves before the Y20 definition is available.
// Replace that reference on this definition only with the Y20 outline
// projected by tools/airframe_check.py from the assembled aircraft.
//
// Native facts (game_api.py, VERIFIED): Encyclopedia.AfterLoad has a private instance overload AfterLoad() (Encyclopedia.cs:79-169) and a
// private static AfterLoad(Encyclopedia) (:68-71): the patch resolves the instance one with Type.EmptyTypes. Encyclopedia.Lookup is a
// public static Dictionary<string, UnitDefinition> (:50); UnitDefinition.mapIcon is a public Sprite (UnitDefinition.cs:37);
// GameManager.IsHeadless is a public static bool (GameManager.cs:24).
// Timing (MiG-31 R082, INFERRED for the Y20 bundle): Blueprinter resolves placeholders, then registers the mod definitions in
// Encyclopedia.Lookup, once per session after AfterLoad; the watcher assigns the icon in the frame the Y20 definition appears and every
// scene load re-checks. Every consumer copies the sprite when it builds its Image, so the field is written before mission scenes.
// The override is local (mapIcon is not networked). A later bundle that authors mapIcon must remove this override in the same release.
// Switch [Features] MapIcon (default on). Per-step cost: one dictionary lookup per frame until the icon is set (then the watcher stops).
using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Y20Runtime
{
    internal static class Y20MapIcon
    {
        internal static ConfigEntry<bool> Switch;
        static Sprite sprite;
        static bool armed, failed, applied, initialized;
        static int reapplied;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = Y20Plugin.BindSwitch("Features", "MapIcon", true,
                "Y-20 only: assign the Y-20's own top-down map icon (art LOD0 planform, gear up) to its definition after Blueprinter registers it. " +
                "Off = whatever the bundle / Blueprinter left (takes effect at the next game start).");
        }

        // Once per session, from the Encyclopedia.AfterLoad postfix.
        internal static void Arm()
        {
            if (armed || !Y20Plugin.On(Switch)) return;
            armed = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
            var host = new GameObject(Y20Names.DefinitionKey + ".MapIcon");
            host.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Y20MapIconWatch>();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) { Apply(); }

        /// <summary>True when nothing is left to wait for: the definition carries the icon, the icon is not used on this host, or it
        /// could not be built.</summary>
        internal static bool Apply()
        {
            if (failed || !Y20Plugin.On(Switch)) return true;
            try
            {
                if (GameManager.IsHeadless || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return true;
                var lookup = Encyclopedia.Lookup;
                if (lookup == null || !lookup.TryGetValue(Y20Names.DefinitionKey, out var unit) || !(unit is AircraftDefinition definition)) return false;
                if (sprite != null && definition.mapIcon == sprite) return true;
                if (sprite == null) sprite = Build();
                var previous = definition.mapIcon;
                definition.mapIcon = sprite;
                var texture = sprite.texture;
                if (!applied)
                {
                    applied = true;
                    Y20Log.Info("map icon: own planform " + texture.width + "x" + texture.height + " " + texture.format + ", " + texture.mipmapCount +
                        " mips, png " + Y20MapIconData.PngSha256.Substring(0, 8) + (Y20MapIconData.Placeholder ? " (placeholder)" : "") + ", replaces " + (previous ? previous.name : "(none)") + ".");
                }
                else if (reapplied++ < 3) Y20Log.Warn("map icon had been replaced by " + (previous ? previous.name : "(none)") + "; own icon re-applied.");
                return true;
            }
            catch (Exception e)
            {
                failed = true;
                Y20Log.Error("map icon not applied; the inherited icon stays: " + e);
                return true;
            }
        }

        // Decode the PNG, then copy it into a texture created with a mip chain, so the mips do not depend on how LoadImage treats the
        // target texture.
        static Sprite Build()
        {
            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(decoded, Convert.FromBase64String(Y20MapIconData.Png), false)) throw new InvalidOperationException("embedded PNG did not decode");
                if (decoded.width != 256 || decoded.height != 256) throw new InvalidOperationException("embedded PNG is " + decoded.width + "x" + decoded.height);
                var pixels = decoded.GetPixels32();
                for (int i = 0; i < pixels.Length; i++) { pixels[i].r = 255; pixels[i].g = 255; pixels[i].b = 255; }
                var texture = new Texture2D(256, 256, TextureFormat.RGBA32, true, false)
                {
                    name = Y20Names.DefinitionKey + "_mapIcon", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, anisoLevel = 1,
                    hideFlags = HideFlags.DontUnloadUnusedAsset
                };
                texture.SetPixels32(pixels);
                texture.Apply(true, true);
                var s = Sprite.Create(texture, new Rect(0f, 0f, 256f, 256f), new Vector2(.5f, .5f), 100f, 0u, SpriteMeshType.FullRect);
                s.name = Y20Names.DefinitionKey + "_mapIcon";
                s.hideFlags = HideFlags.DontUnloadUnusedAsset;
                return s;
            }
            finally { UnityEngine.Object.Destroy(decoded); }
        }
    }

    /// <summary>Polls Encyclopedia.Lookup each frame until the definition is registered, then disables itself; ten minutes without a
    /// registration (Blueprinter failed) also stop it; scene loads still re-check.</summary>
    internal sealed class Y20MapIconWatch : MonoBehaviour
    {
        float started;
        void Awake() { started = Time.realtimeSinceStartup; }
        void Update() { if (Y20MapIcon.Apply() || Time.realtimeSinceStartup - started > 600f) enabled = false; }
    }

    /// <summary>Encyclopedia.AfterLoad() (private instance overload). A missing target leaves the class unpatched (Prepare returns false)
    /// instead of throwing, so every other patch class still applies.</summary>
    [HarmonyPatch]
    static class Y20Patch_MapIconArm
    {
        static MethodBase TargetMethod() => AccessTools.Method(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes);

        static bool Prepare(MethodBase original)
        {
            Y20MapIcon.EnsureInitialized();
            if (original != null || TargetMethod() != null) return true;
            Y20Log.Warn("map icon: Encyclopedia.AfterLoad() not found; the inherited icon stays.");
            return false;
        }

        static void Postfix()
        {
            try { Y20MapIcon.Arm(); }
            catch (Exception e) { Y20Log.Error("map icon watch not started; the inherited icon stays: " + e); }
        }
    }
}
