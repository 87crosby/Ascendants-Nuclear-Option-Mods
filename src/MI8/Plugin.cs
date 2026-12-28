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

namespace Mi8
{
    [BepInPlugin("local.mi8.aircraft", "Mi-8T", "0.2.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition;
        internal static AircraftDefinition Donor;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);

        void Awake()
        {
            Instance = this;
            var harmony = new Harmony("local.mi8.aircraft");
            Joints035.Install(harmony, "MI8");
            harmony.Patch(AccessTools.Method(typeof(SavedLoadout), nameof(SavedLoadout.CreateLoadout), new[] { typeof(WeaponManager) }),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(UpgradeSling)));
            RotorExposure.Patch(harmony);
            Mi8DamageSystems.Patch(harmony);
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
            foreach (var method in new[] { "SetGear", "GearStateChanged" })
                harmony.Patch(AccessTools.Method(typeof(Aircraft), method, new[] { typeof(bool) }),
                    prefix: new HarmonyMethod(typeof(Plugin), nameof(FixedGear)));
            harmony.Patch(AccessTools.Method(typeof(GearIndicator), nameof(GearIndicator.Refresh)),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(FixedGearIndicator)));
            // 0.35: the default head-up display has its own copy of this gauge.
            harmony.Patch(AccessTools.Method(typeof(NuclearOption.PhysicalHUD.PhysicalGearIndicator), nameof(NuclearOption.PhysicalHUD.PhysicalGearIndicator.Refresh)),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(FixedGearIndicator)));
            // 0.35: the donor's gauges warn below 260 rpm (its rotor: 280); this rotor turns slower and would sound the alarm for the whole flight.
            harmony.Patch(AccessTools.Method(typeof(RPMGauge), nameof(RPMGauge.Initialize)), postfix: new HarmonyMethod(typeof(Plugin), nameof(ScaleRpmGauge)));
            harmony.Patch(AccessTools.Method(typeof(NuclearOption.PhysicalHUD.PhysicalRPMGauge), nameof(NuclearOption.PhysicalHUD.PhysicalRPMGauge.Initialize)),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(ScalePhysicalRpmGauge)));
            harmony.Patch(AccessTools.Method(typeof(Hangar), "Awake"),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(AddHangar)));
        }

        // Earlier MI8 missions store only the hook. The spawner falls back to
        // Clean if the decoded list is shorter than the current station count.
        // Pad the transient result only. Do not edit a mission or other aircraft.
        static void UpgradeSling(WeaponManager __0, Loadout __result)
        {
            if (__result?.Weapons()?.Count != 1 || !Definition || !__0) return;
            var ac = __0.GetComponentInParent<Aircraft>(true);
            if (!ac || ac.definition != Definition || __0.hardpointSets?.Length != 3) return;
            __result.mounts.Add(Loadout.Mount.Empty);
            __result.mounts.Add(Loadout.Mount.Empty);
        }

        static void FixedGear(Aircraft __instance, ref bool __0)
        {
            if (Definition && __instance && __instance.definition == Definition) __0 = true;
        }

        static void FixedGearIndicator(Aircraft ___aircraft, ref bool ___raiseGearPlayed)
        {
            if (Definition && ___aircraft && ___aircraft.definition == Definition) ___raiseGearPlayed = true;
        }

        const float DonorRotorRpm = 280f;
        static void ScaleRpmGauge(Aircraft aircraft, ref float ___warningThreshold, ref float ___maxRPM) => ScaleRpm(aircraft, ref ___warningThreshold, ref ___maxRPM);
        static void ScalePhysicalRpmGauge(Aircraft aircraft, ref float ___rpmWarningThreshold, ref float ___maxRpm) => ScaleRpm(aircraft, ref ___rpmWarningThreshold, ref ___maxRpm);
        static void ScaleRpm(Aircraft aircraft, ref float warn, ref float max)
        {
            if (!Definition || !aircraft || aircraft.definition != Definition) return;
            float k = Airframe.MainRpm / DonorRotorRpm;
            warn *= k; max *= k;
        }

        static void RefreshMass(Aircraft __instance)
        {
            if (Definition && __instance && __instance.definition == Definition)
                __instance.GetComponent<MassDistribution>()?.Apply();
        }

        static void Register(Encyclopedia __instance)
        {
            if (__instance.aircraft.Any(d => d && d.jsonKey == "MI8")) return;
            GameObject holder = null;
            try
            {
                var stock = __instance.aircraft.Single(d => d.jsonKey == "AttackHelo1");
                if (!Definition)
                {
                    holder = new GameObject("Mi-8T prefab library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab = Instantiate(stock.unitPrefab, holder.transform, false);
                    prefab.name = "MI8";
                    prefab.transform.localPosition = Vector3.zero;
                    prefab.transform.localRotation = Quaternion.identity;
                    var def = Instantiate(stock);
                    def.name = def.jsonKey = "MI8";
                    def.code = "Mi-8T";
                    def.WorkshopTag = def.unitName = "Mi-8T Hip";
                    def.bogeyName = "Hip";
                    def.description = "Twin-turbine utility helicopter with a five-blade main rotor, three-blade tail rotor, fixed tricycle gear and an optional cargo sling.";
                    def.length = 25.24f; def.width = 21.288f; def.height = 5.65f;
                    def.spawnOffset = new Vector3(0, Airframe.RootHeight, 0);
                    def.restRotation = Vector3.zero;
                    def.aircraftInfo = new AircraftInfo
                    {
                        emptyWeight = 6485f, maxSpeed = 250f, stallSpeed = 0f,
                        maneuverability = 2.5f, maxWeight = 12000f
                    };
                    def.unitPrefab = prefab;
                    def.aircraftParameters = Instantiate(stock.aircraftParameters);
                    def.aircraftParameters.name = "MI8_Parameters";
                    def.aircraftParameters.aircraftName = def.unitName;
                    def.aircraftParameters.rankRequired = 0;
                    var aircraft = prefab.GetComponent<Aircraft>();
                    ((Unit)aircraft).definition = def;

                    var stockRef = stock.aircraftParameters.liveries.First().assetReference;
                    def.aircraftParameters.liveries = new List<AircraftParameters.Livery>
                    {
                        new AircraftParameters.Livery { name = "Aeroflot CCCP-22186", faction = null, assetReference = stockRef }
                    };
                    if (File.Exists(Path.Combine(DirectoryPath, "Mi8_paint_camo.png")))
                        def.aircraftParameters.liveries.Add(new AircraftParameters.Livery
                            { name = "Taiga", faction = null, assetReference = stockRef });

                    const int hash = unchecked((int)0x4D493854);
                    if (__instance.aircraft.Any(d => d.unitPrefab.GetComponent<NetworkIdentity>().PrefabHash == hash))
                        throw new InvalidDataException("Mi-8T prefab hash already registered.");
                    prefab.GetComponent<NetworkIdentity>().PrefabHash = hash;
                    var frame = new Airframe(aircraft);
                    frame.Build();
                    frame.panel.Install(def.aircraftParameters, holder);

                    // Empty second fallback is required for mission spawns with no saved selection.
                    // Use the game's existing transport menu entries. Never edit shared definitions.
                    var catalogue = __instance.weaponMounts;
                    WeaponMount Find(string id) => catalogue.FirstOrDefault(m => m && m.jsonKey==id);
                    var hook=Find("CargoHook");
                    var escort=Find("IRMS1_double");
                    var support=Find("RocketPod1_single");
                    var ecm=Find("ECMPod1");
                    var items=new List<WeaponMount>{null};
                    items.AddRange(new[]{escort,support,ecm}.Where(m=>m));
                    frame.AddSling(hook,items);
                    StandardLoadout Preset(string name, float ratio, WeaponMount cargo = null, WeaponMount left=null, WeaponMount right=null) =>
                        new StandardLoadout { Name = name, FuelRatio = ratio,
                            loadout = Game035.Row(new List<WeaponMount> { cargo, left, right }) };
                    var standard = new List<StandardLoadout> { Preset("Ferry", 1f), Preset("Clean", .55f) };
                    if (hook) standard.Add(Preset("Sling service", .55f, hook));
                    if (escort && ecm && hook) standard.Add(Preset("Escorted lift",.55f,hook,escort,ecm));
                    if (support) standard.Add(Preset("Fire support",.55f,null,support,support));
                    def.aircraftParameters.StandardLoadouts = standard.ToArray();
                    Game035.Default(def.aircraftParameters, standard.Select(p => Game035.Row(new List<WeaponMount>(p.loadout.Weapons()))).ToList());

                    Definition = def;
                    Donor = stock;
                }
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("MI8 0.2.0 registered. Five-blade main rotor, three-blade tail rotor and side-by-side flight deck.");
            }
            catch (Exception ex)
            {
                if (holder) Destroy(holder);
                Instance.Logger.LogError("MI8 registration failed: " + ex);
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
            if (Definition && __instance.definition==Definition) __instance.GetComponent<HullContacts>()?.Bind();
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
