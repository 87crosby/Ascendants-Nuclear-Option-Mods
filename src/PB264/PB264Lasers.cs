// PB-264 laser companion (DECISIONS L2 / L12, lead rulings R2 / R6; Design/config/lasers_spec.json runtime_companion).
//
// The two laser heads are native Armory mounts (native Turret onlyDefensive + native Laser, Armory 1.4.0). This file adds only:
//   * PB264LaserHostBinder: after the native Hardpoint.SpawnMount has spawned PB264_LaserDorsal / PB264_LaserVentral on a PB-264,
//     the host part of that hardpoint becomes the turret's critical part (native private Turret.RegisterPart, Turret.cs:298-302),
//     so the NATIVE handlers disable the head when the host is destroyed (Turret.cs:561-568) or detached (570-574). Teardown
//     (Hardpoint.RemoveMount prefix) calls the native DeregisterPart (Turret.cs:304-311) before the prefab is destroyed.
//     Identity is by REFERENCE (r1 M-1): the hardpoint must be weaponManager.hardpointSets[3|4].hardpoints[0], and its part's
//     GameObject must be named PB264_laser_dorsal / PB264_laser_ventral (= parts[key=host].go_name; spec gate_name_literals).
//   * PB264LaserShutters: cosmetic shutter covers (localRotation of shutter_A / shutter_B only), LateUpdate.
// Never: target choice, aim, firing, cones, power or any weapon value; anything on a non-PB264 aircraft (weapon-behaviour boundary).
// Every failure logs once and leaves the native behaviour (the laser works, it just cannot be damage-disabled; QA LZ-02).
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PB264Runtime
{
    /// <summary>Contract literals (lasers_spec.json runtime_companion.gate_name_literals / contract_names, animation_channels.shutter;
    /// PB-264.lasers.json meta.shutter). Each name resolves to a parts[].go_name, a mount key or the aircraft key (design C-18).</summary>
    public static class PB264LaserContract
    {
        public const string MountDorsal = "PB264_LaserDorsal", MountVentral = "PB264_LaserVentral";   // mount keys
        public const int SetDorsal = 3, SetVentral = 4;                                                 // hardpoint_set_index
        public const string HostGoDorsal = "PB264_laser_dorsal", HostGoVentral = "PB264_laser_ventral"; // parts[key=laser_*].go_name
        /// <summary>L16 hardpoint transforms (design bay.sets[3|4].hardpoints[0].transform). Not a binder gate (identity is by reference,
        /// r1 M-1); a different name is logged once as a contract drift.</summary>
        public const string HardpointDorsal = "PB264_HP_LaserDorsal", HardpointVentral = "PB264_HP_LaserVentral";
        public static readonly string[] ShutterNodes = { "base/yaw/elevation/shutter_A", "base/yaw/elevation/shutter_B" };
        public const float ShutterOpenDeg = 26f;        // PB-264.lasers.json meta.shutter.open_deg (rotation about local +X)
        public const float ShutterOpenTime = 0.25f;     // animation_channels.shutter.open_time_s
        public const float ShutterCloseTime = 0.4f;     // .close_time_s
        public const float ShutterCloseDelay = 1.5f;    // .close_delay_s

        /// <summary>Set index and host GameObject name for a laser mount key; false for any other key.</summary>
        public static bool For(string mountKey, out int set, out string hostGo)
        {
            if (mountKey == MountDorsal) { set = SetDorsal; hostGo = HostGoDorsal; return true; }
            if (mountKey == MountVentral) { set = SetVentral; hostGo = HostGoVentral; return true; }
            set = -1; hostGo = null; return false;
        }

        /// <summary>L16 hardpoint transform name for a laser mount key, or null.</summary>
        public static string HardpointFor(string mountKey) => mountKey == MountDorsal ? HardpointDorsal : mountKey == MountVentral ? HardpointVentral : null;
    }

    public static class PB264LaserHostBinder
    {
        sealed class Binding { public Turret turret; public UnitPart host; public string key; }
        static readonly Dictionary<Hardpoint, Binding> bound = new Dictionary<Hardpoint, Binding>();
        static AccessTools.FieldRef<Turret, UnitPart[]> criticalParts;
        static MethodInfo registerPart, deregisterPart;
        static bool reflected, reflectOk;

        static bool Reflect()
        {
            if (reflected) return reflectOk;
            reflected = true;
            criticalParts = PB264Reflect.Field<Turret, UnitPart[]>("criticalParts");
            registerPart = AccessTools.Method(typeof(Turret), "RegisterPart", new[] { typeof(UnitPart) });
            deregisterPart = AccessTools.Method(typeof(Turret), "DeregisterPart", new[] { typeof(UnitPart) });
            reflectOk = criticalParts != null && registerPart != null && deregisterPart != null;
            if (!reflectOk) PB264Log.WarnOnce("laser:reflect", "native Turret.criticalParts / RegisterPart / DeregisterPart not found; laser heads stay native (not damage-disabled by their host).");
            return reflectOk;
        }

        /// <summary>Number of live bindings (telemetry / QA).</summary>
        public static int Count { get { Prune(); return bound.Count; } }

        /// <summary>The bound host of a spawned laser mount's turret, or null.</summary>
        public static UnitPart HostOf(Turret turret)
        {
            foreach (var kv in bound) if (kv.Value.turret == turret) return kv.Value.host;
            return null;
        }

        internal static void OnSpawn(Hardpoint hp, Aircraft aircraft, WeaponMount mount, GameObject spawned)
        {
            // gates 1-3 (silent: not ours)
            if (spawned == null || mount == null || !PB264Plugin.IsOwned(aircraft)) return;
            if (!PB264LaserContract.For(mount.jsonKey, out int set, out string hostGo)) return;
            Prune();
            string key = mount.jsonKey;
            // gate 4 (r1 M-1): the hardpoint by reference
            var sets = aircraft.weaponManager != null ? aircraft.weaponManager.hardpointSets : null;
            if (sets == null || set >= sets.Length || sets[set] == null || sets[set].hardpoints == null || sets[set].hardpoints.Count == 0 || !ReferenceEquals(sets[set].hardpoints[0], hp))
            {
                PB264Log.WarnOnce("laser:hp:" + key, key + " spawned on a hardpoint that is not hardpointSets[" + set + "].hardpoints[0]; host not bound (head stays native).");
                return;
            }
            // contract drift note (not a gate): the hardpoint transform should carry its L16 name
            if (hp.transform != null && hp.transform.name != PB264LaserContract.HardpointFor(key))
                PB264Log.WarnOnce("laser:hpname:" + key, key + ": hardpoint transform is '" + hp.transform.name + "', L16 says '" + PB264LaserContract.HardpointFor(key) + "' (binding continues: identity is by reference).");
            // gate 5: the host part by its contract GameObject name
            var host = hp.part;
            if (host == null || host.gameObject.name != hostGo)
            {
                PB264Log.WarnOnce("laser:host:" + key, key + ": hardpoint part is " + (host == null ? "null" : "'" + host.gameObject.name + "'") + ", contract says '" + hostGo + "'; host not bound.");
                return;
            }
            // gates 6-7: the mount's single Turret, and its UnitPart parent is that host
            var turret = spawned.GetComponentInChildren<Turret>(true);
            if (turret == null) { PB264Log.WarnOnce("laser:turret:" + key, key + ": no Turret in the spawned mount; host not bound."); return; }
            if (turret.GetComponentInParent<UnitPart>() != host)
            {
                PB264Log.WarnOnce("laser:parent:" + key, key + ": the Turret's UnitPart parent is not the host " + hostGo + "; host not bound.");
                return;
            }
            if (PB264Plugin.On(PB264Plugin.LaserShutters)) PB264LaserShutters.Attach(spawned, turret, aircraft, key);
            if (!PB264Plugin.On(PB264Plugin.LaserHostBinding) || !Reflect()) return;
            // action: host appended to criticalParts (so the native DestroyTurret deregisters it, Turret.cs:609-613), then RegisterPart
            ref UnitPart[] parts = ref criticalParts(turret);
            var list = parts != null ? new List<UnitPart>(parts) : new List<UnitPart>();
            if (!list.Contains(host)) { list.Add(host); parts = list.ToArray(); }
            registerPart.Invoke(turret, new object[] { host });
            bound[hp] = new Binding { turret = turret, host = host, key = key };
            PB264Log.Verbose(key + " bound to host " + hostGo + " (set " + set + ").");
        }

        internal static void OnRemove(Hardpoint hp)
        {
            if (hp == null || !bound.TryGetValue(hp, out var b)) return;
            bound.Remove(hp);
            if (b.turret != null && b.host != null && deregisterPart != null) deregisterPart.Invoke(b.turret, new object[] { b.host });
        }

        static void Prune()
        {
            List<Hardpoint> dead = null;
            foreach (var kv in bound) if (kv.Key == null || kv.Value.turret == null) (dead ?? (dead = new List<Hardpoint>())).Add(kv.Key);
            if (dead != null) foreach (var d in dead) bound.Remove(d);
        }
    }

    /// <summary>
    /// r9 (P4-4): read-only native state of a laser head for the cockpit page and the shutters (rules: PB264LaserHeadLogic.cs header).
    /// Turret.enabled / isActiveAndEnabled is NOT a health signal: the native FixedUpdate switches an idle auto turret off every step
    /// (Turret.cs:833-836). Reads only; never aims, targets, fires or writes a native value.
    /// </summary>
    public static class PB264LaserHeads
    {
        static readonly AccessTools.FieldRef<Turret, bool> TurretDisabled = PB264Reflect.Field<Turret, bool>("disabled");   // Turret.cs:84
        static readonly AccessTools.FieldRef<Turret, bool> TurretManual = PB264Reflect.Field<Turret, bool>("manual");       // Turret.cs:87

        /// <summary>Native Turret.disabled (Turret.cs:84; set by Turret_OnPartDamage / Turret_OnDetachedFromUnit, :561-574), or the
        /// same native rule on the bound host when the member is missing (PB264LaserHeadLogic.NativeDisabled).</summary>
        public static bool NativeDisabled(Turret turret)
        {
            if (turret == null) return false;
            var host = PB264LaserHostBinder.HostOf(turret);
            bool? flag = TurretDisabled != null ? TurretDisabled(turret) : (bool?)null;
            return PB264LaserHeadLogic.NativeDisabled(flag, host != null, host != null ? host.hitPoints : 100f);
        }

        /// <summary>The bound host part is detached (null host = not bound: false).</summary>
        public static bool HostDetached(Turret turret)
        {
            var host = turret != null ? PB264LaserHostBinder.HostOf(turret) : null;
            return host != null && host.IsDetached();
        }

        /// <summary>Out of action by native damage: the Turret is gone (Unity null after DestroyTurret, Turret.cs:593-615), its native
        /// disabled flag is set, or its bound host is detached.</summary>
        public static bool OutOfAction(Turret turret) => PB264LaserHeadLogic.OutOfAction(turret != null, NativeDisabled(turret), HostDetached(turret));

        /// <summary>The head is under pilot control: native Turret.manual (Turret.cs:87, set by WeaponStation.SetStationActive,
        /// WeaponStation.cs:62-71); when the member is missing, the same native rule (its station is the current one and the aircraft
        /// has a Player, WeaponManager.cs:266-272).</summary>
        public static bool PilotControl(Turret turret, Aircraft aircraft, WeaponStation station)
        {
            if (turret == null) return false;
            if (TurretManual != null) return TurretManual(turret);
            return aircraft != null && aircraft.Player != null && station != null && aircraft.weaponManager != null
                   && ReferenceEquals(aircraft.weaponManager.currentWeaponStation, station);
        }

        /// <summary>The native hold fire is on for this aircraft (CombatHUD.turretAutoControl false; Turret.cs:851 reads it only for
        /// the CombatHUD's aircraft).</summary>
        public static bool HoldFire(Aircraft aircraft)
        {
            var hud = SceneSingleton<CombatHUD>.i;
            return hud != null && aircraft != null && hud.aircraft == aircraft && !hud.turretAutoControl;
        }
    }

    /// <summary>Hardpoint.SpawnMount (Hardpoint.cs:71-126) postfix: bind a PB-264 laser head to its host part.</summary>
    [HarmonyPatch(typeof(Hardpoint), nameof(Hardpoint.SpawnMount))]
    static class PB264Patch_LaserSpawnMount
    {
        static void Postfix(Hardpoint __instance, Aircraft aircraft, NuclearOption.SavedMission.Loadout.Mount mount, GameObject __result)
        {
            WeaponMount weaponMount = mount.WeaponMount;
            try { PB264LaserHostBinder.OnSpawn(__instance, aircraft, weaponMount, __result); }
            catch (Exception e) { PB264Log.WarnOnce("laser:spawn:" + e.GetType().Name, "laser host binding failed; the head stays native: " + e.Message); }
        }
    }

    /// <summary>Hardpoint.RemoveMount (Hardpoint.cs:172-196) prefix: native DeregisterPart before the mount prefab is destroyed
    /// (Turret.OnDestroy does not deregister, Turret.cs:169-177).</summary>
    [HarmonyPatch(typeof(Hardpoint), nameof(Hardpoint.RemoveMount))]
    static class PB264Patch_LaserRemoveMount
    {
        static void Prefix(Hardpoint __instance)
        {
            try { PB264LaserHostBinder.OnRemove(__instance); }
            catch (Exception e) { PB264Log.WarnOnce("laser:remove:" + e.GetType().Name, "laser host unbinding failed: " + e.Message); }
        }
    }

    /// <summary>
    /// Cosmetic laser-head shutters (lasers_spec animation_channels.shutter): open while the turret has a target, while the station fired
    /// within the close delay, or while it is the local player's selected station; closed otherwise. Writes only shutter_A / shutter_B
    /// localRotation; reads native state only (Turret.GetTarget, Turret.GetWeaponStation().LastFiredTime, WeaponManager.currentWeaponStation).
    /// A head out of action by native damage (PB264LaserHeads.OutOfAction) is left as it is (native freezes it). r9 (P4-4): an intact
    /// idle head is NOT frozen: the native FixedUpdate switches an idle auto turret off every step (Turret.cs:833-836), so the old
    /// `!turret.isActiveAndEnabled` test froze an unselected head's shutters open after a deselection or a lost target.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PB264LaserShutters : MonoBehaviour
    {
        Turret turret; Aircraft aircraft; Transform[] shutters; Quaternion[] rest; string key;
        float position, openUntil = float.NegativeInfinity;
        bool failed;

        internal static void Attach(GameObject mountRoot, Turret turret, Aircraft aircraft, string key)
        {
            var nodes = new List<Transform>();
            foreach (var path in PB264LaserContract.ShutterNodes)
            {
                var t = mountRoot.transform.Find(path);
                if (t == null) { PB264Log.WarnOnce("laser:shutter:" + key, key + ": shutter node " + path + " missing; shutters off for this head."); return; }
                nodes.Add(t);
            }
            var s = mountRoot.GetComponent<PB264LaserShutters>() ?? mountRoot.AddComponent<PB264LaserShutters>();
            s.turret = turret; s.aircraft = aircraft; s.key = key; s.shutters = nodes.ToArray();
            s.rest = new Quaternion[nodes.Count];
            for (int i = 0; i < nodes.Count; i++) s.rest[i] = nodes[i].localRotation;
        }

        void LateUpdate()
        {
            if (failed || turret == null || aircraft == null || shutters == null) return;
            if (!PB264Plugin.On(PB264Plugin.LaserShutters) || PB264LaserHeads.OutOfAction(turret)) return;
            try
            {
                float now = Time.timeSinceLevelLoad;               // the clock Laser.Fire writes LastFiredTime with (Laser.cs:220)
                var station = turret.GetWeaponStation();
                bool want = turret.GetTarget() != null
                            || (station != null && station.LastFiredTime > 0f && now - station.LastFiredTime <= PB264LaserContract.ShutterCloseDelay)
                            || (station != null && aircraft.weaponManager != null && aircraft.weaponManager.currentWeaponStation == station && GameManager.IsLocalAircraft(aircraft));
                if (want) openUntil = now + PB264LaserContract.ShutterCloseDelay;
                bool open = now <= openUntil;
                float dt = Time.deltaTime;
                float target = open ? 1f : 0f;
                if (Mathf.Approximately(position, target)) return;
                float rate = open ? 1f / PB264LaserContract.ShutterOpenTime : 1f / PB264LaserContract.ShutterCloseTime;
                position = Mathf.MoveTowards(position, target, rate * dt);
                float eased = position * position * (3f - 2f * position);
                var q = Quaternion.Euler(PB264LaserContract.ShutterOpenDeg * eased, 0f, 0f);
                for (int i = 0; i < shutters.Length; i++) if (shutters[i] != null) shutters[i].localRotation = rest[i] * q;
            }
            catch (Exception e)
            {
                failed = true;
                PB264Log.WarnOnce("laser:shutter-run:" + e.GetType().Name, key + ": shutter animation stopped (cosmetic only): " + e.Message);
            }
        }
    }
}
