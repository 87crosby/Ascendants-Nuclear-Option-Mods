namespace B47M
{
    using UnityEngine;

    internal static class StoreBay
    {
        internal static void Install(Aircraft a,UnitPart owner)
        {
            foreach(int d in new[]{-1,1})
            {
                var hinge=new GameObject("B47M_Bay_"+(d<0?"L":"R")).transform;
                hinge.SetParent(owner.transform,false);
                hinge.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(d*1.16f,-.665f,1.55f)),a.transform.rotation);
                var door=hinge.gameObject.AddComponent<BayDoor>();
                Fields.Set(door,"hingeAngle",d*98f);
                Fields.Set(door,"openSpeed",2.40f);
                Fields.Set(door,"closeSpeed",1.55f);
            }
        }
        internal static BayDoor[] Doors(UnitPart owner)
        {
            return new[]{
                owner.transform.Find("B47M_Bay_L").GetComponent<BayDoor>(),
                owner.transform.Find("B47M_Bay_R").GetComponent<BayDoor>()
            };
        }
    }
}
