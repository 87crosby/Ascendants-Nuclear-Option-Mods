using System.Linq;
using UnityEngine;
namespace HC87
{
    // Native contact and suspension stay at each main leg. A level truck
    // carries three axle groups, all driven by the same native wheel phase.
    [DefaultExecutionOrder(100)]
    public sealed class Bogie : MonoBehaviour
    {
        public Transform carrier, truck, forward, middle, rear, original, axle;
        public Transform[] fold;
        public const float Fold = 154f;
        internal static void Install(Aircraft aircraft,string side)
        {
            var parts=aircraft.GetComponentsInChildren<Transform>(true);
            var shaft=parts.First(t=>t.name=="gear_"+side+"_unsprung");
            var original=parts.First(t=>t.name=="wheel_"+side);
            var rig=shaft.gameObject.AddComponent<Bogie>();
            rig.carrier=parts.First(t=>t.name=="gearbay_"+side);
            rig.original=original;
            rig.axle=original.parent;
            var root=aircraft.transform;
            Transform Mount(string name,Transform parent,float offset)
            {
                var t=new GameObject("HC87_"+name).transform;
                t.gameObject.layer=parent.gameObject.layer;
                t.SetParent(parent,false);
                t.SetPositionAndRotation(original.position+root.forward*offset,root.rotation);
                return t;
            }
            rig.truck=Mount("Truck_"+side,shaft,0);
            rig.forward=Mount("Wheel_"+side+"0",rig.truck,1.52f);
            rig.middle=Mount("Wheel_"+side+"1",rig.truck,0);
            rig.rear=Mount("Wheel_"+side+"2",rig.truck,-1.52f);
            // A full-width leaf would reach through the pavement on a
            // compressed leg. Fold each leaf back against its outboard half.
            rig.fold=new Transform[4];
            for(int j=0;j<rig.fold.Length;++j)
            {
                int d=j%2==0?-1:1;
                string key=(j>=2?"Well_":"")+side+(d<0?"_L":"_R");
                var door=parts.First(t=>t.name=="HC87_Door_"+key);
                var inner=new GameObject("HC87_Fold_"+key).transform;
                inner.gameObject.layer=door.gameObject.layer;
                inner.SetParent(door,false);
                inner.localPosition=Vector3.left*(d*.865f);
                inner.localRotation=Quaternion.Euler(0,0,j<2?d*Fold:0f);
                rig.fold[j]=inner;
            }
        }
        void LateUpdate()
        {
            if(!carrier || !original || !axle || !truck)return;
            truck.rotation=carrier.rotation;
            var spin=Quaternion.Inverse(axle.rotation)*original.rotation;
            forward.localRotation=middle.localRotation=rear.localRotation=spin;
            for(int i=0;i<fold.Length;++i)
            {
                var inner=fold[i];
                if(!inner || !inner.parent)continue;
                var angle=Mathf.DeltaAngle(0f,inner.parent.localEulerAngles.z);
                inner.localRotation=Quaternion.Euler(0,0,angle*(Fold/94f));
            }
        }
    }
}
