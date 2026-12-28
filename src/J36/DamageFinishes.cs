using System;
using UnityEngine;

namespace J36
{
    internal static class DamageFinishes
    {
        static readonly Color32 Primer = new Color32(146, 138, 96, 255);
        static readonly Color32 BareEdge = new Color32(194, 200, 196, 255);
        static readonly Color32 HoleCore = new Color32(14, 15, 16, 255);
        static readonly Color32 Rub = new Color32(48, 46, 42, 255);
        static readonly Color32 Soot = new Color32(28, 27, 25, 255);
        static readonly Color32 Char = new Color32(18, 17, 16, 255);
        static readonly Color32 HeatTint = new Color32(84, 52, 34, 255);

        // Clean material plus three stages for hp under 82, 55 and 24 (Weathering picks them).
        // The colour of the damaged skin is drawn at 40 texels per metre. Panel lines, fasteners
        // and dents come from the full normal and gloss maps, which every stage shares.
        internal static Material[] Paint(Material clean, Texture2D colour)
        {
            int mip = 0; while (colour.width >> mip > 2048) mip++;
            int width = colour.width >> mip, height = colour.height >> mip;
            var light = colour.GetPixels32(mip);
            var heavy = (Color32[])light.Clone();
            var critical = (Color32[])light.Clone();
            new PaintBattleDamage(width, height, light, heavy, critical).Draw();
            var set = new[] { clean, null, null, null };
            for (int stage = 1; stage < 4; stage++)
            {
                var pixels = stage == 1 ? light : stage == 2 ? heavy : critical;
                OpenSkin(pixels, width, height, stage);
                var mat = set[stage] = Stage(clean, stage, pixels, width, height, colour);
                mat.SetFloat("_Smoothness", stage == 1 ? .82f : stage == 2 ? .58f : .34f);
                // Stock keyword set of jet_mechanical: the mapped set plus alpha test.
                mat.SetOverrideTag("RenderType", "TransparentCutout");
                mat.SetFloat("_AlphaClip", 1f); mat.SetFloat("_Cutoff", .5f); mat.EnableKeyword("_ALPHATEST_ON");
                mat.renderQueue = 2450;
            }
            return set;
        }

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

        static readonly string[] Severity = { "", "Scuffed", "Heavy", "Charred" };
        static Material Stage(Material clean, int stage, Color32[] pixels, int width, int height, Texture2D like, bool mips = true)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, mips, false)
            {
                name = clean.name + "_" + Severity[stage], filterMode = like.filterMode, anisoLevel = like.anisoLevel,
                wrapModeU = like.wrapModeU, wrapModeV = like.wrapModeV,
            };
            texture.SetPixels32(pixels); texture.Apply(mips, false);
            if (mips) texture.Compress(true);
            texture.Apply(false, true);
            var mat = new Material(clean) { name = clean.name + "_" + Severity[stage], mainTexture = texture };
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

        // A damaged finish can be shared between parts because the two wing
        // pairs have disjoint footprints in the upper metric UV chart.
        static void OpenSkin(Color32[] pixels, int width, int height, int severity)
        {
            const int factor = 1;
            if (width != 2048 || height != 1024)
                throw new InvalidOperationException("Unexpected J36 damage chart resolution");
            var spans = Tears.Spans;
            for (int i=0; i<spans.Length; i+=4)
            {
                if (spans[i]>severity) continue;
                for(int y=spans[i+1]; y<=spans[i+1]; y++)
                for(int x=spans[i+2]*factor; x<spans[i+3]*factor; x++)
                {
                    int p=y*width+x;
                    pixels[p]=new Color32(27,24,21,0);
                    for(int dy=-2*factor;dy<=2*factor;dy++)
                    for(int dx=-2*factor;dx<=2*factor;dx++)
                    {
                        int other=p+dy*width+dx;
                        if(pixels[other].a==0) continue;
                        int r2=dx*dx+dy*dy;
                        if(r2<=factor*factor)
                            pixels[other]=(other%7==0)?Primer:BareEdge;
                        else if(r2<=4*factor*factor)
                            pixels[other]=Mix(pixels[other],Soot,.27f);
                    }
                }
            }
        }

        // Build 2 progressive spiderweb bullet-impact armored glass materials (Cracked & Shattered)
        // mapped onto per-pane 0..1 UVs so cracks read sharply from BOTH cockpit and exterior views.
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
            // Retain the warm tint of the intact J36 canopy.
            var baseCol = new Color32(188, 136, 73, (byte)(shattered ? 112 : 90));
            for (int i = 0; i < pixels.Length; i++) pixels[i] = baseCol;

            var rng = new System.Random(shattered ? 52991 : 52417);
            var impacts = shattered
                ? new[] { (0.31f, 0.56f, 0.33f), (0.69f, 0.41f, 0.30f), (0.51f, 0.73f, 0.23f), (0.24f, 0.27f, 0.20f) }
                : new[] { (0.36f, 0.58f, 0.25f), (0.71f, 0.36f, 0.18f) };

            void Blend(int x, int y, Color32 col, float w)
            {
                if (x < 0 || x >= S || y < 0 || y >= S || w <= 0f) return;
                int idx = y * S + x;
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
                int x0 = Math.Max(0, (int)(cx - haloR)), x1 = Math.Min(S - 1, (int)(cx + haloR));
                int y0 = Math.Max(0, (int)(cy - haloR)), y1 = Math.Min(S - 1, (int)(cy + haloR));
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
                name = "J36_Glass_" + tag,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 4,
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);

            var mat = new Material(baseGlass) { name = baseGlass.name + "_" + tag };
            mat.color = Color.white;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            mat.mainTexture = tex;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            foreach (var prop in new[] { "_Smoothness", "_Glossiness" })
                if (mat.HasProperty(prop)) mat.SetFloat(prop, shattered ? 0.38f : 0.62f);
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

        sealed class PaintBattleDamage
        {
            readonly int width, height;
            readonly Color32[] light, heavy, critical;
            readonly System.Random random = new System.Random(2801);

            internal PaintBattleDamage(int width, int height, Color32[] light, Color32[] heavy, Color32[] critical)
            {
                this.width = width;
                this.height = height;
                this.light = light;
                this.heavy = heavy;
                this.critical = critical;
            }

            internal void Draw()
            {
                float scale = width / 1024f;
                // 1) Distributed shrapnel scuffs, gouges, and hydraulic/oil streaks across all UV islands
                for (int i = 0; i < 130; i++)
                    ScuffCluster(random.Next(width), random.Next(height), scale * Between(9f, 26f), Between(-.42f, .42f));

                // 2) Crisp jagged 23mm-30mm cannon/shrapnel penetration holes with torn bright-alloy petals & dark soot tails
                for (int i = 0; i < 125; i++)
                    BulletImpact(random.Next(width), random.Next(height), scale * Between(2.2f, 5.8f), i % 3 == 0);

                // 3) Broad blast scorching & fire char patches for Heavy & Critical stages
                for (int i = 0; i < 58; i++)
                    ScorchBlast(random.Next(width), random.Next(height), scale * Between(22f, 58f));

                // 4) Global soot & thermal darkening on Critical stage so shattered/burnt parts read clearly at distance
                for (int i = 0; i < critical.Length; i++)
                {
                    heavy[i] = Mix(heavy[i], Rub, .12f);
                    critical[i] = Mix(critical[i], Char, .34f);
                }
            }

            float Between(float min, float max) => min + (float)random.NextDouble() * (max - min);

            void BulletImpact(float cx, float cy, float r, bool showInLight)
            {
                float p1 = Between(0f, Mathf.PI * 2f);
                float p2 = Between(0f, Mathf.PI * 2f);
                float p3 = Between(0f, Mathf.PI * 2f);
                float stretchX = Between(0.78f, 1.32f);
                float stretchY = 1f / stretchX;
                int x0 = Math.Max(0, (int)(cx - r * 2.4f)), x1 = Math.Min(width - 1, (int)(cx + r * 2.4f));
                int y0 = Math.Max(0, (int)(cy - r * 3.6f)), y1 = Math.Min(height - 1, (int)(cy + r * 2.4f));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = (x - cx) / r;
                        float dy = (y - cy) / r;
                        // Elongated soot streak trailing aft (toward lower rows on both sheets)
                        float sootDist = (dy + 0.65f) * (dy + 0.65f) * 0.24f + dx * dx * 0.78f;
                        float sx = dx * stretchX, sy = dy * stretchY;
                        float dist2 = sx * sx + sy * sy;
                        int idx = y * width + x;

                        if (sootDist < 1.45f)
                        {
                            float s = (1f - sootDist / 1.45f) * Between(0.55f, 0.95f);
                            heavy[idx] = Mix(heavy[idx], Soot, 0.56f * s);
                            critical[idx] = Mix(critical[idx], Char, 0.85f * s);
                        }
                        if (dist2 < 2.25f)
                        {
                            // Angularly jagged torn-metal petal profile so impacts read as authentic shell tears, not round dots
                            float ang = Mathf.Atan2(sy, sx);
                            float jag = 1f
                                + 0.24f * Mathf.Sin(ang * 5f + p1)
                                + 0.16f * Mathf.Cos(ang * 7f - p2)
                                + 0.10f * Mathf.Sin(ang * 11f + p3);
                            float d = Mathf.Sqrt(dist2) / Mathf.Max(0.45f, jag);
                            if (d < 0.44f)
                            {
                                if (showInLight) light[idx] = Mix(light[idx], HoleCore, 0.78f);
                                heavy[idx] = Mix(heavy[idx], HoleCore, 0.96f);
                                critical[idx] = Mix(critical[idx], HoleCore, 0.99f);
                            }
                            else if (d < 0.82f)
                            {
                                float rim = 1f - Mathf.Abs(d - 0.60f) / 0.24f;
                                if (showInLight) light[idx] = Mix(light[idx], BareEdge, 0.60f * rim);
                                heavy[idx] = Mix(heavy[idx], BareEdge, 0.90f * rim);
                                critical[idx] = Mix(critical[idx], BareEdge, 0.78f * rim);
                            }
                            else if (d < 1.28f)
                            {
                                float halo = 1f - (d - 0.82f) / 0.46f;
                                if (showInLight) light[idx] = Mix(light[idx], Primer, 0.45f * halo);
                                heavy[idx] = Mix(heavy[idx], Primer, 0.68f * halo);
                                critical[idx] = Mix(critical[idx], HeatTint, 0.52f * halo);
                            }
                        }
                    }
            }

            void ScorchBlast(float cx, float cy, float radius)
            {
                int x0 = Math.Max(0, (int)(cx - radius)), x1 = Math.Min(width - 1, (int)(cx + radius));
                int y0 = Math.Max(0, (int)(cy - radius * 0.8f)), y1 = Math.Min(height - 1, (int)(cy + radius * 0.8f));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = (x - cx) / radius;
                        float dy = (y - cy) / (radius * 0.78f);
                        float d2 = dx * dx + dy * dy;
                        if (d2 >= 1f) continue;
                        float fall = (1f - d2) * (1f - d2) * Between(0.65f, 1f);
                        int idx = y * width + x;
                        heavy[idx] = Mix(heavy[idx], Soot, 0.48f * fall);
                        critical[idx] = Mix(critical[idx], d2 < 0.25f ? Char : HeatTint, (d2 < 0.25f ? 0.88f : 0.62f) * fall);
                    }
            }

            void ScuffCluster(float cx, float cy, float radius, float slope)
            {
                int x0 = Math.Max(0, (int)(cx - radius * 1.6f)), x1 = Math.Min(width - 1, (int)(cx + radius * 1.6f));
                int y0 = Math.Max(0, (int)(cy - radius * 1.3f)), y1 = Math.Min(height - 1, (int)(cy + radius * 1.3f));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = (x - cx) / radius, dy = (y - cy) / radius - slope * dx;
                        float core = Math.Max(0f, 1f - dx * dx - 4.4f * dy * dy);
                        float halo = Math.Max(0f, 1f - .55f * dx * dx - 2.6f * dy * dy);
                        if (halo == 0f) continue;
                        float grain = Between(.55f, 1f);
                        int i = y * width + x;
                        light[i] = Mix(light[i], Rub, .48f * core * grain);
                        heavy[i] = Mix(heavy[i], Soot, .76f * halo * grain);
                        critical[i] = Mix(critical[i], Char, .90f * halo * grain);
                    }
                int strokes = random.Next(4, 9);
                for (int s = 0; s < strokes; s++)
                {
                    float x0s = cx + radius * Between(-.78f, -.15f), y0s = cy + radius * Between(-.32f, .32f);
                    float length = radius * Between(.46f, 1.55f), rise = slope + Between(-.14f, .14f);
                    float bow = Between(-1.4f, 1.4f);
                    for (int j = 0; j <= length; j++)
                    {
                        float t = j / length;
                        int x = (int)(x0s + j), y = (int)(y0s + rise * j + bow * (4f * t * (1f - t)));
                        if (x < 0 || x >= width || y < 1 || y >= height - 1 || random.Next(13) == 0) continue;
                        int i = y * width + x;
                        float fade = Math.Min(1f, 6f * Math.Min(t, 1f - t)) * Between(.63f, 1f);
                        Color32 chip = (s % 3 == 0 && t > .24f && t < .74f) ? BareEdge : Primer;
                        light[i] = Mix(light[i], chip, .72f * fade);
                        heavy[i] = Mix(heavy[i], chip, .95f * fade);
                        heavy[i - width] = Mix(heavy[i - width], Primer, .50f * fade);
                        critical[i] = Mix(critical[i], BareEdge, .82f * fade);
                    }
                }
            }
        }
    }
}
