// Tu-160 runtime companion, 0.6.1: the BRM-16 Harrow's 16 warheads go to the targets the shooter selected, split into groups
// by how many are selected (Art/_work/v061/lane/PATCH-README.md, NATIVE.md). TARGET ASSIGNMENT ONLY: it chooses which unit
// each warhead is handed at the native assignment point. It never reads or changes guidance, seeker, trajectory, motor,
// mass, drag or warhead values; the carrier keeps aiming at its own target with its native ballistic guidance and the
// warheads keep their native OpticalSeeker. Gated to the keys TU160_MIRV / TU160_MIRV_N1; every other weapon (including
// native dispensers such as the GBM-500LR) runs the unchanged native code. Any exception -> native behaviour.
//
// Native flow (build BABDD626, decompiled; NATIVE.md):
//   WeaponManager.Fire (player / AI, on the machine that flies the aircraft) -> one target: WeaponStation.LaunchMount(target =
//   targetList[0]); two or more: SalvoFire, one round per list entry while rounds last -> MountedMissile.Fire on the server
//   (host / AI directly, a remote client through Aircraft.CmdLaunchMissile) -> RailLaunch -> Spawner.SpawnMissile(target).
//   The selection list is WeaponManager.targetList; a remote client's list reaches the server through the native
//   CmdSetStationTargets -> RpcSetStationTargets -> WeaponManager.SetTargetList (Unit.UserCode_RpcSetStationTargets).
//   SubmunitionDispenser (server): TargetApproachCheck -> RpcDamage -> ApplyDamage -> AssignSubmunitionTargets, which fills its
//   detectedUnits list with BattlefieldGrid.GetUnitsInRangeNonAlloc(target, detectionRange), filters it (own faction,
//   Scenery, Missile, speed > 60 m/s, out of detectionRange) and spawns one warhead per ejectInterval, cycling the list,
//   dropping an entry without line of sight.
// This file:
//   1 MountedMissile.Fire prefix (server, Harrow only): snapshot of the shooter's selection list at the trigger;
//   2 Spawner.SpawnMissile postfix (Harrow carrier): the snapshot is attached to the spawned carrier (matched by the round's
//     position at the rail end, which is the spawn position; else the oldest pending one of that shooter; else a snapshot
//     taken now);
//   3 AssignSubmunitionTargets prefix / finalizer (server, Harrow only): the valid selected targets and their warhead counts
//     (TU160HarrowSplit) become the list the native loop walks: 16 entries, group after group. The native call to
//     GetUnitsInRangeNonAlloc for this dispenser's list is answered with that list (4) and detectionRange is opened for the
//     length of the synchronous start so the native distance filter keeps targets far from the aimed one; it is restored in
//     the finalizer. The native filters, line-of-sight check, spawn, eject and carrier removal all stay native.
// 0.6.3 (TU160HarrowRelease.cs): units the shooter chose (the snapshot and the carrier's own target) stay valid when they are on
//   the shooter's own side (env TU160_HARROW_OWNSIDE=0 restores the 0.6.1 rule). The native loop would drop them again (its
//   own-faction filter), so a plan holding one is not injected: Prepare hands the planned list to TU160HarrowRelease, whose
//   AssignSubmunitionTargets prefix (after this one) runs a mod-owned copy of the native spawn loop instead of the native method.
//   PlanFor (the plan without logging) is also the release preview of TU160HarrowRelease's hold.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    static class TU160HarrowTargets
    {
        internal sealed class Snapshot
        {
            public PersistentID[] ids = new PersistentID[0];   // the selection list in the game's order (index 0 = newest)
            public PersistentID own;                           // the carrier's own target (the launch target)
            public string source = "none", when = "launch";
            public float time;
        }
        sealed class Pending { public MountedMissile round; public Unit owner; public Snapshot snap; }

        internal const float OpenRange = 1e7f, PendingTtl = 30f, MaxTargetSpeed = 60f, LosMagnification = 1000f;
        // offline reach footprint (REACH.md, harrow_sim.py, no value changed): smallest radius around the aim point that every
        // direction reached at the 80 / 150 / 350 km shots; used only for a warning line
        static readonly float[] ReachShotKm = { 80f, 150f, 350f }, ReachRadiusKm = { 8f, 10f, 12f };

        static readonly List<Pending> pending = new List<Pending>();
        internal static readonly ConditionalWeakTable<Missile, Snapshot> Snaps = new ConditionalWeakTable<Missile, Snapshot>();
        [ThreadStatic] static List<Unit> injectList;
        [ThreadStatic] static List<Unit> injectInto;
        [ThreadStatic] static SubmunitionDispenser restoreFor;
        [ThreadStatic] static float restoreRange;
        internal static int warnings;

        static readonly AccessTools.FieldRef<MountedMissile, bool> Fired = AccessTools.FieldRefAccess<MountedMissile, bool>("fired");
        static readonly AccessTools.FieldRef<SubmunitionDispenser, float> DetectionRange = AccessTools.FieldRefAccess<SubmunitionDispenser, float>("detectionRange");
        static readonly AccessTools.FieldRef<SubmunitionDispenser, GameObject[]> Stations = AccessTools.FieldRefAccess<SubmunitionDispenser, GameObject[]>("submunitions");
        static readonly AccessTools.FieldRef<SubmunitionDispenser, List<Unit>> Detected = AccessTools.FieldRefAccess<SubmunitionDispenser, List<Unit>>("detectedUnits");

        internal static void Warn(string what, Exception e)
        {
            if (warnings++ < 5) TU160RuntimePlugin.Log.LogWarning("Tu-160 Harrow targets: " + what + ": " + e.Message);
        }

        internal static bool IsFired(MountedMissile mm) => Fired(mm);

        internal static bool IsHarrowRound(MountedMissile mm)
        {
            var info = mm.info; if (info == null || info.weaponPrefab == null) return false;
            return TU160Dispense.Harrow(info.weaponPrefab.GetComponent<Missile>());
        }

        // ---------------------------------------------------------------- 1 + 2: snapshot at launch, attached to the carrier
        static void Prune()
        {
            float now = Time.time;
            for (int i = pending.Count - 1; i >= 0; i--)
                if (pending[i].owner == null || now - pending[i].snap.time > PendingTtl || now < pending[i].snap.time) pending.RemoveAt(i);
        }

        static Snapshot Take(Unit owner, Unit target, string when)
        {
            var s = new Snapshot { time = Time.time, when = when, own = target != null ? target.persistentID : default(PersistentID) };
            var a = owner as Aircraft;
            s.source = a == null ? "unit" : a.Player == null ? "AI" : a.LocalSim ? "player" : "remote player (server copy)";
            var list = a != null && a.weaponManager != null ? a.weaponManager.GetTargetList() : null;
            if (list != null)
            {
                var ids = new List<PersistentID>(list.Count);
                foreach (var u in list) if (u != null) ids.Add(u.persistentID);
                s.ids = ids.ToArray();
            }
            return s;
        }

        internal static void OnLaunch(MountedMissile round, Unit owner, Unit target)
        {
            Prune();
            var s = Take(owner, target, "launch");
            pending.Add(new Pending { round = round, owner = owner, snap = s });
            var sb = new StringBuilder("Tu-160 Harrow launch: ");
            sb.Append(round.info != null ? round.info.weaponName : "?").Append(" from ").Append(Name(owner)).Append(", carrier target ")
              .Append(target != null ? Name(target) : "none").Append(", selection (").Append(s.source).Append(") ").Append(s.ids.Length).Append(':');
            for (int i = 0; i < s.ids.Length && i < 20; i++) sb.Append(i == 0 ? " " : "; ").Append(Name(s.ids[i]));
            if (s.ids.Length > 20) sb.Append("; ...");
            TU160RuntimePlugin.Log.LogInfo(sb.ToString());
        }

        internal static void OnSpawn(Missile m, Vector3 launchPosition, Unit target, Unit owner)
        {
            Prune();
            int best = -1; float bestD = float.MaxValue;
            for (int i = 0; i < pending.Count; i++)
            {
                var p = pending[i]; if (p.owner != owner) continue;
                float d = p.round != null ? (p.round.transform.position - launchPosition).sqrMagnitude : 1e30f;
                if (best < 0 || d < bestD) { best = i; bestD = d; }
            }
            Snapshot s;
            if (best >= 0) { s = pending[best].snap; pending.RemoveAt(best); }
            else s = Take(owner, target, "spawn");
            if (target != null) s.own = target.persistentID;
            Snaps.Remove(m); Snaps.Add(m, s);
        }

        // ---------------------------------------------------------------- 3: the split at the native assignment point
        /// Why a unit is not a valid warhead target now, or null. The first five are the native AssignSubmunitionTargets
        /// filters (same order and thresholds); "not tracked" is the native OpticalSeeker.Initialize test (a unit the shooter's
        /// side has no track of gets an aim point 10 km straight ahead); the line of sight is the native spawn-loop check.
        /// 0.6.3: acceptOwnSide (a unit the shooter chose, own-side release loop available) keeps own-side units; every other
        /// test still applies (an own-side unit is always "tracked": FactionHQ.TryGetKnownPosition returns its true position).
        internal static string Invalid(Unit u, Missile m, bool acceptOwnSide = false)
        {
            if (u == null) return "gone";
            if (u.disabled) return "destroyed";
            if (u.NetworkHQ == m.NetworkHQ && !acceptOwnSide) return "own side";
            if (u is Scenery) return "scenery";
            if (u is Missile) return "missile";
            if (u.speed > MaxTargetSpeed) return "faster than 60 m/s";
            if (m.NetworkHQ == null || !m.NetworkHQ.TryGetKnownPosition(u, out _)) return "not tracked by the shooter's side";
            if (!u.LineOfSight(m.transform.position, LosMagnification)) return "no line of sight from the carrier";
            return null;
        }

        static float ReachKm(float launchKm)
        {
            if (launchKm <= ReachShotKm[0]) return ReachRadiusKm[0];
            for (int i = 1; i < ReachShotKm.Length; i++)
                if (launchKm <= ReachShotKm[i])
                    return Mathf.Lerp(ReachRadiusKm[i - 1], ReachRadiusKm[i], (launchKm - ReachShotKm[i - 1]) / (ReachShotKm[i] - ReachShotKm[i - 1]));
            return ReachRadiusKm[ReachRadiusKm.Length - 1];
        }

        /// 0.6.3: the release plan for a dispenser now, without logging or side effects (Prepare and the release preview).
        internal sealed class Release
        {
            public Missile m;
            public Unit own;
            public Snapshot snap;
            public TU160HarrowSplit.Plan plan;
            public int total, ownSide;                       // stations; planned units on the shooter's own side
            public readonly Dictionary<long, Unit> units = new Dictionary<long, Unit>();
        }

        /// null when the native AssignSubmunitionTargets returns early (no stations, aimed target gone) or this is not a Harrow on
        /// the server.
        internal static Release PlanFor(SubmunitionDispenser d)
        {
            var m = TU160Dispense.MissileOf(d);
            if (!TU160Dispense.Harrow(m) || !m.IsServer) return null;
            var stations = Stations(d); int total = stations != null ? stations.Length : 0;
            if (total <= 0 || !m.targetID.TryGetUnit(out Unit own) || own == null) return null;   // native returns early too
            var r = new Release { m = m, own = own, total = total };
            Snaps.TryGetValue(m, out r.snap);
            var ids = r.snap != null ? r.snap.ids : new PersistentID[0];
            var keys = new List<long>(ids.Length); foreach (var id in ids) keys.Add(id.Id);
            bool acceptOwnSide = TU160HarrowRelease.AcceptOwnSide;     // every key Build asks about is a unit the shooter chose
            var units = r.units;
            Func<long, string> invalid = k =>
            {
                var pid = new PersistentID { Id = (uint)k };
                if (!pid.TryGetUnit(out Unit u) || u == null) return "gone";
                units[k] = u;
                return Invalid(u, m, acceptOwnSide);
            };
            r.plan = TU160HarrowSplit.Build(keys, own.persistentID.Id, invalid, total);
            if (r.plan.mode != TU160HarrowSplit.ModeNative)
                r.ownSide = TU160HarrowReleaseRules.CountOwnSide(r.plan.order,
                    k => (k == own.persistentID.Id ? own : units[k]).NetworkHQ == m.NetworkHQ);
            return r;
        }

        /// Called before the native AssignSubmunitionTargets. Returns true when the native list will be replaced.
        internal static bool Prepare(SubmunitionDispenser d)
        {
            var r = PlanFor(d);
            if (r == null) return false;
            var m = r.m; var own = r.own; var snap = r.snap; var plan = r.plan; var units = r.units;
            bool modLoop = TU160HarrowReleaseRules.NeedsModLoop(plan.mode, r.ownSide);

            float launchKm = TU160Dispense.States.TryGetValue(d, out var st) && st.launchGround > 0f ? st.launchGround * 0.001f : 0f;
            float reachKm = ReachKm(launchKm);
            var beyond = new List<KeyValuePair<long, float>>();
            if (plan.mode == TU160HarrowSplit.ModeSplit)
                foreach (var k in plan.order)
                {
                    if (k == own.persistentID.Id) continue;
                    Vector3 dv = units[k].GlobalPosition() - own.GlobalPosition(); dv.y = 0f;
                    float km = dv.magnitude * 0.001f;
                    if (km > reachKm) beyond.Add(new KeyValuePair<long, float>(k, km));
                }
            LogRelease(m, snap, own, plan, launchKm, reachKm, beyond, units, r.ownSide, modLoop);
            TU160HarrowRelease.NotePlan(m, plan.mode, r.ownSide, modLoop);
            if (plan.mode == TU160HarrowSplit.ModeNative) return false;

            var list = new List<Unit>(plan.sequence.Count);
            foreach (var k in plan.sequence) list.Add(k == own.persistentID.Id ? own : units[k]);
            if (modLoop) { TU160HarrowRelease.HandOff(d, list); return false; }   // 0.6.3: the mod-owned loop releases (no injection)
            var det = Detected(d); if (det == null) { det = new List<Unit>(); Detected(d) = det; }
            injectList = list; injectInto = det;
            restoreFor = d; restoreRange = DetectionRange(d);
            DetectionRange(d) = OpenRange;          // native distance filter keeps the selected targets (restored in Finish)
            return true;
        }

        /// 4: the native GetUnitsInRangeNonAlloc call for this dispenser's list is answered with the prepared list.
        internal static List<Unit> TakeInjection(List<Unit> into)
        {
            if (injectList == null || !ReferenceEquals(into, injectInto)) return null;
            var l = injectList; injectList = null; injectInto = null; return l;
        }

        internal static void Finish(SubmunitionDispenser d)
        {
            // review: an armed answer the grid query never took (its patch missing, or skipped by another prefix) means the native
            // list was built with the opened range; the planned list takes its place before the first warhead leaves (the native
            // loop is at its first wait and reads the list at every step)
            if (injectList != null && injectInto != null && restoreFor != null && ReferenceEquals(restoreFor, d))
            {
                injectInto.Clear(); injectInto.AddRange(injectList);
                if (warnings++ < 5) TU160RuntimePlugin.Log.LogWarning("Tu-160 Harrow targets: the grid query was not answered; the planned list was put in place after the native start");
            }
            injectList = null; injectInto = null;
            if (restoreFor != null && ReferenceEquals(restoreFor, d)) DetectionRange(d) = restoreRange;
            restoreFor = null;
        }

        internal static void Abort()
        {
            injectList = null; injectInto = null;
            if (restoreFor != null) { try { DetectionRange(restoreFor) = restoreRange; } catch { } }
            restoreFor = null;
        }

        // ---------------------------------------------------------------- log (one line per release, one per launch)
        static string Name(Unit u)
        {
            if (u == null) return "?";
            string n = u.SavedUnit != null && !string.IsNullOrEmpty(u.SavedUnit.UniqueName) ? u.SavedUnit.UniqueName : u.unitName;
            return (n ?? "?") + "#" + u.persistentID.Id;
        }

        static string Name(PersistentID id) => id.TryGetUnit(out Unit u) && u != null ? Name(u) : "?#" + id.Id;

        static string Js(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        static void LogRelease(Missile m, Snapshot snap, Unit own, TU160HarrowSplit.Plan plan, float launchKm, float reachKm,
                               List<KeyValuePair<long, float>> beyond, Dictionary<long, Unit> units, int ownSide, bool modLoop)
        {
            var ci = CultureInfo.InvariantCulture;
            string N(long k) => k == own.persistentID.Id ? Name(own) : units.TryGetValue(k, out var u) && u != null ? Name(u) : "?#" + k;
            var sb = new StringBuilder("Tu-160 Harrow targets: ");
            sb.Append(m.definition != null ? m.definition.jsonKey : "?").Append(" carrier #").Append(m.persistentID.Id)
              .Append(", selection ").Append(snap != null ? snap.source + " at " + snap.when : "none (no snapshot)")
              .Append(", selected ").Append(plan.selected).Append(", valid ").Append(plan.mode == TU160HarrowSplit.ModeSplit ? plan.Valid : 0)
              .Append(", mode ").Append(plan.mode).Append(", groups [");
            for (int i = 0; i < plan.order.Count; i++) sb.Append(i == 0 ? "" : "; ").Append(N(plan.order[i])).Append(" x").Append(plan.counts.Length > i ? plan.counts[i] : 0);
            sb.Append("], split ").Append(TU160HarrowSplit.CountsText(plan.counts)).Append(", dropped [");
            for (int i = 0; i < plan.dropped.Count; i++) sb.Append(i == 0 ? "" : "; ").Append(N(plan.dropped[i].Key)).Append(": ").Append(plan.dropped[i].Value);
            sb.Append("]");
            if (ownSide > 0) sb.Append(", own side ").Append(ownSide).Append(modLoop ? " (accepted, own-side release loop)" : "");
            if (plan.duplicates > 0) sb.Append(", ").Append(plan.duplicates).Append(" repeated entries ignored");
            sb.Append(", carrier target ").Append(Name(own)).Append(plan.ownSelected ? " (selected)" : " (not selected)");
            sb.Append(string.Format(ci, ", launch {0:F1} km, reach about {1:F1} km", launchKm, reachKm));
            // machine part for the QA evaluation
            sb.Append(" | {\"carrier\":").Append(m.persistentID.Id).Append(",\"key\":").Append(Js(m.definition != null ? m.definition.jsonKey : null))
              .Append(",\"source\":").Append(Js(snap != null ? snap.source : "none")).Append(",\"when\":").Append(Js(snap != null ? snap.when : "none"))
              .Append(",\"snapshot\":[");
            if (snap != null) for (int i = 0; i < snap.ids.Length; i++) sb.Append(i == 0 ? "" : ",").Append(snap.ids[i].Id);
            sb.Append("],\"selected\":").Append(plan.selected).Append(",\"valid\":").Append(plan.mode == TU160HarrowSplit.ModeSplit ? plan.Valid : 0)
              .Append(",\"duplicates\":").Append(plan.duplicates).Append(",\"mode\":").Append(Js(plan.mode)).Append(",\"own\":").Append(own.persistentID.Id)
              .Append(",\"ownSelected\":").Append(plan.ownSelected ? "true" : "false").Append(",\"groups\":[");
            for (int i = 0; i < plan.order.Count; i++) sb.Append(i == 0 ? "" : ",").Append('[').Append(plan.order[i]).Append(',').Append(plan.counts.Length > i ? plan.counts[i] : 0).Append(']');
            sb.Append("],\"dropped\":[");
            for (int i = 0; i < plan.dropped.Count; i++) sb.Append(i == 0 ? "" : ",").Append('[').Append(plan.dropped[i].Key).Append(',').Append(Js(plan.dropped[i].Value)).Append(']');
            sb.Append("],\"beyond\":[");
            for (int i = 0; i < beyond.Count; i++) sb.Append(i == 0 ? "" : ",").Append('[').Append(beyond[i].Key).Append(',').Append(beyond[i].Value.ToString("F2", ci)).Append(']');
            sb.Append("],\"launchKm\":").Append(launchKm.ToString("F2", ci)).Append(",\"reachKm\":").Append(reachKm.ToString("F2", ci))
              .Append(",\"ownSide\":").Append(ownSide).Append(",\"loop\":").Append(Js(modLoop ? "mod" : "native"))
              .Append(",\"names\":{");
            var seen = new HashSet<long>(); bool first = true;
            void AddName(long k) { if (!seen.Add(k)) return; sb.Append(first ? "" : ",").Append('"').Append(k).Append("\":").Append(Js(N(k))); first = false; }
            AddName(own.persistentID.Id);
            foreach (var k in plan.order) AddName(k);
            foreach (var kv in plan.dropped) AddName(kv.Key);
            sb.Append("}}");
            TU160RuntimePlugin.Log.LogInfo(sb.ToString());
            if (beyond.Count > 0)
            {
                var w = new StringBuilder("Tu-160 Harrow targets: ");
                w.Append(beyond.Count).Append(" selected target(s) lie beyond the measured warhead reach of about ").Append(reachKm.ToString("F0", ci))
                 .Append(" km from the aimed target ").Append(Name(own)).Append(" (they keep their warheads):");
                for (int i = 0; i < beyond.Count; i++) w.Append(i == 0 ? " " : "; ").Append(N(beyond[i].Key)).Append(' ').Append(beyond[i].Value.ToString("F1", ci)).Append(" km");
                TU160RuntimePlugin.Log.LogWarning(w.ToString());
            }
        }
    }

    [HarmonyPatch(typeof(MountedMissile), nameof(MountedMissile.Fire), new[] { typeof(Unit), typeof(Unit), typeof(Vector3), typeof(WeaponStation), typeof(GlobalPosition) })]
    static class TU160HarrowLaunch
    {
        static void Prefix(MountedMissile __instance, Unit owner, Unit target)
        {
            try
            {
                if (__instance == null || owner == null || !owner.IsServer) return;
                if (!TU160HarrowTargets.IsHarrowRound(__instance)) return;
                if (TU160HarrowTargets.IsFired(__instance)) return;     // the native Fire returns at once for a fired round
                TU160HarrowTargets.OnLaunch(__instance, owner, target);
            }
            catch (Exception e) { TU160HarrowTargets.Warn("launch snapshot skipped", e); }
        }
    }

    [HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnMissile), new[] { typeof(GameObject), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Unit), typeof(Unit) })]
    static class TU160HarrowSpawn
    {
        static void Postfix(Missile __result, Vector3 launchPosition, Unit target, Unit owner)
        {
            try { if (__result != null && TU160Dispense.Harrow(__result)) TU160HarrowTargets.OnSpawn(__result, launchPosition, target, owner); }
            catch (Exception e) { TU160HarrowTargets.Warn("carrier snapshot skipped", e); }
        }
    }

    [HarmonyPatch(typeof(SubmunitionDispenser), nameof(SubmunitionDispenser.AssignSubmunitionTargets))]
    static class TU160HarrowAssign
    {
        static void Prefix(SubmunitionDispenser __instance)
        {
            try { TU160HarrowTargets.Prepare(__instance); }
            catch (Exception e) { TU160HarrowTargets.Abort(); TU160HarrowTargets.Warn("split skipped, native assignment kept", e); }
        }

        static Exception Finalizer(Exception __exception, SubmunitionDispenser __instance)
        {
            try { TU160HarrowTargets.Finish(__instance); } catch (Exception e) { TU160HarrowTargets.Warn("restore", e); }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(BattlefieldGrid), nameof(BattlefieldGrid.GetUnitsInRangeNonAlloc))]
    static class TU160HarrowGrid
    {
        static bool Prefix(List<Unit> units)
        {
            List<Unit> l;
            try { l = TU160HarrowTargets.TakeInjection(units); } catch { return true; }
            if (l == null) return true;
            units.Clear(); units.AddRange(l);
            return false;
        }
    }
}
