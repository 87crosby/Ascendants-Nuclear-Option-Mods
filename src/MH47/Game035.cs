using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;

namespace MH47
{
    /// <summary>Game 0.35 keeps a loadout as Loadout.Mount values (weapon mount plus cargo) and one default loadout per aircraft.</summary>
    internal static class Game035
    {
        internal static Loadout Row(IEnumerable<WeaponMount> mounts)
        {
            var load = new Loadout(mounts.Select(Loadout.Mount.FromWeaponMountSafe).ToList());
            load.DebugCopyRuntimeToInspector();         // the serialized half: a copied prefab or parameter asset has an empty loadout without it
            return load;
        }
        /// <summary>The weapon mounts of a loadout. A copy: change the loadout through mounts.</summary>
        internal static List<WeaponMount> Weapons(this Loadout load) => load.mounts.Select(m => m.WeaponMount).ToList();
    }
}
