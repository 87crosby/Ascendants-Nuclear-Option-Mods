using UnityEngine;

namespace B58
{
    /// <summary>
    /// Lamps of the cockpit: the warning pair and the three gear lights (rig rows B58Lamp*). A lit lens rests behind the dark one and slides
    /// out at 1. Pictures only. Only the pilot has them. The warning lamps follow the readings of the displays, so both always tell the same story.
    /// Also sets the legend backlight by the hour. The standby flight data are a face of the glass (ScreenStby).
    /// </summary>
    public sealed class StandbyInstruments : MonoBehaviour
    {
        // The first two are the low bits of Displays.Lamps, then the gear, then the engines on fire. Low altitude and load limit are texts on the strip.
        static readonly string[] Rows={"B58LampWarn","B58LampCaut","B58LampGearL","B58LampGearN","B58LampGearR","B58LampFire1","B58LampFire2","B58LampFire3","B58LampFire4"};
        const int GearL=2,Fire=5;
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
                if(!Rigging.IsRow(Rows[i]))
                {
                    // The fire lights were painted without a lit lens at first. The cockpit works without them: the fire stands on every page.
                    if(i<Fire)Log.Error("cockpit lamp without a rig row: "+Rows[i]);else Log.Info("fire light without a lit lens in the art: "+Rows[i]);
                    continue;
                }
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
            for(int i=0;i<GearL;i++)Show(i,lit>>i&1);
            for(int i=0;i<3;i++)Show(GearL+i,power && legs[i] && legs[i].enabled && legs[i].fraction==0?1:0);
            int fire=power && glass?glass.Alight:0;
            for(int i=Fire;i<Rows.Length;i++)Show(i,fire>>(i-Fire)&1);
        }
        void Show(int i,float k)
        {
            if(k==shown[i] || !nodes[i])return;                 // NaN at the start: always shown
            shown[i]=k;RigFrames.Set(nodes[i],rows[i],slides[i],k);
        }
    }
}
