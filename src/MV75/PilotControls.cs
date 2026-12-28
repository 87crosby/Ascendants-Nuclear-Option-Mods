using System;
using System.Collections.Generic;
using UnityEngine;

namespace MV75
{
    /// <summary>
    /// Moves the cockpit from the real inputs of this aircraft: side sticks, pedals, thrust levers, the thumb wheel for the nacelles, the gear
    /// handle and the wipers. Pictures only: nothing here writes a control value or moves a collider.
    /// Every rig row of part `cockpit` with one of the controls below moves, whatever its name and however many there are (both pilots).
    /// On your own aircraft the levers show the command of the hand (Observe runs before flight assistance), on others the inputs they send.
    /// </summary>
    public sealed class PilotControls : MonoBehaviour
    {
        enum Channel { Pitch, Roll, Yaw, Power, Wheel, GearUp, Brake, Wiper }
        static readonly string[] Names={"pitch","roll","yaw","power","tiltwheel","gearup","brake","wiper"};
        static readonly bool[] Needed={true,true,true,true,true,true,false,true};
        static readonly float[] Pace={8f,8f,6f,3f,1.2f,2.5f,6f,99f}; // travel per second of each channel
        const float WipeSlow=72f,Wipe=1.5f;                         // m/s above which the wipers park, seconds for there and back
        const float Storm=.8f,Cloud=.45f;                           // weather value from which it is wet everywhere, or only inside the cloud layer

        public Transform[] nodes;
        public Vector3[] slides;
        public int[] channel;
        public UnitPart cockpit;
        readonly float[] want=new float[Pace.Length],now=new float[Pace.Length],shown=new float[Pace.Length];
        Aircraft aircraft;
        Rotors rotors;
        RigRow[] rows;
        bool started,wet;
        float seen=-9f,look,beat;
        /// <summary>Pilot command for the flight control page: pull, right roll and right pedal = plus, power 0 to 1.</summary>
        internal float Pull=>want[(int)Channel.Pitch];
        internal float Bank=>want[(int)Channel.Roll];
        internal float Pedal=>want[(int)Channel.Yaw];
        internal float Power {get;private set;}

        internal static void Install(Aircraft a,UnitPart owner)
        {
            var c=a.gameObject.AddComponent<PilotControls>();
            c.cockpit=owner;
            var nodes=new List<Transform>();var slides=new List<Vector3>();var channel=new List<int>();
            var found=new bool[Names.Length];
            foreach(var row in Rig.Rows)
            {
                int k=row.owner=="cockpit"?Array.IndexOf(Names,row.control):-1;
                if(k<0)continue;
                var node=Rigging.Node(row.name);
                nodes.Add(node);slides.Add(RigFrames.Slide(a.transform,node,row.name));channel.Add(k);found[k]=true;
            }
            string missing="";
            for(int k=0;k<Names.Length;k++)if(Needed[k] && !found[k])missing+=" "+Names[k];
            if(missing!="")Log.Error("cockpit controls without a rig row:"+missing);
            c.nodes=nodes.ToArray();c.slides=slides.ToArray();c.channel=channel.ToArray();
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();rotors=GetComponent<Rotors>();
            rows=new RigRow[nodes.Length];
            for(int i=0;i<nodes.Length;i++)rows[i]=RigFrames.Row(nodes[i].name);
        }

        /// <summary>Pilot command before the flight control system changes it.</summary>
        internal void Observe(ControlInputs commands){seen=Time.time;Read(commands);}
        void Read(ControlInputs commands)
        {
            if(commands==null)return;
            want[(int)Channel.Pitch]=-Mathf.Clamp(commands.pitch,-1,1);  // the game counts nose down as plus, the rig nose up
            want[(int)Channel.Roll]=Mathf.Clamp(commands.roll,-1,1);
            want[(int)Channel.Yaw]=Mathf.Clamp(commands.yaw,-1,1);
            want[(int)Channel.Brake]=Mathf.Clamp01(commands.brake);
            float t=Mathf.Clamp01(commands.throttle);
            Power=t;
            want[(int)Channel.Power]=t;                                  // thrust lever of the tiltrotor: forward = more
        }

        void LateUpdate()
        {
            if(!aircraft || !cockpit || cockpit.IsDetached())return;
            // Remote aircraft and aircraft without a pilot filter: the inputs as they arrive.
            if(Time.time>seen+.5f)Read(aircraft.GetInputs());
            // Nobody sees a lever from far away.
            var eye=Camera.main;
            if(started && (!eye || (eye.transform.position-cockpit.transform.position).sqrMagnitude>900))return;
            var g=aircraft.gearState;
            want[(int)Channel.GearUp]=g==LandingGear.GearState.LockedRetracted || g==LandingGear.GearState.Retracting?1:0;
            // The wheel shows where the pylons are told to go: 0 cruise, 1 = 95 degrees (5 aft of vertical).
            want[(int)Channel.Wheel]=rotors?Mathf.Clamp01((90f-rotors.Commanded)/95f):0f;
            for(int i=0;i<now.Length;i++)now[i]=started?Mathf.MoveTowards(now[i],want[i],Pace[i]*Time.deltaTime):want[i];
            now[(int)Channel.Wiper]=Sweep();
            for(int i=0;i<nodes.Length;i++)
            {
                int c=channel[i];
                if(started && now[c]==shown[c] || !nodes[i])continue;
                RigFrames.Set(nodes[i],rows[i],slides[i],now[c]);
            }
            Array.Copy(now,shown,now.Length);
            started=true;
        }

        // The game has no rain. The wipers run where the glass would be wet: in storm weather below the cloud tops and inside the cloud layer,
        // with electric power, not too fast. A stroke that has begun is always finished, so the blades park at the edge.
        float Sweep()
        {
            if(Time.time>look)
            {
                look=Time.time+1f;
                var world=NetworkSceneSingleton<LevelInfo>.i;
                float above=world?aircraft.transform.position.y-Datum.LocalSeaY-world.cloudHeight:9e9f;
                wet=aircraft.Ignition && !aircraft.disabled && aircraft.speed<WipeSlow && cockpit.hitPoints>0 && world &&
                    (world.conditions>=Storm && above<250f || world.conditions>=Cloud && Mathf.Abs(above)<200f);
            }
            if(!wet && beat<=0f)return 0f;
            beat+=Time.deltaTime/Wipe;
            if(beat>=1f)beat=wet?beat-1f:0f;
            return .5f-.5f*Mathf.Cos(2f*Mathf.PI*beat);
        }
    }
}
