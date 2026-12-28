using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace AN225
{
    // Lens surfaces in the fixtures the art draws. Three of the stock switching rows carry the landing lamps of the two nose legs and the
    // position lamps: their materials, gear callbacks and switching stay native. The four formation strips of the donor are not drawn, the
    // real aircraft has none. Everything else follows the native lamps through StrobeLamps. Points are art metres (x right, station aft
    // of the nose tip, h of the art frame), right side; the left side mirrors.
    internal static class Lamps
    {
        // What switches a lamp: Strobe, Beacon and Steady follow the position lamps, Landing the landing lamps of the nose legs.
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
            new Lens("Strobe_Tip","wingtip_",null,Strobe,true, 44.2020f,50.1850f,1.4338f, 1f,0f,0f, .028f,.014f,true,White),
            new Lens("Aft_Tip","wingtip_",null,Steady,true, 43.9000f,51.3100f,1.4352f, .1f,1f,0f, .018f,.045f,true,White),
            // Source/Art/body_parts.py: beacons, tail light, two lamps behind each glass of the lifting nose.
            new Lens("Beacon_Top","AN225",null,Beacon,false, 0f,26.2000f,5.2700f, 0f,0f,1f, .084f,.050f,true,Red),
            new Lens("Beacon_Belly","fuselage_F",null,Beacon,false, 0f,22.4000f,-3.6380f, 0f,0f,-1f, .084f,.050f,true,Red),
            new Lens("TailLight","tail",null,Steady,false, 0f,77.7100f,3.1200f, 0f,1f,0f, .056f,.032f,true,White),
            new Lens("Nose_Fore","nose","AN225_Visor",Landing,true, 1.4712f,3.4733f,-1.9197f, .3517f,-.2260f,-.9084f, .110f,.006f,false,White),
            new Lens("Nose_Aft","nose","AN225_Visor",Landing,true, 1.6816f,3.6990f,-1.8898f, .3517f,-.2260f,-.9084f, .110f,.006f,false,White),
            // lamp_bay in Source/Art/aero.py: landing lamp behind the glass of the wing root leading edge.
            new Lens("Root","wingRoot_",null,Landing,true, 3.9835f,23.5720f,4.3860f, -.0498f,-.9956f,-.0797f, .082f,.008f,false,White),
            // Outer lamp on each nose leg, the second row of N_LAMPS in Source/Art/undercarriage_rig.py.
            new Lens("Taxi","cockpit","gear_F_sprung",Landing,true, 1.0550f,10.4000f,-3.4650f, 0f,-.998f,-.060f, .063f,.008f,false,White),
        };
        // Position lamp behind the clear leading edge of the tip.
        static readonly Vector3 TipLamp = new Vector3(43.8700f,48.2400f,1.4390f), TipFacing = new Vector3(.35f,-1f,0f);
        // Landing lamps, one on each nose leg: x, station, h, drawn lens radius. The first row of N_LAMPS.
        static readonly Vector4[] LegLamps = {
            new Vector4(-.825f,10.4000f,-3.4650f,.078f), new Vector4(.825f,10.4000f,-3.4650f,.078f)};
        static readonly Vector3 LegFacing = new Vector3(0f,-.998f,-.060f);

        // Art point or direction to the aircraft frame.
        static Vector3 Body(Vector3 p,int side) => new Vector3(side*p.x,p.z,Rig.Datum-p.y);
        static Vector3 Way(Vector3 p,int side) => new Vector3(side*p.x,p.z,-p.y).normalized;
        static Quaternion Facing(Vector3 way) => Quaternion.LookRotation(way,Mathf.Abs(way.y)>.95f ? Vector3.forward : Vector3.up);

        // Fixed art rides the hinge of its part where the part has one (Airframe.Owner), so a lamp in it does the same. The hinge is a child of the part and leaves with it.
        static Transform Carrier(UnitPart owner){var hinge=Rigging.Find("AN225_Pivot_"+owner.name);return hinge && hinge.IsChildOf(owner.transform) ? hinge : owner.transform;}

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
                bool strip=name.StartsWith("slimelight_",StringComparison.Ordinal);
                if(!(nose || tip || strip) || !installed.Add(name)) continue;
                int d=name.EndsWith("L",StringComparison.Ordinal) ? -1 : 1;
                string side=d<0 ? "L" : "R";
                // Every lamp is a child of the part that carries its fixture, so it leaves with it.
                var owner=parts[nose ? "cockpit" : "wingtip_"+side];
                lamp.SetParent(nose ? nodes["gear_F_sprung"] : Carrier(owner),false);
                lamp.localScale=Vector3.one;
                if(strip)
                {
                    // Switched as before and never drawn.
                    lamp.SetPositionAndRotation(root.TransformPoint(Body(TipLamp,d)),root.rotation);
                    renderer.forceRenderingOff=true;
                    Fields.Set(row,"part",owner);
                    foreach(var light in lamp.GetComponentsInChildren<Light>(true))light.enabled=false;
                    continue;
                }
                Vector3 center,facing;
                Color tint;
                if(nose)
                {
                    center=(Body(LegLamps[0],1)+Body(LegLamps[1],1))*.5f;
                    facing=Way(LegFacing,1);
                    tint=new Color(.78f,.79f,.73f);
                }
                else
                {
                    center=Body(TipLamp,d);
                    facing=Way(TipFacing,d);
                    tint=d<0 ? new Color(.64f,.028f,.024f) : new Color(.023f,.58f,.18f);
                    glow=Fields.Get<Material>(row,"litMaterial");
                }
                lamp.SetPositionAndRotation(root.TransformPoint(center),root.rotation*Facing(facing));
                Vector3 Inside(Vector3 p)=>lamp.InverseTransformPoint(root.TransformPoint(p));
                Mesh lens=nose ? Join("Landing",LegLamps.Select(p=>Glass(p.w*.91f,.012f,false,24)).ToArray(),LegLamps.Select(p=>Inside(Body(p,1))).ToArray())
                    : Join("Tip",new[]{Glass(.031f,.076f,true,24)},new[]{Vector3.back*.034f});
                lamp.gameObject.layer=owner.gameObject.layer;
                lamp.GetComponent<MeshFilter>().sharedMesh=lens;
                renderer.sharedMaterial=new Material(shader){name="AN225_Cold_"+name,color=tint};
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

        static void Others(Aircraft a,Dictionary<string,Transform> nodes,Shader shader,float level,StrobeLamps strobes)
        {
            var root=a.transform;
            var paints=new Dictionary<Color,Material>();
            var more=new List<Renderer>(); var carriers=new List<UnitPart>(); var groups=new List<int>();
            Renderer Put(string name,UnitPart owner,Transform parent,Vector3 at,Vector3 way,Mesh mesh,Color color,Material own=null)
            {
                var lens=new GameObject("AN225_Lamp_"+name){layer=owner.gameObject.layer};
                lens.transform.SetParent(parent,false);
                lens.transform.SetPositionAndRotation(root.TransformPoint(at),root.rotation*Facing(way));
                lens.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=lens.AddComponent<MeshRenderer>();
                var paint=own;
                if(!paint && !paints.TryGetValue(color,out paint))paints[color]=paint=Luminous(shader,"AN225_Lamp",color,level);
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
            var mesh=new Mesh{name="AN225_"+name+"Glass",vertices=points.ToArray(),uv=uv.ToArray(),triangles=tri.ToArray()};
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
    // the lamps in the nose and on the nose legs go with the native landing lamp. No allocation.
    public sealed class StrobeLamps : MonoBehaviour
    {
        public GameObject[] gates;                                   // native light objects of the left and right tip lamps
        public GameObject landing;                                   // the one of the landing lamps on the nose legs
        public Renderer[] flashing;                                  // tip left, tip right, beacon on the crown, beacon on the belly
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
            int now=(tips && left ? 1 : 0)|(tips && right ? 2 : 0)|(beacon && any ? 4 : 0)|(any ? 8 : 0)|(down ? 16 : 0)|((int)(Time.time*.5f)&1)<<6;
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
