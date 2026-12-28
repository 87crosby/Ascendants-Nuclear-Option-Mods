using System.Collections.Generic;
using UnityEngine;
namespace J10C
{
    public sealed class Rotor:MonoBehaviour
    {
        public Turbojet engine;
        public JetNozzle nozzle;
        public Transform fan,turbine,iris;
        float rotationRate;
        internal static void Install(Aircraft a,Dictionary<string,UnitPart> parts)
        {
            var r=a.gameObject.AddComponent<Rotor>();
            r.engine=a.GetComponent<Turbojet>();
            r.nozzle=parts["tail"].GetComponentInChildren<JetNozzle>(true);
            Transform Pivot(string key,string label,float station)
            {
                var t=new GameObject("J10C_"+label).transform;
                t.SetParent(parts[key].transform,false);
                t.SetPositionAndRotation(a.transform.TransformPoint(0,0,9.55f-station),a.transform.rotation);
                return t;
            }
            r.fan=Pivot("J10C","Fan",9.8f);
            r.turbine=Pivot("J10C","Turbine",13.28f);
            r.iris=Pivot("tail","Iris",16.26f);
        }
        void LateUpdate()
        {
            float dt=Time.deltaTime;
            if(!fan||!engine)return;
            rotationRate=Mathf.MoveTowards(rotationRate,Mathf.Clamp01(engine.GetRPMRatio()),dt*.86f);
            float delta=Mathf.Min(305f*dt,5f)*rotationRate;
            fan.Rotate(0,0,delta,Space.Self);
            if(turbine)turbine.Rotate(0,0,delta*.91f,Space.Self);
            if(!nozzle||!iris)return;
            float glow=Mathf.Clamp01(nozzle.GetTotalThrust()/Mathf.Max(1,nozzle.GetMaxThrust()));
            float target=1.015f-.056f*Mathf.Clamp01(engine.GetSpoolPercentage())+.066f*glow;
            float radius=Mathf.MoveTowards(iris.localScale.x,target,dt*.17f);
            iris.localScale=new Vector3(radius,radius,1f);
        }
    }
}
