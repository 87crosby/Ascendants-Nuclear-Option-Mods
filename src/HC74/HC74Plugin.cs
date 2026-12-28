// HC-74 runtime companion: BepInEx plugin entry point, data config load, feature switches, Harmony bootstrap and aircraft
// lifecycle hooks (R2 skeleton).
//
// Gate (view runtime.binding.name_contract.runtime, reqs section 3): an aircraft is owned when its UnitDefinition.jsonKey equals
// the aircraft_key of a loaded, schema-valid, enabled data config BepInEx/config/<aircraft_key>.runtime.json (HC74RuntimeConfig;
// HC-77 is a second instance) and it lives in a scene (prefab assets are excluded). Every other aircraft takes the exact native path. Each feature is wrapped so that an exception logs once and
// leaves that aircraft's feature native (HC74Feature.Fail).
//
// Lifecycle (verified against the installed Assembly-CSharp, rt-work/il/Aircraft.cs):
//   * Aircraft.OnStartClient -> SetLocalSim(CheckIfLocalSim()) -> SetComplexPhysics (local simulation: player's own aircraft,
//     server-side AI) or SetSimplePhysics (remote copies). Both are public and hooked here with postfixes; the first one
//     attaches the HC74AircraftController, later ones switch its physics mode.
//   * The spawn-menu preview (AircraftSelectionMenu.SpawnPreview) instantiates the prefab with networked == false and calls
//     SetComplexPhysics itself; the controller attaches in HC74SimMode.Preview and leaves everything native there.
//   * SetLocalSim(false) after authority loss calls SetSimplePhysics -> controller goes Remote (contacts idle).
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace HC74Runtime
{
    [BepInPlugin(HC74Config.PluginGuid, HC74Config.PluginName, HC74Config.PluginVersion)]
    [BepInDependency(HC74Config.BlueprinterGuid, BepInDependency.DependencyFlags.HardDependency)]
    // XL-Hangar first when installed, so the startup line of HC74HangarGuard sees its patches (the rule does not depend on it)
    [BepInDependency(HC74HangarGuardRules.XLHangarGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class HC74Plugin : BaseUnityPlugin
    {
        public static HC74Plugin Instance { get; private set; }
        internal static ManualLogSource Log;
        public static Harmony Harmony { get; private set; }

        // ---- feature switches (BepInEx config, all default on) ------------------------------------------------------
        public static ConfigEntry<bool> ContactExclusion;
        public static ConfigEntry<bool> HatchEjectClearance;
        public static ConfigEntry<bool> BailOutClearance;
        /// <summary>Thrust reverser switch (read every step by HC74ThrustReverser and the HUD app).</summary>
        public static ConfigEntry<bool> ThrustReverser;
        public static ConfigEntry<bool> VerboseLogging;
        public static ConfigEntry<string> SkinShader;
        public static ConfigEntry<string> SkinAirframe;
        public static ConfigEntry<string> SkinInnerFace;
        public static ConfigEntry<float> SkinGlossScale;

        /// <summary>Data config instances loaded at Awake (BepInEx/config/*.runtime.json), keyed by aircraft_key.</summary>
        public static HC74RuntimeConfigSet Configs { get; private set; } = new HC74RuntimeConfigSet();
        public const string SchemaResource = "HC74Runtime.hc74.runtime.schema.json";
        public const string DefaultConfigResource = "HC74Runtime.HC74.runtime.json";

        /// <summary>True once the application has started quitting (Application.quitting). Teardown then never writes native state
        /// back: every scene object is being destroyed in an arbitrary order (QA r1 R-1).</summary>
        public static bool Quitting { get; private set; }

        void Awake()
        {
            Instance = this;
            Log = Logger;
            Application.quitting += () => Quitting = true;
            ContactExclusion = Config.Bind("Features", "ContactExclusion", true,
                "Ignore contacts between the HC-74's own part colliders (native PartJoint only suppresses directly jointed pairs). Off = native contacts.");
            HatchEjectClearance = Config.Bind("Features", "HatchEjectClearance", true,
                "Clear jettisoned crew/service doors (Canopy) against the own airframe.");
            BailOutClearance = Config.Bind("Features", "BailOutClearance", true,
                "Clear in-flight bail-out crew (no ejection seats) against the own airframe.");
            ThrustReverser = Config.Bind("Features", "ThrustReverser", true,
                "Ground thrust reverser (Brake + throttle >= 0.25 on the ground above 3 m/s, net -0.40 T; no push below 3 m/s). Off = no reverse force.");
            VerboseLogging = Config.Bind("Debug", "VerboseLogging", false, "Log per-aircraft setup details.");
            SkinShader = Config.Bind("Skin", "Shader", "owned", "HC-74 airframe skin shader: 'owned' (HC74/Airframe, openings + two-sided primer) or 'native' (AircraftSkin fallback).");
            SkinAirframe = Config.Bind("Skin", "Airframe", "on", "Generated internal ribs/spars/bulkheads (Airframe_*): 'on' or 'off'.");
            SkinInnerFace = Config.Bind("Skin", "InnerFace", "damaged", "Two-sided zinc-chromate inner face activation: 'damaged' (on when any part is damaged/detached).");
            SkinGlossScale = Config.Bind("Skin", "GlossScale", 1.0f, "Gloss multiplier for HC74/Airframe.");
            HC74GroundSpoilers.EnsureSwitch();   // no patch class binds it: a menu-only launch re-saved the key without its description (R7-6)
            // switches that hand native objects back must act when toggled at runtime (the others are read every step)
            ContactExclusion.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.ApplySwitch());

            LoadConfigs();

            Harmony = new Harmony(HC74Config.HarmonyId);
            Joints035.Install(Harmony, "HC74"); Joints035.Passes(128, "HC74");
            Fix035.Install(Harmony, Logger);
            HC74DroneMounts.Install(Harmony);
            Cargo035.Install(Harmony);
            Cargo035.Spawned += (a, cargo, unit) => { if (IsOwned(a)) HC74DoorController.For(a)?.OnCargoSpawned(cargo, unit); };
            int ok = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(HC74Plugin).Assembly))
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
                    Log.LogError($"HC74: patch class {type.Name} not applied; that feature stays native. {e.GetType().Name}: {e.Message}");
                }
            }
            HC74HangarGuard.VerifyApplied();   // logs an error if a hangar patch is missing (never throws)
            Log.LogInfo($"HC74 runtime {HC74Config.PluginVersion} active: {ok} patch classes applied, {failed} failed (Harmony id {HC74Config.HarmonyId}); " +
                $"{Configs.EnabledCount} enabled aircraft config(s).");
        }

        /// <summary>Read every BepInEx/config/*.runtime.json against the embedded schema; write the default HC74 instance when missing.</summary>
        void LoadConfigs()
        {
            try
            {
                string schema = ReadResource(SchemaResource);
                string def = ReadResource(DefaultConfigResource);
                Configs = HC74RuntimeConfigSet.Load(Paths.ConfigPath, schema, HC74Names.DefinitionKey, def,
                    m => Log.LogInfo("HC74: " + m), m => Log.LogWarning("HC74: " + m));
            }
            catch (Exception e)
            {
                Configs = new HC74RuntimeConfigSet();
                Log.LogError("HC74: data config load failed, every aircraft stays native: " + e);
            }
        }

        static string ReadResource(string name)
        {
            using (var st = typeof(HC74Plugin).Assembly.GetManifestResourceStream(name))
            {
                if (st == null) throw new InvalidOperationException("embedded resource " + name + " missing");
                using (var r = new System.IO.StreamReader(st)) return r.ReadToEnd();
            }
        }

        void OnDestroy()
        {
            try { HC74AircraftController.DisposeAll(); } catch (Exception e) { Log?.LogWarning("HC74: dispose failed: " + e.Message); }
            try { Harmony?.UnpatchSelf(); } catch (Exception e) { Log?.LogWarning("HC74: unpatch failed: " + e.Message); }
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
        public static HC74RuntimeConfig ConfigFor(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            var def = aircraft.definition;
            if (def == null) return null;
            var cfg = Configs?.ForKey(def.jsonKey);
            if (cfg == null) return null;
            return aircraft.gameObject.scene.IsValid() ? cfg : null;
        }

        /// <summary>True when the unit is an owned HC-74 aircraft.</summary>
        public static bool IsOwned(Unit unit) => unit is Aircraft a && IsOwned(a);

        internal static bool On(ConfigEntry<bool> entry) => entry == null || entry.Value;

        internal static void ForEachController(Action<HC74AircraftController> action)
        {
            var list = HC74AircraftController.All;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c == null) continue;
                try { action(c); }
                catch (Exception e) { HC74Log.WarnOnce("switch:" + e.GetType().Name, "applying a feature switch failed: " + e.Message); }
            }
        }
    }

    /// <summary>Logging helpers: one-time messages keyed by a string (no spam from per-step code).</summary>
    public static class HC74Log
    {
        static readonly HashSet<string> once = new HashSet<string>();

        public static void Info(string message) => HC74Plugin.Log?.LogInfo("HC74: " + message);
        public static void Warn(string message) => HC74Plugin.Log?.LogWarning("HC74: " + message);
        public static void Error(string message) => HC74Plugin.Log?.LogError("HC74: " + message);
        public static void Verbose(string message) { if (HC74Plugin.VerboseLogging != null && HC74Plugin.VerboseLogging.Value) Info(message); }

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
    public static class HC74Reflect
    {
        public static AccessTools.FieldRef<TObj, TField> Field<TObj, TField>(string name) where TObj : class
        {
            try
            {
                var fi = AccessTools.Field(typeof(TObj), name);
                if (fi == null || fi.FieldType != typeof(TField))
                {
                    HC74Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name,
                        $"native member {typeof(TObj).Name}.{name} ({typeof(TField).Name}) not found; the feature that needs it stays native.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TObj, TField>(fi);
            }
            catch (Exception e)
            {
                HC74Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name, $"native member {typeof(TObj).Name}.{name} not accessible ({e.Message}); feature stays native.");
                return null;
            }
        }

        public static FieldInfo FieldInfo(Type type, string name)
        {
            var fi = AccessTools.Field(type, name);
            if (fi == null) HC74Log.WarnOnce("reflect:" + type.Name + "." + name, $"native member {type.Name}.{name} not found; the feature that needs it stays native.");
            return fi;
        }
    }

    // ---- lifecycle hooks ----------------------------------------------------------------------------------------------

    /// <summary>Aircraft.SetComplexPhysics (public, void): every part has its own Rigidbody and FixedJoints afterwards.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class HC74Patch_SetComplexPhysics
    {
        static void Prefix(Aircraft __instance, out bool __state)
        {
            __state = false;
            try { __state = HC74Plugin.IsOwned(__instance) && HC74Structure.Prepare(__instance); }
            catch (Exception e) { HC74Log.WarnOnce("structure:prepare", "Structure setup failed: " + e); }
        }

        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance, bool __state)
        {
            try { if (__state) HC74Structure.Finish(__instance); }
            catch (Exception e) { HC74Log.WarnOnce("structure:solver", "Solver setup failed: " + e); }
            try { if (HC74Plugin.IsOwned(__instance)) HC74AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { HC74Log.WarnOnce("lifecycle:complex", "SetComplexPhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>Aircraft.SetSimplePhysics (public, void): parts merged under the root body (remote copies, authority loss).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class HC74Patch_SetSimplePhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (HC74Plugin.IsOwned(__instance)) HC74AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { HC74Log.WarnOnce("lifecycle:simple", "SetSimplePhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>AeroPart.Repair (public override): part re-posed at its attachment; collider ignore flags must be re-asserted.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
    static class HC74Patch_AeroPartRepair
    {
        // Always applied: the ContactExclusion switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare() => true;

        static void Postfix(AeroPart __instance)
        {
            try
            {
                if (!HC74Plugin.On(HC74Plugin.ContactExclusion)) return;
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !HC74Plugin.IsOwned(a)) return;
                HC74AircraftController.Get(a)?.Contacts?.MarkDirty("part repaired: " + __instance.name);
            }
            catch (Exception e) { HC74Log.WarnOnce("lifecycle:repair", "AeroPart.Repair hook failed: " + e.Message); }
        }
    }
}
