// HC77ThrustReverser: ground-only thrust reverser of the four Turbofan + JetNozzle engines (lane runtime-A2, R3; DESIGN section 7,
// D8; functional.runtime.reverser / parameters.HC77ThrustReverser; config "reverser").
//
// Force (simulating peer only, Unit.LocalSim): F = force_factor (1.4) x position x max(0, Turbofan.GetThrust()) (Turbofan.cs:263) at
// the JetNozzle thrustTransform (JetNozzle.cs:204), along -thrustTransform.forward, on the nacelle part's rigidbody. The native nozzle
// keeps pushing +T along thrustTransform.forward (JetNozzle.cs:409), so the net is -0.40 T at full deployment. Decisions (arming,
// latch, rates, D8 push gate, HUD state) are HC77ReverserLogic; the per-engine state is published on HC77Propulsion's HC77Engine
// (ReverseState / ReverseInhibit / ReversePosition / ReverseForce: the HUD app and telemetry read it there).
// AI: definition ControlsFilter.ReverseThrust stays false (ControlsFilter.cs:862): the AI never holds Brake + throttle, so it never arms.
// Visual: the HC77_Reverser_1..4 markers (R2-L7: art from R3) slide aft by LeafTravel x position along the nacelle axis on every peer
// [I: the name contract gives no motion; 0.6 m translating sleeve, dc-1.8 item]. Missing markers: force without visual.
// Switch: [Features] ThrustReverser (HC77Plugin.cs:63, existing). Off or failure: no force, engines report FeatureOff, leaves at rest.
using System;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77ThrustReverser : HC77Feature
    {
        /// <summary>Leaf travel at full deployment (m) [I].</summary>
        public const float LeafTravel = 0.6f;

        static readonly AccessTools.FieldRef<JetNozzle, Transform> NozzleThrustTransform = HC77Reflect.Field<JetNozzle, Transform>("thrustTransform");

        readonly HC77ReverserLogic.Settings settings;
        readonly HC77ReverserLogic.Engine[] state = new HC77ReverserLogic.Engine[HC77Names.EngineCount];
        readonly Transform[] leaves = new Transform[HC77Names.EngineCount];
        readonly Vector3[] leafRest = new Vector3[HC77Names.EngineCount];
        bool visualsFound, leavesMoved;

        public HC77ThrustReverser(HC77AircraftController owner) : base(owner, "ThrustReverser")
        {
            settings = HC77ReverserLogic.Settings.From(owner.Config);
        }

        public HC77ReverserLogic.Settings Settings => settings;
        /// <summary>Reverser position 0..1 of engine index 0..3 (frozen API: HC77ThrustReverser.Position[4]).</summary>
        public float Position(int index) => index >= 0 && index < state.Length ? state[index].Position : 0f;

        bool SwitchOn => HC77Plugin.On(HC77Plugin.ThrustReverser);

        public override bool Enabled => owner.Mode == HC77SimMode.Local || owner.Mode == HC77SimMode.Remote;

        protected internal override void OnModeChanged(HC77SimMode previous, HC77SimMode current)
        {
            if (current == HC77SimMode.Preview || current == HC77SimMode.None) RestoreNative();
        }

        void FindLeaves()
        {
            visualsFound = true;
            var p = owner.Propulsion;
            if (p == null) return;
            int found = 0;
            for (int i = 0; i < leaves.Length; i++)
            {
                var e = p.GetEngine(i);
                var host = e?.NacellePart != null ? e.NacellePart.transform : null;
                var t = host != null ? FindDeep(host, HC77Names.Reversers[i]) : null;
                leaves[i] = t;
                if (t != null) { leafRest[i] = t.localPosition; found++; }
            }
            if (found < leaves.Length)
                HC77Log.WarnOnce("reverser:leaves", $"{found} of {leaves.Length} reverser leaf markers found; the reverse force works without the missing visuals.");
        }

        internal static Transform FindDeep(Transform root, string name)
        {
            if (root == null || name == null) return null;
            if (root.name == name) return root;
            for (int k = 0; k < root.childCount; k++)
            {
                var r = FindDeep(root.GetChild(k), name);
                if (r != null) return r;
            }
            return null;
        }

        protected override void FixedStep(float dt)
        {
            var a = Aircraft;
            var p = owner.Propulsion;
            if (a == null || p == null || p.Engines == null || p.Engines.Count == 0 || p.GetEngine(0) == null) return;
            if (!visualsFound) FindLeaves();
            bool local = owner.Mode == HC77SimMode.Local;
            var inputs = a.GetInputs();
            Vector3 vel = a.rb != null ? a.rb.velocity : Vector3.zero;
            var input = new HC77ReverserLogic.Inputs
            {
                FeatureOn = SwitchOn,
                GearDown = a.gearDeployed,
                WeightOnWheels = p.WeightOnWheels,
                RadarAlt = a.radarAlt,
                Brake = inputs != null ? inputs.brake : 0f,
                Throttle = inputs != null ? inputs.throttle : 0f,
                Speed = a.speed,
                ForwardSpeed = Vector3.Dot(vel, a.transform.forward),
            };

            var aggregate = HC77ReverseState.Disarmed;
            var aggInhibit = HC77ReverseInhibit.None;
            for (int i = 0; i < state.Length; i++)
            {
                var e = p.GetEngine(i);
                if (e == null) continue;
                state[i].Bound = e.Bound;
                state[i].Operable = e.Bound && !e.Detached;
                var r = HC77ReverserLogic.Step(settings, input, ref state[i], dt);
                e.ReversePosition = state[i].Position;
                e.ReverseForce = 0f;
                if (local && r.ForceScale > 0f) e.ReverseForce = ApplyForce(e, r.ForceScale);
                e.ReverseState = (HC77ReverseState)(int)r.State;
                e.ReverseInhibit = (HC77ReverseInhibit)(int)r.Inhibit;
                if (e.ReverseState > aggregate) aggregate = e.ReverseState;
                if (e.ReverseState != HC77ReverseState.Deployed) aggInhibit |= e.ReverseInhibit;
            }
            p.PublishReverse(aggregate, aggInhibit);
        }

        float ApplyForce(HC77Engine e, float scale)
        {
            if (e.Turbofan == null || e.Nozzle == null) return 0f;
            float thrust = Math.Max(0f, e.Turbofan.GetThrust());
            if (thrust <= 0f) return 0f;
            var tt = NozzleThrustTransform != null ? NozzleThrustTransform(e.Nozzle) : null;
            if (tt == null) tt = e.Nozzle.transform;
            var rb = e.NacellePart != null && e.NacellePart.rb != null ? e.NacellePart.rb : Aircraft.rb;
            if (rb == null) return 0f;
            Vector3 force = -tt.forward * (thrust * scale);
            rb.AddForceAtPosition(force, tt.position);
            return force.magnitude;
        }

        protected override void FrameStep(float dt)
        {
            if (!visualsFound) return;
            for (int i = 0; i < leaves.Length; i++)
            {
                var t = leaves[i];
                var nacelle = owner.Propulsion?.GetEngine(i)?.NacellePart;
                if (t == null || nacelle == null) continue;
                float pos = state[i].Position;
                // the sleeve slides aft (-z of the nacelle frame expressed in the leaf parent frame)
                Vector3 aft = t.parent != null ? t.parent.InverseTransformDirection(-nacelle.transform.forward) : Vector3.back;
                t.localPosition = leafRest[i] + aft * (LeafTravel * pos);
                if (pos > 0f) leavesMoved = true;
            }
        }

        protected override void RestoreNative()
        {
            for (int i = 0; i < state.Length; i++) { state[i].Position = 0f; state[i].Latched = false; }
            if (leavesMoved)
                for (int i = 0; i < leaves.Length; i++) if (leaves[i] != null) leaves[i].localPosition = leafRest[i];
            leavesMoved = false;
            owner.Propulsion?.ResetReverse();
        }
    }
}
