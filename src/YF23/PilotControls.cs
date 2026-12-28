using System;
using System.Collections.Generic;
using UnityEngine;

namespace YF23
{
    /// <summary>
    /// Moves the cockpit levers from the real inputs of this aircraft. Pictures only: nothing here writes a control
    /// value or moves a collider. The levers are the rows of the art rig (Source/Art/cabin_rig.py) that the cockpit owns.
    /// </summary>
    public sealed class PilotControls : MonoBehaviour
    {
        // Lever travel starts at idle. Full dry thrust sits at this part of the travel, the lever rests there until reheat lights.
        const float Gate=.80f;                                     // POWER_GATE of cabin_rig.py, the MIL mark of the scale
        enum Channel { Pitch, Roll, Yaw, Power, GearUp }
        static readonly string[] Rows={"YF23Stick","YF23StickRoll","YF23PedalL","YF23PedalR","YF23Throttle","YF23Gear"};
        static readonly Channel[] Drive={Channel.Pitch,Channel.Roll,Channel.Yaw,Channel.Yaw,Channel.Power,Channel.GearUp};
        static readonly float[] Pace={8f,8f,6f,3f,2.5f};            // travel per second of each channel

        public Transform[] nodes;
        public Vector3[] slides;
        public int[] channel;
        public UnitPart cockpit;
        readonly float[] want=new float[Pace.Length],now=new float[Pace.Length],shown=new float[Pace.Length];
        Aircraft aircraft;
        readonly RigRow[] rows=new RigRow[Rows.Length];
        bool observed,started;
        /// <summary>Pilot command for the flight control page: pull, right roll and right pedal = plus, power 0 to 1.</summary>
        internal float Pull=>want[(int)Channel.Pitch];
        internal float Bank=>want[(int)Channel.Roll];
        internal float Pedal=>want[(int)Channel.Yaw];
        internal float Power {get;private set;}

        internal static void Install(Aircraft a,UnitPart owner)
        {
            var c=a.gameObject.AddComponent<PilotControls>();
            c.cockpit=owner;
            var have=new HashSet<string>();
            foreach(var row in Rig.Rows)have.Add(row.name);
            var nodes=new List<Transform>();var slides=new List<Vector3>();var channel=new List<int>();
            string missing="";
            for(int i=0;i<Rows.Length;i++)
            {
                if(!have.Contains(Rows[i])){missing+=" "+Rows[i];continue;}
                var node=Rigging.Node(Rows[i]);
                nodes.Add(node);slides.Add(RigFrames.Slide(a.transform,node,Rows[i]));channel.Add((int)Drive[i]);
            }
            if(missing!="")Log.Error("cockpit levers without a rig row:"+missing);
            c.nodes=nodes.ToArray();c.slides=slides.ToArray();c.channel=channel.ToArray();
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            for(int i=0;i<nodes.Length;i++)rows[i]=RigFrames.Row(nodes[i].name);
        }

        /// <summary>Pilot command before the flight control system changes it.</summary>
        internal void Observe(ControlInputs commands)
        {
            want[(int)Channel.Pitch]=-Mathf.Clamp(commands.pitch,-1,1);  // the game counts nose down as plus, the rig nose up
            want[(int)Channel.Roll]=Mathf.Clamp(commands.roll,-1,1);
            want[(int)Channel.Yaw]=Mathf.Clamp(commands.yaw,-1,1);
            float t=Mathf.Clamp01(commands.throttle);
            Power=t;
            want[(int)Channel.Power]=t<=F135.Military?t/F135.Military*Gate:Mathf.Lerp(Gate,1,(t-F135.BurnerStart)/(1-F135.BurnerStart));
            observed=true;
        }

        void LateUpdate()
        {
            if(!observed || !cockpit || cockpit.IsDetached())return;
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
