using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace YF23
{
    // Moves the drawn nodes of one landing gear leg. Time, state and load come from the native
    // LandingGear: its fold angle (FoldSeconds) and its door phase (DoorSeconds) join into one
    // fraction u, 0 down and locked .. 1 up and locked, which runs evenly in both directions.
    // Every door, leg, lever and shock position is a function of u, so pauses, snaps to lock
    // and remote clients can never separate a wheel from its door.
    public sealed class GearLeg : MonoBehaviour
    {
        internal const float FoldSeconds = 5f, DoorSeconds = 1f;     // 6 s from lock to lock
        // Sequence in u. QA/check_legs.py reads these literals and sweeps the wheels past the doors.
        const float LegStart = .125f, LegEnd = .860f;                // then the leg
        const float DoorShut0 = .860f, DoorShut1 = .985f;            // last, the doors close over it
        // The shock value goes to 0 before the leg moves far: the nose oleo is drawn in to its static length. On the main legs the
        // lever's carrier YF23_Swing_ turns the same way at the same time, so a hanging lever stays hanging and is stowed like that.
        const float Shorten0 = .020f, Shorten1 = .220f;

        // Arms of the two-link joints (stay and brace, metres) and the side of the main knee (Unity axes): undercarriage_rig.py KNEES.
        const float NoseStayArm = .5050f, NoseBraceArm = .5050f, NoseLinkArm = .2100f, MainStayArm = .6300f, MainBraceArm = .3600f;
        const float MainKneeUp = .8f, MainKneeAhead = 1f;
        // Trailing lever of the main legs: wheel travel from the drawing to full compression, length pivot to axle (m), angle below level as drawn.
        const float MainStroke = .1800f, LeverArm = .5084f, LeverRest = 39.012f;

        enum Kind { Fold, Shock, Spin, Door, Swing, Steer, Aimed }
        public LandingGear gear;
        Aircraft aircraft;                                           // taken before the game separates the parts
        public Transform hinge, clock, strut, shock, wheel;          // native drivers
        public Transform[] nodes, roots, uppers, lowers;
        public int[] kinds;
        public float[] full, rest, upperArm, lowerArm;
        public Vector3[] slides, upperAim, lowerAim, bend;
        public Quaternion[] upperBase, lowerBase;                    // undo the drawn attitude of a two-link joint
        public string side;                                          // F, L, R
        public bool lever;                                           // the shock row turns (main legs) instead of sliding
        public float foldDegrees, shockRest, travel, droop;          // droop = how far the unloaded wheel hangs below the drawing
        public float fraction = -1f, compression, steer;             // read by displays and tests
        Quaternion spin = Quaternion.identity;
        Interior interior;                                           // the well and the leg are drawn only while they can be seen

        static float Ease(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        internal static float LegCurve(float u) => Ease(LegStart, LegEnd, u);
        internal static float DoorCurve(float u) => 1f - Ease(DoorShut0, DoorShut1, u);
        internal static float FreeCurve(float u) => 1f - Ease(Shorten0, Shorten1, u);
        // Share of the lever's row (degrees at full compression) for a wheel travel of dy metres above the drawing.
        internal static float LeverCurve(float dy) => LeverAngle(dy) / LeverAngle(MainStroke);
        static float LeverAngle(float dy) =>
            LeverRest - Mathf.Asin(Mathf.Clamp(Mathf.Sin(LeverRest * Mathf.Deg2Rad) - dy / LeverArm, -1f, 1f)) * Mathf.Rad2Deg;

        // Leg of a rig row: the part that owns it, or the last letter of a door on the centre body.
        internal static string Side(RigRow row) => row.owner == "cockpit" ? "F" : row.owner == "gearbay_L" ? "L" : row.owner == "gearbay_R" ? "R" :
            row.name.EndsWith("_L", StringComparison.Ordinal) ? "L" : row.name.EndsWith("_R", StringComparison.Ordinal) ? "R" : null;
        static bool Classify(RigRow row, out Kind kind)
        {
            kind = Kind.Fold;
            if (row.name.IndexOf('_') < 0) return false;             // the cockpit levers follow the same controls
            switch (row.control)
            {
                case "gearup":                                       // the leg and, on the main legs, the carrier of the lever
                    if (row.name.StartsWith("YF23_Swing_", StringComparison.Ordinal)) kind = Kind.Swing;
                    return true;
                case "shock": kind = Kind.Shock; return true;
                case "spinw": kind = Kind.Spin; return true;
                case "steer": kind = Kind.Steer; return true;
                case "geardoor": kind = Kind.Door; return true;      // open as long as the gear is not locked up
                default: return false;
            }
        }

        internal void Bind(Transform root, Dictionary<string, UnitPart> parts, string which, Dictionary<string, Transform> made)
        {
            side = which;
            var rows = Rig.Rows.Where(r => Classify(r, out _) && Side(r) == side).ToArray();
            nodes = new Transform[rows.Length]; kinds = new int[rows.Length];
            full = new float[rows.Length]; rest = new float[rows.Length]; slides = new Vector3[rows.Length];
            var oleo = RigFrames.Row("gear_" + side + "_unsprung");
            lever = oleo.full != 0f;
            travel = lever ? MainStroke : oleo.slide.y;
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
            void Pair(string first, string second, float upperLink, float lowerLink, Vector3 towards)
            {
                if (!made.TryGetValue(first, out var u) || !made.TryGetValue(second, out var l)) { Missing(first, second); return; }
                Vector3 from = u.parent.position, to = l.parent.position, line = (to - from).normalized;
                var normal = Vector3.Cross(line, root.TransformDirection(towards)).normalized;
                Knee(from, to, upperLink, lowerLink, normal, out var knee, out var end);
                up.Add(u); low.Add(l); a.Add(upperLink); b.Add(lowerLink);
                Vector3 aim = u.parent.InverseTransformDirection(knee - from).normalized, back = l.parent.InverseTransformDirection(end - to).normalized;
                aimUp.Add(aim); aimLow.Add(back);
                normals.Add(u.parent.InverseTransformDirection(normal));
                baseUp.Add(upperLink <= 0f ? Quaternion.identity : Quaternion.Inverse(Quaternion.LookRotation(aim, u.parent.InverseTransformDirection(normal))));
                baseLow.Add(upperLink <= 0f ? Quaternion.identity : Quaternion.Inverse(Quaternion.LookRotation(back, l.parent.InverseTransformDirection(normal))));
                for (int i = 0; i < nodes.Length; i++) if (nodes[i] == u || nodes[i] == l) kinds[i] = (int)Kind.Aimed;
            }
            // Rams: housing and rod point at each other.
            void Ram(string name) => Pair(name + "0", name + "1", 0f, 0f, Vector3.right);
            if (nose)
            {
                Pair("YF23_Stay_F", "YF23_Brace_F", NoseStayArm, NoseBraceArm, Vector3.back);
                Pair("YF23_Link_F0", "YF23_Link_F1", NoseLinkArm, NoseLinkArm, Vector3.forward);
                Ram("YF23_Jack_F");
                Ram("YF23_DoorJack_F");
                Ram("YF23_DoorJack_A");
            }
            else
            {
                Pair("YF23_Stay_" + side, "YF23_Brace_" + side, MainStayArm, MainBraceArm, new Vector3(0f, MainKneeUp, MainKneeAhead));
                Ram("YF23_Jack_" + side);
                Ram("YF23_Shock_" + side);
                Ram("YF23_DoorJack_" + side);
            }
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
        void Stop() { if (interior) interior.Shut(Interior.Leg(side), false); enabled = false; }

        void LateUpdate()
        {
            if (!hinge || !clock || !shock || !wheel) { Stop(); return; }
            float folded = Mathf.Clamp01(Quaternion.Angle(Quaternion.identity, hinge.localRotation) / foldDegrees);
            float open = Mathf.Clamp01(Mathf.DeltaAngle(0f, clock.localEulerAngles.z) / 90f);
            float u = (folded * FoldSeconds + (1f - open) * DoorSeconds) / (FoldSeconds + DoorSeconds);
            if (u > .9995f) u = 1f; else if (u < .0005f) u = 0f;
            if (interior) interior.Shut(Interior.Leg(side), u == 1f);    // seen again before the first door moves, hidden once the last one is shut
            if (u == 1f && fraction == 1f) return;
            float free = FreeCurve(u);
            float yaw = Mathf.DeltaAngle(0f, shock.localEulerAngles.y) * free;
            // The drawn oleo ends at the stroke of its row: past that the tyre sinks into the ground instead of the bay.
            float dy = Mathf.Min((strut.InverseTransformPoint(shock.position).y - shockRest) * free, travel);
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
            float leg = LegCurve(u), door = DoorCurve(u), swing = 1f - FreeCurve(u), stroke = lever ? LeverCurve(dy) : dy / travel;
            for (int i = 0; i < nodes.Length; i++)
            {
                float k = leg;
                switch ((Kind)kinds[i])
                {
                    case Kind.Spin:
                    case Kind.Aimed: continue;
                    case Kind.Shock: k = stroke; break;
                    case Kind.Door: k = door; break;
                    case Kind.Swing: k = swing; break;
                    case Kind.Steer: k = full[i] == 0f ? 0f : yaw / full[i]; break;
                }
                nodes[i].localRotation = Quaternion.Euler(rest[i] + full[i] * k, 0f, 0f);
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
