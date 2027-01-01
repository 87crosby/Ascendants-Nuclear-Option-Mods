using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Z21
{
    [BepInPlugin("local.z21.aircraft", "Z-21", "0.1.2")]
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition;
        internal static AircraftDefinition Donor;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);

        void Awake()
        {
            Instance = this;
            var harmony = new Harmony("local.z21.aircraft");
            RotorExposure.Patch(harmony);
            Z21DamageSystems.Patch(harmony);
            FixedGear.Patch(harmony);
            HeadUpLimits.Patch(harmony);
            Stores.Hook(harmony, Logger);
            // Lazy encyclopedia initialization may occur while other content plugins start.
            // Prefix its actual indexing pass so all native lookups see the same definition.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(Register)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetComplexPhysics"), postfix: new HarmonyMethod(typeof(Plugin), nameof(RefreshContacts)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetLiveryKey"), postfix: new HarmonyMethod(typeof(Plugin), nameof(ApplyLiveryKey)));
            harmony.Patch(AccessTools.Method(typeof(LiveryBehaviour), "SetKey"), prefix: new HarmonyMethod(typeof(Plugin), nameof(InterceptLiveryBehaviour)));
            harmony.Patch(AccessTools.Method(typeof(Unit), "GetPrefabMass"), prefix: new HarmonyMethod(typeof(Plugin), nameof(PrefabMass)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetSimplePhysics"),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(RefreshMass)));
            // The game works the mass centre out again at spawn, from bare part origins.
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "RecalcInertiaTensor"),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(RefreshMass)));
            harmony.Patch(AccessTools.Method(typeof(Hangar), "Awake"),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(AddHangar)));
        }

        static void RefreshMass(Aircraft __instance)
        {
            if (Definition && __instance && __instance.definition == Definition)
                __instance.GetComponent<MassDistribution>()?.Apply();
        }

        static void Register(Encyclopedia __instance)
        {
            if (__instance.aircraft.Any(d => d && d.jsonKey == "Z21")) return;
            GameObject holder = null;
            try
            {
                var stock = __instance.aircraft.Single(d => d.jsonKey == "AttackHelo1");
                if (!Definition)
                {
                    holder = new GameObject("Z-21 prefab library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab = Instantiate(stock.unitPrefab, holder.transform, false);
                    prefab.name = "Z21";
                    prefab.transform.localPosition = Vector3.zero;
                    prefab.transform.localRotation = Quaternion.identity;
                    var def = Instantiate(stock);
                    def.name = def.jsonKey = "Z21";
                    def.code = "Z-21";
                    def.WorkshopTag = def.unitName = "Z-21";
                    def.bogeyName = "Z-21";
                    def.description = "Heavy two-seat attack helicopter. A five-blade rotor with a mast radar and two 1,600 kW engines carry a chin cannon, four wing pylons and two wing end rails. Wide cheek fairings hold fuel and avionics beside an armoured tandem cabin. The tailwheel gear is fixed.";
                    def.length = 16f; def.width = 16.6f; def.height = 5.1f;
                    def.spawnOffset = new Vector3(0, Airframe.RootHeight, 0);
                    def.restRotation = Vector3.zero;
                    def.unitPrefab = prefab;
                    def.value = 38f; def.mass = 6000f; def.radarSize = .022f;
                    def.aircraftInfo = new AircraftInfo
                        { emptyWeight = 6000f, maxSpeed = 320f, stallSpeed = 0f, maneuverability = 3f, maxWeight = 11000f };
                    def.aircraftParameters = Instantiate(stock.aircraftParameters);
                    def.aircraftParameters.name = "Z21_Parameters";
                    def.aircraftParameters.aircraftName = def.unitName;
                    def.aircraftParameters.rankRequired = 0;
                    var aircraft = prefab.GetComponent<Aircraft>();
                    ((Unit)aircraft).definition = def;

                    var stockRef = stock.aircraftParameters.liveries.First().assetReference;
                    def.aircraftParameters.liveries = new List<AircraftParameters.Livery>
                    {
                        new AircraftParameters.Livery { name = "Army Green", faction = null, assetReference = stockRef }
                    };
                    if (File.Exists(Path.Combine(DirectoryPath, "Z21_paint_camo.png")))
                        def.aircraftParameters.liveries.Add(new AircraftParameters.Livery
                            { name = "Woodland Digital", faction = null, assetReference = stockRef });

                    const int hash = unchecked((int)0x5A323148);
                    if (__instance.aircraft.Any(d => d.unitPrefab.GetComponent<NetworkIdentity>().PrefabHash == hash))
                        throw new InvalidDataException("Z-21 prefab hash already registered.");
                    prefab.GetComponent<NetworkIdentity>().PrefabHash = hash;
                    var frame = new Airframe(aircraft);
                    frame.Build();
                    frame.panel.Install(def.aircraftParameters, holder);

                    // Menus and presets from native mounts. Armory stores join later, see Stores.
                    Stores.Native(__instance, def);

                    Definition = def;
                    Donor = stock;
                }
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("Z21 0.1.2 registered. Five-blade main rotor, cross tail rotor and tandem cockpit.");
            }
            catch (Exception ex)
            {
                if (holder) Destroy(holder);
                Instance.Logger.LogError("Z21 registration failed: " + ex);
            }
        }

        static void ApplyLiveryKey(Aircraft __instance, LiveryKey liveryKey)
        {
            if (Definition && __instance && __instance.definition == Definition)
                __instance.GetComponent<DamageVisualSync>()?.ApplyLivery(liveryKey.Index);
        }

        static bool InterceptLiveryBehaviour(LiveryBehaviour __instance, LiveryKey key)
        {
            var ac = Fields.Get<Aircraft>(__instance, "aircraft");
            if (!Definition || !ac || ac.definition != Definition) return true;
            Fields.Set(__instance, "key", key);
            Fields.Set(__instance, "hasLoaded", true);
            ac.GetComponent<DamageVisualSync>()?.ApplyLivery(key.Index);
            return false;
        }

        static void RefreshContacts(Aircraft __instance)
        {
            RefreshMass(__instance);
            if (!Definition || __instance.definition != Definition) return;
            __instance.GetComponent<HullContacts>()?.Bind();
            // The long boom and mast need more passes than a rigid joint may ask for.
            foreach (var part in __instance.partLookup)
                if (part is AeroPart shell && shell && shell.rb && shell.Joints != null && shell.Joints.Length > 0) shell.rb.solverIterations = 32;
        }

        static bool PrefabMass(Unit __instance, ref float __result)
        {
            if (!Definition || __instance.gameObject != Definition.unitPrefab) return true;
            __result = __instance.GetComponentsInChildren<UnitPart>(true).Sum(part => part.GetMass());
            return false;
        }

        static void AddHangar(Hangar __instance, ref AircraftDefinition[] ___availableAircraft)
        {
            if (Definition && ___availableAircraft != null && ___availableAircraft.Contains(Donor) &&
                !___availableAircraft.Contains(Definition))
                ___availableAircraft = ___availableAircraft.Concat(new[] { Definition }).ToArray();
        }
    }

    internal static class Fields
    {
        internal static T Get<T>(object obj, string name) => (T)Field(obj, name).GetValue(obj);
        internal static void Set(object obj, string name, object value) => Field(obj, name).SetValue(obj, value);
        static FieldInfo Field(object obj, string name) => AccessTools.Field(obj.GetType(), name) ??
            throw new MissingFieldException(obj.GetType().Name, name);
    }
}
