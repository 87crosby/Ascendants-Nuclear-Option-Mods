using System.Collections.Generic;
using UnityEngine;

namespace B36M
{
    // One set of visual shafts on each side. Keep independent bearings for the
    // three pusher hubs and the two sets of fan and turbine blades in a pod.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public Transform[] shafts;
        public UnitPart[] owners;
        public PropDrive[] drives;
        [SerializeField] PropBlur[] blur;
        public Turbojet jets;
        public int hand;
        readonly float[] rpm=new float[7];

        internal static void Install(Aircraft a,Dictionary<string,UnitPart> parts,string side)
        {
            var fx=a.gameObject.AddComponent<EngineVisuals>();
            fx.hand=side=="L"?-1:1;
            fx.shafts=new Transform[7];fx.owners=new UnitPart[7];fx.drives=new PropDrive[3];
            fx.blur=new PropBlur[3];
            fx.jets=parts["engine_"+side].GetComponent<Turbojet>();
            void Shaft(int i,string key,string label,float x,float station,float h)
            {
                var part=parts[key+side];
                var node=new GameObject("B36M_"+label+"_"+side).transform;
                node.gameObject.layer=part.gameObject.layer;
                node.SetParent(part.transform,false);
                node.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(x*fx.hand,h,22f-station)),a.transform.rotation);
                fx.shafts[i]=node;
                fx.owners[i]=part;
                if(i<3)
                {
                    fx.drives[i]=part.GetComponent<PropDrive>();
                    fx.blur[i]=node.gameObject.AddComponent<PropBlur>();
                }
            }
            Shaft(0,"intake_","Prop1",7.9f,28.55f,.47f);
            Shaft(1,"nozzle_","Prop2",13.95f,28.85f,.55f);
            Shaft(2,"gearbay_","Prop3",20f,29.14f,.66f);
            Shaft(3,"engine_","Fan1",25.14f,20.98f,-1.24f);
            Shaft(4,"engine_","Fan2",26.46f,20.98f,-1.24f);
            Shaft(5,"engine_","Turbine1",25.14f,22.95f,-1.24f);
            Shaft(6,"engine_","Turbine2",26.46f,22.95f,-1.24f);
        }
        void LateUpdate()
        {
            float dt=Time.deltaTime;
            if(dt<=0)return;
            for(int i=0;i<7;i++)
            {
                if(!shafts[i])continue;
                var part=owners[i];
                float target=0;
                bool intact=part && !part.IsDetached() && part.hitPoints>0;
                if(intact)
                    target=i<3?(drives[i]?drives[i].GetRPMRatio():0):(jets?jets.GetRPMRatio():0);
                // Live prop governors already spool smoothly, including a running air start.
                // A lost nacelle coasts to a stop independently of the other five.
                rpm[i]=i<3 && intact ? Mathf.Clamp01(target) :
                    Mathf.MoveTowards(rpm[i],Mathf.Clamp01(target),dt*(target>rpm[i]?1.5f:.32f));
                if(i<3 && blur[i])blur[i].SetSpeed(rpm[i]*Time.timeScale);
                // Limit angular step below half a blade spacing at low frame rates.
                float step=i<3?Mathf.Min(6f*PropDrive.MaxRpm*dt*rpm[i],43f):Mathf.Min(385f*dt,5f)*rpm[i];
                shafts[i].Rotate(0,0,step*(i<3?-hand:hand),Space.Self);
            }
        }
    }
}
