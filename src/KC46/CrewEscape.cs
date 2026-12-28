using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KC46
{
    /// <summary>
    /// Crew of three: pilot, copilot and boom operator at the eye points of Cockpit.g.cs, all native Pilot components. A tanker
    /// has no ejection seats, so everybody bails out (L25): the native code makes the bodies and parachutes, from the last to
    /// the first, and this class only chooses where a man appears in flight. The native spot is 2 m beside the cockpit part,
    /// inside our cabin hull and ahead of wing, engine and tail.
    /// It sits on the cockpit part, which can already have left the aircraft when a crew member goes.
    /// </summary>
    public sealed class CrewEscape : MonoBehaviour
    {
        // The heels of the native figure are 1.134 m under the eye. FloorTop = DECK of Source/Art/shape.py.
        internal const float FloorTop = .24f, HeelDrop = 1.134f;

        public Aircraft aircraft;
        public UnitPart cabin;
        public Pilot[] crew;
        static bool hooked;

        /// <summary>Eye point of the boom operator. Cockpit.g.cs gets it with the station art; until then it lies 2.45 m behind the copilot.</summary>
        internal static Vector3 OperatorEye => operatorEye ??= Seat();
        static Vector3? operatorEye;
        static Vector3 Seat()
        {
            var field = typeof(Cockpit).GetField("OperatorEye", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (field != null) return (Vector3)field.GetValue(null);
            Rigging.Log("Cockpit.g.cs has no OperatorEye, the operator sits behind the copilot");
            return Cockpit.CopilotEye + Vector3.back * 2.45f;
        }

        internal static CrewEscape Configure(Aircraft a, UnitPart cockpit)
        {
            if (a.pilots.Length != 1) throw new InvalidOperationException("KC-46 donor crew layout changed");
            var eyes = new[] { Cockpit.PilotEye, Cockpit.CopilotEye, OperatorEye };
            var names = new[] { "pilot", "KC46_Copilot", "KC46_Operator" };
            var first = a.pilots[0];
            // The camera point rides on the head of the native figure, so aligning it puts the whole figure in its seat.
            first.transform.position += a.transform.TransformPoint(eyes[0]) - a.cockpitViewPoint.position;
            var crew = new Pilot[eyes.Length];
            crew[0] = first;
            for (int i = 1; i < crew.Length; i++)
            {
                var clone = crew[i] = Instantiate(first, first.transform.parent, false);
                clone.name = names[i];
                clone.transform.position += a.transform.TransformVector(eyes[i] - eyes[0]);
                // Never sink the heels into the floor when an eye point is lower than the figure needs.
                clone.transform.position += a.transform.up * Mathf.Max(0f, FloorTop + HeelDrop - eyes[i].y);
                // The operator's station is on the wall behind him: he sits facing aft, his eye stays where it is.
                if (i == 2) clone.transform.RotateAround(a.transform.TransformPoint(eyes[i]), a.transform.up, 180f);
                if (clone.aircraft != a || clone.GetUnitPart() != cockpit || !clone.pilotCollider || clone.pilotCollider == first.pilotCollider ||
                    !clone.pilotCollider.transform.IsChildOf(clone.transform))
                    throw new InvalidOperationException("KC-46 crew references did not remap for " + names[i]);
            }
            if (!a.cockpitViewPoint.IsChildOf(first.transform)) throw new InvalidOperationException("KC-46 camera left the pilot");
            for (int i = 0; i < crew.Length; i++)
            {
                crew[i].exitDirection = eyes[i].x < 0f ? Pilot.ExitDirection.Left : Pilot.ExitDirection.Right;
                Fields.Set(crew[i], "ejectionSeat", false);
                var stock = crew[i].transform.Find("EjectionSeat");
                if (stock) stock.gameObject.SetActive(false);
                else Rigging.Log("no donor seat under " + names[i]);
            }
            a.pilots = crew;

            var rig = cockpit.gameObject.AddComponent<CrewEscape>();
            rig.aircraft = a; rig.cabin = cockpit; rig.crew = crew;

            // The native canopy stays as an empty body, because it is part of the network call of an ejection.
            var lid = a.GetComponentInChildren<Canopy>(true);
            if (lid)
            {
                lid.transform.position = a.transform.TransformPoint(eyes[2] + Vector3.up * .6f);
                if (lid.ejectionCollider) lid.ejectionCollider.enabled = false;
                var ghost = lid.gameObject.AddComponent<SphereCollider>();
                ghost.radius = .05f; ghost.isTrigger = true; ghost.enabled = false;
                lid.ejectionCollider = ghost;
                Fields.Set(lid, "glassRenderers", Array.Empty<Renderer>());
            }
            if (!hooked) { Install(new Harmony("local.kc46.crew")); hooked = true; }
            return rig;
        }

        void IgnoreOwnHulls(Collider released)
        {
            if (!aircraft || !released || !released.enabled || !released.gameObject.activeInHierarchy || !aircraft.TryGetComponent<HullContacts>(out var hulls)) return;
            foreach (var hull in hulls.shapes)
                if (hull && hull != released && hull.enabled && hull.gameObject.activeInHierarchy &&
                    (hull is MeshCollider || hull is BoxCollider || hull is CapsuleCollider || hull is SphereCollider))
                    Physics.IgnoreCollision(released, hull);
        }

        static void Install(Harmony harmony)
        {
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(CrewEscape), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(EjectionSeat), nameof(EjectionSeat.BailOut)), prefix: Hook(nameof(HideStockShell)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PilotDismounted), "FindDismountSpot"), postfix: Hook(nameof(Spot)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PilotDismounted), nameof(PilotDismounted.SetCollidable)), postfix: Hook(nameof(Released)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Aircraft), nameof(Aircraft.SetCockpitRenderers)), postfix: Hook(nameof(CabinView)));
        }

        static bool Ours(PilotDismounted man, out CrewEscape rig)
        {
            rig = null;
            return man && man.cockpitPart && man.cockpitPart.TryGetComponent(out rig);
        }

        // The native body brings an empty seat of its own. There is none in this cabin.
        static void HideStockShell(EjectionSeat __instance)
        {
            if (Ours(__instance.GetComponentInParent<PilotDismounted>(), out _) && __instance.TryGetComponent<MeshRenderer>(out var renderer)) renderer.forceRenderingOff = true;
        }

        // After the exit the native code turns on the body collider, beside our hulls.
        static void Released(PilotDismounted __instance, bool __0)
        {
            if (!__0 || !Ours(__instance, out var rig)) return;
            foreach (var collider in __instance.GetComponentsInChildren<Collider>()) rig.IgnoreOwnHulls(collider);
        }

        // On the ground and at walking pace the native spot beside the nose is right.
        static void Spot(PilotDismounted __instance, Aircraft __0, ref Vector3 __result)
        {
            if (!__0 || !Ours(__instance, out var rig) || __0.speed < BailOut.MinSpeed || __0.radarAlt < BailOut.MinHeight) return;
            var body = rig.cabin.transform;
            int n = __instance.pilotNumber.Index;
            float side = n >= 0 && n < rig.crew.Length && rig.crew[n].exitDirection == Pilot.ExitDirection.Left ? -1f : 1f;
            // Load along the body's up axis. A pushed aircraft leaves its crew above it, every other one below.
            float load = Vector3.Dot(__0.accel + Vector3.up, body.up);
            if (float.IsNaN(load)) load = 1f;
            var root = __0.transform;
            float station = root.InverseTransformPoint(body.position).z;
            var centre = root.TransformPoint(new Vector3(0f, BailOut.AxisHeight, station));
            Vector3 chosen = __result, away = Vector3.zero;
            for (int k = 0; k < 4; k++)
            {
                // Own side, other side, then both again but flatter.
                var local = BailOut.Direction(k % 2 == 0 ? side : -side, load, k > 1);
                var way = root.TransformDirection(local);
                float r = BailOut.Radius(__0.speed, station, way.y, __0.radarAlt);
                var spot = centre + way * r;
                if (k == 0) { chosen = spot; away = way; }
                // The native code drops a line of 20 m from this point and puts the man on whatever it meets, a wing or a receiver.
                if (Physics.Linecast(spot, spot + Vector3.down * 20f, out var hit, (int)PhysicsLayers.OnlySolid) && hit.collider.GetComponentInParent<Unit>()) continue;
                chosen = spot; away = way;
                break;
            }
            __result = chosen;
            if (__instance.rb && !__instance.rb.isKinematic) __instance.rb.linearVelocity += away * BailOut.ExitSpeed;
        }

        // The game hides every figure in the cockpit view. The others stay in their seats.
        static void CabinView(Aircraft __instance, bool __0)
        {
            if (!__0 || !__instance.cockpit || !__instance.cockpit.TryGetComponent<CrewEscape>(out var rig)) return;
            for (int i = 1; i < rig.crew.Length; i++)
                if (!rig.crew[i].ejected && !rig.crew[i].dead) rig.crew[i].TogglePilotVisibility(true);
        }
    }

    /// <summary>
    /// Arithmetic of the exit spot, without game types. A man leaves on a ring about the body axis, away from the load side, and
    /// the wind carries him aft past nacelles, stabiliser, fin and boom. Metres and seconds, aircraft axes.
    /// Not flown: the drag figure is the one of the Il-76 mod. Against boxes of the drawing, 30 to 260 m/s: 2.0 m from the nacelle at
    /// least, 3.1 m from the body, 4.7 m from the lowered main gear, 7 m and more from tail and boom.
    /// </summary>
    internal static class BailOut
    {
        internal const float MinSpeed = 10f, MinHeight = 25f;       // m/s, m: below that the native spot
        internal const float ExitSpeed = 5f, NativeRise = 2f;       // m/s; the native code adds 2 m/s straight up
        internal const float AxisHeight = .45f;                     // body axis over the origin
        internal const float TailZ = -16f;                          // just ahead of the stabiliser root (station 38.9): clear of the tail from there on
        internal const float TailRadius = 4.6f, Margin = 2f;        // nacelle bottom and stabiliser seen along the exit direction
        internal const float NearRadius = 6f, FarRadius = 14f;      // clears body, belly fairing and nacelle bottom at once
        internal const float Drag = 6e-4f;                          // deceleration = Drag x V^2
        internal const float LoadSide = .15f;                       // g
        const float GroundClear = 4f;

        /// <summary>Unit vector across the body axis. Always with a side part, so that a line straight down misses the body.</summary>
        internal static Vector3 Direction(float side, float load, bool flat)
        {
            float up = load < -LoadSide ? 1f : -1f;
            return flat ? new Vector3(side * .85f, up * .527f, 0f) : new Vector3(side * .62f, up * .785f, 0f);
        }
        /// <summary>Seconds until the wind has carried a man from his station to the tail.</summary>
        internal static float Seconds(float speed, float station) =>
            Mathf.Sqrt(2f * Mathf.Max(station - TailZ, 0f) / (Drag * Mathf.Max(speed * speed, 1f)));
        /// <summary>Distance from the axis at the exit. rise = world vertical part of the direction.</summary>
        internal static float Radius(float speed, float station, float rise, float height)
        {
            float t = Seconds(speed, station);
            float outward = ExitSpeed + NativeRise * rise;          // the native rise works against a man who leaves downwards
            float r = Mathf.Clamp(TailRadius + Margin - outward * t, NearRadius, FarRadius);
            if (rise < -.01f) r = Mathf.Min(r, Mathf.Max((height - GroundClear) / -rise, 3.8f));
            return r;
        }
    }
}
