using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace F15EX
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
        // Measured on the drawn lenses (rays on the finished meshes). radius = half width, tall = half height of an oval lens (0 = round).
        static readonly Fixture[] Table=
        {
            new Fixture{name="Nav_L",owner="wingtip_L",side=-1,kind=Kind.Red,at=new Vector3(6.519f,13.866f,.507f),facing=new Vector3(1f,0f,0f),radius=.062f,tall=.0145f,depth=.016f},
            new Fixture{name="Nav_R",owner="wingtip_R",side=1,kind=Kind.Green,at=new Vector3(6.519f,13.866f,.507f),facing=new Vector3(1f,0f,0f),radius=.062f,tall=.0145f,depth=.016f},
            // Aft end of the pod on the left fin.
            new Fixture{name="Nav_T",owner="fin_L",side=-1,kind=Kind.White,at=new Vector3(1.72f,18.224f,3.78f),facing=new Vector3(0f,1f,0f),radius=.030f,depth=.022f},
            // Both on the nose leg, square to the strut, so they fold away with it. Only the landing light is a light source.
            new Fixture{name="Landing",owner="cockpit",node="gear_F_sprung",side=1,kind=Kind.Beam,at=new Vector3(0f,6.2210f,-1.0305f),facing=new Vector3(0f,-.9993f,-.0387f),beam=new Vector3(0f,-1f,-.12f),radius=.062f,depth=.016f},
            new Fixture{name="Taxi",owner="cockpit",node="gear_F_sprung",side=1,kind=Kind.Taxi,at=new Vector3(0f,6.2141f,-.8506f),facing=new Vector3(0f,-.9993f,-.0387f),radius=.047f,depth=.014f},
        };
        // Red anti-collision lights in the leading edges at the wing roots, square to the edge, one beat each.
        static readonly (string name,string owner,int side,int beat,float radius,float tall,float depth,Vector3 at,Vector3 facing)[] Beacons=
        {
            ("F15EX_Beacon_L","wing1_L",-1,1,.070f,.016f,.014f,new Vector3(2.24f,9.418f,.595f),new Vector3(.703f,-.711f,0f)),
            ("F15EX_Beacon_R","wing1_R",1,2,.070f,.016f,.014f,new Vector3(2.24f,9.418f,.595f),new Vector3(.703f,-.711f,0f)),
        };

        // Formation strips on both sides, thin green glow sheets 3 mm in front of the drawn strips. Grid = columns, then x, station and height of each
        // point: front to aft, then from the low row to the high one, or from the outer row to the inner one on a face that looks up.
        // A trailing _ in the owner stands for the side. The drawn fins carry none.
        static readonly (string name,string owner,(int cols,Vector3[] at) grid,Vector3 way)[] Strips=
        {
            ("Form_Fwd","cockpit",Grid(5,
                .544f,3.63f,.13f, .5447f,3.8575f,.13f, .5473f,4.085f,.13f, .5512f,4.3125f,.13f, .556f,4.54f,.13f,
                .555f,3.63f,.16f, .556f,3.8575f,.16f, .5586f,4.085f,.16f, .5624f,4.3125f,.16f, .5666f,4.54f,.16f,
                .566f,3.63f,.19f, .5673f,3.8575f,.19f, .5698f,4.085f,.19f, .5735f,4.3125f,.19f, .5772f,4.54f,.19f),new Vector3(.94f,0f,-.34f)),
            ("Form_BoomA","boom_",Grid(3,
                2.0563f,15.07f,.238f, 2.0464f,15.15f,.238f, 2.0366f,15.23f,.238f,
                2.0563f,15.07f,.312f, 2.0464f,15.15f,.312f, 2.0366f,15.23f,.312f),Vector3.right),
            ("Form_BoomB","boom_",Grid(4,
                2.0235f,15.31f,.238f, 2.0076f,15.46f,.238f, 1.9916f,15.61f,.238f, 1.9757f,15.76f,.238f,
                2.0235f,15.31f,.312f, 2.0076f,15.46f,.312f, 1.9916f,15.61f,.312f, 1.9757f,15.76f,.312f),Vector3.right),
            ("Form_Tip","wingtip_",Grid(5,
                6.3262f,14.3023f,.5513f, 6.2387f,14.4598f,.5562f, 6.1512f,14.6233f,.5553f, 6.0637f,14.7939f,.5523f, 5.9762f,14.9613f,.5484f,
                6.3033f,14.2901f,.5564f, 6.2158f,14.4476f,.5588f, 6.1283f,14.6111f,.5569f, 6.0408f,14.7817f,.5531f, 5.9533f,14.9491f,.5486f),Vector3.forward),
        };
        const float StripOut=.003f;
        static (int,Vector3[]) Grid(int cols,params float[] v)
        {
            var p=new Vector3[v.Length/3];
            if(p.Length*3!=v.Length || p.Length%cols!=0 || p.Length<2*cols)throw new InvalidOperationException("A strip needs whole rows of points");
            for(int i=0;i<p.Length;i++)p[i]=new Vector3(v[3*i],v[3*i+1],v[3*i+2]);
            return (cols,p);
        }

        // Dim light on panel, consoles and knees of each seat at night. It hangs above and ahead of the brow and shines down and ahead, so the cone
        // ends under the glare shield, nothing is lit that would mirror in the glass, and helmet, hose and chest stay outside it (behind the head
        // it burnt them out: launch E3).
        static readonly Vector3 FloodAt=new Vector3(0f,-.30f,.05f),FloodWay=new Vector3(0f,-.34f,-.94f);      // from the eye: right, aft, up; way likewise
        const float FloodCone=80f,FloodRange=2.0f,FloodLevel=.30f;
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
            if(left==null || right==null || spot==null)throw new InvalidOperationException("F-15EX donor lamps: a red, a green and a spot light row are needed");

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
                var lens=Lens("F15EX_"+f.name,owner,root,Body(f.at,f.side),Way(f.facing,f.side),f.radius,f.tall,f.depth);
                if(f.node!=null)lens.transform.SetParent(Rigging.Node(f.node),true);
                var tint=f.kind==Kind.Red?new Color(.64f,.028f,.024f):f.kind==Kind.Green?new Color(.023f,.58f,.18f):new Color(.80f,.81f,.77f);
                lens.sharedMaterial=new Material(shader){name="F15EX_Cold_"+f.name,color=tint};
                // The donor effect (glow, light) comes along as a copy. Tail and taxi light take the white glow of the landing light and leave its beam out.
                var effects=new List<GameObject>();
                {
                    var effect=Object.Instantiate(Fields.Get<GameObject[]>(f.kind==Kind.White?spot:pattern,"objects").First(o=>o),lens.transform,false);
                    effect.name="F15EX_Glow_"+f.name;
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
                Fields.Set(made,"litMaterial",f.kind==Kind.White || gear?Luminous(shader,level,"F15EX_Lit_"+f.name,new Color(1f,.97f,.92f)):Fields.Get<Material>(pattern,"litMaterial"));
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

            var glow=Luminous(shader,level*.10f,"F15EX_FormationGlow",new Color(.42f,1f,.30f));
            var strips=new List<Renderer>();var strip=new List<UnitPart>();
            foreach(var f in Strips)
                foreach(int side in new[]{-1,1})
                {
                    string k=side<0?"L":"R";
                    var owner=parts[f.owner.EndsWith("_",StringComparison.Ordinal)?f.owner+k:f.owner];
                    var r=Sheet("F15EX_"+f.name+"_"+k,owner,root,f.grid.at,f.grid.cols,f.way*StripOut,side);
                    r.sharedMaterial=glow;r.receiveShadows=false;r.enabled=false;
                    strips.Add(r);strip.Add(owner);
                }
            strobes.strips=strips.ToArray();strobes.stripOwners=strip.ToArray();

            var cabin=a.gameObject.AddComponent<CabinLamps>();
            cabin.aircraft=a;cabin.owner=parts["cockpit"];
            cabin.lamps=new[]{Cockpit.PilotEye,Cockpit.RearEye}.Select((eye,i)=>
            {
                var flood=new GameObject("F15EX_FloodLight_"+i){layer=cabin.owner.gameObject.layer}.AddComponent<Light>();
                flood.transform.SetParent(cabin.owner.transform,false);
                flood.transform.SetPositionAndRotation(root.TransformPoint(eye+Way(FloodAt,1)),root.rotation*Quaternion.LookRotation(Way(FloodWay,1),Vector3.up));
                flood.type=LightType.Spot;flood.spotAngle=FloodCone;flood.innerSpotAngle=FloodCone*.6f;flood.range=FloodRange;flood.intensity=FloodLevel;
                flood.color=new Color(.62f,1f,.74f);flood.shadows=LightShadows.None;flood.enabled=false;
                return flood;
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
        public Renderer[] flashing;                                  // leading edges, left and right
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

    // Flood lights of the two seats: at night while the engines run, only for a camera close enough to look inside. They go out with the wreck.
    public sealed class CabinLamps : MonoBehaviour
    {
        public Aircraft aircraft;
        public UnitPart owner;
        public Light[] lamps;
        bool lit;
        float next;

        internal static bool Night()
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
            bool now=aircraft && !aircraft.disabled && aircraft.displayDetail>12f && owner && !owner.IsDetached() && aircraft.Ignition && Night();
            if(now==lit)return;
            lit=now;
            foreach(var lamp in lamps)if(lamp)lamp.enabled=now;
        }
    }
}
