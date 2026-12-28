using HarmonyLib;
using NuclearOption.SavedMission;
namespace B47M
{
    internal static partial class Fit
    {
        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(NuclearOption.MissionEditorScripts.AircraftOptions),
                    nameof(NuclearOption.MissionEditorScripts.AircraftOptions.CheckSavedLoadoutLength)),
                prefix:new HarmonyMethod(typeof(Fit),nameof(UpgradeEditor)));
            h.Patch(AccessTools.Method(typeof(SavedLoadout),nameof(SavedLoadout.CreateLoadout),new[]{typeof(WeaponManager)}),
                prefix:new HarmonyMethod(typeof(Fit),nameof(UpgradeSave)));
            h.Patch(AccessTools.Method(typeof(WeaponManager),nameof(WeaponManager.InitializeWeaponManager)),
                prefix:new HarmonyMethod(typeof(Fit),nameof(Upgrade)));
            h.Patch(AccessTools.Method(typeof(Loadout),nameof(Loadout.AllowedByHQ)),
                prefix:new HarmonyMethod(typeof(Fit),nameof(UpgradeCheck)));
        }
        // 0.35 stops at the new selector count during deserialization. Project
        // the saved keys first, then let the game apply its normal filtering.
        static bool UpgradeSave(SavedLoadout __instance,WeaponManager __0,ref Loadout __result)
        {
            var projected=__instance;
            UpgradeEditor(ref projected,__0);
            if(projected==__instance)return true;
            __result=projected.CreateLoadout(__0);
            return false;
        }
        // The editor truncates from the end even before CreateLoadout runs.
        static void UpgradeEditor(ref SavedLoadout __0,WeaponManager __1)
        {
            var saved=__0?.Selected;
            if(saved==null || !Legacy(saved.Count) || !__1)return;
            var a=__1.GetComponent<Aircraft>();
            if(!a || !a.definition || a.definition.jsonKey!="B47M" || !CurrentLayout(__1.hardpointSets))return;
            var projected=new SavedLoadout();
            projected.Selected.Add(saved[0] ?? SavedMount.Empty);
            projected.Selected.Add(saved.Count==3 ? SavedMount.Empty : saved[saved.Count-1] ?? SavedMount.Empty);
            __0=projected;
        }
        static void Upgrade(Aircraft ___aircraft)
        {
            if(___aircraft && ___aircraft.definition && ___aircraft.definition.jsonKey=="B47M")
                Extend(___aircraft.loadout,___aircraft.weaponManager.hardpointSets);
        }
        static void UpgradeCheck(Loadout __instance,WeaponManager __0)
        {
            if(!__0 || !Legacy(__instance.mounts.Count))return;
            var a=__0.GetComponent<Aircraft>();
            if(a && a.definition && a.definition.jsonKey=="B47M")
                Extend(__instance,__0.hardpointSets);
        }
    }
}
