using System;
using System.Collections.Generic;
using UnityEngine;

namespace B1B
{
    /// <summary>
    /// Moves the cockpit levers from the real inputs of this aircraft. Pictures only: nothing here writes a control
    /// value or moves a collider. The levers are the rows of the art rig (Source/Art/cabin_rig.py) that the cockpit owns.
    /// </summary>
    public sealed class PilotControls : MonoBehaviour
    {
        // Column travel starts at idle; full dry thrust sits at this part of the lever travel, reheat above it.
        const float Gate=.72f,DryThrottle=.9f;
        enum Channel { Pitch, Roll, Yaw, Power, Sweep, Flaps, GearUp }
        static readonly string[] Rows={"B1BStickL","B1BStickR","B1BStickRollL","B1BStickRollR","B1BPedalL0","B1BPedalL1","B1BPedalR0","B1BPedalR1",
            "B1BPower0","B1BPower1","B1BPower2","B1BPower3","B1BSweep","B1BFlap","B1BGear"};
        static readonly Channel[] Drive={Channel.Pitch,Channel.Pitch,Channel.Roll,Channel.Roll,Channel.Yaw,Channel.Yaw,Channel.Yaw,Channel.Yaw,
            Channel.Power,Channel.Power,Channel.Power,Channel.Power,Channel.Sweep,Channel.Flaps,Channel.GearUp};
        static readonly float[] Pace={8f,8f,6f,3f,1.6f,1.6f,2.5f};  // travel per second of each channel

        public Transform[] nodes;
        public float[] full;
        public int[] channel;
        public UnitPart cockpit;
        readonly float[] want=new float[7],now=new float[7],shown=new float[7];
        Aircraft aircraft;
        SwingWingController wing;
        HighLiftDevice[] flaps;
        bool observed,started;

        internal static void Install(Aircraft a,UnitPart owner)
        {
            var c=a.gameObject.AddComponent<PilotControls>();
            c.cockpit=owner;
            var have=new HashSet<string>();
            foreach(var row in Rig.Rows)have.Add(row.name);
            var nodes=new List<Transform>();var full=new List<float>();var channel=new List<int>();
            var built=new Dictionary<string,Transform>();
            foreach(var t in owner.GetComponentsInChildren<Transform>(true))built[t.name]=t;
            string missing="";
            for(int i=0;i<Rows.Length;i++)
            {
                if(!have.Contains(Rows[i])){missing+=" "+Rows[i];continue;}
                var row=RigFrames.Row(Rows[i]);
                // Another builder may already have made every node of the rig.
                if(!built.TryGetValue(row.name,out var node))
                    built[row.name]=node=RigFrames.Build(a.transform,row.parent==null?owner.transform:built[row.parent],row.name);
                nodes.Add(node);full.Add(row.full);channel.Add((int)Drive[i]);
            }
            if(missing!="")Debug.LogWarning("[B1B] cockpit levers without a rig row:"+missing);
            c.nodes=nodes.ToArray();c.full=full.ToArray();c.channel=channel.ToArray();
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            wing=GetComponent<SwingWingController>();
            var list=new List<HighLiftDevice>();
            foreach(var h in GetComponentsInChildren<HighLiftDevice>(true))if(h.name.StartsWith("flap",StringComparison.Ordinal))list.Add(h);
            flaps=list.ToArray();
        }

        /// <summary>Pilot command before the flight control system changes it.</summary>
        internal void Observe(ControlInputs commands)
        {
            want[(int)Channel.Pitch]=-Mathf.Clamp(commands.pitch,-1,1);  // the game counts nose down as plus, the rig nose up
            want[(int)Channel.Roll]=Mathf.Clamp(commands.roll,-1,1);
            want[(int)Channel.Yaw]=Mathf.Clamp(commands.yaw,-1,1);
            float t=Mathf.Clamp01(commands.throttle);
            want[(int)Channel.Power]=t<DryThrottle?t/DryThrottle*Gate:Mathf.Lerp(Gate,1,(t-DryThrottle)/(1-DryThrottle));
            observed=true;
        }

        void LateUpdate()
        {
            if(!observed || !cockpit || cockpit.IsDetached())return;
            // Nobody sees a lever from far away.
            var eye=Camera.main;
            if(started && (!eye || (eye.transform.position-cockpit.transform.position).sqrMagnitude>900))return;
            if(wing)want[(int)Channel.Sweep]=wing.GetSwingPosition();
            float down=0;
            foreach(var f in flaps)if(f)down=Mathf.Max(down,Displays.Extension(f));
            want[(int)Channel.Flaps]=Mathf.Clamp01(down);
            var g=aircraft.gearState;
            want[(int)Channel.GearUp]=g==LandingGear.GearState.LockedRetracted || g==LandingGear.GearState.Retracting?1:0;
            for(int i=0;i<now.Length;i++)now[i]=started?Mathf.MoveTowards(now[i],want[i],Pace[i]*Time.deltaTime):want[i];
            for(int i=0;i<nodes.Length;i++)
            {
                int c=channel[i];
                if(started && now[c]==shown[c] || !nodes[i])continue;
                nodes[i].localRotation=Quaternion.Euler(full[i]*now[c],0,0);
            }
            Array.Copy(now,shown,now.Length);
            started=true;
        }
    }
}
