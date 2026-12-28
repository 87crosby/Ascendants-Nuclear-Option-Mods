using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AN225
{
    // Three loads that only a hold of this size takes, as units of the cargo system of game 0.35. They belong to this aircraft and need no other mod.
    //   field depot   a container unit: the game's munitions container with six times the stock and twice the reach
    //   radar station a ground vehicle that never drives: folded in the hold, raised once it stands
    //   power plant   a container unit without a weapon function: a delivery that helps to hold the airfield it stands on
    // Units only. How they stand in the hold and leave it over the ramp is the business of the cargo files.
    internal static class Loads
    {
        const string DepotStock = "MunitionsContainer1", RadarStock = "HLT-R";
        const float DropLimit = 100f;                   // impactTolerance of the game's own droppable cargo
        internal static UnitDefinition Depot, Plant;
        internal static VehicleDefinition Radar;
        static GameObject holder;

        /// <summary>One of the three loads.</summary>
        internal static bool IsOwn(UnitDefinition d) => d && (ReferenceEquals(d, Depot) || ReferenceEquals(d, Radar) || ReferenceEquals(d, Plant));
        /// <summary>Must not leave the hold in the air: the parachutes of the game carry 20 t on six canopies.</summary>
        internal static bool GroundOnly(UnitDefinition d) => IsOwn(d);

        internal static void Install(Harmony h)
        {
            void Hook(Type type, string name, string before, string after, params Type[] signature)
            {
                try
                {
                    var method = AccessTools.DeclaredMethod(type, name, signature) ?? throw new MissingMethodException(type.Name, name);
                    HarmonyMethod Own(string mine) => mine == null ? null : new HarmonyMethod(typeof(Loads), mine) { priority = Priority.Low };
                    h.Patch(method, Own(before), Own(after));
                }
                catch (Exception e) { Debug.LogError("[An-225] loads: " + type.Name + "." + name + " not patched: " + e.Message); }
            }
            Hook(typeof(Encyclopedia), "AfterLoad", nameof(Register), null);          // low priority: after the aircraft itself
            Hook(typeof(Unit), nameof(Unit.GetPrefabMass), nameof(PrefabMass), null);
            Hook(typeof(UnitDefinition), "get_IsAirdroppable", null, nameof(Airdroppable));
            Hook(typeof(CarriedUnit), nameof(CarriedUnit.Initialize), null, nameof(Carried), typeof(UnitDefinition), typeof(UnitPart), typeof(UnitCargo));
            Hook(typeof(Container), nameof(Container.UnitDisabled), null, nameof(Destroyed), typeof(bool), typeof(bool));
            LoadsStock.Install(h);
        }

        // ---- registration

        static void Register(Encyclopedia __instance)
        {
            var book = __instance;
            if (!Plugin.Definition || !book.aircraft.Contains(Plugin.Definition)) return;         // no aircraft, no loads
            if (!holder)
            {
                try { LoadsModel.Load(Plugin.Definition.unitPrefab); }
                catch (Exception e) { Debug.LogError("[An-225] oversize loads left out: " + e); return; }
                holder = new GameObject("AN225 Loads"); holder.SetActive(false); Object.DontDestroyOnLoad(holder);
                Depot = Make(book, LoadArt.Field, BuildDepot);
                Radar = Make(book, LoadArt.Radar, BuildRadar) as VehicleDefinition;
                Plant = Make(book, LoadArt.Power, BuildPlant);
                LoadsStock.Bind(Radar, book);
                Debug.Log("[An-225] oversize loads: " + string.Join(", ", new[] { Depot, Radar, Plant }.Where(d => d).Select(d => d.unitName + " " + d.mass / 1000f + " t")));
            }
            if (Depot && !book.otherUnits.Contains(Depot)) book.otherUnits.Add(Depot);
            if (Plant && !book.otherUnits.Contains(Plant)) book.otherUnits.Add(Plant);
            if (Radar && !book.vehicles.Contains(Radar)) book.vehicles.Add(Radar);
        }

        static UnitDefinition Make(Encyclopedia book, string key, Func<Encyclopedia, UnitDefinition> build)
        {
            try
            {
                if (All(book).Any(d => d.jsonKey == key)) throw new InvalidDataException("the key is in use");
                return build(book);
            }
            catch (Exception e)
            {
                // A half built prefab must not stay behind.
                foreach (Transform t in holder.transform) if (t.name.StartsWith(key, StringComparison.Ordinal)) Object.Destroy(t.gameObject);
                Debug.LogError("[An-225] load " + key + " left out: " + e);
                return null;
            }
        }
        static IEnumerable<UnitDefinition> All(Encyclopedia b) => b.aircraft.Cast<UnitDefinition>().Concat(b.vehicles).Concat(b.missiles).Concat(b.buildings)
            .Concat(b.ships).Concat(b.scenery).Concat(b.otherUnits).Where(d => d);

        static T Clone<T>(Encyclopedia book, List<T> list, string stockKey, string key, int hash, Vector3 size, float pivot, float mass) where T : UnitDefinition
        {
            var stock = list.FirstOrDefault(u => u && u.jsonKey == stockKey) ?? throw new InvalidDataException("the game has no " + stockKey);
            if (All(book).Any(d => d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash == hash)) throw new InvalidDataException("the network key is in use");
            var go = Object.Instantiate(stock.unitPrefab, holder.transform, false);
            go.name = key; go.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.GetComponent<NetworkIdentity>().PrefabHash = hash;
            var d = Object.Instantiate(stock);
            d.name = d.jsonKey = key; d.WorkshopTag = d.RichPresenceOverride = d.bogeyName = ""; d.unitPrefab = go;
            d.width = size.x; d.height = size.y; d.length = size.z; d.mass = mass;
            d.spawnOffset = new Vector3(0f, pivot, 0f);
            d.impactTolerance = DropLimit; d.CanSlingLoad = false;
            go.GetComponent<Unit>().definition = d;
            go.GetComponent<Rigidbody>().mass = mass;
            foreach (var old in go.GetComponentsInChildren<ImpactDetector>(true)) Object.DestroyImmediate(old);
            foreach (var old in go.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
            // The game reads a Renderer on the root of a container. It stays, without a shape, so nothing of it is copied into the hold either.
            if (go.TryGetComponent<MeshFilter>(out var shape)) shape.sharedMesh = null;
            if (go.TryGetComponent<MeshRenderer>(out var r)) r.sharedMaterials = new Material[0];
            return d;
        }

        static PhysicsMaterial StripColliders(GameObject go)
        {
            PhysicsMaterial metal = null;
            foreach (var c in go.GetComponents<Collider>()) { if (!metal) metal = c.sharedMaterial; Object.DestroyImmediate(c); }
            return metal;
        }
        static BoxCollider Box(GameObject go, Vector3 centre, Vector3 size, PhysicsMaterial metal)
        {
            var b = go.AddComponent<BoxCollider>(); b.center = centre; b.size = size; b.sharedMaterial = metal;
            return b;
        }
        static void Bare(GameObject go)
        {
            if (go.TryGetComponent<MeshRenderer>(out var r)) Object.DestroyImmediate(r);
            if (go.TryGetComponent<MeshFilter>(out var f)) Object.DestroyImmediate(f);
        }
        static void Empty(Transform t) { foreach (var c in t.Cast<Transform>().ToArray()) Object.DestroyImmediate(c.gameObject); }

        static void Strength(UnitPart part, float mass, float pierceArmor, float blastArmor, float fireArmor, float pierce, float blast, float fire, float pressure)
        {
            part.mass = mass;
            Fields.Set(part, "armorProperties", new ArmorProperties { pierceArmor = pierceArmor, blastArmor = blastArmor, fireArmor = fireArmor,
                pierceTolerance = pierce, blastTolerance = blast, fireTolerance = fire, overpressureLimit = pressure });
        }

        // ---- the loads. Values follow the stock units: 10 t of ammunition = 2, radar truck for 50 km = 20.

        // What both containers have in common. The first box is the one the game floats and lays down.
        static UnitDefinition Crate(Encyclopedia book, string key, int hash, Vector3 size, float pivot, float mass)
        {
            var d = Clone(book, book.otherUnits, DepotStock, key, hash, size, pivot, mass);
            var go = d.unitPrefab; var metal = StripColliders(go);
            foreach (var b in LoadArt.Boxes) if (b.load == key) Box(go, b.centre, b.size, metal);
            Fields.Set(go.GetComponent<Container>(), "parachuteSystem", null);
            LoadsModel.Dress(go.transform, key, size.z, null);
            return d;
        }

        static UnitDefinition BuildDepot(Encyclopedia book)
        {
            var d = Crate(book, LoadArt.Field, 0x41323246, LoadArt.FieldSize, LoadArt.FieldPivot, LoadArt.FieldMass);
            d.unitName = "FD-60 Field Depot"; d.code = "DEPOT"; d.value = 12f; d.visibleRange = 2500f; d.damageTolerance = 1f;
            d.description = "Three munitions containers on one heavy cradle with a handling crane, stairs and its own power pack. 60 tonnes of ammunition rearm ground vehicles and aircraft within 200m. " +
                "Too large for any other hold and too heavy for parachutes: it is unloaded over the ramp of a parked An-225. Keep it away from fire and heavy impacts, the stock may detonate.";
            var part = d.unitPrefab.GetComponent<UnitPart>();
            Strength(part, d.mass, 50f, 100f, 1f, 45f, 40f, .8f, 8f);
            var stock = d.unitPrefab.GetComponent<Rearmer>() ?? throw new InvalidDataException("the munitions container has no stock");
            stock.Capacity = 60000f; stock.Range = 200f;
            return d;
        }

        static UnitDefinition BuildPlant(Encyclopedia book)
        {
            // Burns, does not explode: the effects of a truck instead of those of ammunition.
            var truck = book.vehicles.FirstOrDefault(u => u && u.jsonKey == RadarStock) ?? throw new InvalidDataException("the game has no " + RadarStock);
            var burns = truck.unitPrefab.GetComponent<UnitPart>().GetDamageEffects().Select(e => new DamageEffect { prefab = e.prefab, threshold = e.threshold }).ToList();
            var d = Crate(book, LoadArt.Power, 0x41323250, LoadArt.PowerSize, LoadArt.PowerPivot, LoadArt.PowerMass);
            d.unitName = "TG-64 Power Plant"; d.code = "POWER"; d.value = 30f; d.visibleRange = 3000f; d.damageTolerance = 2f; d.captureDefense = 25f;         // that of the small factory
            d.description = "A 64 MW turbine generator on a self-propelled platform with 16 axle lines, 150 tonnes in one piece. It has no weapon and no stock. Delivered to an airfield, it makes the base harder to capture. " +
                "Only an An-225 can carry it, and only over the ramp on the ground.";
            foreach (var r in d.unitPrefab.GetComponentsInChildren<Rearmer>(true)) Object.DestroyImmediate(r);
            var part = d.unitPrefab.GetComponent<UnitPart>();
            Strength(part, d.mass, 60f, 100f, 10f, 40f, 40f, 10f, 10f);
            Fields.Set(part, "damageEffects", burns);
            return d;
        }

        static UnitDefinition BuildRadar(Encyclopedia book)
        {
            var d = Clone(book, book.vehicles, RadarStock, LoadArt.Radar, 0x41323252, LoadArt.RadarSize, LoadArt.RadarPivot, LoadArt.RadarMass);
            d.unitName = "LR-75 Air Search Radar"; d.code = "LRR"; d.value = 40f; d.damageTolerance = 1f; d.captureCapacity = 0;
            d.description = "Long range air search radar on a six axle trailer with its own generator and operator shelter. Half as much range again as a radar truck, steadier against jamming, and its picture is shared with the whole side. " +
                "It cannot drive. The antenna is folded for the hold of the An-225 and raises itself when the trailer stands and the aircraft has left.";
            var go = d.unitPrefab; var root = go.transform;
            var vehicle = go.GetComponent<GroundVehicle>();
            var set = go.GetComponentInChildren<Radar>(true) ?? throw new InvalidDataException("the radar truck has no radar");
            var shelter = root.Find("upfit") ?? throw new InvalidDataException("the radar truck has no equipment body");
            var scanner = Fields.Get<Transform>(set, "scanner");
            if (!scanner || scanner == set.transform) throw new InvalidDataException("the radar truck has no scanner");
            var metal = StripColliders(go);
            var boxes = LoadArt.Boxes.Where(b => b.load == LoadArt.Radar).ToArray();        // chassis, shelter, antenna
            // Skid for the time beside the aircraft, when the vehicle code sleeps: the game switches the first collider that is off on and removes it afterwards.
            Box(go, new Vector3(0f, .60f - LoadArt.RadarPivot, 0f), new Vector3(2.9f, 1.17f, 13.9f), metal).enabled = false;
            Box(go, boxes[0].centre, boxes[0].size, metal);
            Strength(go.GetComponent<UnitPart>(), 40000f, 50f, 50f, 5f, 10f, 6f, 8f, 6f);

            // The antenna is the radar part of the truck on a mast of ours, the shelter its equipment body.
            var antenna = set.transform; antenna.name = "Mast";
            var nodes = LoadsModel.Nodes(root, LoadArt.Radar, new Dictionary<string, Transform> { ["Mast"] = antenna });
            var hinge = LoadsModel.Node(LoadArt.Radar, "Mast").pivot;
            // It looks along the raised face, which points down while folded.
            scanner.SetParent(antenna, false);
            scanner.SetLocalPositionAndRotation(LoadArt.Scanner - hinge, Quaternion.LookRotation(Vector3.down, Vector3.forward));
            StripColliders(scanner.gameObject); StripColliders(antenna.gameObject); Bare(antenna.gameObject);
            Box(antenna.gameObject, boxes[2].centre - hinge, boxes[2].size, metal);
            Strength(antenna.GetComponent<UnitPart>(), 10000f, 30f, 40f, 5f, 6f, 3f, 6f, 5f);

            Empty(shelter); Bare(shelter.gameObject); StripColliders(shelter.gameObject);          // legs and the old hinge, empty now
            shelter.name = "Shelter"; shelter.SetLocalPositionAndRotation(boxes[1].centre, Quaternion.identity);
            Box(shelter.gameObject, Vector3.zero, boxes[1].size, metal);
            Strength(shelter.GetComponent<UnitPart>(), 12000f, 50f, 50f, 5f, 8f, 5f, 8f, 5f);
            foreach (var t in root.Cast<Transform>().ToArray()) if (t.name.StartsWith("axle", StringComparison.Ordinal)) Object.DestroyImmediate(t.gameObject);
            var watch = root.Find("visualScanner"); if (watch) watch.localPosition = new Vector3(0f, 2.9f, 6.9f);

            set.RadarParameters.maxRange = 75000f; set.RadarParameters.dopplerFactor = .12f;
            Fields.Set(set, "jamTolerance", .85f); Fields.Set(set, "checkInterval", 5f); Fields.Set(set, "alertCheckInterval", 5f);
            Fields.Set(set, "rotators", Rotators(nodes["Rotator"], new Vector3(0f, 72f, 0f)));          // one turn for each look

            // Springs: the truck has 1000000 N/m for 20 t. The same sag, and the height at rest is the pivot.
            float share = d.mass / 20000f;
            Fields.Set(vehicle, "mobile", false); Fields.Set(vehicle, "navigateToObjectives", false);
            Fields.Set(vehicle, "topSpeedOnroad", 0f); Fields.Set(vehicle, "topSpeedOffroad", 0f); Fields.Set(vehicle, "acceleration", 0f);
            Fields.Set(vehicle, "springRate", 1000000f * share); Fields.Set(vehicle, "dampingRate", 100000f * share);
            Fields.Set(vehicle, "suspensionTravel", LoadArt.RadarPivot + 20000f * 9.81f / 1000000f);
            Fields.Set(vehicle, "wheels", new GameObject[0]); Fields.Set(vehicle, "parachuteSystem", null);
            Fields.Set(vehicle, "deployableParts", Deploying(nodes, set));
            Fields.Set(vehicle, "wreckage", Wreck(Fields.Get<GameObject>(vehicle, "wreckage"), d));
            LoadsModel.Dress(root, LoadArt.Radar, d.length, nodes);
            return d;
        }

        // Both lists are of types the game keeps to itself.
        static Array Rotators(Transform node, Vector3 axis)
        {
            var type = AccessTools.Field(typeof(TargetDetector), "rotators").FieldType.GetElementType();
            var one = Activator.CreateInstance(type, true); Fields.Set(one, "transform", node); Fields.Set(one, "axis", axis);
            var list = Array.CreateInstance(type, 1); list.SetValue(one, 0);
            return list;
        }
        static Array Deploying(Dictionary<string, Transform> nodes, Radar set)
        {
            var type = AccessTools.Field(typeof(GroundVehicle), "deployableParts").FieldType.GetElementType();
            var rows = LoadArt.Nodes.Where(n => n.load == LoadArt.Radar && n.rate > 0f).ToArray();
            var list = Array.CreateInstance(type, rows.Length);
            for (int i = 0; i < rows.Length; i++)
            {
                var n = rows[i]; var one = Activator.CreateInstance(type, true); var rest = LoadsModel.Rest(n);
                Fields.Set(one, "transform", nodes[n.name]); Fields.Set(one, "deployRate", n.rate);
                Fields.Set(one, "angleStowed", Vector3.zero); Fields.Set(one, "angleDeployed", n.angle);
                Fields.Set(one, "positionStowed", rest); Fields.Set(one, "positionDeployed", rest + n.shift);
                if (n.name == "Mast") Fields.Set(one, "radar", set);
                list.SetValue(one, i);
            }
            return list;
        }

        static GameObject Wreck(GameObject stock, UnitDefinition d)
        {
            if (!stock) return null;
            var go = Object.Instantiate(stock, holder.transform, false); go.name = d.jsonKey + "_wreck";
            foreach (var g in go.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(g);
            Empty(go.transform); Bare(go);
            var debris = StripColliders(go);
            foreach (var b in LoadArt.Boxes) if (b.load == d.jsonKey) Box(go, b.centre, b.size, debris);
            LoadsModel.DressWreck(go.transform, d.jsonKey);
            return go;
        }

        // ---- in the game

        // A prefab in a switched off holder shows no parts to the game's own sum.
        static bool PrefabMass(Unit __instance, ref float __result)
        {
            var d = __instance.definition;
            if (!IsOwn(d) || __instance.gameObject != d.unitPrefab) return true;
            __result = ReferenceEquals(d, Depot) ? LoadArt.FieldMass : ReferenceEquals(d, Radar) ? LoadArt.RadarMass : LoadArt.PowerMass;
            return false;
        }

        // The mark for parachutes in the list of the hold.
        static void Airdroppable(UnitDefinition __instance, ref bool __result) { if (__result && GroundOnly(__instance)) __result = false; }

        // For the same reason the game copies no picture of the load into the hold.
        static void Carried(CarriedUnit __instance, UnitDefinition definition)
        {
            if (!IsOwn(definition)) return;
            foreach (Transform t in __instance.transform) Object.Destroy(t.gameObject);
            LoadsModel.Dress(__instance.transform, definition.jsonKey, definition.length, LoadsModel.Nodes(__instance.transform, definition.jsonKey));
        }

        // The game hides the root of a destroyed container and switches off its first collider only.
        static void Destroyed(Container __instance)
        {
            if (!IsOwn(__instance.definition)) return;
            foreach (var g in __instance.GetComponentsInChildren<LODGroup>(true)) if (g.name == LoadsModel.ArtName) g.gameObject.SetActive(false);
            foreach (var c in __instance.GetComponents<Collider>()) c.enabled = false;
        }
    }
}
