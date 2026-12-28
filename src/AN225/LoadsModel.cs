using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace AN225
{
    /// <summary>The art of the oversize loads: AN225_loads.game holds LOD0, 1 and 2 one behind the other, owner = load, motion = node.
    /// The meshes are read once and shared by the prefab, the load in the hold and the wreck.</summary>
    internal static class LoadsModel
    {
        internal const string File = "AN225_loads.game", ArtName = "AN225_LoadArt";
        const int Levels = 3;
        // Distance in metres at which each level ends with a LOD bias of 1. The game runs with 2, which doubles them.
        static readonly float[] Ends = { 70f, 260f, 2200f };

        sealed class Piece { internal string load, node, material; internal int level; internal Mesh mesh; }
        static List<Piece> pieces;
        static Material mech, palette, burnt;

        internal static bool Ready => pieces != null && mech && palette;

        // The aircraft already carries both finishes. Nothing is loaded a second time.
        internal static void Load(GameObject aircraft)
        {
            if (Ready) return;
            foreach (var r in aircraft.GetComponentsInChildren<MeshRenderer>(true))
            {
                var m = r.sharedMaterial;
                if (!m) continue;
                if (!mech && m.name == "AN225_Mech") mech = m;
                else if (!palette && m.name == "AN225_Palette") palette = m;
                if (mech && palette) break;
            }
            if (!mech || !palette) throw new InvalidDataException("the trim or palette finish of the aircraft was not found");
            var list = new List<Piece>();
            using (var r = new BinaryReader(System.IO.File.OpenRead(Path.Combine(Plugin.DirectoryPath, File))))
            {
                for (int level = 0; level < Levels; level++)
                {
                    if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "KC4G" || r.ReadInt32() != 1) throw new InvalidDataException(File);
                    for (int i = r.ReadInt32(); i > 0; i--) list.Add(Read(r, level));
                }
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("trailing data in " + File);
            }
            pieces = list;
        }

        static string Word(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));

        static Piece Read(BinaryReader r, int level)
        {
            var p = new Piece { load = Word(r), node = Word(r), material = Word(r), level = level };
            r.ReadBytes(24);
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            var raw = new float[nv * 8]; Buffer.BlockCopy(r.ReadBytes(nv * 32), 0, raw, 0, nv * 32);
            var tri = new int[ni]; Buffer.BlockCopy(r.ReadBytes(ni * 4), 0, tri, 0, ni * 4);
            var pivot = p.node == "Fixed" ? Vector3.zero : Node(p.load, p.node).pivot;
            var v = new Vector3[nv]; var n = new Vector3[nv]; var t = new Vector2[nv];
            for (int i = 0, k = 0; i < nv; i++, k += 8)
            {
                v[i] = new Vector3(raw[k], raw[k + 1], raw[k + 2]) - pivot;
                n[i] = new Vector3(raw[k + 3], raw[k + 4], raw[k + 5]);
                t[i] = new Vector2(raw[k + 6], raw[k + 7]);
            }
            var mesh = p.mesh = new Mesh { name = $"{p.load}_{p.node}_{p.material}_{level}", indexFormat = nv > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = v; mesh.normals = n; mesh.uv = t; mesh.triangles = tri;
            if (p.material == "Mech") mesh.RecalculateTangents();
            mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            return p;
        }

        internal static LoadNode Node(string load, string name) =>
            LoadArt.Nodes.FirstOrDefault(n => n.load == load && n.name == name) ?? throw new InvalidDataException(load + " has no node " + name);

        /// <summary>Folded nodes of a load below root, by name. Existing ones are kept where they are.</summary>
        internal static Dictionary<string, Transform> Nodes(Transform root, string load, Dictionary<string, Transform> known = null)
        {
            var nodes = known ?? new Dictionary<string, Transform>();
            foreach (var n in LoadArt.Nodes)
            {
                if (n.load != load) continue;
                if (!nodes.TryGetValue(n.name, out var t)) nodes[n.name] = t = new GameObject(n.name).transform;
                t.SetParent(n.parent == null ? root : nodes[n.parent], false);
                t.SetLocalPositionAndRotation(Rest(n), Quaternion.identity);
            }
            return nodes;
        }
        internal static Vector3 Rest(LoadNode n) => n.parent == null ? n.pivot : n.pivot - Node(n.load, n.parent).pivot;

        /// <summary>Hangs the art under root and its nodes, with one LOD group on root's art object.</summary>
        internal static GameObject Dress(Transform root, string load, float length, Dictionary<string, Transform> nodes)
        {
            var art = new GameObject(ArtName); art.transform.SetParent(root, false);
            var levels = Enumerable.Range(0, Levels).Select(_ => new List<Renderer>()).ToArray();
            foreach (var p in pieces)
            {
                if (p.load != load) continue;
                var r = Hang(p, p.node == "Fixed" ? art.transform : nodes[p.node], p.material == "Mech" ? mech : palette);
                if (p.level == 2) r.shadowCastingMode = ShadowCastingMode.Off;
                levels[p.level].Add(r);
            }
            var group = art.AddComponent<LODGroup>();
            group.SetLODs(levels.Select((l, i) => new LOD(length / (1.1547f * Ends[i]), l.ToArray())).ToArray());
            group.localReferencePoint = Vector3.zero; group.size = length;
            return art;
        }

        /// <summary>Burnt out shape for the ground, as folded.</summary>
        internal static void DressWreck(Transform root, string load)
        {
            if (!burnt) burnt = Burn();
            foreach (var p in pieces)
            {
                if (p.load != load || p.level != 1) continue;
                var r = Hang(p, root, burnt);
                if (p.node != "Fixed") r.transform.localPosition = Node(load, p.node).pivot;
            }
        }

        static Material Burn()
        {
            var m = new Material(mech) { name = "AN225_LoadBurnt" };
            m.SetColor("_BaseColor", new Color(.13f, .12f, .11f, 1f)); m.color = new Color(.13f, .12f, .11f, 1f);
            return m;
        }

        static MeshRenderer Hang(Piece p, Transform at, Material finish)
        {
            var go = new GameObject(p.mesh.name); go.transform.SetParent(at, false);
            go.AddComponent<MeshFilter>().sharedMesh = p.mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = finish;
            return r;
        }
    }
}
