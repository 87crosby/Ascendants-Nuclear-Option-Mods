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

namespace Mi26
{
    [BepInPlugin(Mi26Constants.Identity.PluginGuid, Mi26Constants.Identity.DisplayName, PluginVersion)]
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]      // loaded first: Mi26Cargo.ArmoryPresets waits for its operations
    public sealed class Plugin : BaseUnityPlugin
    {
        const string PluginVersion = "0.2.2";
        internal static Plugin Instance;
        internal static AircraftDefinition Definition;
        internal static AircraftDefinition Donor;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        internal static void Log(string line) => Instance?.Logger.LogInfo(line);

        // LOGFORMAT MI26_ERROR {"t","where","type","message","fatal"} through Logger.LogError.
        internal static void Error(string where, string type, string message, bool fatal = false)
        {
            string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " | ");
            var line = "MI26_ERROR {\"t\":" + Time.time.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                ",\"where\":\"" + Esc(where) + "\",\"type\":\"" + Esc(type) + "\",\"message\":\"" + Esc(message) +
                "\",\"fatal\":" + (fatal ? "true" : "false") + "}";
            if (Instance) Instance.Logger.LogError(line); else Debug.LogError(line);
        }
        internal static void Error(string where, Exception ex, bool fatal = false) => Error(where, ex.GetType().Name, ex.ToString(), fatal);

        void Awake()
        {
            Instance = this;
            var harmony = new Harmony(Mi26Constants.Identity.PluginGuid);
            Joints035.Install(harmony, "MI26");
            RotorExposure.Patch(harmony);
            Mi26DamageSystems.Patch(harmony);
            // Lazy encyclopedia initialization may occur while other content plugins start.
            // Prefix its actual indexing pass so all native lookups see the same definition.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Encyclopedia), "AfterLoad", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(Register)));
            // B2 fix 5 (RULINGS-SMOKE item 5 / C3): complex physics ends in rb.ResetCenterOfMass, which puts each body's CoM at
            // the volume centroid of its non-trigger colliders (the 8 blade boxes on RotorMast); simple physics (0.35) takes the
            // part origins as centres of mass, and once more at the end of the spawn (RecalcInertiaTensor). The postfixes pin
            // every body to the tooling ColliderCom (Mi26ComPin).
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetComplexPhysics"), postfix: new HarmonyMethod(typeof(Plugin), nameof(AfterComplexPhysics)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetSimplePhysics"), postfix: new HarmonyMethod(typeof(Plugin), nameof(AfterSimplePhysics)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), nameof(Aircraft.RecalcInertiaTensor)), postfix: new HarmonyMethod(typeof(Plugin), nameof(AfterSimplePhysics)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "SetLiveryKey"), postfix: new HarmonyMethod(typeof(Plugin), nameof(ApplyLiveryKey)));
            harmony.Patch(AccessTools.Method(typeof(LiveryBehaviour), "SetKey"), prefix: new HarmonyMethod(typeof(Plugin), nameof(InterceptLiveryBehaviour)));
            harmony.Patch(AccessTools.Method(typeof(Unit), "GetPrefabMass"), prefix: new HarmonyMethod(typeof(Plugin), nameof(PrefabMass)));
            // Fixed gear (DESIGN 6): private GearStateChanged(bool) covers SetGear(bool) (Aircraft.cs:1735), the air-start
            // calls in OnStartClient and the SyncVar hook (Aircraft.cs:1757-1759); SetGear(bool) keeps NetworkgearDeployed true.
            harmony.Patch(AccessTools.Method(typeof(Aircraft), "GearStateChanged", new[] { typeof(bool) }),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(KeepGearDown)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft), nameof(Aircraft.SetGear), new[] { typeof(bool) }),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(KeepGearDown)));
            // Fixed gear never needs "raise gear": pre-mark the voice as played (GearIndicator.cs:76-83).
            harmony.Patch(AccessTools.Method(typeof(GearIndicator), nameof(GearIndicator.Refresh)),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(MuteRaiseGear)));
            // 0.35: the default head-up display has its own copies of these gauges.
            harmony.Patch(AccessTools.Method(typeof(NuclearOption.PhysicalHUD.PhysicalGearIndicator), nameof(NuclearOption.PhysicalHUD.PhysicalGearIndicator.Refresh)),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(MuteRaiseGear)));
            // The donor's gauge warns below 260 rpm (its rotor: 280): the 132 rpm rotor would sound the alarm for the whole flight.
            harmony.Patch(AccessTools.Method(typeof(RPMGauge), nameof(RPMGauge.Initialize)), postfix: new HarmonyMethod(typeof(Plugin), nameof(ScaleRpmGauge)));
            harmony.Patch(AccessTools.Method(typeof(NuclearOption.PhysicalHUD.PhysicalRPMGauge), nameof(NuclearOption.PhysicalHUD.PhysicalRPMGauge.Initialize)),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(ScalePhysicalRpmGauge)));
            // L5b's [HarmonyPatch] classes (Mi26Hangar, Mi26LzGuard, ...) apply here; hangar availability lives in Mi26Hangar.cs.
            harmony.PatchAll(typeof(Plugin).Assembly);
        }

        internal static bool IsMi26(Unit unit) => Definition && unit && unit.definition == Definition;

        static void KeepGearDown(Aircraft __instance, ref bool __0)
        {
            if (IsMi26(__instance)) __0 = true;
        }

        static void MuteRaiseGear(Aircraft ___aircraft, ref bool ___raiseGearPlayed)
        {
            if (IsMi26(___aircraft)) ___raiseGearPlayed = true;
        }

        const float DonorRotorRpm = 280f;
        static void ScaleRpmGauge(Aircraft aircraft, ref float ___warningThreshold, ref float ___maxRPM) => ScaleRpm(aircraft, ref ___warningThreshold, ref ___maxRPM);
        static void ScalePhysicalRpmGauge(Aircraft aircraft, ref float ___rpmWarningThreshold, ref float ___maxRpm) => ScaleRpm(aircraft, ref ___rpmWarningThreshold, ref ___maxRpm);
        static void ScaleRpm(Aircraft aircraft, ref float warn, ref float max)
        {
            if (!IsMi26(aircraft)) return;
            float k = Mi26Constants.MainRotor.NominalRPM / DonorRotorRpm;
            warn *= k; max *= k;
        }

        static void Register(Encyclopedia __instance)
        {
            const string key = Mi26Constants.Identity.Key;
            if (__instance.aircraft.Any(d => d && d.jsonKey == key)) return;
            GameObject holder = null;
            try
            {
                var stock = __instance.aircraft.Single(d => d.jsonKey == Mi26Constants.Identity.Donor);
                if (!Definition)
                {
                    holder = new GameObject(Mi26Constants.Identity.DisplayName + " prefab library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab = Instantiate(stock.unitPrefab, holder.transform, false);
                    prefab.name = key;
                    prefab.transform.localPosition = Vector3.zero;
                    prefab.transform.localRotation = Quaternion.identity;
                    var def = Instantiate(stock);
                    def.name = def.jsonKey = key;
                    def.code = Mi26Constants.Identity.Code;
                    def.WorkshopTag = def.unitName = Mi26Constants.Identity.UnitName;
                    def.bogeyName = Mi26Constants.Identity.BogeyName;
                    def.description = Description;
                    def.length = Mi26Constants.Dimensions.Definition.Length;
                    def.width = Mi26Constants.Dimensions.Definition.Width;
                    def.height = Mi26Constants.Dimensions.Definition.Height;
                    def.spawnOffset = Mi26Constants.Frame.SpawnOffset;   // Unity order (x, up, forward); y = RootHeight
                    def.restRotation = new Vector3(Mi26Constants.Frame.RestRotationXDeg, 0f, 0f);
                    def.unitPrefab = prefab;
                    def.aircraftParameters = Instantiate(stock.aircraftParameters);
                    def.aircraftParameters.name = key + "_Parameters";
                    def.aircraftParameters.aircraftName = def.unitName;
                    def.aircraftParameters.rankRequired = 0;
                    Airframe.ConfigureStatusDisplay(def.aircraftParameters, holder);
                    var aircraft = prefab.GetComponent<Aircraft>();
                    ((Unit)aircraft).definition = def;

                    // Liveries: VKS grey (default) + T2V digital camo (art.liveries); textures are applied by DamageVisualSync.
                    var stockRef = stock.aircraftParameters.liveries.First().assetReference;
                    def.aircraftParameters.liveries = Mi26Constants.Art.Liveries
                        .OrderBy(l => l.Index)
                        .Select(l => new AircraftParameters.Livery { name = l.Name, faction = null, assetReference = stockRef })
                        .ToList();

                    int hash = unchecked((int)Convert.ToUInt32(Mi26Constants.Identity.PrefabHash, 16));
                    if (__instance.aircraft.Any(d => d.unitPrefab.GetComponent<NetworkIdentity>().PrefabHash == hash))
                        throw new InvalidDataException("Mi-26 prefab hash already registered.");
                    prefab.GetComponent<NetworkIdentity>().PrefabHash = hash;
                    new Airframe(aircraft).Build(__instance);

                    // Cargo presets and fallbacks come from airframe.json cargo (L5b, Mi26Cargo.cs).
                    // Safe empty defaults first: the donor's 4-slot weapon loadouts must never reach the 6 cargo sets.
                    def.aircraftParameters.StandardLoadouts = Array.Empty<StandardLoadout>();
                    Game035.Default(def.aircraftParameters, new List<Loadout> { Game035.Row(new List<WeaponMount>()) });
                    try { Mi26Cargo.BuildLoadouts(def, aircraft); }
                    catch (Exception ex) { Error("Mi26Cargo.BuildLoadouts", ex); }

                    Definition = def;
                    Donor = stock;
                }
                __instance.aircraft.Add(Definition);
                Log("MI26 " + PluginVersion + " registered (contract " + Mi26Constants.ContractVersion + ", airframe " +
                    Mi26Constants.AirframeSha256.Substring(0, 8) + "): " + Mi26Constants.Parts.Length + " parts, " +
                    Mi26Constants.MainRotor.Blades + "-blade main rotor, " + Mi26Constants.TailRotor.Blades + "-blade tail rotor, fixed gear, " +
                    Mi26Constants.Art.Liveries.Length + " liveries.");
            }
            catch (Exception ex)
            {
                if (holder) Destroy(holder);
                Error("Plugin.Register", ex, true);
            }
        }

        static string Description =>
            "Russian heavy-lift transport helicopter (" + Mi26Constants.Engines.Type + " x" + Mi26Constants.Engines.Count +
            ", " + Mi26Constants.MainRotor.Blades + "-blade main rotor). Rear ramp and clamshell doors, payload up to " +
            (Mi26Constants.Mass.PayloadMax / 1000) + " t; T2 glass cockpit. Real height to rotor hub top " +
            Mi26Constants.Dimensions.Real.HeightToHubTop.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " m.";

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

        static void AfterComplexPhysics(Aircraft __instance)
        {
            if (!IsMi26(__instance)) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { __instance.GetComponent<HullContacts>()?.Bind(); }
            catch (Exception ex) { Error("HullContacts.Bind", ex); }
            Mi26ComPin.Apply(__instance, "complex");
            SpawnCost.Log("complexPhysics", sw, __instance);   // RULINGS-F5 F5-8
        }

        static void AfterSimplePhysics(Aircraft __instance)
        {
            if (IsMi26(__instance)) Mi26ComPin.Apply(__instance, "simple");
        }

        // LOGFORMAT attribution (B2 fix 15): who = "player" for the local aircraft (GameManager.IsLocalAircraft), else "ai".
        internal static string Who(Unit unit) => unit is Aircraft ac && GameManager.IsLocalAircraft(ac) ? "player" : "ai";
        internal static string UnitId(Unit unit) => unit ? unit.persistentID.ToString().Replace("\\", "\\\\").Replace("\"", "\\\"") : "";
        internal static string WhoFields(Unit unit) => "\"who\":\"" + Who(unit) + "\",\"unitId\":\"" + UnitId(unit) + "\"";

        static bool PrefabMass(Unit __instance, ref float __result)
        {
            if (!Definition || __instance.gameObject != Definition.unitPrefab) return true;
            __result = __instance.GetComponentsInChildren<UnitPart>(true).Sum(part => part.GetMass());
            return false;
        }
    }

    internal static class Fields
    {
        internal static T Get<T>(object obj, string name) => (T)Field(obj, name).GetValue(obj);
        internal static void Set(object obj, string name, object value) => Field(obj, name).SetValue(obj, value);
        // Misses are collected for the SELFTEST "fields" line instead of throwing.
        internal static readonly List<string> Misses = new List<string>();
        internal static bool TrySet(object obj, string name, object value)
        {
            var f = obj == null ? null : AccessTools.Field(obj.GetType(), name);
            if (f == null) { Misses.Add((obj == null ? "null" : obj.GetType().Name) + "." + name); return false; }
            f.SetValue(obj, value);
            return true;
        }
        static FieldInfo Field(object obj, string name) => AccessTools.Field(obj.GetType(), name) ??
            throw new MissingFieldException(obj.GetType().Name, name);
    }

    // BEGIN ComPinMath - pure maths, no engine calls; compiled and run by the offline test A:\Mi26-work\dotnet\L5a\test.
    internal static class ComPinMath
    {
        // airframe.json art frame (X starboard, Y forward, Z up) <-> aircraft-root local Unity frame (x, up, forward).
        internal static Vector3 ArtToRootLocal(Vector3 art) => new Vector3(art.x, art.z - Mi26Constants.Frame.RootHeight, art.y);
        internal static Vector3 RootLocalToArt(Vector3 local) => new Vector3(local.x, local.z, local.y + Mi26Constants.Frame.RootHeight);

        // CG gate (RULINGS-SMOKE item 5): |measured - predicted| <= mass.comPin.toleranceMm in the rb frame, at rest.
        internal static float ToleranceMm => (float)Mi26Constants.Mass.ComPin.ToleranceMm;
        internal const float RestSpeed = 0.5f;   // RULINGS-SMOKE item 5 "at rest (speed < 0.5 m/s)"

        internal static int Row(string artName)
        {
            for (int i = 0; i < Mi26Constants.Parts.Length; i++)
                if (Mi26Constants.Parts[i].Name == artName) return i;
            return -1;
        }

        // Mass-weighted mean of points; false when the positive mass sum is zero (nothing to pin).
        internal static bool Weighted(IList<Vector3> points, IList<float> kg, out Vector3 mean, out float total)
        {
            mean = Vector3.zero;
            total = 0f;
            double x = 0, y = 0, z = 0;
            for (int i = 0; i < points.Count; i++)
            {
                float m = kg[i];
                if (!(m > 0f)) continue;
                x += (double)points[i].x * m; y += (double)points[i].y * m; z += (double)points[i].z * m;
                total += m;
            }
            if (!(total > 0f)) return false;
            mean = new Vector3((float)(x / total), (float)(y / total), (float)(z / total));
            return true;
        }

        // Whole-aircraft tooling prediction in the art frame = mass-weighted Part.ColliderCom (simple physics pin, MI26_CG).
        internal static bool Predict(IList<string> artNames, IList<float> kg, out Vector3 art, out int unmatched)
        {
            var pts = new List<Vector3>();
            var ms = new List<float>();
            unmatched = 0;
            for (int i = 0; i < artNames.Count; i++)
            {
                int r = Row(artNames[i]);
                if (r < 0) { unmatched++; continue; }
                pts.Add(Mi26Constants.Parts[r].ColliderCom);
                ms.Add(kg[i]);
            }
            return Weighted(pts, ms, out art, out _);
        }
    }
    // END ComPinMath

    // B2 fix 5: tooling CoM of every contract part in that part's own frame, captured on the prefab by Airframe.Build after
    // every part and the mast are placed. Instantiate copies it with the prefab, so the pin never depends on the live pose of
    // a hinged (Ramp, clamshell) or flexed part. Bodies: complex physics = one rb per part (AeroPart.CreateRB), simple
    // physics = every part merged into the root rb (AeroPart.MergeWithParent) -> whole-aircraft prediction.
    public sealed class Mi26ComPin : MonoBehaviour
    {
        public UnitPart[] parts = Array.Empty<UnitPart>();
        public string[] artNames = Array.Empty<string>();
        public Vector3[] localCom = Array.Empty<Vector3>();
        internal string mode;
        internal int bodies;
        internal float maxShiftMm;
        internal string worstBody;
        static readonly HashSet<string> Logged = new HashSet<string>();

        // Expected rb-local CoM per live body: parts grouped by rigidbody, each at its tooling CoM, weighted by part mass.
        internal Dictionary<Rigidbody, Vector3> Expected(Aircraft ac)
        {
            var groups = new Dictionary<Rigidbody, (List<Vector3> pts, List<float> kg)>();
            for (int i = 0; i < parts.Length; i++)
            {
                var p = parts[i];
                if (!p || p.IsDetached()) continue;
                var rb = p.rb ? p.rb : ac.rb;
                if (!rb) continue;
                if (!groups.TryGetValue(rb, out var g)) groups[rb] = g = (new List<Vector3>(), new List<float>());
                g.pts.Add(p.transform.TransformPoint(localCom[i]));
                g.kg.Add(p.mass);
            }
            var result = new Dictionary<Rigidbody, Vector3>();
            foreach (var kv in groups)
                if (ComPinMath.Weighted(kv.Value.pts, kv.Value.kg, out var world, out _))
                    result[kv.Key] = kv.Key.transform.InverseTransformPoint(world);
            return result;
        }

        // The game's merged tensor (PartMerger.CalculateMergedProperties) with the tooling CoMs instead of the part origins.
        void PinTensor(Rigidbody rb, Vector3 com)
        {
            var sum = Vector3.zero;
            for (int i = 0; i < parts.Length; i++)
            {
                var p = parts[i];
                if (!p || p.IsDetached() || !(p.mass > 0f) || (p.rb && p.rb != rb)) continue;
                float r = p.GetAverageRadius();
                var d = rb.transform.InverseTransformPoint(p.transform.TransformPoint(localCom[i])) - com;
                sum += .4f * p.mass * r * r * Vector3.one + p.mass * new Vector3(d.y * d.y + d.z * d.z, d.x * d.x + d.z * d.z, d.x * d.x + d.y * d.y);
            }
            if (!(sum.x > 0f && sum.y > 0f && sum.z > 0f)) return;
            rb.inertiaTensor = sum;
            rb.inertiaTensorRotation = Quaternion.identity;
        }

        internal static void Apply(Aircraft ac, string physics)
        {
            try
            {
                var pin = ac ? ac.GetComponent<Mi26ComPin>() : null;
                if (!pin || pin.parts.Length == 0)
                {
                    Plugin.Error("Mi26ComPin.Apply", "Missing", "no Mi26ComPin data on " + (ac ? ac.name : "null") + "; CoM left at the collider centroid");
                    return;
                }
                float worst = 0f;
                string worstName = "";
                var expected = pin.Expected(ac);
                foreach (var kv in expected)
                {
                    float shift = (kv.Key.centerOfMass - kv.Value).magnitude * 1000f;
                    kv.Key.centerOfMass = kv.Value;
                    if (physics == "simple" && kv.Key == ac.rb) pin.PinTensor(kv.Key, kv.Value);
                    if (shift >= worst) { worst = shift; worstName = kv.Key.name; }
                }
                pin.mode = physics;
                pin.bodies = expected.Count;
                pin.maxShiftMm = worst;
                pin.worstBody = worstName;
                // LOGFORMAT MI26_COMPIN once per aircraft and physics mode (CheckPhysicsLod may toggle often).
                // F1 F-LOG (D-FLT-DIFF section 3): plus each body's rb.inertiaTensor / inertiaTensorRotation and the whole-aircraft
                // inertia about the CG (parallel-axis sum) in art axes, read after the pin; logging only, nothing is written.
                if (Logged.Add(ac.GetInstanceID() + "/" + physics))
                    Plugin.Log("MI26_COMPIN {\"t\":" + Num(Time.time) + "," + Plugin.WhoFields(ac) + ",\"physics\":\"" + physics +
                        "\",\"bodies\":" + expected.Count + ",\"maxShiftMm\":" + Num(worst) + ",\"worstBody\":\"" + worstName + "\"" +
                        InertiaFields(ac, expected.Keys) + "}");
            }
            catch (Exception ex) { Plugin.Error("Mi26ComPin.Apply " + physics + " who=" + Plugin.Who(ac) + " unitId=" + Plugin.UnitId(ac), ex); }
        }

        // ",\"inertia\":[per body],\"aircraftInertia\":{...}" or ",\"inertiaError\":\"...\"" (never throws into Apply).
        // Bodies are taken in the root rb frame (as MI26_CG, frame "rb"); principal axes = rb.rotation * inertiaTensorRotation.
        static string InertiaFields(Aircraft ac, IEnumerable<Rigidbody> keys)
        {
            try
            {
                var root = ac ? ac.rb : null;
                if (!root) return ",\"inertiaError\":\"no root rb\"";
                var inv = Quaternion.Inverse(root.rotation);
                var bodies = keys.Where(b => b).ToArray();
                var kg = new List<float>();
                var com = new List<Vector3>();
                var principal = new List<Vector3>();
                var axes = new List<Vector3[]>();
                var rows = new List<string>();
                foreach (var b in bodies)
                {
                    var tensor = b.inertiaTensor;
                    var rot = b.inertiaTensorRotation;
                    var toRoot = inv * b.rotation * rot;
                    kg.Add(b.mass);
                    com.Add(inv * (b.worldCenterOfMass - root.position));
                    principal.Add(tensor);
                    axes.Add(new[] { toRoot * Vector3.right, toRoot * Vector3.up, toRoot * Vector3.forward });
                    rows.Add("{\"body\":\"" + Esc(b.name) + "\",\"kg\":" + J(b.mass) + ",\"I\":[" + J(tensor.x) + "," + J(tensor.y) + "," +
                        J(tensor.z) + "],\"rot\":[" + Q(rot.x) + "," + Q(rot.y) + "," + Q(rot.z) + "," + Q(rot.w) + "]}");
                }
                if (!InertiaMath.AboutCg(kg, com, principal, axes, out var cgLocal, out var mass, out var own, out var shift))
                    return ",\"inertia\":[" + string.Join(",", rows) + "],\"inertiaError\":\"no positive body mass\"";
                var total = InertiaMath.ToArt(InertiaMath.Add(own, shift));
                var ownArt = InertiaMath.ToArt(own);
                var shiftArt = InertiaMath.ToArt(shift);
                string D(double[,] m) => "[" + J(m[0, 0]) + "," + J(m[1, 1]) + "," + J(m[2, 2]) + "]";
                var cgArt = ComPinMath.RootLocalToArt(cgLocal);
                return ",\"inertia\":[" + string.Join(",", rows) + "],\"aircraftInertia\":{\"frame\":\"art\",\"about\":\"cg\"" +
                    ",\"massKg\":" + J(mass) + ",\"cgArt\":[" + J(cgArt.x) + "," + J(cgArt.y) + "," + J(cgArt.z) + "]" +
                    ",\"Ixx\":" + J(total[0, 0]) + ",\"Iyy\":" + J(total[1, 1]) + ",\"Izz\":" + J(total[2, 2]) +
                    ",\"Ixy\":" + J(total[0, 1]) + ",\"Ixz\":" + J(total[0, 2]) + ",\"Iyz\":" + J(total[1, 2]) +
                    ",\"pitch\":" + J(total[0, 0]) + ",\"roll\":" + J(total[1, 1]) + ",\"yaw\":" + J(total[2, 2]) +
                    ",\"ownDiag\":" + D(ownArt) + ",\"shiftDiag\":" + D(shiftArt) + "}";
            }
            catch (Exception ex) { return ",\"inertiaError\":\"" + Esc(ex.GetType().Name + ": " + ex.Message) + "\""; }
        }

        static string Num(float v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        static string J(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "null" : v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        static string Q(float v) => float.IsNaN(v) || float.IsInfinity(v) ? "null" : v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
        static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    // BEGIN InertiaMath - pure maths on Vector3 values (no engine calls); offline test A:\Mi26-work\f1\core\inertia_check.py.
    // Whole-aircraft inertia about the common CG in one frame (the root rb frame, Unity order x, up, forward):
    // I_cg = sum_i R_i diag(principal_i) R_i^T + sum_i m_i (|d_i|^2 E - d_i d_i^T), d_i = com_i - cg (parallel-axis theorem).
    internal static class InertiaMath
    {
        internal static bool AboutCg(IList<float> kg, IList<Vector3> com, IList<Vector3> principal, IList<Vector3[]> axes,
            out Vector3 cg, out double mass, out double[,] own, out double[,] shift)
        {
            own = new double[3, 3];
            shift = new double[3, 3];
            cg = Vector3.zero;
            mass = 0;
            double cx = 0, cy = 0, cz = 0;
            for (int i = 0; i < kg.Count; i++)
            {
                if (!(kg[i] > 0f)) continue;
                cx += (double)com[i].x * kg[i]; cy += (double)com[i].y * kg[i]; cz += (double)com[i].z * kg[i];
                mass += kg[i];
            }
            if (!(mass > 0)) return false;
            var c = new[] { cx / mass, cy / mass, cz / mass };
            cg = new Vector3((float)c[0], (float)c[1], (float)c[2]);
            for (int i = 0; i < kg.Count; i++)
            {
                if (!(kg[i] > 0f)) continue;
                var p = new[] { (double)principal[i].x, principal[i].y, principal[i].z };
                for (int k = 0; k < 3; k++)
                {
                    var a = new[] { (double)axes[i][k].x, axes[i][k].y, axes[i][k].z };
                    for (int r = 0; r < 3; r++)
                        for (int s = 0; s < 3; s++)
                            own[r, s] += p[k] * a[r] * a[s];
                }
                var d = new[] { com[i].x - c[0], com[i].y - c[1], com[i].z - c[2] };
                double d2 = d[0] * d[0] + d[1] * d[1] + d[2] * d[2];
                for (int r = 0; r < 3; r++)
                    for (int s = 0; s < 3; s++)
                        shift[r, s] += kg[i] * ((r == s ? d2 : 0) - d[r] * d[s]);
            }
            return true;
        }

        internal static double[,] Add(double[,] a, double[,] b)
        {
            var m = new double[3, 3];
            for (int r = 0; r < 3; r++)
                for (int s = 0; s < 3; s++)
                    m[r, s] = a[r, s] + b[r, s];
            return m;
        }

        // Unity root-local (x, up, forward) -> airframe.json art axes (X starboard = pitch axis, Y forward = roll axis,
        // Z up = yaw axis), the same axis map as ComPinMath.RootLocalToArt.
        static readonly int[] ArtAxis = { 0, 2, 1 };
        internal static double[,] ToArt(double[,] local)
        {
            var m = new double[3, 3];
            for (int r = 0; r < 3; r++)
                for (int s = 0; s < 3; s++)
                    m[r, s] = local[ArtAxis[r], ArtAxis[s]];
            return m;
        }
    }
    // END InertiaMath
}
