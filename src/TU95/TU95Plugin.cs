// Tu-95 runtime companion 0.1.0: BepInEx plugin entry point, feature switches, Harmony bootstrap and aircraft lifecycle hooks.
// Features (each in its own file with its own patch classes, so this file stays stable): TU95Contacts (generic own-part contact
// exclusion + ejection clearance), TU95MassCenters, TU95RootInertia, TU95Propulsion (auto-feather both contra discs), TU95PropSpawnPreset,
// TU95AIFallbackGuard, TU95MassProbe (QA mass probe + levers, off), TU95VaporPoints,
// TU95MapIcon, TU95JointLoadProbe (telemetry, off), TU95ScreenPages (stub), TU95HangarGuard (U7 stock-hangar guard: XL hangars only). TVC, gear, bays and weapons stay native. CI-109's
// propeller, supercharger, taildragger, ground-pitch, AI take-off assist, loadout guard and read-back features were removed (round 2).
//
// Everything acts only on aircraft whose UnitDefinition.jsonKey == "TU95" and that live in a scene (prefab assets are
// excluded). Every other aircraft takes the exact native path. Each feature is wrapped so that an exception logs once and
// leaves that aircraft's feature native (TU95Feature.Fail).
//
// Lifecycle (verified against the installed Assembly-CSharp, rt-work/il/Aircraft.cs):
//   * Aircraft.OnStartClient -> SetLocalSim(CheckIfLocalSim()) -> SetComplexPhysics (local simulation: player's own aircraft,
//     server-side AI) or SetSimplePhysics (remote copies). Both are public and hooked here with postfixes; the first one
//     attaches the TU95AircraftController, later ones switch its physics mode.
//   * The spawn-menu preview (AircraftSelectionMenu.SpawnPreview) instantiates the prefab with networked == false and calls
//     SetComplexPhysics itself; the controller attaches in TU95SimMode.Preview and leaves everything native there.
//   * SetLocalSim(false) after authority loss calls SetSimplePhysics -> controller goes Remote (contacts idle).
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    [BepInPlugin(TU95Config.PluginGuid, TU95Config.PluginName, TU95Config.PluginVersion)]
    [BepInDependency(TU95Config.BlueprinterGuid, BepInDependency.DependencyFlags.HardDependency)]
    // XL-Hangar loads first when installed, so TU95HangarGuard's startup line sees its patches (the rule itself does not depend on it).
    [BepInDependency(TU95HangarGuardRules.XLHangarGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class TU95Plugin : BaseUnityPlugin
    {
        public static TU95Plugin Instance { get; private set; }
        internal static ManualLogSource Log;
        public static Harmony Harmony { get; private set; }

        // ---- config entries (BepInEx/config/tu95.runtime.cfg). Defaults are documented in RUNTIME.md section 3: every feature on
        //      except the joint-load probe and verbose logging; margin 0.1 m. Feature files bind their own entries (BindSwitch /
        //      BindString / BindFloat) from their patch classes' Prepare. -----------------------------------------------------------
        public static ConfigEntry<bool> ContactExclusion;
        /// <summary>[Physics] AttachedContactMargin (m), resolved by TU95ContactLogic.ResolveMargin.</summary>
        public static ConfigEntry<float> AttachedContactMargin;
        public static ConfigEntry<bool> EjectionClearance;
        /// <summary>L31 joint-load probe (read-only, lean-pass telemetry). Defaults OFF (as PropReverse, L33).</summary>
        public static ConfigEntry<bool> JointLoadProbe;
        public static ConfigEntry<KeyboardShortcut> JointLoadDumpKey;
        public static ConfigEntry<float> JointLoadWindowSeconds;
        public static ConfigEntry<float> JointLoadFlagRatio;
        public static ConfigEntry<bool> VerboseLogging;
        /// <summary>R1a (PB-264 r6 port): feather both contra discs of an engine that lost power. Default ON.</summary>
        public static ConfigEntry<bool> AutoFeather;
        /// <summary>R1a (PB-264 port): governed prop state on the first frame of an air spawn. Default ON.</summary>
        public static ConfigEntry<bool> PropSpawnPreset;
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
                "Ignore contacts between the Tu-95's own attached part colliders whose root-frame bounds come within [Physics] AttachedContactMargin " +
                "(generic, no part names; jointed pairs included; released on detach once clear). Load-bearing: off = native contacts, overlapping " +
                "hulls then push the parked airframe apart.");
            AttachedContactMargin = Config.Bind("Physics", "AttachedContactMargin", TU95ContactLogic.DefaultMargin,
                "Bounds margin (m) of the own-part contact exclusion, clamped to 0.01-0.5; NaN -> 0.1. Default 0.1 (MiG-31BM 0.1.53 / Su-35). " +
                "If own contacts appear in flight, 0.5 is the no-rebuild fallback.");
            EjectionClearance = Config.Bind("Features", "EjectionClearance", true,
                "Clear the ejected canopy, the ejection seat and the pilot against every own collider (Su-35 Runtime107). Ground bail-outs stay native. " +
                "Off = native (depenetration impulses can hit the airframe).");
            JointLoadProbe = Config.Bind("Features", "JointLoadProbe", false,
                "Joint-load probe (L31, lean in-game pass; default OFF): per native part joint of a locally simulated Tu-95, peak |force| / (PartJoint.breakForce x 10) " +
                "and the torque equivalent, written as CSV to <BepInEx>/TU95-JointLoads on [JointLoadProbe] DumpKey, at the end of a timed window, on leaving local physics " +
                "or when the aircraft is destroyed. Read-only: no physics or joint value is changed.");
            JointLoadDumpKey = Config.Bind("JointLoadProbe", "DumpKey", new KeyboardShortcut(KeyCode.F9, KeyCode.LeftControl),
                "Write the open joint-load window as CSV and start a new one (needs [Features] JointLoadProbe = true).");
            JointLoadWindowSeconds = Config.Bind("JointLoadProbe", "WindowSeconds", 0f,
                "Close and write the window automatically after this many seconds (0 = only on DumpKey, leaving local physics or destruction).");
            JointLoadFlagRatio = Config.Bind("JointLoadProbe", "FlagRatio", 0.35f,
                "Ratio counted as 'over' in the CSV (over_flag) and the log summary (DAMAGE-1.4 section 7: every link <= 0.35 of break in a limit-g pull).");
            VerboseLogging = Config.Bind("Debug", "VerboseLogging", false, "Log per-aircraft setup details.");
            AutoFeather = Config.Bind("Features", "AutoFeather", true,
                "Feather BOTH contra discs of an engine that gives no power (dead, no fuel, ignition off, thin air) after 0.5 s, by raising the discs' " +
                "pitch limits to 88 deg (PB-264 r6 method); limits ramp back when the engine runs. Off = native windmilling at governed pitch.");
            PropSpawnPreset = Config.Bind("Features", "PropSpawnPreset", true,
                "On an air spawn, start every prop disc governed (rpm = rpmLimit, pitch from the inflow angle) instead of the native ~2 s windmill transient.");
            AIFallbackGuard = Config.Bind("Features", "AIFallbackGuard", true,
                "When no preset qualifies for an AI Tu-95, null nuclear picks of the native fallback loadout (PB-264 R4 rule; Tu-95 U3 roster open).");
            // switches that hand native objects back must act when toggled at runtime (the others are read every step)
            ContactExclusion.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.ApplySwitch());
            AttachedContactMargin.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.MarkDirty("margin changed"));
            TU95Log.Info($"config: contact margin {ContactMargin.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} m.");

            Harmony = new Harmony(TU95Config.HarmonyId);
            Joints035.Install(Harmony, "TU95");
            Fix035.Install(Harmony, Logger);
            int ok = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(TU95Plugin).Assembly))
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
                    Log.LogError($"TU95: patch class {type.Name} not applied; that feature stays native. {e.GetType().Name}: {e.Message}");
                }
            }
            LargeHangar.Install(Harmony, m => Log.LogWarning(m));
            Log.LogInfo($"TU95 runtime {TU95Config.PluginVersion} active: {ok} patch classes applied, {failed} failed (Harmony id {TU95Config.HarmonyId}).");
            TU95HangarGuard.VerifyApplied();   // logs an error if a stock-hangar guard postfix is missing (never throws)
        }

        void OnDestroy()
        {
            try { TU95AircraftController.DisposeAll(); } catch (Exception e) { Log?.LogWarning("TU95: dispose failed: " + e.Message); }
            try { Harmony?.UnpatchSelf(); } catch (Exception e) { Log?.LogWarning("TU95: unpatch failed: " + e.Message); }
        }

        /// <summary>Bind an extra feature switch (feature files). Null before Awake (then the feature reads as on: TU95Plugin.On).</summary>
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

        /// <summary>The live own-part contact margin (m): the config entry resolved by TU95ContactLogic.ResolveMargin.</summary>
        public static float ContactMargin => TU95ContactLogic.ResolveMargin(AttachedContactMargin != null ? AttachedContactMargin.Value : TU95ContactLogic.DefaultMargin);

        /// <summary>True for an Tu-95 aircraft instance in a scene (never a prefab asset).</summary>
        public static bool IsOwned(Aircraft aircraft)
        {
            if (aircraft == null) return false;
            var def = aircraft.definition;
            if (def == null || def.jsonKey != TU95Config.DefinitionKey) return false;
            return aircraft.gameObject.scene.IsValid();
        }

        /// <summary>True when the unit is an owned Tu-95 aircraft.</summary>
        public static bool IsOwned(Unit unit) => unit is Aircraft a && IsOwned(a);

        internal static bool On(ConfigEntry<bool> entry) => entry == null || entry.Value;

        static void ForEachController(Action<TU95AircraftController> action)
        {
            var list = TU95AircraftController.All;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c == null) continue;
                try { action(c); }
                catch (Exception e) { TU95Log.WarnOnce("switch:" + e.GetType().Name, "applying a feature switch failed: " + e.Message); }
            }
        }
    }

    /// <summary>Logging helpers: one-time messages keyed by a string (no spam from per-step code).</summary>
    public static class TU95Log
    {
        static readonly HashSet<string> once = new HashSet<string>();

        public static void Info(string message) => TU95Plugin.Log?.LogInfo("TU95: " + message);
        public static void Warn(string message) => TU95Plugin.Log?.LogWarning("TU95: " + message);
        public static void Error(string message) => TU95Plugin.Log?.LogError("TU95: " + message);
        public static void Verbose(string message) { if (TU95Plugin.VerboseLogging != null && TU95Plugin.VerboseLogging.Value) Info(message); }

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
    public static class TU95Reflect
    {
        public static AccessTools.FieldRef<TObj, TField> Field<TObj, TField>(string name) where TObj : class
        {
            try
            {
                var fi = AccessTools.Field(typeof(TObj), name);
                if (fi == null || fi.FieldType != typeof(TField))
                {
                    TU95Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name,
                        $"native member {typeof(TObj).Name}.{name} ({typeof(TField).Name}) not found; the feature that needs it stays native.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TObj, TField>(fi);
            }
            catch (Exception e)
            {
                TU95Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name, $"native member {typeof(TObj).Name}.{name} not accessible ({e.Message}); feature stays native.");
                return null;
            }
        }

        public static FieldInfo FieldInfo(Type type, string name)
        {
            var fi = AccessTools.Field(type, name);
            if (fi == null) TU95Log.WarnOnce("reflect:" + type.Name + "." + name, $"native member {type.Name}.{name} not found; the feature that needs it stays native.");
            return fi;
        }
    }

    // ---- lifecycle hooks ----------------------------------------------------------------------------------------------

    /// <summary>Aircraft.SetComplexPhysics (public, void): every part has its own Rigidbody and FixedJoints afterwards.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class TU95Patch_SetComplexPhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (TU95Plugin.IsOwned(__instance)) TU95AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("lifecycle:complex", "SetComplexPhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>Aircraft.SetSimplePhysics (public, void): parts merged under the root body (remote copies, authority loss).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class TU95Patch_SetSimplePhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (TU95Plugin.IsOwned(__instance)) TU95AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("lifecycle:simple", "SetSimplePhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>AeroPart.Repair (public override): part re-posed at its attachment; collider ignore flags must be re-asserted.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
    static class TU95Patch_AeroPartRepair
    {
        // Always applied: the ContactExclusion switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare() => true;

        static void Postfix(AeroPart __instance)
        {
            try
            {
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !TU95Plugin.IsOwned(a)) return;
                if (TU95Plugin.On(TU95Plugin.ContactExclusion)) TU95AircraftController.Get(a)?.Contacts?.MarkDirty("part repaired: " + __instance.name);
            }
            catch (Exception e) { TU95Log.WarnOnce("lifecycle:repair", "AeroPart.Repair hook failed: " + e.Message); }
        }
    }
}
