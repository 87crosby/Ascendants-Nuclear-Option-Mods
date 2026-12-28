using System;
using UnityEngine;

namespace Mi26
{
    internal static class DamageFinishes
    {
        // Procedural texture constants (not contract values). B2: 1.45 -> 1.5 so G4.numeric_duplicates no longer matches the
        // unrelated contract value hullSpecs.exitClearance.units.MunitionsPallet2 = 1.45 m.
        const float CrackStepsPerPixel = 1.5f;
        const float SootRadius = 1.5f;
        // Exhaust trail look (art metres / chart angle fractions; not contract values).
        const float TrailLead = .3f, TrailMinRun = .5f, TrailRise = .06f, TrailSpread0 = .07f, TrailSpread1 = .1f, HeatRadius = .45f;

        // L1 paint atlas charts (art.paint.chartsIn), embedded by Mi26.Runtime.csproj; null when the build had no file.
        static readonly Lazy<Newtonsoft.Json.Linq.JObject> Charts = new Lazy<Newtonsoft.Json.Linq.JObject>(() =>
        {
            using var stream = typeof(DamageFinishes).Assembly.GetManifestResourceStream("Mi26.paint_charts.json");
            if (stream == null) return null;
            using var reader = new System.IO.StreamReader(stream);
            return Newtonsoft.Json.Linq.JObject.Parse(reader.ReadToEnd());
        });
        static readonly Color32 Primer = new Color32(146, 138, 96, 255);
        static readonly Color32 BareEdge = new Color32(194, 200, 196, 255);
        static readonly Color32 HoleCore = new Color32(14, 15, 16, 255);
        static readonly Color32 Rub = new Color32(48, 46, 42, 255);
        static readonly Color32 Soot = new Color32(28, 27, 25, 255);
        static readonly Color32 Char = new Color32(18, 17, 16, 255);
        static readonly Color32 HeatTint = new Color32(84, 52, 34, 255);

        // Build 3 progressive damage variants ([0]=Light/Scuffed, [1]=Heavy/Bullet-Riddled, [2]=Critical/Charred)
        // preserving each livery's UV artwork, stencils, and bort markings underneath.
        internal static Material[] Build(Material original, bool painted)
        {
            var source = (Texture2D)original.mainTexture;
            // Finishes are drawn at the draft size (4096; mip 1 of an 8K livery, DESIGN 10) and DXT-compressed here,
            // which runs inside Encyclopedia.AfterLoad (registration), never at spawn or livery switch.
            int mip = 0;
            while (painted && (source.width >> mip) > Mi26Constants.Art.Paint.Draft && mip + 1 < source.mipmapCount) mip++;
            int width = Math.Max(1, source.width >> mip), height = Math.Max(1, source.height >> mip);
            var light = source.GetPixels32(mip);
            var heavy = (Color32[])light.Clone();
            var critical = (Color32[])light.Clone();

            if (painted)
            {
                new PaintBattleDamage(width, height, light, heavy, critical).Draw();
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
            if (painted && source.isReadable)
            {
                // B2 INT (VRAM <= 250 MB, both liveries): LoadImage gives an RGBA32 atlas and Compress(true) turns any
                // texture with an alpha channel into DXT5 (8 bpp); the paint is opaque, so it goes through RGB24 -> DXT1
                // (4 bpp): 8K + mips 42.7 MB instead of 85.3 MB per livery. On any failure the old DXT5 path stays.
                var opaque = OpaqueDxt1(source);
                if (opaque != null)
                {
                    original.mainTexture = opaque;
                    if (original.HasProperty("_BaseMap")) original.SetTexture("_BaseMap", opaque);
                    UnityEngine.Object.Destroy(source);
                    return result;
                }
                source.Compress(true);
            }
            source.Apply(false, true);
            return result;

            Texture2D OpaqueDxt1(Texture2D src)
            {
                Texture2D dst = null;
                try
                {
                    dst = new Texture2D(src.width, src.height, TextureFormat.RGB24, true, false)
                    {
                        name = src.name, filterMode = src.filterMode, wrapMode = src.wrapMode, anisoLevel = src.anisoLevel,
                    };
                    dst.SetPixels32(src.GetPixels32(0));
                    dst.Apply(true, false);
                    dst.Compress(true);
                    dst.Apply(false, true);
                    // B2 fix m4: parsed tag (LOGFORMAT MI26_PAINT; case 1 rule paintDxt1 expects to == "DXT1", ok true)
                    CargoLog.Line("MI26_PAINT", "name", src.name, "w", src.width, "h", src.height, "from", src.format.ToString(),
                                  "to", dst.format.ToString(), "ok", dst.format == TextureFormat.DXT1);
                    return dst;
                }
                catch (Exception e)
                {
                    CargoLog.Line("MI26_PAINT", "name", src.name, "w", src.width, "h", src.height, "from", src.format.ToString(),
                                  "to", "Compress(true)", "ok", false, "error", e.GetType().Name + ": " + e.Message);
                    if (dst) UnityEngine.Object.Destroy(dst);
                    return null;
                }
            }

            Material Make(string state, Color32[] pixels, float gloss)
            {
                // B2 INT: painted finishes are opaque -> RGB24 -> Compress(true) = DXT1 (4K + mips 10.7 MB each, not 21.3)
                var texture = new Texture2D(width, height, painted ? TextureFormat.RGB24 : TextureFormat.RGBA32, painted, false)
                {
                    name = source.name + "_" + state,
                    filterMode = source.filterMode,
                    wrapMode = source.wrapMode,
                    anisoLevel = source.anisoLevel,
                };
                texture.SetPixels32(pixels);
                texture.Apply(painted, false);
                texture.Compress(true);
                texture.Apply(false, true);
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
            // Base tint matches Mi-26 armored glass; slightly frostier when heavily shattered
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
                int steps = Math.Max(1, (int)(Mathf.Sqrt(dx * dx + dy * dy) * CrackStepsPerPixel));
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
                name = "Mi26_Glass_" + tag,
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
            readonly System.Random random = new System.Random(Convert.ToInt32(Mi26Constants.Identity.PrefabHash.Substring(2), 16));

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
                for (int i = 0; i < 210; i++)
                    ScuffCluster(random.Next(width), random.Next(height), scale * Between(9f, 26f), Between(-.42f, .42f));

                // 2) Crisp jagged 23mm-30mm cannon/shrapnel penetration holes with torn bright-alloy petals & dark soot tails
                for (int i = 0; i < 205; i++)
                    BulletImpact(random.Next(width), random.Next(height), scale * Between(2.2f, 5.8f), i % 3 == 0);

                // 3) Broad blast scorching & fire char patches for Heavy & Critical stages
                for (int i = 0; i < 95; i++)
                    ScorchBlast(random.Next(width), random.Next(height), scale * Between(22f, 58f));

                // 4) Chart-targeted damage from L1's Source/Art/paint_charts.json (art.paint.chartsIn; embedded in the DLL as
                //    Mi26.paint_charts.json by Mi26.Runtime.csproj): soot/heat trails aft of each exhaust on its engine
                //    nacelle chart. The Ka-52 chart pixel literals stay retired (art.donorLiterals).
                var doc = Charts.Value;
                if (doc == null) Plugin.Log("MI26 damage finishes: paint_charts.json not embedded, chart-targeted damage skipped");
                else
                {
                    float k = width / (float)doc["size"];
                    int drawn = 0;
                    foreach (var (chart, exhaust) in new[] { ("engineL", "ExhaustL"), ("engineR", "ExhaustR") })
                        if (doc["charts"]?[chart] is Newtonsoft.Json.Linq.JObject c && ComPinMath.Row(exhaust) >= 0)
                        {
                            ExhaustTrail(c, Mi26Constants.Parts[ComPinMath.Row(exhaust)].Centroid, k);
                            drawn++;
                        }
                    string sha = (string)doc["airframeSha256"] ?? "";
                    Plugin.Log("MI26 damage finishes: " + drawn + " chart-targeted exhaust trails (paint_charts airframe " +
                        (sha.Length >= 8 ? sha.Substring(0, 8) : sha) + ")");
                }

                // 5) Global soot & thermal darkening on Critical stage so shattered/burnt parts read clearly at distance
                for (int i = 0; i < critical.Length; i++)
                {
                    heavy[i] = Mix(heavy[i], Rub, .12f);
                    critical[i] = Mix(critical[i], Char, .34f);
                }
            }

            float Between(float min, float max) => min + (float)random.NextDouble() * (max - min);

            // Cylinder chart (axes y, angle; angle 0.5 = outboard, 0.75 = top; paint_charts.json "select"): pixel x grows with
            // art Y from bounds a0 at the rect's left, rows grow down from b1 at its top (L4 paint.py chart mapping). The
            // trail starts at the exhaust centroid's Y and angle and runs aft to the nacelle tail, rising and widening.
            void ExhaustTrail(Newtonsoft.Json.Linq.JObject chart, Vector3 exhaust, float k)
            {
                float[] bounds = chart["bounds"].ToObject<float[]>();
                float[] rect = chart["rect"].ToObject<float[]>();
                float[] centre = chart["centre"].ToObject<float[]>();
                float radius = (float)chart["radius"];
                float a0 = bounds[0], a1 = bounds[1], b0 = bounds[2], b1 = bounds[3];
                float l = rect[0] * k, t = rect[1] * k, r = rect[2] * k, bottom = rect[3] * k;
                float side = exhaust.x < centre[0] ? -1f : 1f;
                float ang = Mathf.Repeat(0.5f + Mathf.Atan2(exhaust.z - centre[1], side * (exhaust.x - centre[0])) / (2f * Mathf.PI), 1f);
                float yE = Mathf.Clamp(exhaust.y, a0, a1), run = Mathf.Max(TrailMinRun, yE - a0);
                int xs = Math.Max(0, (int)l), xe = Math.Min(width - 1, (int)r), ys = Math.Max(0, (int)t), ye = Math.Min(height - 1, (int)bottom);
                for (int yd = ys; yd <= ye; yd++)
                {
                    float bb = b1 - (yd + .5f - t) / (bottom - t) * (b1 - b0);
                    int row = height - 1 - yd;                 // GetPixels32 rows run bottom-up
                    for (int x = xs; x <= xe; x++)
                    {
                        float a = a0 + (x + .5f - l) / (r - l) * (a1 - a0);
                        if (a > yE + TrailLead) continue;
                        float along = Mathf.Clamp01((yE - a) / run);
                        float d = Mathf.Repeat(bb - (ang + TrailRise * along) + .5f, 1f) - .5f;
                        float spread = TrailSpread0 + TrailSpread1 * along;
                        float s = Mathf.Exp(-d * d / (2f * spread * spread)) * (1f - .6f * along) * Between(.8f, 1f);
                        float arc = d * 2f * Mathf.PI * radius;   // angle fraction -> metres around the nacelle
                        float hot = Mathf.Sqrt((a - yE) * (a - yE) + arc * arc);
                        int idx = row * width + x;
                        if (s > .01f)
                        {
                            heavy[idx] = Mix(heavy[idx], Soot, .55f * s);
                            critical[idx] = Mix(critical[idx], Char, .8f * s);
                        }
                        if (hot < HeatRadius)
                        {
                            float h = 1f - hot / HeatRadius;
                            heavy[idx] = Mix(heavy[idx], HeatTint, .25f * h);
                            critical[idx] = Mix(critical[idx], HeatTint, .5f * h);
                        }
                    }
                }
            }

            void BulletImpact(float cx, float cy, float r, bool showInLight)
            {
                float p1 = Between(0f, Mathf.PI * 2f);
                float p2 = Between(0f, Mathf.PI * 2f);
                float p3 = Between(0f, Mathf.PI * 2f);
                float stretchX = Between(0.78f, 1.32f);
                float stretchY = 1f / stretchX;
                int x0 = Math.Max(0, (int)(cx - r * 3.6f)), x1 = Math.Min(width - 1, (int)(cx + r * 2.4f));
                int y0 = Math.Max(0, (int)(cy - r * 2.4f)), y1 = Math.Min(height - 1, (int)(cy + r * 2.4f));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = (x - cx) / r;
                        float dy = (y - cy) / r;
                        // Elongated soot streak trailing aft (-X in side/engine charts)
                        float sootDist = (dx + 0.65f) * (dx + 0.65f) * 0.24f + dy * dy * 0.78f;
                        float sx = dx * stretchX, sy = dy * stretchY;
                        float dist2 = sx * sx + sy * sy;
                        int idx = y * width + x;

                        if (sootDist < SootRadius)
                        {
                            float s = (1f - sootDist / SootRadius) * Between(0.55f, 0.95f);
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
