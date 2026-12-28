using System;
using System.IO;
using System.Text;
using CustomMaps;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class HighlandStrata
    {
        private const string Root = "Trident_HighlandStrata";
        private static readonly string[] Island = {"Southwatch", "Crosswind", "Northreach"};

        internal static void Build(Transform parent)
        {
            if (parent.Find(Root)) return;
            using (var stream = typeof(HighlandStrata).Assembly.GetManifestResourceStream("TridentReach.HighlandStrata"))
            using (var source = new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(source.ReadBytes(8)) != "TRHIG001")
                    throw new InvalidDataException("Unknown highland scenery revision.");
                int count = source.ReadInt32();
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Highland surfaces require URP Lit.");
                // The two tiling materials follow the local geology of each island. Only
                // the exposure itself needs unique texture coordinates and an albedo map.
                var debris = new Material[Island.Length, 2];
                for (int i=0; i<Island.Length; i++)
                {
                    for (int j=0; j<2; j++)
                    {
                        var mat = SceneryGeometry.ReadFinish(source, shader, Island[i] +
                            (j == 0 ? " fractured faces" : " lichen caps"), false, true);
                        float tint = j == 0 ? .83f : .72f;
                        mat.SetColor("_BaseColor", new Color(tint,tint,tint,1f));
                        debris[i,j] = mat;
                    }
                }
                var root = new GameObject(Root).transform;
                root.SetParent(parent, false);
                for (int i=0; i<count; i++) ReadRidge(source, root, shader, debris);
                if (stream.Position != stream.Length) throw new InvalidDataException("Unread highland scenery.");
                Debug.Log("[Trident Reach] Fitted " + count + " highland ridge systems.");
            }
        }

        private static void ReadRidge(BinaryReader source, Transform root, Shader shader, Material[,] debris)
        {
            string name = Encoding.ASCII.GetString(source.ReadBytes(source.ReadByte()));
            var ridge = new GameObject(name);
            ridge.layer = PhysicsLayers.Statics;
            ridge.transform.SetParent(root, false);
            ridge.transform.localPosition = new Vector3(source.ReadSingle(), 0f, source.ReadSingle());
            ridge.transform.localRotation = Quaternion.Euler(0f, source.ReadSingle(), 0f);
            int region = source.ReadByte();
            float tint = source.ReadSingle();
            var face = SceneryGeometry.ReadFinish(source, shader, name + " weathered bedding", true, true);
            face.SetColor("_BaseColor", new Color(tint,tint,tint,1f));
            var palette = new [] { face, debris[region,0], debris[region,1] };
            var levels = new LOD[2];
            for (int i=0; i<levels.Length; i++)
            {
                var mesh = CoastalFormations.ReadMesh(source, name + " LOD" + i);
                var outcrop = new GameObject(mesh.name);
                outcrop.transform.SetParent(ridge.transform, false);
                outcrop.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = outcrop.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = palette;
                renderer.shadowCastingMode = i == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                renderer.receiveShadows = true;
                levels[i] = new LOD(i == 0 ? .19f : .024f, new Renderer[] {renderer});
                // Keep one collision mesh alive across LOD changes. The near appearance
                // and the contact surface share exactly the same triangles.
                if (i == 0) ridge.AddComponent<MeshCollider>().sharedMesh = mesh;
                else mesh.UploadMeshData(true);
            }
            var lod = ridge.AddComponent<LODGroup>();
            lod.SetLODs(levels);
            lod.RecalculateBounds();
        }
    }
}
