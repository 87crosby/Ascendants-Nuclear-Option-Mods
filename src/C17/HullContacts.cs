using System.Collections.Generic;
using UnityEngine;

namespace C17
{
    // Runs after the landing gear, so a leg that breaks in this step is dealt with before PhysX sees it.
    [DefaultExecutionOrder(50)]
    public sealed class HullContacts : MonoBehaviour
    {
        // What can touch the runway besides the tyres: name, part, x, station, height above ground - 4.00, on the drawn skin.
        // The hulls make the contact, this list only measures it. verify_balance.py holds every point to the outline of shape.py.
        // The rear of the gear pods comes first: 7 degrees about the wheels on static legs, 10 and more on extended ones.
        internal static readonly (string name, string part, float x, float station, float h)[] LowPoints =
        {
            ("left gear pod",   "gearbay_L",     -3.46f,  24.00f, -3.582f),
            ("right gear pod",  "gearbay_R",      3.46f,  24.00f, -3.582f),
            ("left pod end",    "fuselage_R",    -3.37f,  26.00f, -3.532f),
            ("right pod end",   "fuselage_R",     3.37f,  26.00f, -3.532f),
            ("ramp",            "tail",           0.00f,  30.00f, -2.480f),
            ("aft body",        "tail",           0.00f,  34.00f, -1.670f),
            ("aft body",        "tail",           0.00f,  40.00f,  0.090f),
            ("nacelle 1",       "engineO_L",    -14.22f,  16.38f, -1.658f),
            ("nacelle 2",       "engine_L",      -7.57f,  12.37f, -1.278f),
            ("nacelle 3",       "engine_R",       7.57f,  12.37f, -1.278f),
            ("nacelle 4",       "engineO_R",     14.22f,  16.38f, -1.658f),
            ("left wing tip",   "wingtip_L",    -24.88f,  27.03f,  0.481f),
            ("right wing tip",  "wingtip_R",     24.88f,  27.03f,  0.481f),
        };
        /// <summary>Smallest height of the attached low points over whatever lies under them, in metres, and which one it is.
        /// A ray for each of them: for test runs and warnings, not for every frame.</summary>
        internal static float Clearance(Aircraft aircraft, out string where)
        {
            float least = float.MaxValue;
            where = "";
            var root = aircraft.transform;
            foreach (var p in LowPoints)
            {
                UnitPart part = null;
                foreach (var q in aircraft.partLookup) if (q && q.name == p.part) { part = q; break; }
                if (!part || part.IsDetached()) continue;
                var point = root.TransformPoint(Flight.Point(p.x, p.station, p.h));
                if (!Physics.Raycast(point + Vector3.up * 3f, Vector3.down, out var hit, 200f, (int)PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)) continue;
                float height = point.y - hit.point.y;
                if (height < least) { least = height; where = p.name; }
            }
            return least;
        }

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
        internal void Release(Collider box)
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
            else
            {
                // While joined, shell sections belong to one physical airframe. The native
                // joints still carry load and break normally. World contacts stay enabled.
                // Bind runs at every change of the physics mode, so a pair can be ignored already.
                if(!Physics.GetIgnoreCollision(p.a,p.b))Physics.IgnoreCollision(p.a,p.b);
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
