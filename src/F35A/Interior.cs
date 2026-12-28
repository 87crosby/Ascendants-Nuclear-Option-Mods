using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace F35A
{
    /// <summary>
    /// Draws only what can be seen. Most of the modelled hardware lies behind a whole skin and shut doors, and costs its triangles in
    /// the normals, colour and shadow picture all the same. Every mesh with such triangles has one or two shorter copies:
    /// - whole: while every part of this aircraft is attached and unhurt, without the triangles that no direction shows in any pose;
    /// - shut: as long as its own leg is locked up or its own bay is closed, also without what is hidden behind those doors, or not at all.
    /// A mesh whose own shadow is smaller than the shadow map can show casts none while the aircraft is whole.
    /// Unseen.bin (Source/Art/unseen.py) names the triangles; it is measured on the packed art. The first damage, tear, broken link or
    /// ejection puts every full mesh back in the same call; after a full repair the short ones return. Doors: open the gate first, then move.
    /// Uses the mesh of the filter and Renderer.enabled, never forceRenderingOff, which belongs to the stores of a bay and to the probe.
    /// </summary>
    public sealed class Interior : MonoBehaviour
    {
        internal const int Nose = 0, Left = 1, Right = 2, BayLeft = 3, BayRight = 4, Gates = 5;
        public Aircraft aircraft;
        public UnitPart[] parts;
        // One row per mesh with a shorter copy. An empty shut mesh with drop set = nothing of it can be seen behind its shut gate.
        public MeshFilter[] filters;
        public MeshRenderer[] renderers;
        public Mesh[] full, whole, shut;
        public int[] gate;                          // -1: no door of its own
        public bool[] drop, faint;                  // faint: no shadow of its own worth a draw
        readonly bool[] closed = new bool[Gates];   // nothing is hidden before the owner of a gate has said so
        bool sound, broken;

        void Start()
        {
            foreach (var p in parts)
            {
                if (!p) continue;
                p.onApplyDamage += Struck;
                p.onJointBroken += Torn; p.OnDetach += Torn;
            }
            aircraft.onEject += Gone;
            InvokeRepeating(nameof(Look), UnityEngine.Random.Range(.05f, .30f), .25f);
        }
        void OnDestroy()
        {
            if (aircraft) aircraft.onEject -= Gone;
            if (parts == null) return;
            foreach (var p in parts)
            {
                if (!p) continue;
                p.onApplyDamage -= Struck;
                p.onJointBroken -= Torn; p.OnDetach -= Torn;
            }
        }
        void Struck(UnitPart.OnApplyDamage blow) { if (sound && !Unhurt()) Turn(false); }
        // Nothing in the game puts a torn-off section, the lid or the seat back.
        void Torn(UnitPart part) => Gone();
        void Gone() { broken = true; if (sound) Turn(false); }

        bool Unhurt()
        {
            if (broken) return false;
            foreach (var p in parts) if (!p || p.hitPoints < 99.99f || p.IsDetached()) return false;
            return true;
        }
        // A repair raises no event, and the hit points of a remote aircraft can change without one.
        void Look() { bool now = Unhurt(); if (now != sound) Turn(now); }
        void Turn(bool now) { sound = now; for (int i = 0; i < filters.Length; i++) Set(i); }

        void Set(int i)
        {
            var filter = filters[i];
            if (!filter) return;
            bool behind = sound && gate[i] >= 0 && closed[gate[i]];
            var mesh = behind && shut[i] ? shut[i] : sound && whole[i] ? whole[i] : full[i];
            if (filter.sharedMesh != mesh) filter.sharedMesh = mesh;
            if (faint[i]) renderers[i].shadowCastingMode = sound ? ShadowCastingMode.Off : ShadowCastingMode.On;
            bool drawn = !(behind && drop[i]);
            if (renderers[i].enabled != drawn) renderers[i].enabled = drawn;
        }

        /// <summary>Called by the owner of the doors: shut = nothing behind them can be seen.</summary>
        internal void Shut(int door, bool value)
        {
            if (closed[door] == value) return;
            closed[door] = value;
            if (sound) for (int i = 0; i < filters.Length; i++) if (gate[i] == door) Set(i);
        }
        /// <summary>Gate of a leg: F, L or R as in GearLeg.Side.</summary>
        internal static int Leg(string side) => side == "F" ? Nose : side == "L" ? Left : Right;
        static int Gate(string owner) => owner == "belly_F" ? Nose : owner == "gearbay_L" ? Left : owner == "gearbay_R" ? Right : owner == "bay_L" ? BayLeft : owner == "bay_R" ? BayRight : -1;

        /// <summary>Reads Unseen.bin beside the art, in the same order, and makes the shorter copies while the model is built.</summary>
        internal sealed class Maker
        {
            readonly BinaryReader input;
            readonly List<(MeshFilter filter, MeshRenderer renderer, Mesh full, Mesh whole, Mesh shut, int gate, bool drop, bool faint)> rows =
                new List<(MeshFilter, MeshRenderer, Mesh, Mesh, Mesh, int, bool, bool)>();
            int left, flag, count;
            byte[] first, second;
            bool usable = true;
            internal int Before, Whole, Behind;     // near level: triangles of the full art, of a whole aircraft, and with all doors shut

            internal Maker()
            {
                input = new BinaryReader(typeof(Interior).Assembly.GetManifestResourceStream("F35A.Unseen") ?? throw new InvalidDataException("F35A.Unseen is missing"));
                if (new string(input.ReadChars(4)) != "F35U" || input.ReadInt32() != 1) throw new InvalidDataException("F35A.Unseen has another format");
                input.ReadInt32();
            }
            internal void Level(int meshes)
            {
                if (!usable) return;
                left = input.ReadInt32();
                if (left != meshes) Refuse("a level has " + meshes + " meshes, the list " + left);
            }
            // The list belongs to one packed art. With any other the aircraft is drawn in full, and the log says so.
            void Refuse(string why) { usable = false; first = second = null; flag = 0; Log.Error("Hidden triangles stay drawn: " + why + ". Run Source/Art/unseen.py again"); }
            internal void Next(int[] indices)
            {
                flag = 0; first = second = null; count = indices.Length / 3;
                if (!usable) return;
                flag = input.ReadByte();
                int triangles = input.ReadInt32(); uint print = input.ReadUInt32(), sum = 0;
                unchecked { for (int i = 0; i < indices.Length; i++) sum += (uint)indices[i] * (uint)(i + 1); }
                if (triangles != count || print != sum) { Refuse("the triangles differ"); return; }
                if ((flag & 1) != 0) first = input.ReadBytes((count + 7) / 8);
                if ((flag & 2) != 0) second = input.ReadBytes((count + 7) / 8);
            }
            static Mesh Shorter(byte[] hidden, string name, Vector3[] verts, Vector3[] normals, Vector2[] uv, Vector4[] tangents, int[] indices)
            {
                if (hidden == null) return null;
                var place = new int[verts.Length]; var kept = new List<int>(); var tri = new List<int>(indices.Length);
                for (int t = 0; t < indices.Length / 3; t++)
                {
                    if ((hidden[t >> 3] >> (t & 7) & 1) != 0) continue;
                    for (int c = 0; c < 3; c++)
                    {
                        int v = indices[t * 3 + c];
                        if (place[v] == 0) { kept.Add(v); place[v] = kept.Count; }
                        tri.Add(place[v] - 1);
                    }
                }
                var mesh = new Mesh { name = name, indexFormat = kept.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.vertices = kept.Select(v => verts[v]).ToArray(); mesh.normals = kept.Select(v => normals[v]).ToArray(); mesh.uv = kept.Select(v => uv[v]).ToArray();
                // The tangents of the full mesh, or the finish would change where a neighbour is gone.
                if (tangents.Length > 0) mesh.tangents = kept.Select(v => tangents[v]).ToArray();
                mesh.triangles = tri.ToArray();
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                return mesh;
            }
            internal void Add(MeshFilter filter, MeshRenderer renderer, Mesh mesh, string owner, int level, Vector3[] verts, Vector3[] normals, Vector2[] uv, Vector4[] tangents, int[] indices)
            {
                var whole = Shorter(first, mesh.name + "_whole", verts, normals, uv, tangents, indices);
                var shut = Shorter(second, mesh.name + "_shut", verts, normals, uv, tangents, indices);
                bool drop = (flag & 4) != 0, faint = (flag & 8) != 0 && renderer.shadowCastingMode == ShadowCastingMode.On;
                if (level == 0)
                {
                    int now = whole ? (int)whole.GetIndexCount(0) / 3 : count;
                    Before += count; Whole += now; Behind += drop ? 0 : shut ? (int)shut.GetIndexCount(0) / 3 : now;
                }
                if (whole || shut || drop || faint) rows.Add((filter, renderer, mesh, whole, shut, Gate(owner), drop, faint));
            }
            internal void Install(Aircraft a, IEnumerable<UnitPart> parts)
            {
                if (usable && input.BaseStream.Position != input.BaseStream.Length) Log.Error("F35A.Unseen is longer than the art");
                input.Dispose();
                var i = a.gameObject.AddComponent<Interior>();
                i.aircraft = a; i.parts = parts.ToArray();
                i.filters = rows.Select(r => r.filter).ToArray(); i.renderers = rows.Select(r => r.renderer).ToArray();
                i.full = rows.Select(r => r.full).ToArray(); i.whole = rows.Select(r => r.whole).ToArray(); i.shut = rows.Select(r => r.shut).ToArray();
                i.gate = rows.Select(r => r.gate).ToArray(); i.drop = rows.Select(r => r.drop).ToArray(); i.faint = rows.Select(r => r.faint).ToArray();
                Rigging.Log($"hidden triangles: near level {Before}, whole aircraft {Whole}, doors shut {Behind}; {rows.Count} meshes switch, {rows.Count(r => r.drop)} rest behind shut doors, {rows.Count(r => r.faint)} cast no shadow (all levels)");
            }
        }
    }
}
