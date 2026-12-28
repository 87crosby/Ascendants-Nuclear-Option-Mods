// MC36Coexistence: keeps the MC-260 (Aryx) AI off MC-36 aircraft when that addon is installed.
//
// Background (audit/mc260-code.md section 1, P1 - behavioural description only, no MC-260 code was read): the MC-260 installs a
// GLOBAL postfix on AIPilotCombatModes.EnterState (Harmony id com.aryx.cargo1) that switches ANY server-side AI plane carrying
// cargo into its own transport state. Our router postfix runs after it (HarmonyAfter + Priority.Low) and replaces that state
// when an MC-36 mission applies; this file covers the remaining cases, so that a foreign state is never left on an MC-36:
//
//  1. Guard (preferred). The com.aryx.cargo1 postfix method is found at run time through Harmony.GetPatchInfo(original)
//     .Postfixes (owner id only; no Aryx type is referenced) and gets a prefix that skips it when its Pilot / state argument
//     belongs to an owned MC-36. Every other aircraft keeps the MC-260 behaviour. Installed at startup and retried (bounded)
//     when a foreign state is first seen on an MC-36 (the addon may load after this plugin). Logged once either way.
//  2. Restore (fallback, and the first occurrence before the guard exists). When the router does not route an MC-36 that is
//     in a foreign state (switch off, suppression, missile inbound, low fuel, our own hand-back), the foreign state is left
//     and a FRESH native AIPilotCombatModes is entered through a Harmony reverse patch of AIPilotCombatModes.EnterState (the
//     unpatched original), so neither the MC-260 postfix nor ours runs again. A fresh instance is needed because native
//     AIPilotCombatModes subscribes MissileWarning.onMissileWarning only in its constructor and LeaveState unsubscribes it
//     (rt-work/il/AIPilotCombatModes.cs), so a re-entered old instance would lose its missile reaction.
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace MC36Runtime
{
    internal static class MC36Coexistence
    {
        static readonly AccessTools.FieldRef<PilotBaseState, Pilot> StatePilot = MC36Reflect.Field<PilotBaseState, Pilot>("pilot");

        static int guardAttempts;
        static bool guardInstalled;
        static bool reverseTried, reverseReady;

        internal static bool GuardInstalled => guardInstalled;

        // ---- 1. guard on the foreign postfix ----------------------------------------------------------------------------
        /// <summary>Find the com.aryx.cargo1 postfix on AIPilotCombatModes.EnterState and prefix it with an MC-36 skip.
        /// Bounded attempts; never throws.</summary>
        internal static void TryInstallGuard(string trigger)
        {
            if (guardInstalled || guardAttempts >= MC36Config.AI.ForeignGuardMaxAttempts || MC36Plugin.Harmony == null) return;
            try
            {
                var original = AccessTools.Method(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.EnterState), new[] { typeof(Pilot) });
                if (original == null) return;
                var info = Harmony.GetPatchInfo(original);
                if (info == null) return;                      // nothing patched yet (addon absent or not loaded): free retry later
                MethodInfo foreign = null;
                foreach (var p in info.Postfixes)
                {
                    if (p != null && string.Equals(p.owner, MC36Config.ForeignCargoHarmonyId, StringComparison.Ordinal)) { foreign = p.PatchMethod; break; }
                }
                if (foreign == null) return;                   // addon absent: free retry later
                guardAttempts++;
                var prefix = new HarmonyMethod(typeof(MC36Coexistence).GetMethod(nameof(ForeignPostfixPrefix), BindingFlags.Static | BindingFlags.NonPublic));
                MC36Plugin.Harmony.Patch(foreign, prefix: prefix);
                guardInstalled = true;
                MC36Log.Info($"coexistence: MC-260 addon detected ({MC36Config.ForeignCargoHarmonyId} postfix {foreign.DeclaringType?.Name}.{foreign.Name}); " +
                             $"it now skips MC-36 aircraft (trigger: {trigger}). Other aircraft keep its behaviour.");
            }
            catch (Exception e)
            {
                MC36Log.WarnOnce("coexist:guard:" + guardAttempts, "coexistence guard on the MC-260 EnterState postfix not installed (" + e.Message +
                    "); the MC-36 router replaces or restores the foreign state instead.");
            }
        }

        /// <summary>Prefix on the foreign postfix: false (skip it) when one of its arguments is the Pilot or AI state of an owned
        /// MC-36. Any doubt runs the foreign code unchanged.</summary>
        static bool ForeignPostfixPrefix(object[] __args)
        {
            try
            {
                if (__args == null) return true;
                for (int i = 0; i < __args.Length; i++)
                {
                    Pilot pilot = __args[i] as Pilot;
                    if (pilot == null && __args[i] is PilotBaseState state && StatePilot != null) pilot = StatePilot(state);
                    if (pilot != null && MC36Plugin.IsOwned(pilot.aircraft)) return false;
                }
            }
            catch (Exception e) { MC36Log.WarnOnce("coexist:guard:run", "coexistence guard check failed; MC-260 postfix runs: " + e.Message); }
            return true;
        }

        // ---- 2. restore the native combat state -------------------------------------------------------------------------
        /// <summary>Reverse-patch stub: the original (unpatched) AIPilotCombatModes.EnterState. Filled by Harmony on first use.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void OriginalEnterState(AIPilotCombatModes instance, Pilot pilot)
        {
            _ = instance; _ = pilot;
            throw new NotImplementedException("MC36: reverse patch stub of AIPilotCombatModes.EnterState was not applied.");
        }

        static bool EnsureReverse()
        {
            if (reverseTried) return reverseReady;
            reverseTried = true;
            try
            {
                var original = AccessTools.Method(typeof(AIPilotCombatModes), nameof(AIPilotCombatModes.EnterState), new[] { typeof(Pilot) });
                var stub = typeof(MC36Coexistence).GetMethod(nameof(OriginalEnterState), BindingFlags.Static | BindingFlags.NonPublic);
                if (original == null || stub == null || MC36Plugin.Harmony == null) throw new MissingMethodException("AIPilotCombatModes.EnterState");
                MC36Plugin.Harmony.CreateReversePatcher(original, new HarmonyMethod(stub)).Patch();
                reverseReady = true;
            }
            catch (Exception e)
            {
                MC36Log.WarnOnce("coexist:reverse", "reverse patch of AIPilotCombatModes.EnterState unavailable (" + e.Message +
                    "); a foreign AI state on an MC-36 can only be replaced by an MC-36 state, not restored to native combat.");
            }
            return reverseReady;
        }

        /// <summary>Leave the foreign state and enter a fresh native combat state without re-running any EnterState postfix.
        /// Returns false (foreign state kept, logged once) when the reverse patch is unavailable or anything throws.</summary>
        internal static bool RestoreNativeCombat(Pilot pilot, PilotBaseState foreign, string reason)
        {
            if (pilot == null || pilot.aircraft == null || foreign == null || pilot.currentState != foreign) return false;
            if (!EnsureReverse()) return false;
            AIPilotCombatModes fresh;
            try { fresh = new AIPilotCombatModes(pilot.aircraft); }
            catch (Exception e)
            {
                MC36Log.WarnOnce("coexist:restore:new", "could not create a native combat state; foreign state kept: " + e.Message);
                return false;
            }
            try { foreign.LeaveState(); }
            catch (Exception e) { MC36Log.WarnOnce("coexist:restore:leave", "foreign state LeaveState threw (continuing): " + e.Message); }
            pilot.AICombatState = fresh;
            pilot.currentState = fresh;
            try
            {
                OriginalEnterState(fresh, pilot);
            }
            catch (Exception e)
            {
                // native EnterState itself failed: nothing better exists than the native state object; log once
                MC36Log.WarnOnce("coexist:restore:enter", "native combat EnterState threw while restoring an MC-36 from a foreign state: " + e);
            }
            MC36Log.InfoOnce("coexist:restored:" + foreign.GetType().Name,
                $"MC-36 AI: foreign state {foreign.GetType().Name} replaced by the native combat state ({reason}).");
            return true;
        }
    }
}
