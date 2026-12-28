// HC77RampSeat (lane runtime-A1, R3): DECISIONS S2-14 rear-ramp re-latch at spawn; state machine in Logic/HC77RampSeatLogic.cs.
// P07 CargoRamp.CargoRamp_OnSpawned() postfix (CargoRamp.cs:160, private) records the ramp; the controller (attached by the
// integrator's physics-mode hooks, which may run before or after onInitialize) picks it up on its next frame, waits for the spawn
// latch joint (EnableLatch waits one FixedUpdate, CargoRamp.cs:120-129), removes it silently (no DisableLatch -> no "Unlocking"),
// sets rampState = closing and enables the ramp: native Closing() re-latches at the latch angle (CargoRamp.cs:240-251).
// P08 AircraftActionsReport.ReportText(string, float) prefix (AircraftActionsReport.cs:19) swallows "Unlocking / Locking Cargo
// Door" only inside the 1 s seat window of an owned local aircraft.
using System;
using System.Collections.Generic;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77RampSeat : HC77Feature
    {
        static readonly HashSet<CargoRamp> spawned = new HashSet<CargoRamp>();
        static readonly List<HC77RampSeat> live = new List<HC77RampSeat>();
        static readonly AccessTools.FieldRef<CargoRamp, Transform> RampLatch = HC77Reflect.Field<CargoRamp, Transform>("rampLatch");
        static readonly AccessTools.FieldRef<CargoRamp, Transform> FuselageLatch = HC77Reflect.Field<CargoRamp, Transform>("fuselageLatch");

        readonly HC77RampSeatMachine machine = new HC77RampSeatMachine();
        readonly bool seatAtSpawn;

        public HC77RampSeat(HC77AircraftController owner) : base(owner, "RampSeat")
        {
            seatAtSpawn = HC77Json.Bool(owner.Config?.Raw, "doors.rear_ramp.seat_at_spawn", false);
            live.Add(this);
        }

        static bool IsAlreadySeated(CargoRamp ramp)
        {
            if (ramp == null || RampLatch == null || FuselageLatch == null) return false;
            var rl = RampLatch(ramp);
            var fl = FuselageLatch(ramp);
            if (rl == null || fl == null) return false;
            return Vector3.Dot(rl.position - fl.position, fl.forward) >= 0f;
        }

        public override bool Enabled => owner.Mode == HC77SimMode.Local && HC77Plugin.On(HC77A1Switches.RampSeat) && HC77DoorNative.Ready;

        public HC77SeatState State => machine.State;

        internal static void NoteSpawned(CargoRamp ramp)
        {
            if (ramp == null) return;
            spawned.RemoveWhere(r => r == null);   // destroyed ramps of remote / unloaded aircraft
            spawned.Add(ramp);
        }

        protected override void FrameStep(float dt)
        {
            owner.Doors?.EnsureSetup();
            var ramp = owner.Doors?.RearRamp;
            if (ramp == null) return;
            if (machine.State == HC77SeatState.Idle && spawned.Remove(ramp)) machine.OnSpawned(seatAtSpawn, IsAlreadySeated(ramp));
            if (machine.State != HC77SeatState.WaitingForLatch && machine.State != HC77SeatState.Seating) return;
            var latch = HC77DoorNative.LatchJoint != null ? HC77DoorNative.LatchJoint(ramp) : null;
            bool latched = !ramp.enabled && latch != null;
            if (machine.Step(Time.unscaledTimeAsDouble, latch != null, latched))
            {
                if (latch != null)
                {
                    UnityEngine.Object.Destroy(latch);
                    HC77DoorNative.LatchJoint(ramp) = null;
                }
                HC77DoorNative.SetState(ramp, HC77DoorNative.StateClosing);
                ramp.enabled = true;
                HC77Log.Verbose($"{owner.DisplayName}: rear ramp seat pass started (S2-14).");
            }
            if (machine.State == HC77SeatState.GaveUp)
                HC77Log.WarnOnce("seat:gaveup:" + owner.DisplayName, $"{owner.DisplayName}: rear ramp did not re-latch within {HC77RampSeatMachine.Window} s of the seat pass.");
        }

        /// <summary>P08 decision: any live seat window of a local owned aircraft swallows the two lock texts.</summary>
        internal static bool ShouldSwallow(string text)
        {
            double now = Time.unscaledTimeAsDouble;
            for (int k = live.Count - 1; k >= 0; k--)
            {
                var s = live[k];
                if (s == null) { live.RemoveAt(k); continue; }
                if (s.Failed || !s.Enabled) continue;
                if (s.machine.ShouldSwallow(text, now) && s.owner.IsLocalPlayer) return true;
            }
            return false;
        }

        protected override void RestoreNative() => live.Remove(this);
        protected override void ReleaseOnTeardown() => live.Remove(this);
    }

    /// <summary>#7 CargoRamp.CargoRamp_OnSpawned() CargoRamp.cs:160 (private, void): record the ramp for the seat pass.</summary>
    [HarmonyPatch(typeof(CargoRamp), "CargoRamp_OnSpawned")]
    static class HC77Patch_P07_CargoRampOnSpawned
    {
        static bool Prepare() { HC77A1Switches.EnsureInitialized(); return true; }

        static void Postfix(CargoRamp __instance)
        {
            try
            {
                var part = __instance != null ? __instance.GetComponentInParent<UnitPart>() : null;
                if (part == null || !(part.parentUnit is Aircraft a) || !HC77Plugin.IsOwned(a)) return;
                HC77RampSeat.NoteSpawned(__instance);
                HC77Structure.OnHinge(a, __instance);
            }
            catch (Exception e) { HC77Log.WarnOnce("p07", "CargoRamp_OnSpawned hook failed; ramp stays native: " + e); }
        }
    }

    /// <summary>#8 AircraftActionsReport.ReportText(string, float) AircraftActionsReport.cs:19: skipping prefix inside the seat window.</summary>
    [HarmonyPatch(typeof(AircraftActionsReport), nameof(AircraftActionsReport.ReportText), new[] { typeof(string), typeof(float) })]
    static class HC77Patch_P08_ReportText
    {
        static bool Prefix(string report, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            try
            {
                if (report != HC77RampSeatMachine.UnlockText && report != HC77RampSeatMachine.LockText) return true;
                return !HC77RampSeat.ShouldSwallow(report);
            }
            catch (Exception e) { HC77Log.WarnOnce("p08", "ReportText hook failed: " + e); return true; }
        }
    }
}
