using HarmonyLib;
using UnityEngine;

namespace KC46
{
    /// <summary>
    /// Turns the flat stock Turbojet into a high-bypass engine (L19). The stock class has a height curve for thrust but no loss
    /// with speed, and a fuel flow that depends on the spool alone. Every .1 s this writes the thrust at the present speed and
    /// the matching fuel flow. Height loss of thrust stays in the native altitudeThrust curve, the speed limit in FlightLimits.
    /// Runs on every machine, so remote gauges and exhaust agree.
    /// </summary>
    public sealed class EngineRating : MonoBehaviour
    {
        static readonly float[] RatingSpeeds = { 0f, 40f, 80f, 130f, 180f, 237f, 260f, 300f };
        static readonly float[] RatingShare  = { 1f, .90f, .81f, .70f, .605f, .525f, .50f, .46f };
        const float FlowStatic = .355f, FlowPerMach = .30f, FlowUnit = 2.83e-5f;    // kg/(N s) = (static + per Mach x M) x unit
        const float IdleFlow = .18f;                                                 // kg/s, static, sea level
        internal const float Interval = .1f;

        public Aircraft aircraft;
        public Turbojet[] jets;
        float next;
        static readonly AccessTools.FieldRef<Turbojet,float>
            FlowMin = AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMin"),
            FlowMax = AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMax");

        internal static void Install(Aircraft a)
        {
            var rating = a.gameObject.AddComponent<EngineRating>();
            rating.aircraft = a;
            rating.jets = a.GetComponentsInChildren<Turbojet>(true);
        }

        /// <summary>Share of the static thrust that is left at a true airspeed (m/s).</summary>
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
            foreach (var jet in jets)
            {
                if (!jet) continue;
                jet.maxThrust = thrust;
                FlowMax(jet) = flow.x;
                FlowMin(jet) = flow.y;
            }
        }
    }
}
