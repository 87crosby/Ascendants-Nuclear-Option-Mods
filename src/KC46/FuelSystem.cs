using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace KC46
{
    /// <summary>
    /// Fuel transfer between the forward and aft body tanks. It holds the mass centre at one station while the engines and
    /// receivers empty the tanks. Everything goes through the tanks' own meter, so mass and balance follow by themselves.
    /// </summary>
    public sealed class FuelSystem : MonoBehaviour
    {
        internal const float PumpRate = 100f;           // kg/s, for all 20.6 t of body fuel
        internal const float TankReserve = .06f;        // of its capacity that a body tank keeps
        // Mass centre of the empty aircraft and of a full fuel load, metres aft of the nose, from the table of Flight.cs. Tanks
        // that empty in proportion walk along the line between them: 22.5 % of the mean chord full, 26.9 % dry. The pump
        // holds that line, so it only takes out what cargo, leaks and lost tanks add.
        internal const float CentreDry = 22.33f, CentreFuel = 21.76f;
        // Leading edge (station) and length of the mean chord.
        internal const float MacNose = 20.45f, MacLength = 6.98f;

        public Aircraft aircraft;
        public UnitPart forward, aft, hub;
        public FuelTank forwardTank, aftTank;
        public Transform hubCentre;                     // the hub's mass centre is not its pivot
        public FuelTank[] tanks;
        /// <summary>Fuel moved aft of the even distribution, kg (negative = forward).</summary>
        public float FuelShift { get; private set; }
        /// <summary>Centre of gravity as a station in metres aft of the nose, refreshed five times a second.</summary>
        public float CentreStation { get; private set; }
        public float CentreTarget
        {
            get
            {
                float fuel = 0f;
                foreach (var tank in tanks) if (tank) fuel += tank.fuelMass;
                return (Flight.DryKg * CentreDry + fuel * CentreFuel) / (Flight.DryKg + fuel);
            }
        }
        /// <summary>Mass including the fuel burned on machines that do not simulate this aircraft, kg.</summary>
        public float Mass { get; private set; }

        float[] seen;
        float burned, next;

        internal static void Install(Aircraft a, Dictionary<string, UnitPart> parts, string centre)
        {
            var f = a.gameObject.AddComponent<FuelSystem>();
            f.aircraft = a;
            f.forward = parts["fuselage_F"]; f.aft = parts["fuselage_R"]; f.hub = parts["KC46"];
            f.forwardTank = f.forward.GetComponent<FuelTank>();
            f.aftTank = f.aft.GetComponent<FuelTank>();
            if (!f.forwardTank || !f.aftTank) throw new InvalidOperationException("The fuel transfer needs both body tanks");
            f.hubCentre = f.hub.transform.Find(centre) ?? throw new InvalidOperationException("The hub has no mass centre");
            f.tanks = parts.Values.Select(p => p.GetComponent<FuelTank>()).Where(t => t).ToArray();
        }

        void Awake() => seen = new float[tanks.Length];

        void FixedUpdate()
        {
            if (Time.timeSinceLevelLoad < next) return;
            next = Time.timeSinceLevelLoad + .2f;
            Weigh();
            if (!aircraft.LocalSim || aircraft.disabled) return;
            Pump(.2f);
        }

        // The game burns fuel everywhere but takes its mass off the parts only where the aircraft is simulated.
        void Weigh()
        {
            Mass = aircraft.GetMass();
            if (aircraft.LocalSim) return;
            for (int i = 0; i < tanks.Length; i++)
            {
                if (!tanks[i]) continue;
                float now = tanks[i].fuelMass;
                if (now < seen[i]) burned += seen[i] - now;
                seen[i] = now;
            }
            Mass = Mathf.Max(Mass - burned, Flight.DryKg);
        }

        /// <summary>Mass centre of the attached parts as a station. A part's pivot is its mass centre, except on the hub.</summary>
        internal float Station()
        {
            var sum = Vector3.zero;
            float kg = 0f;
            foreach (var part in aircraft.partLookup)
            {
                if (!part || part.IsDetached()) continue;
                sum += (part == hub && hubCentre ? hubCentre : part.transform).position * part.mass;
                kg += part.mass;
            }
            return kg > 0f ? Rig.Datum - transform.InverseTransformPoint(sum / kg).z : CentreTarget;
        }

        void Pump(float seconds)
        {
            CentreStation = Station();
            float front = forwardTank.fuelMass, back = aftTank.fuelMass;
            float room = forwardTank.FuelCapacity + aftTank.FuelCapacity, share = front + back;
            FuelShift = back - share * aftTank.FuelCapacity / room;
            if (forward.IsDetached() || aft.IsDetached() || forward.hitPoints < 60f || aft.hitPoints < 60f) return;
            float arm = Mathf.Max(1f, Vector3.Distance(forward.transform.position, aft.transform.position));
            float error = CentreTarget - CentreStation;
            if (Mathf.Abs(error) < .02f) return;
            float kg = Mathf.Clamp(error * Mass / arm, -PumpRate * seconds, PumpRate * seconds);
            float keep = TankReserve * share / room;
            kg = kg > 0f ? Mathf.Min(kg, Mathf.Min(front - keep * forwardTank.FuelCapacity, aftTank.FuelCapacity - back))
                         : -Mathf.Min(-kg, Mathf.Min(back - keep * aftTank.FuelCapacity, forwardTank.FuelCapacity - front));
            if (Mathf.Abs(kg) < 1f) return;
            forwardTank.UseFuel(kg);
            aftTank.UseFuel(-kg);
        }
    }
}
