// Use the provisional J35Names.RootInertia* tensor through J35Config.RootInertia whenever the J-35 is
// simulated here in complex physics. Why (CI-109 history, cause 1 of its failed 0.1.0 pass): the root body used the automatic tensor of its keel hull
// (roll 14.5 kg m2, 0.29 % of the aircraft), the star hub rang at the step rate and the parts detached.
//
// Native facts (decompiled Assembly-CSharp via game_api.py, read only; line numbers of the indexed build):
//   * Aircraft.SetComplexPhysics (Aircraft.cs:1348-1364): CreateRB on every part (the ROOT returns early at AeroPart.cs:321-328 after
//     rb.mass = its own part mass, :327; the other parts get their own bodies and leave the root compound), CreateJoints, simplePhysics =
//     false, then base.rb.ResetCenterOfMass() at :1359. Callers: SetLocalSim(true) :1305 (OnStartClient :1186), CheckPhysicsLod :1898
//     (simple -> complex when the camera comes within 10 km), AircraftSelectionMenu.SpawnPreview :465 (spawn-menu preview).
//   * Aircraft.SetSimplePhysics (Aircraft.cs:1366-1380): MergeWithParent, rb.mass = definition.mass (:1372), ResetCenterOfMass (:1373),
//     ResetInertiaTensor (:1374): the explicit tensor is lost and the merged body gets the automatic tensor of the whole aircraft, which
//     is right for simple physics. This feature idles there and writes again at the next SetComplexPhysics.
//   * Root-body mass writes in complex physics: AeroPart.CreateRB :327 (inside SetComplexPhysics, before this postfix) and
//     UnitPart.ModifyMass :273 (root fuel tank). Rigidbody.mass is a native Unity setter, so whether Unity rescales an explicit
//     tensor on a mass change is NOT verifiable offline: the ModifyMass postfix compares and re-writes, and counts the calls that found
//     the tensor changed (MassChanged = the in-game evidence). LandingGear.BreakWheel :507 writes attachedPart.rb.mass, but the J-35
//     gear are their own parts (NoseGear, MainGear_L/R, L15: own bodies, not the root). Native code never writes inertiaTensor
//     Any other change is caught by the per-step backstop (counted).
//   * Unity 2022.3.62f2 (the game): setting rb.inertiaTensor sets automaticInertiaTensor = false; ResetInertiaTensor sets it true.
//     UnityEngine.PhysicsModule has NO Physics.defaultSolverType API (only defaultSolverIterations / defaultSolverVelocityIterations);
//     the solver line reads the property by reflection when a build has it, else prints "n/a".
// Rule (owned J-35 only; local simulation or the never-networked spawn-menu preview; switch [Features] RootInertia, default on):
//   * postfix Aircraft.SetComplexPhysics at Priority.VeryLow (after J35MassCenters' root centre-of-mass binding, Priority.Normal, and
//     the lifecycle postfix that attaches the controller, Priority.Low): rb.inertiaTensor = (Pitch, Yaw, Roll), inertiaTensorRotation = q.
//   * postfix UnitPart.ModifyMass on the root body (complex physics only): write again when the tensor changed.
//   * per-step backstop (controller FixedUpdate, Local mode): compare, write on a change (counted, first one logged).
//   * logs: one line on the first write per aircraft (applied tensor, the native tensor found before the write, mass, centre of mass,
//     solver settings) and one line 60 s later (read-back + write counters). Preview: one line per session, no +60 s line.
//   * off / failed: nothing written back. Native resets resume.
using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace J35Runtime
{
    public static class J35RootInertia
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        /// <summary>Provisional root tensor from J35Config.RootInertia.</summary>
        public static readonly Vector3 Tensor = new Vector3(J35Config.RootInertia.Pitch, J35Config.RootInertia.Yaw, J35Config.RootInertia.Roll);
        public static readonly Quaternion Rotation = new Quaternion(J35Config.RootInertia.RotX, J35Config.RootInertia.RotY,
            J35Config.RootInertia.RotZ, J35Config.RootInertia.RotW);
        public static readonly bool DesignValid = J35RootInertiaLogic.Valid(J35Config.RootInertia.Pitch, J35Config.RootInertia.Yaw,
            J35Config.RootInertia.Roll, J35Config.RootInertia.RotX, J35Config.RootInertia.RotY, J35Config.RootInertia.RotZ, J35Config.RootInertia.RotW);

        // ---- session totals (QA harness reads these by reflection, like J35MassCenters.LastBound) -------------------------------
        public static int TotalWrites { get; private set; }
        public static int ComplexWrites { get; private set; }
        public static int MassWrites { get; private set; }
        public static int BackstopWrites { get; private set; }
        /// <summary>ModifyMass calls on the root body that found the tensor changed (evidence that Unity rescales on a mass change).</summary>
        public static int MassChanged { get; private set; }
        /// <summary>Last applied tensor / rotation as text ("(243, 256, 100)"), or null before the first write.</summary>
        public static string LastTensor { get; private set; }
        /// <summary>Last skip reason of a SetComplexPhysics hook (None = written).</summary>
        public static string LastSkip { get; private set; } = "NotRunYet";
        public static string DesignText => J35Names.RootInertiaMode + " " + J35RootInertiaLogic.Format(Tensor.x, Tensor.y, Tensor.z) +
            " rot " + J35RootInertiaLogic.Format(Rotation.x, Rotation.y, Rotation.z, Rotation.w) + (J35Names.RootInertiaProvisional ? " provisional" : "");

        internal enum Cause { Complex, Mass, Backstop }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = J35Plugin.BindSwitch("Features", "RootInertia", true,
                "The J-35 root Rigidbody keeps the explicit inertia tensor in complex physics (re-applied after the native " +
                "SetComplexPhysics / ResetCenterOfMass and after root mass changes). Off = whatever the native code leaves (SetSimplePhysics resets it to automatic).");
            if (J35Names.RootInertiaExplicit && !J35RootInertiaLogic.Realisable(Tensor.x, Tensor.y, Tensor.z))
                J35Log.WarnOnce("rootinertia:realisable", "design root tensor " + DesignText + " violates the principal-moment triangle inequality (applied anyway).");
        }

        static bool OwnedDefinition(Aircraft a)
        {
            var def = a != null ? a.definition : null;
            return def != null && string.Equals(def.jsonKey, J35Names.DefinitionKey, StringComparison.Ordinal) && a.gameObject.scene.IsValid();
        }

        /// <summary>Simulated on this peer: local simulation, or the never-networked spawn-menu preview (as J35MassCenters).</summary>
        static bool SimulatedHere(Aircraft a) => !a.networked || a.LocalSim;

        internal static J35RootInertiaSkip Decide(Aircraft a, bool complexReached)
        {
            return J35RootInertiaLogic.Decide(J35Plugin.On(Switch), J35Names.RootInertiaExplicit, DesignValid, SimulatedHere(a),
                a.simplePhysics, complexReached && a.rb != null);
        }

        /// <summary>True when the body's tensor or rotation differs from the design.</summary>
        internal static bool Differs(Rigidbody body)
        {
            Vector3 t = body.inertiaTensor;
            Quaternion q = body.inertiaTensorRotation;
            return J35RootInertiaLogic.Differs(t.x, t.y, t.z, Tensor.x, Tensor.y, Tensor.z, J35Config.RootInertia.RelTol)
                || J35RootInertiaLogic.RotationDiffers(q.x, q.y, q.z, q.w, Rotation.x, Rotation.y, Rotation.z, Rotation.w, J35Config.RootInertia.RotTolDeg);
        }

        internal static void Write(Rigidbody body, Cause cause)
        {
            body.inertiaTensor = Tensor;
            body.inertiaTensorRotation = Rotation;
            TotalWrites++;
            if (cause == Cause.Complex) ComplexWrites++;
            else if (cause == Cause.Mass) MassWrites++;
            else BackstopWrites++;
            LastTensor = J35RootInertiaLogic.Format(Tensor.x, Tensor.y, Tensor.z);
        }

        internal static void CountMassChanged() => MassChanged++;

        internal static void SetLastSkip(J35RootInertiaSkip s) => LastSkip = s.ToString();

        /// <summary>Body state as text: tensor, rotation, automatic flag, mass, centre of mass.</summary>
        internal static string Describe(Rigidbody body)
        {
            if (body == null) return "(no body)";
            Vector3 t = body.inertiaTensor; Quaternion q = body.inertiaTensorRotation; Vector3 c = body.centerOfMass;
            string auto;
            try { auto = body.automaticInertiaTensor ? "true" : "false"; } catch (Exception) { auto = "n/a"; }
            return "tensor " + J35RootInertiaLogic.Format(t.x, t.y, t.z) + " rot " + J35RootInertiaLogic.Format(q.x, q.y, q.z, q.w) +
                " automaticInertiaTensor " + auto + "; mass " + body.mass.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                " kg; centerOfMass " + J35RootInertiaLogic.Format(c.x, c.y, c.z);
        }

        static string solverText;

        /// <summary>Physics solver settings (Physics.defaultSolverType by reflection: no such API in Unity 2022.3.62f2).</summary>
        internal static string SolverText(Rigidbody body)
        {
            if (solverText == null)
            {
                string type;
                try
                {
                    var p = typeof(Physics).GetProperty("defaultSolverType", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    type = p != null ? Convert.ToString(p.GetValue(null, null), System.Globalization.CultureInfo.InvariantCulture) : "n/a (no API in this Unity build)";
                }
                catch (Exception e) { type = "n/a (" + e.GetType().Name + ")"; }
                solverText = "Physics.defaultSolverType " + type + "; defaultSolverIterations " + Physics.defaultSolverIterations +
                    " / velocity " + Physics.defaultSolverVelocityIterations + "; fixedDeltaTime " +
                    Time.fixedDeltaTime.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) + "; Unity " + Application.unityVersion;
            }
            return body == null ? solverText : solverText + "; root solverIterations " + body.solverIterations + " / " + body.solverVelocityIterations +
                ", maxAngularVelocity " + body.maxAngularVelocity.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Aircraft.SetComplexPhysics postfix body.</summary>
        internal static void OnComplexPhysics(Aircraft a)
        {
            if (!OwnedDefinition(a)) return;
            var feature = J35AircraftController.Get(a)?.RootInertia;
            if (feature != null) { feature.OnComplexPhysics(); return; }
            // no controller (its lifecycle hook failed): stateless write, logged once
            var s = Decide(a, complexReached: true);
            SetLastSkip(s);
            if (s != J35RootInertiaSkip.None) return;
            string before = Describe(a.rb);
            Write(a.rb, Cause.Complex);
            J35Log.InfoOnce("rootinertia:nocontroller", "root inertia (L55) applied without a controller on " + a.name + ": " + DesignText +
                "; before " + before + "; " + SolverText(a.rb));
        }

        /// <summary>UnitPart.ModifyMass postfix body: only the part whose body is the owned root body matters.</summary>
        internal static void OnModifyMass(UnitPart part)
        {
            if (!(part.parentUnit is Aircraft a)) return;
            var feature = J35AircraftController.Get(a)?.RootInertia;
            if (feature == null) return;
            var body = part.rb;
            if (body == null || !ReferenceEquals(body, a.rb)) return;
            feature.OnRootMassChanged(part);
        }
    }

    /// <summary>Per-aircraft state of the L55 root tensor: first-write and +60 s logs, write counters, per-step backstop.</summary>
    public sealed class J35RootInertiaFeature : J35Feature
    {
        public J35RootInertiaFeature(J35AircraftController owner) : base(owner, "RootInertia") { J35RootInertia.EnsureInitialized(); }

        /// <summary>The first SetComplexPhysics postfix has run for this aircraft (before it the parts are still merged: never write).</summary>
        public bool ComplexReached { get; private set; }
        /// <summary>Time.time of the first SetComplexPhysics postfix that applied (wrote or found) the design tensor (-1 = none yet).</summary>
        public float FirstApplyTime { get; private set; } = -1f;
        public int ComplexWrites { get; private set; }
        public int MassWrites { get; private set; }
        public int MassChanged { get; private set; }
        public int BackstopWrites { get; private set; }
        public string LastSkip { get; private set; } = "NotRunYet";
        /// <summary>Native tensor found by the first SetComplexPhysics postfix, before the write (text).</summary>
        public string NativeBeforeFirstWrite { get; private set; }
        public bool SecondLogDone { get; private set; }
        int stepCounter;
        bool firstLogDone;

        public override bool Enabled => J35Plugin.On(J35RootInertia.Switch) && (owner.Mode == J35SimMode.Local || owner.Mode == J35SimMode.Preview);

        J35RootInertiaSkip Decide() => J35RootInertia.Decide(Aircraft, ComplexReached);

        internal void OnComplexPhysics()
        {
            if (Failed) return;
            try
            {
                ComplexReached = true;
                var s = Decide();
                LastSkip = s.ToString();
                J35RootInertia.SetLastSkip(s);
                if (s != J35RootInertiaSkip.None)
                {
                    if (s != J35RootInertiaSkip.SwitchOff && s != J35RootInertiaSkip.NotSimulated)
                        J35Log.InfoOnce("rootinertia:skip:" + s, "root inertia (L55) not applied: " + s + " (design " + J35RootInertia.DesignText + ").");
                    return;
                }
                var body = Aircraft.rb;
                bool changed = J35RootInertia.Differs(body);
                string before = firstLogDone ? null : J35RootInertia.Describe(body);
                if (changed) { J35RootInertia.Write(body, J35RootInertia.Cause.Complex); ComplexWrites++; }
                if (FirstApplyTime < 0f) FirstApplyTime = Time.time;
                if (!firstLogDone)
                {
                    firstLogDone = true;
                    NativeBeforeFirstWrite = before;
                    string msg = "root inertia (L55) on " + owner.DisplayName + " [" + owner.Mode + "] at SetComplexPhysics: design " + J35RootInertia.DesignText +
                        (changed ? " written" : " already present (no write)") + "; native before: " + before + "; after: " + J35RootInertia.Describe(body) +
                        "; " + J35RootInertia.SolverText(body);
                    if (owner.Mode == J35SimMode.Preview) J35Log.InfoOnce("rootinertia:preview", msg);
                    else J35Log.Info(msg);
                }
                else
                {
                    J35Log.Verbose("root inertia (L55) on " + owner.DisplayName + ": SetComplexPhysics again (" + (changed ? "written" : "unchanged") +
                        "), complex writes " + ComplexWrites + ".");
                }
            }
            catch (Exception e) { Fail(e); }
        }

        internal void OnRootMassChanged(UnitPart part)
        {
            if (Failed) return;
            try
            {
                if (Decide() != J35RootInertiaSkip.None) return;
                var body = Aircraft.rb;
                if (!J35RootInertia.Differs(body)) return;
                MassChanged++;
                J35RootInertia.CountMassChanged();
                if (MassChanged == 1)
                    J35Log.Info("root inertia (L55) on " + owner.DisplayName + ": a root mass change (" + part.name + ") moved the tensor to " +
                        J35RootInertia.Describe(body) + "; design written again (counted from here on, no further lines).");
                J35RootInertia.Write(body, J35RootInertia.Cause.Mass);
                MassWrites++;
            }
            catch (Exception e) { Fail(e); }
        }

        protected override void FixedStep(float dt)
        {
            if (owner.Mode != J35SimMode.Local) return;
            if (Decide() == J35RootInertiaSkip.None && ++stepCounter >= J35Config.RootInertia.BackstopEverySteps)
            {
                stepCounter = 0;
                var body = Aircraft.rb;
                if (J35RootInertia.Differs(body))
                {
                    if (BackstopWrites == 0)
                        J35Log.Warn("root inertia (L55) backstop on " + owner.DisplayName + ": the root tensor changed outside the hooked native calls: " +
                            J35RootInertia.Describe(body) + "; design written again (counted from here on, no further lines).");
                    J35RootInertia.Write(body, J35RootInertia.Cause.Backstop);
                    BackstopWrites++;
                }
            }
            if (J35RootInertiaLogic.LogDue(Time.time, FirstApplyTime, J35Config.RootInertia.SecondLogDelay, SecondLogDone))
            {
                SecondLogDone = true;
                var body = Aircraft.rb;
                J35Log.Info("root inertia (L55) +" + J35Config.RootInertia.SecondLogDelay.ToString("0", System.Globalization.CultureInfo.InvariantCulture) +
                    " s on " + owner.DisplayName + ": " + J35RootInertia.Describe(body) + "; simplePhysics " + Aircraft.simplePhysics +
                    "; writes complex " + ComplexWrites + ", mass " + MassWrites + " (changed by native " + MassChanged + "), backstop " + BackstopWrites +
                    "; design " + J35RootInertia.DesignText + "; " + J35RootInertia.SolverText(body));
            }
        }

        protected internal override void OnModeChanged(J35SimMode previous, J35SimMode current)
        {
            // Remote (simple physics, network-driven): native automatic tensor; the next SetComplexPhysics postfix writes again.
            stepCounter = 0;
        }

        // Nothing to restore: the 0.1.0 prefab carries the design tensor (builder Need) and the native resets resume without this feature.
        protected override void RestoreNative() { }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class J35Patch_RootInertiaComplex
    {
        static bool Prepare() { J35RootInertia.EnsureInitialized(); return true; }

        // after J35MassCenters (Normal: root centre of mass) and the lifecycle postfix (Low: attaches the controller)
        [HarmonyPriority(Priority.VeryLow)]
        static void Postfix(Aircraft __instance)
        {
            try { J35RootInertia.OnComplexPhysics(__instance); }
            catch (Exception e) { J35Log.WarnOnce("rootinertia:complex", "root inertia (SetComplexPhysics) failed; native tensor kept: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.ModifyMass))]
    static class J35Patch_RootInertiaMass
    {
        static bool Prepare() { J35RootInertia.EnsureInitialized(); return true; }

        [HarmonyPriority(Priority.VeryLow)]
        static void Postfix(UnitPart __instance)
        {
            try { if (__instance != null) J35RootInertia.OnModifyMass(__instance); }
            catch (Exception e) { J35Log.WarnOnce("rootinertia:mass", "root inertia (ModifyMass) failed: " + e.Message); }
        }
    }
}
