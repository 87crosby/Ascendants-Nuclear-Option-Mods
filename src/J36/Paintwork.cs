using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace J36
{
    /// <summary>Every material of the aircraft, with its damage stages. Skin and hardware use the keyword set
    /// normal + gloss + occlusion, lettering the pair emission + no highlights. Both are in the player; a gloss
    /// map together with emission is not, and would stay dark.</summary>
    internal sealed class Paintwork
    {
        /// <summary>Clean, light, heavy, burnt. Glass has three stages.</summary>
        internal readonly Material[] Paint, Mech, Palette, Glass;
        internal readonly long Milliseconds;
        readonly Shader lit;

        internal Paintwork(Color amber, float amberMetal, float amberSmooth)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            lit = Shader.Find("Universal Render Pipeline/Lit");
            if (!lit) throw new InvalidDataException("URP Lit is not available");
            var paint = Map("J36_paint.png", false, finish: false);
            Paint = DamageFinishes.Paint(Mapped("Paint", paint, Map("J36_paint_n.png", true), Map("J36_paint_ms.png", true)), paint);
            Finish(paint, true);
            var mech = Map("J36_mech.png", false, repeat: true, finish: false);
            Mech = DamageFinishes.Hardware(Mapped("Mech", mech, Map("J36_mech_n.png", true, repeat: true), Map("J36_mech_ms.png", true, repeat: true)), mech);
            Finish(mech, true);
            Palette = DamageFinishes.Swatches(Swatch());
            var clean = Pane(amber, amberMetal, amberSmooth);
            var cracked = DamageFinishes.BuildCrackedGlass(clean);
            Glass = new[] { clean, cracked[0], cracked[1] };
            Milliseconds = clock.ElapsedMilliseconds;
        }

        internal Material Get(string name)
        {
            switch (name)
            {
                case "Paint": return Paint[0];
                case "Mech": return Mech[0];
                case "Palette": return Palette[0];
                case "Amber": return Glass[0];
                case "ScreenL": case "ScreenR": case "ScreenV": return Plain(name, new Color(.008f, .023f, .028f, 1f), .18f);
            }
            throw new InvalidDataException("Unknown J36 material " + name);
        }

        Material Plain(string name, Color color, float smooth)
        {
            var mat = new Material(lit) { name = name, color = color };
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Metallic", 0f); mat.SetFloat("_Smoothness", smooth);
            return mat;
        }

        // One packed sheet serves two slots: metal in red and gloss in alpha for the first, occlusion in green for the second.
        Material Mapped(string name, Texture2D color, Texture2D normal, Texture2D surface)
        {
            var mat = Plain(name, Color.white, 1f);
            mat.mainTexture = color; mat.SetTexture("_BaseMap", color);
            mat.SetTexture("_BumpMap", normal); mat.SetFloat("_BumpScale", 1f); mat.EnableKeyword("_NORMALMAP");
            mat.SetTexture("_MetallicGlossMap", surface); mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            mat.SetTexture("_OcclusionMap", surface); mat.SetFloat("_OcclusionStrength", 1f); mat.EnableKeyword("_OCCLUSIONMAP");
            return mat;
        }

        // Lettering, lenses and small coloured parts. Blue of the surface sheet is the backlight of a legend. One panel lamp
        // feeds them all, so the weight ends at 112. Weathering.Backlight sets the level by the hour.
        Material Swatch()
        {
            const int most = 112;
            var mat = Plain("Palette", Color.white, .30f);
            var ink = Sheet("J36_colors.png", false); var glow = Sheet("J36_surface.png", true);
            mat.mainTexture = ink; mat.SetTexture("_BaseMap", ink);
            var pixels = ink.GetPixels32(); var mask = glow.GetPixels32();
            if (pixels.Length != mask.Length) throw new InvalidDataException("J36 palette sheets differ in size");
            for (int i = 0; i < pixels.Length; i++)
            {
                int w = Math.Min((int)mask[i].b, most);
                pixels[i] = new Color32((byte)(pixels[i].r * w / 255), (byte)(pixels[i].g * w / 255), (byte)(pixels[i].b * w / 255), 255);
            }
            var light = new Texture2D(ink.width, ink.height, TextureFormat.RGBA32, false) { name = "J36_legends", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            light.SetPixels32(pixels); light.Apply(false, true);
            Object.Destroy(glow);
            mat.SetTexture("_EmissionMap", light); mat.SetColor("_EmissionColor", Color.white * Weathering.Day);
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.shaderKeywords = new[] { "_EMISSION", "_SPECULARHIGHLIGHTS_OFF" };
            return mat;
        }

        // Each pane has an inward and an outward face, so only one of them is drawn.
        Material Pane(Color color, float metal, float smooth)
        {
            var mat = Plain("Amber", color.gamma, smooth);
            mat.SetFloat("_Metallic", metal);
            mat.SetFloat("_Surface", 1f); mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", (float)CullMode.Back);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetOverrideTag("RenderType", "Transparent"); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.SetShaderPassEnabled("ShadowCaster", false);
            return mat;
        }

        static byte[] Read(string file)
        {
            var path = Path.Combine(Plugin.DirectoryPath, file);
            if (!File.Exists(path)) throw new FileNotFoundException("J36 map missing", path);
            return File.ReadAllBytes(path);
        }
        static Texture2D Sheet(string file, bool linear)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear) { name = file, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (!t.LoadImage(Read(file), false)) throw new InvalidDataException(file);
            return t;
        }
        // One map with mips, linear for everything but colour. The normal maps are stored in the layout the shader
        // unpacks after compression, (1, y, 1, x), so nothing has to be reordered here. finish = compress, drop the CPU copy.
        static Texture2D Map(string file, bool linear, bool repeat = false, bool finish = true)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = Path.GetFileNameWithoutExtension(file) };
            if (!t.LoadImage(Read(file), false)) throw new InvalidDataException(file);
            if ((t.width & 3) != 0 || (t.height & 3) != 0) throw new InvalidDataException(file + " size " + t.width + "x" + t.height);
            t.filterMode = FilterMode.Trilinear; t.anisoLevel = 8;
            t.wrapModeU = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp; t.wrapModeV = TextureWrapMode.Clamp;
            if (finish) Finish(t, !linear);
            return t;
        }
        static void Finish(Texture2D t, bool dither) { t.Compress(dither); t.Apply(false, true); }
    }
}
