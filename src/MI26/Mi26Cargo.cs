using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.ConvertVersions;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mi26
{
    // Every airframe.json read of the cargo/availability lane goes through this adapter, so a generator naming
    // difference is fixed in one place. No contract numbers live in the .cs files (G4): they come from Mi26Constants.
    internal static class CargoContract
    {
        internal static string Key => Mi26Constants.Identity.Key;
        internal static string Donor => Mi26Constants.Identity.Donor;
        internal static float RootHeight => Mi26Constants.Frame.RootHeight;
        // art (x starboard, y forward, z up) -> aircraft-root local Unity (airframe.json artFrame.unityMap/local).
        internal static Vector3 Local(Vector3 art) => new Vector3(art.x, art.z - RootHeight, art.y);
        internal static Vector3 Art(Vector3 local) => new Vector3(local.x, local.z, local.y + RootHeight);

        // Parts (names are native/runtime keys, not numbers).
        internal static string HardpointPart => Mi26Constants.Cargo.HardpointPart;
        internal static string RampPart => Mi26Constants.Cargo.Ramp.Part;
        internal static string RampAttachedPart => Mi26Constants.Cargo.Ramp.CargoRamp.AttachedPart;
        internal static string RampLatchPart => Mi26Constants.Cargo.Ramp.CargoRamp.LatchPart;
        internal static string RampLatchPartFallback => Mi26Constants.Cargo.Ramp.CargoRamp.LatchPartFallback;
        internal const string TailSkidPart = "TailSkid";           // parts[] name of the retractable skid (part.retractable)
        internal static string GuardName => Mi26Constants.Cargo.GroundUnloadGuard.Name;

        // Ramp (CargoRamp fields, DESIGN 8.1).
        internal static Vector3 RampHingeArt => Mi26Constants.Cargo.Ramp.Hinge;
        internal static float RampLength => Mi26Constants.Cargo.Ramp.Length;
        internal static float RampClosedInclinationDeg => Mi26Constants.Cargo.Ramp.ClosedInclinationDeg;
        internal static float RampOpenToeZ => Mi26Constants.Cargo.Ramp.OpenToeZ;
        internal static float RampHingeAngle => Mi26Constants.Cargo.Ramp.CargoRamp.HingeAngle;
        internal static float RampOpenSpeed => Mi26Constants.Cargo.Ramp.CargoRamp.OpenSpeed;
        internal static float RampCloseSpeed => Mi26Constants.Cargo.Ramp.CargoRamp.CloseSpeed;
        internal static float RampHingeSpring => Mi26Constants.Cargo.Ramp.CargoRamp.HingeSpring;
        internal static float RampHingeDamp => Mi26Constants.Cargo.Ramp.CargoRamp.HingeDamp;
        internal static float RampHingeStrength => Mi26Constants.Cargo.Ramp.CargoRamp.HingeStrength;
        internal static Vector3 RampLatchArt => Mi26Constants.Cargo.Ramp.CargoRamp.RampLatch;
        internal static Vector3 FuselageLatchArt => Mi26Constants.Cargo.Ramp.CargoRamp.FuselageLatch;
        // rampSurfaceNormal: aircraft-forward pitched DOWN by (90 - closed incline) = 52 deg (airframe.json cargo.ramp.cargoRamp).
        internal static float RampNormalPitchDownDeg => 90f - RampClosedInclinationDeg;
        // Lost-ramp stand-in exit door (cargo.ramp.lostRampExit, design.5; F1-FIXLIST item 4) and the door drive stall
        // guard (cargo.doorStallGuard, item 3).
        internal static string LostRampExitName => Mi26Constants.Cargo.Ramp.LostRampExit.Name;
        internal static string LostRampExitParent => Mi26Constants.Cargo.Ramp.LostRampExit.Parent;
        internal static Vector3 LostRampExitPos => Mi26Constants.Cargo.Ramp.LostRampExit.Pos;
        internal static float LostRampExitHingeAngle => Mi26Constants.Cargo.Ramp.LostRampExit.HingeAngle;
        internal static float LostRampExitOpenSpeed => Mi26Constants.Cargo.Ramp.LostRampExit.OpenSpeed;
        internal static float StallLagDeg => Mi26Constants.Cargo.DoorStallGuard.LagDeg;
        internal static string RampLightName
        {
            get
            {
                foreach (var l in Mi26Constants.Lights) if (l.RampLight) return l.Name;
                return null;
            }
        }
        internal static float DoorOpenDuration => Mi26Constants.Cargo.DoorOpenDuration;

        // Clamshells (DESIGN 8.1, cargo.clamshells + clamshellMechanism).
        internal static int ClamshellCount => Mi26Constants.Cargo.Clamshells.Length;
        internal static string ClamshellPart(int i) => Mi26Constants.Cargo.Clamshells[i].Part;
        internal static float ClamshellHingeAngle(int i) => Mi26Constants.Cargo.Clamshells[i].HingeAngle;
        internal static int ClamshellBayDoorsIndex(int i) => Mi26Constants.Cargo.Clamshells[i].BayDoorsIndex;
        internal static Vector3 ClamshellHingeArt(int i) => Mi26Constants.Cargo.Clamshells[i].HingeLine.P;
        internal static float ClamOpenRate => Mi26Constants.Cargo.ClamshellMechanism.Drive.OpenRateDegPerS;
        internal static float ClamCloseRate => Mi26Constants.Cargo.ClamshellMechanism.Drive.CloseRateDegPerS;
        internal static float ClamSpring => Mi26Constants.Cargo.ClamshellMechanism.Drive.HingeSpring;
        internal static float ClamDamp => Mi26Constants.Cargo.ClamshellMechanism.Drive.HingeDamp;
        internal static float ClamStrength => Mi26Constants.Cargo.ClamshellMechanism.Drive.HingeStrength;
        internal static int ClamSolverIterations => Mi26Constants.JointRule.SolverIterations;
        // Smoke-evidence fallback switch (cargo.clamshellMechanism.useFallback, design.3).
        internal static bool ClamUseFallback => Mi26Constants.Cargo.ClamshellMechanism.UseFallback;
        // Hinged-door damage rule (cargo.hingedDoorDamage, design.4; RULINGS-SMOKE item 4 / C4, DESIGN 4.3).
        internal static float DoorThresholdHp => Mi26Constants.Cargo.HingedDoorDamage.ThresholdHp;
        // AI LZ guard (cargo.ai.lzGuard), design.3. (cargo.ai.airdropPush is unused since game 0.35: CarriedUnit slides every
        // air-dropped unit 5 m clear of the hold at 1 g, past the open ramp toe, before it becomes a real unit.)
        internal static int LzRadials => Mi26Constants.Cargo.Ai.LzGuard.Radials;
        internal static float LzRadius => Mi26Constants.Cargo.Ai.LzGuard.RadiusM;
        internal static float LzTailSector => Mi26Constants.Cargo.Ai.LzGuard.TailSectorM;
        internal static float LzStaticsClear => Mi26Constants.Cargo.Ai.LzGuard.StaticsClearM;
        internal static float LzMaxSlopeDeg => Mi26Constants.Cargo.Ai.LzGuard.MaxSlopeDeg;
        internal static int LzSlopeSamples => Mi26Constants.Cargo.Ai.LzGuard.SlopeSamples;
        // Availability (availability.helipadKeys).
        internal static string[] HelipadKeys => Mi26Constants.Availability.HelipadKeys;
        // CG band of the CARGO page: union of mass.states[].cgY.
        internal static Vector2 CgBand
        {
            get
            {
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (var s in Mi26Constants.Mass.States)
                    if (s.CgY != null && s.CgY.Length > 1) { lo = Mathf.Min(lo, s.CgY[0]); hi = Mathf.Max(hi, s.CgY[1]); }
                return lo <= hi ? new Vector2(lo, hi) : Vector2.zero;
            }
        }

        // Hardpoint sets (DESIGN 8.2).
        internal static int SetCount => Mi26Constants.Cargo.Sets.Length;
        internal static string SetName(int i) => Mi26Constants.Cargo.Sets[i].Name;
        internal static Vector3 SetArt(int i) => Mi26Constants.Cargo.Sets[i].Transform;
        internal static string SetPart(int i) =>
            string.IsNullOrEmpty(Mi26Constants.Cargo.Sets[i].Part) ? HardpointPart : Mi26Constants.Cargo.Sets[i].Part;
        internal static int SetHardpointIndex(int i) => Mi26Constants.Cargo.Sets[i].HardpointIndex < 0 ? -1 : Mi26Constants.Cargo.Sets[i].Index;
        internal static List<byte> SetPrecludes(int i)
        {
            var list = new List<byte>();
            var p = Mi26Constants.Cargo.Sets[i].Precludes;
            if (p != null) foreach (var v in p) list.Add((byte)v);
            return list;
        }
        internal static string[] SetOptions(int i) => Mi26Constants.Cargo.Sets[i].NativeOptions ?? Array.Empty<string>();
        // The one cargo hold of game 0.35: set 0 along the whole floor (hullSpecs.cargoEnvelope.hold), centred on it, from the
        // mount height of set 0 to the hold top. Sets 1 and 2 were its forward and aft halves, in line on the same floor.
        internal const int HoldSet = 0;
        internal static Vector3 HoldArt
        {
            get
            {
                var x = Mi26Constants.HullSpecs.CargoEnvelope.Hold.X; var y = Mi26Constants.HullSpecs.CargoEnvelope.Hold.Y;
                return new Vector3((x[0] + x[1]) * .5f, (y[0] + y[1]) * .5f, SetArt(HoldSet).z);
            }
        }
        internal static Vector3 HoldSize                            // width, height, length (HardpointSet.dimensions)
        {
            get
            {
                var x = Mi26Constants.HullSpecs.CargoEnvelope.Hold.X; var y = Mi26Constants.HullSpecs.CargoEnvelope.Hold.Y;
                return new Vector3(x[1] - x[0], HoldZ[1] - SetArt(HoldSet).z, y[1] - y[0]);
            }
        }
        internal static float HoldPayload => Mi26Constants.Cargo.Hold.PayloadMax;
        // The cargo doors belong to the hold sets; the sling hook (own part, no doors) gets none.
        internal static bool SetUsesDoors(int i) => SetPart(i) == HardpointPart;

        // Presets (DESIGN 8.3).
        internal static int PresetCount => Mi26Constants.Cargo.StandardLoadouts.Length;
        internal static string PresetName(int i) => Mi26Constants.Cargo.StandardLoadouts[i].Name;
        internal static float PresetFuel(int i) => Mi26Constants.Cargo.StandardLoadouts[i].Fuel;
        internal static bool PresetDisabled(int i) => Mi26Constants.Cargo.StandardLoadouts[i].Disabled;
        internal static string[] PresetSlots(int i) => Mi26Constants.Cargo.StandardLoadouts[i].Slots ?? Array.Empty<string>();
        // Armory slots by set index (null = none); a disabled preset with Armory slots is filled and enabled by Armory.Runtime.
        internal static string[] PresetArmorySlots(int i) => Mi26Constants.Cargo.StandardLoadouts[i].ArmorySlotsBySet ?? Array.Empty<string>();

        // Guard box (cargo.groundUnloadGuard: exitTunnel + open-ramp path + margin), art frame.
        internal static float[] ExitTunnelX => Mi26Constants.HullSpecs.CargoEnvelope.ExitTunnel.X;
        internal static float[] ExitTunnelY => Mi26Constants.HullSpecs.CargoEnvelope.ExitTunnel.Y;
        internal static float[] HoldZ => Mi26Constants.HullSpecs.CargoEnvelope.Hold.Z;
        internal static float GuardMargin => Mi26Constants.Cargo.GroundUnloadGuard.MarginM;
        internal static Vector3 SkidPivotArt => Mi26Constants.Art.Pivots.Skid.P;
        internal static Vector3 SkidAxis => Mi26Constants.Art.Pivots.Skid.Axis;
        internal static float SkidRetractDeg => Mi26Constants.Art.Pivots.Skid.RetractDeg;
        internal static string[][] FallbackLoadouts => Mi26Constants.Cargo.FallbackLoadouts;

        // Components of the live aircraft. SetComplexPhysics -> CreateRB unparents every AeroPart (AeroPart.cs:334,
        // Aircraft.cs:1186,1348-1359) before any instance code runs, so a tree walk from the root misses them
        // (B2-FIXLIST item 2). Query every part in Unit.partLookup instead (GroundContacts.cs:44 pattern).
        internal static IEnumerable<T> PartComponents<T>(Unit unit) where T : Component
        {
            var parts = unit ? unit.GetAllParts() : null;
            if (parts == null) return Array.Empty<T>();
            return parts.Where(p => p).SelectMany(p => p.GetComponentsInChildren<T>(true)).Where(c => c).Distinct();
        }

        // LOGFORMAT attribution (B2-FIXLIST item 15): who = player (the local aircraft) or ai, unitId = persistentID.
        internal static string Who(Unit u) => u is Aircraft a && GameManager.IsLocalAircraft(a) ? "player" : "ai";
        internal static string UnitId(Unit u) => u ? u.persistentID.ToString() : null;
    }

    // LOGFORMAT.md shape: "MI26_<TAG>[ PASS|FAIL] <compact json>", InvariantCulture, "t" = Time.time.
    internal static class CargoLog
    {
        static BepInEx.Logging.ManualLogSource source;
        static BepInEx.Logging.ManualLogSource Source => source ?? (source = BepInEx.Logging.Logger.CreateLogSource("Mi-26T2"));
        static readonly HashSet<string> once = new HashSet<string>();

        internal static void Line(string tag, params object[] kv) => Source.LogInfo(tag + " " + Json(kv));
        // F9 (RULINGS-F9 item 2): + add-only field "stack" = the first StackFrames frames of the exception's stack trace (each
        // trimmed, cut to StackFrameChars; null without a trace), so an in-game error is located from one run. where / type /
        // message / fatal unchanged (LOGFORMAT; the QA rules read where and type only).
        internal const int StackFrames = 4, StackFrameChars = 200;
        internal static void Error(string where, Exception e, bool fatal = false) =>
            Source.LogError("MI26_ERROR " + Json("where", where, "type", e?.GetType().Name, "message", e?.Message, "fatal", fatal,
                "stack", StackHead(Trace(e))));

        static string Trace(Exception e)
        {
            try { return e?.StackTrace; }
            catch { return null; }
        }

        // Pure (F9MTests): never throws; at most StackFrames non-empty lines of at most StackFrameChars characters each.
        internal static string[] StackHead(string trace)
        {
            if (string.IsNullOrEmpty(trace)) return null;
            var head = new List<string>(StackFrames);
            foreach (var raw in trace.Split('\n'))
            {
                var f = raw.Trim();
                if (f.Length == 0) continue;
                head.Add(f.Length > StackFrameChars ? f.Substring(0, StackFrameChars) : f);
                if (head.Count >= StackFrames) break;
            }
            return head.Count > 0 ? head.ToArray() : null;
        }

        internal static void ErrorOnce(string where, string message)
        {
            if (once.Add(where + message))
                Source.LogError("MI26_ERROR " + Json("where", where, "type", "Missing", "message", message, "fatal", false));
        }

        internal static string Json(params object[] kv)
        {
            var sb = new StringBuilder("{\"t\":");
            Value(sb, Time.time);
            for (int i = 0; i + 1 < kv.Length; i += 2)
            {
                sb.Append(",\"").Append(kv[i]).Append("\":");
                Value(sb, kv[i + 1]);
            }
            return sb.Append('}').ToString();
        }

        internal static void Value(StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case float f: Num(sb, f); break;
                case double d: Num(sb, (float)d); break;
                case int n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case long n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case Vector3 p: sb.Append('['); Num(sb, p.x); sb.Append(','); Num(sb, p.y); sb.Append(','); Num(sb, p.z); sb.Append(']'); break;
                case RawJson r: sb.Append(r.Text); break;
                case string s: Str(sb, s); break;
                case System.Collections.IEnumerable e:
                    sb.Append('[');
                    bool first = true;
                    foreach (var x in e) { if (!first) sb.Append(','); first = false; Value(sb, x); }
                    sb.Append(']');
                    break;
                default: Str(sb, v.ToString()); break;
            }
        }

        static void Num(StringBuilder sb, float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f)) sb.Append("null");
            else sb.Append(f.ToString("0.####", CultureInfo.InvariantCulture));
        }

        static void Str(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == (char)92) sb.Append((char)92).Append(c);
                else if (c < ' ') sb.Append(' ');
                else sb.Append(c);
            }
            sb.Append('"');
        }

        internal sealed class RawJson { internal string Text; internal RawJson(string t) { Text = t; } }
    }

    // RULINGS-F7 F7-2 step 5 (F7-DIAG R2, class (b)): the cargo.rampOnHinge predicate (pure; the Tests prove it on synthetic
    // poses). All three terms are measured against MI26_RampHingeRef, the contract hinge carried by AftBody (BuildRamp), so the
    // elastic flex of the jointed aft fuselage under the AI's spawn yaw cancels out. Before F7 the axis term used root.right
    // (ROOT frame): every AI atSpawn row read the aft-section flex (0.35-0.55 deg) as a hinge error (R2 FAIL axisErr 0.5).
    // Tolerances unchanged. The root-frame angle is still logged, informative only (axisRootDeg).
    public static class RampHingeAxis
    {
        public const float PivotTolM = .01f, AxisTolDeg = .5f, RotTolDeg = .5f;

        // Live hinge axis (world) vs the contract hinge axis carried by the reference (refRot * right).
        public static float ErrDeg(Vector3 axisW, Quaternion refRot) => Vector3.Angle(axisW, refRot * Vector3.right);

        // The pre-F7 term: live axis vs the ROOT right axis (kept for the Tests' negative control and the axisRootDeg token).
        public static float RootErrDeg(Vector3 axisW, Quaternion rootRot) => Vector3.Angle(axisW, rootRot * Vector3.right);

        public static bool Ok(float pivotErrM, float axisErrDeg, float rotErrDeg) =>
            pivotErrM < PivotTolM && axisErrDeg < AxisTolDeg && rotErrDeg < RotTolDeg;
    }

    // Runtime cargo build for the MI26 clone (DESIGN 8): CargoRamp on the Ramp clone, two hinged Mi26Clamshell
    // parts, the six HoldMid/Belly hardpoint sets with empty pylonOptions (set 0 = the cargo hold), presets 0-14 and fallbacks.
    public static class Mi26Cargo
    {
        internal static Encyclopedia Encyclopedia;
        static readonly List<string> missingMounts = new List<string>();
        static readonly List<string> missingFields = new List<string>();
        internal static IReadOnlyList<string> MissingMounts => missingMounts;
        internal static IReadOnlyList<string> MissingFields => missingFields;

        // Native/private names of CargoRamp and BayDoor (game 0.35).
        static readonly string[] RampFieldNames = { "rampPart", "attachedPart", "latchPart", "hingeSpring", "hingeDamp", "hingeStrength",
            "struts", "rampLatch", "fuselageLatch", "rampSurfaceNormal", "hingeAnchor", "rampLightingRenderers", "rampLights",
            "openStopSound", "closeStopSound", "rampState", "currentAngle" };

        static Encyclopedia Library()
        {
            if (Encyclopedia) return Encyclopedia;
            Encyclopedia = Resources.FindObjectsOfTypeAll<Encyclopedia>().FirstOrDefault();
            return Encyclopedia;
        }

        static Dictionary<string, WeaponMount> MountMap()
        {
            var map = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            var lib = Library();
            if (lib != null && lib.weaponMounts != null)
                foreach (var m in lib.weaponMounts)
                    if (m && !string.IsNullOrEmpty(m.jsonKey) && !map.ContainsKey(m.jsonKey)) map[m.jsonKey] = m;
            return map;
        }

        // Units a hold can carry (vehicles and containers) by key. Encyclopedia.Lookup is filled later, inside AfterLoad.
        static Dictionary<string, UnitDefinition> UnitMap()
        {
            var map = new Dictionary<string, UnitDefinition>(StringComparer.Ordinal);
            var lib = Library();
            if (lib == null) return map;
            foreach (var d in (lib.vehicles ?? new List<VehicleDefinition>()).Concat(lib.otherUnits ?? new List<UnitDefinition>()))
                if (d && !string.IsNullOrEmpty(d.jsonKey) && !map.ContainsKey(d.jsonKey)) map[d.jsonKey] = d;
            return map;
        }

        // The vanilla free cargo hold: the WeaponMount whose prefab carries UnitCargo.
        const string HoldMountKey = "UnitCargo";
        static WeaponMount HoldMount()
        {
            var lib = Library();
            if (lib == null || lib.weaponMounts == null) return null;
            WeaponMount any = null;
            foreach (var m in lib.weaponMounts)
            {
                if (!m || !m.Cargo || !m.prefab || !m.prefab.GetComponent<UnitCargo>()) continue;
                if (m.jsonKey == HoldMountKey) return m;
                if (!any) any = m;
            }
            return any;
        }

        // The game's own table of the cargo mounts it removed in 0.35: old mount key -> unit keys (used for old missions).
        static readonly FieldInfo OldCargoField = AccessTools.Field(typeof(MissionVersionUpgrade), "removedCargoMounts");
        static Dictionary<string, string[]> OldCargo => OldCargoField?.GetValue(null) as Dictionary<string, string[]>;
        static bool IsOldCargo(string key, out string[] units)
        {
            units = null;
            var t = OldCargo;
            return t != null && !string.IsNullOrEmpty(key) && t.TryGetValue(key, out units);
        }

        // ---- what fits the hold. The game compares UnitDefinition.height with the hold; some vehicles are drawn taller than
        // that (6x6 family 3.77 m, light truck turrets up to Z 4.65) and would stand through the 4.45 m roof (rulings B1-2/3).
        const float RoofTolerance = .02f;
        static readonly Dictionary<UnitDefinition, float> drawnTops = new Dictionary<UnitDefinition, float>();
        static Material lodMaterial;

        // Highest drawn point of a carried unit above the hold floor: the meshes CarriedUnit.Initialize copies, at its height.
        internal static float DrawnTop(UnitDefinition d)
        {
            if (!d || !d.unitPrefab) return 0f;
            if (drawnTops.TryGetValue(d, out float top)) return top;
            if (!lodMaterial)
            {
                var assets = Resources.FindObjectsOfTypeAll<GameAssets>().FirstOrDefault();
                lodMaterial = assets ? assets.LoDMat : null;
            }
            foreach (var f in d.unitPrefab.GetComponentsInChildren<MeshFilter>())
            {
                if (!f.sharedMesh || f.gameObject.layer == PhysicsLayers.GrassBlockerProxy || !f.TryGetComponent<MeshRenderer>(out var r) ||
                    !r.enabled || !r.sharedMaterial || (lodMaterial && r.sharedMaterial == lodMaterial)) continue;
                var pose = Matrix4x4.TRS(f.transform.position, f.transform.rotation, f.transform.lossyScale);
                var b = f.sharedMesh.bounds;
                for (int c = 0; c < 8; c++)
                    top = Mathf.Max(top, pose.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents,
                        new Vector3((c & 1) == 0 ? -1f : 1f, (c & 2) == 0 ? -1f : 1f, (c & 4) == 0 ? -1f : 1f))).y);
            }
            top += d.spawnOffset.y;
            if (lodMaterial) drawnTops[d] = top;
            return top;
        }

        internal static bool UnderRoof(UnitDefinition d) => DrawnTop(d) <= CargoContract.HoldSize.y + RoofTolerance;

        static bool IsHold(CargoLimits l) =>
            l.massLimit == CargoContract.HoldPayload && (l.dimensions - CargoContract.HoldSize).sqrMagnitude < 1e-6f;

        // The units of a load that the hold takes, in order (UnitCargo.TryAddUnit: mass, height, floor packing); the rest by key.
        static List<UnitDefinition> Fit(List<UnitDefinition> load, List<string> dropped)
        {
            var size = CargoContract.HoldSize;
            var floor = new RectPacker(size.x, size.z);
            var kept = new List<UnitDefinition>();
            float mass = 0f;
            foreach (var d in load)
            {
                if (d.mass > CargoContract.HoldPayload - mass || d.height > size.y || !UnderRoof(d) || !floor.Insert(d.width, d.length).HasValue)
                { dropped.Add(d.jsonKey); continue; }
                mass += d.mass;
                kept.Add(d);
            }
            return kept;
        }

        static void Set(object obj, string name, object value)
        {
            var f = AccessTools.Field(obj.GetType(), name);
            if (f == null) { if (!missingFields.Contains(obj.GetType().Name + "." + name)) missingFields.Add(obj.GetType().Name + "." + name); return; }
            f.SetValue(obj, value);
        }

        static T Get<T>(object obj, string name)
        {
            var f = obj == null ? null : AccessTools.Field(obj.GetType(), name);
            return f == null ? default : (T)f.GetValue(obj);
        }

        static Transform Child(Transform parent, string name, Vector3 localPos, Quaternion localRot)
        {
            var t = parent.Find(name);
            if (!t) { t = new GameObject(name).transform; t.SetParent(parent, false); }
            t.localPosition = localPos;
            t.localRotation = localRot;
            t.gameObject.layer = parent.gameObject.layer;
            return t;
        }

        // Called by Airframe/Plugin (L5a) inside the Encyclopedia.AfterLoad prefix, on the inactive prefab clone,
        // after parts and lights are placed and before BuildLoadouts.
        public static void Build(Aircraft aircraft, Func<string, UnitPart> partByName)
        {
            try
            {
                foreach (var n in RampFieldNames)
                    if (AccessTools.Field(typeof(CargoRamp), n) == null) missingFields.Add("CargoRamp." + n);
                if (AccessTools.Field(typeof(Hardpoint), "pylonOptions") == null) missingFields.Add("Hardpoint.pylonOptions");
                if (OldCargo == null) missingFields.Add("MissionVersionUpgrade.removedCargoMounts");
                if (SavedMounts == null) missingFields.Add("Loadout._mounts");

                var root = aircraft.transform;
                AeroPart Aero(string n) { try { return partByName(n) as AeroPart; } catch { return null; } }
                var rampPart = Aero(CargoContract.RampPart);
                var attached = Aero(CargoContract.RampAttachedPart);
                var latch = Aero(CargoContract.RampLatchPart) ?? Aero(CargoContract.RampLatchPartFallback);

                var doors = new List<BayDoor>();
                CargoRamp ramp = null;
                if (rampPart && attached && latch) ramp = BuildRamp(aircraft, rampPart, attached, latch);
                else CargoLog.ErrorOnce("Mi26Cargo.Build", "ramp parts missing: Ramp " + (bool)rampPart + ", AftBody " + (bool)attached + ", latch " + (bool)latch);
                if (ramp) doors.Add(ramp);
                // Hinged doors detach by damage (cargo.hingedDoorDamage; the native ApplyDamage scales joints[] only).
                if (ramp) Mi26DoorDamage.Install(rampPart, CargoContract.RampPart, ramp);

                var clams = new List<Mi26Clamshell>();
                for (int i = 0; i < CargoContract.ClamshellCount; i++)
                {
                    var part = Aero(CargoContract.ClamshellPart(i));
                    if (!part || !attached) { CargoLog.ErrorOnce("Mi26Cargo.Build", "clamshell part missing: " + CargoContract.ClamshellPart(i)); continue; }
                    var c = BuildClamshell(aircraft, part, attached, ramp, i);
                    if (c) clams.Add(c);
                    if (c && !c.fallback) Mi26DoorDamage.Install(part, CargoContract.ClamshellPart(i), null);
                }
                // bayDoors = [Ramp, ClamshellL, ClamshellR] (cargo.bayDoorsOrder; UnitCargo waits for bayDoors[0] = the ramp).
                foreach (var c in clams.OrderBy(c => c.BayDoorsIndex)) doors.Add(c);

                BuildSets(aircraft, partByName, doors.ToArray());

                var guard = aircraft.gameObject.GetComponent<Mi26CargoGuard>() ?? aircraft.gameObject.AddComponent<Mi26CargoGuard>();
                guard.aircraft = aircraft;
                guard.ramp = ramp;
                guard.rampPart = ramp ? rampPart : null;
                // Lost-ramp stand-in (F1-FIXLIST item 4): a plain native BayDoor, not a part, on the hold at the hinge line.
                guard.rampExit = ramp ? BuildRampExit(aircraft, partByName) : null;
                guard.rampToe = ramp ? ramp.transform.Find("MI26_RampToe") : null;
                guard.clamshells = clams.ToArray();
                guard.tailSkid = partByName(CargoContract.TailSkidPart);
                guard.skidPivot = guard.tailSkid ? FindDeep(guard.tailSkid.transform, "MI26_SkidPivot") : null;
                guard.Configure();

                CargoLog.Line("MI26_CARGO", "ev", "build", "ramp", (bool)ramp, "rampExit", guard.rampExit ? guard.rampExit.name : null, "clamshells", clams.Count,
                    "doorDamage", aircraft.GetComponentsInChildren<Mi26DoorDamage>(true).Length, "doorThresholdHp", CargoContract.DoorThresholdHp,
                    "sets", aircraft.weaponManager.hardpointSets?.Length ?? 0, "missingFields", missingFields, "missingMounts", missingMounts);
            }
            catch (Exception e) { CargoLog.Error("Mi26Cargo.Build", e, true); }
        }

        // cargo.ramp.lostRampExit: plain native BayDoor (hingeAngle, openSpeed and closeSpeed 0: it never moves by itself), no
        // collider, not a part, on the hold part at the hinge line. When the ramp part detaches, Mi26CargoGuard swaps
        // Hardpoint.bayDoors to it and sets it open for good, so the hold keeps dropping. partByName null = runtime fallback
        // (partLookup).
        public static BayDoor BuildRampExit(Aircraft aircraft, Func<string, UnitPart> partByName)
        {
            try
            {
                if (!aircraft) return null;
                var root = aircraft.transform;
                UnitPart parent = null;
                try
                {
                    string want = CargoContract.LostRampExitParent;
                    IEnumerable<UnitPart> all = partByName != null ? null : aircraft.GetAllParts();
                    parent = partByName != null ? partByName(want)
                        : (all ?? Enumerable.Empty<UnitPart>()).FirstOrDefault(p => p && p.name == GameObjectName(want, aircraft));
                }
                catch { parent = null; }
                if (!parent) CargoLog.ErrorOnce("Mi26Cargo.BuildRampExit", "stand-in parent part '" + CargoContract.LostRampExitParent + "' not found; using the root");
                var host = parent ? parent.transform : root;
                var t = Child(host, CargoContract.LostRampExitName,
                    host.InverseTransformPoint(root.TransformPoint(CargoContract.Local(CargoContract.LostRampExitPos))),
                    Quaternion.Inverse(host.rotation) * root.rotation);
                var door = t.GetComponent<BayDoor>() ?? t.gameObject.AddComponent<BayDoor>();
                Set(door, "hingeAngle", CargoContract.LostRampExitHingeAngle);
                Set(door, "openSpeed", CargoContract.LostRampExitOpenSpeed);   // closeSpeed stays 0: SetOpenInstant(true) lasts
                return door;
            }
            catch (Exception e) { CargoLog.Error("Mi26Cargo.BuildRampExit", e); return null; }
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (!t) return null;
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++) { var r = FindDeep(t.GetChild(i), name); if (r) return r; }
            return null;
        }

        static CargoRamp BuildRamp(Aircraft aircraft, AeroPart rampPart, AeroPart attached, AeroPart latch)
        {
            var root = aircraft.transform;
            var rampTf = rampPart.transform;
            // The part origin lies on the hinge line, identity rotation (L5a places the part; checked in SelfTest).
            var rampLatch = Child(rampTf, "MI26_RampLatch", rampTf.InverseTransformPoint(root.TransformPoint(CargoContract.Local(CargoContract.RampLatchArt))), Quaternion.identity);
            var fuselageLatch = Child(attached.transform, "MI26_FuselageLatch",
                attached.transform.InverseTransformPoint(root.TransformPoint(CargoContract.Local(CargoContract.FuselageLatchArt))),
                Quaternion.Inverse(attached.transform.rotation) * root.rotation);   // forward = aircraft forward: latches ~2 deg before closed
            // Contract hinge carried by AftBody (attachedPart frame, design pose, contract ramp rotation = root): the
            // cargo.rampOnHinge self-test compares the live HingeJoint pivot with it, so AftBody flex/settle cancels out.
            var hingePos = attached.transform.InverseTransformPoint(root.TransformPoint(CargoContract.Local(CargoContract.RampHingeArt)));
            var hingeRot = Quaternion.Inverse(attached.transform.rotation) * root.rotation;
            Child(attached.transform, "MI26_RampHingeRef", hingePos, hingeRot);
            // 0.35 hinges a part about anchor.forward and writes the anchor's local Z angle: a frame whose Z is the ramp's old
            // hinge axis (aircraft +X, so the contract angles keep their sign) with an identity anchor in it.
            var hingeFrame = Child(attached.transform, "MI26_RampHingeFrame", hingePos, hingeRot * Quaternion.Euler(0f, 90f, 0f));
            var hingeAnchor = Child(hingeFrame, "MI26_RampHinge", Vector3.zero, Quaternion.identity);
            var normal = Child(rampTf, "MI26_RampSurfaceNormal", Vector3.zero,
                Quaternion.Inverse(rampTf.rotation) * root.rotation * Quaternion.Euler(CargoContract.RampNormalPitchDownDeg, 0f, 0f));
            // Ramp toe marker (closed pose: hinge + length along the closed incline, aft-up) for MI26_RAMP toeZ.
            float inc = CargoContract.RampClosedInclinationDeg * Mathf.Deg2Rad;
            var toeArt = CargoContract.RampHingeArt + new Vector3(0f, -Mathf.Cos(inc), Mathf.Sin(inc)) * CargoContract.RampLength;
            Child(rampTf, "MI26_RampToe", rampTf.InverseTransformPoint(root.TransformPoint(CargoContract.Local(toeArt))), Quaternion.identity);

            var ramp = rampPart.gameObject.GetComponent<CargoRamp>() ?? rampPart.gameObject.AddComponent<CargoRamp>();
            Set(ramp, "hingeAngle", CargoContract.RampHingeAngle);
            Set(ramp, "openSpeed", CargoContract.RampOpenSpeed);
            Set(ramp, "closeSpeed", CargoContract.RampCloseSpeed);
            Set(ramp, "rampPart", rampPart);
            Set(ramp, "attachedPart", attached);
            Set(ramp, "latchPart", latch);
            Set(ramp, "hingeSpring", CargoContract.RampHingeSpring);
            Set(ramp, "hingeDamp", CargoContract.RampHingeDamp);
            Set(ramp, "hingeStrength", CargoContract.RampHingeStrength);
            var strutField = AccessTools.Field(typeof(CargoRamp), "struts");
            if (strutField != null) strutField.SetValue(ramp, Array.CreateInstance(strutField.FieldType.GetElementType(), 0));
            Set(ramp, "rampLatch", rampLatch);
            Set(ramp, "fuselageLatch", fuselageLatch);
            Set(ramp, "rampSurfaceNormal", normal);
            Set(ramp, "hingeAnchor", hingeAnchor);

            // Ramp light (lights[] rampLight: true) feeds rampLightingRenderers / rampLights; never null entries
            // (EnableLatch/DisableLatch loop over them).
            var lightName = CargoContract.RampLightName;
            var lightTf = string.IsNullOrEmpty(lightName) ? null : FindDeep(root, lightName);
            var renderers = lightTf ? lightTf.GetComponentsInChildren<Renderer>(true).Where(r => r).ToArray() : Array.Empty<Renderer>();
            var lights = lightTf ? lightTf.GetComponentsInChildren<Light>(true).Where(l => l).ToArray() : Array.Empty<Light>();
            if (!lightTf) CargoLog.ErrorOnce("Mi26Cargo.BuildRamp", "ramp light '" + lightName + "' not found (build cargo after lights)");
            Set(ramp, "rampLightingRenderers", renderers);
            Set(ramp, "rampLights", lights);

            // Sounds: QuadVTOL1 RampBig* clips and its ramp AudioSource mixer settings (cargo.ramp.cargoRamp.sounds).
            try
            {
                var lib = Library();
                var quad = lib?.aircraft?.FirstOrDefault(d => d && d.jsonKey == "QuadVTOL1");
                var src = quad && quad.unitPrefab ? quad.unitPrefab.GetComponentInChildren<CargoRamp>(true) : null;
                if (src)
                {
                    var srcAudio = Get<AudioSource>(src, "doorAudioSource");
                    var audio = rampPart.gameObject.GetComponent<AudioSource>() ?? rampPart.gameObject.AddComponent<AudioSource>();
                    if (srcAudio)
                    {
                        audio.outputAudioMixerGroup = srcAudio.outputAudioMixerGroup;
                        audio.volume = srcAudio.volume; audio.pitch = srcAudio.pitch;
                        audio.spatialBlend = srcAudio.spatialBlend; audio.rolloffMode = srcAudio.rolloffMode;
                        audio.minDistance = srcAudio.minDistance; audio.maxDistance = srcAudio.maxDistance;
                        audio.dopplerLevel = srcAudio.dopplerLevel; audio.spread = srcAudio.spread;
                    }
                    audio.playOnAwake = false; audio.loop = false;
                    Set(ramp, "doorAudioSource", audio);
                    foreach (var n in new[] { "openStartSound", "closeStartSound", "openStopSound", "closeStopSound" })
                        Set(ramp, n, Get<AudioClip>(src, n));
                }
            }
            catch (Exception e) { CargoLog.Error("Mi26Cargo.BuildRamp.sounds", e); }
            return ramp;
        }

        static Mi26Clamshell BuildClamshell(Aircraft aircraft, AeroPart part, AeroPart attached, CargoRamp ramp, int i)
        {
            var root = aircraft.transform;
            string side = CargoContract.ClamshellPart(i).EndsWith("L") ? "L" : "R";
            // AftBody -> MI26_ClamFrame (local Euler (-90,0,0): local Z = aircraft up) -> MI26_ClamHinge on the hinge line.
            var hingeWorld = root.TransformPoint(CargoContract.Local(CargoContract.ClamshellHingeArt(i)));
            var frameRot = Quaternion.Inverse(attached.transform.rotation) * root.rotation * Quaternion.Euler(-90f, 0f, 0f);
            var frame = Child(attached.transform, "MI26_ClamFrame" + side, attached.transform.InverseTransformPoint(hingeWorld), frameRot);
            var hinge = Child(frame, "MI26_ClamHinge" + side, Vector3.zero, Quaternion.identity);

            bool fallback = CargoContract.ClamUseFallback;
            // Fallback (smoke evidence only): QuadVTOL1 pattern, a plain BayDoor on the non-part hinge child; the integrator
            // moves the leaf art under MI26_ClamHinge and reduces the leaf hull to post fairings (airframe.json fallbacks).
            var host = fallback ? hinge.gameObject : part.gameObject;
            var clam = host.GetComponent<Mi26Clamshell>() ?? host.AddComponent<Mi26Clamshell>();
            Set(clam, "hingeAngle", CargoContract.ClamshellHingeAngle(i));
            float travel = Mathf.Max(1f, Mathf.Abs(CargoContract.ClamshellHingeAngle(i)));
            Set(clam, "openSpeed", CargoContract.ClamOpenRate / travel);    // BayDoor fraction/s (fallback path only)
            Set(clam, "closeSpeed", CargoContract.ClamCloseRate / travel);
            clam.part = part;
            clam.attachedPart = attached;
            clam.anchor = hinge;
            clam.ramp = ramp;
            clam.side = side;
            clam.fallback = fallback;
            clam.BayDoorsIndex = CargoContract.ClamshellBayDoorsIndex(i);
            clam.openRate = CargoContract.ClamOpenRate;
            clam.closeRate = CargoContract.ClamCloseRate;
            clam.spring = CargoContract.ClamSpring;
            clam.damp = CargoContract.ClamDamp;
            clam.strength = CargoContract.ClamStrength;
            clam.solverIterations = CargoContract.ClamSolverIterations;
            clam.doorOpenDuration = CargoContract.DoorOpenDuration;
            // Door sounds: QuadVTOL1's hinged BayDoor (ramp_upper_hinge, DoorSmallOpen/Close) on an AudioSource of the leaf.
            try
            {
                var lib = Library();
                var quad = lib?.aircraft?.FirstOrDefault(d => d && d.jsonKey == "QuadVTOL1");
                var src = quad && quad.unitPrefab ? quad.unitPrefab.GetComponentsInChildren<BayDoor>(true)
                    .FirstOrDefault(d => !(d is CargoRamp) && Get<AudioSource>(d, "doorAudioSource")) : null;
                if (src)
                {
                    var srcAudio = Get<AudioSource>(src, "doorAudioSource");
                    var audio = part.gameObject.GetComponent<AudioSource>() ?? part.gameObject.AddComponent<AudioSource>();
                    audio.outputAudioMixerGroup = srcAudio.outputAudioMixerGroup;
                    audio.volume = srcAudio.volume; audio.spatialBlend = srcAudio.spatialBlend; audio.rolloffMode = srcAudio.rolloffMode;
                    audio.minDistance = srcAudio.minDistance; audio.maxDistance = srcAudio.maxDistance; audio.dopplerLevel = srcAudio.dopplerLevel;
                    audio.playOnAwake = false; audio.loop = false;
                    Set(clam, "doorAudioSource", audio);
                    Set(clam, "openStartSound", Get<AudioClip>(src, "openStartSound"));
                    Set(clam, "closeStartSound", Get<AudioClip>(src, "closeStartSound"));
                }
            }
            catch (Exception e) { CargoLog.Error("Mi26Cargo.BuildClamshell.sounds", e); }
            return clam;
        }

        static void BuildSets(Aircraft aircraft, Func<string, UnitPart> partByName, BayDoor[] doors)
        {
            var root = aircraft.transform;
            var map = MountMap();
            var hold = HoldMount();
            if (!hold && !missingMounts.Contains(HoldMountKey)) missingMounts.Add(HoldMountKey);
            var pylonField = AccessTools.Field(typeof(Hardpoint), "pylonOptions");
            var sets = new List<HardpointSet>();
            // Every contract set keeps its index and preclusions (Armory addresses them by index). Set 0 is the cargo hold; the
            // old per-item cargo options of sets 1 and 2 are gone from the game, their troop options stay.
            for (int i = 0; i < CargoContract.SetCount; i++)
            {
                bool isHold = i == CargoContract.HoldSet;
                var part = partByName(CargoContract.SetPart(i));
                if (!part) { CargoLog.ErrorOnce("Mi26Cargo.BuildSets", "hardpoint part missing: " + CargoContract.SetPart(i)); continue; }
                var go = new GameObject("MI26_Hardpoint" + i);
                go.layer = part.gameObject.layer;
                go.transform.SetParent(part.transform, false);
                go.transform.position = root.TransformPoint(CargoContract.Local(isHold ? CargoContract.HoldArt : CargoContract.SetArt(i)));
                go.transform.rotation = root.rotation;                        // face aircraft forward; cargo leaves aft
                var hp = new Hardpoint
                {
                    transform = go.transform,
                    part = part,
                    bayDoors = CargoContract.SetUsesDoors(i) ? doors : Array.Empty<BayDoor>(),
                    doorOpenDuration = CargoContract.DoorOpenDuration,
                    BuiltInWeapons = Array.Empty<Weapon>(),
                    BuiltInTurrets = Array.Empty<Turret>(),
                    HardpointIndex = CargoContract.SetHardpointIndex(i),
                };
                // pylonOptions stay EMPTY (ShowPylon dereferences each entry; cargo.setsRule).
                if (pylonField != null) pylonField.SetValue(hp, Array.CreateInstance(pylonField.FieldType.GetElementType(), 0));
                var options = new List<WeaponMount> { null };
                foreach (var key in CargoContract.SetOptions(i))
                {
                    if (string.IsNullOrEmpty(key) || IsOldCargo(key, out _)) continue;
                    if (map.TryGetValue(key, out var m)) { if (!options.Contains(m)) options.Add(m); }
                    else if (!missingMounts.Contains(key)) missingMounts.Add(key);
                }
                if (isHold && hold) options.Add(hold);
                sets.Add(new HardpointSet
                {
                    name = CargoContract.SetName(i),
                    precludingHardpointSets = CargoContract.SetPrecludes(i),
                    weaponOptions = options,
                    dimensions = isHold ? CargoContract.HoldSize : Vector3.zero,
                    massLimit = isHold ? CargoContract.HoldPayload : 0f,
                    hardpoints = new List<Hardpoint> { hp },
                });
            }
            aircraft.weaponManager.hardpointSets = sets.ToArray();
        }

        // Presets 0-14 + fallback loadouts (DESIGN 8.3). Presets 8-14 ship disabled with the Armory slots null;
        // Armory.Runtime fills and enables them by index and name. Must run inside the Encyclopedia.AfterLoad prefix.
        // 0.35: the old cargo mounts of a row become one cargo load of the hold (set 0), aft set first: the hold packs from the
        // back and drops the rearmost unit first.
        static readonly FieldInfo SavedMounts = AccessTools.Field(typeof(Loadout), "_mounts");
        static readonly List<string> droppedLoads = new List<string>();       // "row:unit" that no longer fits the hold

        static List<UnitDefinition> HoldLoad(string[] keys, Dictionary<string, UnitDefinition> units, string row, List<string> dropped)
        {
            var load = new List<UnitDefinition>();
            for (int s = (keys?.Length ?? 0) - 1; s >= 0; s--)
            {
                if (!IsOldCargo(keys[s], out var carried)) continue;
                foreach (var u in carried)
                    if (units.TryGetValue(u, out var d)) load.Add(d);
                    else if (!missingMounts.Contains(u)) missingMounts.Add(u);
            }
            var lost = new List<string>();
            var kept = Fit(load, lost);
            foreach (var u in lost) dropped.Add(row + ":" + u);
            return kept;
        }

        public static void BuildLoadouts(AircraftDefinition definition, Aircraft prefab)
        {
            try
            {
                var map = MountMap();
                var units = UnitMap();
                var hold = HoldMount();
                droppedLoads.Clear();
                int slots = prefab && prefab.weaponManager && prefab.weaponManager.hardpointSets != null
                    ? prefab.weaponManager.hardpointSets.Length : CargoContract.SetCount;
                WeaponMount M(string key)
                {
                    if (string.IsNullOrEmpty(key) || IsOldCargo(key, out _)) return null;
                    if (map.TryGetValue(key, out var m)) return m;
                    if (!missingMounts.Contains(key)) missingMounts.Add(key);
                    return null;
                }
                // Both halves of a Loadout are filled by hand: DebugCopyRuntimeToInspector looks cargo up in Encyclopedia.Lookup,
                // which does not exist yet at this point.
                Loadout Make(string[] keys, string row)
                {
                    var live = new List<Loadout.Mount>();
                    var saved = new List<Loadout.InspectorMount>();
                    var load = HoldLoad(keys, units, row, droppedLoads);
                    for (int s = 0; s < slots; s++)
                    {
                        if (s == CargoContract.HoldSet && hold && load.Count > 0)
                        {
                            live.Add(new Loadout.Mount(hold, new CargoLoad(load)));
                            saved.Add(new Loadout.InspectorMount { WeaponMount = hold, CargoLoad = new Loadout.InspectorCargoLoad { Units = load } });
                            continue;
                        }
                        var m = keys != null && s < keys.Length ? M(keys[s]) : null;
                        live.Add(Loadout.Mount.FromWeaponMountSafe(m));
                        saved.Add(new Loadout.InspectorMount { WeaponMount = m, CargoLoad = new Loadout.InspectorCargoLoad { Units = new List<UnitDefinition>() } });
                    }
                    var loadout = new Loadout(live);
                    SavedMounts?.SetValue(loadout, saved);
                    return loadout;
                }
                var presets = new StandardLoadout[CargoContract.PresetCount];
                for (int i = 0; i < presets.Length; i++)
                    presets[i] = new StandardLoadout
                    {
                        Name = CargoContract.PresetName(i),
                        FuelRatio = CargoContract.PresetFuel(i),
                        disabled = CargoContract.PresetDisabled(i),
                        loadout = Make(CargoContract.PresetSlots(i), i.ToString(CultureInfo.InvariantCulture)),
                    };
                definition.aircraftParameters.StandardLoadouts = presets;
                // Fallback loadouts (cargo.fallbackLoadouts, in contract order).
                var fallbacks = new List<Loadout>();
                foreach (var keys in CargoContract.FallbackLoadouts ?? Array.Empty<string[]>()) fallbacks.Add(Make(keys, "f" + fallbacks.Count));
                if (fallbacks.Count == 0) fallbacks.Add(Make(null, "f0"));
                Game035.Default(definition.aircraftParameters, fallbacks);
                CargoLog.Line("MI26_CARGO", "ev", "loadouts", "presets", presets.Length, "enabled", presets.Count(p => !p.disabled),
                    "slots", slots, "holdMount", hold ? hold.jsonKey : null, "droppedLoads", droppedLoads, "missingMounts", missingMounts);
            }
            catch (Exception e) { CargoLog.Error("Mi26Cargo.BuildLoadouts", e, true); }
        }

        // The loads of presets 8 and 10-14 are units of the Armory mod. They ship switched off and are filled here when Armory is
        // installed and the whole load fits the hold. Blueprinter adds Armory's units after Encyclopedia.AfterLoad, so this waits
        // for the end of its operations (0.2.0 looked too early and never found them).
        static readonly Dictionary<string, string[]> ArmoryCargo = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["MC36_RadarContainerx1"] = new[] { "MC36_RadarContainer1" },
            ["MC36_SAMTurret1x1"] = new[] { "MC36_SAMTurret1" },
            ["MC36_LRSAMLauncher"] = new[] { "MC36_LRSAMLauncher_Unit" },
            ["MC36_MortarCarrierx1"] = new[] { "MC36_MortarCarrier" },
            ["MC36_UGVDozer1x2"] = new[] { "UGVDozer1", "UGVDozer1" },
        };

        [HarmonyPatch]
        static class ArmoryPresets
        {
            static MethodBase Operations()
            {
                var runner = AccessTools.TypeByName("Blueprinter.PatchRunner");
                return runner == null ? null : AccessTools.Method(runner, "ApplyAllOps");
            }
            static bool Prepare() => Operations() != null;      // no Blueprinter, no Armory
            static MethodBase TargetMethod() => Operations();

            [HarmonyPriority(Priority.Last)]
            static void Postfix(Encyclopedia __0)
            {
                try
                {
                    var def = __0.aircraft.FirstOrDefault(d => d && d.jsonKey == Mi26Constants.Identity.Key);
                    var presets = def ? def.aircraftParameters.StandardLoadouts : null;
                    var hold = HoldMount();
                    if (presets == null || !hold) return;
                    var units = UnitMap();
                    int on = 0; var off = new List<string>();
                    for (int i = 0; i < Math.Min(presets.Length, CargoContract.PresetCount); i++)
                    {
                        var keys = CargoContract.PresetArmorySlots(i).Where(k => !string.IsNullOrEmpty(k)).Reverse().ToArray();
                        if (keys.Length == 0 || !CargoContract.PresetDisabled(i)) continue;
                        var load = new List<UnitDefinition>(); var lost = new List<string>();
                        foreach (var key in keys)
                            foreach (var u in ArmoryCargo.TryGetValue(key, out var names) ? names : new[] { key })
                                if (units.TryGetValue(u, out var d) || Encyclopedia.Lookup.TryGetValue(u, out d)) load.Add(d); else lost.Add(u + " not installed");
                        var kept = Fit(load, lost);
                        if (lost.Count > 0) { off.Add(CargoContract.PresetName(i) + ": " + string.Join(" + ", lost)); continue; }
                        var live = new List<Loadout.Mount>(); var saved = new List<Loadout.InspectorMount>();
                        for (int s = 0; s < CargoContract.SetCount; s++)
                        {
                            bool here = s == CargoContract.HoldSet;
                            live.Add(here ? new Loadout.Mount(hold, new CargoLoad(kept)) : Loadout.Mount.FromWeaponMountSafe(null));
                            saved.Add(new Loadout.InspectorMount { WeaponMount = here ? hold : null, CargoLoad = new Loadout.InspectorCargoLoad { Units = here ? kept : new List<UnitDefinition>() } });
                        }
                        var loadout = new Loadout(live); SavedMounts?.SetValue(loadout, saved);
                        presets[i].loadout = loadout; presets[i].disabled = false; on++;
                    }
                    CargoLog.Line("MI26_CARGO", "ev", "armoryPresets", "enabled", on, "off", off);
                }
                catch (Exception e) { CargoLog.Error("Mi26Cargo.ArmoryPresets", e, false); }
            }
        }

        static string F3(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);
        static string F1(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);
        static string ArtS(Vector3 a) => "(" + F3(a.x) + "," + F3(a.y) + "," + F3(a.z) + ")";

        // SELFTEST rows (selfTest.atSpawn: hardpoint sets, bayDoors order, IsOpen()==false, presets, mounts). F1-2: every row
        // reports got AND want (id, ok, got, want), and a check that cannot run is a FAIL row, never a skipped row.
        public static void SelfTest(Aircraft aircraft, Action<string, bool, string, string> check)
        {
            try
            {
                try { CargoMap(aircraft); } catch (Exception e) { CargoLog.Error("Mi26Cargo.CargoMap", e); }
                var root = aircraft.transform;
                var sets = aircraft.weaponManager ? aircraft.weaponManager.hardpointSets : null;
                check("cargo.sets", sets != null && sets.Length == CargoContract.SetCount, (sets?.Length ?? -1).ToString(), CargoContract.SetCount.ToString());
                bool parentsOk = true;
                int poResolved = 0, poTotal = 0, poNonEmpty = 0;
                var pylonField = AccessTools.Field(typeof(Hardpoint), "pylonOptions");
                string parents = "";
                if (sets != null)
                    for (int i = 0; i < sets.Length; i++)
                        foreach (var hp in sets[i].hardpoints)
                        {
                            poTotal++;
                            var po = pylonField != null ? pylonField.GetValue(hp) as Array : null;
                            if (pylonField != null) { poResolved++; if (po != null && po.Length != 0) poNonEmpty++; }
                            string want = i < CargoContract.SetCount ? CargoContract.SetPart(i) : "?";
                            bool ok = hp.part && hp.part.name == GameObjectName(want, aircraft) && hp.transform && hp.transform.IsChildOf(hp.part.transform);
                            if (!ok) { parentsOk = false; parents += i + ":" + (hp.part ? hp.part.name : "null") + " "; }
                        }
                // A missing Hardpoint.pylonOptions field is a FAIL here too (not only in cargo.fields).
                check("cargo.pylonOptionsEmpty", pylonField != null && poNonEmpty == 0 && poTotal > 0,
                    pylonField == null ? "Hardpoint.pylonOptions unresolved" : "empty " + (poResolved - poNonEmpty) + "/" + poTotal, "empty " + poTotal + "/" + poTotal);
                check("cargo.hardpointParents", parentsOk, parentsOk ? "ok" : parents.Trim(), "every hardpoint under its contract part");
                HoldRows(aircraft, sets, check);

                var doors = sets != null && sets.Length > 0 ? sets[0].hardpoints[0].bayDoors : null;
                string order = doors == null ? "null" : string.Join(",", doors.Select(d => d ? d.GetType().Name : "null"));
                bool orderOk = doors != null && doors.Length == 1 + CargoContract.ClamshellCount && doors[0] is CargoRamp &&
                               doors.Skip(1).All(d => d is Mi26Clamshell);
                check("cargo.bayDoorsOrder", orderOk, order, "CargoRamp" + string.Concat(Enumerable.Repeat(",Mi26Clamshell", CargoContract.ClamshellCount)));

                // partLookup query, not a root tree walk (B2-FIXLIST item 2).
                var ramp = CargoContract.PartComponents<CargoRamp>(aircraft).FirstOrDefault();
                bool closed = ramp && !ramp.IsOpen();
                check("cargo.rampIsOpenFalse", closed, ramp ? "IsOpen=" + ramp.IsOpen() : "no CargoRamp", "IsOpen=False");
                if (ramp) { RampOnHinge(aircraft, ramp, check); LatchClosedPositive(ramp, check); }
                else
                {
                    // F1-2 (D-SELFTEST D): no CargoRamp = FAIL rows, not skipped rows.
                    check("cargo.rampOnHinge", false, "no CargoRamp", "pivotArt=" + ArtS(CargoContract.RampHingeArt) + " err<0.010 axisErr<0.5 rot<0.5");
                    check("cargo.latchClosedPositive", false, "no CargoRamp", "dot>0");
                    check("cargo.hingeAnchor", false, "no CargoRamp", "anchor on the hinge");
                }
                var guard = aircraft.GetComponent<Mi26CargoGuard>();
                var exit = guard ? guard.rampExit : null;
                string exitGot = !exit ? "none" : exit.GetType().Name + " " + exit.name + " art" + ArtS(CargoContract.Art(root.InverseTransformPoint(exit.transform.position)))
                    + " part=" + (exit.GetComponentInParent<UnitPart>() ? exit.GetComponentInParent<UnitPart>().name : "none") + " isPart=" + (bool)exit.GetComponent<UnitPart>();
                bool exitOk = exit && exit.GetType() == typeof(BayDoor) && !exit.GetComponent<UnitPart>() && !exit.GetComponent<Collider>() &&
                              (root.InverseTransformPoint(exit.transform.position) - CargoContract.Local(CargoContract.LostRampExitPos)).magnitude < .01f;
                check("cargo.rampExit", exitOk, exitGot, "BayDoor " + CargoContract.LostRampExitName + " art" + ArtS(CargoContract.LostRampExitPos) + " on " + CargoContract.LostRampExitParent + ", not a part");

                var defn = aircraft.definition as AircraftDefinition;
                var presets = defn != null && defn.aircraftParameters != null ? defn.aircraftParameters.StandardLoadouts : null;
                check("cargo.presets", presets != null && presets.Length == CargoContract.PresetCount, (presets?.Length ?? -1).ToString(), CargoContract.PresetCount.ToString());
                if (presets != null) PresetNames(presets, check);
                else check("cargo.presetNames", false, "no StandardLoadouts", "15 presets");
                check("cargo.mounts", missingMounts.Count == 0, missingMounts.Count == 0 ? "all resolved" : string.Join(",", missingMounts), "all resolved");
                check("cargo.fields", missingFields.Count == 0, missingFields.Count == 0 ? "all resolved" : string.Join(",", missingFields), "all resolved");
                var clams = CargoContract.PartComponents<Mi26Clamshell>(aircraft).ToArray();
                check("cargo.clamshells", clams.Length == CargoContract.ClamshellCount, clams.Length.ToString(), CargoContract.ClamshellCount.ToString());
                check("cargo.guard", guard && guard.ramp && guard.tailSkid, guard ? "ramp " + (bool)guard.ramp + " skid " + (bool)guard.tailSkid + " pivot " + (bool)guard.skidPivot : "none", "ramp True skid True");
                // Hinged-door damage rule on Ramp + ClamshellL/R (item 4); the private members it needs.
                var dd = CargoContract.PartComponents<Mi26DoorDamage>(aircraft).ToArray();
                int wantDoors = 1 + clams.Count(c => c && !c.fallback);
                var ddMiss = Mi26DoorDamage.MissingFields().ToList();
                check("cargo.doorDamage", dd.Length == wantDoors && ddMiss.Count == 0,
                    dd.Length + "/" + wantDoors + (ddMiss.Count == 0 ? "" : " missing " + string.Join(",", ddMiss)), wantDoors + "/" + wantDoors);
                // Lane L5b rows that Mi26SelfTest reaches through this one entry point (3-arg LzGuard API, want "").
                Mi26LzGuard.SelfTest((id, ok, got) => check(id, ok, got, ""));
                // RULINGS-F5 F5-7 (FX-14): the cockpit rows are IN the atSpawn gate (the fix pass lost every instance's
                // MFD/needle tables while the prefab log looked healthy); Mi26Cockpit.SelfTest also logs MI26_COCKPIT_BIND
                // phase "instance" with the instance counts.
                try { Mi26Cockpit.SelfTest(aircraft, check); }
                catch (Exception ce) { check("cockpit.selftest", false, ce.GetType().Name + ": " + ce.Message, "no exception"); }
            }
            catch (Exception e) { check("cargo.selftest", false, e.GetType().Name + ": " + e.Message, "no exception"); }
        }

        // Game 0.35 hold rows: cargo.hold (set 0 has the contract size and payload, sits in the middle of the floor and offers the
        // one vanilla cargo mount; no other set offers cargo), cargo.holdLoads (every preset load fits, nothing dropped),
        // cargo.holdRule (the roof rule reaches UnitCargo.TryAddUnit and CargoManagerUI.AllowedAndFits).
        static void HoldRows(Aircraft aircraft, HardpointSet[] sets, Action<string, bool, string, string> check)
        {
            var size = CargoContract.HoldSize;
            string want = "size " + ArtS(size) + " payload " + F1(CargoContract.HoldPayload) + " art " + ArtS(CargoContract.HoldArt) + " options null," + HoldMountKey + ", cargo sets 1";
            if (sets == null || sets.Length <= CargoContract.HoldSet) check("cargo.hold", false, "no set " + CargoContract.HoldSet, want);
            else
            {
                var set = sets[CargoContract.HoldSet];
                var tf = set.hardpoints != null && set.hardpoints.Count > 0 ? set.hardpoints[0].transform : null;
                var part = tf ? set.hardpoints[0].part : null;
                // measured in the hold part's frame: the hull flexes at spawn, the part and its hardpoint do not
                Vector3 art = tf ? CargoContract.Art(aircraft.transform.InverseTransformPoint(tf.position)) : Vector3.zero;
                int cargoSets = sets.Count(s => s.weaponOptions != null && s.weaponOptions.Any(m => m && m.Cargo));
                int own = set.weaponOptions != null ? set.weaponOptions.Count(m => m && m.Cargo) : 0;
                bool ok = part && own == 1 && cargoSets == 1 && (set.dimensions - size).magnitude < .001f && set.massLimit == CargoContract.HoldPayload &&
                          (art - CargoContract.HoldArt).magnitude < .05f;
                check("cargo.hold", ok, "size " + ArtS(set.dimensions) + " payload " + F1(set.massLimit) + " art " + ArtS(art) + " cargo options " + own + ", cargo sets " + cargoSets, want);
            }
            var units = UnitMap();
            var lost = new List<string>();
            var loads = new List<string>();
            for (int i = 0; i < CargoContract.PresetCount; i++)
            {
                var load = HoldLoad(CargoContract.PresetSlots(i), units, i.ToString(CultureInfo.InvariantCulture), lost);
                if (load.Count > 0) loads.Add(i + ":" + string.Join("+", load.Select(d => d.jsonKey)));
            }
            check("cargo.holdLoads", lost.Count == 0 && droppedLoads.Count == 0 && loads.Count > 0,
                string.Join(" ", loads) + (lost.Count + droppedLoads.Count == 0 ? "" : " dropped " + string.Join(",", lost.Concat(droppedLoads).Distinct())), "all preset units fit");
            bool Patched(Type t, string n)
            {
                var m = AccessTools.Method(t, n);
                var info = m != null ? Harmony.GetPatchInfo(m) : null;
                return info != null && info.Owners.Contains(Mi26Constants.Identity.PluginGuid);
            }
            bool add = Patched(typeof(UnitCargo), nameof(UnitCargo.TryAddUnit)), list = Patched(typeof(CargoManagerUI), nameof(CargoManagerUI.AllowedAndFits));
            check("cargo.holdRule", add && list, "TryAddUnit " + add + " AllowedAndFits " + list, "TryAddUnit True AllowedAndFits True");
        }

        // cargo.rampOnHinge (F1-2, D-SELFTEST A6.2): the pivot the physics really uses. In complex physics the CargoRamp
        // HingeJoint (movingJoints[0], created by SetHingeJoint) pivots at rp.TransformPoint(anchor) about
        // rp.TransformDirection(axis). In simple physics there is no joint (the part hangs under CargoRamp.hingeAnchor):
        // pivot = rp.position, logged joint=none. Compared in the attachedPart (AftBody) frame with MI26_RampHingeRef (the
        // contract hinge placed on AftBody at build). cargo.hingeAnchor checks the anchor itself the same way.
        static void RampOnHinge(Aircraft aircraft, CargoRamp ramp, Action<string, bool, string, string> check)
        {
            var root = aircraft.transform;
            var rp = ramp.transform;
            var aft = Get<AeroPart>(ramp, "attachedPart");
            var rampPart = Get<AeroPart>(ramp, "rampPart");
            HingeJoint hj = DoorJoints.Hinge(rampPart ? rampPart : rp.GetComponent<AeroPart>());
            if (hj && aft && hj.connectedBody != aft.rb) hj = null;
            var hingeRef = aft ? FindDeep(aft.transform, "MI26_RampHingeRef") : null;
            Vector3 pivotW = hj ? rp.TransformPoint(hj.anchor) : rp.position;
            Vector3 axisW = hj ? rp.TransformDirection(hj.axis) : rp.right;
            Vector3 wantW = hingeRef ? hingeRef.position : root.TransformPoint(CargoContract.Local(CargoContract.RampHingeArt));
            Quaternion wantRot = hingeRef ? hingeRef.rotation : root.rotation;
            var frame = aft ? aft.transform : root;
            float err = (frame.InverseTransformPoint(pivotW) - frame.InverseTransformPoint(wantW)).magnitude;
            // F7 (F7-DIAG R2): axis vs the AftBody-carried reference (wantRot = hingeRef.rotation; root.rotation when there is
            // no ref, i.e. unchanged there); the root-frame angle (aft-section flex) is logged as axisRootDeg, not gated.
            float axisErr = RampHingeAxis.ErrDeg(axisW, wantRot);
            float axisRootDeg = RampHingeAxis.RootErrDeg(axisW, root.rotation);
            float rotErr = Quaternion.Angle(rp.rotation, wantRot);
            string joint = hj ? "HingeJoint->" + (aft ? aft.name : "?") : "none";
            check("cargo.rampOnHinge", RampHingeAxis.Ok(err, axisErr, rotErr),
                "pivotArt=" + ArtS(CargoContract.Art(root.InverseTransformPoint(pivotW))) + " originArt=" + ArtS(CargoContract.Art(root.InverseTransformPoint(rp.position))) +
                " err=" + F3(err) + " axisErr=" + F3(axisErr) + " rot=" + F3(rotErr) + " axisRootDeg=" + F3(axisRootDeg) +
                " joint=" + joint + " frame=" + (aft ? aft.name : "root") + (hingeRef ? "" : " ref=contract"),
                "pivotArt=" + ArtS(CargoContract.RampHingeArt) + " err<0.010 axisErr<0.5 rot<0.5");
            var anchor = Get<Transform>(ramp, "hingeAnchor");
            float posErr = anchor ? (frame.InverseTransformPoint(anchor.position) - frame.InverseTransformPoint(wantW)).magnitude : float.NaN;
            float dirErr = anchor ? RampHingeAxis.ErrDeg(anchor.forward, wantRot) : float.NaN;
            float angleErr = anchor ? Mathf.Abs(Mathf.DeltaAngle(anchor.localEulerAngles.z, Mi26CargoGuard.RampAngle(ramp))) : float.NaN;
            check("cargo.hingeAnchor", anchor && posErr < RampHingeAxis.PivotTolM && dirErr < RampHingeAxis.AxisTolDeg && angleErr < RampHingeAxis.RotTolDeg,
                anchor ? anchor.name + " err=" + F3(posErr) + " axisErr=" + F3(dirErr) + " angleErr=" + F3(angleErr) : "none",
                "MI26_RampHinge err<0.010 axisErr<0.5 angleErr<0.5");
        }

        // cargo.latchClosedPositive (F1-FIXLIST item 13; P2 task 5d): the closed-pose latch geometry check. CargoRamp.Closing
        // turns the ramp off once this dot is positive; if it were not at the closed angle, the ramp would never count as
        // closed. 0.35 has no latch joint: latched = the component is off, reported in got, not gated.
        static void LatchClosedPositive(CargoRamp ramp, Action<string, bool, string, string> check)
        {
            bool resolved = AccessTools.Field(typeof(CargoRamp), "rampLatch") != null && AccessTools.Field(typeof(CargoRamp), "fuselageLatch") != null;
            var rl = Get<Transform>(ramp, "rampLatch"); var fl = Get<Transform>(ramp, "fuselageLatch");
            float dot = rl && fl ? Vector3.Dot(rl.position - fl.position, fl.forward) : float.NaN;
            bool ok = resolved && rl && fl && dot > 0f;
            check("cargo.latchClosedPositive", ok,
                (!resolved ? "accessor unresolved" : !rl || !fl ? "latch transform null" : "dot=" + F3(dot)) + " latched=" + (Mi26CargoGuard.RampLatched(ramp) ? "yes" : "no"),
                "dot>0");
        }

        // cargo.presetNames (F1-2, F1-FIXLIST item 2): names equal the contract for every index; a contract-enabled preset is
        // enabled; a contract-disabled preset without Armory slots is disabled; a contract-disabled preset WITH Armory slots is
        // valid only as shipped (disabled, every Armory slot empty) or restored by Armory.Runtime (enabled, every Armory slot
        // == Encyclopedia.WeaponLookup[key] by reference, or, for game 0.35 cargo, a load in the hold); its non-Armory slots stay
        // as built (BuildLoadouts: the contract native key's mount, or null). An enabled contract preset carries the contract
        // cargo in the hold and its other mounts in their slots. got/want list 'i:field got/want' per failing index.
        static void PresetNames(StandardLoadout[] presets, Action<string, bool, string, string> check)
        {
            var map = MountMap();
            var units = UnitMap();
            var hold = HoldMount();
            var lookup = Encyclopedia.WeaponLookup;
            var fails = new List<string>();
            int restored = 0, shipped = 0;
            int n = CargoContract.PresetCount;
            if (presets.Length != n) fails.Add("count:" + presets.Length + "/" + n);
            for (int i = 0; i < Math.Min(presets.Length, n); i++)
            {
                var p = presets[i];
                if (p == null) { fails.Add(i + ":preset null/present"); continue; }
                if (p.Name != CargoContract.PresetName(i)) fails.Add(i + ":name " + p.Name + "/" + CargoContract.PresetName(i));
                bool cDisabled = CargoContract.PresetDisabled(i);
                var arm = CargoContract.PresetArmorySlots(i);
                bool hasArmory = arm.Any(k => !string.IsNullOrEmpty(k));
                if (!cDisabled)
                {
                    if (p.disabled) fails.Add(i + ":disabled True/False");
                    var rows = p.loadout != null ? p.loadout.mounts : null;
                    if (rows == null) { fails.Add(i + ":loadout null/mounts"); continue; }
                    var slotsC = CargoContract.PresetSlots(i);
                    string wantLoad = string.Join("+", HoldLoad(slotsC, units, "", new List<string>()).Select(d => d.jsonKey));
                    var cargo = rows.Count > CargoContract.HoldSet ? rows[CargoContract.HoldSet] : Loadout.Mount.Empty;
                    string haveLoad = cargo.CargoLoad != null ? string.Join("+", cargo.CargoLoad.CarriedUnits) : "";
                    if (haveLoad != wantLoad || (wantLoad.Length > 0 && !ReferenceEquals(cargo.WeaponMount, hold))) fails.Add(i + ":hold " + haveLoad + "/" + wantLoad);
                    for (int s = 0; s < Math.Max(rows.Count, slotsC.Length); s++)
                    {
                        if (s == CargoContract.HoldSet) continue;
                        string key = s < slotsC.Length && !IsOldCargo(slotsC[s], out _) ? slotsC[s] : null;
                        WeaponMount m = null;
                        if (!string.IsNullOrEmpty(key)) map.TryGetValue(key, out m);
                        var got = s < rows.Count ? rows[s].WeaponMount : null;
                        if (!ReferenceEquals(got, m)) fails.Add(i + ":slot" + s + " " + (got ? got.jsonKey : "null") + "/" + (m ? m.jsonKey : key ?? "null"));
                    }
                    continue;
                }
                if (!hasArmory) { if (!p.disabled) fails.Add(i + ":disabled False/True"); continue; }
                var w = p.loadout != null ? p.loadout.Weapons() : null;
                if (w == null) { fails.Add(i + ":loadout null/weapons"); continue; }
                var armLoad = p.loadout.mounts.Count > CargoContract.HoldSet ? p.loadout.mounts[CargoContract.HoldSet].CargoLoad : null;
                bool holdFilled = armLoad != null && armLoad.CarriedUnits.Count > 0;      // Armory cargo delivered as a hold load
                var nat = CargoContract.PresetSlots(i);
                var slotFails = new List<string>();
                bool allEmpty = true, allFilled = true;
                for (int s = 0; s < arm.Length; s++)
                {
                    var have = s < w.Count ? w[s] : null;
                    string haveKey = have ? have.jsonKey : "null";
                    if (string.IsNullOrEmpty(arm[s]))
                    {
                        if (s == CargoContract.HoldSet && holdFilled) continue;
                        // non-Armory slot: unchanged from BuildLoadouts
                        string nk = s < nat.Length ? nat[s] : null;
                        WeaponMount wantM = null;
                        if (!string.IsNullOrEmpty(nk)) map.TryGetValue(nk, out wantM);
                        if (!ReferenceEquals(have, wantM)) slotFails.Add(i + ":slot" + s + " " + haveKey + "/" + (wantM ? wantM.jsonKey : nk ?? "null"));
                        continue;
                    }
                    if (have) allEmpty = false;
                    WeaponMount m = null;
                    bool hit = lookup != null && lookup.TryGetValue(arm[s], out m) && m;
                    if (!hit || !ReferenceEquals(have, m)) allFilled = false;
                }
                fails.AddRange(slotFails);
                if (p.disabled)
                {
                    if (allEmpty) shipped++;
                    else fails.Add(i + ":shipped-state disabled with armory slots filled [" + Slots(w, arm, lookup) + "]/empty");
                }
                else
                {
                    if (allFilled || holdFilled) restored++;
                    else fails.Add(i + ":restored-state enabled slots [" + Slots(w, arm, lookup) + "]/[" + string.Join(",", arm.Select(k => k ?? "-")) + "]"
                        + (lookup == null ? " WeaponLookup=null" : ""));
                }
            }
            bool ok = fails.Count == 0;
            check("cargo.presetNames", ok,
                ok ? n + " ok (" + restored + " armory-restored, " + shipped + " shipped)" : string.Join("; ", fails),
                ok ? n + " names+state per contract" : "names+enabled per contract; armory presets shipped(disabled, empty) or restored(enabled, WeaponLookup refs)");
        }

        // Armory slots as "set=key"; "(notLookup)" marks a mount that is not the Encyclopedia.WeaponLookup object of its key.
        static string Slots(List<WeaponMount> w, string[] arm, Dictionary<string, WeaponMount> lookup)
        {
            var parts = new List<string>();
            for (int s = 0; s < arm.Length; s++)
            {
                if (string.IsNullOrEmpty(arm[s])) continue;
                var have = s < w.Count ? w[s] : null;
                WeaponMount reg = null;
                bool registered = have && lookup != null && lookup.TryGetValue(have.jsonKey ?? "", out reg) && ReferenceEquals(reg, have);
                parts.Add(s + "=" + (have ? have.jsonKey + (registered ? "" : "(notLookup)") : "null"));
            }
            return string.Join(",", parts);
        }

        // MI26_CARGOMAP (F1-FIXLIST item 8 / P2 task 8): one line at spawn naming, for every weapon station, the hardpoint set
        // each mount sits on, its aircraft-root local and art position, the mount key and, for the hold, the carried units with
        // their place on the floor. Slot s of a loadout lands on hardpointSets[s] (Mi26Cargo.BuildSets keeps the contract order).
        static void CargoMap(Aircraft aircraft)
        {
            var root = aircraft.transform;
            var sets = aircraft.weaponManager ? aircraft.weaponManager.hardpointSets : null;
            var rows = new List<CargoLog.RawJson>();
            var stations = aircraft.weaponStations;
            if (stations != null)
                foreach (var st in stations)
                {
                    if (st == null || st.Weapons == null) continue;
                    foreach (var w in st.Weapons)
                    {
                        if (!w) continue;
                        int set = -1; string setName = null, mountKey = null;
                        if (sets != null)
                            for (int i = 0; i < sets.Length && set < 0; i++)
                                foreach (var hp in sets[i].hardpoints)
                                    if (hp != null && hp.transform && w.transform.IsChildOf(hp.transform))
                                    { set = i; setName = sets[i].name; mountKey = sets[i].mount.WeaponMount ? sets[i].mount.WeaponMount.jsonKey : null; break; }
                        var local = root.InverseTransformPoint(w.transform.position);
                        List<string> carried = null;
                        if (w is UnitCargo hold)
                        {
                            carried = new List<string>();
                            for (int k = 0, n = Cargo035.Count(hold); k < n; k++)
                            {
                                var u = Cargo035.Peek(hold, k);
                                if (u) carried.Add((Cargo035.Def(u) ? Cargo035.Def(u).jsonKey : "?") + "@" + ArtS(CargoContract.Art(root.InverseTransformPoint(u.transform.position))));
                            }
                        }
                        rows.Add(new CargoLog.RawJson(CargoLog.Json("station", (int)st.Number, "info", st.WeaponInfo ? st.WeaponInfo.name : null,
                            "cargo", st.Cargo, "set", set, "setName", setName, "mount", mountKey, "weapon", w.name, "local", local, "art", CargoContract.Art(local), "carried", carried, "massKg", w is UnitCargo c ? c.currentMass : (float?)null)));
                    }
                }
            CargoLog.Line("MI26_CARGOMAP", "who", CargoContract.Who(aircraft), "unitId", CargoContract.UnitId(aircraft), "stations", stations?.Count ?? 0, "mounts", rows);
        }

        // Roof rule (rulings B1-2/3): the hold refuses a unit drawn taller than the hold, and the cargo screen, the mission
        // editor and the AI load check (all through AllowedAndFits) do not offer it.
        [HarmonyPatch(typeof(UnitCargo), nameof(UnitCargo.TryAddUnit))]
        static class RoofAdd
        {
            static bool Prefix(UnitCargo __instance, UnitDefinition unit, ref bool __result)
            {
                try
                {
                    if (!unit || !IsHold(__instance.CargoLimits) || UnderRoof(unit)) return true;
                    var owner = __instance.GetAircraft();
                    if (!owner || !owner.definition || owner.definition.jsonKey != CargoContract.Key) return true;
                    CargoLog.Line("MI26_CARGO", "ev", "tooTall", "who", CargoContract.Who(owner), "unitId", CargoContract.UnitId(owner),
                        "unit", unit.jsonKey, "drawnTop", DrawnTop(unit), "holdHeight", CargoContract.HoldSize.y);
                    __result = false;
                    return false;
                }
                catch (Exception e) { CargoLog.Error("Mi26Cargo.RoofAdd", e); return true; }
            }
        }

        [HarmonyPatch(typeof(CargoManagerUI), nameof(CargoManagerUI.AllowedAndFits))]
        static class RoofList
        {
            static void Postfix(CargoLimits cargo, UnitDefinition item, ref bool __result)
            {
                try { if (__result && item && IsHold(cargo) && !UnderRoof(item)) __result = false; }
                catch (Exception e) { CargoLog.Error("Mi26Cargo.RoofList", e); }
            }
        }

        // A set whose only option is "empty" stays in the array for its index, but has no row on the loadout screen.
        [HarmonyPatch(typeof(LoadoutSelector), nameof(LoadoutSelector.ShowHardpoints))]
        static class HideEmptySets
        {
            static void Postfix(Aircraft ___aircraft, List<WeaponSelector> ___weaponSelectors)
            {
                try
                {
                    if (!___aircraft || !___aircraft.definition || ___aircraft.definition.jsonKey != CargoContract.Key || !___aircraft.weaponManager) return;
                    var sets = ___aircraft.weaponManager.hardpointSets;
                    for (int i = 0; ___weaponSelectors != null && sets != null && i < sets.Length && i < ___weaponSelectors.Count; i++)
                        if (___weaponSelectors[i] && (sets[i].weaponOptions == null || !sets[i].weaponOptions.Any(m => m))) ___weaponSelectors[i].SetHidden(true);
                }
                catch (Exception e) { CargoLog.Error("Mi26Cargo.HideEmptySets", e); }
            }
        }

        // parts[].native: "root" keeps the aircraft GameObject, "clone:*" is named after the art part, else the native name.
        static string GameObjectName(string art, Aircraft aircraft)
        {
            foreach (var p in Mi26Constants.Parts)
                if (p.Name == art)
                    return p.Native == "root" ? aircraft.name : p.Native != null && p.Native.StartsWith("clone:", StringComparison.Ordinal) ? p.Name : p.Native;
            return art;
        }

        // Capture the Encyclopedia before L5a's Register prefix runs (Encyclopedia.i may be unset inside AfterLoad).
        [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[0])]
        static class CaptureEncyclopedia
        {
            [HarmonyPriority(Priority.First)]
            static void Prefix(Encyclopedia __instance) { Encyclopedia = __instance; }
        }
    }
}
