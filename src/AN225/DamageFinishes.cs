using System;
using UnityEngine;

namespace AN225
{
    internal static class DamageFinishes
    {
        static readonly Color32 BareEdge = new Color32(194, 200, 196, 255);
        static readonly Color32 Soot = new Color32(28, 27, 25, 255);
        static readonly Color32 Char = new Color32(18, 17, 16, 255);
        static readonly Color32 HeatTint = new Color32(84, 52, 34, 255);

        // Clean material plus three stages for hp under 82, 55 and 24 (Weathering picks them).
        // The native skin route needs none of the paint stages: there the shader does the same sum per part.
        static readonly float[] Loss = { .22f, .50f, .86f };

        /// <summary>Outside skin on URP Lit. Same law and same painted damage map as the game's AircraftSkin shader:
        /// colour x lerp(1, dmg, d), open where lerp(.52, dmg.a, d) is under .5, gloss falls with d.</summary>
        internal static Material[] Paint(Material clean, Texture2D colour, Texture2D damage, Texture2D dents)
        {
            if (colour.width != damage.width || colour.height != damage.height) throw new InvalidOperationException("An-225 paint and damage maps differ in size");
            int mip = 0; while (colour.width >> mip > 2048) mip++;
            var ink = colour.GetPixels32(mip); var hit = damage.GetPixels32(mip);
            var set = new[] { clean, null, null, null };
            var pixels = new Color32[ink.Length];
            for (int stage = 1; stage < 4; stage++)
            {
                float d = Loss[stage - 1];
                for (int i = 0; i < pixels.Length; i++)
                {
                    Color32 c = ink[i], h = hit[i];
                    float open = .52f + (h.a / 255f - .52f) * d;
                    pixels[i] = new Color32(Fade(c.r, h.r, d), Fade(c.g, h.g, d), Fade(c.b, h.b, d), (byte)(255f * Mathf.Clamp01((open - .5f) * 12f + .5f)));
                }
                var mat = set[stage] = Stage(clean, stage, pixels, colour.width >> mip, colour.height >> mip, colour);
                mat.SetFloat("_Smoothness", 1f - .55f * d);
                if (stage > 1) mat.SetTexture("_BumpMap", dents);
                // Stock keyword set of jet_mechanical: the mapped set plus alpha test.
                mat.SetOverrideTag("RenderType", "TransparentCutout");
                mat.SetFloat("_AlphaClip", 1f); mat.SetFloat("_Cutoff", .5f); mat.EnableKeyword("_ALPHATEST_ON");
                mat.renderQueue = 2450;
            }
            return set;
        }
        static byte Fade(byte c, byte h, float d) => (byte)(c * (1f + (h / 255f - 1f) * d));

        /// <summary>Structure, wells, bays, engines and gear: soot, heat tint and bared metal over the trim sheet.
        /// The sheet repeats along U, so the pattern does too.</summary>
        internal static Material[] Hardware(Material clean, Texture2D sheet)
        {
            int mip = 0; while (sheet.width >> mip > 1024) mip++;
            int width = sheet.width >> mip, height = sheet.height >> mip;
            var metal = sheet.GetPixels32(mip);
            var broad = Cloud(4, 71003); var fine = Cloud(32, 71011);
            var set = new[] { clean, null, null, null };
            var pixels = new Color32[metal.Length];
            for (int stage = 1; stage < 4; stage++)
            {
                float ground = stage == 1 ? .06f : stage == 2 ? .22f : .46f, reach = stage == 1 ? .30f : stage == 2 ? .52f : .46f;
                var dark = stage == 3 ? Char : Soot;
                for (int y = 0, i = 0; y < height; y++)
                    for (int x = 0; x < width; x++, i++)
                    {
                        int a = (x * 256 / width & 255) + (y * 256 / height & 255) * 256;
                        int b = (x * 1024 / width & 255) + (y * 1024 / height & 255) * 256;
                        float smoke = Mathf.Clamp01((broad[a] * .7f + broad[b] * .3f - .30f) * 2.3f), grit = fine[b];
                        var c = Mix(metal[i], dark, ground + reach * smoke);
                        if (stage > 1 && smoke > .25f && smoke < .55f) c = Mix(c, HeatTint, .20f * stage * (grit - .2f));
                        if (grit > .80f && smoke < .6f) c = Mix(c, BareEdge, (grit - .80f) * (stage == 1 ? 1.6f : 2.4f));
                        pixels[i] = c;
                    }
                var mat = set[stage] = Stage(clean, stage, pixels, width, height, sheet);
                mat.SetFloat("_Smoothness", stage == 1 ? .82f : stage == 2 ? .55f : .30f);
            }
            return set;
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
                var mat = set[stage] = Stage(clean, stage, pixels, sheet.width, sheet.height, sheet, false);
                mat.SetColor("_EmissionColor", clean.GetColor("_EmissionColor") * Backlight[stage]);
                mat.SetFloat("_Smoothness", clean.GetFloat("_Smoothness") * (1f - .25f * stage));
            }
            sheet.Apply(false, true);
            return set;
        }

        /// <summary>Polished metal: soot over the colour, and the mirror goes blind.</summary>
        internal static Material[] Polished(Material clean)
        {
            var sheet = (Texture2D)clean.mainTexture;
            var ink = sheet.GetPixels32();
            var set = new[] { clean, null, null, null };
            for (int stage = 1; stage < 4; stage++)
            {
                float soot = stage == 1 ? .20f : stage == 2 ? .48f : .76f;
                var dark = stage == 3 ? Char : Soot;
                var mat = set[stage] = Stage(clean, stage, Array.ConvertAll(ink, c => Mix(c, dark, soot)), sheet.width, sheet.height, sheet, false);
                mat.SetFloat("_Smoothness", stage == 1 ? .82f : stage == 2 ? .55f : .30f);
            }
            return set;
        }

        /// <summary>The same swatches with the full, constant light of a warning lamp.</summary>
        internal static Material[] Lenses(Material[] swatches, Texture2D glow, Color level)
        {
            var set = new Material[swatches.Length];
            for (int stage = 0; stage < set.Length; stage++)
            {
                set[stage] = new Material(swatches[stage]) { name = "AN225_Lamps_" + stage };
                set[stage].SetTexture("_EmissionMap", glow); set[stage].SetColor("_EmissionColor", level * Backlight[stage]);
            }
            return set;
        }

        static Material Stage(Material clean, int stage, Color32[] pixels, int width, int height, Texture2D like, bool mips = true)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, mips, false)
            {
                name = clean.name + "_" + stage, filterMode = like.filterMode, anisoLevel = like.anisoLevel,
                wrapModeU = like.wrapModeU, wrapModeV = like.wrapModeV,
            };
            texture.SetPixels32(pixels); texture.Apply(mips, false);
            if (mips) texture.Compress(true);
            texture.Apply(false, true);
            var mat = new Material(clean) { name = clean.name + "_" + stage, mainTexture = texture };
            mat.SetTexture("_BaseMap", texture);
            return mat;
        }

        // 256 x 256 value noise in 0..1, three octaves, wraps on both axes. cells = lattice cells along one side.
        static float[] Cloud(int cells, int seed)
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
        // that show from both sides. The pattern repeats: Model.GlassMap lays it over the panes at 1.6 m per tile.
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
            // Grey laminate, a little lighter than the intact pane.
            var baseCol = new Color32(108, 120, 126, (byte)(shattered ? 104 : 74));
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
                name = "AN225_Glass_" + tag,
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
