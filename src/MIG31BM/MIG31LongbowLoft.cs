using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace MIG31.Runtime.Longbow.Loft
{
    // Self-registers through the existing MiG plugin PatchAll; no second plugin identity.
    [HarmonyPatch(typeof(ARHSeeker), "Seek")]
    public static class RangeLoft
    {
        private sealed class Flight
        {
            internal Missile Missile;
            internal Unit Target;
            internal GlobalPosition Launch;
            internal Vector3 Direction;
            internal float HorizontalRange;
            internal LoftProfile Profile;
            internal float Offset;
            internal bool Eligible;
        }
        private static readonly ConditionalWeakTable<ARHSeeker, Flight> Flights = new ConditionalWeakTable<ARHSeeker, Flight>();
        private static readonly AccessTools.FieldRef<ARHSeeker, Unit> Target = AccessTools.FieldRefAccess<ARHSeeker, Unit>("targetUnit");
        private static readonly AccessTools.FieldRef<ARHSeeker, float> GuidanceDelay = AccessTools.FieldRefAccess<ARHSeeker, float>("guidanceDelay");
        private static readonly AccessTools.FieldRef<ARHSeeker, GlobalPosition> KnownPosition = AccessTools.FieldRefAccess<ARHSeeker, GlobalPosition>("knownPos");

        public static bool IsLongbowKey(string key) => key == "MIG31BM_R37M";

        [HarmonyPrefix]
        public static void BeforeSeek(ARHSeeker __instance)
        {
            if (Flights.TryGetValue(__instance, out _)) return;
            var missile = __instance.GetComponent<Missile>();
            var flight = new Flight { Missile = missile };
            if (missile == null || !missile.LocalSim || missile.definition == null || !IsLongbowKey(missile.definition.jsonKey))
            {
                Flights.Add(__instance, flight);
                return;
            }
            var target = Target(__instance);
            if (!(target is Aircraft) || missile.targetID.Id != target.persistentID.Id || missile.NetworkHQ == null ||
                !missile.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition known)) return;
            var launch = missile.GlobalPosition();
            Vector3 delta = known - launch;
            float range = delta.magnitude;
            delta.y = 0;
            if (!LoftProfile.Finite(range) || range <= 0f || delta.magnitude < 1f) return;
            flight.Target = target;
            flight.Launch = launch;
            flight.Direction = delta.normalized;
            flight.HorizontalRange = delta.magnitude;
            flight.Profile = new LoftProfile(range);
            flight.Eligible = true;
            Flights.Add(__instance, flight);
            // Arming remains native and independent of guidance activation.
            GuidanceDelay(__instance) = 0f;
        }

        public static float ReplaceLoft(float nativeOffset, ARHSeeker seeker)
        {
            if (!Flights.TryGetValue(seeker, out Flight flight) || !flight.Eligible) return nativeOffset;
            if (flight.Target == null || Target(seeker) != flight.Target ||
                flight.Missile.targetID.Id != flight.Target.persistentID.Id || flight.Missile.disabled)
            {
                flight.Profile.Relinquish();
                return flight.Offset = 0f;
            }
            Vector3 travelled = flight.Missile.GlobalPosition() - flight.Launch;
            float progress = Vector3.Dot(travelled, flight.Direction) / flight.HorizontalRange;
            float range = (KnownPosition(seeker) - flight.Missile.GlobalPosition()).magnitude;
            return flight.Offset = flight.Profile.Step(progress, range);
        }

        // A read-only diagnostic surface; no QA assembly is needed by the plugin.
        public static string Snapshot(ARHSeeker seeker)
        {
            if (!Flights.TryGetValue(seeker, out Flight flight) || !flight.Eligible) return "{\"phase\":\"native\"}";
            string phase = !flight.Profile.LongRange ? "direct" : flight.Profile.HandedOff ? "handoff" : "loft";
            // Keep JSON braces outside composite formatting: Mono's framework
            // formatter interprets an adjacent escaped closing brace differently.
            return "{" + string.Format(CultureInfo.InvariantCulture,
                "\"phase\":\"{0}\",\"launchRangeM\":{1:R},\"progress\":{2:R},\"loftOffsetM\":{3:R},\"launchAltitudeM\":{4:R}",
                phase, flight.Profile.LaunchRange, flight.Profile.Progress, flight.Offset, flight.Launch.y) + "}";
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = instructions.ToList();
            var source = AccessTools.Method(typeof(Mathf), "Min", new[] { typeof(float), typeof(float) });
            if (list.Count(i => i.Calls(source)) != 1)
                throw new InvalidOperationException("ARHSeeker.Seek changed: expected one native loft Min(float,float); refusing ambiguous patch.");
            var hook = AccessTools.Method(typeof(RangeLoft), nameof(ReplaceLoft));
            foreach (var instruction in list)
            {
                yield return instruction;
                if (!instruction.Calls(source)) continue;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, hook);
            }
        }
    }
}
