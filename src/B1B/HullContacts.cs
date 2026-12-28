using System.Collections.Generic;
using UnityEngine;

namespace B1B
{
    // Runs after the landing gear, so a leg that breaks in this step is dealt with before PhysX sees it.
    [DefaultExecutionOrder(50)]
    public sealed class HullContacts : MonoBehaviour
    {
        public Collider[] shapes;
        public UnitPart[] owners;
        public LandingGear[] legs;
        public Collider[] legShapes;
        // A broken leg becomes a body of its own while its box still stands inside the belly. It must never touch this
        // aircraft again, its own carrier included. The game deletes it after 20 s.
        readonly List<Collider> loose = new List<Collider>();
        readonly List<int> steps = new List<int>();

        void Awake() { foreach (var leg in legs) if (leg) leg.onGearBreak += Broken; }
        void OnDestroy() { foreach (var leg in legs) if (leg) leg.onGearBreak -= Broken; }
        void Broken(LandingGear leg)
        {
            var box = legShapes[System.Array.IndexOf(legs, leg)];
            if (!box) return;
            box.enabled = true;                         // the game does the same a few lines later; a disabled collider ignores nothing
            Release(box);
            loose.Add(box); steps.Add(3);               // again once the leg has its own body
        }
        void Release(Collider box)
        {
            foreach (var shape in shapes)
                if (shape && shape != box && shape.enabled && shape.gameObject.activeInHierarchy) Physics.IgnoreCollision(box, shape);
        }

        sealed class Pair
        {
            public Collider a,b;
            public UnitPart partA,partB;
            public bool applied;
        }
        readonly List<Pair> pairs = new List<Pair>();
        int cursor;
        internal void Bind()
        {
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
            for (int i = loose.Count - 1; i >= 0; i--)
            {
                if (loose[i]) Release(loose[i]);
                if (loose[i] && --steps[i] > 0) continue;
                loose.RemoveAt(i); steps.RemoveAt(i);
            }
            if(pairs.Count==0)return;
            int count=Mathf.Min(12,pairs.Count);
            for(int i=0;i<count;i++)
            {
                Refresh(pairs[cursor]);
                cursor=(cursor+1)%pairs.Count;
            }
        }
    }
}
