using System;
using HarmonyLib;

namespace AerialRefuel
{
    /// <summary>A ground refuel sets every tank to the spawn ratio, which would empty an aircraft that was filled in the air (L46).
    /// Only inside Aircraft.SetFuelLevel(refueler != null) a tank never goes down; the loadout slider passes null and may lower fuel.</summary>
    [HarmonyPatch(typeof(Aircraft),"SetFuelLevel")]
    internal static class GroundRefuelPatch
    {
        /// <summary>True only while a real refueler fills an aircraft.</summary>
        internal static bool KeepLevel;
        // First: other mods prefix the same method. The finalizer runs even when one of them skips the original or it throws.
        [HarmonyPrefix,HarmonyPriority(Priority.First)] internal static void Prefix(Unit refueler)=>KeepLevel=!ReferenceEquals(refueler,null);
        [HarmonyFinalizer] internal static void Finalizer()=>KeepLevel=false;

        internal static float Ratio(float ratio,float mass,float capacity)=>capacity>0f&&mass>0f?Math.Max(ratio,Math.Min(1f,mass/capacity)):ratio;

        static readonly AccessTools.FieldRef<Aircraft,bool> needsFuel=Need();
        static AccessTools.FieldRef<Aircraft,bool> Need(){ try{ return AccessTools.FieldRefAccess<Aircraft,bool>("needsFuel"); }catch(Exception e){ AarLog.Once("Aircraft.needsFuel",e); return null; } }
        internal static bool Enough(float level,float spawnRatio)=>level>=spawnRatio*.9f;
        /// <summary>The game sets needsFuel under 90 % of the spawn ratio and clears it only in SetFuelLevel.</summary>
        internal static void ClearNeed(Aircraft a){ if(needsFuel!=null&&a!=null&&a.LocalSim&&needsFuel(a)&&Enough(a.GetFuelLevel(),a.fuelLevel)) needsFuel(a)=false; }
    }

    [HarmonyPatch(typeof(FuelTank),nameof(FuelTank.Refuel))]
    internal static class TankRefuelPatch
    {
        [HarmonyPrefix] internal static void Prefix(ref float ratio,float ___fuelMass,float ___fuelCapacity){ if(GroundRefuelPatch.KeepLevel) ratio=GroundRefuelPatch.Ratio(ratio,___fuelMass,___fuelCapacity); }
    }
}
