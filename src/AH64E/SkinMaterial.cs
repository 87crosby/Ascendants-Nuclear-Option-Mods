using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Collections;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AH64E
{
    /// <summary>
    /// Outside paint of the aircraft. Native = clone of the donor's Shader Graphs/AircraftSkin: the game writes _HitPoints to the
    /// skin of every part, the shader darkens it and opens it where the alpha of AH64E_damage allows
    /// (clipped where lerp(.52, alpha, 1 - hp/100) &lt; .5). Without that shader the same maps go on URP Lit with four worn stages.
    /// One set per process. The prefab holds the materials, so every AH-64E shares them and a spawn loads nothing.
    /// </summary>
    internal sealed class SkinMaterial
    {
        const string ShaderName = "Shader Graphs/AircraftSkin";
        static readonly string[] Slots = { "_Basecolor", "_Livery", "_BasecolorDmg", "_Normal", "_NormalDmg", "_Metallic", "_AO" };
        // Livery index -> paint map. The order is the order of the list in Plugin.cs: woodland is the default.
        internal static readonly string[] Paints = { "AH64E_paint", "AH64E_paint_desert" };

        static SkinMaterial shared;
        internal bool Native { get; private set; }
        internal long Milliseconds { get; private set; }
        /// <summary>Clean skin per livery. Never written to after loading.</summary>
        internal Material[] Clean { get; private set; }
        /// <summary>Lit route only: clean, scuffed, heavy, charred for each livery, one after the other. Null on the native route.</summary>
        internal Material[] Stages { get; private set; }

        internal static SkinMaterial Load(Aircraft donor) => shared ??= new SkinMaterial(donor.GetComponentsInChildren<Renderer>(true)
            .SelectMany(r => r.sharedMaterials).FirstOrDefault(m => m && m.shader && m.shader.name == ShaderName));

        internal static bool Usable(Material donor) => donor && Slots.All(donor.HasProperty) && donor.HasProperty("_HitPoints") && donor.HasProperty("_Glossiness");

        SkinMaterial(Material donor)
        {
            var clock = Stopwatch.StartNew();
            Native = Usable(donor);
            var normal = MapFile.Load("AH64E_normal", true); var metal = MapFile.Load("AH64E_metal", true); var shade = MapFile.Load("AH64E_ao", true);
            if (Native)
            {
                var first = new Material(donor) { name = "AH64E_Skin_0" };
                first.SetTexture("_Normal", normal); first.SetTexture("_Metallic", metal); first.SetTexture("_AO", shade);
                first.SetTexture("_BasecolorDmg", MapFile.Load("AH64E_damage", false));
                first.SetTexture("_NormalDmg", MapFile.Load("AH64E_normal_dmg", true));
                first.SetFloat("_HitPoints", 100f);
                // The compiled shader takes max(map, _Glossiness): 0 leaves the painted map in charge.
                first.SetFloat("_Glossiness", 0f);
                Clean = Paints.Select((p, i) => Dress(i == 0 ? first : new Material(first) { name = "AH64E_Skin_" + i }, MapFile.Load(p, false))).ToArray();
            }
            else
            {
                UnityEngine.Debug.LogWarning("[AH-64E] AircraftSkin is not usable here, the skin uses URP Lit");
                var lit = Shader.Find("Universal Render Pipeline/Lit");
                if (!lit) throw new InvalidDataException("No lit shader available");
                Clean = Paints.Select((p, i) =>
                {
                    var m = new Material(lit) { name = "AH64E_Skin_" + i };
                    var paint = MapFile.Load(p, false);
                    m.mainTexture = paint; m.SetTexture("_BaseMap", paint); m.SetColor("_BaseColor", Color.white);
                    m.SetTexture("_BumpMap", normal); m.EnableKeyword("_NORMALMAP");
                    m.SetTexture("_MetallicGlossMap", metal); m.EnableKeyword("_METALLICSPECGLOSSMAP");
                    m.SetTexture("_OcclusionMap", shade); m.EnableKeyword("_OCCLUSIONMAP");
                    m.SetFloat("_Smoothness", 1f);
                    return m;
                }).ToArray();
                Stages = Clean.SelectMany(DamageFinishes.Tinted).ToArray();
            }
            MapFile.Release();
            Milliseconds = clock.ElapsedMilliseconds;
        }

        static Material Dress(Material skin, Texture paint)
        {
            skin.SetTexture("_Basecolor", paint); skin.SetTexture("_Livery", paint);
            return skin;
        }
    }

    /// <summary>
    /// The large maps beside the plugin (AH64E_*.tex, written by Source/Game/block_maps.py): block-compressed with mips, so nothing is
    /// decoded or compressed at start. The bytes go from the file to the graphics card and Unity keeps no copy.
    /// Header, little-endian: 'A64T', version 1, width, height, mip count, format (0 RGBA32, 1 BC1, 3 BC3, 5 BC5). Then the mips.
    /// </summary>
    internal static class MapFile
    {
        internal const int Head = 24;
        static byte[] buffer = Array.Empty<byte>();
        /// <summary>Graphics memory of all maps loaded so far.</summary>
        internal static long Bytes { get; private set; }

        internal static long Size(int width, int height, int mips, int format)
        {
            long sum = 0;
            for (int i = 0; i < mips; i++)
            {
                long w = Math.Max(1, width >> i), h = Math.Max(1, height >> i);
                sum += format == 0 ? w * h * 4 : (w + 3) / 4 * ((h + 3) / 4) * (format == 1 ? 8 : 16);
            }
            return sum;
        }

        internal static void Check(string name, byte[] data, int length, out int width, out int height, out int mips, out int format)
        {
            if (length < Head || Encoding.ASCII.GetString(data, 0, 4) != "A64T" || BitConverter.ToInt32(data, 4) != 1)
                throw new InvalidDataException(name + " is not a AH-64E map");
            width = BitConverter.ToInt32(data, 8); height = BitConverter.ToInt32(data, 12);
            mips = BitConverter.ToInt32(data, 16); format = BitConverter.ToInt32(data, 20);
            bool Power(int v) => v >= 4 && v <= 8192 && (v & v - 1) == 0;
            if (!Power(width) || !Power(height) || mips < 1 || mips > 14 || format != 0 && format != 1 && format != 3 && format != 5)
                throw new InvalidDataException(name + ": map header " + width + " x " + height + ", " + mips + " mips, format " + format);
            if (length - Head != Size(width, height, mips, format)) throw new InvalidDataException(name + " has a wrong length");
        }

        internal static Texture2D Load(string name, bool linear)
        {
            int length;
            using (var file = new FileStream(Path.Combine(Plugin.DirectoryPath, name + ".tex"), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
            {
                length = checked((int)file.Length);
                if (buffer.Length < length) buffer = new byte[length];
                for (int at = 0; at < length;)
                {
                    int n = file.Read(buffer, at, length - at);
                    if (n <= 0) throw new EndOfStreamException(name);
                    at += n;
                }
            }
            Check(name, buffer, length, out int width, out int height, out int mips, out int format);
            var kind = format == 0 ? TextureFormat.RGBA32 : format == 1 ? TextureFormat.DXT1 : format == 3 ? TextureFormat.DXT5 : TextureFormat.BC5;
            var map = new Texture2D(width, height, kind, mips, linear)
                { name = name, filterMode = FilterMode.Trilinear, anisoLevel = 8, wrapMode = TextureWrapMode.Clamp };
            var target = map.GetRawTextureData<byte>();
            if (target.Length != length - Head) throw new InvalidDataException(name + ": Unity wants " + target.Length + " bytes");
            NativeArray<byte>.Copy(buffer, Head, target, 0, target.Length);
            map.Apply(false, true);
            Bytes += length - Head;
            return map;
        }

        internal static void Release() => buffer = Array.Empty<byte>();
    }
}
