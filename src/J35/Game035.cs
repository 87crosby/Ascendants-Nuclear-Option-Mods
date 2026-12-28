using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;

/// <summary>Game 0.35 keeps a load as Loadout.Mount values (weapon mount plus cargo) and one default load per aircraft.</summary>
internal static class Game035
{
    internal static Loadout Row(IEnumerable<WeaponMount> mounts)
    {
        var load = new Loadout(mounts.Select(Loadout.Mount.FromWeaponMountSafe).ToList());
        load.DebugCopyRuntimeToInspector();     // the serialized half: without it a copied prefab or parameter asset has an empty load
        return load;
    }
    /// <summary>The weapon mounts of a load. A copy: change the load through mounts.</summary>
    internal static List<WeaponMount> Weapons(this Loadout load) => load.mounts.Select(m => m.WeaponMount).ToList();
    /// <summary>Until 0.34.6 the game used entry 1 of a list as the default load.</summary>
    internal static void Default(AircraftParameters p, IEnumerable<Loadout> rows)
    {
        var list = rows.ToList();
        p.DefaultPlayerLoadout = list.Count > 1 ? list[1] : list.Count > 0 ? list[0] : Row(Array.Empty<WeaponMount>());
    }
    /// <summary>OnDetach also runs for parts that go with their parent. True only for a part that broke off itself.</summary>
    internal static bool Broke(UnitPart part)
    {
        if (!part || attach == null || broken == null) return true;
        return (bool)broken.GetValue(attach.GetValue(part));
    }
    static readonly System.Reflection.FieldInfo attach = typeof(UnitPart).GetField("attachInfo", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
    static readonly System.Reflection.FieldInfo broken = attach?.FieldType.GetField("Broken");
}
