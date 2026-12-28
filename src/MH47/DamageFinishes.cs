using System;
using System.IO;
using UnityEngine;

namespace MH47
{
    internal static class DamageFinishes
    {
        static readonly Color32 BareEdge = new Color32(194, 200, 196, 255);
        static readonly Color32 Soot = new Color32(28, 27, 25, 255);
        static readonly Color32 Char = new Color32(18, 17, 16, 255);
        static readonly Color32 HeatTint = new Color32(84, 52, 34, 255);

        // Clean material plus three stages for hp under 82, 55 and 24 (Weathering picks them).
        // The native skin route needs none of the paint stages: there the shader does the same sum per part.
        // The stages are made from the compressed blocks: only the two end colours of a block change, its 16 indices keep
        // the detail of the painted map. Nothing is decoded or compressed, and every mip is treated on its own.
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
            if (colour.format != 1 || damage.format != 3) throw new InvalidDataException("MH-47 paint must be BC1 and its damage map BC3");
            int skip = 0; while (skip < colour.mips && colour.width >> skip > damage.width) skip++;
            if (colour.width >> skip != damage.width || colour.height >> skip != damage.height) throw new InvalidDataException("MH-47 paint and damage maps differ in shape");
            var made = new BlockMap { name = colour.name, width = damage.width, height = damage.height, mips = damage.mips, format = 3, data = new byte[damage.Offset(damage.mips)] };
            for (int level = 0; level < damage.mips; level++)
            {
                int from = colour.Offset(level + skip), at = damage.Offset(level), n = damage.Bytes(level) / 16;
                for (int i = 0; i < n; i++, from += 8, at += 16)
                {
                    Fade(damage.data, made.data, at, d);
                    Average(damage.data, at + 8, out float r, out float g, out float b);
                    Shift(colour.data, from, made.data, at + 8, 1f + (r / 255f - 1f) * d, 1f + (g / 255f - 1f) * d, 1f + (b / 255f - 1f) * d, 0f, 0f, 0f);
                }
            }
            return made;
        }

        /// <summary>Structure, wells, bays, engines and gear: soot, heat tint and bared metal over the trim sheet.
        /// The sheet repeats along U, so the pattern does too. From the second stage on the metal is buckled as well.</summary>
        internal static Material[] Hardware(Material clean, BlockMap sheet)
        {
            float[] broad = Cloud(4, 71003), fine = Cloud(12, 71011);
            var set = new[] { clean, null, null, null };
            var bent = TexturePack.Upload(Buckled(TexturePack.Read("MH47_mech_n", true), Cloud(3, 71023)), true, true);
            for (int stage = 1; stage < 4; stage++)
            {
                var mat = set[stage] = Stage(clean, stage, TexturePack.Upload(Sooted(sheet, stage, broad, fine), false, true));
                mat.SetFloat("_Smoothness", stage == 1 ? .82f : stage == 2 ? .55f : .30f);
                if (stage > 1) mat.SetTexture("_BumpMap", bent);
            }
            return set;
        }

        /// <summary>The normal map from its second mip on, with creased dents of 8 to 30 cm added. Both ends of a block move by the same
        /// amount, so its indices, and with them every rivet and joint, stay as they are.</summary>
        internal static BlockMap Buckled(BlockMap flat, float[] field)
        {
            if (flat.format != 5) throw new InvalidDataException("MH-47 trim normals must be BC5");
            var made = new BlockMap { name = "MH47_mech_bent", width = flat.width / 2, height = flat.height / 2, mips = flat.mips - 1, format = 5 };
            made.data = new byte[made.Offset(made.mips)];
            float Crease(int u, int v) { float f = field[(u & 255) + (v & 255) * 256] - .5f; return Mathf.Sqrt(f * f + .0012f); }      // valleys where the noise crosses its mean
            for (int level = 0, at = BlockMap.Head; level < made.mips; level++)
            {
                int width = BlockMap.Cells(made.width, level), height = BlockMap.Cells(made.height, level), from = flat.Offset(level + 1);
                float push = 127.5f * 6.5f * (level < 4 ? 1f : 8f / (1 << level));
                for (int y = 0; y < height; y++)
                {
                    int v = (y * 2048 + 1024) / height;
                    for (int x = 0; x < width; x++, at += 16, from += 16)
                    {
                        int u = (x * 1024 + 512) / width;
                        Push(flat.data, from, made.data, at, -(Crease(u + 3, v) - Crease(u - 3, v)) * push);
                        Push(flat.data, from + 8, made.data, at + 8, -(Crease(u, v + 3) - Crease(u, v - 3)) * push);
                    }
                }
            }
            return made;
        }
        static void Push(byte[] from, int i, byte[] to, int o, float by)
        {
            if (from[i] < from[i + 1]) throw new InvalidDataException("MH-47 trim normals: block in the six-value mode");
            int hi = Mathf.Clamp((int)(from[i] + by + .5f), 1, 254), lo = Mathf.Clamp((int)(from[i + 1] + by + .5f), 1, 254);
            to[o] = (byte)hi; to[o + 1] = (byte)lo;
            for (int k = 2; k < 8; k++) to[o + k] = hi == lo ? (byte)0 : from[i + k];
        }

        internal static BlockMap Sooted(BlockMap sheet, int stage, float[] broad, float[] fine)
        {
            if (sheet.format != 1) throw new InvalidDataException("MH-47 trim sheet must be BC1");
            var made = new BlockMap { name = sheet.name, width = sheet.width, height = sheet.height, mips = sheet.mips, format = 1, data = new byte[sheet.Offset(sheet.mips)] };
            float ground = stage == 1 ? .06f : stage == 2 ? .22f : .46f, reach = stage == 1 ? .30f : stage == 2 ? .52f : .46f;
            var dark = stage == 3 ? Char : Soot;
            for (int level = 0, at = BlockMap.Head; level < sheet.mips; level++)
            {
                int width = BlockMap.Cells(sheet.width, level), height = BlockMap.Cells(sheet.height, level);
                float sharp = level < 3 ? 1f : 8f / (1 << level);           // the fine noise fades out where a block covers more than a grain
                for (int y = 0; y < height; y++)
                {
                    int v = (y * 2048 + 1024) / height;                     // same scale as u: 2 mm to a texel both ways on the wide strips
                    for (int x = 0; x < width; x++, at += 8)
                    {
                        int u = (x * 1024 + 512) / width, a = (u >> 2 & 255) + (v >> 2 & 255) * 256, b = (u & 255) + (v & 255) * 256;
                        float smoke = Mathf.Clamp01((broad[a] * .7f + (.5f + (broad[b] - .5f) * sharp) * .3f - .30f) * 2.3f), grit = .5f + (fine[b] - .5f) * sharp;
                        // colour = own x keep + (r, g, b): the three mixes one after the other
                        float keep = 1f, r = 0f, g = 0f, blue = 0f;
                        void Mix(Color32 c, float t) { t = Mathf.Clamp01(t); keep *= 1f - t; r += (c.r - r) * t; g += (c.g - g) * t; blue += (c.b - blue) * t; }
                        Mix(dark, ground + reach * smoke);
                        if (stage > 1) Mix(HeatTint, .26f * stage * Mathf.Clamp01(1f - Mathf.Abs(smoke - .42f) * 2.8f) * grit);     // rusty rim around the soot, soft on both sides
                        if (grit > .66f) Mix(BareEdge, (grit - .66f) * (stage == 1 ? 1.2f : 2f) * Mathf.Clamp01((.70f - smoke) * 4f));
                        Shift(sheet.data, at, made.data, at, keep, keep, keep, r, g, blue);
                    }
                }
            }
            return made;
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
            if (from[at] < from[at + 1]) throw new InvalidDataException("MH-47 damage map: alpha block in the six-value mode");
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
                set[stage] = new Material(swatches[stage]) { name = "MH47_Lamps_" + stage };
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

        // Build 2 progressive spiderweb bullet-impact armored glass materials (Cracked & Shattered)
        // that show from both sides. The pattern repeats: Model.GlassMap lays it over the canopy at 1.6 m per tile.
        internal static Material[] BuildCrackedGlass(Material baseGlass)
        {
            return new[]
            {
                MakeGlassVariant(baseGlass, "Cracked", false),
                MakeGlassVariant(baseGlass, "Shattered", true),
            };
        }

        static Material MakeGlassVariant(Material baseGlass, string tag, bool shattered)
        {
            const int S = 1024;
            var pixels = new Color32[S * S];
            // Laminate, faintly green like the clean pane.
            var baseCol = new Color32(116, 126, 118, (byte)(shattered ? 84 : 48));
            for (int i = 0; i < pixels.Length; i++) pixels[i] = baseCol;

            var rng = new System.Random(shattered ? 52991 : 52417);
            var impacts = shattered
                ? new[] { (0.31f, 0.56f, 0.33f), (0.69f, 0.41f, 0.30f), (0.51f, 0.73f, 0.23f), (0.24f, 0.27f, 0.20f) }
                : new[] { (0.36f, 0.58f, 0.25f), (0.71f, 0.36f, 0.18f) };

            void Blend(int x, int y, Color32 col, float w)
            {
                if (w <= 0f) return;
                int idx = (y & S - 1) * S + (x & S - 1);
                var cur = pixels[idx];
                float a = Mathf.Clamp01(w);
                pixels[idx] = new Color32(
                    (byte)(cur.r + (col.r - cur.r) * a),
                    (byte)(cur.g + (col.g - cur.g) * a),
                    (byte)(cur.b + (col.b - cur.b) * a),
                    (byte)Mathf.Min(255, cur.a + col.a * a));
            }

            void DrawCrack(float x0, float y0, float x1, float y1, float thick, Color32 col, float strength)
            {
                float dx = x1 - x0, dy = y1 - y0;
                int steps = Math.Max(1, (int)(Mathf.Sqrt(dx * dx + dy * dy) * 1.45f));
                for (int i = 0; i <= steps; i++)
                {
                    float t = i / (float)steps;
                    float px = x0 + dx * t, py = y0 + dy * t;
                    int r = Mathf.CeilToInt(thick);
                    for (int oy = -r; oy <= r; oy++)
                        for (int ox = -r; ox <= r; ox++)
                        {
                            float d = Mathf.Sqrt(ox * ox + oy * oy);
                            if (d <= thick)
                                Blend((int)px + ox, (int)py + oy, col, strength * (1f - d / (thick + 0.45f)));
                        }
                }
            }

            var frost = new Color32(228, 240, 244, 215);
            var brightLine = new Color32(246, 251, 253, 242);
            var darkCrack = new Color32(16, 22, 26, 230);

            foreach (var (ux, uy, radNorm) in impacts)
            {
                float cx = ux * S, cy = uy * S, radius = radNorm * S;
                // Tight laminated polycarbonate bullet-impact craze halo
                float haloR = radius * 0.36f;
                int x0 = (int)(cx - haloR), x1 = (int)(cx + haloR);
                int y0 = (int)(cy - haloR), y1 = (int)(cy + haloR);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dist = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                        if (dist > haloR) continue;
                        float core = 1f - dist / haloR;
                        float speckle = 0.62f + 0.38f * (float)rng.NextDouble();
                        if (dist < radius * 0.052f)
                            Blend(x, y, darkCrack, 0.94f);
                        else if (dist < radius * 0.11f)
                            Blend(x, y, brightLine, 0.82f * speckle);
                        else
                            Blend(x, y, frost, core * core * core * (shattered ? 0.82f : 0.58f) * speckle);
                    }

                // Crisp high-res radial spiderweb fracture rays with jagged kinks & forks
                int rays = shattered ? 22 : 13;
                var rayAngles = new float[rays];
                for (int r = 0; r < rays; r++)
                {
                    float ang = (r + (float)(rng.NextDouble() * 0.52 - 0.26)) * (Mathf.PI * 2f / rays);
                    rayAngles[r] = ang;
                    float len = radius * (0.48f + 0.66f * (float)rng.NextDouble());
                    float px = cx, py = cy;
                    int segs = 5;
                    for (int seg = 1; seg <= segs; seg++)
                    {
                        float f = seg / (float)segs;
                        float jitter = (float)(rng.NextDouble() * 0.15 - 0.075);
                        float nx = cx + Mathf.Cos(ang + jitter) * len * f;
                        float ny = cy + Mathf.Sin(ang + jitter) * len * f;
                        float w = Mathf.Lerp(shattered ? 2.5f : 2.0f, 0.85f, f);
                        DrawCrack(px, py, nx, ny, w, brightLine, 0.94f * (1f - 0.30f * f));
                        DrawCrack(px + 1.2f, py + 1.2f, nx + 1.2f, ny + 1.2f, w * 0.52f, darkCrack, 0.60f * (1f - 0.30f * f));
                        if (shattered && seg == 2 && r % 3 == 0)
                        {
                            float bAng = ang + (r % 2 == 0 ? 0.38f : -0.38f);
                            float bLen = len * 0.32f;
                            DrawCrack(nx, ny, nx + Mathf.Cos(bAng) * bLen, ny + Mathf.Sin(bAng) * bLen, 1.15f, brightLine, 0.72f);
                        }
                        px = nx; py = ny;
                    }
                }

                // Concentric spiderweb cross-fracture rings connecting adjacent rays
                int rings = shattered ? 5 : 3;
                for (int k = 1; k <= rings; k++)
                {
                    float rr = radius * (0.12f + 0.145f * k);
                    for (int r = 0; r < rays; r++)
                    {
                        if (rng.NextDouble() < 0.24) continue;
                        float a0 = rayAngles[r], a1 = rayAngles[(r + 1) % rays];
                        float r0 = rr * (0.90f + 0.20f * (float)rng.NextDouble());
                        float r1 = rr * (0.90f + 0.20f * (float)rng.NextDouble());
                        float rw = shattered ? 1.50f : 1.20f;
                        DrawCrack(cx + Mathf.Cos(a0) * r0, cy + Mathf.Sin(a0) * r0,
                                  cx + Mathf.Cos(a1) * r1, cy + Mathf.Sin(a1) * r1,
                                  rw, brightLine, 0.82f);
                        DrawCrack(cx + Mathf.Cos(a0) * r0 + 1f, cy + Mathf.Sin(a0) * r0 + 1f,
                                  cx + Mathf.Cos(a1) * r1 + 1f, cy + Mathf.Sin(a1) * r1 + 1f,
                                  rw * 0.5f, darkCrack, 0.42f);
                    }
                }
            }

            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = "MH47_Glass_" + tag,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Repeat,
                anisoLevel = 4,
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, false); tex.Compress(true); tex.Apply(false, true);

            var mat = new Material(baseGlass) { name = baseGlass.name + "_" + tag };
            mat.color = Color.white;
            mat.SetColor("_BaseColor", Color.white);
            mat.mainTexture = tex;
            mat.SetTexture("_BaseMap", tex);
            mat.SetFloat("_Smoothness", shattered ? 0.38f : 0.62f);
            return mat;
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
}
