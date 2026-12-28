using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace J36
{
    internal sealed class Model
    {
        readonly Airframe frame;
        readonly Aircraft aircraft;
        Paintwork look;
        readonly Dictionary<Transform, List<Renderer>[]> lods = new Dictionary<Transform, List<Renderer>[]>();

        internal Model(Airframe frame, Aircraft aircraft) { this.frame = frame; this.aircraft = aircraft; }

        static string Text(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
        static Vector3 Vector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        static BinaryReader Open(string file, string signature)
        {
            var r = new BinaryReader(File.OpenRead(Path.Combine(Plugin.DirectoryPath, file)));
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != signature || r.ReadInt32() != 1)
            {
                r.Dispose();
                throw new InvalidDataException(file);
            }
            return r;
        }

        MeshRenderer left,right,video;

        // Only the glass takes its tint from the mesh file.
        static Paintwork Prepare()
        {
            using var r = Open("J36.game", "J36G");
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                Text(r); Text(r); bool glass = Text(r) == "Amber";
                var tint = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                float metal = r.ReadSingle(), smooth = r.ReadSingle();
                if (glass) return new Paintwork(tint, metal, smooth);
                int nv = r.ReadInt32(), ni = r.ReadInt32();
                r.BaseStream.Seek(32L * nv + 4L * ni, SeekOrigin.Current);
            }
            throw new InvalidDataException("J36 canopy glass missing");
        }

        internal void Attach()
        {
            look = Prepare();
            bool hasFar = File.Exists(Path.Combine(Plugin.DirectoryPath, "J36_LOD2.game"));
            var files = hasFar ? new[] { "J36.game", "J36_LOD1.game", "J36_LOD2.game" } : new[] { "J36.game", "J36_LOD1.game" };
            for (int lod = 0; lod < files.Length; lod++)
            {
                using var r = Open(files[lod], "J36G");
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++) ReadMesh(r, lod);
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing art data");
            }
            foreach (var pair in lods)
            {
                var anchor = pair.Key;
                var rend = pair.Value;
                // A separate group follows each rigid, hinged, spinning, or detachable owner.
                // Use aircraft-scale screen height so all small parts switch at comparable distances.
                var node = new GameObject("J36_LOD");
                node.transform.SetParent(anchor, false);
                var lod = node.AddComponent<LODGroup>();
                var levels = new List<LOD> { new LOD(.14f, rend[0].ToArray()), new LOD(hasFar ? .04f : .0008f, rend[1].ToArray()) };
                if (hasFar) levels.Add(new LOD(.0008f, rend[2].ToArray()));
                lod.SetLODs(levels.ToArray());
                lod.localReferencePoint = Vector3.zero;
                lod.size = 24.6f;

            }
            if(!left || !right || !video)throw new InvalidDataException("J36 instrument surfaces missing");
            Displays.Install(aircraft,left,right,video);
            VideoDisplay.Install(aircraft,video);
            var sync=aircraft.gameObject.AddComponent<Weathering>();
            sync.paint=look.Paint; sync.mech=look.Mech; sync.palette=look.Palette; sync.glass=look.Glass;
            // Only the close level carries all the ribs and cells. More
            // distant levels retain the charred marks without a see-through shell.
            sync.farPaint=sync.paint.Select((mat,i)=>{
                if(i==0)return mat;
                var solid=new Material(mat){name=mat.name+"_Far"};
                solid.DisableKeyword("_ALPHATEST_ON");
                solid.SetFloat("_AlphaClip",0);
                solid.SetOverrideTag("RenderType","Opaque");
                solid.renderQueue=(int)RenderQueue.Geometry;
                return solid;
            }).ToArray();
            sync.renderers=lods.Values.SelectMany(levels=>levels).SelectMany(list=>list).OfType<MeshRenderer>().ToArray();
            sync.regions=sync.renderers.Select(r=>r.GetComponentInParent<UnitPart>(true)).ToArray();
            Plugin.Log("J36 materials ready in "+look.Milliseconds+" ms");
        }

        void ReadMesh(BinaryReader r, int level)
        {
            var owner = Text(r); var motion = Text(r); var material = Text(r);
            var color = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float metallic = r.ReadSingle(), smooth = r.ReadSingle();
            var anchor = frame.Owner(owner, motion);
            var wheelOffset=Vector3.zero;
            // Let each MeshFilter keep the local coordinates of its moving native parent.
            int nv = r.ReadInt32(), ni = r.ReadInt32();
            var verts = new Vector3[nv]; var normals = new Vector3[nv]; var uv = new Vector2[nv];
            for (int i = 0; i < nv; i++)
            {
                verts[i] = anchor.InverseTransformPoint(frame.World(Vector(r) + wheelOffset));
                normals[i] = anchor.InverseTransformDirection(aircraft.transform.TransformDirection(Vector(r))).normalized;
                uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
            }
            var indices = new int[ni];
            for (int i = 0; i < ni; i++) indices[i] = r.ReadInt32();
            string name = owner + "_" + motion + "_" + material + "_" + level;
            var mesh = new Mesh { name = name, indexFormat = nv > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.triangles = indices;
            if (material == "Paint" || material == "Mech") mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            var go = new GameObject(name);
            go.layer = frame.parts[owner].gameObject.layer;
            go.transform.SetParent(anchor, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = look.Get(material);
            if (color.a < .99f) renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (!lods.TryGetValue(anchor, out var lists)) lods[anchor] = lists = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
            lists[level].Add(renderer);
            if(level==0 && material=="ScreenL")left=renderer;
            if(level==0 && material=="ScreenR")right=renderer;
            if(level==0 && material=="ScreenV")video=renderer;
        }

        internal void BindColliders()
        {
            using var r = Open("J36.hulls", "J36H");
            var owned = new HashSet<Collider>();
            int count = r.ReadInt32();
            for (int k = 0; k < count; k++)
            {
                string shape = Text(r);
                int suffix = shape.IndexOf('.');
                string owner = suffix < 0 ? shape : shape.Substring(0, suffix);
                var anchor = frame.ColliderOwner(owner);
                int n = r.ReadInt32(), ni = r.ReadInt32();
                var points = new Vector3[n]; var tris = new int[ni];
                var statusVertices = new Vector2[n];
                for (int j = 0; j < n; j++)
                {
                    var position = Vector(r);
                    statusVertices[j] = new Vector2(position.x, position.z);
                    points[j] = anchor.InverseTransformPoint(frame.World(position));
                }
                for (int j = 0; j < ni; j++) tris[j] = r.ReadInt32();
                frame.panel.Add(anchor.name, statusVertices, tris);
                var mesh = new Mesh { name = "J36_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                owned.Add(collider);
            }
            // Native contact hulls are replaced on their original unit parts.
            // Functional sensor triggers and landing-gear contacts stay with their native components.
            foreach (var part in aircraft.GetComponentsInChildren<UnitPart>(true))
                foreach (var collider in part.GetComponents<Collider>())
                    if (!owned.Contains(collider) && !collider.isTrigger) collider.enabled = false;
            var contacts = aircraft.gameObject.AddComponent<HullContacts>();
            contacts.shapes = aircraft.GetComponentsInChildren<Collider>(true)
                .Where(c => !c.isTrigger && (c.enabled || c.GetComponent<LandingGear>())).ToArray();
            contacts.owners = contacts.shapes.Select(c => c.GetComponentInParent<UnitPart>(true)).ToArray();
        }
    }
}

