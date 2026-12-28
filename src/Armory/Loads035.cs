using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;

namespace ArmoryRuntime
{
    // Game 0.35 keeps a load as Loadout.Mount values: a weapon mount, or the cargo mount with its unit list.
    internal static class Loads035
    {
        internal static Loadout Row(IEnumerable<WeaponMount> mounts)
        {
            var load = new Loadout(mounts.Select(Loadout.Mount.FromWeaponMountSafe).ToList());
            load.DebugCopyRuntimeToInspector();     // the serialized half, for code that copies the parameters
            return load;
        }

        internal static List<WeaponMount> Weapons(this Loadout load) => load.mounts.Select(m => m.WeaponMount).ToList();

        // A cargo entry keeps its unit list: only slots that name another weapon mount change.
        internal static void Put(this Loadout load, int i, WeaponMount mount)
        {
            while (load.mounts.Count <= i) load.mounts.Add(Loadout.Mount.Empty);
            if (!ReferenceEquals(load.mounts[i].WeaponMount, mount)) load.mounts[i] = Loadout.Mount.FromWeaponMountSafe(mount);
        }
    }
}
