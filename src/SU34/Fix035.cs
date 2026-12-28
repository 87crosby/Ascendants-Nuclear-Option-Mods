// Fix035: data that an aircraft bundle made for game 0.34.6 does not have and 0.35 needs. Runs once, right after Blueprinter has applied all operations and before
// Armory fills its presets, and only touches the prefab and the parameters of this aircraft. Game sounds, curves and icons are taken from a native aircraft of the
// running game (Donor), nothing of the game is shipped. The values per aircraft are in Fix035.g.cs (made by fixgen.py from the old bundle).
//   loads          AircraftParameters.loadouts / Loadout.weapons -> DefaultPlayerLoadout / Loadout.mounts, vehicles as unit lists of the one cargo mount
//   cargo holds    one hold per hardpoint set with size and mass limit; the old extra bays lose their options and their row in the loadout menu
//   ramps          CargoRamp.hingeAnchor
//   sounds         turbine spool / intake, reheat near / far, six directional sources of a jet, the distant source of a propeller aircraft
//   impact damage  the limits were in g, 0.35 compares them with m/s2 (AeroPart.OnCollisionEnter)
//   lift points    the marker of a part's lift goes to its mass centre (only the aircraft in MarkerAtLift)
//   the rest       bank limit of the autopilot, power over altitude of a turbine, radar / fuel / terrain warnings, empty weapon options
#pragma warning disable 0649, 0162     // rows and constants that an aircraft does not use
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

internal static partial class Fix035
{
    internal sealed class Preset { internal int Index; internal string Name; internal bool Disabled; internal string Slots; }
    internal sealed class Hold { internal int Set; internal string Name; internal Vector3 Size, At; internal float Mass, Yaw; internal byte[] Not; internal string[] Parts; internal float[] From; }

    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    static ManualLogSource log;
    static bool installed, done;
    static int problems;
    internal static bool Done => done;

    internal static void Install(Harmony harmony, ManualLogSource logger)
    {
        if (installed) return;
        installed = true; log = logger;
        var ops = AccessTools.Method(AccessTools.TypeByName("Blueprinter.PatchRunner"), "ApplyAllOps");
        if (ops == null) { log.LogError("Fix035: Blueprinter.PatchRunner.ApplyAllOps not found, the aircraft data stays as in 0.34.6"); return; }
        harmony.Patch(ops, postfix: new HarmonyMethod(typeof(Fix035), nameof(AfterOps)) { priority = Priority.First });
        if (Retired.Length > 0)
            harmony.Patch(AccessTools.Method(typeof(LoadoutSelector), nameof(LoadoutSelector.ShowHardpoints)), postfix: new HarmonyMethod(typeof(Fix035), nameof(AfterRows)));
        if (Holds.Any(h => h.Parts.Length > 0))
            harmony.Patch(AccessTools.Method(typeof(UnitCargo), nameof(UnitCargo.TryAddUnit)), postfix: new HarmonyMethod(typeof(Fix035), nameof(AfterAdd)));
    }

    static void AfterOps(Encyclopedia __0)
    {
        if (done) return;
        done = true;
        var def = Find(__0, d => d.jsonKey == Key);
        var native = Find(__0, d => d.unitPrefab.name == Donor);
        if (def == null || native == null) { log.LogError("Fix035: " + (def == null ? Key : Donor) + " is not in the game's list, nothing done"); return; }
        var a = def.unitPrefab.GetComponent<Aircraft>(); var n = native.unitPrefab.GetComponent<Aircraft>();
        Step("weapon options", () => Options(a));
        Step("cargo holds", () => CargoHolds(a));
        Step("loads", () => Loads(def));
        Step("ramps", () => Ramps(a));
        Step("engine sounds", () => Engines(a, n));
        Step("flight sounds", () => Flight(a, n));
        Step("engine data", () => Turbines(a, n));
        Step("warnings", () => Warnings(def, a, native, n));
        Step("autopilot", () => { if (Bank > 0f) foreach (var p in a.GetComponentsInChildren<AutopilotPlane>(true)) Set(p, "bankLimit", Bank); });
        if (LookAheadG.TryGetValue(Key, out float g)) Step("terrain look-ahead", () => { log.LogInfo("Fix035: g limit for the terrain look-ahead of the AI " + def.aircraftParameters.aircraftGLimit + " -> " + g); def.aircraftParameters.aircraftGLimit = g; });
        if (Key == "MIG31BM") Step("screen font", OwnFonts);
        Step("impact damage", () => Impacts(a));
        if (MarkerAtLift.Contains(Key)) Step("lift points", () => LiftPoints(a));
        log.LogInfo("Fix035: " + Key + " data brought to game 0.35" + (problems > 0 ? ", " + problems + " step(s) failed" : ""));
    }

    static AircraftDefinition Find(Encyclopedia book, Func<AircraftDefinition, bool> test) => book.aircraft.FirstOrDefault(d => d != null && d.unitPrefab != null && test(d));

    static void Step(string name, Action work)
    {
        try { work(); }
        catch (Exception e) { problems++; log.LogError("Fix035: " + name + " failed: " + e); }
    }

    // ---- how far ahead the AI follows the ground

    // 0.35 looks speed x 6 s x 9 / aircraftGLimit ahead (AutopilotPlane.AutoAim), 0.34.6 did not use the value. These three had 5 from the donor, their flight
    // controls give about 2.5 g: the AI dived at 45 to 55 degrees and could not pull out. The game's own airlifter has 3.
    static readonly Dictionary<string, float> LookAheadG = new Dictionary<string, float> { { "IL76", 2.5f }, { "Y20", 2.5f }, { "TU95", 2.5f } };

    // ---- limits of the damage by a collision

    // 0.34.6: (g - threshold) x multiplier. 0.35: the same line with m/s2, so a limit of 20 g became one of 2 g and a slat that touches its own wing tore it off.
    static void Impacts(Aircraft a)
    {
        int n = 0;
        foreach (var p in a.GetComponentsInChildren<UnitPart>(true))
        {
            var d = Get<ImpactDamage>(p, "impactDamage");
            if (d == null || d.threshold <= 0f) continue;
            d.threshold *= 9.81f; d.multiplier /= 9.81f; n++;
        }
        log.LogInfo("Fix035: impact limits of " + n + " parts changed from g to m/s2");
    }

    // ---- a font that is in the bundle itself

    // The text system of Unity 6 keeps the material of a font under another field name, so a font from an old bundle comes without it and every text of the screen fails.
    // The texts still have the same material.
    static void OwnFonts()
    {
        Type font = AccessTools.TypeByName("TMPro.TMP_FontAsset"), text = AccessTools.TypeByName("TMPro.TMP_Text"); int n = 0;
        var material = AccessTools.Property(font, "material");
        foreach (var t in Resources.FindObjectsOfTypeAll(text).Cast<Component>().Where(t => t.transform.root.name.StartsWith(Key, StringComparison.Ordinal)))
        {
            var f = Get<UnityEngine.Object>(t, "m_fontAsset"); var m = Get<Material>(t, "m_sharedMaterial");
            if (!f || !m || (Material)material.GetValue(f)) continue;
            material.SetValue(f, m); n++;
        }
        log.LogInfo("Fix035: material given back to " + n + " font(s) of the screens");
    }

    // ---- lift points

    // With full physics (player, or near the camera) a part's lift acts at its mass centre + centerOfLift. An aircraft that flies as one body (AI far from the camera)
    // gets it at liftNormal.TransformPoint(centerOfLift) in 0.35. These bundles have the marker at the lift point AND the same way again in centerOfLift, so the lift
    // would sit up to 3 m too far forward. With the marker at the mass centre, as in the game's own aircraft, both give the same point.
    static readonly string[] MarkerAtLift = { "CI109", "HC74", "HC77", "IL76", "J20", "J35", "MC36", "OA190", "PALA36", "PB264", "SU34", "SU57", "TU95", "Y20" };

    static void LiftPoints(Aircraft a)
    {
        int moved = 0; float area = 0f, sum = 0f; var used = new HashSet<Transform>(); var left = new List<string>();
        foreach (var p in a.GetComponentsInChildren<AeroPart>(true))
        {
            var f = p.LiftNormal; var c = p.CenterOfLift;
            if (!f || f == p.transform || c == Vector3.zero) continue;
            if (!used.Add(f) || f.childCount > 0 || f.GetComponents<Component>().Length > 1) { left.Add(p.name); continue; }     // a marker with another job stays
            Vector3 arm = f.TransformPoint(c) - f.position, was = f.position + arm;
            Vector3 want = p.CenterOfMass ? p.CenterOfMass.position + arm : f.position;
            f.position = want - arm; moved++;
            float w = Get<float>(p, "wingArea"); area += w; sum += w * a.transform.InverseTransformDirection(was - want).z;
        }
        log.LogInfo("Fix035: lift markers of " + moved + " parts set to the mass centre, lift in simple physics " + (area > 0f ? sum / area : 0f).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m further aft than before"
            + (left.Count > 0 ? "; left as they are: " + string.Join(", ", left) : ""));
    }

    // ---- loads

    static WeaponMount cargo;
    static WeaponMount CargoMount => cargo ? cargo : cargo = Encyclopedia.WeaponLookup.TryGetValue("UnitCargo", out var m) && m.Cargo ? m : throw new InvalidOperationException("the game's cargo mount UnitCargo is missing");

    /// <summary>"mount key|cargo:unit,unit|" : one entry per hardpoint set. missing = entries that are not in the game (another mod is absent).</summary>
    static Loadout Load(string slots, List<string> missing)
    {
        var list = new List<Loadout.Mount>();
        foreach (var s in slots.Split('|'))
        {
            var one = Loadout.Mount.Empty;
            if (s.StartsWith("cargo:", StringComparison.Ordinal))
            {
                var units = s.Substring(6).Split(',').ToList();
                var gone = units.Where(u => !Encyclopedia.Lookup.ContainsKey(u)).ToList();
                if (gone.Count > 0) missing.AddRange(gone); else one = new Loadout.Mount(CargoMount, new CargoLoad(units));
            }
            else if (s.Length > 0) { if (Encyclopedia.WeaponLookup.TryGetValue(s, out var m)) one = Loadout.Mount.FromWeaponMountSafe(m); else missing.Add(s); }
            list.Add(one);
        }
        var load = new Loadout(list);
        load.DebugCopyRuntimeToInspector();         // the serialized half
        return load;
    }

    static void Loads(AircraftDefinition def)
    {
        var p = def.aircraftParameters; var missing = new List<string>();
        p.DefaultPlayerLoadout = Load(Player, missing);
        if (missing.Count > 0) log.LogWarning("Fix035: default load without " + string.Join(", ", missing));
        var list = p.StandardLoadouts ?? Array.Empty<StandardLoadout>();
        foreach (var row in Presets)
        {
            var s = row.Index < list.Length && list[row.Index] != null && list[row.Index].Name == row.Name ? list[row.Index] : list.FirstOrDefault(x => x != null && x.Name == row.Name);
            if (s == null) { log.LogWarning("Fix035: preset '" + row.Name + "' is not in the bundle"); continue; }
            missing.Clear(); s.loadout = Load(row.Slots, missing); s.disabled = row.Disabled || missing.Count > 0;
            if (missing.Count > 0) log.LogInfo("Fix035: preset '" + row.Name + "' is off, not in the game: " + string.Join(", ", missing));
            else foreach (var h in Holds) Fits(row.Name, h, s.loadout.mounts[h.Set]);
        }
    }

    static void Fits(string preset, Hold h, Loadout.Mount m)
    {
        if (m.MountType != MountType.Cargo) return;
        var floor = new RectPacker(h.Size.x, h.Size.z); float mass = 0f;
        foreach (var k in m.CargoLoad.CarriedUnits)
        {
            var u = Encyclopedia.Lookup[k]; mass += u.mass;
            if (mass > h.Mass || u.height > h.Size.y || !floor.Insert(u.width, u.length).HasValue)
                log.LogError($"Fix035: preset '{preset}': {k} ({u.length} x {u.width} x {u.height} m, {u.mass} kg) does not fit {h.Name}");
        }
    }

    // ---- weapon options and holds

    static HardpointSet[] SetsOf(Aircraft a) => a.weaponManager ? a.weaponManager.hardpointSets : a.GetComponentInChildren<WeaponManager>(true).hardpointSets;

    static void Options(Aircraft a)
    {
        int gone = 0;
        foreach (var s in SetsOf(a))
            for (int i = s.weaponOptions.Count - 1; i > 0; i--)
                if (!s.weaponOptions[i]) { s.weaponOptions.RemoveAt(i); gone++; }
        if (gone > 0) log.LogInfo("Fix035: " + gone + " options that game 0.35 no longer has removed");
    }

    static void CargoHolds(Aircraft a)
    {
        var sets = SetsOf(a); var root = a.transform;
        foreach (int i in Retired) sets[i].weaponOptions = new List<WeaponMount> { null };
        foreach (var h in Holds)
        {
            var s = sets[h.Set]; var at = s.hardpoints[0].transform;
            s.name = h.Name; s.dimensions = h.Size; s.massLimit = h.Mass; s.precludingHardpointSets = h.Not.ToList();
            s.weaponOptions = new List<WeaponMount> { null, CargoMount };
            foreach (int i in h.Not) if (!sets[i].precludingHardpointSets.Contains((byte)h.Set)) sets[i].precludingHardpointSets.Add((byte)h.Set);
            at.SetPositionAndRotation(root.TransformPoint(h.At), root.rotation * Quaternion.Euler(0f, h.Yaw, 0f));
        }
    }

    static readonly FieldInfo rows = AccessTools.Field(typeof(LoadoutSelector), "weaponSelectors"), rowsOf = AccessTools.Field(typeof(LoadoutSelector), "aircraft");
    static void AfterRows(LoadoutSelector __instance)
    {
        var a = rowsOf.GetValue(__instance) as Aircraft;
        if (!a || a.definition == null || a.definition.jsonKey != Key || !(rows.GetValue(__instance) is List<WeaponSelector> list)) return;
        foreach (int i in Retired) if (i < list.Count) list[i].SetHidden(true);
    }

    // ---- the weight of a long hold on the floor parts under it (the game puts all of it on one part)

    static readonly FieldInfo unitsOf = AccessTools.Field(typeof(UnitCargo), "carriedUnits"), partOf = AccessTools.Field(typeof(CarriedUnit), "part");
    static readonly MethodInfo onDamage = AccessTools.Method(typeof(CarriedUnit), "MountedCargo_OnPartDamage");
    static void AfterAdd(UnitCargo __instance, bool __result)
    {
        if (!__result || !(__instance.GetAircraft() is Aircraft a) || a.definition == null || a.definition.jsonKey != Key) return;
        var sets = a.weaponManager.hardpointSets; var at = __instance.transform.parent;        // the hold has no Hardpoint yet while its first load is put in
        var h = Holds.FirstOrDefault(x => x.Parts.Length > 0 && sets[x.Set].hardpoints[0].transform == at);
        if (h == null) return;
        foreach (var u in (List<CarriedUnit>)unitsOf.GetValue(__instance))
        {
            float z = a.transform.InverseTransformPoint(u.transform.position).z; int k = 0;
            while (k < h.Parts.Length - 1 && z < h.From[k]) k++;
            var old = (UnitPart)partOf.GetValue(u); UnitPart now = null;
            foreach (var p in a.partLookup) if (p && p.name == h.Parts[k]) { now = p; break; }
            if (!now || !old || now == old || now.IsDetached()) continue;
            var hit = (Action<UnitPart.OnApplyDamage>)Delegate.CreateDelegate(typeof(Action<UnitPart.OnApplyDamage>), u, onDamage);
            float mass = u.GetDefinition().mass;
            old.onApplyDamage -= hit; old.ModifyMass(-mass);
            partOf.SetValue(u, now); now.onApplyDamage += hit; now.ModifyMass(mass);
        }
    }

    // ---- ramps

    static void Ramps(Aircraft a)
    {
        foreach (var r in a.GetComponentsInChildren<CargoRamp>(true))
        {
            if (Get<Transform>(r, "hingeAnchor")) continue;
            var ramp = Get<AeroPart>(r, "rampPart").transform; var body = Get<AeroPart>(r, "attachedPart").transform;
            var hinge = Child(body, ramp.name + "_hinge"); hinge.SetPositionAndRotation(ramp.position, Quaternion.LookRotation(ramp.right, ramp.up));   // turns about its forward axis = the ramp's right
            Set(r, "hingeAnchor", Child(hinge, ramp.name + "_hingeAnchor"));
        }
    }

    static Transform Child(Transform parent, string name)
    {
        var t = new GameObject(name).transform; t.SetParent(parent, false);
        if (t.parent != parent) throw new InvalidOperationException("cannot add " + name + " to " + parent.name);
        t.gameObject.layer = parent.gameObject.layer;
        return t;
    }

    // ---- sounds

    static void Engines(Aircraft a, Aircraft n)
    {
        Component from = n.GetComponentInChildren<Turbojet>(true); if (!from) from = n.GetComponentInChildren<Turbofan>(true);
        var jets = a.GetComponentsInChildren<Turbojet>(true).Cast<Component>().Concat(a.GetComponentsInChildren<Turbofan>(true)).ToList();
        foreach (var e in jets)
        {
            if (!from) throw new InvalidOperationException(Donor + " has no jet engine");
            foreach (var f in new[] { "turbineSpoolAudio", "turbineIntakeAudio" }) if (!Get<AudioSource>(e, f)) Set(e, f, Source(e.gameObject, Get<AudioSource>(from, f)));
            foreach (var f in new[] { "interiorSpoolSound", "exteriorSpoolSound", "turbineAudioBasePitch", "turbineAudioPitchRange", "turbineAudioVolume" }) Set(e, f, Get<object>(from, f));
            foreach (var f in new[] { "rotators", "reverseThrustAnimators" })
                if (Field(e.GetType(), f) is FieldInfo i && i.GetValue(e) == null) i.SetValue(e, Array.CreateInstance(i.FieldType.GetElementType(), 0));
        }
        object model = null;
        foreach (var z in n.GetComponentsInChildren<JetNozzle>(true)) if (Get<Array>(z, "afterburners") is Array s && s.Length > 0) { model = s.GetValue(0); break; }
        foreach (var z in a.GetComponentsInChildren<JetNozzle>(true))
            if (Get<Array>(z, "afterburners") is Array stages)
                foreach (var stage in stages)
                {
                    if (model == null) throw new InvalidOperationException(Donor + " has no reheat");
                    foreach (var f in new[] { "source", "distantSource" })
                    {
                        var s = Get<AudioSource>(stage, f); var m = Get<AudioSource>(model, f);
                        if (s) Dress(s, m); else Set(stage, f, Source(z.gameObject, m));
                    }
                    foreach (var f in new[] { "interiorSound", "exteriorSound", "afterburnerVolume" }) Set(stage, f, Get<object>(model, f));
                }
    }

    static void Flight(Aircraft a, Aircraft n)
    {
        var nozzles = a.GetComponentsInChildren<JetNozzle>(true);
        bool jet = nozzles.Length > 0 && Get<bool>(n, "useDirectionalAudio");
        if (Get<JetNozzle[]>(a, "nozzles") == null) Set(a, "nozzles", nozzles);
        var names = jet ? new[] { "turbineAirAudio", "intakeAirAudio", "intakeAirDistantAudio", "exhaustAirMaxAudio", "exhaustAirMinAudio", "exhaustAirDistantAudio" } : new[] { "distantAudio" };
        if (names.All(f => Get<AudioSource>(a, f))) return;
        var at = Child(a.transform, "AircraftAudio");
        foreach (var f in names) if (!Get<AudioSource>(a, f)) Set(a, f, Source(at.gameObject, Get<AudioSource>(n, f)));
        Set(a, "useDirectionalAudio", jet);
        if (!jet) return;
        Set(a, "nozzles", nozzles);
        foreach (var f in new[] { "turbineAirInteriorSound", "turbineAirExteriorSound", "turbineAirBasePitch", "turbineAirPitchRange", "flightSoundVolume" }) Set(a, f, Get<object>(n, f));
    }

    static AudioSource Source(GameObject owner, AudioSource model) { var s = owner.AddComponent<AudioSource>(); Dress(s, model); return s; }

    static void Dress(AudioSource s, AudioSource m)
    {
        if (!m) throw new InvalidOperationException("a sound source of " + Donor + " is missing");
        s.clip = m.clip; s.outputAudioMixerGroup = m.outputAudioMixerGroup; s.loop = m.loop; s.playOnAwake = m.playOnAwake; s.priority = m.priority; s.volume = 0f; s.pitch = m.pitch;
        s.panStereo = m.panStereo; s.spatialBlend = m.spatialBlend; s.reverbZoneMix = m.reverbZoneMix; s.dopplerLevel = m.dopplerLevel; s.spread = m.spread;
        s.bypassEffects = m.bypassEffects; s.bypassListenerEffects = m.bypassListenerEffects; s.bypassReverbZones = m.bypassReverbZones;
        s.rolloffMode = m.rolloffMode; s.minDistance = m.minDistance; s.maxDistance = m.maxDistance;
        foreach (AudioSourceCurveType c in Enum.GetValues(typeof(AudioSourceCurveType)))
            if (c != AudioSourceCurveType.CustomRolloff || m.rolloffMode == AudioRolloffMode.Custom) { var k = m.GetCustomCurve(c); if (k != null && k.length > 0) s.SetCustomCurve(c, k); }
        s.enabled = m.enabled;
    }

    // ---- engines, warnings

    static void Turbines(Aircraft a, Aircraft n)
    {
        var mine = a.GetComponentsInChildren<TurbineEngine>(true).Where(e => !(Get<AnimationCurve>(e, "powerAltitudeCurve") is AnimationCurve c) || c.length == 0).ToList();
        if (mine.Count == 0) return;
        var from = n.GetComponentInChildren<TurbineEngine>(true);
        if (!from) throw new InvalidOperationException(Donor + " has no turbine engine");
        var keys = Get<AnimationCurve>(from, "powerAltitudeCurve");
        foreach (var e in mine) Set(e, "powerAltitudeCurve", new AnimationCurve(keys.keys) { preWrapMode = keys.preWrapMode, postWrapMode = keys.postWrapMode });
    }

    static void Warnings(AircraftDefinition def, Aircraft a, AircraftDefinition native, Aircraft n)
    {
        var p = def.aircraftParameters; var q = native.aircraftParameters;
        if (!p.physicalHUDExtras) p.physicalHUDExtras = q.physicalHUDExtras;
        if (p.HUDExtras && p.HUDExtras != q.HUDExtras)
        {
            Fill(p.HUDExtras.GetComponentsInChildren<RadarWarning>(true), q.HUDExtras.GetComponentInChildren<RadarWarning>(true), "radarWarningDetected", "radarWarningNotDetected", "radarWarningTargeted", "physicalRadarWarningIconPrefab", "physicalJammingIconPrefab");
            Fill(p.HUDExtras.GetComponentsInChildren<FuelGauge>(true), q.HUDExtras.GetComponentInChildren<FuelGauge>(true), "lowFuelClip");
        }
        if (!a.GetComponentInChildren<CockpitWarningLights>(true))          // the new terrain warning on the head-up display needs one
        {
            var made = a.gameObject.AddComponent<CockpitWarningLights>();
            Set(made, "aircraft", a); Set(made, "lightRenderers", Array.Empty<Renderer>());
        }
        foreach (var w in a.GetComponentsInChildren<CockpitWarningLights>(true))
        {
            Fill(new[] { w }, n.GetComponentInChildren<CockpitWarningLights>(true), "terrainWarningClip");
            if (Get<Renderer>(w, "terrainWarningRenderer")) continue;
            var r = Child(w.transform, "terrainWarning_noLamp").gameObject.AddComponent<MeshRenderer>(); r.enabled = false;      // no such lamp in this cockpit: the game switches an empty renderer
            Set(w, "terrainWarningRenderer", r);
        }
    }

    static void Fill<T>(T[] to, T from, params string[] fields) where T : Component
    {
        if (to.Length == 0) return;
        if (!from) throw new InvalidOperationException(Donor + " has no " + typeof(T).Name);
        foreach (var c in to) foreach (var f in fields) if (!Get<UnityEngine.Object>(c, f)) Set(c, f, Get<object>(from, f));
    }

    // ---- private fields

    static FieldInfo Field(Type t, string name) { for (; t != null; t = t.BaseType) if (t.GetField(name, Any) is FieldInfo f) return f; return null; }
    static FieldInfo Need(object o, string name) => Field(o.GetType(), name) ?? throw new MissingFieldException(o.GetType().Name, name);
    static T Get<T>(object o, string name) => (T)Need(o, name).GetValue(o);
    static void Set(object o, string name, object value) => Need(o, name).SetValue(o, value);
}
