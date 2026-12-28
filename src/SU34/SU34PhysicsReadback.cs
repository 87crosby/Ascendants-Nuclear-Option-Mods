// SU34PhysicsReadback (RUNTIME.md feature 12, REWRITE of the CI-109 L71 read-back with the prop / spinner block removed): one log line per
// locally simulated Su-34, ReadbackDelaySteps physics steps after the first complex-physics step (after SetComplexPhysics, the mass-centre
// binding and the root-tensor write): root body mass, inertiaTensor, inertiaTensorRotation, automaticInertiaTensor, centerOfMass (root
// local and aircraft-root frame), solverIterations / solverVelocityIterations, maxAngularVelocity; Time.fixedDeltaTime and the physics
// defaults; the summed part mass and the mass-weighted CoM of all own bodies (the aircraft CG the readback battery compares with the plan).
// Read-only: no physics value is written. QA reflection: SU34AircraftController.Get(a).Readback (properties below).
using System;
using System.Globalization;
using UnityEngine;

namespace SU34Runtime
{
    public sealed class SU34PhysicsReadback : SU34Feature
    {
        int localSteps;

        public bool Logged { get; private set; }
        public float FixedDeltaTime { get; private set; } = float.NaN;
        public float RootMass { get; private set; } = float.NaN;
        public Vector3 RootInertiaTensor { get; private set; }
        public Quaternion RootInertiaTensorRotation { get; private set; } = Quaternion.identity;
        public Vector3 RootCenterOfMass { get; private set; }
        public int RootSolverIterations { get; private set; }
        public int RootSolverVelocityIterations { get; private set; }
        public float RootMaxAngularVelocity { get; private set; } = float.NaN;
        /// <summary>Sum of the masses of all own part bodies (kg) and their mass-weighted CoM in the aircraft root frame.</summary>
        public float TotalMass { get; private set; } = float.NaN;
        public Vector3 AircraftCg { get; private set; }
        public int Bodies { get; private set; }
        public string Text { get; private set; } = "";

        public SU34PhysicsReadback(SU34AircraftController owner) : base(owner, "PhysicsReadback") { }

        public override bool Enabled => !Logged && owner.Mode == SU34SimMode.Local;

        static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        static string F(Vector3 v) => SU34RootInertiaLogic.Format(v.x, v.y, v.z);
        static string F(Quaternion q) => SU34RootInertiaLogic.Format(q.x, q.y, q.z, q.w);

        protected override void FixedStep(float dt)
        {
            if (++localSteps <= SU34Config.PhysicsReadback.ReadbackDelaySteps) return;
            Logged = true;
            var a = Aircraft;
            if (a == null) return;
            FixedDeltaTime = Time.fixedDeltaTime;
            var root = a.rb;
            var tf = a.transform;
            string rootText = "(no root body)";
            if (root != null)
            {
                RootMass = root.mass; RootInertiaTensor = root.inertiaTensor; RootInertiaTensorRotation = root.inertiaTensorRotation;
                RootCenterOfMass = root.centerOfMass; RootSolverIterations = root.solverIterations; RootSolverVelocityIterations = root.solverVelocityIterations;
                RootMaxAngularVelocity = root.maxAngularVelocity;
                string auto;
                try { auto = root.automaticInertiaTensor ? "true" : "false"; } catch (Exception) { auto = "n/a"; }
                rootText = "mass " + F(RootMass) + " kg, inertiaTensor " + F(RootInertiaTensor) + " kg m2, inertiaTensorRotation " + F(RootInertiaTensorRotation) +
                    ", automaticInertiaTensor " + auto + ", centerOfMass " + F(RootCenterOfMass) + " (root frame " + F(tf.InverseTransformPoint(root.worldCenterOfMass)) +
                    "), solver " + RootSolverIterations + " / " + RootSolverVelocityIterations + ", maxAngularVelocity " + F(RootMaxAngularVelocity) + " rad/s";
            }
            // all own bodies (each part has its own body in complex physics; shared bodies counted once)
            double m = 0, x = 0, y = 0, z = 0; int bodies = 0;
            var seen = new System.Collections.Generic.HashSet<Rigidbody>();
            var lookup = a.partLookup;
            if (lookup != null)
                for (int i = 0; i < lookup.Count; i++)
                {
                    var p = lookup[i];
                    if (p == null || p.parentUnit != a || p.IsDetached()) continue;
                    var b = p.rb;
                    if (b == null || !seen.Add(b)) continue;
                    var c = tf.InverseTransformPoint(b.worldCenterOfMass);
                    m += b.mass; x += b.mass * c.x; y += b.mass * c.y; z += b.mass * c.z; bodies++;
                }
            Bodies = bodies; TotalMass = (float)m;
            AircraftCg = m > 0 ? new Vector3((float)(x / m), (float)(y / m), (float)(z / m)) : Vector3.zero;
            int defIter = -1, defVel = -1;
            try { defIter = Physics.defaultSolverIterations; defVel = Physics.defaultSolverVelocityIterations; } catch (Exception) { }
            Text = "fixedDeltaTime " + F(FixedDeltaTime) + " s, Physics.defaultSolverIterations " + defIter + " / " + defVel + "; root body: " + rootText +
                "; " + bodies + " own bodies, total " + F(TotalMass) + " kg, aircraft CG (root frame) " + F(AircraftCg) +
                "; root inertia design " + SU34RootInertia.DesignText;
            SU34Log.Info("physics read-back on " + owner.DisplayName + " [" + owner.Mode + "] " + localSteps + " steps after the first complex-physics step: " + Text + ".");
        }
    }
}
