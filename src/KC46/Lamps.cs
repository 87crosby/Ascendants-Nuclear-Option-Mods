using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace KC46
{
    // Lens surfaces in the fixtures the art draws. The seven stock switching rows carry the nose landing lamps, the two position
    // lamps and the four formation strips: their materials, gear callbacks and switching stay native. Everything else follows
    // them through StrobeLamps. Points are art metres (x right, station aft of the nose tip, h of the art frame), right side;
    // the left side mirrors, but for lenses that one side alone has. QA/rotors.py reads every number of this file and compares it with the art modules.
    internal static class Lamps
    {
        // What switches a lamp: Strobe, Beacon and Steady follow the position lamps, Landing the nose landing lamp, Refuel the boom.
        // NoseRed goes with the nose landing lamp too, but only when it is dark.
        const int Strobe=0, Beacon=1, Steady=2, Landing=3, Refuel=4, NoseRed=5;
        // Glow of the red units against the landing lamp. By day the drawn lenses are red glass without light.
        const float NoseRedShare=.12f;
        static readonly Color White=new Color(1f,.96f,.88f), Red=new Color(1f,.004f,.002f), Amber=new Color(1f,.48f,.06f), Soft=new Color(.55f,.52f,.46f);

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
            new Lens("Strobe_Tip","wingtip_",null,Strobe,true, 23.7920f,31.1254f,1.2532f, 1f,0f,0f, .028f,.014f,true,White),
            new Lens("Beacon_Top","KC46",null,Beacon,false, 0f,20.5500f,3.3735f, 0f,0f,1f, .084f,.088f,true,Red),
            new Lens("Beacon_Belly","KC46",null,Beacon,false, 0f,17.1500f,-2.1682f, 0f,0f,-1f, .084f,.088f,true,Red),
            new Lens("TailLight","tail",null,Steady,false, 0f,46.6055f,.6190f, 0f,.106f,-.994f, .036f,.024f,true,White),
            new Lens("Aft_Tip","wingtip_",null,Steady,true, 23.5556f,32.7396f,1.2281f, .1f,1f,0f, .018f,.045f,true,White),
            new Lens("Logo","tail_",null,Steady,true, 3.1000f,41.9031f,1.5747f, 0f,-.05f,1f, .068f,.006f,false,Soft),
            new Lens("Root_Inner","wingRoot_",null,Landing,true, 2.7625f,15.8996f,-.5402f, -.10f,-1f,-.06f, .068f,.012f,false,White),
            new Lens("Root_Outer","wingRoot_",null,Landing,true, 2.8817f,16.0003f,-.5383f, -.10f,-1f,-.06f, .032f,.008f,false,White),
            new Lens("Taxi","cockpit","gear_F_unsprung",Landing,false, 0f,4.4219f,-3.0614f, 0f,-.998f,.056f, .058f,.010f,false,White),
            new Lens("Rendezvous","cockpit",null,Refuel,false, .3311f,1.3285f,-1.0445f, .267f,-.383f,-.884f, .048f,.013f,false,Amber),
            // Four on the left side and two on the right, as photographs show: one row each, x with its sign.
            new Lens("Flood_Side0","fuselage_R",null,Refuel,false, -2.4592f,30.1100f,-0.1513f, -0.975f,0f,-0.221f, .055f,.005f,false,Soft),
            new Lens("Flood_Side1","fuselage_R",null,Refuel,false, -2.4592f,31.7800f,-0.1513f, -0.975f,0f,-0.221f, .055f,.005f,false,Soft),
            new Lens("Flood_Side2","fuselage_R",null,Refuel,false, -2.3401f,31.7800f,-0.5322f, -0.927f,0f,-0.374f, .055f,.005f,false,Soft),
            new Lens("Flood_Side3","fuselage_R",null,Refuel,false, -1.9937f,31.2000f,-1.1337f, -0.789f,0f,-0.614f, .055f,.005f,false,Soft),
            new Lens("Flood_Side4","fuselage_R",null,Refuel,false, 2.3105f,29.4700f,-0.6024f, 0.916f,0f,-0.402f, .055f,.005f,false,Soft),
            new Lens("Flood_Side5","fuselage_R",null,Refuel,false, 2.3401f,30.8500f,-0.5322f, 0.927f,0f,-0.374f, .055f,.005f,false,Soft),
            new Lens("Flood_Belly0","fuselage_R",null,Refuel,true, .5837f,29.5500f,-2.0482f, .229f,0f,-.973f, .066f,.005f,false,Soft),
            new Lens("Flood_Belly1","fuselage_R",null,Refuel,true, .6239f,33.2012f,-2.0298f, .244f,.078f,-.967f, .066f,.005f,false,Soft),
            new Lens("Flood_Boom0","tail",null,Refuel,true, .4213f,39.5503f,-1.0684f, .630f,.158f,-.761f, .042f,.006f,false,Soft),
            new Lens("Flood_Boom1","tail",null,Refuel,true, .3008f,38.9504f,-1.2668f, .376f,.196f,-.906f, .028f,.006f,false,Soft),
            new Lens("Flood_Boom2","tail",null,Refuel,true, .6221f,40.3500f,-.5073f, .338f,0f,-.941f, .038f,.006f,false,Soft),
            new Lens("Nozzle","boom","KC46_BoomElevation",Refuel,true, .0520f,49.9522f,1.2486f, 0f,.980f,-.201f, .028f,.008f,false,White),
            new Lens("Nozzle_Marker","boom","KC46_BoomElevation",Refuel,false, 0f,49.8789f,1.2645f, 0f,.980f,-.201f, .017f,.007f,false,Red),
        };
        // Position lamp behind the clear leading edge of the tip.
        static readonly Vector3 TipLamp = new Vector3(23.4141f,30.3932f,1.2160f), TipFacing = new Vector3(.35f,-1f,0f);
        // Nose leg: x, station, h, drawn lens radius. The first two are the clear landing lamps, the others the red units.
        // The points are N_LAMPS of Source/Art/undercarriage_rig.py.
        static readonly Vector4[] LegLamps = {
            new Vector4(-.150f,4.4363f,-1.8886f,.088f), new Vector4(.150f,4.4363f,-1.8886f,.088f)};
        static readonly Vector4[] RedUnits = {
            new Vector4(-.245f,4.4230f,-2.1266f,.078f), new Vector4(.245f,4.4230f,-2.1266f,.078f),
            new Vector4(-.168f,4.4124f,-2.3166f,.078f), new Vector4(.168f,4.4124f,-2.3166f,.078f)};
        static readonly Vector3 LegFacing = new Vector3(0f,-.998f,.056f);
        // Formation strips on the wing tips and on the tips of the tail plane: one edge from front to aft, then the other.
        const float Proud = .003f;
        static readonly Vector3[] TipStrip = {
            new Vector3(23.788f,31.3945f,1.2822f), new Vector3(23.788f,31.5334f,1.2873f), new Vector3(23.788f,31.6723f,1.2911f), new Vector3(23.788f,31.8112f,1.2930f), new Vector3(23.788f,31.9501f,1.2927f),
            new Vector3(23.788f,31.3945f,1.2406f), new Vector3(23.788f,31.5334f,1.2437f), new Vector3(23.788f,31.6723f,1.2469f), new Vector3(23.788f,31.8112f,1.2499f), new Vector3(23.788f,31.9501f,1.2524f)};
        static readonly Vector3 TipStripNormal = new Vector3(1f,0f,0f);
        static readonly Vector3[] TailStripTop = {
            new Vector3(8.985f,46.088f,2.2903f), new Vector3(8.985f,46.423f,2.3080f), new Vector3(8.985f,46.757f,2.3071f), new Vector3(8.985f,47.092f,2.2862f),
            new Vector3(9.030f,46.088f,2.2900f), new Vector3(9.030f,46.423f,2.3101f), new Vector3(9.030f,46.757f,2.3100f), new Vector3(9.030f,47.092f,2.2913f)};
        static readonly Vector3 TailStripTopNormal = new Vector3(-.055f,.001f,.998f);
        static readonly Vector3[] TailStripLow = {
            new Vector3(8.985f,46.088f,2.1381f), new Vector3(8.985f,46.423f,2.1204f), new Vector3(8.985f,46.757f,2.1213f), new Vector3(8.985f,47.092f,2.1422f),
            new Vector3(9.030f,46.088f,2.1511f), new Vector3(9.030f,46.423f,2.1310f), new Vector3(9.030f,46.757f,2.1310f), new Vector3(9.030f,47.092f,2.1497f)};
        static readonly Vector3 TailStripLowNormal = new Vector3(.221f,.001f,-.975f);

        // Art point or direction to the aircraft frame.
        static Vector3 Body(Vector3 p,int side) => new Vector3(side*p.x,p.z,Rig.Datum-p.y);
        static Vector3 Way(Vector3 p,int side) => new Vector3(side*p.x,p.z,-p.y).normalized;
        static Quaternion Facing(Vector3 way) => Quaternion.LookRotation(way,Mathf.Abs(way.y)>.95f ? Vector3.forward : Vector3.up);

        // Fixed art rides the hinge of its part where the part has one (Airframe.Owner), so a lamp in it does the same: the stabiliser
        // trims by 3 degrees, .16 m at its tip. The hinge is a child of the part and leaves with it.
        static Transform Carrier(UnitPart owner){var hinge=Rigging.Find("KC46_Pivot_"+owner.name);return hinge && hinge.IsChildOf(owner.transform) ? hinge : owner.transform;}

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
            var boom=a.GetComponent<BoomVisual>();
            strobes.boom=boom;
            if(boom)
                try{ boom.director=DirectorLights.Install(a,shader,level); }
                catch(Exception e){ Rigging.Log("director lights: "+e.Message); }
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
                bool wing=name=="slimelight_FL" || name=="slimelight_FR";
                bool tail=name=="slimelight_RL" || name=="slimelight_RR";
                if(!(nose || tip || wing || tail) || !installed.Add(name)) continue;
                int d=name.EndsWith("L",StringComparison.Ordinal) ? -1 : 1;
                string side=d<0 ? "L" : "R";
                // Every lamp is a child of the part that carries its fixture, so it leaves with it.
                var owner=parts[nose ? "cockpit" : tip || wing ? "wingtip_"+side : "tail_"+side];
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
                    var edge=wing ? TipStrip : TailStripTop;
                    center=Body(edge[1],d);
                    facing=Way(wing ? TipStripNormal : TailStripTopNormal,d);
                    tint=new Color(.43f,.49f,.37f);
                }
                lamp.SetPositionAndRotation(root.TransformPoint(center),root.rotation*Facing(facing));
                Vector3 Inside(Vector3 p)=>lamp.InverseTransformPoint(root.TransformPoint(p));
                Mesh lens=nose ? Join("Landing",LegLamps.Select(p=>Glass(p.w*.91f,.012f,false,24)).ToArray(),LegLamps.Select(p=>Inside(Body(p,1))).ToArray())
                    : tip ? Join("Tip",new[]{Glass(.031f,.076f,true,24)},new[]{Vector3.back*.034f})
                    : Bands(wing ? new[]{TipStrip} : new[]{TailStripTop,TailStripLow},wing ? new[]{TipStripNormal} : new[]{TailStripTopNormal,TailStripLowNormal},d,Inside,
                        v=>lamp.InverseTransformDirection(root.TransformDirection(v)));
                lamp.gameObject.layer=owner.gameObject.layer;
                lamp.GetComponent<MeshFilter>().sharedMesh=lens;
                renderer.sharedMaterial=new Material(shader){name="KC46_Cold_"+name,color=tint};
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
                var lens=new GameObject("KC46_Lamp_"+name){layer=owner.gameObject.layer};
                lens.transform.SetParent(parent,false);
                lens.transform.SetPositionAndRotation(root.TransformPoint(at),root.rotation*Facing(way));
                lens.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=lens.AddComponent<MeshRenderer>();
                var paint=own;
                if(!paint && !paints.TryGetValue(color,out paint))paints[color]=paint=Luminous(shader,"KC46_Lamp",color,level);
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
            // Red units of the nose leg: seven small lenses each, one mesh for all four.
            var cockpit=Rigging.Part("cockpit");
            var centre=(Body(RedUnits[0],1)+Body(RedUnits[3],1))*.5f;
            var way=Way(LegFacing,1);
            var turn=Quaternion.Inverse(Facing(way));
            var dot=Glass(.0200f,.0040f,false,8);
            var shells=new List<Shell>(); var places=new List<Vector3>();
            foreach(var unit in RedUnits)
                for(int i=0;i<7;i++)
                {
                    float t=Mathf.PI*i/3f,r=i==6 ? 0f : .047f;
                    shells.Add(dot);
                    places.Add(turn*(Body(unit,1)-centre)+new Vector3(r*Mathf.Cos(t),r*Mathf.Sin(t),.0075f));
                }
            if(nodes.TryGetValue("gear_F_sprung",out var leg))
            {
                // A material of its own: the shared red one lights the beacons and the nozzle marker.
                strobes.noseRed=Luminous(shader,"KC46_NoseRed",Red,level*NoseRedShare);
                strobes.noseRedLit=Red*(level*NoseRedShare);
                Keep(Put("Nose_Red",cockpit,leg,centre,way,Join("NoseRed",shells.ToArray(),places.ToArray()),Red,strobes.noseRed),cockpit,NoseRed);
            }
            strobes.others=more.ToArray();strobes.carriers=carriers.ToArray();strobes.groups=groups.ToArray();

            // One real light for boom and receiver, a dim copy of the landing light. Only with the boom out and the position lamps on.
            var donor=LandingLight(a);
            if(!donor)return;
            var tail=Rigging.Part("tail");
            var beam=new GameObject("KC46_BoomFlood"){layer=tail.gameObject.layer}.AddComponent<Light>();
            beam.transform.SetParent(tail.transform,false);
            beam.transform.SetPositionAndRotation(root.TransformPoint(Body(new Vector3(0f,39.20f,-1.45f),1)),root.rotation*Quaternion.Euler(28f,180f,0f));
            beam.type=LightType.Spot;
            beam.spotAngle=80f;beam.innerSpotAngle=40f;
            beam.range=45f;
            beam.intensity=donor.intensity*.12f;
            beam.color=new Color(1f,.95f,.86f);
            beam.cullingMask=donor.cullingMask;
            beam.shadows=LightShadows.None;
            beam.enabled=false;
            strobes.flood=beam;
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

        // Flat bands on the skin: edge points front to aft, then the other edge. The left side is a mirror image, so the winding is set by the normal.
        static Mesh Bands(Vector3[][] edges,Vector3[] normals,int d,Func<Vector3,Vector3> inside,Func<Vector3,Vector3> turned)
        {
            var points=new List<Vector3>(); var up=new List<Vector3>(); var uv=new List<Vector2>(); var tri=new List<int>();
            for(int k=0;k<edges.Length;k++)
            {
                int first=points.Count,n=edges[k].Length/2;
                var way=Way(normals[k],d);
                foreach(var p in edges[k])points.Add(inside(Body(p,d)+way*Proud));
                for(int i=0;i<2*n;i++){up.Add(turned(way));uv.Add(new Vector2(.05f+.9f*(i%n)/(n-1),i<n ? .95f : .05f));}
                bool front=Vector3.Dot(Vector3.Cross(points[first+1]-points[first],points[first+n]-points[first]),turned(way))>0f;
                for(int i=0;i+1<n;i++)
                {
                    int a=first+i,b=a+1,c=a+n,e=b+n;
                    tri.AddRange(front ? new[]{a,b,c,b,e,c} : new[]{a,c,b,b,c,e});
                }
            }
            var mesh=new Mesh{name="KC46_FormationGlass",vertices=points.ToArray(),normals=up.ToArray(),uv=uv.ToArray(),triangles=tri.ToArray()};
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
            var mesh=new Mesh{name="KC46_"+name+"Glass",vertices=points.ToArray(),uv=uv.ToArray(),triangles=tri.ToArray()};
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
    // the landing lamps of wing root and nose leg go with the nose landing lamp, the floods with the boom. No allocation.
    public sealed class StrobeLamps : MonoBehaviour
    {
        public GameObject[] gates;                                   // native light objects of the left and right tip lamps
        public GameObject landing;                                   // the one of the nose landing lamp
        public Renderer[] flashing;                                  // tip left, tip right, beacon on the crown, beacon on the belly
        public UnitPart[] owners;
        public Renderer steady;
        public UnitPart tail;                                        // carries the steady light
        public Renderer[] others;                                    // same order as carriers and groups (Lamps: 2 steady, 3 landing, 4 refuelling, 5 red units of the nose leg)
        public UnitPart[] carriers;
        public int[] groups;
        public BoomVisual boom;
        public Light flood;
        public Material noseRed;                                     // one for every KC-46: they all have the same hour
        public Color noseRedLit;                                     // its emission at night
        float dusk;
        int state=-1;

        static bool On(UnitPart owner)=>owner && !owner.IsDetached();

        void Update()
        {
            float t=Mathf.Repeat(Time.time,1.2f);
            bool tips=t<.06f || t>.16f && t<.22f, beacon=t>.60f && t<.72f;
            bool left=gates[0] && gates[0].activeInHierarchy, right=gates[1] && gates[1].activeInHierarchy;
            bool any=left || right, down=landing && landing.activeInHierarchy, fuel=boom && boom.Refuelling;
            // The last bit turns over every two seconds, so that a lamp on a lost part goes dark even when nothing else changes.
            int now=(tips && left ? 1 : 0)|(tips && right ? 2 : 0)|(beacon && any ? 4 : 0)|(any ? 8 : 0)|(down ? 16 : 0)|(fuel ? 32 : 0)|((int)(Time.time*.5f)&1)<<6;
            if(now==state)return;
            if(down && ((now^state)&(16|64))!=0)
            {
                dusk=Weathering.DarkNow;
                if(noseRed)noseRed.SetColor("_EmissionColor",noseRedLit*dusk);
            }
            state=now;
            for(int i=0;i<flashing.Length;i++)
                if(flashing[i])flashing[i].enabled=(now&(i<2 ? 1<<i : 4))!=0 && On(owners[i]);
            if(steady)steady.enabled=any && On(tail);
            for(int i=0;others!=null && i<others.Length;i++)
                if(others[i])others[i].enabled=(groups[i]==2 ? any : groups[i]==3 ? down : groups[i]==5 ? down && dusk>0f : fuel) && On(carriers[i]);
            if(flood)flood.enabled=fuel && any && On(tail);
        }
    }

    /// <summary>
    /// Pilot director lights under the belly (L52): left strip up and down, right strip fore and aft. The art draws the unlit lens
    /// segments; here are their glow and the bright bar that slides on the rows KC46_LightUpDown and KC46_LightForeAft. The bar takes
    /// the colour of the segment it stands on: green in the middle, amber, red at the ends. The art's own bar is a palette colour
    /// that the hour dims, so it stays hidden.
    /// </summary>
    public sealed class DirectorLights : MonoBehaviour
    {
        // Lens segments of Source/Art/body_parts.py director(): middle of the first one, step, size, place of the right strip.
        internal const int Segments = 22;
        internal const float FirstStation = 9.4723f, StepStation = .26453f, SegmentLength = .236f, SegmentWidth = .100f;
        internal const float LensX = .4937f, LensH = -2.0187f, BarStation = 12.2500f, BarX = .4966f, BarH = -2.0334f;
        internal static readonly Vector3 Out = new Vector3(.1978f,0f,-.9802f);           // skin normal there: x, station, h
        // Command at which the bar stands between two colours: 3 and 8 segments from the middle over the run of the row.
        internal const float AmberFrom = .274f, RedFrom = .730f, Blend = .045f;
        const float FlashRate = 4f, StripShare = .16f;                                  // per second; glow of the segments against the bar
        static readonly Color GreenLit = new Color(.10f,1f,.32f), AmberLit = new Color(1f,.46f,.04f), RedLit = new Color(1f,.004f,.002f);

        public UnitPart belly, front;
        public Transform[] nodes;                                                       // up and down, fore and aft
        public Vector3[] slides;
        public Renderer[] bars, strips;                                                 // strips: on belly, on front
        public float level;
        float upDown, foreAft, glow, drawn = -1f;
        MaterialPropertyBlock block;
        static readonly int Emission = Shader.PropertyToID("_EmissionColor");

        internal static DirectorLights Install(Aircraft a,Shader shader,float level)
        {
            string[] rows={"KC46_LightUpDown","KC46_LightForeAft"};
            foreach(var name in rows)if(!Rigging.IsRow(name)){Rigging.Log("the rig has no "+name+", no director lights");return null;}
            var root=a.transform;
            var unit=a.gameObject.AddComponent<DirectorLights>();
            unit.level=level;
            unit.belly=Rigging.Part("fuselage_F");unit.front=Rigging.Part("cockpit");
            unit.nodes=rows.Select(Rigging.Node).ToArray();
            unit.slides=rows.Select((n,i)=>RigFrames.Slide(root,unit.nodes[i],n)).ToArray();
            unit.bars=new Renderer[2];
            Vector3 Place(int d,float x,float s,float h)=>new Vector3(d*x,h,Rig.Datum-s);
            Vector3 Normal(int d)=>new Vector3(d*Out.x,Out.z,-Out.y);
            Renderer Draw(string name,Transform parent,Mesh mesh,params Material[] paint)
            {
                var g=new GameObject("KC46_"+name){layer=parent.gameObject.layer};
                g.transform.SetParent(parent,false);
                g.transform.SetPositionAndRotation(root.position,root.rotation);
                g.AddComponent<MeshFilter>().sharedMesh=mesh;
                var r=g.AddComponent<MeshRenderer>();
                r.sharedMaterials=paint;
                r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;r.enabled=false;
                return r;
            }
            var bright=Lamps.Luminous(shader,"KC46_DirectorBar",GreenLit,level);
            for(int i=0;i<2;i++)
            {
                int d=i==0 ? -1 : 1;
                var side=Vector3.Cross(Normal(d),Vector3.forward);
                unit.bars[i]=Draw("DirectorBar"+i,unit.nodes[i],Slab(Place(d,BarX,BarStation,BarH),side*.052f,Vector3.forward*.16f,Normal(d)*.0095f),bright);
            }
            var paints=new[]{RedLit,AmberLit,GreenLit}.Select((c,i)=>Lamps.Luminous(shader,"KC46_DirectorLens"+i,c,level*StripShare)).ToArray();
            Mesh Lens(int from,int to)
            {
                var points=new List<Vector3>(); var up=new List<Vector3>(); var tri=new[]{new List<int>(),new List<int>(),new List<int>()};
                for(int d=-1;d<2;d+=2)
                    for(int i=from;i<to;i++)
                    {
                        float off=Mathf.Abs(i-.5f*(Segments-1))*StepStation/Travel;
                        var n=Normal(d);var u=Vector3.Cross(n,Vector3.forward)*(SegmentWidth*.5f);var v=Vector3.forward*(SegmentLength*.5f);
                        var c=Place(d,LensX,FirstStation+i*StepStation,LensH);
                        int k=points.Count;
                        points.AddRange(new[]{c-u-v,c+u-v,c+u+v,c-u+v});up.AddRange(new[]{n,n,n,n});
                        bool front=Vector3.Dot(Vector3.Cross(u,v),n)>0f;
                        tri[off>RedFrom ? 0 : off>AmberFrom ? 1 : 2].AddRange(front ? new[]{k,k+1,k+2,k,k+2,k+3} : new[]{k,k+2,k+1,k,k+3,k+2});
                    }
                var mesh=new Mesh{name="KC46_DirectorLens",vertices=points.ToArray(),normals=up.ToArray(),uv=new Vector2[points.Count],subMeshCount=3};
                for(int i=0;i<3;i++)mesh.SetTriangles(tri[i],i);
                mesh.RecalculateBounds();mesh.UploadMeshData(true);
                return mesh;
            }
            // The first segment lies ahead of the joint of cockpit and forward fuselage.
            unit.strips=new[]{Draw("DirectorLens",unit.belly.transform,Lens(1,Segments),paints),Draw("DirectorLensFront",unit.front.transform,Lens(0,1),paints)};
            return unit;
        }
        internal const float Travel = 2.9f;                                             // m the bar runs from the middle at command 1, as the rig rows

        static Mesh Slab(Vector3 c,Vector3 u,Vector3 v,Vector3 w)
        {
            var points=new List<Vector3>(); var tri=new List<int>();
            void Face(Vector3 o,Vector3 a,Vector3 b)
            {
                int k=points.Count;points.AddRange(new[]{c+o-a-b,c+o+a-b,c+o+a+b,c+o-a+b});
                tri.AddRange(Vector3.Dot(Vector3.Cross(a,b),o)>0f ? new[]{k,k+1,k+2,k,k+2,k+3} : new[]{k,k+2,k+1,k,k+3,k+2});
            }
            Face(w,u,v);Face(-w,u,v);Face(u,v,w);Face(-u,v,w);Face(v,u,w);Face(-v,u,w);
            var mesh=new Mesh{name="KC46_DirectorBar",vertices=points.ToArray(),uv=new Vector2[points.Count],triangles=tri.ToArray()};
            mesh.RecalculateBounds();mesh.RecalculateNormals();mesh.UploadMeshData(true);
            return mesh;
        }

        // The bar of the art hangs on the same nodes. Its renderers are bound after this component, so they are looked up on the live aircraft.
        void Start()
        {
            for(int i=0;i<nodes.Length;i++)
                if(nodes[i])foreach(var r in nodes[i].GetComponentsInChildren<Renderer>(true))if(r!=bars[i])r.forceRenderingOff=true;
        }

        /// <summary>Colour of the bar at a command of -1..1.</summary>
        internal static Color Shade(float at)
        {
            float x=Mathf.Abs(at);
            return x<.5f*(AmberFrom+RedFrom) ? Color.Lerp(GreenLit,AmberLit,Mathf.Clamp01((x-AmberFrom)/(2f*Blend)+.5f)) : Color.Lerp(AmberLit,RedLit,Mathf.Clamp01((x-RedFrom)/(2f*Blend)+.5f));
        }

        /// <summary>Once per drawn frame. +1 = go up, go forward. flash = breakaway: both bars red and blinking, at the down and aft
        /// ends when no receiver is measured any more.</summary>
        internal void Show(float up,float fore,bool lit,bool flash)
        {
            float dt=Time.deltaTime;
            if(flash && !lit){lit=true;up=fore=-1f;}
            if(lit)
            {
                float k=glow<.02f ? 1f : 1f-Mathf.Exp(-dt/.10f);
                upDown+=(Mathf.Clamp(up,-1f,1f)-upDown)*k;foreAft+=(Mathf.Clamp(fore,-1f,1f)-foreAft)*k;
            }
            glow=Mathf.MoveTowards(glow,lit ? 1f : 0f,dt*4f);
            float now=flash && Mathf.Repeat(Time.time*FlashRate,1f)>=.5f ? 0f : glow;
            if(now<=0f && drawn==0f)return;
            block??=new MaterialPropertyBlock();
            Bar(0,upDown,now,flash);Bar(1,foreAft,now,flash);
            if(now!=drawn)
            {
                Strip(strips[0],belly,now);Strip(strips[1],front,now);
                drawn=now;
            }
        }
        void Bar(int i,float at,float light,bool red)
        {
            bool on=light>0f && belly && !belly.IsDetached();
            if(bars[i].enabled!=on)bars[i].enabled=on;
            if(!on)return;
            nodes[i].localPosition=slides[i]*at;
            block.SetColor(Emission,(red ? RedLit : Shade(at))*(level*light));
            bars[i].SetPropertyBlock(block);
        }
        void Strip(Renderer r,UnitPart owner,float light)
        {
            bool on=light>0f && owner && !owner.IsDetached();
            if(r.enabled!=on)r.enabled=on;
            if(!on)return;
            for(int i=0;i<3;i++)
            {
                block.SetColor(Emission,(i==0 ? RedLit : i==1 ? AmberLit : GreenLit)*(level*StripShare*light));
                r.SetPropertyBlock(block,i);
            }
        }
    }
}
