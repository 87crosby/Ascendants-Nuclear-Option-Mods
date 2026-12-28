using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace B47M
{
    internal sealed class Model
    {
        readonly Airframe frame;
        readonly Aircraft aircraft;
        readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        Material lettering;
        Color32[] glow;
        readonly Dictionary<string, Material[]> finishes = new Dictionary<string, Material[]>();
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
        internal Material Glass => materials["Amber"];

        internal void Attach()
        {
            var files = new[] { "B47M.game", "B47M_LOD1.game", "B47M_LOD2.game", "B47M_LOD3.game" };
            for (int lod = 0; lod < files.Length; lod++)
            {
                using var r = Open(files[lod], "B47G");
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
                var node = new GameObject("B47M_LOD");
                node.transform.SetParent(anchor, false);
                var lod = node.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(.14f, rend[0].ToArray()), new LOD(.04f, rend[1].ToArray()),
                    new LOD(.012f, rend[2].ToArray()), new LOD(.0008f, rend[3].ToArray()) });
                lod.localReferencePoint = Vector3.zero;
                lod.size = 35.36f;

            }
            // Keep the native crew under an independent group so it follows
            // the seat on ejection. Never change the cockpit visibility flags.
            foreach (var pilot in aircraft.pilots)
            {
                if (!pilot) continue;
                var visible = pilot.GetComponentsInChildren<Renderer>(true)
                    .Where(r => r is MeshRenderer || r is SkinnedMeshRenderer).ToArray();
                // The pilot already owns a stock bucket. With the authored
                // seat installed, keep only the occupant and its skinning.
                if(frame.rig.seat.childCount>0)
                    foreach(var r in visible)
                        if(r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh && mf.sharedMesh.name=="ejectionSeat")
                            r.forceRenderingOff=true;
                var node = new GameObject("B47M_CrewLOD");
                node.transform.SetParent(pilot.transform, false);
                var crew = node.AddComponent<LODGroup>();
                crew.SetLODs(new[] { new LOD(.012f, visible) });
                crew.localReferencePoint = Vector3.zero;
                crew.size = 35.36f;
            }
            if(!left || !right)throw new InvalidDataException("B47 instrument surfaces missing");
            Displays.Install(aircraft,left,right);
            aircraft.GetComponent<Displays>().lettering = lettering;
            VideoDisplay.Install(aircraft,video);
            var sync=aircraft.gameObject.AddComponent<Weathering>();
            sync.paint=finishes["Paint"]; sync.hardware=finishes["Palette"]; sync.glass=finishes["Glass"];
            sync.renderers=lods.Values.SelectMany(levels=>levels).SelectMany(list=>list).OfType<MeshRenderer>().ToArray();
            sync.regions=sync.renderers.Select(r=>r.GetComponentInParent<UnitPart>(true)).ToArray();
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
            var look = Material(material, color, metallic, smooth);
            int[] letters = null;
            if (level == 0 && owner == "cockpit" && material == "Palette" && motion.IndexOf("Seat", StringComparison.Ordinal) < 0)
                indices = Letters.Split(glow, verts, uv, indices, out letters);
            string name = owner + "_" + motion + "_" + material + "_" + level;
            var mesh = new Mesh { name = name, indexFormat = nv > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = verts; mesh.normals = normals; mesh.uv = uv; mesh.triangles = indices;
            mesh.RecalculateBounds();
            if(level==2 && motion=="Canopy" && material=="Amber")
                frame.rig.BindShell(verts,indices);
            mesh.UploadMeshData(true);
            var go = new GameObject(name);
            go.layer = aircraft.gameObject.layer;
            go.transform.SetParent(anchor, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = look;
            if (color.a < .99f) renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (!lods.TryGetValue(anchor, out var lists)) lods[anchor] = lists = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
            lists[level].Add(renderer);
            if (letters != null && letters.Length > 0)
                lists[level].Add(Letters.Attach(go, lettering, verts, normals, uv, letters));
            if(level==0 && material=="ScreenL")left=renderer;
            if(level==0 && material=="ScreenR")right=renderer;
            if(level==0 && material=="ScreenCam")video=renderer;
        }

        Texture2D Texture(string file, bool linear, bool keepReadable = false)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear)
            { name = file, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (!texture.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, file)), !keepReadable))
                throw new InvalidDataException(file);
            return texture;
        }

        Material Material(string name, Color color, float metal, float smooth)
        {
            if (materials.TryGetValue(name, out var existing)) return existing;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (!shader) throw new InvalidDataException("No supported lit shader available");
            var mat = new Material(shader) { name = name };
            if(name.StartsWith("Screen", StringComparison.Ordinal)) { color=new Color(.008f,.023f,.028f,1f); smooth=.18f; }
            var tint = color.gamma;
            mat.color = tint;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Metallic", metal);
            mat.SetFloat("_Smoothness", smooth);
            mat.SetFloat("_Glossiness", smooth);
            if (name == "Paint")
            {
                var paint = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = "B47M_paint", filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                if (!paint.LoadImage(File.ReadAllBytes(Path.Combine(Plugin.DirectoryPath, "B47M_paint.png")), false))
                    throw new InvalidDataException("B47M_paint.png");
                paint.wrapMode = TextureWrapMode.Clamp;
                mat.mainTexture = paint;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", paint);
            }
            if (name == "Palette")
            {
                mat.mainTexture = Texture("B47M_colors.png", false, true);
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mat.mainTexture);
                var surface=Texture("B47M_surface.png", true, true);
                mat.SetTexture("_MetallicGlossMap", surface);
                // This keyword set has no shader variant in the player, so it never lights.
                // It stays because the set decides which variant the airframe is drawn with.
                if(mat.HasProperty("_EmissionMap") && mat.HasProperty("_EmissionColor"))
                {
                    var ink=((Texture2D)mat.mainTexture).GetPixels32();
                    var mask=surface.GetPixels32();
                    for(int i=0;i<ink.Length;i++)
                    {
                        int weight=mask[i].b;
                        ink[i]=new Color32((byte)(ink[i].r*weight/255),(byte)(ink[i].g*weight/255),
                            (byte)(ink[i].b*weight/255),255);
                    }
                    var backlight=new Texture2D(surface.width,surface.height,TextureFormat.RGBA32,false)
                        { name="B47M Legend lighting", filterMode=FilterMode.Point };
                    backlight.SetPixels32(ink);backlight.Apply(false,true);
                    mat.SetTexture("_EmissionMap",backlight);
                    mat.SetColor("_EmissionColor",new Color(.39f,.44f,.41f,1));
                    mat.EnableKeyword("_EMISSION");
                }
                // The finish texture's blue channel marks the legends, which light here.
                glow = surface.GetPixels32();
                lettering = Letters.Ink(shader, (Texture2D)mat.mainTexture, surface, glow);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP"); mat.EnableKeyword("_METALLICGLOSSMAP");
            }
            if (color.a < .99f)
            {
                mat.SetFloat("_Surface", 1); mat.SetFloat("_Mode", 3);
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0); mat.SetInt("_Cull", (int)CullMode.Off);
                mat.SetOverrideTag("RenderType", "Transparent"); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.EnableKeyword("_ALPHABLEND_ON"); mat.renderQueue = (int)RenderQueue.Transparent;
                mat.SetShaderPassEnabled("ShadowCaster", false);
            }
            if (name == "Amber")
            {
                // Intact glazing has just the outward blue face. From the pilot's
                // side no environment probe or specular layer covers the scenery.
                mat.SetFloat("_SpecularHighlights",0); mat.SetFloat("_EnvironmentReflections",0);
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                var cracked = DamageFinishes.BuildCrackedGlass(mat);
                mat.SetInt("_Cull",(int)CullMode.Back);
                finishes["Glass"] = new[] { mat, cracked[0], cracked[1] };
            }
            if (name == "Paint" || name == "Palette")
            {
                var variants = DamageFinishes.Build(mat, name == "Paint");
                finishes.Add(name, new[] { mat, variants[0], variants[1], variants[2] });
            }
            materials.Add(name, mat);
            return mat;
        }

        internal void BindColliders()
        {
            using var r = Open("B47M.hulls", "B47H");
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
                var mesh = new Mesh { name = "B47M_Collision_" + shape };
                mesh.vertices = points; mesh.triangles = tris; mesh.RecalculateBounds();
                var collider = anchor.GetComponents<MeshCollider>().FirstOrDefault(c => !c.isTrigger && !owned.Contains(c)) ??
                    anchor.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = null;
                collider.convex = true; collider.sharedMesh = mesh;
                if(shape=="cockpit.hood")frame.rig.BindHood(collider,points,tris);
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
            frame.rig.ownHull=contacts.shapes;
        }
    }
}

