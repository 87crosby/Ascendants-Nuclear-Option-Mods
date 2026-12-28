// HC74RuntimeConfig: the per-aircraft data config BepInEx/config/<aircraft_key>.runtime.json (view runtime.binding.name_contract
// .runtime.config_file_pattern; schema design.json functional.runtime.config_schema, $id hc74.runtime/config.schema.json, embedded
// as Config/hc74.runtime.schema.json; default instance Config/HC74.runtime.json = design.json functional.runtime.config, both
// written by tools/export_config.py).
//
// Gate (view runtime.components / reqs section 3): the runtime acts on an aircraft only when definition.jsonKey equals the
// aircraft_key of a loaded, schema-valid, enabled instance. HC-77 is a second instance (functional.runtime.hc77 = "copy").
// R2 skeleton: root, frame, names and reverser are typed; every other section (doors, door_keybind, guards, rapid_dragon,
// release_cg_warning, high_lift, ground_spoilers, spawn, mass, ai, crew) is schema-checked and kept as the parsed tree (Raw) for
// the R3 / R4 features. No Unity or game types: tested offline (rounds/R2/runtime/config-test).
using System;
using System.Collections.Generic;
using System.IO;

namespace HC74Runtime
{
    public sealed class HC74FrameConfig
    {
        /// <summary>25 % MAC station (m), frame.S_AC.</summary>
        public float SAc;
        /// <summary>Fuselage reference line height (m), frame.Z_FRL.</summary>
        public float ZFrl;
    }

    public sealed class HC74NamesConfig
    {
        public string RearRamp, FrontRamp, UpperHatch, NoseVisor, PalletMountPrefix;
        public string[] FrontLeaves, RearExitHardpoints, FrontExitHardpoints, MainGears, Nozzles;
    }

    public sealed class HC74ReverserConfig
    {
        public float ForceFactor, BrakeMin, ThrottleMin, RadarAltMaxM, LatchSpeedMinMps, DeployRate, RetractRate;
    }

    public sealed class HC74RuntimeConfig
    {
        public const string SupportedSchemaVersion = "1.0";
        public const string FileSuffix = ".runtime.json";

        public string SourcePath { get; internal set; }
        public string SchemaVersion { get; private set; }
        public string AircraftKey { get; private set; }
        public bool Enabled { get; private set; }
        /// <summary>First 16 hex digits of the design sha256 the config was exported from (design_sha256_16).</summary>
        public string DesignSha16 { get; private set; }
        public HC74FrameConfig Frame { get; private set; }
        public HC74NamesConfig Names { get; private set; }
        public HC74ReverserConfig Reverser { get; private set; }
        /// <summary>The whole parsed document (Dictionary / List / double / string / bool / null).</summary>
        public Dictionary<string, object> Raw { get; private set; }

        /// <summary>Section of the parsed document by dotted path (R3 / R4 features read their blocks through this).</summary>
        public Dictionary<string, object> Section(string path) => HC74Json.Obj(Raw, path);

        /// <summary>Build the typed view of a document that already passed the schema.</summary>
        public static HC74RuntimeConfig FromValidated(Dictionary<string, object> doc, string sourcePath)
        {
            var c = new HC74RuntimeConfig
            {
                Raw = doc,
                SourcePath = sourcePath,
                SchemaVersion = HC74Json.Str(doc, "schema_version"),
                AircraftKey = HC74Json.Str(doc, "aircraft_key"),
                Enabled = HC74Json.Bool(doc, "enabled", false),
                DesignSha16 = HC74Json.Str(doc, "design_sha256_16"),
                Frame = new HC74FrameConfig { SAc = HC74Json.Float(doc, "frame.S_AC", 0f), ZFrl = HC74Json.Float(doc, "frame.Z_FRL", 0f) },
                Names = new HC74NamesConfig
                {
                    RearRamp = HC74Json.Str(doc, "names.rear_ramp"),
                    FrontRamp = HC74Json.Str(doc, "names.front_ramp"),
                    UpperHatch = HC74Json.Str(doc, "names.upper_hatch"),
                    NoseVisor = HC74Json.Str(doc, "names.nose_visor"),
                    PalletMountPrefix = HC74Json.Str(doc, "names.pallet_mount_prefix"),
                    FrontLeaves = HC74Json.Strings(doc, "names.front_leaves"),
                    RearExitHardpoints = HC74Json.Strings(doc, "names.rear_exit_hardpoints"),
                    FrontExitHardpoints = HC74Json.Strings(doc, "names.front_exit_hardpoints"),
                    MainGears = HC74Json.Strings(doc, "names.main_gears"),
                    Nozzles = HC74Json.Strings(doc, "names.nozzles"),
                },
                Reverser = new HC74ReverserConfig
                {
                    ForceFactor = HC74Json.Float(doc, "reverser.force_factor", 0f),
                    BrakeMin = HC74Json.Float(doc, "reverser.brake_min", 0.99f),
                    ThrottleMin = HC74Json.Float(doc, "reverser.throttle_min", 0.25f),
                    RadarAltMaxM = HC74Json.Float(doc, "reverser.radarAlt_max_m", 2f),
                    LatchSpeedMinMps = HC74Json.Float(doc, "reverser.latch_speed_min_mps", 3f),
                    DeployRate = HC74Json.Float(doc, "reverser.deploy_rate", 1f),
                    RetractRate = HC74Json.Float(doc, "reverser.retract_rate", 1f),
                },
            };
            return c;
        }

        /// <summary>Differences between this instance's names block and the compiled HC74Names (HC74 key only; empty = agree).</summary>
        public List<string> CompareWithCompiledNames()
        {
            var d = new List<string>();
            if (AircraftKey != HC74Names.DefinitionKey || Names == null) return d;
            void One(string what, string cfg, string compiled) { if (cfg != compiled) d.Add($"names.{what} '{cfg}' != compiled '{compiled}'"); }
            void Many(string what, string[] cfg, string[] compiled)
            {
                if (cfg == null || cfg.Length != compiled.Length) { d.Add($"names.{what}: {cfg?.Length ?? 0} entries != compiled {compiled.Length}"); return; }
                for (int k = 0; k < cfg.Length; k++) if (cfg[k] != compiled[k]) d.Add($"names.{what}[{k}] '{cfg[k]}' != compiled '{compiled[k]}'");
            }
            One("rear_ramp", Names.RearRamp, HC74Names.Ramp);
            One("front_ramp", Names.FrontRamp, HC74Names.FrontRamp);
            One("upper_hatch", Names.UpperHatch, HC74Names.UpperHatch);
            One("nose_visor", Names.NoseVisor, HC74Names.NoseVisor);
            One("pallet_mount_prefix", Names.PalletMountPrefix, HC74Names.PalletMountPrefix);
            Many("front_leaves", Names.FrontLeaves, HC74Names.FrontLeaves);
            Many("main_gears", Names.MainGears, HC74Names.MainGear);
            Many("nozzles", Names.Nozzles, HC74Names.EngineNacelles);
            var rear = new List<string>();
            foreach (int s in HC74Names.RearCargoSets) rear.AddRange(HC74Names.HardpointTransforms[s]);
            Many("rear_exit_hardpoints", Names.RearExitHardpoints, rear.ToArray());
            var front = new List<string>();
            foreach (int s in HC74Names.FrontCargoSets) front.AddRange(HC74Names.HardpointTransforms[s]);
            Many("front_exit_hardpoints", Names.FrontExitHardpoints, front.ToArray());
            return d;
        }
    }

    /// <summary>All config instances found in one folder, keyed by aircraft_key.</summary>
    public sealed class HC74RuntimeConfigSet
    {
        readonly Dictionary<string, HC74RuntimeConfig> byKey = new Dictionary<string, HC74RuntimeConfig>(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, HC74RuntimeConfig> ByKey => byKey;
        /// <summary>Files rejected (path -> reason), for the status log and tests.</summary>
        public readonly List<KeyValuePair<string, string>> Rejected = new List<KeyValuePair<string, string>>();
        /// <summary>Path of the default file written on first start, or null.</summary>
        public string WroteDefault { get; private set; }

        /// <summary>The enabled instance for a definition jsonKey, or null (the aircraft then stays fully native).</summary>
        public HC74RuntimeConfig ForKey(string jsonKey) =>
            jsonKey != null && byKey.TryGetValue(jsonKey, out var c) && c.Enabled ? c : null;

        public int EnabledCount { get { int n = 0; foreach (var c in byKey.Values) if (c.Enabled) n++; return n; } }

        /// <summary>
        /// Load every "*.runtime.json" in <paramref name="folder"/>. When no file named "&lt;defaultKey&gt;.runtime.json" exists, the
        /// shipped default text is written there first (never overwritten). A file that fails to parse or validate is rejected as a
        /// whole (its aircraft stays native); a second file with the same aircraft_key is rejected.
        /// </summary>
        public static HC74RuntimeConfigSet Load(string folder, string schemaText, string defaultKey, string defaultText,
            Action<string> info, Action<string> warn)
        {
            var set = new HC74RuntimeConfigSet();
            object schema;
            try { schema = HC74Json.Parse(schemaText); }
            catch (Exception e) { warn?.Invoke("embedded config schema unreadable, no aircraft is enabled: " + e.Message); return set; }

            if (string.IsNullOrEmpty(folder)) { warn?.Invoke("no config folder"); return set; }
            try
            {
                Directory.CreateDirectory(folder);
                string def = Path.Combine(folder, defaultKey + HC74RuntimeConfig.FileSuffix);
                if (!File.Exists(def) && !string.IsNullOrEmpty(defaultText))
                {
                    File.WriteAllText(def, defaultText);
                    set.WroteDefault = def;
                    info?.Invoke("wrote the default data config " + def);
                }
            }
            catch (Exception e) { warn?.Invoke("default data config not written: " + e.Message); }

            string[] files;
            try { files = Directory.GetFiles(folder, "*" + HC74RuntimeConfig.FileSuffix); }
            catch (Exception e) { warn?.Invoke("config folder not readable: " + e.Message); return set; }
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            foreach (var path in files)
            {
                string reason = set.LoadOne(path, schema, out var cfg);
                if (reason != null) { set.Rejected.Add(new KeyValuePair<string, string>(path, reason)); warn?.Invoke($"{Path.GetFileName(path)} rejected: {reason}"); continue; }
                info?.Invoke($"{Path.GetFileName(path)}: aircraft_key {cfg.AircraftKey}, enabled {cfg.Enabled}, design {cfg.DesignSha16}");
                foreach (var m in cfg.CompareWithCompiledNames()) warn?.Invoke($"{Path.GetFileName(path)}: {m} (the config value is used)");
            }
            return set;
        }

        /// <summary>Parse + validate + register one text (also used by the offline test). Returns null or the rejection reason.</summary>
        public string LoadText(string text, string sourcePath, object schema, out HC74RuntimeConfig cfg)
        {
            cfg = null;
            object doc;
            try { doc = HC74Json.Parse(text); }
            catch (HC74JsonException e) { return e.Message; }
            var errors = HC74ConfigSchema.Validate(schema, doc);
            if (errors.Count > 0)
                return $"{errors.Count} schema problem(s): " + string.Join("; ", errors.GetRange(0, Math.Min(errors.Count, 5)))
                    + (errors.Count > 5 ? "; ..." : "");
            cfg = HC74RuntimeConfig.FromValidated((Dictionary<string, object>)doc, sourcePath);
            if (cfg.SchemaVersion != HC74RuntimeConfig.SupportedSchemaVersion) { var v = cfg.SchemaVersion; cfg = null; return "schema_version " + v + " unsupported"; }
            if (byKey.ContainsKey(cfg.AircraftKey)) { var k = cfg.AircraftKey; cfg = null; return "aircraft_key " + k + " already loaded from " + byKey[k].SourcePath; }
            byKey.Add(cfg.AircraftKey, cfg);
            return null;
        }

        string LoadOne(string path, object schema, out HC74RuntimeConfig cfg)
        {
            cfg = null;
            string text;
            try { text = File.ReadAllText(path); }
            catch (Exception e) { return "not readable: " + e.Message; }
            return LoadText(text, path, schema, out cfg);
        }
    }
}
