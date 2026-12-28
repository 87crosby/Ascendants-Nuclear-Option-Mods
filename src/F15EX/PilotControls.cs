using System;
using System.Collections.Generic;
using UnityEngine;

namespace F15EX
{
    /// <summary>
    /// Moves the levers of both seats from the real inputs of this aircraft: sticks, throttles, pedals and gear handles. Pictures only: nothing
    /// here writes a control value or moves a collider.
    /// Every rig row of part `cockpit` with one of the controls below moves, whatever its name and however many there are. The nose gear
    /// hangs on the same part: its names have a "_", those of the levers have none.
    /// On your own aircraft the levers show the command of the hand (Observe runs before flight assistance), on others the inputs they send.
    /// </summary>
    public sealed class PilotControls : MonoBehaviour
    {
        enum Channel { Pitch, Roll, Yaw, Power, GearUp, Brake }
        static readonly string[] Names={"pitch","roll","yaw","power","gearup","brake"};
        static readonly bool[] Needed={true,true,true,true,true,false};
        static readonly float[] Pace={8f,8f,6f,3f,2.5f,6f};         // travel per second of each channel

        public Transform[] nodes;
        public Vector3[] slides;
        public int[] channel;
        public UnitPart cockpit;
        readonly float[] want=new float[Pace.Length],now=new float[Pace.Length],shown=new float[Pace.Length];
        Aircraft aircraft;
        RigRow[] rows;
        bool started;
        float seen=-9f;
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
                int k=row.owner=="cockpit" && row.name.IndexOf('_')<0?Array.IndexOf(Names,row.control):-1;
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
            aircraft=GetComponent<Aircraft>();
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
            want[(int)Channel.Power]=t;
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
            for(int i=0;i<now.Length;i++)now[i]=started?Mathf.MoveTowards(now[i],want[i],Pace[i]*Time.deltaTime):want[i];
            for(int i=0;i<nodes.Length;i++)
            {
                int c=channel[i];
                if(started && now[c]==shown[c] || !nodes[i])continue;
                RigFrames.Set(nodes[i],rows[i],slides[i],now[c]);
            }
            Array.Copy(now,shown,now.Length);
            started=true;
        }

    }
}
