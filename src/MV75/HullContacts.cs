using System.Collections.Generic;
using UnityEngine;

namespace MV75
{
    // Which bodies of one MV-75 may touch each other.
    // Never while both are attached: every pair of hull sections (the game exempts only pairs that share a joint, and a tilting
    //   pylon sweeps through its nacelle and the wing tip), the two rotor discs, and the colliders of stores on the stub wings
    //   against every section and store of another body.
    // Always: everything against the ground, buildings and other units; two colliders of one body never meet anyway.
    // Again: a torn-off section against the rest, once their bounds have parted. Never again: a broken gear leg.
    // Runs after the landing gear, so a leg that breaks in this step is dealt with before PhysX sees it.
    [DefaultExecutionOrder(50)]
    public sealed class HullContacts : MonoBehaviour
    {
        public Collider[] shapes;
        public UnitPart[] owners;
        public LandingGear[] legs;
        public Collider[] legShapes;
        public Collider[] discs;                        // strike discs of the rotors, triggers while the rotor turns
        // A broken leg becomes a body of its own while its box still stands inside the belly. It must never touch this
        // aircraft again, its own carrier included. The game deletes it after 20 s.
        readonly List<Collider> loose = new List<Collider>();
        readonly List<int> steps = new List<int>();

        WeaponManager stores;
        readonly List<Collider> all = new List<Collider>(), found = new List<Collider>();
        readonly List<UnitPart> carriers = new List<UnitPart>();

        /// <summary>Game 0.35: a touch gives crash damage only between two different physics materials, and a collider without one looks like concrete when it is
        /// hit. Every solid hull of a stock aircraft has "Metal"; the boxes of its legs and the crew have none (VL-49), and so it stays here.</summary>
        internal static void Dress(Aircraft a, IEnumerable<Collider> hulls)
        {
            PhysicsMaterial metal = null;
            foreach (var c in a.GetComponentsInChildren<MeshCollider>(true))
                if (c.sharedMaterial && c.sharedMaterial.name == "Metal") { metal = c.sharedMaterial; break; }
            if (!metal) throw new System.InvalidOperationException("The donor has no metal collider");
            foreach (var c in hulls) c.sharedMaterial = metal;
        }

        void Awake()
        {
            foreach (var leg in legs) if (leg) leg.onGearBreak += Broken;
            stores = GetComponent<Aircraft>().weaponManager;
            stores.OnWeaponsLoaded += Bind;             // new stores bring new colliders, before the next physics step
        }
        void OnDestroy()
        {
            foreach (var leg in legs) if (leg) leg.onGearBreak -= Broken;
            if (stores) stores.OnWeaponsLoaded -= Bind;
        }
        void Collect()
        {
            all.Clear(); carriers.Clear();
            all.AddRange(shapes); carriers.AddRange(owners);
            foreach (var disc in discs)
                if (disc) { all.Add(disc); carriers.Add(disc.GetComponentInParent<UnitPart>(true)); }
            if (!stores || stores.hardpointSets == null) return;
            foreach (var set in stores.hardpointSets)
                foreach (var point in set.hardpoints)
                {
                    if (point == null || !point.transform || !point.part) continue;
                    point.transform.GetComponentsInChildren(false, found);
                    foreach (var shape in found)
                        if (shape.enabled && !shape.isTrigger && !all.Contains(shape)) { all.Add(shape); carriers.Add(point.part); }
                }
        }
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
            foreach (var shape in all.Count > 0 ? (IReadOnlyList<Collider>)all : shapes)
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
        // Runs twice at spawn (complex physics, then the stores) and at every change of loadout. The mark must survive: PhysX
        // already ignores the pair by then, and a pair without the mark never collides again after a separation.
        readonly HashSet<(Collider,Collider)> marked = new HashSet<(Collider,Collider)>();
        internal void Bind()
        {
            marked.Clear();
            foreach(var p in pairs)if(p.applied)marked.Add((p.a,p.b));
            pairs.Clear();
            cursor=0;
            Collect();
            for(int i=0;i<all.Count;i++)
            {
                for(int j=i+1;j<all.Count;j++)
                {
                    if(!all[i] || !all[j] || !carriers[i] || !carriers[j] || carriers[i]==carriers[j]) continue;
                    var pair=new Pair {a=all[i],b=all[j],partA=carriers[i],partB=carriers[j],applied=marked.Contains((all[i],all[j]))};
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
            int count=Mathf.Min(24,pairs.Count);
            for(int i=0;i<count;i++)
            {
                Refresh(pairs[cursor]);
                cursor=(cursor+1)%pairs.Count;
            }
        }
    }
}
