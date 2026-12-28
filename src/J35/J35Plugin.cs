// J-35 scoped BepInEx entry point. Local flight physics, cockpit, fan motion, damage and map icon.
// Everything acts only on aircraft whose UnitDefinition.jsonKey == "J35" and that live in a scene (prefab assets are
// excluded). Every other aircraft takes the exact native path. Each feature is wrapped so that an exception logs once and
// leaves that aircraft's feature native (J35Feature.Fail).
//
// Lifecycle (verified against the installed Assembly-CSharp, rt-work/il/Aircraft.cs):
//   * Aircraft.OnStartClient -> SetLocalSim(CheckIfLocalSim()) -> SetComplexPhysics (local simulation: player's own aircraft,
//     server-side AI) or SetSimplePhysics (remote copies). Both are public and hooked here with postfixes; the first one
//     attaches the J35AircraftController, later ones switch its physics mode.
//   * The spawn-menu preview (AircraftSelectionMenu.SpawnPreview) instantiates the prefab with networked == false and calls
//     SetComplexPhysics itself; the controller attaches in J35SimMode.Preview and leaves everything native there.
//   * SetLocalSim(false) after authority loss calls SetSimplePhysics -> controller goes Remote (contacts idle).
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace J35Runtime
{
    [BepInPlugin(J35Config.PluginGuid, J35Config.PluginName, J35Config.PluginVersion)]
    [BepInDependency(J35Config.BlueprinterGuid, BepInDependency.DependencyFlags.HardDependency)]
    public sealed class J35Plugin : BaseUnityPlugin
    {
        public static J35Plugin Instance { get; private set; }
        internal static ManualLogSource Log;
        public static Harmony Harmony { get; private set; }

        public static ConfigEntry<bool> ContactExclusion;
        /// <summary>[Physics] AttachedContactMargin (m), resolved by J35ContactLogic.ResolveMargin.</summary>
        public static ConfigEntry<float> AttachedContactMargin;
        public static ConfigEntry<bool> EjectionClearance;
        /// <summary>Spin the left and right first-stage compressor fan rotors (FanRotor_L / FanRotor_R) from Turbojet RPM.</summary>
        public static ConfigEntry<bool> EngineFanSpin;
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
                "Ignore contacts between the J-35's own attached part colliders whose root-frame bounds come within [Physics] AttachedContactMargin " +
                "(generic, no part names; jointed pairs included; released on detach once clear). Load-bearing: off = native contacts, overlapping " +
                "hulls then push the parked airframe apart.");
            AttachedContactMargin = Config.Bind("Physics", "AttachedContactMargin", J35ContactLogic.DefaultMargin,
                "Bounds margin (m) of the own-part contact exclusion, clamped to 0.01-0.5; NaN -> 0.1. Default 0.1 (MiG-31BM 0.1.53 / Su-35). " +
                "If own contacts appear in flight, 0.5 is the no-rebuild fallback.");
            EjectionClearance = Config.Bind("Features", "EjectionClearance", true,
                "Clear the ejected canopy, the ejection seat and the pilot against every own collider (Su-35 Runtime107). Ground bail-outs stay native. " +
                "Off = native (depenetration impulses can hit the airframe).");
            EngineFanSpin = Config.Bind("Features", "EngineFanSpin", true,
                "Spin the first-stage compressor fan rotors inside the forward engine nacelles from live engine RPM (plus airflow windmilling when shut down in flight).");
            VerboseLogging = Config.Bind("Debug", "VerboseLogging", false, "Log per-aircraft setup details.");
            // switches that hand native objects back must act when toggled at runtime (the others are read every step)
            ContactExclusion.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.ApplySwitch());
            AttachedContactMargin.SettingChanged += (s, e) => ForEachController(c => c.Contacts?.MarkDirty("margin changed"));
            EngineFanSpin.SettingChanged += (s, e) => ForEachController(c => c.EngineFans?.ApplySwitch());
            J35Log.Info($"config: contact margin {ContactMargin.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} m.");

            Harmony = new Harmony(J35Config.HarmonyId);
            Joints035.Install(Harmony, "J35");
            Fix035.Install(Harmony, Logger);
            int ok = 0, failed = 0;
            foreach (var type in AccessTools.GetTypesFromAssembly(typeof(J35Plugin).Assembly))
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
                    Log.LogError($"J35: patch class {type.Name} not applied; that feature stays native. {e.GetType().Name}: {e.Message}");
                }
            }
            Log.LogInfo($"J35 runtime {J35Config.PluginVersion} active: {ok} patch classes applied, {failed} failed (Harmony id {J35Config.HarmonyId}).");
        }

        void OnDestroy()
        {
            try { J35AircraftController.DisposeAll(); } catch (Exception e) { Log?.LogWarning("J35: dispose failed: " + e.Message); }
            try { Harmony?.UnpatchSelf(); } catch (Exception e) { Log?.LogWarning("J35: unpatch failed: " + e.Message); }
        }

        /// <summary>Bind an extra feature switch (feature files). Null before Awake (then the feature reads as on: J35Plugin.On).</summary>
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

        /// <summary>The live own-part contact margin (m): the config entry resolved by J35ContactLogic.ResolveMargin.</summary>
        public static float ContactMargin => J35ContactLogic.ResolveMargin(AttachedContactMargin != null ? AttachedContactMargin.Value : J35ContactLogic.DefaultMargin);

        /// <summary>True for a J-35 aircraft instance in a scene (never a prefab asset).</summary>
        public static bool IsOwned(Aircraft aircraft)
        {
            if (aircraft == null) return false;
            var def = aircraft.definition;
            if (def == null || def.jsonKey != J35Config.DefinitionKey) return false;
            return aircraft.gameObject.scene.IsValid();
        }

        /// <summary>True when the unit is an owned J-35 aircraft.</summary>
        public static bool IsOwned(Unit unit) => unit is Aircraft a && IsOwned(a);

        internal static bool On(ConfigEntry<bool> entry) => entry == null || entry.Value;

        static void ForEachController(Action<J35AircraftController> action)
        {
            var list = J35AircraftController.All;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c == null) continue;
                try { action(c); }
                catch (Exception e) { J35Log.WarnOnce("switch:" + e.GetType().Name, "applying a feature switch failed: " + e.Message); }
            }
        }
    }

    /// <summary>Logging helpers: one-time messages keyed by a string (no spam from per-step code).</summary>
    public static class J35Log
    {
        static readonly HashSet<string> once = new HashSet<string>();

        public static void Info(string message) => J35Plugin.Log?.LogInfo("J35: " + message);
        public static void Warn(string message) => J35Plugin.Log?.LogWarning("J35: " + message);
        public static void Error(string message) => J35Plugin.Log?.LogError("J35: " + message);
        public static void Verbose(string message) { if (J35Plugin.VerboseLogging != null && J35Plugin.VerboseLogging.Value) Info(message); }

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
    public static class J35Reflect
    {
        public static AccessTools.FieldRef<TObj, TField> Field<TObj, TField>(string name) where TObj : class
        {
            try
            {
                var fi = AccessTools.Field(typeof(TObj), name);
                if (fi == null || fi.FieldType != typeof(TField))
                {
                    J35Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name,
                        $"native member {typeof(TObj).Name}.{name} ({typeof(TField).Name}) not found; the feature that needs it stays native.");
                    return null;
                }
                return AccessTools.FieldRefAccess<TObj, TField>(fi);
            }
            catch (Exception e)
            {
                J35Log.WarnOnce("reflect:" + typeof(TObj).Name + "." + name, $"native member {typeof(TObj).Name}.{name} not accessible ({e.Message}); feature stays native.");
                return null;
            }
        }

        public static FieldInfo FieldInfo(Type type, string name)
        {
            var fi = AccessTools.Field(type, name);
            if (fi == null) J35Log.WarnOnce("reflect:" + type.Name + "." + name, $"native member {type.Name}.{name} not found; the feature that needs it stays native.");
            return fi;
        }
    }

    // The runway query only knows about optional arrestor hooks. Report our
    // permanently installed hook while its supporting tail is present and alive.
    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.HasTailHook))]
    static class J35Patch_ArrestorQuery
    {
        static void Postfix(WeaponManager __instance, ref bool __result)
        {
            try
            {
                if (__result || !__instance) return;
                // CreateRB removes AeroPart transforms from the root hierarchy
                // in complex physics. Use the cockpit and unit's stable roster.
                var cockpit = __instance.GetComponent<UnitPart>();
                if (!cockpit || !(cockpit.parentUnit is Aircraft aircraft)
                    || !J35Plugin.IsOwned(aircraft) || aircraft.weaponManager != __instance
                    || aircraft.partLookup == null) return;
                foreach (var owner in aircraft.partLookup)
                {
                    if (!owner || owner.parentUnit != aircraft || owner.name != "J35_BodyAft") continue;
                    if (owner.IsDetached() || owner.hitPoints <= 0f) return;
                    // Native TailHook disables its own FixedUpdate when stowed.
                    var hook = owner.GetComponentInChildren<TailHook>();
                    if (hook && hook.name == "J35_HookHinge" && hook.unitPart == owner && hook.hookEnd)
                        __result = true;
                    return;
                }
            }
            catch (Exception e)
            {
                J35Log.WarnOnce("hook:runway", "Arrestor query failed, retaining native response: " + e);
            }
        }
    }

    // ---- lifecycle hooks ----------------------------------------------------------------------------------------------

    /// <summary>Aircraft.SetComplexPhysics (public, void): every part has its own Rigidbody and FixedJoints afterwards.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class J35Patch_SetComplexPhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (J35Plugin.IsOwned(__instance)) J35AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { J35Log.WarnOnce("lifecycle:complex", "SetComplexPhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>Aircraft.SetSimplePhysics (public, void): parts merged under the root body (remote copies, authority loss).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class J35Patch_SetSimplePhysics
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { if (J35Plugin.IsOwned(__instance)) J35AircraftController.NotifyPhysicsMode(__instance); }
            catch (Exception e) { J35Log.WarnOnce("lifecycle:simple", "SetSimplePhysics hook failed; aircraft stays native: " + e); }
        }
    }

    /// <summary>AeroPart.Repair (public override): part re-posed at its attachment; collider ignore flags must be re-asserted.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.Repair))]
    static class J35Patch_AeroPartRepair
    {
        // Always applied: the ContactExclusion switch is read in the body, so turning it on in game also gets this hook.
        static bool Prepare() => true;

        static void Postfix(AeroPart __instance)
        {
            try
            {
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !J35Plugin.IsOwned(a)) return;
                J35WingMechanization.OnRepair(__instance);
                if (J35Plugin.On(J35Plugin.ContactExclusion)) J35AircraftController.Get(a)?.Contacts?.MarkDirty("part repaired: " + __instance.name);
            }
            catch (Exception e) { J35Log.WarnOnce("lifecycle:repair", "AeroPart.Repair hook failed: " + e.Message); }
        }
    }
}
