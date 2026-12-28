// Internal skins for the Il-76 wing joints. The same MeshRenderer, LOD,
// hydraulic animation, damage material and detachment owner stay in charge.
// check_wing019.py derives the local coordinates from the shipped prefab.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace IL76Runtime
{
    [DisallowMultipleComponent]
    internal sealed class IL76WingVisuals : MonoBehaviour
    {
        internal static void Attach(Aircraft aircraft)
        {
            if (aircraft && IL76Plugin.IsOwned(aircraft) && !aircraft.GetComponent<IL76WingVisuals>())
                aircraft.gameObject.AddComponent<IL76WingVisuals>();
        }

        sealed class Insert
        {
            internal string Name;
            internal int VertexCount, TriangleCount;
            internal int[] Reverse;
            internal float[] Vertices;
            internal Mesh Combined;

            internal Insert(BinaryReader reader)
            {
                Name = reader.ReadString();
                VertexCount = reader.ReadInt32();
                TriangleCount = reader.ReadInt32();
                Reverse = new int[reader.ReadInt32()];
                Vertices = new float[reader.ReadInt32() * 15];
                for (int i = 0; i < Reverse.Length; ++i) Reverse[i] = reader.ReadInt32();
                var bytes = reader.ReadBytes(Vertices.Length * 4);
                Buffer.BlockCopy(bytes, 0, Vertices, 0, Vertices.Length * 4);
            }

            internal Mesh Combine(Mesh source)
            {
                // Only the verified Il-76 prefab uses these names and topology.
                if (source.vertexCount != VertexCount || source.subMeshCount != 1 ||
                    source.GetIndexCount(0) != TriangleCount * 3 || !source.isReadable)
                    throw new InvalidDataException("Unexpected wing topology on " + Name);
                if (Combined) return Combined;
                var skin = source.triangles;
                var vertices = source.vertices;
                var normals = source.normals;
                var tangents = source.tangents;
                var uv = source.uv;
                var uv2 = source.uv2;
                int extra = Vertices.Length / 5;
                int count = VertexCount + extra;
                Array.Resize(ref vertices, count);
                Array.Resize(ref normals, count);
                Array.Resize(ref tangents, count);
                Array.Resize(ref uv, count);

                // The carry-through inboard end was wound inward. These cap
                // vertices are split from the skin at the UV seam.
                var inward = Name.StartsWith("WingCarry_R", StringComparison.Ordinal)
                    ? Vector3.left : Vector3.right;
                var corrected = Reverse.Length > 0 ? new bool[VertexCount] : null;
                foreach (int face in Reverse)
                {
                    int i = 3 * face;
                    int tmp = skin[i + 2];
                    skin[i + 2] = skin[i + 1];
                    skin[i + 1] = tmp;
                    for (int j = i; j < i + 3; ++j)
                    {
                        int index = skin[j];
                        if (corrected[index]) continue;
                        corrected[index] = true;
                        normals[index] = inward;
                        var t = tangents[index];
                        var axis = new Vector3(0, t.y, t.z).normalized;
                        if (axis.sqrMagnitude < .5f) axis = Vector3.forward;
                        tangents[index] = new Vector4(0, axis.y, axis.z, t.w < 0 ? 1 : -1);
                    }
                }

                var liner = new int[extra];
                for (int i = 0; i < extra; ++i)
                {
                    int j = i * 5, k = VertexCount + i;
                    liner[i] = k;
                    vertices[k] = new Vector3(Vertices[j], Vertices[j+1], Vertices[j+2]);
                    uv[k] = new Vector2(Vertices[j+3], Vertices[j+4]);
                }
                for (int i = VertexCount; i < count; i += 3)
                {
                    var edge = vertices[i+1] - vertices[i];
                    var cross = Vector3.Cross(edge, vertices[i+2] - vertices[i]);
                    var normal = cross / Mathf.Max(cross.magnitude, 1e-12f);
                    var axis = edge.normalized;
                    normals[i] = normals[i+1] = normals[i+2] = normal;
                    tangents[i] = tangents[i+1] = tangents[i+2] = new Vector4(axis.x, axis.y, axis.z, 1);
                }
                var output = new Mesh { name = Name, indexFormat = source.indexFormat };
                output.vertices = vertices;
                output.normals = normals;
                output.tangents = tangents;
                output.uv = uv;
                if (uv2.Length == VertexCount)
                {
                    Array.Resize(ref uv2, count);
                    output.uv2 = uv2;
                }
                output.subMeshCount = 2;
                output.SetTriangles(skin, 0, false);
                output.SetTriangles(liner, 1, true);
                Combined = output;
                return output;
            }
        }

        // Small shared cache keyed by immutable prefab row, never aircraft.
        static Insert[] rows;
        static Material linerMaterial;
        static byte[] metal;

        static Insert[] Read()
        {
            using (var stream = typeof(IL76WingVisuals).Assembly.GetManifestResourceStream("IL76Wing019.bin"))
            using (var reader = new BinaryReader(stream))
            {
                if (reader.ReadUInt32() != 0x31574C49) throw new InvalidDataException("ILW1");
                metal = reader.ReadBytes(256 * 256 * 4);
                var list = new Insert[reader.ReadInt32()];
                for (int i = 0; i < list.Length; ++i) list[i] = new Insert(reader);
                return list;
            }
        }

        static Material Metal(Shader shader)
        {
            if (linerMaterial) return linerMaterial;
            var texture = new Texture2D(256, 256, TextureFormat.RGBA32, true, false)
            {
                name = "IL76_CoveMetal", wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear, anisoLevel = 4
            };
            texture.SetPixelData(metal, 0);
            texture.Apply(true, false);
            // Use the original shader's solid structure branch. The original
            // slot 0 retains its own livery, wear and skin-opening maps.
            var m = new Material(shader) { name = "IL76_WingBay019" };
            m.SetTexture("_BaseMap", texture);
            m.SetColor("_BaseColor", Color.white);
            m.SetColor("_InteriorColor", new Color(.14f, .15f, .16f, 1));
            m.SetFloat("_UseLivery", 0);
            m.SetFloat("_DamageEnabled", 0);
            m.SetFloat("_HoleEnabled", 0);
            m.SetFloat("_UseDamageMap", 0);
            m.SetFloat("_UseSurfaceDetail", 0);
            m.SetFloat("_Metallic", .32f);
            m.SetFloat("_Smoothness", .34f);
            m.SetFloat("_Cull", 0);
            linerMaterial = m;
            return m;
        }

        static void FindFilters(Component owner, Dictionary<string, MeshFilter> found)
        {
            foreach (var filter in owner.GetComponentsInChildren<MeshFilter>(true))
            {
                var name = filter.name;
                if (name.StartsWith("Wing_", StringComparison.Ordinal) ||
                    name.StartsWith("WingCarry_", StringComparison.Ordinal)) found[name] = filter;
            }
        }

        IEnumerator Start()
        {
            var aircraft = GetComponent<Aircraft>();
            var found = new Dictionary<string, MeshFilter>(StringComparer.Ordinal);
            try
            {
                if (rows == null) rows = Read();
                FindFilters(aircraft, found);
                // In complex physics most parts are independent scene roots.
                if (aircraft.partLookup != null)
                    foreach (var part in aircraft.partLookup)
                    {
                        if (!part || part.parentUnit != aircraft) continue;
                        var key = IL76Names.KeyOf(part.gameObject.name);
                        if (key == null || !(key == "CentreBody" || key.StartsWith("Wing", StringComparison.Ordinal) ||
                            key.StartsWith("Slat", StringComparison.Ordinal) || key.StartsWith("Flap", StringComparison.Ordinal))) continue;
                        FindFilters(part, found);
                    }
            }
            catch (Exception error)
            {
                IL76Log.WarnOnce("wing019:load", "Wing liner setup failed: " + error.Message);
                yield break;
            }
            yield return null;
            int complete = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach (var row in rows)
            {
                try
                {
                    MeshFilter filter;
                    if (!found.TryGetValue(row.Name, out filter) || !filter) continue;
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (!renderer || !renderer.sharedMaterial) continue;
                    var skin = renderer.sharedMaterial;
                    if (!skin.shader || skin.shader.name != "IL76/Airframe") continue;
                    var mesh = row.Combine(filter.sharedMesh);
                    renderer.sharedMaterials = new[] { skin, Metal(skin.shader) };
                    filter.sharedMesh = mesh;
                    ++complete;
                }
                catch (Exception error)
                {
                    IL76Log.WarnOnce("wing019:" + row.Name, "Wing liner " + row.Name + " skipped: " + error.Message);
                }
                // Limit cold-cache generation per frame, near meshes first.
                if (watch.ElapsedTicks > System.Diagnostics.Stopwatch.Frequency / 1000)
                {
                    yield return null;
                    watch.Restart();
                }
            }
            if (complete == rows.Length) IL76Log.Verbose("Wing liners fitted on " + complete + " Il-76 meshes.");
            else IL76Log.WarnOnce("wing019:missing", "Fitted " + complete + " of " + rows.Length + " wing liners.");
        }
    }
}
