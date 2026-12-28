// PB264Telemetry: the read-only state API the HUD modules use, plus PB264Stations (weapon stations by hardpoint-set index).
// r1 lane L: the MC-36 cargo-release (MountedCargo / CargoRamp rail latency) and side-gun station helpers were removed with the
// transport / gunship AI they served (PB-264 has no cargo, ramp or gun ports; toolchain-fork.md 4.5).
//
// Native facts (rt-work/il):
//   * WeaponManager.hardpointSets (public HardpointSet[]), HardpointSet.weaponMount (public, the loaded mount) and
//     HardpointSet.hardpoints (public List<Hardpoint>); Hardpoint.HardpointIndex (public int) keys
//     WeaponManager.HardpointsIndexes (public Dictionary<int, List<Weapon>>). HardpointsIndexes is never cleared natively, so
//     destroyed weapons from earlier loadouts stay in it: every lookup here filters dead weapons and station membership.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PB264Runtime
{
    public sealed class PB264Stations
    {
        static readonly AccessTools.FieldRef<WeaponStation, int> StationWeaponIndex = PB264Reflect.Field<WeaponStation, int>("weaponIndex");
        /// <summary>Weapon.hardpoint (protected, set in AttachToHardpoint): fallback when the bundle leaves Hardpoint.HardpointIndex
        /// at its default -1 (the game never assigns it; only WeaponManager.RegisterWeapon reads it).</summary>
        static readonly AccessTools.FieldRef<Weapon, Hardpoint> WeaponHardpoint = PB264Reflect.Field<Weapon, Hardpoint>("hardpoint");


        readonly PB264AircraftController owner;
        readonly Dictionary<Weapon, int> weaponSet = new Dictionary<Weapon, int>();
        readonly Dictionary<int, int> hardpointIndexToSet = new Dictionary<int, int>();
        readonly Dictionary<Hardpoint, int> hardpointToSet = new Dictionary<Hardpoint, int>();
        readonly Dictionary<Weapon, Hardpoint> weaponHardpoint = new Dictionary<Weapon, Hardpoint>();
        List<WeaponStation>[] stationsBySet = Array.Empty<List<WeaponStation>>();
        bool valid;

        public PB264Stations(PB264AircraftController owner) { this.owner = owner; }

        Aircraft Aircraft => owner.Aircraft;
        WeaponManager Manager => Aircraft != null ? Aircraft.weaponManager : null;

        /// <summary>Drop the cached station index (called on loadout change / rearm).</summary>
        public void Invalidate() => valid = false;

        void Ensure()
        {
            if (valid) return;
            valid = true;
            weaponSet.Clear(); hardpointIndexToSet.Clear(); hardpointToSet.Clear(); weaponHardpoint.Clear();
            var wm = Manager;
            var sets = wm != null ? wm.hardpointSets : null;
            int count = sets != null ? sets.Length : 0;
            if (stationsBySet.Length != count)
            {
                stationsBySet = new List<WeaponStation>[count];
                for (int i = 0; i < count; i++) stationsBySet[i] = new List<WeaponStation>(2);
            }
            else for (int i = 0; i < count; i++) stationsBySet[i].Clear();
            if (count == 0) return;
            if (count != PB264Names.HardpointSetCount)
                PB264Log.WarnOnce("sets:count", $"bundle has {count} hardpoint sets, PB264Names expects {PB264Names.HardpointSetCount}; set-index helpers may be off.");
            for (int s = 0; s < count; s++)
            {
                var set = sets[s];
                if (set?.hardpoints == null) continue;
                if (s < PB264Names.SetNames.Length && set.name != PB264Names.SetNames[s])
                    PB264Log.WarnOnce("sets:name:" + s, $"hardpoint set {s} is named '{set.name}', design says '{PB264Names.SetNames[s]}'.");
                for (int h = 0; h < set.hardpoints.Count; h++)
                {
                    var hp = set.hardpoints[h];
                    if (hp == null) continue;
                    hardpointToSet[hp] = s;
                    if (hp.HardpointIndex < 0)
                    {
                        // the game never assigns HardpointIndex (default -1); the PB-264 design authors -1 on every bay / laser hardpoint
                        // (design.json bay.sets[].hardpoints[].HardpointIndex), so the Weapon.hardpoint fallback is the designed path (r5 m-3)
                        PB264Log.InfoOnce("sets:hpindex:" + s + ":" + h, $"hardpoint {(hp.transform != null ? hp.transform.name : "?")} (set {s}) has HardpointIndex {hp.HardpointIndex} " +
                            "(design bay.sets[].hardpoints[].HardpointIndex); weapons are mapped through Weapon.hardpoint.");
                        continue;
                    }
                    if (hardpointIndexToSet.TryGetValue(hp.HardpointIndex, out int other) && other != s)
                        PB264Log.WarnOnce("sets:hpdup:" + hp.HardpointIndex, $"HardpointIndex {hp.HardpointIndex} is used on sets {other} and {s}; set lookups may be wrong. " +
                            "Author unique indices (design.json bay.sets[].hardpoints[].HardpointIndex).");
                    hardpointIndexToSet[hp.HardpointIndex] = s;
                }
            }
            foreach (var kv in wm.HardpointsIndexes)
            {
                if (!hardpointIndexToSet.TryGetValue(kv.Key, out int s) || kv.Value == null) continue;
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    var w = kv.Value[i];
                    if (w != null) weaponSet[w] = s;
                }
            }
            var stations = Aircraft.weaponStations;
            for (int i = 0; i < stations.Count; i++)
            {
                var st = stations[i];
                if (st?.Weapons == null) continue;
                for (int k = 0; k < st.Weapons.Count; k++)
                {
                    var w = st.Weapons[k];
                    if (w == null) continue;
                    var hp = WeaponHardpoint != null ? WeaponHardpoint(w) : null;
                    if (hp != null) weaponHardpoint[w] = hp;
                    if (!weaponSet.TryGetValue(w, out int s))
                    {
                        // fallback for an unauthored HardpointIndex: the weapon's own hardpoint reference
                        if (hp == null || !hardpointToSet.TryGetValue(hp, out s)) continue;
                        weaponSet[w] = s;
                    }
                    if (!stationsBySet[s].Contains(st)) stationsBySet[s].Add(st);
                }
            }
        }

        // ---- sets -----------------------------------------------------------------------------------------------------
        public int SetCount { get { var wm = Manager; return wm?.hardpointSets != null ? wm.hardpointSets.Length : 0; } }

        public HardpointSet GetSet(int setIndex)
        {
            var wm = Manager;
            if (wm?.hardpointSets == null || setIndex < 0 || setIndex >= wm.hardpointSets.Length) return null;
            return wm.hardpointSets[setIndex];
        }

        /// <summary>The mount currently loaded on a set (null when empty).</summary>
        public WeaponMount GetLoadedMount(int setIndex) => GetSet(setIndex)?.mount.WeaponMount;

        /// <summary>The hardpoint-set index a weapon was spawned on, or -1.</summary>
        public int GetSetIndex(Weapon weapon)
        {
            if (weapon == null) return -1;
            Ensure();
            return weaponSet.TryGetValue(weapon, out int s) ? s : -1;
        }

        /// <summary>The first set index any live weapon of the station belongs to, or -1.</summary>
        public int GetSetIndex(WeaponStation station)
        {
            if (station?.Weapons == null) return -1;
            Ensure();
            for (int i = 0; i < station.Weapons.Count; i++)
            {
                var w = station.Weapons[i];
                if (w != null && weaponSet.TryGetValue(w, out int s)) return s;
            }
            return -1;
        }

        /// <summary>First weapon station holding weapons of the given set (null when the set is empty). Note: sets 1/2/3 share
        /// the single native Cargo station.</summary>
        public WeaponStation GetStation(int setIndex)
        {
            Ensure();
            if (setIndex < 0 || setIndex >= stationsBySet.Length) return null;
            var list = stationsBySet[setIndex];
            return list.Count > 0 ? list[0] : null;
        }

        /// <summary>All weapon stations holding weapons of the given set (no allocation: fills <paramref name="result"/>).</summary>
        public void GetStations(int setIndex, List<WeaponStation> result)
        {
            result.Clear();
            Ensure();
            if (setIndex < 0 || setIndex >= stationsBySet.Length) return;
            result.AddRange(stationsBySet[setIndex]);
        }

        /// <summary>Weapons of one set (optionally only of one hardpoint order index within the set). Fired cargo is
        /// deactivated natively; pass <paramref name="includeInactive"/> to keep spent items (HUD ammo pips).</summary>
        public void GetWeapons(int setIndex, List<Weapon> result, int hardpointOrder = -1, bool includeInactive = false)
        {
            result.Clear();
            var set = GetSet(setIndex);
            var wm = Manager;
            if (set?.hardpoints == null || wm == null) return;
            for (int h = 0; h < set.hardpoints.Count; h++)
            {
                if (hardpointOrder >= 0 && h != hardpointOrder) continue;
                var hp = set.hardpoints[h];
                if (hp == null) continue;
                if (hp.HardpointIndex < 0)
                {
                    // unauthored index: weapons whose own hardpoint reference is this hardpoint (station members only)
                    Ensure();
                    foreach (var kv in weaponHardpoint)
                    {
                        var w = kv.Key;
                        if (kv.Value != hp || w == null || result.Contains(w)) continue;
                        if (includeInactive || w.gameObject.activeInHierarchy) result.Add(w);
                    }
                    continue;
                }
                if (!wm.HardpointsIndexes.TryGetValue(hp.HardpointIndex, out var list) || list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    var w = list[i];
                    if (w == null || result.Contains(w)) continue;
                    if (includeInactive || w.gameObject.activeInHierarchy) result.Add(w);
                }
            }
        }
    }

    /// <summary>Snapshot of the reverser system for HUD gauges.</summary>
    public struct PB264ReverseSnapshot
    {
        public PB264ReverseState State;
        public PB264ReverseInhibit Inhibit;
        /// <summary>Mean beta position over the four engines.</summary>
        public float MeanPosition;
        public bool WeightOnWheels;
    }

    /// <summary>Static read-only facade (null-safe; returns defaults for non-PB-264 aircraft).</summary>
    public static class PB264Telemetry
    {
        public static bool IsPB264(Aircraft aircraft) => PB264Plugin.IsOwned(aircraft);

        public static PB264AircraftController Controller(Aircraft aircraft) => PB264AircraftController.Get(aircraft);

        public static PB264ReverseSnapshot GetReverse(Aircraft aircraft)
        {
            var s = new PB264ReverseSnapshot { State = PB264ReverseState.Disarmed, Inhibit = PB264ReverseInhibit.FeatureOff };
            var p = PB264AircraftController.Get(aircraft)?.Propulsion;
            if (p == null || p.Failed) return s;
            s.State = p.AggregateReverseState;
            s.Inhibit = p.AggregateInhibit;
            s.WeightOnWheels = p.WeightOnWheels;
            float sum = 0f; int n = 0;
            var engines = p.Engines;
            for (int i = 0; i < engines.Count; i++) if (engines[i] != null) { sum += engines[i].ReversePosition; n++; }
            s.MeanPosition = n > 0 ? sum / n : 0f;
            return s;
        }

        /// <summary>Reverse state of one engine (index 0..3 = engine number 1..4).</summary>
        public static PB264ReverseState GetReverseState(Aircraft aircraft, int engineIndex)
        {
            var e = PB264AircraftController.Get(aircraft)?.Propulsion?.GetEngine(engineIndex);
            return e != null ? e.ReverseState : PB264ReverseState.Disarmed;
        }

        public static PB264Stations Stations(Aircraft aircraft) => PB264AircraftController.Get(aircraft)?.Stations;

        public static WeaponStation GetStation(Aircraft aircraft, int setIndex) => Stations(aircraft)?.GetStation(setIndex);

    }
}
