using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace BSO1
{
    /// <summary>
    /// Turns the flat stock Turbojet into a medium-bypass engine without afterburner. The stock class has a height curve for thrust but no
    /// effect of speed, and a fuel flow that depends on the spool alone. Every .1 s this writes the thrust at the present speed and the matching
    /// fuel flow: less thrust in the take-off run, more in supersonic flight, where the inlet does half of the compression. Height loss of
    /// thrust stays in the native altitudeThrust curve, the speed limit in FlightLimits. Runs on every machine, so remote gauges and exhaust agree.
    /// </summary>
    public sealed class EngineRating : MonoBehaviour
    {
        static readonly float[] RatingSpeeds = { 0f, 40f, 80f, 120f, 200f, 260f, 320f, 400f, 495f, 600f };
        static readonly float[] RatingShare  = { 1f, .87f, .77f, .72f, .70f, .76f, .95f, 1.40f, 1.98f, 2.10f };
        const float FlowStatic = 13.5f, FlowPerMach = 7.9f, FlowUnit = 1e-6f;       // kg/(N s) = (static + per Mach x M) x unit
        const float IdleFlow = .11f;                                                // kg/s, static, sea level
        // Below this speed the rudder cannot hold three engines at full thrust. When an outer engine stops, its partner gives way with the
        // square of the speed, so the nose stays under control in the take-off run and in a go-around.
        internal const float MinControl = 90f;
        internal const float Interval = .1f;

        public Aircraft aircraft;
        public Turbojet[] jets;                                     // left outer, left inner, right inner, right outer
        float next, balance = 1f;
        /// <summary>Share of its thrust that an outer engine keeps while the other outer one is out. 1 in normal flight.</summary>
        public float Balance => balance;
        static readonly AccessTools.FieldRef<Turbojet,float>
            FlowMin = AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMin"),
            FlowMax = AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMax");

        internal static void Install(Aircraft a)
        {
            var rating = a.gameObject.AddComponent<EngineRating>();
            rating.aircraft = a;
            rating.jets = a.GetComponentsInChildren<Turbojet>(true).OrderBy(j => a.transform.InverseTransformPoint(j.transform.position).x).ToArray();
        }

        /// <summary>Share of the static thrust at a true airspeed (m/s).</summary>
        internal static float SpeedShare(float speed) => FlightLimits.Table(RatingSpeeds, RatingShare, speed);
        /// <summary>Full-thrust and idle fuel flow of one engine in kg/s.</summary>
        internal static Vector2 Flow(float speed, float height, float mach)
        {
            float share = SpeedShare(speed) * Flight.HeightShare(height), specific = FlowStatic + FlowPerMach * mach;
            return new Vector2(Flight.DryThrust * share * specific * FlowUnit, IdleFlow * share * specific / FlowStatic);
        }

        void FixedUpdate()
        {
            if (Time.time < next || !aircraft) return;
            next = Time.time + Interval;
            float speed = aircraft.speed, height = transform.position.y - Datum.LocalSeaY;
            var flow = Flow(speed, height, speed / Mathf.Max(LevelInfo.GetSpeedOfSound(transform.GlobalPosition().y), 200f));
            float thrust = Flight.DryThrust * SpeedShare(speed);
            int last = jets.Length - 1;
            bool left = EngineVisuals.Running(jets[0]), right = EngineVisuals.Running(jets[last]);
            balance = Mathf.MoveTowards(balance, left == right ? 1f : Mathf.Clamp01(speed * speed / (MinControl * MinControl)), Interval);
            for (int i = 0; i <= last; i++)
            {
                var jet = jets[i];
                if (!jet) continue;
                jet.maxThrust = i == 0 || i == last ? thrust * balance : thrust;
                FlowMax(jet) = flow.x;
                FlowMin(jet) = flow.y;
            }
        }
    }
}
