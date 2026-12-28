using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AN225
{
    // Moves the drawn nodes of one landing gear unit: the two nose legs, or the seven main legs of one side. Time, state and load
    // come from the native LandingGear: its fold angle (FoldSeconds) and its door phase (DoorSeconds) join into one
    // fraction u, 0 down and locked .. 1 up and locked, which runs evenly in both directions.
    // Every door, leg, wheel and shock position is a function of u, so pauses, snaps to lock
    // and remote clients can never separate a wheel from its door.
    // The nodes are whatever Rig.g.cs lists for the unit on the channels gearup, shock, spinw, steer and geardoor.
    public sealed class GearLeg : MonoBehaviour
    {
        internal const float FoldSeconds = 11f, DoorSeconds = 1f;    // 12 s from lock to lock
        // Sequence in u.
        const float WellOpen0 = .005f, WellOpen1 = .125f;            // doors that close again: open first
        const float LegStart = .125f, LegEnd = .860f;                // then the legs
        const float DoorShut0 = .860f, DoorShut1 = .985f;            // last, all doors close over them
        const float Shorten0 = .020f, Shorten1 = .220f;              // hanging shock drawn in to its static length
        // The oleos run out over the first quarter of the leg travel. Same number as EXTEND_BY in Source/Art/undercarriage_rig.py.
        const float ExtendBy = .25f;
        // Limits of the DRAWN compression of an axle, metres above the static drawing. Past them its tyres sink into the runway
        // for a moment, as in the last second of a rotation on the rear axles. The native unit is not limited by this.
        const float MainStroke = .400f, MainReach = -.400f, NoseStroke = .250f;
        // Under this height the axles take the slope of the body, so that all seven touch together.
        const float LiftHigh = 6f, LiftLow = 1.5f;                   // metres above the runway

        // Braces: two nodes that point at each other, or at a common knee when the arms have a length.
        // Arms and bend as in Source/Art/undercarriage_rig.py (AIM, KNEES).
        const float SideStayArm = .7937f, SideBraceArm = .4463f;

        enum Kind { Fold, Extend, Shock, Axle, Spin, Door, Well, Steer, Aimed }
        public LandingGear gear;
        Aircraft aircraft;                                           // taken before the game separates the parts
        public Transform hinge, clock, strut, shock, wheel;          // native drivers
        public Transform[] nodes, roots, uppers, lowers;
        public int[] kinds;
        public float[] full, rest, ahead, upperArm, lowerArm;        // ahead = metres of an axle in front of the middle of its unit
        public Vector3[] slides, upperAim, lowerAim, bend;           // bend = side to which a knee stands, frame of the carrier of the upper pin
        public bool nose;
        public float foldDegrees, shockRest, travel, droop;          // droop = how far the unloaded wheel hangs below the drawing
        public float fraction = -1f, compression, steer, slope;      // read by displays and tests
        Quaternion spin = Quaternion.identity;

        static float Ease(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        internal static float LegCurve(float u) => Ease(LegStart, LegEnd, u);
        internal static float ExtendCurve(float leg) => Mathf.Clamp01(leg / ExtendBy);
        internal static float DoorCurve(float u) => 1f - Ease(DoorShut0, DoorShut1, u);
        internal static float WellCurve(float u) => Ease(WellOpen0, WellOpen1, u) * (1f - Ease(DoorShut0, DoorShut1, u));

        // Unit of a rig row: the part that owns it. The front leaves of the nose well ride on the lifting nose.
        internal static string Side(RigRow row) => row.owner == "cockpit" || row.owner == "nose" ? "F" : row.owner == "gearbay_L" ? "L" : row.owner == "gearbay_R" ? "R" : null;
        static bool Classify(RigRow row, out Kind kind)
        {
            kind = Kind.Fold;
            if (row.name.IndexOf('_') < 0) return false;             // the cockpit levers follow the same controls
            switch (row.control)
            {
                case "gearup": kind = row.name.StartsWith("AN225_Shrink_", StringComparison.Ordinal) ? Kind.Extend : Kind.Fold; return true;
                case "shock": kind = row.name.StartsWith("AN225_Leg_", StringComparison.Ordinal) ? Kind.Axle : Kind.Shock; return true;
                case "spinw": kind = Kind.Spin; return true;
                case "steer": kind = Kind.Steer; return true;        // both nose legs, each on its own pivot
                case "geardoor": kind = row.name.StartsWith("AN225_Door_Well_", StringComparison.Ordinal) ? Kind.Well : Kind.Door; return true;
                default: return false;
            }
        }

        internal void Bind(Transform root, Dictionary<string, UnitPart> parts, string side, Dictionary<string, Transform> made)
        {
            var rows = Rig.Rows.Where(r => Classify(r, out _) && Side(r) == side).ToArray();
            nodes = new Transform[rows.Length]; kinds = new int[rows.Length];
            full = new float[rows.Length]; rest = new float[rows.Length]; ahead = new float[rows.Length]; slides = new Vector3[rows.Length];
            nose = side == "F";
            var main = RigFrames.Row("gear_" + side + "_unsprung");
            travel = main.slide.y;
            if (travel < .05f) throw new InvalidOperationException("No shock travel on leg " + side);
            var anchors = new List<Transform>();
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                Classify(row, out var kind);
                // Rig rows list a carrier before the nodes it carries. The lifting nose belongs to another builder.
                var parent = string.IsNullOrEmpty(row.parent) ? parts[row.owner].transform : made.TryGetValue(row.parent, out var known) ? known : Rigging.Node(row.parent);
                // Adopt: the donor has transforms of the same names, and the art must land on these.
                var node = Rigging.Adopt(row.name, RigFrames.Build(root, parent, row.name));
                // The art is drawn and bound at angle zero; the rest angle belongs to the pose.
                node.localRotation = Quaternion.identity;
                made.Add(row.name, node);
                nodes[i] = node; kinds[i] = (int)kind; full[i] = row.full; rest[i] = row.rest;
                slides[i] = kind == Kind.Axle ? node.parent.InverseTransformDirection(root.up) : RigFrames.Slide(root, node, row.name);
                ahead[i] = kind == Kind.Axle ? row.pivot.z - main.pivot.z : 0f;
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
            // The knee stands to a side that is held in the frame of the carrier of the upper pin and squared to the line between the pins.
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
            // The drag strut of the nose legs and the jacks are telescopes, the side braces of the main legs fold down.
            if (nose) Pair("AN225_Stay_F", "AN225_Brace_F", 0f, 0f, Vector3.down);
            else
            {
                Pair("AN225_Stay_" + side, "AN225_Brace_" + side, SideStayArm, SideBraceArm, Vector3.down);
                Pair("AN225_Jack_" + side + "0", "AN225_Jack_" + side + "1", 0f, 0f, Vector3.down);
            }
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
            // The native unit has one contact in the middle. On the runway and close to it each axle keeps to the line through that
            // contact while the body pitches; in the air all legs hang alike.
            float lean = 0f;
            if (!nose && u == 0f)
            {
                float near = Mathf.Max(Mathf.Clamp01((dy + droop) / .09f), aircraft ? Mathf.InverseLerp(LiftHigh, LiftLow, aircraft.radarAlt) : 0f);
                lean = Mathf.Clamp(strut.forward.y, -.2f, .2f) * near;
            }
            dy = Mathf.Min(dy, nose ? NoseStroke : MainStroke);
            var turn = wheel.localRotation;
            if (u == fraction && Mathf.Abs(dy - compression) < .0004f && Mathf.Abs(yaw - steer) < .02f && Mathf.Abs(lean - slope) < .0003f)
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

        /// <summary>How far an axle stands above the middle of its unit: it is pushed in behind the middle while the nose is up.</summary>
        internal static float AxleShift(float ahead, float lean, float dy) => Mathf.Clamp(dy - ahead * lean, MainReach, MainStroke) - dy;

        void Pose(float u, float dy, float yaw, float lean)
        {
            fraction = u; compression = dy; steer = yaw; slope = lean;
            float leg = LegCurve(u), door = DoorCurve(u), well = WellCurve(u), stroke = dy / travel;
            for (int i = 0; i < nodes.Length; i++)
            {
                float k = leg;
                switch ((Kind)kinds[i])
                {
                    case Kind.Spin:
                    case Kind.Aimed: continue;
                    case Kind.Axle: nodes[i].localPosition = slides[i] * AxleShift(ahead[i], lean, dy); continue;
                    case Kind.Extend: k = ExtendCurve(leg); break;
                    case Kind.Shock: k = stroke; break;
                    case Kind.Door: k = door; break;
                    case Kind.Well: k = well; break;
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
                uppers[i].localRotation = Quaternion.FromToRotation(upperAim[i], top.InverseTransformDirection(knee - from));
                lowers[i].localRotation = Quaternion.FromToRotation(lowerAim[i], bottom.InverseTransformDirection(end - to));
            }
        }
    }
}
