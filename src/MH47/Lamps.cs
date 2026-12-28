using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace MH47
{
    // Outside lights. Switching, gear callbacks and lit materials stay with the native NavLights component: its table is rebuilt
    // here from two donor rows (a position light and a landing spot light), one new row for each lamp of the table below.
    // Points are art metres (x right, station, h), right side; the left side mirrors.
    internal static class Lamps
    {
        enum Kind { Red, Green, White, Beam }
        sealed class Fixture
        {
            internal string name,owner; internal int side; internal Kind kind; internal Vector3 at,facing,beam; internal float radius,depth;
        }
        // Places = LIGHTS in Source/Art/shape.py on the skin; tanks.py, kit.py and pylons.py draw the sockets.
        static readonly Fixture[] Table=
        {
            new Fixture{name="Nav_L",owner="tank_L",side=-1,kind=Kind.Red,at=new Vector3(2.3494f,5.25f,-.05f),facing=new Vector3(.921f,-.028f,.388f),radius=.027f,depth=.043f},
            new Fixture{name="Nav_R",owner="tank_R",side=1,kind=Kind.Green,at=new Vector3(2.3494f,5.25f,-.05f),facing=new Vector3(.921f,-.028f,.388f),radius=.027f,depth=.043f},
            new Fixture{name="Nav_T",owner="fin_A",side=1,kind=Kind.White,at=new Vector3(0f,15.7872f,1.72f),facing=new Vector3(0f,1f,0f),radius=.031f,depth=.043f},
            new Fixture{name="Landing",owner="pylon_F",side=1,kind=Kind.Beam,at=new Vector3(0f,1.585f,2.0f),facing=new Vector3(0f,-1f,0f),beam=new Vector3(0f,-1f,-.27f),radius=.085f,depth=.014f},
            new Fixture{name="Search",owner="cockpit",side=1,kind=Kind.Beam,at=new Vector3(.55f,2.35f,Belly),facing=new Vector3(0f,0f,-1f),beam=new Vector3(0f,-1f,-.62f),radius=.100f,depth=.016f},
        };
        const float Belly=-.985f;                                   // skin at the search light
        // Red anti-collision lights on the aft pylon and under the belly, in two beats.
        static readonly (string name,string owner,int side,int beat,float radius,float depth,Vector3 at,Vector3 facing)[] Beacons=
        {
            ("Beacon_Top","pylon_A",1,1,.050f,.068f,new Vector3(0f,13.0f,3.6531f),new Vector3(0f,0f,1f)),
            ("Beacon_Belly","floor",1,2,.050f,.068f,new Vector3(0f,6.9f,-1.0f),new Vector3(0f,0f,-1f)),
        };

        // Formation strips on both sides: green glow sheets 3 mm in front of the drawn plates (kit.py): middle on the skin, outward normal, length and height, art metres.
        // A trailing _ in the owner stands for the side.
        static readonly (string name,string owner,Vector3 at,Vector3 way,float length,float height)[] Strips=
        {
            ("Form_Aft","fin_A",new Vector3(.4786f,14.924f,2.9f),new Vector3(.999f,.0457f,0f),.30f,.04f),
            ("Form_Mid","wall_",new Vector3(1.2454f,6.4f,1.05f),new Vector3(.9605f,0f,.2782f),.40f,.05f),
            ("Form_Fwd","pylon_F",new Vector3(.2517f,3.383f,2.0f),new Vector3(.9201f,.3917f,0f),.30f,.04f),
        };
        // Middle and two half sides of the plate as the nine points of a sheet: front to aft, then low to high.
        static Vector3[] Patch(Vector3 at,Vector3 way,float length,float height)
        {
            var aft=Vector3.ProjectOnPlane(Vector3.up,way).normalized;          // y of art metres = station
            var up=Vector3.ProjectOnPlane(Vector3.forward,way);up=(up-aft*Vector3.Dot(up,aft)).normalized;
            var p=new Vector3[9];
            for(int i=0;i<9;i++)p[i]=at+way*.0085f+aft*((i%3-1)*length*.48f)+up*((i/3-1)*height*.44f);
            return p;
        }
        // Dome lamps of the hold as drawn by hold.py: pairs .215 m from the middle, the left lens white, the right one blue-green for the night.
        static readonly (string owner,float s)[] Domes={("cabin_F",4.54f),("MH47",5.903f),("MH47",7.453f),("MH47",9.003f),("fuselage_R",10.903f),("fuselage_R",12.453f)};
        const float DomeSide=.215f,DomeHeight=1.242f;
        static readonly (string owner,float s)[] DomeLights={("cabin_F",4.5f),("MH47",7.2f),("MH47",9.6f),("fuselage_R",12.0f)};

        // Dim light on the panel, the consoles and the crew's knees at night. It hangs between and behind the heads and shines down and ahead: from here the cone ends
        // under the glare shield, so nothing is lit that would mirror in the windscreen. 
        static readonly Vector3 FloodAt=new Vector3(0f,2.60f,1.08f),FloodWay=new Vector3(0f,-.62f,-.78f);
        const float FloodCone=66f,FloodRange=2.6f,FloodLevel=.42f;
        static Vector3 Body(Vector3 p,int side)=>new Vector3(side*p.x,p.z,Rig.Datum-p.y);
        /// <summary>Engines, rotors and doors belong to the systems lane too. They are set up here because Airframe calls Mount when every rig node
        /// exists and before the art is bound; nothing else may call them.</summary>
        static void Systems(Aircraft a)
        {
            var rotors=a.GetComponentInChildren<Rotors>(true);
            if(!rotors)throw new InvalidOperationException("MH-47 has no Rotors component when its systems are set up");
            EngineVisuals.Install(a);
            RotorVisuals.Install(a,rotors);
            EngineAudio.Install(a);
            Doors.Install(a);
            a.gameObject.AddComponent<Economy>();                   // works at the start of each spawned aircraft, when the model is bound
        }

        static Vector3 Way(Vector3 v,int side)=>new Vector3(side*v.x,v.z,-v.y);

        internal static void Mount(Aircraft a,Dictionary<string,UnitPart> parts)
        {
            Systems(a);
            var root=a.transform;
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if(!shader)throw new InvalidOperationException("URP Lit is not available");
            var native=a.GetComponentsInChildren<NavLights>(true).Single();
            var old=Fields.Get<Array>(native,"navLights");
            object left=null,right=null,spot=null;
            foreach(var row in old)
            {
                // The UH-90 has navlight_L, navlight_R and gearLight, all three on plain meshes. Only the effect of a row and its material are used here.
                var lit=Fields.Get<Material>(row,"litMaterial");
                if(!lit || !(Fields.Get<GameObject[]>(row,"objects")??Array.Empty<GameObject>()).Any(o=>o))continue;
                if(lit.name.StartsWith("gearLight",StringComparison.Ordinal))spot=spot??row;
                else if(lit.name.StartsWith("navlight_L",StringComparison.Ordinal))left=left??row;
                else if(lit.name.StartsWith("navlight_R",StringComparison.Ordinal))right=right??row;
            }
            if(left==null || right==null || spot==null)throw new InvalidOperationException("MH-47 donor lamps: "+(left==null?"navlight_L ":"")+(right==null?"navlight_R ":"")+(spot==null?"gearLight ":"")
                +"not found among "+string.Join(", ",old.Cast<object>().Select(o=>{var m=Fields.Get<Material>(o,"litMaterial");return m?m.name:"none";}).ToArray()));

            var rowType=old.GetType().GetElementType();
            var rows=Array.CreateInstance(rowType,Table.Length);
            var strobes=a.gameObject.AddComponent<StrobeLamps>();
            strobes.gates=new GameObject[2];strobes.aircraft=a;
            float level=Level(Fields.Get<Material>(left,"litMaterial"));
            for(int i=0;i<Table.Length;i++)
            {
                var f=Table[i];
                var pattern=f.kind==Kind.Beam?spot:f.kind==Kind.Red?left:right;
                var owner=parts[f.owner];
                var lens=Lens("MH47_"+f.name,owner,root,Body(f.at,f.side),Way(f.facing,f.side),f.radius,f.depth);
                var tint=f.kind==Kind.Red?new Color(.64f,.028f,.024f):f.kind==Kind.Green?new Color(.023f,.58f,.18f):new Color(.80f,.81f,.77f);
                lens.sharedMaterial=new Material(shader){name="MH47_Cold_"+f.name,color=tint};
                // The donor effect (glow, light) comes along as a copy. The landing light has no glow, only a beam, so the tail light takes the red glow and turns it white.
                var effects=new List<GameObject>();
                {
                    var effect=Object.Instantiate(Fields.Get<GameObject[]>(f.kind==Kind.White?left:pattern,"objects").First(o=>o),lens.transform,false);
                    effect.name="MH47_Glow_"+f.name;
                    effect.transform.localPosition=new Vector3(0f,0f,GlowOut);effect.transform.localRotation=Quaternion.identity;
                    if(f.kind==Kind.White)
                        foreach(var glare in effect.GetComponentsInChildren<ParticleSystemRenderer>(true))
                        {
                            var white=new Material(glare.sharedMaterial){name="MH47_Glare_White"};
                            white.SetColor("_EmissionColor",new Color(9f,8.8f,8.2f));glare.sharedMaterial=white;
                        }
                    if(f.kind!=Kind.Beam)
                    {
                        // The light of a donor position lamp (spot, 179 degrees, switched off in the UH-90) has to look away from the aircraft.
                        foreach(var l in effect.GetComponentsInChildren<Light>(true))
                        {
                            if(f.kind==Kind.White){l.enabled=false;continue;}
                            l.transform.SetPositionAndRotation(effect.transform.position,lens.transform.rotation);
                        }
                    }
                    // The lens lies flush in the belly, its beam points forward and 21 degrees down.
                    if(f.beam!=Vector3.zero)effect.transform.rotation=root.rotation*Quaternion.LookRotation(Way(f.beam,f.side),Vector3.up);
                    effects.Add(effect);
                }
                var made=rows.GetValue(i)??Activator.CreateInstance(rowType,true);
                Fields.Set(made,"renderer",lens);
                Fields.Set(made,"objects",effects.ToArray());
                Fields.Set(made,"litMaterial",f.kind==Kind.White || f.kind==Kind.Beam?Luminous(shader,level,"MH47_Lit_"+f.name,new Color(1f,.97f,.92f)):Fields.Get<Material>(pattern,"litMaterial"));
                Fields.Set(made,"part",owner);
                Fields.Set(made,"gear",f.kind==Kind.Beam?owner.GetComponentInChildren<LandingGear>(true):null);
                Fields.Set(made,"controlState",Fields.Get<object>(pattern,"controlState"));
                rows.SetValue(made,i);
                if(f.kind==Kind.Red)strobes.gates[0]=effects[0];
                if(f.kind==Kind.Green)strobes.gates[1]=effects[0];
            }
            // The donor lamps are out of the table now, nobody would ever switch them off.
            foreach(var row in old)
                foreach(var o in Fields.Get<GameObject[]>(row,"objects"))if(o)o.SetActive(false);
            Fields.Set(native,"navLights",rows);

            strobes.flashing=new Renderer[Beacons.Length];strobes.owners=new UnitPart[Beacons.Length];strobes.beat=new int[Beacons.Length];
            for(int i=0;i<Beacons.Length;i++)
            {
                var b=Beacons[i];
                var r=Lens("MH47_"+b.name,parts[b.owner],root,Body(b.at,b.side),Way(b.facing,b.side),b.radius,b.depth);
                r.sharedMaterial=Luminous(shader,level,"MH47_"+b.name,new Color(1f,.006f,.003f));
                r.receiveShadows=false;r.enabled=false;
                strobes.flashing[i]=r;strobes.owners[i]=parts[b.owner];strobes.beat[i]=b.beat;
            }

            var glow=Luminous(shader,level*.10f,"MH47_FormationGlow",new Color(.42f,1f,.30f));
            var strips=new List<Renderer>();var strip=new List<UnitPart>();
            foreach(var f in Strips)
                foreach(int side in new[]{-1,1})
                {
                    string k=side<0?"L":"R";
                    var owner=parts[f.owner.EndsWith("_",StringComparison.Ordinal)?f.owner+k:f.owner];
                    var r=Sheet("MH47_"+f.name+"_"+k,owner,root,Patch(f.at,f.way,f.length,f.height),Vector3.zero,side);
                    r.sharedMaterial=glow;r.receiveShadows=false;r.enabled=false;
                    strips.Add(r);strip.Add(owner);
                }
            strobes.strips=strips.ToArray();strobes.stripOwners=strip.ToArray();

            var cabin=a.gameObject.AddComponent<CabinLamps>();
            cabin.aircraft=a;cabin.gates=strobes.gates;
            cabin.white=Luminous(shader,level*.22f,"MH47_Dome_White",new Color(1f,.90f,.74f));
            cabin.green=Luminous(shader,level*.10f,"MH47_Dome_Green",new Color(.20f,1f,.62f));
            var domes=new List<Renderer>();var seat=new List<UnitPart>();
            foreach(var d in Domes)
                foreach(int side in new[]{-1,1})
                {
                    // Lit cover over the drawn lens. Even entries are the white ones on the left.
                    var r=Lens("MH47_Dome_"+domes.Count,parts[d.owner],root,Body(new Vector3(DomeSide,d.s,DomeHeight),side),Way(new Vector3(0f,0f,-1f),1),.048f,.016f);
                    r.sharedMaterial=side<0?cabin.white:cabin.green;r.receiveShadows=false;r.enabled=false;
                    domes.Add(r);seat.Add(parts[d.owner]);
                }
            cabin.lens=domes.ToArray();cabin.seats=seat.ToArray();
            cabin.lamps=new Light[DomeLights.Length+1];cabin.owners=new UnitPart[DomeLights.Length+1];
            for(int i=0;i<DomeLights.Length;i++)
            {
                var owner=parts[DomeLights[i].owner];
                var lamp=new GameObject("MH47_DomeLight_"+i){layer=owner.gameObject.layer}.AddComponent<Light>();
                lamp.transform.SetParent(owner.transform,false);
                lamp.transform.position=root.TransformPoint(Body(new Vector3(0f,DomeLights[i].s,.95f),1));
                lamp.type=LightType.Point;lamp.range=3.4f;lamp.intensity=1f;lamp.shadows=LightShadows.None;lamp.enabled=false;
                cabin.lamps[i]=lamp;cabin.owners[i]=owner;
            }
            {
                var owner=parts["cockpit"];int last=DomeLights.Length;
                var flood=new GameObject("MH47_FloodLight"){layer=owner.gameObject.layer}.AddComponent<Light>();
                flood.transform.SetParent(owner.transform,false);
                flood.transform.SetPositionAndRotation(root.TransformPoint(Body(FloodAt,1)),root.rotation*Quaternion.LookRotation(Way(FloodWay,1),Vector3.up));
                flood.type=LightType.Spot;flood.spotAngle=FloodCone;flood.innerSpotAngle=FloodCone*.6f;flood.range=FloodRange;flood.intensity=FloodLevel;
                flood.color=new Color(.62f,1f,.74f);flood.shadows=LightShadows.None;flood.enabled=false;
                cabin.lamps[last]=flood;cabin.owners[last]=owner;
            }
            var ramp=a.GetComponentInChildren<CargoRamp>(true);
            if(ramp)cabin.ramp=Fields.Get<Light[]>(ramp,"rampLights")??Array.Empty<Light>();
        }

        // The glow is a soft particle: it fades to nothing within .3 m of whatever is behind it. On the lens itself it was invisible, here it has about half its strength.
        const float GlowOut=.16f;
        static float Level(Material native)
        {
            float level=native && native.HasProperty("_EmissionColor")?native.GetColor("_EmissionColor").maxColorComponent:0f;
            return level<1f?8f:level;
        }
        // Same brightness as the native lit lens, own colour.
        static Material Luminous(Shader shader,float level,string name,Color color)
        {
            var mat=new Material(shader){name=name,color=color*.3f};
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor",color*level);
            return mat;
        }

        static MeshRenderer Lens(string name,UnitPart owner,Transform root,Vector3 at,Vector3 facing,float radius,float depth)
        {
            var go=new GameObject(name){layer=owner.gameObject.layer};
            go.transform.SetParent(owner.transform,false);
            go.transform.SetPositionAndRotation(root.TransformPoint(at),root.rotation*Quaternion.LookRotation(facing,Mathf.Abs(facing.normalized.y)>.9f?Vector3.forward:Vector3.up));
            go.AddComponent<MeshFilter>().sharedMesh=Dome(name,radius,depth);
            var r=go.AddComponent<MeshRenderer>();
            r.shadowCastingMode=ShadowCastingMode.Off;
            return r;
        }

        static MeshRenderer Sheet(string name,UnitPart owner,Transform root,Vector3[] at,Vector3 off,int side)
        {
            var go=new GameObject(name){layer=owner.gameObject.layer};
            go.transform.SetParent(owner.transform,false);go.transform.SetPositionAndRotation(root.position,root.rotation);
            var points=new Vector3[9];var uv=new Vector2[9];var tri=new List<int>(24);
            for(int k=0;k<9;k++)
            {
                points[k]=Body(at[k]+off,side);uv[k]=new Vector2(k%3*.5f,k/3*.5f);
                if(k%3==2 || k/3==2)continue;
                int a=k,b=k+1,c=k+4,d=k+3;                          // front low, aft low, aft high, front high
                if(side>0)tri.AddRange(new[]{a,b,c,a,c,d});else tri.AddRange(new[]{a,d,c,a,c,b});
            }
            var mesh=new Mesh{name=name,vertices=points,uv=uv,triangles=tri.ToArray()};
            mesh.RecalculateBounds();mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.UploadMeshData(true);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=go.AddComponent<MeshRenderer>();r.shadowCastingMode=ShadowCastingMode.Off;
            return r;
        }

        // A round lens that faces +z. Its skirt reaches back into the socket.
        static Mesh Dome(string name,float radius,float depth)
        {
            const int n=24;
            var rings=new[]{new Vector2(-.35f,.99f),new Vector2(0f,1f),new Vector2(.45f,.92f),new Vector2(.77f,.70f),new Vector2(.94f,.40f),new Vector2(1f,.11f)};
            var points=new Vector3[n*rings.Length];var uv=new Vector2[points.Length];var tri=new List<int>(n*6*rings.Length);
            for(int r=0;r<rings.Length;r++)
                for(int i=0;i<n;i++)
                {
                    float t=2*Mathf.PI*i/n,x=Mathf.Cos(t)*rings[r].y,y=Mathf.Sin(t)*rings[r].y;
                    int a=r*n+i,b=r*n+(i+1)%n;
                    points[a]=new Vector3(radius*x,radius*y,depth*rings[r].x);
                    uv[a]=new Vector2(.5f+.45f*x,.5f+.45f*y);
                    if(r+1<rings.Length)tri.AddRange(new[]{a,b,b+n,a,b+n,a+n});
                    else if(i>0 && i<n-1)tri.AddRange(new[]{r*n,a,b});
                }
            var mesh=new Mesh{name=name+"_Glass",vertices=points,uv=uv,triangles=tri.ToArray()};
            mesh.RecalculateBounds();mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.UploadMeshData(true);
            return mesh;
        }
    }

    // The red anti-collision lights flash in two beats while the native position lights are lit. No light sources, no allocation.
    // A wreck is dark, and so is whatever is torn off: the stock lamps of a lost part go out as well.
    public sealed class StrobeLamps : MonoBehaviour
    {
        public Aircraft aircraft;
        public GameObject[] gates;                                   // native light objects of the left and right position lights
        public Renderer[] flashing;                                  // aft pylon, belly
        public UnitPart[] owners;
        public int[] beat;                                           // 1 or 2
        public Renderer[] strips=Array.Empty<Renderer>();            // formation strips: steady while the position lights are lit
        public UnitPart[] stripOwners=Array.Empty<UnitPart>();
        int state=-1,burning=-1,lost;
        internal bool Burning=>burning==1;

        /// <summary>How many of these parts are gone. The lamps are set again when the number changes.</summary>
        internal static int Lost(UnitPart[] parts)
        {
            int n=0;
            for(int i=0;i<parts.Length;i++)if(!parts[i] || parts[i].IsDetached())n++;
            return n;
        }

        void Update()
        {
            float t=Mathf.Repeat(Time.time,1.2f);
            bool any=aircraft && !aircraft.disabled && (gates[0] && gates[0].activeInHierarchy || gates[1] && gates[1].activeInHierarchy);
            int gone=Lost(stripOwners)+Lost(owners);
            if((any?1:0)!=burning || gone!=lost)
            {
                burning=any?1:0;
                for(int i=0;i<strips.Length;i++)if(strips[i])strips[i].enabled=any && stripOwners[i] && !stripOwners[i].IsDetached();
            }
            int now=!any?0:t<.10f?1:t>.60f && t<.70f?2:0;
            if(now==state && gone==lost)return;
            state=now;lost=gone;
            for(int i=0;i<flashing.Length;i++)
                if(flashing[i])flashing[i].enabled=now==beat[i] && owners[i] && !owners[i].IsDetached();
        }
    }

    // Dome lamps of the hold and the flood light of the cockpit: white while a door or the ramp stands open on the ground, dim blue-green in flight. They burn at night while
    // the engines run and always with the position lights, only for a camera close enough to look inside, and go out with the wreck. The flood light burns at night only.
    // The lamps of the ramp are switched by the native ramp; at night they are blue-green too.
    public sealed class CabinLamps : MonoBehaviour
    {
        public Aircraft aircraft;
        public GameObject[] gates;
        public Renderer[] lens;
        public Light[] lamps;
        public UnitPart[] seats,owners;                              // part of each lens, part of each light
        public Material white,green;
        public Light[] ramp=Array.Empty<Light>();
        float[] rampLevel=Array.Empty<float>();Color[] rampColor=Array.Empty<Color>();
        Doors doors;
        int state,lost;
        float next;
        static readonly Color BlueGreen=new Color(.20f,1f,.62f);
        const float InFlight=.7f;                                    // level of the green domes in flight, white on the ground = 1

        void Awake()
        {
            doors=GetComponent<Doors>();
            rampLevel=new float[ramp.Length];rampColor=new Color[ramp.Length];
            for(int i=0;i<ramp.Length;i++)if(ramp[i]){rampLevel[i]=ramp[i].intensity;rampColor[i]=ramp[i].color;}
        }
        static bool Night()
        {
            var world=NetworkSceneSingleton<LevelInfo>.i;
            if(!world)return false;
            float hour=Mathf.Repeat(world.timeOfDay,24f);
            return hour<6.3f || hour>17.4f;                          // half way in Weathering.Backlight
        }
        void Update()
        {
            if(Time.time<next)return;
            next=Time.time+.2f;
            bool alive=aircraft && !aircraft.disabled && aircraft.displayDetail>12f,night=alive && Night();
            bool power=alive && (night && aircraft.Ignition || gates[0] && gates[0].activeInHierarchy || gates[1] && gates[1].activeInHierarchy);
            int now=!power?0:(aircraft.radarAlt<5f && doors && doors.Way?1:2)+(night?2:0);
            int gone=StrobeLamps.Lost(seats)+StrobeLamps.Lost(owners);
            if(now==state && gone==lost)return;
            state=now;lost=gone;
            for(int i=0;i<lens.Length;i++)
            {
                if(!lens[i])continue;
                lens[i].enabled=now!=0 && now%2==(i+1)%2 && seats[i] && !seats[i].IsDetached();       // 1 and 3 = white, even places
            }
            for(int i=0;i<lamps.Length;i++)
            {
                if(!lamps[i])continue;
                bool flood=i==lamps.Length-1;
                lamps[i].enabled=(flood?now>2:now!=0) && owners[i] && !owners[i].IsDetached();
                if(flood)continue;
                lamps[i].color=now%2==1?new Color(1f,.90f,.74f):BlueGreen;
                lamps[i].intensity=now%2==1?1f:InFlight;
            }
            for(int i=0;i<ramp.Length;i++)
                if(ramp[i]){ramp[i].color=now>2?BlueGreen:rampColor[i];ramp[i].intensity=now>2?rampLevel[i]*.5f:rampLevel[i];}
        }
    }
}
