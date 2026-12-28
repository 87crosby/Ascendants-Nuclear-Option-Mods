// Y20ThrustReverser (R0b port of HC-74 0.6.0 HC74ThrustReverser): ground-only reverse thrust on the FITTED engines only
// ([Reverser] Engines, default "1,4" = the outboard pair; brief s2 / REF: landing use). Decisions: Y20ReverserLogic (pure, tested).
// Force (simulating peer only): F = ForceFactor x position x max(0, Turbofan.GetThrust()) at the JetNozzle thrustTransform, along
// -thrustTransform.forward, on the engine host part's body; the native nozzle keeps pushing +T, so the net is (1 - ForceFactor) T.
// Arming (player): gear down, weight on wheels, radarAlt <= RadarAltMaxM, brake >= BrakeMin and throttle >= ThrottleMin, latched
// once speed >= LatchSpeedMin. AI: ControlsFilter.ReverseThrust stays false; the AI never holds brake + throttle, so it never arms.
// Visual: authored EnRev sleeves (near + medium), or a common marker if the art supplies one.
// Switch [Features] ThrustReverser; off or failure = no force, engines report FeatureOff, markers at rest.
using System;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace Y20Runtime
{
    public sealed class Y20ThrustReverser : Y20Feature
    {
        public const float LeafTravel = 0.6f;
        public static ConfigEntry<bool> Switch;
        public static ConfigEntry<string> EnginesEntry;
        public static ConfigEntry<float> ForceFactorEntry;
        static bool initialized;

        static readonly AccessTools.FieldRef<JetNozzle, Transform> NozzleThrustTransform = Y20Reflect.Field<JetNozzle, Transform>("thrustTransform");

        readonly Y20ReverserLogic.Settings settings = new Y20ReverserLogic.Settings();
        readonly Y20ReverserLogic.Engine[] state = new Y20ReverserLogic.Engine[Y20Keys.EngineCount];
        // A sleeve is an existing render-only child of the engine. Never move the nozzle, the
        // engine part, the inlet or any colliders. LOD2 has no separate reverser geometry.
        readonly Transform[] leaves = new Transform[2 * Y20Keys.EngineCount];
        readonly Vector3[] leafRest = new Vector3[2 * Y20Keys.EngineCount];
        bool visualsFound, leavesMoved;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = Y20Plugin.BindSwitch("Features", "ThrustReverser", true,
                "Ground-only thrust reverse on the fitted engines ([Reverser] Engines): hold brake + throttle >= 0.25 on the ground (gear down, weight on " +
                "wheels, radar alt <= 2 m, speed >= 3 m/s). Off = native (no reverse).");
            EnginesEntry = Y20Plugin.BindString("Reverser", "Engines", Y20Config.Reverser.DefaultEngines,
                "Engine numbers (1 = outer L .. 4 = outer R) with a reverser. Default 1,4 (outboard pair). Empty or invalid = 1,4.");
            ForceFactorEntry = Y20Plugin.BindFloat("Reverser", "ForceFactor", Y20Config.Reverser.ForceFactor,
                "Reverse force / native thrust at full deployment (net thrust = 1 - factor; 1.4 = -0.40 T). Clamped 0..2.");
        }

        public Y20ThrustReverser(Y20AircraftController owner) : base(owner, "ThrustReverser")
        {
            EnsureInitialized();
            float f = ForceFactorEntry != null ? ForceFactorEntry.Value : Y20Config.Reverser.ForceFactor;
            settings.ForceFactor = float.IsNaN(f) ? Y20Config.Reverser.ForceFactor : Mathf.Clamp(f, 0f, 2f);
            settings.RadarAltMax = Y20Config.Reverser.RadarAltMaxM;
        }

        public Y20ReverserLogic.Settings Settings => settings;
        public float Position(int index) => index >= 0 && index < state.Length ? state[index].Position : 0f;

        public override bool Enabled => owner.Mode == Y20SimMode.Local || owner.Mode == Y20SimMode.Remote;

        protected internal override void OnModeChanged(Y20SimMode previous, Y20SimMode current)
        {
            if (current == Y20SimMode.Preview || current == Y20SimMode.None) RestoreNative();
        }

        void FindLeaves()
        {
            visualsFound = true;
            var p = owner.Propulsion;
            if (p == null) return;
            int found = 0, fitted = 0;
            for (int i = 0; i < state.Length; i++)
            {
                var e = p.GetEngine(i);
                if (e == null || !e.ReverserFitted) continue;
                fitted++;
                string n = Y20Keys.ReverserPrefix + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var t = Y20Propulsion.FindDeep(e.NacellePart != null ? e.NacellePart.transform : null, n)
                    ?? Y20Propulsion.FindDeep(e.HostPart != null ? e.HostPart.transform : null, n);
                if (t != null)
                {
                    leaves[i] = t;
                    leafRest[i] = t.localPosition;
                    found++;
                    continue;
                }
                string key = Y20Keys.EngineKeys[i];
                var engine = owner.Parts.Find(key);
                if (engine == null) continue;
                for (int lod = 0; lod < 2; lod++)
                {
                    var sleeve = Y20Propulsion.FindDeep(engine.transform, "EnRev_" + key + (lod == 0 ? "" : "_LOD1"));
                    if (sleeve == null || sleeve.GetComponent<MeshRenderer>() == null ||
                        sleeve.childCount != 0 || sleeve.GetComponent<Collider>() != null) continue;
                    int slot = i + lod * state.Length;
                    leaves[slot] = sleeve;
                    leafRest[slot] = sleeve.localPosition;
                    if (lod == 0) found++;
                }
            }
            if (found < fitted)
                Y20Log.WarnOnce("reverser:leaves", $"{found} of {fitted} reverser sleeves found; the reverse force works without the missing visuals.");
            else Y20Log.Verbose($"{owner.DisplayName}: {found}/{fitted} reverser sleeves bound.");
        }

        protected override void FixedStep(float dt)
        {
            var a = Aircraft;
            var p = owner.Propulsion;
            if (a == null || p == null) return;
            p.EnsureSetup();
            if (p.GetEngine(0) == null) return;
            if (!visualsFound) FindLeaves();
            bool local = owner.Mode == Y20SimMode.Local;
            var inputs = a.GetInputs();
            Vector3 vel = a.rb != null ? a.rb.linearVelocity : Vector3.zero;
            var input = new Y20ReverserLogic.Inputs
            {
                FeatureOn = Y20Plugin.On(Switch),
                GearDown = a.gearDeployed,
                WeightOnWheels = p.WeightOnWheels,
                RadarAlt = a.radarAlt,
                Brake = inputs != null ? inputs.brake : 0f,
                Throttle = inputs != null ? inputs.throttle : 0f,
                Speed = a.speed,
                ForwardSpeed = Vector3.Dot(vel, a.transform.forward),
            };
            var aggregate = Y20ReverseState.Disarmed;
            var aggInhibit = Y20ReverseInhibit.None;
            for (int i = 0; i < state.Length; i++)
            {
                var e = p.GetEngine(i);
                if (e == null) continue;
                if (!e.ReverserFitted)
                {
                    e.ReverseState = Y20ReverseState.Disarmed; e.ReverseInhibit = Y20ReverseInhibit.NotFitted;
                    e.ReversePosition = 0f; e.ReverseForce = 0f;
                    continue;
                }
                state[i].Bound = e.Bound;
                state[i].Operable = e.Bound && !e.Detached && !e.Failed;
                var r = Y20ReverserLogic.Step(settings, input, ref state[i], dt);
                e.ReversePosition = state[i].Position;
                e.ReverseForce = 0f;
                if (local && r.ForceScale > 0f) e.ReverseForce = ApplyForce(e, r.ForceScale);
                e.ReverseState = (Y20ReverseState)(int)r.State;
                e.ReverseInhibit = (Y20ReverseInhibit)(int)r.Inhibit;
                if (e.ReverseState > aggregate) aggregate = e.ReverseState;
                if (e.ReverseState != Y20ReverseState.Deployed) aggInhibit |= e.ReverseInhibit;
            }
            p.PublishReverse(aggregate, aggInhibit);
        }

        float ApplyForce(Y20Engine e, float scale)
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
                if (t == null) continue;
                float pos = state[i % state.Length].Position;
                // Both engine visual frames have local +Z forward, even when the inlet detaches.
                t.localPosition = leafRest[i] + Vector3.back * (LeafTravel * pos);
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
