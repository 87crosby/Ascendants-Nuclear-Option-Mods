// TU95PropForcePoint (CI-109 lead ruling L64, ported in Tu-95 R1a: generalized from the CI-109 nose prop to EVERY ConstantSpeedProp of the
// four prop parts, TU95Names.EnginePropKeys x DiscsPerEngine = 8 discs; the CoM is computed once per physics step and shared). CI-109 text: in complex physics the in-plane (normal) part of the Tu-95 prop blade
// force acts at the aircraft centre of mass instead of on the spinner body 3.09 m ahead of it. Cause (1) of the 0.1.1 smoke-air departure
// (diag2 dynamics): the native blade law's normal force on TU95_spinner gave +3.2 kN m / deg of nose-up moment per degree of AoA at
// 145 m/s, cancelling the prop-off pitch stiffness (-3.1) at the flown CG. In simple physics (remote network copies only; L71 / D64:
// Aircraft.CheckPhysicsLod has no caller, so the player and every host AI fly complex physics) the native already applies the whole prop
// force at the merged body's centre of mass (AeroPart.MergeWithParent: rb = parentUnit.rb); this feature makes complex physics (the player
// and every host AI) match it (L64; rationale per D65: it removes a native in-plane prop moment and restores the power-on pitch stability, C1).
//
// Native facts (decompiled Assembly-CSharp via game_api.py, read only; line numbers of the indexed build):
//   * ConstantSpeedProp.FixedUpdate (ConstantSpeedProp.cs:698-763): forceAndTorque.Clear() (:724); per blade
//     PropBlade.ApplyForceAndTorque (:165-215) adds the blade force f and the torque Cross(f, -(liftPos - hubPos) x 0.75) about the hub
//     (ForceAndTorque.cs:9-13); a struck prop (imbalance > 0, set only by ApplyBladeDamage :591) adds the imbalance force
//     |sum of blade centripetal forces(angularVelocity)| x (world right sin(a) + world up cos(a)) with zero torque (:735-745); angularVelocity
//     is integrated AFTER that (:748); then, only when aircraft.LocalSim (:758): unitPart.rb.AddForce(force) (:760, at the body's centre
//     of mass, no moment) and unitPart.rb.AddTorque(torque + engine torque along the prop axis) (:761). currentThrust = Dot(force, forward)
//     (:752) and hubTorque / RPM (:748-750) are computed before the forces are applied.
//   * Aircraft.SetSimplePhysics -> AeroPart.MergeWithParent (AeroPart.cs:515-541): rb = parentUnit.rb (one body; force at its CoM).
//   * AeroPart.CreateRB (AeroPart.cs:319-353): every part with mass > 0 gets its own body in complex physics; a mass-0 part keeps the root
//     body (counted once below).
// What this feature does (postfix of the same ConstantSpeedProp.FixedUpdate call, so the compensation lands in the same physics step as
// the native AddForce, independent of script execution order; forceAndTorque is rebuilt every step at :724, so the postfix reads exactly
// this step's force; a native exception skips the postfix and nothing is applied, as natively):
//   F_blades = forceAndTorque.force - F_imbalance (re-computed exactly as :737-744 with the angularVelocity captured in the prefix and the
//              imbalanceApplicationAngle the native just advanced; zero for an unstruck prop; the one step where the prefix value can be
//              stale is the air-spawn preset frame, whose AutoPropPitch prefix writes angularVelocity, and imbalance is 0 there: it is set
//              only by ApplyBladeDamage :591),
//   Fn = F_blades - (F_blades . a) a, a = prop transform forward (the native thrust axis, :752 / :761),
//   spinner body AddForce(-Fn)            -> the spinner keeps F_axial + F_imbalance at its centre of mass and the native torque,
//   root body AddForceAtPosition(Fn, CoM) -> CoM = mass-weighted worldCenterOfMass of the attached part bodies (each body once).
// Verification (logic test "PFP" cases, native blade law ported from :165-215 / :698-763): the net force and the axial thrust are
// unchanged, the hub / engine torques are untouched, and the moment about the aircraft CoM changes by exactly -(r_spinner x Fn): only the
// in-plane force moment is removed. Not acted on (native kept): switch off, not LocalSim (the native applies no force then), prop not
// operable, prop part detached, simple physics (merged body), no body, non-finite values.
// Switch [Features] PropForcePoint (default = design runtime.components.PropForcePoint.enabled, TU95Config.PropForcePoint.DefaultOn).
// Logs: one line per aircraft on the first relocated step (forces, lever, moment moved), one +60 s summary line, one line the first time a
// non-trivial skip reason stops it (inoperable, detached, merged body, non-finite). Per-step cost for every other prop in the game: one
// Dictionary.Count read in the prefix and in the postfix.
using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    public static class TU95PropForcePoint
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        internal static readonly AccessTools.FieldRef<ConstantSpeedProp, ForceAndTorque> ForceField =
            TU95Reflect.Field<ConstantSpeedProp, ForceAndTorque>("forceAndTorque");
        internal static readonly AccessTools.FieldRef<ConstantSpeedProp, UnitPart> UnitPartField = TU95Reflect.Field<ConstantSpeedProp, UnitPart>("unitPart");
        internal static readonly AccessTools.FieldRef<ConstantSpeedProp, float> AngularVelocity = TU95Reflect.Field<ConstantSpeedProp, float>("angularVelocity");
        internal static readonly AccessTools.FieldRef<ConstantSpeedProp, float> Imbalance = TU95Reflect.Field<ConstantSpeedProp, float>("imbalance");
        internal static readonly AccessTools.FieldRef<ConstantSpeedProp, float> ImbalanceAngle = TU95Reflect.Field<ConstantSpeedProp, float>("imbalanceApplicationAngle");
        internal static readonly AccessTools.FieldRef<ConstantSpeedProp, List<ConstantSpeedProp.PropBlade>> Blades =
            TU95Reflect.Field<ConstantSpeedProp, List<ConstantSpeedProp.PropBlade>>("blades");

        /// <summary>Props of owned Tu-95s (the prefix / postfix fast path reads only Count, then one lookup).</summary>
        static readonly Dictionary<ConstantSpeedProp, TU95PropForcePointFeature> registry = new Dictionary<ConstantSpeedProp, TU95PropForcePointFeature>();
        internal static int RegistryCount => registry.Count;

        // ---- session totals (QA harness reads these by reflection) ----------------------------------------------------------------
        public static long TotalSteps { get; private set; }
        public static long TotalSkips { get; private set; }
        public static string LastSkip { get; private set; } = "NotRunYet";
        /// <summary>Last relocated in-plane force (world, N) and the pitch-plane moment it no longer makes about the CoM (|r x Fn|, N m).</summary>
        public static Vector3 LastNormalForce { get; private set; }
        public static float LastMomentMoved { get; private set; }
        public static float MaxMomentMoved { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = TU95Plugin.BindSwitch("Features", "PropForcePoint", TU95Config.PropForcePoint.DefaultOn,
                "Tu-95 only (L64): in complex physics the in-plane part of the prop blade force acts at the aircraft centre of mass instead of on the " +
                "spinner (as the native simple physics does). Net force, axial thrust, prop torques and damage unchanged. Off = native (in-plane force on the spinner).");
            if (ForceField == null || UnitPartField == null)
                TU95Log.WarnOnce("pfp:members", "prop force point unavailable (ConstantSpeedProp.forceAndTorque / unitPart not accessible); the prop force stays native.");
        }

        internal static void Register(ConstantSpeedProp prop, TU95PropForcePointFeature feature)
        {
            if (prop != null) registry[prop] = feature;
        }

        internal static void Unregister(TU95PropForcePointFeature feature)
        {
            if (registry.Count == 0) return;
            var remove = new List<ConstantSpeedProp>();
            foreach (var kv in registry) if (kv.Value == feature || kv.Key == null) remove.Add(kv.Key);
            for (int i = 0; i < remove.Count; i++) registry.Remove(remove[i]);
        }

        internal static void Before(ConstantSpeedProp prop)
        {
            if (registry.TryGetValue(prop, out var f)) f.BeforeNative(prop);
        }

        internal static void After(ConstantSpeedProp prop)
        {
            if (registry.TryGetValue(prop, out var f)) f.AfterNative(prop);
        }

        internal static void CountStep(Vector3 fn, float moment)
        {
            TotalSteps++;
            LastSkip = "None";
            LastNormalForce = fn;
            LastMomentMoved = moment;
            if (moment > MaxMomentMoved) MaxMomentMoved = moment;
        }

        internal static void CountSkip(TU95PropForcePointSkip s)
        {
            TotalSkips++;
            LastSkip = s.ToString();
        }

        internal static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        internal static string F(Vector3 v) => "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ")";
    }

    /// <summary>Per-aircraft state of the L64 prop force point: the registered prop, counters, logs.</summary>
    public sealed class TU95PropForcePointFeature : TU95Feature
    {
        readonly List<ConstantSpeedProp> props = new List<ConstantSpeedProp>();
        readonly Dictionary<ConstantSpeedProp, UnitPart> partOf = new Dictionary<ConstantSpeedProp, UnitPart>();
        readonly Dictionary<ConstantSpeedProp, float> omegaBefore = new Dictionary<ConstantSpeedProp, float>();
        float comTime = -1f; Vector3 comCached; float comMass; int comCount; bool comOk;
        bool firstLogDone, offLogDone;
        readonly HashSet<TU95PropForcePointSkip> skipLogged = new HashSet<TU95PropForcePointSkip>();

        // ---- per aircraft (QA: TU95AircraftController.Get(a).PropForcePoint) -----------------------------------------------------
        public long AppliedSteps { get; private set; }
        public long SkippedSteps { get; private set; }
        public string LastSkip { get; private set; } = "NotRunYet";
        public float FirstApplyTime { get; private set; } = -1f;
        public float MaxMomentMoved { get; private set; }
        public float MaxNormalForce { get; private set; }
        public bool SecondLogDone { get; private set; }
        /// <summary>The discs this feature acts on (Tu-95: 8).</summary>
        public int DiscCount => props.Count;

        public TU95PropForcePointFeature(TU95AircraftController owner) : base(owner, "PropForcePoint")
        {
            TU95PropForcePoint.EnsureInitialized();
            for (int i = 0; i < TU95Names.EngineCount; i++)
                foreach (var prop in owner.Parts.FindComponents<ConstantSpeedProp>(TU95Names.EnginePropKeys[i]))
                {
                    if (prop == null) continue;
                    var part = TU95PropForcePoint.UnitPartField != null ? TU95PropForcePoint.UnitPartField(prop) : null;
                    if (part == null) part = owner.Parts.Find(TU95Names.EnginePropKeys[i]);
                    props.Add(prop); partOf[prop] = part;
                    TU95PropForcePoint.Register(prop, this);
                }
            if (props.Count == 0)
                TU95Log.WarnOnce("pfp:noprop", "prop force point: no ConstantSpeedProp on the prop parts; the prop force stays native.");
        }

        /// <summary>Acts per physics step from the ConstantSpeedProp.FixedUpdate postfix; the controller step only times the +60 s line.</summary>
        public override bool Enabled => TU95Plugin.On(TU95PropForcePoint.Switch) && owner.Mode == TU95SimMode.Local;

        internal void BeforeNative(ConstantSpeedProp p)
        {
            if (Failed) return;
            var av = TU95PropForcePoint.AngularVelocity;
            if (av != null) omegaBefore[p] = av(p); else omegaBefore.Remove(p);
        }

        internal void AfterNative(ConstantSpeedProp p)
        {
            if (Failed) return;
            try { Step(p); }
            catch (Exception e) { Fail(e); }
        }

        void Skip(TU95PropForcePointSkip s)
        {
            SkippedSteps++;
            LastSkip = s.ToString();
            TU95PropForcePoint.CountSkip(s);
            if (s == TU95PropForcePointSkip.SwitchOff)
            {
                if (!offLogDone)
                {
                    offLogDone = true;
                    TU95Log.Info("prop force point (L64) on " + owner.DisplayName + ": [Features] PropForcePoint = false: native in-plane prop force on the prop parts.");
                }
                return;
            }
            if (s == TU95PropForcePointSkip.NotLocalSim) return;   // remote copy / preview: the native applies no force either
            if (skipLogged.Add(s))
                TU95Log.Info("prop force point (L64) on " + owner.DisplayName + ": not applied (" + s + ") after " + AppliedSteps +
                    " relocated steps; the native prop force acts on that disc's prop part.");
        }

        void Step(ConstantSpeedProp p)
        {
            var a = Aircraft;
            if (a == null || TU95PropForcePoint.ForceField == null) return;
            partOf.TryGetValue(p, out var part);
            Rigidbody spin = part != null ? part.rb : null;
            Rigidbody root = a.rb;
            bool bodies = spin != null && root != null;
            var s = TU95PropForcePointLogic.Decide(TU95Plugin.On(TU95PropForcePoint.Switch), a.LocalSim, p.IsOperable(),
                part != null && !part.IsDetached(), bodies, bodies && !ReferenceEquals(spin, root) && !a.simplePhysics);
            if (s != TU95PropForcePointSkip.None) { Skip(s); return; }

            ForceAndTorque ft = TU95PropForcePoint.ForceField(p);
            Vector3 force = ft.force;
            Vector3 imb = ImbalanceForce(p, out bool imbOk);
            if (!imbOk) { Skip(TU95PropForcePointSkip.NonFinite); return; }
            Vector3 blades = force - imb;
            Vector3 axis = p.transform.forward;
            if (!TU95PropForcePointLogic.Normal(blades.x, blades.y, blades.z, axis.x, axis.y, axis.z, out float nx, out float ny, out float nz))
            {
                Skip(TU95PropForcePointSkip.NonFinite);
                return;
            }
            Vector3 fn = new Vector3(nx, ny, nz);
            // one CoM per physics step for all 8 discs (the bodies move only between steps)
            if (comTime != Time.fixedTime) { comTime = Time.fixedTime; comOk = AssemblyCenterOfMass(a, root, out comCached, out comMass, out comCount); }
            if (!comOk) { Skip(TU95PropForcePointSkip.NonFinite); return; }
            Vector3 com = comCached; float mass = comMass; int count = comCount;

            spin.AddForce(-fn);
            root.AddForceAtPosition(fn, com);

            Vector3 lever = spin.worldCenterOfMass - com;
            float moment = Vector3.Cross(lever, fn).magnitude;
            AppliedSteps++;
            if (moment > MaxMomentMoved) MaxMomentMoved = moment;
            float fnMag = fn.magnitude;
            if (fnMag > MaxNormalForce) MaxNormalForce = fnMag;
            TU95PropForcePoint.CountStep(fn, moment);
            if (!firstLogDone)
            {
                firstLogDone = true;
                FirstApplyTime = Time.time;
                float axial = Vector3.Dot(blades, axis.normalized);
                TU95Log.Info("prop force point (L64) on " + owner.DisplayName + ": in-plane blade force moved from " + (part != null ? part.name : "?") + " (" + props.Count + " discs)" +
                    " to the aircraft CoM; first step |F| " + TU95PropForcePoint.F(force.magnitude) + " N (axial " + TU95PropForcePoint.F(axial) +
                    ", in-plane " + TU95PropForcePoint.F(fnMag) + ", imbalance excluded " + TU95PropForcePoint.F(imb.magnitude) + "); lever spinner CoM - CoM " +
                    TU95PropForcePoint.F(lever) + " m; moment moved " + TU95PropForcePoint.F(moment) + " N m; CoM " + TU95PropForcePoint.F(com) +
                    " over " + count + " bodies, " + TU95PropForcePoint.F(mass) + " kg.");
            }
        }

        /// <summary>The native imbalance force of this step (ConstantSpeedProp.cs:735-745), zero for an unstruck prop. ok = false when a
        /// struck prop's imbalance cannot be reconstructed (members missing): the step is then left native.</summary>
        Vector3 ImbalanceForce(ConstantSpeedProp p, out bool ok)
        {
            ok = true;
            var imbalance = TU95PropForcePoint.Imbalance;
            if (imbalance == null) { ok = false; return Vector3.zero; }
            if (!(imbalance(p) > 0f)) return Vector3.zero;
            var bladesRef = TU95PropForcePoint.Blades;
            var angleRef = TU95PropForcePoint.ImbalanceAngle;
            var list = bladesRef != null ? bladesRef(p) : null;
            if (list == null || angleRef == null || !omegaBefore.TryGetValue(p, out float omega)) { ok = false; return Vector3.zero; }
            ForceAndTorque sum = default(ForceAndTorque);
            foreach (ConstantSpeedProp.PropBlade blade in list) sum.Add(blade.GetCentripetalForce(omega));
            float angle = angleRef(p);
            Vector3 v = Vector3.right * Mathf.Sin(angle) + Vector3.up * Mathf.Cos(angle);
            Vector3 f = sum.force.magnitude * v;
            ok = !(float.IsNaN(f.x) || float.IsNaN(f.y) || float.IsNaN(f.z) || float.IsInfinity(f.x) || float.IsInfinity(f.y) || float.IsInfinity(f.z));
            return f;
        }

        /// <summary>Mass-weighted worldCenterOfMass of the root body and every attached part body (a body shared with the root, as a mass-0
        /// part's, is counted once).</summary>
        static bool AssemblyCenterOfMass(Aircraft a, Rigidbody root, out Vector3 com, out float mass, out int count)
        {
            double m = root.mass;
            Vector3 c0 = root.worldCenterOfMass;
            double x = m * c0.x, y = m * c0.y, z = m * c0.z;
            count = 1;
            var parts = a.partLookup;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    if (ReferenceEquals(p, null) || p.IsDetached()) continue;
                    var b = p.rb;
                    if (ReferenceEquals(b, null) || ReferenceEquals(b, root) || b == null) continue;
                    double mm = b.mass;
                    Vector3 c = b.worldCenterOfMass;
                    m += mm; x += mm * c.x; y += mm * c.y; z += mm * c.z;
                    count++;
                }
            }
            mass = (float)m;
            if (!(m > 0.0)) { com = Vector3.zero; return false; }
            com = new Vector3((float)(x / m), (float)(y / m), (float)(z / m));
            return !(float.IsNaN(com.x) || float.IsNaN(com.y) || float.IsNaN(com.z) || float.IsInfinity(com.x) || float.IsInfinity(com.y) || float.IsInfinity(com.z));
        }

        protected override void FixedStep(float dt)
        {
            if (SecondLogDone || FirstApplyTime < 0f || Time.time - FirstApplyTime < TU95Config.RootInertia.SecondLogDelay) return;
            SecondLogDone = true;
            TU95Log.Info("prop force point (L64) +" + TU95Config.RootInertia.SecondLogDelay.ToString("0", CultureInfo.InvariantCulture) + " s on " +
                owner.DisplayName + ": relocated steps " + AppliedSteps + ", skipped " + SkippedSteps + " (last " + LastSkip + "); max in-plane force " +
                TU95PropForcePoint.F(MaxNormalForce) + " N, max moment moved " + TU95PropForcePoint.F(MaxMomentMoved) + " N m.");
        }

        // Stateless per step: nothing to hand back. Unregister so the prefix / postfix fast path stays one Count read.
        protected override void RestoreNative() => TU95PropForcePoint.Unregister(this);

        protected override void ReleaseOnTeardown() => TU95PropForcePoint.Unregister(this);
    }

    /// <summary>ConstantSpeedProp.FixedUpdate (private void, ConstantSpeedProp.cs:698-763): the prefix captures angularVelocity (the value
    /// the native imbalance term uses before :748 integrates it); the postfix moves this step's in-plane blade force to the CoM (L64) and
    /// hands this step's native blade torque to the L79 prop torque trim (TU95PropTorqueTrim.After).</summary>
    [HarmonyPatch(typeof(ConstantSpeedProp), "FixedUpdate")]
    static class TU95Patch_PropForcePoint
    {
        // Always applied: the PropForcePoint switch is read every step, so turning it on in game also gets this hook.
        static bool Prepare() { TU95PropForcePoint.EnsureInitialized(); return true; }

        static void Prefix(ConstantSpeedProp __instance)
        {
            if (TU95PropForcePoint.RegistryCount == 0) return;
            try { TU95PropForcePoint.Before(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("pfp:prefix", "prop force point prefix failed; the prop force stays native: " + e); }
        }

        static void Postfix(ConstantSpeedProp __instance)
        {
            if (TU95PropForcePoint.RegistryCount != 0)
            {
                try { TU95PropForcePoint.After(__instance); }
                catch (Exception e) { TU95Log.WarnOnce("pfp:postfix", "prop force point postfix failed; the prop force stays native: " + e); }
            }
            // b5 (L79): the prop torque trim reads this step's native blade torque (forceAndTorque.torque) from the same postfix: one hook per
            // prop step, independent of the PropForcePoint switch; every other prop in the game costs one more Dictionary.Count read.
            if (TU95PropTorqueTrim.RegistryCount != 0)
            {
                try { TU95PropTorqueTrim.After(__instance); }
                catch (Exception e) { TU95Log.WarnOnce("ptt:postfix", "prop torque trim capture failed; no trim term from this prop: " + e); }
            }
        }
    }
}
