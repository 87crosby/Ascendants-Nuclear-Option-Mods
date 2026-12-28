using HarmonyLib;
using UnityEngine;

namespace MV75
{
    /// <summary>
    /// The lean of the computer pilot. On its way to a landing point AutopilotTiltwing brakes by leaning back, at most maxTilt (.2 = 11 degrees, value of the donor).
    /// This airframe has less drag than the donor. While it is faster than the autopilot itself wants to be at that distance, it may lean up to BrakeLean more.
    /// Without it, in the laws of game 0.35 (rotor_model.py): 17.2 t pass the pad by 199 m instead of 1 m, and with cargo for a landing zone 13.6 t pass the
    /// spot by 63 m and set down 31 m beside it. The limit on the lean while it gathers speed is gone: the game itself now halves the lean when the aircraft is low.
    /// High over the wanted height the extra lean is gone: with the wing still carrying it turns speed into height, and the aircraft arrived over the pad slow, 400 m up and
    /// without thrust. The same hook tells the drive that this pilot flies: Rotors.AutoAxis then leads a nose-down attitude by less below Rotors.SlowSpeed.
    /// Source/QA/rotor_model.py (Pilot.auto) reads these constants and flies them. Numbers: Design/notes/flight.md.
    /// </summary>
    internal static class AiApproach
    {
        const float BrakeLean = .2f, BrakeBand = .5f;           // extra lean, reached at this share of excess speed
        const float RiseStart = 50f, RiseEnd = 100f;            // metres over the wanted height between which the extra lean fades out
        const float WantedSpeed = 1.7f;                         // AutopilotTiltwing.AutoAim: wanted speed = 1.7 * sqrt(metres left)
        static readonly AccessTools.FieldRef<AutopilotTiltwing,float> MaxTilt = AccessTools.FieldRefAccess<AutopilotTiltwing,float>("maxTilt");

        // The terrain warning of the game looks along the path of the next five seconds, lowered by the whole height the pilot wants to keep. A slow aircraft a few metres
        // under that height is warned of the flat ground below it: full throttle, no way on, for minutes. For this aircraft the path is lowered by FloorShare of its real height.
        // The game also stops looking within 200 m of the goal but keeps the last warning: full throttle for ever (it climbed past 1000 m). There the warning is cleared.
        const float FloorShare = .6f, FloorLeast = 10f;
        static readonly AccessTools.FieldRef<AutopilotTiltwing,TerrainWarningSystem> Warning = AccessTools.FieldRefAccess<AutopilotTiltwing,TerrainWarningSystem>("terrainWarning");

        // Up to 1 m above the ground the game leaves the stick alone. With a gun in the nose the aircraft came off its wheels 12 degrees nose down and reached 23 degrees at
        // 4 m (0.1.2 in flight, 5 m/s of wind). For this aircraft the same hover hold starts as soon as the rotors carry LiftShare of the mass of the body: the whole aircraft far from the camera, the centre section alone (so at once) near it; the throttle stays the game's.
        const float LiftShare = .5f;

        internal static void InstallHooks(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AIHeloTakeoffState), nameof(AIHeloTakeoffState.FixedUpdateState)),
                postfix: new HarmonyMethod(typeof(AiApproach), nameof(LiftOff)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(TerrainWarningSystem), "CheckTerrain", new[] { typeof(Aircraft), typeof(float) }),
                prefix: new HarmonyMethod(typeof(AiApproach), nameof(Floor)));
            harmony.Patch(
            AccessTools.DeclaredMethod(typeof(AutopilotTiltwing), "AutoAim",
                new[] { typeof(GlobalPosition), typeof(float), typeof(Vector3), typeof(Vector3), typeof(bool) }),
            prefix: new HarmonyMethod(typeof(AiApproach), nameof(Brake)));
        }

        static void LiftOff(AIHeloTakeoffState __instance, Pilot pilot)
        {
            var a = pilot ? pilot.aircraft : null;
            if (!a || !Plugin.Definition || a.definition != Plugin.Definition || a.radarAlt > 1f || pilot.currentState != __instance || !a.autopilot || !a.rb) return;
            if (!a.TryGetComponent<Rotors>(out var rotors) || rotors.Thrust < LiftShare * a.rb.mass * 9.81f) return;
            var inputs = a.GetInputs();
            float throttle = inputs.throttle;
            a.GetControlsFilter().SetAutoHover(enabled: true);
            a.SetFlightAssist(enabled: false);
            a.autopilot.Hover(a.GlobalPosition(), 50f, a.transform.forward);
            inputs.throttle = throttle;
        }

        static void Floor(Aircraft aircraft, ref float flightFloor)
        {
            if (!aircraft || !Plugin.Definition || aircraft.definition != Plugin.Definition) return;
            // A cargo run comes in fast on purpose and is flown out by the hover hold: with the lower warning it set down 24 m beside the spot at 17.2 t.
            if (aircraft.pilots.Length > 0 && aircraft.pilots[0] && aircraft.pilots[0].currentState is AIHeloTransportState) return;
            flightFloor = Mathf.Min(flightFloor, Mathf.Max(FloorLeast, aircraft.radarAlt * FloorShare));
        }

        // toDestination and altitudeHold are the names the game gives these parameters; Harmony finds them by name.
        static void Brake(AutopilotTiltwing __instance, GlobalPosition toDestination, float altitudeHold, bool followTerrain)
        {
            var a = __instance.aircraft;
            if (!a || !Plugin.Definition || a.definition != Plugin.Definition) return;
            if (a.TryGetComponent<Rotors>(out var rotors)) rotors.Lead();          // on the same object; one call per step and computer-flown MV-75, no allocation
            if (!followTerrain && Warning(__instance) != null) Warning(__instance).Urgency = 0f;
            float lean = Flight.HoverLean;
            var state = a.pilots.Length > 0 && a.pilots[0] ? a.pilots[0].currentState : null;
            if (state is AIHeloLandingState || state is AIHeloTransportState)
            {
                Vector3 way = toDestination - a.GlobalPosition();
                way.y = 0f;
                float root = Mathf.Sqrt(way.magnitude);
                // AutoAim leans by .1 * (root of the metres left - speed), so the lean is zero where the limit changes.
                if (a.speed >= root) lean += BrakeLean * Mathf.Clamp01((a.speed / Mathf.Max(WantedSpeed * root, 1f) - 1f) / BrakeBand)
                    * (state is AIHeloLandingState ? Mathf.InverseLerp(RiseEnd, RiseStart, a.radarAlt - altitudeHold) : 1f);
            }
            MaxTilt(__instance) = lean;
        }
    }
}
