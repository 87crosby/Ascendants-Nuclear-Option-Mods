using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Mi26
{
    // Hinged clamshell leaf (DESIGN 8.1, cargo.clamshellMechanism). A BayDoor subclass so Hardpoint.bayDoors and
    // SpringOpenBayDoors reach it. The leaf is its own part (ClamshellL/R, joints []): the only link to AftBody is the
    // HingeJoint this component drives through AeroPart.SetHingeJoint every FixedUpdate. Complex physics: HingeJoint about
    // anchor.forward (= aircraft up). Simple physics: the part is parented under the anchor. Game 0.35 writes the anchor's
    // local Z angle in both modes, so the anchor is an identity child of its own frame (Mi26Cargo.BuildClamshell).
    // Opens with the ramp's OpenDoor at openRate; closes at closeRate only once the CargoRamp has latched again.
    public class Mi26Clamshell : BayDoor
    {
        public AeroPart part, attachedPart;
        public Transform anchor;
        public CargoRamp ramp;
        public string side;
        public bool fallback;
        public int BayDoorsIndex;
        public float openRate, closeRate, spring, damp, strength, doorOpenDuration;
        public int solverIterations;

        float angle;
        bool initialized, opening, atLimit;
        float lastCmdLog = -10f;
        readonly DoorStallGuard stall = new DoorStallGuard();

        public float Angle => angle;
        public float Target => hingeAngle;
        public bool IsOpening => opening;
        // QA contract (B2-FIXLIST item 14): Travel = commanded leaf travel 0 (closed) .. 1 (open limit, |hingeAngle| deg);
        // it is what Drive() sends to the HingeJoint target, not BayDoor.openAmount (never written on this path).
        // Doors "closed" = the CargoRamp has latched = !ramp.enabled (CargoRamp disables itself when closed,
        // Mi26CargoGuard.RampState). Do not test |angle| < .01: the latch crosses near -1.9 deg.
        public float Travel => Mathf.Approximately(hingeAngle, 0f) ? 0f : Mathf.Clamp01(angle / hingeAngle);
        public bool Closed => !opening && Mathf.Approximately(angle, 0f);
        public bool Detached => !part || part.IsDetached();
        Unit Owner => part ? part.parentUnit : null;
        Aircraft lodOwner;

        protected override void Awake()
        {
            if (fallback) { base.Awake(); return; }
            enabled = true;
            if (!part || !part.parentUnit) return;
            part.parentUnit.onInitialize += OnSpawned;
            lodOwner = part.parentUnit as Aircraft;
            if (lodOwner) lodOwner.onSetPhysicsLod += OnPhysicsLod;
        }

        // 0.35: a change of the physics detail destroys the moving joints. Give the leaf its hinge back in the same step.
        void OnPhysicsLod()
        {
            if (initialized && lodOwner && !lodOwner.simplePhysics) Drive();
        }

        void Start()
        {
            if (fallback) return;
            if (part && part.parentUnit && !part.parentUnit.networked) OnSpawned();
        }

        void OnSpawned()
        {
            if (part && part.parentUnit) part.parentUnit.onInitialize -= OnSpawned;
            if (initialized) return;
            initialized = true;
            if (part) part.OnDetach += OnDetached;
            Drive();
            // 0.35: the selection preview shows the hold with an open ramp (CargoRamp_OnSpawned); the leaves open with it.
            if (part && part.parentUnit && !part.parentUnit.networked) OpenDoor(float.MaxValue);
        }

        void OnDetached(UnitPart p)
        {
            initialized = false;
            enabled = false;
            CargoLog.Line("MI26_CLAM", "who", CargoContract.Who(Owner), "unitId", CargoContract.UnitId(Owner), "side", side, "cmd", "detached", "angle", angle, "target", 0f);
        }

        public override void OpenDoor(float duration)
        {
            if (fallback) { base.OpenDoor(duration); return; }
            openTimer = Mathf.Max(openTimer, duration);
            if (!opening)
            {
                opening = true;
                atLimit = false;
                Sound(openStartSound);
                if (Time.time - lastCmdLog > 1f) { lastCmdLog = Time.time; CargoLog.Line("MI26_CLAM", "who", CargoContract.Who(Owner), "unitId", CargoContract.UnitId(Owner), "side", side, "cmd", "open", "angle", angle, "target", hingeAngle); }
            }
            enabled = true;
        }

        // UnitCargo asks bayDoors[0] only, but every BayDoor must answer for its own drive (openAmount is never written here).
        public override bool IsOpen() => fallback ? base.IsOpen() : Detached || Travel > .9f;

        // Mission editor only (SavedAircraft.CheckCargoDoors): the pose at once, held until the opposite call.
        public override void SetOpenInstant(bool open)
        {
            if (fallback) { base.SetOpenInstant(open); return; }
            opening = open;
            atLimit = true;
            openTimer = open ? float.MaxValue : 0f;
            angle = open ? hingeAngle : 0f;
            if (initialized) Drive();
        }

        bool RampLatched()
        {
            // CargoRamp disables itself once closed; a lost ramp (destroyed, or its part detached before the deferred
            // Destroy) no longer blocks the close (F1-FIXLIST item 4).
            return !ramp || !ramp.enabled || Mi26CargoGuard.RampState(ramp) == "lost";
        }

        // 0.35 steps every BayDoor in FixedUpdate: the native step runs for the fallback leaf only.
        protected override void FixedUpdate()
        {
            if (fallback) { base.FixedUpdate(); return; }
            if (!initialized || !part || part.IsDetached()) return;
            float dt = Time.fixedDeltaTime;
            if (opening)
            {
                openTimer -= dt;
                if (openTimer <= 0f && RampLatched())
                {
                    opening = false;
                    atLimit = false;
                    Sound(closeStartSound);
                    CargoLog.Line("MI26_CLAM", "who", CargoContract.Who(Owner), "unitId", CargoContract.UnitId(Owner), "side", side, "cmd", "close", "angle", angle, "target", 0f);
                }
            }
            float target = opening ? hingeAngle : 0f;
            float rate = opening ? openRate : closeRate;
            // F1-1 stall guard (F1-FIXLIST item 3): the hinge never breaks by force (strength +inf), so a leaf blocked by an
            // obstruction must not wind its spring up against the AftBody joint (breakForce 3.04e6 N). While the measured
            // joint angle lags the drive target by more than cargo.doorStallGuard.lagDeg, hold the target (spring torque <=
            // hingeSpring x lagDeg); resume when the lag clears. The joint counts from the angle it was created at
            // (DoorJoints.Angle adds it). No joint (simple physics) = nothing can stall.
            if (DoorJoints.Angle(part, out float measured) && stall.Hold(Owner, part.name, measured, angle))
            {
                Drive();
                return;
            }
            float next = Mathf.MoveTowards(angle, target, rate * dt);
            if (!atLimit && next == target && angle != target)
            {
                atLimit = true;
                CargoLog.Line("MI26_CLAM", "who", CargoContract.Who(Owner), "unitId", CargoContract.UnitId(Owner), "side", side, "cmd", "limit", "angle", next, "target", target);
            }
            angle = next;
            Drive();
        }

        void Sound(AudioClip clip)
        {
            if (!doorAudioSource || !clip) return;
            doorAudioSource.Stop();
            doorAudioSource.clip = clip;
            doorAudioSource.Play();
        }

        void Drive()
        {
            if (!part || !attachedPart || attachedPart.IsDetached()) return;
            try
            {
                part.SetHingeJoint(0, attachedPart, spring, damp, angle, strength, anchor, solverIterations);
            }
            catch (Exception e) { CargoLog.Error("Mi26Clamshell.Drive", e); enabled = false; }
        }

        void OnDestroy()
        {
            if (part && part.parentUnit) part.parentUnit.onInitialize -= OnSpawned;
            if (lodOwner) lodOwner.onSetPhysicsLod -= OnPhysicsLod;
            if (part) part.OnDetach -= OnDetached;
        }
    }
    // The live HingeJoint of a hinged door part: AeroPart.SetHingeJoint keeps it in movingJoints[0].
    internal static class DoorJoints
    {
        static readonly FieldInfo MovingJointsField = AccessTools.Field(typeof(AeroPart), "movingJoints");
        internal static bool Resolved => MovingJointsField != null;

        static PartJoint Entry(AeroPart p)
        {
            if (MovingJointsField == null || !p) return null;
            var list = MovingJointsField.GetValue(p) as IList;
            return list != null && list.Count > 0 ? list[0] as PartJoint : null;
        }

        internal static Joint Joint(AeroPart p) { var e = Entry(p); return e != null ? e.joint : null; }
        internal static HingeJoint Hinge(AeroPart p) => Joint(p) as HingeJoint;

        // Door angle in the drive's own terms: HingeJoint.angle is 0 where the joint was made, PartJoint.angleOffset is the
        // drive angle at that moment (0.35 makes a new joint at the current angle after every physics detail change).
        internal static bool Angle(AeroPart p, out float deg)
        {
            var e = Entry(p);
            var hj = e != null ? e.joint as HingeJoint : null;
            deg = hj ? hj.angle + e.angleOffset : 0f;
            return hj;
        }
    }

    // Door drive stall guard (F1-1, RULINGS-F1; F1-FIXLIST item 3; D-RAMP-verify M1). Pure decision + one MI26_DOORSTALL line
    // per stall ("stall") and one when the lag clears ("resume"). Used by Mi26Clamshell.FixedUpdate and by the CargoRamp
    // Closing prefix (Mi26CargoGuard.RampStallGuard).
    internal sealed class DoorStallGuard
    {
        bool stalled;
        internal bool Stalled => stalled;
        internal static float LagDeg => CargoContract.StallLagDeg;

        // Pure rule (offline-tested in A:/Mi26-work/f1/cargo/ramp_proof.py): hold while |measured - target| > lagDeg.
        internal static bool Lagging(float measured, float target, float lagDeg) => Mathf.Abs(measured - target) > lagDeg;

        internal bool Hold(Unit owner, string door, float measured, float target)
        {
            bool hold = Lagging(measured, target, LagDeg);
            if (hold != stalled)
            {
                stalled = hold;
                CargoLog.Line("MI26_DOORSTALL", "who", CargoContract.Who(owner), "unitId", CargoContract.UnitId(owner), "door", door,
                    "ev", hold ? "stall" : "resume", "measured", measured, "target", target, "lag", Mathf.Abs(measured - target), "lagDeg", LagDeg);
            }
            return hold;
        }
    }

    // Hinged-door damage detach (cargo.hingedDoorDamage, RULINGS-SMOKE item 4 / C4, DESIGN 4.3) on Ramp, ClamshellL/R.
    // Their only link to the airframe is AeroPart.movingJoints[0] (the HingeJoint SetHingeJoint creates with breakForce =
    // breakTorque = breakStrength); the ramp latch joint is gone in game 0.35. Native AeroPart.ApplyDamage scales only
    // joints[] and UnitPart.TakeDamage breaks an AeroPart in simple physics only, so in complex physics a damaged door never
    // detaches by damage alone. F1 rule (RULINGS-F1 F1-1, F1-FIXLIST item 3): the hinge keeps its creation strength (cargo
    // hingeStrength = +inf, an unbreakable joint) while hp > thresholdHp; no strength is ever scaled (no 0 x inf). At hp <=
    // thresholdHp, on the simulating peer (LocalSim), the joint goes limp (0) and the part breaks off on the next physics
    // step through Unit.BreakPart, as the native code does.
    // 0.35 trap: AeroPart.TakeShockwave breaks a part in simple physics when the shock exceeds 2 x attachInfo.Strength, the
    // sum of joints[]. A hinged door has no joints[], so ANY distant blast would tear it off. Strength is therefore kept
    // infinite for these parts (rewritten after every damage event, which resets it).
    // Pure rule (offline-tested, no Unity/game types).
    public static class DoorDamageRule
    {
        public static bool Detach(float hp, float st) => hp <= st;
    }

    public sealed class Mi26DoorDamage : MonoBehaviour
    {
        public AeroPart part;
        public string door;
        public CargoRamp ramp;
        public float thresholdHp;

        static readonly FieldInfo AttachInfoField = AccessTools.Field(typeof(UnitPart), "attachInfo");       // a struct: boxed copies
        static readonly FieldInfo BrokenFlag = AttachInfoField == null ? null : AccessTools.Field(AttachInfoField.FieldType, "Broken");
        static readonly FieldInfo StrengthField = AttachInfoField == null ? null : AccessTools.Field(AttachInfoField.FieldType, "Strength");

        float lastHp = float.NaN;
        Joint hinge;
        bool subscribed, detachedByRule, pendingDetach, strengthDue = true;

        public bool DetachedByRule => detachedByRule;

        internal static IEnumerable<string> MissingFields()
        {
            if (!DoorJoints.Resolved) yield return "AeroPart.movingJoints";
            if (AttachInfoField == null) yield return "UnitPart.attachInfo";
            if (BrokenFlag == null) yield return "AttachInfo.Broken";
            if (StrengthField == null) yield return "AttachInfo.Strength";
        }

        internal static Mi26DoorDamage Install(AeroPart part, string door, CargoRamp ramp)
        {
            if (!part) return null;
            var d = part.gameObject.GetComponent<Mi26DoorDamage>() ?? part.gameObject.AddComponent<Mi26DoorDamage>();
            d.part = part; d.door = door; d.ramp = ramp; d.thresholdHp = CargoContract.DoorThresholdHp;
            return d;
        }

        void Start()
        {
            if (!part) { enabled = false; return; }
            part.onApplyDamage += OnDamage;
            subscribed = true;
        }

        void OnDestroy()
        {
            if (subscribed && part) part.onApplyDamage -= OnDamage;
        }

        void OnDamage(UnitPart.OnApplyDamage e)
        {
            strengthDue = true;                                        // ApplyDamage resets Strength right after this event
            if (e.detached) return;
            try { Apply(e.hitPoints); }
            catch (Exception ex) { CargoLog.Error("Mi26DoorDamage.OnDamage", ex); }
        }

        // Tracks joints created after the last damage event (hinge at spawn, a new one per physics detail change) and hp
        // changes (repair).
        void FixedUpdate()
        {
            if (detachedByRule || !part || part.IsDetached() || !part.parentUnit) return;
            if (strengthDue) { strengthDue = false; HoldAgainstShock(); }   // every peer: the server decides for all aircraft
            if (!part.parentUnit.LocalSim) return;
            // k reached 0 inside UnitPart.ApplyDamage: detach on the next physics step, outside the damage call stack.
            if (pendingDetach) { DetachByRule(lastHp); return; }
            var h = CurrentHinge();
            if (h != hinge || part.hitPoints != lastHp) Apply(part.hitPoints);
        }

        void HoldAgainstShock()
        {
            if (AttachInfoField == null || StrengthField == null) return;
            var info = AttachInfoField.GetValue(part);
            StrengthField.SetValue(info, float.PositiveInfinity);
            AttachInfoField.SetValue(part, info);
        }

        Joint CurrentHinge() => DoorJoints.Joint(part);

        void Apply(float hp)
        {
            if (detachedByRule || !part || part.IsDetached()) return;
            lastHp = hp;
            var unit = part.parentUnit;
            if (!unit || !unit.LocalSim) return;                       // the joint lives on the simulating peer only
            hinge = CurrentHinge();
            // hp > thresholdHp: the joint stays at its creation strength (infinite); nothing is scaled.
            if (DoorDamageRule.Detach(hp, thresholdHp))
            {
                // The joint goes limp at once (breaks on the next load); the part breaks off next FixedUpdate.
                if (hinge) { hinge.breakForce = 0f; hinge.breakTorque = 0f; }
                if (!pendingDetach)
                    CargoLog.Line("MI26_DOORDMG", "who", CargoContract.Who(unit), "unitId", CargoContract.UnitId(unit), "door", door, "hp", hp, "k", 0f,
                        "hingeBreak", hinge ? 0f : (float?)null, "latchBreak", null, "action", "limp");
                pendingDetach = true;
            }
        }

        void DetachByRule(float hp)
        {
            detachedByRule = true;
            var unit = part.parentUnit;
            if (hinge) Destroy(hinge);
            var info = AttachInfoField?.GetValue(part);
            bool already = info != null && BrokenFlag != null && (bool)BrokenFlag.GetValue(info);
            CargoLog.Line("MI26_DOORDMG", "who", CargoContract.Who(unit), "unitId", CargoContract.UnitId(unit), "door", door, "hp", hp, "k", 0f,
                "hingeBreak", null, "latchBreak", null, "action", already ? "alreadyDetached" : "detach");
            if (info == null || already) return;
            // AeroPart.CheckAttachment, same semantics. Break() sets the flags itself and ignores a part already flagged Broken.
            var xf = part.transform;
            var vel = part.rb ? part.rb.GetPointVelocity(xf.position) : Vector3.zero;
            unit.BreakPart(part.id, vel, xf.position - unit.transform.position);
        }
    }
}
