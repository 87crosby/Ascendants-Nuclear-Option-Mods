// HC77HatchStruts: drives the two upper-hatch actuator visuals (I-09; design.json cargo.ramp_hatch.upper_hatch.actuators,
// constants HC77Config.HatchStrut, names HC77Names.HatchStrut*).
//
// Native facts (rt-work/il/BayDoor.cs): the upper hatch is a plain BayDoor on HC77_UpperHatch (under HC77_UpperHatch_Frame on the
// tailcone part). BayDoor.Update writes transform.localEulerAngles = (base.x, base.y, openAmount x hingeAngle) and disables itself
// once openAmount is back to 0 (closed). BayDoor has no strut list, so the native Strut.Animate (used by the ramp struts) does not
// reach these actuators.
//
// Drive (design .drive): in the controller's LateUpdate (after every BayDoor.Update of the frame) each strut gets
//   position = Fixed marker, rotation = LookRotation(Hatch marker - Fixed marker, tail-cone up), localScale.z = distance
// (the art unit mesh HC77_HatchStrut_Unit spans local z 0..1; divided by the parent's uniform scale, 1 in the bundle). A strut is
// only re-posed when the hatch marker moved relative to the Fixed marker by more than HC77Config.HatchStrut.MotionEpsilon, so a
// static hatch costs two InverseTransformPoint calls per frame. Every peer that shows the aircraft drives them (visual only).
// Missing markers or strut objects: a no-op (logged once); the struts keep their built closed pose. Nothing native is touched,
// so there is nothing to restore.
using System;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77HatchStruts : HC77Feature
    {
        sealed class Strut
        {
            public int side;
            public Transform fixedMarker, hatchMarker, strut;
            public UnitPart fixedPart, hatchPart;
            public Vector3 lastRel;
            public bool posed, dead;
            public float length;
        }

        // MC-36 upper-hatch actuator names (not in the HC-77 dc-1.7 contract; this feature is not stepped in the R2 skeleton,
        // the HC-77 HC77_RampStrut_L/R pair belongs to the R3 door features).
        static readonly string[] HatchStrutFixedMarkers = { "HC77_HatchStrut_L_Fixed", "HC77_HatchStrut_R_Fixed" };
        static readonly string[] HatchStrutHatchMarkers = { "HC77_HatchStrut_L_Hatch", "HC77_HatchStrut_R_Hatch" };
        static readonly string[] HatchStrutNames = { "HC77_HatchStrut_L", "HC77_HatchStrut_R" };

        readonly Strut[] struts = new Strut[2];
        Transform upReference;
        BayDoor hatchDoor;
        bool setupDone, active, doorWasMoving, travelLogged;
        float minLength = float.PositiveInfinity, maxLength = float.NegativeInfinity;

        public HC77HatchStruts(HC77AircraftController owner) : base(owner, "HatchStruts") { }

        /// <summary>Visual: every peer that shows the aircraft (simulating and remote); the spawn-menu preview keeps the built pose.</summary>
        public override bool Enabled => owner.Mode == HC77SimMode.Local || owner.Mode == HC77SimMode.Remote;

        /// <summary>True when both markers of at least one strut were found and the runtime drives it.</summary>
        public bool IsActive => active;
        /// <summary>Current strut length (m) of side 0 = L, 1 = R; NaN when that strut is not driven.</summary>
        public float GetLength(int side) => side >= 0 && side < struts.Length && struts[side] != null && !struts[side].dead ? struts[side].length : float.NaN;

        void Setup()
        {
            setupDone = true;
            var parts = owner.Parts;
            var tail = parts.Find(HC77Names.Tailcone);
            int found = 0;
            string missing = null;
            for (int i = 0; i < struts.Length; i++)
            {
                var fixedMarker = FindInParts(tail, HatchStrutFixedMarkers[i]);
                var hatchMarker = FindInParts(tail, HatchStrutHatchMarkers[i]);
                Transform strut = fixedMarker != null ? FindDeep(fixedMarker, HatchStrutNames[i]) : null;
                if (strut == null) strut = FindInParts(tail, HatchStrutNames[i]);
                if (fixedMarker == null || hatchMarker == null || strut == null)
                {
                    missing = (missing == null ? "" : missing + ", ") +
                        (fixedMarker == null ? HatchStrutFixedMarkers[i] + " " : "") +
                        (hatchMarker == null ? HatchStrutHatchMarkers[i] + " " : "") +
                        (strut == null ? HatchStrutNames[i] : "");
                    continue;
                }
                struts[i] = new Strut
                {
                    side = i, fixedMarker = fixedMarker, hatchMarker = hatchMarker, strut = strut,
                    fixedPart = fixedMarker.GetComponentInParent<UnitPart>(), hatchPart = hatchMarker.GetComponentInParent<UnitPart>(),
                };
                if (hatchDoor == null) hatchDoor = hatchMarker.GetComponentInParent<BayDoor>();
                found++;
            }
            if (missing != null)
                HC77Log.InfoOnce("hatchstrut:missing", "upper-hatch actuators: bundle lacks " + missing.Trim() + "; those struts keep their built pose (no-op).");
            if (found == 0) return;
            // tail-cone up (design .drive); the Fixed marker's own part when the tailcone name is missing
            upReference = tail != null ? tail.transform : (struts[0]?.fixedPart ?? struts[1]?.fixedPart)?.transform;
            active = true;

            // pose once, then report the closed length against the design when the hatch is closed (BayDoor disabled = idle closed)
            for (int i = 0; i < struts.Length; i++) if (struts[i] != null) Pose(struts[i]);
            if (hatchDoor == null || !hatchDoor.enabled)
            {
                float l = GetLength(0), r = GetLength(1);
                bool ok = (float.IsNaN(l) || Mathf.Abs(l - HC77Config.HatchStrut.LengthClosed) <= HC77Config.HatchStrut.ClosedLengthTolerance)
                       && (float.IsNaN(r) || Mathf.Abs(r - HC77Config.HatchStrut.LengthClosed) <= HC77Config.HatchStrut.ClosedLengthTolerance);
                string msg = $"upper-hatch actuators: closed length L {l:F3} / R {r:F3} m (design {HC77Config.HatchStrut.LengthClosed:F3} +/- {HC77Config.HatchStrut.ClosedLengthTolerance:F3}).";
                if (ok) HC77Log.InfoOnce("hatchstrut:closed", msg);
                else HC77Log.WarnOnce("hatchstrut:closed-off", msg + " The markers do not match cargo.ramp_hatch.upper_hatch.actuators.");
            }
        }

        protected override void FrameStep(float dt)
        {
            if (!setupDone) Setup();
            if (!active) return;
            float eps2 = HC77Config.HatchStrut.MotionEpsilon * HC77Config.HatchStrut.MotionEpsilon;
            for (int i = 0; i < struts.Length; i++)
            {
                var s = struts[i];
                if (s == null || s.dead) continue;
                if (s.strut == null || s.fixedMarker == null || s.hatchMarker == null) { s.dead = true; continue; }   // destroyed
                // markers on different parts and one separated: hold the last pose (never stretch to debris)
                if (s.fixedPart != s.hatchPart && ((s.fixedPart != null && s.fixedPart.IsDetached()) || (s.hatchPart != null && s.hatchPart.IsDetached())))
                    continue;
                Vector3 rel = s.fixedMarker.InverseTransformPoint(s.hatchMarker.position);
                if (s.posed && (rel - s.lastRel).sqrMagnitude < eps2) continue;   // hatch static: nothing to drive
                Pose(s);
            }
            TrackTravel();
        }

        void Pose(Strut s)
        {
            Vector3 p0 = s.fixedMarker.position;
            Vector3 d = s.hatchMarker.position - p0;
            float len = d.magnitude;
            s.lastRel = s.fixedMarker.InverseTransformPoint(s.hatchMarker.position);
            s.posed = true;
            if (len < 1e-4f) return;
            Vector3 up = upReference != null ? upReference.up : s.fixedMarker.up;
            s.strut.SetPositionAndRotation(p0, Quaternion.LookRotation(d / len, up));
            var parent = s.strut.parent;
            float ps = 1f;
            if (parent != null)
            {
                Vector3 ls = parent.lossyScale;
                ps = (Mathf.Abs(ls.x) + Mathf.Abs(ls.y) + Mathf.Abs(ls.z)) / 3f;
                if (ps < 1e-6f) ps = 1f;
            }
            var scale = s.strut.localScale;
            scale.z = len / ps;
            s.strut.localScale = scale;
            s.length = len;
        }

        /// <summary>Records the strut length range of one hatch cycle and logs it once per session when the hatch has closed again
        /// (QA evidence for .length_open 0.941 / .length_closed 1.362, design v2.0).</summary>
        void TrackTravel()
        {
            if (travelLogged || hatchDoor == null) return;
            bool moving = hatchDoor.enabled;
            if (moving)
            {
                doorWasMoving = true;
                for (int i = 0; i < struts.Length; i++)
                {
                    float l = GetLength(i);
                    if (float.IsNaN(l)) continue;
                    if (l < minLength) minLength = l;
                    if (l > maxLength) maxLength = l;
                }
                return;
            }
            if (!doorWasMoving) return;
            travelLogged = true;
            HC77Log.Info($"upper-hatch actuators on {owner.DisplayName}: hatch cycle length range {minLength:F3}..{maxLength:F3} m " +
                $"(design open {HC77Config.HatchStrut.LengthOpen:F3}, closed {HC77Config.HatchStrut.LengthClosed:F3}).");
        }

        /// <summary>Name lookup: under the tailcone part first, then every owned part (parts are scene roots in complex physics).</summary>
        Transform FindInParts(UnitPart preferred, string name)
        {
            if (preferred != null)
            {
                var t = FindDeep(preferred.transform, name);
                if (t != null) return t;
            }
            var lookup = Aircraft != null ? Aircraft.partLookup : null;
            if (lookup == null) return null;
            for (int i = 0; i < lookup.Count; i++)
            {
                var p = lookup[i];
                if (p == null || p == preferred || p.parentUnit != Aircraft) continue;
                var t = FindDeep(p.transform, name);
                if (t != null) return t;
            }
            return null;
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var t = FindDeep(root.GetChild(i), name);
                if (t != null) return t;
            }
            return null;
        }

        /// <summary>Visual only: the struts keep whatever pose they have; nothing native was changed.</summary>
        protected override void RestoreNative() { active = false; }
    }
}
