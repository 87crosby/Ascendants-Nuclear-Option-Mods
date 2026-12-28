// OA190PhysicsReadback (lead ruling L71, build round b4, 0.1.3): one read-back log line per locally simulated OA-190 in complex physics,
// recording the rigid-body values that set the effective prop torque on the airframe. L71: Aircraft.CheckPhysicsLod has no caller in
// babdd626, so the player and every host AI fly complex physics; there the native blade aero torque reaches the airframe through the
// OA190_spinner body, whose angular speed PhysX clamps to Rigidbody.maxAngularVelocity each step, which caps the passed axial torque near
// I_ax x maxAngularVelocity / fixedDeltaTime (diag3: about 7.5-8.0 kN m, measured 7.8-8.0 kN m at the spinner joint) against P / omega up
// to 12 kN m. Recorded, not uncapped.
//
// Logged once, OA190Config.PhysicsReadback.ReadbackDelaySteps physics steps after the first Local (complex-physics) controller step, i.e. after
// SetComplexPhysics, the L55 root-tensor write and the air-spawn preset frame:
//   Time.fixedDeltaTime, Physics.defaultMaxAngularSpeed;
//   root body: mass, inertiaTensor, inertiaTensorRotation, automaticInertiaTensor, maxAngularVelocity;
//   spinner body (part OA190Names.Prop): the same, plus I_ax = the inertia about the prop axis (ConstantSpeedProp transform forward, taken into
//   the principal frame by Inverse(rb.rotation x rb.inertiaTensorRotation)) and the cap I_ax x maxAngularVelocity / fixedDeltaTime.
// Read-only: no physics value is written. QA reflection: OA190AircraftController.Get(a).Readback (properties below).
using System;
using System.Globalization;
using UnityEngine;

namespace OA190Runtime
{
    public sealed class OA190PhysicsReadback : OA190Feature
    {
        int localSteps;

        public bool Logged { get; private set; }
        public float FixedDeltaTime { get; private set; } = float.NaN;
        public float RootMass { get; private set; } = float.NaN;
        public Vector3 RootInertiaTensor { get; private set; }
        public Quaternion RootInertiaTensorRotation { get; private set; } = Quaternion.identity;
        public float RootMaxAngularVelocity { get; private set; } = float.NaN;
        public float SpinnerMass { get; private set; } = float.NaN;
        public Vector3 SpinnerInertiaTensor { get; private set; }
        public Quaternion SpinnerInertiaTensorRotation { get; private set; } = Quaternion.identity;
        public float SpinnerMaxAngularVelocity { get; private set; } = float.NaN;
        /// <summary>Spinner inertia about the prop axis (kg m2).</summary>
        public float SpinnerAxialInertia { get; private set; } = float.NaN;
        /// <summary>I_ax x maxAngularVelocity / fixedDeltaTime (N m): the L71 complex-physics prop torque cap estimate.</summary>
        public float SpinnerTorqueCapNm { get; private set; } = float.NaN;
        public string Text { get; private set; } = "";

        public OA190PhysicsReadback(OA190AircraftController owner) : base(owner, "PhysicsReadback") { }

        public override bool Enabled => !Logged && owner.Mode == OA190SimMode.Local;

        static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        static string F(Vector3 v) => OA190RootInertiaLogic.Format(v.x, v.y, v.z);
        static string F(Quaternion q) => OA190RootInertiaLogic.Format(q.x, q.y, q.z, q.w);

        static string Body(Rigidbody b)
        {
            if (b == null) return "(no body)";
            string auto;
            try { auto = b.automaticInertiaTensor ? "true" : "false"; } catch (Exception) { auto = "n/a"; }
            return "mass " + F(b.mass) + " kg, inertiaTensor " + F(b.inertiaTensor) + " kg m2, inertiaTensorRotation " + F(b.inertiaTensorRotation) +
                ", automaticInertiaTensor " + auto + ", maxAngularVelocity " + F(b.maxAngularVelocity) + " rad/s";
        }

        protected override void FixedStep(float dt)
        {
            if (++localSteps <= OA190Config.PhysicsReadback.ReadbackDelaySteps) return;
            Logged = true;
            var a = Aircraft;
            if (a == null) return;
            FixedDeltaTime = Time.fixedDeltaTime;
            Rigidbody root = a.rb;
            var spinPart = owner.Parts.Find(OA190Names.Prop);
            Rigidbody spin = spinPart != null ? spinPart.rb : null;
            var prop = owner.Parts.FindComponent<ConstantSpeedProp>(OA190Names.Prop);
            if (root != null)
            {
                RootMass = root.mass; RootInertiaTensor = root.inertiaTensor; RootInertiaTensorRotation = root.inertiaTensorRotation;
                RootMaxAngularVelocity = root.maxAngularVelocity;
            }
            string spinText;
            if (spin == null) spinText = "no " + OA190Names.Prop + " body";
            else if (ReferenceEquals(spin, root)) spinText = OA190Names.Prop + " shares the root body (merged / mass-0 part): no separate cap";
            else
            {
                SpinnerMass = spin.mass; SpinnerInertiaTensor = spin.inertiaTensor; SpinnerInertiaTensorRotation = spin.inertiaTensorRotation;
                SpinnerMaxAngularVelocity = spin.maxAngularVelocity;
                Vector3 axisWorld = prop != null ? prop.transform.forward : spin.transform.forward;
                Vector3 aLocal = Quaternion.Inverse(spin.rotation * spin.inertiaTensorRotation) * axisWorld;
                Vector3 t = spin.inertiaTensor;
                SpinnerAxialInertia = OA190ReadbackLogic.AxialInertia(t.x, t.y, t.z, aLocal.x, aLocal.y, aLocal.z);
                SpinnerTorqueCapNm = OA190ReadbackLogic.TorqueCap(SpinnerAxialInertia, spin.maxAngularVelocity, Time.fixedDeltaTime);
                spinText = OA190Names.Prop + " body: " + Body(spin) + "; prop-axis inertia I_ax " + F(SpinnerAxialInertia) + " kg m2 (axis " +
                    (prop != null ? "ConstantSpeedProp forward" : "part forward") + ", principal-frame components " + F(aLocal) + "); torque cap I_ax x " +
                    "maxAngularVelocity / fixedDeltaTime = " + F(SpinnerTorqueCapNm) + " N m";
            }
            float defMax = float.NaN;
            try { defMax = Physics.defaultMaxAngularSpeed; } catch (Exception) { }
            Text = "fixedDeltaTime " + F(FixedDeltaTime) + " s, Physics.defaultMaxAngularSpeed " + F(defMax) + " rad/s; root body: " + Body(root) + "; " + spinText;
            OA190Log.Info("physics read-back (L71) on " + owner.DisplayName + " [" + owner.Mode + "] " + localSteps + " steps after the first complex-physics step: " +
                Text + ".");
        }
    }
}
