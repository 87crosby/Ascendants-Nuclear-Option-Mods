using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace B58
{
    internal static class DamageFinishes
    {
        static readonly Color32 BareEdge = new Color32(194, 200, 196, 255);
        static readonly Color32 Soot = new Color32(28, 27, 25, 255);
        static readonly Color32 Char = new Color32(18, 17, 16, 255);
        static readonly Color32 HeatTint = new Color32(84, 52, 34, 255);

        // Clean material plus three stages for hp under 82, 55 and 24 (Weathering picks them).
        // The native skin route needs none of the paint stages: there the shader does the same sum per part.
        // The large mips of the stages are made from the compressed blocks: only the two end colours of a block change, its 16 indices
        // keep the detail of the painted map. The small ones, with 350,000 texels in all, are worked out texel by texel (Texels).
        static readonly float[] Loss = { .22f, .50f, .86f };

        /// <summary>Outside skin on URP Lit. Same law and same painted damage map as the game's AircraftSkin shader:
        /// colour x lerp(1, dmg, d), open where lerp(.52, dmg.a, d) is under .5, gloss falls with d.</summary>
        internal static Material[] Paint(Material clean, BlockMap colour, BlockMap damage, Texture2D dents)
        {
            var set = new[] { clean, null, null, null };
            for (int stage = 1; stage < 4; stage++)
            {
                float d = Loss[stage - 1];
                var mat = set[stage] = Stage(clean, stage, TexturePack.Upload(Torn(colour, damage, d), false, false));
                mat.SetFloat("_Smoothness", 1f - .55f * d);
                if (stage > 1) mat.SetTexture("_BumpMap", dents);
                // Stock keyword set of jet_mechanical: the mapped set plus alpha test.
                mat.SetOverrideTag("RenderType", "TransparentCutout");
                mat.SetFloat("_AlphaClip", 1f); mat.SetFloat("_Cutoff", .5f); mat.EnableKeyword("_ALPHATEST_ON");
                mat.renderQueue = 2450;
            }
            return set;
        }

        /// <summary>BC3 of the size of the damage map: its alpha blocks moved towards .52, the paint blocks of the mip of that size darkened.</summary>
        internal static BlockMap Torn(BlockMap colour, BlockMap damage, float d)
        {
            if (colour.format != 1 || damage.format != 3) throw new InvalidDataException("B-58 paint must be BC1 and its damage map BC3");
            int skip = 0; while (skip < colour.mips && colour.width >> skip > damage.width) skip++;
            if (colour.width >> skip != damage.width || colour.height >> skip != damage.height) throw new InvalidDataException("B-58 paint and damage maps differ in shape");
            var made = new BlockMap { name = colour.name, width = damage.width, height = damage.height, mips = damage.mips, format = 3, data = new byte[damage.Offset(damage.mips)] };
            const int fine = 2;                                         // from this mip on a block is too large for one tone, see Sooted
            byte[] picture = null;
            for (int level = 0; level < damage.mips; level++)
            {
                int from = colour.Offset(level + skip), at = damage.Offset(level), n = damage.Bytes(level) / 16, width = Texels.Size(made.width, level), height = Texels.Size(made.height, level);
                if (level == fine)
                {
                    picture = Texels.Colour(colour, level + skip); var worn = Texels.Colour(damage, level);
                    for (int i = 0; i < picture.Length; i++) picture[i] = (byte)(picture[i] * (1f + (worn[i] / 255f - 1f) * d) + .5f);
                }
                else if (level > fine) picture = Texels.Half(picture, Texels.Size(made.width, level - 1), Texels.Size(made.height, level - 1), 3, true);
                if (level >= fine) Texels.PackColour(picture, 3, width, height, made.data, at + 8, 16);
                for (int i = 0; i < n; i++, from += 8, at += 16)
                {
                    Fade(damage.data, made.data, at, d);
                    if (level >= fine) continue;
                    Average(damage.data, at + 8, out float r, out float g, out float b);
                    Shift(colour.data, from, made.data, at + 8, 1f + (r / 255f - 1f) * d, 1f + (g / 255f - 1f) * d, 1f + (b / 255f - 1f) * d, 0f, 0f, 0f);
                }
            }
            return made;
        }

        /// <summary>Structure, wells, engines and gear: soot, heat tint and bared metal over the trim sheet.
        /// The sheet repeats along U, so the pattern does too. From the second stage on the metal is buckled as well.</summary>
        internal static Material[] Hardware(Material clean, BlockMap sheet)
        {
            float[] broad = Cloud(4, 71003), fine = Cloud(12, 71011);
            var set = new[] { clean, null, null, null };
            var flat = TexturePack.Read("B58_mech_n", true); var maps = new BlockMap[4];
            // Plain arithmetic on arrays, about a tenth of a second each: the four are worked out side by side.
            Parallel.For(0, 4, i => maps[i] = i == 0 ? Buckled(flat, Cloud(3, 71023)) : Sooted(sheet, i, broad, fine));
            var bent = TexturePack.Upload(maps[0], true, true);
            for (int stage = 1; stage < 4; stage++)
            {
                var mat = set[stage] = Stage(clean, stage, TexturePack.Upload(maps[stage], false, true));
                mat.SetFloat("_Smoothness", stage == 1 ? .82f : stage == 2 ? .55f : .30f);
                if (stage > 1) mat.SetTexture("_BumpMap", bent);
            }
            return set;
        }

        /// <summary>The normal map from its second mip on, with creased dents of 8 to 30 cm added texel by texel. The smaller mips are averaged from the finished
        /// picture. (With one tilt to a block the dents were small flat mirrors, and at 30 m the metal was a mosaic of them, launch E4.)</summary>
        internal static BlockMap Buckled(BlockMap flat, float[] field)
        {
            if (flat.format != 5) throw new InvalidDataException("B-58 trim normals must be BC5");
            var made = new BlockMap { name = "B58_mech_bent", width = flat.width / 2, height = flat.height / 2, mips = flat.mips - 1, format = 5 };
            made.data = new byte[made.Offset(made.mips)];
            float Crease(int u, int v) { float f = field[(u & 255) + (v & 255) * 256] - .5f; return Mathf.Sqrt(f * f + .0012f); }      // valleys where the noise crosses its mean
            for (int side = 0; side < 2; side++)
            {
                var push = new int[256 * 256];
                for (int v = 0, k = 0; v < 256; v++)
                    for (int u = 0; u < 256; u++, k++)
                        push[k] = Mathf.RoundToInt((side == 0 ? Crease(u - 3, v) - Crease(u + 3, v) : Crease(u, v - 3) - Crease(u, v + 3)) * 127.5f * 6.5f);
                var picture = Texels.Channel(flat, 1, side * 8);
                for (int y = 0, k = 0; y < made.height; y++)
                {
                    int row = ((y * 2048 + 1024) / made.height & 255) * 256;
                    for (int x = 0; x < made.width; x++, k++)
                    {
                        int tilt = picture[k] + push[row + ((x * 1024 + 512) / made.width & 255)];
                        picture[k] = (byte)(tilt < 1 ? 1 : tilt > 254 ? 254 : tilt);
                    }
                }
                for (int level = 0; level < made.mips; level++)
                {
                    if (level > 0) picture = Texels.Half(picture, Texels.Size(made.width, level - 1), Texels.Size(made.height, level - 1), 1, false);
                    Texels.PackChannel(picture, 1, 0, Texels.Size(made.width, level), Texels.Size(made.height, level), made.data, made.Offset(level) + side * 8, 16);
                }
            }
            return made;
        }

        // Noise of 256 x 256 values that repeats, read between its points.
        static float Smooth(float[] map, float x, float y)
        {
            int i = (int)x, j = (int)y; x -= i; y -= j;
            float At(int p, int q) => map[(p & 255) + (q & 255) * 256];
            return Mathf.Lerp(Mathf.Lerp(At(i, j), At(i + 1, j), x), Mathf.Lerp(At(i, j + 1), At(i + 1, j + 1), x), y);
        }

        /// <summary>A block of the first mip is as large as a texel of the third. So the soot is worked out once on that grid: the two large mips take it
        /// block by block (see Dress), the third texel by texel, and every smaller one is averaged from the finished picture. With one tone to a
        /// block in all mips bare structure looked like brickwork from 10 m on (launch E4).</summary>
        internal static BlockMap Sooted(BlockMap sheet, int stage, float[] broad, float[] fine)
        {
            if (sheet.format != 1) throw new InvalidDataException("B-58 trim sheet must be BC1");
            var made = new BlockMap { name = sheet.name, width = sheet.width, height = sheet.height, mips = sheet.mips, format = 1, data = new byte[sheet.Offset(sheet.mips)] };
            float ground = stage == 1 ? .06f : stage == 2 ? .22f : .46f, reach = stage == 1 ? .30f : stage == 2 ? .52f : .46f;
            var dark = stage == 3 ? Char : Soot;
            int wide = BlockMap.Cells(sheet.width, 0), high = BlockMap.Cells(sheet.height, 0);
            var soil = new Vector4[wide * high];                        // colour = own x w + (x, y, z)
            for (int y = 0, k = 0; y < high; y++)
            {
                int v = (y * 2048 + 1024) / high;                       // same scale as u: 2 mm to a step both ways on the wide strips
                for (int x = 0; x < wide; x++, k++)
                {
                    int u = (x * 1024 + 512) / wide, b = (u & 255) + (v & 255) * 256;
                    float smoke = Mathf.Clamp01((Smooth(broad, u * .25f, v * .25f) * .7f + broad[b] * .3f - .30f) * 2.3f), grit = fine[b];
                    // Large plates repeat one strip of the sheet: both edges of a strip run to the same tone, or the soot jumps there.
                    int edge = v & 127;
                    smoke = Mathf.Lerp(.35f, smoke, Mathf.Clamp01((Mathf.Min(edge, 127 - edge) - 4) / 12f));
                    // the three mixes one after the other
                    float keep = 1f, r = 0f, g = 0f, blue = 0f;
                    void Mix(Color32 c, float t) { t = Mathf.Clamp01(t); keep *= 1f - t; r += (c.r - r) * t; g += (c.g - g) * t; blue += (c.b - blue) * t; }
                    Mix(dark, ground + reach * smoke);
                    if (stage > 1) Mix(HeatTint, .26f * stage * Mathf.Clamp01(1f - Mathf.Abs(smoke - .42f) * 2.8f) * grit);     // rusty rim around the soot, soft on both sides
                    if (grit > .66f) Mix(BareEdge, (grit - .66f) * (stage == 1 ? 1.2f : 2f) * Mathf.Clamp01((.70f - smoke) * 4f));
                    soil[k] = new Vector4(r, g, blue, keep);
                }
            }
            Dress(sheet, made, 0, soil, wide, high);
            var pair = new Vector4[soil.Length / 4];
            for (int y = 0, k = 0; y < high / 2; y++)
                for (int x = 0; x < wide / 2; x++, k++)
                {
                    int i = (y * wide + x) * 2;
                    pair[k] = (soil[i] + soil[i + 1] + soil[i + wide] + soil[i + wide + 1]) * .25f;
                }
            Dress(sheet, made, 1, pair, wide / 2, high / 2);
            var picture = Texels.Colour(sheet, 2);
            for (int k = 0, i = 0; k < soil.Length; k++)
            {
                var c = soil[k];
                for (int n = 0; n < 3; n++, i++) picture[i] = (byte)(picture[i] * c.w + c[n] + .5f);
            }
            for (int level = 2; level < sheet.mips; level++)
            {
                if (level > 2) picture = Texels.Half(picture, Texels.Size(sheet.width, level - 1), Texels.Size(sheet.height, level - 1), 3, true);
                Texels.PackColour(picture, 3, Texels.Size(sheet.width, level), Texels.Size(sheet.height, level), made.data, sheet.Offset(level), 8);
            }
            return made;
        }
        /// <summary>One large mip, soil = one value for each of its blocks. Most blocks have nearly the soot of their neighbours: their ends move and their indices
        /// stay. Round the bright bared spots, one block in five, that would leave little squares: those blocks are written anew with a gradient.</summary>
        static void Dress(BlockMap from, BlockMap to, int level, Vector4[] soil, int wide, int high)
        {
            const float Step = 5f;                                      // grey levels
            var cell = new int[48]; var tone = new int[12];
            float Apart(Vector4 a, Vector4 b) => Mathf.Abs((a.w - b.w) * 128f + a.y - b.y);
            for (int y = 0, k = 0, at = from.Offset(level); y < high; y++)
                for (int x = 0; x < wide; x++, k++, at += 8)
                {
                    var c = soil[k];
                    int left = x > 0 ? k - 1 : k + wide - 1, right = x < wide - 1 ? k + 1 : k - wide + 1, down = y > 0 ? k - wide : k, up = y < high - 1 ? k + wide : k;
                    if (Apart(c, soil[left]) < Step && Apart(c, soil[right]) < Step && Apart(c, soil[down]) < Step && Apart(c, soil[up]) < Step)
                    {
                        Shift(from.data, at, to.data, at, c.w, c.w, c.w, c.x, c.y, c.z);
                        continue;
                    }
                    Texels.Read(from.data, at, cell, tone);
                    for (int i = 0; i < 48; i += 3)
                    {
                        int column = i / 3 & 3, line = i / 12;          // distance from the middle in eighths of a block: 3, 1, 1, 3
                        float p = column == 0 || column == 3 ? .375f : .125f, q = line == 0 || line == 3 ? .375f : .125f, s = (1f - p) * q, t = p * q;
                        int beside = column < 2 ? left : right, over = line < 2 ? down : up;
                        Vector4 a = soil[beside], b = soil[over], e = soil[over + beside - k]; p *= 1f - q; q = 1f - p - s - t;
                        float keep = c.w * q + a.w * p + b.w * s + e.w * t;
                        cell[i] = (int)(cell[i] * keep + c.x * q + a.x * p + b.x * s + e.x * t + .5f);
                        cell[i + 1] = (int)(cell[i + 1] * keep + c.y * q + a.y * p + b.y * s + e.y * t + .5f);
                        cell[i + 2] = (int)(cell[i + 2] * keep + c.z * q + a.z * p + b.z * s + e.z * t + .5f);
                    }
                    Texels.Write(cell, tone, to.data, at);
                }
        }

        // End colours of a BC1 block x scale + shift. The larger one must stay first or the block changes its mode, so the ends and
        // their indices are exchanged when the order turns, and a block of one colour gets index 0 everywhere.
        static void Shift(byte[] from, int i, byte[] to, int o, float sr, float sg, float sb, float r, float g, float b)
        {
            int Move(int q)
            {
                int cr = q >> 11, cg = q >> 5 & 63, cb = q & 31;
                float x = (cr << 3 | cr >> 2) * sr + r, y = (cg << 2 | cg >> 4) * sg + g, z = (cb << 3 | cb >> 2) * sb + b;
                return Quant(x, 31) << 11 | Quant(y, 63) << 5 | Quant(z, 31);
            }
            int first = Move(from[i] | from[i + 1] << 8), last = Move(from[i + 2] | from[i + 3] << 8);
            int flip = first < last ? 0x55 : 0, hold = first == last ? 0 : 255;
            if (flip != 0) { int t = first; first = last; last = t; }
            to[o] = (byte)first; to[o + 1] = (byte)(first >> 8); to[o + 2] = (byte)last; to[o + 3] = (byte)(last >> 8);
            for (int k = 4; k < 8; k++) to[o + k] = (byte)((from[i + k] ^ flip) & hold);
        }
        static int Quant(float v, int top) => v <= 0f ? 0 : v >= 255f ? top : (int)(v * top / 255f + .5f);

        static void Average(byte[] from, int i, out float r, out float g, out float b)
        {
            int p = from[i] | from[i + 1] << 8, q = from[i + 2] | from[i + 3] << 8, near = 0;      // share of the first colour in 48ths
            for (int k = 4; k < 8; k++)
                for (int bits = from[i + k], n = 0; n < 4; n++, bits >>= 2) near += (bits & 3) == 0 ? 3 : (bits & 3) == 1 ? 0 : (bits & 3) == 2 ? 2 : 1;
            float w = near / 48f;
            float Blend(int a, int c, int top) => (a * w + c * (1f - w)) * 255f / top;
            r = Blend(p >> 11, q >> 11, 31); g = Blend(p >> 5 & 63, q >> 5 & 63, 63); b = Blend(p & 31, q & 31, 31);
        }

        // Alpha block: a -> .52 + (a - .52) d keeps the order of the ends, so the indices stay. texpack.py writes the larger end first.
        static void Fade(byte[] from, byte[] to, int at, float d)
        {
            byte Move(byte a) => (byte)((.52f + (a / 255f - .52f) * d) * 255f + .5f);
            byte hi = to[at] = Move(from[at]), lo = to[at + 1] = Move(from[at + 1]);
            if (from[at] < from[at + 1]) throw new InvalidDataException("B-58 damage map: alpha block in the six-value mode");
            for (int k = 2; k < 8; k++) to[at + k] = hi == lo ? (byte)0 : from[at + k];
        }

        /// <summary>Share of the legend and lamp light that is left in each stage.</summary>
        internal static readonly float[] Backlight = { 1f, .85f, .22f, 0f };
        /// <summary>Lettering and small coloured parts. The legend lighting dies with the part.</summary>
        internal static Material[] Swatches(Material clean)
        {
            var sheet = (Texture2D)clean.mainTexture;
            var ink = sheet.GetPixels32();
            var set = new[] { clean, null, null, null };
            for (int stage = 1; stage < 4; stage++)
            {
                var pixels = new Color32[ink.Length];
                for (int i = 0; i < ink.Length; i++)
                    pixels[i] = Mix(ink[i], stage == 3 ? Char : Soot, stage == 1 ? .14f : stage == 2 ? .42f : .70f);
                var mat = set[stage] = Stage(clean, stage, Swatch(pixels, sheet));
                mat.SetColor("_EmissionColor", clean.GetColor("_EmissionColor") * Backlight[stage]);
                mat.SetFloat("_Smoothness", clean.GetFloat("_Smoothness") * (1f - .25f * stage));
            }
            sheet.Apply(false, true);
            return set;
        }

        /// <summary>The same swatches with the full, constant light of a warning lamp.</summary>
        internal static Material[] Lenses(Material[] swatches, Texture2D glow, Color level)
        {
            var set = new Material[swatches.Length];
            for (int stage = 0; stage < set.Length; stage++)
            {
                set[stage] = new Material(swatches[stage]) { name = "B58_Lamps_" + stage };
                set[stage].SetTexture("_EmissionMap", glow); set[stage].SetColor("_EmissionColor", level * Backlight[stage]);
            }
            return set;
        }

        static Texture2D Swatch(Color32[] pixels, Texture2D like)
        {
            var texture = new Texture2D(like.width, like.height, TextureFormat.RGBA32, false, false) { filterMode = like.filterMode, wrapMode = like.wrapMode };
            texture.SetPixels32(pixels); texture.Apply(false, true);
            return texture;
        }

        static Material Stage(Material clean, int stage, Texture2D texture)
        {
            var mat = new Material(clean) { name = clean.name + "_" + stage, mainTexture = texture };
            texture.name = mat.name;
            mat.SetTexture("_BaseMap", texture);
            return mat;
        }

        // 256 x 256 value noise in 0..1, three octaves, wraps on both axes. cells = lattice cells along one side.
        internal static float[] Cloud(int cells, int seed)
        {
            const int N = 256;
            var field = new float[N * N]; var random = new System.Random(seed);
            float weight = .57f;
            for (int octave = 0; octave < 3; octave++, cells *= 2, weight *= .5f)
            {
                var knots = new float[cells * cells];
                for (int i = 0; i < knots.Length; i++) knots[i] = (float)random.NextDouble();
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float u = x * cells / (float)N, v = y * cells / (float)N; int i = (int)u, j = (int)v;
                        float p = Mathf.SmoothStep(0f, 1f, u - i), q = Mathf.SmoothStep(0f, 1f, v - j);
                        int i1 = (i + 1) % cells, j1 = (j + 1) % cells;
                        field[y * N + x] += weight * Mathf.Lerp(Mathf.Lerp(knots[j * cells + i], knots[j * cells + i1], p),
                                                                Mathf.Lerp(knots[j1 * cells + i], knots[j1 * cells + i1], p), q);
                    }
            }
            return field;
        }

        /// <summary>Metres of canopy for one height of the crack pattern (Model.GlassMap). Its width stands for half of that.</summary>
        internal const float GlassTile = 3.2f;

        // Hurt and shattered canopy, seen from both sides. The panes stay as clear as the sound one (ruling A13): only the cracks, the crushed spots
        // and small halos round them are opaque, so the crew still sees out and nobody sees a grey lid from outside (launch E4).
        internal static Material[] BuildCrackedGlass(Material baseGlass)
        {
            var maps = new BlockMap[2];
            Parallel.For(0, 2, i => maps[i] = Fractured(i == 1));
            return new[] { Pane(baseGlass, "Cracked", maps[0], .62f), Pane(baseGlass, "Shattered", maps[1], .38f) };
        }
        static Material Pane(Material baseGlass, string tag, BlockMap map, float smoothness)
        {
            var texture = TexturePack.Upload(map, false, true);
            texture.wrapMode = TextureWrapMode.Repeat;                  // along the canopy as well
            var mat = new Material(baseGlass) { name = baseGlass.name + "_" + tag, mainTexture = texture };
            mat.color = Color.white; mat.SetColor("_BaseColor", Color.white); mat.SetTexture("_BaseMap", texture);
            mat.SetFloat("_Smoothness", smoothness);
            return mat;
        }

        // Hits: place on the map (u round the cabin, .5 = top; v along it, forward) and reach of the longest cracks in metres. Glass of the B-58 on this tile:
        // two front panes u .11 to .89, v .11 to .45; quarter panes u .03 to .27, v 0 to .35, and their mirror image; side panes u .03 to .24, v .85 to 1.05;
        // panes in the pilot's hatch u .33 to .45, v .88 to 1; side windows of the other two u .13 to .19, v .41 to .48 and 0 to .07. The view over the
        // nose and through the head-up display, u .33 to .67 and v .17 to .41, gets no hit.
        static readonly (float u, float v, float reach)[] Hits =
        {
            (.120f, .160f, .22f), (.845f, .930f, .20f), (.780f, .355f, .13f), (.160f, .445f, .08f),                                         // hurt
            (.215f, .375f, .16f), (.830f, .110f, .26f), (.130f, .920f, .28f), (.690f, .125f, .11f), (.395f, .930f, .12f), (.840f, .445f, .09f),
            (.165f, .040f, .24f), (.610f, .940f, .10f), (.885f, .290f, .17f),
        };
        const int HurtHits = 4;

        /// <summary>BC3 map of broken glass, 1.6 mm to a texel.</summary>
        internal static BlockMap Fractured(bool shattered)
        {
            const int W = 1024, H = 2048; const float Metre = H / GlassTile;
            const float Glass = 163f, White = 248f, Black = 20f;        // green of the colour; red and blue follow in the ratio of the sound pane
            byte veil = (byte)(shattered ? 24 : 18);                    // the sound pane has 18
            var cover = new byte[W * H]; var tone = new byte[W * H];
            for (int i = 0; i < cover.Length; i++) { cover[i] = veil; tone[i] = (byte)Glass; }
            var random = new System.Random(shattered ? 52991 : 52417);
            float Any(float a, float b) => a + (b - a) * (float)random.NextDouble();

            void Lay(int x, int y, float opacity, float light)
            {
                int i = (y & H - 1) * W + (x & W - 1);
                float under = cover[i] / 255f * (1f - opacity), sum = under + opacity;
                tone[i] = (byte)((light * opacity + tone[i] * under) / sum + .5f); cover[i] = (byte)(sum * 255f + .5f);
            }
            // Line of a width in texels that runs from one opacity to another.
            void Stroke(float x0, float y0, float x1, float y1, float wide, float from, float to, float light)
            {
                float dx = x1 - x0, dy = y1 - y0; bool flat = Mathf.Abs(dx) >= Mathf.Abs(dy);
                float length = Mathf.Sqrt(dx * dx + dy * dy), run = Mathf.Abs(flat ? dx : dy), slope = run / Mathf.Max(length, .001f);
                int steps = Mathf.Max(1, Mathf.CeilToInt(run)), reach = Mathf.CeilToInt((wide * .5f + .5f) / Mathf.Max(slope, .5f));
                for (int k = 0; k < steps; k++)
                {
                    float t = k / (float)steps, x = x0 + dx * t, y = y0 + dy * t, side = flat ? y : x; int mid = Mathf.RoundToInt(side);
                    for (int o = -reach; o <= reach; o++)
                    {
                        float a = Mathf.Clamp01(wide * .5f + .5f - Mathf.Abs(mid + o - side) * slope) * Mathf.Lerp(from, to, t);
                        if (a > .01f) Lay(flat ? Mathf.RoundToInt(x) : mid + o, flat ? mid + o : Mathf.RoundToInt(y), a, light);
                    }
                }
            }
            // A crack shines on one edge and is dark on the other, so it shows before the sky and before the cabin.
            void Split(float x0, float y0, float x1, float y1, float wide, float from, float to)
            {
                Stroke(x0 + 1f, y0 - 1f, x1 + 1f, y1 - 1f, wide * .7f, from * .5f, to * .5f, Black);
                Stroke(x0, y0, x1, y1, wide, from, to, White);
            }
            // Wanders from a point outwards, bends a little at every step and throws off a branch now and then.
            void Crack(float x, float y, float turn, float length, float wide, float strength, int branches)
            {
                int steps = Mathf.Max(3, Mathf.RoundToInt(length / 26f)); float step = length / steps;
                for (int k = 0; k < steps; k++)
                {
                    turn += Any(-.16f, .16f);
                    float a = k / (float)steps, b = (k + 1f) / steps, nx = x + Mathf.Cos(turn) * step, ny = y + Mathf.Sin(turn) * step;
                    Split(x, y, nx, ny, Mathf.Lerp(wide, .8f, a), strength * (1f - .75f * a), strength * (1f - .75f * b));
                    x = nx; y = ny;
                    if (branches > 0 && k > 0 && k < steps - 1 && random.NextDouble() < .35)
                    {
                        branches--;
                        Crack(x, y, turn + (random.Next(2) == 0 ? -1f : 1f) * Any(.35f, .8f), length * (1f - b) * Any(.4f, .9f), wide * .75f, strength * (1f - .75f * b), 0);
                    }
                }
            }

            int start = shattered ? HurtHits : 0, end = shattered ? Hits.Length : HurtHits;
            // Radius of the hole of a hit, 6 to 11 mm.
            float Hole(int h) => 3.6f + Hits[h].reach * Metre * .015f;
            for (int h = start; h < end; h++)
            {
                float cx = Hits[h].u * W, cy = Hits[h].v * H, reach = Hits[h].reach * Metre, hole = Hole(h), first = Any(0f, 6.28f);
                int rays = Mathf.RoundToInt(Mathf.Lerp(7f, 15f, Mathf.InverseLerp(.10f, .34f, Hits[h].reach)));
                var turns = new float[rays];
                for (int r = 0; r < rays; r++)
                {
                    turns[r] = first + (r + Any(-.32f, .32f)) * 6.2832f / rays;
                    float length = reach * (r % 3 == 0 ? Any(.75f, 1f) : Any(.30f, .62f));
                    Crack(cx + Mathf.Cos(turns[r]) * hole, cy + Mathf.Sin(turns[r]) * hole, turns[r], length, shattered ? 2.1f : 1.7f, .88f, length < 60f ? 0 : shattered ? 3 : 2);
                }
                // Pieces of rings from ray to ray, close to the hole only.
                for (int k = 1; k < (shattered ? 4 : 3); k++)
                    for (int r = 0; r < rays; r++)
                    {
                        if (random.NextDouble() < .30 + .14 * k) continue;
                        float a = turns[r], b = turns[(r + 1) % rays] + (r == rays - 1 ? 6.2832f : 0f), ra = hole * 2.3f + reach * .085f * k * Any(.8f, 1.2f), rb = hole * 2.3f + reach * .085f * k * Any(.8f, 1.2f);
                        Split(cx + Mathf.Cos(a) * ra, cy + Mathf.Sin(a) * ra, cx + Mathf.Cos(b) * rb, cy + Mathf.Sin(b) * rb, 1.3f, .66f - .10f * k, .66f - .10f * k);
                    }
            }
            // Where whole panes are lost, long cracks run on through them.
            if (shattered)
                foreach (var (hit, turn, length) in new[] { (6, 2.5f, .75f), (6, -2.0f, .70f), (6, 1.2f, .45f), (10, 1.2f, .85f), (10, -1.0f, .60f), (10, .3f, .65f), (9, 2.0f, .70f), (9, -1.2f, .45f),
                                                            (4, 2.3f, .34f), (4, -2.2f, .40f), (5, 1.5f, .36f), (7, .4f, .55f), (7, -1.9f, .60f), (8, 1.4f, .50f), (11, 2.8f, .55f) })
                    Crack(Hits[hit].u * W + Mathf.Cos(turn) * Hole(hit), Hits[hit].v * H + Mathf.Sin(turn) * Hole(hit), turn, length * Metre, 2.3f, .88f, 5);
            // Over the ends of the cracks the hole, round it glass that is crushed white and, a little further out, crazed.
            for (int h = start; h < end; h++)
            {
                int cx = Mathf.RoundToInt(Hits[h].u * W), cy = Mathf.RoundToInt(Hits[h].v * H);
                float hole = Hole(h), crushed = hole * Any(1.9f, 2.4f), halo = crushed + Hits[h].reach * Metre * .15f, lobes = Any(0f, 6.28f); int box = Mathf.CeilToInt(halo * 1.3f);
                for (int y = -box; y <= box; y++)
                    for (int x = -box; x <= box; x++)
                    {
                        float turn = Mathf.Atan2(y, x), away = Mathf.Sqrt(x * x + y * y) / (1f + .14f * Mathf.Sin(3f * turn + lobes) + .08f * Mathf.Sin(7f * turn - lobes));
                        if (away > halo) continue;
                        if (away > crushed) { float left = 1f - (away - crushed) / (halo - crushed); Lay(cx + x, cy + y, left * left * Any(.05f, .42f), White); continue; }
                        Lay(cx + x, cy + y, Any(.60f, .90f) * Mathf.Clamp01(crushed - away + .3f), White);
                        // An open hole: grey at its edge, nothing inside.
                        Lay(cx + x, cy + y, .45f * Mathf.Clamp01(hole - away + .5f), Black);
                        int at = (cy + y & H - 1) * W + (cx + x & W - 1); cover[at] = (byte)(cover[at] * (1f - Mathf.Clamp01(hole - 1.6f - away + .5f)));
                    }
            }

            var made = new BlockMap { name = shattered ? "B58_Glass_Shattered" : "B58_Glass_Cracked", width = W, height = H, mips = 12, format = 3 };
            made.data = new byte[made.Offset(made.mips)];
            for (int level = 0; level < made.mips; level++)
            {
                int width = Texels.Size(W, level), height = Texels.Size(H, level);
                if (level > 0) Thin(ref cover, ref tone, Texels.Size(W, level - 1), Texels.Size(H, level - 1));
                // From 30 m a fine crack is a tenth of a texel wide. Averaged to the full it would only be a grey veil, so the small mips give it less.
                // The large ones keep it all: thinned from the first mip on, the cracks were gone at 15 m and the lid looked as if it had no glass.
                Texels.PackGlass(cover, tone, level < 4 ? 1f : .7f, width, height, made.data, made.Offset(level));
            }
            return made;
        }
        // The next smaller mip: a clear texel has no say in the colour of a crack.
        static void Thin(ref byte[] cover, ref byte[] tone, int width, int height)
        {
            int w = Math.Max(1, width / 2), h = Math.Max(1, height / 2), right = width > 1 ? 1 : 0;
            var c = new byte[w * h]; var t = new byte[w * h];
            for (int y = 0, k = 0; y < h; y++)
                for (int x = 0, i = y * 2 * width; x < w; x++, k++, i += 2)
                {
                    int p = cover[i], q = cover[i + right], r = cover[i + width], s = cover[i + width + right], sum = p + q + r + s;
                    c[k] = (byte)(sum + 2 >> 2);
                    t[k] = (byte)((tone[i] * p + tone[i + right] * q + tone[i + width] * r + tone[i + width + right] * s + sum / 2) / Math.Max(sum, 1));
                }
            cover = c; tone = t;
        }

        static Color32 Mix(Color32 a, Color32 b, float amount)
        {
            float t = Mathf.Clamp01(amount);
            return new Color32(
                (byte)(a.r + (b.r - a.r) * t),
                (byte)(a.g + (b.g - a.g) * t),
                (byte)(a.b + (b.b - a.b) * t),
                a.a);
        }
    }

    /// <summary>Single mips of a BlockMap as plain bytes and back, for the small mips that DamageFinishes works out texel by texel.
    /// Rows run as in the file, n bytes to a texel. Mips under 4 texels repeat their edge.</summary>
    internal static class Texels
    {
        internal static int Size(int side, int level) => Math.Max(1, side >> level);

        /// <summary>Red, green and blue of a mip of BC1 (opaque blocks, as texpack.py writes them) or BC3.</summary>
        internal static byte[] Colour(BlockMap map, int level)
        {
            int width = Size(map.width, level), height = Size(map.height, level), at = map.Offset(level) + map.Block - 8;
            var made = new byte[width * height * 3]; var cell = new int[48]; var tone = new int[12];
            for (int y = 0; y < height; y += 4)
                for (int x = 0; x < width; x += 4, at += map.Block)
                {
                    Read(map.data, at, cell, tone);
                    for (int q = 0; q < 4 && y + q < height; q++)
                        for (int p = 0, i = q * 12, o = ((y + q) * width + x) * 3; p < 12 && o < (y + q + 1) * width * 3; p++) made[o++] = (byte)cell[i++];
                }
            return made;
        }
        /// <summary>The 16 colours of one block. tone = room for 12 numbers.</summary>
        internal static void Read(byte[] from, int at, int[] cell, int[] tone)
        {
            Ends(from[at] | from[at + 1] << 8, from[at + 2] | from[at + 3] << 8, tone);
            for (int k = 0, i = 0; k < 4; k++)
                for (int p = 0, bits = from[at + 4 + k]; p < 4; p++, bits >>= 2)
                {
                    int c = (bits & 3) * 3;
                    cell[i++] = tone[c]; cell[i++] = tone[c + 1]; cell[i++] = tone[c + 2];
                }
        }
        // The four colours of a block in the order of their codes: first, last, a third and two thirds of the way.
        static void Ends(int first, int last, int[] tone)
        {
            tone[0] = first >> 11 << 3 | first >> 13; tone[1] = (first >> 5 & 63) << 2 | first >> 9 & 3; tone[2] = (first & 31) << 3 | first >> 2 & 7;
            tone[3] = last >> 11 << 3 | last >> 13; tone[4] = (last >> 5 & 63) << 2 | last >> 9 & 3; tone[5] = (last & 31) << 3 | last >> 2 & 7;
            for (int n = 0; n < 3; n++) { tone[6 + n] = (2 * tone[n] + tone[3 + n] + 1) / 3; tone[9 + n] = (tone[n] + 2 * tone[3 + n] + 1) / 3; }
        }

        /// <summary>One channel of a BC5 mip: at = 0 red, 8 green.</summary>
        internal static byte[] Channel(BlockMap map, int level, int side)
        {
            int width = Size(map.width, level), height = Size(map.height, level), at = map.Offset(level) + side;
            var made = new byte[width * height]; var d = map.data; var tone = new int[8];
            for (int y = 0; y < height; y += 4)
                for (int x = 0; x < width; x += 4, at += map.Block)
                {
                    int hi = tone[0] = d[at], lo = tone[1] = d[at + 1];
                    if (hi < lo) throw new InvalidDataException(map.name + ": block in the six-value mode");
                    for (int k = 2; k < 8; k++) tone[k] = ((8 - k) * hi + (k - 1) * lo + 3) / 7;
                    ulong bits = 0; for (int k = 7; k > 1; k--) bits = bits << 8 | d[at + k];
                    for (int q = 0; q < 4; q++)
                        for (int p = 0; p < 4; p++, bits >>= 3)
                            if (y + q < height && x + p < width) made[(y + q) * width + x + p] = (byte)tone[(int)(bits & 7)];
                }
            return made;
        }

        /// <summary>The next smaller mip. light = the first three bytes are colours: they are averaged as light, near enough the root of the mean square.</summary>
        internal static byte[] Half(byte[] from, int width, int height, int n, bool light)
        {
            int w = Math.Max(1, width / 2), h = Math.Max(1, height / 2), right = width > 1 ? n : 0, up = height > 1 ? width * n : 0;
            var made = new byte[w * h * n];
            for (int y = 0, o = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    for (int c = 0, i = (y * 2 * width + x * 2) * n; c < n; c++, i++, o++)
                    {
                        int a = from[i], b = from[i + right], e = from[i + up], f = from[i + up + right];
                        made[o] = light && c < 3 ? (byte)(Mathf.Sqrt((a * a + b * b + e * e + f * f) * .25f) + .5f) : (byte)(a + b + e + f + 2 >> 2);
                    }
            return made;
        }

        /// <summary>Writes BC1 blocks, one every stride bytes.</summary>
        internal static void PackColour(byte[] from, int n, int width, int height, byte[] to, int at, int stride)
        {
            var cell = new int[48]; var tone = new int[12];
            for (int y = 0; y < height; y += 4)
                for (int x = 0; x < width; x += 4, at += stride)
                {
                    for (int k = 0, c = 0; k < 16; k++)
                    {
                        int i = (Math.Min(y + (k >> 2), height - 1) * width + Math.Min(x + (k & 3), width - 1)) * n;
                        cell[c++] = from[i]; cell[c++] = from[i + 1]; cell[c++] = from[i + 2];
                    }
                    Write(cell, tone, to, at);
                }
        }
        /// <summary>One BC1 block in the opaque mode. Its ends lie at the corners of the box round the 16 colours, on the diagonal along which they change together.</summary>
        internal static void Write(int[] cell, int[] tone, byte[] to, int at)
        {
            int r0 = 255, g0 = 255, b0 = 255, r1 = 0, g1 = 0, b1 = 0, rs = 0, gs = 0, bs = 0, rg = 0, bg = 0;
            for (int k = 0; k < 48; k += 3)
            {
                int r = cell[k], g = cell[k + 1], b = cell[k + 2];
                if (r < r0) r0 = r; if (r > r1) r1 = r; if (g < g0) g0 = g; if (g > g1) g1 = g; if (b < b0) b0 = b; if (b > b1) b1 = b;
                rs += r; gs += g; bs += b; rg += r * g; bg += b * g;
            }
            if (rg * 16 < rs * gs) { int t = r0; r0 = r1; r1 = t; }
            if (bg * 16 < bs * gs) { int t = b0; b0 = b1; b1 = t; }
            int first = Pair(r1, r0, rs, 31, out int r2) << 11 | Pair(g1, g0, gs, 63, out int g2) << 5 | Pair(b1, b0, bs, 31, out int b2), last = r2 << 11 | g2 << 5 | b2;
            // The larger number first: the other order would switch BC1 to three colours and a hole.
            if (first < last) { int t = first; first = last; last = t; }
            Ends(first, last, tone);
            int dr = tone[3] - tone[0], dg = tone[4] - tone[1], db = tone[5] - tone[2], length = dr * dr + dg * dg + db * db;
            uint bits = 0;
            if (length > 0)
                for (int k = 45; k >= 0; k -= 3)
                {
                    int along = (cell[k] - tone[0]) * dr + (cell[k + 1] - tone[1]) * dg + (cell[k + 2] - tone[2]) * db;
                    int t = along <= 0 ? 0 : Math.Min(3, (along * 6 + length) / (2 * length));
                    bits = bits << 2 | (t == 0 ? 0u : t == 3 ? 1u : (uint)t + 1u);
                }
            to[at] = (byte)first; to[at + 1] = (byte)(first >> 8); to[at + 2] = (byte)last; to[at + 3] = (byte)(last >> 8);
            to[at + 4] = (byte)bits; to[at + 5] = (byte)(bits >> 8); to[at + 6] = (byte)(bits >> 16); to[at + 7] = (byte)(bits >> 24);
        }
        // Both ends of one channel as 5 or 6 bits, drawn in by a sixteenth of their distance. Where both fall on one step, the steps on both sides of the
        // mean are taken: a flat tone in between is then met by the two colours in the middle, or soft gradients would break into blocks.
        static int Pair(int a, int b, int sum, int top, out int last)
        {
            int inset = (a - b) / 16, first = ((a - inset) * top * 2 + 255) / 510;
            last = ((b + inset) * top * 2 + 255) / 510;
            if (first != last) return first;
            last = sum * top / 4080; first = Math.Min(last + 1, top);
            return first;
        }

        /// <summary>Writes BC3 blocks of a grey picture: cover (x scale) in alpha, tone as the colour of the glass. Most blocks are plain glass and like the one before.</summary>
        internal static void PackGlass(byte[] cover, byte[] tone, float scale, int width, int height, byte[] to, int at)
        {
            var cell = new int[48]; var room = new int[12]; var veil = new int[16]; int plain = -1, seen = -1;
            for (int y = 0; y < height; y += 4)
                for (int x = 0; x < width; x += 4, at += 16)
                {
                    int kind = cover[y * width + x] << 8 | tone[y * width + x]; bool even = true;
                    for (int k = 0, c = 0; k < 16; k++)
                    {
                        int i = Math.Min(y + (k >> 2), height - 1) * width + Math.Min(x + (k & 3), width - 1), t = tone[i];
                        even &= (cover[i] << 8 | t) == kind;
                        veil[k] = (int)(cover[i] * scale + .5f);
                        cell[c++] = Math.Max(0, t - 10); cell[c++] = t; cell[c++] = Math.Min(255, t + 5);
                    }
                    if (even && kind == seen) { Buffer.BlockCopy(to, plain, to, at, 16); continue; }
                    Write(veil, to, at); Write(cell, room, to, at + 8);
                    if (even) { plain = at; seen = kind; }
                }
        }

        /// <summary>Writes BC4 blocks (one channel in eight values, the larger end first), one every stride bytes.</summary>
        internal static void PackChannel(byte[] from, int n, int channel, int width, int height, byte[] to, int at, int stride)
        {
            var cell = new int[16];
            for (int y = 0; y < height; y += 4)
                for (int x = 0; x < width; x += 4, at += stride)
                {
                    for (int k = 0; k < 16; k++) cell[k] = from[(Math.Min(y + (k >> 2), height - 1) * width + Math.Min(x + (k & 3), width - 1)) * n + channel];
                    Write(cell, to, at);
                }
        }
        static void Write(int[] cell, byte[] to, int at)
        {
            int lo = 255, hi = 0;
            foreach (int a in cell) { if (a < lo) lo = a; if (a > hi) hi = a; }
            ulong bits = 0; int span = hi - lo;
            if (span > 0)
                for (int k = 15; k >= 0; k--)
                {
                    int t = ((hi - cell[k]) * 14 + span) / (2 * span);
                    bits = bits << 3 | (t == 0 ? 0u : t == 7 ? 1u : (uint)t + 1u);
                }
            to[at] = (byte)hi; to[at + 1] = (byte)lo;
            for (int k = 2; k < 8; k++, bits >>= 8) to[at + k] = (byte)bits;
        }
    }
}
