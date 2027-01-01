using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace B58
{
    // Outside lights. Switching, gear callbacks and lit materials stay with the native NavLights component: its table is rebuilt
    // here from two donor rows (a position light and a landing spot light), one new row for each lamp of the table below.
    // Points are art metres (x right, station, h), right side; the left side mirrors.
    internal static class Lamps
    {
        enum Kind { Red, Green, White, Beam, Taxi }
        sealed class Fixture
        {
            internal string name,owner,node; internal int side; internal Kind kind; internal Vector3 at,facing,beam; internal float radius,tall,depth;
        }
        // On the drawn lenses: LAMP of wings.py, pods() of wings_fin.py, N_LAMPS of undercarriage_rig.py; checked by QA/rotors.py. radius = half width, tall = half height of an oval lens (0 = round).
        static readonly Fixture[] Table=
        {
            new Fixture{name="Nav_L",owner="wing3_L",side=-1,kind=Kind.Red,at=new Vector3(8.3565f,21.7319f,.4656f),facing=new Vector3(.866f,-.5f,0f),radius=.080f,tall=.0085f,depth=.014f},
            new Fixture{name="Nav_R",owner="wing3_R",side=1,kind=Kind.Green,at=new Vector3(8.3565f,21.7319f,.4656f),facing=new Vector3(.866f,-.5f,0f),radius=.080f,tall=.0085f,depth=.014f},
            // Rear end of the warning radar pod at the foot of the fin.
            new Fixture{name="Nav_T",owner="fin",side=1,kind=Kind.White,at=new Vector3(0f,28.411f,2.2f),facing=new Vector3(0f,1f,0f),radius=.031f,depth=.013f},
            // All three on the fixed part of the nose leg (N_LAMPS of undercarriage_rig.py), so they fold away with it. Only the right landing light is a light source.
            new Fixture{name="Landing2",owner="cockpit",node="gear_F_sprung",side=-1,kind=Kind.Taxi,at=new Vector3(.15f,3.5441f,-.9169f),facing=new Vector3(0f,-.9975f,-.0707f),radius=.068f,depth=.014f},
            new Fixture{name="Landing",owner="cockpit",node="gear_F_sprung",side=1,kind=Kind.Beam,at=new Vector3(.15f,3.5441f,-.9169f),facing=new Vector3(0f,-.9975f,-.0707f),beam=new Vector3(0f,-1f,-.16f),radius=.068f,depth=.014f},
            new Fixture{name="Taxi",owner="cockpit",node="gear_F_sprung",side=1,kind=Kind.Taxi,at=new Vector3(0f,3.5368f,-1.1681f),facing=new Vector3(0f,-.9975f,-.0707f),radius=.056f,depth=.014f},
        };
        // Red anti-collision lights: in the leading edges at the wing roots, on the spine and under the tail. Two beats.
        static readonly (string name,string owner,int side,int beat,float radius,float tall,float depth,Vector3 at,Vector3 facing)[] Beacons=
        {
            ("B58_Beacon_L","wing1_L",-1,1,.09f,.022f,.018f,new Vector3(1.1548f,9.2622f,.9285f),new Vector3(.866f,-.5f,0f)),
            ("B58_Beacon_R","wing1_R",1,2,.09f,.022f,.018f,new Vector3(1.1548f,9.2622f,.9285f),new Vector3(.866f,-.5f,0f)),
            ("B58_Beacon_T","B58",1,1,.036f,.036f,.034f,new Vector3(0f,13.45f,1.7115f),new Vector3(0f,0f,1f)),
            ("B58_Beacon_B","fuselage_R",1,2,.036f,.036f,.034f,new Vector3(0f,22.35f,-.0597f),new Vector3(0f,0f,-1f)),
        };

        // Formation strips, thin green glow sheets 3 mm in front of the drawn strips (strips() of wings.py and wings_fin.py). Grid = columns, then x, station
        // and height of each point, row after row. A trailing _ in the owner stands for the side; the one fin carries a strip on both sides.
        static readonly (string name,string owner,(int cols,Vector3[] at) grid,Vector3 way)[] Strips=
        {
            ("Form_Wing","wing3_",Grid(7,
                7.364f,21.688f,.8308f, 7.4627f,21.688f,.8289f, 7.5613f,21.688f,.827f, 7.66f,21.688f,.812f, 7.7587f,21.688f,.7769f, 7.8573f,21.688f,.7268f, 7.956f,21.688f,.6677f,
                7.364f,21.752f,.8282f, 7.4627f,21.752f,.8265f, 7.5613f,21.752f,.8247f, 7.66f,21.752f,.8173f, 7.7587f,21.752f,.789f, 7.8573f,21.752f,.7437f, 7.956f,21.752f,.6869f),Vector3.forward),
            ("Form_Fin","fin",Grid(7,
                .0657f,26.7268f,4.724f, .0638f,26.8371f,4.8393f, .062f,26.9474f,4.9547f, .0602f,27.0577f,5.07f, .0584f,27.168f,5.1853f, .0566f,27.2783f,5.3007f, .0548f,27.3885f,5.416f,
                .0655f,26.6668f,4.724f, .0637f,26.7771f,4.8393f, .0619f,26.8874f,4.9547f, .0601f,26.9977f,5.07f, .0583f,27.108f,5.1853f, .0565f,27.2183f,5.3007f, .0547f,27.3285f,5.416f),Vector3.right),
        };
        const float StripOut=.003f;
        static (int,Vector3[]) Grid(int cols,params float[] v)
        {
            var p=new Vector3[v.Length/3];
            if(p.Length*3!=v.Length || p.Length%cols!=0 || p.Length<2*cols)throw new InvalidOperationException("A strip needs whole rows of points");
            for(int i=0;i<p.Length;i++)p[i]=new Vector3(v[3*i],v[3*i+1],v[3*i+2]);
            return (cols,p);
        }

        // Flood lights of the seats. Places from the eye: right, aft, up; way likewise. The lamps have no shadows, so their cones do the work of the
        // walls: they end under the glare shield, light nothing that would mirror in the glass, and leave out helmet, hose and chest (behind the
        // head they burnt them out: launch E3). A skin seen from outside faces away from every lamp in here and stays dark.
        readonly struct Flood
        {
            internal readonly Vector3 at,way;internal readonly float cone,core,range;
            internal Flood(Vector3 at,Vector3 way,float cone,float core,float range){this.at=at;this.way=way;this.cone=cone;this.core=core;this.range=range;}
        }
        // Pilot, only at night: the main panel and the knees from above, and to each side quarter panel, console and throttles or bay glass.
        // The side cones end short of the middle: it has the strength of the first lamp alone, the sides about half of that, the throttles as much.
        static readonly Flood PilotMain=new Flood(new Vector3(0f,-.30f,.05f),new Vector3(0f,-.34f,-.94f),80f,48f,2.0f);
        static readonly Flood PilotSide=new Flood(new Vector3(.12f,-.22f,-.06f),new Vector3(.66f,-.10f,-.74f),106f,58f,1.15f);
        const float PilotMainLevel=.30f,PilotSideLevel=.18f;
        // Crew rooms, by day as well: displays and desk, and to each side rack, side console and wall. Short of the bulkhead ahead they fade out.
        static readonly Flood CrewMain=new Flood(new Vector3(0f,-.33f,.20f),new Vector3(0f,-.36f,-.93f),124f,70f,1.4f);
        static readonly Flood CrewSide=new Flood(new Vector3(.20f,-.26f,.20f),new Vector3(.45f,.05f,-.89f),130f,60f,1.5f);
        internal static readonly Color FloodGreen=new Color(.62f,1f,.74f),FloodWhite=new Color(1f,.98f,.94f);
        static Vector3 Body(Vector3 p,int side)=>new Vector3(side*p.x,p.z,Rig.Datum-p.y);
        static Vector3 Way(Vector3 v,int side)=>new Vector3(side*v.x,v.z,-v.y);

        internal static void Mount(Aircraft a,Dictionary<string,UnitPart> parts)
        {
            var root=a.transform;
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if(!shader)throw new InvalidOperationException("URP Lit is not available");
            var native=a.GetComponentsInChildren<NavLights>(true).Single();
            var old=Fields.Get<Array>(native,"navLights");
            object left=null,right=null,spot=null;
            foreach(var row in old)
            {
                var r=Fields.Get<Renderer>(row,"renderer");
                if(!r)continue;                                                     // went with a part that the donor lane removed
                // The other rows are the formation lights of the donor. The strips below replace them.
                if(r.name=="navlight_L")left=row;
                else if(r.name=="navlight_R")right=row;
                else if(r.name=="gearLight_F")spot=row;
            }
            if(left==null || right==null || spot==null)throw new InvalidOperationException("B-58 donor lamps: a red, a green and a spot light row are needed");

            var rowType=old.GetType().GetElementType();
            var rows=Array.CreateInstance(rowType,Table.Length);
            var strobes=a.gameObject.AddComponent<StrobeLamps>();
            strobes.gates=new GameObject[2];strobes.aircraft=a;
            float level=Level(Fields.Get<Material>(left,"litMaterial"));
            var haloes=new List<Transform>();var steady=new List<Transform>();
            for(int i=0;i<Table.Length;i++)
            {
                var f=Table[i];
                bool gear=f.kind==Kind.Beam || f.kind==Kind.Taxi;                       // lit with the gear down, as the donor spot
                var pattern=gear?spot:f.kind==Kind.Red?left:right;
                var owner=parts[f.owner];
                var lens=Lens("B58_"+f.name,owner,root,Body(f.at,f.side),Way(f.facing,f.side),f.radius,f.tall,f.depth);
                if(f.node!=null)lens.transform.SetParent(Rigging.Node(f.node),true);
                var tint=f.kind==Kind.Red?new Color(.64f,.028f,.024f):f.kind==Kind.Green?new Color(.023f,.58f,.18f):new Color(.80f,.81f,.77f);
                lens.sharedMaterial=new Material(shader){name="B58_Cold_"+f.name,color=tint};
                // The donor effect (glow, light) comes along as a copy. Tail and taxi light take the white glow of the landing light and leave its beam out.
                var effects=new List<GameObject>();
                {
                    var effect=Object.Instantiate(Fields.Get<GameObject[]>(f.kind==Kind.White?spot:pattern,"objects").First(o=>o),lens.transform,false);
                    effect.name="B58_Glow_"+f.name;
                    effect.transform.localPosition=new Vector3(0f,0f,GlowOut);effect.transform.localRotation=Quaternion.identity;
                    if(f.kind!=Kind.Beam)
                    {
                        // The light of a donor position lamp is a half sphere of 8 m (spot, 179 degrees) that has to look away from the aircraft. It hangs in the effect
                        // turned a quarter and, on the right, 1.5 m aside: under a lens that faces outboard it stood 1.5 m aft and lit the exhaust green.
                        foreach(var l in effect.GetComponentsInChildren<Light>(true))
                        {
                            if(f.kind==Kind.White || gear){l.enabled=false;continue;}
                            l.transform.SetPositionAndRotation(effect.transform.position,lens.transform.rotation);
                        }
                    }
                    if(f.beam!=Vector3.zero)effect.transform.rotation=root.rotation*Quaternion.LookRotation(Way(f.beam,f.side),Vector3.up);
                    effects.Add(effect);
                }
                var made=rows.GetValue(i)??Activator.CreateInstance(rowType,true);
                Fields.Set(made,"renderer",lens);
                Fields.Set(made,"objects",effects.ToArray());
                Fields.Set(made,"litMaterial",f.kind==Kind.White || gear?Luminous(shader,level,"B58_Lit_"+f.name,new Color(1f,.97f,.92f)):Fields.Get<Material>(pattern,"litMaterial"));
                Fields.Set(made,"part",owner);
                Fields.Set(made,"gear",Fields.Get<LandingGear>(pattern,"gear"));
                Fields.Set(made,"controlState",Fields.Get<object>(pattern,"controlState"));
                rows.SetValue(made,i);
                haloes.Add(effects[0].transform);
                steady.Add(f.kind==Kind.Red || f.kind==Kind.Green?effects[0].GetComponentsInChildren<Light>(true).Select(l=>l.transform).FirstOrDefault():null);
                if(f.kind==Kind.Red)strobes.gates[0]=effects[0];
                if(f.kind==Kind.Green)strobes.gates[1]=effects[0];
            }
            strobes.haloes=haloes.ToArray();strobes.steady=steady.ToArray();
            // The donor lamps are out of the table now, nobody would ever switch them off.
            foreach(var row in old)
                foreach(var o in Fields.Get<GameObject[]>(row,"objects"))if(o)o.SetActive(false);
            Fields.Set(native,"navLights",rows);

            strobes.flashing=new Renderer[Beacons.Length];strobes.owners=new UnitPart[Beacons.Length];strobes.beat=new int[Beacons.Length];
            for(int i=0;i<Beacons.Length;i++)
            {
                var b=Beacons[i];
                var r=Lens(b.name,parts[b.owner],root,Body(b.at,b.side),Way(b.facing,b.side),b.radius,b.tall,b.depth);
                r.sharedMaterial=Luminous(shader,level,b.name,new Color(1f,.006f,.003f));
                r.receiveShadows=false;r.enabled=false;
                strobes.flashing[i]=r;strobes.owners[i]=parts[b.owner];strobes.beat[i]=b.beat;
            }

            var glow=Luminous(shader,level*.10f,"B58_FormationGlow",new Color(.42f,1f,.30f));
            var strips=new List<Renderer>();var strip=new List<UnitPart>();
            foreach(var f in Strips)
                foreach(int side in new[]{-1,1})
                {
                    string k=side<0?"L":"R";
                    var owner=parts[f.owner.EndsWith("_",StringComparison.Ordinal)?f.owner+k:f.owner];
                    var r=Sheet("B58_"+f.name+"_"+k,owner,root,f.grid.at,f.grid.cols,f.way*StripOut,side);
                    r.sharedMaterial=glow;r.receiveShadows=false;r.enabled=false;
                    strips.Add(r);strip.Add(owner);
                }
            strobes.strips=strips.ToArray();strobes.stripOwners=strip.ToArray();

            var cabin=a.gameObject.AddComponent<CabinLamps>();
            cabin.aircraft=a;cabin.owners=new[]{parts["cockpit"],parts["fuselage_F"]};
            Light Lamp(string name,int owner,Vector3 eye,Flood f,int side,float level)
            {
                var on=cabin.owners[owner];
                var lamp=new GameObject(name){layer=on.gameObject.layer}.AddComponent<Light>();
                lamp.transform.SetParent(on.transform,false);
                lamp.transform.SetPositionAndRotation(root.TransformPoint(eye+Way(f.at,side)),root.rotation*Quaternion.LookRotation(Way(f.way,side),Vector3.up));
                lamp.type=LightType.Spot;lamp.spotAngle=f.cone;lamp.innerSpotAngle=f.core;lamp.range=f.range;lamp.intensity=level;
                lamp.color=FloodGreen;lamp.shadows=LightShadows.None;lamp.renderMode=LightRenderMode.ForcePixel;lamp.enabled=false;
                return lamp;
            }
            cabin.lamps=new[]
            {
                Lamp("B58_FloodLight_0",0,Cockpit.PilotEye,PilotMain,1,PilotMainLevel),
                Lamp("B58_FloodLight_0L",0,Cockpit.PilotEye,PilotSide,-1,PilotSideLevel),
                Lamp("B58_FloodLight_0R",0,Cockpit.PilotEye,PilotSide,1,PilotSideLevel),
            };
            cabin.rooms=new[]{Cockpit.RearEye,Cockpit.ThirdEye}.SelectMany((eye,i)=>new[]
            {
                Lamp("B58_FloodLight_"+(i+1),1,eye,CrewMain,1,CabinLamps.NightMain),
                Lamp("B58_FloodLight_"+(i+1)+"L",1,eye,CrewSide,-1,CabinLamps.NightSide),
                Lamp("B58_FloodLight_"+(i+1)+"R",1,eye,CrewSide,1,CabinLamps.NightSide),
            }).ToArray();
        }

        // The glow is a soft particle: it fades to nothing within .3 m of whatever is behind it. On the lens itself it was invisible, here it has about half its strength.
        // StrobeLamps moves it to the side of the lens that faces the camera, or it hangs beside the lamp in the air.
        internal const float GlowOut=.16f;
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

        static MeshRenderer Lens(string name,UnitPart owner,Transform root,Vector3 at,Vector3 facing,float radius,float tall,float depth)
        {
            var go=new GameObject(name){layer=owner.gameObject.layer};
            go.transform.SetParent(owner.transform,false);
            go.transform.SetPositionAndRotation(root.TransformPoint(at),root.rotation*Quaternion.LookRotation(facing,Mathf.Abs(facing.normalized.y)>.9f?Vector3.forward:Vector3.up));
            go.AddComponent<MeshFilter>().sharedMesh=Dome(name,radius,tall>0f?tall:radius,depth);
            var r=go.AddComponent<MeshRenderer>();
            r.shadowCastingMode=ShadowCastingMode.Off;
            return r;
        }

        static MeshRenderer Sheet(string name,UnitPart owner,Transform root,Vector3[] at,int cols,Vector3 off,int side)
        {
            var go=new GameObject(name){layer=owner.gameObject.layer};
            go.transform.SetParent(owner.transform,false);go.transform.SetPositionAndRotation(root.position,root.rotation);
            int rows=at.Length/cols;
            var points=new Vector3[at.Length];var uv=new Vector2[at.Length];var tri=new List<int>(6*(cols-1)*(rows-1));
            for(int k=0;k<at.Length;k++)
            {
                int i=k%cols,j=k/cols;
                points[k]=Body(at[k]+off,side);uv[k]=new Vector2((float)i/(cols-1),(float)j/(rows-1));
                if(i==cols-1 || j==rows-1)continue;
                int a=k,b=k+1,c=k+cols+1,d=k+cols;                  // front low, aft low, aft high, front high
                if(side>0)tri.AddRange(new[]{a,b,c,a,c,d});else tri.AddRange(new[]{a,d,c,a,c,b});
            }
            var mesh=new Mesh{name=name,vertices=points,uv=uv,triangles=tri.ToArray()};
            mesh.RecalculateBounds();mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.UploadMeshData(true);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=go.AddComponent<MeshRenderer>();r.shadowCastingMode=ShadowCastingMode.Off;
            return r;
        }

        // A round or oval lens that faces +z. Its skirt reaches back into the socket.
        static Mesh Dome(string name,float wide,float tall,float depth)
        {
            const int n=24;
            var rings=new[]{new Vector2(-.35f,.99f),new Vector2(0f,1f),new Vector2(.45f,.92f),new Vector2(.77f,.70f),new Vector2(.94f,.40f),new Vector2(1f,.11f)};
            var points=new Vector3[n*rings.Length];var uv=new Vector2[points.Length];var tri=new List<int>(n*6*rings.Length);
            for(int r=0;r<rings.Length;r++)
                for(int i=0;i<n;i++)
                {
                    float t=2*Mathf.PI*i/n,x=Mathf.Cos(t)*rings[r].y,y=Mathf.Sin(t)*rings[r].y;
                    int a=r*n+i,b=r*n+(i+1)%n;
                    points[a]=new Vector3(wide*x,tall*y,depth*rings[r].x);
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
        public Renderer[] flashing;                                  // wing roots, spine and belly
        public UnitPart[] owners;
        public int[] beat;                                           // 1 or 2
        public Renderer[] strips=Array.Empty<Renderer>();            // formation strips: steady at night while the position lights are lit
        public UnitPart[] stripOwners=Array.Empty<UnitPart>();
        public Transform[] haloes=Array.Empty<Transform>();          // glow of each lamp, a child of its lens
        public Transform[] steady=Array.Empty<Transform>();          // light source inside that glow, stays where it was built (on the same object it goes along)
        int state=-1,burning=-1,lost;
        internal bool Burning=>burning>0;

        /// <summary>How many of these parts are gone. The lamps are set again when the number changes.</summary>
        internal static int Lost(UnitPart[] parts)
        {
            int n=0;
            for(int i=0;i<parts.Length;i++)if(!parts[i] || parts[i].IsDetached())n++;
            return n;
        }

        void LateUpdate()
        {
            var eye=Camera.main;
            if(eye)Face(eye.transform.position);
        }
        /// <summary>Puts each lit glow between its lens and the eye. From behind the lens it sinks into the housing and fades out.</summary>
        internal void Face(Vector3 eye)
        {
            for(int i=0;i<haloes.Length;i++)
            {
                var halo=haloes[i];
                if(!halo || !halo.gameObject.activeInHierarchy)continue;
                var lens=halo.parent;var way=(eye-lens.position).normalized;
                halo.position=lens.position+way*(Lamps.GlowOut*Mathf.Clamp01(1f+4f*Vector3.Dot(way,lens.forward)));
                if(steady[i] && steady[i]!=halo)steady[i].position=lens.position+lens.forward*Lamps.GlowOut;
            }
        }

        void Update()
        {
            float t=Mathf.Repeat(Time.time,1.2f);
            bool any=aircraft && !aircraft.disabled && (gates[0] && gates[0].activeInHierarchy || gates[1] && gates[1].activeInHierarchy);
            int gone=Lost(stripOwners)+Lost(owners);
            int glows=!any?0:CabinLamps.Night()?2:1;                      // by day the formation strips are pale matt paint
            if(glows!=burning || gone!=lost)
            {
                burning=glows;
                for(int i=0;i<strips.Length;i++)if(strips[i])strips[i].enabled=glows==2 && stripOwners[i] && !stripOwners[i].IsDetached();
            }
            int now=!any?0:t<.10f?1:t>.60f && t<.70f?2:0;
            if(now==state && gone==lost)return;
            state=now;lost=gone;
            for(int i=0;i<flashing.Length;i++)
                if(flashing[i])flashing[i].enabled=now==beat[i] && owners[i] && !owners[i].IsDetached();
        }
    }

    /// <summary>
    /// Flood lights of the seats. The pilot's burn at night while the engines run, for a camera close enough to look inside.
    /// The crew rooms have two small windows each and are nearly black even by day: their lights burn as long as the screens have power, by
    /// day in white as a share of the sun of the moment, at night in green. Only while somebody can look in (Interior.Peeking): never for the
    /// pilot, who has a wall behind him. All of them go out with the wreck.
    /// The game lights one mesh with few lamps, by all signs four, and both crew rooms share their meshes. With all six on, the second room lost
    /// two of its three by day and all of them at night (launch E2 of 14:49). So only the room the camera is in has its three; from outside,
    /// through the small windows, each room has its middle one.
    /// </summary>
    public sealed class CabinLamps : MonoBehaviour
    {
        // Measured in the rooms (launch of 15:53): .13 and .12 gave .034 on the desk (linear green, QA wants .04). The picture of the game presses dim
        // light down: it follows the lamps with a power of about two, so a quarter more light gives about .055.
        internal const float NightMain=.15f,NightSide=.17f;          // the pair more than the middle lamp, which stands close above the displays
        const float DayMain=.065f,DaySide=.11f;                      // of the sun at 1 m: a tenth to a fifth of it on displays, desk and racks
        const float DuskMain=.065f,DuskSide=.06f;                    // the least by day: at dusk the share of the sun is next to nothing
        const int Main=3;                                            // every third lamp of a room is the middle one
        public Aircraft aircraft;
        public UnitPart[] owners;                                    // cockpit with the pilot, section with both crew rooms
        public Light[] lamps,rooms;                                  // pilot; per crew room middle, left, right
        Interior inside;
        bool lit,green;
        int shown=Dark,looked=Dark;                                  // room of the camera, -1 from outside, Dark = nobody looks in
        const int Dark=-2;
        float sun=-1f,next;

        internal static bool Night()
        {
            var world=NetworkSceneSingleton<LevelInfo>.i;
            if(!world)return false;
            float hour=Mathf.Repeat(world.timeOfDay,24f);
            return hour<6.3f || hour>17.4f;                          // half way in Weathering.Backlight
        }
        static float Sun()
        {
            var world=NetworkSceneSingleton<LevelInfo>.i;
            return world && world.sun && world.sun.isActiveAndEnabled?world.sun.intensity:0f;
        }
        void Start(){if(!TryGetComponent(out inside))throw new InvalidOperationException("B-58 cabin lights without Interior");}
        void Update()
        {
            int look=inside && inside.Peeking?inside.Room:Dark;
            if(Time.time<next && look==looked)return;                // light and room come in the same moment
            next=Time.time+.2f;looked=look;
            bool whole=aircraft && !aircraft.disabled && Whole(owners[0]),night=Night();
            bool now=whole && aircraft.displayDetail>12f && aircraft.Ignition && night;
            if(now!=lit){lit=now;foreach(var l in lamps)if(l)l.enabled=now;}
            if(!whole || !Whole(owners[1]) || !(owners[0].hitPoints>0f))look=Dark;
            if(look!=Dark)Tune(night);
            if(look==shown)return;
            shown=look;
            for(int i=0;i<rooms.Length;i++)if(rooms[i])rooms[i].enabled=look!=Dark && (look<0?i%Main==0:i/Main==look);
        }
        static bool Whole(UnitPart part)=>part && !part.IsDetached();
        void Tune(bool night)
        {
            float light=night?0f:Sun();
            if(sun>=0f && night==green && Mathf.Abs(light-sun)<.02f)return;
            sun=light;green=night;
            for(int i=0;i<rooms.Length;i++)
            {
                if(!rooms[i])continue;
                rooms[i].color=night?Lamps.FloodGreen:Lamps.FloodWhite;
                rooms[i].intensity=i%Main==0?(night?NightMain:Mathf.Max(DuskMain,DayMain*light)):night?NightSide:Mathf.Max(DuskSide,DaySide*light);
            }
        }
    }
}
