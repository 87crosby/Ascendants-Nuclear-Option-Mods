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

namespace Ka52
{
    [BepInPlugin("local.ka52.aircraft", "Ka-52", "0.5.2")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition;
        internal static AircraftDefinition Donor;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);

        void Awake()
        {
            Instance = this;
            var harmony = new Harmony("local.ka52.aircraft");
            Joints035.Install(harmony, "KA52");
            RotorExposure.Patch(harmony);
            Ka52DamageSystems.Patch(harmony);
            // Lazy encyclopedia initialization may occur while other content plugins start.
            // Prefix its actual indexing pass so all native lookups see the same definition.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(Register)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetComplexPhysics"), postfix: new HarmonyMethod(typeof(Plugin), nameof(RefreshContacts)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetLiveryKey"), postfix: new HarmonyMethod(typeof(Plugin), nameof(ApplyLiveryKey)));
            harmony.Patch(AccessTools.Method(typeof(LiveryBehaviour), "SetKey"), prefix: new HarmonyMethod(typeof(Plugin), nameof(InterceptLiveryBehaviour)));
            harmony.Patch(AccessTools.Method(typeof(Unit), "GetPrefabMass"), prefix: new HarmonyMethod(typeof(Plugin), nameof(PrefabMass)));
            harmony.Patch(AccessTools.Method(typeof(Hangar), "Awake"),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(AddHangar)));
        }

        static void Register(Encyclopedia __instance)
        {
            if (__instance.aircraft.Any(d => d && d.jsonKey == "KA52")) return;
            GameObject holder = null;
            try
            {
                var stock = __instance.aircraft.Single(d => d.jsonKey == "AttackHelo1");
                if (!Definition)
                {
                    holder = new GameObject("Ka-52 prefab library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab = Instantiate(stock.unitPrefab, holder.transform, false);
                    prefab.name = "KA52";
                    prefab.transform.localPosition = Vector3.zero;
                    prefab.transform.localRotation = Quaternion.identity;
                    var def = Instantiate(stock);
                    def.name = def.jsonKey = "KA52";
                    def.code = "Ka-52";
                    def.WorkshopTag = def.unitName = "Ka-52 Alligator";
                    def.bogeyName = "Alligator";
                    def.description = "Russian side-by-side coaxial attack helicopter armed with a starboard 30mm 2A42 autocannon and six underwing hardpoints for Vikhr-1 ATGMs, B-8V20-A S-8 rocket pods, and Igla-V air-to-air missiles.";
                    def.length = 14.2f; def.width = 14.5f; def.height = 4.95f;
                    def.spawnOffset = new Vector3(0, Airframe.RootHeight, 0);
                    def.restRotation = Vector3.zero;
                    def.unitPrefab = prefab;
                    def.aircraftParameters = Instantiate(stock.aircraftParameters);
                    def.aircraftParameters.name = "KA52_Parameters";
                    def.aircraftParameters.aircraftName = def.unitName;
                    def.aircraftParameters.rankRequired = 0;
                    var aircraft = prefab.GetComponent<Aircraft>();
                    ((Unit)aircraft).definition = def;

                    // Register both liveries (VKS matte dark slate grey & Russian two-tone green camo)
                    var stockRef = stock.aircraftParameters.liveries.First().assetReference;
                    def.aircraftParameters.liveries = new List<AircraftParameters.Livery>
                    {
                        new AircraftParameters.Livery { name = "VKS Field Grey", faction = null, assetReference = stockRef },
                        new AircraftParameters.Livery { name = "VKS Green Camo", faction = null, assetReference = stockRef },
                    };

                    const int hash = unchecked((int)0x9C53B1DF);
                    if (__instance.aircraft.Any(d => d.unitPrefab.GetComponent<NetworkIdentity>().PrefabHash == hash))
                        throw new InvalidDataException("Ka-52 prefab hash already registered.");
                    prefab.GetComponent<NetworkIdentity>().PrefabHash = hash;
                    var frame = new Airframe(aircraft);
                    frame.Build(__instance);
                    frame.panel.Install(def.aircraftParameters, holder);
                    // The native purchase flow reads these lists from the template
                    // before it instantiates the player's aircraft.
                    foreach (var station in aircraft.weaponManager.hardpointSets)
                        station.precludingHardpointSets ??= new List<byte>();

                    // Build StandardLoadouts & fallbacks matching Armory 1.11.0 table contract.
                    // Presets 0..3 ship disabled with Armory slots empty; Armory.Runtime populates & enables them.
                    // Preset 4 ("Anti-Armor (Stock)") ships enabled with native stores and is hidden by Armory once Tank Hunter is restored.
                    var mountMap = __instance.weaponMounts
                        .Where(m => m && !string.IsNullOrEmpty(m.jsonKey))
                        .GroupBy(m => m.jsonKey, StringComparer.Ordinal)
                        .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                    WeaponMount M(string key) => string.IsNullOrEmpty(key) ? null : (mountMap.TryGetValue(key, out var m) ? m : null);
                    Loadout MakeLoadout(string s0, string s1, string s2, string s3) =>
                        Game035.Row(new List<WeaponMount> { M(s0), M(s1), M(s2), M(s3) });

                    var stockCombat = MakeLoadout("turret_30mmHE_750", "RocketPod1_triple", "AGM2_6Pod", "IRMS1_double");
                    var clean = MakeLoadout(null, null, null, null);
                    def.aircraftParameters.StandardLoadouts = new[]
                    {
                        new StandardLoadout { Name = "Tank Hunter",        FuelRatio = .80f, disabled = true,  loadout = MakeLoadout("turret_30mmHE_750", null, null, null) },
                        new StandardLoadout { Name = "Heavy Anti-Armor",   FuelRatio = .75f, disabled = true,  loadout = MakeLoadout("turret_30mmHE_750", null, null, null) },
                        new StandardLoadout { Name = "Close Air Support",  FuelRatio = .85f, disabled = true,  loadout = MakeLoadout("turret_30mmHE_750", null, null, null) },
                        new StandardLoadout { Name = "Multi-Role Strike",  FuelRatio = .75f, disabled = true,  loadout = MakeLoadout("turret_30mmHE_750", "AGM_heavyx2", null, null) },
                        new StandardLoadout { Name = "Anti-Armor (Stock)", FuelRatio = .80f, disabled = false, loadout = stockCombat },
                        new StandardLoadout { Name = "Clean",              FuelRatio = .65f, disabled = false, loadout = clean },
                    };
                    // Fallback slot 0: combat default (overwritten by Armory with Tank Hunter); slot 1: clean spawn fallback.
                    Game035.Default(def.aircraftParameters, new List<Loadout>
                    {
                        MakeLoadout("turret_30mmHE_750", "RocketPod1_triple", "AGM2_6Pod", "IRMS1_double"),
                        MakeLoadout(null, null, null, null),
                    });

                    Definition = def;
                    Donor = stock;
                }
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("KA52 0.5.2 registered with retractable gear, coaxial rotors and two liveries.");
            }
            catch (Exception ex)
            {
                if (holder) Destroy(holder);
                Instance.Logger.LogError("KA52 registration failed: " + ex);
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
