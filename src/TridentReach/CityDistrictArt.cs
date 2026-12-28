using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using CustomMaps;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    [HarmonyPatch]
    internal static class CityDistrictArt
    {
        private const string Group = "Trident_CivicGrounds";
        private enum Finish { Limestone, Basalt, Timber, Canvas, Copper, Brick, Green, Turf, Chalk, TealCanvas, OchreCanvas, LeafLight, Soil }

        private static readonly Vector2[] RepeatMetres =
        {
            new Vector2(6.4f,4.8f), new Vector2(4,4), new Vector2(6.8f,2.25f),
            new Vector2(4.2f,2.8f), new Vector2(4,3), new Vector2(3,3),
            new Vector2(1.15f,1.15f), new Vector2(3.2f,3.2f), new Vector2(3,3),
            new Vector2(4.2f,2.8f),new Vector2(4.2f,2.8f),new Vector2(1.15f,1.15f),new Vector2(2,2)
        };

        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:Prepare");

        private static void Postfix(object __0, MapSettings __result)
        {
            if (!__result || __result.transform.Find(Group)) return;
            var manifest = (MapManifest)AccessTools.Field(__0.GetType(),"Manifest").GetValue(__0);
            var liningRoot = __result.transform.Find("Gull_Mountain_Complex/Tunnel_and_gallery_lining");
            if (manifest.MapId!="tridentreach" || !liningRoot || !__result.transform.Find("Trident_OriginalCitySkylines")) return;
            var materials = ReadMaterials();
            var group = new GameObject(Group);
            group.transform.SetParent(__result.transform, false);
            int sites = 0, triangles = 0;
            using (var source = typeof(CityDistrictArt).Assembly.GetManifestResourceStream("TridentReach.CityDistrictSites"))
            using (var reader = new StreamReader(source))
            {
                string line;
                while ((line=reader.ReadLine()) != null)
                {
                    if (line.Length==0 || line[0]=='#') continue;
                    var values = line.Split(new[]{' '}, StringSplitOptions.RemoveEmptyEntries);
                    int city = values[0][1]-'0', design = int.Parse(values[1], CultureInfo.InvariantCulture);
                    float x=Number(values[2]), z=Number(values[3]), top=Number(values[4]);
                    float baseY=Number(values[5])-top, yaw=Number(values[6]), lip=Number(values[8])-top;
                    var site = new GameObject("Civic_" + values[0] + "_" + design);
                    site.transform.SetParent(group.transform, false);
                    site.transform.localPosition = new Vector3(x,top,z);
                    site.transform.localRotation = Quaternion.Euler(0,yaw,0);
                    var levels = new LOD[2];
                    for (int level=0;level<2;level++)
                    {
                        var geometry = new Geometry(level==0);
                        geometry.Terrace(baseY,lip,city);
                        switch(city)
                        {
                            case 1: Harbour(geometry,design); break;
                            case 2: Theatre(geometry,design); break;
                            case 3: Market(geometry,design); break;
                            case 4: Courts(geometry,design); break;
                            default: throw new InvalidDataException("Unknown civic district " + values[0]);
                        }
                        var renderer = geometry.FinishMesh(site.transform, materials, level, ref triangles);
                        levels[level] = new LOD(level==0?.065f:.007f,new Renderer[]{renderer});
                    }
                    var lod = site.AddComponent<LODGroup>();
                    lod.SetLODs(levels);
                    lod.RecalculateBounds();
                    sites++;
                }
            }
            int civicTriangles=triangles;
            int footways=Footways(group.transform,materials,ref triangles);
            Debug.Log("[Trident Reach] Civic grounds: " + sites + " fitted sites, " + civicTriangles +
                      " triangles across two LODs; district walks: "+footways+" slabs, "+(triangles-civicTriangles)+" triangles.");
        }

        private static Material[] ReadMaterials()
        {
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if(!shader || !shader.isSupported) throw new InvalidOperationException("Trident civic materials need the game's URP Lit shader.");
            var palette=new Material[RepeatMetres.Length];
            using(var stream=typeof(CityDistrictArt).Assembly.GetManifestResourceStream("TridentReach.CitySurfaceMaterials"))
            using(var reader=new BinaryReader(stream))
            {
                if(System.Text.Encoding.ASCII.GetString(reader.ReadBytes(8))!="TRCMAT01" ||
                   reader.ReadInt32()!=256 || reader.ReadInt32()!=palette.Length)
                    throw new InvalidDataException("Unexpected Trident civic material table.");
                for(int i=0;i<palette.Length;i++)
                {
                    string title="Trident civic "+(Finish)i;
                    var mat=new Material(shader){name=title};
                    mat.SetTexture("_BaseMap",Texture(reader,title+" colour",false));
                    mat.SetTexture("_BumpMap",Texture(reader,title+" relief",true));
                    // Matched against adjacent paving in the sunny and shaded districts.
                    mat.SetColor("_BaseColor",new Color(.55f,.55f,.55f,1));
                    mat.SetFloat("_Metallic",0);
                    mat.SetFloat("_BumpScale",.42f);
                    mat.SetFloat("_Smoothness",.12f);
                    mat.SetFloat("_SpecularHighlights",0);
                    mat.SetFloat("_EnvironmentReflections",0);
                    mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                    mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                    mat.EnableKeyword("_NORMALMAP");
                    palette[i]=mat;
                }
            }
            return palette;
        }

        private static Texture2D Texture(BinaryReader input,string title,bool linear)
        {
            var tex=new Texture2D(256,256,TextureFormat.RGB24,true,linear)
            {name=title,wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=4};
            // Includes all nine mip levels, from 256 x 256 down to one RGB pixel.
            tex.LoadRawTextureData(input.ReadBytes(262143));
            tex.Apply(false,true);
            return tex;
        }

        private sealed class WalkTile
        {
            internal readonly Vector3 Origin;
            internal readonly Geometry Shape = new Geometry(false);
            internal WalkTile(int x,int z) {Origin=V((x+.5f)*640,0,(z+.5f)*640);}
        }

        private static Vector3 ReadPosition(BinaryReader reader) =>
            V(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());

        private static int Footways(Transform parent,Material[] materials,ref int triangles)
        {
            var tiles=new Dictionary<Vector2Int,WalkTile>();
            int count;
            using(var resource=typeof(CityDistrictArt).Assembly.GetManifestResourceStream("TridentReach.CityDistrictWalks"))
            using(var reader=new BinaryReader(resource))
            {
                if(System.Text.Encoding.ASCII.GetString(reader.ReadBytes(8))!="TRCWALK1")
                    throw new InvalidDataException("Invalid Trident Reach pedestrian mesh data");
                count=reader.ReadInt32();
                for(int i=0;i<count;i++)
                {
                    int city=reader.ReadByte(); bool seam=reader.ReadByte()!=0;
                    var a=ReadPosition(reader); var b=ReadPosition(reader);
                    var c=ReadPosition(reader); var d=ReadPosition(reader);
                    var key=new Vector2Int(Mathf.FloorToInt(a.x/640),Mathf.FloorToInt(a.z/640));
                    if(!tiles.TryGetValue(key,out var tile)) tiles.Add(key,tile=new WalkTile(key.x,key.y));
                    a-=tile.Origin; b-=tile.Origin; c-=tile.Origin; d-=tile.Origin;
                    var face=tile.Shape;
                    var left=Vector3.Lerp(a,d,.13f);
                    var right=Vector3.Lerp(b,c,.13f);
                    face.Face(left,right,c,d,Vector3.up,Finish.Limestone);
                    face.Face(a,b,right,left,Vector3.up,city==3?Finish.Brick:Finish.Basalt);
                    var down=Vector3.down*.62f;
                    face.Face(a,b,b+down,a+down,a-d,Finish.Basalt);
                    face.Face(c,d,d+down,c+down,c-b,Finish.Limestone);
                    if(seam)
                    {
                        var gap=(b-a).normalized*.055f; var up=Vector3.up*.012f;
                        face.Face(left+up,left+gap+up,d+gap+up,d+up,Vector3.up,Finish.Basalt);
                    }
                }
                if(reader.BaseStream.Position!=reader.BaseStream.Length) throw new InvalidDataException("Unexpected district walk data");
            }
            foreach(var entry in tiles)
            {
                var tile=entry.Value;
                var node=new GameObject("DistrictWalk_"+entry.Key.x+"_"+entry.Key.y);
                node.transform.SetParent(parent,false);
                node.transform.localPosition=tile.Origin;
                var surface=tile.Shape.FinishMesh(node.transform,materials,0,ref triangles);
                surface.shadowCastingMode=ShadowCastingMode.Off;
                var lod=node.AddComponent<LODGroup>();
                lod.SetLODs(new[]{new LOD(.075f,new Renderer[]{surface})});
                lod.RecalculateBounds();
            }
            return count;
        }

        private static float Number(string value) => float.Parse(value,CultureInfo.InvariantCulture);
        private static Vector3 V(float x, float y, float z) => new Vector3(x,y,z);

        private sealed class Geometry
        {
            internal readonly bool Near;
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly List<int>[] triangles = new List<int>[RepeatMetres.Length];
            internal Geometry(bool near)
            {
                Near=near;
                for(int i=0;i<triangles.Length;i++) triangles[i]=new List<int>();
            }

            private void Vertex(Vector3 point,Vector3 normal,Finish finish)
            {
                var repeat=RepeatMetres[(int)finish];
                // Dominant-axis projection preserves real texel scale on vertical risers, sloped canvas and paving.
                Vector2 planar=Mathf.Abs(normal.y)>=Mathf.Max(Mathf.Abs(normal.x),Mathf.Abs(normal.z)) ?
                    new Vector2(point.x,point.z) : Mathf.Abs(normal.z)>=Mathf.Abs(normal.x) ?
                    new Vector2(point.x,point.y) : new Vector2(point.z,point.y);
                vertices.Add(point); uv.Add(new Vector2(planar.x/repeat.x,planar.y/repeat.y));
            }

            internal void Triangle(Vector3 a,Vector3 b,Vector3 c,Vector3 normal,Finish m)
            {
                if(Vector3.Dot(Vector3.Cross(b-a,c-a),normal)<0) {var swap=b; b=c; c=swap;}
                int n=vertices.Count;
                var surfaceNormal=Vector3.Cross(b-a,c-a);
                Vertex(a,surfaceNormal,m); Vertex(b,surfaceNormal,m); Vertex(c,surfaceNormal,m);
                var tris=triangles[(int)m];
                tris.Add(n); tris.Add(n+1); tris.Add(n+2);
            }

            internal void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Finish m)
            {
                int n=vertices.Count;
                if(Vector3.Dot(Vector3.Cross(b-a,c-a),normal)<0) { var swap=b; b=d; d=swap; }
                var surfaceNormal=Vector3.Cross(b-a,c-a);
                Vertex(a,surfaceNormal,m); Vertex(b,surfaceNormal,m); Vertex(c,surfaceNormal,m); Vertex(d,surfaceNormal,m);
                var tris=triangles[(int)m];
                tris.Add(n); tris.Add(n+1); tris.Add(n+2); tris.Add(n); tris.Add(n+2); tris.Add(n+3);
            }

            internal void Surface(float x,float z,float y,float w,float d,Finish m)
            {
                float l=x-w/2,r=x+w/2,b=z-d/2,t=z+d/2;
                Face(V(l,y,b),V(l,y,t),V(r,y,t),V(r,y,b),Vector3.up,m);
            }

            internal void Box(float x,float z,float y,float w,float d,float h,Finish m)
            {
                float l=x-w/2,r=x+w/2,b=z-d/2,t=z+d/2,k=y+h;
                Surface(x,z,k,w,d,m);
                Face(V(l,y,b),V(r,y,b),V(r,k,b),V(l,k,b),Vector3.back,m);
                Face(V(r,y,t),V(l,y,t),V(l,k,t),V(r,k,t),Vector3.forward,m);
                Face(V(l,y,t),V(l,y,b),V(l,k,b),V(l,k,t),Vector3.left,m);
                Face(V(r,y,b),V(r,y,t),V(r,k,t),V(r,k,b),Vector3.right,m);
            }

            internal void Beam(Vector3 a,Vector3 b,float width,float depth,Finish m)
            {
                var axis=(b-a).normalized;
                var u=Vector3.Cross(axis, Mathf.Abs(axis.y)>.95f?Vector3.right:Vector3.up).normalized*(width/2);
                var v=Vector3.Cross(axis,u).normalized*(depth/2);
                Vector3[] ring={u+v,-u+v,-u-v,u-v};
                for(int j=0;j<4;j++)
                {
                    int k=(j+1)%4;
                    Face(a+ring[j],a+ring[k],b+ring[k],b+ring[j],ring[j]+ring[k],m);
                }
                Face(b+ring[0],b+ring[1],b+ring[2],b+ring[3],axis,m);
            }

            internal void Terrace(float bottom,float lip,int city)
            {
                float cut=city==1?6:city==3?2:4;
                Vector3[] rim={V(-39+cut,0,-23),V(39-cut,0,-23),V(39,0,-23+cut),V(39,0,23-cut),
                    V(39-cut,0,23),V(-39+cut,0,23),V(-39,0,23-cut),V(-39,0,-23+cut)};
                for(int i=0;i<rim.Length;i++)
                {
                    var a=rim[i]; var b=rim[(i+1)%rim.Length];
                    var outer=(a+b).normalized;
                    Vector3 innerA=a*.963f, innerB=b*.963f;
                    Face(a,b,b+Vector3.up*bottom,a+Vector3.up*bottom,outer,Finish.Basalt);
                    Face(a,b,innerB,innerA,Vector3.up,Finish.Limestone);
                }
                for(int i=0;i<rim.Length;i++)
                    Triangle(Vector3.zero,rim[(i+1)%rim.Length]*.963f,rim[i]*.963f,Vector3.up,
                             city==1?Finish.Timber:city==4?Finish.Basalt:Finish.Limestone);
                if(lip<-.65f)
                {
                    int steps=Mathf.CeilToInt(-lip/.18f);
                    float run=4.18f/steps;
                    for(int step=0;step<steps;step++)
                    {
                        float tread=lip*(step+1)/steps+.035f;
                        Box(0,-22.82f-(step+.5f)*run,lip-.15f,6,run,tread-lip+.15f,Finish.Limestone);
                    }
                }
                else Face(V(-3,.035f,-22.82f),V(3,.035f,-22.82f),V(3,lip,-27),V(-3,lip,-27),Vector3.up,Finish.Limestone);
                if (Near)
                {
                    for(int i=-3;i<=3;i++)
                    {
                        if(i==0) continue;
                        Surface(i*9,-19.3f,.035f,.20f,4.3f,Finish.Basalt);
                    }
                }
            }

            internal void Bench(float x,float z,float width)
            {
                Box(x-width*.32f,z,.015f,.44f,.70f,.47f,Finish.Basalt);
                Box(x+width*.32f,z,.015f,.44f,.70f,.47f,Finish.Basalt);
                Box(x,z,.48f,width,.86f,.15f,Finish.Timber);
                Box(x,z+.37f,.62f,width,.14f,.43f,Finish.Timber);
            }

            internal void Bed(float x,float z,float w,float d)
            {
                Box(x,z,.02f,w,d,.59f,Finish.Limestone);
                Surface(x,z,.64f,w-.40f,d-.40f,Finish.Soil);
                bool along=w>=d;
                float longSide=along?w:d,shortSide=along?d:w;
                int count=Mathf.Max(3,Mathf.FloorToInt(longSide/1.8f));
                for(int i=0;i<count;i++)
                {
                    float t=(i+.55f)/count-.5f;
                    float across=shortSide*(i%2==0?.15f:-.15f);
                    float xx=x+(along?t*longSide*.93f:across),zz=z+(along?across:t*longSide*.93f);
                    float r=Mathf.Min(shortSide*.28f,1.6f)*(1f+.12f*Mathf.Sin(i*4.14f+x));
                    Shrub(xx,zz,r,.80f+.38f*Mathf.Cos(i*2.77f+z),i);
                }
            }

            private void Shrub(float x,float z,float radius,float height,int seed)
            {
                int sides=Near?9:6;
                var skirt=new Vector3[sides]; var shoulder=new Vector3[sides];
                for(int i=0;i<sides;i++)
                {
                    float a=(i+.17f*seed)*Mathf.PI*2/sides;
                    float r=radius*(.89f+.12f*Mathf.Cos(i*2.95f+seed*3.1f));
                    skirt[i]=V(x+Mathf.Sin(a)*r*.90f,.66f,z+Mathf.Cos(a)*r);
                    shoulder[i]=V(x+Mathf.Sin(a+.12f)*r*.70f,.66f+height*(.62f+.18f*Mathf.Sin(i*1.85f+seed)),
                                  z+Mathf.Cos(a+.12f)*r*.72f);
                }
                var top=V(x+.10f*radius,.66f+height,z-.16f*radius);
                var finish=seed%3==0?Finish.LeafLight:Finish.Green;
                for(int i=0;i<sides;i++)
                {
                    int j=(i+1)%sides;
                    Face(skirt[i],skirt[j],shoulder[j],shoulder[i],skirt[i]-V(x,.66f,z),finish);
                    Triangle(shoulder[i],shoulder[j],top,Vector3.up,finish);
                }
            }

            internal MeshRenderer FinishMesh(Transform root,Material[] palette,int level,ref int total)
            {
                var child=new GameObject(root.name+"_LOD"+level) {layer=6};
                child.transform.SetParent(root,false);
                var mesh=new Mesh {name=child.name};
                mesh.SetVertices(vertices);
                mesh.SetUVs(0,uv);
                var used=new List<Material>();
                int nonempty=0;
                foreach(var part in triangles) if(part.Count>0) nonempty++;
                mesh.subMeshCount=nonempty;
                for(int i=0;i<triangles.Length;i++)
                {
                    if(triangles[i].Count==0) continue;
                    mesh.SetTriangles(triangles[i],used.Count,false);
                    total+=triangles[i].Count/3;
                    used.Add(palette[i]);
                }
                mesh.RecalculateNormals();
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                child.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=child.AddComponent<MeshRenderer>();
                renderer.sharedMaterials=used.ToArray();
                renderer.shadowCastingMode=level==0?ShadowCastingMode.On:ShadowCastingMode.Off;
                return renderer;
            }
        }

        // Thin high-low fabric panels, tapered in plan, between unequal pairs of masts.
        private static void Sail(Geometry g,float x,float z,float length,bool reverse)
        {
            float sign=reverse?-1:1;
            var a=V(x-length/2,6.1f,z-4.7f*sign); var b=V(x+length/2,3.2f,z-3.5f*sign);
            var c=V(x+length/2,6.8f,z+5.0f*sign); var d=V(x-length/2,3.4f,z+3.6f*sign);
            Vector3 middle=(a+b+c+d)/4-Vector3.up*.65f;
            Vector3[] corners={a,b,c,d};
            for(int i=0;i<4;i++)
            {
                var p=corners[i]; var q=corners[(i+1)%4];
                var foot=V(p.x+(p.x>x?.5f:-.5f),0,p.z+(p.z>z?.55f:-.55f));
                g.Beam(foot,p+Vector3.up*.4f,.24f,.24f,Finish.Basalt);
                var mid=(p+q)*.5f+Vector3.up*.08f;
                var fabric=i%2==0?Finish.Canvas:Finish.TealCanvas;
                g.Triangle(p,mid,middle,Vector3.up,fabric);
                g.Triangle(mid,q,middle,Vector3.up,fabric);
                g.Triangle(p,mid,middle,Vector3.down,fabric);
                g.Triangle(mid,q,middle,Vector3.down,fabric);
                if(g.Near) g.Beam(p,q,.085f,.075f,Finish.Basalt);
            }
        }

        private static void Harbour(Geometry g,int design)
        {
            // The wood deck is crossed by two lighter stone walks.
            g.Surface(0,-5,.055f,75,3.2f,Finish.Limestone);
            g.Surface(-8,0,.075f,3.3f,43,Finish.Limestone);
            int n=design==0?3:2;
            for(int i=0;i<n;i++)
            {
                float x=(i-(n-1)*.5f)*(n==3?21f:31f);
                Sail(g,x,7+(i%2)*3,design==1?24f:18.5f,(i+design)%2==0);
                if(g.Near) g.Bench(x,6.3f,6);
            }
            for(int i=0;i<3;i++)
            {
                float x=-27+i*26;
                g.Bed(x,-12,13.8f,4.2f);
                if(g.Near) g.Bench(x,-15.55f,6.3f);
            }
        }

        private static Vector3 Arc(float x,float z,float radius,float angle,float y)
        {
            float a=angle*Mathf.Deg2Rad;
            return V(x+Mathf.Sin(a)*radius,y,z+Mathf.Cos(a)*radius);
        }

        private static void ArcBench(Geometry g,float cx,float cz,float inner,float outer,float top,float start,float end)
        {
            int count=g.Near?8:4;
            for(int i=0;i<count;i++)
            {
                float a=Mathf.Lerp(start,end,(float)i/count), b=Mathf.Lerp(start,end,(float)(i+1)/count);
                var p=Arc(cx,cz,inner,a,top); var q=Arc(cx,cz,inner,b,top);
                var r=Arc(cx,cz,outer,b,top); var s=Arc(cx,cz,outer,a,top);
                g.Face(p,q,r,s,Vector3.up,Finish.Limestone);
                var towards=V(cx,0,cz)-((p+q)/2); towards.y=0;
                g.Face(p,q,V(q.x,0,q.z),V(p.x,0,p.z),towards,Finish.Brick);
                g.Face(r,s,V(s.x,0,s.z),V(r.x,0,r.z),-towards,Finish.Basalt);
                if(i==0) g.Face(p,s,V(s.x,0,s.z),V(p.x,0,p.z),p-q,Finish.Limestone);
                if(i==count-1) g.Face(q,r,V(r.x,0,r.z),V(q.x,0,q.z),q-p,Finish.Limestone);
                if(g.Near)
                    g.Face(p+Vector3.up*.035f,q+Vector3.up*.035f,Vector3.Lerp(q,r,.28f)+Vector3.up*.035f,
                           Vector3.Lerp(p,s,.28f)+Vector3.up*.035f,Vector3.up,Finish.Timber);
            }
        }

        private static void Theatre(Geometry g,int design)
        {
            float cx=design==1?-8:design==2?7:0, cz=-7;
            int tiers=design==0?6:4;
            for(int t=0;t<tiers;t++)
            {
                float r=13.2f+t*2.25f;
                for(int block=0;block<4;block++)
                {
                    float a=-76+block*38f;
                    ArcBench(g,cx,cz,r,r+2.16f,.54f+t*.57f,a+1.65f,a+36.35f);
                    TheatreSeats(g,design,cx,cz,r+.84f,.54f+t*.57f,a+2.65f,a+35.35f);
                }
                // A pair of shallower treads per seating tier actually connects the three aisles.
                for(int aisle=-1;aisle<=1;aisle++)
                {
                    float a=aisle*38f;
                    for(int step=0;step<2;step++)
                    {
                        float r0=r+step*1.12f,r1=r0+1.13f,up=.27f+t*.57f+step*.27f;
                        var p=Arc(cx,cz,r0,a-1.64f,up); var q=Arc(cx,cz,r0,a+1.64f,up);
                        var e=Arc(cx,cz,r1,a-1.64f,up); var v=Arc(cx,cz,r1,a+1.64f,up);
                        g.Face(p,q,v,e,Vector3.up,Finish.Basalt);
                        g.Face(p,q,q-Vector3.up*.30f,p-Vector3.up*.30f,V(cx,0,cz)-(p+q)/2,Finish.Limestone);
                    }
                }
            }
            for(int step=0;step<3;step++)
                g.Box(cx,cz+1.24f+step*.36f,.02f,5.6f,.38f,.54f-.16f*step,Finish.Limestone);
            foreach(float sign in new[]{-1f,1f})
            {
                g.Bed(sign*32,8,5.5f,16);
                if(g.Near) g.Bench(sign*29,-12,5.5f);
            }
        }

        private static void TheatreSeats(Geometry g,int style,float cx,float cz,float radius,float floor,float start,float end)
        {
            // Short curved benches at the Bowl. The other venues have separate tip-up seats.
            var finish=style==0?Finish.Timber:style==1?Finish.TealCanvas:Finish.OchreCanvas;
            int bays=Mathf.Max(2,Mathf.RoundToInt((end-start)*Mathf.Deg2Rad*radius/(style==0?2.8f:.85f)));
            int sections=g.Near?bays:3;
            float interval=(end-start)/sections;
            float gap=(g.Near?(style==0?.13f:.06f):.025f)*Mathf.Rad2Deg/radius;
            for(int i=0;i<sections;i++)
            {
                float a=start+i*interval+gap, b=start+(i+1)*interval-gap;
                var frontA=Arc(cx,cz,radius-.25f,a,floor+.42f); var frontB=Arc(cx,cz,radius-.25f,b,floor+.42f);
                var rearA=Arc(cx,cz,radius+.24f,a,floor+.40f); var rearB=Arc(cx,cz,radius+.24f,b,floor+.40f);
                var topA=Arc(cx,cz,radius+.34f,a,floor+.79f); var topB=Arc(cx,cz,radius+.34f,b,floor+.79f);
                var inward=V(cx,0,cz)-(rearA+rearB)*.5f; inward.y=0;
                g.Face(frontA,frontB,rearB,rearA,Vector3.up,finish);
                g.Face(rearA,rearB,topB,topA,inward,finish);
                g.Face(topA,topB,rearB,rearA,-inward,finish);
                if(!g.Near) continue;
                g.Face(frontA,frontB,frontB-Vector3.up*.08f,frontA-Vector3.up*.08f,inward,Finish.Timber);
                // One pedestal beneath an individual chair, or two feet beneath a shared bench.
                int feet=style==0?2:1;
                for(int k=0;k<feet;k++)
                {
                    var p=Arc(cx,cz,radius,Mathf.Lerp(a,b,(k+.5f)/feet),floor);
                    g.Box(p.x,p.z,p.y,.14f,.31f,.40f,Finish.Basalt);
                }
            }
        }

        private static void Market(Geometry g,int design)
        {
            if(design==0)
            {
                g.Surface(0,9.8f,.035f,62,20.8f,Finish.Basalt);
                g.Surface(0,-1.75f,.036f,61,2.2f,Finish.Brick);
                for(int i=-3;i<=3;i++)
                    g.Surface(i*8.5f,9.8f,.050f,.27f,20.8f,Finish.Limestone);
            }
            else if(design==1)
            {
                g.Surface(-17,4.4f,.035f,17.4f,26.4f,Finish.Brick);
                g.Surface(16,4.4f,.035f,16,26.4f,Finish.Brick);
                for(int side=-1;side<=1;side+=2)
                    g.Surface(side*5.3f,1.9f,.038f,.39f,38.4f,Finish.Basalt);
            }
            else
            {
                g.Surface(-3,10.0f,.035f,54,18.9f,Finish.Brick);
                g.Surface(24,10.3f,.038f,9.9f,16.1f,Finish.Basalt);
                for(int i=-2;i<=2;i++)
                    g.Surface(i*10,-1.75f,.038f,9.85f,2.8f,Finish.Brick);
            }
            g.Surface(0,.0f,.064f,5.2f,42.5f,Finish.Limestone);
            for(int side=-1;side<=1;side+=2)
                g.Surface(side*2.55f,.0f,.075f,.18f,42.4f,design==2?Finish.Brick:Finish.Basalt);
            // Inlaid lozenges identify the entrance from the surrounding streets.
            for(int i=0;i<3;i++)
            {
                float z=-16.2f+i*3.4f;
                g.Face(V(-1.05f,.081f,z),V(0,.081f,z+1.30f),V(1.05f,.081f,z),
                       V(0,.081f,z-1.30f),Vector3.up,design==1?Finish.Copper:Finish.Brick);
            }
            g.Bed(-21,-16.5f,14,3.5f);
            g.Bed(21,-16.5f,14,3.5f);
            // Benches flank the square entrance and leave a straight passage from the street.
            if(g.Near)
            {
                g.Bench(-10,-16.3f,4);
                g.Bench(10,-16.3f,4);
            }
        }

        private static void StrokeX(Geometry g,float x,float z,float length) => g.Surface(x,z,.125f,length,.16f,Finish.Chalk);
        private static void StrokeZ(Geometry g,float x,float z,float length) => g.Surface(x,z,.128f,.16f,length,Finish.Chalk);

        private static void Tennis(Geometry g,float x,float z,Finish field)
        {
            g.Surface(x,z,.065f,18.3f,36.6f,field);
            for(int s=-1;s<=1;s+=2)
            {
                StrokeX(g,x,z+s*11.885f,10.97f);
                StrokeX(g,x,z+s*6.40f,8.23f);
                StrokeZ(g,x+s*5.485f,z,23.77f);
                StrokeZ(g,x+s*4.115f,z,23.77f);
                g.Box(x+s*6.36f,z,.09f,.13f,.13f,1.12f,Finish.Limestone);
            }
            StrokeZ(g,x,z,12.8f);
            g.Box(x,z,.22f,12.72f,.085f,.81f,Finish.Green);
            g.Box(x,z,1.03f,12.75f,.10f,.065f,Finish.Chalk);
        }

        private static void BallCourt(Geometry g,float x,float z)
        {
            g.Surface(x,z,.065f,18.5f,33,Finish.Copper);
            for(int s=-1;s<=1;s+=2)
            {
                StrokeX(g,x,z+s*14,15);
                StrokeZ(g,x+s*7.5f,z,28);
                g.Surface(x,z+s*11.15f,.09f,4.9f,5.7f,Finish.Brick);
                StrokeX(g,x,z+s*8.3f,4.9f);
                g.Box(x,z+s*15.3f,.07f,.19f,.19f,3.55f,Finish.Basalt);
                g.Box(x,z+s*13.80f,3.15f,1.82f,.13f,1.08f,Finish.Canvas);
                g.Beam(V(x,3.3f,z+s*15.3f),V(x,3.4f,z+s*13.8f),.12f,.14f,Finish.Basalt);
                if(g.Near)
                    for(int i=0;i<8;i++)
                        g.Beam(Arc(x,z+s*13.43f,.255f,45*i,3.05f),Arc(x,z+s*13.43f,.255f,45*(i+1),3.05f),.05f,.05f,Finish.Brick);
            }
            StrokeX(g,x,z,15);
            for(int i=0;i<18;i++)
            {
                float a=i*20,b=a+20;
                g.Face(Arc(x,z,1.8f,a,.14f),Arc(x,z,1.8f,b,.14f),Arc(x,z,1.65f,b,.14f),Arc(x,z,1.65f,a,.14f),Vector3.up,Finish.Chalk);
            }
        }

        private static void Courts(Geometry g,int design)
        {
            Tennis(g,-22,0,design==1?Finish.Turf:Finish.Brick);
            if(design==0) Tennis(g,0,0,Finish.Brick); else BallCourt(g,0,0);
            if(design==2) BallCourt(g,22,0); else Tennis(g,22,0,Finish.Turf);
            if(!g.Near) return;
            foreach(float x in new[]{-11f,11f})
            {
                g.Bench(x,9,2.7f); g.Bench(x,-9,2.7f);
                g.Box(x,15,.03f,.18f,.18f,5.5f,Finish.Basalt);
                g.Box(x,15,5.4f,1.8f,.64f,.20f,Finish.Limestone);
            }
        }
    }
}
