using System.Collections.Generic;
using UnityEngine;

namespace AN225
{
    // Runs after the landing gear, so a leg that breaks in this step is dealt with before PhysX sees it.
    [DefaultExecutionOrder(50)]
    public sealed class HullContacts : MonoBehaviour
    {
        // What can touch the runway besides the tyres: name, part, x, station, height above ground - 5.00, on the drawn skin.
        // The hulls make the contact, this list only measures it. verify_balance.py holds every point to the outline of shape.py.
        // The ramp sill comes first in a rotation: 7.5 degrees about the tyres on compressed legs, 8.1 on extended ones.
        internal static readonly (string name, string part, float x, float station, float h)[] LowPoints =
        {
            ("gear fairing",      "AN225",       .076f, 40.00f, -4.001f),
            ("gear fairing end",  "fuselage_R",  .486f, 50.00f, -3.541f),
            ("ramp sill",         "tail",        .557f, 53.80f, -3.145f),
            ("ramp end",          "tail",        .458f, 62.30f, -1.598f),
            ("left inner nacelle",   "engine_L",  -9.732f, 25.00f, -1.030f),
            ("right inner nacelle",  "engine_R",   9.732f, 25.00f, -1.030f),
            ("left middle nacelle",  "engine2_L", -17.992f, 29.55f, -1.380f),
            ("right middle nacelle", "engine2_R",  17.992f, 29.55f, -1.380f),
            ("left outer nacelle",   "engine3_L", -25.432f, 33.50f, -1.910f),
            ("right outer nacelle",  "engine3_R",  25.432f, 33.50f, -1.910f),
            ("left wing tip",     "wingtip_L", -43.900f, 49.805f, 1.381f),
            ("right wing tip",    "wingtip_R",  43.900f, 49.805f, 1.381f),
            ("left fin",          "fin_L",     -16.154f, 80.00f, 1.570f),
            ("right fin",         "fin_R",      16.154f, 80.00f, 1.570f),
        };
        /// <summary>Smallest height of the attached low points over whatever lies under them, in metres, and which one it is.
        /// Fourteen rays per call: for test runs and warnings, not for every frame.</summary>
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
            int count=Mathf.Min(24,pairs.Count);
            for(int i=0;i<count;i++)
            {
                Refresh(pairs[cursor]);
                cursor=(cursor+1)%pairs.Count;
            }
        }
    }
}
