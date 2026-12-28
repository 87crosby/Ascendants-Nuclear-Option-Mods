// Su-57 runtime companion 0.1.0: BepInEx plugin entry point, feature switches, Harmony bootstrap and aircraft lifecycle hooks.
// Features (each in its own file with its own patch classes, so this file stays stable): SU57Contacts (generic own-part contact
// exclusion + ejection clearance), SU57MassCenters, SU57RootInertia, SU57WingMechanization (LEVCON / LE flap jam), SU57VaporPoints,
// SU57MapIcon, SU57JointLoadProbe (telemetry, off), SU57ScreenPages (stub). TVC, gear, bays and weapons stay native. CI-109's
// propeller, supercharger, taildragger, ground-pitch, AI take-off assist, loadout guard and read-back features were removed (round 2).
//
// Everything acts only on aircraft whose UnitDefinition.jsonKey == "SU57" and that live in a scene (prefab assets are
// excluded). Every other aircraft takes the exact native path. Each feature is wrapped so that an exception logs once and
// leaves that aircraft's feature native (SU57Feature.Fail).
//
// Lifecycle (verified against the installed Assembly-CSharp, rt-work/il/Aircraft.cs):
//   * Aircraft.OnStartClient -> SetLocalSim(CheckIfLocalSim()) -> SetComplexPhysics (local simulation: player's own aircraft,
//     server-side AI) or SetSimplePhysics (remote copies). Both are public and hooked here with postfixes; the first one
//     attaches the SU57AircraftController, later ones switch its physics mode.
//   * The spawn-menu preview (AircraftSelectionMenu.SpawnPreview) instantiates the prefab with networked == false and calls
//     SetComplexPhysics itself; the controller attaches in SU57SimMode.Preview and leaves everything native there.
//   * SetLocalSim(false) after authority loss calls SetSimplePhysics -> controller goes Remote (contacts idle).
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SU57Runtime
{
    [BepInPlugin(SU57Config.PluginGuid, SU57Config.PluginName, SU57Config.PluginVersion)]
    [BepInDependency(SU57Config.BlueprinterGuid, BepInDependency.DependencyFlags.HardDependency)]
    public sealed class SU57Plugin : BaseUnityPlugin
    {
        public static SU57Plugin Instance { get; private set; }
        internal static ManualLogSource Log;
        public static Harmony Harmony { get; private set; }

        // ---- config entries (BepInEx/config/su57.runtime.cfg). Defaults are documented in RUNTIME.md section 3: every feature on
        //      except the joint-load probe and verbose logging; margin 0.1 m. Feature files bind their own entries (BindSwitch /
        //      BindString / BindFloat) from their patch classes' Prepare. -----------------------------------------------------------
        public static ConfigEntry<bool> ContactExclusion;
        /// <summary>[Physics] AttachedContactMargin (m), resolved by SU57ContactLogic.ResolveMargin.</summary>
        public static ConfigEntry<float> AttachedContactMargin;
        public static ConfigEntry<bool> EjectionClearance;
        /// <summary>Spin the left and right first-stage compressor fan rotors (FanRotor_L / FanRotor_R) from Turbojet RPM.</summary>
        public static ConfigEntry<bool> EngineFanSpin;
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
                "Ignore contacts between the Su-57's own attached part colliders whose root-frame bounds come within [Physics] AttachedContactMargin " +
                "(generic, no part names; jointed pairs included; released on detach once clear). Load-bearing: off = native contacts, overlapping " +
                "hulls then push the parked airframe apart.");
            AttachedContactMargin = Config.Bind("Physics", "AttachedContactMargin", SU57ContactLogic.DefaultMargin,
                "Bounds margin (m) of the own-part contact exclusion, clamped to 0.01-0.5; NaN -> 0.1. Default 0.1 (MiG-31BM 0.1.53 / Su-35). " +
                "If own contacts appear in flight, 0.5 is the no-rebuild fallback.");
            EjectionClearance = Config.Bind("Features", "EjectionClearance", true,
                "Clear the ejected canopy, the ejection seat and the pilot against every own collider (Su-35 Runtime107). Ground bail-outs stay native. " +
                "Off = native (depenetration impulses can hit the airframe).");
            EngineFanSpin = Config.Bind("Features", "EngineFanSpin", true,
                "Spin the first-stage compressor fan rotors inside the forward engine nacelles from live engine RPM (plus airflow windmilling when shut down in flight).");
            JointLoadProbe = Config.Bind("Features", "JointLoadProbe", false,
                "Joint-load probe (L31, lean in-game pass; default OFF): per native part joint of a locally simulated Su-57, peak |force| / (PartJoint.breakForce x 10) " +
                "and the torque equivalent, written as CSV to <BepInEx>/SU57-JointLoads on [JointLoadProbe] DumpKey, at the end of a timed window, on leaving local physics " +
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
            AttachedContactMargin.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.MarkDirty("margin changed"));
            EngineFanSpin.SettingChanged += (s, e) => ForEachController(c => c.EngineFans?.ApplySwitch());
            SU57Log.Info($"config: contact margin {ContactMargin.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} m.");

            Harmony = new Harmony(SU57Config.HarmonyId);
            Joints035.Install(Harmony, "SU57");
            Fix035.Install(Harmony, Logger);
            int ok = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(SU57Plugin).Assembly))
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
                    Log.LogError($"SU57: patch class {type.Name} not applied; that feature stays native. {e.GetType().Name}: {e.Message}");
                }
            }
            Log.LogInfo($"SU57 runtime {SU57Config.PluginVersion} active: {ok} patch classes applied, {failed} failed (Harmony id {SU57Config.HarmonyId}).");
        }

        void OnDestroy()
        {
            try { SU57AircraftController.DisposeAll(); } catch (Exception e) { Log?.LogWarning("SU57: dispose failed: " + e.Message); }
            try { Harmony?.UnpatchSelf(); } catch (Exception e) { Log?.LogWarning("SU57: unpatch failed: " + e.Message); }
        }

        /// <summary>Bind an extra feature switch (feature files). Null before Awake (then the feature reads as on: SU57Plugin.On).</summary>
        public static ConfigEntry<bool> BindSwitch(string section, string key, bool defaultValue, string description)
        {
            if (Instance == null) return null;
            return Instance.Config.Bind(section, key, defaultValue, description);
        }

        public static ConfigEntry<string> BindString(string section, string key, string defaultValue, string description)
        {
            if (Instance == null) return null;
            return Instance.Config.Bind(section, key, defaultValue, description);
        }

        public static ConfigEntry<float> BindFloat(string section, string key, float defaultValue, string description)
        {
            if (Instance == null) return null;
            return Instance.Config.Bind(section, key, defaultValue, description);
        }

        /// <summary>The live own-part contact margin (m): the config entry resolved by SU57ContactLogic.ResolveMargin.</summary>
        public static float ContactMargin => SU57ContactLogic.ResolveMargin(AttachedContactMargin != null ? AttachedContactMargin.Value : SU57ContactLogic.DefaultMargin);

        /// <summary>True for an Su-57 aircraft instance in a scene (never a prefab asset).</summary>
        public static bool IsOwned(Aircraft aircraft)
        {
            if (aircraft == null) return false;
            var def = aircraft.definition;
            if (def == null || def.jsonKey != SU57Config.DefinitionKey) return false;
            return aircraft.gameObject.scene.IsValid();
        }

        /// <summary>True when the unit is an owned Su-57 aircraft.</summary>
        public static bool IsOwned(Unit unit) => unit is Aircraft a && IsOwned(a);

        internal static bool On(ConfigEntry<bool> entry) => entry == null || entry.Value;

        static void ForEachController(Action<SU57AircraftController> action)
        {
            var list = SU57AircraftController.All;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c == null) continue;
                try { action(c); }
                catch (Exception e) { SU57Log.WarnOnce("switch:" + e.GetType().Name, "applying a feature switch failed: " + e.Message); }
            }
        }
    }

    /// <summary>Logging helpers: one-time messages keyed by a string (no spam from per-step code).</summary>
    public static class SU57Log
    {
        static readonly HashSet<string> once = new HashSet<string>();

        public static void Info(string message) => SU57Plugin.Log?.LogInfo("SU57: " + message);
        public static void Warn(string message) => SU57Plugin.Log?.LogWarning("SU57: " + message);
        public static void Error(string message) => SU57Plugin.Log?.LogError("SU57: " + message);
        public static void Verbose(string message) { if (SU57Plugin.VerboseLogging != null && SU57Plugin.VerboseLogging.Value) Info(message); }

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
    public static class SU57Reflect
    {
        public static AccessTools.FieldRef<TObj, TField> Field<TObj, TField>(string name) where TObj : class
        {
            try
            {
                var fi = AccessTools.Field(typeof(TObj), name);
                if (fi == null || fi.FieldType != typeof(TField))
                {
                    SU57Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name,
                        $"native member {typeof(TObj).Name}.{name} ({typeof(TField).Name}) not found; the feature that needs it stays native.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TObj, TField>(fi);
            }
            catch (Exception e)
            {
                SU57Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name, $"native member {typeof(TObj).Name}.{name} not accessible ({e.Message}); feature stays native.");
                return null;
            }
        }

        public static FieldInfo FieldInfo(Type type, string name)
        {
            var fi = AccessTools.Field(type, name);
            if (fi == null) SU57Log.WarnOnce("reflect:" + type.Name + "." + name, $"native member {type.Name}.{name} not found; the feature that needs it stays native.");
            return fi;
        }
    }

    // ---- lifecycle hooks ----------------------------------------------------------------------------------------------

    /// <summary>Aircraft.SetComplexPhysics (public, void): every part has its own Rigidbody and FixedJoints afterwards.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class SU57Patch_SetComplexPhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (SU57Plugin.IsOwned(__instance)) SU57AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { SU57Log.WarnOnce("lifecycle:complex", "SetComplexPhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>Aircraft.SetSimplePhysics (public, void): parts merged under the root body (remote copies, authority loss).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class SU57Patch_SetSimplePhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (SU57Plugin.IsOwned(__instance)) SU57AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { SU57Log.WarnOnce("lifecycle:simple", "SetSimplePhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>AeroPart.Repair (public override): part re-posed at its attachment; collider ignore flags must be re-asserted.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
    static class SU57Patch_AeroPartRepair
    {
        // Always applied: the ContactExclusion switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare() => true;

        static void Postfix(AeroPart __instance)
        {
            try
            {
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !SU57Plugin.IsOwned(a)) return;
                SU57WingMechanization.OnRepair(__instance);
                if (SU57Plugin.On(SU57Plugin.ContactExclusion)) SU57AircraftController.Get(a)?.Contacts?.MarkDirty("part repaired: " + __instance.name);
            }
            catch (Exception e) { SU57Log.WarnOnce("lifecycle:repair", "AeroPart.Repair hook failed: " + e.Message); }
        }
    }
}
