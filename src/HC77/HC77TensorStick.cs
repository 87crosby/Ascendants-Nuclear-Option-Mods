// HC77TensorStick: sticky native tensor release on HC-77 aircraft only (0.4.0 modular damage contract parts040.json).
// Mirrors MC36TensorStick (MC-36 0.7.0/0.8.0):
//   * Native AeroPart.ApplyDamage rescales own FixedJoint breakForce/breakTorque back to F*10*s even after its
//     tensor host already broke/disintegrated (order-dependent blast re-arming).
//   * Subscribes to every tensor host's UnitPart.onJointBroken event on HC-77 aircraft (local simulation only)
//     and re-zeroes any dependent joint whose tensor already released or dropped below integrityThreshold.
//   * AeroPart.Repair clears a repaired tensor host's released state so repaired parts behave natively.
// Strictly gated on HC77Plugin.IsOwned and LocalSim; never touches any other aircraft.
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77TensorStick : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<AeroPart, PartJoint[]> JointsOf = HC77Reflect.Field<AeroPart, PartJoint[]>("joints");
        static readonly AccessTools.FieldRef<UnitPart, float> IntegrityOf = HC77Reflect.Field<UnitPart, float>("integrityThreshold");
        static readonly Dictionary<Unit, HC77TensorStick> byUnit = new Dictionary<Unit, HC77TensorStick>();

        Aircraft aircraft;
        string displayName = "HC-77";
        Action<UnitPart> handler;
        readonly HashSet<UnitPart> hosts = new HashSet<UnitPart>();
        readonly List<UnitPart> hostList = new List<UnitPart>();
        readonly Dictionary<UnitPart, string> released = new Dictionary<UnitPart, string>();
        readonly Dictionary<int, int> linesPerJoint = new Dictionary<int, int>();
        int restuck;

        public int ReleasedCount => released.Count;
        public int RestuckCount => restuck;

        public static HC77TensorStick Ensure(Aircraft a)
        {
            if (a == null || !HC77Plugin.IsOwned(a)) return null;
            if (!byUnit.TryGetValue(a, out var st) || st == null)
            {
                st = a.gameObject.GetComponent<HC77TensorStick>();
                if (st == null) st = a.gameObject.AddComponent<HC77TensorStick>();
                st.aircraft = a;
                st.displayName = "HC-77 #" + a.GetInstanceID();
                st.handler = st.OnTensorReleased;
                byUnit[a] = st;
            }
            st.SubscribeAll();
            return st;
        }

        public static HC77TensorStick Find(Unit unit) => unit != null && byUnit.TryGetValue(unit, out var st) ? st : null;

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
                HC77Log.Verbose($"{displayName}: tensor-stick watches {hostList.Count} tensor hosts.");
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
                string path = HC77DamageVisualLogic.ClassifyTensorRelease(tensor.hitPoints, Integrity(tensor), tensor.IsDetached());
                released.Add(tensor, path);
                HC77Log.Verbose($"{displayName}: tensor host {tensor.name} released ({path}).");
            }
            catch (Exception e) { HC77Log.WarnOnce("tensorstick:event", "tensor-stick release event failed (native release continues): " + e.Message); }
        }

        internal static void OnRepaired(AeroPart part)
        {
            if (part == null) return;
            var st = Find(part.parentUnit);
            if (st != null && st.released.Remove(part))
                HC77Log.Verbose($"{st.displayName}: tensor host {part.name} repaired, released flag cleared.");
        }

        internal static void AfterApplyDamage(AeroPart part, PartJoint[] joints)
        {
            if (part == null || joints == null || joints.Length == 0) return;
            var unit = part.parentUnit;
            if (!(unit is Aircraft a) || !a.LocalSim) return;
            if (!byUnit.TryGetValue(unit, out var st) || st == null)
            {
                if (!HC77Plugin.IsOwned(a)) return;
                st = Ensure(a);
                if (st == null) return;
            }
            for (int i = 0; i < joints.Length; i++)
            {
                var pj = joints[i];
                if (pj == null || pj.tensor == null || pj.joint == null) continue;
                var tensor = pj.tensor;
                if (!st.hosts.Contains(tensor)) st.Subscribe(tensor);
                bool inSet = st.released.TryGetValue(tensor, out string path);
                float integ = Integrity(tensor);
                var j = pj.joint;
                float f = j.breakForce, t = j.breakTorque;
                if (!HC77DamageVisualLogic.ShouldRezeroJoint(inSet, tensor.hitPoints, integ, f, t)) continue;
                if (!inSet)
                {
                    path = "hp";
                    st.released.Add(tensor, path);
                }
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
            if (n > HC77Config.TensorStick.MaxLinesPerJoint) return;
            var ic = CultureInfo.InvariantCulture;
            if (n == HC77Config.TensorStick.MaxLinesPerJoint)
            {
                HC77Log.Info($"tensor-stick {displayName} part={part.name} tensor={tensor.name} path={path}: further re-zero lines of this joint suppressed.");
                return;
            }
            HC77Log.Info("tensor-stick " + displayName + " part=" + part.name + " tensor=" + tensor.name + " path=" + path
                + " rearmedF=" + f.ToString("0.###", ic) + " rearmedT=" + t.ToString("0.###", ic)
                + " partHP=" + part.hitPoints.ToString("0.###", ic) + " tensorHP=" + tensor.hitPoints.ToString("0.###", ic)
                + " t=" + Time.timeSinceLevelLoad.ToString("0.000", ic));
        }

        void OnDestroy()
        {
            for (int i = 0; i < hostList.Count; i++)
            {
                var p = hostList[i];
                if ((object)p != null) p.onJointBroken -= handler;
            }
            hostList.Clear(); hosts.Clear(); released.Clear();
            if ((object)aircraft != null && byUnit.TryGetValue(aircraft, out var st) && st == this) byUnit.Remove(aircraft);
        }
    }

    /// <summary>P25: AeroPart.ApplyDamage(float, float, float, float) postfix for sticky tensor release on HC-77.</summary>
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.ApplyDamage), new[] { typeof(float), typeof(float), typeof(float), typeof(float) })]
    static class HC77Patch_P25_TensorStick
    {
        static void Postfix(AeroPart __instance, PartJoint[] ___joints)
        {
            try { HC77TensorStick.AfterApplyDamage(__instance, ___joints); }
            catch (Exception e) { HC77Log.WarnOnce("tensorstick:postfix", "tensor-stick postfix failed (native rescale kept): " + e.Message); }
        }
    }
}
