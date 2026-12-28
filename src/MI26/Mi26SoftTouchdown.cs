using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Mi26
{
    // Game 0.35 (the .cs:line numbers below are those of 0.34.6): native no longer cuts the collective at 2 m. It keeps its
    // auto-hover sinking at 2.7 m/s down to 0.1 m and only then cuts, the harder landing for 100 kg turrets and for uneven ground,
    // where the radar altitude never gets below 0.1 m. So the law stays; what native did below 2 m (brake 1, neutral stick,
    // collective 0 when the law is over) is written here now, for landings only: within LandingM of the destination, not in the
    // modes that drop from the air.
    // F11 (RULINGS-F11 item 2, A:/Mi26-work/lanes/F8-STATUS.md F11): soft AI touchdown for the Mi-26 below 2 m radar altitude.
    // Native AIHeloTransportState.FixedUpdateState (:627-633) writes collective 0, brake 1 and neutral pitch/roll/yaw on every
    // tick below radarAlt 2 m, so the 38.9 t Mi-26 falls the last 1.6-2 m and lands at 4.6-5.9 m/s (17 AI land deliveries
    // F6-F10E, A:/Mi26-work/diag/F11/touchdowns.json); F10E case 22 d1 put its 100 kg chin turret (native part "nose") onto a
    // 1.32 m raised box of the Helipad (1) colmesh at 5.07 m/s and broke its joint. This file keeps the collective so the sink
    // rate follows a commanded profile down to the gear, then hands back to native.
    //  Capture: HeloControlsFilter.Filter postfix (Priority.Last), records the post-Filter inputs (native Hover + AutoHover +
    //  FBW, after Mi26Envelope) of the Mi-26 AI whose transport tick is running (armedInputs, set by Arm, cleared by Disarm).
    //  Act: AIHeloTransportState.FixedUpdateState postfix (Priority.Last) after the native :627-633 cut of the SAME tick: what it
    //  writes to controlInputs (= aircraft.GetInputs(), PilotBaseState.cs:55) is the command the rotor reads (RotorShaft.cs:505-517).
    //  Law (SoftTd, pure, F8MTests rows f11.*): below 2 m, vsCmd = -Lerp(0.8, 2.0, clamp01(ra - 1)); PI on vy around cRef (EMA of
    //  the applied collective in the 2-8 m hover-down); cyclic = the captured FBW cyclic clamped +-0.15 (yaw +-0.2) and faded to 0
    //  between ra 0.4 and 0.2; ends (latched per visit, one softEnd line) on gear height (why ra), a held arrest (why arrest), an
    //  attitude change from the soft-start attitude or a 2.5 deg/s rate (why abort) or 3.5 s (why timeout). An airborne timeout
    //  above 0.3 m ramps the collective down over 0.5 s instead of a step to 0. F11B (review major): an abort above 0.3 m settles
    //  instead of ramping: the law collective keeps running with the cyclic left at native 0 until the gear (Wow), a held arrest,
    //  the 3.5 s soft limit or an 8 deg attitude change (the last two then ramp as a timeout). A turret-first contact on a raised
    //  pad box therefore lets the mains down at the commanded ~0.8 m/s instead of ~2 m/s with the airframe pivoting on the turret.
    //  Then native (0 collective, brake 1) settles the aircraft.
    // Unchanged: native DeployCargo / touchedDownTime (they run on the first radarAlt < 2 && speed < 10 tick, before this postfix),
    // the 7 s take-off switch, Mi26TakeoffHold, the HoverDownGate (radarAlt >= 2 only), Mi26LzGuard. Not run for: the player, any
    // non-Mi-26, airdrop, NavalSupply, speed >= 10, a switched state. In-game safety (F8 lesson): no hierarchy / component lookup,
    // no part reference, typed FieldRefs (no unboxing), Unity-null checks, every patch body in try/catch with a one-shot error.
    // Constants: runtime literals this round (zip stays DLL-only: airframe.json is hashed into the manifest); DELTA request to move
    // them into airframe.json ai.tuning.softTouchdown in the next contract round (F10 DELTA F10-1 precedent).
    public static class SoftTd
    {
        public const float CutRaM = 2f;            // the native cut height of 0.34
        public const float LandingM = 100f;        // horizontal distance of a landing (AIHeloTransportState.ManageLanding)
        public const float RefTopM = 8f;           // cRef EMA band 2-8 m, |vy| < RefMaxVy
        public const float RefMaxVy = 3f;
        public const float RefTauS = 1f;
        // Hover collective without a sample. 0.35 has no rotor downwash below 8 m/s, so the rotor needs far less collective in the
        // hover: 0.12 at 28 t, 0.20 at 38.9 t, 0.33 at 56 t from the native blade equations at sea level (0.34: 0.31-0.39 at 38.9 t).
        public const float CRefFallback = 0.20f, CRefPerKg = 7.5e-6f, CRefMin = 0.10f, CRefMax = 0.35f;
        public const float SinkTargetMs = 0.8f;    // commanded sink from 1 m down (gear rating: hard limit 2.0 m/s)
        public const float SinkTopMs = 2.0f;       // commanded sink at 2 m = the native hover-down rate (no step)
        public const float Kp = 0.15f;             // collective per m/s
        public const float Ki = 0.15f;             // collective per m
        public const float IMax = 0.2f;
        public const float RaiseMax = 0.30f;       // throttle <= cRef + RaiseMax
        public const float CycMax = 0.15f, YawMax = 0.2f;
        public const float FadeHiM = 0.4f, FadeLoM = 0.2f;
        public const float AbortDPitchDeg = 1.5f, AbortDBankDeg = 2.5f, AbortRateDegS = 2.5f;   // turret pivot at 0.8 m/s = 4.1 deg/s; hover drift <= 0.7 deg/s (FLT)
        public const float GearExtM = 0.04f;       // unloaded main-gear extension (43.5 % x 381 kN / 4.2e6)
        public const float MainArmM = 2.5f;        // main wheel lateral arm
        public const float WowGearM = 0.05f;       // attitude-corrected lowest-gear height latch
        public const float WowRaM = 0.10f;         // plain radar-altitude latch (parked band +-0.03, FP-3)
        public const float ArrestRaM = 0.6f, ArrestVy = -0.15f, ArrestS = 0.25f, ArrestBelowRef = 0.05f;
        public const float SoftMaxS = 3.5f;
        public const float RampAboveM = 0.3f, RampS = 0.5f;
        public const float SettleMaxDeg = 8f;      // F11B: settle stops beyond 8 deg from the soft-start attitude (turret pivot on the 1.32 m box ~2.4 deg)
        public const float SpeedMax = 10f;         // native delivery band (AIHeloTransportState.cs:632)
        // F11C (review minors): body pitch/roll rates from rb.angularVelocity low-passed with RateTauS 0.1 s (first order, from 0 at
        // the soft start: a sustained 3.6 deg/s trips after ~0.12 s; a one-tick spike does not); the radarAlt staircase (the native
        // radar altitude updates every ~0.1 s) is replaced by raEst = ra + vy * (now - tChange); cRef fallback scaled by the mass.
        public const float RateTauS = 0.1f;
        public const float CRefMassKg = 38910f;    // massKg of CRefFallback

        public static float VsCmd(float ra)
        {
            float k = Clamp01(ra - 1f);
            return -(SinkTargetMs + (SinkTopMs - SinkTargetMs) * k);
        }

        // attitude-corrected height of the lowest main wheel above the ground (bank lowers the downhill main)
        public static float GearHeight(float ra, float bankDeg) =>
            ra - GearExtM - MainArmM * (float)Math.Sin(Math.Abs(bankDeg) * Math.PI / 180.0);

        public static bool Wow(float ra, float bankDeg) => GearHeight(ra, bankDeg) <= WowGearM || ra <= WowRaM;

        public static float Fade(float ra) => Clamp01((ra - FadeLoM) / (FadeHiM - FadeLoM));

        // Gate before any law work (decision units): true = this tick is not the soft path (native only). noLanding = a mode that
        // drops from the air, or the destination is farther than LandingM.
        public static bool Skip(bool isMi26, bool local, bool stateCurrent, bool airdrop, bool noLanding, float speed) =>
            !isMi26 || local || !stateCurrent || airdrop || noLanding || !(speed < SpeedMax);

        // cRef EMA (time constant RefTauS) of the applied collective while 2 <= ra < 8 and |vy| < 3. Above 2 m the per-visit
        // soft state is reset (a visit that climbs back above the cut starts over); returns true when an unlogged soft phase
        // ended this way (the caller logs softEnd why exit).
        public static bool Above(SoftTdState s, float ra, float vy, float applied, float dt)
        {
            if (ra >= CutRaM && ra < RefTopM && Math.Abs(vy) < RefMaxVy && !float.IsNaN(applied))
                s.CRef = float.IsNaN(s.CRef) ? applied : s.CRef + (applied - s.CRef) * Math.Min(1f, dt / RefTauS);
            bool open = s.Started && !s.Ended;
            s.ResetVisit();
            return open;
        }

        public const int EvNone = 0, EvStart = 1, EvEnd = 2;

        // One tick below 2 m. Returns true when (thr, pitch, roll, yaw) must be written (writeCyclic false = collective only).
        // ev: bit EvStart / EvEnd for the log lines. pitchDeg + = nose down, bankDeg + = left wing down (Mi26Probe convention).
        public static bool Step(SoftTdState s, float now, float dt, float ra, float vy, float pitchDeg, float bankDeg, float envCap,
            bool capOk, float capPitch, float capRoll, float capYaw,
            out float thr, out float pitch, out float roll, out float yaw, out bool writeCyclic, out int ev) =>
            Core(s, now, dt, ra, vy, pitchDeg, bankDeg, float.NaN, float.NaN, envCap, capOk, capPitch, capRoll, capYaw,
                out thr, out pitch, out roll, out yaw, out writeCyclic, out ev);

        // F11C runtime entry: raRaw = Aircraft.radarAlt (0.1 s staircase) -> RaEst; ratePDegS / rateBDegS = body pitch / roll rates
        // from rb.angularVelocity (deg/s, sign free: the abort uses magnitudes) -> RateTauS low-pass; massKg -> cRef fallback.
        // (Step above keeps the F11 finite-difference rate and the plain radar altitude for the F11 / F11B rows.)
        public static bool StepRt(SoftTdState s, float now, float dt, float raRaw, float vy, float pitchDeg, float bankDeg,
            float ratePDegS, float rateBDegS, float massKg, float envCap, bool capOk, float capPitch, float capRoll, float capYaw,
            out float thr, out float pitch, out float roll, out float yaw, out bool writeCyclic, out int ev)
        {
            s.MassKg = massKg;
            float ra = RaEst(s, now, raRaw, vy);
            return Core(s, now, dt, ra, vy, pitchDeg, bankDeg, float.IsNaN(ratePDegS) ? 0f : ratePDegS, float.IsNaN(rateBDegS) ? 0f : rateBDegS,
                envCap, capOk, capPitch, capRoll, capYaw, out thr, out pitch, out roll, out yaw, out writeCyclic, out ev);
        }

        // F11C: radar-altitude estimate between the ~0.1 s updates: the raw value is held until it changes (tChange); vy (m/s,
        // + up) extrapolates it, never above the raw value and never below 0.
        public static float RaEst(SoftTdState s, float now, float raRaw, float vy)
        {
            if (float.IsNaN(s.RaRaw) || raRaw != s.RaRaw) { s.RaRaw = raRaw; s.RaChangeT = now; }
            float e = raRaw + Math.Min(vy, 0f) * Math.Max(now - s.RaChangeT, 0f);
            s.RaEst = e < 0f ? 0f : e;
            return s.RaEst;
        }

        // F11C: the cRef fallback (no 2-8 m hover-down sample this visit) by the mass; NaN / non-positive mass = CRefFallback.
        public static float FallbackCRef(float massKg) =>
            float.IsNaN(massKg) || !(massKg > 0f) ? CRefFallback : Clamp(CRefFallback + CRefPerKg * (massKg - CRefMassKg), CRefMin, CRefMax);

        static bool Core(SoftTdState s, float now, float dt, float ra, float vy, float pitchDeg, float bankDeg, float ratePDegS, float rateBDegS,
            float envCap, bool capOk, float capPitch, float capRoll, float capYaw,
            out float thr, out float pitch, out float roll, out float yaw, out bool writeCyclic, out int ev)
        {
            thr = 0f; pitch = 0f; roll = 0f; yaw = 0f; writeCyclic = false; ev = EvNone;
            if (s.Ended)
            {
                if (s.Settle) return Settle(s, now, dt, ra, vy, pitchDeg, bankDeg, envCap, out thr);
                if (!s.Ramp) return false;
                float k = 1f - (now - s.RelT0) / RampS;
                if (k <= 0f) { s.Ramp = false; return false; }
                thr = s.RelFrom * k;
                return true;
            }
            if (!s.Started)
            {
                s.Started = true; s.T0 = now; s.I = 0f; s.Pitch0 = pitchDeg; s.Bank0 = bankDeg; s.PrevPitch = pitchDeg; s.PrevBank = bankDeg;
                s.PrevT = now; s.ArrestS = 0f; s.EntryRa = ra; s.EntryVy = vy; s.MaxDPitch = 0f; s.MaxDBank = 0f;
                s.FRateP = 0f; s.FRateB = 0f; s.PeakRateP = 0f; s.PeakRateB = 0f; s.RateTrip = null;
                ev |= EvStart;
            }
            float cRef = float.IsNaN(s.CRef) ? FallbackCRef(s.MassKg) : s.CRef;
            s.CRefUsed = cRef;
            float dP = pitchDeg - s.Pitch0, dB = bankDeg - s.Bank0;
            float h = now - s.PrevT;
            float rP = h > 1e-5f ? (pitchDeg - s.PrevPitch) / h : 0f, rB = h > 1e-5f ? (bankDeg - s.PrevBank) / h : 0f;
            s.PrevPitch = pitchDeg; s.PrevBank = bankDeg; s.PrevT = now;
            if (Math.Abs(dP) > s.MaxDPitch) s.MaxDPitch = Math.Abs(dP);
            if (Math.Abs(dB) > s.MaxDBank) s.MaxDBank = Math.Abs(dB);
            s.DPitch = dP; s.DBank = dB;
            string why = null;
            bool filtered = !float.IsNaN(ratePDegS);
            bool rateTrip;
            if (filtered)
            {
                // F11C: low-passed body rates (RateTauS); peaks + which tripped are logged on softEnd
                float a = Math.Min(1f, dt / RateTauS);
                s.FRateP += (Math.Abs(ratePDegS) - s.FRateP) * a; s.FRateB += (Math.Abs(rateBDegS) - s.FRateB) * a;
                if (s.FRateP > s.PeakRateP) s.PeakRateP = s.FRateP;
                if (s.FRateB > s.PeakRateB) s.PeakRateB = s.FRateB;
                bool tp = s.FRateP > AbortRateDegS, tb = s.FRateB > AbortRateDegS;
                rateTrip = tp || tb;
                if (rateTrip && s.RateTrip == null) s.RateTrip = tp && tb ? "both" : tp ? "pitch" : "bank";
            }
            else rateTrip = Math.Abs(rP) > AbortRateDegS || Math.Abs(rB) > AbortRateDegS;
            bool wow = Wow(ra, bankDeg);
            if (filtered && wow && ra <= RampAboveM) why = "ra";                     // F11C: gear before the rate abort below 0.3 m
            else if (Math.Abs(dP) > AbortDPitchDeg || Math.Abs(dB) > AbortDBankDeg || rateTrip) why = "abort";
            else if (wow) why = "ra";
            else if (now - s.T0 >= SoftMaxS) why = "timeout";
            float t = 0f;
            if (why == null)
            {
                t = Law(s, dt, ra, vy, envCap, cRef);
                if (s.ArrestS >= ArrestS - 1e-4f) why = "arrest";
            }
            if (why != null)
            {
                s.Ended = true; s.Why = why; s.EndRa = ra; s.EndVy = vy; s.HeldS = now - s.T0; s.EndThr = s.LastThr;
                ev |= EvEnd;
                if (why == "abort" && ra > RampAboveM && s.Ticks > 0)
                {
                    s.Settle = true; s.ArrestS = 0f;                           // F11B: settle, no ramp (see the header)
                    return Settle(s, now, dt, ra, vy, pitchDeg, bankDeg, envCap, out thr);
                }
                if (why == "timeout" && ra > RampAboveM && s.Ticks > 0)
                {
                    s.Ramp = true; s.RelT0 = now; s.RelFrom = s.LastThr;
                    thr = s.RelFrom;
                    return true;
                }
                return false;
            }
            s.Ticks++;
            s.LastThr = t;
            thr = t;
            if (capOk)
            {
                float f = Fade(ra);
                pitch = Clamp(capPitch, -CycMax, CycMax) * f;
                roll = Clamp(capRoll, -CycMax, CycMax) * f;
                yaw = Clamp(capYaw, -YawMax, YawMax) * f;
                writeCyclic = true;
            }
            return true;
        }

        // PI law collective of one tick (vsCmd profile around cRef, capped at cRef + RaiseMax and the envelope cap) and the held
        // arrest timer: the law commands descent (below cRef) but nothing sinks for ArrestS below ArrestRaM (gear or an obstacle
        // carries the aircraft); a ground-effect float does not qualify (the deficit makes it sink within ArrestS).
        static float Law(SoftTdState s, float dt, float ra, float vy, float envCap, float cRef)
        {
            float e = VsCmd(ra) - vy;
            s.I = Clamp(s.I + Ki * e * dt, -IMax, IMax);
            float cap = Math.Min(cRef + RaiseMax, float.IsNaN(envCap) ? 1f : envCap);
            float t = Clamp(cRef + Kp * e + s.I, 0f, Math.Max(cap, 0f));
            if (ra < ArrestRaM && vy >= ArrestVy && t < cRef - ArrestBelowRef) s.ArrestS += dt; else s.ArrestS = 0f;
            return t;
        }

        // F11B settle after an abort above RampAboveM: collective only (writeCyclic false = native 0 cyclic), ends on the gear (Wow),
        // a held arrest (native from then), or the soft limit / SettleMaxDeg attitude change (collective ramp as a timeout).
        static bool Settle(SoftTdState s, float now, float dt, float ra, float vy, float pitchDeg, float bankDeg, float envCap, out float thr)
        {
            thr = 0f;
            if (Wow(ra, bankDeg)) { s.Settle = false; s.SettleWhy = "ra"; return false; }
            bool big = Math.Abs(pitchDeg - s.Pitch0) > SettleMaxDeg || Math.Abs(bankDeg - s.Bank0) > SettleMaxDeg;
            if (big || now - s.T0 >= SoftMaxS)
            {
                s.Settle = false; s.SettleWhy = big ? "attitude" : "timeout";
                if (!(ra > RampAboveM)) return false;
                s.Ramp = true; s.RelT0 = now; s.RelFrom = s.LastThr;
                thr = s.RelFrom;
                return true;
            }
            float t = Law(s, dt, ra, vy, envCap, s.CRefUsed);
            if (s.ArrestS >= ArrestS - 1e-4f) { s.Settle = false; s.SettleWhy = "arrest"; return false; }
            s.SettleTicks++;
            s.LastThr = t;
            thr = t;
            return true;
        }

        public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        public static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }

    public sealed class SoftTdState
    {
        public float CRef = float.NaN;                                  // survives the visit (hover-down reference)
        public bool Started, Ended, Ramp, Settle;                       // Settle: F11B abort settle (law collective, cyclic native 0)
        public float T0, I, Pitch0, Bank0, PrevPitch, PrevBank, PrevT, ArrestS, LastThr, RelT0, RelFrom;
        public float EntryRa, EntryVy, EndRa, EndVy, HeldS, EndThr, DPitch, DBank, MaxDPitch, MaxDBank, CRefUsed;
        // F11C: filtered body rates + peaks (deg/s), which tripped; radarAlt staircase state; mass for the cRef fallback
        public float FRateP, FRateB, PeakRateP, PeakRateB, RaRaw = float.NaN, RaChangeT, RaEst, MassKg = float.NaN;
        public string RateTrip;
        public int Ticks, SettleTicks;
        public string Why, SettleWhy;
        public void ResetVisit()
        {
            Started = false; Ended = false; Ramp = false; Ticks = 0; Why = null; I = 0f; ArrestS = 0f; LastThr = 0f;
            Settle = false; SettleTicks = 0; SettleWhy = null;
            FRateP = 0f; FRateB = 0f; PeakRateP = 0f; PeakRateB = 0f; RateTrip = null; RaRaw = float.NaN;   // F11C
        }
    }

    public static class Mi26SoftTouchdown
    {
        // typed field refs (no unboxing); a missing field leaves null and every patch returns (self-test style, no throw)
        static AccessTools.FieldRef<PilotBaseState, Aircraft> RefAircraft;
        static AccessTools.FieldRef<PilotBaseState, ControlInputs> RefInputs;
        static AccessTools.FieldRef<PilotBaseState, GlobalPosition> RefDestination;
        static AccessTools.FieldRef<AIHeloTransportState, bool> RefAirdrop;
        static AccessTools.FieldRef<AIHeloTransportState, AIHeloTransportState.TransportMode> RefMode;
        static readonly ConditionalWeakTable<AIHeloTransportState, SoftTdState> states = new ConditionalWeakTable<AIHeloTransportState, SoftTdState>();
        static ControlInputs armedInputs;
        static ControlInputs capInputs;                                    // F11C: the capture is keyed by the ControlInputs reference
        static float capTime = -1f, capThr, capPitch, capRoll, capYaw;
        static bool errLogged, missLogged;
        static readonly bool EnvelopeOn = Mi26Constants.Envelope.Enabled;   // static copy: no constant-condition warning

        static Mi26SoftTouchdown()
        {
            try { RefAircraft = AccessTools.FieldRefAccess<PilotBaseState, Aircraft>("aircraft"); } catch { RefAircraft = null; }
            try { RefInputs = AccessTools.FieldRefAccess<PilotBaseState, ControlInputs>("controlInputs"); } catch { RefInputs = null; }
            try { RefDestination = AccessTools.FieldRefAccess<PilotBaseState, GlobalPosition>("destination"); } catch { RefDestination = null; }
            try { RefAirdrop = AccessTools.FieldRefAccess<AIHeloTransportState, bool>("airdrop"); } catch { RefAirdrop = null; }
            try { RefMode = AccessTools.FieldRefAccess<AIHeloTransportState, AIHeloTransportState.TransportMode>("transportMode"); } catch { RefMode = null; }
        }

        internal static System.Collections.Generic.IEnumerable<string> MissingFields()
        {
            if (RefAircraft == null) yield return "PilotBaseState.aircraft";
            if (RefInputs == null) yield return "PilotBaseState.controlInputs";
            if (RefDestination == null) yield return "PilotBaseState.destination";
            if (RefAirdrop == null) yield return "AIHeloTransportState.airdrop";
            if (RefMode == null) yield return "AIHeloTransportState.transportMode";
        }

        // F11C (review minor): a missing field is never silent: Mi26LzGuard.SelfTest folds MissingFields into lzguard.fields and
        // the first armed tick with a missing field logs one CargoLog.Error.
        static void Missing()
        {
            if (missLogged) return;
            missLogged = true;
            CargoLog.ErrorOnce("Mi26SoftTouchdown", "soft touchdown disabled, missing fields: " + string.Join(",", MissingFields()));
        }

        static void Err(string where, Exception e)
        {
            if (errLogged) return;
            errLogged = true;
            CargoLog.Error(where, e);
        }

        static bool IsMi26(Aircraft a) => a.definition && a.definition.jsonKey == CargoContract.Key;

        static bool Lands(AIHeloTransportState st)
        {
            var m = RefMode(st);
            return m == AIHeloTransportState.TransportMode.CombatVehicle || m == AIHeloTransportState.TransportMode.LandSupply || m == AIHeloTransportState.TransportMode.Troops;
        }

        static bool Near(AIHeloTransportState st, Aircraft a)
        {
            Vector3 d = RefDestination(st) - a.GlobalPosition();
            return d.x * d.x + d.z * d.z < SoftTd.LandingM * SoftTd.LandingM;
        }

        static void Log(Aircraft a, string ev, params object[] kv)
        {
            var all = new object[kv.Length + 6];
            all[0] = "who"; all[1] = CargoContract.Who(a); all[2] = "unitId"; all[3] = CargoContract.UnitId(a); all[4] = "ev"; all[5] = ev;
            Array.Copy(kv, 0, all, 6, kv.Length);
            CargoLog.Line("MI26_AITUNE", all);
        }

        // Arm (prefix) + Act (postfix) + Disarm (finalizer) on the native transport tick.
        [HarmonyPatch(typeof(AIHeloTransportState), nameof(AIHeloTransportState.FixedUpdateState))]
        static class Act
        {
            [HarmonyPriority(Priority.Last)]
            static void Prefix(AIHeloTransportState __instance)
            {
                armedInputs = null;
                try
                {
                    if (RefAircraft == null || RefInputs == null || RefDestination == null || RefAirdrop == null || RefMode == null) { Missing(); return; }
                    var a = RefAircraft(__instance);
                    if (!a || !a.rb || a.radarAlt >= SoftTd.RefTopM || !IsMi26(a) || GameManager.IsLocalAircraft(a)) return;
                    if (RefAirdrop(__instance) || !Lands(__instance)) return;
                    armedInputs = RefInputs(__instance);
                }
                catch (Exception e) { armedInputs = null; Err("Mi26SoftTouchdown.Arm", e); }
            }

            [HarmonyPriority(Priority.Last)]
            static void Postfix(AIHeloTransportState __instance, Pilot pilot)
            {
                var armed = armedInputs;
                armedInputs = null;
                if (armed == null) return;                                     // not a Mi-26 AI near the ground (or not armed)
                try
                {
                    var a = RefAircraft(__instance);
                    if (!a || !a.rb) return;
                    var ci = RefInputs(__instance);
                    if (ci == null || !ReferenceEquals(ci, armed)) return;
                    var rb = a.rb;
                    float ra = a.radarAlt, sp = a.speed, vy = rb.linearVelocity.y;
                    float now = Time.fixedTime, dt = Time.fixedDeltaTime;
                    // F11C (review minor): SoftTd.Skip is the single gate (player, non-Mi-26, switched state = take-off switch,
                    // airdrop, NavalSupply, speed >= 10); an open phase is logged (softEnd why exit) BEFORE the per-visit reset.
                    if (SoftTd.Skip(IsMi26(a), GameManager.IsLocalAircraft(a), pilot != null && ReferenceEquals(pilot.currentState, __instance),
                        RefAirdrop(__instance), !Lands(__instance) || !Near(__instance, a), sp))
                    {
                        if (states.TryGetValue(__instance, out var s0))
                        {
                            if (s0.Started && !s0.Ended) End(a, s0, "exit", ra, vy);
                            s0.ResetVisit();
                        }
                        return;
                    }
                    var s = states.GetOrCreateValue(__instance);
                    if (ra >= SoftTd.CutRaM)
                    {
                        // no landing yet: controlInputs.throttle is the applied collective of this tick; F11C: an open phase
                        // ends (softEnd why exit, logged with its own values) before Above resets the visit state
                        if (s.Started && !s.Ended) End(a, s, "exit", ra, vy);
                        SoftTd.Above(s, ra, vy, ci.throttle, dt);
                        return;
                    }
                    Vector3 eu = rb.rotation.eulerAngles;
                    float pitchDeg = Mathf.DeltaAngle(0f, eu.x), bankDeg = Mathf.DeltaAngle(0f, eu.z);
                    bool cap = capTime == now && ReferenceEquals(capInputs, ci);      // F11C: this aircraft's own capture only
                    Vector3 w = Quaternion.Inverse(rb.rotation) * rb.angularVelocity;   // body rates (rad/s): x pitch, z roll
                    float envCap = 1f;
                    if (EnvelopeOn) envCap = Mi26Envelope.SharedPathCollectiveCap(sp, pitchDeg, w.x * Mathf.Rad2Deg, cap ? capPitch : 0f);
                    bool write = SoftTd.StepRt(s, now, dt, ra, vy, pitchDeg, bankDeg, w.x * Mathf.Rad2Deg, w.z * Mathf.Rad2Deg, rb.mass, envCap,
                        cap, capPitch, capRoll, capYaw, out float thr, out float p, out float r, out float y, out bool cyc, out int ev);
                    if ((ev & SoftTd.EvStart) != 0)
                        Log(a, "softStart", "radarAlt", ra, "vy", vy, "cRef", s.CRefUsed, "cRefFallback", float.IsNaN(s.CRef), "pitch", pitchDeg,
                            "bank", bankDeg, "speed", sp, "captured", cap, "envCap", envCap, "raEst", s.RaEst, "massKg", s.MassKg);
                    // neutral stick unless the law gives one, collective 0 when it is over (the native cut of 0.34)
                    ci.brake = 1f;
                    ci.throttle = write ? thr : 0f;
                    bool stick = write && cyc;
                    ci.pitch = stick ? p : 0f; ci.roll = stick ? r : 0f; ci.yaw = stick ? y : 0f;
                    if ((ev & SoftTd.EvEnd) != 0) Log(a, "softEnd", "why", s.Why, "radarAlt", ra, "vy", vy, "heldS", s.HeldS, "dPitch", s.DPitch,
                        "dBank", s.DBank, "maxDPitch", s.MaxDPitch, "maxDBank", s.MaxDBank, "throttle", s.EndThr, "i", s.I, "cRef", s.CRefUsed,
                        "ramp", s.Ramp, "entryRadarAlt", s.EntryRa, "entryVy", s.EntryVy, "ticks", s.Ticks, "settle", s.Settle,
                        "peakRatePitch", s.PeakRateP, "peakRateBank", s.PeakRateB, "rateTrip", s.RateTrip, "raEst", s.RaEst);
                }
                catch (Exception e) { Err("Mi26SoftTouchdown.Act", e); }
            }

            static Exception Finalizer(Exception __exception)
            {
                armedInputs = null;                                            // never a stale reference across ticks
                return __exception;                                            // native exception semantics unchanged
            }

            static void End(Aircraft a, SoftTdState s, string why, float ra, float vy)
            {
                s.Ended = true; s.Why = why; s.HeldS = Time.fixedTime - s.T0;
                Log(a, "softEnd", "why", why, "radarAlt", ra, "vy", vy, "heldS", s.HeldS, "dPitch", s.DPitch, "dBank", s.DBank,
                    "maxDPitch", s.MaxDPitch, "maxDBank", s.MaxDBank, "throttle", s.LastThr, "i", s.I, "cRef", s.CRefUsed, "ramp", false,
                    "entryRadarAlt", s.EntryRa, "entryVy", s.EntryVy, "ticks", s.Ticks, "settle", s.Settle,
                    "peakRatePitch", s.PeakRateP, "peakRateBank", s.PeakRateB, "rateTrip", s.RateTrip, "raEst", s.RaEst);
            }
        }

        // Capture: post-Filter inputs of the armed Mi-26 AI (inside its transport tick: Autopilot.Hover -> FilterInputs).
        [HarmonyPatch(typeof(HeloControlsFilter), nameof(HeloControlsFilter.Filter))]
        static class Capture
        {
            [HarmonyPriority(Priority.Last)]
            static void Postfix(ControlInputs inputs)
            {
                if (armedInputs == null || !ReferenceEquals(inputs, armedInputs)) return;
                capInputs = inputs;                                            // F11C: keyed by the reference
                capTime = Time.fixedTime; capThr = inputs.throttle; capPitch = inputs.pitch; capRoll = inputs.roll; capYaw = inputs.yaw;
            }
        }

        // Per-visit reset on (re)entry (sibling of HoverDownGateEntry / Mi26LzGuard.VisitReset); the cRef reference is kept.
        [HarmonyPatch(typeof(AIHeloTransportState), nameof(AIHeloTransportState.EnterState))]
        static class Entry
        {
            static void Postfix(AIHeloTransportState __instance)
            {
                try
                {
                    if (states.TryGetValue(__instance, out var s)) s.ResetVisit();
                }
                catch (Exception e) { Err("Mi26SoftTouchdown.Entry", e); }
            }
        }
    }
}
