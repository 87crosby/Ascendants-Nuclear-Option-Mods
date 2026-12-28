using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// Speed, load and bank limits of the airframe: the one table for the handling (Flight.cs), the pages (Displays.cs) and Source/QA/rotor_model.py. True airspeed, m/s.
    /// The game's rotor has no stall on the retreating side for a slow, wide rotor, so nothing would end the acceleration near 90 m/s. This component does (contract 9.3):
    /// it takes the nose-down stick away as the limit comes near and raises the nose above it, fades the stick at large bank angles, and warns the crew. It only changes what
    /// goes into the native filter. The rotor speed protection is in Rotors.Mix, because it has to work on every computer.
    /// </summary>
    public sealed class FlightLimits : MonoBehaviour
    {
        internal const float MaxG = 2.5f, MinG = -.5f;          // placard; the filter gives 1 +- CommandG
        internal const float CommandG = 1f;
        internal const float MaxSpeed = 87.5f;                  // 170 knots, never exceed
        internal const float CruiseSpeed = 72f;                 // 140 knots
        internal const float PilotSpeed = 75f;                  // the computer pilot holds about this in transit
        internal const float GearSpeed = MaxSpeed;              // fixed legs
        internal const float SpeedLead = 1.5f;                  // seconds the limiter looks ahead
        internal const float SpeedSoft = 8f, SpeedOver = 3f;    // stick free this far below the limit, SpeedRecover (nose up) this far above
        internal const float SpeedRecover = -.3f;
        // Degrees: full stick up to Soft, none between, at Most the limiter pushes back with Push. A filter that holds the turning rate alone would let a held stick go over the top.
        internal const float BankSoft = 35f, BankMost = 70f, BankPush = .8f;
        // The computer pilot of the game turns back with 72 degrees of bank at 73 m/s if it may (replay.py native). Its own limit is lower.
        internal const float AutoBankSoft = 20f, AutoBankMost = 45f;
        // Nose down: none of the stick is left at NoseDown degrees, by airspeed; full stick NoseBand degrees before. A steeper dive has to be pulled out so hard that the blades stall.
        static readonly float[] NoseSpeeds = { 0f, 45f, 65f, 85f };
        static readonly float[] NoseDown = { 27f, 25f, 14f, 7f };
        internal const float PushSlow = 30f, PushFast = 60f, PushShare = .5f;      // m/s: beyond PushFast half of the forward stick, or the blades flap down in light lift
        internal const float NoseBand = 10f, UpSoft = 25f, UpMost = 50f, NosePush = .5f;
        // Centre of gravity, m ahead (+) or behind the middle between the rotors: the hover and 75 m/s need a third of the stick there and the blades of the loaded rotor keep clear of the stall.
        internal const float CgFore = .90f, CgForeHeavy = .60f, CgAft = -.90f, CgAftHeavy = -.70f;
        internal const float RpmWarning = .92f * Rotors.RotorRpm, RpmFull = 1.06f * Rotors.RotorRpm;
        const float WarnBelow = 1f, WarnPause = 6f;

        public Aircraft aircraft;
        public Rotors rotors;
        float last, gain, spoken = -100f;
        bool running;

        /// <summary>True while the airspeed is within a metre per second of the limit or above.</summary>
        public bool Overspeed { get; private set; }
        /// <summary>1 = nose-down stick free, 0 = taken away, negative = the limiter raises the nose.</summary>
        public float StickShare { get; private set; } = 1f;

        /// <summary>Placard Mach number, constant.</summary>
        public float MachLimit => MaxSpeed / 340f;
        /// <summary>Placard load factor.</summary>
        public float LoadLimit => MaxG;
        /// <summary>Fast side of the envelope, m/s. The argument belongs to the pages of the tiltrotor.</summary>
        public static float Fastest(float _) => MaxSpeed;
        /// <summary>Slow side: a helicopter has none.</summary>
        public static float Slowest(float _) => 0f;

        internal static void Install(Aircraft a)
        {
            var own = a.gameObject.GetComponent<FlightLimits>();
            if (!own) own = a.gameObject.AddComponent<FlightLimits>();
            own.aircraft = a;
            own.rotors = a.GetComponent<Rotors>();
        }

        /// <summary>Called by HoverAssist before the native filter, in every physics step on the computer that flies this aircraft.</summary>
        internal void Apply(ControlInputs c, float dt, bool manned)
        {
            float v = rotors.Airspeed;
            if (!running) { running = true; last = v; }
            gain += ((v - last) / dt - gain) * Mathf.Min(dt / .4f, 1f);
            last = v;
            StickShare = Mathf.Lerp(1f, SpeedRecover, Mathf.InverseLerp(MaxSpeed - SpeedSoft, MaxSpeed + SpeedOver, v + SpeedLead * gain));
            c.pitch = Mathf.Min(c.pitch, StickShare);
            var t = aircraft.transform;
            float bank = Mathf.Atan2(-t.right.y, t.up.y) * Mathf.Rad2Deg;       // right wing down is positive, like the stick
            float left = Mathf.Lerp(1f, -BankPush, Mathf.InverseLerp(manned ? BankSoft : AutoBankSoft, manned ? BankMost : AutoBankMost, Mathf.Abs(bank)));
            c.roll = bank > 0f ? Mathf.Min(c.roll, left) : Mathf.Max(c.roll, -left);
            float nose = Mathf.Asin(Mathf.Clamp(t.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            c.pitch = Mathf.Min(c.pitch, Mathf.Clamp((Table(NoseSpeeds, NoseDown, v) + nose) / NoseBand, -NosePush, Mathf.Lerp(1f, PushShare, Mathf.InverseLerp(PushSlow, PushFast, v))));
            c.pitch = Mathf.Max(c.pitch, -Mathf.Lerp(1f, -NosePush, Mathf.InverseLerp(UpSoft, UpMost, nose)));
            Overspeed = v > MaxSpeed - WarnBelow;
            if (!Overspeed || Time.timeSinceLevelLoad - spoken < WarnPause || !GameManager.IsLocalAircraft(aircraft)) return;
            spoken = Time.timeSinceLevelLoad;
            var report = SceneSingleton<AircraftActionsReport>.i;
            if (report) report.ReportText("AIRSPEED LIMIT", 3f);
        }

        // ---- The head-up display comes from the donor: its low rotor speed alarm starts at 260 and would sound for the whole flight at 225.
        internal static void InstallHooks(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(PhysicalRPMGauge), nameof(PhysicalRPMGauge.Initialize)), postfix: new HarmonyMethod(typeof(FlightLimits), nameof(Solid)));
            h.Patch(AccessTools.Method(typeof(RPMGauge), nameof(RPMGauge.Initialize)), postfix: new HarmonyMethod(typeof(FlightLimits), nameof(Flat)));
        }
        static bool Ours(Aircraft a) => a && a.definition && a.definition.jsonKey == Flight.Root;
        static void Solid(Aircraft aircraft, ref float ___rpmWarningThreshold, ref float ___maxRpm)
        {
            if (Ours(aircraft)) { ___rpmWarningThreshold = RpmWarning; ___maxRpm = RpmFull; }
        }
        static void Flat(Aircraft aircraft, ref float ___warningThreshold, ref float ___maxRPM)
        {
            if (Ours(aircraft)) { ___warningThreshold = RpmWarning; ___maxRPM = RpmFull; }
        }

        internal static float Table(float[] x, float[] y, float at)
        {
            if (at <= x[0]) return y[0];
            for (int i = 1; i < x.Length; i++)
                if (at <= x[i]) return Mathf.Lerp(y[i - 1], y[i], Mathf.InverseLerp(x[i - 1], x[i], at));
            return y[y.Length - 1];
        }
    }
}
