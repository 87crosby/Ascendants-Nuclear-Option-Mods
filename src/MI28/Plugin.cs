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

namespace Mi28
{
    [BepInPlugin("local.mi28.aircraft", "Mi-28N", "0.3.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition;
        internal static AircraftDefinition Donor;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);

        void Awake()
        {
            Instance = this;
            var harmony = new Harmony("local.mi28.aircraft");
            Joints035.Install(harmony, "MI28");
            RotorExposure.Patch(harmony);
            Mi28DamageSystems.Patch(harmony);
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
            // 0.35: the donor's gauges warn below 260 rpm (its rotor: 280); this rotor turns slower and would sound the alarm for the whole flight.
            harmony.Patch(AccessTools.Method(typeof(RPMGauge), nameof(RPMGauge.Initialize)), postfix: new HarmonyMethod(typeof(Plugin), nameof(ScaleRpmGauge)));
            harmony.Patch(AccessTools.Method(typeof(NuclearOption.PhysicalHUD.PhysicalRPMGauge), nameof(NuclearOption.PhysicalHUD.PhysicalRPMGauge.Initialize)),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(ScalePhysicalRpmGauge)));
            harmony.Patch(AccessTools.Method(typeof(Hangar), "Awake"),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(AddHangar)));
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
            if (__instance.aircraft.Any(d => d && d.jsonKey == "MI28")) return;
            GameObject holder = null;
            try
            {
                var stock = __instance.aircraft.Single(d => d.jsonKey == "AttackHelo1");
                if (!Definition)
                {
                    holder = new GameObject("Mi-28N prefab library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab = Instantiate(stock.unitPrefab, holder.transform, false);
                    prefab.name = "MI28";
                    prefab.transform.localPosition = Vector3.zero;
                    prefab.transform.localRotation = Quaternion.identity;
                    var def = Instantiate(stock);
                    def.name = def.jsonKey = "MI28";
                    def.code = "Mi-28N";
                    def.WorkshopTag = def.unitName = "Mi-28N Havoc";
                    def.bogeyName = "Havoc";
                    def.description = "Tandem two-seat helicopter with a five-blade main rotor, a cross-shaped tail rotor, twin engines and semi-retractable tailwheel gear.";
                    def.length = 18.3f; def.width = 17.2f; def.height = 5.2f;
                    def.spawnOffset = new Vector3(0, Airframe.RootHeight, 0);
                    def.restRotation = Vector3.zero;
                    def.unitPrefab = prefab;
                    def.aircraftParameters = Instantiate(stock.aircraftParameters);
                    def.aircraftParameters.name = "MI28_Parameters";
                    def.aircraftParameters.aircraftName = def.unitName;
                    def.aircraftParameters.rankRequired = 0;
                    var aircraft = prefab.GetComponent<Aircraft>();
                    ((Unit)aircraft).definition = def;

                    var stockRef = stock.aircraftParameters.liveries.First().assetReference;
                    def.aircraftParameters.liveries = new List<AircraftParameters.Livery>
                    {
                        new AircraftParameters.Livery { name = "Field Grey", faction = null, assetReference = stockRef }
                    };
                    if (File.Exists(Path.Combine(DirectoryPath, "Mi28_paint_camo.png")))
                        def.aircraftParameters.liveries.Add(new AircraftParameters.Livery
                            { name = "Forest Camo", faction = null, assetReference = stockRef });

                    const int hash = unchecked((int)0x4D493238);
                    if (__instance.aircraft.Any(d => d.unitPrefab.GetComponent<NetworkIdentity>().PrefabHash == hash))
                        throw new InvalidDataException("Mi-28N prefab hash already registered.");
                    prefab.GetComponent<NetworkIdentity>().PrefabHash = hash;
                    var frame = new Airframe(aircraft);
                    frame.Build();
                    frame.panel.Install(def.aircraftParameters, holder);

                    // Project the stock pilot menu onto the four visible groups. Copy every
                    // list before changing it so the Chicane and other mods stay independent.
                    Loadout Project(Loadout source)
                    {
                        var result = Game035.Row(new List<WeaponMount>());
                        foreach (int index in Airframe.StockGroups)
                            result.mounts.Add(source != null && index < source.mounts.Count ? source.mounts[index] : Loadout.Mount.Empty);
                        result.DebugCopyRuntimeToInspector();
                        return result;
                    }
                    var standard = stock.aircraftParameters.StandardLoadouts
                        .Where(p => !p.disabled)
                        .Select(p => new StandardLoadout { Name = p.Name, FuelRatio = p.FuelRatio, loadout = Project(p.loadout) }).ToList();
                    // Some Chicane builds use the legacy list and populate the modern
                    // menu later. OnStartClient also indexes loadouts[1] unconditionally
                    // on a mission spawn with no saved selection. Keep that entry clean.
                    var legacy = new[] { stock.aircraftParameters.DefaultPlayerLoadout };
                    if (standard.Count == 0 && legacy != null)
                    {
                        int number = 1;
                        foreach (var row in legacy)
                        {
                            var menu = Project(row);
                            if (!menu.Weapons().Any(m => m)) continue;
                            standard.Add(new StandardLoadout { Name = "Standard " + number++, FuelRatio = .75f, loadout = menu });
                        }
                    }
                    if (standard.Count == 0)
                        standard.Add(new StandardLoadout { Name = "Ferry", FuelRatio = 1f, loadout = Project(null) });
                    standard.Insert(1,new StandardLoadout { Name = "Clean", FuelRatio = .65f, loadout = Project(null) });
                    Game035.Default(def.aircraftParameters, standard.Select(p => Game035.Row(new List<WeaponMount>(p.loadout.Weapons()))).ToList());

                    // Armory fills the three optional slots by name. Keep the legacy
                    // fallback list native-only even when this aircraft is loaded alone.
                    var fixedMount = aircraft.weaponManager.hardpointSets[0].weaponOptions
                        .FirstOrDefault(m => m && m.jsonKey == "turret_30mmHE_750");
                    if (fixedMount)
                        foreach (var name in new[] { "Havoc Mixed", "Havoc Pods", "Havoc Slate" })
                            standard.Add(new StandardLoadout {
                                Name = name, disabled = true, FuelRatio = .75f,
                                loadout = Game035.Row(new List<WeaponMount> { fixedMount, null, null, null })
                            });
                    def.aircraftParameters.StandardLoadouts = standard.ToArray();

                    Definition = def;
                    Donor = stock;
                }
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("MI28 0.3.0 registered. Five-blade main rotor, cross tail rotor and tandem cockpit.");
            }
            catch (Exception ex)
            {
                if (holder) Destroy(holder);
                Instance.Logger.LogError("MI28 registration failed: " + ex);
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
