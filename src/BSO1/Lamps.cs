using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace BSO1
{
    // Lens surfaces in the fixtures the art draws. The seven stock switching rows carry the nose landing lamps, the two position
    // lamps and the four formation strips on the body: their materials, gear callbacks and switching stay native. Everything else follows
    // them through StrobeLamps. Points are art metres (x right, station aft of the nose tip, h = height above ground - 4.60), right side;
    // the left side mirrors. Every lens stands a few millimetres in front of the drawn one (body_parts.py lamps and beacon, aero.py tips,
    // empennage.py fin cap, undercarriage.py nose leg). Source/QA/rotors.py lamps measures that. The bay lamps are lights, see BayLights.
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
            new Lens("Strobe_Tip","wingtip_",null,Strobe,true, 15.6878f, 46.4291f, -0.7553f, 0.4104f, -0.9119f, 0.0000f, 0.0189f,0.0427f,true,White),
            new Lens("Beacon_Top","BSO1",null,Beacon,false, 0.0000f, 27.4500f, 3.1098f, 0.0000f, 0.0000f, 1.0000f, 0.0840f,0.0933f,true,Red),
            new Lens("Beacon_Belly","fuselage_R",null,Beacon,false, 0.0000f, 48.7000f, -1.0464f, 0.0000f, 0.0000f, -1.0000f, 0.0840f,0.0933f,true,Red),
            new Lens("TailLight","tail",null,Steady,false, 0.0000f, 61.2676f, 0.7050f, 0.0000f, 1.0000f, 0.0000f, 0.0131f,0.0240f,true,White),
            new Lens("Fin_Cap","fin",null,Steady,false, 0.0000f, 58.6242f, 6.1600f, 0.0000f, 1.0000f, 0.0000f, 0.0137f,0.0251f,true,White),
            new Lens("Aft_Tip","wingtip_",null,Steady,true, 15.9300f, 49.8112f, -0.7193f, 0.0000f, 1.0000f, 0.0000f, 0.0147f,0.0273f,true,White),
            new Lens("Body_Side","fuselage_F",null,Landing,true, 1.8275f, 18.1999f, 0.4990f, 0.9659f, -0.0305f, -0.2569f, 0.0643f,0.0140f,false,White),
            new Lens("Taxi","cockpit","gear_F_sprung",Landing,false, 0.0000f, 14.4870f, -2.8000f, 0.0000f, -1.0000f, 0.0000f, 0.0620f,0.0140f,false,White),
        };
        // Position lamp in the leading edge of the tip.
        static readonly Vector3 TipLamp = new Vector3(15.5838f, 46.2996f, -0.7510f), TipFacing = new Vector3(.4104f,-.9119f,0f);
        // Two landing lamps on the front of the nose leg: x, station, h, drawn lens radius.
        static readonly Vector4[] LegLamps = {
            new Vector4(-.215f,14.492f,-2.580f,.088f), new Vector4(.215f,14.492f,-2.580f,.088f)};
        static readonly Vector3 LegFacing = new Vector3(0f,-1f,-.06f);
        // Formation strips on the body, four native rows: one edge from front to aft, then the other.
        const float Proud = .012f;
        static readonly Vector3[] ForwardStrip = {
            new Vector3(1.8640f, 17.4200f, 1.5450f), new Vector3(1.8705f, 17.8100f, 1.5450f), new Vector3(1.8753f, 18.2000f, 1.5450f), new Vector3(1.8781f, 18.5900f, 1.5450f), new Vector3(1.8784f, 18.9800f, 1.5450f),
            new Vector3(1.8572f, 17.4200f, 1.6150f), new Vector3(1.8632f, 17.8100f, 1.6150f), new Vector3(1.8677f, 18.2000f, 1.6150f), new Vector3(1.8700f, 18.5900f, 1.6150f), new Vector3(1.8699f, 18.9800f, 1.6150f)};
        static readonly Vector3 ForwardStripNormal = new Vector3(0.994f, -0.0082f, 0.1092f);
        static readonly Vector3[] AftStrip = {
            new Vector3(1.2416f, 49.0200f, 0.9150f), new Vector3(1.2299f, 49.3350f, 0.9150f), new Vector3(1.2162f, 49.6500f, 0.9150f), new Vector3(1.2009f, 49.9650f, 0.9150f), new Vector3(1.1847f, 50.2800f, 0.9150f),
            new Vector3(1.2230f, 49.0200f, 0.9850f), new Vector3(1.2114f, 49.3350f, 0.9850f), new Vector3(1.1979f, 49.6500f, 0.9850f), new Vector3(1.1829f, 49.9650f, 0.9850f), new Vector3(1.1669f, 50.2800f, 0.9850f)};
        static readonly Vector3 AftStripNormal = new Vector3(0.9668f, 0.0428f, 0.2518f);

        // Art point or direction to the aircraft frame.
        static Vector3 Body(Vector3 p,int side) => new Vector3(side*p.x,p.z,Rig.Datum-p.y);
        static Vector3 Way(Vector3 p,int side) => new Vector3(side*p.x,p.z,-p.y).normalized;
        static Quaternion Facing(Vector3 way) => Quaternion.LookRotation(way,Mathf.Abs(way.y)>.95f ? Vector3.forward : Vector3.up);

        // Fixed art rides the hinge of its part where the part has one (Airframe.Owner), so a lamp in it does the same.
        // The hinge is a child of the part and leaves with it.
        static Transform Carrier(UnitPart owner){var hinge=Rigging.Find("BSO1_Pivot_"+owner.name);return hinge && hinge.IsChildOf(owner.transform) ? hinge : owner.transform;}

        internal static void Mount(Aircraft a,Dictionary<string,UnitPart> parts,Dictionary<string,Transform> nodes)
        {
            var shader=Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var strobes=a.gameObject.AddComponent<StrobeLamps>();
            strobes.gates=new GameObject[2];
            strobes.flashing=new Renderer[4];
            strobes.owners=new UnitPart[4];
            Material glow=null;
            // A lamp that cannot be fitted must not keep the aircraft from loading.
            try{ glow=NativeRows(a,parts,nodes,shader,strobes); }
            catch(Exception e){ Rigging.Log("native lamp rows: "+e.Message); }
            float level=Level(glow);
            BayLights.Install(a,parts);
            try{ Others(a,nodes,shader,level,strobes); }
            catch(Exception e){ Rigging.Log("lamps: "+e.Message); }
        }

        static Material NativeRows(Aircraft a,Dictionary<string,UnitPart> parts,Dictionary<string,Transform> nodes,Shader shader,StrobeLamps strobes)
        {
            var root=a.transform;
            Material glow=null;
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
                var owner=parts[nose ? "cockpit" : tip ? "wingtip_"+side : ahead ? "fuselage_F" : "fuselage_R"];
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
                }
                lamp.SetPositionAndRotation(root.TransformPoint(center),root.rotation*Facing(facing));
                Vector3 Inside(Vector3 p)=>lamp.InverseTransformPoint(root.TransformPoint(p));
                Mesh lens=nose ? Join("Landing",LegLamps.Select(p=>Glass(p.w*.91f,.012f,false,24)).ToArray(),LegLamps.Select(p=>Inside(Body(p,1))).ToArray())
                    : tip ? Join("Tip",new[]{Glass(.0231f,.0427f,true,24)},new[]{Vector3.back*.0188f})
                    : Bands(ahead ? ForwardStrip : AftStrip,ahead ? ForwardStripNormal : AftStripNormal,d,Inside,
                        v=>lamp.InverseTransformDirection(root.TransformDirection(v)));
                lamp.gameObject.layer=owner.gameObject.layer;
                lamp.GetComponent<MeshFilter>().sharedMesh=lens;
                renderer.sharedMaterial=new Material(shader){name="BSO1_Cold_"+name,color=tint};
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
                    // The nose stands 5 degrees up on the approach: the beam points 7 below it to meet the runway.
                    if(nose)obj.transform.rotation=root.rotation*Quaternion.Euler(7f,0,0);
                    else obj.transform.localRotation=Quaternion.identity;
                }
                var first=objects.FirstOrDefault(o=>o);
                if(tip)strobes.gates[d<0 ? 0 : 1]=first;
                if(nose)strobes.landing=first;
            }
            if(installed.Count!=7)Rigging.Log("light rows "+installed.Count+"/7");
            return glow;
        }

        static void Others(Aircraft a,Dictionary<string,Transform> nodes,Shader shader,float level,StrobeLamps strobes)
        {
            var root=a.transform;
            var paints=new Dictionary<Color,Material>();
            var more=new List<Renderer>(); var carriers=new List<UnitPart>(); var groups=new List<int>();
            Renderer Put(string name,UnitPart owner,Transform parent,Vector3 at,Vector3 way,Mesh mesh,Color color)
            {
                var lens=new GameObject("BSO1_Lamp_"+name){layer=owner.gameObject.layer};
                lens.transform.SetParent(parent,false);
                lens.transform.SetPositionAndRotation(root.TransformPoint(at),root.rotation*Facing(way));
                lens.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=lens.AddComponent<MeshRenderer>();
                if(!paints.TryGetValue(color,out var paint))paints[color]=paint=Luminous(shader,"BSO1_Lamp",color,level);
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
            var mesh=new Mesh{name="BSO1_FormationGlass",vertices=points.ToArray(),normals=up.ToArray(),uv=uv.ToArray(),triangles=tri.ToArray()};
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
            var mesh=new Mesh{name="BSO1_"+name+"Glass",vertices=points.ToArray(),uv=uv.ToArray(),triangles=tri.ToArray()};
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
    // the taxi lamp and the lamps on the body sides go with the nose landing lamp. No allocation.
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

    /// <summary>One small lamp without shadows at the roof of every launcher station. It burns while the doors of its bay are open.</summary>
    public sealed class BayLights : MonoBehaviour
    {
        // Station, height of the lamp (bay roof), bay number: middle of the five launcher stations.
        static readonly Vector3[] Places = {
            new Vector3(18.375f, 1.95f, 0f), new Vector3(23.375f, 1.95f, 0f), new Vector3(28.525f, 1.55f, 1f), new Vector3(33.525f, 1.55f, 1f), new Vector3(44.850f, .66f, 2f)};
        const float Range = 6f, Power = 2.2f;
        public Aircraft aircraft;
        public Light[] lamps;
        float next;

        internal static void Install(Aircraft a,Dictionary<string,UnitPart> parts)
        {
            var lights=a.gameObject.AddComponent<BayLights>();
            lights.aircraft=a;
            lights.lamps=new Light[Places.Length];
            for(int i=0;i<Places.Length;i++)
            {
                var owner=parts[StoreBay.Owners[(int)Places[i].z]].transform;
                var node=new GameObject("BSO1_BayLight_"+i){layer=owner.gameObject.layer};
                node.transform.SetParent(owner,false);
                node.transform.position=a.transform.TransformPoint(new Vector3(0f,Places[i].y,Rig.Datum-Places[i].x));
                var lamp=lights.lamps[i]=node.AddComponent<Light>();
                lamp.type=LightType.Point;lamp.range=Range;lamp.intensity=Power;lamp.color=new Color(1f,.94f,.82f);
                lamp.shadows=LightShadows.None;lamp.enabled=false;
            }
        }
        void Update()
        {
            if(Time.time<next)return;
            next=Time.time+.2f;
            for(int i=0;i<lamps.Length;i++)
                if(lamps[i])lamps[i].enabled=StoreBay.Openness(aircraft,(int)Places[i].z)>.03f;
        }
    }
}
