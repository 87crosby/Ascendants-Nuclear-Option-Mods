using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Z20
{
    [BepInPlugin("local.z20.aircraft", "Z-20T", Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Version = "0.1.2";
        internal static Plugin Instance;
        internal static AircraftDefinition Definition;
        internal static AircraftDefinition Donor;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);

        void Awake()
        {
            Instance = this;
            var harmony = new Harmony("local.z20.aircraft");
            RotorExposure.Patch(harmony);
            Z20DamageSystems.Patch(harmony);
            // Lazy encyclopedia initialization may occur while other content plugins start.
            // Prefix its actual indexing pass so all native lookups see the same definition.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(Register)));
            // Weapon mods add their rows after the game's own index. Resolve them by
            // name then, with no reference to another plugin.
            var runner = AccessTools.TypeByName("Blueprinter.PatchRunner");
            var apply = runner == null ? null : AccessTools.Method(runner, "ApplyAllOps");
            if (apply != null)
                harmony.Patch(apply, postfix: new HarmonyMethod(typeof(Plugin), nameof(AfterContent))
                    { after = new[] { "local.armory" }, priority = Priority.Last });
            FixedGear.Patch(harmony);
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetComplexPhysics"), postfix: new HarmonyMethod(typeof(Plugin), nameof(RefreshContacts)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetLiveryKey"), postfix: new HarmonyMethod(typeof(Plugin), nameof(ApplyLiveryKey)));
            harmony.Patch(AccessTools.Method(typeof(LiveryBehaviour), "SetKey"), prefix: new HarmonyMethod(typeof(Plugin), nameof(InterceptLiveryBehaviour)));
            harmony.Patch(AccessTools.Method(typeof(Unit), "GetPrefabMass"), prefix: new HarmonyMethod(typeof(Plugin), nameof(PrefabMass)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetSimplePhysics"),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(RefreshMass)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "RecalcInertiaTensor"),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(RefreshMass)));
            harmony.Patch(AccessTools.Method(typeof(RPMGauge), "Initialize"), postfix: new HarmonyMethod(typeof(Plugin), nameof(ScaleGauge)));
            harmony.Patch(AccessTools.Method(typeof(NuclearOption.PhysicalHUD.PhysicalRPMGauge), "Initialize"),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(ScalePhysicalGauge)));
            harmony.Patch(AccessTools.Method(typeof(Hangar), "Awake"),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(AddHangar)));
        }

        // Both head-up rotor gauges carry the donor's low-speed alarm, 260 of its 280 rpm. This rotor turns at 258, so the alarm
        // would sound at its normal speed.
        const float DonorRpm = 280f;
        static void ScaleGauge(Aircraft aircraft, ref float ___warningThreshold, ref float ___maxRPM) => Scale(aircraft, ref ___warningThreshold, ref ___maxRPM);
        static void ScalePhysicalGauge(Aircraft aircraft, ref float ___rpmWarningThreshold, ref float ___maxRpm) => Scale(aircraft, ref ___rpmWarningThreshold, ref ___maxRpm);
        static void Scale(Aircraft aircraft, ref float warn, ref float max)
        {
            if (!Definition || !aircraft || aircraft.definition != Definition) return;
            warn *= Airframe.MainRpm / DonorRpm;
            max *= Airframe.MainRpm / DonorRpm;
        }

        static void AfterContent(Encyclopedia __0)
        {
            if (Definition && __0) Fit.Armory(__0, Definition);
        }

        static void RefreshMass(Aircraft __instance)
        {
            if (Definition && __instance && __instance.definition == Definition)
                __instance.GetComponent<MassDistribution>()?.Apply();
        }

        static void Register(Encyclopedia __instance)
        {
            if (__instance.aircraft.Any(d => d && d.jsonKey == "Z20")) return;
            GameObject holder = null;
            try
            {
                var stock = __instance.aircraft.Single(d => d.jsonKey == "AttackHelo1");
                if (!Definition)
                {
                    holder = new GameObject("Z-20T prefab library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab = Instantiate(stock.unitPrefab, holder.transform, false);
                    prefab.name = "Z20";
                    prefab.transform.localPosition = Vector3.zero;
                    prefab.transform.localRotation = Quaternion.identity;
                    var def = Instantiate(stock);
                    def.name = def.jsonKey = "Z20";
                    def.code = "Z-20T";
                    def.WorkshopTag = def.unitName = "Z-20T";
                    def.bogeyName = "Z-20T";
                    def.description = "Medium assault helicopter with twin turboshafts, a five-blade main rotor, a canted four-blade tail rotor and fixed tailwheel gear. Stub wings carry two weapon pylons on each side. The cabin seats a rifle squad and the belly hook takes a sling load.";
                    def.length = 19.70f; def.width = 16.40f; def.height = 5.30f;
                    def.spawnOffset = new Vector3(0, Airframe.RootHeight, 0);
                    def.restRotation = Vector3.zero;
                    def.aircraftInfo = new AircraftInfo
                    {
                        emptyWeight = 4900f, maxSpeed = 360f, stallSpeed = 0f,
                        maneuverability = 2.8f, maxWeight = 10000f
                    };
                    def.unitPrefab = prefab;
                    def.aircraftParameters = Instantiate(stock.aircraftParameters);
                    def.aircraftParameters.name = "Z20_Parameters";
                    def.aircraftParameters.aircraftName = def.unitName;
                    def.aircraftParameters.rankRequired = 0;
                    var aircraft = prefab.GetComponent<Aircraft>();
                    ((Unit)aircraft).definition = def;

                    var stockRef = stock.aircraftParameters.liveries.First().assetReference;
                    def.aircraftParameters.liveries = new List<AircraftParameters.Livery>
                    {
                        new AircraftParameters.Livery { name = "Army Aviation", faction = null, assetReference = stockRef }
                    };
                    if (File.Exists(Path.Combine(DirectoryPath, "Z20_paint_camo.png")))
                        def.aircraftParameters.liveries.Add(new AircraftParameters.Livery
                            { name = "Plateau Camo", faction = null, assetReference = stockRef });

                    const int hash = unchecked((int)0x5A323054);
                    if (__instance.aircraft.Any(d => d.unitPrefab.GetComponent<NetworkIdentity>().PrefabHash == hash))
                        throw new InvalidDataException("Z-20T prefab hash already registered.");
                    prefab.GetComponent<NetworkIdentity>().PrefabHash = hash;
                    var frame = new Airframe(aircraft);
                    frame.Build();
                    frame.panel.Install(def.aircraftParameters, holder);

                    var catalogue = __instance.weaponMounts;
                    WeaponMount Find(string id) => catalogue.FirstOrDefault(m => m && m.jsonKey == id);
                    frame.AddStations(Find);
                    Fit.Presets(def, Find);

                    Definition = def;
                    Donor = stock;
                }
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("Z20 " + Version + " registered. Five-blade main rotor, canted tail rotor and four wing pylons.");
            }
            catch (Exception ex)
            {
                if (holder) Destroy(holder);
                Instance.Logger.LogError("Z20 registration failed: " + ex);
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
            if (!Definition || __instance.definition!=Definition) return;
            StiffenJoints(__instance);
            TornPart.Bind(__instance);
            __instance.GetComponent<HullContacts>()?.Bind();
        }

        // Limits flex at the cut planes of the long boom and the mast.
        static void StiffenJoints(Aircraft aircraft)
        {
            foreach (var part in aircraft.partLookup)
                if (part && part.rb && !part.IsDetached()) part.rb.solverIterations = 32;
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
