// HC-77 runtime companion: BepInEx plugin entry point, data config load, feature switches, Harmony bootstrap and aircraft
// lifecycle hooks (R2 skeleton).
//
// Gate (view runtime.binding.name_contract.runtime, reqs section 3): an aircraft is owned when its UnitDefinition.jsonKey equals
// the aircraft_key of a loaded, schema-valid, enabled data config BepInEx/config/<aircraft_key>.runtime.json (HC77RuntimeConfig;
// HC-77 is a second instance) and it lives in a scene (prefab assets are excluded). Every other aircraft takes the exact native path. Each feature is wrapped so that an exception logs once and
// leaves that aircraft's feature native (HC77Feature.Fail).
//
// Lifecycle (verified against the installed Assembly-CSharp, rt-work/il/Aircraft.cs):
//   * Aircraft.OnStartClient -> SetLocalSim(CheckIfLocalSim()) -> SetComplexPhysics (local simulation: player's own aircraft,
//     server-side AI) or SetSimplePhysics (remote copies). Both are public and hooked here with postfixes; the first one
//     attaches the HC77AircraftController, later ones switch its physics mode.
//   * The spawn-menu preview (AircraftSelectionMenu.SpawnPreview) instantiates the prefab with networked == false and calls
//     SetComplexPhysics itself; the controller attaches in HC77SimMode.Preview and leaves everything native there.
//   * SetLocalSim(false) after authority loss calls SetSimplePhysics -> controller goes Remote (contacts idle).
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace HC77Runtime
{
    [BepInPlugin(HC77Config.PluginGuid, HC77Config.PluginName, HC77Config.PluginVersion)]
    [BepInDependency(HC77Config.BlueprinterGuid, BepInDependency.DependencyFlags.HardDependency)]
    // XL-Hangar first when installed, so the startup line of HC77HangarGuard sees its patches (the rule does not depend on it)
    [BepInDependency(HC77HangarGuardRules.XLHangarGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class HC77Plugin : BaseUnityPlugin
    {
        public static HC77Plugin Instance { get; private set; }
        internal static ManualLogSource Log;
        public static Harmony Harmony { get; private set; }

        // ---- feature switches (BepInEx config, all default on) ------------------------------------------------------
        public static ConfigEntry<bool> ContactExclusion;
        public static ConfigEntry<bool> HatchEjectClearance;
        public static ConfigEntry<bool> BailOutClearance;
        /// <summary>Thrust reverser switch (read every step by HC77ThrustReverser and the HUD app).</summary>
        public static ConfigEntry<bool> ThrustReverser;
        public static ConfigEntry<bool> VerboseLogging;
        public static ConfigEntry<string> SkinShader;
        public static ConfigEntry<string> SkinAirframe;
        public static ConfigEntry<float> SkinGlossScale;
        public static ConfigEntry<int> PhysicsSolver;

        /// <summary>Data config instances loaded at Awake (BepInEx/config/*.runtime.json), keyed by aircraft_key.</summary>
        public static HC77RuntimeConfigSet Configs { get; private set; } = new HC77RuntimeConfigSet();
        public const string SchemaResource = "HC77Runtime.hc77.runtime.schema.json";
        public const string DefaultConfigResource = "HC77Runtime.HC77.runtime.json";

        /// <summary>True once the application has started quitting (Application.quitting). Teardown then never writes native state
        /// back: every scene object is being destroyed in an arbitrary order (QA r1 R-1).</summary>
        public static bool Quitting { get; private set; }

        void Awake()
        {
            Instance = this;
            Log = Logger;
            Application.quitting += () => Quitting = true;
            ContactExclusion = Config.Bind("Features", "ContactExclusion", true,
                "Ignore contacts between the HC-77's own part colliders (native PartJoint only suppresses directly jointed pairs). Off = native contacts.");
            HatchEjectClearance = Config.Bind("Features", "HatchEjectClearance", true,
                "Clear jettisoned crew/service doors (Canopy) against the own airframe.");
            BailOutClearance = Config.Bind("Features", "BailOutClearance", true,
                "Clear in-flight bail-out crew (no ejection seats) against the own airframe.");
            ThrustReverser = Config.Bind("Features", "ThrustReverser", true,
                "Ground thrust reverser (Brake + throttle >= 0.25 on the ground above 3 m/s, net -0.40 T; no push below 3 m/s). Off = no reverse force.");
            VerboseLogging = Config.Bind("Debug", "VerboseLogging", false, "Log per-aircraft setup details.");
            SkinShader = Config.Bind("Skin", "Shader", "owned", "HC-77 0.4.0 airframe skin shader mode: owned (HC77/Airframe) or native (AircraftSkin fallback).");
            SkinAirframe = Config.Bind("Skin", "Airframe", "on", "HC-77 0.4.0 3D internal airframe visibility: on or off.");
            SkinGlossScale = Config.Bind("Skin", "GlossScale", 1.0f, "HC-77 0.4.0 owned skin gloss multiplier.");
            PhysicsSolver = Config.Bind("Physics", "Solver", HC77Config.Physics.DefaultSolverIterations,
                "Requested solver iterations. Every body of the airframe, cargo ramps included, runs at least 128.");
            HC77GroundSpoilers.EnsureSwitch();   // no patch class binds it: a menu-only launch re-saved the key without its description (R7-6)
            // switches that hand native objects back must act when toggled at runtime (the others are read every step)
            ContactExclusion.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.ApplySwitch());

            LoadConfigs();

            Harmony = new Harmony(HC77Config.HarmonyId);
            Joints035.Install(Harmony, "HC77");
            Fix035.Install(Harmony, Logger);
            HC77DroneSets.Install(Harmony);
            Cargo035.Install(Harmony);
            Cargo035.Spawned += (a, cargo, unit) => { if (IsOwned(a)) HC77DoorController.For(a)?.OnCargoSpawned(cargo, unit); };
            int ok = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(HC77Plugin).Assembly))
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
                    Log.LogError($"HC77: patch class {type.Name} not applied; that feature stays native. {e.GetType().Name}: {e.Message}");
                }
            }
            HC77HangarGuard.VerifyApplied();   // logs an error if a hangar patch is missing (never throws)
            Log.LogInfo($"HC77 runtime {HC77Config.PluginVersion} active: {ok} patch classes applied, {failed} failed (Harmony id {HC77Config.HarmonyId}); " +
                $"{Configs.EnabledCount} enabled aircraft config(s).");
        }

        /// <summary>Read every BepInEx/config/HC77/*.runtime.json against the embedded schema (aircraft_key HC77 only); write the default
        /// HC77 instance there when missing.</summary>
        void LoadConfigs()
        {
            try
            {
                string schema = ReadResource(SchemaResource);
                string def = ReadResource(DefaultConfigResource);
                // HC-77 R1 (lane B): own subfolder + key filter. HC-77 R2a (review RV-09): a top-level HC77.runtime.json would be loaded by
                // HC-74's DLL too, so HC77.Runtime then enables NO aircraft (LoadOwn returns an empty set) instead of only warning.
                Configs = HC77RuntimeConfigSet.LoadOwn(Paths.ConfigPath, HC77Names.ConfigSubfolder, schema, HC77Names.DefinitionKey, def,
                    m => Log.LogInfo("HC77: " + m), m => Log.LogWarning("HC77: " + m));
                if (Configs.RefusedReason != null) Log.LogError("HC77: " + Configs.RefusedReason);
                // HC-77 R4 lane K (DECISIONS R3-4): a stale file (no / partial mass.joint_anchors, other design or schema revision) never
                // runs the tail rows partially: its whole mass block is replaced by the embedded default's, with one WARN line.
                Logic.HC77MassLogic.GuardTailRows(Configs, HC77Names.DefinitionKey, def, schema,
                    m => Log.LogInfo("HC77: " + m), m => Log.LogWarning("HC77: " + m));
            }
            catch (Exception e)
            {
                Configs = new HC77RuntimeConfigSet();
                Log.LogError("HC77: data config load failed, every aircraft stays native: " + e);
            }
        }

        static string ReadResource(string name)
        {
            using (var st = typeof(HC77Plugin).Assembly.GetManifestResourceStream(name))
            {
                if (st == null) throw new InvalidOperationException("embedded resource " + name + " missing");
                using (var r = new System.IO.StreamReader(st)) return r.ReadToEnd();
            }
        }

        void OnDestroy()
        {
            try { HC77AircraftController.DisposeAll(); } catch (Exception e) { Log?.LogWarning("HC77: dispose failed: " + e.Message); }
            try { Harmony?.UnpatchSelf(); } catch (Exception e) { Log?.LogWarning("HC77: unpatch failed: " + e.Message); }
        }

        /// <summary>Bind an extra feature switch (for sibling modules such as AI/HUD). Default on unless stated.</summary>
        public static ConfigEntry<bool> BindSwitch(string section, string key, bool defaultValue, string description)
        {
            if (Instance == null) return null;
            return Instance.Config.Bind(section, key, defaultValue, description);
        }

        /// <summary>True for an aircraft instance in a scene (never a prefab asset) whose definition jsonKey has an enabled data config.</summary>
        public static bool IsOwned(Aircraft aircraft) => ConfigFor(aircraft) != null;

        /// <summary>The enabled data config of an owned aircraft instance, or null (native aircraft).</summary>
        public static HC77RuntimeConfig ConfigFor(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            var def = aircraft.definition;
            if (def == null) return null;
            var cfg = Configs?.ForKey(def.jsonKey);
            if (cfg == null) return null;
            return aircraft.gameObject.scene.IsValid() ? cfg : null;
        }

        /// <summary>True when the unit is an owned HC-77 aircraft.</summary>
        public static bool IsOwned(Unit unit) => unit is Aircraft a && IsOwned(a);

        internal static bool On(ConfigEntry<bool> entry) => entry == null || entry.Value;

        internal static void ForEachController(Action<HC77AircraftController> action)
        {
            var list = HC77AircraftController.All;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c == null) continue;
                try { action(c); }
                catch (Exception e) { HC77Log.WarnOnce("switch:" + e.GetType().Name, "applying a feature switch failed: " + e.Message); }
            }
        }
    }

    /// <summary>Logging helpers: one-time messages keyed by a string (no spam from per-step code).</summary>
    public static class HC77Log
    {
        static readonly HashSet<string> once = new HashSet<string>();

        public static void Info(string message) => HC77Plugin.Log?.LogInfo("HC77: " + message);
        public static void Warn(string message) => HC77Plugin.Log?.LogWarning("HC77: " + message);
        public static void Error(string message) => HC77Plugin.Log?.LogError("HC77: " + message);
        public static void Verbose(string message) { if (HC77Plugin.VerboseLogging != null && HC77Plugin.VerboseLogging.Value) Info(message); }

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
    public static class HC77Reflect
    {
        public static AccessTools.FieldRef<TObj, TField> Field<TObj, TField>(string name) where TObj : class
        {
            try
            {
                var fi = AccessTools.Field(typeof(TObj), name);
                if (fi == null || fi.FieldType != typeof(TField))
                {
                    HC77Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name,
                        $"native member {typeof(TObj).Name}.{name} ({typeof(TField).Name}) not found; the feature that needs it stays native.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TObj, TField>(fi);
            }
            catch (Exception e)
            {
                HC77Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name, $"native member {typeof(TObj).Name}.{name} not accessible ({e.Message}); feature stays native.");
                return null;
            }
        }

        public static FieldInfo FieldInfo(Type type, string name)
        {
            var fi = AccessTools.Field(type, name);
            if (fi == null) HC77Log.WarnOnce("reflect:" + type.Name + "." + name, $"native member {type.Name}.{name} not found; the feature that needs it stays native.");
            return fi;
        }
    }

    // ---- lifecycle hooks ----------------------------------------------------------------------------------------------

    /// <summary>Aircraft.SetComplexPhysics (public, void): every part has its own Rigidbody and FixedJoints afterwards.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class HC77Patch_SetComplexPhysics
    {
        static void Prefix(Aircraft __instance, out bool __state)
        {
            __state = false;
            try { __state = HC77Plugin.IsOwned(__instance) && HC77Structure.Prepare(__instance); }
            catch (Exception e) { HC77Log.WarnOnce("structure:prepare", "Structure setup failed: " + e); }
        }

        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance, bool __state)
        {
            try { if (__state) HC77Structure.Finish(__instance); }
            catch (Exception e) { HC77Log.WarnOnce("structure:solver", "Solver setup failed: " + e); }
            try
            {
                if (!HC77Plugin.IsOwned(__instance)) return;
                HC77AircraftController.NotifyPhysicsMode(__instance);
                HC77TensorStick.Ensure(__instance);
            }
            catch (Exception e) { HC77Log.WarnOnce("lifecycle:complex", "SetComplexPhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>Aircraft.SetSimplePhysics (public, void): parts merged under the root body (remote copies, authority loss).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class HC77Patch_SetSimplePhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (HC77Plugin.IsOwned(__instance)) HC77AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { HC77Log.WarnOnce("lifecycle:simple", "SetSimplePhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>AeroPart.Repair (public override): part re-posed at its attachment; collider ignore flags must be re-asserted.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
    static class HC77Patch_AeroPartRepair
    {
        // Always applied: the ContactExclusion switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare() => true;

        static void Postfix(AeroPart __instance)
        {
            try
            {
                HC77TensorStick.OnRepaired(__instance);
                if (!HC77Plugin.On(HC77Plugin.ContactExclusion)) return;
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !HC77Plugin.IsOwned(a)) return;
                HC77AircraftController.Get(a)?.Contacts?.MarkDirty("part repaired: " + __instance.name);
            }
            catch (Exception e) { HC77Log.WarnOnce("lifecycle:repair", "AeroPart.Repair hook failed: " + e.Message); }
        }
    }
}
