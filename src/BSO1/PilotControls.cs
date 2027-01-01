using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BSO1
{
    /// <summary>
    /// Moves the cockpit levers from the real inputs of this aircraft while its own player sits in the cockpit view, and lights the bay and
    /// radar fin lamps of the weapon strip. Pictures only: nothing here writes a control value or moves a collider. The nodes are the rows of
    /// the art rig (Source/Art/cabin_rig.py) that the cockpit owns. Clock, warning lamps and gear lamps are driven by StandbyInstruments.
    /// </summary>
    public sealed class PilotControls : MonoBehaviour
    {
        enum Channel { Pitch, Roll, Yaw, Power0, Power1, Power2, Power3, Flaps, GearUp, Brake, Count }
        static readonly string[] Rows={"BSO1StickL","BSO1StickR","BSO1StickRollL","BSO1StickRollR","BSO1PedalL0","BSO1PedalL1","BSO1PedalR0","BSO1PedalR1",
            "BSO1Power0","BSO1Power1","BSO1Power2","BSO1Power3","BSO1Flap","BSO1Gear","BSO1Brake"};
        static readonly Channel[] Drive={Channel.Pitch,Channel.Pitch,Channel.Roll,Channel.Roll,Channel.Yaw,Channel.Yaw,Channel.Yaw,Channel.Yaw,
            Channel.Power0,Channel.Power1,Channel.Power2,Channel.Power3,Channel.Flaps,Channel.GearUp,Channel.Brake};
        static readonly float[] Pace={8f,8f,6f,3f,3f,3f,3f,1.6f,2.5f,2.5f};  // travel per second of each channel
        // Lit lenses that rest behind the dark ones and slide out at 1: one for each bay, then the radar fin.
        static readonly string[] LampRows={"BSO1LampBayA","BSO1LampBayB","BSO1LampBayC","BSO1LampRadar"};
        const float DoorAjar=.02f;                          // share of the door travel from which a bay counts as open

        public Transform[] nodes,lamps;
        public float[] rest,full;
        public int[] channel;
        public Vector3[] slides;
        public UnitPart cockpit;
        readonly float[] want=new float[(int)Channel.Count],now=new float[(int)Channel.Count],shown=new float[(int)Channel.Count];
        readonly RigRow[] lampRows=new RigRow[LampRows.Length];
        readonly bool[] lit=new bool[LampRows.Length];
        Aircraft aircraft;
        HighLiftDevice[] flaps;
        Spoilers spoilers;
        EngineVisuals[] engines=Array.Empty<EngineVisuals>();       // from the left wing tip
        float throttle;
        bool observed,started;

        internal static void Install(Aircraft a,UnitPart owner)
        {
            var c=a.gameObject.AddComponent<PilotControls>();
            c.cockpit=owner;
            var nodes=new List<Transform>();var rest=new List<float>();var full=new List<float>();var channel=new List<int>();
            var built=new Dictionary<string,Transform>();
            foreach(var t in owner.GetComponentsInChildren<Transform>(true))built[t.name]=t;
            // Another builder may already have made a node of the rig.
            Transform Node(RigRow row)
            {
                if(!built.TryGetValue(row.name,out var node))
                    built[row.name]=node=RigFrames.Build(a.transform,row.parent==null?owner.transform:built[row.parent],row.name);
                return node;
            }
            string missing="";
            for(int i=0;i<Rows.Length;i++)
            {
                if(!Rigging.IsRow(Rows[i])){missing+=" "+Rows[i];continue;}
                var row=RigFrames.Row(Rows[i]);
                nodes.Add(Node(row));rest.Add(row.rest);full.Add(row.full);channel.Add((int)Drive[i]);
            }
            c.lamps=new Transform[LampRows.Length];c.slides=new Vector3[LampRows.Length];
            for(int i=0;i<LampRows.Length;i++)
            {
                if(!Rigging.IsRow(LampRows[i])){missing+=" "+LampRows[i];continue;}
                c.lamps[i]=Node(RigFrames.Row(LampRows[i]));c.slides[i]=RigFrames.Slide(a.transform,c.lamps[i],LampRows[i]);
            }
            if(missing!="")Debug.LogWarning("[BSO1] cockpit levers or lamps without a rig row:"+missing);
            c.nodes=nodes.ToArray();c.rest=rest.ToArray();c.full=full.ToArray();c.channel=channel.ToArray();
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            spoilers=GetComponent<Spoilers>();
            engines=GetComponentsInChildren<EngineVisuals>(true).OrderBy(e=>e.number).ToArray();
            flaps=GetComponentsInChildren<HighLiftDevice>(true).Where(h=>h.name.StartsWith("flap",StringComparison.Ordinal)).ToArray();
            for(int i=0;i<LampRows.Length;i++)if(lamps!=null && lamps[i])lampRows[i]=RigFrames.Row(LampRows[i]);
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
            for(int i=0;i<4;i++)want[(int)Channel.Power0+i]=i<engines.Length && EngineVisuals.Answers(engines[i])?throttle:0;
            float down=0;
            foreach(var f in flaps)if(f)down=Mathf.Max(down,Displays.Extension(f));
            want[(int)Channel.Flaps]=Mathf.Clamp01(down);
            // The speedbrake lever moves with the panels. Panels raised for roll do not count.
            want[(int)Channel.Brake]=spoilers?Mathf.Clamp01(Mathf.Min(spoilers.Left,spoilers.Right)/Spoilers.DumpTravel):0;
            var g=aircraft.gearState;
            want[(int)Channel.GearUp]=g==LandingGear.GearState.LockedRetracted || g==LandingGear.GearState.Retracting?1:0;
            for(int i=0;i<now.Length;i++)now[i]=started?Mathf.MoveTowards(now[i],want[i],Pace[i]*Time.deltaTime):want[i];
            for(int i=0;i<nodes.Length;i++)
            {
                int c=channel[i];
                if(started && now[c]==shown[c] || !nodes[i])continue;
                nodes[i].localRotation=Quaternion.Euler(rest[i]+full[i]*now[c],0,0);
            }
            Array.Copy(now,shown,now.Length);
            for(int i=0;i<LampRows.Length;i++)
            {
                if(lampRows[i]==null || !lamps[i])continue;
                bool on=i<StoreBay.Count?StoreBay.Openness(aircraft,i)>DoorAjar:Radiates();
                if(started && on==lit[i])continue;
                lit[i]=on;RigFrames.Set(lamps[i],lampRows[i],slides[i],on?1:0);
            }
            started=true;
        }

        /// <summary>The radar fin is mounted, whole and switched on.</summary>
        bool Radiates()
        {
            var set=aircraft.radar;
            return set && set.activated && RadarFin.Fitted(aircraft) && RadarFin.Alive(aircraft);
        }
    }
}
