using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace MH47
{
    /// <summary>
    /// The visible mechanics of the two rotors. Every rig row (Source/Art/rig.py) with one of these controls moves:
    ///   bladeF bladeA  MH47_Pitch_*: pitch housings, hung on the native blade nodes, which flap and turn them. Rows with a slide: swashplate along the mast
    ///   leanF leanA    tilt of the swashplate, worked out from the native cyclic so that the lower ends of the pitch links follow the blades
    ///   spin           turns with the rotor (MH47_Spin_* itself is native); 360 = locked to the head, 1080 = synchronising shaft
    ///   aim            rows X0 and X1 that always look at each other's pivot
    /// Flapping, coning, droop at rest and lost segments come from the native blade. Above PictureSpeed a picture of the turning rotor replaces the blades,
    /// unless one of them is broken. Pictures only, from the state of this aircraft, so remote aircraft look the same. What is torn off keeps its last pose.
    /// </summary>
    public sealed class RotorVisuals : MonoBehaviour
    {
        const float PitchUnit=60f;                                  // blade angle at control 1 of the rows with a slide
        const float LinkAhead=22.9f,LinkRadius=.386f;               // lower ends of the pitch links on the swashplate: ahead of their blade, from the mast (rig rows MH47_Link_F00 ..)
        const float PictureSpeed=.33f,FastSpeed=.68f;               // share of nominal rotor speed at which the slow and the fast picture take over
        const float Near=2.5f;                                      // displayDetail (1000 m / distance) from which the small parts move: 400 m
        enum Move{Slide,Lean,Turn}
        static readonly AccessTools.FieldRef<RotorShaft,float> PitchOf=AccessTools.FieldRefAccess<RotorShaft,float>("swashPlatePitch"),
            RollOf=AccessTools.FieldRefAccess<RotorShaft,float>("swashPlateRoll"),CollectiveOf=AccessTools.FieldRefAccess<RotorShaft,float>("swashPlateCollective");
        static readonly AccessTools.FieldRef<SwashRotor,int> LastSegment=AccessTools.FieldRefAccess<SwashRotor,int>("lastAttachedSegmentIndex");

        public Aircraft aircraft;
        public Rotors rotors;
        public Transform[] nodes=Array.Empty<Transform>();
        public Vector3[] slides=Array.Empty<Vector3>();
        public Quaternion[] mast=Array.Empty<Quaternion>();         // Lean: axes of the hub section seen from the frame of the node
        public int[] move=Array.Empty<int>(),side=Array.Empty<int>();
        public float[] full=Array.Empty<float>();
        public Transform[] aimA=Array.Empty<Transform>(),aimB=Array.Empty<Transform>();
        public Vector3[] wayA=Array.Empty<Vector3>(),wayB=Array.Empty<Vector3>();
        public float[] aimLength=Array.Empty<float>();
        public Transform[] spins=Array.Empty<Transform>();
        // Drawn blades: rotor, blade, segment in one row; meshes per rotor and segment.
        public MeshFilter[] discs=new MeshFilter[2];
        public MeshRenderer[] smears=new MeshRenderer[2];
        public Mesh[] pictures=new Mesh[4],whole=new Mesh[2*Rotors.Segments],torn=new Mesh[2*Rotors.Segments];
        public MeshRenderer[] skins=Array.Empty<MeshRenderer>();
        public MeshFilter[] skinMeshes=Array.Empty<MeshFilter>();

        readonly int[] left=new int[2*Rotors.Blades],picture={-1,-1};
        readonly bool[] broken=new bool[2];
        SwashRotor[] blades;

        internal static void Install(Aircraft a,Rotors rotors)
        {
            var c=a.gameObject.AddComponent<RotorVisuals>();
            c.aircraft=a;c.rotors=rotors;
            var root=a.transform;
            c.spins=new[]{Rigging.Node(RotorModel.Spin+"F"),Rigging.Node(RotorModel.Spin+"A")};

            var nodes=new List<Transform>();var slides=new List<Vector3>();var mast=new List<Quaternion>();var move=new List<int>();var side=new List<int>();var full=new List<float>();
            var aim=new HashSet<string>();
            foreach(var r in Rig.Rows)
            {
                Move m;int k;
                switch(r.control)
                {
                    case "bladeF":case "bladeA":
                        k=r.control[5]=='F'?0:1;
                        if(r.slide==Vector3.zero){Hang(rotors,k,r.name);continue;}
                        m=Move.Slide;break;
                    case "leanF":case "leanA":k=r.control[4]=='F'?0:1;m=Move.Lean;break;
                    case "spin":
                        if(r.name.StartsWith(RotorModel.Spin,StringComparison.Ordinal))continue;
                        k=r.owner=="hub_F" || r.owner=="pylon_F" || r.owner=="cabin_F"?0:1;m=Move.Turn;break;
                    case "aim":aim.Add(r.name);continue;
                    default:continue;
                }
                var node=Rigging.Node(r.name);
                nodes.Add(node);slides.Add(RigFrames.Slide(root,node,r.name));move.Add((int)m);side.Add(k);full.Add(r.full/360f);
                mast.Add(Quaternion.Inverse(node.parent.rotation)*rotors.hubs[k].transform.rotation);
            }
            c.nodes=nodes.ToArray();c.slides=slides.ToArray();c.mast=mast.ToArray();c.move=move.ToArray();c.side=side.ToArray();c.full=full.ToArray();

            var heads=aim.Where(n=>n.EndsWith("0",StringComparison.Ordinal)).OrderBy(n=>n,StringComparer.Ordinal).ToArray();
            var ta=new List<Transform>();var tb=new List<Transform>();var wa=new List<Vector3>();var wb=new List<Vector3>();var len=new List<float>();
            foreach(string n in heads)
            {
                string other=n.Substring(0,n.Length-1)+"1";
                if(!aim.Contains(other)){Log.Error($"rig row {n} (aim) has no partner {other}");continue;}
                Transform x=Rigging.Node(n),y=Rigging.Node(other);
                var way=y.parent.position-x.parent.position;
                if(way.magnitude<.02f){Log.Error($"rig rows {n} and {other} (aim) have the same pivot");continue;}
                ta.Add(x);tb.Add(y);wa.Add(x.parent.InverseTransformDirection(way.normalized));wb.Add(y.parent.InverseTransformDirection(-way.normalized));len.Add(way.magnitude);
            }
            foreach(string n in aim)
                if(!heads.Contains(n) && !heads.Contains(n.Substring(0,n.Length-1)+"0"))Log.Error($"rig row {n} (aim): the names of a pair end with 0 and 1");
            c.aimA=ta.ToArray();c.aimB=tb.ToArray();c.wayA=wa.ToArray();c.wayB=wb.ToArray();c.aimLength=len.ToArray();

            var shown=new List<MeshRenderer>();var meshes=new List<MeshFilter>();
            foreach(var b in rotors.front.Concat(rotors.aft))
                foreach(var row in Fields.Get<Array>(b,"segments")){shown.Add(Fields.Get<MeshRenderer>(row,"meshRenderer"));meshes.Add(Fields.Get<MeshFilter>(row,"meshFilter"));}
            c.skins=shown.ToArray();c.skinMeshes=meshes.ToArray();
            SplitDownwash(a,rotors);
            Log.Info($"rotor mechanics: {c.nodes.Length} moving rows, {c.aimA.Length} links, {c.skins.Length} blade segments");
        }

        // The pitch housing moves with its blade in every way, so its frame hangs on the drawn blade: no work per picture, no way to fall out of step.
        static void Hang(Rotors rotors,int rotor,string name)
        {
            var frame=Rigging.Node(name).parent;                    // MH47_Axis_*: the hinge frame of the row
            var way=frame.position+frame.right;                     // its x axis looks along the blade
            var blades=rotor==0?rotors.front:rotors.aft;var spin=frame.parent;
            Transform best=null;float most=.99f;
            foreach(var b in blades)
            {
                float d=Vector3.Dot(b.hinge.forward,frame.right);
                if(d>most){most=d;best=b.transform;}
            }
            if(!best)throw new InvalidOperationException($"MH-47: no blade of {spin.name} looks along {name}");
            frame.SetParent(best.GetChild(0),true);
        }

        /// <summary>From RotorModel: the picture of the turning rotor and the meshes of the blade segments.</summary>
        internal void Take(int rotor,MeshFilter disc,MeshRenderer smear,Mesh[] turning,Mesh[] sound,Mesh[] ends)
        {
            discs[rotor]=disc;smears[rotor]=smear;
            turning.CopyTo(pictures,2*rotor);sound.CopyTo(whole,rotor*Rotors.Segments);ends.CopyTo(torn,rotor*Rotors.Segments);
        }

        // The native component puts ONE dust cloud at the mean of all its rotors: under the cabin here, between two rotors 12 m apart.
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
            var copy=Object.Instantiate(dust.gameObject,dust.parent,false).transform;copy.name=dust.name+"_A";
            var second=copy.GetComponents<Downwash>().Single();
            if(Fields.Get<Transform>(second,"dustTransform")!=copy || !Fields.Get<Transform>(second,"waterSprayTransform").IsChildOf(copy))
            {
                Log.Error("the second dust cloud points at the first: one dust cloud for both rotors");
                Object.DestroyImmediate(copy.gameObject);return;
            }
            // The wind field of the donor has strength 0 in the game (integer division by its number of rotors); with one source each it would wake up.
            var field=Fields.Get<ParticleSystemForceField>(first,"forceField");
            if(field)field.enabled=false;
            int i=0;
            foreach(var d in new[]{first,second})
            {
                var own=Array.CreateInstance(both.GetType().GetElementType(),1);
                var source=both.GetValue(i);
                Fields.Set(source,"thrustSourceObject",rotors.hubs[i].gameObject);
                Fields.Set(source,"maxThrust",120000f);             // half of the greatest take-off weight
                own.SetValue(source,0);
                Fields.Set(d,"downwashSources",own);Fields.Set(d,"forceField",null);
                i++;
            }
            foreach(var p in dust.GetComponentsInChildren<ParticleSystem>(true).Concat(copy.GetComponentsInChildren<ParticleSystem>(true)))
            {
                var e=p.emission;e.rateOverTimeMultiplier*=.65f;    // two clouds
            }
        }

        void Awake()
        {
            blades=rotors.front.Concat(rotors.aft).ToArray();
            for(int i=0;i<left.Length;i++)left[i]=Rotors.Segments-1;
        }

        void LateUpdate()
        {
            if(!aircraft || aircraft.displayDetail<.2f)return;
            Ends();
            for(int k=0;k<2;k++)Picture(k);
            if(aircraft.displayDetail>Near)Mechanics();
        }

        // A blade that has lost its outer segments shows a torn end, and its rotor shows the blades at any speed.
        void Ends()
        {
            for(int b=0;b<blades.Length;b++)
            {
                int last=blades[b]?LastSegment(blades[b]):-1;
                if(last==left[b])continue;
                int rotor=b/Rotors.Blades,first=b*Rotors.Segments;
                broken[rotor]=true;
                for(int s=Mathf.Max(last+1,0);s<=left[b] && s<Rotors.Segments;s++)if(skins[first+s])skins[first+s].enabled=true;     // on its own way now
                left[b]=last;
                if(last>=0 && last<Rotors.Segments-1 && skinMeshes[first+last])skinMeshes[first+last].sharedMesh=torn[rotor*Rotors.Segments+last];
            }
        }

        void Picture(int k)
        {
            var shaft=rotors.shafts[k];
            if(!shaft || !smears[k])return;
            float speed=shaft.GetRPMRatio()*Mathf.Min(Time.timeScale,1f);
            // A little hysteresis, or a rotor at the edge flickers.
            int now=picture[k],want=broken[k]?0:speed>FastSpeed+(now==2?-.02f:.02f)?2:speed>PictureSpeed+(now>=1?-.02f:.02f)?1:0;
            if(want==now)return;
            picture[k]=want;
            smears[k].enabled=want>0;
            if(want>0)discs[k].sharedMesh=pictures[2*k+want-1];
            int first=k*Rotors.Blades*Rotors.Segments;
            for(int i=first;i<first+Rotors.Blades*Rotors.Segments;i++)if(skins[i])skins[i].enabled=want==0;
        }

        /// <summary>Angle of the rotor since the build pose, degrees in its own direction of turning, from the native spinning node.</summary>
        float Phase(int k)=>(k==0?-1f:1f)*spins[k].localEulerAngles.y;

        void Mechanics()
        {
            float front=Phase(0),rear=Phase(1);
            for(int i=0;i<nodes.Length;i++)
            {
                var node=nodes[i];int k=side[i];var shaft=rotors.shafts[k];
                if(!node || !shaft)continue;
                switch((Move)move[i])
                {
                    case Move.Turn:node.localRotation=Quaternion.Euler(full[i]*(k==0?front:rear),0f,0f);break;
                    case Move.Slide:node.localPosition=slides[i]*(CollectiveOf(shaft)*Rotors.CollectiveTravel/PitchUnit);break;
                    default:node.localRotation=mast[i]*Tilt(shaft,k==0?-1f:1f)*Quaternion.Inverse(mast[i]);break;
                }
            }
            for(int k=0;k<2;k++)
                if(picture[k]>0 && discs[k])discs[k].transform.localRotation=Plane(k);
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
        }

        // SwashRotor.SetPitch: blade angle = blade direction . g, in the axes of the hub section. The link of a blade stands on the plate LinkAhead in front of it, so the
        // plate rises by the same amount there. The slide of the plate gives the height per degree.
        static readonly float Rise=.195f/PitchUnit;
        const float MostSlope=.106f;                                // tangent of 6 degrees, .55 of the rig rows leanF/leanA: with more the head cuts into the lids of the pylons
        static Quaternion Tilt(RotorShaft s,float turn)
        {
            var swash=Quaternion.Euler(0f,-turn*Rotors.PhaseLag,0f);
            var g=-Rotors.CyclicTravel*(PitchOf(s)*(swash*Vector3.forward)+RollOf(s)*(swash*Vector3.right));
            var slope=Vector3.ClampMagnitude(Quaternion.Euler(0f,turn*LinkAhead,0f)*g*(Rise/LinkRadius),MostSlope);
            return Quaternion.FromToRotation(Vector3.up,new Vector3(-slope.x,1f,-slope.z));
        }

        // The picture lies in the plane of the three blade tips. Its cone is part of the mesh.
        Quaternion Plane(int k)
        {
            var b=k==0?rotors.front:rotors.aft;
            if(!b[0] || !b[1] || !b[2])return Quaternion.identity;
            Vector3 p0=b[0].tip.position,n=Vector3.Cross(b[1].tip.position-p0,b[2].tip.position-p0);
            n=spins[k].InverseTransformDirection(k==0?-n:n);
            return n.y>0f?Quaternion.FromToRotation(Vector3.up,n):Quaternion.identity;
        }
    }
}
