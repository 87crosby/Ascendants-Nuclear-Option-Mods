using System;
using System.Collections.Generic;
using UnityEngine;

namespace AN225
{
    /// <summary>
    /// Moves the cockpit levers from the real inputs of this aircraft. Pictures only: nothing here writes a control
    /// value or moves a collider. The levers are the rows of the art rig (Source/Art/cabin_rig.py) that the cockpit owns.
    /// </summary>
    public sealed class PilotControls : MonoBehaviour
    {
        enum Channel { Pitch, Roll, Yaw, Power, Flaps, GearUp, Brake, Ramp }
        static readonly string[] Rows={"AN225StickL","AN225StickR","AN225StickRollL","AN225StickRollR","AN225PedalL0","AN225PedalL1","AN225PedalR0","AN225PedalR1",
            "AN225Power0","AN225Power1","AN225Power2","AN225Power3","AN225Power4","AN225Power5","AN225Flap","AN225Gear","AN225Brake","AN225RampLever"};
        static readonly Channel[] Drive={Channel.Pitch,Channel.Pitch,Channel.Roll,Channel.Roll,Channel.Yaw,Channel.Yaw,Channel.Yaw,Channel.Yaw,
            Channel.Power,Channel.Power,Channel.Power,Channel.Power,Channel.Power,Channel.Power,Channel.Flaps,Channel.GearUp,Channel.Brake,Channel.Ramp};
        static readonly float[] Pace={8f,8f,6f,3f,1.6f,2.5f,2.5f,2.5f};  // travel per second of each channel

        public Transform[] nodes;
        public float[] full;
        public int[] channel;
        public UnitPart cockpit;
        public Transform ramp;                                      // the ramp itself, null without a rig row
        public float rampFull;
        readonly float[] want=new float[8],now=new float[8],shown=new float[8];
        Aircraft aircraft;
        HighLiftDevice[] flaps;
        Spoilers spoilers;
        bool observed,started;

        const string RampNode="AN225_Ramp";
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
            if(missing!="")Debug.LogWarning("[AN225] cockpit levers without a rig row:"+missing);
            if(Rigging.IsRow(RampNode)){c.ramp=Rigging.Node(RampNode);c.rampFull=RigFrames.Row(RampNode).full;}
            c.nodes=nodes.ToArray();c.full=full.ToArray();c.channel=channel.ToArray();
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            spoilers=GetComponent<Spoilers>();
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
            want[(int)Channel.Power]=Mathf.Clamp01(commands.throttle);
            observed=true;
        }

        void LateUpdate()
        {
            if(!observed || !cockpit || cockpit.IsDetached())return;
            // Nobody sees a lever from far away.
            var eye=Camera.main;
            if(started && (!eye || (eye.transform.position-cockpit.transform.position).sqrMagnitude>900))return;
            float down=0;
            foreach(var f in flaps)if(f)down=Mathf.Max(down,Displays.Extension(f));
            want[(int)Channel.Flaps]=Mathf.Clamp01(down);
            // The speedbrake lever moves with the panels, as the automatic spoilers of the type do it. Panels raised for roll do not count.
            want[(int)Channel.Brake]=spoilers?Mathf.Clamp01(Mathf.Min(spoilers.Left,spoilers.Right)/Spoilers.DumpTravel):0;
            var g=aircraft.gearState;
            want[(int)Channel.GearUp]=g==LandingGear.GearState.LockedRetracted || g==LandingGear.GearState.Retracting?1:0;
            // The lever stands where the ramp is going to or has gone: aft as soon as it leaves its seat.
            want[(int)Channel.Ramp]=ramp && rampFull!=0f && Quaternion.Angle(Quaternion.identity,ramp.localRotation)>.01f*Mathf.Abs(rampFull)?1:0;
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
