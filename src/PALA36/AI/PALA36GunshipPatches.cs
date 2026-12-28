// PALA-36-scoped native fixes for the side guns (design.json runtime.harmony_patches[1] and [2]).
//
// 1. AutopilotPlane.AutoAim(GlobalPosition, bool, bool, bool, float, float, bool, float, Vector3) (public override, verified in
//    rt-work/il/AutopilotPlane.cs): with aimVelocity == false and a gun station selected, the native aim vector adds
//    weapon.forward x 1000 for every gun of the current station. For port-facing side guns that steers a taxiing AI sideways.
//    Prefix: for an owned PALA-36 at radarAlt <= PALA36Config.Gunship.TaxiAimRadarAltMax (1.5 m) with a gun station selected, the
//    station is set aside for the duration of the call; a Finalizer (runs even when the original throws) puts it back.
// 2. WeaponStation.RemoteFireSingle(Unit) (public, verified in rt-work/il/WeaponStation.cs): fires EVERY weapon of the station
//    per call. Prefix: on owned PALA-36 stations with >= 2 weapons that are all Gun, a second call within
//    min(PALA36Config.Gunship.RemoteVolleyDedupSeconds 0.15 s, 0.5 x WeaponInfo.fireInterval) (unscaled time) is skipped so
//    N guns x N messages do not multiply the remote volley, while genuine volleys bunched by network jitter still fire (native
//    Gun only sends single-fire RPCs for fireInterval > 0.2 s). Every other station runs natively.
// Both are global methods; the gates make them PALA-36-only and every exception falls back to the native call.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PALA36Runtime
{
    [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim),
        new[] { typeof(GlobalPosition), typeof(bool), typeof(bool), typeof(bool), typeof(float), typeof(float), typeof(bool), typeof(float), typeof(Vector3) })]
    static class PALA36Patch_TaxiAutoAim
    {
        static bool Prepare() { PALA36AI.EnsureInitialized(); return true; }

        static void Prefix(AutopilotPlane __instance, bool aimVelocity, out WeaponStation __state)
        {
            __state = null;
            if (aimVelocity) return;                                         // cheapest test first: native only reads guns when false
            try
            {
                var a = __instance.aircraft;
                if (a == null || a.radarAlt > PALA36Config.Gunship.TaxiAimRadarAltMax) return;
                var wm = a.weaponManager;
                var st = wm != null ? wm.currentWeaponStation : null;
                if (st == null || st.WeaponInfo == null || !st.WeaponInfo.gun) return;
                if (!PALA36Plugin.IsOwned(a) || !PALA36Plugin.On(PALA36AI.TaxiAimFix)) return;
                __state = st;
                wm.currentWeaponStation = null;
            }
            catch (Exception e)
            {
                __state = null;
                PALA36Log.WarnOnce("ai:taxiaim", "taxi AutoAim fix failed; native steering kept: " + e.Message);
            }
        }

        static Exception Finalizer(AutopilotPlane __instance, WeaponStation __state, Exception __exception)
        {
            if (__state != null)
            {
                try
                {
                    var wm = __instance.aircraft != null ? __instance.aircraft.weaponManager : null;
                    if (wm != null && wm.currentWeaponStation == null) wm.currentWeaponStation = __state;
                }
                catch (Exception e) { PALA36Log.WarnOnce("ai:taxiaim:restore", "taxi AutoAim fix could not restore the station: " + e.Message); }
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.RemoteFireSingle))]
    static class PALA36Patch_RemoteVolleyDedup
    {
        static readonly Dictionary<WeaponStation, float> lastCall = new Dictionary<WeaponStation, float>();
        static readonly List<WeaponStation> prune = new List<WeaponStation>();
        static float nextPrune;

        static bool Prepare() { PALA36AI.EnsureInitialized(); return true; }

        static bool Prefix(WeaponStation __instance, Unit owner)
        {
            try
            {
                if (!(owner is Aircraft a) || __instance == null) return true;
                var weapons = __instance.Weapons;
                if (weapons == null || weapons.Count < 2) return true;
                if (!PALA36Plugin.IsOwned(a) || !PALA36Plugin.On(PALA36AI.RemoteVolleyDedup)) return true;
                for (int i = 0; i < weapons.Count; i++) if (!(weapons[i] is Gun)) return true;
                float now = Time.unscaledTime;
                // window: min(0.15 s, half the gun's fire interval) so jitter-bunched genuine volleys survive
                float window = PALA36Config.Gunship.RemoteVolleyDedupSeconds;
                var info = __instance.WeaponInfo;
                if (info != null && info.fireInterval > 0f)
                    window = Mathf.Min(window, PALA36Config.Gunship.RemoteVolleyDedupIntervalFraction * info.fireInterval);
                if (lastCall.TryGetValue(__instance, out float last) && now - last < window) return false;
                lastCall[__instance] = now;
                if (now >= nextPrune) Prune(now);
                return true;
            }
            catch (Exception e)
            {
                PALA36Log.WarnOnce("ai:volley", "remote volley de-dup failed; native fire kept: " + e.Message);
                return true;
            }
        }

        /// <summary>Drop entries of destroyed stations' aircraft (bounded, once a minute).</summary>
        static void Prune(float now)
        {
            nextPrune = now + PALA36Config.AI.VolleyPruneInterval;
            prune.Clear();
            foreach (var kv in lastCall) if (kv.Key == null || now - kv.Value > PALA36Config.AI.VolleyPruneAge) prune.Add(kv.Key);
            for (int i = 0; i < prune.Count; i++) lastCall.Remove(prune[i]);
            prune.Clear();
        }
    }
}
