// Artwork for the last turbine stage in each nozzle. It has no physics.
// Local origin: 1.408 m ahead of NozzleExit on the exit sightline, z -8.000 m
// in aircraft space. Local -Z looks out of the nozzle. The wheel sits in the
// gap between the fixed vanes (local +.012) and the spray bars (local -.070)
// and covers those vanes. Tiles match exhaust.py in the shared metal atlas.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace J20Runtime
{
    internal sealed class J20TurbineGeometry
    {
        internal const int Blades = 23;
        const float Turn = 2 * Mathf.PI, Pitch = Turn / Blades;
        // Cell, x, y, width and height as fractions of one atlas cell.
        static readonly float[] Hot = { 14, 0, .5f, .5f, .5f };
        static readonly float[] Worn = { 14, .5f, .5f, .5f, .5f };
        static readonly float[] Steel = { 3, 0, 0, 1, 1 };

        internal readonly List<Vector3> Vertices = new List<Vector3>(2900);
        internal readonly List<Vector2> Uv = new List<Vector2>(2900);
        internal readonly List<int> Indices = new List<int>(10500);
        readonly bool right;

        internal J20TurbineGeometry(bool rightSide)
        {
            right = rightSide;
            Disc();
            for (int k = 0; k < Blades; k++) Blade(k);
        }

        Vector3 Polar(float r, float a, float z) =>
            new Vector3((right ? r : -r) * Mathf.Cos(a), r * Mathf.Sin(a), z);

        void Triangle(int a, int b, int c)
        {
            Indices.Add(a);
            Indices.Add(right ? b : c);
            Indices.Add(right ? c : b);
        }

        // Rows run outward and columns run with the rotation. That order faces
        // the rear camera. Every call starts new vertices, so its edges stay hard.
        void Surface(float[] tile, int rows, int columns, Func<int, int, Vector3> point)
        {
            int start = Vertices.Count, cell = (int)tile[0];
            for (int j = 0; j < rows; j++)
                for (int i = 0; i < columns; i++)
                {
                    float u = .022f + .956f * i / (columns - 1), v = .022f + .956f * j / (rows - 1);
                    Vertices.Add(point(j, i));
                    Uv.Add(new Vector2((cell % 4 + tile[1] + u * tile[3]) * .25f,
                                       1 - (cell / 4 + tile[2] + v * tile[4]) * .25f));
                    if (j == 0 || i == 0) continue;
                    int k = start + j * columns + i;
                    Triangle(k - columns - 1, k - columns, k - 1);
                    Triangle(k - columns, k, k - 1);
                }
        }

        void Ring(float[] tile, params (float r, float z)[] section)
        {
            const int count = Blades * 2;
            Surface(tile, section.Length, count + 1, (j, i) => Polar(section[j].r, i * Turn / count, section[j].z));
        }

        void Disc()
        {
            // Dark web behind the blades. It hides the fixed vanes at every angle.
            Ring(Hot, (.183f, .006f), (.290f, .007f), (.401f, .006f));
            // Rim around the fixed tail cone, then the platform the blades grow from.
            Ring(Worn, (.1685f, -.036f), (.1700f, -.0405f), (.1790f, -.0405f), (.1850f, -.036f));
            Ring(Hot, (.1850f, -.036f), (.1885f, -.020f), (.1900f, .006f));
            // Tip shroud. The first rows face inward and the last ones face aft.
            Ring(Hot, (.3985f, .006f), (.3980f, -.014f), (.3970f, -.040f));
            Ring(Worn, (.3970f, -.040f), (.3985f, -.0465f), (.4050f, -.0485f), (.4105f, -.045f), (.4115f, -.036f));
        }

        static readonly float[] Span = { .1840f, .2250f, .2800f, .3400f, .3990f };
        static readonly float[] Lean = { -.06f, -.03f, .03f, .11f, .21f };
        static readonly float[] Half = { .39f, .405f, .405f, .395f, .385f };
        static readonly float[] Aft = { -.0360f, -.0400f, -.0425f, -.0430f, -.0415f };
        static readonly float[] Chord = { 0, .18f, .40f, .66f, 1 };

        // The aft edge trails the rotation. The section turns from nearly
        // tangential there to nearly axial at the front, like a real rotor blade.
        void Blade(int k)
        {
            Vector3 At(int j, float s, float side, float lift) =>
                Polar(Span[j], (k + Lean[j] + Half[j] * (2 * s - 1)) * Pitch + side / Span[j],
                      Mathf.Lerp(Aft[j], .003f, Mathf.Pow(s, 1.65f)) + lift);
            // A few replacement blades are paler or darker. They make the turning
            // readable when the frame rate lines up with the even spacing.
            var face = k % 9 == 4 ? Steel : k % 7 == 2 ? Hot : Worn;
            int rows = Span.Length, last = Chord.Length - 1;
            Surface(face, rows, Chord.Length, (j, i) => At(j, Chord[i], 0, 0));
            Surface(Steel, rows, 2, (j, i) => At(j, 0, i == 0 ? -.0032f : 0, i == 0 ? .0026f : 0));
            Surface(Hot, rows, Chord.Length, (j, i) => At(j, Chord[last - i], -.0032f, .0026f));
            // Notch between neighbouring shroud segments, just proud of the lip.
            float a = (k + .72f) * Pitch;
            Surface(Hot, 3, 2, (j, i) => Polar(.3990f + .0050f * j, a + (.0022f * j + .0032f * i) / .40f,
                                               j == 0 ? -.0475f : j == 1 ? -.0490f : -.0470f));
        }

        internal Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(Vertices);
            mesh.SetUVs(0, Uv);
            mesh.SetTriangles(Indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
