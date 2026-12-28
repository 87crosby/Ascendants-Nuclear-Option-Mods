// PB-264 ventral-laser bay interlock (DECISIONS L27, r3-review M-6; lasers_spec runtime_companion.BayInterlock).
//
// The open bay leaves (no colliders) sit inside the ventral head's firing region (forward leaves 27.8 deg, aft 3.7 deg: r3-status),
// so the ventral head holds fire while any leaf of the native bomb-bay sets 0-2 is open, as the native gear-down safety does.
// Native lever (decompile game-api/full-BABDD626): every fire path of a station goes through WeaponStation.SafetyIsOn(Aircraft)
// (WeaponStation.cs:101-112): the turret's auto fire Turret.FixedUpdate -> WeaponStation.Fire (Turret.cs:853; WeaponStation.cs:523-528)
// and the player's manual fire WeaponManager.Fire (WeaponManager.cs:560-565). It is the check the mount's GearSafety / GroundSafety
// already feed (WeaponMount.cs:38-40 -> WeaponManager.cs:404-407). A Harmony postfix ADDS the bay interlock to its result for one
// station: the ventral head's, found by reference at spawn. The native HUD also reads the method (WeaponIndicator.cs:73,
// WeaponStatus.cs:85, CombatHUD.cs:401), but WeaponStatus.UpdateSafety (WeaponStatus.cs:83-98) runs only on a station change and on
// gear events (:67, :80), so its safety-lock icon does NOT follow the bay (r4-review m-2): the cockpit page's BAY SAFE is the reliable
// cue (LZ-11 checks both).
// Beam tail (r4-review m-1): the hold stops new Fire calls only. Laser.LateUpdate (Laser.cs:230) keeps the beam up to 0.2 s after
// the last Fire, and the leaves reach full open in 0.2 s (design bay.doors openSpeed 5 / s), so at each release the beam can show
// through the opening leaves for up to ~0.2 s (remote clients: 0.2 s plus latency, Unit.TrackFiringState). The leaves have no
// colliders, so this is cosmetic (LZ-11 watches for it). The Turret keeps tracking natively, so the head fires again on the first
// step after the last leaf is seated.
//
// Key-gated: registered only for mount PB264_LaserVentral on hardpointSets[4].hardpoints[0] of an owned PB-264 (jsonKey "PB264",
// scene instance). Bay state = the native BayDoor components referenced by Hardpoint.bayDoors of sets 0-2 (private openAmount /
// openTimer read through guarded reflection). Never: aim, target choice, firing, cones, power or any weapon value; never the dorsal
// head; never a non-PB264 aircraft. Every failure logs once and leaves the native behaviour. Switch [Features] LaserBayInterlock.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PB264Runtime
{
    public static class PB264LaserInterlock
    {
        sealed class Entry
        {
            public Aircraft aircraft; public Turret turret; public BayDoor[] doors;
            public float[] amount, timer; public bool[] present;
        }

        sealed class RefEq<T> : IEqualityComparer<T> where T : class
        {
            public bool Equals(T a, T b) => ReferenceEquals(a, b);
            public int GetHashCode(T o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        static readonly Dictionary<WeaponStation, Entry> byStation = new Dictionary<WeaponStation, Entry>(new RefEq<WeaponStation>());
        static readonly Dictionary<Hardpoint, WeaponStation> byHardpoint = new Dictionary<Hardpoint, WeaponStation>(new RefEq<Hardpoint>());
        static AccessTools.FieldRef<BayDoor, float> openAmount, openTimer;
        static bool reflected, reflectOk;

        /// <summary>Registered ventral stations (0 = the postfix returns at once).</summary>
        public static int Count => byStation.Count;

        static bool Reflect()
        {
            if (reflected) return reflectOk;
            reflected = true;
            openAmount = PB264Reflect.Field<BayDoor, float>("openAmount");     // BayDoor.cs:27
            openTimer = PB264Reflect.Field<BayDoor, float>("openTimer");       // BayDoor.cs:25
            reflectOk = openAmount != null && openTimer != null;
            if (!reflectOk) PB264Log.WarnOnce("interlock:reflect", "native BayDoor.openAmount / openTimer not found; the ventral laser bay interlock is off (native: the head may fire through open bay leaves).");
            return reflectOk;
        }

        internal static void OnSpawn(Hardpoint hp, Aircraft aircraft, WeaponMount mount, GameObject spawned)
        {
            // gates 1-2 (silent: not ours)
            if (spawned == null || mount == null || !PB264Plugin.IsOwned(aircraft)) return;
            if (mount.jsonKey != PB264LaserContract.MountVentral) return;
            Prune();
            const string key = PB264LaserContract.MountVentral;
            // gate 3: the ventral hardpoint by reference (hardpointSets[4].hardpoints[0], r1 M-1)
            var wm = aircraft.weaponManager;
            var sets = wm != null ? wm.hardpointSets : null;
            int vs = PB264LaserInterlockLogic.InterlockedSet;
            if (sets == null || vs >= sets.Length || sets[vs] == null || sets[vs].hardpoints == null || sets[vs].hardpoints.Count == 0 || !ReferenceEquals(sets[vs].hardpoints[0], hp))
            {
                PB264Log.WarnOnce("interlock:hp", key + " spawned on a hardpoint that is not hardpointSets[" + vs + "].hardpoints[0]; bay interlock not armed (head stays native).");
                return;
            }
            // gate 4: the mount's Turret and its station (Turret.AttachToWeaponManager ran inside SpawnMount, Hardpoint.cs:121-124)
            var turret = spawned.GetComponentInChildren<Turret>(true);
            var station = turret != null ? turret.GetWeaponStation() : null;
            if (station == null) { PB264Log.WarnOnce("interlock:station", key + ": no Turret / WeaponStation in the spawned mount; bay interlock not armed."); return; }
            // gate 5: the native bay leaves of sets 0-2 (Hardpoint.bayDoors, wired by the builder from design bay.sets[].bayDoors)
            var doors = new List<BayDoor>();
            foreach (int s in PB264LaserInterlockLogic.BayDoorSets)
            {
                if (s >= sets.Length || sets[s] == null || sets[s].hardpoints == null) continue;
                foreach (var h in sets[s].hardpoints)
                {
                    if (h == null || h.bayDoors == null) continue;
                    foreach (var d in h.bayDoors) if (d != null && !doors.Contains(d)) doors.Add(d);
                }
            }
            if (doors.Count == 0) { PB264Log.WarnOnce("interlock:doors", key + ": no BayDoor on hardpoint sets 0-2; bay interlock not armed (head stays native)."); return; }
            if (!Reflect()) return;
            byStation[station] = new Entry
            {
                aircraft = aircraft, turret = turret, doors = doors.ToArray(),
                amount = new float[doors.Count], timer = new float[doors.Count], present = new bool[doors.Count]
            };
            byHardpoint[hp] = station;
            PB264Log.Verbose(key + ": bay interlock armed on " + doors.Count + " leaves of sets 0-2.");
        }

        internal static void OnRemove(Hardpoint hp)
        {
            if (hp == null || !byHardpoint.TryGetValue(hp, out var station)) return;
            byHardpoint.Remove(hp);
            byStation.Remove(station);
        }

        /// <summary>True when the bay interlock holds this station (the registered ventral station of <paramref name="aircraft"/>, a
        /// bay leaf open, switch on). Called only when the native safety is off.</summary>
        internal static bool Holds(WeaponStation station, Aircraft aircraft)
        {
            if (station == null || !byStation.TryGetValue(station, out var e)) return false;
            if (e.aircraft == null || e.turret == null) { byStation.Remove(station); return false; }
            bool mine = ReferenceEquals(e.aircraft, aircraft);
            if (mine && (station.Turrets.Count != 1 || !ReferenceEquals(station.Turrets[0], e.turret)))
            {
                // L2: one station per head. A shared station would also hold the dorsal head, so the interlock stays out (ventral only).
                PB264Log.WarnOnce("interlock:shared", "the ventral laser station is shared with another turret (L2: one WeaponInfo per head); bay interlock not applied.");
                mine = false;
            }
            bool open = false;
            if (mine)
            {
                for (int i = 0; i < e.doors.Length; i++)
                {
                    var d = e.doors[i];
                    e.present[i] = d != null;
                    e.amount[i] = e.present[i] ? openAmount(d) : 0f;
                    e.timer[i] = e.present[i] ? openTimer(d) : 0f;
                }
                open = PB264LaserInterlockLogic.AnyLeafOpen(e.amount, e.timer, e.present, e.doors.Length);
            }
            return PB264LaserInterlockLogic.SafetyIsOn(false, PB264Plugin.On(PB264Plugin.LaserBayInterlock), mine, open);
        }

        /// <summary>True while the interlock holds the ventral head of <paramref name="turret"/> (cockpit page; read-only).</summary>
        public static bool IsHolding(Turret turret)
        {
            if (turret == null) return false;
            var st = turret.GetWeaponStation();
            if (st == null || !byStation.TryGetValue(st, out var e) || e.aircraft == null) return false;
            return Holds(st, e.aircraft);
        }

        static void Prune()
        {
            List<WeaponStation> dead = null;
            foreach (var kv in byStation) if (kv.Value.aircraft == null || kv.Value.turret == null) (dead ?? (dead = new List<WeaponStation>())).Add(kv.Key);
            if (dead == null) return;
            foreach (var d in dead) byStation.Remove(d);
            List<Hardpoint> gone = null;
            foreach (var kv in byHardpoint) if (!byStation.ContainsKey(kv.Value)) (gone ?? (gone = new List<Hardpoint>())).Add(kv.Key);
            if (gone != null) foreach (var g in gone) byHardpoint.Remove(g);
        }
    }

    /// <summary>Hardpoint.SpawnMount (Hardpoint.cs:71-126) postfix: arm the bay interlock for the PB-264 ventral laser head.</summary>
    [HarmonyPatch(typeof(Hardpoint), nameof(Hardpoint.SpawnMount))]
    static class PB264Patch_LaserInterlockSpawn
    {
        static void Postfix(Hardpoint __instance, Aircraft aircraft, NuclearOption.SavedMission.Loadout.Mount mount, GameObject __result)
        {
            WeaponMount weaponMount = mount.WeaponMount;
            try { PB264LaserInterlock.OnSpawn(__instance, aircraft, weaponMount, __result); }
            catch (Exception e) { PB264Log.WarnOnce("interlock:spawn:" + e.GetType().Name, "ventral laser bay interlock not armed; the head stays native: " + e.Message); }
        }
    }

    /// <summary>Hardpoint.RemoveMount (Hardpoint.cs:172-196) prefix: forget the station before the mount is destroyed.</summary>
    [HarmonyPatch(typeof(Hardpoint), nameof(Hardpoint.RemoveMount))]
    static class PB264Patch_LaserInterlockRemove
    {
        static void Prefix(Hardpoint __instance)
        {
            try { PB264LaserInterlock.OnRemove(__instance); }
            catch (Exception e) { PB264Log.WarnOnce("interlock:remove:" + e.GetType().Name, "ventral laser bay interlock teardown failed: " + e.Message); }
        }
    }

    /// <summary>WeaponStation.SafetyIsOn(Aircraft) (WeaponStation.cs:101-112) postfix: the native safety OR the bay interlock (L27).
    /// Returns at once when the native safety is already on or no PB-264 ventral head is registered.</summary>
    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.SafetyIsOn))]
    static class PB264Patch_LaserInterlockSafety
    {
        static void Postfix(WeaponStation __instance, Aircraft aircraft, ref bool __result)
        {
            if (__result || PB264LaserInterlock.Count == 0) return;
            try { __result = PB264LaserInterlock.Holds(__instance, aircraft); }
            catch (Exception e) { PB264Log.WarnOnce("interlock:safety:" + e.GetType().Name, "ventral laser bay interlock check failed; native safety only: " + e.Message); }
        }
    }
}
