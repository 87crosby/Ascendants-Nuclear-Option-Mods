using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.ConvertVersions;
using UnityEngine;

namespace ArmoryRuntime
{
    // The custom cargo in the hold system of game 0.35: a hold takes any unit that fits, and vehicles come out of the stock that the
    // mission gives a side. No mission lists our vehicles, so the game never offered them outside free flight.
    //   stock      each custom vehicle draws on the stock of the game vehicles nearest to it, and goes back there when it is returned.
    //              It is never written into the stock under its own key: the depots would then send it out as a convoy vehicle.
    //   units      landing limit of the game's own droppable cargo, and height as modelled so that a launcher is not packed under a low roof
    //   drops      the unused landing detector of 0.34.6 goes, and a load too heavy for its parachutes gets a stronger frame
    //   old saves  the cargo mounts of 0.34.6 become unit lists, and loads saved in a bay that no longer exists go into its hold
    internal static class ArmoryCargo
    {
        sealed class Kind
        {
            public readonly string Key; public readonly float Height; public readonly string[] From;
            public Kind(string key, float height, params string[] from) { Key = key; Height = height; From = from; }
        }

        static readonly Kind[] Kinds =
        {
            new Kind("MC36_AAGunContainer", 0f, "6x6_1_AA", "LightTruck1_AA"),
            new Kind("MC36_SAMTurret1", 1.9f, "AFV8_SAM", "Linebreaker_SAM", "RadarSAM1"),
            new Kind("MC36_LRSAMLauncher_Unit", 1.9f, "Truck2-RSAM", "SAMTrailer1", "RadarSAM1"),
            new Kind("MC36_RadarContainer1", 0f, "HLT-R", "Truck2-R", "HLT-FC", "Truck2-FC", "RadarSAM1"),
            new Kind("MC36_MortarCarrier", 0f, "LightTruck1_AT", "LightTruck1_AA"),
            new Kind("MC36_ArtilleryTruck", 0f, "HLT-MART", "Truck2-MLRS", "HLT-M", "Truck2-M"),
            new Kind("MC36_MunitionsContainer27T_Unit", 0f),        // a container: free of depot and stock like the game's own
        };

        static readonly Dictionary<string, string[]> OldMounts = new Dictionary<string, string[]>
        {
            ["HC74_HLT_Rx1"] = new[] { "HLT-R" },
            ["HC74_MunitionsContainerx2"] = new[] { "MunitionsContainer1", "MunitionsContainer1" },
            ["MC36_AAGunContainerx1"] = new[] { "MC36_AAGunContainer" },
            ["MC36_ArtilleryTruckx1"] = new[] { "MC36_ArtilleryTruck" },
            ["MC36_LRSAMLauncher"] = new[] { "MC36_LRSAMLauncher_Unit" },
            ["MC36_MortarCarrierx1"] = new[] { "MC36_MortarCarrier" },
            ["MC36_MunitionsContainer27T"] = new[] { "MC36_MunitionsContainer27T_Unit" },
            ["MC36_RadarContainerx1"] = new[] { "MC36_RadarContainer1" },
            ["MC36_SAMTurret1x1"] = new[] { "MC36_SAMTurret1" },
            ["MC36_UGVDozer1x2"] = new[] { "UGVDozer1", "UGVDozer1" },
        };

        const float DropLimit = 100f;       // UnitDefinition.impactTolerance of the game's droppable cargo; a unit without the value has 50
        static readonly Dictionary<VehicleDefinition, VehicleDefinition[]> pool = new Dictionary<VehicleDefinition, VehicleDefinition[]>();
        static Action<string> log = _ => { };

        internal static void Install(Harmony harmony, Action<string> info, Action<string> error)
        {
            log = info;
            void Hook(Type type, string name, string prefix, string postfix)
            {
                try
                {
                    var method = AccessTools.Method(type, name) ?? throw new MissingMethodException(type.Name, name);
                    harmony.Patch(method, prefix == null ? null : new HarmonyMethod(typeof(ArmoryCargo), prefix), postfix == null ? null : new HarmonyMethod(typeof(ArmoryCargo), postfix));
                }
                catch (Exception e) { error("Armory cargo: " + type.Name + "." + name + " not patched: " + e.Message); }
            }
            Hook(typeof(FactionHQ), nameof(FactionHQ.GetVehicleSupplyRemaining), null, nameof(AfterRemaining));
            Hook(typeof(FactionHQ), nameof(FactionHQ.CanWithdrawVehicles), null, nameof(AfterCanWithdraw));
            Hook(typeof(FactionHQ), nameof(FactionHQ.CanReserveVehicles), null, nameof(AfterCanReserve));
            Hook(typeof(FactionHQ), nameof(FactionHQ.WithdrawReservedVehicles), nameof(BeforeWithdraw), nameof(AfterWithdraw));
            Hook(typeof(FactionHQ), nameof(FactionHQ.AddSupplyUnit), nameof(BeforeAdd), null);
            Hook(typeof(MissionVersionUpgrade), nameof(MissionVersionUpgrade.Upgrade), null, nameof(AfterUpgrade));

            var table = AccessTools.Field(typeof(MissionVersionUpgrade), "removedCargoMounts")?.GetValue(null) as Dictionary<string, string[]>;
            if (table == null) error("Armory cargo: the game's table of old cargo mounts was not found, old saved loads stay empty.");
            else foreach (var row in OldMounts) if (!table.ContainsKey(row.Key)) table.Add(row.Key, row.Value);
        }

        // After the bundle's units are in the game's list.
        internal static void Apply()
        {
            pool.Clear();
            var text = new List<string>();
            foreach (var kind in Kinds)
            {
                if (!Encyclopedia.Lookup.TryGetValue(kind.Key, out var unit) || !unit) { text.Add(kind.Key + " MISSING"); continue; }
                unit.impactTolerance = Mathf.Max(unit.impactTolerance, DropLimit);
                if (kind.Height > unit.height) unit.height = kind.Height;
                unit.mass = Mathf.Max(unit.mass, unit.unitPrefab.GetComponent<Unit>().GetPrefabMass());       // the game does this only for its own units
                if (unit.unitPrefab.GetComponent<Container>() && unit.unitPrefab.TryGetComponent<Rigidbody>(out var body)) body.mass = unit.mass;     // was 10 t for a 27 t container, which then hung under its parachutes at a third of the usual speed. Vehicles set theirs themselves
                foreach (var old in unit.unitPrefab.GetComponents<ImpactDetector>()) UnityEngine.Object.DestroyImmediate(old, true);     // of 0.34.6: never started on 0.35, so it failed in every physics step; the game adds its own at release
                try { FitParachutes(unit); } catch (Exception e) { text.Add(kind.Key + " parachutes: " + e.Message); }
                if (!(unit is VehicleDefinition vehicle)) { text.Add(kind.Key + " free"); continue; }
                var from = new List<VehicleDefinition>();
                foreach (var key in kind.From)
                    if (Encyclopedia.Lookup.TryGetValue(key, out var native) && native is VehicleDefinition n && n) from.Add(n); else text.Add(key + " MISSING");
                pool[vehicle] = from.ToArray();
                text.Add(kind.Key + " <- " + string.Join("/", from.Select(n => n.jsonKey)));
            }
            log("Cargo units on the stock of game vehicles: " + string.Join(", ", text));
        }

        // ---- parachutes

        const float MostDrag = 20000f / 6f;       // per canopy, the heaviest vehicle the game drops itself. From 4000 on the 40 kg canopies swing up and the load is lost
        static readonly AccessTools.FieldRef<Container, GameObject> BoxFrame = AccessTools.FieldRefAccess<Container, GameObject>("parachuteSystem");
        static readonly AccessTools.FieldRef<GroundVehicle, GameObject> VehicleFrame = AccessTools.FieldRefAccess<GroundVehicle, GameObject>("parachuteSystem");
        static readonly AccessTools.FieldRef<CargoDeploymentSystem, List<Parachute>> Canopies = AccessTools.FieldRefAccess<CargoDeploymentSystem, List<Parachute>>("listParachutes");
        static readonly AccessTools.FieldRef<CargoDeploymentSystem, float> DescentRate = AccessTools.FieldRefAccess<CargoDeploymentSystem, float>("relativeDescentRate");
        static readonly AccessTools.FieldRef<Parachute, float> CanopyMass = AccessTools.FieldRefAccess<Parachute, float>("canopyMass"), LineSpring = AccessTools.FieldRefAccess<Parachute, float>("lineSpring");
        static Transform frames;

        // 0.35 sets the drag of each canopy from the mass of the load. A load that is too heavy for its frame gets a copy of the game's frame
        // with six canopies; canopy mass and line stiffness grow with the drag, so it falls like the game's own 20 t vehicles.
        static void FitParachutes(UnitDefinition unit)
        {
            var body = unit.unitPrefab.GetComponent<Unit>();
            var frame = body is Container box ? BoxFrame(box) : body is GroundVehicle v ? VehicleFrame(v) : null;
            if (!frame || (frames && frame.transform.parent == frames) || Drag(frame, unit) <= MostDrag * 1.01f) return;
            var six = VehicleFrame(Encyclopedia.Lookup["6x6_1_AA"].unitPrefab.GetComponent<GroundVehicle>());
            if (!frames)
            {
                var holder = new GameObject("Armory parachute frames");
                holder.SetActive(false); UnityEngine.Object.DontDestroyOnLoad(holder); frames = holder.transform;
            }
            var copy = UnityEngine.Object.Instantiate(six, frames); copy.name = six.name + " " + unit.jsonKey;
            float more = Mathf.Max(1f, Drag(copy, unit) / MostDrag);
            foreach (var chute in Canopies(copy.GetComponent<CargoDeploymentSystem>())) { CanopyMass(chute) *= more; LineSpring(chute) *= more; }
            if (body is Container b) BoxFrame(b) = copy; else VehicleFrame((GroundVehicle)body) = copy;
            log(unit.jsonKey + ": own parachute frame, " + unit.mass + " kg on " + Canopies(copy.GetComponent<CargoDeploymentSystem>()).Count + " canopies, factor " + more.ToString("F2"));
        }

        static float Drag(GameObject frame, UnitDefinition unit)
        {
            var system = frame.GetComponent<CargoDeploymentSystem>();
            return unit.mass / (DescentRate(system) * Canopies(system).Count);
        }

        // ---- stock

        static int Own(FactionHQ hq, VehicleDefinition def) => hq.VehicleSupply.TryGetValue(def, out var s) ? Mathf.Max(0, s.Count) : 0;
        static int Left(FactionHQ hq, VehicleDefinition def) => Own(hq, def) + pool[def].Sum(n => Own(hq, n));
        static bool Ours(VehicleDefinition def) => !ReferenceEquals(def, null) && pool.ContainsKey(def);

        static void AfterRemaining(FactionHQ __instance, VehicleDefinition def, ref int __result) { if (Ours(def)) __result = Left(__instance, def); }

        static void AfterCanWithdraw(FactionHQ __instance, VehicleDefinition def, int count, ref bool __result) { if (Ours(def)) __result = Left(__instance, def) >= count; }

        // One load is checked unit by unit; everything in it that comes out of the same stock counts.
        static void AfterCanReserve(FactionHQ __instance, VehicleDefinition def, int withdrawCount, Dictionary<VehicleDefinition, FactionHQ.RuntimeSupply> pendingWithdraw,
            ref FactionHQ.RuntimeSupply newPending, ref bool __result)
        {
            int Pending(VehicleDefinition d) => pendingWithdraw.TryGetValue(d, out var p) ? p.Count : 0;
            bool Room(VehicleDefinition custom)
            {
                var from = pool[custom];
                int used = Pending(custom) + from.Sum(Pending) + pool.Where(o => o.Key != custom && o.Value.Intersect(from).Any()).Sum(o => Pending(o.Key));
                return Left(__instance, custom) - used >= withdrawCount;
            }
            if (Ours(def))
            {
                __result = Room(def);
                newPending = __result ? new FactionHQ.RuntimeSupply(Pending(def) + withdrawCount) : default;
            }
            else if (__result && pendingWithdraw.Count > 0 && pool.Any(o => Pending(o.Key) > 0 && o.Value.Contains(def) && !Room(o.Key)))
            {
                __result = false; newPending = default;
            }
        }

        // Ours are taken last, from what the game's own vehicles of the same load leave over.
        static void BeforeWithdraw(Dictionary<VehicleDefinition, FactionHQ.RuntimeSupply> pendingWithdraw, out List<KeyValuePair<VehicleDefinition, int>> __state)
        {
            __state = null;
            if (pendingWithdraw == null) return;
            foreach (var def in pendingWithdraw.Keys.Where(Ours).ToList())
            {
                (__state ?? (__state = new List<KeyValuePair<VehicleDefinition, int>>())).Add(new KeyValuePair<VehicleDefinition, int>(def, pendingWithdraw[def].Count));
                pendingWithdraw.Remove(def);
            }
        }

        static void AfterWithdraw(FactionHQ __instance, List<KeyValuePair<VehicleDefinition, int>> __state)
        {
            if (__state == null) return;
            foreach (var row in __state)
            {
                int left = row.Value;
                foreach (var source in new[] { row.Key }.Concat(pool[row.Key]))
                {
                    int take = Mathf.Min(left, Own(__instance, source));
                    if (take <= 0) continue;
                    __instance.ModifyUnitSupply(source, -take); left -= take;
                    log(row.Key.jsonKey + " x" + take + " loaded from the stock of " + source.jsonKey);
                }
            }
        }

        static void BeforeAdd(FactionHQ __instance, ref UnitDefinition unitDefinition, int amount)
        {
            if (amount <= 0 || !(unitDefinition is VehicleDefinition def) || !Ours(def) || __instance.VehicleSupply.ContainsKey(def)) return;
            var home = pool[def].FirstOrDefault(n => __instance.VehicleSupply.ContainsKey(n));
            if (home) unitDefinition = home;
        }

        // ---- loads saved before 0.35

        static bool Holds(HardpointSet set) => set != null && set.weaponOptions != null && set.weaponOptions.Any(m => m && m.Cargo);

        static void AfterUpgrade(Mission mission)
        {
            try
            {
                foreach (var saved in mission.aircraft)
                {
                    var list = saved.savedLoadout?.Selected;
                    if (list == null || !list.Any(m => m is SavedCargoMount)) continue;
                    if (Encyclopedia.Lookup == null || !Encyclopedia.Lookup.TryGetValue(saved.type, out var unit) || !(unit is AircraftDefinition def) || !def.unitPrefab) continue;
                    var sets = def.unitPrefab.GetComponentInChildren<WeaponManager>(true)?.hardpointSets;
                    if (sets == null) continue;
                    for (int i = 0; i < Mathf.Min(list.Count, sets.Length); i++)
                    {
                        if (!(list[i] is SavedCargoMount bay) || Holds(sets[i])) continue;
                        int home = Enumerable.Range(0, i).Reverse().Concat(Enumerable.Range(i, sets.Length - i)).Where(k => k < list.Count && Holds(sets[k])).DefaultIfEmpty(-1).First();
                        if (home < 0) continue;
                        if (!(list[home] is SavedCargoMount hold)) list[home] = hold = new SavedCargoMount();
                        hold.Cargo.AddRange(bay.Cargo); list[i] = SavedMount.Empty;
                        log(saved.UniqueName + ": the cargo saved in bay " + i + " (" + string.Join(", ", bay.Cargo) + ") is now in '" + sets[home].name + "'");
                    }
                }
            }
            catch (Exception e) { log("Saved cargo of an old mission was not moved: " + e); }
        }
    }
}
