// Original engraved gauges and switch hardware. All geometry in metres; front faces towards -Z.
// A single atlas and batched meshes keep the number of renderers independent of the key count.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace IL76Runtime
{
    internal static partial class IL76DeckArt
    {
        static Texture2D atlas;
        static Material master;
        public static Vector2 UV(string tile, float x, float y)
        {
            Rect r = Region[tile];
            return new Vector2((r.x + 2 + (r.width - 4) * x) / 2048, (r.y + 2 + (r.height - 4) * y) / 2048);
        }
        public static Material Make(Renderer source)
        {
            if (!atlas)
            {
                using (var file = typeof(IL76DeckArt).Assembly.GetManifestResourceStream("IL76Instruments.png"))
                using (var stream = new System.IO.MemoryStream())
                {
                    file.CopyTo(stream);
                    atlas = new Texture2D(2, 2, TextureFormat.RGB24, true, false);
                    if (!ImageConversion.LoadImage(atlas, stream.ToArray(), true)) throw new Exception("Unreadable gauge atlas");
                    atlas.name = "IL76 Engraving";
                    atlas.wrapMode = TextureWrapMode.Clamp;
                    atlas.filterMode = FilterMode.Trilinear;
                    atlas.anisoLevel = 8;
                }
            }
            if (!master)
            {
                foreach (var r in source.transform.root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Material m = r.sharedMaterial;
                    if (!m || !m.shader || !IL76CockpitLogic.IsNativeTacKeywordSet(m.shaderKeywords) ||
                        m.mainTexture is RenderTexture || (m.HasProperty("_EmissionMap") && m.GetTexture("_EmissionMap") is RenderTexture)) continue;
                    master = new Material(m);
                    master.shaderKeywords = IL76CockpitLogic.NativeTacKeywords();
                    break;
                }
                if (!master) master = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default"));
                foreach (string p in new [] { "_BaseMap", "_MainTex", "_EmissionMap" })
                    if (master.HasProperty(p)) { master.SetTexture(p, atlas); master.SetTextureScale(p, Vector2.one); master.SetTextureOffset(p, Vector2.zero); }
                foreach (string p in new [] { "_Smoothness", "_Metallic", "_Glossiness" }) if (master.HasProperty(p)) master.SetFloat(p, 0);
                foreach (string p in new [] { "_BaseColor", "_Color" }) if (master.HasProperty(p)) master.SetColor(p, master.HasProperty("_EmissionColor") ? new Color(.045f,.045f,.045f) : Color.white);
            }
            var copy = new Material(master) { name = "IL76 instrument faces", shaderKeywords = master.shaderKeywords };
            Gain(copy, 1);
            return copy;
        }
        public static void Gain(Material material, float level)
        {
            if (!material) return;
            float c = Mathf.Clamp(level, .2f, 1.3f) * IL76CockpitConfig.EmissionValue;
            material.SetColor(material.HasProperty("_EmissionColor") ? "_EmissionColor" : "_Color", new Color(c,c,c,1));
        }

        public static MeshRenderer Render(Transform parent, int layer, Mesh mesh, Material material, string name)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.enabled = false;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.sharedMaterial = material;
            return r;
        }
    }

    // R and U point right and up in the reader's view. All engraving stays registered to its carrier.
    internal sealed class DeckMesh
    {
        public Vector3 O, R = Vector3.right, U = Vector3.up, N = Vector3.back;
        public readonly List<Vector3> Points = new List<Vector3>();
        public readonly List<Vector2> UV = new List<Vector2>();
        readonly List<int> indices = new List<int>();
        public void Frame(Vector3 origin, Vector3 right, Vector3 up)
        {
            O = origin; R = right; U = up; N = -Vector3.Cross(R,U).normalized;
        }
        public Vector3 At(float x, float y, float z) => O + R*x + U*y + N*z;
        public Mesh Finish(string name, bool dynamic = false)
        {
            var m = new Mesh { name = name };
            if (Points.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            if (dynamic) m.MarkDynamic();
            m.SetVertices(Points); m.SetUVs(0, UV); m.SetTriangles(indices, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
        public void Map(int k, string tile)
        {
            UV[k] = IL76DeckArt.UV(tile,0,0);
            UV[k+1] = IL76DeckArt.UV(tile,0,1);
            UV[k+2] = IL76DeckArt.UV(tile,1,1);
            UV[k+3] = IL76DeckArt.UV(tile,1,0);
        }
        public int Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, string tile)
        {
            int k = Points.Count;
            Points.Add(a); Points.Add(b); Points.Add(c); Points.Add(d);
            for(int i=0;i<4;i++) UV.Add(default);
            Map(k,tile);
            indices.Add(k); indices.Add(k+1); indices.Add(k+2);
            indices.Add(k+2); indices.Add(k+3); indices.Add(k);
            return k;
        }
        public int Face(float x,float y,float z,float w,float h,string tile)
        {
            float a=x-w*.5f,b=x+w*.5f,c=y-h*.5f,d=y+h*.5f;
            return Quad(At(a,c,z), At(a,d,z), At(b,d,z), At(b,c,z), tile);
        }
        public int Key(float x,float y,float z,float w,float h,float depth,float bevel,string tile)
        {
            float a=x-w*.5f,b=x+w*.5f,c=y-h*.5f,d=y+h*.5f;
            float i=a+bevel,j=b-bevel,l=c+bevel,u=d-bevel,t=z+depth;
            Quad(At(a,c,z), At(a,d,z), At(i,u,t), At(i,l,t), "@edge");
            Quad(At(a,d,z), At(b,d,z), At(j,u,t), At(i,u,t), "@alloy");
            Quad(At(b,d,z), At(b,c,z), At(j,l,t), At(j,u,t), "@body");
            Quad(At(b,c,z), At(a,c,z), At(i,l,t), At(j,l,t), "@black");
            return Face(x,y,t,j-i,u-l,tile);
        }
        public void Disc(float x,float y,float z,float radius,string tile, int sides=48)
        {
            int k=Points.Count;
            Points.Add(At(x,y,z)); UV.Add(IL76DeckArt.UV(tile,.5f,.5f));
            for (int i=0;i<sides;i++)
            {
                float a=i*2*Mathf.PI/sides,s=Mathf.Sin(a),c=Mathf.Cos(a);
                Points.Add(At(x+s*radius,y+c*radius,z));
                UV.Add(IL76DeckArt.UV(tile,.5f+s*.5f,.5f+c*.5f));
                indices.Add(k); indices.Add(k+1+i); indices.Add(k+1+(i+1)%sides);
            }
        }
        public void Stud(float x,float y,float z,float radius)
        {
            Disc(x,y,z,radius,"@black",10);
            Disc(x,y,z+.00035f,radius*.76f,"@screw",10);
            Face(x,y,z+.0006f,radius*1.14f,radius*.3f,"@body");
        }
        // A bezel must have a physical hole. A full backing disc can write over
        // the instrument at distant world coordinates even with millimetres of relief.
        public void Rim(float inner,float outer,float z,string tile)
        {
            for(int j=0;j<64;j++)
            {
                float a=j*(2f*Mathf.PI/64), b=(j+1)*(2f*Mathf.PI/64);
                var d=new Vector3(Mathf.Sin(a),Mathf.Cos(a),0);
                var e=new Vector3(Mathf.Sin(b),Mathf.Cos(b),0);
                var c=Vector3.back*z;
                Quad(c+d*inner,c+d*outer,c+e*outer,c+e*inner,tile);
            }
        }
        public void Append(DeckMesh part, Matrix4x4 local)
        {
            int offset=Points.Count;
            foreach (var pt in part.Points) Points.Add(local.MultiplyPoint3x4(pt));
            foreach (var index in part.indices) indices.Add(offset+index);
            UV.AddRange(part.UV);
        }
    }

    // Clipping the printed sphere in UV space gives continuous pitch travel over the full
    // pitch window, independent of the number, winding or UVs of triangles on the stock slab.
    internal sealed class IL76DialFace
    {
        readonly Material material;
        readonly Vector3[] vertices, housing;
        readonly Matrix4x4 intoMesh;
        readonly int fixedStart;
        Quaternion lastTurn=Quaternion.identity;
        readonly float radius;
        readonly Vector2[] baseUV, liveUV;
        public Mesh Mesh { get; }
        public Material Material => material;
        public IL76DialFace(int i, Transform pivot, MeshRenderer source)
        {
            material = IL76DeckArt.Make(source);
            radius = IL76CockpitData.DialAperture[i];
            var live=new DeckMesh();
            // Express geometry in renderer coordinates, including any bake-time pivot offset.
            // Stay in the hierarchy. A world-space round trip at distant map positions
            // can bury a horizon or pointer beneath its dial by several millimetres.
            var toPivot=Matrix4x4.identity;
            for(var child=source.transform;child!=pivot;child=child.parent)
                toPivot=Matrix4x4.TRS(child.localPosition,child.localRotation,child.localScale)*toPivot;
            var t=intoMesh=toPivot.inverse * Matrix4x4.Translate(new Vector3(0,0,-.0025f));
            live.Frame(new Vector3(0,0,-.00055f),Vector3.right,Vector3.up);
            var ring=new DeckMesh();
            ring.Rim(.0328f,.0339f,-.00095f,"@alloy");
            ring.Rim(.0300f,.0328f,-.00076f,"@black");
            ring.Rim(radius,.0300f,-.00059f,"@edge");
            // A stepped retaining collar with flush screw heads. Everything stays
            // outside the rotating card and shares its compensated transform.
            ring.Rim(.0317f,.0323f,.00045f,"@alloy");
            ring.Rim(.0323f,.0333f,.00018f,"@body");
            for(int j=0;j<4;j++)
            {
                float a=(45+90*j)*Mathf.Deg2Rad;
                ring.Stud(.0318f*Mathf.Sin(a),.0318f*Mathf.Cos(a),.00065f,.00155f);
            }
            bool attitude=IL76CockpitData.DialKind[i]==1;
            if (attitude)
            {
                live.Disc(0,0,.0005f,radius,":ADI",64);
                // Fixed aircraft and bank scale in front of the moving horizon.
                for(int a=-60;a<=60;a+=10)
                {
                    float r=a*Mathf.Deg2Rad;
                    Vector3 rad=new Vector3(Mathf.Sin(r),Mathf.Cos(r),0);
                    ring.Frame(rad*.0272f,new Vector3(rad.y,-rad.x,0),rad);
                    ring.Face(0,0,.0021f,a==0?.0028f:.00145f,a%30==0?.0042f:.002f,a==0?"@gold":"@white");
                }
                ring.Frame(Vector3.zero,Vector3.right,Vector3.up);
                for(int s=-1;s<=1;s+=2)
                {
                    ring.Face(.014f*s,0,.0023f,.013f,.0036f,"@black");
                    ring.Face(.014f*s,0,.0026f,.012f,.0018f,"@gold");
                    ring.Face(.0089f*s,-.0016f,.0027f,.0018f,.0045f,"@gold");
                }
                ring.Disc(0,0,.0027f,.0026f,"@black",16);
                ring.Disc(0,0,.00295f,.00165f,"@gold",16);
            }
            else
            {
                ring.Disc(0,0,-.00028f,radius,IL76CockpitData.DialSource[i]=="Speed"?":ASI":":ALT",64);
                var rot=Quaternion.AngleAxis(IL76CockpitData.DialRestDeg[i],Vector3.forward);
                live.Frame(live.O,rot*Vector3.right,rot*Vector3.up);
                live.Key(0,.0075f,.0001f,.0037f,.031f,.00055f,.00032f,"@white");
                live.Quad(live.At(-.00155f,.019f,.00074f),live.At(-.00035f,.027f,.00074f),
                    live.At(.00035f,.027f,.00074f),live.At(.00155f,.019f,.00074f),"@bright");
                live.Disc(0,0,.00086f,.0044f,"@alloy",24);
                live.Disc(0,0,.00121f,.0035f,"@dark",24);
                live.Disc(0,0,.00150f,.00115f,"@gold",16);
            }
            // A separate renderer for the overlay gives a different rounded world
            // matrix from the pointer at large map coordinates. Keep both layers
            // in one draw, counter-rotating only the case and the fixed reticle.
            var combined=new DeckMesh();
            combined.Append(live,t);
            fixedStart=combined.Points.Count;
            combined.Append(ring,t);
            housing=ring.Points.ToArray();
            vertices=combined.Points.ToArray();
            if (attitude) { baseUV=combined.UV.ToArray(); liveUV=(Vector2[])baseUV.Clone(); }
            Mesh=combined.Finish("IL76 "+IL76CockpitData.DialId[i],true);
            if (attitude) Shift(0);
        }
        public void KeepLevel(Quaternion turn)
        {
            if (turn.Equals(lastTurn)) return;
            lastTurn=turn;
            var fixedToMesh=intoMesh * Matrix4x4.Rotate(Quaternion.Inverse(turn));
            for(int i=0;i<housing.Length;i++) vertices[fixedStart+i]=fixedToMesh.MultiplyPoint3x4(housing[i]);
            Mesh.vertices=vertices;
        }
        public void Shift(float metres)
        {
            float mid=IL76DeckArt.UV(":ADI",.5f,.5f).y;
            float offset=(IL76DeckArt.UV(":ADI",.5f,1).y-mid)*.5f*Mathf.Clamp(metres/radius,-1,1);
            for(int i=0;i<fixedStart;i++)
                liveUV[i]=new Vector2(baseUV[i].x,mid+.5f*(baseUV[i].y-mid)-offset);
            Mesh.uv=liveUV;
        }
        public void Gain(float v) => IL76DeckArt.Gain(material,v);
        public void Dispose()
        {
            if (Mesh) Object.Destroy(Mesh);
            if (material) Object.Destroy(material);
        }
    }
}
