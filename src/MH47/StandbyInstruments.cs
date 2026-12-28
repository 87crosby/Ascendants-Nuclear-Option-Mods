using UnityEngine;

namespace MH47
{
    /// <summary>
    /// Lamps of the cockpit: the warning pair before both pilots, the lights in the two fire handles and the hook light (rig rows MH47Lamp*). A lit
    /// lens rests behind the dark one and slides out at 1. Pictures only. They follow the readings of the displays, so both always tell the same
    /// story. Also sets the legend backlight by the hour. The standby flight data are a face of the glass (ScreenStby).
    /// </summary>
    public sealed class StandbyInstruments : MonoBehaviour
    {
        static readonly string[] Rows={"MH47LampWarn","MH47LampCaut","MH47LampFire1","MH47LampFire2","MH47LampHook"};      // bits of Displays.Lamps
        public Transform[] nodes;                               // null = the art has no such lamp, said once in the log
        public Vector3[] slides;
        public UnitPart cockpit;
        readonly RigRow[] rows=new RigRow[Rows.Length];
        readonly float[] shown=new float[Rows.Length];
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
        }

        void LateUpdate()
        {
            if(!cockpit || cockpit.IsDetached())return;
            var eye=Camera.main;
            if(!eye || (eye.transform.position-cockpit.transform.position).sqrMagnitude>400)return;
            var world=NetworkSceneSingleton<LevelInfo>.i;
            if(world && finish)finish.Backlight(Mathf.Repeat(world.timeOfDay,24));
            int lit=glass?glass.Lamps:0;
            for(int i=0;i<Rows.Length;i++)Show(i,lit>>i&1);
        }
        void Show(int i,float k)
        {
            if(k==shown[i] || !nodes[i])return;                 // NaN at the start: always shown
            shown[i]=k;RigFrames.Set(nodes[i],rows[i],slides[i],k);
        }
    }
}
