using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MH47
{
    // Moves the drawn nodes of one landing gear leg from the native LandingGear: stroke of the shock, steering angle, turn of the wheel. No folding: the legs
    // of this aircraft are fixed. Torque links are two-link joints, the steering jack is a pair of tubes that point at each other (undercarriage_rig.py).
    public sealed class GearLeg : MonoBehaviour
    {
        internal static readonly string[] Names = { "FL", "FR", "RL", "RR" };
        // Arms of the torque links: F_ARM and A_ARM of undercarriage_rig.py. Their knees point aft.
        const float ForeLinkArm = .285f, RearLinkArm = .225f;

        enum Kind { Shock, Spin, Steer, Aimed }
        public LandingGear gear;
        public string side;                                          // FL, FR, RL, RR
        public Transform hinge, strut, shock, wheel;                 // native drivers
        public Transform[] nodes, roots, uppers, lowers;
        public int[] kinds;
        public float[] full, arm;
        public Vector3[] slides, upperAim, lowerAim, bend;
        public Quaternion[] upperBase, lowerBase;                    // undo the drawn attitude of a two-link joint
        public float shockRest, travel, droop;                       // droop = how far the unloaded wheel hangs below the drawing
        // Read by displays and tests. fraction 0 = down and locked, always; compression = metres above the drawing, negative = hanging.
        public float fraction, compression = float.NaN, steer;
        Quaternion spin = Quaternion.identity;

        /// <summary>Name of the leg on a part, or null.</summary>
        internal static string Letter(string part) => part == "tank_L" ? "FL" : part == "tank_R" ? "FR" : part == "sponson_L" ? "RL" : part == "sponson_R" ? "RR" : null;
        static bool Classify(RigRow row, string leg, out Kind kind)
        {
            kind = Kind.Shock;
            if (Letter(row.owner) != leg) return false;
            if (row.control == "shock" + leg) return true;
            if (row.control == "steer" + leg[1]) { kind = Kind.Steer; return true; }
            if (row.control == "spinw") { kind = Kind.Spin; return true; }
            if (row.control == "aim" && row.name.StartsWith("MH47_Jack_", StringComparison.Ordinal)) { kind = Kind.Aimed; return true; }
            return false;
        }

        internal void Bind(Transform root, Dictionary<string, UnitPart> parts, string leg, Dictionary<string, Transform> made)
        {
            side = leg;
            var rows = Rig.Rows.Where(r => Classify(r, leg, out _)).ToArray();
            nodes = new Transform[rows.Length]; kinds = new int[rows.Length]; full = new float[rows.Length]; slides = new Vector3[rows.Length];
            travel = RigFrames.Row("gear_" + leg + "_unsprung").slide.y;
            if (travel < .05f) throw new InvalidOperationException("No shock travel on leg " + leg);
            var anchors = new List<Transform>();
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                Classify(row, leg, out var kind);
                // Rig rows list a carrier before the nodes it carries.
                var parent = string.IsNullOrEmpty(row.parent) ? parts[row.owner].transform : made[row.parent];
                var node = Rigging.Adopt(row.name, RigFrames.Build(root, parent, row.name));
                node.localRotation = Quaternion.identity;            // the art is drawn and bound at angle zero
                made.Add(row.name, node);
                nodes[i] = node; kinds[i] = (int)kind; full[i] = row.full; slides[i] = RigFrames.Slide(root, node, row.name);
                // What leaves with a broken leg: the sliding tube with the wheels, or the whole swivel head. The fixed cylinder and upper links stay.
                if (string.IsNullOrEmpty(row.parent) && (kind == Kind.Steer || kind == Kind.Shock && row.slide != Vector3.zero)) anchors.Add(node.parent);
            }
            roots = anchors.ToArray();
            if (roots.Length != 1) throw new InvalidOperationException("Leg " + leg + " has " + roots.Length + " tubes in the rig, 1 expected");
            Links(root, made);
        }

        void Links(Transform root, Dictionary<string, Transform> made)
        {
            var up = new List<Transform>(); var low = new List<Transform>(); var length = new List<float>();
            var aimUp = new List<Vector3>(); var aimLow = new List<Vector3>(); var normals = new List<Vector3>();
            var baseUp = new List<Quaternion>(); var baseLow = new List<Quaternion>();
            // The normal of the joint rides on the carrier of the first node.
            void Pair(string first, string second, float reach, bool needed)
            {
                if (!made.TryGetValue(first, out var u) || !made.TryGetValue(second, out var l))
                {
                    if (needed) Log.Error("gear art has no pair " + first + " / " + second);
                    return;
                }
                Vector3 from = u.parent.position, to = l.parent.position, line = (to - from).normalized;
                var normal = Vector3.Cross(line, -root.forward).normalized;
                Knee(from, to, reach, normal, out var knee, out var end);
                up.Add(u); low.Add(l); length.Add(reach);
                Vector3 aim = u.parent.InverseTransformDirection(knee - from).normalized, back = l.parent.InverseTransformDirection(end - to).normalized;
                aimUp.Add(aim); aimLow.Add(back);
                normals.Add(u.parent.InverseTransformDirection(normal));
                baseUp.Add(reach <= 0f ? Quaternion.identity : Quaternion.Inverse(Quaternion.LookRotation(aim, u.parent.InverseTransformDirection(normal))));
                baseLow.Add(reach <= 0f ? Quaternion.identity : Quaternion.Inverse(Quaternion.LookRotation(back, l.parent.InverseTransformDirection(normal))));
                for (int i = 0; i < nodes.Length; i++) if (nodes[i] == u || nodes[i] == l) kinds[i] = (int)Kind.Aimed;
            }
            Pair("MH47_Link_" + side + "0", "MH47_Link_" + side + "1", side[0] == 'F' ? ForeLinkArm : RearLinkArm, true);
            Pair("MH47_Jack_" + side + "0", "MH47_Jack_" + side + "1", 0f, side == "RR");        // only the right aft leg is steered by power
            uppers = up.ToArray(); lowers = low.ToArray(); arm = length.ToArray();
            upperAim = aimUp.ToArray(); lowerAim = aimLow.ToArray(); bend = normals.ToArray();
            upperBase = baseUp.ToArray(); lowerBase = baseLow.ToArray();
        }

        // Points that the upper and the lower member aim at. Without a length each one aims at the other's pin.
        static void Knee(Vector3 from, Vector3 to, float reach, Vector3 normal, out Vector3 upper, out Vector3 lower)
        {
            if (reach <= 0f) { upper = to; lower = from; return; }
            var d = to - from;
            float half = d.magnitude * .5f;
            upper = lower = from + d * .5f + Vector3.Cross(normal, d / (2f * half)).normalized * Mathf.Sqrt(Mathf.Max(reach * reach - half * half, 0f));
        }

        internal void Drive(LandingGear native, Transform nativeHinge, Transform nativeShock, Transform nativeWheel, float preload)
        {
            gear = native; hinge = nativeHinge; strut = native.transform; shock = nativeShock; wheel = nativeWheel;
            droop = preload;
            shockRest = strut.InverseTransformPoint(shock.position).y;
            // No pose here: the first LateUpdate writes it, after the art is bound.
        }

        void Awake() => gear.onGearBreak += Release;
        void OnDestroy() { if (gear) gear.onGearBreak -= Release; }

        // The game drops the native hinge as a loose body and deletes it after 20 s.
        void Release(LandingGear broken)
        {
            foreach (var anchor in roots) if (anchor) anchor.SetParent(hinge, true);
            enabled = false;
        }

        void LateUpdate()
        {
            if (!hinge || !shock || !wheel) { enabled = false; return; }
            float yaw = Mathf.DeltaAngle(0f, shock.localEulerAngles.y);
            // The drawn oleo ends at the stroke of its row: past that the tyre sinks into the ground instead of the tank.
            float dy = Mathf.Min(strut.InverseTransformPoint(shock.position).y - shockRest, travel);
            var turn = wheel.localRotation;
            // Written so that the first pass, with compression not yet a number, always poses.
            if (!(Mathf.Abs(dy - compression) < .0004f && Mathf.Abs(yaw - steer) < .02f)) Pose(dy, yaw);
            if (turn.Equals(spin)) return;
            spin = turn;
            for (int i = 0; i < nodes.Length; i++) if (kinds[i] == (int)Kind.Spin) nodes[i].localRotation = turn;
        }

        void Pose(float dy, float yaw)
        {
            compression = dy; steer = yaw;
            float stroke = dy / travel;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (kinds[i] == (int)Kind.Shock)
                {
                    nodes[i].localRotation = Quaternion.Euler(full[i] * stroke, 0f, 0f);
                    nodes[i].localPosition = slides[i] * stroke;
                }
                else if (kinds[i] == (int)Kind.Steer) nodes[i].localRotation = Quaternion.Euler(yaw, 0f, 0f);
            }
            for (int i = 0; i < uppers.Length; i++)
            {
                Transform top = uppers[i].parent, bottom = lowers[i].parent;
                Vector3 from = top.position, to = bottom.position;
                Knee(from, to, arm[i], top.TransformDirection(bend[i]), out var knee, out var end);
                Vector3 aim = top.InverseTransformDirection(knee - from), back = bottom.InverseTransformDirection(end - to);
                if (arm[i] <= 0f)
                {
                    uppers[i].localRotation = Quaternion.FromToRotation(upperAim[i], aim);
                    lowers[i].localRotation = Quaternion.FromToRotation(lowerAim[i], back);
                    continue;
                }
                // Both links of a joint keep one common pin direction.
                var normal = Vector3.ProjectOnPlane(top.TransformDirection(bend[i]), to - from);
                uppers[i].localRotation = Quaternion.LookRotation(aim, top.InverseTransformDirection(normal)) * upperBase[i];
                lowers[i].localRotation = Quaternion.LookRotation(back, bottom.InverseTransformDirection(normal)) * lowerBase[i];
            }
        }
    }
}
