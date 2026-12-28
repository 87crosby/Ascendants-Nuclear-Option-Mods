// HC74RampSeatLogic: the rear-ramp seat pass (DECISIONS S2-14; lane runtime-A1, R3). Pure (System only).
// Native facts [V GA CargoRamp.cs]: CargoRamp_OnSpawned (:160-172) starts EnableLatch(report: false) (:162), which waits one
// FixedUpdate (:120) and adds the latch FixedJoint at currentAngle 0 = identity = the ramp 2 deg open (MECH-1 side effect);
// Closing() (:238-259) slews to +2 deg and re-latches with EnableLatch(report: true) -> "Locking Cargo Door" (:123);
// DisableLatch (:138-158) reports "Unlocking Cargo Door" (:154). The seat pass (after the spawn latch exists): remove the spawn
// latch joint silently, rampState = closing, enabled = true; the native Closing then re-latches at the latch angle. Toasts are
// swallowed only inside the seat window (<= 1 s after the pass started) and only the two lock texts.
using System;

namespace HC74Runtime.Logic
{
    public enum HC74SeatState { Idle, WaitingForLatch, Seating, Done, GaveUp }

    public sealed class HC74RampSeatMachine
    {
        public const string UnlockText = "Unlocking Cargo Door", LockText = "Locking Cargo Door";
        /// <summary>Seat window (s): toasts are swallowed only this long after the pass started (harmony_patches[8]).</summary>
        public const float Window = 1.0f;
        /// <summary>Frames to wait for the spawn latch joint before seating anyway [I: EnableLatch waits one FixedUpdate].</summary>
        public const int MaxWaitFrames = 30;

        public HC74SeatState State { get; private set; } = HC74SeatState.Idle;
        public double StartedAt { get; private set; } = double.NaN;
        int waitFrames;

        /// <summary>CargoRamp_OnSpawned postfix: schedule the pass (seat_at_spawn).</summary>
        public void OnSpawned(bool seatAtSpawn)
        {
            if (!seatAtSpawn || State != HC74SeatState.Idle) return;
            State = HC74SeatState.WaitingForLatch;
            waitFrames = 0;
        }

        /// <summary>One frame. Returns true on the frame the feature must run the seat pass (remove latch, rampState = closing,
        /// enabled = true). latchPresent = the spawn latch joint exists; latched = the ramp re-latched (CargoRamp disabled with a
        /// latch joint after Closing).</summary>
        public bool Step(double now, bool latchPresent, bool latched)
        {
            switch (State)
            {
                case HC74SeatState.WaitingForLatch:
                    if (latchPresent || ++waitFrames >= MaxWaitFrames)
                    {
                        State = HC74SeatState.Seating;
                        StartedAt = now;
                        return true;
                    }
                    return false;
                case HC74SeatState.Seating:
                    if (latched && now > StartedAt) State = HC74SeatState.Done;
                    else if (now - StartedAt > Window) State = HC74SeatState.GaveUp;
                    return false;
                default: return false;
            }
        }

        /// <summary>True while the swallow window is open (seat pass started, at most Window s ago).</summary>
        public bool WindowOpen(double now) => !double.IsNaN(StartedAt) && now >= StartedAt && now - StartedAt <= Window;

        /// <summary>AircraftActionsReport.ReportText prefix decision: swallow only the two lock texts inside the window.</summary>
        public bool ShouldSwallow(string text, double now) => WindowOpen(now) && (text == UnlockText || text == LockText);
    }
}
