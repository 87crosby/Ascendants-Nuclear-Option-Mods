// Tu-160 runtime companion, 0.6.3: the Su-35 mod's AAM-58 Longbow on the Tu-160 rotary drums (Art/_work/v063/lanes/weapons/
// REPORT.md). Carriage only: no guidance, seeker, flight or trajectory value is read or changed, and nothing of the other mod's
// assets is written.
//
// The Tu-160 bundle ships the mount TU160_AAM58_bay6 DISABLED (never offered, rejected by the server's loadout check), with a
// stand-in WeaponInfo (native AAM2 clone, weaponPrefab null, the Longbow's names, the drum's 0.75 s fire interval) and its own
// carried art; it references nothing of another mod. When the game initializes that mount (WeaponMount.Initialize: from the
// native Encyclopedia load and from Blueprinter's EncyclopediaLoader, which registers bundle entries in ordinal key order, so the
// MR35_ / STU53_ / SU35_ keys are registered before TU160_ ones), this postfix looks the Longbow definition up in the order
// SU35_R37M, STU53_AAM58, MR35_AAM58. If one is found:
//   - every serialized WeaponInfo field of that Longbow's own WeaponInfo is copied into the stand-in by value (weaponPrefab = that
//     mod's flight prefab; the RoleIdentity and TargetRequirements structs are copied as values), except fireInterval, which keeps
//     the drum's 0.75 s (the game never checks the drum angle before a shot, so a quicker second shot would leave mid-rotation);
//   - WeaponMount.Initialize runs once more (guarded): mass = emptyMass + 6 x the Longbow's mass, name "<Longbow name> x6";
//   - the mount is enabled.
// Otherwise the mount stays disabled with one log line, and one retry follows once the encyclopedia holds the mount (it covers a
// load order in which this dll patched only after the bundles had registered). The game then launches that mod's own missile from
// the drum (MountedMissile spawns info.weaponPrefab), so every Longbow behaviour stays that mod's.
using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    static class TU160Longbow
    {
        internal const string MountKey = "TU160_AAM58_bay6";
        internal static readonly string[] Sources = { "SU35_R37M", "STU53_AAM58", "MR35_AAM58" };
        // bound on first use inside the callers' try blocks (no static initializer that could throw into the game's own load)
        internal static AccessTools.FieldRef<WeaponMount, bool> Disabled;
        static AccessTools.FieldRef<Missile, WeaponInfo> InfoOf;
        internal static FieldInfo[] Fields;      // every field Unity serializes on a WeaponInfo (public and not [NonSerialized], or [SerializeField])
        internal static bool reentry, resolved, firstMissLogged, retryDone;
        internal static string source;
        static int warnings;

        static void Bind()
        {
            if (Fields != null) return;
            Disabled = AccessTools.FieldRefAccess<WeaponMount, bool>("disabled");
            InfoOf = AccessTools.FieldRefAccess<Missile, WeaponInfo>("info");
            var fields = typeof(WeaponInfo).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(f => !f.IsNotSerialized && (f.IsPublic || f.IsDefined(typeof(SerializeField), false))).ToArray();
            if (!fields.Any(f => f.Name == "weaponPrefab") || !fields.Any(f => f.Name == "fireInterval")) throw new MissingFieldException("WeaponInfo layout changed");
            Fields = fields;
        }

        /// The Longbow's own WeaponInfo (the one its flight prefab carries and that names that prefab), or null.
        internal static WeaponInfo FindLongbow(out string key)
        {
            key = null;
            var lookup = Encyclopedia.Lookup; if (lookup == null) return null;
            foreach (var k in Sources)
            {
                if (!lookup.TryGetValue(k, out UnitDefinition def) || !(def is MissileDefinition md) || md.unitPrefab == null) continue;
                var m = md.unitPrefab.GetComponent<Missile>(); var info = m != null ? InfoOf(m) : null;
                if (info != null && info.weaponPrefab == md.unitPrefab) { key = k; return info; }
            }
            return null;
        }

        /// Resolves the stand-in and enables the mount; false (mount left as shipped: disabled) when no Longbow is registered.
        internal static bool Resolve(WeaponMount mount, bool retry)
        {
            if (mount == null || mount.jsonKey != MountKey || mount.info == null) return false;
            Bind();
            if (resolved && mount.info.weaponPrefab != null) { Disabled(mount) = false; return true; }   // a later re-initialize
            var src = FindLongbow(out string key);
            if (src == null)
            {
                if (!retry && !firstMissLogged)
                {
                    firstMissLogged = true;
                    TU160RuntimePlugin.Log.LogInfo("Tu-160 Longbow: no AAM-58 Longbow (" + string.Join(" / ", Sources) + ") registered yet; " + MountKey + " stays disabled (one retry once the encyclopedia is loaded)");
                }
                return false;
            }
            var standIn = mount.info;
            float fire = standIn.fireInterval;
            foreach (var f in Fields) f.SetValue(standIn, f.GetValue(src));     // value types box: the structs are copied by value
            standIn.fireInterval = fire;
            standIn.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            reentry = true;
            try { mount.Initialize(); } finally { reentry = false; }
            Disabled(mount) = false; resolved = true; source = key;
            TU160RuntimePlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                "Tu-160 Longbow: '{0}' enabled from {1}{2} ({3} rounds, mount {4:F0} kg, {5:F0} kg per round, fire interval {6:F2} s, {7} WeaponInfo fields copied)",
                mount.mountName, key, retry ? " on the retry" : "", mount.ammo, mount.mass, standIn.massPerRound, standIn.fireInterval, Fields.Length - 1));
            return true;
        }

        internal static void Warn(string what, Exception e) { if (warnings++ < 3) TU160RuntimePlugin.Log.LogWarning("Tu-160 Longbow " + what + " skipped; mount stays disabled: " + e.Message); }
    }

    [HarmonyPatch(typeof(WeaponMount), nameof(WeaponMount.Initialize))]
    static class TU160LongbowInitialize
    {
        // Harmony calls Prepare while patching (plugin Awake): start the one-shot retry watcher once
        static bool Prepare(MethodBase original)
        {
            try { if (original == null) TU160LongbowRetry.Launch(); } catch { }
            return true;
        }
        static void Postfix(WeaponMount __instance)
        {
            try
            {
                if (__instance == null || __instance.jsonKey != TU160Longbow.MountKey || TU160Longbow.reentry) return;
                TU160Longbow.Resolve(__instance, false);
            }
            catch (Exception e) { TU160Longbow.Warn("resolve", e); }
        }
    }

    /// One retry, once the encyclopedia holds the mount (its own registration has finished, so every key that sorts before it has
    /// too): resolves the mount if the Initialize postfix could not (or ran before this dll patched). Gives up after 15 minutes.
    sealed class TU160LongbowRetry : MonoBehaviour
    {
        static bool started;
        internal static void Launch()
        {
            if (started) return; started = true;
            try { var go = new GameObject("TU160LongbowRetry") { hideFlags = HideFlags.HideAndDontSave }; DontDestroyOnLoad(go); go.AddComponent<TU160LongbowRetry>(); }
            catch (Exception e) { TU160Longbow.Warn("retry setup", e); }
        }
        IEnumerator Start()
        {
            float until = Time.realtimeSinceStartup + 900f;
            WeaponMount mount = null;
            while (Time.realtimeSinceStartup < until)
            {
                var w = Encyclopedia.WeaponLookup;
                if (w != null && w.TryGetValue(TU160Longbow.MountKey, out mount) && mount != null) break;
                mount = null;
                yield return new WaitForSecondsRealtime(1f);
            }
            try
            {
                if (mount != null && !TU160Longbow.resolved && !TU160Longbow.retryDone)
                {
                    TU160Longbow.retryDone = true;
                    if (!TU160Longbow.Resolve(mount, true))
                        TU160RuntimePlugin.Log.LogInfo("Tu-160 Longbow: no AAM-58 Longbow mod installed (" + string.Join(" / ", TU160Longbow.Sources) + "); " + TU160Longbow.MountKey + " stays disabled");
                }
            }
            catch (Exception e) { TU160Longbow.Warn("retry", e); }
            Destroy(gameObject);
        }
    }
}
