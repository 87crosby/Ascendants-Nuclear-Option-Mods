using System;
using System.Collections.Generic;
using UnityEngine;

namespace C17
{
    /// <summary>
    /// Moves the cockpit levers from the real inputs of this aircraft while its own player sits in the cockpit view. Pictures only: nothing
    /// here writes a control value or moves a collider. The levers are the rows of the art rig (Source/Art/cabin_rig.py) that the cockpit
    /// owns. Compass, clock and lamps are driven by StandbyInstruments.
    /// </summary>
    public sealed class PilotControls : MonoBehaviour
    {
        enum Channel { Pitch, Roll, Yaw, Power0, Power1, Power2, Power3, Flaps, GearUp, Brake, Ramp }
        static readonly string[] Rows={"C17StickL","C17StickR","C17StickRollL","C17StickRollR","C17PedalL0","C17PedalL1","C17PedalR0","C17PedalR1",
            "C17Power0","C17Power1","C17Power2","C17Power3","C17Flap","C17Gear","C17Brake","C17Ramp"};
        static readonly Channel[] Drive={Channel.Pitch,Channel.Pitch,Channel.Roll,Channel.Roll,Channel.Yaw,Channel.Yaw,Channel.Yaw,Channel.Yaw,
            Channel.Power0,Channel.Power1,Channel.Power2,Channel.Power3,Channel.Flaps,Channel.GearUp,Channel.Brake,Channel.Ramp};
        static readonly float[] Pace={8f,8f,6f,3f,3f,3f,3f,1.6f,2.5f,2.5f,2.5f};  // travel per second of each channel

        public Transform[] nodes;
        public float[] full;
        public int[] channel;
        public UnitPart cockpit;
        readonly float[] want=new float[11],now=new float[11],shown=new float[11];
        Aircraft aircraft;
        HighLiftDevice[] flaps;
        Spoilers spoilers;
        RampDoor ramp;
        EngineVisuals[] engines=Array.Empty<EngineVisuals>();       // from the left wing tip
        float throttle;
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
            if(missing!="")Debug.LogWarning("[C17] cockpit levers without a rig row:"+missing);
            c.nodes=nodes.ToArray();c.full=full.ToArray();c.channel=channel.ToArray();
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            spoilers=GetComponent<Spoilers>();
            ramp=GetComponent<RampDoor>();
            var reversers=GetComponent<Reversers>();
            if(reversers && reversers.engines!=null)engines=reversers.engines;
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
            throttle=Mathf.Clamp01(commands.throttle);
            observed=true;
        }

        void LateUpdate()
        {
            if(!observed || !cockpit || cockpit.IsDetached())return;
            if(!Displays.InView(aircraft)){started=false;return;}       // the next look starts with every lever in its place
            // The game has one throttle for all engines. An engine that is out for good is commanded to a stop: its lever goes back to idle.
            for(int i=0;i<4;i++)want[(int)Channel.Power0+i]=i<engines.Length && Reversers.Answers(engines[i])?throttle:0;
            float down=0;
            foreach(var f in flaps)if(f)down=Mathf.Max(down,Displays.Extension(f));
            want[(int)Channel.Flaps]=Mathf.Clamp01(down);
            // The speedbrake lever moves with the panels, as the automatic spoilers of the type do it. Panels raised for roll do not count.
            want[(int)Channel.Brake]=spoilers?Mathf.Clamp01(Mathf.Min(spoilers.Left,spoilers.Right)/Spoilers.DumpTravel):0;
            var g=aircraft.gearState;
            want[(int)Channel.GearUp]=g==LandingGear.GearState.LockedRetracted || g==LandingGear.GearState.Retracting?1:0;
            // 0 shut, 1 level, 2 on the ground (Rig.RampGround under level). A lost ramp leaves the lever where it was.
            if(ramp && !ramp.Lost)want[(int)Channel.Ramp]=ramp.RampShare*(1+Mathf.Clamp01(ramp.Down/Rig.RampGround));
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
