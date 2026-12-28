// HC77RuntimeConfig: the per-aircraft data config BepInEx/config/<aircraft_key>.runtime.json (view runtime.binding.name_contract
// .runtime.config_file_pattern; schema design.json functional.runtime.config_schema, $id hc77.runtime/config.schema.json, embedded
// as Config/hc77.runtime.schema.json; default instance Config/HC77.runtime.json = design.json functional.runtime.config, both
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

namespace HC77Runtime
{
    public sealed class HC77FrameConfig
    {
        /// <summary>25 % MAC station (m), frame.S_AC.</summary>
        public float SAc;
        /// <summary>Fuselage reference line height (m), frame.Z_FRL.</summary>
        public float ZFrl;
    }

    public sealed class HC77NamesConfig
    {
        public string RearRamp, FrontRamp, UpperHatch, NoseVisor, PalletMountPrefix;
        public string[] FrontLeaves, RearExitHardpoints, FrontExitHardpoints, MainGears, Nozzles;
    }

    public sealed class HC77ReverserConfig
    {
        public float ForceFactor, BrakeMin, ThrottleMin, RadarAltMaxM, LatchSpeedMinMps, DeployRate, RetractRate;
    }

    public sealed class HC77RuntimeConfig
    {
        public const string SupportedSchemaVersion = "1.0";
        public const string FileSuffix = ".runtime.json";

        public string SourcePath { get; internal set; }
        public string SchemaVersion { get; private set; }
        public string AircraftKey { get; private set; }
        public bool Enabled { get; private set; }
        /// <summary>First 16 hex digits of the design sha256 the config was exported from (design_sha256_16).</summary>
        public string DesignSha16 { get; private set; }
        public HC77FrameConfig Frame { get; private set; }
        public HC77NamesConfig Names { get; private set; }
        public HC77ReverserConfig Reverser { get; private set; }
        /// <summary>The whole parsed document (Dictionary / List / double / string / bool / null).</summary>
        public Dictionary<string, object> Raw { get; private set; }
        /// <summary>HC-77 R4 lane K (DECISIONS R3-4): why this file's mass block was replaced by the DLL's embedded one
        /// (HC77MassLogic.GuardTailRows), or null when the file's own rows are used.</summary>
        public string TailRowsFallback { get; internal set; }

        /// <summary>Section of the parsed document by dotted path (R3 / R4 features read their blocks through this).</summary>
        public Dictionary<string, object> Section(string path) => HC77Json.Obj(Raw, path);

        /// <summary>Build the typed view of a document that already passed the schema.</summary>
        public static HC77RuntimeConfig FromValidated(Dictionary<string, object> doc, string sourcePath)
        {
            var c = new HC77RuntimeConfig
            {
                Raw = doc,
                SourcePath = sourcePath,
                SchemaVersion = HC77Json.Str(doc, "schema_version"),
                AircraftKey = HC77Json.Str(doc, "aircraft_key"),
                Enabled = HC77Json.Bool(doc, "enabled", false),
                DesignSha16 = HC77Json.Str(doc, "design_sha256_16"),
                Frame = new HC77FrameConfig { SAc = HC77Json.Float(doc, "frame.S_AC", 0f), ZFrl = HC77Json.Float(doc, "frame.Z_FRL", 0f) },
                Names = new HC77NamesConfig
                {
                    RearRamp = HC77Json.Str(doc, "names.rear_ramp"),
                    FrontRamp = HC77Json.Str(doc, "names.front_ramp"),
                    UpperHatch = HC77Json.Str(doc, "names.upper_hatch"),
                    NoseVisor = HC77Json.Str(doc, "names.nose_visor"),
                    PalletMountPrefix = HC77Json.Str(doc, "names.pallet_mount_prefix"),
                    FrontLeaves = HC77Json.Strings(doc, "names.front_leaves"),
                    RearExitHardpoints = HC77Json.Strings(doc, "names.rear_exit_hardpoints"),
                    FrontExitHardpoints = HC77Json.Strings(doc, "names.front_exit_hardpoints"),
                    MainGears = HC77Json.Strings(doc, "names.main_gears"),
                    Nozzles = HC77Json.Strings(doc, "names.nozzles"),
                },
                Reverser = new HC77ReverserConfig
                {
                    ForceFactor = HC77Json.Float(doc, "reverser.force_factor", 0f),
                    BrakeMin = HC77Json.Float(doc, "reverser.brake_min", 0.99f),
                    ThrottleMin = HC77Json.Float(doc, "reverser.throttle_min", 0.25f),
                    RadarAltMaxM = HC77Json.Float(doc, "reverser.radarAlt_max_m", 2f),
                    LatchSpeedMinMps = HC77Json.Float(doc, "reverser.latch_speed_min_mps", 3f),
                    DeployRate = HC77Json.Float(doc, "reverser.deploy_rate", 1f),
                    RetractRate = HC77Json.Float(doc, "reverser.retract_rate", 1f),
                },
            };
            return c;
        }

        /// <summary>Differences between this instance's names block and the compiled HC77Names (HC77 key only; empty = agree).</summary>
        public List<string> CompareWithCompiledNames()
        {
            var d = new List<string>();
            if (AircraftKey != HC77Names.DefinitionKey || Names == null) return d;
            void One(string what, string cfg, string compiled) { if (cfg != compiled) d.Add($"names.{what} '{cfg}' != compiled '{compiled}'"); }
            void Many(string what, string[] cfg, string[] compiled)
            {
                if (cfg == null || cfg.Length != compiled.Length) { d.Add($"names.{what}: {cfg?.Length ?? 0} entries != compiled {compiled.Length}"); return; }
                for (int k = 0; k < cfg.Length; k++) if (cfg[k] != compiled[k]) d.Add($"names.{what}[{k}] '{cfg[k]}' != compiled '{compiled[k]}'");
            }
            One("rear_ramp", Names.RearRamp, HC77Names.Ramp);
            One("front_ramp", Names.FrontRamp, HC77Names.FrontRamp);
            One("upper_hatch", Names.UpperHatch, HC77Names.UpperHatch);
            One("nose_visor", Names.NoseVisor, HC77Names.NoseVisor);
            One("pallet_mount_prefix", Names.PalletMountPrefix, HC77Names.PalletMountPrefix);
            Many("front_leaves", Names.FrontLeaves, HC77Names.FrontLeaves);
            Many("main_gears", Names.MainGears, HC77Names.MainGear);
            Many("nozzles", Names.Nozzles, HC77Names.EngineNacelles);
            var rear = new List<string>();
            foreach (int s in HC77Names.RearCargoSets) rear.AddRange(HC77Names.HardpointTransforms[s]);
            Many("rear_exit_hardpoints", Names.RearExitHardpoints, rear.ToArray());
            var front = new List<string>();
            foreach (int s in HC77Names.FrontCargoSets) front.AddRange(HC77Names.HardpointTransforms[s]);
            Many("front_exit_hardpoints", Names.FrontExitHardpoints, front.ToArray());
            return d;
        }
    }

    /// <summary>All config instances found in one folder, keyed by aircraft_key.</summary>
    public sealed class HC77RuntimeConfigSet
    {
        readonly Dictionary<string, HC77RuntimeConfig> byKey = new Dictionary<string, HC77RuntimeConfig>(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, HC77RuntimeConfig> ByKey => byKey;
        /// <summary>Files rejected (path -> reason), for the status log and tests.</summary>
        public readonly List<KeyValuePair<string, string>> Rejected = new List<KeyValuePair<string, string>>();
        /// <summary>Path of the default file written on first start, or null.</summary>
        public string WroteDefault { get; private set; }
        /// <summary>HC-77 R1 (lane B): when set, a file whose aircraft_key differs is rejected (HC77.Runtime acts only on HC77).</summary>
        public string OnlyKey { get; set; }
        /// <summary>HC-77 R2a (lane S, review RV-09): why <see cref="LoadOwn"/> enabled no aircraft at all, or null.</summary>
        public string RefusedReason { get; private set; }

        /// <summary>HC-77 R2a (RV-09): the top-level &lt;configRoot&gt;/&lt;key&gt;.runtime.json when it exists (HC-74's live DLL would load it and
        /// act on that aircraft too), else null.</summary>
        public static string TopLevelConflict(string configRoot, string key)
        {
            if (string.IsNullOrEmpty(configRoot) || string.IsNullOrEmpty(key)) return null;
            string p = Path.Combine(configRoot, key + HC77RuntimeConfig.FileSuffix);
            return File.Exists(p) ? p : null;
        }

        /// <summary>
        /// HC-77 R2a (RV-09): HC77Plugin's load. Refuses to enable ANY aircraft (empty set, <see cref="RefusedReason"/> set, nothing written)
        /// while a top-level &lt;configRoot&gt;/&lt;key&gt;.runtime.json exists; else <see cref="Load"/> on &lt;configRoot&gt;/&lt;subfolder&gt; with onlyKey = key.
        /// </summary>
        public static HC77RuntimeConfigSet LoadOwn(string configRoot, string subfolder, string schemaText, string key, string defaultText,
            Action<string> info, Action<string> warn)
        {
            string top = TopLevelConflict(configRoot, key);
            if (top != null)
                return new HC77RuntimeConfigSet { OnlyKey = key, RefusedReason = top + " exists at the top level of the config folder: HC-74's runtime "
                    + "loads it and would act on " + key + " aircraft, so " + key + ".Runtime enables no aircraft; delete it (" + key + " reads "
                    + subfolder + "/ only)." };
            return Load(Path.Combine(configRoot, subfolder), schemaText, key, defaultText, info, warn, onlyKey: key);
        }

        /// <summary>The enabled instance for a definition jsonKey, or null (the aircraft then stays fully native).</summary>
        public HC77RuntimeConfig ForKey(string jsonKey) =>
            jsonKey != null && byKey.TryGetValue(jsonKey, out var c) && c.Enabled ? c : null;

        public int EnabledCount { get { int n = 0; foreach (var c in byKey.Values) if (c.Enabled) n++; return n; } }

        /// <summary>
        /// Load every "*.runtime.json" in <paramref name="folder"/>. When no file named "&lt;defaultKey&gt;.runtime.json" exists, the
        /// shipped default text is written there first (never overwritten). A file that fails to parse or validate is rejected as a
        /// whole (its aircraft stays native); a second file with the same aircraft_key is rejected.
        /// </summary>
        public static HC77RuntimeConfigSet Load(string folder, string schemaText, string defaultKey, string defaultText,
            Action<string> info, Action<string> warn, string onlyKey = null)
        {
            var set = new HC77RuntimeConfigSet { OnlyKey = onlyKey };
            object schema;
            try { schema = HC77Json.Parse(schemaText); }
            catch (Exception e) { warn?.Invoke("embedded config schema unreadable, no aircraft is enabled: " + e.Message); return set; }

            if (string.IsNullOrEmpty(folder)) { warn?.Invoke("no config folder"); return set; }
            try
            {
                Directory.CreateDirectory(folder);
                string def = Path.Combine(folder, defaultKey + HC77RuntimeConfig.FileSuffix);
                if (!File.Exists(def) && !string.IsNullOrEmpty(defaultText))
                {
                    File.WriteAllText(def, defaultText);
                    set.WroteDefault = def;
                    info?.Invoke("wrote the default data config " + def);
                }
            }
            catch (Exception e) { warn?.Invoke("default data config not written: " + e.Message); }

            string[] files;
            try { files = Directory.GetFiles(folder, "*" + HC77RuntimeConfig.FileSuffix); }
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
        public string LoadText(string text, string sourcePath, object schema, out HC77RuntimeConfig cfg)
        {
            cfg = null;
            object doc;
            try { doc = HC77Json.Parse(text); }
            catch (HC77JsonException e) { return e.Message; }
            var errors = HC77ConfigSchema.Validate(schema, doc);
            if (errors.Count > 0)
                return $"{errors.Count} schema problem(s): " + string.Join("; ", errors.GetRange(0, Math.Min(errors.Count, 5)))
                    + (errors.Count > 5 ? "; ..." : "");
            cfg = HC77RuntimeConfig.FromValidated((Dictionary<string, object>)doc, sourcePath);
            if (cfg.SchemaVersion != HC77RuntimeConfig.SupportedSchemaVersion) { var v = cfg.SchemaVersion; cfg = null; return "schema_version " + v + " unsupported"; }
            if (OnlyKey != null && !string.Equals(cfg.AircraftKey, OnlyKey, StringComparison.Ordinal)) { var k = cfg.AircraftKey; cfg = null; return "aircraft_key " + k + " is not " + OnlyKey + " (this runtime acts only on " + OnlyKey + ")"; }
            if (byKey.ContainsKey(cfg.AircraftKey)) { var k = cfg.AircraftKey; cfg = null; return "aircraft_key " + k + " already loaded from " + byKey[k].SourcePath; }
            byKey.Add(cfg.AircraftKey, cfg);
            return null;
        }

        string LoadOne(string path, object schema, out HC77RuntimeConfig cfg)
        {
            cfg = null;
            string text;
            try { text = File.ReadAllText(path); }
            catch (Exception e) { return "not readable: " + e.Message; }
            return LoadText(text, path, schema, out cfg);
        }
    }
}
