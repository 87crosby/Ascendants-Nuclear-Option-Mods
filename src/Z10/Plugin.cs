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

namespace Z10
{
    // Both are optional. Loading after them lets the weapon menus see their mounts (StoreCatalog).
    [BepInPlugin("local.z10.aircraft", "Z-10", "0.1.2")]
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
            var harmony = new Harmony("local.z10.aircraft");
            RotorExposure.Patch(harmony);
            Z10DamageSystems.Patch(harmony);
            FixedGear.Patch(harmony);
            StoreFit.Patch(harmony);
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
            harmony.Patch(AccessTools.Method(typeof(Hangar), "Awake"),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(AddHangar)));
            StoreCatalog.Hook(harmony, Logger, () => Definition);
        }

        static void RefreshMass(Aircraft __instance)
        {
            if (Definition && __instance && __instance.definition == Definition)
                __instance.GetComponent<MassDistribution>()?.Apply();
        }

        static void Register(Encyclopedia __instance)
        {
            if (__instance.aircraft.Any(d => d && d.jsonKey == "Z10")) return;
            GameObject holder = null;
            try
            {
                // Other content mods add their entries to the same list. A broken one of theirs must not stop this aircraft.
                var stock = __instance.aircraft.FirstOrDefault(d => d && d.jsonKey == "AttackHelo1" && d.unitPrefab);
                if (!stock) throw new InvalidDataException("AttackHelo1 is not in the encyclopedia.");
                if (!Definition)
                {
                    holder = new GameObject("Z-10 prefab library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab = Instantiate(stock.unitPrefab, holder.transform, false);
                    prefab.name = "Z10";
                    prefab.transform.localPosition = Vector3.zero;
                    prefab.transform.localRotation = Quaternion.identity;
                    var def = Instantiate(stock);
                    def.name = def.jsonKey = "Z10";
                    def.code = "Z-10";
                    def.WorkshopTag = def.unitName = "Z-10 Thunderbolt";
                    def.bogeyName = "Thunderbolt";
                    def.description = "Tandem two-seat attack helicopter with the pilot in the rear seat, a five-blade main rotor, a " +
                        "four-blade scissor tail rotor on the starboard side and twin turboshafts. Fixed tailwheel landing gear: the gear " +
                        "control only arms and safes the pylon weapons. A 30 mm chin gun and four wing pylons carry guided missiles, rockets " +
                        "and air-to-air missiles.";
                    def.length = Dims.Length; def.height = Dims.Height;
                    // Over the rotor disc, as for the other helicopters: the encyclopedia prints it and four cameras frame by it.
                    def.width = 2f * Dims.MainRadius;
                    def.mass = Dims.Mass_dry;
                    def.value = 26f;
                    // Between the two stock helicopters in size, no stealth shaping.
                    def.radarSize = .03f;
                    def.visibleRange = 1900f;
                    def.mapIconSize = 1.2f;
                    // Wheels on the ground, tail down. The z part centres rotor disc and tail over the spawn point.
                    def.spawnOffset = new Vector3(0f, FixedGear.RestHeight,
                        .5f * (Mathf.Abs(Dims.TailHub.z) + Dims.TailRadius - Dims.MainRadius));
                    def.restRotation = new Vector3(-FixedGear.RestPitch, 0f, 0f);
                    def.aircraftInfo.emptyWeight = Dims.Mass_dry;
                    def.aircraftInfo.maxWeight = Dims.Mass_max;
                    def.aircraftInfo.maxSpeed = 300f;
                    def.aircraftInfo.stallSpeed = 0f;
                    def.aircraftInfo.maneuverability = 4f;
                    def.unitPrefab = prefab;
                    def.aircraftParameters = Instantiate(stock.aircraftParameters);
                    def.aircraftParameters.name = "Z10_Parameters";
                    def.aircraftParameters.aircraftName = def.unitName;
                    def.aircraftParameters.rankRequired = 0;
                    def.aircraftParameters.maxSpeed = 92f;
                    var aircraft = prefab.GetComponent<Aircraft>();
                    ((Unit)aircraft).definition = def;

                    // The skin code paints both schemes itself. The stock reference only satisfies the native livery menu.
                    var stockRef = stock.aircraftParameters.liveries.First().assetReference;
                    AircraftParameters.Livery Scheme(string name) =>
                        new AircraftParameters.Livery { name = name, faction = null, assetReference = stockRef };
                    def.aircraftParameters.liveries = new List<AircraftParameters.Livery>
                        { Scheme("PLA Woodland"), Scheme("PLA Dark Green") };
                    var icon = MapIcon();
                    if (icon) def.mapIcon = icon;

                    const int hash = unchecked((int)0x5A313041);
                    if (__instance.aircraft.Any(d => HasHash(d, hash)))
                        throw new InvalidDataException("Z-10 prefab hash already registered.");
                    prefab.GetComponent<NetworkIdentity>().PrefabHash = hash;
                    var frame = new Airframe(aircraft);
                    frame.Build();
                    frame.panel.Install(def.aircraftParameters, holder);

                    // Native menus and presets now, the Armory ones after all content mods have registered.
                    StoreCatalog.Native(__instance, def);

                    Definition = def;
                    Donor = stock;
                }
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("Z10 0.1.2 registered. Fixed gear, four pylons, own map icon " + (Definition.mapIcon != Donor.mapIcon ? "loaded." : "missing."));
            }
            catch (Exception ex)
            {
                if (holder) Destroy(holder);
                Instance.Logger.LogError("Z10 registration failed: " + ex);
            }
        }

        static bool HasHash(AircraftDefinition d, int hash) =>
            d && d.unitPrefab && d.unitPrefab.TryGetComponent<NetworkIdentity>(out var identity) && identity.PrefabHash == hash;

        // White planform with coverage in alpha, nose up. Every map consumer stretches the full square.
        static Sprite MapIcon()
        {
            var file = Path.Combine(DirectoryPath, "Z10_icon.png");
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null || !File.Exists(file)) return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, false)
                { name = "Z10_mapIcon", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(file), true))
            {
                Destroy(texture);
                return null;
            }
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f, 0,
                SpriteMeshType.FullRect);
            sprite.name = texture.name;
            return sprite;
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
            foreach (var part in __instance.partLookup)
                if (part is AeroPart aero && aero.rb && aero.Joints != null && aero.Joints.Length > 0)
                    aero.rb.solverIterations = JointTable.SolverIterations;
            __instance.GetComponent<HullContacts>()?.Bind();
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
