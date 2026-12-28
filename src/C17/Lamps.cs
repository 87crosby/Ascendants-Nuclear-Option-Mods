using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace C17
{
    // Lens surfaces in the fixtures the art draws. The seven stock switching rows carry the nose landing lamps, the two position
    // lamps and the four formation strips on the body: their materials, gear callbacks and switching stay native. Everything else follows
    // them through StrobeLamps. Points are art metres (x right, station aft of the nose tip, h = height above ground - 4.00), right side;
    // the left side mirrors. Every lens stands 2 to 4 mm in front of the drawn one (body_parts.py lamps, empennage.py bullet_parts, aero.py
    // tip, winglet and lamp_bay). Source/QA/rotors.py lamps measures that.
    internal static class Lamps
    {
        // What switches a lamp: Strobe, Beacon and Steady follow the position lamps, Landing the nose landing lamp.
        const int Strobe=0, Beacon=1, Steady=2, Landing=3;
        static readonly Color White=new Color(1f,.96f,.88f), Red=new Color(1f,.004f,.002f);

        sealed class Lens
        {
            internal string name,part,node; internal int group; internal bool both,bulb; internal Vector3 at,facing; internal float radius,depth; internal Color color;
            // at = middle of the drawn lens, facing = its axis, both as x, station, h. both = one more on the left. node = moving rig row or null.
            internal Lens(string name,string part,string node,int group,bool both,float x,float s,float h,float fx,float fs,float fh,float radius,float depth,bool bulb,Color color)
            {
                this.name=name;this.part=part;this.node=node;this.group=group;this.both=both;at=new Vector3(x,s,h);facing=new Vector3(fx,fs,fh);
                this.radius=radius;this.depth=depth;this.bulb=bulb;this.color=color;
            }
        }
        static readonly Lens[] Table = {
            new Lens("Strobe_Tip","wingtip_",null,Strobe,true, 24.8853f, 26.2903f, 0.6089f, 0.4104f, -0.9119f, 0.0000f, 0.022f,0.014f,true,White),
            new Lens("Beacon_Top","C17",null,Beacon,false, 0.0000f, 21.0000f, 3.4310f, 0.0000f, 0.0000f, 1.0000f, 0.088f,0.088f,true,Red),
            new Lens("Beacon_Belly","C17",null,Beacon,false, 0.0000f, 17.5500f, -3.2590f, 0.0000f, 0.0000f, -1.0000f, 0.088f,0.088f,true,Red),
            new Lens("Beacon_Fin","fin",null,Beacon,false, 0.0000f, 45.8500f, 12.8382f, 0.0000f, 0.0000f, 1.0000f, 0.071f,0.072f,true,Red),
            new Lens("TailLight","fin",null,Steady,false, 0.0000f, 52.4355f, 11.6600f, 0.0000f, 1.0000f, 0.0000f, 0.046f,0.075f,true,White),
            new Lens("Tail_Low","tail",null,Steady,false, 0.0000f, 46.9143f, 2.2035f, 0.0000f, 0.3053f, -0.9523f, 0.036f,0.012f,false,White),
            new Lens("Aft_Tip","wingtip_",null,Steady,true, 25.1490f, 29.1564f, 0.7510f, 0.0000f, 1.0000f, 0.0000f, 0.021f,0.034f,true,White),
            new Lens("Pod_Nose","fuselage_F",null,Landing,true, 3.2368f, 11.5461f, -2.2871f, 0.8145f, -0.2815f, -0.5073f, 0.158f,0.014f,false,White),
            new Lens("Wing_Root","wingRoot_",null,Landing,true, 3.6101f, 14.2829f, 2.6175f, -0.0990f, -0.9901f, -0.0990f, 0.067f,0.014f,false,White),
            new Lens("Body_Side","cockpit",null,Landing,true, 3.2427f, 7.2384f, -1.2015f, 0.9754f, -0.1627f, -0.1487f, 0.090f,0.014f,false,White),
        };
        // Position lamp in the leading edge of the tip.
        static readonly Vector3 TipLamp = new Vector3(24.7374f, 26.2003f, 0.6219f), TipFacing = new Vector3(.4104f,-.9119f,0f);
        // Two landing lamps on the front of the nose leg: x, station, h, drawn lens radius.
        static readonly Vector4[] LegLamps = {
            new Vector4(-.235f,3.240f,-2.345f,.086f), new Vector4(.235f,3.240f,-2.345f,.086f)};
        static readonly Vector3 LegFacing = new Vector3(0f,-1f,-.06f);
        // Formation strips on the body (native rows), on the fin and on the winglets: one edge from front to aft, then the other.
        const float Proud = .012f;
        static readonly Vector3[] ForwardStrip = {
            new Vector3(3.1223f, 9.8000f, 1.3300f), new Vector3(3.1223f, 10.2000f, 1.3300f), new Vector3(3.1223f, 10.6000f, 1.3300f), new Vector3(3.1225f, 11.0000f, 1.3300f), new Vector3(3.1267f, 11.4000f, 1.3300f),
            new Vector3(3.0547f, 9.8000f, 1.4700f), new Vector3(3.0547f, 10.2000f, 1.4700f), new Vector3(3.0547f, 10.6000f, 1.4700f), new Vector3(3.0551f, 11.0000f, 1.4700f), new Vector3(3.0634f, 11.4000f, 1.4700f)};
        static readonly Vector3 ForwardStripNormal = new Vector3(0.9028f, -0.0054f, 0.4299f);
        static readonly Vector3[] AftStrip = {
            new Vector3(3.0178f, 30.6000f, 1.9500f), new Vector3(3.0362f, 31.0000f, 1.9500f), new Vector3(3.0517f, 31.4000f, 1.9500f), new Vector3(3.0663f, 31.8000f, 1.9500f), new Vector3(3.0802f, 32.2000f, 1.9500f),
            new Vector3(2.9351f, 30.6000f, 2.0900f), new Vector3(2.9555f, 31.0000f, 2.0900f), new Vector3(2.9727f, 31.4000f, 2.0900f), new Vector3(2.9892f, 31.8000f, 2.0900f), new Vector3(3.0046f, 32.2000f, 2.0900f)};
        static readonly Vector3 AftStripNormal = new Vector3(0.8703f, -0.0363f, 0.4911f);
        static readonly Vector3[] FinStrip = {
            new Vector3(0.3739f, 44.0810f, 6.3600f), new Vector3(0.3703f, 44.4961f, 6.8100f), new Vector3(0.3667f, 44.9112f, 7.2600f), new Vector3(0.3631f, 45.3264f, 7.7100f),
            new Vector3(0.3657f, 44.2110f, 6.3600f), new Vector3(0.3621f, 44.6261f, 6.8100f), new Vector3(0.3585f, 45.0412f, 7.2600f), new Vector3(0.3549f, 45.4564f, 7.7100f)};
        static readonly Vector3 FinStripNormal = new Vector3(0.9968f, 0.0623f, -0.0495f);
        static readonly Vector3[] WingletStrip = {
            new Vector3(25.4783f, 28.4394f, 1.6890f), new Vector3(25.5366f, 28.5478f, 1.9237f), new Vector3(25.5940f, 28.6563f, 2.1584f), new Vector3(25.6511f, 28.7647f, 2.3931f),
            new Vector3(25.4726f, 28.6352f, 1.6905f), new Vector3(25.5314f, 28.7255f, 1.9251f), new Vector3(25.5894f, 28.8157f, 2.1597f), new Vector3(25.6470f, 28.9060f, 2.3942f)};
        static readonly Vector3 WingletStripNormal = new Vector3(0.9667f, 0.0343f, -0.2535f);

        // Art point or direction to the aircraft frame.
        static Vector3 Body(Vector3 p,int side) => new Vector3(side*p.x,p.z,Rig.Datum-p.y);
        static Vector3 Way(Vector3 p,int side) => new Vector3(side*p.x,p.z,-p.y).normalized;
        static Quaternion Facing(Vector3 way) => Quaternion.LookRotation(way,Mathf.Abs(way.y)>.95f ? Vector3.forward : Vector3.up);

        // Fixed art rides the hinge of its part where the part has one (Airframe.Owner), so a lamp in it does the same.
        // The hinge is a child of the part and leaves with it.
        static Transform Carrier(UnitPart owner){var hinge=Rigging.Find("C17_Pivot_"+owner.name);return hinge && hinge.IsChildOf(owner.transform) ? hinge : owner.transform;}

        internal static void Mount(Aircraft a,Dictionary<string,UnitPart> parts,Dictionary<string,Transform> nodes)
        {
            var shader=Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var strobes=a.gameObject.AddComponent<StrobeLamps>();
            strobes.gates=new GameObject[2];
            strobes.flashing=new Renderer[5];
            strobes.owners=new UnitPart[5];
            Material glow=null, pale=null;
            // A lamp that cannot be fitted must not keep the aircraft from loading.
            try{ glow=NativeRows(a,parts,nodes,shader,strobes,out pale); }
            catch(Exception e){ Rigging.Log("native lamp rows: "+e.Message); }
            float level=Level(glow);
            try{ Others(a,nodes,shader,level,pale,strobes); }
            catch(Exception e){ Rigging.Log("lamps: "+e.Message); }
        }

        static Material NativeRows(Aircraft a,Dictionary<string,UnitPart> parts,Dictionary<string,Transform> nodes,Shader shader,StrobeLamps strobes,out Material pale)
        {
            var root=a.transform;
            Material glow=null;
            pale=null;
            var installed=new HashSet<string>();
            foreach(var row in Fields.Get<Array>(a.GetComponent<NavLights>(),"navLights"))
            {
                var renderer=Fields.Get<Renderer>(row,"renderer");
                if(!renderer)continue;
                var lamp=renderer.transform;
                string name=lamp.name;
                bool nose=name=="gearLight_F";
                bool tip=name=="navlight_L" || name=="navlight_R";
                bool ahead=name=="slimelight_FL" || name=="slimelight_FR";
                bool behind=name=="slimelight_RL" || name=="slimelight_RR";
                if(!(nose || tip || ahead || behind) || !installed.Add(name)) continue;
                int d=name.EndsWith("L",StringComparison.Ordinal) ? -1 : 1;
                string side=d<0 ? "L" : "R";
                // Every lamp is a child of the part that carries its fixture, so it leaves with it.
                var owner=parts[nose ? "cockpit" : tip ? "wingtip_"+side : ahead ? "fuselage_F" : "tail"];
                lamp.SetParent(nose ? nodes["gear_F_sprung"] : Carrier(owner),false);
                lamp.localScale=Vector3.one;
                Vector3 center,facing;
                Color tint;
                if(nose)
                {
                    center=(Body(LegLamps[0],1)+Body(LegLamps[1],1))*.5f;
                    facing=Way(LegFacing,1);
                    tint=new Color(.78f,.79f,.73f);
                }
                else if(tip)
                {
                    center=Body(TipLamp,d);
                    facing=Way(TipFacing,d);
                    tint=d<0 ? new Color(.64f,.028f,.024f) : new Color(.023f,.58f,.18f);
                    glow=Fields.Get<Material>(row,"litMaterial");
                }
                else
                {
                    center=Body((ahead ? ForwardStrip : AftStrip)[2],d);
                    facing=Way(ahead ? ForwardStripNormal : AftStripNormal,d);
                    tint=new Color(.43f,.49f,.37f);
                    pale=Fields.Get<Material>(row,"litMaterial");
                }
                lamp.SetPositionAndRotation(root.TransformPoint(center),root.rotation*Facing(facing));
                Vector3 Inside(Vector3 p)=>lamp.InverseTransformPoint(root.TransformPoint(p));
                Mesh lens=nose ? Join("Landing",LegLamps.Select(p=>Glass(p.w*.91f,.012f,false,24)).ToArray(),LegLamps.Select(p=>Inside(Body(p,1))).ToArray())
                    : tip ? Join("Tip",new[]{Glass(.034f,.043f,true,24)},new[]{Vector3.back*.016f})
                    : Bands(ahead ? ForwardStrip : AftStrip,ahead ? ForwardStripNormal : AftStripNormal,d,Inside,
                        v=>lamp.InverseTransformDirection(root.TransformDirection(v)));
                lamp.gameObject.layer=owner.gameObject.layer;
                lamp.GetComponent<MeshFilter>().sharedMesh=lens;
                renderer.sharedMaterial=new Material(shader){name="C17_Cold_"+name,color=tint};
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                renderer.forceRenderingOff=false;
                renderer.enabled=true;
                lamp.gameObject.SetActive(true);
                Fields.Set(row,"part",owner);
                var objects=Fields.Get<GameObject[]>(row,"objects");
                foreach(var obj in objects)
                {
                    if(!obj)continue;
                    obj.transform.SetParent(lamp,false);
                    obj.transform.localPosition=Vector3.zero;
                    // The landing beam points a little below the nose.
                    if(nose)obj.transform.rotation=root.rotation*Quaternion.Euler(4.6f,0,0);
                    else obj.transform.localRotation=Quaternion.identity;
                }
                var first=objects.FirstOrDefault(o=>o);
                if(tip)strobes.gates[d<0 ? 0 : 1]=first;
                if(nose)strobes.landing=first;
            }
            if(installed.Count!=7)Rigging.Log("light rows "+installed.Count+"/7");
            return glow;
        }

        static void Others(Aircraft a,Dictionary<string,Transform> nodes,Shader shader,float level,Material pale,StrobeLamps strobes)
        {
            var root=a.transform;
            var paints=new Dictionary<Color,Material>();
            var more=new List<Renderer>(); var carriers=new List<UnitPart>(); var groups=new List<int>();
            Renderer Put(string name,UnitPart owner,Transform parent,Vector3 at,Vector3 way,Mesh mesh,Color color,Material own=null)
            {
                var lens=new GameObject("C17_Lamp_"+name){layer=owner.gameObject.layer};
                lens.transform.SetParent(parent,false);
                lens.transform.SetPositionAndRotation(root.TransformPoint(at),root.rotation*Facing(way));
                lens.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=lens.AddComponent<MeshRenderer>();
                var paint=own;
                if(!paint && !paints.TryGetValue(color,out paint))paints[color]=paint=Luminous(shader,"C17_Lamp",color,level);
                r.sharedMaterial=paint;
                r.shadowCastingMode=ShadowCastingMode.Off;
                r.receiveShadows=false;
                r.enabled=false;
                return r;
            }
            void Keep(Renderer r,UnitPart owner,int group){more.Add(r);carriers.Add(owner);groups.Add(group);}
            int beacons=0;
            foreach(var lamp in Table)
            {
                var mesh=Join(lamp.name,new[]{Glass(lamp.radius,lamp.depth,lamp.bulb,lamp.bulb ? 20 : 14)},new[]{Vector3.back*(lamp.bulb ? .44f*lamp.depth : 0f)});
                for(int d=lamp.both ? -1 : 1;d<2;d+=2)
                {
                    string side=d<0 ? "L" : "R";
                    var owner=Rigging.Part(lamp.part.EndsWith("_",StringComparison.Ordinal) ? lamp.part+side : lamp.part);
                    Transform parent=Carrier(owner);
                    if(lamp.node!=null && !nodes.TryGetValue(lamp.node,out parent)){Rigging.Log("no rig node "+lamp.node+" for lamp "+lamp.name);continue;}
                    var r=Put(lamp.both ? lamp.name+"_"+side : lamp.name,owner,parent,Body(lamp.at,d),Way(lamp.facing,d),mesh,lamp.color);
                    if(lamp.group==Strobe || lamp.group==Beacon)
                    {
                        int i=lamp.group==Strobe ? (d<0 ? 0 : 1) : 2+beacons++;
                        strobes.flashing[i]=r;strobes.owners[i]=owner;
                    }
                    else if(lamp.name=="TailLight"){strobes.steady=r;strobes.tail=owner;}
                    else Keep(r,owner,lamp.group);
                }
            }
            // Strips on the fin and on the winglets, with the lit material of the native ones.
            for(int d=-1;d<2 && pale;d+=2)
                foreach(var (name,part,edge,normal) in new[]{("Fin","fin",FinStrip,FinStripNormal),("Winglet",d<0 ? "wingtip_L" : "wingtip_R",WingletStrip,WingletStripNormal)})
                {
                    var owner=Rigging.Part(part);
                    Vector3 at=Body(edge[1],d),way=Way(normal,d);
                    var back=Quaternion.Inverse(Facing(way));
                    Keep(Put("Strip_"+name+(d<0 ? "_L" : "_R"),owner,Carrier(owner),at,way,Bands(edge,normal,d,p=>back*(p-at),v=>back*v),Color.white,pale),owner,Steady);
                }
            strobes.others=more.ToArray();strobes.carriers=carriers.ToArray();strobes.groups=groups.ToArray();
        }

        /// <summary>The donor's landing light, null when it has none. Measure for the brightness of every light that is added.</summary>
        internal static Light LandingLight(Aircraft a)
        {
            try
            {
                foreach(var row in Fields.Get<Array>(a.GetComponent<NavLights>(),"navLights"))
                {
                    var renderer=Fields.Get<Renderer>(row,"renderer");
                    if(!renderer || renderer.name!="gearLight_F")continue;
                    foreach(var obj in Fields.Get<GameObject[]>(row,"objects"))
                        if(obj && obj.GetComponentInChildren<Light>(true) is Light light && light)return light;
                }
            }
            catch(Exception e){ Rigging.Log("landing light: "+e.Message); }
            return null;
        }

        internal static float Level(Material native)
        {
            float level=native && native.HasProperty("_EmissionColor") ? native.GetColor("_EmissionColor").maxColorComponent : 0f;
            return level<1f ? 8f : level;
        }
        // As bright as the native lit lens, own colour. This pair of keywords is the variant that the player has and lights.
        internal static Material Luminous(Shader shader,string name,Color color,float level)
        {
            var mat=new Material(shader){name=name,color=new Color(color.r*.3f,color.g*.3f,color.b*.3f)};
            mat.SetFloat("_SpecularHighlights",0f);
            mat.shaderKeywords=new[]{"_EMISSION","_SPECULARHIGHLIGHTS_OFF"};
            mat.SetColor("_EmissionColor",color*level);
            return mat;
        }

        // Flat band on the skin: edge points front to aft, then the other edge. The left side is a mirror image, so the winding is set by the normal.
        static Mesh Bands(Vector3[] edge,Vector3 normal,int d,Func<Vector3,Vector3> inside,Func<Vector3,Vector3> turned)
        {
            var points=new List<Vector3>(); var up=new List<Vector3>(); var uv=new List<Vector2>(); var tri=new List<int>();
            int n=edge.Length/2;
            var way=Way(normal,d);
            foreach(var p in edge)points.Add(inside(Body(p,d)+way*Proud));
            for(int i=0;i<2*n;i++){up.Add(turned(way));uv.Add(new Vector2(.05f+.9f*(i%n)/(n-1),i<n ? .95f : .05f));}
            bool front=Vector3.Dot(Vector3.Cross(points[1]-points[0],points[n]-points[0]),turned(way))>0f;
            for(int i=0;i+1<n;i++)
            {
                int a=i,b=a+1,c=a+n,e=b+n;
                tri.AddRange(front ? new[]{a,b,c,b,e,c} : new[]{a,c,b,b,c,e});
            }
            var mesh=new Mesh{name="C17_FormationGlass",vertices=points.ToArray(),normals=up.ToArray(),uv=uv.ToArray(),triangles=tri.ToArray()};
            mesh.RecalculateBounds();mesh.RecalculateTangents();
            mesh.UploadMeshData(true);
            return mesh;
        }

        sealed class Shell { internal Vector3[] points; internal Vector2[] uv; internal int[] tri; }
        static Mesh Join(string name,Shell[] shells,Vector3[] offsets)
        {
            var points=new List<Vector3>(); var uv=new List<Vector2>(); var tri=new List<int>();
            for(int i=0;i<shells.Length;i++)
            {
                int first=points.Count;
                foreach(var p in shells[i].points)points.Add(p+offsets[i]);
                uv.AddRange(shells[i].uv);
                foreach(int t in shells[i].tri)tri.Add(first+t);
            }
            var mesh=new Mesh{name="C17_"+name+"Glass",vertices=points.ToArray(),uv=uv.ToArray(),triangles=tri.ToArray()};
            mesh.RecalculateBounds();mesh.RecalculateNormals();mesh.RecalculateTangents();
            mesh.UploadMeshData(true);
            return mesh;
        }

        // A round lens that faces +z, flat or a bulb. Its skirt reaches back into the socket.
        static Shell Glass(float radius,float depth,bool bulb,int n)
        {
            Vector2[] rings=bulb ? new[]{new Vector2(-.12f,.99f),new Vector2(.0f,1.0f),
                new Vector2(.45f,.92f),new Vector2(.77f,.70f),new Vector2(.94f,.40f),
                new Vector2(1.0f,.11f)} :
                new[]{new Vector2(-1.45f,1f),new Vector2(.46f,1f),new Vector2(1f,.945f)};
            var points=new Vector3[n*rings.Length];
            var uv=new Vector2[points.Length];
            var tri=new List<int>(n*6*rings.Length);
            for(int r=0;r<rings.Length;r++)
            for(int i=0;i<n;i++)
            {
                float t=2*Mathf.PI*i/n;
                float x=Mathf.Cos(t)*rings[r].y,y=Mathf.Sin(t)*rings[r].y;
                int a=r*n+i,b=r*n+(i+1)%n;
                points[a]=new Vector3(radius*x,radius*y,depth*rings[r].x);
                uv[a]=new Vector2(.5f+.45f*x,.5f+.45f*y);
                if(r+1<rings.Length)tri.AddRange(new[]{a,b,b+n,a,b+n,a+n});
                else if(i>0 && i<n-1)tri.AddRange(new[]{r*n,a,b});
            }
            return new Shell{points=points,uv=uv,tri=tri.ToArray()};
        }
    }

    // Lamps that follow the native ones: strobes and beacons flash and the white lamps stand while the position lamps are lit,
    // the landing lamps in the pod noses and on the body sides go with the nose landing lamp. No allocation.
    public sealed class StrobeLamps : MonoBehaviour
    {
        public GameObject[] gates;                                   // native light objects of the left and right tip lamps
        public GameObject landing;                                   // the one of the nose landing lamp
        public Renderer[] flashing;                                  // tip left, tip right, then the beacons
        public UnitPart[] owners;
        public Renderer steady;
        public UnitPart tail;                                        // carries the steady light
        public Renderer[] others;                                    // same order as carriers and groups (Lamps: 2 steady, 3 landing)
        public UnitPart[] carriers;
        public int[] groups;
        int state=-1;

        static bool On(UnitPart owner)=>owner && !owner.IsDetached();

        void Update()
        {
            float t=Mathf.Repeat(Time.time,1.2f);
            bool tips=t<.06f || t>.16f && t<.22f, beacon=t>.60f && t<.72f;
            bool left=gates[0] && gates[0].activeInHierarchy, right=gates[1] && gates[1].activeInHierarchy;
            bool any=left || right, down=landing && landing.activeInHierarchy;
            // The last bit turns over every two seconds, so that a lamp on a lost part goes dark even when nothing else changes.
            int now=(tips && left ? 1 : 0)|(tips && right ? 2 : 0)|(beacon && any ? 4 : 0)|(any ? 8 : 0)|(down ? 16 : 0)|((int)(Time.time*.5f)&1)<<5;
            if(now==state)return;
            state=now;
            for(int i=0;i<flashing.Length;i++)
                if(flashing[i])flashing[i].enabled=(now&(i<2 ? 1<<i : 4))!=0 && On(owners[i]);
            if(steady)steady.enabled=any && On(tail);
            for(int i=0;others!=null && i<others.Length;i++)
                if(others[i])others[i].enabled=(groups[i]==2 ? any : down) && On(carriers[i]);
        }
    }
}
