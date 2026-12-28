using System;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;

namespace MV75
{
    /// <summary>
    /// Sliding doors of the cabin, the step below them and the hinges of the cockpit doors.
    /// A cabin door comes out of its frame first (rows doorL_out, doorR_out), then slides aft (doorL, doorR); closing runs backwards.
    /// It opens
    ///   while door guns are loaded, up to the safe airspeed,
    ///   on the ground with troops in the cabin or with the engines off, or when the crew leaves and a store holds a cockpit door shut,
    ///   on the ground at the crew's command (key in the settings file; a local picture, like the light switch of the game).
    /// All but the key comes from replicated state (loadout, ignition, position), so other players see the same doors.
    /// Above the safe airspeed every door closes. A door on a torn-off or wrecked cabin keeps its place.
    /// </summary>
    public sealed class Doors : MonoBehaviour
    {
        const float SafeSpeed=77f,Again=72f;                        // m/s: 150 and 140 kt, close and open again
        const float Still=1.5f,Rolling=2.5f;                        // m/s on the ground: open below, close above
        const float Travel=3.2f,Unlock=.16f;                        // seconds for the whole way, share of it for the way out of the frame

        public Aircraft aircraft;
        // Two entries each: left, right.
        public UnitPart[] cabins=Array.Empty<UnitPart>();
        public Transform[] frames=Array.Empty<Transform>(),leaves=Array.Empty<Transform>(),steps=Array.Empty<Transform>();
        public Vector3[] frameSlide=Array.Empty<Vector3>(),leafSlide=Array.Empty<Vector3>(),stepSlide=Array.Empty<Vector3>();
        public AudioSource[] voices=Array.Empty<AudioSource>();
        public AudioClip openStart,openStop,closeStart,closeStop;
        public Canopy[] crew=Array.Empty<Canopy>();                 // cockpit doors
        public float[] swing=Array.Empty<float>();                  // degrees each of them opens when nothing stands in its way
        static ConfigEntry<KeyboardShortcut> key;

        readonly float[] place=new float[2];                        // 0 shut, 1 fully aft
        readonly int[] going=new int[2];                            // last direction, for the sounds
        RigRow[] frameRows,leafRows,stepRows;
        WeaponManager manager;
        bool slow=true,rest,commanded,settled,blocked;              // blocked: a cockpit door cannot open
        float awake;

        /// <summary>How far the door of a side has slid aft, 0 to 1. side 0 = left, 1 = right. A door gun has a clear field from .95.</summary>
        internal float Open(int side)=>Aft(place[side]);
        internal bool Clear(int side)=>cabins[side] && !cabins[side].IsDetached() && Aft(place[side])>=.95f;
        internal static Doors Of(Aircraft a)=>a?a.GetComponent<Doors>():null;

        // Way out of the frame and way aft for a place on the path; both start and stop softly.
        internal static float Out(float p)=>Mathf.SmoothStep(0f,1f,p/Unlock);
        internal static float Aft(float p)=>Mathf.SmoothStep(0f,1f,(p-Unlock)/(1f-Unlock));

        internal static void Install(Aircraft a)
        {
            var c=a.gameObject.AddComponent<Doors>();
            c.aircraft=a;
            if(key==null)key=Plugin.Instance.Config.Bind("Cabin","DoorKey",new KeyboardShortcut(KeyCode.O,KeyCode.LeftAlt),
                "Opens and closes the sliding cabin doors of your own MV-75 on the ground. Only you see it; door guns, troops and stopped engines open them for everybody.");
            var root=a.transform;
            c.cabins=new UnitPart[2];c.frames=new Transform[2];c.leaves=new Transform[2];c.steps=new Transform[2];
            c.frameSlide=new Vector3[2];c.leafSlide=new Vector3[2];c.stepSlide=new Vector3[2];c.voices=new AudioSource[2];
            var hatch=StockParts.First<BayDoor>(StockParts.Tiltwing,d=>!(d is CargoRamp) && d.name=="ramp_upper_hinge");
            var ramp=StockParts.First<CargoRamp>(StockParts.Tiltwing);
            AudioSource pattern=null;
            if(hatch)
            {
                pattern=Fields.Get<AudioSource>(hatch,"doorAudioSource");
                c.openStart=Fields.Get<AudioClip>(hatch,"openStartSound");c.closeStart=Fields.Get<AudioClip>(hatch,"closeStartSound");
            }
            if(ramp){c.openStop=Fields.Get<AudioClip>(ramp,"openStopSound");c.closeStop=Fields.Get<AudioClip>(ramp,"closeStopSound");}
            for(int i=0;i<2;i++)
            {
                string k=i==0?"L":"R";
                c.cabins[i]=Rigging.Part("cabin_"+k);
                c.frames[i]=Take(root,"door"+k+"_out",out c.frameSlide[i],true);
                c.leaves[i]=Take(root,"door"+k,out c.leafSlide[i],true);
                c.steps[i]=Take(root,"step"+k,out c.stepSlide[i],false);
                if(pattern && c.frames[i])c.voices[i]=EngineAudio.Copy(pattern,c.frames[i].parent,"MV75_DoorSound_"+k,c.openStart,false,4f,90f);
            }
            c.Cockpit(a);
        }
        // First row with this control.
        static Transform Take(Transform root,string control,out Vector3 slide,bool needed)
        {
            var row=Array.Find(Rig.Rows,r=>r.control==control);
            slide=Vector3.zero;
            if(row==null){if(needed)Log.Error("cabin door without a rig row: "+control);return null;}
            var node=Rigging.Node(row.name);
            slide=RigFrames.Slide(root,node,row.name);
            return node;
        }

        // The two native cockpit doors swing and fly off on the rig nodes. The game opens them when the crew climbs out and throws them off before an ejection.
        void Cockpit(Aircraft a)
        {
            var native=Fields.Get<Canopy[]>(a,"canopies");
            crew=new Canopy[2];swing=new float[2];
            foreach(var door in native)
            {
                int side=a.transform.InverseTransformPoint(door.transform.position).x<0?-1:1;
                var row=Array.Find(Rig.Rows,r=>r.control==(side<0?"cdoorL":"cdoorR"));
                if(row==null){Log.Error("cockpit door without a rig row");continue;}
                var node=Rigging.Node(row.name);
                door.transform.SetPositionAndRotation(node.position,node.rotation);             // an ejection starts the loose door where this object stands
                var hinges=Fields.Get<Array>(door,"canopyHinges");
                var type=hinges.GetType().GetElementType();
                var own=Array.CreateInstance(type,1);
                var hinge=hinges.Length>0?hinges.GetValue(0):Activator.CreateInstance(type,true);
                Fields.Set(hinge,"transform",node);Fields.Set(hinge,"hingeAngle",row.full);      // a rig node turns about its own x, as a native hinge
                own.SetValue(hinge,0);
                Fields.Set(door,"canopyHinges",own);
                crew[side<0?0:1]=door;swing[side<0?0:1]=row.full;
                Fields.Set(door,"glassRenderers",Array.Empty<Renderer>());
                var box=node.gameObject.AddComponent<BoxCollider>();
                Box(a.transform,node,box,row,side);
                box.enabled=false;
                door.ejectionTransform=node;door.ejectionCollider=box;
                var outward=node.InverseTransformDirection(a.transform.right*side);
                Fields.Set(door,"ejectionForce",new Vector3(0f,outward.y,outward.z)*1500f);     // the game reads y and z only: 10 m/s for 30 kg
            }
        }
        // The loose door is a flat box, .88 m long and .95 high, on the side of the hinge on which opening moves the leaf outwards.
        static void Box(Transform root,Transform node,BoxCollider box,RigRow row,int side)
        {
            var axis=root.TransformDirection(row.axis);var outward=root.right*side;
            var swing=Vector3.Cross(axis,root.forward)*Mathf.Sign(row.full);                    // way in which a point ahead of the hinge starts to move
            var way=root.forward*(Vector3.Dot(swing,outward)>0?1f:-1f);
            box.center=node.InverseTransformDirection(way*.46f);
            Vector3 l=node.InverseTransformDirection(root.forward),h=node.InverseTransformDirection(root.up),o=node.InverseTransformDirection(root.right);
            Vector3 size=Vector3.zero;
            for(int k=0;k<3;k++)size[k]=Mathf.Abs(l[k])*.88f+Mathf.Abs(h[k])*.95f+Mathf.Abs(o[k])*.06f;
            box.size=size;
        }

        void Awake()
        {
            frameRows=frames.Select(Row).ToArray();leafRows=leaves.Select(Row).ToArray();stepRows=steps.Select(Row).ToArray();
            awake=Time.time;
            manager=aircraft?aircraft.weaponManager:null;
            if(manager){manager.OnWeaponsLoaded+=Block;Block();}
        }
        void OnDestroy(){if(manager)manager.OnWeaponsLoaded-=Block;}

        // A long store on the stub pylon stands in the way of the cockpit door of its side: that door stays shut when the crew leaves on the
        // ground, and the cabin doors open for the crew. Loadouts are replicated, so everybody sees the same. An ejection throws it off all the same.
        void Block()
        {
            blocked=false;
            for(int i=0;i<crew.Length;i++)
            {
                if(!crew[i])continue;
                bool clear=Fit.CockpitDoorClear(aircraft,i);
                blocked|=!clear;
                foreach(var hinge in Fields.Get<Array>(crew[i],"canopyHinges"))Fields.Set(hinge,"hingeAngle",clear?swing[i]:0f);
                crew[i].SetOpenAmount(crew[i].OpenAmount);           // since 0.35 the cockpit doors of a parked aircraft stand open for the first 1.5 s: not through the store
            }
        }
        static RigRow Row(Transform t)=>t?RigFrames.Row(t.name):null;

        bool Loaded(int set)
        {
            var sets=aircraft.weaponManager?aircraft.weaponManager.hardpointSets:null;
            return sets!=null && set<sets.Length && sets[set]!=null && sets[set].mount.WeaponMount;
        }

        void Update()
        {
            if(!aircraft || aircraft.disabled)return;                // a wreck keeps its doors as they are
            if(GameManager.IsLocalAircraft(aircraft) && key.Value.IsDown())commanded=!commanded;
            float speed=aircraft.speed;
            slow=speed<(slow?SafeSpeed:Again);
            rest=aircraft.radarAlt<5f && speed<(rest?Rolling:Still);
            if(!rest)commanded=false;                                // the next landing starts with shut doors
            bool ground=rest && (commanded || !aircraft.Ignition || Loaded(Fit.Cabin) || blocked && aircraft.HasEjected()),open=slow && Loaded(Fit.DoorGuns) || ground;
            // An aircraft that appears stands with its doors where they belong.
            bool jump=!settled;
            if(Time.time>awake+1f)settled=true;
            for(int i=0;i<2;i++)
            {
                if(!frames[i] || !leaves[i] || !cabins[i] || cabins[i].IsDetached())continue;
                float want=open?1f:0f,was=place[i];
                if(was==want && !jump)continue;
                place[i]=jump?want:Mathf.MoveTowards(was,want,Time.deltaTime/Travel);
                RigFrames.Set(frames[i],frameRows[i],frameSlide[i],Out(place[i]));
                RigFrames.Set(leaves[i],leafRows[i],leafSlide[i],Aft(place[i]));
                if(steps[i])RigFrames.Set(steps[i],stepRows[i],stepSlide[i],rest?Aft(place[i]):0f);
                if(jump)continue;
                int way=want>was?1:-1;
                if(way!=going[i]){going[i]=way;Say(i,way>0?openStart:closeStart,.8f);}
                if(place[i]==want){going[i]=0;Say(i,way>0?openStop:closeStop,.7f);}
            }
        }
        void Say(int i,AudioClip clip,float volume)
        {
            var s=voices[i];
            if(!s || !clip || aircraft.displayDetail<8f || !s.isActiveAndEnabled)return;
            s.Stop();s.clip=clip;s.volume=volume;s.pitch=i==0?1f:.97f;s.Play();
        }
    }
}
