using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace B58
{
    /// <summary>
    /// A round let go without a target steers for a point far ahead on the line of the nose. The bomber flies about 2.5 degrees below that line, so a round with
    /// wings or a motor climbs back into it, and it becomes solid after .25 to 3 s wherever it is then. Two rules for the rounds of this aircraft, whoever made them:
    /// near the bomber they are not solid (both for contacts and for the ray that a missile casts ahead), and while they are close below it, with room to the
    /// ground, they must not aim higher than a little below its flight path. Beyond that every round flies as its maker wants. Distances only, so it is the same in full and in
    /// simplified physics, for bays and pylons. Source/QA/rounds.py reads the numbers here and proves them for every mount.
    /// </summary>
    internal static class RoundClearance
    {
        internal const float Solid = 30f;        // metres from the middle of the bomber; its farthest hull is 16 m away, the longest round reaches 4 m from its own
        internal const float Hold = 110f;        // metres; from there on, and 15 s after the release, it flies as its maker wants
        internal const float Slope = 6f;         // degrees below the flight path
        internal const float Floor = 100f;       // metres over the ground that must be left 4 s ahead: a cruise missile let go low levels off by itself at once

        static readonly HashSet<Missile> asked = new HashSet<Missile>();        // rounds whose seeker wanted them solid while they were near: some ask only once
        static float slope;

        internal static void Install(Harmony harmony)
        {
            slope = Slope * Mathf.Deg2Rad;
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Missile), nameof(Missile.SetTangible)) ?? throw new System.MissingMethodException("Missile", "SetTangible"),
                prefix: new HarmonyMethod(typeof(RoundClearance), nameof(MaySolid)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Missile), "Steering") ?? throw new System.MissingMethodException("Missile", "Steering"),
                prefix: new HarmonyMethod(typeof(RoundClearance), nameof(Keep)));
        }
        static bool Ours(Missile m, out Aircraft a)
        {
            a = m.owner as Aircraft;
            return a && Plugin.Definition && a.definition == Plugin.Definition;
        }
        static bool Near(Missile m, Aircraft a, float distance) => (m.transform.position - a.transform.position).sqrMagnitude < distance * distance;

        static bool MaySolid(Missile __instance, bool tangible)
        {
            if (!tangible || !Ours(__instance, out var a) || !Near(__instance, a, Solid)) return true;
            if (asked.Count > 256) asked.RemoveWhere(m => !m);
            asked.Add(__instance);
            return false;
        }

        /// <summary>Every physics step of a round, after its seeker has set the aim point and before it steers.</summary>
        static void Keep(Missile __instance, ref GlobalPosition ___aimPoint)
        {
            if (!Ours(__instance, out var a)) return;
            bool near = Near(__instance, a, Solid);
            if (near) { if (__instance.IsTangible()) { __instance.SetTangible(false); asked.Add(__instance); } }
            else if (asked.Count > 0 && asked.Remove(__instance)) __instance.SetTangible(true);

            var body = a.transform;
            if (__instance.timeSinceSpawn > 15f || !Near(__instance, a, Hold) || Vector3.Dot(__instance.transform.position - body.position, body.up) >= 0f) return;
            float height = Mathf.Min(__instance.radarAlt, a.radarAlt + __instance.transform.position.y - body.position.y);
            if (!__instance.rb || height + 4f * Mathf.Min(0f, __instance.rb.linearVelocity.y) < Floor) return;
            Vector3 path = a.rb ? a.rb.linearVelocity : Vector3.zero;
            if (path.sqrMagnitude < 1600f) return;
            path.Normalize();
            Vector3 up = Vector3.ProjectOnPlane(body.up, path).normalized;
            var here = __instance.GlobalPosition();
            Vector3 aim = ___aimPoint - here;
            float far = aim.magnitude;
            if (far < 1f) return;
            float climb = Vector3.Dot(aim, up) / far;
            if (climb <= -Mathf.Sin(slope)) return;
            Vector3 flat = aim / far - up * climb;
            flat = flat.sqrMagnitude > .04f ? flat.normalized : path;
            ___aimPoint = here + (flat * Mathf.Cos(slope) - up * Mathf.Sin(slope)) * far;
        }
    }
}
