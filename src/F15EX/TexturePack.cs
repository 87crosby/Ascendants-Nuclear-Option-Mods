using System;
using System.IO;
using System.Text;
using Unity.Collections;
using UnityEngine;

namespace F15EX
{
    /// <summary>One .tex container of Source/Art/texpack.py in memory: block-compressed mips, largest first.</summary>
    internal sealed class BlockMap
    {
        internal const int Head = 24;
        internal string name;
        internal int width, height, mips, format;       // format 1 BC1, 3 BC3, 4 BC4, 5 BC5
        internal byte[] data;                           // whole file, the mips start at Head. May be longer than the file
        internal int Block => format == 1 || format == 4 ? 8 : 16;
        internal static int Cells(int size, int level) => Math.Max(1, (Math.Max(1, size >> level) + 3) / 4);
        internal int Bytes(int level) => Cells(width, level) * Cells(height, level) * Block;
        internal int Offset(int level) { int at = Head; for (int i = 0; i < level; i++) at += Bytes(i); return at; }

        /// <summary>Checks the header against the length of the file. Every fault names the file and the number.</summary>
        internal static BlockMap Parse(string name, byte[] data, int length)
        {
            if (length < Head || Encoding.ASCII.GetString(data, 0, 4) != "F15T") throw new InvalidDataException(name + ": not an F15T map");
            var m = new BlockMap { name = name, data = data, width = BitConverter.ToInt32(data, 8), height = BitConverter.ToInt32(data, 12),
                mips = BitConverter.ToInt32(data, 16), format = BitConverter.ToInt32(data, 20) };
            int version = BitConverter.ToInt32(data, 4);
            if (version != 1) throw new InvalidDataException(name + ": map version " + version + ", 1 expected");
            bool Power(int v) => v >= 4 && v <= 8192 && (v & v - 1) == 0;
            if (!Power(m.width) || !Power(m.height)) throw new InvalidDataException(name + ": map size " + m.width + " x " + m.height);
            if (m.format != 1 && m.format != 3 && m.format != 4 && m.format != 5) throw new InvalidDataException(name + ": unknown block format " + m.format);
            int chain = 1; while (Math.Max(m.width, m.height) >> chain > 0) chain++;
            if (m.mips != chain) throw new InvalidDataException(name + ": " + m.mips + " mips, " + chain + " expected");
            if (m.Offset(chain) != length) throw new InvalidDataException(name + ": " + length + " bytes, " + m.Offset(chain) + " expected");
            return m;
        }

        /// <summary>BC4 gives red only, the occlusion slot of URP Lit reads green. BC5 is two BC4 blocks side by side, so the
        /// same block twice puts the value in red and green without decoding anything.</summary>
        internal BlockMap Twice()
        {
            if (format != 4) throw new InvalidOperationException(name + " is not BC4");
            int blocks = (Offset(mips) - Head) / 8;
            var wide = new byte[Head + blocks * 16];
            Buffer.BlockCopy(data, 0, wide, 0, Head); wide[20] = 5;
            for (int i = 0; i < blocks; i++)
            {
                Buffer.BlockCopy(data, Head + i * 8, wide, Head + i * 16, 8);
                Buffer.BlockCopy(data, Head + i * 8, wide, Head + i * 16 + 8, 8);
            }
            return new BlockMap { name = name, width = width, height = height, mips = mips, format = 5, data = wide };
        }
    }

    /// <summary>
    /// The large maps beside the plugin. Nothing is decoded: the blocks go from the file to the graphics card and Unity keeps
    /// no copy. Called once at registration; the materials and with them the textures are shared by every F-15EX.
    /// </summary>
    internal static class TexturePack
    {
        static byte[] scratch = Array.Empty<byte>();
        internal static long Bytes { get; private set; }

        /// <summary>keep = the caller works on the blocks, so they get an array of their own; otherwise the next Read overwrites them.</summary>
        internal static BlockMap Read(string name, bool keep)
        {
            var path = Path.Combine(Plugin.DirectoryPath, name + ".tex");
            if (!File.Exists(path)) throw new FileNotFoundException("F-15EX map missing: " + name + ".tex", path);
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
            if (file.Length > 1 << 28) throw new InvalidDataException(name + ": " + file.Length + " bytes");
            int length = (int)file.Length;
            var data = keep ? new byte[length] : scratch.Length >= length ? scratch : scratch = new byte[length];
            for (int at = 0; at < length;)
            {
                int n = file.Read(data, at, length - at);
                if (n <= 0) throw new EndOfStreamException(name + ".tex");
                at += n;
            }
            Bytes += length;
            return BlockMap.Parse(name, data, length);
        }

        internal static Texture2D Load(string name, bool linear, bool repeat = false)
        {
            var map = Read(name, false);
            return Upload(map.format == 4 ? map.Twice() : map, linear, repeat);
        }

        internal static Texture2D Upload(BlockMap map, bool linear, bool repeat)
        {
            var format = map.format == 1 ? TextureFormat.DXT1 : map.format == 3 ? TextureFormat.DXT5 : map.format == 5 ? TextureFormat.BC5 : TextureFormat.BC4;
            if (!SystemInfo.SupportsTextureFormat(format)) throw new NotSupportedException("This graphics card cannot read " + format + " (" + map.name + ")");
            var t = new Texture2D(map.width, map.height, format, map.mips, linear)
            {
                name = map.name, filterMode = FilterMode.Trilinear, anisoLevel = 8,
                wrapModeU = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp,
            };
            var target = t.GetRawTextureData<byte>();
            int length = map.Offset(map.mips) - BlockMap.Head;
            if (target.Length != length) throw new InvalidDataException(map.name + ": Unity wants " + target.Length + " bytes, the map has " + length);
            NativeArray<byte>.Copy(map.data, BlockMap.Head, target, 0, length);
            t.Apply(false, true);
            return t;
        }

        /// <summary>The read buffer is only needed while the maps load.</summary>
        internal static void Release() => scratch = Array.Empty<byte>();
    }
}
