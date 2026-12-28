// TU95MassProbe: in-game mass probe and QA-only mass levers (R1a; DECISIONS L15 m7 "runtime mass probe + QA levers"; skill
// heavy-aircraft.md "Do these at the first build": every part body's mass and centre of mass, the mount masses and the gear, plus levers
// that move mass through UnitPart.ModifyMass, tank fill through FuelTank.Refuel and the solver iterations, so a balance option costs one
// ~2 min game run instead of an art chain + Unity candidate + bundle).
//
// Everything is OFF by default ([QA] MassProbe = false): with the switch off this feature never writes and never reads per step.
// With it on, on the simulating peer (TU95SimMode.Local) only:
//   1. at LeverDelay s after the controller attached (default 0.5 s): apply the levers once, each logged:
//      [QA] MassLevers "Key:+kg;Key:-kg"  -> UnitPart.ModifyMass(delta) on that part (native: rb.mass = mass, rb.centerOfMass re-pinned to
//                                            the part's centerOfMass transform when LocalSim, UnitPart.cs:270-278); |delta| <= 20 t;
//      [QA] TankRatios "Key:0.6"           -> FuelTank.Refuel(ratio) on every FuelTank of that part (native ModifyMass of the fuel delta;
//                                            refused natively while the tank leaks; Aircraft.UseFuel later drains all tanks in proportion);
//      [QA] SolverIterations N (0 = native) -> Rigidbody.solverIterations = clamp(N, 4, 255) on every own part body (the PartJoint copy
//                                            at CreateJoints is overridden; skill ladder 32 -> 40 -> 64, L5 / L11).
//   2. at ProbeDelay s (default 8 s, after the gear settled) and on [QA] DumpKey (Ctrl+F10): one JSON file
//      <BepInEx>/TU95-MassProbe/<utc>-<instance>.json and one log line "TU95: mass probe ..." with: total rb mass, CoM in the ROOT frame
//      (aircraft.transform, x right, y up, z forward; the design datum frame D10), per part key: rb mass, UnitPart.mass, CoM, fuel
//      capacity / level of its tanks, detached flag; hardpoints (set, part key, mount name); gear: position, compression, spring load
//      springRate x compressionDistance (static estimate), nose share = load of gears ahead of the CoM / all.
// Bodies are counted once (a mass-0 part shares the root body). Simple physics (one merged body) dumps the merged body only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    public sealed class TU95MassProbe : TU95Feature
    {
        static ConfigEntry<bool> Switch;
        static ConfigEntry<string> Levers, Tanks;
        static ConfigEntry<int> Solver;
        static ConfigEntry<float> LeverDelay, ProbeDelay;
        static ConfigEntry<KeyboardShortcut> DumpKey;
        static bool initialized;
        static readonly AccessTools.FieldRef<LandingGear, float> Compression = TU95Reflect.Field<LandingGear, float>("compressionDistance");
        static readonly AccessTools.FieldRef<LandingGear, float> SpringRate = TU95Reflect.Field<LandingGear, float>("springRate");

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = TU95Plugin.BindSwitch("QA", "MassProbe", false, "QA mass probe + mass levers (R1a m7). OFF for players. On: dump part masses / CoM / gear loads and apply [QA] levers once after spawn.");
            Levers = TU95Plugin.BindString("QA", "MassLevers", "", "QA only (needs MassProbe): 'Key:+kg;Key:-kg' -> UnitPart.ModifyMass on that part key once after spawn (|delta| <= 20000).");
            Tanks = TU95Plugin.BindString("QA", "TankRatios", "", "QA only (needs MassProbe): 'Key:ratio' -> FuelTank.Refuel(ratio) on that part's tanks once after spawn (0..1).");
            LeverDelay = TU95Plugin.BindFloat("QA", "LeverDelay", 0.5f, "Seconds after attach when the levers apply.");
            ProbeDelay = TU95Plugin.BindFloat("QA", "ProbeDelay", 8f, "Seconds after attach of the automatic dump (gear settled).");
            if (TU95Plugin.Instance != null)
            {
                Solver = TU95Plugin.Instance.Config.Bind("QA", "SolverIterations", 0, "QA only (needs MassProbe): own part bodies' Rigidbody.solverIterations (0 = native, else 4..255).");
                DumpKey = TU95Plugin.Instance.Config.Bind("QA", "DumpKey", new KeyboardShortcut(KeyCode.F10, KeyCode.LeftControl), "Write a mass-probe dump now (needs MassProbe).");
            }
        }

        public TU95MassProbe(TU95AircraftController owner) : base(owner, "MassProbe") { EnsureInitialized(); }

        public override bool Enabled => Switch != null && Switch.Value && owner.Mode == TU95SimMode.Local;

        /// <summary>QA reflection: last dump summary line, lever results.</summary>
        public string LastSummary { get; private set; }
        public int LeversApplied { get; private set; }
        public int LeversRefused { get; private set; }
        public float NoseShare { get; private set; } = float.NaN;
        public int Dumps { get; private set; }

        bool leversDone, autoDumpDone;

        protected override void FixedStep(float dt)
        {
            float age = Time.time - owner.SpawnTime;
            if (!leversDone && age >= (LeverDelay != null ? LeverDelay.Value : 0.5f)) { leversDone = true; ApplyLevers(); }
            if (!autoDumpDone && age >= (ProbeDelay != null ? ProbeDelay.Value : 8f)) { autoDumpDone = true; Dump("auto"); }
        }

        protected override void FrameStep(float dt)
        {
            if (DumpKey != null && DumpKey.Value.IsDown() && owner.IsLocalPlayer) Dump("key");
        }

        void ApplyLevers()
        {
            var errors = new List<string>();
            var parts = owner.Parts;
            foreach (var kv in TU95MassProbeLogic.ParseLevers(Levers?.Value, TU95MassProbeLogic.MaxLeverKg, errors))
            {
                var p = parts.Find(kv.Key);
                if (p == null || p.rb == null) { errors.Add("mass lever " + kv.Key + ": no part / body"); continue; }
                float before = p.rb.mass;
                p.ModifyMass(kv.Value);
                LeversApplied++;
                TU95Log.Info($"mass lever on {owner.DisplayName}: {kv.Key} {kv.Value:+0.#;-0.#} kg (rb {before:0.#} -> {p.rb.mass:0.#} kg).");
            }
            foreach (var kv in TU95MassProbeLogic.ParseRatios(Tanks?.Value, errors))
            {
                var p = parts.Find(kv.Key);
                var tanks = p != null ? p.GetComponentsInChildren<FuelTank>(true) : Array.Empty<FuelTank>();
                if (tanks.Length == 0) { errors.Add("tank lever " + kv.Key + ": no FuelTank"); continue; }
                foreach (var t in tanks)
                {
                    bool ok = t.Refuel(kv.Value);
                    if (ok) LeversApplied++; else errors.Add("tank lever " + kv.Key + ": Refuel refused (leaking)");
                }
                TU95Log.Info($"tank lever on {owner.DisplayName}: {kv.Key} -> {kv.Value:0.###} of capacity ({tanks.Length} tank(s)).");
            }
            int solver = TU95MassProbeLogic.ResolveSolver(Solver != null ? Solver.Value : 0);
            if (solver > 0)
            {
                int n = 0;
                foreach (var rb in Bodies()) { rb.solverIterations = solver; n++; }
                LeversApplied++;
                TU95Log.Info($"solver lever on {owner.DisplayName}: solverIterations {solver} on {n} bodies.");
            }
            LeversRefused = errors.Count;
            foreach (var e in errors) TU95Log.Warn("mass probe lever refused: " + e);
        }

        List<Rigidbody> Bodies()
        {
            var list = new List<Rigidbody>();
            var seen = new HashSet<Rigidbody>();
            var a = Aircraft;
            if (a.partLookup != null)
                foreach (var p in a.partLookup)
                    if (p != null && p.parentUnit == a && p.rb != null && seen.Add(p.rb)) list.Add(p.rb);
            if (a.rb != null && seen.Add(a.rb)) list.Add(a.rb);
            return list;
        }

        /// <summary>Writes one dump (JSON file + log line). Safe to call from QA reflection.</summary>
        public void Dump(string reason)
        {
            var a = Aircraft;
            if (a == null) return;
            var root = a.transform;
            var inv = CultureInfo.InvariantCulture;
            string V(Vector3 v) => "[" + v.x.ToString("0.###", inv) + "," + v.y.ToString("0.###", inv) + "," + v.z.ToString("0.###", inv) + "]";
            var sb = new StringBuilder(8192);
            sb.Append("{\"schema\":\"tu95-massprobe-v1\",\"reason\":\"").Append(reason).Append("\",\"time\":").Append(Time.time.ToString("0.##", inv))
              .Append(",\"design\":\"").Append(TU95Names.DesignSha256.Substring(0, 16)).Append("\",\"simple\":").Append(a.simplePhysics ? "true" : "false")
              .Append(",\"fuelKg\":").Append(a.GetFuelQuantity().ToString("0.#", inv)).Append(",\"parts\":[");
            var bodies = Bodies();
            var masses = new float[bodies.Count]; var xyz = new float[bodies.Count * 3];
            for (int i = 0; i < bodies.Count; i++)
            {
                var c = root.InverseTransformPoint(bodies[i].worldCenterOfMass);
                masses[i] = bodies[i].mass; xyz[3 * i] = c.x; xyz[3 * i + 1] = c.y; xyz[3 * i + 2] = c.z;
            }
            float total = TU95MassProbeLogic.Combine(masses, xyz, bodies.Count, out float cx, out float cy, out float cz);
            bool first = true;
            if (a.partLookup != null)
                foreach (var p in a.partLookup)
                {
                    if (p == null || p.parentUnit != a) continue;
                    var key = TU95Names.KeyOf(p.gameObject.name) ?? p.gameObject.name;
                    float cap = 0f, lvl = 0f;
                    foreach (var t in p.GetComponentsInChildren<FuelTank>(true)) { cap += t.GetCapacity(); lvl += t.GetLevel(); }
                    if (!first) sb.Append(','); first = false;
                    sb.Append("{\"key\":\"").Append(key).Append("\",\"partMass\":").Append(p.mass.ToString("0.#", inv))
                      .Append(",\"rbMass\":").Append(p.rb != null ? p.rb.mass.ToString("0.#", inv) : "null")
                      .Append(",\"ownBody\":").Append(p.rb != null && (p.rb != a.rb || p.transform == a.transform) ? "true" : "false")
                      .Append(",\"com\":").Append(p.rb != null ? V(root.InverseTransformPoint(p.rb.worldCenterOfMass)) : "null")
                      .Append(",\"fuelCap\":").Append(cap.ToString("0.#", inv)).Append(",\"fuel\":").Append(lvl.ToString("0.#", inv))
                      .Append(",\"detached\":").Append(p.IsDetached() ? "true" : "false").Append('}');
                }
            sb.Append("],\"hardpoints\":[");
            first = true;
            var wm = a.weaponManager;
            if (wm != null && wm.hardpointSets != null)
                for (int s = 0; s < wm.hardpointSets.Length; s++)
                {
                    var set = wm.hardpointSets[s];
                    if (set == null || set.hardpoints == null) continue;
                    foreach (var hp in set.hardpoints)
                    {
                        if (hp == null) continue;
                        var m = hp.GetMount().WeaponMount;
                        if (!first) sb.Append(','); first = false;
                        sb.Append("{\"set\":").Append(s).Append(",\"part\":\"").Append(hp.part != null ? (TU95Names.KeyOf(hp.part.gameObject.name) ?? hp.part.gameObject.name) : "")
                          .Append("\",\"mount\":\"").Append(m != null ? m.name : "").Append("\"}");
                    }
                }
            sb.Append("],\"gear\":[");
            float nose = 0f, main = 0f; first = true;
            foreach (var g in GearOf(a))
            {
                var pos = root.InverseTransformPoint(g.transform.position);
                float comp = Compression != null ? Compression(g) : float.NaN;
                float load = SpringRate != null && Compression != null ? SpringRate(g) * comp : float.NaN;
                bool isNose = !float.IsNaN(cz) && pos.z > cz;
                if (!float.IsNaN(load)) { if (isNose) nose += load; else main += load; }
                if (!first) sb.Append(','); first = false;
                sb.Append("{\"name\":\"").Append(g.gameObject.name).Append("\",\"pos\":").Append(V(pos)).Append(",\"nose\":").Append(isNose ? "true" : "false")
                  .Append(",\"compression\":").Append(TU95MassProbeLogic.F(comp)).Append(",\"springLoadN\":").Append(TU95MassProbeLogic.F(load)).Append('}');
            }
            NoseShare = TU95MassProbeLogic.NoseShare(nose, main);
            sb.Append("],\"totalKg\":").Append(total.ToString("0.#", inv)).Append(",\"com\":[").Append(TU95MassProbeLogic.F(cx)).Append(',').Append(TU95MassProbeLogic.F(cy))
              .Append(',').Append(TU95MassProbeLogic.F(cz)).Append("],\"bodies\":").Append(bodies.Count).Append(",\"noseShare\":").Append(TU95MassProbeLogic.F(NoseShare))
              .Append(",\"levers\":{\"applied\":").Append(LeversApplied).Append(",\"refused\":").Append(LeversRefused).Append("}}");
            Dumps++;
            LastSummary = $"total {total:0} kg, CoM root ({TU95MassProbeLogic.F(cx)}, {TU95MassProbeLogic.F(cy)}, {TU95MassProbeLogic.F(cz)}) m, {bodies.Count} bodies, " +
                $"fuel {a.GetFuelQuantity():0} kg, nose share {(float.IsNaN(NoseShare) ? "n/a" : (NoseShare * 100f).ToString("0.0", inv) + " %")}";
            TU95Log.Info($"mass probe ({reason}) {owner.DisplayName}: {LastSummary}.");
            try
            {
                var dir = Path.Combine(Paths.BepInExRootPath, "TU95-MassProbe");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", inv) + "-" + a.GetInstanceID().ToString(inv) + "-" + Dumps.ToString(inv) + ".json");
                File.WriteAllText(file, sb.ToString());
            }
            catch (Exception e) { TU95Log.WarnOnce("massprobe:write", "mass probe file not written: " + e.Message); }
        }

        static List<LandingGear> GearOf(Aircraft a)
        {
            var list = new List<LandingGear>();
            var seen = new HashSet<LandingGear>();
            if (a.partLookup != null)
                foreach (var p in a.partLookup)
                    if (p != null && p.parentUnit == a)
                        foreach (var g in p.GetComponentsInChildren<LandingGear>(true)) if (g != null && seen.Add(g)) list.Add(g);
            return list;
        }
    }
}
