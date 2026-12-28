// HC77Telemetry: the read-only state API the AI and HUD modules use, plus HC77Stations (weapon stations by hardpoint-set
// index, cargo and gun station helpers). R4 runtime-B2: two ramps (RearRamp / FrontRamp, per-item cargo door), the front-exit dead
// rail airborne (design.json dc-1.7 functional.ai.transport_state.front_exit: "dead rail airborne (latency +inf)"; release_guards.
// front_exit), pallet stations by mount_key_prefix, and the high-lift / door / AI read API.
//
// Native facts (rt-work/il):
//   * WeaponManager.hardpointSets (public HardpointSet[]), HardpointSet.weaponMount (public, the loaded mount) and
//     HardpointSet.hardpoints (public List<Hardpoint>); Hardpoint.HardpointIndex (public int) keys
//     WeaponManager.HardpointsIndexes (public Dictionary<int, List<Weapon>>). HardpointsIndexes is never cleared natively, so
//     destroyed weapons from earlier loadouts stay in it: every lookup here filters dead weapons and station membership.
//   * All Cargo mounts share ONE WeaponStation (WeaponManager.StationExistsForWeaponInfo returns any Cargo station for a
//     Cargo mount), sorted rearmost first (WeaponStation.GenerateCargoPriority). LaunchMount fires Weapons[weaponIndex].
//   * Game 0.35: a hold is one UnitCargo weapon with a list of CarriedUnit. Fire springs Hardpoint.bayDoors (ramp + upper hatch) and
//     drops nothing until bayDoors[0].IsOpen(); the next Fire drops the rearmost unit, which slides aft and is spawned by the SERVER.
//     The transport AI keeps firing the station; EstimateReleaseLatency gives the delay to the spawn (Cargo035.cs).
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77Stations
    {
        static readonly AccessTools.FieldRef<BayDoor, float> DoorHingeAngle = HC77Reflect.Field<BayDoor, float>("hingeAngle");
        static readonly AccessTools.FieldRef<BayDoor, float> DoorOpenSpeed = HC77Reflect.Field<BayDoor, float>("openSpeed");
        static readonly AccessTools.FieldRef<CargoRamp, float> RampCurrentAngle = HC77Reflect.Field<CargoRamp, float>("currentAngle");
        static readonly AccessTools.FieldRef<WeaponStation, int> StationWeaponIndex = HC77Reflect.Field<WeaponStation, int>("weaponIndex");
        /// <summary>Weapon.hardpoint (protected, set in AttachToHardpoint): fallback when the bundle leaves Hardpoint.HardpointIndex
        /// at its default -1 (the game never assigns it; only WeaponManager.RegisterWeapon reads it).</summary>
        static readonly AccessTools.FieldRef<Weapon, Hardpoint> WeaponHardpoint = HC77Reflect.Field<Weapon, Hardpoint>("hardpoint");
        /// <summary>CargoRamp.rampSurfaceNormal / attachedPart (private serialized): native IsOpen() = Dot(rampSurfaceNormal.forward,
        /// attachedPart.transform.up) > 0; used to model the time until IsOpen turns true.</summary>
        static readonly AccessTools.FieldRef<CargoRamp, Transform> RampSurfaceNormal = HC77Reflect.Field<CargoRamp, Transform>("rampSurfaceNormal");
        static readonly AccessTools.FieldRef<CargoRamp, AeroPart> RampAttachedPart = HC77Reflect.Field<CargoRamp, AeroPart>("attachedPart");

        const float FallbackRampOpenTime = HC77Config.AI.FallbackRampOpenTime;

        readonly HC77AircraftController owner;
        readonly Dictionary<Weapon, int> weaponSet = new Dictionary<Weapon, int>();
        readonly Dictionary<int, int> hardpointIndexToSet = new Dictionary<int, int>();
        readonly Dictionary<Hardpoint, int> hardpointToSet = new Dictionary<Hardpoint, int>();
        readonly Dictionary<Weapon, Hardpoint> weaponHardpoint = new Dictionary<Weapon, Hardpoint>();
        List<WeaponStation>[] stationsBySet = Array.Empty<List<WeaponStation>>();
        bool valid;

        public HC77Stations(HC77AircraftController owner) { this.owner = owner; }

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
            if (count != HC77Names.HardpointSetCount)
                HC77Log.WarnOnce("sets:count", $"bundle has {count} hardpoint sets, HC77Names expects {HC77Names.HardpointSetCount}; set-index helpers may be off.");
            for (int s = 0; s < count; s++)
            {
                var set = sets[s];
                if (set?.hardpoints == null) continue;
                if (s < HC77Names.SetNames.Length && set.name != HC77Names.SetNames[s])
                    HC77Log.WarnOnce("sets:name:" + s, $"hardpoint set {s} is named '{set.name}', design says '{HC77Names.SetNames[s]}'.");
                for (int h = 0; h < set.hardpoints.Count; h++)
                {
                    var hp = set.hardpoints[h];
                    if (hp == null) continue;
                    hardpointToSet[hp] = s;
                    if (hp.HardpointIndex < 0)
                    {
                        // the game never assigns HardpointIndex (default -1): the bundle must author it (design.json cargo.sets[].hardpoints[].HardpointIndex)
                        HC77Log.WarnOnce("sets:hpindex:" + s + ":" + h, $"hardpoint {(hp.transform != null ? hp.transform.name : "?")} (set {s}) has HardpointIndex {hp.HardpointIndex}; " +
                            "the runtime falls back to Weapon.hardpoint for it. Author the design HardpointIndex in the bundle.");
                        continue;
                    }
                    if (hardpointIndexToSet.TryGetValue(hp.HardpointIndex, out int other) && other != s)
                        HC77Log.WarnOnce("sets:hpdup:" + hp.HardpointIndex, $"HardpointIndex {hp.HardpointIndex} is used on sets {other} and {s}; set lookups may be wrong. " +
                            "Author unique indices (design.json cargo.sets).");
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

        // ---- cargo ----------------------------------------------------------------------------------------------------
        /// <summary>The native Cargo station with ammo left (null when no cargo is loaded).</summary>
        public WeaponStation CargoStation
        {
            get
            {
                var stations = Aircraft?.weaponStations;
                if (stations == null) return null;
                for (int i = 0; i < stations.Count; i++)
                {
                    var st = stations[i];
                    if (st != null && st.Cargo && st.Ammo > 0) return st;
                }
                return null;
            }
        }

        /// <summary>The unit the native station drops next (rearmost unit of the first hold with units), or null.</summary>
        public CarriedUnit NextCargo => PeekCargo(0);

        /// <summary>The <paramref name="k"/>-th unit the station drops from now on (0 = next). LaunchMount serves the holds in list order
        /// (rearmost first, WeaponStation.GenerateCargoPriority) and stays on a hold until it is empty; a hold drops its rearmost unit.</summary>
        public CarriedUnit PeekCargo(int k)
        {
            var list = CargoStation?.Weapons;
            if (list == null || k < 0) return null;
            for (int n = 0; n < list.Count; n++)
            {
                if (!(list[n] is UnitCargo hold) || hold == null || !hold.IsAttached()) continue;
                int count = Cargo035.Count(hold);
                if (k < count) return Cargo035.Peek(hold, k);
                k -= count;
            }
            return null;
        }

        /// <summary>Set index (1 rear, 2 front, 3 mission bay) of the next cargo item, or -1.</summary>
        public int NextCargoSet => GetSetIndex(NextCargo.Hold());

        /// <summary>Case-insensitive substring test on the next cargo unit's name and key (heavy-repair mission token,
        /// HC77Config.Transport.BaseRepairMountNameTokens). One generic mount carries every unit, so its own name says nothing.</summary>
        public bool NextCargoMountNameContains(string token)
        {
            if (string.IsNullOrEmpty(token)) return false;
            var unit = NextCargo.Def();
            if (unit == null) return false;
            return (unit.jsonKey != null && unit.jsonKey.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                || (unit.unitName != null && unit.unitName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>True when the next cargo item's mount matches any of the tokens (HC77Config.Transport.BaseRepairMountNameTokens).</summary>
        public bool NextCargoMountNameContainsAny(string[] tokens)
        {
            if (tokens == null) return false;
            for (int i = 0; i < tokens.Length; i++) if (NextCargoMountNameContains(tokens[i])) return true;
            return false;
        }

        /// <summary>The cargo ramp (bayDoors[0] of the cargo sets), or null if missing / detached (CargoRamp destroys itself).</summary>
        public CargoRamp Ramp
        {
            get
            {
                for (int i = 0; i < HC77Names.CargoSets.Length; i++)
                {
                    var set = GetSet(HC77Names.CargoSets[i]);
                    if (set?.hardpoints == null) continue;
                    for (int h = 0; h < set.hardpoints.Count; h++)
                        if (set.hardpoints[h]?.GetCargoDoor() is CargoRamp r && r != null) return r;
                }
                var byName = owner.Parts?.FindComponent<CargoRamp>(HC77Names.Ramp);
                return byName != null ? byName : null;
            }
        }

        public bool IsRampOpen { get { var r = Ramp; return r != null && r.IsOpen(); } }

        /// <summary>The rear cargo ramp (alias of Ramp: the cargo sets' first CargoRamp door).</summary>
        public CargoRamp RearRamp => Ramp;

        /// <summary>The front (nose) cargo ramp: bayDoors[0] of the nose-exit sets when it is a CargoRamp, else null.</summary>
        public CargoRamp FrontRamp
        {
            get
            {
                for (int i = 0; i < HC77Names.FrontCargoSets.Length; i++)
                {
                    var set = GetSet(HC77Names.FrontCargoSets[i]);
                    if (set?.hardpoints == null) continue;
                    for (int h = 0; h < set.hardpoints.Count; h++)
                        if (set.hardpoints[h]?.GetCargoDoor() is CargoRamp r && r != null) return r;
                }
                return null;
            }
        }

        /// <summary>True when the cargo item hangs on a front-exit hardpoint (config names.front_exit_hardpoints; HC77Names fallback
        /// via the nose-exit sets when the config has no list).</summary>
        public bool IsFrontExit(UnitCargo cargo)
        {
            var hp = HardpointOf(cargo);
            if (hp == null) return false;
            var names = owner.Config?.Names?.FrontExitHardpoints;
            if (names != null && names.Length > 0)
            {
                string n = hp.transform != null ? hp.transform.name : null;
                for (int i = 0; i < names.Length; i++) if (string.Equals(names[i], n, StringComparison.Ordinal)) return true;
                return false;
            }
            int set = GetSetIndex(cargo);
            for (int i = 0; i < HC77Names.FrontCargoSets.Length; i++) if (HC77Names.FrontCargoSets[i] == set) return true;
            return false;
        }

        /// <summary>On the ground for the front-exit rule (weight on wheels or radar altitude within the door keybind on-ground
        /// height, door_keybind.on_ground_radarAlt_max_m 2.0 through the A1 guard settings).</summary>
        bool OnGround
        {
            get
            {
                var a = owner.Aircraft;
                if (a == null) return false;
                if (owner.Propulsion != null && owner.Propulsion.WeightOnWheels) return true;
                var g = HC77ReleaseGuard.SettingsFor(owner.Config);
                return a.radarAlt <= (g != null ? g.OnGroundRadarAltMax : 2f);
            }
        }

        /// <summary>True when the cargo item leaves over a CargoRamp (UnitCargo.Fire waits for IsOpen).</summary>
        public bool IsRampStation(UnitCargo cargo)
        {
            var hp = HardpointOf(cargo);
            return hp != null && hp.GetCargoDoor() is CargoRamp;
        }

        /// <summary>The door a hold empties through (bayDoors[0] of its hardpoint; UnitCargo.Fire waits for it), or null. R7 S2-83: the
        /// rear keep-open tokens follow the holds whose door is the rear ramp.</summary>
        public BayDoor CargoDoorOf(UnitCargo cargo) => HardpointOf(cargo)?.GetCargoDoor();

        /// <summary>The hardpoint a cargo item hangs on: the item's own Weapon.hardpoint (protected, read through HC77Reflect),
        /// else the set hardpoint whose HardpointsIndexes list holds it, else the set's first hardpoint. Null when unknown.</summary>
        Hardpoint HardpointOf(UnitCargo cargo)
        {
            if (cargo == null) return null;
            var own = WeaponHardpoint != null ? WeaponHardpoint(cargo) : null;
            if (own != null) return own;
            int s = GetSetIndex(cargo);
            var set = GetSet(s);
            if (set?.hardpoints == null || set.hardpoints.Count == 0)
            {
                HC77Log.WarnOnce("stations:hp-unknown", "a cargo item's hardpoint is unknown (no Weapon.hardpoint, no HardpointIndex); the release " +
                    "latency estimate drops the ramp and rail terms for it.");
                return null;
            }
            var wm = Manager;
            for (int h = 0; h < set.hardpoints.Count; h++)
            {
                var hp = set.hardpoints[h];
                if (hp != null && hp.HardpointIndex >= 0 && wm.HardpointsIndexes.TryGetValue(hp.HardpointIndex, out var list) && list != null && list.Contains(cargo)) return hp;
            }
            return set.hardpoints[0];
        }

        /// <summary>Seconds until native CargoRamp.IsOpen() turns true, measured from now (0 when already open). IsOpen is the
        /// geometric test Dot(rampSurfaceNormal.forward, attachedPart.up) > 0, which trips before the joint target reaches
        /// hingeAngle; the remaining rotation is the angle of the surface normal past the fuselage plane (Angle(normal, up) - 90),
        /// driven at the joint-target rate openSpeed (deg/s), plus the HingeJoint spring lag behind the target
        /// (HC77Config.AI.RampHingeSpringLag, design.json cargo.ramp_hatch.CargoRamp.hinge_spring_lag_s: expected IsOpen 1.17 s
        /// from closed, v2.0). Falls back to |hingeAngle - currentAngle| / openSpeed, then to the design kinematic time 1.12 s, each
        /// plus the lag.</summary>
        static float RampOpenTime(CargoRamp ramp)
        {
            if (ramp == null || ramp.IsOpen()) return 0f;
            float lag = HC77Config.AI.RampHingeSpringLag;
            float rate = DoorOpenSpeed != null ? Mathf.Abs(DoorOpenSpeed(ramp)) : 0f;
            if (rate <= 0f) return FallbackRampOpenTime + lag;
            var normal = RampSurfaceNormal != null ? RampSurfaceNormal(ramp) : null;
            var fuselage = RampAttachedPart != null ? RampAttachedPart(ramp) : null;
            if (normal != null && fuselage != null)
                return Mathf.Max(0f, Vector3.Angle(normal.forward, fuselage.transform.up) - 90f) / rate + lag;
            if (DoorHingeAngle != null && RampCurrentAngle != null)
                return Mathf.Abs(DoorHingeAngle(ramp) - RampCurrentAngle(ramp)) / rate + lag;
            return FallbackRampOpenTime + lag;
        }

        /// <summary>
        /// Seconds from WeaponStation fire to the server spawning the cargo unit, for the release prediction. UnitCargo.Fire springs the
        /// doors and drops nothing until bayDoors[0].IsOpen(); then CarriedUnit.Deploy puts the unit at the hold's end and slides it out at
        /// 1 g until it is 5 m behind the hold (1 m, at most 5 m/s, on the ground):
        ///     L = time to IsOpen incl. the hinge lag (RampOpenTime), less <paramref name="rampElapsed"/> (seconds the ramp has already been
        ///     opening) + Cargo035.SlideTime + the poll / frame allowance.
        /// Returns +inf for a nose exit in the air (ground only). Returns NaN when <paramref name="cargo"/> is null.
        /// </summary>
        public float EstimateReleaseLatency(CarriedUnit cargo, float rampElapsed = 0f)
        {
            if (cargo == null) return float.NaN;
            var hold = cargo.Hold();
            if (!Logic.HC77TransportLogic.FrontExitUsable(IsFrontExit(hold), OnGround)) return float.PositiveInfinity;   // nose exit: ground only
            float rampTime = HardpointOf(hold)?.GetCargoDoor() is CargoRamp ramp && ramp != null ? Mathf.Max(0f, RampOpenTime(ramp) - Mathf.Max(0f, rampElapsed)) : 0f;
            return rampTime + Cargo035.SlideTime(cargo.Def(), Airdrop) + HC77Config.Transport.LatencyAllowance;
        }

        /// <summary>CarriedUnit.Deploy air-drops above 5 m radar altitude.</summary>
        bool Airdrop => Aircraft != null && Aircraft.radarAlt > Cargo035.Airborne;

        /// <summary>Aft speed of a unit relative to the aircraft when it is spawned (m/s).</summary>
        public float ReleaseSpeed(CarriedUnit cargo) => cargo == null ? 0f : Cargo035.ExitSpeed(cargo.Def(), Airdrop);



        /// <summary>World position where the unit is spawned: behind the hold's end (the release prediction starts there).</summary>
        public Vector3 ReleaseStartPosition(CarriedUnit cargo) => cargo == null ? Vector3.zero : Cargo035.ExitPoint(cargo.Hold(), cargo.Def(), Airdrop);

        // ---- guns -----------------------------------------------------------------------------------------------------
        /// <summary>Gun stations with ammo on the side-gun sets (6 Front Turret, 7 Rear Turret).</summary>
        public void GetGunStations(List<WeaponStation> result)
        {
            result.Clear();
            Ensure();
            for (int g = 0; g < HC77Names.GunSets.Length; g++)
            {
                int s = HC77Names.GunSets[g];
                if (s >= stationsBySet.Length) continue;
                var list = stationsBySet[s];
                for (int i = 0; i < list.Count; i++)
                {
                    var st = list[i];
                    if (st != null && st.WeaponInfo != null && st.WeaponInfo.gun && st.Ammo > 0 && !result.Contains(st)) result.Add(st);
                }
            }
        }

        public bool HasGunStation
        {
            get
            {
                Ensure();
                for (int g = 0; g < HC77Names.GunSets.Length; g++)
                {
                    int s = HC77Names.GunSets[g];
                    if (s >= stationsBySet.Length) continue;
                    var list = stationsBySet[s];
                    for (int i = 0; i < list.Count; i++)
                        if (list[i]?.WeaponInfo != null && list[i].WeaponInfo.gun && list[i].Ammo > 0) return true;
                }
                return false;
            }
        }
    }

    /// <summary>Snapshot of the reverser system for HUD gauges.</summary>
    public struct HC77ReverseSnapshot
    {
        public HC77ReverseState State;
        public HC77ReverseInhibit Inhibit;
        /// <summary>Mean beta position over the four engines.</summary>
        public float MeanPosition;
        public bool WeightOnWheels;
    }

    /// <summary>Static read-only facade (null-safe; returns defaults for non-HC-77 aircraft).</summary>
    public static class HC77Telemetry
    {
        public static bool IsHC77(Aircraft aircraft) => HC77Plugin.IsOwned(aircraft);

        public static HC77AircraftController Controller(Aircraft aircraft) => HC77AircraftController.Get(aircraft);

        public static HC77ReverseSnapshot GetReverse(Aircraft aircraft)
        {
            var s = new HC77ReverseSnapshot { State = HC77ReverseState.Disarmed, Inhibit = HC77ReverseInhibit.FeatureOff };
            var p = HC77AircraftController.Get(aircraft)?.Propulsion;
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
        public static HC77ReverseState GetReverseState(Aircraft aircraft, int engineIndex)
        {
            var e = HC77AircraftController.Get(aircraft)?.Propulsion?.GetEngine(engineIndex);
            return e != null ? e.ReverseState : HC77ReverseState.Disarmed;
        }

        public static HC77Stations Stations(Aircraft aircraft) => HC77AircraftController.Get(aircraft)?.Stations;

        public static WeaponStation GetStation(Aircraft aircraft, int setIndex) => Stations(aircraft)?.GetStation(setIndex);

        public static WeaponStation GetCargoStation(Aircraft aircraft) => Stations(aircraft)?.CargoStation;

        /// <summary>Loaded pallet stations with ammo (mount jsonKey starts with a rapid_dragon.module_classes mount_key_prefix).</summary>
        public static void GetPalletStations(Aircraft aircraft, List<WeaponStation> result) =>
            HC77PalletStrikeState.PalletStations(HC77AircraftController.Get(aircraft), result);

        /// <summary>High-lift lever (A2 frozen API): false when the feature is absent / off / failed.</summary>
        public static bool GetHighLift(Aircraft aircraft, out Logic.HC77HighLiftMode mode, out int detent, out float targetFraction)
        {
            var h = HC77AircraftController.Get(aircraft)?.HighLift;
            bool ok = h != null && !h.Failed && h.Enabled;
            mode = ok ? h.Mode : Logic.HC77HighLiftMode.Auto;
            detent = ok ? h.Detent : 0;
            targetFraction = ok ? h.TargetFraction : 0f;
            return ok;
        }

        /// <summary>Door status line (A1 HC77DoorController.StatusLine) or null.</summary>
        public static string GetDoorStatus(Aircraft aircraft) => HC77AircraftController.Get(aircraft)?.Doors?.StatusLine;

        /// <summary>Ground lift dump deployed (A2 frozen API).</summary>
        public static bool GetGroundSpoilers(Aircraft aircraft) => HC77AircraftController.Get(aircraft)?.GroundSpoilers?.Deployed ?? false;

        /// <summary>HC-77 AI state flying the aircraft ("Transport", "PalletStrike") or null, and the router's last reason.</summary>
        public static string GetAIState(Aircraft aircraft, out string routeReason)
        {
            var c = HC77AircraftController.Get(aircraft);
            routeReason = c?.AIRouteReason;
            return c?.AIStateName;
        }
    }
}
