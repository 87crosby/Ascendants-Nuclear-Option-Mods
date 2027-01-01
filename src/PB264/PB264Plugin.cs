// PB-264 runtime companion: BepInEx plugin entry point, feature switches, Harmony bootstrap and aircraft lifecycle hooks.
//
// Everything acts only on aircraft whose UnitDefinition.jsonKey == "PB264" and that live in a scene (prefab assets are
// excluded). Every other aircraft takes the exact native path. Each feature is wrapped so that an exception logs once and
// leaves that aircraft's feature native (PB264Feature.Fail).
//
// Lifecycle (verified against the installed Assembly-CSharp, rt-work/il/Aircraft.cs):
//   * Aircraft.OnStartClient -> SetLocalSim(CheckIfLocalSim()) -> SetComplexPhysics (local simulation: player's own aircraft,
//     server-side AI) or SetSimplePhysics (remote copies). Both are public and hooked here with postfixes; the first one
//     attaches the PB264AircraftController, later ones switch its physics mode.
//   * The spawn-menu preview (AircraftSelectionMenu.SpawnPreview) instantiates the prefab with networked == false and calls
//     SetComplexPhysics itself; the controller attaches in PB264SimMode.Preview and leaves everything native there.
//   * SetLocalSim(false) after authority loss calls SetSimplePhysics -> controller goes Remote (contacts idle).
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace PB264Runtime
{
    [BepInPlugin(PB264Config.PluginGuid, PB264Config.PluginName, PB264Config.PluginVersion)]
    [BepInDependency(PB264Config.BlueprinterGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class PB264Plugin : BaseUnityPlugin
    {
        public static PB264Plugin Instance { get; private set; }
        internal static ManualLogSource Log;
        public static Harmony Harmony { get; private set; }

        // ---- feature switches (BepInEx config). Defaults (L33, design runtime switch list): all on except the L31 JointLoadProbe,
        //      the forked PropReverse (r5 M-2: not in the design) and Debug VerboseLogging. tools/sync_check.py compares every
        //      Config.Bind / BindSwitch (section, key, default) with the design list ------------------------------------------
        public static ConfigEntry<bool> ContactExclusion;
        public static ConfigEntry<bool> HatchEjectClearance;
        public static ConfigEntry<bool> BailOutClearance;
        public static ConfigEntry<bool> PropReverse;
        public static ConfigEntry<bool> AutoFeather;
        public static ConfigEntry<bool> LaserHostBinding;
        public static ConfigEntry<bool> LaserShutters;
        public static ConfigEntry<bool> LaserBayInterlock;
        public static ConfigEntry<bool> AIFallbackGuard;
        public static ConfigEntry<bool> PropSpawnPreset;
        /// <summary>L31 joint-load probe (read-only, lean-pass telemetry). Defaults OFF (as PropReverse, L33).</summary>
        public static ConfigEntry<bool> JointLoadProbe;
        public static ConfigEntry<KeyboardShortcut> JointLoadDumpKey;
        public static ConfigEntry<float> JointLoadWindowSeconds;
        public static ConfigEntry<float> JointLoadFlagRatio;
        public static ConfigEntry<bool> VerboseLogging;

        /// <summary>True once the application has started quitting (Application.quitting). Teardown then never writes native state
        /// back: every scene object is being destroyed in an arbitrary order (QA r1 R-1).</summary>
        public static bool Quitting { get; private set; }

        void Awake()
        {
            Instance = this;
            Log = Logger;
            Application.quitting += () => Quitting = true;
            ContactExclusion = Config.Bind("Features", "ContactExclusion", true,
                "Ignore contacts between the PB-264's own part colliders (native PartJoint only suppresses directly jointed pairs). Off = native contacts.");
            HatchEjectClearance = Config.Bind("Features", "HatchEjectClearance", true,
                "Clear jettisoned crew/service doors (Canopy) against the own airframe.");
            BailOutClearance = Config.Bind("Features", "BailOutClearance", true,
                "Clear in-flight bail-out crew (no ejection seats) against the own airframe.");
            // L33 (r5 M-2): the PB-264 has no reverse thrust (design propulsion.reverse "none", runtime.not_reproduced.PropReverse
            // "ReverseThrust 0"), so the forked ground-reverse force path stays compiled but dormant unless this is set to true.
            PropReverse = Config.Bind("Features", "PropReverse", false,
                "Not part of the PB-264 design (no reverse thrust); default OFF. Experimental only: true enables a ground-only propeller reverse force " +
                "(gear down, on the ground, Brake held, throttle > 0.25, above 3 m/s). Off = no reverse (the design).");
            AutoFeather = Config.Bind("Features", "AutoFeather", true,
                "Feather a propeller whose TurbineEngine is stopped (native featherIfPowerLost never acts). Off = native windmilling.");
            LaserHostBinding = Config.Bind("Features", "LaserHostBinding", true,
                "Register each laser head's host part (PB264_laser_dorsal / _ventral) as its native Turret critical part, so host damage disables the head. Off = native (the head ignores host damage).");
            LaserShutters = Config.Bind("Features", "LaserShutters", true,
                "Cosmetic laser-head shutters (open while the head has a target, fired recently or is the selected station). Off = shutters stay as built.");
            LaserBayInterlock = Config.Bind("Features", "LaserBayInterlock", true,
                "Ventral laser bay interlock (L27): the ventral head holds fire while any bomb-bay leaf (sets 0-2) is open, through the native weapon safety the gear-down safety uses. Off = native (the head may fire through the open leaves).");
            AIFallbackGuard = Config.Bind("Features", "AIFallbackGuard", true,
                "AI fallback loadout (no preset qualified): never load the full bay together with the forward / aft bay sets. Off = native random pick.");
            PropSpawnPreset = Config.Bind("Features", "PropSpawnPreset", true,
                "Air spawn: put the four props in their governed state (rpm, blade pitch, transmission throttle) on the first physics frame. " +
                "Off = native air spawn (props windmill at fine pitch for ~1.5-1.8 s, losing about 23-26 m/s at 110 m/s).");
            JointLoadProbe = Config.Bind("Features", "JointLoadProbe", false,
                "Joint-load probe (L31, lean in-game pass; default OFF): per native part joint of a locally simulated PB-264, peak |force| / (PartJoint.breakForce x 10) " +
                "and the torque equivalent, written as CSV to <BepInEx>/PB264-JointLoads on [JointLoadProbe] DumpKey, at the end of a timed window, on leaving local physics " +
                "or when the aircraft is destroyed. Read-only: no physics or joint value is changed.");
            JointLoadDumpKey = Config.Bind("JointLoadProbe", "DumpKey", new KeyboardShortcut(KeyCode.F9, KeyCode.LeftControl),
                "Write the open joint-load window as CSV and start a new one (needs [Features] JointLoadProbe = true).");
            JointLoadWindowSeconds = Config.Bind("JointLoadProbe", "WindowSeconds", 0f,
                "Close and write the window automatically after this many seconds (0 = only on DumpKey, leaving local physics or destruction).");
            JointLoadFlagRatio = Config.Bind("JointLoadProbe", "FlagRatio", 0.35f,
                "Ratio counted as 'over' in the CSV (over_flag) and the log summary (DAMAGE-1.4 section 7: every link <= 0.35 of break in a limit-g pull).");
            VerboseLogging = Config.Bind("Debug", "VerboseLogging", false, "Log per-aircraft setup details.");
            // switches that hand native objects back must act when toggled at runtime (the others are read every step)
            ContactExclusion.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.ApplySwitch());

            Harmony = new Harmony(PB264Config.HarmonyId);
            Joints035.Install(Harmony, "PB264");
            Fix035.Install(Harmony, Logger);
            int ok = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(PB264Plugin).Assembly))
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
                    Log.LogError($"PB264: patch class {type.Name} not applied; that feature stays native. {e.GetType().Name}: {e.Message}");
                }
            }
            LargeHangar.Install(Harmony, m => Log.LogWarning(m));
            Log.LogInfo($"PB264 runtime {PB264Config.PluginVersion} active: {ok} patch classes applied, {failed} failed (Harmony id {PB264Config.HarmonyId}).");
        }

        void OnDestroy()
        {
            try { PB264AircraftController.DisposeAll(); } catch (Exception e) { Log?.LogWarning("PB264: dispose failed: " + e.Message); }
            try { Harmony?.UnpatchSelf(); } catch (Exception e) { Log?.LogWarning("PB264: unpatch failed: " + e.Message); }
        }

        /// <summary>Bind an extra feature switch (for sibling modules such as AI/HUD). Default on unless stated.</summary>
        public static ConfigEntry<bool> BindSwitch(string section, string key, bool defaultValue, string description)
        {
            if (Instance == null) return null;
            return Instance.Config.Bind(section, key, defaultValue, description);
        }

        /// <summary>True for an PB-264 aircraft instance in a scene (never a prefab asset).</summary>
        public static bool IsOwned(Aircraft aircraft)
        {
            if (aircraft == null) return false;
            var def = aircraft.definition;
            if (def == null || def.jsonKey != PB264Config.DefinitionKey) return false;
            return aircraft.gameObject.scene.IsValid();
        }

        /// <summary>True when the unit is an owned PB-264 aircraft.</summary>
        public static bool IsOwned(Unit unit) => unit is Aircraft a && IsOwned(a);

        internal static bool On(ConfigEntry<bool> entry) => entry == null || entry.Value;

        static void ForEachController(Action<PB264AircraftController> action)
        {
            var list = PB264AircraftController.All;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c == null) continue;
                try { action(c); }
                catch (Exception e) { PB264Log.WarnOnce("switch:" + e.GetType().Name, "applying a feature switch failed: " + e.Message); }
            }
        }
    }

    /// <summary>Logging helpers: one-time messages keyed by a string (no spam from per-step code).</summary>
    public static class PB264Log
    {
        static readonly HashSet<string> once = new HashSet<string>();

        public static void Info(string message) => PB264Plugin.Log?.LogInfo("PB264: " + message);
        public static void Warn(string message) => PB264Plugin.Log?.LogWarning("PB264: " + message);
        public static void Error(string message) => PB264Plugin.Log?.LogError("PB264: " + message);
        public static void Verbose(string message) { if (PB264Plugin.VerboseLogging != null && PB264Plugin.VerboseLogging.Value) Info(message); }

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
    public static class PB264Reflect
    {
        public static AccessTools.FieldRef<TObj, TField> Field<TObj, TField>(string name) where TObj : class
        {
            try
            {
                var fi = AccessTools.Field(typeof(TObj), name);
                if (fi == null || fi.FieldType != typeof(TField))
                {
                    PB264Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name,
                        $"native member {typeof(TObj).Name}.{name} ({typeof(TField).Name}) not found; the feature that needs it stays native.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TObj, TField>(fi);
            }
            catch (Exception e)
            {
                PB264Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name, $"native member {typeof(TObj).Name}.{name} not accessible ({e.Message}); feature stays native.");
                return null;
            }
        }

        public static FieldInfo FieldInfo(Type type, string name)
        {
            var fi = AccessTools.Field(type, name);
            if (fi == null) PB264Log.WarnOnce("reflect:" + type.Name + "." + name, $"native member {type.Name}.{name} not found; the feature that needs it stays native.");
            return fi;
        }
    }

    // ---- lifecycle hooks ----------------------------------------------------------------------------------------------

    /// <summary>Aircraft.SetComplexPhysics (public, void): every part has its own Rigidbody and FixedJoints afterwards.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class PB264Patch_SetComplexPhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (PB264Plugin.IsOwned(__instance)) PB264AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { PB264Log.WarnOnce("lifecycle:complex", "SetComplexPhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>Aircraft.SetSimplePhysics (public, void): parts merged under the root body (remote copies, authority loss).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class PB264Patch_SetSimplePhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (PB264Plugin.IsOwned(__instance)) PB264AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { PB264Log.WarnOnce("lifecycle:simple", "SetSimplePhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>AeroPart.Repair (public override): part re-posed at its attachment; collider ignore flags must be re-asserted.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
    static class PB264Patch_AeroPartRepair
    {
        // Always applied: the ContactExclusion switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare() => true;

        static void Postfix(AeroPart __instance)
        {
            try
            {
                if (!PB264Plugin.On(PB264Plugin.ContactExclusion)) return;
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !PB264Plugin.IsOwned(a)) return;
                PB264AircraftController.Get(a)?.Contacts?.MarkDirty("part repaired: " + __instance.name);
            }
            catch (Exception e) { PB264Log.WarnOnce("lifecycle:repair", "AeroPart.Repair hook failed: " + e.Message); }
        }
    }
}
