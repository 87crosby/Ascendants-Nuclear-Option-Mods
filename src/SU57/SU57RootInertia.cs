// SU57RootInertia (CI-109 L55 pattern; Su-57 design.json mass.rootInertiaTensor, provisional 39300 / 38200 / 7600 kg m2): the root Rigidbody carries the EXPLICIT design inertia tensor
// (design.json 1.4 mass.rootInertiaTensor -> generated SU57Names.RootInertia* -> SU57Config.RootInertia) whenever the Su-57 is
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
//     UnitPart.ModifyMass :273 (root fuel tank: FuelTank.UseFuel :225 / Refuel :136 / LeakFuel :327; hardpoint stores on root
//     hardpoints). Rigidbody.mass is a native Unity setter (not in the decompiled game code), so whether Unity rescales an explicit
//     tensor on a mass change is NOT verifiable offline: the ModifyMass postfix compares and re-writes, and counts the calls that found
//     the tensor changed (MassChanged = the in-game evidence). LandingGear.BreakWheel :507 writes attachedPart.rb.mass, but the Su-57
//     gear are their own parts (NoseGear, MainGear_L/R, L15: own bodies, not the root). Native code never writes inertiaTensor
//     (refs: reads only, Missile.cs:842/:939, GroundVehicle.cs:1090). Any other change is caught by the per-step backstop (counted).
//   * Unity 2022.3.62f2 (the game): setting rb.inertiaTensor sets automaticInertiaTensor = false; ResetInertiaTensor sets it true.
//     UnityEngine.PhysicsModule has NO Physics.defaultSolverType API (only defaultSolverIterations / defaultSolverVelocityIterations);
//     the solver line reads the property by reflection when a build has it, else prints "n/a". Installed PhysicsManager (offline,
//     D:\SU57-work\b2\runtime\evidence\physics_settings.json): m_SolverType 0 = PGS, iterations 6 / 1, maxAngularSpeed 14, dt 1/60.
// Rule (owned Su-57 only; local simulation or the never-networked spawn-menu preview; switch [Features] RootInertia, default on):
//   * postfix Aircraft.SetComplexPhysics at Priority.VeryLow (after SU57MassCenters' root centre-of-mass binding, Priority.Normal, and
//     the lifecycle postfix that attaches the controller, Priority.Low): rb.inertiaTensor = (Pitch, Yaw, Roll), inertiaTensorRotation = q.
//   * postfix UnitPart.ModifyMass on the root body (complex physics only): write again when the tensor changed.
//   * per-step backstop (controller FixedUpdate, Local mode): compare, write on a change (counted, first one logged).
//   * logs: one line on the first write per aircraft (applied tensor, the native tensor found before the write, mass, centre of mass,
//     solver settings) and one line 60 s later (read-back + write counters). Preview: one line per session, no +60 s line.
//   * off / failed: nothing written back (the 0.1.1 prefab already carries the design tensor, builder Need; native resets resume).
using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SU57Runtime
{
    public static class SU57RootInertia
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        /// <summary>The design tensor (SU57Config.RootInertia, generated from design.json).</summary>
        public static readonly Vector3 Tensor = new Vector3(SU57Config.RootInertia.Pitch, SU57Config.RootInertia.Yaw, SU57Config.RootInertia.Roll);
        public static readonly Quaternion Rotation = new Quaternion(SU57Config.RootInertia.RotX, SU57Config.RootInertia.RotY,
            SU57Config.RootInertia.RotZ, SU57Config.RootInertia.RotW);
        public static readonly bool DesignValid = SU57RootInertiaLogic.Valid(SU57Config.RootInertia.Pitch, SU57Config.RootInertia.Yaw,
            SU57Config.RootInertia.Roll, SU57Config.RootInertia.RotX, SU57Config.RootInertia.RotY, SU57Config.RootInertia.RotZ, SU57Config.RootInertia.RotW);

        // ---- session totals (QA harness reads these by reflection, like SU57MassCenters.LastBound) -------------------------------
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
        public static string DesignText => SU57Names.RootInertiaMode + " " + SU57RootInertiaLogic.Format(Tensor.x, Tensor.y, Tensor.z) +
            " rot " + SU57RootInertiaLogic.Format(Rotation.x, Rotation.y, Rotation.z, Rotation.w) + (SU57Names.RootInertiaProvisional ? " provisional" : "");

        internal enum Cause { Complex, Mass, Backstop }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = SU57Plugin.BindSwitch("Features", "RootInertia", true,
                "Su-57 only (L55): the root Rigidbody keeps the explicit design inertia tensor in complex physics (re-applied after the native " +
                "SetComplexPhysics / ResetCenterOfMass and after root mass changes). Off = whatever the native code leaves (SetSimplePhysics resets it to automatic).");
            if (SU57Names.RootInertiaExplicit && !SU57RootInertiaLogic.Realisable(Tensor.x, Tensor.y, Tensor.z))
                SU57Log.WarnOnce("rootinertia:realisable", "design root tensor " + DesignText + " violates the principal-moment triangle inequality (applied anyway).");
        }

        static bool OwnedDefinition(Aircraft a)
        {
            var def = a != null ? a.definition : null;
            return def != null && string.Equals(def.jsonKey, SU57Names.DefinitionKey, StringComparison.Ordinal) && a.gameObject.scene.IsValid();
        }

        /// <summary>Simulated on this peer: local simulation, or the never-networked spawn-menu preview (as SU57MassCenters).</summary>
        static bool SimulatedHere(Aircraft a) => !a.networked || a.LocalSim;

        internal static SU57RootInertiaSkip Decide(Aircraft a, bool complexReached)
        {
            return SU57RootInertiaLogic.Decide(SU57Plugin.On(Switch), SU57Names.RootInertiaExplicit, DesignValid, SimulatedHere(a),
                a.simplePhysics, complexReached && a.rb != null);
        }

        /// <summary>True when the body's tensor or rotation differs from the design.</summary>
        internal static bool Differs(Rigidbody body)
        {
            Vector3 t = body.inertiaTensor;
            Quaternion q = body.inertiaTensorRotation;
            return SU57RootInertiaLogic.Differs(t.x, t.y, t.z, Tensor.x, Tensor.y, Tensor.z, SU57Config.RootInertia.RelTol)
                || SU57RootInertiaLogic.RotationDiffers(q.x, q.y, q.z, q.w, Rotation.x, Rotation.y, Rotation.z, Rotation.w, SU57Config.RootInertia.RotTolDeg);
        }

        internal static void Write(Rigidbody body, Cause cause)
        {
            body.inertiaTensor = Tensor;
            body.inertiaTensorRotation = Rotation;
            TotalWrites++;
            if (cause == Cause.Complex) ComplexWrites++;
            else if (cause == Cause.Mass) MassWrites++;
            else BackstopWrites++;
            LastTensor = SU57RootInertiaLogic.Format(Tensor.x, Tensor.y, Tensor.z);
        }

        internal static void CountMassChanged() => MassChanged++;

        internal static void SetLastSkip(SU57RootInertiaSkip s) => LastSkip = s.ToString();

        /// <summary>Body state as text: tensor, rotation, automatic flag, mass, centre of mass.</summary>
        internal static string Describe(Rigidbody body)
        {
            if (body == null) return "(no body)";
            Vector3 t = body.inertiaTensor; Quaternion q = body.inertiaTensorRotation; Vector3 c = body.centerOfMass;
            string auto;
            try { auto = body.automaticInertiaTensor ? "true" : "false"; } catch (Exception) { auto = "n/a"; }
            return "tensor " + SU57RootInertiaLogic.Format(t.x, t.y, t.z) + " rot " + SU57RootInertiaLogic.Format(q.x, q.y, q.z, q.w) +
                " automaticInertiaTensor " + auto + "; mass " + body.mass.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                " kg; centerOfMass " + SU57RootInertiaLogic.Format(c.x, c.y, c.z);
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
            var feature = SU57AircraftController.Get(a)?.RootInertia;
            if (feature != null) { feature.OnComplexPhysics(); return; }
            // no controller (its lifecycle hook failed): stateless write, logged once
            var s = Decide(a, complexReached: true);
            SetLastSkip(s);
            if (s != SU57RootInertiaSkip.None) return;
            string before = Describe(a.rb);
            Write(a.rb, Cause.Complex);
            SU57Log.InfoOnce("rootinertia:nocontroller", "root inertia (L55) applied without a controller on " + a.name + ": " + DesignText +
                "; before " + before + "; " + SolverText(a.rb));
        }

        /// <summary>UnitPart.ModifyMass postfix body: only the part whose body is the owned root body matters.</summary>
        internal static void OnModifyMass(UnitPart part)
        {
            if (!(part.parentUnit is Aircraft a)) return;
            var feature = SU57AircraftController.Get(a)?.RootInertia;
            if (feature == null) return;
            var body = part.rb;
            if (body == null || !ReferenceEquals(body, a.rb)) return;
            feature.OnRootMassChanged(part);
        }
    }

    /// <summary>Per-aircraft state of the L55 root tensor: first-write and +60 s logs, write counters, per-step backstop.</summary>
    public sealed class SU57RootInertiaFeature : SU57Feature
    {
        public SU57RootInertiaFeature(SU57AircraftController owner) : base(owner, "RootInertia") { SU57RootInertia.EnsureInitialized(); }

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

        public override bool Enabled => SU57Plugin.On(SU57RootInertia.Switch) && (owner.Mode == SU57SimMode.Local || owner.Mode == SU57SimMode.Preview);

        SU57RootInertiaSkip Decide() => SU57RootInertia.Decide(Aircraft, ComplexReached);

        internal void OnComplexPhysics()
        {
            if (Failed) return;
            try
            {
                ComplexReached = true;
                var s = Decide();
                LastSkip = s.ToString();
                SU57RootInertia.SetLastSkip(s);
                if (s != SU57RootInertiaSkip.None)
                {
                    if (s != SU57RootInertiaSkip.SwitchOff && s != SU57RootInertiaSkip.NotSimulated)
                        SU57Log.InfoOnce("rootinertia:skip:" + s, "root inertia (L55) not applied: " + s + " (design " + SU57RootInertia.DesignText + ").");
                    return;
                }
                var body = Aircraft.rb;
                bool changed = SU57RootInertia.Differs(body);
                string before = firstLogDone ? null : SU57RootInertia.Describe(body);
                if (changed) { SU57RootInertia.Write(body, SU57RootInertia.Cause.Complex); ComplexWrites++; }
                if (FirstApplyTime < 0f) FirstApplyTime = Time.time;
                if (!firstLogDone)
                {
                    firstLogDone = true;
                    NativeBeforeFirstWrite = before;
                    string msg = "root inertia (L55) on " + owner.DisplayName + " [" + owner.Mode + "] at SetComplexPhysics: design " + SU57RootInertia.DesignText +
                        (changed ? " written" : " already present (no write)") + "; native before: " + before + "; after: " + SU57RootInertia.Describe(body) +
                        "; " + SU57RootInertia.SolverText(body);
                    if (owner.Mode == SU57SimMode.Preview) SU57Log.InfoOnce("rootinertia:preview", msg);
                    else SU57Log.Info(msg);
                }
                else
                {
                    SU57Log.Verbose("root inertia (L55) on " + owner.DisplayName + ": SetComplexPhysics again (" + (changed ? "written" : "unchanged") +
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
                if (Decide() != SU57RootInertiaSkip.None) return;
                var body = Aircraft.rb;
                if (!SU57RootInertia.Differs(body)) return;
                MassChanged++;
                SU57RootInertia.CountMassChanged();
                if (MassChanged == 1)
                    SU57Log.Info("root inertia (L55) on " + owner.DisplayName + ": a root mass change (" + part.name + ") moved the tensor to " +
                        SU57RootInertia.Describe(body) + "; design written again (counted from here on, no further lines).");
                SU57RootInertia.Write(body, SU57RootInertia.Cause.Mass);
                MassWrites++;
            }
            catch (Exception e) { Fail(e); }
        }

        protected override void FixedStep(float dt)
        {
            if (owner.Mode != SU57SimMode.Local) return;
            if (Decide() == SU57RootInertiaSkip.None && ++stepCounter >= SU57Config.RootInertia.BackstopEverySteps)
            {
                stepCounter = 0;
                var body = Aircraft.rb;
                if (SU57RootInertia.Differs(body))
                {
                    if (BackstopWrites == 0)
                        SU57Log.Warn("root inertia (L55) backstop on " + owner.DisplayName + ": the root tensor changed outside the hooked native calls: " +
                            SU57RootInertia.Describe(body) + "; design written again (counted from here on, no further lines).");
                    SU57RootInertia.Write(body, SU57RootInertia.Cause.Backstop);
                    BackstopWrites++;
                }
            }
            if (SU57RootInertiaLogic.LogDue(Time.time, FirstApplyTime, SU57Config.RootInertia.SecondLogDelay, SecondLogDone))
            {
                SecondLogDone = true;
                var body = Aircraft.rb;
                SU57Log.Info("root inertia (L55) +" + SU57Config.RootInertia.SecondLogDelay.ToString("0", System.Globalization.CultureInfo.InvariantCulture) +
                    " s on " + owner.DisplayName + ": " + SU57RootInertia.Describe(body) + "; simplePhysics " + Aircraft.simplePhysics +
                    "; writes complex " + ComplexWrites + ", mass " + MassWrites + " (changed by native " + MassChanged + "), backstop " + BackstopWrites +
                    "; design " + SU57RootInertia.DesignText + "; " + SU57RootInertia.SolverText(body));
            }
        }

        protected internal override void OnModeChanged(SU57SimMode previous, SU57SimMode current)
        {
            // Remote (simple physics, network-driven): native automatic tensor; the next SetComplexPhysics postfix writes again.
            stepCounter = 0;
        }

        // Nothing to restore: the 0.1.1 prefab carries the design tensor (builder Need) and the native resets resume without this feature.
        protected override void RestoreNative() { }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class SU57Patch_RootInertiaComplex
    {
        static bool Prepare() { SU57RootInertia.EnsureInitialized(); return true; }

        // after SU57MassCenters (Normal: root centre of mass) and the lifecycle postfix (Low: attaches the controller)
        [HarmonyPriority(Priority.VeryLow)]
        static void Postfix(Aircraft __instance)
        {
            try { SU57RootInertia.OnComplexPhysics(__instance); }
            catch (Exception e) { SU57Log.WarnOnce("rootinertia:complex", "root inertia (SetComplexPhysics) failed; native tensor kept: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.ModifyMass))]
    static class SU57Patch_RootInertiaMass
    {
        static bool Prepare() { SU57RootInertia.EnsureInitialized(); return true; }

        [HarmonyPriority(Priority.VeryLow)]
        static void Postfix(UnitPart __instance)
        {
            try { if (__instance != null) SU57RootInertia.OnModifyMass(__instance); }
            catch (Exception e) { SU57Log.WarnOnce("rootinertia:mass", "root inertia (ModifyMass) failed: " + e.Message); }
        }
    }
}
