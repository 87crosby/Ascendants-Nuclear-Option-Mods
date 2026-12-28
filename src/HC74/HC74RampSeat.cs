// HC74RampSeat (lane runtime-A1, R3): DECISIONS S2-14 rear-ramp re-latch at spawn; state machine in Logic/HC74RampSeatLogic.cs.
// P07 CargoRamp.CargoRamp_OnSpawned() postfix (CargoRamp.cs:160, private) records the ramp; the controller (attached by the
// integrator's physics-mode hooks, which may run before or after onInitialize) picks it up on its next frame, waits for the spawn
// latch joint (EnableLatch waits one FixedUpdate, CargoRamp.cs:120-129), removes it silently (no DisableLatch -> no "Unlocking"),
// sets rampState = closing and enables the ramp: native Closing() re-latches at the latch angle (CargoRamp.cs:240-251).
// P08 AircraftActionsReport.ReportText(string, float) prefix (AircraftActionsReport.cs:19) swallows "Unlocking / Locking Cargo
// Door" only inside the 1 s seat window of an owned local aircraft.
using System;
using System.Collections.Generic;
using HarmonyLib;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    public sealed class HC74RampSeat : HC74Feature
    {
        static readonly HashSet<CargoRamp> spawned = new HashSet<CargoRamp>();
        static readonly List<HC74RampSeat> live = new List<HC74RampSeat>();

        readonly HC74RampSeatMachine machine = new HC74RampSeatMachine();
        readonly bool seatAtSpawn;

        public HC74RampSeat(HC74AircraftController owner) : base(owner, "RampSeat")
        {
            seatAtSpawn = HC74Json.Bool(owner.Config?.Raw, "doors.rear_ramp.seat_at_spawn", true);
            live.Add(this);
        }

        public override bool Enabled => owner.Mode == HC74SimMode.Local && HC74Plugin.On(HC74A1Switches.RampSeat) && HC74DoorNative.Ready;

        public HC74SeatState State => machine.State;

        internal static void NoteSpawned(CargoRamp ramp)
        {
            if (ramp == null) return;
            spawned.RemoveWhere(r => r == null);   // destroyed ramps of remote / unloaded aircraft
            spawned.Add(ramp);
        }

        protected override void FrameStep(float dt)
        {
            owner.Doors?.EnsureSetup();
            owner.Doors?.EnsureRearFlushLatch();
            var ramp = owner.Doors?.RearRamp;
            if (ramp == null) return;
            // 0.5.11: HC-74 rear ramp meshes (ramp_skin / ramp_hold) are authored dead-flush at 0.0 deg identity (< 0.5 mm seam).
            // Keeping the native spawn latch avoids cranking the closed ramp +1.93 deg (+39 cm) upward into the tailcone.
            bool needSeat = HC74RampFlushLogic.NeedsSpawnSeat(seatAtSpawn, flushAtIdentity: true);
            if (machine.State == HC74SeatState.Idle && spawned.Remove(ramp)) machine.OnSpawned(needSeat);
            if (machine.State != HC74SeatState.WaitingForLatch && machine.State != HC74SeatState.Seating) return;
            var latch = HC74DoorNative.LatchJoint != null ? HC74DoorNative.LatchJoint(ramp) : null;
            bool latched = !ramp.enabled && latch != null;
            if (machine.Step(Time.unscaledTimeAsDouble, latch != null, latched))
            {
                if (latch != null)
                {
                    UnityEngine.Object.Destroy(latch);
                    HC74DoorNative.LatchJoint(ramp) = null;
                }
                HC74DoorNative.SetState(ramp, HC74DoorNative.StateClosing);
                ramp.enabled = true;
                HC74Log.Verbose($"{owner.DisplayName}: rear ramp seat pass started (S2-14).");
            }
            if (machine.State == HC74SeatState.GaveUp)
                HC74Log.WarnOnce("seat:gaveup:" + owner.DisplayName, $"{owner.DisplayName}: rear ramp did not re-latch within {HC74RampSeatMachine.Window} s of the seat pass.");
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
    static class HC74Patch_P07_CargoRampOnSpawned
    {
        static bool Prepare() { HC74A1Switches.EnsureInitialized(); return true; }

        static void Postfix(CargoRamp __instance)
        {
            try
            {
                var part = __instance != null ? __instance.GetComponentInParent<UnitPart>() : null;
                if (part == null || !(part.parentUnit is Aircraft a) || !HC74Plugin.IsOwned(a)) return;
                HC74RampSeat.NoteSpawned(__instance);
            }
            catch (Exception e) { HC74Log.WarnOnce("p07", "CargoRamp_OnSpawned hook failed; ramp stays native: " + e); }
        }
    }

    /// <summary>#8 AircraftActionsReport.ReportText(string, float) AircraftActionsReport.cs:19: skipping prefix inside the seat window.</summary>
    [HarmonyPatch(typeof(AircraftActionsReport), nameof(AircraftActionsReport.ReportText), new[] { typeof(string), typeof(float) })]
    static class HC74Patch_P08_ReportText
    {
        static bool Prefix(string report, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            try
            {
                if (report != HC74RampSeatMachine.UnlockText && report != HC74RampSeatMachine.LockText) return true;
                return !HC74RampSeat.ShouldSwallow(report);
            }
            catch (Exception e) { HC74Log.WarnOnce("p08", "ReportText hook failed: " + e); return true; }
        }
    }
}
