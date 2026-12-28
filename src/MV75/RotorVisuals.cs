using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace MV75
{
    /// <summary>
    /// The visible mechanics of the two rotors and pylons. Every rig row (Source/Art/rig.py) with one of these controls moves, whatever its name:
    ///   bladeL bladeR  pitch case and horn, by the native blade angle        collL collR  swashplate along the mast, blade angle / 62 degrees
    ///   leanL leanR    swashplate lean, disc lean / 11 degrees               spin         turns with the rotor (MV75_Spin_* itself is native)
    ///   cover          lid behind the pylon, law COVER of shape.py           aim          rows X0 and X1 that always look at each other's pivot
    /// The hub, the blades and all below MV75_Spin_* lean with the gimbal (Rotors.cs). Blades also droop at rest, cone with thrust and lag with
    /// torque; that only turns the drawn blade, never the native one, which carries the air loads and the strike line.
    /// Pictures only, from the state of this aircraft, so remote aircraft look the same. What is torn off keeps its last pose.
    /// </summary>
    public sealed class RotorVisuals : MonoBehaviour
    {
        const float PitchUnit=60f,CollectiveUnit=62f,LeanUnit=11f,HoverRpm=430f;
        // Drawn blade: where it bends, degrees at rest under its weight, degrees for the thrust and the torque of a hover.
        const float RootAt=.46f,Droop=1.4f,Cone=2.1f,ConeThrust=75000f,Lag=1.1f,LagTorque=120000f;
        const float Near=2.5f;                                      // displayDetail (1000 m / distance) from which the small parts move: 400 m
        // Cover control over pylon tilt from cruise (0) to 95 degrees: COVER in shape.py. The lid is clear before the pylon passes.
        static readonly Vector2[] CoverLaw={new Vector2(0f,0f),new Vector2(5f,.10f),new Vector2(45f,1f),new Vector2(95f,1f)};
        // Blur disc. The picture (Source/Art/blur.py) holds the true opacity of the smear. The donor's material cuts it to .298, which is enough for the 28 blades
        // of the VL-49 but left three blades with .06 at three quarters of the radius: nothing to see by day. Gloss: a blade blur is dull, .5 mirrors the sky.
        internal const float DiscStrength=1f,DiscGloss=.2f;
        // Tip lights on the disc against the VL-49 (light x opacity). They burn with the gear down, as on the donor, and here also with the position lights.
        const float TipLight=.5f;
        static readonly AccessTools.FieldRef<ConstantSpeedProp,Material> DarkBlur=AccessTools.FieldRefAccess<ConstantSpeedProp,Material>("propBlurBaseMaterial"),
            LitBlur=AccessTools.FieldRefAccess<ConstantSpeedProp,Material>("propBlurLightsMaterial");
        enum Move{Pitch,Collective,Lean,Turn,Cover}

        public Aircraft aircraft;
        public Rotors rotors;
        public Transform[] nodes=Array.Empty<Transform>();
        public Vector3[] slides=Array.Empty<Vector3>();
        public int[] move=Array.Empty<int>(),side=Array.Empty<int>();
        public UnitPart[] owners=Array.Empty<UnitPart>();
        public float[] sense=Array.Empty<float>();                  // Pitch: native sense of the blade angle about the row axis. Turn: row axis along or against the shaft
        public Transform[] aimA=Array.Empty<Transform>(),aimB=Array.Empty<Transform>();
        public Vector3[] wayA=Array.Empty<Vector3>(),wayB=Array.Empty<Vector3>();
        public float[] aimLength=Array.Empty<float>();
        public Transform[] blades=Array.Empty<Transform>(),skins=Array.Empty<Transform>();          // native blade, drawn blade: left 0-2, right 3-5
        public Renderer[] skinRenderers=Array.Empty<Renderer>();
        public Transform[] spins=Array.Empty<Transform>();
        public Vector3[] spinRest=Array.Empty<Vector3>();
        public float[] turning={1f,1f};                             // native turn direction

        RigRow[] rows;
        readonly float[] thrust=new float[2],torque=new float[2];
        float[] shown,turned;
        readonly Material[] dark=new Material[2];
        StrobeLamps lamps;
        bool tips;

        internal static float Law(float artTilt)
        {
            for(int i=1;i<CoverLaw.Length;i++)
                if(artTilt<=CoverLaw[i].x)return Mathf.Lerp(CoverLaw[i-1].y,CoverLaw[i].y,Mathf.InverseLerp(CoverLaw[i-1].x,CoverLaw[i].x,artTilt));
            return CoverLaw[CoverLaw.Length-1].y;
        }
        // L or R that ends the name (digits left out), else that of the owner.
        static int SideOf(RigRow r)
        {
            foreach(string s in new[]{r.name.TrimEnd('0','1','2','3','4','5','6','7','8','9'),r.owner})
            {
                if(s.EndsWith("_L",StringComparison.Ordinal))return 0;
                if(s.EndsWith("_R",StringComparison.Ordinal))return 1;
            }
            return -1;
        }

        internal static void Install(Aircraft a,Rotors rotors)
        {
            var c=a.gameObject.AddComponent<RotorVisuals>();
            c.aircraft=a;c.rotors=rotors;
            var root=a.transform;
            c.spins=new[]{Rigging.Node("MV75_Spin_L"),Rigging.Node("MV75_Spin_R")};
            c.spinRest=c.spins.Select(s=>s.parent.InverseTransformDirection(s.right)).ToArray();

            var nodes=new List<Transform>();var slides=new List<Vector3>();var move=new List<int>();var side=new List<int>();var owners=new List<UnitPart>();var sense=new List<float>();
            var aim=new Dictionary<string,RigRow>();
            foreach(var r in Rig.Rows)
            {
                Move m;
                switch(r.control)
                {
                    case "bladeL":case "bladeR":m=Move.Pitch;break;
                    case "collL":case "collR":m=Move.Collective;break;
                    case "leanL":case "leanR":m=Move.Lean;break;
                    case "cover":m=Move.Cover;break;
                    case "spin":if(r.name.StartsWith(RotorModel.Spin,StringComparison.Ordinal))continue;m=Move.Turn;break;
                    case "aim":aim[r.name]=r;continue;
                    default:continue;
                }
                int k=r.control.EndsWith("L",StringComparison.Ordinal)?0:r.control.EndsWith("R",StringComparison.Ordinal)?1:SideOf(r);
                if(k<0){Log.Error($"rig row {r.name} ({r.control}) has no side: it stays still");continue;}
                var node=Rigging.Node(r.name);var axis=root.TransformDirection(r.axis);
                float s=1f;
                if(m==Move.Pitch)
                {
                    // Native: the blade turns about its own span by the pitch change x this product (ConstantSpeedProp.FixedUpdate).
                    s=Convert.ToInt32(Fields.Get<object>(rotors.props[k],"turnDirection"))*Convert.ToInt32(Fields.Get<object>(rotors.props[k],"pitchDirection"));
                    var up=axis-Vector3.Project(axis,rotors.props[k].transform.forward);
                    if(up.magnitude<.9f)Log.Error($"rig row {r.name}: a blade axis has to stand square to the mast");
                }
                else if(m==Move.Turn)s=Mathf.Sign(Vector3.Dot(axis,c.spins[k].forward));
                nodes.Add(node);slides.Add(RigFrames.Slide(root,node,r.name));move.Add((int)m);side.Add(k);owners.Add(Rigging.Part(r.owner));sense.Add(s);
            }
            c.nodes=nodes.ToArray();c.slides=slides.ToArray();c.move=move.ToArray();c.side=side.ToArray();c.owners=owners.ToArray();c.sense=sense.ToArray();

            var heads=aim.Keys.Where(n=>n.EndsWith("0",StringComparison.Ordinal)).OrderBy(n=>n,StringComparer.Ordinal).ToArray();
            var ta=new List<Transform>();var tb=new List<Transform>();var wa=new List<Vector3>();var wb=new List<Vector3>();var len=new List<float>();
            foreach(string n in heads)
            {
                string other=n.Substring(0,n.Length-1)+"1";
                if(!aim.ContainsKey(other)){Log.Error($"rig row {n} (aim) has no partner {other}");continue;}
                Transform x=Rigging.Node(n),y=Rigging.Node(other);
                var way=y.parent.position-x.parent.position;
                if(way.magnitude<.02f){Log.Error($"rig rows {n} and {other} (aim) have the same pivot");continue;}
                ta.Add(x);tb.Add(y);wa.Add(x.parent.InverseTransformDirection(way.normalized));wb.Add(y.parent.InverseTransformDirection(-way.normalized));len.Add(way.magnitude);
            }
            foreach(string n in aim.Keys)
                if(!heads.Contains(n) && !heads.Contains(n.Substring(0,n.Length-1)+"0"))Log.Error($"rig row {n} (aim): the names of a pair end with 0 and 1");
            c.aimA=ta.ToArray();c.aimB=tb.ToArray();c.wayA=wa.ToArray();c.wayB=wb.ToArray();c.aimLength=len.ToArray();

            c.Skins();
            SplitDownwash(a,rotors);
            Log.Info($"rotor mechanics: {c.nodes.Length} moving rows, {c.aimA.Length} links, {c.skins.Length} blades");
        }

        // The native blade transform carries the lift line, so the drawn blade gets a transform of its own below it. RotorModel fills it afterwards.
        void Skins()
        {
            var b=new List<Transform>();var s=new List<Transform>();var r=new List<Renderer>();
            for(int i=0;i<2;i++)
            {
                turning[i]=Convert.ToInt32(Fields.Get<object>(rotors.props[i],"turnDirection"));
                int n=0;
                foreach(var blade in Fields.Get<List<ConstantSpeedProp.PropBlade>>(rotors.props[i],"blades"))
                {
                    var native=Fields.Get<Transform>(blade,"transform");
                    var go=new GameObject("MV75_Skin_"+(i==0?"L":"R")+n++){layer=native.gameObject.layer};
                    go.transform.SetParent(native,false);
                    var mesh=go.AddComponent<MeshFilter>();var shown=go.AddComponent<MeshRenderer>();
                    if(blade.renderer)
                    {
                        shown.sharedMaterials=blade.renderer.sharedMaterials;shown.shadowCastingMode=blade.renderer.shadowCastingMode;
                        blade.renderer.enabled=false;blade.renderer.forceRenderingOff=true;
                    }
                    blade.bladeMeshFilter=mesh;blade.renderer=shown;
                    b.Add(native);s.Add(go.transform);r.Add(shown);
                }
            }
            blades=b.ToArray();skins=s.ToArray();skinRenderers=r.ToArray();
        }

        // The native component puts ONE dust cloud at the mean of all its rotors: under the cabin here, between two rotors 14 m apart.
        // Two of them with one source each raise dust and spray under each rotor.
        static void SplitDownwash(Aircraft a,Rotors rotors)
        {
            var first=a.GetComponentInChildren<Downwash>(true);
            var both=Fields.Get<Array>(first,"downwashSources");
            if(both.Length!=2){Log.Error($"{both.Length} downwash sources, 2 expected: one dust cloud for both rotors");return;}
            // The component sits on the dust object itself, with the spray below it. So a copy of that object brings its own component,
            // which already points at the copied dust and spray. Never add a component here: every one of them would steer the cloud.
            var dust=Fields.Get<Transform>(first,"dustTransform");var spray=Fields.Get<Transform>(first,"waterSprayTransform");
            if(first.transform!=dust || !spray.IsChildOf(dust)){Log.Error("the dust cloud of the donor is built in another way: one dust cloud for both rotors");return;}
            var copy=Object.Instantiate(dust.gameObject,dust.parent,false).transform;copy.name=dust.name+"_R";
            var second=copy.GetComponents<Downwash>().Single();
            if(Fields.Get<Transform>(second,"dustTransform")!=copy || !Fields.Get<Transform>(second,"waterSprayTransform").IsChildOf(copy))
            {
                Log.Error("the second dust cloud points at the first: one dust cloud for both rotors");
                Object.DestroyImmediate(copy.gameObject);return;
            }
            // The wind field of the donor has strength 0 in the game (integer division by its number of rotors); with one source each it would wake up.
            var field=Fields.Get<ParticleSystemForceField>(first,"forceField");
            if(field)field.enabled=false;
            int k=0;
            foreach(var d in new[]{first,second})
            {
                var own=Array.CreateInstance(both.GetType().GetElementType(),1);
                var source=both.GetValue(k++);
                Fields.Set(source,"maxThrust",100000f);             // hover then blows about 60 m down, as the donor does
                own.SetValue(source,0);
                Fields.Set(d,"downwashSources",own);Fields.Set(d,"forceField",null);
            }
            foreach(var p in dust.GetComponentsInChildren<ParticleSystem>(true).Concat(copy.GetComponentsInChildren<ParticleSystem>(true)))
            {
                var e=p.emission;e.rateOverTimeMultiplier*=.65f;    // two clouds
            }
        }

        void Awake()
        {
            rows=nodes.Select(n=>RigFrames.Row(n.name)).ToArray();
            shown=Enumerable.Repeat(float.NaN,nodes.Length).ToArray();turned=new float[nodes.Length];
        }

        // After the Awake of the rotors, which makes the dark disc material a private copy. The lit one is shared by all: the alpha read back keeps this from adding up.
        void Start()
        {
            lamps=GetComponent<StrobeLamps>();
            for(int k=0;k<2;k++)
            {
                var p=rotors?rotors.props[k]:null;
                if(!p)continue;
                dark[k]=DarkBlur(p);
                Strengthen(dark[k]);Strengthen(LitBlur(p));
            }
        }
        static void Strengthen(Material m)
        {
            if(!m || !m.HasProperty("_BaseColor"))return;
            var c=m.GetColor("_BaseColor");
            if(Mathf.Abs(c.a-DiscStrength)<.001f)return;
            m.SetColor("_EmissionColor",m.GetColor("_EmissionColor")*(TipLight*c.a/DiscStrength));
            c.a=DiscStrength;m.SetColor("_BaseColor",c);m.SetFloat("_Smoothness",DiscGloss);
        }
        // The game puts one of two materials on the disc in every frame: lit with the gear down, else the dark one. So the dark place holds the lit one at night.
        void TipLights()
        {
            bool on=lamps && lamps.Burning;
            if(on==tips || !rotors)return;
            tips=on;
            for(int k=0;k<2;k++)
            {
                var p=rotors.props[k];
                if(p && dark[k])DarkBlur(p)=on && LitBlur(p)?LitBlur(p):dark[k];
            }
        }

        // Rotor turn since the build pose in degrees about the shaft, read from the native spinning node, so nothing can drift out of step.
        float Phase(int i)
        {
            var s=spins[i];
            var was=s.parent.TransformDirection(spinRest[i]);
            return Vector3.SignedAngle(was,s.right,s.forward);
        }

        void LateUpdate()
        {
            if(!aircraft)return;
            TipLights();
            if(aircraft.displayDetail<1f)return;
            bool near=aircraft.displayDetail>Near;float dt=Time.deltaTime;
            float cover=Law(90f-rotors.Angle),left=near?Phase(0):0f,right=near?Phase(1):0f;
            for(int i=0;i<nodes.Length;i++)
            {
                var m=(Move)move[i];
                if(!near && m!=Move.Cover)continue;
                int k=side[i];var node=nodes[i];var p=rotors.props[k];
                if(!node || !p)continue;
                float want;
                switch(m)
                {
                    case Move.Cover:
                        if(owners[i].IsDetached() || rotors.pylons[k].IsDetached())continue;
                        want=cover;break;
                    case Move.Pitch:want=p.PropPitch/PitchUnit;break;
                    case Move.Collective:want=p.PropPitch/CollectiveUnit;break;
                    case Move.Lean:want=rotors.Cyclic(k)/LeanUnit;break;
                    default:
                        // Turning part of a swashplate: locked to the hub. Any other ratio (drive shaft, gear) counts its own turns.
                        float full=Mathf.Abs(rows[i].full);
                        if(Mathf.Abs(full-360f)<.5f)turned[i]=(k==0?left:right)*sense[i];
                        else turned[i]=Mathf.Repeat(turned[i]+rows[i].full*p.RPM*(1f/60f)*dt,360f);
                        node.localRotation=Quaternion.Euler(rows[i].rest+turned[i],0f,0f);
                        continue;
                }
                if(Mathf.Abs(want-shown[i])<.0015f)continue;
                shown[i]=want;
                if(m==Move.Pitch)node.localRotation=Quaternion.Euler(rows[i].rest+sense[i]*p.PropPitch,0f,0f);
                else RigFrames.Set(node,rows[i],slides[i],want);
            }
            if(!near)return;
            for(int i=0;i<aimA.Length;i++)
            {
                Transform x=aimA[i],y=aimB[i];
                if(!x || !y)continue;
                Transform fx=x.parent,fy=y.parent;
                var way=fy.position-fx.position;float d=way.magnitude;
                if(d<.01f || d>aimLength[i]*1.7f+.3f)continue;      // one end is gone
                x.localRotation=Quaternion.FromToRotation(wayA[i],fx.InverseTransformDirection(way));
                y.localRotation=Quaternion.FromToRotation(wayB[i],fy.InverseTransformDirection(-way));
            }
            for(int k=0;k<2;k++)Bend(k,dt);
        }

        void Bend(int k,float dt)
        {
            var p=rotors.props[k];
            if(!p)return;
            float ease=Mathf.Min(1f,5f*dt),turn=p.RPM/HoverRpm;
            thrust[k]=Mathf.Lerp(thrust[k],p.GetThrust(),ease);
            torque[k]=Mathf.Lerp(torque[k],p.GetPowerAvailable()/Mathf.Max(p.RPM*.1047f,4f),ease);
            // The blur disc has replaced the blades: nothing to see. A struck rotor shows them at any speed.
            int first=k*3;
            if(!skinRenderers[first] || !skinRenderers[first].enabled)return;
            var shaft=p.transform.forward;
            float limp=1f-Mathf.Clamp01(turn*turn*5f);               // centrifugal force takes the droop out at about half speed
            float flap=-Droop*limp*Vector3.Dot(shaft,Vector3.up)+Mathf.Clamp(Cone*thrust[k]/ConeThrust,-1.2f,4f);
            float lag=Mathf.Clamp(Lag*torque[k]/LagTorque/Mathf.Max(turn*turn,.3f),0f,3f)*turning[k];
            for(int i=first;i<first+3;i++)
            {
                var b=blades[i];var s=skins[i];
                if(!b || !s)continue;
                var mast=b.InverseTransformDirection(shaft);
                // About the chord line to lift the tip along the mast, about the mast to let it trail (the native blade moves along -mast x span x turn).
                var q=Quaternion.AngleAxis(lag,mast)*Quaternion.AngleAxis(flap,Vector3.Cross(Vector3.forward,mast));
                s.localRotation=q;
                var hinge=new Vector3(0f,0f,RootAt);
                s.localPosition=hinge-q*hinge;
            }
        }
    }
}
