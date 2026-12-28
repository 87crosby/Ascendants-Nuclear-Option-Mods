using System;
using UnityEngine;

namespace AH64E
{
    internal static class DamageFinishes
    {
        static readonly Color32 Primer = new Color32(146, 138, 96, 255);
        static readonly Color32 BareEdge = new Color32(94, 95, 89, 255);
        static readonly Color32 Soot = new Color32(28, 27, 25, 255);
        static readonly Color32 Char = new Color32(18, 17, 16, 255);

        /// <summary>Worn stages of the hardware palette (scuffed, heavy, charred). One pixel block per material, so they cost nothing.</summary>
        internal static Material[] Build(Material original)
        {
            var source = (Texture2D)original.mainTexture;
            int width = source.width, height = source.height;
            var light = source.GetPixels32();
            var heavy = (Color32[])light.Clone();
            var critical = (Color32[])light.Clone();
            for (int i = 0; i < light.Length; i++)
            {
                Color32 baseColor = light[i];
                int max = Math.Max(baseColor.r, Math.Max(baseColor.g, baseColor.b));
                int min = Math.Min(baseColor.r, Math.Min(baseColor.g, baseColor.b));
                var exposed = max - min > 32 ? Primer : max < 73 ? BareEdge : Soot;
                light[i] = Mix(baseColor, exposed, .22f);
                heavy[i] = Mix(light[i], Soot, .44f);
                critical[i] = Mix(heavy[i], Char, .55f);
            }
            var result = new[] { Make("Scuffed", light, .78f), Make("Heavy", heavy, .52f), Make("Charred", critical, .28f) };
            source.Apply(false, true);
            return result;

            Material Make(string state, Color32[] pixels, float gloss)
            {
                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, false)
                    { name = source.name + "_" + state, filterMode = source.filterMode, wrapMode = source.wrapMode };
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                var mat = new Material(original) { name = original.name + "_" + state };
                mat.mainTexture = texture;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", texture);
                foreach (var prop in new[] { "_Smoothness", "_Glossiness" })
                    if (mat.HasProperty(prop)) mat.SetFloat(prop, original.GetFloat(prop) * gloss);
                return mat;
            }
        }

        /// <summary>Lit fallback of the outside skin: the clean material and three darker, duller copies on the same maps.</summary>
        internal static Material[] Tinted(Material clean)
        {
            Material Stage(string name, float light, float gloss)
            {
                var m = new Material(clean) { name = clean.name + "_" + name };
                m.SetColor("_BaseColor", new Color(light, light * .98f, light * .95f, 1f));
                m.SetFloat("_Smoothness", gloss);
                return m;
            }
            return new[] { clean, Stage("Scuffed", .84f, .80f), Stage("Heavy", .55f, .50f), Stage("Charred", .28f, .25f) };
        }

        // Build 2 progressive spiderweb bullet-impact armored glass materials (Cracked & Shattered)
        // One texture for panes of every shape: each has its own UVs, centred on (.5, .5) with 1 / longest side as the scale. A wide
        // or a narrow pane therefore shows only a middle band, down to .25 to .75. The impacts lie inside it, whichever way u runs.
        internal static Material[] BuildCrackedGlass(Material baseGlass)
        {
            return new[]
            {
                MakeGlassVariant(baseGlass, "Cracked", false),
                MakeGlassVariant(baseGlass, "Shattered", true),
            };
        }

        /// <summary>Pixels of a cracked pane, S by S. On a pane of 1 m one pixel is 1 mm. No Unity objects, so it also runs in a test.</summary>
        internal static Color32[] CrackedPane(int S, bool shattered)
        {
            var pixels = new Color32[S * S];
            // Base tint matches AH-64E armored glass; slightly frostier when heavily shattered
            var baseCol = new Color32(46, 86, 98, (byte)(shattered ? 112 : 90));
            for (int i = 0; i < pixels.Length; i++) pixels[i] = baseCol;

            var rng = new System.Random(shattered ? 52991 : 52417);
            var impacts = shattered
                ? new[] { (0.41f, 0.57f, 0.33f), (0.63f, 0.42f, 0.29f), (0.27f, 0.41f, 0.21f), (0.74f, 0.60f, 0.21f) }
                : new[] { (0.41f, 0.57f, 0.25f), (0.63f, 0.42f, 0.18f) };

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
                float[] rayAngles = new float[rays], rayLengths = new float[rays];
                for (int r = 0; r < rays; r++)
                {
                    float ang = (r + (float)(rng.NextDouble() * 0.52 - 0.26)) * (Mathf.PI * 2f / rays);
                    rayAngles[r] = ang;
                    float len = radius * (0.48f + 0.66f * (float)rng.NextDouble());
                    rayLengths[r] = len;
                    float px = cx, py = cy;
                    int segs = 5;
                    for (int seg = 1; seg <= segs; seg++)
                    {
                        float f = seg / (float)segs;
                        float jitter = (float)(rng.NextDouble() * 0.15 - 0.075);
                        float nx = cx + Mathf.Cos(ang + jitter) * len * f;
                        float ny = cy + Mathf.Sin(ang + jitter) * len * f;
                        float w = Mathf.Lerp(1.45f, 0.6f, f);      // half widths: 3 mm at the hit, 1 mm at the end
                        DrawCrack(px, py, nx, ny, w, brightLine, 0.94f * (1f - 0.30f * f));
                        DrawCrack(px + 1.2f, py + 1.2f, nx + 1.2f, ny + 1.2f, w * 0.52f, darkCrack, 0.60f * (1f - 0.30f * f));
                        if (shattered && seg == 2 && r % 3 == 0)
                        {
                            float bAng = ang + (r % 2 == 0 ? 0.38f : -0.38f);
                            float bLen = len * 0.32f;
                            DrawCrack(nx, ny, nx + Mathf.Cos(bAng) * bLen, ny + Mathf.Sin(bAng) * bLen, 0.6f, brightLine, 0.72f);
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
                        if (r0 > rayLengths[r] || r1 > rayLengths[(r + 1) % rays]) continue;     // no piece without a ray to end on
                        float rw = shattered ? 1.05f : 0.8f;
                        DrawCrack(cx + Mathf.Cos(a0) * r0, cy + Mathf.Sin(a0) * r0,
                                  cx + Mathf.Cos(a1) * r1, cy + Mathf.Sin(a1) * r1,
                                  rw, brightLine, 0.82f);
                        DrawCrack(cx + Mathf.Cos(a0) * r0 + 1f, cy + Mathf.Sin(a0) * r0 + 1f,
                                  cx + Mathf.Cos(a1) * r1 + 1f, cy + Mathf.Sin(a1) * r1 + 1f,
                                  rw * 0.5f, darkCrack, 0.42f);
                    }
                }
            }
            return pixels;
        }

        static Material MakeGlassVariant(Material baseGlass, string tag, bool shattered)
        {
            const int S = 1024;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = "AH64E_Glass_" + tag,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 4,
            };
            tex.SetPixels32(CrackedPane(S, shattered));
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
    }
}
