using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace B58
{
    // Moves the drawn nodes of one landing gear leg. Time, state and load come from the native
    // LandingGear: its fold angle (FoldSeconds) and its door phase (DoorSeconds) join into one
    // fraction u, 0 down and locked .. 1 up and locked, which runs evenly in both directions.
    // Every door, leg, truck and shock position is a function of u, so pauses, snaps to lock
    // and remote clients can never separate a wheel from its door.
    public sealed class GearLeg : MonoBehaviour
    {
        internal const float FoldSeconds = 5f, DoorSeconds = 1f;     // 6 s from lock to lock
        // Sequence in u. QA/rotors.py reads these literals and sweeps the wheels past the doors.
        const float WellOpen0 = .005f, WellOpen1 = .125f;            // doors that close again: open first
        const float LegStart = .125f, LegEnd = .860f;                // then the leg
        const float DoorShut0 = .860f, DoorShut1 = .985f;            // last, all doors close over it
        // The shock value fades with the leg while the rows B58_Extend_* lengthen it: a hanging leg keeps its length and is stowed fully extended.
        // Two-link joints of undercarriage_rig.py (KNEES). Both links of a brace are half as long as the brace stretched out, plus this much: M_LINKS, N_LINKS.
        const float NoseBraceSpare = .0014f, MainBraceSpare = .0018f, NoseLinkArm = .325f, MainLinkArm = .325f;
        static readonly Vector3 NoseFold = new Vector3(0f, .8f, .6f), MainFold = new Vector3(0f, .8f, -.6f);      // side the knee points to, right leg, Unity axes
        // The truck stands level on the runway while the aircraft pitches, within these limits. In the air its strut holds it level with the aircraft.
        // While it does not lie flat, its lower axle stands half the axle spacing times the sine of the difference under the native contact point,
        // so the drawn leg gives by as much, from LiftHigh metres above the runway down to LiftLow and on it.
        const float TiltMin = -8f, TiltMax = 18f, BogieHalf = .375f, LiftHigh = 5f, LiftLow = 1f;

        enum Kind { Fold, Shock, Spin, Door, Well, Steer, Aimed, Truck }
        public LandingGear gear;
        Aircraft aircraft;                                           // taken before the game separates the parts
        public Transform hinge, clock, strut, shock, wheel;          // native drivers
        public Transform[] nodes, roots, uppers, lowers;
        public int[] kinds;
        public float[] full, rest, upperArm, lowerArm;
        public Vector3[] slides, upperAim, lowerAim, bend;
        public Quaternion[] upperBase, lowerBase;                    // undo the drawn attitude of a two-link joint
        public bool steerRow;                                        // nose leg: the rig has its own steering node
        public Interior interior;                                    // draws the well of this leg while its doors can be open
        public int gate;
        public float foldDegrees, shockRest, travel, droop;          // droop = how far the unloaded wheel hangs below the drawing
        public float fraction = -1f, compression, steer, tilt;       // read by displays and tests
        Quaternion spin = Quaternion.identity;

        static float Ease(float a, float b, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        internal static float LegCurve(float u) => Ease(LegStart, LegEnd, u);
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
                case "gearup": if (row.name.StartsWith("B58_Truck_", StringComparison.Ordinal)) kind = Kind.Truck; return true;      // else the leg and what lengthens it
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
            var rows = Rig.Rows.Where(r => Classify(r, out _) && Side(r) == side).ToArray();
            nodes = new Transform[rows.Length]; kinds = new int[rows.Length];
            full = new float[rows.Length]; rest = new float[rows.Length]; slides = new Vector3[rows.Length];
            steerRow = rows.Any(r => r.control == "steer");
            gate = Interior.Leg(side);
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
            void Pair(string first, string second, float arm, float other, Vector3 towards)
            {
                if (!made.TryGetValue(first, out var u) || !made.TryGetValue(second, out var l)) { Missing(first, second); return; }
                Vector3 from = u.parent.position, to = l.parent.position, line = (to - from).normalized;
                var normal = Vector3.Cross(line, root.TransformDirection(towards)).normalized;
                Knee(from, to, arm, other, normal, out var knee, out var end);
                up.Add(u); low.Add(l); a.Add(arm); b.Add(other);
                Vector3 aim = u.parent.InverseTransformDirection(knee - from).normalized, back = l.parent.InverseTransformDirection(end - to).normalized;
                aimUp.Add(aim); aimLow.Add(back);
                normals.Add(u.parent.InverseTransformDirection(normal));
                baseUp.Add(arm <= 0f ? Quaternion.identity : Quaternion.Inverse(Quaternion.LookRotation(aim, u.parent.InverseTransformDirection(normal))));
                baseLow.Add(arm <= 0f ? Quaternion.identity : Quaternion.Inverse(Quaternion.LookRotation(back, l.parent.InverseTransformDirection(normal))));
                for (int i = 0; i < nodes.Length; i++) if (nodes[i] == u || nodes[i] == l) kinds[i] = (int)Kind.Aimed;
            }
            // Level struts and jacks: two telescopes, each end aims at the pin of the other.
            void Telescope(string stem) => Pair("B58_" + stem + side + "0", "B58_" + stem + side + "1", 0f, 0f, Vector3.back);
            string stay = "B58_Stay_" + side, brace = "B58_Brace_" + side;
            float link = nose ? NoseLinkArm : MainLinkArm;
            if (made.TryGetValue(stay, out var socket) && made.TryGetValue(brace, out var lug))
            {
                float half = .5f * Vector3.Distance(socket.parent.position, lug.parent.position) + (nose ? NoseBraceSpare : MainBraceSpare);
                Pair(stay, brace, half, half, nose ? NoseFold : MainFold);
            }
            else Missing(stay, brace);
            Telescope("Jack_");
            if (!nose) Telescope("Level_");
            Pair("B58_Link_" + side + "0", "B58_Link_" + side + "1", link, link, Vector3.forward);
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
        }
        void OnDestroy() { if (gear) gear.onGearBreak -= Release; }

        // The game drops the native hinge as a loose body and deletes it after 20 s.
        void Release(LandingGear broken)
        {
            foreach (var anchor in roots) if (anchor) anchor.SetParent(hinge, true);
            if (interior) interior.Show(gate, true);                 // the doors stay where they are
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
            float free = 1f - LegCurve(u);
            float yaw = Mathf.DeltaAngle(0f, shock.localEulerAngles.y) * free;
            float dy = (strut.InverseTransformPoint(shock.position).y - shockRest) * free, lean = 0f;
            if (!steerRow && u == 0f)
            {
                float pitch = Mathf.Asin(Mathf.Clamp(strut.forward.y, -1f, 1f)) * Mathf.Rad2Deg, load = Mathf.Clamp01((dy + droop) / .06f);
                lean = Mathf.Clamp(pitch, TiltMin, TiltMax) * load;
                float near = Mathf.Max(load, aircraft ? Mathf.InverseLerp(LiftHigh, LiftLow, aircraft.radarAlt) : 0f);
                dy += BogieHalf * Mathf.Sin(Mathf.Min(Mathf.Abs(pitch - lean), TiltMax) * Mathf.Deg2Rad) * near;
            }
            // The drawn oleo ends at the stroke of its row: past that the tyre sinks into the ground instead of the bay.
            dy = Mathf.Min(dy, travel);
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
            if (interior && u < 1f) interior.Show(gate, true);       // before the first door moves
            fraction = u; compression = dy; steer = yaw; tilt = lean;
            float leg = LegCurve(u), door = DoorCurve(u), well = WellCurve(u), stroke = dy / travel;
            for (int i = 0; i < nodes.Length; i++)
            {
                float k = leg, extra = 0f;
                switch ((Kind)kinds[i])
                {
                    case Kind.Spin:
                    case Kind.Aimed: continue;
                    case Kind.Shock: k = stroke; if (!steerRow) extra = yaw; break;
                    case Kind.Truck: extra = lean; break;           // hinge along the aircraft's right: plus turns its nose down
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
            if (interior && u == 1f) interior.Show(gate, false);     // all doors are shut now
        }
    }
}
