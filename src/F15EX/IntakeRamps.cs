using System;
using System.Collections.Generic;
using UnityEngine;

namespace F15EX
{
    /// <summary>
    /// The variable inlets, looks only: they change no force and no thrust. Each side follows its own engine. Rig rows: F15EX_Cowl_[side]
    /// (control cowl[side]: 1 = 11 degrees nose down, 0 as drawn, -.364 = 4 degrees up) and F15EX_Ramp1..3_[side] (control ramp[side]: 0 up, 1 down).
    /// Engine stopped: level with the ramps up, as drawn. Running and slow: lip fully down. Then it follows the angle of attack, and
    /// above the speed of sound it goes up while the ramps come down. The angles are a guess from descriptions, not from a schedule.
    /// </summary>
    public sealed class IntakeRamps : MonoBehaviour
    {
        const float CowlRate = .5f, RampRate = .25f, CowlUp = -.364f;      // share of the travel in a second; upper stop
        const float PumpSpeed = .28f;                                         // share of full engine speed at which the pumps move the lip
        const float Smooth = .35f;                                         // seconds, takes the shake out of the angle of attack
        const float Near = 1f, Slow = .25f;                                // displayDetail = 1000 m / distance; beyond Near one step in Slow seconds
        public Aircraft aircraft;
        public Turbojet[] jets;                                            // left, right
        public UnitPart[] owners;
        public Transform[] nodes;
        public float[] full, rest;
        public bool[] cowl;
        public int[] side;                                                 // index in jets
        readonly float[] lip = new float[2], ramp = new float[2];
        float alpha, last = -1f;
        /// <summary>Positions now, mean of both sides, in units of the rig controls. Read by the engine page.</summary>
        public float Cowl => .5f * (lip[0] + lip[1]);
        public float Ramp => .5f * (ramp[0] + ramp[1]);
        /// <summary>One side: 0 left, 1 right.</summary>
        public float CowlOf(int i) => lip[i];
        public float RampOf(int i) => ramp[i];

        internal static void Install(Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var rows = Array.FindAll(Rig.Rows, r => r.control == "cowlL" || r.control == "cowlR" || r.control == "rampL" || r.control == "rampR");
            foreach (var control in new[] { "cowlL", "cowlR", "rampL", "rampR" })
                if (!Array.Exists(rows, r => r.control == control)) throw new InvalidOperationException("The rig has no inlet row for " + control);
            var ramps = a.gameObject.AddComponent<IntakeRamps>();
            ramps.aircraft = a;
            ramps.jets = new[] { parts["engine_L"].GetComponent<Turbojet>(), parts["engine_R"].GetComponent<Turbojet>() };
            if (!ramps.jets[0] || !ramps.jets[1]) throw new InvalidOperationException("The inlets need both engines");
            ramps.owners = Array.ConvertAll(rows, r => parts[r.owner]);
            ramps.nodes = Array.ConvertAll(rows, r => Rigging.Node(r.name));
            ramps.full = Array.ConvertAll(rows, r => r.full);
            ramps.rest = Array.ConvertAll(rows, r => r.rest);
            ramps.cowl = Array.ConvertAll(rows, r => r.control.StartsWith("cowl", StringComparison.Ordinal));
            ramps.side = Array.ConvertAll(rows, r => r.control.EndsWith("R", StringComparison.Ordinal) ? 1 : 0);
        }
        /// <summary>Pure, engine running. Slow: fully down. Mach .5 to 1: down with the angle of attack. Mach 1.2 to 2: up to the stop. Unverified.</summary>
        internal static float CowlFor(float mach, float alpha)
        {
            float flight = Mathf.Clamp((alpha - 2f) / 13f, CowlUp, 1f);
            flight = Mathf.Lerp(flight, CowlUp, Mathf.InverseLerp(1.2f, 2f, mach));
            return Mathf.Lerp(1f, flight, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.22f, .50f, mach)));
        }
        /// <summary>Pure. The ramps stay up in subsonic flight and come down for the shocks of fast flight. Unverified.</summary>
        internal static float RampFor(float mach) => Mathf.InverseLerp(1f, 2f, mach);

        void LateUpdate()
        {
            if (!aircraft || !aircraft.rb) return;
            float now = Time.time;
            if (last < 0f) last = now;
            float dt = now - last;
            if (dt <= 0f || aircraft.displayDetail < Near && dt < Slow) return;
            last = now;
            float mach = aircraft.speed / Mathf.Max(LevelInfo.GetSpeedOfSound(transform.position.y - Datum.LocalSeaY), 1f), seen = 0f;
            if (aircraft.speed > 40f)
            {
                var flow = transform.InverseTransformDirection(aircraft.rb.velocity);
                seen = Mathf.Atan2(-flow.y, Mathf.Max(flow.z, 1f)) * Mathf.Rad2Deg;
            }
            alpha = Mathf.Lerp(alpha, seen, 1f - Mathf.Exp(-dt / Smooth));
            bool moved0 = Step(0, mach, dt), moved1 = Step(1, mach, dt);
            if (!moved0 && !moved1) return;
            for (int i = 0; i < nodes.Length; i++)
            {
                int k = side[i];
                if (!(k == 0 ? moved0 : moved1) || !nodes[i] || !owners[i] || owners[i].IsDetached()) continue;
                nodes[i].localRotation = Quaternion.Euler(rest[i] + full[i] * (cowl[i] ? lip[k] : ramp[k]), 0f, 0f);
            }
        }
        bool Step(int k, float mach, float dt)
        {
            bool running = aircraft.Ignition && jets[k] && jets[k].GetRPMRatio() > PumpSpeed;
            float a = Mathf.MoveTowards(lip[k], running ? CowlFor(mach, alpha) : 0f, CowlRate * dt);
            float b = Mathf.MoveTowards(ramp[k], running ? RampFor(mach) : 0f, RampRate * dt);
            if (Mathf.Abs(a - lip[k]) < 1e-5f && Mathf.Abs(b - ramp[k]) < 1e-5f) return false;
            lip[k] = a; ramp[k] = b;
            return true;
        }
    }
}
