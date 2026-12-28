// Runtime artwork for the two deep recesses in exhaust.py. This mesh has no
// physics components. Each chart number is a tile in the J-35 metal atlas.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace J35Runtime
{
    internal sealed class J35RearGeometry
    {
        const int Blades = 23;
        const float Turn = 2 * Mathf.PI, Pitch = Turn / Blades;
        readonly List<Vector3> vertices = new List<Vector3>(1900);
        readonly List<Vector2> uv = new List<Vector2>(1900);
        readonly List<int> indices = new List<int>(7800);
        readonly bool right;

        internal J35RearGeometry(bool rightSide) { right = rightSide; }

        Vector3 Polar(float r, float a, float z) =>
            new Vector3((right ? r : -r) * Mathf.Cos(a), r * Mathf.Sin(a), z);

        void Triangle(int a, int b, int c)
        {
            indices.Add(a);
            indices.Add(right ? b : c);
            indices.Add(right ? c : b);
        }

        // Radial rows, angular columns. Increasing angle crossed with radius
        // faces the rear camera (-Z). Keep hard boundaries at folded edges.
        void Surface(int tile, int rows, int columns, Func<int, int, Vector3> point)
        {
            int start = vertices.Count;
            for (int j = 0; j < rows; j++)
            {
                float v = .065f + .87f * j / (rows - 1);
                for (int i = 0; i < columns; i++)
                {
                    float u = .065f + .87f * i / (columns - 1);
                    vertices.Add(point(j, i));
                    uv.Add(new Vector2((tile % 4 + u) * .25f, 1 - (tile / 4 + v) * .25f));
                    if (j == 0 || i == 0) continue;
                    int k = start + j * columns + i;
                    Triangle(k - columns - 1, k - columns, k - 1);
                    Triangle(k - columns, k, k - 1);
                }
            }
        }

        void Ring(int tile, params (float r, float z)[] section)
        {
            const int count = Blades * 2;
            Surface(tile, section.Length, count + 1,
                (j, i) => Polar(section[j].r, i * Turn / count, section[j].z));
        }

        void Hub()
        {
            // Separate rolled edges on the bearing cover catch the light.
            Ring(1, (.011f, -.065f), (.024f, -.063f), (.041f, -.054f), (.056f, -.041f));
            Ring(10, (.055f, -.042f), (.060f, -.038f), (.071f, -.037f), (.076f, -.032f));
            Ring(0, (.075f, -.033f), (.079f, -.021f), (.085f, -.015f), (.095f, -.012f), (.097f, .018f));
            Ring(12, (.077f, -.028f), (.080f, -.026f), (.081f, -.018f));
            Ring(3, (.089f, -.013f), (.094f, -.016f), (.099f, -.013f), (.099f, .006f));

            int tip = vertices.Count;
            vertices.Add(new Vector3(0, 0, -.066f));
            uv.Add(new Vector2(.125f, .875f));
            for (int i = 0; i <= Blades * 2; i++)
            {
                float a = i * Pitch / 2;
                vertices.Add(Polar(.011f, a, -.065f));
                uv.Add(new Vector2(.125f + .09f * Mathf.Cos(a), .875f + .09f * Mathf.Sin(a)));
                if (i > 0) Triangle(tip, tip + i + 1, tip + i);
            }
            // Short curved witness mark and recessed fasteners give a visible
            // rotation cue even when a camera aliases the evenly spaced blades.
            Surface(5, 13, 2, (j, i) => {
                float r = .014f + .0033f * j;
                float z = r < .024f ? -.068f + .154f * (r - .011f) :
                          r < .041f ? -.066f + .529f * (r - .024f) : -.057f + .867f * (r - .041f);
                return Polar(r, .17f * j + (i - .5f) * .005f / r, z);
            });
            for (int k = 0; k < 8; k++)
            {
                var p = Polar(.065f, k * Turn / 8, -.0395f);
                Surface(1, 2, 7, (j, i) => p + Polar(j == 0 ? .001f : .004f, i * Turn / 6, j * .001f));
            }
        }

        void Airfoils()
        {
            // Offset the crown and folded trailing edge as the chord twists.
            // The small open slots reveal the recessed, stationary dark dish.
            float[] span = { .089f, .118f, .19f, .266f, .307f };
            float[] sweep = { -.16f, -.13f, .018f, .29f, .515f };
            float[] camber = { -.006f, -.008f, -.003f, .003f, .006f };
            float[] chord = { -.405f, -.26f, -.05f, .13f, .29f, .405f };
            float[] height = { -.008f, -.014f, -.012f, -.006f, .005f, .018f };
            for (int k = 0; k < Blades; k++)
            {
                Vector3 Blade(int j, float q, float z) =>
                    Polar(span[j], (k + sweep[j] + q) * Pitch,
                          camber[j] + z * (.6f + j * .10f));
                // Wide satin face, brighter rolled edge and a dark folded return.
                Surface(k % 7 == 0 ? 7 : 10, span.Length, chord.Length, (j, i) => Blade(j, chord[i], height[i]));
                Surface(12, span.Length, 3, (j, i) =>
                    Blade(j, -.46f + .045f * i, i == 0 ? -.001f : i == 1 ? -.010f : -.012f));
                Surface(1, span.Length, 2, (j, i) =>
                    Blade(j, .405f + .036f * i, .018f + .006f * i));
            }
            Ring(3, (.304f, -.009f), (.308f, -.013f), (.314f, -.011f), (.316f, -.006f), (.316f, .024f));
            Ring(7, (.307f, -.013f), (.309f, -.015f), (.311f, -.014f));
        }

        internal Mesh Build(string name)
        {
            Hub();
            Airfoils();
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
