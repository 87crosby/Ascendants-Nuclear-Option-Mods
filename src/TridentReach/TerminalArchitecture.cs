using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    internal static class TerminalArchitecture
    {
        private static readonly string[] Ports = { "Southwatch", "Crosswind", "Northreach" };

        internal static Dictionary<Transform,BuildingHull> Build(Transform map)
        {
            var hulls = new Dictionary<Transform,BuildingHull>();
            var halls = new Transform[Ports.Length];
            for (int i=0; i<halls.Length; i++)
            {
                string building = i==1 ? "Crosswind_landside_hall" : "Departures_hall";
                halls[i] = map.Find(Ports[i]+" International_OriginalAirportPrecinct/TridentBuilding_"+building);
                // Older authored layouts use different terminal pivots.
                if (!halls[i]) return hulls;
            }
            using (var stream = typeof(TerminalArchitecture).Assembly.GetManifestResourceStream("TridentReach.PassengerTerminals"))
            using (var input = new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(input.ReadBytes(8))!="TRHALL01")
                    throw new InvalidDataException("Unexpected passenger hall resource");
                var palette = ReadMaterials(input);
                for (int i=0; i<halls.Length; i++)
                {
                    var hall = halls[i];
                    // The building already owns a close-detail LOD group. Hide both original
                    // meshes for its lifetime, including after a native LOD switch.
                    foreach (var original in hall.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        original.forceRenderingOff = true;
                        // Original render-only pieces and physical boxes are separate children.
                        // Persist the replacement through prefab cloning and visibility changes.
                        original.gameObject.SetActive(false);
                    }
                    var shell = new GameObject("Terminal architecture");
                    shell.transform.SetParent(hall,false);
                    var levels = new LOD[2];
                    for (int j=0; j<levels.Length; j++)
                    {
                        var data = new SceneryGeometry(input,palette.Length);
                        new PassengerDetails(data,i,j==0).Fit();
                        var part = new GameObject(j==0 ? "Passenger hall" : "Passenger hall distant");
                        part.transform.SetParent(shell.transform,false);
                        var renderer = data.Render(part,palette);
                        levels[j] = new LOD(j==0 ? .15f : .0015f,new Renderer[]{renderer});
                    }
                    var lod = shell.AddComponent<LODGroup>();
                    lod.SetLODs(levels);
                    lod.RecalculateBounds();
                    var roof = new SceneryGeometry(input,1);
                    hulls.Add(hall,new BuildingHull { Vertices=roof.Points.ToArray(), Indices=roof.Triangles[0].ToArray() });
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Trailing passenger hall data");
            }
            Debug.Log("[Trident Reach] Passenger terminal architecture installed at Southwatch, Crosswind and Northreach.");
            return hulls;
        }

        // Everything stays in the hall's two existing meshes, including the illuminated
        // entrance numbers. The authored third mesh is the native collision hull.
        sealed class PassengerDetails
        {
            const int White=2, Frame=3, Glazing=4, Skylight=8;
            readonly SceneryGeometry mesh;
            readonly int port, trim, lettering;
            readonly bool near;

            internal PassengerDetails(SceneryGeometry geometry,int style,bool close)
            {
                mesh=geometry;
                port=style;
                near=close;
                trim=port==0?6:5;
                lettering=10+port;
            }

            internal void Fit()
            {
                Rooflights();
                float wall=port==1?-95f:-90f;
                float centre=port==1?-30f:0f;
                float half=port==1?23f:26f;
                for(int j=-1;j<=1;j++)
                {
                    float z=centre+j*170f;
                    if(j<1) Gallery(wall,z+half-.6f,z+170f-half+.6f);
                    Entrance(wall,z,2-j);
                }
            }

            void Face(int material,Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 outwards)
            {
                int first=mesh.Points.Count;
                mesh.Points.Add(a); mesh.Points.Add(b); mesh.Points.Add(c); mesh.Points.Add(d);
                if(material==lettering)
                {
                    // Ivory ink on the first glyph in all three existing terminal sign atlases.
                    Vector2 ink=new Vector2(66.5f/1024f,1f-55.5f/256f);
                    for(int k=0;k<4;k++) mesh.uv.Add(ink);
                }
                else
                {
                    float u=Mathf.Max(1f,Mathf.Round((b-a).magnitude/7f));
                    float v=Mathf.Max(1f,Mathf.Round((d-a).magnitude/7f));
                    mesh.uv.Add(Vector2.zero);mesh.uv.Add(new Vector2(u,0));
                    mesh.uv.Add(new Vector2(u,v));mesh.uv.Add(new Vector2(0,v));
                }
                bool forward=Vector3.Dot(Vector3.Cross(b-a,c-a),outwards)>0;
                var tris=mesh.Triangles[material];
                tris.Add(first); tris.Add(first+(forward?1:3)); tris.Add(first+2);
                tris.Add(first); tris.Add(first+2); tris.Add(first+(forward?3:1));
            }

            // Four-sided structural sections, ends embedded in the connected elements.
            void Strut(int material,Vector3 a,Vector3 b,float width,float depth)
            {
                var axis=(b-a).normalized;
                var reference=Mathf.Abs(axis.y)>.95f?Vector3.forward:Vector3.up;
                var u=Vector3.Cross(axis,reference).normalized;
                var v=Vector3.Cross(axis,u)*(.5f*depth);
                u*=.5f*width;
                Face(material,a+u+v,b+u+v,b+u-v,a+u-v,u);
                Face(material,a-u+v,b-u+v,b-u-v,a-u-v,-u);
                Face(material,a+v+u,b+v+u,b+v-u,a+v-u,v);
                Face(material,a-v+u,b-v+u,b-v-u,a-v-u,-v);
            }

            // The .bytes roof uses four independent vertices per sheet, ordered along
            // the hall and then across. Lift the panes off those actual triangles so
            // even the changing ridge at Northreach has no floating rectangular rafts.
            static Vector3 Sheet(Vector3 a,Vector3 b,Vector3 c,Vector3 d,float u,float v)
            {
                return u<v ? a*(1-v)+b*(v-u)+c*u : a*(1-u)+c*v+d*(u-v);
            }

            void Rooflights()
            {
                var faces=mesh.Triangles[port==0?White:port==1?6:1];
                int original=faces.Count;
                for(int i=0;i+5<original;i+=6)
                {
                    int p=faces[i];
                    if(faces[i+1]!=p+1 || faces[i+2]!=p+2 || faces[i+3]!=p || faces[i+5]!=p+3)continue;
                    var a=mesh.Points[p];var b=mesh.Points[p+1];var c=mesh.Points[p+2];var d=mesh.Points[p+3];
                    if(a.y<26f || b.z-a.z<10f || d.x-a.x<7f || Mathf.Abs(a.z-d.z)>.01f ||
                       Mathf.Abs(b.z-c.z)>.01f) continue;
                    float u0,u1,v0,v1,left,right;
                    if(port==0)
                    {
                        // Transverse strips just below the six crests. The original
                        // small square lights on the outer sheets stay unobstructed.
                        if(Mathf.Abs(a.x)>.1f && Mathf.Abs(d.x)>.1f)continue;
                        u0=.06f;u1=.94f;v0=.70f;v1=.88f;left=right=.85f;
                    }
                    else if(port==1)
                    {
                        // Paired pitched lanterns astride both vault crowns. Leave
                        // an expansion break every four bays and at the end walls.
                        bool rises=Mathf.Abs(Mathf.Abs(d.x)-49f)<.1f;
                        if(!rises && Mathf.Abs(Mathf.Abs(a.x)-49f)>.1f)continue;
                        int bay=Mathf.RoundToInt((a.z+383f)/47.875f);
                        if(bay==0 || bay==15)continue;
                        u0=rises ? .12f : .025f; u1=rises ? .975f : .88f;
                        v0=bay%4==0 ? .17f : .012f; v1=bay%4==3 ? .83f : .988f;
                        left=rises ? .6f : 2f;right=rises ? 2f : .6f;
                    }
                    else
                    {
                        // The folded north terminal uses a narrow diagonal sawlight
                        // between the existing solar sets and the wandering ridge.
                        if(d.x-a.x<27f || Mathf.Abs(d.x)>20f || Mathf.Abs((a.z+b.z)*.5f)>229f)continue;
                        u0=.37f;u1=.85f;v0=.10f;v1=.9f;left=.7f;right=1.7f;
                    }
                    var aa=Sheet(a,b,c,d,u0,v0);var bb=Sheet(a,b,c,d,u0,v1);
                    var cc=Sheet(a,b,c,d,u1,v1);var dd=Sheet(a,b,c,d,u1,v0);
                    var l0=aa+Vector3.up*left;var l1=bb+Vector3.up*left;
                    var r1=cc+Vector3.up*right;var r0=dd+Vector3.up*right;
                    var skirt=Vector3.down*.25f;
                    Face(Frame,aa+skirt,bb+skirt,l1,l0,Vector3.left);
                    Face(Frame,dd+skirt,cc+skirt,r1,r0,Vector3.right);
                    Face(trim,aa+skirt,dd+skirt,r0,l0,Vector3.back);
                    Face(trim,bb+skirt,cc+skirt,r1,l1,Vector3.forward);
                    Face(Glazing,l0,r0,r1,l1,Vector3.up);
                    if(!near)continue;
                    var lift=Vector3.up*.09f;
                    Strut(White,l0+lift,l1+lift,.28f,.22f);
                    Strut(White,r0+lift,r1+lift,.28f,.22f);
                    int divisions=port==0?6:5;
                    for(int k=0;k<=divisions;k++)
                    {
                        float t=(float)k/divisions;
                        var start=Vector3.Lerp(l0,port==0?r0:l1,t);
                        var end=port==0?Vector3.Lerp(l1,r1,t):Vector3.Lerp(r0,r1,t);
                        if(k==0 || k==divisions)
                            Strut(White,start+lift,end+lift,.26f,.22f);
                        else
                        {
                            // Flush gaskets within the pane. Only perimeter rails
                            // need the four-sided profile at close range.
                            var edge=(port==0?r0-l0:l1-l0).normalized*.13f;
                            var farEdge=(port==0?r1-l1:r1-r0).normalized*.13f;
                            if(port==2)
                            {
                                // The north roof twists across the diagonal of each panel.
                                var split=Vector3.Lerp(l0,r1,t)+lift;
                                var seam=Vector3.Lerp(edge,farEdge,t);
                                Face(White,start+lift-edge,start+lift+edge,split+seam,split-seam,Vector3.up);
                                Face(White,split-seam,split+seam,end+lift+farEdge,end+lift-farEdge,Vector3.up);
                            }
                            else Face(White,start+lift-edge,start+lift+edge,end+lift+farEdge,end+lift-farEdge,Vector3.up);
                        }
                    }
                }
            }

            void Gallery(float wall,float start,float end)
            {
                // Two covered connections between the three vestibules, wholly
                // east of the coach loop and beyond the Crosswind skybridge.
                var a=new Vector3(wall-.2f,9.6f,start);
                var b=new Vector3(wall-8f,port==0?10.9f:port==1?10.4f:8.4f,start);
                var c=new Vector3(wall-16f,port==0?8.8f:port==1?9f:10f,start);
                var span=Vector3.forward*(end-start);
                var underside=Vector3.down*.36f;
                Face(Skylight,a,b,b+span,a+span,Vector3.up);
                Face(White,b,c,c+span,b+span,Vector3.up);
                Face(Frame,a+underside,b+underside,b+span+underside,a+span+underside,Vector3.down);
                Face(trim,b+underside,c+underside,c+span+underside,b+span+underside,Vector3.down);
                Strut(trim,c+underside,c+span+underside,.64f,.86f);
                int bays=port==1?6:5;
                for(int j=0;j<=bays;j++)
                {
                    var offset=span*((j+.5f)/(bays+1));
                    var post=c+offset+Vector3.right*2;
                    var seat=post+Vector3.down*3.4f;
                    Strut(White,new Vector3(post.x,.05f,post.z),seat,.65f,.65f);
                    for(int sign=-1;sign<=1;sign+=2)
                        Strut(White,seat,c+offset+underside+Vector3.forward*(sign*5.2f),.47f,.52f);
                    if(!near)continue;
                    var tip=b+offset+underside;
                    Strut(trim,seat,tip,.48f,.47f);
                    Strut(Frame,tip,c+offset+underside,.53f,.56f);
                }
                if(!near)return;
                for(int j=0;j<=2*bays+2;j++)
                {
                    var offset=span*((float)j/(2*bays+2));
                    Strut(White,a+offset,b+offset,.27f,.41f);
                    Strut(White,b+offset,c+offset,.27f,.41f);
                }
            }

            void Entrance(float wall,float z,int door)
            {
                float x=wall-(port==0?35f:port==1?30f:34f);
                float top=port==0?12.7f:port==1?12.6f:11.4f;
                // Negative X faces the arriving passenger. Positive Z is their left.
                Vector3 centre=new Vector3(x-.39f,top-2.16f,z);
                Vector3 right=Vector3.back;
                Vector3 up=Vector3.up;
                void Bar(float at,float height,float length,float thickness,int mat,float depth)
                {
                    var v=centre+right*at+up*height+Vector3.left*depth;
                    var u=right*(length*.5f);var h=up*(thickness*.5f);
                    Face(mat,v-u-h,v+u-h,v+u+h,v-u+h,Vector3.left);
                }
                var half=right*7.6f;
                var back=centre+Vector3.right*.37f;
                Strut(Frame,back-half,back+half,.72f,5.2f);
                Face(trim,centre-half-up*2.6f,centre-half+up*2.6f,
                     centre-half+up*2.6f+Vector3.right*.74f,centre-half-up*2.6f+Vector3.right*.74f,-right);
                Face(trim,centre+half-up*2.6f,centre+half+up*2.6f,
                     centre+half+up*2.6f+Vector3.right*.74f,centre+half-up*2.6f+Vector3.right*.74f,right);
                Bar(-2f,0,.18f,4f,trim,.055f);
                Bar(0,-2.37f,15.2f,.39f,trim,.055f);
                // White aircraft pictogram, read together with two-digit entrance numbers.
                var hub=centre-right*4.82f+Vector3.left*.092f;
                Bar(-4.82f,.02f,.46f,3.71f,lettering,.092f);
                for(int sign=-1;sign<=1;sign+=2)
                {
                    var edge=right*sign;
                    Face(lettering,hub+edge*.22f+up*.99f,hub+edge*1.99f-up*.14f,
                         hub+edge*1.99f-up*.59f,hub+edge*.22f+up*.03f,Vector3.left);
                    Face(lettering,hub+edge*.22f-up*.91f,hub+edge*.86f-up*1.42f,
                         hub+edge*.86f-up*1.74f,hub+edge*.22f-up*1.53f,Vector3.left);
                }
                for(int n=0;n<2;n++)
                {
                    float origin=n==0 ? .64f : 4.33f;
                    int mask=n==0?63:door==1?6:door==2?91:79;
                    for(int k=0;k<7;k++)if((mask&(1<<k))!=0)
                    {
                        if(k==0 || k==3 || k==6)
                            Bar(origin,k==0?1.74f:k==3?-1.74f:0,2.24f,.4f,lettering,.098f);
                        else Bar(origin+(k<3?1.14f:-1.14f),(k==1||k==5) ? .87f : -.87f,.4f,1.32f,lettering,.098f);
                    }
                }
            }
        }

        private static Material[] ReadMaterials(BinaryReader input)
        {
            int count = input.ReadInt32();
            if (count!=13) throw new InvalidDataException("Unexpected terminal palette");
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("Terminal materials require URP Lit");
            var palette = new Material[count];
            for (int i=0; i<count; i++)
            {
                var mat = SceneryGeometry.ReadFinish(input,shader,"Terminal finish "+i,i>=10);
                // The game has a very dark ambient term on shaded walls. Give only
                // the glazing's baked sky reflection and backlit signs their own light.
                if (i==4 || i==8 || i>=10)
                {
                    float light = i>=10 ? .65f : i==4 ? .31f : .16f;
                    mat.EnableKeyword("_EMISSION");
                    mat.SetTexture("_EmissionMap",mat.GetTexture("_BaseMap"));
                    mat.SetColor("_EmissionColor",new Color(light,light,light,1f));
                }
                palette[i]=mat;
            }
            return palette;
        }

    }
}
