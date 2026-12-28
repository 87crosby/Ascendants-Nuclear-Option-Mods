// SU57WingMechanization: LEVCON and LE flaps jam on their own damage (MiG-31BM R083 slat rule, ported to native mechanisms).
//
// Native facts (game_api.py, decompiled Assembly-CSharp, VERIFIED):
//   * ControlSurface.UpdateJobFields (ControlSurface.cs:160-174, public; called from ControlJobSettings.SetArgs_Update :127 on the main
//     thread before the job) writes JobFields.IsDetached = attachedSurface.IsDetached() and the inputs. ControlSurfaceJob_Math.Execute
//     (:44-47) returns early when IsDetached: the surface's visible transform keeps its last rotation, i.e. it stops where it stands.
//     Native never stops a surface for hit points (the job reads no HP).
//   * HighLiftDevice.FixedUpdate (HighLiftDevice.cs:82-105, private) moves position by at most fixedDeltaTime per step, sets the
//     AeroPart wing area and animates the moving parts; skipping it leaves position, area and pose where they stand. It never reads HP
//     or detachment.
// Rule (owned Su-57 only, switch [Features] WingMechanizationJam, default on):
//   * a ControlSurface is bound to its attachedSurface part, a HighLiftDevice to its aeroPart (falling back to the UnitPart that carries
//     the component); the part key (SU57Names.KeyOf) must match [WingMechanization] JamPartKeys (default "LEVCON;LEFlap": LEVCON_X,
//     LEFlapIn_X, LEFlapOut_X). No part name list, no count: any number of matching surfaces works.
//   * the surface jams (latched) once its own part is detached or below [WingMechanization] JamHitPoints (default 30); AeroPart.Repair
//     on that part re-evaluates it. Jammed: ControlSurface -> JobFields.IsDetached = true after the native write (the job holds the pose);
//     HighLiftDevice -> FixedUpdate skipped.
//   * any exception: the feature logs once and that surface stays native (never jammed by an error).
// Per-step cost: one Dictionary lookup per ControlSurface / HighLiftDevice in the game per physics step (non-owned surfaces are cached
// as "native" after the first lookup), plus one HP read for bound ones; about 0.1 us each (INFERRED from the Dictionary cost; measure
// in the final pass).
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.Jobs;
using UnityEngine;

namespace SU57Runtime
{
    public static class SU57WingMechanization
    {
        public static ConfigEntry<bool> Switch;
        public static ConfigEntry<string> JamPartKeys;
        public static ConfigEntry<float> JamHitPoints;

        internal static readonly AccessTools.FieldRef<ControlSurface, UnitPart> SurfacePart = SU57Reflect.Field<ControlSurface, UnitPart>("attachedSurface");
        internal static readonly AccessTools.FieldRef<ControlSurface, PtrAllocation<ControlSurfaceFields>> SurfaceJob =
            SU57Reflect.Field<ControlSurface, PtrAllocation<ControlSurfaceFields>>("JobFields");
        internal static readonly AccessTools.FieldRef<HighLiftDevice, AeroPart> DevicePart = SU57Reflect.Field<HighLiftDevice, AeroPart>("aeroPart");

        sealed class State
        {
            public UnitPart Owner;   // null = native (not an owned Su-57 surface, or its key does not match)
            public bool Jammed;
            public bool Failed;
        }

        static readonly Dictionary<int, State> states = new Dictionary<int, State>();
        static readonly State Native = new State();
        /// <summary>Cache bound (surfaces of every unit in the game). Runtime-chosen: far above one mission's surfaces.</summary>
        const int MaxCached = 8192;
        static string[] patterns = Array.Empty<string>();
        static float threshold = SU57JamLogic.DefaultJamHitPoints;
        static bool initialized;

        /// <summary>Bound and jammed surfaces (QA / log).</summary>
        public static int Bound { get; private set; }
        public static int JammedCount { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = SU57Plugin.BindSwitch("Features", "WingMechanizationJam", true,
                "Su-57 only: a LEVCON (ControlSurface) or LE flap (HighLiftDevice) stops where it stands once its own part is detached or below " +
                "[WingMechanization] JamHitPoints, until that part is repaired. Off = native (the surfaces keep moving on a damaged part).");
            JamPartKeys = SU57Plugin.BindString("WingMechanization", "JamPartKeys", SU57Config.WingMechanization.DefaultKeys,
                "Part-key patterns (';'-separated) whose surfaces jam: a key matches when it equals a pattern or continues it with '_' or an " +
                "upper-case letter (\"LEFlap\" matches LEFlapIn_L). \"*\" = every ControlSurface / HighLiftDevice of the Su-57. Default LEVCON;LEFlap.");
            JamHitPoints = SU57Plugin.BindFloat("WingMechanization", "JamHitPoints", SU57Config.WingMechanization.DefaultJamHitPoints,
                "A surface jams below this many hit points of its own part (0-100; NaN -> 30). Default 30 (MiG-31BM slats, FS-41 animated surfaces).");
            Reload();
            if (JamPartKeys != null) JamPartKeys.SettingChanged += (s, e) => Reload();
            if (JamHitPoints != null) JamHitPoints.SettingChanged += (s, e) => Reload();
            if (Switch != null) Switch.SettingChanged += (s, e) => Reload();
            // the cache holds every ControlSurface / HighLiftDevice seen (most as "native"): drop it on scene loads so destroyed units do
            // not accumulate; jams re-evaluate from the parts' current HP (natively HP only rises through AeroPart.Repair)
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (sc, mode) => Prune();
        }

        static void Prune()
        {
            states.Clear();
            Bound = 0; JammedCount = 0;
        }

        static void Reload()
        {
            patterns = SU57KeyRules.ParseList(JamPartKeys != null ? JamPartKeys.Value : SU57Config.WingMechanization.DefaultKeys);
            threshold = SU57JamLogic.ResolveThreshold(JamHitPoints != null ? JamHitPoints.Value : SU57JamLogic.DefaultJamHitPoints);
            states.Clear();   // re-bind with the new patterns; jams re-evaluate from the parts' current HP
            Bound = 0; JammedCount = 0;
        }

        static State Resolve(Component surface, UnitPart primary)
        {
            int id = surface.GetInstanceID();
            if (states.TryGetValue(id, out var st)) return st;
            if (states.Count >= MaxCached) Prune();   // bounded memory in a long session without scene loads
            st = Native;
            var owner = primary != null ? primary : surface.GetComponentInParent<UnitPart>();
            if (owner != null && owner.parentUnit is Aircraft a && SU57Plugin.IsOwned(a) && SU57KeyRules.Matches(SU57Names.KeyOf(owner.name), patterns))
            {
                st = new State { Owner = owner };
                Bound++;
                SU57Log.Verbose($"wing mechanization: {surface.GetType().Name} on {owner.name} jams below {threshold:0.#} HP.");
            }
            else if (primary != null && surface.GetComponentInParent<UnitPart>() is UnitPart carrier && carrier != primary
                     && carrier.parentUnit is Aircraft a2 && SU57Plugin.IsOwned(a2) && SU57KeyRules.Matches(SU57Names.KeyOf(carrier.name), patterns))
            {
                st = new State { Owner = carrier };
                Bound++;
                SU57Log.Verbose($"wing mechanization: {surface.GetType().Name} on {carrier.name} (carrier) jams below {threshold:0.#} HP.");
            }
            // a surface whose owner is not resolved yet (no parentUnit before Awake) is cached only once it has one
            if (st != Native || (owner != null && owner.parentUnit != null)) states[id] = st;
            return st;
        }

        /// <summary>True when this surface must hold its pose this step.</summary>
        internal static bool IsJammed(Component surface, UnitPart primary)
        {
            if (!SU57Plugin.On(Switch) || surface == null) return false;
            var st = Resolve(surface, primary);
            if (st == Native || st.Failed) return false;
            var p = st.Owner;
            bool attached = p != null && !p.IsDetached();
            float hp = p != null ? p.hitPoints : float.NaN;
            bool was = st.Jammed;
            st.Jammed = SU57JamLogic.Step(was, attached, hp, threshold, false);
            if (st.Jammed && !was)
            {
                JammedCount++;
                SU57Log.Info($"wing mechanization: {surface.GetType().Name} on {(p != null ? p.name : "(gone)")} jammed (HP {hp:0.#}, attached {attached}).");
            }
            return st.Jammed;
        }

        internal static void Fail(Component surface, Exception e)
        {
            if (surface != null && states.TryGetValue(surface.GetInstanceID(), out var st) && st != Native) st.Failed = true;
            SU57Log.WarnOnce("wingmech:" + e.GetType().Name, "wing mechanization jam failed; that surface stays native: " + e.Message);
        }

        /// <summary>AeroPart.Repair: re-evaluate every surface owned by the repaired part (HP 100 and attached -> moves again).</summary>
        internal static void OnRepair(UnitPart part)
        {
            if (part == null) return;
            foreach (var st in states.Values)
            {
                if (st == Native || st.Owner != part || !st.Jammed) continue;
                st.Jammed = SU57JamLogic.Step(true, !part.IsDetached(), part.hitPoints, threshold, true);
                if (!st.Jammed) { JammedCount = Math.Max(0, JammedCount - 1); SU57Log.Info($"wing mechanization: {part.name} repaired; its surfaces move again."); }
            }
        }
    }

    /// <summary>ControlSurface.UpdateJobFields (public): after the native write, hold a jammed surface's pose (IsDetached = true).</summary>
    [HarmonyPatch(typeof(ControlSurface), nameof(ControlSurface.UpdateJobFields))]
    static class SU57Patch_ControlSurfaceJam
    {
        static bool Prepare()
        {
            SU57WingMechanization.EnsureInitialized();
            if (SU57WingMechanization.SurfacePart == null || SU57WingMechanization.SurfaceJob == null)
            {
                SU57Log.Warn("wing mechanization: ControlSurface.attachedSurface / JobFields not found; LEVCON jam stays native.");
                return false;
            }
            return true;
        }

        static void Postfix(ControlSurface __instance)
        {
            try
            {
                if (!SU57WingMechanization.IsJammed(__instance, SU57WingMechanization.SurfacePart(__instance))) return;
                var job = SU57WingMechanization.SurfaceJob(__instance);
                if (job.IsCreated) job.Ref().IsDetached = true;
            }
            catch (Exception e) { SU57WingMechanization.Fail(__instance, e); }
        }
    }

    /// <summary>HighLiftDevice.FixedUpdate (private): a jammed LE flap skips the step (position, area and pose hold).</summary>
    [HarmonyPatch(typeof(HighLiftDevice), "FixedUpdate")]
    static class SU57Patch_HighLiftJam
    {
        static bool Prepare()
        {
            SU57WingMechanization.EnsureInitialized();
            if (SU57WingMechanization.DevicePart == null)
            {
                SU57Log.Warn("wing mechanization: HighLiftDevice.aeroPart not found; LE flap jam stays native.");
                return false;
            }
            return true;
        }

        static bool Prefix(HighLiftDevice __instance, bool __runOriginal)
        {
            if (!__runOriginal) return false;   // another prefix already skipped it
            try { return !SU57WingMechanization.IsJammed(__instance, SU57WingMechanization.DevicePart(__instance)); }
            catch (Exception e) { SU57WingMechanization.Fail(__instance, e); return true; }
        }
    }
}
