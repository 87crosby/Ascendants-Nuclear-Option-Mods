using System;
using HarmonyLib;

namespace AerialRefuel
{
    /// <summary>L49: a registered tanker without a player gets the track state where the game wants its combat state (after take-off, on an
    /// airborne start, on a landing abort). Every other aircraft and every other state passes untouched.</summary>
    [HarmonyPatch(typeof(Pilot),nameof(Pilot.SwitchState))]
    internal static class SwitchStatePatch
    {
        [HarmonyPriority(Priority.Last)]            // after Centurion's prefix, which is keyed on its own aircraft
        private static void Prefix(Pilot __instance,ref PilotBaseState state)
        {
            try
            {
                if(!(state is AIPilotCombatModes))return;
                var a=__instance.aircraft;
                if(a==null||Tankers.SpecOf(a)==null||!a.LocalSim||a.Player!=null||!Tankers.Authority)return;
                if(a.pilots==null||a.pilots.Length==0||a.pilots[0]!=__instance)return;
                state=TankerTrackState.For(__instance);
            }
            catch(Exception e){AarLog.Once("tanker pilot",e);}
        }
    }

    /// <summary>L50: a called tanker was never bought. When it lands the game would put it into the faction's stock; it is taken out again.</summary>
    [HarmonyPatch(typeof(Aircraft),nameof(Aircraft.ReturnToInventory))]
    internal static class ReturnPatch
    {
        private static void Prefix(Aircraft __instance,out int __state)
        {
            __state=-1;
            try{if(Director.Called(__instance)&&__instance.NetworkHQ!=null)__state=__instance.NetworkHQ.GetUnitSupply(__instance.definition);}
            catch(Exception e){AarLog.Once("tanker return",e);}
        }
        private static void Postfix(Aircraft __instance,int __state)
        {
            if(__state<0)return;
            try
            {
                Director.Returned(__instance);var hq=__instance.NetworkHQ;
                // A player's reservation may have taken it: then the stock did not rise.
                if(hq!=null&&hq.GetUnitSupply(__instance.definition)>__state)hq.ModifyUnitSupply(__instance.definition,-1);
            }
            catch(Exception e){AarLog.Once("tanker return",e);}
        }
    }
}
