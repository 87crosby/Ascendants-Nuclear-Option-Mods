using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KC46
{
    // Moves the drawn nodes of one landing gear leg. Time, state and load come from the native
    // LandingGear: its fold angle (FoldSeconds) and its door phase (DoorSeconds) join into one
    // fraction u, 0 down and locked .. 1 up and locked, which runs evenly in both directions.
    // Every door, leg, truck and shock position is a function of u, so pauses, snaps to lock
    // and remote clients can never separate a wheel from its door.
    public sealed class GearLeg : MonoBehaviour
    {
        internal const float FoldSeconds = 8f, DoorSeconds = 1f;     // 9 s from lock to lock
        // Sequence in u. QA/rotors.py reads these literals and moves the wheels past the doors.
        const float WellOpen0 = .005f, WellOpen1 = .125f;            // doors that close again: open first
        const float LegStart = .125f, LegEnd = .860f;                // then the leg
        const float DoorShut0 = .860f, DoorShut1 = .985f;            // last, all doors close over it
        const float Shorten0 = .020f, Shorten1 = .220f;              // hanging shock drawn in to its static length
        // The main oleo lengthens between these leg fractions: the tyres pass the belly with it fully out. Same numbers as
        // SHRINK_FROM and EXTEND_BY in Source/Art/undercarriage_rig.py; QA/rotors.py reads them.
        const float ShrinkFrom = 0f, ExtendBy = .25f;
        // Limits of the DRAWN compression, metres above the static drawing. Past them the wheels sink into the
        // runway for a moment. The drawn oleos have .25 m (M_TRAVEL, N_TRAVEL of undercarriage_rig.py), and nothing hangs over
        // the wheels, so the pitch of the bogie takes nothing off. The native leg is not limited by this.
        const float MainStroke = .250f, MainStrokeLevel = .250f, MainStrokePerDegree = 0f, NoseStroke = .250f;
        // Half the distance between the axles. While the bogie does not lie flat on the runway its lower tyre stands this
        // far times the sine of the difference under the native contact point, so the drawn truck is lifted by as much.
        const float BogieHalf = .710f, BogieLift = 18f;              // metres, degrees at most
        const float LiftHigh = 5f, LiftLow = 1f;                     // metres above the runway
        const float Hang = -4f, TiltMin = -5f, TiltMax = 14f;        // bogie degrees: airborne trim, ground limits

        // Drag braces and torque links: two nodes that point at each other, or at a common knee when the
        // arms have a length. Arms and bend as in Source/Art/undercarriage_rig.py (AIM, KNEES).
        const float NoseStayArm = 1.1019f, NoseBraceArm = .7331f, NoseLinkArm = .34f, NoseLinkLower = .43f, MainLinkArm = .665f;
        const float SideStayArm = 1.3213f, SideBraceArm = .9503f, DragUpperArm = 1.3299f, DragLowerArm = .9582f;
        const float LockUpperArm = .2687f, LockLowerArm = .5580f;

        enum Kind { Fold, Shrink, Truck, Shock, Spin, Door, Well, Steer, Aimed }
        public LandingGear gear;
        Aircraft aircraft;                                           // taken before the game separates the parts
        public Transform hinge, clock, strut, shock, wheel;          // native drivers
        public Transform[] nodes, roots, uppers, lowers;
        public int[] kinds;
        public float[] full, rest, upperArm, lowerArm;
        public Vector3[] slides, upperAim, lowerAim, bend;           // bend = side to which a knee stands, frame of the carrier of the upper pin
        public Vector3 lateral = Vector3.right;                      // aircraft right in the frame of the truck node
        public bool steerRow;                                        // the rig has its own steering node
        public float foldDegrees, shockRest, travel, droop;          // droop = how far the unloaded wheel hangs below the drawing
        public float fraction = -1f, compression, steer, tilt;       // read by displays and tests
        Quaternion spin = Quaternion.identity;

        static float Ease(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        internal static float LegCurve(float u) => Ease(LegStart, LegEnd, u);
        internal static float ShrinkCurve(float leg) => Mathf.InverseLerp(ShrinkFrom, ExtendBy, leg);
        internal static float DoorCurve(float u) => 1f - Ease(DoorShut0, DoorShut1, u);
        internal static float WellCurve(float u) => Ease(WellOpen0, WellOpen1, u) * (1f - Ease(DoorShut0, DoorShut1, u));

        // Leg of a rig row: the part that owns it, or the last letter of a door on the centre body.
        internal static string Side(RigRow row) => row.owner == "cockpit" ? "F" : row.owner == "gearbay_L" ? "L" : row.owner == "gearbay_R" ? "R" :
            row.name.EndsWith("_L", StringComparison.Ordinal) ? "L" : row.name.EndsWith("_R", StringComparison.Ordinal) ? "R" : null;
        static bool Classify(RigRow row, out Kind kind)
        {
            kind = Kind.Fold;
            if (row.name.IndexOf('_') < 0) return false;             // the cockpit levers follow the same controls
            switch (row.control)
            {
                case "gearup": kind = row.name.StartsWith("KC46_Truck_", StringComparison.Ordinal) ? Kind.Truck :
                    row.name.StartsWith("KC46_Shrink_", StringComparison.Ordinal) ? Kind.Shrink : Kind.Fold; return true;
                case "shock": kind = Kind.Shock; return true;
                case "spinw": kind = Kind.Spin; return true;
                case "steer": kind = Kind.Steer; return true;
                case "geardoor": kind = row.name.StartsWith("KC46_Door_Well_", StringComparison.Ordinal) ? Kind.Well : Kind.Door; return true;
                default: return false;
            }
        }

        internal void Bind(Transform root, Dictionary<string, UnitPart> parts, string side, Dictionary<string, Transform> made)
        {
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
                if (kind == Kind.Truck) lateral = node.InverseTransformDirection(root.right);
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
            var aimUp = new List<Vector3>(); var aimLow = new List<Vector3>(); var sides = new List<Vector3>();
            bool nose = side == "F";
            // The knee stands to a side that is held in the frame of the carrier of the upper pin and squared to the line between the pins.
            // Same rule and same sides as KNEES in Source/Art/undercarriage_rig.py.
            void Pair(string upper, string lower, float upperLength, float lowerLength, Vector3 towards)
            {
                if (!made.TryGetValue(upper, out var u) || !made.TryGetValue(lower, out var l)) return;
                Vector3 from = u.parent.position, to = l.parent.position, bent = root.TransformDirection(towards);
                Knee(from, to, upperLength, lowerLength, bent, out var knee, out var end);
                up.Add(u); low.Add(l); a.Add(upperLength); b.Add(lowerLength);
                aimUp.Add(u.parent.InverseTransformDirection(knee - from).normalized);
                aimLow.Add(l.parent.InverseTransformDirection(end - to).normalized);
                sides.Add(u.parent.InverseTransformDirection(bent));
                for (int i = 0; i < nodes.Length; i++) if (nodes[i] == u || nodes[i] == l) kinds[i] = (int)Kind.Aimed;
            }
            var inboard = side == "L" ? Vector3.right : Vector3.left;
            if (nose) Pair("KC46_Stay_F", "KC46_Brace_F", NoseStayArm, NoseBraceArm, new Vector3(0f, .66f, -.75f));
            else
            {
                // Side and drag brace fold up and outboard, the jack is a telescope.
                var fold = new Vector3(side == "L" ? -.6f : .6f, .8f, 0f);
                Pair("KC46_Stay_" + side, "KC46_Brace_" + side, SideStayArm, SideBraceArm, fold);
                Pair("KC46_Drag_" + side + "0", "KC46_Drag_" + side + "1", DragUpperArm, DragLowerArm, fold);
                Pair("KC46_Jack_" + side + "0", "KC46_Jack_" + side + "1", 0f, 0f, inboard);
                // From the leg to the upper arm of the side brace, so after it. The link turns from 170 to 73 degrees in the frame of the leg,
                // so its side is held there: held in the airframe, the knee jumps over by half a metre in the middle of the cycle.
                Pair("KC46_Lock_" + side + "0", "KC46_Lock_" + side + "1", LockUpperArm, LockLowerArm, new Vector3(side == "L" ? -.85f : .85f, .53f, 0f));
            }
            Pair("KC46_Link_" + side + "0", "KC46_Link_" + side + "1", nose ? NoseLinkArm : MainLinkArm, nose ? NoseLinkLower : MainLinkArm, Vector3.back);
            uppers = up.ToArray(); lowers = low.ToArray(); upperArm = a.ToArray(); lowerArm = b.ToArray();
            upperAim = aimUp.ToArray(); lowerAim = aimLow.ToArray(); bend = sides.ToArray();
        }

        // Points that the upper and the lower member aim at. Without lengths each one aims at the other's pin.
        static void Knee(Vector3 from, Vector3 to, float a, float b, Vector3 side, out Vector3 upper, out Vector3 lower)
        {
            if (a <= 0f) { upper = to; lower = from; return; }
            var d = to - from;
            float length = d.magnitude;
            var line = d / length;
            float along = (length * length + a * a - b * b) / (2f * length);
            float high = Mathf.Sqrt(Mathf.Max(a * a - along * along, 0f));
            upper = lower = from + line * along + Vector3.ProjectOnPlane(side, line).normalized * high;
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
            float folded = Mathf.Clamp01(Quaternion.Angle(Quaternion.identity, hinge.localRotation) / foldDegrees);
            float open = Mathf.Clamp01(Mathf.DeltaAngle(0f, clock.localEulerAngles.z) / 90f);
            float u = (folded * FoldSeconds + (1f - open) * DoorSeconds) / (FoldSeconds + DoorSeconds);
            if (u > .9995f) u = 1f; else if (u < .0005f) u = 0f;
            if (u == 1f && fraction == 1f) return;
            float free = 1f - Ease(Shorten0, Shorten1, u);
            float dy = (strut.InverseTransformPoint(shock.position).y - shockRest) * free;
            float yaw = Mathf.DeltaAngle(0f, shock.localEulerAngles.y) * free;
            // The bogie lies flat on the runway while the aircraft rotates, and hangs a little in the air.
            float load = u > 0f ? 0f : Mathf.Clamp01((dy + droop) / .09f);
            float lean = Mathf.Lerp(Hang, Mathf.Clamp(Mathf.Asin(Mathf.Clamp(strut.forward.y, -1f, 1f)) * Mathf.Rad2Deg, TiltMin, TiltMax), load) * free;
            // Close to the runway and on it, not in cruise: from 5 m down to 1 m the leg gives by as much as its lower tyre stands low.
            float near = u > 0f || steerRow || !aircraft ? 0f : Mathf.Max(load, Mathf.InverseLerp(LiftHigh, LiftLow, aircraft.radarAlt));
            if (near > 0f)
            {
                float off = Mathf.Asin(Mathf.Clamp(strut.forward.y, -1f, 1f)) * Mathf.Rad2Deg - lean;
                dy += BogieHalf * Mathf.Sin(Mathf.Min(Mathf.Abs(off), BogieLift) * Mathf.Deg2Rad) * near;
            }
            dy = Mathf.Min(dy, steerRow ? NoseStroke : Mathf.Min(MainStroke, MainStrokeLevel - MainStrokePerDegree * Mathf.Abs(lean)));
            var turn = wheel.localRotation;
            if (u == fraction && Mathf.Abs(dy - compression) < .0004f && Mathf.Abs(yaw - steer) < .02f && Mathf.Abs(lean - tilt) < .02f)
            {
                if (!turn.Equals(spin)) Roll(turn);
                return;
            }
            Pose(u, dy, yaw, lean);
            Roll(turn);
        }

        void Roll(Quaternion turn)
        {
            spin = turn;
            for (int i = 0; i < nodes.Length; i++) if (kinds[i] == (int)Kind.Spin) nodes[i].localRotation = turn;
        }

        void Pose(float u, float dy, float yaw, float lean)
        {
            fraction = u; compression = dy; steer = yaw; tilt = lean;
            float leg = LegCurve(u), door = DoorCurve(u), well = WellCurve(u), stroke = dy / travel;
            for (int i = 0; i < nodes.Length; i++)
            {
                float k = leg, extra = 0f; bool level = false;
                switch ((Kind)kinds[i])
                {
                    case Kind.Spin:
                    case Kind.Aimed: continue;
                    case Kind.Shrink: k = ShrinkCurve(leg); break;
                    case Kind.Truck: level = lean != 0f; break;
                    case Kind.Shock: k = stroke; if (!steerRow) extra = yaw; break;
                    case Kind.Door: k = door; break;
                    case Kind.Well: k = well; break;
                    case Kind.Steer: k = full[i] == 0f ? 0f : yaw / full[i]; break;
                }
                var turned = Quaternion.Euler(rest[i] + full[i] * k + extra, 0f, 0f);
                // The fold axis of a truck may be skewed. Its pitch on the runway is about the aircraft's lateral axis.
                nodes[i].localRotation = level ? turned * Quaternion.AngleAxis(lean, lateral) : turned;
                nodes[i].localPosition = slides[i] * k;
            }
            for (int i = 0; i < uppers.Length; i++)
            {
                Transform top = uppers[i].parent, bottom = lowers[i].parent;
                Vector3 from = top.position, to = bottom.position;
                Knee(from, to, upperArm[i], lowerArm[i], top.TransformDirection(bend[i]), out var knee, out var end);
                uppers[i].localRotation = Quaternion.FromToRotation(upperAim[i], top.InverseTransformDirection(knee - from));
                lowers[i].localRotation = Quaternion.FromToRotation(lowerAim[i], bottom.InverseTransformDirection(end - to));
            }
        }
    }
}
