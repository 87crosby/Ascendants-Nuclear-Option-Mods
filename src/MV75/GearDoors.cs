using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MV75
{
    // Moves the drawn nodes of one landing gear leg. Time, state and load come from the native
    // LandingGear: its fold angle (FoldSeconds) and its door phase (DoorSeconds) join into one
    // fraction u, 0 down and locked .. 1 up and locked, which runs evenly in both directions.
    // Every door, leg, stage and shock position is a function of u, so pauses, snaps to lock
    // and remote clients can never separate a wheel from its door. The native angle is only a clock.
    // Main leg: sleeve, stage and oleo cylinder lean together by the angle of their row and slide out along the leaning strut
    // axis, none, half and all of the way. The row gives the place at 1; on the way there position = turn(k) * strut axis * k,
    // which keeps the tubes inside each other.
    public sealed class GearLeg : MonoBehaviour
    {
        internal const float FoldSeconds = 5f, DoorSeconds = 1f;     // 6 s from lock to lock
        internal const float FoldDegrees = 9f;                       // of the native hinge, see Bogie.cs
        // Sequence in u. QA/ground_check.py --sweep reads these literals and moves the legs past wells and doors.
        const float WellOpen0 = .005f, WellOpen1 = .125f;            // doors that close again: open first
        const float LegStart = .125f, LegEnd = .860f;                // then the leg
        const float DoorShut0 = .860f, DoorShut1 = .985f;            // last, all doors close over it
        // The shock is drawn in to its static length before the leg moves far: the wells have no room for a hanging leg.
        const float Shorten0 = .020f, Shorten1 = .220f;

        // Arms of the two-link joints: undercarriage_rig.py KNEES. Their knee sides, in Unity axes, stand in Links().
        const float TailBraceArm = .530f, TailLinkArm = .190f, MainBraceArm = .410f, MainLinkArm = .180f;

        enum Kind { Fold, Shock, Spin, Door, Well, Steer, Aimed }
        public LandingGear gear;
        public string side;                                          // L, R, or F for the tail leg
        Aircraft aircraft;                                           // taken before the game separates the parts
        public Transform hinge, clock, strut, shock, wheel;          // native drivers
        public Transform[] nodes, roots, uppers, lowers;
        public int[] kinds;
        public float[] full, rest, upperArm, lowerArm;
        public Vector3[] slides, axes, upperAim, lowerAim, bend;     // axes = slide of a folding node seen from the turned node
        public Quaternion[] upperBase, lowerBase;                    // undo the drawn attitude of a two-link joint
        public float shockRest, travel, droop;          // droop = how far the unloaded wheel hangs below the drawing
        public float fraction = -1f, compression, steer;             // read by displays and tests
        Quaternion spin = Quaternion.identity;

        static float Ease(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        internal static float LegCurve(float u) => Ease(LegStart, LegEnd, u);
        internal static float DoorCurve(float u) => 1f - Ease(DoorShut0, DoorShut1, u);
        internal static float WellCurve(float u) => Ease(WellOpen0, WellOpen1, u) * (1f - Ease(DoorShut0, DoorShut1, u));

        /// <summary>Letter of the leg on a part, or null.</summary>
        internal static string Letter(string part) => part == "tail" ? "F" : part == "sponson_L" ? "L" : part == "sponson_R" ? "R" : null;
        internal static string Side(RigRow row) => Letter(row.owner);
        static bool Classify(RigRow row, out Kind kind)
        {
            kind = Kind.Fold;
            if (row.name.IndexOf('_') < 0) return false;             // the cockpit levers follow the same controls
            switch (row.control)
            {
                case "gearup": return true;                          // the leg, on the main legs in three stages
                case "shock": kind = Kind.Shock; return true;
                case "spinw": kind = Kind.Spin; return true;
                case "steer": kind = Kind.Steer; return true;
                case "geardoor": kind = Kind.Door; return true;      // open as long as the gear is not locked up
                case "welldoor": kind = Kind.Well; return true;      // open only while the leg travels
                default: return false;
            }
        }

        internal void Bind(Transform root, Dictionary<string, UnitPart> parts, string letter, Dictionary<string, Transform> made)
        {
            side = letter;
            var rows = Rig.Rows.Where(r => Classify(r, out _) && Side(r) == side).ToArray();
            nodes = new Transform[rows.Length]; kinds = new int[rows.Length];
            full = new float[rows.Length]; rest = new float[rows.Length]; slides = new Vector3[rows.Length]; axes = new Vector3[rows.Length];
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
                axes[i] = Quaternion.Euler(-row.full, 0f, 0f) * slides[i];
                // The tubes leave with the leg when it breaks. Doors, the upper brace link and the jack housings stay on the airframe.
                if (string.IsNullOrEmpty(row.parent) && kind == Kind.Fold && Tube(row.name)) anchors.Add(node.parent);
            }
            roots = anchors.ToArray();
            if (roots.Length != (side == "F" ? 1 : 3)) throw new InvalidOperationException("Leg " + side + " has " + roots.Length + " tubes in the rig");
            // The piston slides along the strut, not straight up; its vertical part stays the travel of the row.
            int tube = Array.FindIndex(rows, w => w.name == "gear_" + side + "_sprung"), piston = Array.FindIndex(rows, w => w.name == "gear_" + side + "_unsprung");
            if (slides[tube] != Vector3.zero)
            {
                var strut = root.InverseTransformDirection(nodes[tube].parent.TransformDirection(axes[tube]));
                slides[piston] = nodes[piston].parent.InverseTransformDirection(root.TransformDirection(strut * (travel / strut.y)));
            }
            Links(root, made);
        }

        static bool Tube(string name) => name.StartsWith("gear_", StringComparison.Ordinal) || name.StartsWith("MV75_Sleeve_", StringComparison.Ordinal) || name.StartsWith("MV75_Stage_", StringComparison.Ordinal);

        void Links(Transform root, Dictionary<string, Transform> made)
        {
            var up = new List<Transform>(); var low = new List<Transform>();
            var a = new List<float>(); var b = new List<float>();
            var aimUp = new List<Vector3>(); var aimLow = new List<Vector3>(); var normals = new List<Vector3>();
            var baseUp = new List<Quaternion>(); var baseLow = new List<Quaternion>();
            bool tail = side == "F";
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
            // Knees: brace of the main leg forward and down, of the tail leg forward; torque links behind the strut.
            Pair("MV75_Stay_" + side, "MV75_Brace_" + side, tail ? TailBraceArm : MainBraceArm, tail ? new Vector3(0f, -.35f, 1f) : new Vector3(0f, -1f, .9f));
            // Jacks: housing on the airframe, rod on the leg.
            Pair("MV75_Jack_" + side + "0", "MV75_Jack_" + side + "1", 0f, Vector3.back);
            Pair("MV75_Link_" + side + "0", "MV75_Link_" + side + "1", tail ? TailLinkArm : MainLinkArm, Vector3.back);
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

        internal void Drive(LandingGear native, Transform nativeHinge, Transform nativeClock, Transform nativeShock, Transform nativeWheel, float preload)
        {
            gear = native; hinge = nativeHinge; clock = nativeClock; strut = native.transform; shock = nativeShock; wheel = nativeWheel;
            droop = preload;
            shockRest = strut.InverseTransformPoint(shock.position).y;
            // No pose here: the first LateUpdate writes it (fraction -1), after the art is bound.
        }

        void Awake()
        {
            gear.onGearBreak += Release;
            aircraft = gear.GetComponentInParent<Aircraft>(true);
        }
        void OnDestroy() { if (gear) gear.onGearBreak -= Release; }

        // The game drops the native hinge as a loose body and deletes it after 20 s.
        void Release(LandingGear broken)
        {
            foreach (var anchor in roots) if (anchor) anchor.SetParent(hinge, true);
            enabled = false;
        }

        void LateUpdate()
        {
            if (!hinge || !clock || !shock || !wheel) { enabled = false; return; }
            float folded = Mathf.Clamp01(2f * Mathf.Asin(Mathf.Min(Mathf.Abs(hinge.localRotation.x), 1f)) * Mathf.Rad2Deg / FoldDegrees);
            float open = Mathf.Clamp01(Mathf.DeltaAngle(0f, clock.localEulerAngles.z) / 90f);
            float u = (folded * FoldSeconds + (1f - open) * DoorSeconds) / (FoldSeconds + DoorSeconds);
            if (u > .9995f) u = 1f; else if (u < .0005f) u = 0f;
            if (u == 1f && fraction == 1f) return;
            float free = 1f - Ease(Shorten0, Shorten1, u);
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
            float leg = LegCurve(u), door = DoorCurve(u), well = WellCurve(u), stroke = dy / travel;
            for (int i = 0; i < nodes.Length; i++)
            {
                float k = leg;
                switch ((Kind)kinds[i])
                {
                    case Kind.Spin:
                    case Kind.Aimed: continue;
                    case Kind.Shock: k = stroke; break;
                    case Kind.Door: k = door; break;
                    case Kind.Well: k = well; break;
                    case Kind.Steer: k = full[i] == 0f ? 0f : yaw / full[i]; break;
                }
                nodes[i].localRotation = Quaternion.Euler(rest[i] + full[i] * k, 0f, 0f);
                nodes[i].localPosition = (Kind)kinds[i] == Kind.Fold ? nodes[i].localRotation * axes[i] * k : slides[i] * k;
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
