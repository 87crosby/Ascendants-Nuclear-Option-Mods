// Cargo035.cs : cargo of game 0.35 for the own transports (shared file, one copy per mod).
// 0.34.6: one weapon (MountedCargo) per item, fired once, its unit pushed out by the item. 0.35: one weapon (UnitCargo) per hold with a
// list of CarriedUnit; the hold drops the rearmost unit, slides it past the hold's end and spawns it there.
using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

internal static class Cargo035
{
    static readonly AccessTools.FieldRef<UnitCargo, List<CarriedUnit>> Units = AccessTools.FieldRefAccess<UnitCargo, List<CarriedUnit>>("carriedUnits");
    static readonly AccessTools.FieldRef<UnitCargo, CarriedUnit> Current = AccessTools.FieldRefAccess<UnitCargo, CarriedUnit>("currentlyDeployingUnit");
    static readonly AccessTools.FieldRef<CarriedUnit, UnitCargo> HoldOf = AccessTools.FieldRefAccess<CarriedUnit, UnitCargo>("unitCargo");
    static readonly AccessTools.FieldRef<CarriedUnit, UnitDefinition> DefOf = AccessTools.FieldRefAccess<CarriedUnit, UnitDefinition>("definition");

    const float AirRunOut = 5f, GroundRunOut = 1f, GroundSpeed = 5f, G = 9.81f;         // CarriedUnit.Deploy
    internal const float Airborne = 5f;                                                 // radar altitude above which Deploy air-drops

    internal static UnitDefinition Def(this CarriedUnit u) => u is null ? null : DefOf(u);
    internal static UnitCargo Hold(this CarriedUnit u) => u is null ? null : HoldOf(u);
    internal static string Label(this CarriedUnit u) { var d = Def(u); return d != null ? d.unitName : "cargo"; }

    /// <summary>The k-th unit the hold drops from now on (0 = next, rearmost first), or null.</summary>
    internal static CarriedUnit Peek(UnitCargo hold, int k)
    {
        var list = hold != null ? Units(hold) : null;
        if (list == null || k < 0) return null;
        for (int i = 0; i < list.Count; i++)
        {
            var u = list[i];
            if (u == null) continue;
            float z = u.transform.localPosition.z; int behind = 0;
            for (int j = 0; j < list.Count; j++)
            {
                if (j == i || list[j] == null) continue;
                float o = list[j].transform.localPosition.z;
                if (o < z || (o == z && j < i)) behind++;
            }
            if (behind == k) return u;
        }
        return null;
    }

    internal static int Count(UnitCargo hold) => hold != null && Units(hold) != null ? Units(hold).Count : 0;

    /// <summary>The unit on its way out: active = still sliding in the hold, inactive = spawned as a real unit; null when none.</summary>
    internal static CarriedUnit Leaving(UnitCargo hold) { var u = hold != null ? Current(hold) : null; return u != null ? u : null; }

    /// <summary>A supply unit (Rearmer on the unit prefab) and whether it serves ships.</summary>
    internal static bool Rearms(UnitDefinition d, out bool ships)
    {
        ships = false;
        if (d == null || d.unitPrefab == null || !d.unitPrefab.TryGetComponent<Rearmer>(out var r)) return false;
        ships = r.Naval;
        return true;
    }

    static float Run(UnitDefinition d, bool air) => (d != null ? d.length * 0.5f : 0f) + (air ? AirRunOut : GroundRunOut);

    /// <summary>Seconds from the open door to the spawn: a free slide at 1 g, held at 5 m/s on the ground.</summary>
    internal static float SlideTime(UnitDefinition d, bool air)
    {
        float s = Run(d, air), free = GroundSpeed * GroundSpeed / (2f * G);
        return air || s <= free ? Mathf.Sqrt(2f * s / G) : GroundSpeed / G + (s - free) / GroundSpeed;
    }

    /// <summary>Aft speed relative to the aircraft at the spawn (m/s).</summary>
    internal static float ExitSpeed(UnitDefinition d, bool air)
    {
        float v = Mathf.Sqrt(2f * G * Run(d, air));
        return air ? v : Mathf.Min(v, GroundSpeed);
    }

    /// <summary>Where the unit appears: 5 m (1 m on the ground) behind the end of the hold.</summary>
    internal static Vector3 ExitPoint(UnitCargo hold, UnitDefinition d, bool air)
    {
        float z = -(hold.CargoLimits.dimensions.z * 0.5f + (air ? AirRunOut : GroundRunOut));
        return hold.transform.TransformPoint(new Vector3(0f, d != null ? d.spawnOffset.y : 0f, z));
    }

    /// <summary>Server: a hold of <c>aircraft</c> has just turned its leaving unit into <c>unit</c>.</summary>
    internal static event Action<Aircraft, CarriedUnit, Unit> Spawned;

    internal static void Install(Harmony h)
    {
        var m = AccessTools.Method(typeof(Spawner), nameof(Spawner.SpawnUnit), new[] { typeof(UnitDefinition), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Unit), typeof(Player) });
        if (m == null) { Debug.LogWarning("[Cargo035] Spawner.SpawnUnit not found: spawned cargo is not followed."); return; }
        h.Patch(m, postfix: new HarmonyMethod(typeof(Cargo035), nameof(OnSpawnUnit)));
    }

    static void OnSpawnUnit(UnitDefinition unit, Unit owner, Unit __result)
    {
        if (Spawned == null || __result == null || !(owner is Aircraft a) || a == null) return;
        try
        {
            var stations = a.weaponStations;
            for (int i = 0; stations != null && i < stations.Count; i++)
            {
                var st = stations[i];
                if (st == null || !st.Cargo || st.Weapons == null) continue;
                for (int w = 0; w < st.Weapons.Count; w++)
                {
                    var c = st.Weapons[w] is UnitCargo hold ? Leaving(hold) : null;
                    if (c == null || c.gameObject.activeSelf || Def(c) != unit) continue;
                    Spawned(a, c, __result);
                    return;
                }
            }
        }
        catch (Exception e) { Debug.LogWarning("[Cargo035] spawned cargo not followed: " + e); }
    }
}
