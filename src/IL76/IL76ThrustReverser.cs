// IL76ThrustReverser (R0b port of HC-74 0.6.0 HC74ThrustReverser): ground-only reverse thrust on the FITTED engines only
// ([Reverser] Engines, default "1,4" = the outboard pair; brief s2 / REF: landing use). Decisions: IL76ReverserLogic (pure, tested).
// Force (simulating peer only): F = ForceFactor x position x max(0, Turbofan.GetThrust()) at the JetNozzle thrustTransform, along
// -thrustTransform.forward, on the engine host part's body; the native nozzle keeps pushing +T, so the net is (1 - ForceFactor) T.
// Arming (player): gear down, weight on wheels, radarAlt <= RadarAltMaxM, brake >= BrakeMin and throttle >= ThrottleMin, latched
// once speed >= LatchSpeedMin. AI: ControlsFilter.ReverseThrust stays false; the AI never holds brake + throttle, so it never arms.
// Visual: IL76_Reverser_<n> markers slide aft LeafTravel x position on every peer (missing markers = force without visual).
// Switch [Features] ThrustReverser; off or failure = no force, engines report FeatureOff, markers at rest.
using System;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace IL76Runtime
{
    public sealed class IL76ThrustReverser : IL76Feature
    {
        public const float LeafTravel = 0.6f;
        public static ConfigEntry<bool> Switch;
        public static ConfigEntry<string> EnginesEntry;
        public static ConfigEntry<float> ForceFactorEntry;
        static bool initialized;

        static readonly AccessTools.FieldRef<JetNozzle, Transform> NozzleThrustTransform = IL76Reflect.Field<JetNozzle, Transform>("thrustTransform");

        readonly IL76ReverserLogic.Settings settings = new IL76ReverserLogic.Settings();
        readonly IL76ReverserLogic.Engine[] state = new IL76ReverserLogic.Engine[IL76Keys.EngineCount];
        readonly Transform[] leaves = new Transform[IL76Keys.EngineCount];
        readonly Vector3[] leafRest = new Vector3[IL76Keys.EngineCount];
        bool visualsFound, leavesMoved;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = IL76Plugin.BindSwitch("Features", "ThrustReverser", true,
                "Ground-only thrust reverse on the fitted engines ([Reverser] Engines): hold brake + throttle >= 0.25 on the ground (gear down, weight on " +
                "wheels, radar alt <= 2 m, speed >= 3 m/s). Off = native (no reverse).");
            EnginesEntry = IL76Plugin.BindString("Reverser", "Engines", IL76Config.Reverser.DefaultEngines,
                "Engine numbers (1 = outer L .. 4 = outer R) with a reverser. Default 1,4 (outboard pair). Empty or invalid = 1,4.");
            ForceFactorEntry = IL76Plugin.BindFloat("Reverser", "ForceFactor", IL76Config.Reverser.ForceFactor,
                "Reverse force / native thrust at full deployment (net thrust = 1 - factor; 1.4 = -0.40 T). Clamped 0..2.");
        }

        public IL76ThrustReverser(IL76AircraftController owner) : base(owner, "ThrustReverser")
        {
            EnsureInitialized();
            float f = ForceFactorEntry != null ? ForceFactorEntry.Value : IL76Config.Reverser.ForceFactor;
            settings.ForceFactor = float.IsNaN(f) ? IL76Config.Reverser.ForceFactor : Mathf.Clamp(f, 0f, 2f);
            settings.RadarAltMax = IL76Config.Reverser.RadarAltMaxM;
        }

        public IL76ReverserLogic.Settings Settings => settings;
        public float Position(int index) => index >= 0 && index < state.Length ? state[index].Position : 0f;

        public override bool Enabled => owner.Mode == IL76SimMode.Local || owner.Mode == IL76SimMode.Remote;

        protected internal override void OnModeChanged(IL76SimMode previous, IL76SimMode current)
        {
            if (current == IL76SimMode.Preview || current == IL76SimMode.None) RestoreNative();
        }

        void FindLeaves()
        {
            visualsFound = true;
            var p = owner.Propulsion;
            if (p == null) return;
            int found = 0, fitted = 0;
            for (int i = 0; i < leaves.Length; i++)
            {
                var e = p.GetEngine(i);
                if (e == null || !e.ReverserFitted) continue;
                fitted++;
                string n = IL76Keys.ReverserPrefix + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var t = IL76Propulsion.FindDeep(e.NacellePart != null ? e.NacellePart.transform : null, n)
                    ?? IL76Propulsion.FindDeep(e.HostPart != null ? e.HostPart.transform : null, n);
                leaves[i] = t;
                if (t != null) { leafRest[i] = t.localPosition; found++; }
            }
            if (found < fitted)
                IL76Log.WarnOnce("reverser:leaves", $"{found} of {fitted} reverser markers ({IL76Keys.ReverserPrefix}<n>) found; the reverse force works without the missing visuals.");
        }

        protected override void FixedStep(float dt)
        {
            var a = Aircraft;
            var p = owner.Propulsion;
            if (a == null || p == null) return;
            p.EnsureSetup();
            if (p.GetEngine(0) == null) return;
            if (!visualsFound) FindLeaves();
            bool local = owner.Mode == IL76SimMode.Local;
            var inputs = a.GetInputs();
            Vector3 vel = a.rb != null ? a.rb.linearVelocity : Vector3.zero;
            var input = new IL76ReverserLogic.Inputs
            {
                FeatureOn = IL76Plugin.On(Switch),
                GearDown = a.gearDeployed,
                WeightOnWheels = p.WeightOnWheels,
                RadarAlt = a.radarAlt,
                Brake = inputs != null ? inputs.brake : 0f,
                Throttle = inputs != null ? inputs.throttle : 0f,
                Speed = a.speed,
                ForwardSpeed = Vector3.Dot(vel, a.transform.forward),
            };
            var aggregate = IL76ReverseState.Disarmed;
            var aggInhibit = IL76ReverseInhibit.None;
            for (int i = 0; i < state.Length; i++)
            {
                var e = p.GetEngine(i);
                if (e == null) continue;
                if (!e.ReverserFitted)
                {
                    e.ReverseState = IL76ReverseState.Disarmed; e.ReverseInhibit = IL76ReverseInhibit.NotFitted;
                    e.ReversePosition = 0f; e.ReverseForce = 0f;
                    continue;
                }
                state[i].Bound = e.Bound;
                state[i].Operable = e.Bound && !e.Detached && !e.Failed;
                var r = IL76ReverserLogic.Step(settings, input, ref state[i], dt);
                e.ReversePosition = state[i].Position;
                e.ReverseForce = 0f;
                if (local && r.ForceScale > 0f) e.ReverseForce = ApplyForce(e, r.ForceScale);
                e.ReverseState = (IL76ReverseState)(int)r.State;
                e.ReverseInhibit = (IL76ReverseInhibit)(int)r.Inhibit;
                if (e.ReverseState > aggregate) aggregate = e.ReverseState;
                if (e.ReverseState != IL76ReverseState.Deployed) aggInhibit |= e.ReverseInhibit;
            }
            p.PublishReverse(aggregate, aggInhibit);
        }

        float ApplyForce(IL76Engine e, float scale)
        {
            if (e.Turbofan == null || e.Nozzle == null) return 0f;
            float thrust = Math.Max(0f, e.Turbofan.GetThrust());
            if (!(thrust > 0f)) return 0f;
            var tt = NozzleThrustTransform != null ? NozzleThrustTransform(e.Nozzle) : null;
            if (tt == null) tt = e.Nozzle.transform;
            var rb = e.HostPart != null && e.HostPart.rb != null ? e.HostPart.rb : Aircraft.rb;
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
                var host = owner.Propulsion?.GetEngine(i)?.NacellePart ?? owner.Propulsion?.GetEngine(i)?.HostPart;
                if (t == null || host == null) continue;
                float pos = state[i].Position;
                Vector3 aft = t.parent != null ? t.parent.InverseTransformDirection(-host.transform.forward) : Vector3.back;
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
