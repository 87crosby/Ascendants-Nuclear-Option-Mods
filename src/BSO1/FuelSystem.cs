using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace BSO1
{
    /// <summary>
    /// Fuel and balance. Eight tanks: hub, forward and aft body cells, trim tank in the tail cone, two inner and two outer wing tanks. The game
    /// draws from all of them in proportion, and their common centre lies close to that of the empty aircraft, so burning fuel does not move
    /// the balance. Above Mach .8 the centre of lift goes aft and the pumps carry fuel after it: out of the forward cell into the trim tank and
    /// the cells next to it, and back again on the way down.
    /// </summary>
    public sealed class FuelSystem : MonoBehaviour
    {
        // Mass centre of the empty aircraft and of a full fuel load, metres aft of the nose, from the table of Flight.cs.
        internal const float CentreDry = 37.04f, CentreFuel = 37.15f;
        // Wanted mass centre at low speed and in supersonic flight.
        internal const float CentreSlow = 37.10f, CentreFast = 38.30f;
        // Leading edge (station) and length of the mean chord.
        internal const float MacNose = 28.87f, MacLength = 18.02f;
        // Limits of the mass centre fore and aft of the wanted place, % of the mean chord (45 cm each way). Aft: 1.3 % of static margin is left at
        // Mach .9, more elsewhere. Fore: the approach takes 7 of the 11 degrees of tailplane, and at MaxKg full pull lifts the nose just before
        // lift-off speed. verify_balance.py holds both. Displays and the caution CG LIMIT read these.
        internal const float LimitFore = 2.5f, LimitAft = 2.5f;
        // kg/s of all transfer pumps, share that stays in every tank, dead band in metres.
        internal const float PumpRate = 75f, Reserve = .04f, DeadBand = .03f;

        public Aircraft aircraft;
        public UnitPart hub;
        public Transform hubCentre;                     // the hub's mass centre is not its pivot
        public FuelTank[] tanks;                        // order of Cells
        public UnitPart[] owners;
        public CompressibleFlow flow;
        /// <summary>Part names of the tanks: forward cell, centre, wing, aft cell, trim tank. Order of the arrays above.</summary>
        internal static readonly string[] Cells = { "fuselage_F", "BSO1", "wingRoot_L", "wingRoot_R", "wing1_L", "wing1_R", "fuselage_R", "tail" };
        const int Forward = 0, Centre = 1, InnerL = 2, InnerR = 3, OuterL = 4, OuterR = 5, Aft = 6, Trim = 7;
        // Where fuel goes in turn and where it comes from. Pairs are worked together, so the aircraft stays level.
        static readonly int[][] AftTo = { new[] { Trim }, new[] { Aft }, new[] { OuterL, OuterR }, new[] { InnerL, InnerR } };
        static readonly int[][] AftFrom = { new[] { Forward }, new[] { InnerL, InnerR } };
        static readonly int[][] ForwardTo = { new[] { Forward }, new[] { InnerL, InnerR }, new[] { Centre } };
        static readonly int[][] ForwardFrom = { new[] { Trim }, new[] { Aft }, new[] { OuterL, OuterR } };

        /// <summary>Centre of gravity as a station in metres aft of the nose, refreshed five times a second.</summary>
        public float CentreStation { get; private set; }
        /// <summary>Where the pumps want it at this Mach number.</summary>
        public float CentreTarget => Mathf.Lerp(CentreSlow, CentreFast, flow ? flow.Shift : 0f);
        /// <summary>Fuel on the move in kg/s, positive = aft.</summary>
        public float Transfer { get; private set; }
        /// <summary>Mass including the fuel burned on machines that do not simulate this aircraft, kg.</summary>
        public float Mass { get; private set; }

        float[] seen, station;
        float burned, next;

        internal static void Install(Aircraft a, Dictionary<string, UnitPart> parts, string centre)
        {
            var f = a.gameObject.AddComponent<FuelSystem>();
            f.aircraft = a;
            f.hub = parts["BSO1"];
            f.hubCentre = f.hub.transform.Find(centre) ?? throw new InvalidOperationException("The hub has no mass centre");
            f.owners = Cells.Select(n => parts[n]).ToArray();
            f.tanks = f.owners.Select(p => p.GetComponent<FuelTank>()).ToArray();
            int count = parts.Values.Count(p => p.GetComponent<FuelTank>());
            if (count != Cells.Length || f.tanks.Any(t => !t)) throw new InvalidOperationException("BSO-1 tanks: " + count);
        }

        void Awake()
        {
            seen = new float[tanks.Length];
            station = new float[tanks.Length];
            flow = GetComponent<CompressibleFlow>();
            CentreStation = CentreSlow;
        }

        void FixedUpdate()
        {
            if (Time.timeSinceLevelLoad < next) return;
            next = Time.timeSinceLevelLoad + .2f;
            Weigh();
            CentreStation = Station();
            Transfer = 0f;
            if (aircraft.LocalSim && aircraft.radarAlt > 2f) Pump(.2f);
        }

        // Only where the aircraft is simulated: the game sends the tank contents to nobody, but the mass counts there alone.
        void Pump(float seconds)
        {
            float error = CentreTarget - CentreStation;
            if (Mathf.Abs(error) < DeadBand) return;
            bool aft = error > 0f;
            float moment = Mathf.Abs(error) * Mass, left = PumpRate * seconds;
            for (int i = 0; i < tanks.Length; i++)
                if (owners[i]) station[i] = Rig.Datum - transform.InverseTransformPoint(owners[i] == hub ? hubCentre.position : owners[i].transform.position).z;
            foreach (var from in aft ? AftFrom : ForwardFrom)
                foreach (var to in aft ? AftTo : ForwardTo)
                {
                    if (left < 1f || moment < 1f) return;
                    if (from[0] == to[0]) continue;
                    float arm = (station[to[0]] - station[from[0]]) * (aft ? 1f : -1f);
                    if (arm < 1f) continue;
                    float kg = Mathf.Min(left, moment / arm);
                    foreach (int i in from) kg = Mathf.Min(kg, from.Length * (Works(i) ? tanks[i].fuelMass - Reserve * tanks[i].FuelCapacity : 0f));
                    foreach (int i in to) kg = Mathf.Min(kg, to.Length * (Works(i) ? tanks[i].FuelCapacity - tanks[i].fuelMass : 0f));
                    if (kg < 1f) continue;
                    foreach (int i in from) tanks[i].UseFuel(kg / from.Length);
                    foreach (int i in to) tanks[i].UseFuel(-kg / to.Length);
                    left -= kg; moment -= kg * arm;
                    Transfer += (aft ? kg : -kg) / seconds;
                }
        }
        bool Works(int i) => tanks[i] && owners[i] && !owners[i].IsDetached() && owners[i].hitPoints > 60f;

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
    }
}
