// HC74ThrustReverser: ground-only thrust reverser of the four Turbofan + JetNozzle engines (lane runtime-A2, R3; DESIGN section 7,
// D8; functional.runtime.reverser / parameters.HC74ThrustReverser; config "reverser").
//
// Force (simulating peer only, Unit.LocalSim): F = force_factor (1.4) x position x max(0, Turbofan.GetThrust()) (Turbofan.cs:263) at
// the JetNozzle thrustTransform (JetNozzle.cs:204), along -thrustTransform.forward, on the nacelle part's rigidbody. The native nozzle
// keeps pushing +T along thrustTransform.forward (JetNozzle.cs:409), so the net is -0.40 T at full deployment. Decisions (arming,
// latch, rates, D8 push gate, HUD state) are HC74ReverserLogic; the per-engine state is published on HC74Propulsion's HC74Engine
// (ReverseState / ReverseInhibit / ReversePosition / ReverseForce: the HUD app and telemetry read it there).
// AI: definition ControlsFilter.ReverseThrust stays false (ControlsFilter.cs:862): the AI never holds Brake + throttle, so it never arms.
// Visual: the HC74_Reverser_1..4 markers (R2-L7: art from R3) slide aft by LeafTravel x position along the nacelle axis on every peer
// [I: the name contract gives no motion; 0.6 m translating sleeve, dc-1.8 item]. Missing markers: force without visual.
// Switch: [Features] ThrustReverser (HC74Plugin.cs:63, existing). Off or failure: no force, engines report FeatureOff, leaves at rest.
using System;
using HarmonyLib;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    public sealed class HC74ThrustReverser : HC74Feature
    {
        /// <summary>Leaf travel at full deployment (m) [I].</summary>
        public const float LeafTravel = 0.6f;

        static readonly AccessTools.FieldRef<JetNozzle, Transform> NozzleThrustTransform = HC74Reflect.Field<JetNozzle, Transform>("thrustTransform");

        readonly HC74ReverserLogic.Settings settings;
        readonly HC74ReverserLogic.Engine[] state = new HC74ReverserLogic.Engine[HC74Names.EngineCount];
        readonly Transform[] leaves = new Transform[HC74Names.EngineCount];
        readonly Vector3[] leafRest = new Vector3[HC74Names.EngineCount];
        bool visualsFound, leavesMoved;

        public HC74ThrustReverser(HC74AircraftController owner) : base(owner, "ThrustReverser")
        {
            settings = HC74ReverserLogic.Settings.From(owner.Config);
        }

        public HC74ReverserLogic.Settings Settings => settings;
        /// <summary>Reverser position 0..1 of engine index 0..3 (frozen API: HC74ThrustReverser.Position[4]).</summary>
        public float Position(int index) => index >= 0 && index < state.Length ? state[index].Position : 0f;

        bool SwitchOn => HC74Plugin.On(HC74Plugin.ThrustReverser);

        public override bool Enabled => owner.Mode == HC74SimMode.Local || owner.Mode == HC74SimMode.Remote;

        protected internal override void OnModeChanged(HC74SimMode previous, HC74SimMode current)
        {
            if (current == HC74SimMode.Preview || current == HC74SimMode.None) RestoreNative();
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
                var t = host != null ? FindDeep(host, HC74Names.Reversers[i]) : null;
                leaves[i] = t;
                if (t != null) { leafRest[i] = t.localPosition; found++; }
            }
            if (found < leaves.Length)
                HC74Log.WarnOnce("reverser:leaves", $"{found} of {leaves.Length} reverser leaf markers found; the reverse force works without the missing visuals.");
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
            bool local = owner.Mode == HC74SimMode.Local;
            var inputs = a.GetInputs();
            Vector3 vel = a.rb != null ? a.rb.velocity : Vector3.zero;
            var input = new HC74ReverserLogic.Inputs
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

            var aggregate = HC74ReverseState.Disarmed;
            var aggInhibit = HC74ReverseInhibit.None;
            for (int i = 0; i < state.Length; i++)
            {
                var e = p.GetEngine(i);
                if (e == null) continue;
                state[i].Bound = e.Bound;
                state[i].Operable = e.Bound && !e.Detached;
                var r = HC74ReverserLogic.Step(settings, input, ref state[i], dt);
                e.ReversePosition = state[i].Position;
                e.ReverseForce = 0f;
                if (local && r.ForceScale > 0f) e.ReverseForce = ApplyForce(e, r.ForceScale);
                e.ReverseState = (HC74ReverseState)(int)r.State;
                e.ReverseInhibit = (HC74ReverseInhibit)(int)r.Inhibit;
                if (e.ReverseState > aggregate) aggregate = e.ReverseState;
                if (e.ReverseState != HC74ReverseState.Deployed) aggInhibit |= e.ReverseInhibit;
            }
            p.PublishReverse(aggregate, aggInhibit);
        }

        float ApplyForce(HC74Engine e, float scale)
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
