// HC77ReleaseGuard (lane runtime-A1, R3): owner-side refusals before anything is sent (functional.runtime.release_guards,
// DECISIONS S2-5 / S2-27 / S2-32) and the S2-25 (2) predicted-CG warning; rules in Logic/HC77ReleaseGuardLogic.cs.
// Patches (functional.runtime.harmony_patches[0..1]):
//   #0 WeaponManager.Fire() WeaponManager.cs:560 (skipping prefix): player and AI presses (Pilot.Fire -> WeaponManager.Fire,
//      Pilot.cs:295); the native body reads currentWeaponStation (:22) and fires through Fire / SalvoFire / LaunchMount (:571-585).
//   #1 WeaponStation.LaunchMount(Unit, Unit, GlobalPosition) WeaponStation.cs:486 (skipping prefix, LocalSim only): salvo rounds
//      (WeaponManager.cs:600) and runtime-issued module rounds; reads Weapons[weaponIndex] (:47) and Weapon.hardpoint (Weapon.cs:19).
// Without the runtime there is no guard (fallback_without_runtime, S2-32).
// R4 (lane runtime-B1): rear-cargo and pallet releases refused while the S2-33 landing latch holds (R3-rt review MAJOR); P00 runs
// the guard only past the native early-outs (WeaponManager.cs:562-571) and hands an allowed pallet press to HC77RapidDragon.TryPress
// (S2-2); SecondsToLip from the pallet's row station and the fps doors-ready table; CG warning over distinct bodies.
using System;
using System.Collections.Generic;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77ReleaseGuard : HC77Feature
    {
        static readonly Dictionary<HC77RuntimeConfig, HC77GuardSettings> settingsByConfig = new Dictionary<HC77RuntimeConfig, HC77GuardSettings>();
        internal static readonly AccessTools.FieldRef<WeaponStation, int> WeaponIndex = HC77Reflect.Field<WeaponStation, int>("weaponIndex"); // WeaponStation.cs:47
        static readonly AccessTools.FieldRef<Weapon, Hardpoint> WeaponHardpoint = HC77Reflect.Field<Weapon, Hardpoint>("hardpoint");  // Weapon.cs:19

        /// <summary>dc-1.7 fallback of rapid_dragon.lip_station_s (m) [V DESIGN.md:230 "lip station s 63.88"]; the live value is
        /// HC77RapidDragonSettings.LipStation.</summary>
        public const float LipStation = 63.88f;
        /// <summary>dc-1.7 fallback doors-ready time (s) [V functional.runtime.rapid_dragon_interface extraction_ready_s_per_fps["30"]].</summary>
        public const float ExtractionReadyWorst = 2.6167f;

        public HC77ReleaseGuard(HC77AircraftController owner) : base(owner, "ReleaseGuard") { }

        public override bool Enabled => owner.Mode == HC77SimMode.Local && HC77Plugin.On(HC77A1Switches.ReleaseGuard);

        public static string LastRefusal { get; private set; }

        internal static HC77GuardSettings SettingsFor(HC77RuntimeConfig cfg)
        {
            if (cfg == null) return null;
            if (!settingsByConfig.TryGetValue(cfg, out var s)) settingsByConfig[cfg] = s = HC77GuardSettings.From(cfg);
            return s;
        }

        /// <summary>The weapon the station fires next and its hardpoint (null when the station is spent).</summary>
        internal static Hardpoint NextHardpoint(WeaponStation station, out Weapon weapon)
        {
            weapon = null;
            if (station == null || WeaponIndex == null || WeaponHardpoint == null) return null;
            int idx = WeaponIndex(station);
            if (idx < 0 || idx >= station.Weapons.Count) return null;
            weapon = station.Weapons[idx];
            return weapon != null ? WeaponHardpoint(weapon) : null;
        }

        /// <summary>Frozen API: would a release from this station be allowed now (owner side)? Non-HC-77 aircraft, a disabled
        /// guard or an unclassified station: true.</summary>
        public static bool WouldAllow(Aircraft aircraft, WeaponStation station, out string reason)
        {
            reason = null;
            var c = HC77AircraftController.Get(aircraft);
            if (c == null || c.ReleaseGuard == null || !c.ReleaseGuard.Enabled || c.ReleaseGuard.Failed) return true;
            var s = SettingsFor(c.Config);
            if (s == null) return true;
            var hp = NextHardpoint(station, out _);
            if (hp == null) return true;
            string hpName = hp.transform != null ? hp.transform.name : null;
            var mount = hp.GetMount().WeaponMount;                                       // Hardpoint.cs:157
            var kind = HC77ReleaseGuardLogic.Classify(s, hpName, mount != null ? mount.jsonKey : null);
            if (kind == HC77StationKind.Other) return true;
            var pallet = kind == HC77StationKind.Pallet ? HC77ReleaseGuardLogic.PalletFor(s, mount.jsonKey) : null;
            var inputs = c.SampleGuardInputs();
            inputs.RearLatched = c.Doors != null && c.Doors.Enabled && c.Doors.LandingLatched;          // S2-33 (HC77DoorController :106)
            if (pallet != null) inputs.SecondsToLip = SecondsToLip(c, s, hp, mount.jsonKey, station);
            var v = HC77ReleaseGuardLogic.Check(s, kind, pallet, inputs);
            reason = v.Reason;
            return v.Allow;
        }

        /// <summary>S2-60 commit-point re-check of a pallet module already fired (doors ready, before the rail move): the pallet
        /// envelope (CheckPallet) for that module's mount with the rail time to the lip. Guard off / failed / not a pallet: true.
        /// A refusal aborts the module and restores its rounds (HC77RapidDragon, native MountedMissile.Rearm).</summary>
        internal static bool AllowsModule(HC77AircraftController c, string mountKey, float secondsToLip, out string reason)
        {
            reason = null;
            if (c == null || c.ReleaseGuard == null || !c.ReleaseGuard.Enabled || c.ReleaseGuard.Failed) return true;
            var s = SettingsFor(c.Config);
            var pallet = s != null ? HC77ReleaseGuardLogic.PalletFor(s, mountKey) : null;
            if (pallet == null) return true;
            var inputs = c.SampleGuardInputs();
            inputs.RearLatched = c.Doors != null && c.Doors.Enabled && c.Doors.LandingLatched;          // S2-33 (the latch abort runs first)
            inputs.SecondsToLip = Mathf.Max(0f, secondsToLip);
            var v = HC77ReleaseGuardLogic.CheckPallet(s, pallet, inputs);
            reason = v.Reason;
            return v.Allow;
        }

        /// <summary>Door wait (0 when the rear pair is already open at the air pose, else the fps doors-ready table row, dc-1.8) plus
        /// the rail travel from the NEXT pallet's row station (config mount_rows, else the next round's own z; R3-rt minor: not the
        /// hardpoint origin, 16 / 36 mounts are multi-row) to the lip station at the rail speed.</summary>
        static float SecondsToLip(HC77AircraftController c, HC77GuardSettings s, Hardpoint hp, string mountKey, WeaponStation station)
        {
            var rd = s.Rd ?? new HC77RapidDragonSettings();
            NextHardpoint(station, out var weapon);
            float row = HC77RapidDragon.RowStationOf(c, rd, hp, mountKey, weapon, station);
            return HC77RapidDragonLogic.SecondsPressToLip(rd, row, HC77RapidDragon.DoorsWait(c, rd));
        }

        /// <summary>S2-25 (2): toast when the release would leave the CG forward of the approach limit (never refuses).</summary>
        internal static void MaybeWarnCg(HC77AircraftController c, WeaponStation station)
        {
            var s = SettingsFor(c.Config);
            if (s == null || !s.CgWarningEnabled) return;
            var hp = NextHardpoint(station, out _);
            if (hp == null) return;
            var mount = hp.GetMount().WeaponMount;
            if (mount == null) return;
            var kind = HC77ReleaseGuardLogic.Classify(s, hp.transform != null ? hp.transform.name : null, mount.jsonKey);
            if (kind == HC77StationKind.Other) return;
            var pallet = kind == HC77StationKind.Pallet ? HC77ReleaseGuardLogic.PalletFor(s, mount.jsonKey) : null;
            // released mass: a whole pallet module, or the next unit of the hold
            var unit = c.Stations != null ? c.Stations.NextCargo.Def() : null;
            float item = pallet != null ? pallet.MassKg : unit != null ? unit.mass : 0f;
            if (item <= 0f) return;
            var root = c.Aircraft.transform;
            // distinct bodies: in simple physics the parts share one Rigidbody (AeroPart.cs:532-536) - count it once (R3-rt minor)
            var ids = new List<int>(); var ms = new List<float>(); var zs = new List<float>();
            foreach (var p in c.Aircraft.partLookup)
            {
                if (p == null || p.rb == null) continue;
                ids.Add(p.rb.GetInstanceID()); ms.Add(p.rb.mass); zs.Add(root.InverseTransformPoint(p.rb.worldCenterOfMass).z);
            }
            if (!HC77ReleaseGuardLogic.MassAndCgDistinct(ids, ms, zs, out float m, out float cgZ)) return;
            NextHardpoint(station, out var nextWeapon);
            float itemZ = root.InverseTransformPoint((nextWeapon != null ? nextWeapon.transform : hp.transform).position).z;   // the pallet's row
            float cgAfter = HC77ReleaseGuardLogic.CgAfterRelease(m, cgZ, item, itemZ);
            if (HC77ReleaseGuardLogic.CgWarning(s, m - item, cgAfter, out string msg)) c.Toast(msg);
        }

        internal static void Refused(HC77AircraftController c, string reason)
        {
            LastRefusal = reason;
            c.Toast(reason);
            HC77Log.Verbose($"{c.DisplayName}: release refused: {reason}");
        }
    }

    /// <summary>#0 WeaponManager.Fire() WeaponManager.cs:560 (public, void): refuse the press before anything is sent.</summary>
    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.Fire))]
    static class HC77Patch_P00_WeaponManagerFire
    {
        static bool Prepare() { HC77A1Switches.EnsureInitialized(); return true; }

        static bool Prefix(WeaponManager __instance, Aircraft ___aircraft, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            try
            {
                if (!HC77Plugin.IsOwned(___aircraft) || !___aircraft.LocalSim) return true;
                var c = HC77AircraftController.Get(___aircraft);
                var station = __instance.currentWeaponStation;               // WeaponManager.cs:22
                if (c == null || station == null) return true;
                // native early-outs first (WeaponManager.cs:562-571): where the native body fires nothing, no guard and no toast (R3-rt minor)
                if (station.SafetyIsOn(___aircraft) || ___aircraft.weaponStations.Count == 0) return true;
                if (station.WeaponInfo != null && station.WeaponInfo.gun) return true;      // guns / linked guns: never a guarded station
                if (___aircraft.remoteSim || !station.Ready() || station.SalvoInProgress) return true;
                if (HC77DroneBay.TryPress(c, __instance, station)) return false;            // R8: a drone waits for the open ramp (LaunchMount would use up the place)
                if (!HC77ReleaseGuard.WouldAllow(___aircraft, station, out string reason))
                {
                    HC77ReleaseGuard.Refused(c, reason);
                    return false;
                }
                if (c.ReleaseGuard != null && c.ReleaseGuard.Enabled) HC77ReleaseGuard.MaybeWarnCg(c, station);
                // S2-2: an allowed pallet press fires the whole next pallet here; the native body (one round / salvo) is absorbed
                if (HC77RapidDragon.TryPress(c, __instance, station)) return false;
                return true;
            }
            catch (Exception e) { HC77Log.WarnOnce("p00", "WeaponManager.Fire guard failed; press passes natively: " + e); return true; }
        }
    }

    /// <summary>#1 WeaponStation.LaunchMount(Unit, Unit, GlobalPosition) WeaponStation.cs:486 (public, void): the same checks for
    /// salvo rounds and runtime-issued module rounds; only where the owner simulates (RPC replays pass through).</summary>
    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.LaunchMount), new[] { typeof(Unit), typeof(Unit), typeof(GlobalPosition) })]
    static class HC77Patch_P01_LaunchMount
    {
        static bool Prefix(WeaponStation __instance, Unit owner, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            try
            {
                if (!(owner is Aircraft a) || !HC77Plugin.IsOwned(a) || !a.LocalSim) return true;
                if (HC77RapidDragon.PressInProgress) return true;                    // rounds of a press P00 already allowed (S2-2)
                var c = HC77AircraftController.Get(a);
                if (c == null) return true;
                if (HC77ReleaseGuard.WouldAllow(a, __instance, out string reason)) return true;
                HC77ReleaseGuard.Refused(c, reason);
                return false;
            }
            catch (Exception e) { HC77Log.WarnOnce("p01", "WeaponStation.LaunchMount guard failed; round passes natively: " + e); return true; }
        }
    }
}
