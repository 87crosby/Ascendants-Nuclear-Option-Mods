using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace C17
{
    /// <summary>
    /// Fuel and balance readings. Five tanks, all in the wing: centre (hub), two inner mains (wingRoot_), two outer mains (wing1_). The game
    /// draws from all of them in proportion, and their common centre lies within .3 m of the one of the empty aircraft, so nothing has to be
    /// pumped: the mass centre keeps its place from full to empty (verify_balance.py).
    /// </summary>
    public sealed class FuelSystem : MonoBehaviour
    {
        // Mass centre of the empty aircraft and of a full fuel load, metres aft of the nose, from the table of Flight.cs.
        internal const float CentreDry = 20.56f, CentreFuel = 20.24f;
        // Leading edge (station) and length of the mean chord.
        internal const float MacNose = 17.88f, MacLength = 7.94f;

        public Aircraft aircraft;
        public UnitPart hub;
        public Transform hubCentre;                     // the hub's mass centre is not its pivot
        public FuelTank[] tanks;
        /// <summary>Centre of gravity as a station in metres aft of the nose, refreshed five times a second.</summary>
        public float CentreStation { get; private set; }
        /// <summary>Where the tables put it with this fuel and no load.</summary>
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
            f.hub = parts["C17"];
            f.hubCentre = f.hub.transform.Find(centre) ?? throw new InvalidOperationException("The hub has no mass centre");
            f.tanks = parts.Values.Select(p => p.GetComponent<FuelTank>()).Where(t => t).ToArray();
            if (f.tanks.Length != 5) throw new InvalidOperationException("C-17 tanks: " + f.tanks.Length);
        }

        void Awake() => seen = new float[tanks.Length];

        void FixedUpdate()
        {
            if (Time.timeSinceLevelLoad < next) return;
            next = Time.timeSinceLevelLoad + .2f;
            Weigh();
            CentreStation = Station();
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
    }
}
