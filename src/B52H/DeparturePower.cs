using UnityEngine;

namespace B52H
{
    // Game balance for the heavy end of the 0.2.0 menu. The native Turbojets
    // still control spool, damage, altitude loss, fuel burn and all propulsion.
    // On lighter aircraft the original engine values remain untouched.
    public sealed class DeparturePower : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbojet[] engines;
        public float normal;
        float request, current, lastApplied, nextCheck;
        const float ExtraRating=.65f;
        const float NormalFlow=1.31f;
        static float Ramp(float a,float b,float x)
        {
            return Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(a,b,x));
        }

        void FixedUpdate()
        {
            if (!aircraft || !aircraft.rb || !aircraft.LocalSim || aircraft.disabled)
            {
                ResetRating();
                return;
            }
            if (Time.time>=nextCheck)
            {
                nextCheck=Time.time+.10f;
                request=0;
                if (aircraft.gearState==LandingGear.GearState.LockedExtended)
                {
                    var input=aircraft.GetInputs();
                    if (input!=null && input.throttle>.88f)
                    {
                        float speed=aircraft.rb.velocity.magnitude;
                        request=Ramp(.88f,.995f,input.throttle)*Ramp(185000f,230000f,aircraft.GetMass())*
                            (1f-Ramp(135f,170f,speed));
                    }
                }
            }
            // Smooth both engagement and the transition back to climb power.
            current=Mathf.MoveTowards(current,request,Time.fixedDeltaTime*(request>current?.6f:.18f));
            Apply(current);
        }

        void Apply(float setting)
        {
            if (setting==lastApplied || (setting>0f && setting<1f && Mathf.Abs(setting-lastApplied)<.01f))return;
            lastApplied=setting;
            float factor=1f+ExtraRating*setting;
            foreach (var jet in engines)
            {
                if (!jet)continue;
                jet.maxThrust=normal*factor;
                Fields.Set(jet,"fuelConsumptionMax",NormalFlow*factor);
            }
        }

        void ResetRating()
        {
            request=current=nextCheck=0f;
            Apply(0f);
        }
        void OnDisable()=>ResetRating();
    }
}
