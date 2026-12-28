// IL76HighLiftLogic: the pure (Unity-free) state machine of the r6 / r6b high-lift configuration (IL76HighLift.cs), so the
// logic test (tools/logic-test) runs it without the game. Design numbers: IL76Names.HighLift* (design.json highLift, generator
// Design/design-scripts/il76_highlift.py). Angles are liftNormal incidence changes in deg, + = leading edge up.
//   fade:            Fade(airspeed) = 1 at or below HighLiftCamberIasFull, 0 at or above HighLiftCamberIasZero, linear between, 0 when
//                    not finite (airspeed = wind-corrected true airspeed, see IL76HighLift.cs). Camber AND stabilizer trim use it.
//   landing latch:   set when the gear goes down while radarAlt > AirRadarAlt (or the first step already sees gear down in the air: an
//                    air spawn); cleared when the gear is not down, or after GroundResetS below GroundRadarAlt (touchdown roll-out).
//   climb-out arm:   set while the gear is down and the aircraft is airborne (radarAlt >= GroundRadarAlt, the native airborne test
//                    AIPilotTakeoffState.cs:104 radarAlt > 1) and the fade is > 0, so a gear retraction right after lift-off keeps the
//                    camber too; cleared after GroundResetS on the wheels or once the fade reaches 0 (airspeed >= IasZero). The gear
//                    state alone never arms it on the ground.
//   camber target:   gear down: (landing latched ? CamberAirDeg : CamberDeg) x Fade   (CamberDeg = take-off / ground configuration)
//                    gear up:   armed ? CamberAirDeg x Fade : 0   (r6b review B M1: the AI raises the gear at 75 m radar alt below the
//                               clean 1 g speed; the camber stays like real flaps retracted on speed, AIPilotCombatModes.cs:160-162)
//                    slews at FlapRatePerS x CamberDeg deg/s (the native flap servo: ControlSurfaceJob_Math.cs:62-73, servoSpeed 10
//                    deg/s over pitchRange 30). Flap = Camber / CamberDeg (QA reflection).
//   stabilizer:      target = gear not down ? 0 : (latched ? StabLandingDeg : StabGroundDeg) x Fade; slews at StabSlewDegPerS.
// The take-off climb with the gear still down keeps the ground setting (the gear went down on the ground), so the AI full nose-up after
// lift-off never gets the landing setting near the runway (tail-strike margin: r6 model pitch at lift-off <= 7.1 deg vs strike 8.25).
namespace IL76Runtime
{
    public struct IL76HighLiftState
    {
        public bool Initialized;
        public bool PrevGearDown;
        public bool Landing;
        public bool Armed;      // climb-out / approach camber armed (airborne with the gear down, fade > 0)
        public float GroundTime;
        public float Camber;    // deg, + = leading edge up
        public float Flap;      // Camber / CamberDeg (0..1), QA
        public float Stab;      // deg, + = leading edge up
    }

    public static class IL76HighLiftLogic
    {
        public static float Toward(float current, float target, float maxStep)
        {
            if (!(maxStep > 0f)) return target;
            float d = target - current;
            if (d > maxStep) return current + maxStep;
            if (d < -maxStep) return current - maxStep;
            return target;
        }

        /// <summary>R1a integrator (L13, design physics.runtime.stabSchedule): stab ground setting at a CG (% MAC), linear through
        /// (cgFwd, degFwd) and (cgAft, degAft), clamped to [clampMin, clampMax] (the real Il-76 range); a non-finite CG or bad ends gives the
        /// mean of the two ends.</summary>
        public static float StabGroundAtCg(float cgPct, float cgFwd, float cgAft, float degFwd, float degAft, float clampMin, float clampMax)
        {
            float v;
            if (float.IsNaN(cgPct) || float.IsInfinity(cgPct) || !(cgAft > cgFwd)) v = 0.5f * (degFwd + degAft);
            else v = degFwd + (degAft - degFwd) * (cgPct - cgFwd) / (cgAft - cgFwd);
            if (clampMax > clampMin) { if (v < clampMin) v = clampMin; if (v > clampMax) v = clampMax; }
            return v;
        }

        /// <summary>CG % MAC from the fit-frame CG x (fit x aft-positive).</summary>
        public static float CgPctMac(float fitX, float macLeFitX, float macM)
        {
            if (!(macM > 0f) || float.IsNaN(fitX) || float.IsInfinity(fitX)) return float.NaN;
            return (fitX - macLeFitX) / macM * 100f;
        }

        public static float Fade(float airspeed, float full, float zero)
        {
            if (float.IsNaN(airspeed) || float.IsInfinity(airspeed)) return 0f;
            if (airspeed <= full) return 1f;
            if (airspeed >= zero || !(zero > full)) return 0f;
            return (zero - airspeed) / (zero - full);
        }

        /// <summary>One physics step. Non-finite radar altitude counts as neither high nor on the ground (no latch, no arm, no ground
        /// timer).</summary>
        public static void Step(ref IL76HighLiftState s, bool gearDown, float radarAlt, float airspeed, float dt,
                                float camberDeg, float camberAirDeg, float flapRatePerS,
                                float stabGroundDeg, float stabLandingDeg, float stabSlewDegPerS,
                                float airRadarAlt, float groundRadarAlt, float groundResetS, float camberIasFull, float camberIasZero)
        {
            if (!(dt > 0f) || float.IsNaN(dt) || float.IsInfinity(dt)) dt = 0f;
            bool finiteAlt = !(float.IsNaN(radarAlt) || float.IsInfinity(radarAlt));
            bool high = finiteAlt && radarAlt > airRadarAlt;
            bool onGround = finiteAlt && radarAlt < groundRadarAlt;
            float fade = Fade(airspeed, camberIasFull, camberIasZero);
            if (!s.Initialized)
            {
                s.Initialized = true;
                s.PrevGearDown = gearDown;
                s.Landing = gearDown && high;
                s.Armed = false;
                s.Camber = 0f;                   // the native flap servo also starts from its resting angle
                s.Flap = 0f;
                s.Stab = !gearDown ? 0f : (s.Landing ? stabLandingDeg : stabGroundDeg) * fade;
                s.GroundTime = 0f;
            }
            if (!gearDown) s.Landing = false;
            else if (!s.PrevGearDown && high) s.Landing = true;
            s.GroundTime = onGround ? s.GroundTime + dt : 0f;
            if (s.Landing && s.GroundTime >= groundResetS) s.Landing = false;
            if (gearDown && finiteAlt && !onGround && fade > 0f) s.Armed = true;
            if (s.GroundTime >= groundResetS || !(fade > 0f)) s.Armed = false;
            s.PrevGearDown = gearDown;
            float camTarget = gearDown ? (s.Landing ? camberAirDeg : camberDeg) * fade : (s.Armed ? camberAirDeg * fade : 0f);
            s.Camber = Toward(s.Camber, camTarget, flapRatePerS * camberDeg * dt);
            s.Flap = camberDeg > 0f ? s.Camber / camberDeg : 0f;
            float target = !gearDown ? 0f : (s.Landing ? stabLandingDeg : stabGroundDeg) * fade;
            s.Stab = Toward(s.Stab, target, stabSlewDegPerS * dt);
        }
    }
}
