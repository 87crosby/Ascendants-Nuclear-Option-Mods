using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace C17
{
    // Moves the drawn nodes of one landing gear leg; on the main gear that is the pair of legs of one side. Time, state and load come from
    // the native LandingGear: its fold angle (FoldSeconds) and its door phase (DoorSeconds) join into one fraction u, 0 down and locked ..
    // 1 up and locked, which runs evenly in both directions. Every door, leg and shock position is a function of u, so pauses, snaps to lock
    // and remote clients can never separate a wheel from its door. All rows of Source/Art/undercarriage_rig.py are linear in their channel.
    public sealed class GearLeg : MonoBehaviour
    {
        internal const float FoldSeconds = 8f, DoorSeconds = 1f;     // 9 s from lock to lock
        // Sequence in u: the doors stand open while the leg is down, the leg goes in, then they shut over it.
        const float LegStart = .020f, LegEnd = .860f;
        const float DoorShut0 = .860f, DoorShut1 = .985f;
        const float Shorten0 = .010f, Shorten1 = .150f;              // hanging shock drawn in to its static length
        // Limits of the DRAWN compression, metres above the static drawing (TRAVEL and N_TRAVEL of the rig). The torque links are drawn for
        // this travel and come apart past it. The native leg is not limited: in a very hard landing the wheels sink into the runway for a moment.
        const float MainStroke = .100f, NoseStroke = .250f;
        // Half the distance between the two legs of a side. The native contact point lies in the middle between them: while the aircraft is
        // pitched against the runway, the rear wheels stand lower than that point and the front wheels higher.
        const float HalfBase = 1.23f, PitchMost = 14f;               // metres, degrees at most
        const float LiftHigh = 5f, LiftLow = 1f;                     // metres above the runway

        enum Kind { Fold, Shock, Spin, Door, Steer }
        public LandingGear gear;
        Aircraft aircraft;                                           // taken before the game separates the parts
        public Transform hinge, clock, strut, shock, wheel;          // native drivers
        public Transform[] nodes, roots;
        public int[] kinds;
        public float[] full, rest, share;                            // share = +1 front leg, -1 rear leg, 0 single leg
        public Vector3[] slides;
        public bool steerRow;                                        // the rig has its own steering node
        public bool split;                                           // the rig has a shock node for each leg of this side
        public float foldDegrees, shockRest, travel, droop;          // droop = how far the unloaded wheel hangs below the drawing
        public float fraction = -1f, compression, steer, tilt;       // read by displays and tests; tilt = metres between middle and front wheels
        Quaternion spin = Quaternion.identity;

        static float Ease(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        internal static float LegCurve(float u) => Ease(LegStart, LegEnd, u);
        internal static float DoorCurve(float u) => 1f - Ease(DoorShut0, DoorShut1, u);

        // Leg of a rig row: the part that owns it, or the last letter of a door on the centre body.
        internal static string Side(RigRow row) => row.owner == "cockpit" ? "F" : row.owner == "gearbay_L" ? "L" : row.owner == "gearbay_R" ? "R" :
            row.name.EndsWith("_L", StringComparison.Ordinal) ? "L" : row.name.EndsWith("_R", StringComparison.Ordinal) ? "R" : null;
        static bool Classify(RigRow row, out Kind kind)
        {
            kind = Kind.Fold;
            if (row.name.IndexOf('_') < 0) return false;             // the cockpit levers follow the same controls
            switch (row.control)
            {
                case "gearup": return true;
                case "shock": kind = Kind.Shock; return true;
                case "spinw": kind = Kind.Spin; return true;
                case "steer": kind = Kind.Steer; return true;
                case "geardoor": kind = Kind.Door; return true;
                default: return false;
            }
        }
        // Shock rows of the main gear: gear_R_unsprung and links 0, 1 on the front leg, C17_Shock_R1 and links 2, 3 on the rear one.
        static float Share(RigRow row, string side)
        {
            if (row.control != "shock") return 0f;
            if (row.name == "gear_" + side + "_unsprung") return 1f;
            if (row.name == "C17_Shock_" + side + "1") return -1f;
            return row.name.StartsWith("C17_Link_" + side, StringComparison.Ordinal) ? row.name[row.name.Length - 1] < '2' ? 1f : -1f : 0f;
        }

        internal void Bind(Transform root, Dictionary<string, UnitPart> parts, string side, Dictionary<string, Transform> made)
        {
            var rows = Rig.Rows.Where(r => Classify(r, out _) && Side(r) == side).ToArray();
            nodes = new Transform[rows.Length]; kinds = new int[rows.Length];
            full = new float[rows.Length]; rest = new float[rows.Length]; slides = new Vector3[rows.Length]; share = new float[rows.Length];
            steerRow = rows.Any(r => r.control == "steer");
            split = rows.Any(r => r.name == "C17_Shock_" + side + "1");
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
                share[i] = split ? Share(row, side) : 0f;
                // These leave with the leg when it breaks. Hinged doors stay on the airframe.
                if (string.IsNullOrEmpty(row.parent) && kind == Kind.Fold) anchors.Add(node.parent);
            }
            roots = anchors.ToArray();
            if (roots.Length == 0) throw new InvalidOperationException("Incomplete gear rows on leg " + side);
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
            // Height of the front wheels over the middle point on a level runway, from 5 m down to 1 m on, and with load at once.
            float load = u > 0f ? 0f : Mathf.Clamp01((dy + droop) / .09f);
            float near = u > 0f || steerRow || !aircraft ? 0f : Mathf.Max(load, Mathf.InverseLerp(LiftHigh, LiftLow, aircraft.radarAlt));
            float lean = near <= 0f ? 0f : HalfBase * near * Mathf.Clamp(strut.forward.y, -Mathf.Sin(PitchMost * Mathf.Deg2Rad), Mathf.Sin(PitchMost * Mathf.Deg2Rad));
            // One node for both legs gives way to the lower wheels.
            if (!split) { dy += Mathf.Abs(lean); lean = 0f; }
            var turn = wheel.localRotation;
            if (u == fraction && Mathf.Abs(dy - compression) < .0004f && Mathf.Abs(yaw - steer) < .02f && Mathf.Abs(lean - tilt) < .0004f)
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
            float leg = LegCurve(u), door = DoorCurve(u), most = steerRow ? NoseStroke : MainStroke;
            for (int i = 0; i < nodes.Length; i++)
            {
                float k = leg, extra = 0f;
                switch ((Kind)kinds[i])
                {
                    case Kind.Spin: continue;
                    case Kind.Shock:
                        k = Mathf.Clamp(dy - share[i] * lean, -droop, most) / travel;
                        if (!steerRow) extra = yaw;
                        break;
                    case Kind.Door: k = door; break;
                    case Kind.Steer: k = full[i] == 0f ? 0f : yaw / full[i]; break;
                }
                nodes[i].localRotation = Quaternion.Euler(rest[i] + full[i] * k + extra, 0f, 0f);
                nodes[i].localPosition = slides[i] * k;
            }
        }
    }
}
