using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Mi26
{
    // Availability (DESIGN 9, airframe.json availability): land helipads only.
    //  - Hangar.Awake prefix: add MI26 to land Helipad hangars (no doors, not on a Ship, not hangar_med / XL) that list a
    //    native helicopter. Never ships, hangar_med or XL hangars.
    //  - XL-Hangar interplay: its HeavyList unions every other hangar's raw list (XL-Hangar HangarRules.cs:18-35) and its
    //    postfixes run at Normal priority. Ours run at Priority.Last (after XL): GetAvailableAircraft drops MI26 from every
    //    hangar we did not extend (and from extended pads that are not clear); CanSpawnAircraft is recomputed for MI26:
    //    false off our set, Available && listed && PadClear on it (XL may have refused the helipad as "oversize").
    public static class Mi26Hangar
    {
        // Native helicopter keys a land helipad lists (Helipad.prefab availableAircraft; availability.hangars).
        static string[] HelipadKeys => CargoContract.HelipadKeys;          // availability.helipadKeys (design.3)
        static readonly HashSet<Hangar> extended = new HashSet<Hangar>();
        static readonly Dictionary<Hangar, PadResult> pads = new Dictionary<Hangar, PadResult>();
        static readonly Dictionary<Hangar, bool> lastCanSpawn = new Dictionary<Hangar, bool>();
        static readonly HashSet<Hangar> removedLogged = new HashSet<Hangar>();
        static readonly AccessTools.FieldRef<Hangar, AircraftDefinition[]> Listed = Ref("availableAircraft");      // Hangar.cs:349
        static readonly AccessTools.FieldRef<Hangar, HangarDoor[]> Doors = RefDoors("doors");                     // Hangar.cs:355
        static readonly AccessTools.FieldRef<Hangar, Transform> SpawnTf = RefTf("spawnTransform");                 // Hangar.cs:364
        const float PadRecheckSeconds = 10f;     // cache lifetime of a pad evaluation (scene statics can change)

        sealed class PadResult { internal bool Clear; internal float Time; internal bool Logged; }

        static AccessTools.FieldRef<Hangar, AircraftDefinition[]> Ref(string n) { try { return AccessTools.FieldRefAccess<Hangar, AircraftDefinition[]>(n); } catch { return null; } }
        static AccessTools.FieldRef<Hangar, HangarDoor[]> RefDoors(string n) { try { return AccessTools.FieldRefAccess<Hangar, HangarDoor[]>(n); } catch { return null; } }
        static AccessTools.FieldRef<Hangar, Transform> RefTf(string n) { try { return AccessTools.FieldRefAccess<Hangar, Transform>(n); } catch { return null; } }

        static AircraftDefinition Mi26Definition()
        {
            var lib = Mi26Cargo.Encyclopedia ?? Encyclopedia.i;
            return lib?.aircraft?.FirstOrDefault(d => d && d.jsonKey == CargoContract.Key);
        }

        static bool IsMi26(AircraftDefinition d) => d && d.jsonKey == CargoContract.Key;

        internal static string Kind(Hangar h)
        {
            if (!h) return "other";
            var unit = h.attachedUnit;
            if (unit is Ship || h.GetComponentInParent<Ship>()) return "ship";
            string key = unit && unit.definition ? unit.definition.jsonKey : null;
            if (key == "hangar_med") return "hangar_med";
            if (key == "hangar_xl") return "hangar_xl";            // XL-Hangar Plugin.JsonKey; any other doored hangar falls to "other" below
            var doors = Doors != null ? Doors(h) : null;
            if (doors != null && doors.Length > 0) return "other";
            var list = Listed != null ? Listed(h) : null;
            if (list != null && list.Any(d => d && HelipadKeys.Contains(d.jsonKey))) return "helipad";
            return "other";
        }

        static string Airbase(Hangar h) => h && h.parentAirbase ? h.parentAirbase.name : null;

        [HarmonyPatch(typeof(Hangar), "Awake")]
        static class ExtendHelipads
        {
            static void Prefix(Hangar __instance, ref AircraftDefinition[] ___availableAircraft)
            {
                try
                {
                    var def = Mi26Definition();
                    if (!def || ___availableAircraft == null || ___availableAircraft.Contains(def)) return;
                    if (Kind(__instance) != "helipad") return;
                    ___availableAircraft = ___availableAircraft.Concat(new[] { def }).ToArray();
                    extended.Add(__instance);
                    CargoLog.Line("MI26_HANGAR", "ev", "extend", "hangar", __instance.name, "airbase", Airbase(__instance), "kind", "helipad", "result", true, "padClear", null);
                }
                catch (Exception e) { CargoLog.Error("Mi26Hangar.ExtendHelipads", e); }
            }
        }

        [HarmonyPatch(typeof(Hangar), nameof(Hangar.GetAvailableAircraft))]
        static class ListOnlyOnClearPads
        {
            [HarmonyPriority(Priority.Last)]
            static void Postfix(Hangar __instance, ref AircraftDefinition[] __result)
            {
                try
                {
                    if (__result == null || __result.Length == 0 || !__result.Any(IsMi26)) return;
                    bool keep = extended.Contains(__instance) && PadClear(__instance);
                    if (keep) return;
                    __result = __result.Where(d => !IsMi26(d)).ToArray();
                    if (removedLogged.Add(__instance))
                        CargoLog.Line("MI26_HANGAR", "ev", "remove", "hangar", __instance.name, "airbase", Airbase(__instance), "kind", Kind(__instance),
                            "result", false, "padClear", extended.Contains(__instance) ? (object)false : null);
                }
                catch (Exception e) { CargoLog.Error("Mi26Hangar.ListOnlyOnClearPads", e); }
            }
        }

        [HarmonyPatch(typeof(Hangar), nameof(Hangar.CanSpawnAircraft))]
        static class SpawnOnlyOnClearPads
        {
            [HarmonyPriority(Priority.Last)]
            static void Postfix(Hangar __instance, AircraftDefinition definition, ref bool __result)
            {
                try
                {
                    if (!IsMi26(definition)) return;
                    bool ours = extended.Contains(__instance);
                    bool? clear = null;
                    bool result = false;
                    if (ours)
                    {
                        var list = Listed != null ? Listed(__instance) : null;
                        clear = PadClear(__instance);
                        result = __instance.Available && list != null && list.Contains(definition) && clear.Value;
                    }
                    __result = result;
                    if (!lastCanSpawn.TryGetValue(__instance, out var prev) || prev != result)
                    {
                        lastCanSpawn[__instance] = result;
                        CargoLog.Line("MI26_HANGAR", "ev", "canSpawn", "hangar", __instance.name, "airbase", Airbase(__instance), "kind", Kind(__instance), "result", result, "padClear", clear);
                    }
                }
                catch (Exception e) { CargoLog.Error("Mi26Hangar.SpawnOnlyOnClearPads", e); __result = false; }
            }
        }

        // PadClear (availability.padClearance): at the spawn pose, no StaticsMask collider other than the pad's own inside
        // the rotor ring (r, zBand) or the tail sector (length, halfWidth, zBand), and no other extended pad within otherPadMin.
        internal static bool PadClear(Hangar h)
        {
            if (!h) return false;
            if (pads.TryGetValue(h, out var r) && Time.unscaledTime - r.Time < PadRecheckSeconds) return r.Clear;
            if (r == null) { r = new PadResult(); pads[h] = r; }
            r.Time = Time.unscaledTime;
            var tf = SpawnTf != null ? SpawnTf(h) : null;
            if (!tf) tf = h.transform;
            var up = Vector3.up;
            var fwd = Vector3.ProjectOnPlane(tf.forward, up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            var right = Vector3.Cross(up, fwd);
            var so = Mi26Constants.Frame.SpawnOffset;          // rotor axis = root origin = spawn + forward * spawnOffset.z
            var hub = tf.position + fwd * so.z + right * so.x;
            float radius = Mi26Constants.Availability.PadClearance.RotorRing.Radius;
            var ringZ = Mi26Constants.Availability.PadClearance.RotorRing.ZBand;
            float tailLen = Mi26Constants.Availability.PadClearance.TailSector.Length;
            float tailHalf = Mi26Constants.Availability.PadClearance.TailSector.HalfWidth;
            var tailZ = Mi26Constants.Availability.PadClearance.TailSector.ZBand;
            int mask = PhysicsLayers.StaticsMask;
            int ringHits = 0, tailHits = 0;
            string firstHit = null;
            var own = h.attachedUnit;

            bool Blocked(Vector3 a, Vector3 b)
            {
                var dir = b - a; float len = dir.magnitude;
                if (len < 1e-3f) return false;
                foreach (var hit in Physics.RaycastAll(a, dir / len, len, mask, QueryTriggerInteraction.Ignore))
                {
                    var c = hit.collider;
                    if (!c) continue;
                    var u = c.GetComponentInParent<Unit>();
                    if (own && u == own) continue;                         // the pad's own collider
                    if (u is Aircraft) continue;                           // parked aircraft are not statics
                    if (firstHit == null) firstHit = c.name;
                    return true;
                }
                return false;
            }

            // Ring: horizontal spokes at the band bottom/middle/top, plus vertical drops at the rim and half radius.
            const int Spokes = 24;
            float[] heights = { ringZ[0], (ringZ[0] + ringZ[1]) * .5f, ringZ[1] };
            for (int i = 0; i < Spokes; i++)
            {
                float a = i * Mathf.PI * 2f / Spokes;
                var d = fwd * Mathf.Cos(a) + right * Mathf.Sin(a);
                foreach (var z in heights)
                    if (Blocked(hub + up * z, hub + up * z + d * radius)) ringHits++;
                foreach (var f in new[] { .5f, 1f })
                    if (Blocked(hub + d * radius * f + up * ringZ[1], hub + d * radius * f + up * ringZ[0])) ringHits++;
            }
            // Tail sector: aft from the hub, three lanes across the width, band bottom/top, plus vertical drops along it.
            float[] lanes = { -tailHalf, 0f, tailHalf };
            foreach (var x in lanes)
            {
                var start = hub + right * x;
                foreach (var z in new[] { tailZ[0], tailZ[1] })
                    if (Blocked(start + up * z, start + up * z - fwd * tailLen)) tailHits++;
                for (int k = 1; k <= 5; k++)
                {
                    var p = start - fwd * tailLen * k / 5f;
                    if (Blocked(p + up * tailZ[1], p + up * tailZ[0])) tailHits++;
                }
            }
            // Other extended pads (any listed pad) within otherPadMin of this hub.
            float? nearest = null;
            foreach (var other in extended)
            {
                if (!other || other == h) continue;
                var otf = SpawnTf != null ? SpawnTf(other) : null;
                var op = otf ? otf.position : other.transform.position;
                float dist = Vector3.Distance(Flat(op), Flat(tf.position));
                if (!nearest.HasValue || dist < nearest.Value) nearest = dist;
            }
            bool nearOk = !nearest.HasValue || nearest.Value >= Mi26Constants.Availability.PadClearance.OtherPadMin;
            r.Clear = ringHits == 0 && tailHits == 0 && nearOk;
            if (!r.Logged)
            {
                r.Logged = true;
                CargoLog.Line("MI26_PADCLEAR", "hangar", h.name, "airbase", Airbase(h), "pos", tf.position.ToGlobalPosition().AsVector3(), "clear", r.Clear,
                    "ringHits", ringHits, "tailHits", tailHits, "nearPadM", nearest, "firstHit", firstHit);
            }
            return r.Clear;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
