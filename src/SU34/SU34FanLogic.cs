using System;

namespace SU34Runtime
{
    // Bind by verified renderer geometry. No simulation or collider references are edited.
    internal static class SU34FanLogic
    {
        internal readonly struct Layout
        {
            public readonly string Name;
            public readonly int Vertices, Start, Count, Triangles;
            public readonly float X, Y, Z;
            public readonly uint Signature;
            public bool Right => X < 0f;
            public bool Intake => Name.StartsWith("Ext012_", StringComparison.Ordinal);
            public Layout(string name, int vertices, int start, int count, int triangles,
                          float x, float y, float z, uint signature)
            {
                Name = name; Vertices = vertices; Start = start; Count = count; Triangles = triangles;
                X = x; Y = y; Z = z; Signature = signature;
            }

            // A face crossing the cut would stretch the surrounding geometry. Reject the whole split.
            public bool Split(int[] indices, out int[] body, out int[] blades)
            {
                body = blades = null;
                if (indices.Length % 3 != 0 || indices.Length <= 3 * Triangles) return false;
                body = new int[indices.Length - 3 * Triangles];
                blades = new int[3 * Triangles];
                int b = 0, r = 0;
                for (int i = 0; i < indices.Length; i += 3)
                {
                    bool rotates = (uint)(indices[i] - Start) < Count;
                    for (int k = i; k < i + 3; k++)
                    {
                        int v = indices[k];
                        if ((uint)v >= Vertices || ((uint)(v - Start) < Count) != rotates) return false;
                        if (rotates)
                        {
                            if (r >= blades.Length) return false;
                            blades[r++] = v - Start;
                        }
                        else
                        {
                            if (b >= body.Length) return false;
                            body[b++] = v;
                        }
                    }
                }
                return b == body.Length && r == blades.Length;
            }
        }

        // Validation/Shoulders017/Fans/check_geometry.py verifies the source ranges, XYZ
        // fingerprints and local centers from the bundle. Motion is mirrored about local Z.
        internal static readonly Layout[] Layouts = {
            new Layout("Ext012_IntakeDetail_L", 2484, 565, 80, 40, 0.0809f, -0.055f, -1.5441f, 0xE248AB63u),
            new Layout("Engine011_Core_L", 49703, 29811, 1536, 768, 0.2178481f, -0.2404281f, 2.265f, 0x93866BE3u),
            new Layout("Engine011_Core_L_LOD1", 23484, 15434, 576, 288, 0.2178481f, -0.2404281f, 2.265f, 0x7B3BC207u),
            new Layout("Engine011_Core_L_LOD2", 6134, 4114, 384, 192, 0.2178481f, -0.2404281f, 2.265f, 0x299DF287u),
            new Layout("Engine011_Nozzle_L", 23932, 22808, 864, 432, 0.17f, -0.08298f, -3.015f, 0x0FC19795u),
            new Layout("Engine011_Nozzle_L_LOD1", 8972, 8360, 480, 240, 0.17f, -0.08298f, -3.015f, 0xAAFFC319u),
            new Layout("Ext012_IntakeDetail_R", 2484, 565, 80, 40, -0.0809f, -0.055f, -1.5441f, 0xE248AB63u),
            new Layout("Engine011_Core_R", 49703, 29811, 1536, 768, -0.2178481f, -0.2404281f, 2.265f, 0x93866BE3u),
            new Layout("Engine011_Core_R_LOD1", 23484, 15434, 576, 288, -0.2178481f, -0.2404281f, 2.265f, 0x7B3BC207u),
            new Layout("Engine011_Core_R_LOD2", 6134, 4114, 384, 192, -0.2178481f, -0.2404281f, 2.265f, 0x299DF287u),
            new Layout("Engine011_Nozzle_R", 23932, 22808, 864, 432, -0.17f, -0.08298f, -3.015f, 0x0FC19795u),
            new Layout("Engine011_Nozzle_R_LOD1", 8972, 8360, 480, 240, -0.17f, -0.08298f, -3.015f, 0xAAFFC319u),
        };

        public static uint Mix(uint hash, float value) =>
            unchecked((hash ^ (uint)BitConverter.SingleToInt32Bits(value)) * 16777619u);

        // One phase per engine across all LODs. Keep the step below half of the
        // smallest blade spacing (360/36), even at low fps or after a hitch.
        internal static float Advance(float phase, float rpm, bool attached, float dt)
        {
            if (!attached || !(dt > 0) || !(rpm > 0) || float.IsInfinity(dt) || float.IsInfinity(rpm))
                return phase;
            const double cap = 4.2;
            float step = (float)(cap * Math.Tanh(240.0 * Math.Min(1f, rpm) * dt / cap));
            float angle = phase + step;
            return angle >= 360f ? angle - 360f : angle;
        }
    }
}
