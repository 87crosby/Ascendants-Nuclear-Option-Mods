using System.Collections.Generic;
using UnityEngine;

namespace AH64E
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
        }
        readonly List<Pair> pairs = new List<Pair>();
        int cursor;

        // Runs again each time the game splits the airframe for a near camera. The list stays, because it knows which pairs
        // are switched off. A pair the game has reset meanwhile is switched off again.
        internal void Bind()
        {
            foreach(var pair in pairs) Refresh(pair);
            if(pairs.Count>0) return;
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
            int count=Mathf.Min(12,pairs.Count);
            for(int i=0;i<count;i++)
            {
                Refresh(pairs[cursor]);
                cursor=(cursor+1)%pairs.Count;
            }
        }
    }
}
