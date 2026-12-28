// Su-34 runtime companion: BepInEx plugin entry point, config, Harmony bootstrap and aircraft lifecycle hooks.
//
// Everything acts only on aircraft whose UnitDefinition.jsonKey == "SU34" and that live in a scene (prefab assets are
// excluded). Every other aircraft takes the exact native path. Each feature is wrapped so that an exception logs once and
// leaves that aircraft's feature native (SU34Feature.Fail).
//
// Lifecycle (verified against the installed Assembly-CSharp, rt-work/il/Aircraft.cs):
//   * Aircraft.OnStartClient -> SetLocalSim(CheckIfLocalSim()) -> SetComplexPhysics (local simulation: player's own aircraft,
//     server-side AI) or SetSimplePhysics (remote copies). Both are public and hooked here with postfixes; the first one
//     attaches the SU34AircraftController, later ones switch its physics mode.
//   * The spawn-menu preview (AircraftSelectionMenu.SpawnPreview) instantiates the prefab with networked == false and calls
//     SetComplexPhysics itself; the controller attaches in SU34SimMode.Preview and leaves everything native there.
//   * SetLocalSim(false) after authority loss calls SetSimplePhysics -> controller goes Remote (contacts idle).
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SU34Runtime
{
    [BepInPlugin(SU34Config.PluginGuid, SU34Config.PluginName, SU34Config.PluginVersion)]
    [BepInDependency(SU34Config.BlueprinterGuid, BepInDependency.DependencyFlags.HardDependency)]
    public sealed class SU34Plugin : BaseUnityPlugin
    {
        public static SU34Plugin Instance { get; private set; }
        internal static ManualLogSource Log;
        public static Harmony Harmony { get; private set; }

        // ---- config (RUNTIME.md section 5; tools/sync_check.py compares every Config.Bind / BindSwitch with that table) ----
        public static ConfigEntry<bool> ContactExclusion;
        public static ConfigEntry<bool> EjectionClearance;
        public static ConfigEntry<bool> EngineFanSpin;
        public static ConfigEntry<float> AttachedContactMargin;
        public static ConfigEntry<bool> JointLoadProbe;
        public static ConfigEntry<KeyboardShortcut> JointLoadDumpKey;
        public static ConfigEntry<float> JointLoadWindowSeconds;
        public static ConfigEntry<float> JointLoadFlagRatio;
        public static ConfigEntry<bool> VerboseLogging;

        /// <summary>True once the application has started quitting: teardown then never writes native state back.</summary>
        public static bool Quitting { get; private set; }

        /// <summary>The configured own-part contact margin, clamped to 0.01-0.5 m (NaN / infinite -> 0.1).</summary>
        public static float ContactMargin => SU34ContactLogic.ClampMargin(AttachedContactMargin != null ? AttachedContactMargin.Value : SU34Config.Contacts.DefaultMargin,
            SU34Config.Contacts.DefaultMargin, SU34Config.Contacts.MinMargin, SU34Config.Contacts.MaxMargin);

        void Awake()
        {
            Instance = this;
            Log = Logger;
            Application.quitting += () => Quitting = true;
            ContactExclusion = Config.Bind("Features", "ContactExclusion", true,
                "Own-part contact exclusion: colliders of two attached Su-34 parts whose root-frame bounds come within [Physics] AttachedContactMargin " +
                "ignore each other (jointed pairs included); released on detach. Off = native contacts (do not ablate in tests once shipped).");
            EjectionClearance = Config.Bind("Features", "EjectionClearance", true,
                "The two roof hatches and the two ejection seats (and an in-flight bail-out) ignore the own airframe while they leave it.");
            EngineFanSpin = Config.Bind("Features", "EngineFanSpin", true,
                "Animate the Su-34 intake fans, compressor blades and rear turbines from each engine's simulated RPM.");
            EngineFanSpin.SettingChanged += (s, e) => ForEachController(c => c.EngineFans?.ApplySwitch());
            AttachedContactMargin = Config.Bind("Physics", "AttachedContactMargin", SU34Config.Contacts.DefaultMargin,
                "Root-frame AABB proximity (m) for own-part contact pairs; clamped to 0.01-0.5, NaN gives 0.1.");
            JointLoadProbe = Config.Bind("JointLoadProbe", "Enabled", false,
                "Joint-load probe (read-only): per part joint of a locally simulated Su-34, peak |force| / (breakForce x 10) and the torque equivalent, " +
                "written as CSV to <BepInEx>/SU34-JointLoads on DumpKey, at the end of a timed window, on leaving local physics or on destruction.");
            JointLoadDumpKey = Config.Bind("JointLoadProbe", "DumpKey", new KeyboardShortcut(KeyCode.F9, KeyCode.LeftControl),
                "Write the open joint-load window as CSV and start a new one (needs [JointLoadProbe] Enabled = true).");
            JointLoadWindowSeconds = Config.Bind("JointLoadProbe", "WindowSeconds", 0f,
                "Close and write the window automatically after this many seconds (0 = only on DumpKey, leaving local physics or destruction).");
            JointLoadFlagRatio = Config.Bind("JointLoadProbe", "FlagRatio", 0.35f,
                "Ratio counted as 'over' in the CSV and the log summary.");
            VerboseLogging = Config.Bind("Debug", "VerboseLogging", false, "Log per-aircraft setup details and the 3,000-step cost lines.");
            ContactExclusion.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.ApplySwitch());
            AttachedContactMargin.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.MarkDirty("margin changed"));
            bool designFallback = SU34Names.DesignFallback;   // a local, not the const: no CS0162 in design (non-fallback) builds
            if (designFallback)
                Log.LogWarning("SU34: built from the contract FALLBACK (no design.json at generation time): root inertia stays automatic.");

            Harmony = new Harmony(SU34Config.HarmonyId);
            Joints035.Install(Harmony, "SU34"); Joints035.Passes(128, "SU34");
            Fix035.Install(Harmony, Logger);
            int ok = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(SU34Plugin).Assembly))
            {
                if (type == null || !type.IsClass || type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try
                {
                    // One processor per class: a refusal or exception in one patch class never blocks the others.
                    var patched = Harmony.CreateClassProcessor(type).Patch();
                    if (patched != null && patched.Count > 0) ok++;
                }
                catch (Exception e)
                {
                    failed++;
                    Log.LogError($"SU34: patch class {type.Name} not applied; that feature stays native. {e.GetType().Name}: {e.Message}");
                }
            }
            Log.LogInfo($"SU34 runtime {SU34Config.PluginVersion} active: {ok} patch classes applied, {failed} failed (Harmony id {SU34Config.HarmonyId}; design {SU34Names.DesignSource}).");
        }

        void OnDestroy()
        {
            try { SU34AircraftController.DisposeAll(); } catch (Exception e) { Log?.LogWarning("SU34: dispose failed: " + e.Message); }
            if (!Quitting) SU34EngineFans.ClearCache();
            try { Harmony?.UnpatchSelf(); } catch (Exception e) { Log?.LogWarning("SU34: unpatch failed: " + e.Message); }
        }

        /// <summary>Bind an extra feature switch (for sibling modules such as AI/HUD). Default on unless stated.</summary>
        public static ConfigEntry<bool> BindSwitch(string section, string key, bool defaultValue, string description)
        {
            if (Instance == null) return null;
            return Instance.Config.Bind(section, key, defaultValue, description);
        }

        /// <summary>True for an Su-34 aircraft instance in a scene (never a prefab asset).</summary>
        public static bool IsOwned(Aircraft aircraft)
        {
            if (aircraft == null) return false;
            var def = aircraft.definition;
            if (def == null || def.jsonKey != SU34Config.DefinitionKey) return false;
            return aircraft.gameObject.scene.IsValid();
        }

        /// <summary>True when the unit is an owned Su-34 aircraft.</summary>
        public static bool IsOwned(Unit unit) => unit is Aircraft a && IsOwned(a);

        internal static bool On(ConfigEntry<bool> entry) => entry == null || entry.Value;

        static void ForEachController(Action<SU34AircraftController> action)
        {
            var list = SU34AircraftController.All;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c == null) continue;
                try { action(c); }
                catch (Exception e) { SU34Log.WarnOnce("switch:" + e.GetType().Name, "applying a feature switch failed: " + e.Message); }
            }
        }
    }

    /// <summary>Logging helpers: one-time messages keyed by a string (no spam from per-step code).</summary>
    public static class SU34Log
    {
        static readonly HashSet<string> once = new HashSet<string>();

        public static void Info(string message) => SU34Plugin.Log?.LogInfo("SU34: " + message);
        public static void Warn(string message) => SU34Plugin.Log?.LogWarning("SU34: " + message);
        public static void Error(string message) => SU34Plugin.Log?.LogError("SU34: " + message);
        public static void Verbose(string message) { if (SU34Plugin.VerboseLogging != null && SU34Plugin.VerboseLogging.Value) Info(message); }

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
    public static class SU34Reflect
    {
        public static AccessTools.FieldRef<TObj, TField> Field<TObj, TField>(string name) where TObj : class
        {
            try
            {
                var fi = AccessTools.Field(typeof(TObj), name);
                if (fi == null || fi.FieldType != typeof(TField))
                {
                    SU34Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name,
                        $"native member {typeof(TObj).Name}.{name} ({typeof(TField).Name}) not found; the feature that needs it stays native.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TObj, TField>(fi);
            }
            catch (Exception e)
            {
                SU34Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name, $"native member {typeof(TObj).Name}.{name} not accessible ({e.Message}); feature stays native.");
                return null;
            }
        }

        public static FieldInfo FieldInfo(Type type, string name)
        {
            var fi = AccessTools.Field(type, name);
            if (fi == null) SU34Log.WarnOnce("reflect:" + type.Name + "." + name, $"native member {type.Name}.{name} not found; the feature that needs it stays native.");
            return fi;
        }
    }

    // ---- lifecycle hooks ----------------------------------------------------------------------------------------------

    /// <summary>Aircraft.SetComplexPhysics (public, void): every part has its own Rigidbody and FixedJoints afterwards.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class SU34Patch_SetComplexPhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (SU34Plugin.IsOwned(__instance)) SU34AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { SU34Log.WarnOnce("lifecycle:complex", "SetComplexPhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>Aircraft.SetSimplePhysics (public, void): parts merged under the root body (remote copies, authority loss).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class SU34Patch_SetSimplePhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (SU34Plugin.IsOwned(__instance)) SU34AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { SU34Log.WarnOnce("lifecycle:simple", "SetSimplePhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>AeroPart.Repair (public override): part re-posed at its attachment; collider ignore flags must be re-asserted.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
    static class SU34Patch_AeroPartRepair
    {
        // Always applied: the ContactExclusion switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare() => true;

        static void Postfix(AeroPart __instance)
        {
            try
            {
                if (!SU34Plugin.On(SU34Plugin.ContactExclusion)) return;
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !SU34Plugin.IsOwned(a)) return;
                SU34AircraftController.Get(a)?.Contacts?.MarkDirty("part repaired: " + __instance.name);
            }
            catch (Exception e) { SU34Log.WarnOnce("lifecycle:repair", "AeroPart.Repair hook failed: " + e.Message); }
        }
    }
}
