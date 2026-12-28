// Unity-independent samples used by the renderer and the offline projection check.
// Rig local +Z goes into the engine. The flow starts at the same lip as JetNozzle.
using System;
namespace SU57Runtime
{
    internal static class SU57BurnerShape
    {
        public const int Sectors = 24, Rings = 10, Rows = 7, Width = 192;
        public const float Lip = .06f, Radius = .300f;
        public const int Vertices = 1 + Sectors * (Rings + (Rows - 1) * (Rings + 1));
        public const int Indices = Sectors * 3 * (Rows * Rings * 2 - 1);

        public static float Power(bool visible, float brightness)
        {
            if (!visible || float.IsNaN(brightness) || float.IsInfinity(brightness) || brightness <= 0) return 0f;
            return Math.Min(1f, brightness / 72f);
        }

        public static float Gain(float power, float wave)
        {
            // Retain a real fade at the bottom of the native range.
            return 4.8f * power * (1.52f - .52f * power) * (1f + .032f * wave);
        }

        // Index the spectrum by radius in the bowl and by axial distance in the flow.
        // Sample at texel centers to avoid bleeding between adjacent profiles.
        public static void Build(Action<int,float,float,float,float,float> vertex, int[] indices)
        {
            int next = 0, k = 0;
            for (int layer = 0; layer < Rows; layer++)
            {
                float v = (layer + .5f) / Rows;
                int last = next;
                for (int i = 0; i <= Rings; i++)
                {
                    float t = (float)i / Rings;
                    float u = (.5f + t * (Width - 1)) / Width;
                    float r, z;
                    if (layer == 0)
                    {
                        // A single recessed, rounded face fills the axial sightline.
                        r = Radius * t;
                        z = Lip + .065f * (1f - t*t);
                        if (i == 0) { vertex(next++, 0, 0, z, u, v); continue; }
                    }
                    else
                    {
                        float fraction = layer / (Rows-1f);
                        float ripple = .96f + .04f * (float)Math.Cos(6 * Math.PI * t);
                        r = Radius * fraction * ripple * (1f - .87f * t*t);
                        z = Lip - (3.95f - .7f * fraction) * t;
                    }
                    int start = next;
                    for (int s = 0; s < Sectors; s++)
                    {
                        double angle = s * (2 * Math.PI / Sectors);
                        vertex(next++, r * (float)Math.Cos(angle), r * (float)Math.Sin(angle), z, u, v);
                        if (i == 0) continue;
                        int q = (s + 1) % Sectors;
                        if (layer == 0 && i == 1)
                        {
                            indices[k++] = 0; indices[k++] = start + q; indices[k++] = start + s;
                            continue;
                        }
                        indices[k++] = last + s; indices[k++] = last + q; indices[k++] = start + q;
                        indices[k++] = start + q; indices[k++] = start + s; indices[k++] = last + s;
                    }
                    last = start;
                }
            }
        }

        // Linear RGBA. The core goes from warm white to amber before the liner.
        // Low-alpha nested contours fill out the native flame from the rear quarter.
        public static void Sample(int layer, float t, out float r, out float g, out float b, out float a)
        {
            float t2 = t*t;
            if (layer == 0)
            {
                float edge = Math.Max(0, (t - .76f) / .24f);
                r = 1f;
                g = .86f - .71f * t;
                b = .055f + .54f * (1f-t) * (1f-t);
                // This entire face adds light over the game's stacked glow disks
                // when viewed aft. Attenuate only this row, preserving the plume.
                a = .22f * (1f - .56f*t2) * (1f - edge*edge*(3f-2f*edge));
                return;
            }
            float f = layer / (Rows-1f);
            float heat = (float)Math.Exp(-6*t);
            float pulse = (float)Math.Pow(.5 + .5*Math.Cos(2*Math.PI*(3.4*t+.45*t2-.23*f)), 4);
            r = .32f + .64f*heat + .18f*pulse*(1-heat);
            g = .36f + .22f*heat + .22f*pulse*(1-f);
            b = .99f - .77f*heat;
            // Split the quadratic falloff across RGB and alpha. With the full
            // falloff in 8-bit alpha the faint tail quantizes to isolated flecks.
            float fade = (1f-t) * .125f;
            r *= fade; g *= fade; b *= fade;
            a = .384f * (1f - .94f*f*f) * (1f-t) * (.54f + .85f*pulse);
        }
    }
}
