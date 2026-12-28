using HarmonyLib;
using UnityEngine;

namespace B36M
{
    // B-36M game balance only. Each instance owns the two native engine
    // groups. Never alter shared settings, the airframe mass, or velocity.
    [DisallowMultipleComponent]
    public sealed class TakeoffPower : MonoBehaviour
    {
        [SerializeField] Aircraft plane;
        [SerializeField] Turbojet left,right;
        [SerializeField] float normal,flow;
        static readonly AccessTools.FieldRef<Turbojet,float> Fuel=
            AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMax");
        float next,weight,extra;

        internal static void Install(Aircraft a,Turbojet l,Turbojet r,float rating)
        {
            var power=a.gameObject.AddComponent<TakeoffPower>();
            power.plane=a; power.left=l; power.right=r;
            power.normal=rating; power.flow=Fuel(l);
        }

        void Apply(Turbojet engine,float scale)
        {
            if(!engine)return;
            engine.maxThrust=normal*scale;
            Fuel(engine)=flow*scale;
        }

        void FixedUpdate()
        {
            if(!plane || !plane.LocalSim || plane.partLookup==null)return;
            if(Time.time>=next)
            {
                next=Time.time+.25f;
                weight=Mathf.InverseLerp(180000f,384000f,plane.GetMass());
            }
            var input=plane.GetInputs();
            float demand=input==null || !plane.Ignition?0:Mathf.InverseLerp(.80f,.99f,input.throttle);
            float speed=1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(141f,182f,plane.speed));
            // Keep a long roll on the heavy preset. The late part of the
            // power curve preserves the initial climb. Use the game's own
            // density signal for elevated strips, with no map or base check.
            float late=Mathf.SmoothStep(0,1,Mathf.InverseLerp(82f,96f,plane.speed));
            float thin=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.22f,1.12f,plane.airDensity));
            // Offset the loss of power at altitude during rotation and climb
            // only. Applying this on the initial roll made Crosswind too short.
            float climb=Mathf.SmoothStep(0,1,Mathf.InverseLerp(88f,100f,plane.speed));
            float target=(1.35f+.90f*late+.78f*thin*climb)*weight*speed*demand;
            if(extra==0 && target==0)return;
            extra=Mathf.MoveTowards(extra,target,Time.fixedDeltaTime*.85f);
            Apply(left,1f+extra); Apply(right,1f+extra);
        }

        void OnDisable()
        {
            if(extra==0)return;
            Apply(left,1f); Apply(right,1f);
            extra=weight=next=0;
        }
    }
}
