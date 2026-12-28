// J35WingMechanization: LEVCON and LE flaps jam on their own damage (MiG-31BM R083 slat rule, ported to native mechanisms).
//
// Native facts (game_api.py, decompiled Assembly-CSharp, VERIFIED):
//   * ControlSurface.UpdateJobFields (ControlSurface.cs:160-174, public; called from ControlJobSettings.SetArgs_Update :127 on the main
//     thread before the job) writes JobFields.IsDetached = attachedSurface.IsDetached() and the inputs. ControlSurfaceJob_Math.Execute
//     (:44-47) returns early when IsDetached: the surface's visible transform keeps its last rotation, i.e. it stops where it stands.
//     Native never stops a surface for hit points (the job reads no HP).
//   * HighLiftDevice.FixedUpdate (HighLiftDevice.cs:82-105, private) moves position by at most fixedDeltaTime per step, sets the
//     AeroPart wing area and animates the moving parts; skipping it leaves position, area and pose where they stand. It never reads HP
//     or detachment.
// Rule (owned J-35 only, switch [Features] WingMechanizationJam, default on):
//   * a ControlSurface is bound to its attachedSurface part, a HighLiftDevice to its aeroPart (falling back to the UnitPart that carries
//     the component); the part key (J35Names.KeyOf) must match [WingMechanization] JamPartKeys (default "LEVCON;LEFlap": LEVCON_X,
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

namespace J35Runtime
{
    public static class J35WingMechanization
    {
        public static ConfigEntry<bool> Switch;
        public static ConfigEntry<string> JamPartKeys;
        public static ConfigEntry<float> JamHitPoints;

        internal static readonly AccessTools.FieldRef<ControlSurface, UnitPart> SurfacePart = J35Reflect.Field<ControlSurface, UnitPart>("attachedSurface");
        internal static readonly AccessTools.FieldRef<ControlSurface, PtrAllocation<ControlSurfaceFields>> SurfaceJob =
            J35Reflect.Field<ControlSurface, PtrAllocation<ControlSurfaceFields>>("JobFields");
        internal static readonly AccessTools.FieldRef<HighLiftDevice, AeroPart> DevicePart = J35Reflect.Field<HighLiftDevice, AeroPart>("aeroPart");

        sealed class State
        {
            public UnitPart Owner;   // null = native (not an owned J-35 surface, or its key does not match)
            public bool Jammed;
            public bool Failed;
        }

        static readonly Dictionary<int, State> states = new Dictionary<int, State>();
        static readonly State Native = new State();
        /// <summary>Cache bound (surfaces of every unit in the game). Runtime-chosen: far above one mission's surfaces.</summary>
        const int MaxCached = 8192;
        static string[] patterns = Array.Empty<string>();
        static float threshold = J35JamLogic.DefaultJamHitPoints;
        static bool initialized;

        /// <summary>Bound and jammed surfaces (QA / log).</summary>
        public static int Bound { get; private set; }
        public static int JammedCount { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = J35Plugin.BindSwitch("Features", "WingMechanizationJam", true,
                "J-35 only: an inboard leading-edge panel (ControlSurface) or LE flap (HighLiftDevice) stops where it stands once its own part is detached or below " +
                "[WingMechanization] JamHitPoints, until that part is repaired. Off = native (the surfaces keep moving on a damaged part).");
            JamPartKeys = J35Plugin.BindString("WingMechanization", "JamPartKeys", J35Config.WingMechanization.DefaultKeys,
                "Part-key patterns (';'-separated) whose surfaces jam: a key matches when it equals a pattern or continues it with '_' or an " +
                "upper-case letter (\"LEFlap\" matches LEFlapIn_L). \"*\" = every ControlSurface / HighLiftDevice of the J-35. Default LEVCON;LEFlap.");
            JamHitPoints = J35Plugin.BindFloat("WingMechanization", "JamHitPoints", J35Config.WingMechanization.DefaultJamHitPoints,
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
            patterns = J35KeyRules.ParseList(JamPartKeys != null ? JamPartKeys.Value : J35Config.WingMechanization.DefaultKeys);
            threshold = J35JamLogic.ResolveThreshold(JamHitPoints != null ? JamHitPoints.Value : J35JamLogic.DefaultJamHitPoints);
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
            if (owner != null && owner.parentUnit is Aircraft a && J35Plugin.IsOwned(a) && J35KeyRules.Matches(J35Names.KeyOf(owner.name), patterns))
            {
                st = new State { Owner = owner };
                Bound++;
                J35Log.Verbose($"wing mechanization: {surface.GetType().Name} on {owner.name} jams below {threshold:0.#} HP.");
            }
            else if (primary != null && surface.GetComponentInParent<UnitPart>() is UnitPart carrier && carrier != primary
                     && carrier.parentUnit is Aircraft a2 && J35Plugin.IsOwned(a2) && J35KeyRules.Matches(J35Names.KeyOf(carrier.name), patterns))
            {
                st = new State { Owner = carrier };
                Bound++;
                J35Log.Verbose($"wing mechanization: {surface.GetType().Name} on {carrier.name} (carrier) jams below {threshold:0.#} HP.");
            }
            // a surface whose owner is not resolved yet (no parentUnit before Awake) is cached only once it has one
            if (st != Native || (owner != null && owner.parentUnit != null)) states[id] = st;
            return st;
        }

        /// <summary>True when this surface must hold its pose this step.</summary>
        internal static bool IsJammed(Component surface, UnitPart primary)
        {
            if (!J35Plugin.On(Switch) || surface == null) return false;
            var st = Resolve(surface, primary);
            if (st == Native || st.Failed) return false;
            var p = st.Owner;
            bool attached = p != null && !p.IsDetached();
            float hp = p != null ? p.hitPoints : float.NaN;
            bool was = st.Jammed;
            st.Jammed = J35JamLogic.Step(was, attached, hp, threshold, false);
            if (st.Jammed && !was)
            {
                JammedCount++;
                J35Log.Info($"wing mechanization: {surface.GetType().Name} on {(p != null ? p.name : "(gone)")} jammed (HP {hp:0.#}, attached {attached}).");
            }
            return st.Jammed;
        }

        internal static void Fail(Component surface, Exception e)
        {
            if (surface != null && states.TryGetValue(surface.GetInstanceID(), out var st) && st != Native) st.Failed = true;
            J35Log.WarnOnce("wingmech:" + e.GetType().Name, "wing mechanization jam failed; that surface stays native: " + e.Message);
        }

        /// <summary>AeroPart.Repair: re-evaluate every surface owned by the repaired part (HP 100 and attached -> moves again).</summary>
        internal static void OnRepair(UnitPart part)
        {
            if (part == null) return;
            foreach (var st in states.Values)
            {
                if (st == Native || st.Owner != part || !st.Jammed) continue;
                st.Jammed = J35JamLogic.Step(true, !part.IsDetached(), part.hitPoints, threshold, true);
                if (!st.Jammed) { JammedCount = Math.Max(0, JammedCount - 1); J35Log.Info($"wing mechanization: {part.name} repaired; its surfaces move again."); }
            }
        }
    }

    /// <summary>ControlSurface.UpdateJobFields (public): after the native write, hold a jammed surface's pose (IsDetached = true).</summary>
    [HarmonyPatch(typeof(ControlSurface), nameof(ControlSurface.UpdateJobFields))]
    static class J35Patch_ControlSurfaceJam
    {
        static bool Prepare()
        {
            J35WingMechanization.EnsureInitialized();
            if (J35WingMechanization.SurfacePart == null || J35WingMechanization.SurfaceJob == null)
            {
                J35Log.Warn("wing mechanization: ControlSurface.attachedSurface / JobFields not found; leading-edge jam stays native.");
                return false;
            }
            return true;
        }

        static void Postfix(ControlSurface __instance)
        {
            try
            {
                if (!J35WingMechanization.IsJammed(__instance, J35WingMechanization.SurfacePart(__instance))) return;
                var job = J35WingMechanization.SurfaceJob(__instance);
                if (job.IsCreated) job.Ref().IsDetached = true;
            }
            catch (Exception e) { J35WingMechanization.Fail(__instance, e); }
        }
    }

    /// <summary>HighLiftDevice.FixedUpdate (private): a jammed LE flap skips the step (position, area and pose hold).</summary>
    [HarmonyPatch(typeof(HighLiftDevice), "FixedUpdate")]
    static class J35Patch_HighLiftJam
    {
        static bool Prepare()
        {
            J35WingMechanization.EnsureInitialized();
            if (J35WingMechanization.DevicePart == null)
            {
                J35Log.Warn("wing mechanization: HighLiftDevice.aeroPart not found; LE flap jam stays native.");
                return false;
            }
            return true;
        }

        static bool Prefix(HighLiftDevice __instance, bool __runOriginal)
        {
            if (!__runOriginal) return false;   // another prefix already skipped it
            try { return !J35WingMechanization.IsJammed(__instance, J35WingMechanization.DevicePart(__instance)); }
            catch (Exception e) { J35WingMechanization.Fail(__instance, e); return true; }
        }
    }
}
