// MC36TensorStick: sticky native tensor release on the MC-36 only (0.7.0, r080 contract parts070.json runtimeRules.stickyTensorRelease;
// DESIGN-PLAN v6 section 1.2 item 9, fix-r1 V2, re-scoped fix-r4 R4-2).
//
// Native behaviour (decompiled game code, game-api full-BABDD626):
//   * AeroPart.Awake subscribes Part_OnTensorBreak to tensor.onJointBroken for every PartJoint with a tensor (AeroPart.cs:99-101).
//     Part_OnTensorBreak only writes joint.breakForce = breakTorque = 0 on the dependent (AeroPart.cs:236-243); the joint
//     breaks at the next physics step.
//   * A later AeroPart.ApplyDamage on that dependent rescales every own joint back to F x 10 x s (AeroPart.cs:555-563), so a
//     blast (DamageEffects.cs:56-63, synchronous in OverlapSphere order), a fire tick, a tank or an impact can re-arm a link
//     whose tensor already released. The lethal census is then order-dependent (sim080 nativeOrder).
//   * UnitPart.onJointBroken (public event, UnitPart.cs:131) fires on all three native release paths:
//       hp    HP < integrityThreshold -> SpawnFragments (UnitPart.cs:375-378, :413)
//       drift CheckAttachment -> Detach -> SpawnFragments (AeroPart.cs:265-280 / :295-297)
//       joint the tensor's own joint breaks: OnJointBreak (UnitPart.cs:233-236)
// What this does (MC-36 aircraft only, local simulation only, as the native rescale):
//   1. Release set: at aircraft init (SetComplexPhysics, MC36Plugin) every part that is the tensor of an own PartJoint gets a
//      handler on its onJointBroken event; a firing part enters the per-aircraft released set with its path (hp if its HP is
//      below its integrityThreshold at the event, else drift if IsDetached(), else joint). Unsubscribed when the aircraft
//      GameObject is destroyed (this component's OnDestroy).
//   2. Postfix on AeroPart.ApplyDamage (after the native rescale): for each own PartJoint with joint != null and tensor != null,
//      if the tensor is in the released set, or (second test) tensor.hitPoints < its integrityThreshold, write
//      joint.breakForce = joint.breakTorque = 0. Nothing changes before a tensor host releases (= sim080 mode "static").
//   3. One "tensor-stick" log line per re-zeroed joint (the native rescale had re-armed it) naming the path; capped per joint.
//   AeroPart.Repair of a released tensor host takes it out of the set (HP 100 again: native rules apply to its dependents).
// Never touches another unit. Every failure logs once and leaves the native behaviour.
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace MC36Runtime
{
    public sealed class MC36TensorStick : MonoBehaviour
    {
        // AeroPart.joints is protected (the postfix gets it as ___joints); UnitPart.integrityThreshold is read through a FieldRef.
        static readonly AccessTools.FieldRef<AeroPart, PartJoint[]> JointsOf = MC36Reflect.Field<AeroPart, PartJoint[]>("joints");
        static readonly AccessTools.FieldRef<UnitPart, float> IntegrityOf = MC36Reflect.Field<UnitPart, float>("integrityThreshold");
        static readonly Dictionary<Unit, MC36TensorStick> byUnit = new Dictionary<Unit, MC36TensorStick>();

        Aircraft aircraft;
        string displayName = "MC-36";
        Action<UnitPart> handler;
        readonly HashSet<UnitPart> hosts = new HashSet<UnitPart>();
        readonly List<UnitPart> hostList = new List<UnitPart>();
        readonly Dictionary<UnitPart, string> released = new Dictionary<UnitPart, string>();
        readonly Dictionary<int, int> linesPerJoint = new Dictionary<int, int>();
        int restuck;

        /// <summary>Released tensor hosts of this aircraft (read-only view for QA / diagnostics).</summary>
        public int ReleasedCount => released.Count;
        /// <summary>Joints re-zeroed after a native rescale since spawn.</summary>
        public int RestuckCount => restuck;

        /// <summary>Get or create the per-aircraft state and (re)subscribe every tensor host. MC-36 aircraft only.</summary>
        public static MC36TensorStick Ensure(Aircraft a)
        {
            if (a == null || !MC36Plugin.IsOwned(a)) return null;
            if (!byUnit.TryGetValue(a, out var st) || st == null)
            {
                st = a.gameObject.GetComponent<MC36TensorStick>();
                if (st == null) st = a.gameObject.AddComponent<MC36TensorStick>();
                st.aircraft = a;
                st.displayName = "MC-36 #" + a.GetInstanceID();
                st.handler = st.OnTensorReleased;
                byUnit[a] = st;
            }
            st.SubscribeAll();
            return st;
        }

        /// <summary>The state of an aircraft, or null (no allocation).</summary>
        public static MC36TensorStick Find(Unit unit) => unit != null && byUnit.TryGetValue(unit, out var st) ? st : null;

        void SubscribeAll()
        {
            var lookup = aircraft != null ? aircraft.partLookup : null;
            if (lookup == null || JointsOf == null) return;
            int before = hostList.Count;
            for (int i = 0; i < lookup.Count; i++)
            {
                if (!(lookup[i] is AeroPart ap) || ap == null || ap.parentUnit != aircraft) continue;
                var joints = JointsOf(ap);
                if (joints == null) continue;
                for (int j = 0; j < joints.Length; j++)
                {
                    var pj = joints[j];
                    if (pj != null && pj.tensor != null) Subscribe(pj.tensor);
                }
            }
            if (hostList.Count != before)
                MC36Log.Verbose($"{displayName}: tensor-stick watches {hostList.Count} tensor hosts.");
        }

        void Subscribe(UnitPart tensor)
        {
            if (tensor.parentUnit != aircraft || !hosts.Add(tensor)) return;
            tensor.onJointBroken += handler;
            hostList.Add(tensor);
        }

        static float Integrity(UnitPart p) => IntegrityOf != null ? IntegrityOf(p) : float.MinValue;

        void OnTensorReleased(UnitPart tensor)
        {
            try
            {
                if (tensor == null || released.ContainsKey(tensor)) return;
                string path = tensor.hitPoints < Integrity(tensor) ? "hp" : tensor.IsDetached() ? "drift" : "joint";
                released.Add(tensor, path);
                MC36Log.Verbose($"{displayName}: tensor host {tensor.name} released ({path}).");
            }
            catch (Exception e) { MC36Log.WarnOnce("tensorstick:event", "tensor-stick release event failed (native release continues): " + e.Message); }
        }

        /// <summary>AeroPart.Repair of a released tensor host: HP 100 again, so its dependents follow the native rules.</summary>
        internal static void OnRepaired(AeroPart part)
        {
            if (part == null) return;
            var st = Find(part.parentUnit);
            if (st != null && st.released.Remove(part)) MC36Log.Verbose($"{st.displayName}: tensor host {part.name} repaired, released flag cleared.");
        }

        /// <summary>The ApplyDamage postfix body: re-zero every own joint whose tensor released (see the file header).</summary>
        internal static void AfterApplyDamage(AeroPart part, PartJoint[] joints)
        {
            if (part == null || joints == null || joints.Length == 0) return;
            var unit = part.parentUnit;
            if (!(unit is Aircraft a) || !a.LocalSim) return;      // native returns before the rescale on remote copies
            if (!byUnit.TryGetValue(unit, out var st) || st == null)
            {
                var def = a.definition;
                if (def == null || def.jsonKey != MC36Config.DefinitionKey) return;   // every other unit: native path, no state
                st = Ensure(a);
                if (st == null) return;
            }
            for (int i = 0; i < joints.Length; i++)
            {
                var pj = joints[i];
                if (pj == null || pj.tensor == null || pj.joint == null) continue;
                var tensor = pj.tensor;
                if (!st.hosts.Contains(tensor)) st.Subscribe(tensor);   // late mount / missed host
                if (!st.released.TryGetValue(tensor, out string path))
                {
                    if (!(tensor.hitPoints < Integrity(tensor))) continue;   // second test: HP below integrity (fragments fired)
                    path = "hp";
                    st.released.Add(tensor, path);
                }
                var j = pj.joint;
                float f = j.breakForce, t = j.breakTorque;
                if (f == 0f && t == 0f) continue;                        // still released: nothing re-armed it
                j.breakForce = 0f;
                j.breakTorque = 0f;
                st.restuck++;
                st.LogStick(part, tensor, path, f, t, j.GetInstanceID());
            }
        }

        void LogStick(AeroPart part, UnitPart tensor, string path, float f, float t, int jointId)
        {
            linesPerJoint.TryGetValue(jointId, out int n);
            linesPerJoint[jointId] = n + 1;
            if (n > MC36Config.TensorStick.MaxLinesPerJoint) return;
            var ic = CultureInfo.InvariantCulture;
            if (n == MC36Config.TensorStick.MaxLinesPerJoint)
            {
                MC36Log.Info($"tensor-stick {displayName} part={part.name} tensor={tensor.name} path={path}: further re-zero lines of this joint suppressed.");
                return;
            }
            MC36Log.Info("tensor-stick " + displayName + " part=" + part.name + " tensor=" + tensor.name + " path=" + path
                + " rearmedF=" + f.ToString("0.###", ic) + " rearmedT=" + t.ToString("0.###", ic) + " partHP=" + part.hitPoints.ToString("0.###", ic)
                + " tensorHP=" + tensor.hitPoints.ToString("0.###", ic) + " t=" + Time.timeSinceLevelLoad.ToString("0.000", ic)
                + " fixedT=" + Time.fixedTime.ToString("0.000", ic) + " frame=" + Time.frameCount.ToString(ic));
        }

        void OnDestroy()
        {
            for (int i = 0; i < hostList.Count; i++)
            {
                var p = hostList[i];
                if ((object)p != null) p.onJointBroken -= handler;   // managed event: safe on a destroyed part
            }
            hostList.Clear(); hosts.Clear(); released.Clear();
            if ((object)aircraft != null && byUnit.TryGetValue(aircraft, out var st) && st == this) byUnit.Remove(aircraft);
        }

        /// <summary>One startup line: is the ApplyDamage postfix in place (the smoke case checks it).</summary>
        internal static void LogPatchState()
        {
            try
            {
                var m = AccessTools.Method(typeof(AeroPart), nameof(AeroPart.ApplyDamage), new[] { typeof(float), typeof(float), typeof(float), typeof(float) });
                var info = m != null ? Harmony.GetPatchInfo(m) : null;
                bool ok = false;
                if (info != null)
                    foreach (var p in info.Postfixes)
                        if (p.owner == MC36Config.HarmonyId && p.PatchMethod != null && p.PatchMethod.DeclaringType == typeof(MC36Patch_TensorStick)) ok = true;
                if (ok) MC36Log.Info("TensorStick patched AeroPart.ApplyDamage (postfix; sticky tensor release on MC-36 aircraft, paths hp / drift / joint"
                    + (IntegrityOf == null ? "; integrityThreshold unreadable: second test off" : "") + ").");
                else MC36Log.Error("TensorStick NOT patched: AeroPart.ApplyDamage has no MC36 postfix; native (order-dependent) tensor release.");
            }
            catch (Exception e) { MC36Log.Error("TensorStick patch state unknown: " + e.Message); }
        }
    }

    /// <summary>AeroPart.ApplyDamage(float, float, float, float) postfix: runs after the native joint rescale.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.ApplyDamage), new[] { typeof(float), typeof(float), typeof(float), typeof(float) })]
    static class MC36Patch_TensorStick
    {
        static void Postfix(AeroPart __instance, PartJoint[] ___joints)
        {
            try { MC36TensorStick.AfterApplyDamage(__instance, ___joints); }
            catch (Exception e) { MC36Log.WarnOnce("tensorstick:postfix", "tensor-stick postfix failed (native rescale kept): " + e); }
        }
    }
}
