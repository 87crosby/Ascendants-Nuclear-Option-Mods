// Shared by the editor preview and the cockpit runtime. The glass is the local XY
// plane, with the pilot on its -Z side. Housing dimensions are in millimetres.
using System.Collections.Generic;
using UnityEngine;

namespace MIG31.Runtime
{
    internal static class DisplayBezel
    {
        // Centres of ISW_BLACK, ISW_METAL, ISW_WHITE and ISW_EMIT_GREEN on
        // the original Cockpit085 instrument sheet. Each patch has its own UVs.
        const float Rubber = .816f, Alloy = .842f, Enamel = .892f, Green = .973f;

        internal static Mesh Glass()
        {
            var m = new Mesh { name = "MIG31_DisplayGlass" };
            m.vertices = new[] {
                new Vector3(-.114f,-.112f,0), new Vector3(-.114f,.112f,0),
                new Vector3( .114f, .112f,0), new Vector3( .114f,-.112f,0)
            };
            m.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            m.triangles = new[] { 0,1,2, 0,2,3 };
            m.RecalculateTangents();
            m.RecalculateBounds();
            return m;
        }

        internal static Mesh Build()
        {
            var b = new Builder();
            b.Housing();
            foreach (int side in new[] { -1, 1 })
            {
                for (int i = 0; i < 8; i++)
                    b.Key(side * 128, (i - 3.5f) * 27, side, 0);
                for (int i = 0; i < 6; i++)
                    b.Key((i - 2.5f) * 36, side * 130, 0, side);
                b.Knob(side * 123, -131, side);
                b.Screw(side * 128, 130, 3.8f, side * .57f);
                b.Screw(side * 133, 111, 2.65f, 1.1f - side);
                b.Screw(side * 133, -111, 2.65f, .45f + side);
                b.Screw(side * 106, -140, 2.4f, -.64f * side);
            }
            return b.Finish();
        }

        sealed class Builder
        {
            readonly List<Vector3> points = new List<Vector3>();
            readonly List<Vector3> normals = new List<Vector3>();
            readonly List<Color> colors = new List<Color>();
            readonly List<Vector2> uv = new List<Vector2>();
            readonly List<int> indices = new List<int>();

            internal Mesh Finish()
            {
                var m = new Mesh { name = "MIG31_DisplayBezel" };
                m.SetVertices(points);
                m.SetNormals(normals);
                m.SetColors(colors);
                m.SetUVs(0,uv);
                m.SetTriangles(indices,0);
                m.RecalculateTangents();
                m.RecalculateBounds();
                return m;
            }

            void Vertex(Vector3 p, Vector3 n, float ao, float u, float v)
            {
                points.Add(p * .001f);
                normals.Add(n);
                colors.Add(new Color(ao,ao,ao,1));
                uv.Add(new Vector2(u,v));
            }

            // Counterclockwise section loops, traversed from the rear of the
            // casting around the outside and then inwards towards the glass.
            static Vector3[] Rect(float x, float y, float z, float w, float h, float cut)
            {
                return new[] {
                    new Vector3(x-w+cut,y-h,z), new Vector3(x+w-cut,y-h,z),
                    new Vector3(x+w,y-h+cut,z), new Vector3(x+w,y+h-cut,z),
                    new Vector3(x+w-cut,y+h,z), new Vector3(x-w+cut,y+h,z),
                    new Vector3(x-w,y+h-cut,z), new Vector3(x-w,y-h+cut,z)
                };
            }

            static Vector3[] Circle(float x, float y, float z, float r, int count, float flute = 0)
            {
                var loop = new Vector3[count];
                for (int i = 0; i < count; ++i)
                {
                    float a = 2 * Mathf.PI * i / count;
                    float radius = r - (i % 2) * flute;
                    loop[i] = new Vector3(x + radius * Mathf.Cos(a), y + radius * Mathf.Sin(a), z);
                }
                return loop;
            }

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float swatch, float ao)
            {
                int k = points.Count;
                Vector3 n = Vector3.Cross(b-a,d-a).normalized;
                Vertex(a,n,ao,swatch-.001f,.475f);
                Vertex(b,n,ao,swatch-.001f,.477f);
                Vertex(c,n,ao,swatch+.001f,.477f);
                Vertex(d,n,ao,swatch+.001f,.475f);
                indices.Add(k); indices.Add(k+1); indices.Add(k+2);
                indices.Add(k); indices.Add(k+2); indices.Add(k+3);
            }

            Vector3[] Band(Vector3[] a, Vector3[] b, float swatch, float ao)
            {
                for (int i = 0; i < a.Length; ++i)
                {
                    int j = (i+1) % a.Length;
                    Quad(a[i],b[i],b[j],a[j],swatch,ao);
                }
                return b;
            }

            void Cap(Vector3[] ring, float swatch, float ao, bool rear = false)
            {
                int k = points.Count;
                Vector3 centre = (ring[0] + ring[ring.Length/2]) * .5f;
                float scale = .002f / (ring[0] - centre).magnitude;
                Vector3 n = rear ? Vector3.forward : Vector3.back;
                Vertex(centre,n,ao,swatch,.476f);
                foreach (var p in ring)
                    Vertex(p,n,ao,swatch + (p.x-centre.x)*scale,.476f + (p.y-centre.y)*scale);
                for (int i = 0; i < ring.Length; ++i)
                {
                    int j = (i+1) % ring.Length;
                    indices.Add(k);
                    indices.Add(k+1+(rear ? i : j));
                    indices.Add(k+1+(rear ? j : i));
                }
            }

            // Flush printed or engraved strokes on a plane normal to the eye.
            void Stroke(float x, float y, float z, float length, float width, float a, float swatch, float ao)
            {
                var p = new Vector3(x,y,z);
                var u = new Vector3(Mathf.Cos(a),Mathf.Sin(a),0) * (.5f*length);
                var v = new Vector3(-Mathf.Sin(a),Mathf.Cos(a),0) * (.5f*width);
                Quad(p-u-v,p-u+v,p+u+v,p+u-v,swatch,ao);
            }

            internal void Housing()
            {
                // A single continuous casting, including the dark back of the
                // screen recess. The sloping inner edge opens towards the eye.
                var r = Rect(0,0,43,139,146,7);
                Cap(r,Rubber,.55f,true);
                r = Band(r,Rect(0,0,40,142,149,8),Rubber,.62f);
                r = Band(r,Rect(0,0,9,142,149,8),Rubber,.71f);
                r = Band(r,Rect(0,0,8,141,148,7.5f),Rubber,.54f);
                r = Band(r,Rect(0,0,6.7f,141,148,7.5f),Rubber,.37f);
                r = Band(r,Rect(0,0,6.1f,142,149,8),Rubber,.66f);
                r = Band(r,Rect(0,0,1.5f,142,149,8),Rubber,.85f);
                r = Band(r,Rect(0,0,-1,139.5f,146.5f,6.5f),Rubber,.99f);
                r = Band(r,Rect(0,0,-1,138.6f,145.6f,6),Rubber,.87f);
                r = Band(r,Rect(0,0,.65f,137.8f,144.8f,5.5f),Rubber,.51f);
                r = Band(r,Rect(0,0,.65f,118.2f,117,3.5f),Rubber,.82f);
                r = Band(r,Rect(0,0,-1.45f,117.4f,116.1f,3.3f),Rubber,.77f);
                r = Band(r,Rect(0,0,-1.45f,116.6f,115.3f,2.8f),Alloy,.65f);
                r = Band(r,Rect(0,0,.32f,114.5f,112.5f,.72f),Rubber,.68f);
                r = Band(r,Rect(0,0,3,114.5f,112.5f,.72f),Rubber,.35f);
                Cap(r,Rubber,.24f);
                // Fine witness lines between the banks of keyways.
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int i = -3; i <= 3; i++)
                        Stroke(side * 122,27*i,.43f,i == 0 ? 5.5f : 3,.72f,0,Enamel,.65f);
                    for (int i = -2; i <= 2; i++)
                        Stroke(36*i,side * 121,.43f,i == 0 ? 5.5f : 3,.72f,Mathf.PI/2,Enamel,.65f);
                }
            }

            internal void Key(float x, float y, int sx, int sy)
            {
                // A narrow metal retaining lip, recessed boot and bevelled cap.
                float w = sx != 0 ? 6.1f : 7.7f, h = sx != 0 ? 7.5f : 6.4f;
                var r = Rect(x,y,.8f,w+2,h+2,2.5f);
                r = Band(r,Rect(x,y,.04f,w+1.55f,h+1.55f,2.1f),Rubber,.49f);
                r = Band(r,Rect(x,y,.04f,w+1.1f,h+1.1f,2),Alloy,.47f);
                r = Band(r,Rect(x,y,.39f,w,h,1.55f),Rubber,.33f);
                r = Band(r,Rect(x,y,-2.42f,w,h,1.55f),Rubber,.64f);
                r = Band(r,Rect(x,y,-3.56f,w-1.12f,h-1.12f,1.1f),Rubber,1);
                Cap(r,Rubber,.92f);
                Stroke(x-sx*.6f,y-sy*.6f,-3.81f,6.6f,1.85f,0,Green,1);
                // Moulded finger stop on the outside edge.
                float a = sx != 0 ? Mathf.PI/2 : 0;
                Stroke(x+sx*3.65f,y+sy*3.65f,-3.79f,7.5f,.9f,a,Rubber,.41f);
            }

            internal void Screw(float x, float y, float r, float angle)
            {
                var s = Circle(x,y,.95f,r+1,12);
                s = Band(s,Circle(x,y,.04f,r+.55f,12),Rubber,.53f);
                s = Band(s,Circle(x,y,.2f,r,12),Rubber,.34f);
                s = Band(s,Circle(x,y,-.86f,r*.81f,12),Alloy,.73f);
                Cap(s,Alloy,.93f);
                Stroke(x,y,-1.08f,1.48f*r,.29f*r,angle,Rubber,.28f);
            }

            internal void Knob(float x, float y, int side)
            {
                var foot = Circle(x,y,.9f,10.7f,24);
                foot = Band(foot,Circle(x,y,.02f,10.2f,24),Rubber,.56f);
                foot = Band(foot,Circle(x,y,-.28f,9.6f,24),Alloy,.61f);
                foot = Band(foot,Circle(x,y,-.28f,8.55f,24),Alloy,.74f);
                Cap(foot,Rubber,.46f);
                var k = Circle(x,y,-.15f,8,36,.8f);
                k = Band(k,Circle(x,y,-2.66f,8.1f,36,.81f),Rubber,.7f);
                k = Band(k,Circle(x,y,-3.66f,7,36,.7f),Rubber,1);
                k = Band(k,Circle(x,y,-3.66f,5.7f,36),Rubber,.87f);
                k = Band(k,Circle(x,y,-3.36f,5.3f,36),Rubber,.46f);
                Cap(k,Rubber,.75f);
                float a = Mathf.PI/2 + side*.49f;
                Stroke(x+4*Mathf.Cos(a),y+4*Mathf.Sin(a),-4,5,1.48f,a,Enamel,.98f);
                for (int i = -5; i <= 5; ++i)
                {
                    a = Mathf.PI/2 + i * .41f;
                    Stroke(x+12*Mathf.Cos(a),y+12*Mathf.Sin(a),.38f,
                           i%5 == 0 ? 2.6f : 1.45f,.89f,a,Enamel,.72f);
                }
            }
        }
    }
}
