using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace XLHangar
{
    /// <summary>The content of XLHangar.xlh (written by Art/pack.py). Reading needs no game thread, making Unity objects from it does.</summary>
    internal sealed class Shapes
    {
        internal static readonly string[] Surfaces = { "cladding", "roof", "concrete", "sheet", "lamp" };       // order of the material numbers in the file
        internal sealed class Part { internal string Name; internal Vector3[] Place, Normal; internal Vector2[] Map; internal int[] Surface; internal int[][] Corners; }
        sealed class Picture { internal int Width, Height, Kind, Levels; internal byte[] Data; }
        readonly Dictionary<string, Part> parts = new Dictionary<string, Part>();
        readonly Dictionary<string, Picture> pictures = new Dictionary<string, Picture>();

        internal static Shapes Read(string path)
        {
            var all = new MemoryStream();
            using (var zip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress)) zip.CopyTo(all);
            all.Position = 0; var result = new Shapes(); using var r = new BinaryReader(all);
            string Name() => Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "XLH2") throw new InvalidDataException(Path.GetFileName(path) + " belongs to another version of XL Hangar");
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                var p = new Part { Name = Name() }; int count = r.ReadInt32(); p.Place = new Vector3[count]; p.Normal = new Vector3[count]; p.Map = new Vector2[count];
                for (int i = 0; i < count; i++)
                {
                    p.Place[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); p.Normal[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    p.Map[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                }
                int sections = r.ReadInt32(); p.Surface = new int[sections]; p.Corners = new int[sections][];
                for (int s = 0; s < sections; s++) { p.Surface[s] = r.ReadInt32(); var c = p.Corners[s] = new int[r.ReadInt32()]; for (int i = 0; i < c.Length; i++) c[i] = r.ReadInt32(); }
                result.parts[p.Name] = p;
            }
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                string name = Name(); var p = new Picture { Width = r.ReadInt32(), Height = r.ReadInt32(), Kind = r.ReadInt32(), Levels = r.ReadInt32() };
                p.Data = r.ReadBytes(r.ReadInt32()); result.pictures[name] = p;
            }
            return result;
        }

        internal Part this[string name] => parts[name];

        internal Mesh Mesh(string name, bool keep = false, Color32? paint = null)
        {
            var p = parts[name]; var mesh = new Mesh { name = "XLHangar_" + name, indexFormat = p.Place.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(p.Place); mesh.subMeshCount = p.Corners.Length;
            if (!keep) { mesh.SetNormals(p.Normal); mesh.SetUVs(0, p.Map); }
            if (paint.HasValue) { var c = new Color32[p.Place.Length]; for (int i = 0; i < c.Length; i++) c[i] = paint.Value; mesh.SetColors(c); }
            for (int s = 0; s < p.Corners.Length; s++) mesh.SetTriangles(p.Corners[s], s, false);
            mesh.RecalculateBounds(); if (!keep) { mesh.RecalculateTangents(); mesh.UploadMeshData(true); }
            return mesh;
        }

        /// <summary>A copy of the game's lit building material with the maps of one surface.</summary>
        internal Material Surface(Material lit, string name, Color tint)
        {
            var m = new Material(lit) { name = "XLHangar_" + name }; var colour = Map(name, false);
            m.mainTexture = colour; m.SetTexture("_BaseMap", colour); m.SetTexture("_BumpMap", Map(name + "_n", true)); m.SetTexture("_MetallicGlossMap", Map(name + "_m", true));
            foreach (var slot in new[] { "_BaseMap", "_BumpMap", "_MetallicGlossMap" }) if (m.HasProperty(slot)) { m.SetTextureScale(slot, Vector2.one); m.SetTextureOffset(slot, Vector2.zero); }
            m.SetColor("_BaseColor", tint); m.SetFloat("_BumpScale", 1f); m.SetFloat("_Smoothness", 1f);
            m.EnableKeyword("_NORMALMAP"); m.EnableKeyword("_METALLICSPECGLOSSMAP"); return m;
        }

        readonly Dictionary<string, Texture2D> made = new Dictionary<string, Texture2D>();
        Texture2D Map(string name, bool linear)
        {
            if (made.TryGetValue(name, out var known)) return known;
            var p = pictures[name]; var t = new Texture2D(p.Width, p.Height, p.Kind == 1 ? TextureFormat.BC5 : TextureFormat.BC7, p.Levels, linear)
                { name = "XLHangar_" + name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 };
            t.LoadRawTextureData(p.Data); t.Apply(false, true); return made[name] = t;
        }
    }
}
