using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class CityRoofs
    {
        private sealed class Design
        {
            internal Mesh[] Visual = new Mesh[2];
            internal SceneryGeometry Shell;
        }

        private static Design[] Library(BinaryReader input, Material material)
        {
            int count = input.ReadInt32();
            if (count < 48 || count > 72) throw new InvalidDataException("Bad roof design table");
            var result = new Design[count];
            var scratch = new GameObject("Roof mesh authoring");
            scratch.SetActive(false);
            try
            {
                var palette = new[] { material };
                for (int i = 0; i < count; i++)
                {
                    var kit = result[i] = new Design();
                    for (int level = 0; level < 2; level++)
                    {
                        var part = new GameObject("Roof " + i + " LOD " + level);
                        part.transform.SetParent(scratch.transform, false);
                        var shape = new SceneryGeometry(input, 1);
                        shape.Render(part, palette);
                        var mesh = part.GetComponent<MeshFilter>().sharedMesh;
                        mesh.UploadMeshData(true);
                        kit.Visual[level] = mesh;
                    }
                    kit.Shell = new SceneryGeometry(input, 1);
                }
            }
            finally { UnityEngine.Object.Destroy(scratch); }
            return result;
        }

        private static Vector3 Vector(BinaryReader input)
        {
            return new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
        }

        // The original owner's network identity, visibility tile and destruction
        // lifetime also govern its roof. Never add an independent building here.
        internal static void Build(Transform map, Dictionary<Transform, BuildingHull> hulls)
        {
            var skyline = map.Find("Trident_OriginalCitySkylines");
            if (!skyline || !skyline.Find("Tower_669_C2")) return;
            var owners = new Dictionary<string, Transform>(skyline.childCount);
            foreach (Transform child in skyline) owners[child.name] = child;
            using (var stream = typeof(CityRoofs).Assembly.GetManifestResourceStream("TridentReach.CityRoofs"))
            using (var input = new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8)) != "TRROOF02")
                    throw new InvalidDataException("Unrecognized roof art");
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!shader) throw new InvalidOperationException("Unavailable URP shader for roof art");
                var material = SceneryGeometry.ReadFinish(input, shader, "Roof masonry, glazing and gardens", true);
                material.SetColor("_BaseColor", new Color(.65f, .65f, .65f, 1));
                material.SetTexture("_EmissionMap", SceneryGeometry.ReadLighting(input, "Glass reflections"));
                material.SetColor("_EmissionColor", new Color(.30f, .30f, .29f, 1));
                material.EnableKeyword("_EMISSION");
                material.enableInstancing = true;
                var designs = Library(input, material);
                int total = input.ReadInt32(), installed = 0, decks = 0;
                for (int i = 0; i < total; i++)
                {
                    string name = Encoding.ASCII.GetString(input.ReadBytes(input.ReadByte()));
                    Vector3 pivot = Vector(input);
                    int count = input.ReadByte();
                    if (count < 1 || count > 2) throw new InvalidDataException("Bad roof support count");
                    Transform owner;
                    if (!owners.TryGetValue(name, out owner) || (owner.localPosition - pivot).sqrMagnitude > .25f
                        || hulls.ContainsKey(owner))
                    {
                        input.ReadBytes(count * 28);
                        continue;
                    }
                    var vertices = new List<Vector3>(80 * count);
                    var indices = new List<int>(120 * count);
                    for (int d = 0; d < count; d++)
                    {
                        var kit = designs[input.ReadInt32()];
                        var anchor = Vector(input);
                        var scale = Vector(input);
                        // Separate culling bounds for the high roof and lower wing.
                        var root = new GameObject(d == 0 ? "Roof terrace" : "Wing terrace");
                        root.transform.SetParent(owner, false);
                        root.transform.localPosition = anchor;
                        root.layer = owner.gameObject.layer;
                        var levels = new LOD[2];
                        for (int level = 0; level < 2; level++)
                        {
                            var part = new GameObject(level == 0 ? "Roof detail" : "Roof silhouette");
                            part.layer = root.layer;
                            part.transform.SetParent(root.transform, false);
                            part.transform.localScale = scale;
                            part.AddComponent<MeshFilter>().sharedMesh = kit.Visual[level];
                            var paint = part.AddComponent<MeshRenderer>();
                            paint.sharedMaterial = material;
                            paint.shadowCastingMode = level == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                            levels[level] = new LOD(level == 0 ? .053f : .011f, new Renderer[] { paint });
                        }
                        var group = root.AddComponent<LODGroup>();
                        group.SetLODs(levels);
                        group.RecalculateBounds();
                        int start = vertices.Count;
                        foreach (var point in kit.Shell.Points) vertices.Add(anchor + Vector3.Scale(point, scale));
                        foreach (int k in kit.Shell.Triangles[0]) indices.Add(start + k);
                        decks++;
                    }
                    hulls.Add(owner, new BuildingHull { Vertices = vertices.ToArray(), Indices = indices.ToArray() });
                    installed++;
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing roof data");
                Debug.Log("[Trident Reach] Fitted " + decks + " roof decks to " + installed + "/" + total
                    + " existing buildings with " + designs.Length + " shared designs.");
            }
        }
    }
}
