using System.Linq;
using UnityEngine;
namespace B36M
{
    // One native contact per main gear. The two visual axles stay fore and aft
    // during the fold, follow the sprung length and share the native wheel speed.
    public sealed class Bogie : MonoBehaviour
    {
        public Transform carrier, truck, forward, rear, original, axle;
        internal static void Install(Aircraft aircraft,string side)
        {
            var parts=aircraft.GetComponentsInChildren<Transform>(true);
            var shaft=parts.First(t=>t.name=="gear_"+side+"_unsprung");
            var original=parts.First(t=>t.name=="wheel_"+side);
            var rig=shaft.gameObject.AddComponent<Bogie>();
            rig.carrier=parts.First(t=>t.name=="wingRoot_"+side);
            rig.original=original;
            rig.axle=original.parent;
            var root=aircraft.transform;
            Transform Mount(string name,Transform parent,float offset)
            {
                var t=new GameObject("B36M_"+name).transform;
                t.SetParent(parent,false);
                t.SetPositionAndRotation(original.position+root.forward*offset,root.rotation);
                return t;
            }
            rig.truck=Mount("Truck_"+side,shaft,0);
            rig.forward=Mount("Wheel_"+side+"0",rig.truck,.845f);
            rig.rear=Mount("Wheel_"+side+"1",rig.truck,-.845f);
        }
        void LateUpdate()
        {
            if(!carrier || !original || !axle || !truck)return;
            truck.rotation=carrier.rotation;
            var spin=Quaternion.Inverse(axle.rotation)*original.rotation;
            forward.localRotation=rear.localRotation=spin;
        }
    }
}
