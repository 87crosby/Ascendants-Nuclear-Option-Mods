// PALA-36 runtime companion: BepInEx plugin entry point, feature switches, Harmony bootstrap and aircraft lifecycle hooks.
//
// Everything acts only on aircraft whose UnitDefinition.jsonKey == "PALA36" and that live in a scene (prefab assets are
// excluded). Every other aircraft takes the exact native path. Each feature is wrapped so that an exception logs once and
// leaves that aircraft's feature native (PALA36Feature.Fail).
//
// Lifecycle (verified against the installed Assembly-CSharp, rt-work/il/Aircraft.cs):
//   * Aircraft.OnStartClient -> SetLocalSim(CheckIfLocalSim()) -> SetComplexPhysics (local simulation: player's own aircraft,
//     server-side AI) or SetSimplePhysics (remote copies). Both are public and hooked here with postfixes; the first one
//     attaches the PALA36AircraftController, later ones switch its physics mode.
//   * The spawn-menu preview (AircraftSelectionMenu.SpawnPreview) instantiates the prefab with networked == false and calls
//     SetComplexPhysics itself; the controller attaches in PALA36SimMode.Preview and leaves everything native there.
//   * SetLocalSim(false) after authority loss calls SetSimplePhysics -> controller goes Remote (contacts idle).
// 0.3.0 r031 (P52): the SetComplexPhysics postfix also writes the [Physics] Solver iterations to every own body (PALA36Solver, default 40)
// and subscribes the sticky tensor release (PALA36TensorStick); AeroPart.Repair clears a repaired tensor host's released flag.
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace PALA36Runtime
{
    [BepInPlugin(PALA36Config.PluginGuid, PALA36Config.PluginName, PALA36Config.PluginVersion)]
    [BepInDependency(PALA36Config.BlueprinterGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class PALA36Plugin : BaseUnityPlugin
    {
        public static PALA36Plugin Instance { get; private set; }
        internal static ManualLogSource Log;
        public static Harmony Harmony { get; private set; }

        // ---- feature switches (BepInEx config, all default on) ------------------------------------------------------
        public static ConfigEntry<bool> ContactExclusion;
        public static ConfigEntry<bool> HatchEjectClearance;
        public static ConfigEntry<bool> BailOutClearance;
        public static ConfigEntry<bool> PropReverse;
        public static ConfigEntry<bool> AutoFeather;
        public static ConfigEntry<bool> PoweredLift;
        public static ConfigEntry<bool> PoweredLiftManualOverride;
        public static ConfigEntry<bool> PropSpawnPreset;
        public static ConfigEntry<bool> VerboseLogging;
        /// <summary>0.3.0 [Physics] AttachedContactMargin (m): root-frame bounds margin of the own-part contact pairs; read through
        /// PALA36Config.Contacts.PruneMargin (clamped 0.01-0.5, NaN -> 0.1). INTERFACE-030 section 11.</summary>
        public static ConfigEntry<float> AttachedContactMargin;
        /// <summary>0.3.0 r031 [Physics] Solver: solver iterations of every MC-31 rigidbody (PALA36Solver; env PALA36_SOLVER overrides).</summary>
        public static ConfigEntry<int> PhysicsSolver;
        /// <summary>0.3.0 r031 [Physics] TensorStick: sticky tensor release (PALA36TensorStick; env PALA36_TENSORSTICK overrides).</summary>
        public static ConfigEntry<bool> TensorStick;

        /// <summary>True once the application has started quitting (Application.quitting). Teardown then never writes native state
        /// back: every scene object is being destroyed in an arbitrary order (QA r1 R-1).</summary>
        public static bool Quitting { get; private set; }

        void Awake()
        {
            Instance = this;
            Log = Logger;
            Application.quitting += () => Quitting = true;
            ContactExclusion = Config.Bind("Features", "ContactExclusion", true,
                "Ignore contacts between the MC-31's own part colliders (native PartJoint only suppresses directly jointed pairs). Off = native contacts.");
            HatchEjectClearance = Config.Bind("Features", "HatchEjectClearance", true,
                "Clear jettisoned crew/service doors (Canopy) against the own airframe.");
            BailOutClearance = Config.Bind("Features", "BailOutClearance", true,
                "Clear in-flight bail-out crew (no ejection seats) against the own airframe.");
            PropReverse = Config.Bind("Features", "PropReverse", true,
                "Ground-only propeller reverse (beta): Brake + throttle > 0.25 on the ground above 3 m/s. Off = no reverse.");
            AutoFeather = Config.Bind("Features", "AutoFeather", true,
                "Feather a propeller whose TurbineEngine is stopped (native featherIfPowerLost never acts). Off = native windmilling.");
            PoweredLift = Config.Bind("Features", "PoweredLift", true,
                "Runtime powered-lift flaps (speed schedule + prop slipstream increment). Off = native HighLiftDevice fallback.");
            PoweredLiftManualOverride = Config.Bind("Features", "PoweredLiftManualOverride", true,
                "Allow manual flap control through Custom Axis 1 (and Axis Modifier + Throttle) for the local player.");
            PropSpawnPreset = Config.Bind("Features", "PropSpawnPreset", true,
                "Air spawn: put the four props in their governed state (rpm, blade pitch, transmission throttle) on the first physics frame. " +
                "Off = native air spawn (props windmill at fine pitch for ~1.5-1.8 s, losing about 23-26 m/s at 110 m/s).");
            VerboseLogging = Config.Bind("Debug", "VerboseLogging", false, "Log per-aircraft setup details.");
            // 0.3.0 (INTERFACE-030 section 11): [Physics] AttachedContactMargin and the [Skin] Shader / InnerFace / GlossMode entries
            AttachedContactMargin = Config.Bind("Physics", "AttachedContactMargin", PALA36Config.Contacts.AttachedContactMarginDefault, new ConfigDescription(
                "Own-part contact exclusion: part hulls whose bounds (aircraft root frame) come within this many metres are kept from colliding " +
                "while both parts are attached. Clamped to 0.01-0.5; takes effect at the next rebuild (spawn, loadout change, repair).",
                new AcceptableValueRange<float>(PALA36Config.Contacts.AttachedContactMarginMin, PALA36Config.Contacts.AttachedContactMarginMax)));
            PhysicsSolver = Config.Bind("Physics", "Solver", PALA36Config.SolverIterations.Default, new ConfigDescription(
                "Solver iterations written to every MC-31 rigidbody (default " + PALA36Config.SolverIterations.Default + "; " +
                PALA36Config.SolverIterations.Fallback + " is the fallback for a structure that does not converge). Env " + PALA36Config.SolverIterations.Env + " overrides it for one process.",
                new AcceptableValueRange<int>(PALA36Config.SolverIterations.Min, PALA36Config.SolverIterations.Max)));
            TensorStick = Config.Bind("Physics", "TensorStick", true,
                "A part whose carrier broke away stays released (native damage code can otherwise re-arm the link, so the break-up depends on the hit order). Off = native release.");
            PALA36SkinBind.BindConfig(Config);
            // switches that hand native objects back must act when toggled at runtime (the others are read every step)
            PoweredLift.SettingChanged += (s, e) => ForEachController(c => c.PoweredLift?.ApplySwitch());
            ContactExclusion.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.ApplySwitch());

            Harmony = new Harmony(PALA36Config.HarmonyId);
            Joints035.Install(Harmony, "PALA36");
            Fix035.Install(Harmony, Logger);
            int ok = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(PALA36Plugin).Assembly))
            {
                if (type == null || !type.IsClass || type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try
                {
                    // One processor per class: a refusal or exception in one patch class never blocks the others
                    // (skill runtime-companion.md "Change native methods safely").
                    var patched = Harmony.CreateClassProcessor(type).Patch();
                    if (patched != null && patched.Count > 0) ok++;
                }
                catch (Exception e)
                {
                    failed++;
                    Log.LogError($"PALA36: patch class {type.Name} not applied; that feature stays native. {e.GetType().Name}: {e.Message}");
                }
            }
            LargeHangar.Install(Harmony, m => Log.LogWarning(m));
            Log.LogInfo($"PALA36 runtime {PALA36Config.PluginVersion} active: {ok} patch classes applied, {failed} failed (Harmony id {PALA36Config.HarmonyId}).");
            PALA36TensorStick.LogPatchState();   // "TensorStick patched AeroPart.ApplyDamage" (smoke-case check; never throws)
        }

        void OnDestroy()
        {
            try { PALA36AircraftController.DisposeAll(); } catch (Exception e) { Log?.LogWarning("PALA36: dispose failed: " + e.Message); }
            try { Harmony?.UnpatchSelf(); } catch (Exception e) { Log?.LogWarning("PALA36: unpatch failed: " + e.Message); }
        }

        /// <summary>Bind an extra feature switch (for sibling modules such as AI/HUD). Default on unless stated.</summary>
        public static ConfigEntry<bool> BindSwitch(string section, string key, bool defaultValue, string description)
        {
            if (Instance == null) return null;
            return Instance.Config.Bind(section, key, defaultValue, description);
        }

        /// <summary>True for an PALA-36 aircraft instance in a scene (never a prefab asset).</summary>
        public static bool IsOwned(Aircraft aircraft)
        {
            if (aircraft == null) return false;
            var def = aircraft.definition;
            if (def == null || def.jsonKey != PALA36Config.DefinitionKey) return false;
            return aircraft.gameObject.scene.IsValid();
        }

        /// <summary>True when the unit is an owned PALA-36 aircraft.</summary>
        public static bool IsOwned(Unit unit) => unit is Aircraft a && IsOwned(a);

        internal static bool On(ConfigEntry<bool> entry) => entry == null || entry.Value;

        static void ForEachController(Action<PALA36AircraftController> action)
        {
            var list = PALA36AircraftController.All;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c == null) continue;
                try { action(c); }
                catch (Exception e) { PALA36Log.WarnOnce("switch:" + e.GetType().Name, "applying a feature switch failed: " + e.Message); }
            }
        }
    }

    /// <summary>Logging helpers: one-time messages keyed by a string (no spam from per-step code).</summary>
    public static class PALA36Log
    {
        static readonly HashSet<string> once = new HashSet<string>();

        public static void Info(string message) => PALA36Plugin.Log?.LogInfo("PALA36: " + message);
        public static void Warn(string message) => PALA36Plugin.Log?.LogWarning("PALA36: " + message);
        public static void Error(string message) => PALA36Plugin.Log?.LogError("PALA36: " + message);
        public static void Verbose(string message) { if (PALA36Plugin.VerboseLogging != null && PALA36Plugin.VerboseLogging.Value) Info(message); }

        /// <summary>Log a warning the first time <paramref name="key"/> is seen this session; returns true if it was logged.</summary>
        public static bool WarnOnce(string key, string message)
        {
            lock (once) { if (!once.Add(key)) return false; }
            Warn(message);
            return true;
        }

        public static bool InfoOnce(string key, string message)
        {
            lock (once) { if (!once.Add(key)) return false; }
            Info(message);
            return true;
        }
    }

    /// <summary>Guarded reflection: every private-member access goes through here; a missing member logs once and returns null.</summary>
    public static class PALA36Reflect
    {
        public static AccessTools.FieldRef<TObj, TField> Field<TObj, TField>(string name) where TObj : class
        {
            try
            {
                var fi = AccessTools.Field(typeof(TObj), name);
                if (fi == null || fi.FieldType != typeof(TField))
                {
                    PALA36Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name,
                        $"native member {typeof(TObj).Name}.{name} ({typeof(TField).Name}) not found; the feature that needs it stays native.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TObj, TField>(fi);
            }
            catch (Exception e)
            {
                PALA36Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name, $"native member {typeof(TObj).Name}.{name} not accessible ({e.Message}); feature stays native.");
                return null;
            }
        }

        public static FieldInfo FieldInfo(Type type, string name)
        {
            var fi = AccessTools.Field(type, name);
            if (fi == null) PALA36Log.WarnOnce("reflect:" + type.Name + "." + name, $"native member {type.Name}.{name} not found; the feature that needs it stays native.");
            return fi;
        }
    }

    // ---- lifecycle hooks ----------------------------------------------------------------------------------------------

    /// <summary>Aircraft.SetComplexPhysics (public, void): every part has its own Rigidbody and FixedJoints afterwards.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class PALA36Patch_SetComplexPhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            if (!PALA36Plugin.IsOwned(__instance)) return;
            try { PALA36AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { PALA36Log.WarnOnce("lifecycle:complex", "SetComplexPhysics hook failed; aircraft stays native: " + e); }
            // 0.3.0 r031: solver on every body, then the sticky-release subscriptions (each guarded on its own)
            try { PALA36Solver.Apply(__instance); }
            catch (Exception e) { PALA36Log.WarnOnce("lifecycle:solver", "solver override failed; bodies keep their built solver iterations: " + e.Message); }
            try { PALA36TensorStick.Ensure(__instance); }
            catch (Exception e) { PALA36Log.WarnOnce("lifecycle:tensorstick", "tensor-stick init failed; the ApplyDamage postfix keeps its HP test: " + e.Message); }
        }
    }

    /// <summary>[Physics] Solver / env PALA36_SOLVER (port of MC36Solver): written to every own rigidbody after SetComplexPhysics (the root
    /// and every part body). Default 40 (the PartJoints are built with 32); 48 is the fallback. The native CargoRamp hinge later writes 8 on
    /// ramp and keel (AeroPart.SetHingeJoint); PhysX solves the island at its maximum.</summary>
    static class PALA36Solver
    {
        static readonly HashSet<int> logged = new HashSet<int>();

        internal static int Resolve(out string source)
        {
            int n = PALA36Plugin.PhysicsSolver != null ? PALA36Plugin.PhysicsSolver.Value : PALA36Config.SolverIterations.Default;
            source = PALA36Plugin.PhysicsSolver != null ? "cfg" : "default";
            string env = null;
            try { env = Environment.GetEnvironmentVariable(PALA36Config.SolverIterations.Env); } catch { }
            if (!string.IsNullOrEmpty(env))
            {
                if (int.TryParse(env.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int e)) { n = e; source = "env " + PALA36Config.SolverIterations.Env; }
                else PALA36Log.WarnOnce("solver:env", $"{PALA36Config.SolverIterations.Env}='{env}' is not an integer; using {n} ({source}).");
            }
            if (n < PALA36Config.SolverIterations.Min || n > PALA36Config.SolverIterations.Max)
            {
                PALA36Log.WarnOnce("solver:range", $"solver iterations {n} ({source}) outside {PALA36Config.SolverIterations.Min}..{PALA36Config.SolverIterations.Max}; using {PALA36Config.SolverIterations.Default}.");
                n = PALA36Config.SolverIterations.Default; source = "default";
            }
            return n;
        }

        internal static void Apply(Aircraft a)
        {
            if (a == null || a.simplePhysics) return;
            int n = Resolve(out string source), bodies = 0;
            var seen = new HashSet<Rigidbody>();
            if (a.rb != null && seen.Add(a.rb)) { a.rb.solverIterations = n; bodies++; }
            var lookup = a.partLookup;
            if (lookup != null)
                for (int i = 0; i < lookup.Count; i++)
                {
                    var p = lookup[i];
                    if (p == null || p.parentUnit != a || p.rb == null || !seen.Add(p.rb)) continue;
                    p.rb.solverIterations = n; bodies++;
                }
            // exact prefix parsed by the QA (qa031lib SOLVER_RX); once per aircraft
            if (logged.Add(a.GetInstanceID())) PALA36Log.Info($"solver iterations {n} ({source}) on {bodies} bodies of MC-31 #{a.GetInstanceID()}.");
        }
    }

    /// <summary>Aircraft.SetSimplePhysics (public, void): parts merged under the root body (remote copies, authority loss).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class PALA36Patch_SetSimplePhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (PALA36Plugin.IsOwned(__instance)) PALA36AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { PALA36Log.WarnOnce("lifecycle:simple", "SetSimplePhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>AeroPart.Repair (public override): part re-posed at its attachment; collider ignore flags must be re-asserted.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
    static class PALA36Patch_AeroPartRepair
    {
        // Always applied: the ContactExclusion switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare() => true;

        static void Postfix(AeroPart __instance)
        {
            try
            {
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !PALA36Plugin.IsOwned(a)) return;
                PALA36TensorStick.OnRepaired(__instance);   // 0.3.0 r031: a repaired tensor host leaves the released set
                if (!PALA36Plugin.On(PALA36Plugin.ContactExclusion)) return;
                PALA36AircraftController.Get(a)?.Contacts?.OnPartRepaired(__instance);   // 0.3.0: also clears the break-release latch
            }
            catch (Exception e) { PALA36Log.WarnOnce("lifecycle:repair", "AeroPart.Repair hook failed: " + e.Message); }
        }
    }
}
