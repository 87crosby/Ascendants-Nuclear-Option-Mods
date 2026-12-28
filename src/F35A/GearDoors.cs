using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace F35A
{
    // Moves the drawn nodes of one landing gear leg. Time, state and load come from the native
    // LandingGear: its fold angle (FoldSeconds) and its door phase (DoorSeconds) join into one
    // fraction u, 0 down and locked .. 1 up and locked, which runs evenly in both directions.
    // Every door, leg, twist and shock position is a function of u, so pauses, snaps to lock
    // and remote clients can never separate a wheel from its door.
    public sealed class GearLeg : MonoBehaviour
    {
        internal const float FoldSeconds = 5f, DoorSeconds = 1f;     // 6 s from lock to lock
        // Sequence in u. QA/rotors.py reads these literals and sweeps the wheels past the doors.
        const float WellOpen0 = .005f, WellOpen1 = .125f;            // doors that close again: open first
        const float LegStart = .125f, LegEnd = .860f;                // then the leg
        const float DoorShut0 = .860f, DoorShut1 = .985f;            // last, all doors close over it
        // Main shock: drawn in to its static length before the leg moves far. The nose shock fades with the leg instead,
        // while row F35A_Extend_F lengthens the leg: a hanging nose leg keeps its length and is stowed fully extended.
        const float Shorten0 = .020f, Shorten1 = .220f;

        // Arms of the two-link joints and the side of the main torque links (right leg, Unity axes): undercarriage_rig.py KNEES.
        const float NoseBraceArm = .444f, NoseLinkArm = .265f, MainBraceArm = .466f, MainLinkArm = .272f, MainLinkOut = .12f;

        enum Kind { Fold, Shock, Spin, Door, Well, Steer, Aimed }
        public LandingGear gear;
        Aircraft aircraft;                                           // taken before the game separates the parts
        public Transform hinge, clock, strut, shock, wheel;          // native drivers
        public Transform[] nodes, roots, uppers, lowers;
        public int[] kinds;
        public float[] full, rest, upperArm, lowerArm;
        public Vector3[] slides, upperAim, lowerAim, bend;
        public Quaternion[] upperBase, lowerBase;                    // undo the drawn attitude of a two-link joint
        public int gate;                                             // of Interior: the leg is drawn only while it can be seen
        public bool steerRow;                                        // the rig has its own steering node
        public float foldDegrees, shockRest, travel, droop;          // droop = how far the unloaded wheel hangs below the drawing
        public float fraction = -1f, compression, steer;             // read by displays and tests
        Quaternion spin = Quaternion.identity;
        Interior interior;

        static float Ease(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        internal static float LegCurve(float u) => Ease(LegStart, LegEnd, u);
        internal static float DoorCurve(float u) => 1f - Ease(DoorShut0, DoorShut1, u);
        internal static float WellCurve(float u) => Ease(WellOpen0, WellOpen1, u) * (1f - Ease(DoorShut0, DoorShut1, u));

        // Leg of a rig row: the part that owns it, or the last letter of a door on the centre body.
        internal static string Side(RigRow row) => row.owner == "belly_F" ? "F" : row.owner == "gearbay_L" ? "L" : row.owner == "gearbay_R" ? "R" :
            row.name.EndsWith("_L", StringComparison.Ordinal) ? "L" : row.name.EndsWith("_R", StringComparison.Ordinal) ? "R" : null;
        static bool Classify(RigRow row, out Kind kind)
        {
            kind = Kind.Fold;
            if (row.name.IndexOf('_') < 0) return false;             // the cockpit levers follow the same controls
            switch (row.control)
            {
                case "gearup": return true;                          // the leg and, on the main legs, its twist node
                case "shock": kind = Kind.Shock; return true;
                case "spinw": kind = Kind.Spin; return true;
                case "steer": kind = Kind.Steer; return true;
                case "geardoor": kind = Kind.Door; return true;      // open as long as the gear is not locked up
                case "welldoor": kind = Kind.Well; return true;      // open only while the leg travels
                default: return false;
            }
        }

        internal void Bind(Transform root, Dictionary<string, UnitPart> parts, string side, Dictionary<string, Transform> made)
        {
            gate = Interior.Leg(side);
            var rows = Rig.Rows.Where(r => Classify(r, out _) && Side(r) == side).ToArray();
            nodes = new Transform[rows.Length]; kinds = new int[rows.Length];
            full = new float[rows.Length]; rest = new float[rows.Length]; slides = new Vector3[rows.Length];
            steerRow = rows.Any(r => r.control == "steer");
            travel = RigFrames.Row("gear_" + side + "_unsprung").slide.y;
            if (travel < .05f) throw new InvalidOperationException("No shock travel on leg " + side);
            var anchors = new List<Transform>();
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                Classify(row, out var kind);
                // Rig rows list a carrier before the nodes it carries.
                var parent = string.IsNullOrEmpty(row.parent) ? parts[row.owner].transform : made[row.parent];
                // Adopt: the donor has transforms of the same names, and the art must land on these.
                var node = Rigging.Adopt(row.name, RigFrames.Build(root, parent, row.name));
                // The art is drawn and bound at angle zero; the rest angle belongs to the pose.
                node.localRotation = Quaternion.identity;
                made.Add(row.name, node);
                nodes[i] = node; kinds[i] = (int)kind; full[i] = row.full; rest[i] = row.rest;
                slides[i] = RigFrames.Slide(root, node, row.name);
                // These leave with the leg when it breaks. Hinged doors stay on the airframe.
                if (string.IsNullOrEmpty(row.parent) && kind == Kind.Fold) anchors.Add(node.parent);
            }
            roots = anchors.ToArray();
            if (roots.Length == 0) throw new InvalidOperationException("Incomplete gear rows on leg " + side);
            Links(root, side, made);
        }

        void Links(Transform root, string side, Dictionary<string, Transform> made)
        {
            var up = new List<Transform>(); var low = new List<Transform>();
            var a = new List<float>(); var b = new List<float>();
            var aimUp = new List<Vector3>(); var aimLow = new List<Vector3>(); var normals = new List<Vector3>();
            var baseUp = new List<Quaternion>(); var baseLow = new List<Quaternion>();
            bool nose = side == "F";
            // The normal of the joint rides on the carrier of the first node.
            void Pair(string first, string second, float arm, Vector3 towards)
            {
                if (!made.TryGetValue(first, out var u) || !made.TryGetValue(second, out var l)) { Missing(first, second); return; }
                Vector3 from = u.parent.position, to = l.parent.position, line = (to - from).normalized;
                var normal = Vector3.Cross(line, root.TransformDirection(towards)).normalized;
                Knee(from, to, arm, arm, normal, out var knee, out var end);
                up.Add(u); low.Add(l); a.Add(arm); b.Add(arm);
                Vector3 aim = u.parent.InverseTransformDirection(knee - from).normalized, back = l.parent.InverseTransformDirection(end - to).normalized;
                aimUp.Add(aim); aimLow.Add(back);
                normals.Add(u.parent.InverseTransformDirection(normal));
                baseUp.Add(arm <= 0f ? Quaternion.identity : Quaternion.Inverse(Quaternion.LookRotation(aim, u.parent.InverseTransformDirection(normal))));
                baseLow.Add(arm <= 0f ? Quaternion.identity : Quaternion.Inverse(Quaternion.LookRotation(back, l.parent.InverseTransformDirection(normal))));
                for (int i = 0; i < nodes.Length; i++) if (nodes[i] == u || nodes[i] == l) kinds[i] = (int)Kind.Aimed;
            }
            float outward = side == "L" ? -1f : 1f;
            if (nose) Pair("F35A_Stay_F", "F35A_Brace_F", NoseBraceArm, Vector3.back);
            else Pair("F35A_Brace_" + side, "F35A_Stay_" + side, MainBraceArm, new Vector3(outward, 0f, 0f));
            // Retraction jacks: housing on the airframe, rod on the leg.
            Pair("F35A_Jack_" + side + "0", "F35A_Jack_" + side + "1", 0f, Vector3.back);
            Pair("F35A_Link_" + side + "0", "F35A_Link_" + side + "1", nose ? NoseLinkArm : MainLinkArm, nose ? Vector3.back : new Vector3(outward * MainLinkOut, 0f, -1f));
            uppers = up.ToArray(); lowers = low.ToArray(); upperArm = a.ToArray(); lowerArm = b.ToArray();
            upperAim = aimUp.ToArray(); lowerAim = aimLow.ToArray(); bend = normals.ToArray();
            upperBase = baseUp.ToArray(); lowerBase = baseLow.ToArray();
        }

        static readonly HashSet<string> missing = new HashSet<string>();
        static void Missing(string first, string second)
        {
            if (missing.Add(first)) Log.Warn("Gear art has no pair " + first + " / " + second);
        }

        // Points that the upper and the lower member aim at. Without lengths each one aims at the other's pin.
        static void Knee(Vector3 from, Vector3 to, float a, float b, Vector3 normal, out Vector3 upper, out Vector3 lower)
        {
            if (a <= 0f) { upper = to; lower = from; return; }
            var d = to - from;
            float length = d.magnitude;
            var line = d / length;
            float along = (length * length + a * a - b * b) / (2f * length);
            float high = Mathf.Sqrt(Mathf.Max(a * a - along * along, 0f));
            upper = lower = from + line * along + Vector3.Cross(normal, line).normalized * high;
        }

        internal void Drive(LandingGear native, Transform nativeHinge, Transform nativeClock, Transform nativeShock, Transform nativeWheel, float degrees, float preload)
        {
            gear = native; hinge = nativeHinge; clock = nativeClock; strut = native.transform; shock = nativeShock; wheel = nativeWheel;
            foldDegrees = degrees; droop = preload;
            shockRest = strut.InverseTransformPoint(shock.position).y;
            // No pose here: the first LateUpdate writes it (fraction -1), after the art is bound.
        }

        void Awake()
        {
            gear.onGearBreak += Release;
            aircraft = gear.GetComponentInParent<Aircraft>(true);
            if (aircraft) interior = aircraft.GetComponent<Interior>();
        }
        void OnDestroy() { if (gear) gear.onGearBreak -= Release; }

        // The game drops the native hinge as a loose body and deletes it after 20 s.
        void Release(LandingGear broken)
        {
            foreach (var anchor in roots) if (anchor) anchor.SetParent(hinge, true);
            Stop();
        }
        void Stop() { if (interior) interior.Shut(gate, false); enabled = false; }

        void LateUpdate()
        {
            if (!hinge || !clock || !shock || !wheel) { Stop(); return; }
            float folded = Mathf.Clamp01(Quaternion.Angle(Quaternion.identity, hinge.localRotation) / foldDegrees);
            float open = Mathf.Clamp01(Mathf.DeltaAngle(0f, clock.localEulerAngles.z) / 90f);
            float u = (folded * FoldSeconds + (1f - open) * DoorSeconds) / (FoldSeconds + DoorSeconds);
            if (u > .9995f) u = 1f; else if (u < .0005f) u = 0f;
            if (interior) interior.Shut(gate, u == 1f);      // seen again before the first door moves, hidden once the last one is shut
            if (u == 1f && fraction == 1f) return;
            float free = 1f - Ease(Shorten0, Shorten1, u);
            float yaw = Mathf.DeltaAngle(0f, shock.localEulerAngles.y) * free;
            // The drawn oleo ends at the stroke of its row: past that the tyre sinks into the ground instead of the bay.
            float dy = Mathf.Min((strut.InverseTransformPoint(shock.position).y - shockRest) * (steerRow ? 1f - LegCurve(u) : free), travel);
            var turn = wheel.localRotation;
            if (u == fraction && Mathf.Abs(dy - compression) < .0004f && Mathf.Abs(yaw - steer) < .02f)
            {
                if (!turn.Equals(spin)) Roll(turn);
                return;
            }
            Pose(u, dy, yaw);
            Roll(turn);
        }

        void Roll(Quaternion turn)
        {
            spin = turn;
            for (int i = 0; i < nodes.Length; i++) if (kinds[i] == (int)Kind.Spin) nodes[i].localRotation = turn;
        }

        void Pose(float u, float dy, float yaw)
        {
            fraction = u; compression = dy; steer = yaw;
            float leg = LegCurve(u), door = DoorCurve(u), well = WellCurve(u), stroke = dy / travel;
            for (int i = 0; i < nodes.Length; i++)
            {
                float k = leg, extra = 0f;
                switch ((Kind)kinds[i])
                {
                    case Kind.Spin:
                    case Kind.Aimed: continue;
                    case Kind.Shock: k = stroke; if (!steerRow) extra = yaw; break;
                    case Kind.Door: k = door; break;
                    case Kind.Well: k = well; break;
                    case Kind.Steer: k = full[i] == 0f ? 0f : yaw / full[i]; break;
                }
                nodes[i].localRotation = Quaternion.Euler(rest[i] + full[i] * k + extra, 0f, 0f);
                nodes[i].localPosition = slides[i] * k;
            }
            for (int i = 0; i < uppers.Length; i++)
            {
                Transform top = uppers[i].parent, bottom = lowers[i].parent;
                Vector3 from = top.position, to = bottom.position;
                Knee(from, to, upperArm[i], lowerArm[i], top.TransformDirection(bend[i]), out var knee, out var end);
                Vector3 aim = top.InverseTransformDirection(knee - from), back = bottom.InverseTransformDirection(end - to);
                if (upperArm[i] <= 0f)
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
