using System.Collections.Generic;
using UnityEngine;

namespace J36
{
    public sealed class HullContacts : MonoBehaviour
    {
        public Collider[] shapes;
        public UnitPart[] owners;

        sealed class Pair
        {
            public Collider a,b;
            public UnitPart partA,partB;
            public bool applied;
            public Transform attachment;
        }
        readonly List<Pair> pairs = new List<Pair>();
        int cursor, accessoryCursor;
        readonly List<Pair> fittings=new List<Pair>();

        // Equipment is instantiated after the prefab contacts have been baked.
        // While an accessory is attached inside this aircraft it must not collide
        // with other sections of the same aircraft. World contacts are unchanged.
        internal void RefreshEquipment()
        {
            var a=GetComponent<Aircraft>();
            if(!a || !a.weaponManager || a.weaponManager.hardpointSets.Length!=3)return;
            foreach(int index in new[]{0,1,2}) foreach(var station in a.weaponManager.hardpointSets[index].hardpoints)
            {
                if(!station.transform || !station.part)continue;
                foreach(var item in station.transform.GetComponentsInChildren<Collider>(true))
                {
                    if(!item || item.isTrigger || fittings.Exists(x=>x.a==item))continue;
                    for(int j=0;j<shapes.Length;j++)
                    {
                        if(!shapes[j] || !owners[j] || shapes[j]==item)continue;
                        var pair=new Pair{a=item,b=shapes[j],partA=station.part,partB=owners[j],attachment=station.transform};
                        Refresh(pair);
                        fittings.Add(pair);
                    }
                }
            }
        }

        internal void Bind()
        {
            RefreshEquipment();
            foreach(var fitting in fittings)Refresh(fitting);
            pairs.Clear();
            cursor=0;
            for(int i=0;i<shapes.Length;i++)
            {
                for(int j=i+1;j<shapes.Length;j++)
                {
                    if(!owners[i] || !owners[j] || owners[i]==owners[j]) continue;
                    var pair=new Pair {a=shapes[i],b=shapes[j],partA=owners[i],partB=owners[j]};
                    Refresh(pair);
                    pairs.Add(pair);
                }
            }
        }
        static void Refresh(Pair p)
        {
            if(!p.a || !p.b || !p.partA || !p.partB || !p.a.enabled || !p.b.enabled ||
                !p.a.gameObject.activeInHierarchy || !p.b.gameObject.activeInHierarchy) return;
            if(p.partA.IsDetached() || p.partB.IsDetached())
            {
                if(p.applied && !p.a.bounds.Intersects(p.b.bounds))
                {
                    Physics.IgnoreCollision(p.a,p.b,false);
                    p.applied=false;
                }
            }
            else if(!Physics.GetIgnoreCollision(p.a,p.b))
            {
                // While joined, shell sections belong to one physical airframe. The native
                // joints still carry load and break normally. World contacts stay enabled.
                Physics.IgnoreCollision(p.a,p.b);
                p.applied=true;
            }
        }
        void FixedUpdate()
        {
            // Initialization covers every pair. Amortize maintenance across
            // physics steps, as for the adjacent shell sections below.
            for(int n=0,limit=Mathf.Min(6,fittings.Count);n<limit && fittings.Count>0;n++)
            {
                int i=accessoryCursor++%fittings.Count;
                if(accessoryCursor>=fittings.Count)accessoryCursor=0;
                var p=fittings[i];
                if(!p.a || !p.b){fittings.RemoveAt(i);continue;}
                if(!p.attachment || !p.a.transform.IsChildOf(p.attachment))
                {
                    if(p.applied && p.a.enabled && p.b.enabled)Physics.IgnoreCollision(p.a,p.b,false);
                    fittings.RemoveAt(i);
                }
                else Refresh(p);
            }
            int count=Mathf.Min(12,pairs.Count);
            for(int i=0;i<count;i++)
            {
                Refresh(pairs[cursor]);
                cursor=(cursor+1)%pairs.Count;
            }
        }
    }
}
