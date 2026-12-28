// HC77RampSeatLogic: the rear-ramp seat pass (DECISIONS S2-14; lane runtime-A1, R3). Pure (System only).
// Native facts [V GA CargoRamp.cs]: CargoRamp_OnSpawned (:160-172) starts EnableLatch(report: false) (:162), which waits one
// FixedUpdate (:120) and adds the latch FixedJoint at currentAngle 0 = identity = the ramp 2 deg open (MECH-1 side effect);
// Closing() (:238-259) slews to +2 deg and re-latches with EnableLatch(report: true) -> "Locking Cargo Door" (:123);
// DisableLatch (:138-158) reports "Unlocking Cargo Door" (:154). The seat pass (after the spawn latch exists): remove the spawn
// latch joint silently, rampState = closing, enabled = true; the native Closing then re-latches at the latch angle. Toasts are
// swallowed only inside the seat window (<= 1 s after the pass started) and only the two lock texts.
using System;

namespace HC77Runtime.Logic
{
    public enum HC77SeatState { Idle, WaitingForLatch, Seating, Done, GaveUp }

    public sealed class HC77RampSeatMachine
    {
        public const string UnlockText = "Unlocking Cargo Door", LockText = "Locking Cargo Door";
        /// <summary>Seat window (s): toasts are swallowed only this long after the pass started (harmony_patches[8]).</summary>
        public const float Window = 1.0f;
        /// <summary>Frames to wait for the spawn latch joint before seating anyway [I: EnableLatch waits one FixedUpdate].</summary>
        public const int MaxWaitFrames = 30;

        public HC77SeatState State { get; private set; } = HC77SeatState.Idle;
        public double StartedAt { get; private set; } = double.NaN;
        int waitFrames;

        /// <summary>CargoRamp_OnSpawned postfix: schedule the pass (seat_at_spawn).</summary>
        public void OnSpawned(bool seatAtSpawn) => OnSpawned(seatAtSpawn, alreadySeated: false);

        /// <summary>CargoRamp_OnSpawned postfix (0.3.8): when the ramp already sits on the closed side of fuselageLatch at spawn
        /// (0 deg flush mesh + -0.15 deg latch), mark Done immediately instead of breaking the spawn latch to over-close.</summary>
        public void OnSpawned(bool seatAtSpawn, bool alreadySeated)
        {
            if (State != HC77SeatState.Idle) return;
            if (alreadySeated) { State = HC77SeatState.Done; return; }
            if (!seatAtSpawn) return;
            State = HC77SeatState.WaitingForLatch;
            waitFrames = 0;
        }

        /// <summary>One frame. Returns true on the frame the feature must run the seat pass (remove latch, rampState = closing,
        /// enabled = true). latchPresent = the spawn latch joint exists; latched = the ramp re-latched (CargoRamp disabled with a
        /// latch joint after Closing).</summary>
        public bool Step(double now, bool latchPresent, bool latched)
        {
            switch (State)
            {
                case HC77SeatState.WaitingForLatch:
                    if (latchPresent || ++waitFrames >= MaxWaitFrames)
                    {
                        State = HC77SeatState.Seating;
                        StartedAt = now;
                        return true;
                    }
                    return false;
                case HC77SeatState.Seating:
                    if (latched && now > StartedAt) State = HC77SeatState.Done;
                    else if (now - StartedAt > Window) State = HC77SeatState.GaveUp;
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
