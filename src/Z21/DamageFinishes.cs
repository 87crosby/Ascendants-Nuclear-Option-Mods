using System;
using UnityEngine;

namespace Z21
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

        // Build 3 progressive damage variants ([0]=Light/Scuffed, [1]=Heavy/Bullet-Riddled, [2]=Critical/Charred)
        // preserving each livery's UV artwork, stencils, and bort markings underneath.
        internal static Material[] Build(Material original, bool painted, StretchMap stretch)
        {
            var source = (Texture2D)original.mainTexture;
            int mip = painted && source.width > 1024 && source.mipmapCount > 1 ? 1 : 0;
            int width = Math.Max(1, source.width >> mip), height = Math.Max(1, source.height >> mip);
            var light = source.GetPixels32(mip);
            var heavy = (Color32[])light.Clone();
            var critical = (Color32[])light.Clone();

            if (painted)
            {
                new PaintBattleDamage(width, height, light, heavy, critical, stretch).Draw();
            }
            else
            {
                for (int i = 0; i < light.Length; i++)
                {
                    Color32 baseColor = light[i];
                    int max = Math.Max(baseColor.r, Math.Max(baseColor.g, baseColor.b));
                    int min = Math.Min(baseColor.r, Math.Min(baseColor.g, baseColor.b));
                    var exposed = max - min > 32 ? Primer : max < 73 ? new Color32(94, 95, 89, 255) : Soot;
                    light[i] = Mix(baseColor, exposed, .22f);
                    heavy[i] = Mix(light[i], Soot, .44f);
                    critical[i] = Mix(heavy[i], Char, .55f);
                }
            }

            var result = new[]
            {
                Make("Scuffed", light, .78f),
                Make("Heavy", heavy, .52f),
                Make("Charred", critical, .28f),
            };
            source.Apply(false, true);
            return result;

            Material Make(string state, Color32[] pixels, float gloss)
            {
                var texture = new Texture2D(width, height, TextureFormat.RGBA32, painted, false)
                {
                    name = source.name + "_" + state,
                    filterMode = source.filterMode,
                    wrapMode = source.wrapMode,
                    anisoLevel = source.anisoLevel,
                };
                texture.SetPixels32(pixels);
                texture.Apply(painted, true);
                var mat = new Material(original) { name = original.name + "_" + state };
                mat.mainTexture = texture;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", texture);
                foreach (var prop in new[] { "_Smoothness", "_Glossiness" })
                    if (mat.HasProperty(prop)) mat.SetFloat(prop, original.GetFloat(prop) * gloss);
                return mat;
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
            // Base tint matches Z-21 armored glass; slightly frostier when heavily shattered
            var baseCol = new Color32(46, 86, 98, (byte)(shattered ? 112 : 90));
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
                name = "Z21_Glass_" + tag,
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
            readonly StretchMap stretch;
            readonly System.Random random = new System.Random(2801);

            internal PaintBattleDamage(int width, int height, Color32[] light, Color32[] heavy, Color32[] critical, StretchMap stretch)
            {
                this.width = width;
                this.height = height;
                this.light = light;
                this.heavy = heavy;
                this.critical = critical;
                this.stretch = stretch;
            }

            internal void Draw()
            {
                // The side charts hold 279 px per metre at full size, so marks are drawn larger and fewer.
                float scale = width / 1024f * 1.25f;
                // 1) Distributed shrapnel scuffs, gouges, and hydraulic/oil streaks across all UV islands
                for (int i = 0; i < 150; i++)
                    ScuffCluster(random.Next(width), random.Next(height), scale * Between(9f, 26f), Between(-.42f, .42f));

                // 2) Crisp jagged 23mm-30mm cannon/shrapnel penetration holes with torn bright-alloy petals & dark soot tails
                for (int i = 0; i < 150; i++)
                    BulletImpact(random.Next(width), random.Next(height), scale * Between(2.2f, 5.8f), i % 3 == 0);

                // 3) Broad blast scorching & fire char patches for Heavy & Critical stages
                for (int i = 0; i < 72; i++)
                    ScorchBlast(random.Next(width), random.Next(height), scale * Between(22f, 58f));

                // 4) Global soot & thermal darkening on Critical stage so shattered/burnt parts read clearly at distance
                for (int i = 0; i < critical.Length; i++)
                {
                    heavy[i] = Mix(heavy[i], Rub, .12f);
                    critical[i] = Mix(critical[i], Char, .34f);
                }
            }

            float Between(float min, float max) => min + (float)random.NextDouble() * (max - min);

            // Charts of the port side (left, top, right, bottom at 4096 px, rows from the top). The tail
            // lies towards +X on these and towards -X everywhere else.
            static readonly int[] PortCharts =
            {
                16, 16, 4079, 725,       16, 2476, 886, 3335,     1796, 2476, 2640, 3335,
                3524, 2476, 4079, 2609,  3524, 2784, 3791, 2894,  3524, 2915, 4079, 3014
            };

            // Wing and stabilizer charts, upper and lower side: aft runs down the sheet.
            static readonly int[] PlanCharts = { 16, 3356, 1645, 4079, 1666, 3356, 2870, 4009 };

            bool Plan(float cx, float cy)
            {
                float x = cx * 4096f / width, row = 4096f - cy * 4096f / height;
                for (int i = 0; i < PlanCharts.Length; i += 4)
                    if (x >= PlanCharts[i] && x <= PlanCharts[i + 2] && row >= PlanCharts[i + 1] && row <= PlanCharts[i + 3]) return true;
                return false;
            }

            float Aft(float cx, float cy)
            {
                float x = cx * 4096f / width, row = 4096f - cy * 4096f / height;
                for (int i = 0; i < PortCharts.Length; i += 4)
                    if (x >= PortCharts[i] && x <= PortCharts[i + 2] && row >= PortCharts[i + 1] && row <= PortCharts[i + 3]) return 1f;
                return -1f;
            }

            void BulletImpact(float cx, float cy, float r, bool showInLight)
            {
                // The random numbers are drawn all the same, so every other mark keeps its place.
                bool steep = stretch.Touches(cx / width, cy / height, 1.6f * r / width, 1.6f * r / height);
                float aft = Aft(cx, cy);
                bool plan = Plan(cx, cy);
                float reachX = plan ? 2.4f : 3.6f, reachY = plan ? 3.6f : 2.4f;
                float p1 = Between(0f, Mathf.PI * 2f);
                float p2 = Between(0f, Mathf.PI * 2f);
                float p3 = Between(0f, Mathf.PI * 2f);
                float stretchX = Between(0.78f, 1.32f);
                float stretchY = 1f / stretchX;
                int x0 = Math.Max(0, (int)(cx - r * reachX)), x1 = Math.Min(width - 1, (int)(cx + r * reachX));
                int y0 = Math.Max(0, (int)(cy - r * reachY)), y1 = Math.Min(height - 1, (int)(cy + r * reachY));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = (x - cx) / r;
                        float dy = (y - cy) / r;
                        // Elongated soot streak trailing aft
                        float tail = 0.65f + (plan ? dy : -dx * aft), across = plan ? dx : dy;
                        float sootDist = tail * tail * 0.24f + across * across * 0.78f;
                        float sx = dx * stretchX, sy = dy * stretchY;
                        float dist2 = sx * sx + sy * sy;
                        int idx = y * width + x;

                        if (sootDist < 1.45f)
                        {
                            float s = (1f - sootDist / 1.45f) * Between(0.55f, 0.95f);
                            if (steep) continue;
                            heavy[idx] = Mix(heavy[idx], Soot, 0.56f * s);
                            critical[idx] = Mix(critical[idx], Char, 0.85f * s);
                        }
                        if (!steep && dist2 < 2.25f)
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
                float lobe = Between(0f, 6.3f), tongue = Between(0f, 6.3f);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = (x - cx) / radius;
                        float dy = (y - cy) / (radius * 0.78f);
                        float d2 = dx * dx + dy * dy;
                        if (d2 >= 1f) continue;
                        // Fire licks outwards in tongues and fades into the paint.
                        float angle = Mathf.Atan2(dy, dx);
                        float reach = .84f + .10f * Mathf.Sin(3f * angle + lobe) + .045f * Mathf.Sin(7f * angle + tongue);
                        d2 /= reach * reach;
                        if (d2 >= 1f) continue;
                        float burnt = Mathf.Clamp01((.70f - d2) / .60f);
                        burnt = burnt * burnt * (3f - 2f * burnt);
                        float fall = (1f - d2) * (1f - d2) * Between(0.65f, 1f);
                        int idx = y * width + x;
                        heavy[idx] = Mix(heavy[idx], Soot, 0.48f * fall);
                        critical[idx] = Mix(Mix(critical[idx], HeatTint, 0.42f * fall), Char, 0.88f * burnt * (.75f + .25f * fall));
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
                        if (stretch.At(x / (float)width, y / (float)height)) continue;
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
