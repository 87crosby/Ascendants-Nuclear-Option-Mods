using UnityEngine;

namespace F15EX
{
    /// <summary>
    /// Lamps of the cockpit: the warning pair and the three gear lights (rig rows F15EXLamp*). A lit lens rests behind the dark one and slides
    /// out at 1. Pictures only. Both seats have all five, the rear ones in rows with "Aft" at the end. The warning lamps follow the readings of the displays, so both always tell the same story.
    /// Also sets the legend backlight by the hour. The standby flight data are a face of the glass (ScreenStby).
    /// </summary>
    public sealed class StandbyInstruments : MonoBehaviour
    {
        // The first two are the low bits of Displays.Lamps, then the gear. Fire, low altitude and load limit are texts on the strip.
        const int Each=5;
        static readonly string[] Rows={"F15EXLampWarn","F15EXLampCaut","F15EXLampGearL","F15EXLampGearN","F15EXLampGearR",
            "F15EXLampWarnAft","F15EXLampCautAft","F15EXLampGearLAft","F15EXLampGearNAft","F15EXLampGearRAft"};
        const int GearL=2;
        public Transform[] nodes;                               // null = the art has no such lamp, said once in the log
        public Vector3[] slides;
        public UnitPart cockpit;
        readonly RigRow[] rows=new RigRow[Rows.Length];
        readonly float[] shown=new float[Rows.Length];
        readonly GearLeg[] legs=new GearLeg[3];                 // left, nose, right
        Displays glass;
        Weathering finish;

        internal static void Install(Aircraft a,UnitPart owner)
        {
            var c=a.gameObject.AddComponent<StandbyInstruments>();
            c.cockpit=owner;c.nodes=new Transform[Rows.Length];c.slides=new Vector3[Rows.Length];
            for(int i=0;i<Rows.Length;i++)
            {
                if(!Rigging.IsRow(Rows[i])){Log.Error("cockpit lamp without a rig row: "+Rows[i]);continue;}
                c.nodes[i]=Rigging.Node(Rows[i]);
                c.slides[i]=RigFrames.Slide(a.transform,c.nodes[i],Rows[i]);
            }
        }

        void Awake()
        {
            glass=GetComponent<Displays>();finish=GetComponent<Weathering>();
            for(int i=0;i<Rows.Length;i++){if(nodes[i])rows[i]=RigFrames.Row(Rows[i]);shown[i]=float.NaN;}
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
            var world=NetworkSceneSingleton<LevelInfo>.i;
            if(world && finish)finish.Backlight(Mathf.Repeat(world.timeOfDay,24));
            int lit=glass?glass.Lamps:0;
            bool power=cockpit.hitPoints>0;
            for(int seat=0;seat<Rows.Length;seat+=Each)
            {
                for(int i=0;i<GearL;i++)Show(seat+i,lit>>i&1);
                for(int i=0;i<3;i++)Show(seat+GearL+i,power && legs[i] && legs[i].enabled && legs[i].fraction==0?1:0);
            }
        }
        void Show(int i,float k)
        {
            if(k==shown[i] || !nodes[i])return;                 // NaN at the start: always shown
            shown[i]=k;RigFrames.Set(nodes[i],rows[i],slides[i],k);
        }
    }
}
