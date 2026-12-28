using System.Collections.Generic;
using UnityEngine;
namespace HC87
{
    // Each aircraft owns only its own collider pairs. External contact and native
    // hit detection remain enabled even on overlapping internal subassemblies.
    [DefaultExecutionOrder(50)]
    public sealed class HullContacts : MonoBehaviour
    {
        public Collider[] shapes;
        public UnitPart[] owners;
        LandingGear[] legs;
        readonly List<Collider> loose = new List<Collider>();
        readonly List<int> steps = new List<int>();
        void Awake()
        {
            legs = GetComponentsInChildren<LandingGear>(true);
            foreach (var leg in legs) leg.onGearBreak += Broken;
        }
        void OnDestroy()
        {
            if (legs != null) foreach (var leg in legs) if (leg) leg.onGearBreak -= Broken;
        }
        void Broken(LandingGear leg)
        {
            // When the game makes a dropped truck solid, it starts inside the well.
            var box = Fields.Get<Collider>(leg, "gearCollider");
            if (!box) return;
            box.enabled = true;
            Release(box);
            loose.Add(box);
            steps.Add(3);
        }
        void Release(Collider box)
        {
            foreach (var shape in shapes)
                if (shape && shape != box && shape.enabled && shape.gameObject.activeInHierarchy)
                    Physics.IgnoreCollision(box, shape);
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
            // Include every moving ramp and any contact that can meet under
            // flex. Read bounds once per hull on the switch to full physics.
            var bounds = new Bounds[shapes.Length];
            var moving = new bool[shapes.Length];
            for (int i=0;i<shapes.Length;i++)
            {
                var shape = shapes[i];
                if (!shape || !owners[i]) continue;
                bounds[i]=shape.bounds;
                bounds[i].Expand(.36f);
                moving[i]=shape.transform!=owners[i].transform;
            }
            for(int i=0;i<shapes.Length;i++)
            {
                for(int j=i+1;j<shapes.Length;j++)
                {
                    if(!owners[i] || !owners[j] || owners[i]==owners[j]) continue;
                    if(!moving[i] && !moving[j] && !bounds[i].Intersects(bounds[j])) continue;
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
            else
            {
                // A pair can already be ignored on return from distant AI physics.
                if(!Physics.GetIgnoreCollision(p.a,p.b)) Physics.IgnoreCollision(p.a,p.b);
                p.applied=true;
            }
        }
        void FixedUpdate()
        {
            // The leg receives its own body on the frame it breaks. Re-bind
            // the contact exemption for the first three separate-body steps.
            for (int i=loose.Count-1;i>=0;i--)
            {
                if (loose[i]) Release(loose[i]);
                if (loose[i] && --steps[i]>0) continue;
                loose.RemoveAt(i);
                steps.RemoveAt(i);
            }
            int count=Mathf.Min(16,pairs.Count);
            for(int i=0;i<count;i++)
            {
                Refresh(pairs[cursor]);
                cursor=(cursor+1)%pairs.Count;
            }
        }
    }
}
