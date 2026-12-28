using HarmonyLib;
using UnityEngine;
namespace HC87
{
    // Takeoff derate for part-loaded runs, then high-bypass ram drag with speed.
    // The base engine remains in charge of throttle, damage, spool-up and altitude loss.
    public sealed class FlightRating : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbojet[] power;
        static readonly AccessTools.FieldRef<Turbojet,float> Flow =
            AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMax");
        internal static void Install(Aircraft aircraft)
        {
            var rating = aircraft.gameObject.AddComponent<FlightRating>();
            rating.aircraft = aircraft;
            rating.power = aircraft.GetComponentsInChildren<Turbojet>(true);
        }
        float next;
        void FixedUpdate()
        {
            if (Time.time < next || !aircraft || aircraft.disabled || aircraft.partLookup == null) return;
            next = Time.time + .15f;
            float liftWeight = Mathf.Max(Flight.DryKg, aircraft.GetMass()) * 9.81f;
            float speed = aircraft.speed;
            float lapse = Mathf.Lerp(1f,.62f, speed / 235f);
            // Lower thrust on a lightly laden aeroplane limits the nose-wheel
            // reaction from the high-mounted engines. Keep climb power aloft.
            float derate = Mathf.Lerp(Mathf.Min(1f,.48f * liftWeight / (Flight.MaxThrust * 2f)), 1f,
                                      Mathf.InverseLerp(95f,175f,speed));
            float available = Flight.MaxThrust * lapse * derate;
            foreach (var jet in power)
            {
                if (!jet) continue;
                jet.maxThrust = available;
                Flow(jet) = available * Mathf.Lerp(.0000105f,.000016f, speed / 235f);
            }
        }
    }
}
