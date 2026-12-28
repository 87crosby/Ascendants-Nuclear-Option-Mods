using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class SkylineIdentity
    {
        private const string Resource = "TridentReach.SkylineIdentity";

        internal static void Build(Transform skyline, Dictionary<Transform, BuildingHull> solids)
        {
            // The earlier skyline predates Westhaven's megatall. Its colliders use
            // different local frames and its original building table must stay intact.
            if (!skyline.Find("Tower_669_C2")) return;
            using (var stream = typeof(SkylineIdentity).Assembly.GetManifestResourceStream(Resource))
            using (var input = new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8)) != "TRSKYI01")
                    throw new InvalidDataException("Unrecognized skyline art");
                var finish = Material(input);
                int count = input.ReadInt32(), applied = 0;
                for (int i = 0; i < count; i++)
                {
                    string name = Encoding.ASCII.GetString(input.ReadBytes(input.ReadByte()));
                    var pivot = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                    Transform owner = skyline.Find(name);
                    bool match = owner && (owner.localPosition - pivot).sqrMagnitude < .25f;
                    Transform group = null;
                    var levels = new LOD[2];
                    if (match)
                    {
                        group = new GameObject("Landmark architecture").transform;
                        group.SetParent(owner, false);
                    }
                    for (int lod = 0; lod < levels.Length; lod++)
                    {
                        var data = new Geometry(input);
                        if (!match) continue;
                        var skin = new GameObject(lod == 0 ? "Architectural detail" : "Distant silhouette");
                        skin.layer = owner.gameObject.layer;
                        skin.transform.SetParent(group, false);
                        var mesh = new Mesh {
                            name = name + " exterior " + lod,
                            vertices = data.Vertices,
                            uv = data.UV
                        };
                        mesh.SetTriangles(data.Triangles, 0, true);
                        mesh.RecalculateNormals();
                        mesh.UploadMeshData(true);
                        skin.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var renderer = skin.AddComponent<MeshRenderer>();
                        renderer.sharedMaterial = finish;
                        renderer.shadowCastingMode = lod == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                        levels[lod] = new LOD(lod == 0 ? .065f : .001f, new Renderer[]{renderer});
                    }
                    var hull = new Geometry(input);
                    if (!match) continue;
                    solids.Add(owner, new BuildingHull { Vertices = hull.Vertices, Indices = hull.Triangles });
                    var detail = group.gameObject.AddComponent<LODGroup>();
                    detail.SetLODs(levels);
                    // Align culling with the retained podium and lower structural shell.
                    var original = owner.GetComponent<LODGroup>();
                    if (original)
                    {
                        detail.size = original.size;
                        detail.localReferencePoint = original.localReferencePoint;
                    }
                    else detail.RecalculateBounds();
                    applied++;
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing skyline art");
                Debug.Log("[Trident Reach] Skyline architecture fitted to " + applied + " landmark buildings.");
            }
        }

        internal static Material Material(BinaryReader input)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) throw new InvalidOperationException("Missing URP skyline shader");
            var material = new Material(shader) { name = "Trident landmark masonry, metal and glazing" };
            material.SetTexture("_BaseMap", Texture(input, "Landmark finishes"));
            material.SetColor("_BaseColor", new Color(.63f, .63f, .63f, 1));
            material.SetTexture("_EmissionMap", Texture(input, "Landmark glass reflection"));
            material.SetColor("_EmissionColor", new Color(.36f, .36f, .36f, 1));
            material.EnableKeyword("_EMISSION");
            material.SetFloat("_Metallic", 0);
            material.SetFloat("_Smoothness", .22f);
            material.SetFloat("_SpecularHighlights", 0);
            material.SetFloat("_EnvironmentReflections", 0);
            material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            return material;
        }

        private static Texture2D Texture(BinaryReader input, string name)
        {
            int width = input.ReadUInt16(), height = input.ReadUInt16();
            if (width != 1024 || height != 512) throw new InvalidDataException("Invalid skyline atlas");
            var texture = new Texture2D(width, height, TextureFormat.RGB24, true, false) {
                name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4
            };
            int size = 3;
            while (width > 1 || height > 1)
            {
                size += 3 * width * height;
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
            texture.LoadRawTextureData(input.ReadBytes(size));
            texture.Apply(false, true);
            return texture;
        }

        internal sealed class Geometry
        {
            internal readonly Vector3[] Vertices;
            internal readonly Vector2[] UV;
            internal readonly int[] Triangles;
            internal Geometry(BinaryReader input)
            {
                int vertices = input.ReadInt32(), indices = input.ReadInt32();
                if (vertices < 3 || vertices > 65535 || indices < 3 || indices % 3 != 0 || indices > vertices * 3)
                    throw new InvalidDataException("Invalid skyline mesh record");
                Vertices = new Vector3[vertices];
                UV = new Vector2[vertices];
                for (int i = 0; i < vertices; i++)
                {
                    Vertices[i] = new Vector3(input.ReadInt16() * .01f, input.ReadUInt16() / 64f, input.ReadInt16() * .01f);
                    UV[i] = new Vector2(input.ReadUInt16() / 65535f, input.ReadUInt16() / 65535f);
                }
                Triangles = new int[indices];
                for (int i = 0; i < indices; i++) Triangles[i] = input.ReadUInt16();
            }
        }
    }
}
