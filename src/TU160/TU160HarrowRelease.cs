// Tu-160 runtime companion, 0.6.3: the BRM-16 Harrow's release never comes out empty (Art/_work/v063/lanes/harrow/REPORT.md).
// Player report: on their own test range (every target on the shooter's faction) the Harrow "self-destructs at separation".
// Cause: the 0.6.1 split dropped own-side targets ("valid 0, mode native"), the native SubmunitionDispenser drops them too (its
// own-faction filter), finds an empty list, spawns 0 warheads and switches the carrier off 1 s later (deleted 5 s after) with the
// shroud already off and no detonation. Gated to TU160_MIRV / TU160_MIRV_N1 on the server; every other weapon (including native
// dispensers) runs the unchanged native code. RELEASE ONLY: no guidance, seeker, trajectory, motor, mass, drag or warhead value is
// read back or changed.
//   A  SubmunitionDispenser.TargetApproachCheck prefix (priority Low: after TU160DispenseCheck has set the release distance).
//      When the native check would release now (aimed target known, in release distance, in line of sight), preview the warheads
//      the release would hand out: the 0.6.1 plan (TU160HarrowTargets.PlanFor), else the native list (the grid query around the
//      aimed unit, the native filters and line of sight). With none, the native check is skipped for this 1-s tick: the shroud
//      stays on and the carrier flies on to its aim point and hits with its own warhead (armed from 40 s), as the native
//      Piledriver does. One log line per carrier; re-checked every second (a target that turns up lifts the hold).
//   B  one "release result" line per carrier when it is switched off or destroyed: warheads released, plan mode, hold,
//      detonated (and whether that was during the release: the latent shroud-collision path).
//   C  units the shooter chose (snapshot + the carrier's own target) stay valid on the shooter's own side (PlanFor; env
//      TU160_HARROW_OWNSIDE=0 restores the 0.6.1 rule). The native loop would drop them again, so TU160HarrowTargets.Prepare
//      hands such a plan here and the AssignSubmunitionTargets prefix below (priority Low: after TU160HarrowAssign) skips the
//      native method and runs a mod-owned copy of its spawn loop (decompiled L141-176, build 0c0eb494: ejectInterval waits,
//      cancel / switched-off checks, the line-of-sight walk, the same Spawner.SpawnMissile call, station hiding, then 1 s and the
//      carrier switch-off). Nothing is injected, so TU160HarrowAssign's Finish has nothing to restore or warn about.
using System;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    /// 0.6.3 review: warnings live in a class with no field bindings, so a catch block can always log even if
    /// TU160HarrowRelease's static field bindings fail after a game update (TypeInitializationException).
    static class TU160HarrowReleaseLog
    {
        internal static int warnings;
        internal static void Warn(string what, Exception e)
        {
            try { if (warnings++ < 5) TU160RuntimePlugin.Log.LogWarning("Tu-160 Harrow release: " + what + ": " + e.Message); } catch { }
        }
    }

    static class TU160HarrowRelease
    {
        internal sealed class Carrier
        {
            public string key; public uint id; public int stations; public bool known;
            public int released;
            public readonly List<long> targetOrder = new List<long>();
            public readonly Dictionary<long, int> targets = new Dictionary<long, int>();
            public string planMode; public int ownSide; public bool modLoop;
            public float releaseT = -1f;
            public readonly TU160HarrowReleaseRules.Hold hold = new TU160HarrowReleaseRules.Hold();
            public string gate;                 // why the native check would not release at its last tick (null once it would)
            public bool detonated, armed, duringRelease, reported;
        }

        internal const float LosMagnification = 1000f;
        static readonly ConditionalWeakTable<Missile, Carrier> States = new ConditionalWeakTable<Missile, Carrier>();
        static readonly AccessTools.FieldRef<SubmunitionDispenser, bool> Dispensed = AccessTools.FieldRefAccess<SubmunitionDispenser, bool>("dispensed");
        static readonly AccessTools.FieldRef<SubmunitionDispenser, float> DetectionRange = AccessTools.FieldRefAccess<SubmunitionDispenser, float>("detectionRange");
        static readonly AccessTools.FieldRef<SubmunitionDispenser, GameObject[]> Stations = AccessTools.FieldRefAccess<SubmunitionDispenser, GameObject[]>("submunitions");
        static readonly AccessTools.FieldRef<SubmunitionDispenser, WeaponInfo> SubType = AccessTools.FieldRefAccess<SubmunitionDispenser, WeaponInfo>("submunitionType");
        static readonly AccessTools.FieldRef<SubmunitionDispenser, float> EjectSpeed = AccessTools.FieldRefAccess<SubmunitionDispenser, float>("ejectSpeed");
        static readonly AccessTools.FieldRef<SubmunitionDispenser, float> EjectInterval = AccessTools.FieldRefAccess<SubmunitionDispenser, float>("ejectInterval");
        static readonly List<Unit> previewList = new List<Unit>();
        [ThreadStatic] static SubmunitionDispenser handOffFor;
        [ThreadStatic] static List<Unit> handOffList;

        // ---------------------------------------------------------------- own-side acceptance (fix C) availability
        static readonly bool OwnSideOn = TU160HarrowReleaseRules.OwnSideEnabled(Environment.GetEnvironmentVariable("TU160_HARROW_OWNSIDE"));
        static int loopReady = -1;

        /// The own-side loop prefix is applied and runs after TU160HarrowAssign's prefix (checked once in Harmony's patch info).
        /// Without it own-side units stay invalid (0.6.1 rule), so no plan ever depends on a loop that is not there.
        internal static bool LoopReady
        {
            get
            {
                if (loopReady >= 0) return loopReady == 1;
                // 0.6.3 QA fix: the Harmony.GetPatchInfo reflection check returned false in game although the prefix ran. The flag is
                // now set by TU160HarrowOwnSideLoop's [HarmonyPrepare] when Harmony patches the target; the run order after
                // TU160HarrowAssign comes from the priorities (400 > Low 200), and the loop only starts on Assign's hand-off list.
                bool ok = TU160HarrowOwnSideLoop.Patched;
                loopReady = ok ? 1 : 0;
                TU160RuntimePlugin.Log.LogInfo("Tu-160 Harrow: own-side targets " + (!OwnSideOn ? "off (TU160_HARROW_OWNSIDE)" : ok ? "accepted (own-side release loop ready)" : "not accepted (own-side release loop not patched)"));
                return ok;
            }
        }

        internal static bool AcceptOwnSide => LoopReady && OwnSideOn;      // LoopReady first: it logs the one status line

        internal static void Warn(string what, Exception e) => TU160HarrowReleaseLog.Warn(what, e);

        static Carrier Get(Missile m)
        {
            var st = States.GetOrCreateValue(m);
            if (!st.known)
            {
                st.known = true;
                st.key = m.definition != null ? m.definition.jsonKey : "?";
                var d = m.GetComponent<SubmunitionDispenser>();
                if (d == null) d = m.GetComponentInChildren<SubmunitionDispenser>(true);
                var s = d != null ? Stations(d) : null;
                st.stations = s != null ? s.Length : 0;
            }
            if (st.id == 0) st.id = m.persistentID.Id;      // assigned when the server spawns the object
            return st;
        }

        static string Name(Unit u)
        {
            if (u == null) return "?";
            string n = u.SavedUnit != null && !string.IsNullOrEmpty(u.SavedUnit.UniqueName) ? u.SavedUnit.UniqueName : u.unitName;
            return (n ?? "?") + "#" + u.persistentID.Id;
        }

        // ---------------------------------------------------------------- A: hold an empty release
        struct NativeView { public int found, kept, visible; public List<string> drops; }

        static NativeView NativePreview(Missile m, Unit aimed, float range)
        {
            var v = new NativeView { drops = new List<string>() };
            try
            {
                BattlefieldGrid.GetUnitsInRangeNonAlloc(aimed.GlobalPosition(), range, previewList);   // a private list: TU160HarrowGrid only answers its armed one
                v.found = previewList.Count;
                var ap = aimed.GlobalPosition(); var mp = m.transform.position;
                foreach (var u in previewList)
                {
                    if (u == null) { v.drops.Add("gone"); continue; }
                    string why = TU160HarrowReleaseRules.NativeDrop(u.NetworkHQ == m.NetworkHQ, u is Scenery, u is Missile, u.speed, FastMath.OutOfRange(u.GlobalPosition(), ap, range));
                    if (why != null) { v.drops.Add(why); continue; }
                    v.kept++;
                    if (u.LineOfSight(mp, LosMagnification)) v.visible++; else v.drops.Add("no line of sight");
                }
            }
            finally { previewList.Clear(); }
            return v;
        }

        /// TargetApproachCheck prefix body: true = let the native check run.
        internal static bool ApproachCheck(SubmunitionDispenser d)
        {
            var m = TU160Dispense.MissileOf(d);
            if (!TU160Dispense.Harrow(m) || !m.IsServer || m.disabled || Dispensed(d) || m.NetworkHQ == null) return true;
            var st = Get(m);
            // the native gate, in its order (decompiled L89-92)
            if (!m.targetID.TryGetUnit(out Unit aimed) || aimed == null) { st.gate = "aimed target gone"; return true; }
            float range = DetectionRange(d);
            if (!m.NetworkHQ.IsTargetPositionAccurate(aimed, range)) { st.gate = "aimed target's position not known to the shooter's side"; return true; }
            if (!FastMath.InRange(aimed.GlobalPosition(), m.GlobalPosition(), TU160Dispense.DispenseDistance(d))) { st.gate = "release window not open"; return true; }
            if (!aimed.LineOfSight(m.transform.position, LosMagnification)) { st.gate = "no line of sight to the aimed target"; return true; }

            // the native check releases now: how many warheads would that hand out?
            var r = TU160HarrowTargets.PlanFor(d);
            string mode = r != null ? r.plan.mode : TU160HarrowSplit.ModeNative;
            var nv = new NativeView { drops = new List<string>() };
            if (mode == TU160HarrowSplit.ModeNative) nv = NativePreview(m, aimed, range);
            int stations = Stations(d) != null ? Stations(d).Length : 0;
            int n = TU160HarrowReleaseRules.Preview(stations, mode, nv.visible);
            float now = Time.time;
            var act = TU160HarrowReleaseRules.Step(st.hold, n, now);
            if (act == TU160HarrowReleaseRules.HoldAction.Release) { st.gate = null; return true; }
            if (act == TU160HarrowReleaseRules.HoldAction.Lift)
            {
                st.gate = null;
                TU160RuntimePlugin.Log.LogInfo(string.Format(CultureInfo.InvariantCulture,
                    "Tu-160 Harrow release hold lifted: {0} carrier #{1} would now release {2} of {3} (mode {4}) after {5:F0} s held",
                    st.key, st.id, n, stations, mode, st.hold.HeldSeconds(now)));
                return true;
            }
            st.gate = "no warhead target (held)";
            if (act == TU160HarrowReleaseRules.HoldAction.HoldFirst) LogHeld(m, st, aimed, r, nv, range, stations);
            return false;
        }

        static void LogHeld(Missile m, Carrier st, Unit aimed, TU160HarrowTargets.Release r, NativeView nv, float range, int stations)
        {
            var ci = CultureInfo.InvariantCulture;
            var dropped = new List<string>();
            if (r != null) foreach (var kv in r.plan.dropped) dropped.Add(kv.Value);
            var sb = new StringBuilder("Tu-160 Harrow release held: ");
            sb.Append(st.key).Append(" carrier #").Append(st.id).Append(" would release 0 of ").Append(stations).Append(" warheads now; aimed target ")
              .Append(Name(aimed)).Append(aimed.NetworkHQ == m.NetworkHQ ? " (own side)" : "").Append("; selection ");
            if (r == null) sb.Append("none");
            else sb.Append(r.plan.selected).Append(" selected").Append(dropped.Count > 0 ? ", dropped: " + TU160HarrowReleaseRules.Tally(dropped) : "");
            sb.Append(string.Format(ci, "; native search within {0:F0} m of the aimed target: {1} found, {2} kept", range, nv.found, nv.kept));
            if (nv.drops.Count > 0) sb.Append(" (").Append(TU160HarrowReleaseRules.Tally(nv.drops)).Append(')');
            sb.Append("; own-side targets ").Append(AcceptOwnSide ? "accepted" : "not accepted")
              .Append(". The shroud stays on and the carrier flies on to its aim point with its own warhead (armed from 40 s); checked again every second");
            sb.Append(" | {\"carrier\":").Append(st.id).Append(",\"key\":").Append(TU160HarrowReleaseRules.Js(st.key)).Append(",\"own\":").Append(aimed.persistentID.Id)
              .Append(",\"ownOwnSide\":").Append(aimed.NetworkHQ == m.NetworkHQ ? "true" : "false")
              .Append(",\"selected\":").Append(r != null ? r.plan.selected : 0).Append(",\"dropped\":[");
            if (r != null) for (int i = 0; i < r.plan.dropped.Count; i++)
                sb.Append(i == 0 ? "" : ",").Append('[').Append(r.plan.dropped[i].Key).Append(',').Append(TU160HarrowReleaseRules.Js(r.plan.dropped[i].Value)).Append(']');
            sb.Append("],\"nativeFound\":").Append(nv.found).Append(",\"nativeKept\":").Append(nv.kept).Append(",\"nativeVisible\":").Append(nv.visible)
              .Append(",\"nativeDrops\":").Append(TU160HarrowReleaseRules.Js(TU160HarrowReleaseRules.Tally(nv.drops)))
              .Append(",\"range\":").Append(range.ToString("F0", ci)).Append(",\"ownSideAccepted\":").Append(AcceptOwnSide ? "true" : "false")
              .Append(",\"alt\":").Append(m.GlobalPosition().y.ToString("F0", ci)).Append('}');
            TU160RuntimePlugin.Log.LogWarning(sb.ToString());
        }

        // ---------------------------------------------------------------- C: hand-off from Prepare and the mod-owned spawn loop
        internal static void NotePlan(Missile m, string mode, int ownSide, bool modLoop)
        {
            var st = Get(m); st.planMode = mode; st.ownSide = ownSide; st.modLoop = modLoop;
        }

        internal static void HandOff(SubmunitionDispenser d, List<Unit> list) { handOffFor = d; handOffList = list; }

        internal static List<Unit> TakeHandOff(SubmunitionDispenser d)
        {
            var l = ReferenceEquals(handOffFor, d) ? handOffList : null;
            handOffFor = null; handOffList = null;
            return l;
        }

        internal static void OnReleaseStart(Missile m)
        {
            var st = Get(m);
            if (st.releaseT < 0f) st.releaseT = Time.time;
        }

        /// Copy of the native loop (SubmunitionDispenser.AssignSubmunitionTargets after its filter, decompiled L141-176) over the
        /// planned list, without the own-faction filter. Differences: a coroutine on the dispenser instead of a UniTask (the
        /// dispenser's destruction stops it, as native destroyCancellationToken does); a destroyed list entry is dropped like one
        /// out of sight (native would throw and never switch the carrier off); an exception stops the loop without the switch-off,
        /// so the carrier flies on and hits with its own warhead.
        internal static IEnumerator Loop(SubmunitionDispenser d, Missile m, List<Unit> list)
        {
            var stations = Stations(d); var type = SubType(d);
            float eject = EjectSpeed(d), interval = EjectInterval(d);
            var walk = new TU160HarrowReleaseRules.Walk<Unit>(list, stations != null ? stations.Length : 0);
            while (!walk.Done)
            {
                yield return new WaitForSeconds(interval);
                if (d == null || m == null || m.disabled) yield break;
                if (!LoopStep(d, m, walk, stations, type, eject)) yield break;
            }
            yield return new WaitForSeconds(1f);
            if (d == null || m == null || m.disabled) yield break;
            try { if (m.IsServer) { m.Networkdisabled = true; UnityEngine.Object.Destroy(m.gameObject, 5f); } }
            catch (Exception e) { Warn("own-side release loop end", e); }
        }

        static bool LoopStep(SubmunitionDispenser d, Missile m, TU160HarrowReleaseRules.Walk<Unit> walk, GameObject[] stations, WeaponInfo type, float eject)
        {
            try
            {
                Vector3 mp = m.transform.position;
                int s = walk.Step(u => u != null && u.LineOfSight(mp, LosMagnification), out Unit target);
                if (s < 0) return true;
                if (m.IsServer)
                {
                    Transform mt = m.transform; Vector3 sp = stations[s].transform.position;
                    Vector3 side = (Vector3.Dot(sp - mt.position, mt.right) > 0f ? mt.right : -mt.right) * eject;
                    NetworkSceneSingleton<Spawner>.i.SpawnMissile(type.weaponPrefab, sp, mt.rotation, m.rb.velocity + side, target, m);
                }
                stations[s].SetActive(false);
                return true;
            }
            catch (Exception e) { Warn("own-side release loop stopped", e); return false; }
        }

        // ---------------------------------------------------------------- B: count, detonation, result line
        internal static void OnSpawn(Missile spawned, Unit target, Unit owner)
        {
            if (spawned != null && TU160Dispense.Harrow(spawned)) { Get(spawned); return; }   // a carrier: its state from launch
            if (!(owner is Missile cm) || !TU160Dispense.Harrow(cm)) return;
            var st = Get(cm);
            st.released++;
            long k = target != null ? (long)target.persistentID.Id : -1L;
            if (!st.targets.ContainsKey(k)) { st.targets[k] = 0; st.targetOrder.Add(k); }
            st.targets[k]++;
        }

        internal static void OnDetonate(Missile m)
        {
            if (m == null || m.disabled || !States.TryGetValue(m, out var st)) return;
            st.detonated = true; st.armed = m.IsArmed(); st.duringRelease = st.releaseT >= 0f;
            if (st.duringRelease)
                TU160RuntimePlugin.Log.LogWarning(string.Format(CultureInfo.InvariantCulture,
                    "Tu-160 Harrow release: {0} carrier #{1} detonated during its release ({2} of {3} out, {4:F1} s after it began, armed {5})",
                    st.key, st.id, st.released, st.stations, Time.time - st.releaseT, st.armed ? "yes" : "no"));
        }

        internal static void Report(Missile m, string end)
        {
            if (m == null || !States.TryGetValue(m, out var st) || st.reported) return;
            st.reported = true;
            bool ran = st.releaseT >= 0f;
            float now = Time.time;
            var res = new TU160HarrowReleaseRules.Result
            {
                key = st.key, id = st.id, released = st.released, stations = st.stations,
                mode = TU160HarrowReleaseRules.ResultMode(ran, st.planMode, st.hold.held),
                loop = ran ? (st.modLoop ? TU160HarrowReleaseRules.LoopMod : TU160HarrowReleaseRules.LoopNative) : TU160HarrowReleaseRules.LoopNone,
                ownSide = st.ownSide, held = st.hold.held, heldSeconds = st.hold.HeldSeconds(now), heldTicks = st.hold.ticks, lifts = st.hold.lifts,
                noRelease = ran ? null : (st.gate ?? "release check never ran"),
                detonated = st.detonated, armed = st.armed, duringRelease = st.detonated && st.duringRelease, end = end, age = m.timeSinceSpawn
            };
            foreach (var k in st.targetOrder) res.targets.Add(new KeyValuePair<long, int>(k, st.targets[k]));
            string line = TU160HarrowReleaseRules.ResultLine(res);
            // an empty release that switched the carrier off is the 0.6.2 symptom: say so loudly
            if (ran && st.released == 0 && !st.detonated) TU160RuntimePlugin.Log.LogWarning(line);
            else TU160RuntimePlugin.Log.LogInfo(line);
        }
    }

    [HarmonyPatch(typeof(SubmunitionDispenser), "TargetApproachCheck")]
    [HarmonyPriority(Priority.Low)]
    static class TU160HarrowHold
    {
        static bool Prefix(SubmunitionDispenser __instance)
        {
            try { return TU160HarrowRelease.ApproachCheck(__instance); }
            catch (Exception e) { TU160HarrowReleaseLog.Warn("release preview skipped, native check kept", e); return true; }
        }
    }

    [HarmonyPatch(typeof(SubmunitionDispenser), nameof(SubmunitionDispenser.AssignSubmunitionTargets))]
    [HarmonyPriority(Priority.Low)]
    static class TU160HarrowOwnSideLoop
    {
        internal static bool Patched;
        static bool Prepare(MethodBase original) { if (original != null) Patched = true; return true; }

        static bool Prefix(SubmunitionDispenser __instance)
        {
            List<Unit> list = null;
            try
            {
                var m = TU160Dispense.MissileOf(__instance);
                if (!TU160Dispense.Harrow(m) || !m.IsServer) return true;
                TU160HarrowRelease.OnReleaseStart(m);
                list = TU160HarrowRelease.TakeHandOff(__instance);
                if (list == null) return true;
                __instance.StartCoroutine(TU160HarrowRelease.Loop(__instance, m, list));
                return false;                                  // the native method (and its own-faction filter) is skipped
            }
            catch (Exception e) { TU160HarrowReleaseLog.Warn("own-side release loop not started, native release kept", e); return true; }
        }
    }

    [HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnMissile), new[] { typeof(GameObject), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Unit), typeof(Unit) })]
    static class TU160HarrowReleaseCount
    {
        static void Postfix(Missile __result, Unit target, Unit owner)
        {
            try { TU160HarrowRelease.OnSpawn(__result, target, owner); }
            catch (Exception e) { TU160HarrowReleaseLog.Warn("release count", e); }
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.Detonate), new[] { typeof(Vector3), typeof(bool), typeof(bool) })]
    static class TU160HarrowReleaseDetonate
    {
        static void Prefix(Missile __instance)
        {
            try { TU160HarrowRelease.OnDetonate(__instance); }
            catch (Exception e) { TU160HarrowReleaseLog.Warn("detonation note", e); }
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.UnitDisabled))]
    static class TU160HarrowReleaseDisabled
    {
        static void Postfix(Missile __instance, bool __1)
        {
            try { if (__1) TU160HarrowRelease.Report(__instance, "disabled"); }
            catch (Exception e) { TU160HarrowReleaseLog.Warn("release result", e); }
        }
    }

    [HarmonyPatch(typeof(Unit), "OnDestroy")]
    static class TU160HarrowReleaseDestroyed
    {
        static void Postfix(Unit __instance)
        {
            try { if (__instance is Missile m && TU160Dispense.Harrow(m)) TU160HarrowRelease.Report(m, "destroyed"); }
            catch (Exception e) { TU160HarrowReleaseLog.Warn("release result", e); }
        }
    }
}
