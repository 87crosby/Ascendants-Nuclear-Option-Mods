// Q-6 Devilray, the drone of the belly pod: an own unit (key B58_DRONE) made at run time from an inactive copy of the game's Q-4D (UCAV1). The Q-4D itself
// is only read. The game registers the unit from its definition: list of aircraft, look-up tables, network prefabs on server and client.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace B58
{
    internal static class DroneUnit
    {
        internal const string Key = "B58_DRONE", Donor = "UCAV1";
        const int Hash = 0x42353851;
        internal const float Value = 30f;                       // Q-4D 18
        static readonly string[] Names = { "nose", "tail", "wingRoot_L", "wingRoot_R", "wing_L", "wing_R", "aileron_L", "aileron_R", "canard_L", "canard_R", "vstab_L", "vstab_R" };

        /// <summary>Null when the drone could not be made: the bomber then flies without the pod.</summary>
        internal static AircraftDefinition Definition { get; private set; }
        internal static NodeSet Rig { get; private set; }
        internal static bool Ready => Definition;
        internal static bool Is(Aircraft a) => Definition && a && a.definition == Definition;

        internal static void Install(Harmony h)
        {
            HarmonyMethod Patch(string name) => new HarmonyMethod(typeof(DroneUnit), name);
            Joints035.Install(h, Key);
            Joints035.Passes(DroneFlight.Passes, Key);
            foreach (var name in new[] { "SetComplexPhysics", "SetSimplePhysics", "RecalcInertiaTensor" })
                h.Patch(AccessTools.Method(typeof(Aircraft), name) ?? throw new MissingMethodException("Aircraft", name), postfix: Patch(nameof(Mode)));
            h.Patch(AccessTools.Method(typeof(Unit), "GetPrefabMass"), prefix: Patch(nameof(PrefabMass)));
            h.Patch(AccessTools.Method(typeof(LiveryBehaviour), "SetKey"), prefix: Patch(nameof(Livery)));
            h.Patch(AccessTools.Method(typeof(Pilot), nameof(Pilot.SwitchState)), prefix: Patch(nameof(KeepFighting)));
            BellyPod.Patches(h);
        }

        /// <summary>Make the drone once and put it on the list. holder = the inactive library of the plugin, with the finished bomber in it: its hardware
        /// sheet and its skin shader are used again. An error leaves the bomber without the pod and nothing half made on any list.</summary>
        internal static bool Register(Encyclopedia book, GameObject holder)
        {
            if (Definition)
            {
                if (!book.aircraft.Contains(Definition)) book.aircraft.Add(Definition);
                return true;
            }
            GameObject prefab = null;
            try
            {
                var stock = book.aircraft.SingleOrDefault(d => d && d.jsonKey == Donor) ?? throw new InvalidDataException("the game has no " + Donor);
                if (book.aircraft.Any(d => d && (d.jsonKey == Key || d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash == Hash)))
                    throw new InvalidDataException("Q-6 content key is in use");
                prefab = Object.Instantiate(stock.unitPrefab, holder.transform, false);
                prefab.name = Key;
                prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                prefab.GetComponent<NetworkIdentity>().PrefabHash = Hash;
                var def = Describe(stock, prefab);
                var a = prefab.GetComponent<Aircraft>();
                ((Unit)a).definition = def;
                DroneModel.Prepare(Paintwork.FindDonorSkin(a), holder);
                Strip(a);
                var parts = Parts(a);
                var fan = a.GetComponentInChildren<Turbofan>(true).transform;
                Transform Owner(string name) => name == "engine" ? fan : parts.TryGetValue(name, out var p) ? p.transform : throw new KeyNotFoundException("Q-6 has no part " + name);
                var rig = DroneFlight.Configure(a, def, parts, Owner);
                rig.Complete();
                DroneModel.Attach(a, parts, rig, Owner);
                DroneModel.Hulls(a, parts, rig, Owner);
                DroneSets.Bays(a, rig);
                if (DroneModel.Icon) def.mapIcon = DroneModel.Icon;
                Rig = rig; Definition = def;
                book.aircraft.Add(def);
                Log.Info($"Q-6 Devilray registered: {parts.Count} parts, {DroneFlight.CarriedKg:0} kg with load.");
                return true;
            }
            catch (Exception ex)
            {
                Definition = null; Rig = null;
                if (prefab) Object.Destroy(prefab);
                Log.Error("the Q-6 drone could not be made, no belly pod", ex);
                return false;
            }
        }

        static AircraftDefinition Describe(AircraftDefinition stock, GameObject prefab)
        {
            var def = Object.Instantiate(stock);
            def.name = def.jsonKey = Key;
            def.code = "Q-6";
            def.WorkshopTag = def.unitName = "Q-6 Devilray";
            def.bogeyName = "Q-6";
            def.description = "Jet attack drone made for the belly pod of the B-58M. A flat blended body with two weapon bays; the outer wings swing out and the fins rise after the release. It finds and attacks targets of its side on its own, stays while it has weapons and fuel, and lands on a friendly runway if there is one.";
            def.length = DroneRig.Length; def.width = DroneRig.Span; def.height = 1.9f;
            def.value = Value;
            def.radarSize = .004f;                              // Q-4D .001
            def.unitPrefab = prefab;
            var ap = def.aircraftParameters = Object.Instantiate(stock.aircraftParameters);
            ap.name = Key + "_Parameters";
            ap.aircraftName = def.unitName;
            ap.StandardLoadouts = Array.Empty<StandardLoadout>();
            return def;
        }

        static Dictionary<string, UnitPart> Parts(Aircraft a)
        {
            var found = a.GetComponentsInChildren<UnitPart>(true);
            var parts = new Dictionary<string, UnitPart> { ["root"] = a.GetComponent<UnitPart>() };
            foreach (var name in Names) parts[name] = found.Single(p => p.name == name);
            if (found.Length != parts.Count) throw new InvalidDataException($"Q-6 donor: {found.Length} parts, expected {parts.Count}");
            return parts;
        }

        /// <summary>All stock art goes: renderers, their meshes, level-of-detail groups, and every object that only carried a mesh.</summary>
        static void Strip(Aircraft a)
        {
            foreach (var group in a.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(group);
            foreach (var p in a.GetComponentsInChildren<UnitPart>(true)) Fields.Get<DamageMaterial>(p, "damageMaterial")?.renderers.Clear();
            var bare = new List<GameObject>();
            foreach (var r in a.GetComponentsInChildren<MeshRenderer>(true))
            {
                var go = r.gameObject;
                Object.DestroyImmediate(r);
                if (go.TryGetComponent<MeshFilter>(out var mesh)) Object.DestroyImmediate(mesh);
                if (go.transform.childCount == 0 && go.GetComponents<Component>().Length == 1) bare.Add(go);
            }
            foreach (var go in bare) Object.DestroyImmediate(go);
            Fields.Set(a, "cockpitRenderers", Array.Empty<Renderer>());
            Fields.Set(a, "exteriorRenderers", Array.Empty<Renderer>());
            // Lamps that only lit one of the stock meshes.
            var nav = a.GetComponent<NavLights>();
            var lamps = Fields.Get<Array>(nav, "navLights");
            var keep = lamps.Cast<object>().Where(l => { var o = Fields.Get<GameObject[]>(l, "objects"); return o != null && o.Any(x => x); }).ToArray();
            var list = Array.CreateInstance(lamps.GetType().GetElementType(), keep.Length);
            for (int i = 0; i < keep.Length; i++)
            {
                Fields.Set(keep[i], "renderer", null);
                Fields.Set(keep[i], "objects", Fields.Get<GameObject[]>(keep[i], "objects").Where(x => x).ToArray());
                list.SetValue(keep[i], i);
            }
            Fields.Set(nav, "navLights", list);
        }

        static void Mode(Aircraft __instance) { if (Is(__instance)) DroneFlight.ApplyMass(__instance); }
        static bool PrefabMass(Unit __instance, ref float __result)
        {
            if (!Definition || __instance.gameObject != Definition.unitPrefab) return true;
            __result = DroneFlight.CarriedKg;
            return false;
        }
        static bool Livery(LiveryBehaviour __instance, LiveryKey key)
        {
            if (!Is(Fields.Get<Aircraft>(__instance, "aircraft"))) return true;
            Fields.Set(__instance, "key", key);
            Fields.Set(__instance, "hasLoaded", true);
            return false;
        }

        const float LastFuel = .08f;
        /// <summary>After 15 s without a target the game sends a drone home, and one without a runway of its side blows itself up at once. Ours stays in the
        /// air and keeps looking for targets as long as it has weapons and fuel.</summary>
        static bool KeepFighting(Pilot __instance, PilotBaseState state)
        {
            if (!(state is AIPilotLandingState) || !Is(__instance.aircraft) || !(__instance.currentState is AIPilotCombatModes)) return true;
            var a = __instance.aircraft;
            if (a.NetworkHQ == null || a.GetFuelLevel() < LastFuel) return true;
            bool armed = false;
            foreach (var station in a.weaponStations) armed |= station.Ammo > 0;
            if (!armed) return true;
            var ap = a.GetAircraftParameters();
            var query = new RunwayQuery { RunwayType = RunwayQueryType.Landing, MinSize = ap.takeoffDistance, LandingSpeed = ap.landingSpeed };
            return a.NetworkHQ.TryGetNearestAirbase(a.transform.position, out _, query);
        }
    }
}
