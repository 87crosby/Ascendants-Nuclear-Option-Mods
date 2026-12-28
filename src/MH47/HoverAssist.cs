using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// Hover handling for a player. The native filter gives a rate for a stick: let go, and the aircraft keeps the lean it has and runs away with it. Here, slow and with
    /// on power, the stick asks for a lean and the centred stick for a level aircraft that comes to a stop; the throttle asks for a climb rate around its hover setting.
    /// It only changes what goes into the native filter, so all force still comes from the rotors and ends with them. It fades out between EasySpeed and EasyGoneSpeed; from there on
    /// the native rate law flies alone. Computer pilots, the native auto hover and a flight without engines never see it.
    /// Source/QA/rotor_model.py (Sim.easy) reads these constants and flies them; Source/QA/verify_hover.py holds the limits. Reasons: Design/notes/flight.md.
    /// </summary>
    internal sealed class HoverAssist : MonoBehaviour
    {
        internal const float LevelNose = 3.1f, LevelGone = 40f, LevelBank = -.5f;       // attitude of the steady hover (nose up, right bank); the nose comes down to level by LevelGone m/s
        const float LeanPitch = 18f, LeanRoll = 28f;            // degrees at full stick
        const float LeanGain = 1.8f;                            // rad/s asked per rad of missing lean
        const float LeanRate = 20f, LeanFollow = 5f;            // the asked lean follows the stick: degrees per second at most, and share of the rest per second
        const float StopGain = 1.6f, StopMost = 7f;             // degrees against each m/s of drift with the stick centred, and the most
        const float StopFull = 10f, StopGone = 20f;             // m/s between which the braking fades: above, a centred stick coasts level
        const float StopStick = .25f;                           // stick at which the braking of that axis is gone
        const float ClimbGain = .04f, ClimbMost = .16f;         // throttle per m/s of climb or sink, and the most
        internal const float EasySpeed = 25f, EasyGoneSpeed = 45f;       // m/s
        const float EasyLow = .5f, EasyHigh = 1.5f;             // height of the wheels over the ground, m

        public Aircraft aircraft;
        public Rotors rotors;
        FlightLimits limits;
        Vector3 deck;
        float asked, given = -1f, cut, look;                    // throttle of the player, the one handed on, the difference
        Vector2 lean;                                           // lean asked now: nose down, right wing down
        bool failed;

        /// <summary>A player holds the stick (not the native auto hover).</summary>
        internal static bool Flies(Aircraft a) => a.pilots.Length > 0 && a.pilots[0] && a.pilots[0].currentState is PilotPlayerState && !a.IsAutoHoverEnabled();

        internal static void Install(Aircraft a)
        {
            var own = a.gameObject.AddComponent<HoverAssist>();
            own.aircraft = a;
            own.rotors = a.GetComponent<Rotors>();
        }
        internal static void InstallHooks(Harmony harmony) => harmony.Patch(
            AccessTools.DeclaredMethod(typeof(HeloControlsFilter), nameof(HeloControlsFilter.Filter)), prefix: new HarmonyMethod(typeof(HoverAssist), nameof(Before)));

        static readonly Dictionary<HeloControlsFilter,HoverAssist> Owned = new Dictionary<HeloControlsFilter,HoverAssist>();
        HeloControlsFilter filter;
        void Awake() { limits = GetComponent<FlightLimits>(); filter = GetComponentInChildren<HeloControlsFilter>(true); if (filter) Owned[filter] = this; }
        void OnDestroy() { if (!ReferenceEquals(filter, null)) Owned.Remove(filter); }
        // Stock helicopters pay one dictionary look-up per physics step.
        static void Before(HeloControlsFilter __instance)
        {
            if (Owned.Count == 0 || !Owned.TryGetValue(__instance, out var own) || own.failed) return;
            try
            {
                own.Step();
                if (!own.aircraft.LocalSim) return;
                if (!own.Manned) AiApproach.Shape(own.aircraft, own.rotors, own.aircraft.GetInputs());
                if (own.aircraft.IsAutoHoverEnabled()) own.LevelAutoHover();
                own.limits.Apply(own.aircraft.GetInputs(), Time.fixedDeltaTime, own.Manned);
            }
            catch (Exception e) { own.failed = true; Log.Error("HoverAssist and speed limiter are off: " + e); }      // the native law still flies
        }

        /// <summary>Lean of the steady flight at this speed: both masts together stand forward of the thrust line, so the hover has its nose up. Nose down and right wing down positive.</summary>
        internal static Vector2 Level(Vector3 air) => new Vector2(-LevelNose, LevelBank) * Mathf.Clamp01(1f - new Vector2(air.x, air.z).magnitude / LevelGone);
        // The native auto hover holds the body upright and would creep ahead at 1 m/s: its proportional part gets the difference.
        void LevelAutoHover()
        {
            var level = Level(aircraft.rb.linearVelocity - aircraft.GetWindVelocity());
            var c = aircraft.GetInputs();
            c.pitch += Flight.HoverHold[0] * .1f * level.x; c.roll += Flight.HoverHold[0] * .1f * level.y;
        }

        bool Manned => aircraft.pilots.Length > 0 && aircraft.pilots[0] && aircraft.pilots[0].currentState is PilotPlayerState;

        void Step()
        {
            var a = aircraft;
            if (!a.LocalSim || !Manned) { given = -1f; cut = 0f; return; }
            var inputs = a.GetInputs();
            // The game writes the player's throttle once per picture, this runs once per physics step: a value that is still ours is not the player's.
            if (inputs.throttle != given) asked = inputs.throttle;
            inputs.throttle = asked;
            given = -1f; cut = 0f;
            Vector3 wind = a.GetWindVelocity(), v = a.rb.linearVelocity;
            var t = a.transform;
            // Lean in degrees: nose down and right wing down are positive, like the stick.
            var now = new Vector2(-TargetCalc.GetAngleOnAxis(t.up, Vector3.up, t.right), Mathf.Atan2(-t.right.y, t.up.y) * Mathf.Rad2Deg);
            float share = Mathf.InverseLerp(EasyGoneSpeed, EasySpeed, (v - wind).magnitude) * Mathf.InverseLerp(EasyLow, EasyHigh, a.radarAlt);
            var level = Level(v - wind);
            if (share <= 0f || a.IsAutoHoverEnabled() || !rotors.Powered) { lean = now; return; }       // taking over starts from the lean it has

            Deck();
            Vector3 drift = v - deck, ahead = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized, right = Vector3.Cross(Vector3.up, ahead);
            float stop = Mathf.InverseLerp(StopGone, StopFull, new Vector2(drift.x, drift.z).magnitude), dt = Time.fixedDeltaTime;
            lean.x += Follow(Wanted(inputs.pitch, LeanPitch, Vector3.Dot(drift, ahead), stop) + level.x - lean.x, dt);
            lean.y += Follow(Wanted(inputs.roll, LeanRoll, Vector3.Dot(drift, right), stop) + level.y - lean.y, dt);
            inputs.pitch = Mathf.Lerp(inputs.pitch, Stick(lean.x - now.x, Flight.FilterRates[0]), share);
            inputs.roll = Mathf.Lerp(inputs.roll, Stick(lean.y - now.y, Flight.FilterRates[2]), share);
            cut = share * Mathf.Clamp(ClimbGain * v.y, -ClimbMost, ClimbMost);
            inputs.throttle = given = Mathf.Clamp01(asked - cut);
        }
        // PilotPlayerState writes the bare throttle again in every Update. A rotor whose FixedUpdate runs before that of the pilot would read it.
        void LateUpdate()
        {
            if (given < 0f || failed) return;
            var inputs = aircraft.GetInputs();
            if (inputs.throttle == given) return;
            asked = inputs.throttle;
            inputs.throttle = given = Mathf.Clamp01(asked - cut);
        }
        static float Follow(float rest, float dt) => Mathf.Clamp(rest * LeanFollow * dt, -LeanRate * dt, LeanRate * dt);
        static float Wanted(float stick, float most, float drift, float stop) =>
            stick * most - Mathf.Clamp(StopGain * drift, -StopMost, StopMost) * stop * Mathf.Clamp01(1f - Mathf.Abs(stick) / StopStick);
        static float Stick(float missing, float rate) => Mathf.Clamp(LeanGain * missing * Mathf.Deg2Rad / rate, -1f, 1f);

        // As the native auto hover: near a ship "standing still" means standing over its deck.
        void Deck()
        {
            if (Time.timeSinceLevelLoad < look) return;
            look = Time.timeSinceLevelLoad + 1f;
            deck = Vector3.zero;
            var hq = aircraft.NetworkHQ;
            if (hq != null && hq.TryGetNearestShip(aircraft.GlobalPosition(), out var ship, out var distance) && distance < 250000f && ship && ship.rb) deck = Vector3.ProjectOnPlane(ship.rb.linearVelocity, Vector3.up);
        }
    }
}
