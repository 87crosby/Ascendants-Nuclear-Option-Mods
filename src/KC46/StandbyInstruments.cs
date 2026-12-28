using System;
using System.Collections.Generic;
using UnityEngine;

namespace KC46
{
    /// <summary>
    /// Mechanical instruments and lamps of the front panel: compass card, clock, warning, caution and fire lamps and the three
    /// gear greens. Rows of Source/Art/cabin_rig.py. The standby horizon of this type is a display (ScreenSys, Page.Standby). A lit lens rests behind the dark one and slides out at 1.
    /// Pictures only. The lamps follow the readings of the displays, so both always tell the same story.
    /// </summary>
    public sealed class StandbyInstruments : MonoBehaviour
    {
        // Order of the nodes. The lamps from Warn on have the bit order of Displays.Lamps, then the gear.
        static readonly string[] Rows={"KC46StbyRoll","KC46StbyPitch","KC46Compass","KC46ClockH","KC46ClockM",
            "KC46LampWarn","KC46LampCaut","KC46LampFire","KC46LampLowAlt","KC46LampGLim","KC46LampGearL","KC46LampGearN","KC46LampGearR"};
        // Rows of the sister aircraft that this panel does not have. They keep their numbers: Displays.Lamps and the in-game check count on them.
        static readonly HashSet<string> Absent=new HashSet<string>{"KC46StbyRoll","KC46StbyPitch","KC46LampLowAlt","KC46LampGLim"};
        const int Roll=0,Pitch=1,Compass=2,Hour=3,Minute=4,Warn=5,GearL=10,Count=13;
        public Transform[] nodes;
        public Vector3[] slides;
        public UnitPart cockpit;
        readonly RigRow[] rows=new RigRow[Count];
        readonly float[] shown=new float[Count];
        readonly GearLeg[] legs=new GearLeg[3];                 // left, nose, right
        Aircraft aircraft;
        Displays glass;
        Weathering finish;

        internal static void Install(Aircraft a,UnitPart owner)
        {
            var built=new Dictionary<string,Transform>();
            foreach(var t in owner.GetComponentsInChildren<Transform>(true))built[t.name]=t;
            var c=a.gameObject.AddComponent<StandbyInstruments>();
            c.cockpit=owner;c.nodes=new Transform[Count];c.slides=new Vector3[Count];
            string missing="";
            for(int i=0;i<Count;i++)
            {
                if(!Rigging.IsRow(Rows[i])){if(!Absent.Contains(Rows[i]))missing+=" "+Rows[i];continue;}
                var row=RigFrames.Row(Rows[i]);
                if(!built.TryGetValue(row.name,out var node))
                    built[row.name]=node=RigFrames.Build(a.transform,row.parent==null?owner.transform:built[row.parent],row.name);
                c.nodes[i]=node;c.slides[i]=RigFrames.Slide(a.transform,node,row.name);
            }
            if(missing!="")Rigging.Log("standby rows not in the rig:"+missing);
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            glass=GetComponent<Displays>();finish=GetComponent<Weathering>();
            for(int i=0;i<Count;i++){if(nodes[i])rows[i]=RigFrames.Row(Rows[i]);shown[i]=float.NaN;}
            foreach(var leg in GetComponentsInChildren<GearLeg>(true))
            {
                if(!leg.gear)continue;
                float x=transform.InverseTransformPoint(leg.gear.transform.position).x;
                legs[Mathf.Abs(x)<.5f?1:x<0?0:2]=leg;
            }
        }

        void LateUpdate()
        {
            if(!cockpit || cockpit.IsDetached())return;
            var eye=Camera.main;
            if(!eye || (eye.transform.position-cockpit.transform.position).sqrMagnitude>400)return;
            var frame=cockpit.transform;
            float sx=frame.right.y,sy=frame.up.y;
            if(sx*sx+sy*sy>.0004f)Show(Roll,Mathf.Atan2(-sx,sy)/Mathf.PI,.0005f);        // + right wing down; no bank when pointing straight up
            Show(Pitch,Mathf.Asin(Mathf.Clamp(frame.forward.y,-1,1))/(Mathf.PI*.5f),.001f);
            Show(Compass,frame.eulerAngles.y/360,.0002f);
            var world=NetworkSceneSingleton<LevelInfo>.i;
            if(world)
            {
                float t=Mathf.Repeat(world.timeOfDay,24);
                if(finish)finish.Backlight(t);
                Show(Hour,Mathf.Repeat(t,12)/12,.0001f);Show(Minute,Mathf.Repeat(t,1),.0005f);
            }
            int lit=glass?glass.Lamps:0;
            for(int i=Warn;i<GearL;i++)Show(i,lit>>(i-Warn)&1,.5f);
            bool power=cockpit.hitPoints>0;
            for(int i=0;i<3;i++)Show(GearL+i,power && legs[i] && legs[i].enabled && legs[i].fraction==0?1:0,.5f);
        }
        void Show(int i,float k,float step)
        {
            if(Mathf.Abs(k-shown[i])<step || !nodes[i])return;      // NaN at the start: always shown
            shown[i]=k;RigFrames.Set(nodes[i],rows[i],slides[i],k);
        }
    }
}
