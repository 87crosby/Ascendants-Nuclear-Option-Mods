// Y-20 runtime companion 0.1.6: BepInEx plugin entry point, feature switches, Harmony bootstrap and aircraft lifecycle hooks.
// Features (each in its own file with its own patch classes, so this file stays stable): Y20Contacts (generic own-part contact
// exclusion + ejection clearance), Y20MassCenters, Y20RootInertia, Y20Propulsion (4 turbofans, fan spin), Y20ThrustReverser, Y20DoorController (rear doors, air-drop guard, ground-unload fix),
// Y20AIFallbackGuard, Y20MassProbe (QA mass probe + levers, off), Y20VaporPoints,
// Y20MapIcon, Y20JointLoadProbe (telemetry, off), Y20ScreenPages (stub), Y20HangarGuard (U7 stock-hangar guard: XL hangars only). TVC, gear, bays and weapons stay native. CI-109's
// propeller, supercharger, taildragger, ground-pitch, AI take-off assist, loadout guard and read-back features were removed (round 2).
//
// Everything acts only on aircraft whose UnitDefinition.jsonKey == "Y20" and that live in a scene (prefab assets are
// excluded). Every other aircraft takes the exact native path. Each feature is wrapped so that an exception logs once and
// leaves that aircraft's feature native (Y20Feature.Fail).
//
// Lifecycle (verified against the installed Assembly-CSharp, rt-work/il/Aircraft.cs):
//   * Aircraft.OnStartClient -> SetLocalSim(CheckIfLocalSim()) -> SetComplexPhysics (local simulation: player's own aircraft,
//     server-side AI) or SetSimplePhysics (remote copies). Both are public and hooked here with postfixes; the first one
//     attaches the Y20AircraftController, later ones switch its physics mode.
//   * The spawn-menu preview (AircraftSelectionMenu.SpawnPreview) instantiates the prefab with networked == false and calls
//     SetComplexPhysics itself; the controller attaches in Y20SimMode.Preview and leaves everything native there.
//   * SetLocalSim(false) after authority loss calls SetSimplePhysics -> controller goes Remote (contacts idle).
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace Y20Runtime
{
    [BepInPlugin(Y20Config.PluginGuid, Y20Config.PluginName, Y20Config.PluginVersion)]
    [BepInDependency(Y20Config.BlueprinterGuid, BepInDependency.DependencyFlags.HardDependency)]
    // XL-Hangar loads first when installed, so Y20HangarGuard's startup line sees its patches (the rule itself does not depend on it).
    [BepInDependency(Y20HangarGuardRules.XLHangarGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Y20Plugin : BaseUnityPlugin
    {
        public static Y20Plugin Instance { get; private set; }
        internal static ManualLogSource Log;
        public static Harmony Harmony { get; private set; }

        // ---- config entries (BepInEx/config/y20.runtime.cfg). Defaults are documented in RUNTIME.md section 3: every feature on
        //      except the joint-load probe and verbose logging; margin 0.1 m. Feature files bind their own entries (BindSwitch /
        //      BindString / BindFloat) from their patch classes' Prepare. -----------------------------------------------------------
        public static ConfigEntry<bool> ContactExclusion;
        /// <summary>[Physics] AttachedContactMargin (m), resolved by Y20ContactLogic.ResolveMargin.</summary>
        public static ConfigEntry<float> AttachedContactMargin;
        public static ConfigEntry<bool> EjectionClearance;
        /// <summary>L31 joint-load probe (read-only, lean-pass telemetry). Defaults OFF (as PropReverse, L33).</summary>
        public static ConfigEntry<bool> JointLoadProbe;
        public static ConfigEntry<KeyboardShortcut> JointLoadDumpKey;
        public static ConfigEntry<float> JointLoadWindowSeconds;
        public static ConfigEntry<float> JointLoadFlagRatio;
        public static ConfigEntry<bool> VerboseLogging;
        /// <summary>R0b (HC-77 0.3.4 port): spin the turbofan fan frames from Turbofan.GetRPMRatio. Default ON (visual only).</summary>
        public static ConfigEntry<bool> FanSpin;
        /// <summary>R1a (PB-264 port): AI fallback loadout guard (nuclear picks nulled). Default ON.</summary>
        public static ConfigEntry<bool> AIFallbackGuard;

        /// <summary>True once the application has started quitting (Application.quitting). Teardown then never writes native state
        /// back: every scene object is being destroyed in an arbitrary order (QA r1 R-1).</summary>
        public static bool Quitting { get; private set; }

        void Awake()
        {
            Instance = this;
            Log = Logger;
            Application.quitting += () => Quitting = true;
            ContactExclusion = Config.Bind("Features", "ContactExclusion", true,
                "Ignore contacts between the Y-20's own attached part colliders whose root-frame bounds come within [Physics] AttachedContactMargin " +
                "(generic, no part names; jointed pairs included; released on detach once clear). Load-bearing: off = native contacts, overlapping " +
                "hulls then push the parked airframe apart.");
            AttachedContactMargin = Config.Bind("Physics", "AttachedContactMargin", Y20ContactLogic.DefaultMargin,
                "Bounds margin (m) of the own-part contact exclusion, clamped to 0.01-0.5; NaN -> 0.1. Default 0.1 (MiG-31BM 0.1.53 / Su-35). " +
                "If own contacts appear in flight, 0.5 is the no-rebuild fallback.");
            EjectionClearance = Config.Bind("Features", "EjectionClearance", true,
                "Clear the ejected canopy, the ejection seat and the pilot against every own collider (Su-35 Runtime107). Ground bail-outs stay native. " +
                "Off = native (depenetration impulses can hit the airframe).");
            JointLoadProbe = Config.Bind("Features", "JointLoadProbe", false,
                "Joint-load probe (L31, lean in-game pass; default OFF): per native part joint of a locally simulated Y-20, peak |force| / (PartJoint.breakForce x 10) " +
                "and the torque equivalent, written as CSV to <BepInEx>/Y20-JointLoads on [JointLoadProbe] DumpKey, at the end of a timed window, on leaving local physics " +
                "or when the aircraft is destroyed. Read-only: no physics or joint value is changed.");
            JointLoadDumpKey = Config.Bind("JointLoadProbe", "DumpKey", new KeyboardShortcut(KeyCode.F9, KeyCode.LeftControl),
                "Write the open joint-load window as CSV and start a new one (needs [Features] JointLoadProbe = true).");
            JointLoadWindowSeconds = Config.Bind("JointLoadProbe", "WindowSeconds", 0f,
                "Close and write the window automatically after this many seconds (0 = only on DumpKey, leaving local physics or destruction).");
            JointLoadFlagRatio = Config.Bind("JointLoadProbe", "FlagRatio", 0.35f,
                "Ratio counted as 'over' in the CSV (over_flag) and the log summary (DAMAGE-1.4 section 7: every link <= 0.35 of break in a limit-g pull).");
            VerboseLogging = Config.Bind("Debug", "VerboseLogging", false, "Log per-aircraft setup details.");
            FanSpin = Config.Bind("Features", "FanSpin", true,
                "Spin the four turbofan fan frames (Y20_Fan_<EngineKey>) from each engine's native RPM ratio (anti-strobe capped). Off = fans still.");
            AIFallbackGuard = Config.Bind("Features", "AIFallbackGuard", true,
                "When no preset qualifies for an AI Y-20, null nuclear picks of the native fallback loadout (PB-264 R4 rule; Y-20 U3 roster open).");
            // switches that hand native objects back must act when toggled at runtime (the others are read every step)
            ContactExclusion.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.ApplySwitch());
            AttachedContactMargin.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.MarkDirty("margin changed"));
            Y20Log.Info($"config: contact margin {ContactMargin.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} m.");

            Harmony = new Harmony(Y20Config.HarmonyId);
            Joints035.Install(Harmony, "Y20");
            Fix035.Install(Harmony, Logger);
            Cargo035.Install(Harmony);
            Cargo035.Spawned += (a, cargo, unit) => { if (IsOwned(a)) Y20AircraftController.Get(a)?.Doors?.OnCargoSpawned(unit); };
            int ok = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(Y20Plugin).Assembly))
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
                    Log.LogError($"Y20: patch class {type.Name} not applied; that feature stays native. {e.GetType().Name}: {e.Message}");
                }
            }
            LargeHangar.Install(Harmony, m => Log.LogWarning(m));
            Log.LogInfo($"Y20 runtime {Y20Config.PluginVersion} active: {ok} patch classes applied, {failed} failed (Harmony id {Y20Config.HarmonyId}).");
            Y20HangarGuard.VerifyApplied();   // logs an error if a stock-hangar guard postfix is missing (never throws)
        }

        void OnDestroy()
        {
            try { Y20AircraftController.DisposeAll(); } catch (Exception e) { Log?.LogWarning("Y20: dispose failed: " + e.Message); }
            try { Harmony?.UnpatchSelf(); } catch (Exception e) { Log?.LogWarning("Y20: unpatch failed: " + e.Message); }
        }

        /// <summary>Bind an extra feature switch (feature files). Null before Awake (then the feature reads as on: Y20Plugin.On).</summary>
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

        public static ConfigEntry<int> BindInt(string section, string key, int defaultValue, string description)
        {
            if (Instance == null) return null;
            return Instance.Config.Bind(section, key, defaultValue, description);
        }

        /// <summary>The live own-part contact margin (m): the config entry resolved by Y20ContactLogic.ResolveMargin.</summary>
        public static float ContactMargin => Y20ContactLogic.ResolveMargin(AttachedContactMargin != null ? AttachedContactMargin.Value : Y20ContactLogic.DefaultMargin);

        /// <summary>True for an Y-20 aircraft instance in a scene (never a prefab asset).</summary>
        public static bool IsOwned(Aircraft aircraft)
        {
            if (aircraft == null) return false;
            var def = aircraft.definition;
            if (def == null || def.jsonKey != Y20Config.DefinitionKey) return false;
            return aircraft.gameObject.scene.IsValid();
        }

        /// <summary>True when the unit is an owned Y-20 aircraft.</summary>
        public static bool IsOwned(Unit unit) => unit is Aircraft a && IsOwned(a);

        internal static bool On(ConfigEntry<bool> entry) => entry == null || entry.Value;

        static void ForEachController(Action<Y20AircraftController> action)
        {
            var list = Y20AircraftController.All;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c == null) continue;
                try { action(c); }
                catch (Exception e) { Y20Log.WarnOnce("switch:" + e.GetType().Name, "applying a feature switch failed: " + e.Message); }
            }
        }
    }

    /// <summary>Logging helpers: one-time messages keyed by a string (no spam from per-step code).</summary>
    public static class Y20Log
    {
        static readonly HashSet<string> once = new HashSet<string>();

        public static void Info(string message) => Y20Plugin.Log?.LogInfo("Y20: " + message);
        public static void Warn(string message) => Y20Plugin.Log?.LogWarning("Y20: " + message);
        public static void Error(string message) => Y20Plugin.Log?.LogError("Y20: " + message);
        public static void Verbose(string message) { if (Y20Plugin.VerboseLogging != null && Y20Plugin.VerboseLogging.Value) Info(message); }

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
    public static class Y20Reflect
    {
        public static AccessTools.FieldRef<TObj, TField> Field<TObj, TField>(string name) where TObj : class
        {
            try
            {
                var fi = AccessTools.Field(typeof(TObj), name);
                if (fi == null || fi.FieldType != typeof(TField))
                {
                    Y20Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name,
                        $"native member {typeof(TObj).Name}.{name} ({typeof(TField).Name}) not found; the feature that needs it stays native.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TObj, TField>(fi);
            }
            catch (Exception e)
            {
                Y20Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name, $"native member {typeof(TObj).Name}.{name} not accessible ({e.Message}); feature stays native.");
                return null;
            }
        }

        public static FieldInfo FieldInfo(Type type, string name)
        {
            var fi = AccessTools.Field(type, name);
            if (fi == null) Y20Log.WarnOnce("reflect:" + type.Name + "." + name, $"native member {type.Name}.{name} not found; the feature that needs it stays native.");
            return fi;
        }
    }

    // ---- lifecycle hooks ----------------------------------------------------------------------------------------------

    /// <summary>Aircraft.SetComplexPhysics (public, void): every part has its own Rigidbody and FixedJoints afterwards.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class Y20Patch_SetComplexPhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (Y20Plugin.IsOwned(__instance)) Y20AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { Y20Log.WarnOnce("lifecycle:complex", "SetComplexPhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>Aircraft.SetSimplePhysics (public, void): parts merged under the root body (remote copies, authority loss).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class Y20Patch_SetSimplePhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (Y20Plugin.IsOwned(__instance)) Y20AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { Y20Log.WarnOnce("lifecycle:simple", "SetSimplePhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>AeroPart.Repair (public override): part re-posed at its attachment; collider ignore flags must be re-asserted.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
    static class Y20Patch_AeroPartRepair
    {
        // Always applied: the ContactExclusion switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare() => true;

        static void Postfix(AeroPart __instance)
        {
            try
            {
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !Y20Plugin.IsOwned(a)) return;
                if (Y20Plugin.On(Y20Plugin.ContactExclusion)) Y20AircraftController.Get(a)?.Contacts?.MarkDirty("part repaired: " + __instance.name);
            }
            catch (Exception e) { Y20Log.WarnOnce("lifecycle:repair", "AeroPart.Repair hook failed: " + e.Message); }
        }
    }
}
