using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace YF23
{
    /// <summary>
    /// Draws only what can be seen. Half of the modelled hardware lies behind a whole skin and shut doors, and costs its triangles in the
    /// normals, colour and shadow picture all the same. The hub mesh holds the bay walls together with everything else of its part, so a mesh is
    /// taken apart while the model is built: one renderer for the pieces that can be seen, one for those that no direction shows in any pose,
    /// and one or two for those that show only while certain doors stand open. Nothing is stored twice, and the finish of a piece does not change.
    /// While every part of this aircraft is attached and unhurt, the hidden renderers are off. The first damage, tear, broken link or ejection
    /// switches all of them on in the same call; after a full repair they go off again. Doors: open the gate first, then move.
    /// A mesh whose own shadow is smaller than the shadow map can show casts none while the aircraft is whole.
    /// Unseen.bin (Source/Art/unseen.py) names the triangles; it is measured on the packed art.
    /// Uses Renderer.enabled, never forceRenderingOff, which belongs to the stores of a bay and to the probe.
    /// </summary>
    public sealed class Interior : MonoBehaviour
    {
        internal const int Nose = 0, Left = 1, Right = 2, BayFront = 3;     // the main bay follows the front bay, as in StoreBay
        public Aircraft aircraft;
        public UnitPart[] parts;
        // One row per renderer that is switched. doors = bits of the gates that must all be shut to hide it, 0: hidden whenever the aircraft is whole, -1: never.
        public MeshRenderer[] renderers;
        public int[] doors;
        public bool[] faint;                        // no shadow of its own worth a draw
        int closed;                                 // bits; nothing is hidden before the owner of a gate has said so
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
        void Turn(bool now)
        {
            sound = now;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (faint[i] && renderers[i]) renderers[i].shadowCastingMode = now ? ShadowCastingMode.Off : ShadowCastingMode.On;
                Set(i);
            }
        }
        void Set(int i)
        {
            var r = renderers[i];
            if (!r || doors[i] < 0) return;
            bool drawn = !sound || (doors[i] & ~closed) != 0;
            if (r.enabled != drawn) r.enabled = drawn;
        }

        /// <summary>Called by the owner of the doors: shut = nothing behind them can be seen.</summary>
        internal void Shut(int gate, bool value)
        {
            int bit = 1 << gate;
            if ((closed & bit) != 0 == value) return;
            closed ^= bit;
            if (sound) for (int i = 0; i < renderers.Length; i++) if (doors[i] > 0 && (doors[i] & bit) != 0) Set(i);
        }
        /// <summary>Gate of a leg: F, L or R as in GearLeg.Side.</summary>
        internal static int Leg(string side) => side == "F" ? Nose : side == "L" ? Left : Right;

        /// <summary>Triangles of one mesh that share the same doors.</summary>
        internal struct Piece
        {
            internal int doors;
            internal bool faint;
            internal int[] indices;
            internal string suffix;
        }

        /// <summary>Reads Unseen.bin beside the art, in the same order, and takes the meshes apart while the model is built.</summary>
        internal sealed class Maker
        {
            readonly BinaryReader input;
            readonly List<(MeshRenderer renderer, int doors, bool faint)> rows = new List<(MeshRenderer, int, bool)>();
            bool usable = true;
            int all, whole, shut;                   // near level: triangles of the full art, of a whole aircraft, and with all doors shut

            internal Maker()
            {
                input = new BinaryReader(typeof(Interior).Assembly.GetManifestResourceStream("YF23.Unseen") ?? throw new InvalidDataException("YF23.Unseen is missing"));
                if (new string(input.ReadChars(4)) != "Y23U" || input.ReadInt32() != 1) throw new InvalidDataException("YF23.Unseen has another format");
                input.ReadInt32();
            }
            internal void Level(int meshes)
            {
                if (!usable) return;
                int listed = input.ReadInt32();
                if (listed != meshes) Refuse("a level has " + meshes + " meshes, the list " + listed);
            }
            // The list belongs to one packed art. With any other the aircraft is drawn in full, and the log says so.
            void Refuse(string why) { usable = false; Log.Error("Hidden triangles stay drawn: " + why + ". Run Source/Art/unseen.py again"); }

            /// <summary>The pieces of the next mesh of the file, never an empty one.</summary>
            internal List<Piece> Next(int[] indices, int level)
            {
                var made = new List<Piece>(4);
                int count = indices.Length / 3;
                if (!usable) { made.Add(new Piece { doors = -1, indices = indices, suffix = "" }); return made; }
                int triangles = input.ReadInt32(); uint print = input.ReadUInt32(), sum = 0;
                unchecked { for (int i = 0; i < indices.Length; i++) sum += (uint)indices[i] * (uint)(i + 1); }
                if (triangles != count || print != sum) { Refuse("the triangles differ"); return Next(indices, level); }
                bool faint = input.ReadByte() != 0;
                int pieces = input.ReadByte();
                byte[] taken = pieces > 0 ? new byte[(count + 7) / 8] : null;
                for (int k = 0; k < pieces; k++)
                {
                    int doors = input.ReadByte(); bool own = input.ReadByte() != 0;
                    var bits = input.ReadBytes((count + 7) / 8);
                    for (int i = 0; i < bits.Length; i++) taken[i] |= bits[i];
                    var part = Pick(indices, bits, true);
                    if (part.Length > 0) made.Add(new Piece { doors = doors, faint = own, indices = part, suffix = doors == 0 ? "_unseen" : "_behind" + doors });
                }
                var rest = taken == null ? indices : Pick(indices, taken, false);
                if (rest.Length > 0) made.Insert(0, new Piece { doors = -1, faint = faint, indices = rest, suffix = "" });
                if (level == 0)
                {
                    all += count;
                    foreach (var p in made) { if (p.doors != 0) whole += p.indices.Length / 3; if (p.doors < 0) shut += p.indices.Length / 3; }
                }
                return made;
            }
            static int[] Pick(int[] indices, byte[] bits, bool set)
            {
                int n = 0, count = indices.Length / 3;
                for (int t = 0; t < count; t++) if ((bits[t >> 3] >> (t & 7) & 1) != 0 == set) n += 3;
                var kept = new int[n];
                for (int t = 0, k = 0; t < count; t++)
                    if ((bits[t >> 3] >> (t & 7) & 1) != 0 == set) { kept[k++] = indices[t * 3]; kept[k++] = indices[t * 3 + 1]; kept[k++] = indices[t * 3 + 2]; }
                return kept;
            }
            /// <summary>Corners used by these triangles only. The pieces share none, so normals and tangents stay what they were.</summary>
            internal static void Pack(ref Vector3[] verts, ref Vector3[] normals, ref Vector2[] uv, ref int[] indices)
            {
                var place = new int[verts.Length]; int n = 0;
                var to = new int[indices.Length];
                for (int i = 0; i < indices.Length; i++) { int v = indices[i]; if (place[v] == 0) place[v] = ++n; to[i] = place[v] - 1; }
                if (n == verts.Length) return;
                var a = new Vector3[n]; var b = new Vector3[n]; var c = new Vector2[n];
                for (int v = 0; v < place.Length; v++) if (place[v] > 0) { int k = place[v] - 1; a[k] = verts[v]; b[k] = normals[v]; c[k] = uv[v]; }
                verts = a; normals = b; uv = c; indices = to;
            }
            internal void Add(MeshRenderer renderer, Piece piece)
            {
                bool faint = piece.faint && renderer.shadowCastingMode == ShadowCastingMode.On;
                if (piece.doors >= 0 || faint) rows.Add((renderer, piece.doors, faint));
            }
            internal void Install(Aircraft a, IEnumerable<UnitPart> parts)
            {
                if (usable && input.BaseStream.Position != input.BaseStream.Length) Log.Error("YF23.Unseen is longer than the art");
                input.Dispose();
                var i = a.gameObject.AddComponent<Interior>();
                i.aircraft = a; i.parts = parts.ToArray();
                i.renderers = rows.Select(r => r.renderer).ToArray(); i.doors = rows.Select(r => r.doors).ToArray(); i.faint = rows.Select(r => r.faint).ToArray();
                Rigging.Log($"hidden triangles: near level {all}, whole aircraft {whole}, doors shut {shut}; {rows.Count(r => r.doors >= 0)} meshes switch, {rows.Count(r => r.faint)} cast no shadow (all levels)");
            }
        }
    }
}
