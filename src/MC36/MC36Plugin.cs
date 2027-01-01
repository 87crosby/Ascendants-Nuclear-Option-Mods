// MC-36 runtime companion: BepInEx plugin entry point, feature switches, Harmony bootstrap and aircraft lifecycle hooks.
//
// Everything acts only on aircraft whose UnitDefinition.jsonKey == "MC36" and that live in a scene (prefab assets are
// excluded). Every other aircraft takes the exact native path. Each feature is wrapped so that an exception logs once and
// leaves that aircraft's feature native (MC36Feature.Fail).
//
// Lifecycle (verified against the installed Assembly-CSharp, rt-work/il/Aircraft.cs):
//   * Aircraft.OnStartClient -> SetLocalSim(CheckIfLocalSim()) -> SetComplexPhysics (local simulation: player's own aircraft,
//     server-side AI) or SetSimplePhysics (remote copies). Both are public and hooked here with postfixes; the first one
//     attaches the MC36AircraftController, later ones switch its physics mode.
//   * The spawn-menu preview (AircraftSelectionMenu.SpawnPreview) instantiates the prefab with networked == false and calls
//     SetComplexPhysics itself; the controller attaches in MC36SimMode.Preview and leaves everything native there.
//   * SetLocalSim(false) after authority loss calls SetSimplePhysics -> controller goes Remote (contacts idle).
// 0.7.0 (r080 rework, contract parts070.json sha256 221ca19b...1239): the SetComplexPhysics postfix also writes the [Physics] Solver
// iterations to every own body (MC36Solver) and subscribes the sticky tensor release (MC36TensorStick); [Skin] settings are bound
// here and read by MC36SkinBind; AeroPart.Repair clears a repaired tensor host's released flag. The load line prints the version.
// 2026-11-27 user ruling Q2: the [Physics] Solver default is 40 (MC36Config.SolverIterations.Default), fallback 48, env MC36_SOLVER overrides.
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace MC36Runtime
{
    [BepInPlugin(MC36Config.PluginGuid, MC36Config.PluginName, MC36Config.PluginVersion)]
    [BepInDependency(MC36Config.BlueprinterGuid, BepInDependency.DependencyFlags.SoftDependency)]
    // XL-Hangar loads first when installed, so MC36HangarGuard's startup line sees its patches (the rule itself does not depend on it).
    [BepInDependency(MC36Config.XLHangarGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class MC36Plugin : BaseUnityPlugin
    {
        public static MC36Plugin Instance { get; private set; }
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
        // ---- 0.7.0 rework settings (DESIGN-PLAN v6 sections 1.2 / 3.2; read by MC36SkinBind and MC36Solver) -------------------
        public static ConfigEntry<string> SkinShader;
        public static ConfigEntry<float> SkinGlossScale;
        public static ConfigEntry<string> SkinAirframe;
        public static ConfigEntry<string> SkinInnerFace;
        public static ConfigEntry<string> SkinFinish;
        public static ConfigEntry<int> PhysicsSolver;

        /// <summary>True once the application has started quitting (Application.quitting). Teardown then never writes native state
        /// back: every scene object is being destroyed in an arbitrary order (QA r1 R-1).</summary>
        public static bool Quitting { get; private set; }

        void Awake()
        {
            Instance = this;
            Log = Logger;
            Application.quitting += () => Quitting = true;
            ContactExclusion = Config.Bind("Features", "ContactExclusion", true,
                "Ignore contacts between the MC-36's own part colliders (native PartJoint only suppresses directly jointed pairs). Off = native contacts.");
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
            SkinShader = Config.Bind("Skin", "Shader", "owned", new ConfigDescription(
                "Skin shader: owned = the bundled two-sided MC36/Airframe (openings, primer inner face, internal airframe) when the game can run it; " +
                "native = shader-only swap to the game's AircraftSkin (0.6.2 look, no openings, airframe hidden). Env " + MC36Config.Skin.EnvShader + " overrides it for one process.",
                new AcceptableValueList<string>("owned", "native")));
            SkinGlossScale = Config.Bind("Skin", "GlossScale", 1f, new ConfigDescription(
                "Gloss multiplier of the owned skin (A/B knob; acts only where the shader has _GlossScale).", new AcceptableValueRange<float>(0f, 2f)));
            SkinAirframe = Config.Bind("Skin", "Airframe", "on", new ConfigDescription(
                "Render-only internal airframe seen through damage openings: on, or off (performance lever).", new AcceptableValueList<string>("on", "off")));
            SkinInnerFace = Config.Bind("Skin", "InnerFace", "damaged", new ConfigDescription(
                "Primer inner face of the skin: damaged = only on damaged material instances (back faces are culled at HP 100).", new AcceptableValueList<string>("damaged")));
            SkinFinish = Config.Bind("Skin", "Finish", "current", new ConfigDescription(
                "Skin finish: current, or matte (data-only option; inert while the bundle carries no matte data).", new AcceptableValueList<string>("current", "matte")));
            PhysicsSolver = Config.Bind("Physics", "Solver", MC36Config.SolverIterations.Default, new ConfigDescription(
                "Solver iterations written to every MC-36 rigidbody after SetComplexPhysics (default " + MC36Config.SolverIterations.Default + ", 0.7.0 user ruling; " +
                MC36Config.SolverIterations.Fallback + " is the non-convergence fallback). Env " + MC36Config.SolverIterations.Env + " overrides it for one process.",
                new AcceptableValueRange<int>(MC36Config.SolverIterations.Min, MC36Config.SolverIterations.Max)));
            // switches that hand native objects back must act when toggled at runtime (the others are read every step)
            PoweredLift.SettingChanged += (s, e) => ForEachController(c => c.PoweredLift?.ApplySwitch());
            ContactExclusion.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.ApplySwitch());

            Harmony = new Harmony(MC36Config.HarmonyId);
            Joints035.Install(Harmony, "MC36");
            Fix035.Install(Harmony, Logger);
            int ok = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(MC36Plugin).Assembly))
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
                    Log.LogError($"MC36: patch class {type.Name} not applied; that feature stays native. {e.GetType().Name}: {e.Message}");
                }
            }
            LargeHangar.Install(Harmony, m => Log.LogWarning(m));
            Log.LogInfo($"MC36 runtime {MC36Config.PluginVersion} active: {ok} patch classes applied, {failed} failed (Harmony id {MC36Config.HarmonyId}).");
            MC36TensorStick.LogPatchState();   // "TensorStick patched AeroPart.ApplyDamage" (smoke-case check; never throws)
            MC36HangarGuard.VerifyApplied();   // logs an error if a stock-hangar guard postfix is missing (never throws)
        }

        void OnDestroy()
        {
            try { MC36AircraftController.DisposeAll(); } catch (Exception e) { Log?.LogWarning("MC36: dispose failed: " + e.Message); }
            try { Harmony?.UnpatchSelf(); } catch (Exception e) { Log?.LogWarning("MC36: unpatch failed: " + e.Message); }
        }

        /// <summary>Bind an extra feature switch (for sibling modules such as AI/HUD). Default on unless stated.</summary>
        public static ConfigEntry<bool> BindSwitch(string section, string key, bool defaultValue, string description)
        {
            if (Instance == null) return null;
            return Instance.Config.Bind(section, key, defaultValue, description);
        }

        /// <summary>True for an MC-36 aircraft instance in a scene (never a prefab asset).</summary>
        public static bool IsOwned(Aircraft aircraft)
        {
            if (aircraft == null) return false;
            var def = aircraft.definition;
            if (def == null || def.jsonKey != MC36Config.DefinitionKey) return false;
            return aircraft.gameObject.scene.IsValid();
        }

        /// <summary>True when the unit is an owned MC-36 aircraft.</summary>
        public static bool IsOwned(Unit unit) => unit is Aircraft a && IsOwned(a);

        internal static bool On(ConfigEntry<bool> entry) => entry == null || entry.Value;

        static void ForEachController(Action<MC36AircraftController> action)
        {
            var list = MC36AircraftController.All;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c == null) continue;
                try { action(c); }
                catch (Exception e) { MC36Log.WarnOnce("switch:" + e.GetType().Name, "applying a feature switch failed: " + e.Message); }
            }
        }
    }

    /// <summary>Logging helpers: one-time messages keyed by a string (no spam from per-step code).</summary>
    public static class MC36Log
    {
        static readonly HashSet<string> once = new HashSet<string>();

        public static void Info(string message) => MC36Plugin.Log?.LogInfo("MC36: " + message);
        public static void Warn(string message) => MC36Plugin.Log?.LogWarning("MC36: " + message);
        public static void Error(string message) => MC36Plugin.Log?.LogError("MC36: " + message);
        public static void Verbose(string message) { if (MC36Plugin.VerboseLogging != null && MC36Plugin.VerboseLogging.Value) Info(message); }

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
    public static class MC36Reflect
    {
        public static AccessTools.FieldRef<TObj, TField> Field<TObj, TField>(string name) where TObj : class
        {
            try
            {
                var fi = AccessTools.Field(typeof(TObj), name);
                if (fi == null || fi.FieldType != typeof(TField))
                {
                    MC36Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name,
                        $"native member {typeof(TObj).Name}.{name} ({typeof(TField).Name}) not found; the feature that needs it stays native.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TObj, TField>(fi);
            }
            catch (Exception e)
            {
                MC36Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name, $"native member {typeof(TObj).Name}.{name} not accessible ({e.Message}); feature stays native.");
                return null;
            }
        }

        public static FieldInfo FieldInfo(Type type, string name)
        {
            var fi = AccessTools.Field(type, name);
            if (fi == null) MC36Log.WarnOnce("reflect:" + type.Name + "." + name, $"native member {type.Name}.{name} not found; the feature that needs it stays native.");
            return fi;
        }
    }

    // ---- lifecycle hooks ----------------------------------------------------------------------------------------------

    /// <summary>Aircraft.SetComplexPhysics (public, void): every part has its own Rigidbody and FixedJoints afterwards.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class MC36Patch_SetComplexPhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            if (!MC36Plugin.IsOwned(__instance)) return;
            try { MC36AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { MC36Log.WarnOnce("lifecycle:complex", "SetComplexPhysics hook failed; aircraft stays native: " + e); }
            // 0.7.0: solver on every body, then the sticky-release subscriptions (each guarded on its own)
            try { MC36Solver.Apply(__instance); }
            catch (Exception e) { MC36Log.WarnOnce("lifecycle:solver", "solver override failed; bodies keep their built solver iterations: " + e.Message); }
            try { MC36TensorStick.Ensure(__instance); }
            catch (Exception e) { MC36Log.WarnOnce("lifecycle:tensorstick", "tensor-stick init failed; the ApplyDamage postfix keeps its HP test: " + e.Message); }
        }
    }

    /// <summary>[Physics] Solver / env MC36_SOLVER (parts070.json runtimeRules.solverFallback): written to every own rigidbody after
    /// SetComplexPhysics (the root and every part body). Default 40 (user ruling Q2, 2026-11-27; the PartJoints are built with 32); 48 is the fallback. The native
    /// CargoRamp hinge later writes 8 on ramp and keel (AeroPart.SetHingeJoint); PhysX solves the island at its maximum.</summary>
    static class MC36Solver
    {
        static readonly HashSet<int> logged = new HashSet<int>();

        internal static int Resolve(out string source)
        {
            int n = MC36Plugin.PhysicsSolver != null ? MC36Plugin.PhysicsSolver.Value : MC36Config.SolverIterations.Default;
            source = MC36Plugin.PhysicsSolver != null ? "cfg" : "default";
            var env = Environment.GetEnvironmentVariable(MC36Config.SolverIterations.Env);
            if (!string.IsNullOrEmpty(env))
            {
                if (int.TryParse(env.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int e)) { n = e; source = "env " + MC36Config.SolverIterations.Env; }
                else MC36Log.WarnOnce("solver:env", $"{MC36Config.SolverIterations.Env}='{env}' is not an integer; using {n} ({source}).");
            }
            if (n < MC36Config.SolverIterations.Min || n > MC36Config.SolverIterations.Max)
            {
                MC36Log.WarnOnce("solver:range", $"solver iterations {n} ({source}) outside {MC36Config.SolverIterations.Min}..{MC36Config.SolverIterations.Max}; using {MC36Config.SolverIterations.Default}.");
                n = MC36Config.SolverIterations.Default; source = "default";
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
            if (logged.Add(a.GetInstanceID())) MC36Log.Info($"solver iterations {n} ({source}) on {bodies} bodies of MC-36 #{a.GetInstanceID()}.");
        }
    }

    /// <summary>Aircraft.SetSimplePhysics (public, void): parts merged under the root body (remote copies, authority loss).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class MC36Patch_SetSimplePhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (MC36Plugin.IsOwned(__instance)) MC36AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { MC36Log.WarnOnce("lifecycle:simple", "SetSimplePhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>AeroPart.Repair (public override): part re-posed at its attachment; collider ignore flags must be re-asserted.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
    static class MC36Patch_AeroPartRepair
    {
        // Always applied: the ContactExclusion switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare() => true;

        static void Postfix(AeroPart __instance)
        {
            try
            {
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !MC36Plugin.IsOwned(a)) return;
                MC36TensorStick.OnRepaired(__instance);   // 0.7.0: a repaired tensor host leaves the released set
                if (!MC36Plugin.On(MC36Plugin.ContactExclusion)) return;
                MC36AircraftController.Get(a)?.Contacts?.MarkDirty("part repaired: " + __instance.name);
            }
            catch (Exception e) { MC36Log.WarnOnce("lifecycle:repair", "AeroPart.Repair hook failed: " + e.Message); }
        }
    }
}
