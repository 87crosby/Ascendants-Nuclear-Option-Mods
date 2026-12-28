// HC77DroneBay (round R8, game 0.35): releases the game's own Q-4D drones over the rear ramp. Decisions and the path are in
// Logic/HC77DroneBayLogic.cs. Everything that makes the drone real stays native: the mount, its mass and drag, the network launch, the spawn of
// an AI aircraft on the carrier's side with its own weapons and fuel, and the 4 s control lock.
//
// Native facts [V decompile 716C1218]:
//   * MountedUnit.Fire opens the hardpoint's bay doors and starts RailLaunch at once; RailLaunch does NOT wait for a door. It adds
//     railSpeed * deltaTime * railVector to the local position every frame, reading both fields each time, until railLength is used up, then the
//     server spawns the aircraft at the mount (Spawner.SpawnAircraft).
//   * railVector is a private runtime field that Awake sets from railDirection; the native mounts point down (belly doors of the C-75).
//   * WeaponStation.LaunchMount advances weaponIndex whether or not the weapon fired, so a press must be held BEFORE it is called.
// So: the rail of a drone on a rear-ramp hardpoint is pointed aft when it is attached (all peers), steered along the path while it slides (all
// peers), and the owner's press is held (P00, HC77ReleaseGuard) until the ramp and the hatch are open and the way is free.
// An aircraft without a drone on a rear-ramp hardpoint, and every other aircraft, stays native.
// Who decides: the peer that simulates the aircraft (Aircraft.LocalSim), NOT HC77SimMode.Local. The game flies AI aircraft away from the camera in
// simple physics; for this runtime that is mode Remote on the very peer that must release (flight e2, 2026-12-22: ramp open, no drone released).
// The door controller does no steps in that mode, so its doors are looked up here (EnsureSetup) and the game's own 40 s door timer keeps the ramp open.
using System;
using System.Collections.Generic;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77DroneBay : HC77Feature
    {
        static readonly AccessTools.FieldRef<MountedUnit, Vector3> RailVector = HC77Reflect.Field<MountedUnit, Vector3>("railVector");
        static readonly AccessTools.FieldRef<MountedUnit, float> RailSpeed = HC77Reflect.Field<MountedUnit, float>("railSpeed");
        static readonly AccessTools.FieldRef<MountedUnit, float> RailLength = HC77Reflect.Field<MountedUnit, float>("railLength");
        static readonly AccessTools.FieldRef<MountedUnit, float> RailDelay = HC77Reflect.Field<MountedUnit, float>("railDelay");
        static readonly AccessTools.FieldRef<MountedUnit, bool> FiredField = HC77Reflect.Field<MountedUnit, bool>("fired");
        static readonly AccessTools.FieldRef<Weapon, Hardpoint> WeaponHardpoint = HC77Reflect.Field<Weapon, Hardpoint>("hardpoint");

        internal static bool Ready => RailVector != null && RailSpeed != null && RailLength != null && RailDelay != null && FiredField != null && WeaponHardpoint != null;

        /// <summary>Ramp hinge to ramp lip along the hold (m): lip station 63.88 - hinge station 51.4.</summary>
        const float HingeToLipM = 12.48f;

        sealed class Item { public MountedUnit Mu; public float X, Y, Aft; public HC77DroneState State; }

        readonly List<Item> items = new List<Item>();
        readonly List<HC77DroneSlot> slots = new List<HC77DroneSlot>();
        WeaponStation pending;
        Unit pendingTarget;
        double pendingUntil, lastRelease = -100, clearAt = -1, nextScan;
        object token;

        public HC77DroneBay(HC77AircraftController owner) : base(owner, "DroneBay") { }

        public override bool Enabled => Ready && owner.Mode != HC77SimMode.Preview && owner.Mode != HC77SimMode.None && HC77Plugin.On(HC77A1Switches.DoorController);

        /// <summary>Drones still in the hold.</summary>
        public int Stowed { get { int n = 0; foreach (var i in items) if (i.State == HC77DroneState.Stowed) n++; return n; } }

        // ---- geometry --------------------------------------------------------------------------------------------------

        static float HingeZ(HC77AircraftController c) => (c.Doors != null ? c.Doors.Settings : new HC77DoorSettings()).LipZ + HingeToLipM;

        /// <summary>The hardpoint's door is this aircraft's rear ramp (the bay doors are set in the bundle).</summary>
        static bool RearExit(Hardpoint hp)
        {
            if (hp == null || hp.bayDoors == null) return false;
            foreach (var d in hp.bayDoors) if (d is CargoRamp r && r != null && r.transform.name == HC77Names.Ramp) return true;
            return false;
        }

        /// <summary>P31, all peers and the hangar preview: point the rail of a drone on a rear-ramp hardpoint aft (the full path length, so that
        /// even an unsteered launch ends behind the ramp).</summary>
        internal static void OnAttached(Aircraft aircraft, MountedUnit mu, Hardpoint hp)
        {
            if (!Ready || mu == null || !RearExit(hp)) return;
            var c = HC77AircraftController.Get(aircraft);
            float hinge = c != null ? HingeZ(c) : new HC77DoorSettings().LipZ + HingeToLipM;
            Vector3 p = aircraft.transform.InverseTransformPoint(mu.transform.position);
            RailVector(mu) = Vector3.back;
            RailSpeed(mu) = HC77DronePath.SpeedMps;
            RailDelay(mu) = 0f;
            RailLength(mu) = HC77DronePath.Length(p.x, hinge - p.z);
        }

        /// <summary>P32: firing order of a drone station, rear bay first.</summary>
        internal static void Sort(WeaponStation station, Aircraft aircraft)
        {
            if (!Ready || station == null || station.Weapons == null || station.Weapons.Count < 2) return;
            foreach (var w in station.Weapons) if (!(w is MountedUnit) || !RearExit(WeaponHardpoint(w))) return;
            var root = aircraft.transform;
            station.Weapons.Sort((a, b) =>
            {
                Vector3 p = root.InverseTransformPoint(a.transform.position), q = root.InverseTransformPoint(b.transform.position);
                return HC77DroneRules.Compare(-p.z, p.x, -q.z, q.x);
            });
        }

        void Scan()
        {
            var a = Aircraft;
            float hinge = HingeZ(owner);
            items.RemoveAll(i => i.Mu == null);
            foreach (var ws in a.weaponStations)
            {
                if (ws == null || ws.Weapons == null) continue;
                foreach (var w in ws.Weapons)
                {
                    if (!(w is MountedUnit mu) || mu == null || !RearExit(WeaponHardpoint(mu)) || items.Exists(i => i.Mu == mu)) continue;
                    if (FiredField(mu)) continue;                                     // seen first after its launch: leave it native
                    Vector3 p = a.transform.InverseTransformPoint(mu.transform.position);
                    items.Add(new Item { Mu = mu, X = p.x, Y = p.y, Aft = hinge - p.z });
                }
            }
        }

        // ---- per frame -------------------------------------------------------------------------------------------------

        protected override void FrameStep(float dt)
        {
            double now = Time.timeAsDouble;
            if (now >= nextScan) { nextScan = now + 1.0; Scan(); }
            if (items.Count == 0 && token == null && pending == null) return;
            bool sliding = false;
            foreach (var i in items)
            {
                if (i.Mu == null) { i.State = HC77DroneState.Gone; continue; }
                var before = i.State;
                i.State = !FiredField(i.Mu) ? HC77DroneState.Stowed : i.Mu.gameObject.activeSelf ? HC77DroneState.Sliding : HC77DroneState.Gone;
                if (i.State == HC77DroneState.Sliding) { sliding = true; Steer(i); }
                if (before == HC77DroneState.Sliding && i.State == HC77DroneState.Gone)
                {
                    clearAt = now + HC77DroneRules.HoldAfter(Stowed);
                    HC77Log.Info($"{owner.DisplayName}: drone released behind the ramp ({Stowed} left in the hold)");
                }
            }
            if (!Aircraft.LocalSim) { if (pending != null || token != null) Drop(); return; }   // another peer decides (now)
            if (pending != null) StepPending(now);
            if (token != null && pending == null && !sliding && now >= clearAt) { owner.Doors?.ReleaseKeepOpen(token); token = null; }
        }

        /// <summary>The native loop moves the mount along railVector (in the hardpoint's frame) at the end of this frame.</summary>
        void Steer(Item i)
        {
            var root = Aircraft.transform; var parent = i.Mu.transform.parent;
            Vector3 p = root.InverseTransformPoint(i.Mu.transform.position);
            float hinge = HingeZ(owner);
            HC77DronePath.Direction(i.X, p.x, p.y - i.Y, hinge - p.z, out float dx, out float dy, out float dAft);
            Vector3 world = root.TransformDirection(new Vector3(dx, dy, -dAft));
            RailVector(i.Mu) = parent != null ? parent.InverseTransformDirection(world) : world;
        }

        // ---- the press (owner side) -----------------------------------------------------------------------------------

        /// <summary>P00, after the native early-outs: true = this press was handled here (held, released or refused), the native body must not
        /// run. False for every station that does not fire a drone over the rear ramp.</summary>
        internal static bool TryPress(HC77AircraftController c, WeaponManager wm, WeaponStation station)
        {
            var f = c?.Drones;
            if (f == null || !f.Enabled || f.Failed) return false;
            var hp = HC77ReleaseGuard.NextHardpoint(station, out var weapon);
            if (!(weapon is MountedUnit mu) || !RearExit(hp)) return false;
            try { f.Press(station, mu, hp, FirstTarget(wm)); }
            catch (Exception e) { f.Fail(e); return false; }
            return true;
        }

        static Unit FirstTarget(WeaponManager wm) { var t = wm != null ? wm.GetTargetList() : null; return t != null && t.Count > 0 ? t[0] : null; }

        HC77DroneVerdict Evaluate(MountedUnit mu, double now, out string reason)
        {
            slots.Clear();
            foreach (var i in items) if (i.Mu != null) slots.Add(new HC77DroneSlot { Id = i.Mu.GetInstanceID(), X = i.X, Aft = i.Aft, State = i.State });
            var d = owner.Doors; var s = d != null ? d.Settings : new HC77DoorSettings();
            var di = owner.SampleDoorInputs(false);
            bool latched = d != null && d.Enabled && d.LandingLatched;
            return HC77DroneRules.Check(slots, mu.GetInstanceID(), new HC77DroneInputs
            {
                OnGround = di.OnGround(s), LandingLatched = latched, RampOpen = RampFullyOpen(), RadarAlt = di.RadarAlt, Ias = di.Ias,
                Now = now, LastRelease = lastRelease
            }, out reason);
        }

        /// <summary>CargoRamp.IsOpen is true from 10 deg on; a drone needs the ramp at its end position and the upper hatch out of the way.</summary>
        bool RampFullyOpen()
        {
            var d = owner.Doors;
            d?.EnsureSetup();                                                          // simple physics: the controller has not stepped
            if (d == null || d.RearRamp == null) return false;
            return HC77DoorNative.GetState(d.RearRamp) == HC77DoorNative.StateOpen && (d.Hatch == null || HC77DoorNative.Get(HC77DoorNative.OpenAmount, d.Hatch) >= 0.95f);
        }

        void Press(WeaponStation station, MountedUnit mu, Hardpoint hp, Unit target)
        {
            double now = Time.timeAsDouble;
            if (pending != null) return;                                                 // one press is waiting for the ramp already
            Scan();
            switch (Evaluate(mu, now, out string reason))
            {
                case HC77DroneVerdict.Release: Release(station, target, now); break;
                case HC77DroneVerdict.OpenRamp:
                    Hold();
                    hp.SpringOpenBayDoors();
                    pending = station; pendingTarget = target; pendingUntil = now + HC77DroneRules.RampWaitS;
                    owner.Toast(reason);
                    break;
                case HC77DroneVerdict.Refuse: if (reason != null) owner.Toast(reason); break;
            }
        }

        void StepPending(double now)
        {
            var station = pending;
            var hp = HC77ReleaseGuard.NextHardpoint(station, out var weapon);
            if (!(weapon is MountedUnit mu) || !RearExit(hp)) { pending = null; clearAt = now; return; }
            var v = Evaluate(mu, now, out string reason);
            if (v == HC77DroneVerdict.Release) { pending = null; Release(station, pendingTarget, now); }
            else if (v == HC77DroneVerdict.Refuse) { pending = null; clearAt = now; if (reason != null) owner.Toast(reason); }
            else if (now >= pendingUntil) { pending = null; clearAt = now; owner.Toast(HC77DroneRules.ToastTimeout); }
        }

        void Hold() { if (token == null && owner.Doors != null) token = owner.Doors.AcquireKeepOpen(HC77Door.RearRamp, HC77KeepOpenReason.DroneRail); }

        void Release(WeaponStation station, Unit target, double now)
        {
            Hold();
            lastRelease = now; clearAt = now + HC77DroneRules.ClearS;
            var a = Aircraft;
            station.LaunchMount(a, target, a.GlobalPosition() + a.transform.forward * 50000f);   // as WeaponManager.Fire: network launch, ammo, station index
        }

        protected override void RestoreNative() => Drop();
        protected override void ReleaseOnTeardown() { pending = null; token = null; items.Clear(); }

        void Drop()
        {
            pending = null; pendingTarget = null;
            if (token != null) { owner.Doors?.ReleaseKeepOpen(token); token = null; }
        }
    }

    // ---- Harmony patches (round R8; no design harmony_patches row, patch-map index null) ----------------------------------

    /// <summary>P31 MountedUnit.AttachToHardpoint(Aircraft, Hardpoint, WeaponMount), postfix, every peer: the rail of a drone in the hold points
    /// aft. Only on an owned aircraft and a hardpoint whose door is the rear ramp.</summary>
    [HarmonyPatch(typeof(MountedUnit), nameof(MountedUnit.AttachToHardpoint), new[] { typeof(Aircraft), typeof(Hardpoint), typeof(WeaponMount) })]
    static class HC77Patch_P31_MountedUnitAttach
    {
        static void Postfix(MountedUnit __instance, Aircraft aircraft, Hardpoint hardpoint)
        {
            try { if (HC77Plugin.IsOwned(aircraft)) HC77DroneBay.OnAttached(aircraft, __instance, hardpoint); }
            catch (Exception e) { HC77Log.WarnOnce("p31", "MountedUnit.AttachToHardpoint hook failed; the drone keeps its native rail: " + e); }
        }
    }

    /// <summary>P32 WeaponStation.SortWeapons(Aircraft), postfix, every peer (the index of the next weapon must be the same everywhere): rear
    /// bay first for a station that holds only drones of the hold.</summary>
    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.SortWeapons), new[] { typeof(Aircraft) })]
    static class HC77Patch_P32_SortDrones
    {
        static void Postfix(WeaponStation __instance, Aircraft aircraft)
        {
            try { if (HC77Plugin.IsOwned(aircraft)) HC77DroneBay.Sort(__instance, aircraft); }
            catch (Exception e) { HC77Log.WarnOnce("p32", "WeaponStation.SortWeapons hook failed; native order: " + e); }
        }
    }
}
