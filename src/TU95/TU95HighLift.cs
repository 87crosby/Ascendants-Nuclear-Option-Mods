// TU95HighLift (r6 fix + r6b, 2026-12-05): the gear-linked high-lift configuration of the Tu-95 (player and AI). Pass 1 cause (r6 data +
// native lanes): a static margin of ~63 % MAC with a 21 % elevator caps the trimmed AoA at full nose-up near 5.4 deg with the
// gear-linked flaps, and the native plain flaps add only CL ~0.15 (their nose-down moment eats the rest), so the heavy AI take-off ran
// off the runway at 95.8 m/s and the landing could not flare (0.96 g at full nose-up, 82.5 m/s). Two native-object changes, both on
// AeroPart liftNormal rotations (the aero job reads the liftNormal rotation every step: AeroJob_Math.cs:91-93 via the job
// TransformAccessArray, AeroJobSettings.cs:88-92), no mesh, no physics body, no control-surface change:
//   * flap camber: the flapped wing panels (TU95Names.HighLiftCamberKeys) take +HighLiftCamberDeg incidence (leading edge up) in the
//     take-off configuration (gear down, ground setting) and +HighLiftCamberAirDeg once the gear went down in flight (landing) and on the
//     climb-out after the gear goes up (armed after lift-off, until the airspeed fade ends it): the slotted-flap lift of the whole flapped
//     chord that the 27.8 m2 native flap strips do not carry. Both fade with airspeed (TU95Names.HighLiftCamberIasFull / IasZero);
//   * trimmable stabilizer (real Tu-95): Stab + Elevator liftNormals (TU95Names.HighLiftStabKeys) take the ground setting on the wheels
//     and the landing setting (leading edge down = nose-up trim) once the gear went down in flight, x the same airspeed fade
//     (TU95HighLiftLogic).
// Gear up above IasZero (and gear up before any lift-off): every liftNormal is back at its built rotation (cruise, the SL / 6 km
// handling and the 2.5 g pull stay as flown).
// Airspeed = wind-corrected TRUE airspeed (rb.velocity - wind), as TU95AiTakeoffAssist / AIPilotTakeoffState.cs:95; at runway
// altitudes it equals the IAS the schedule is written in.
// The rotation is applied about the liftNormal's own X axis (its span axis); the sign is checked per transform at bind time against the
// aircraft root (incidence = atan2(forward.y, forward.z) in the root frame must grow for a + angle) and flipped if the frame is mirrored.
// Bind is all-or-nothing (r6b review B M2): every key must give an AeroPart whose liftNormal is a CHILD of the part transform (AeroPart.cs:
// 85-88 falls back to the part transform itself, which must never be rotated); otherwise nothing is bound and one warning is logged.
// Scope: TU95 only (controller), LocalSim complex physics (Mode Local); Remote / Preview / switch off / failure -> built rotations back.
// Switch [Features] HighLift (default on). Logs (prefix TU95:): bind summary, every latch change (rare), restore. Per step: no allocation.
using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using UnityEngine;

namespace TU95Runtime
{
    public sealed class TU95HighLift : TU95Feature
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        sealed class Bound
        {
            public string Key;
            public UnitPart Part;
            public Transform T;
            public Quaternion Base;
            public float Sign;
            public bool Camber;
            public bool Released;
        }

        readonly List<Bound> bound = new List<Bound>();
        bool bindTried;
        bool applied;
        TU95HighLiftState state;
        bool lastLanding;
        float lastAppliedCamber = float.NaN, lastAppliedStab = float.NaN;

        // QA reflection (read only)
        public float Camber { get; private set; }
        public float Stab => state.Stab;
        public float FlapFraction => state.Flap;
        public bool LandingLatched => state.Landing;
        public int BoundCount => bound.Count;
        public static int TotalLatchChanges { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = TU95Plugin.BindSwitch("Features", "HighLift", true,
                "Tu-95 only (r6 fix): high-lift configuration. The flapped wing panels take +" + F(TU95Names.HighLiftCamberDeg) +
                " deg camber for take-off (gear down) and +" + F(TU95Names.HighLiftCamberAirDeg) + " deg for landing and the climb-out after " +
                "gear up, fading out between " + F(TU95Names.HighLiftCamberIasFull) + " and " + F(TU95Names.HighLiftCamberIasZero) +
                " m/s; the trimmable stabilizer goes to " + F(TU95Names.HighLiftStabGroundDeg) + " deg on the wheels and " +
                F(TU95Names.HighLiftStabLandingDeg) + " deg (nose-up) once the gear is lowered in flight (same fade). Fast or gear up after " +
                "the climb-out = the built aircraft. Player and AI. Off = native (the 0.1.0 Pass 1 take-off / landing could not rotate or flare).");
        }

        public TU95HighLift(TU95AircraftController owner) : base(owner, "HighLift") { EnsureInitialized(); }

        /// <summary>Runs every Local step while in the design; the switch is read in the step so switching off restores at once.</summary>
        public override bool Enabled => TU95Names.HighLiftInDesign && owner.IsLocalSim;

        internal static string F(float v) => float.IsNaN(v) ? "NaN" : v.ToString("0.###", CultureInfo.InvariantCulture);

        void Bind()
        {
            bindTried = true;
            var root = Aircraft.transform;
            int want = TU95Names.HighLiftCamberKeys.Length + TU95Names.HighLiftStabKeys.Length;
            string missing = BindKeys(TU95Names.HighLiftCamberKeys, true, root, null);
            missing = BindKeys(TU95Names.HighLiftStabKeys, false, root, missing);
            if (missing != null || bound.Count != want)
            {
                // fail closed (review B M2): a partial bind would camber one wing or trim one stabilizer half; nothing was rotated yet
                bound.Clear();
                TU95Log.Warn("high lift: bound 0 of " + want.ToString(CultureInfo.InvariantCulture) + " liftNormals on " + owner.DisplayName +
                             " (not bound: " + (missing ?? "?") + "); feature off for this aircraft, native aero kept.");
                return;
            }
            TU95Log.Info("high lift: bound " + bound.Count.ToString(CultureInfo.InvariantCulture) + " of " + want.ToString(CultureInfo.InvariantCulture) +
                         " liftNormals on " + owner.DisplayName + " (camber take-off " + F(TU95Names.HighLiftCamberDeg) + " / landing + climb-out " +
                         F(TU95Names.HighLiftCamberAirDeg) + " deg, stab ground " + F(TU95Names.HighLiftStabGroundDeg) + " / landing " +
                         F(TU95Names.HighLiftStabLandingDeg) + " deg, slew " + F(TU95Names.HighLiftStabSlewDegPerS) + " deg/s, fade " +
                         F(TU95Names.HighLiftCamberIasFull) + "-" + F(TU95Names.HighLiftCamberIasZero) + " m/s).");
        }

        /// <summary>Binds every key or reports the ones it could not bind (comma list appended to <paramref name="missing"/>).</summary>
        string BindKeys(string[] keys, bool camber, Transform root, string missing)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                var part = owner.Parts.Find(keys[i]);
                var aero = part as AeroPart;
                var t = aero != null ? aero.GetLiftTransform() : null;
                // AeroPart.cs:85-88: no liftNormal child -> liftNormal = the part transform itself; rotating that would turn the part
                if (t == null || part == null || t == part.transform || !t.IsChildOf(part.transform))
                {
                    missing = missing == null ? keys[i] : missing + ", " + keys[i];
                    continue;
                }
                var b = new Bound { Key = keys[i], Part = part, T = t, Base = t.localRotation, Camber = camber, Sign = 1f };
                // sign check: a +1 deg change must raise the incidence seen in the root frame
                float before = Incidence(root, t.rotation);
                float after = Incidence(root, t.rotation * Quaternion.Euler(-1f, 0f, 0f));
                if (!(after > before)) b.Sign = -1f;
                if (b.Sign < 0f) TU95Log.WarnOnce("highlift:sign:" + keys[i], "high lift: liftNormal of " + keys[i] + " is mirrored; sign flipped.");
                bound.Add(b);
            }
            return missing;
        }

        static float Incidence(Transform root, Quaternion world)
        {
            Vector3 f = root.InverseTransformDirection(world * Vector3.forward);
            return Mathf.Atan2(f.y, f.z) * Mathf.Rad2Deg;
        }

        protected override void FixedStep(float dt)
        {
            var a = Aircraft;
            if (a == null) return;
            if (!TU95Plugin.On(Switch)) { RestoreNative(); return; }
            if (!bindTried) Bind();
            if (bound.Count == 0) return;
            bool gearDown = a.gearState == LandingGear.GearState.LockedExtended || a.gearState == LandingGear.GearState.Extending;
            Rigidbody rb = a.rb;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            // wind-corrected airspeed, as TU95AiTakeoffAssist / AIPilotTakeoffState.cs:95
            float airspeed = rb != null ? (rb.linearVelocity - (level != null ? level.GetWind(a.transform.GlobalPosition()) : Vector3.zero)).magnitude : float.NaN;
            TU95HighLiftLogic.Step(ref state, gearDown, a.radarAlt, airspeed, dt, TU95Names.HighLiftCamberDeg, TU95Names.HighLiftCamberAirDeg,
                                   TU95Names.HighLiftFlapRatePerS, TU95Names.HighLiftStabGroundDeg,
                                   TU95Names.HighLiftStabLandingDeg, TU95Names.HighLiftStabSlewDegPerS, TU95Names.HighLiftAirRadarAlt,
                                   TU95Names.HighLiftGroundRadarAlt, TU95Names.HighLiftGroundResetS, TU95Names.HighLiftCamberIasFull,
                                   TU95Names.HighLiftCamberIasZero);
            if (state.Landing != lastLanding) { lastLanding = state.Landing; TotalLatchChanges++; LogLatch(a); }
            Camber = state.Camber;
            if (Camber == lastAppliedCamber && state.Stab == lastAppliedStab) return;
            lastAppliedCamber = Camber; lastAppliedStab = state.Stab;
            applied = true;   // before the writes (review B M2c): a throw mid-loop still lets Fail -> RestoreNative put every transform back
            for (int i = 0; i < bound.Count; i++)
            {
                var b = bound[i];
                if (b.Released) continue;
                if (b.T == null || b.Part == null) { b.Released = true; continue; }
                if (b.Part.IsDetached()) { b.T.localRotation = b.Base; b.Released = true; continue; }
                float deg = b.Camber ? Camber : state.Stab;
                b.T.localRotation = b.Base * Quaternion.Euler(-deg * b.Sign, 0f, 0f);
            }
        }

        void LogLatch(Aircraft a)
        {
            TU95Log.Info("high lift: " + owner.DisplayName + (state.Landing ? " landing setting (gear lowered in flight, radar alt " : " ground setting (radar alt ") +
                         F(a.radarAlt) + " m, flaps " + F(state.Flap) + ", stab " + F(state.Stab) + " deg).");
        }

        protected internal override void OnModeChanged(TU95SimMode previous, TU95SimMode current)
        {
            if (current != TU95SimMode.Local) RestoreNative();
        }

        protected override void RestoreNative()
        {
            if (!applied) return;
            for (int i = 0; i < bound.Count; i++)
            {
                var b = bound[i];
                if (b.T != null) b.T.localRotation = b.Base;
            }
            applied = false;
            lastAppliedCamber = float.NaN; lastAppliedStab = float.NaN;
            state = default(TU95HighLiftState);
            lastLanding = false;   // review B m9: no spurious latch log / TotalLatchChanges after a switch off-on or Remote -> Local
            TU95Log.Info("high lift: " + owner.DisplayName + " liftNormals back at the built rotation.");
        }
    }
}
