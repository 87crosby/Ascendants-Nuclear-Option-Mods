using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace C17
{
    /// <summary>
    /// Loading ramp, its two toes and the aft cargo door as one bay door of the game. It sits on the aircraft root, not on the
    /// tail: a bay door that is gone counts as open for the native cargo code, a lost tail must block the release instead.
    /// In the air the ramp opens level with the hold floor. On the ground it goes down to what lies under it, measured by rays;
    /// it carries no weight. Channels of the rig: ramp 1 = level, more = down; door 1 = up; toe 1 = in line with the ramp.
    /// </summary>
    public sealed class RampDoor : BayDoor
    {
        internal const float Seconds = 5f;                      // shut to open
        internal const float AirLimit = 130f, AirShut = 145f;   // m/s: opens below the first, a ramp left open by the crew shuts above the second
        const float GroundRoll = 30f;                           // m/s on the wheels: the crew switch goes back to shut for the take-off run
        const float DoorAhead = .60f, RampLate = .18f, ToesLate = .55f;     // shares of the travel: the door is clear before the ramp end comes down
        const float ToeGap = .10f, RollGap = .45f;              // height of the toe end over the ground, parked and rolling
        internal const float Sill = Rig.Datum - Rig.HoldSill;   // hinge line, aircraft frame z

        public Aircraft aircraft;
        public UnitPart tail;
        public Transform ramp, toeL, toeR, aft;
        Collider[] leaves = Array.Empty<Collider>();
        HullContacts contacts;
        float slope, measured, lookAgain;
        bool leavesOff;

        /// <summary>Crew switch. The native code opens the door for some seconds on its own, whatever this says.</summary>
        internal bool Latched { get; private set; }
        internal bool Lost => !tail || tail.IsDetached() || !ramp;
        internal bool Moving { get; private set; }
        internal bool Opening => openTimer > 0f;
        /// <summary>0 shut .. 1 open, both leaves in step.</summary>
        internal float Amount => openAmount;
        internal float RampShare => Ease((openAmount - RampLate) / (1f - RampLate));
        internal float DoorShare => Ease(openAmount / DoorAhead);
        /// <summary>Degrees below level.</summary>
        internal float Down => slope;
        /// <summary>On the wheels and slow: ramp down to the ground. Else level.</summary>
        internal bool Grounded => aircraft && aircraft.radarAlt <= 5f && aircraft.speed <= 18f;

        static float Ease(float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));

        internal static RampDoor Install(Aircraft a)
        {
            var unit = a.gameObject.AddComponent<RampDoor>();
            unit.enabled = false;
            unit.aircraft = a;
            unit.tail = Rigging.Part(RigFrames.Row("C17_Ramp").owner);
            unit.ramp = Rigging.Node("C17_Ramp");
            unit.toeL = Rigging.Node("C17_RampToe_L");
            unit.toeR = Rigging.Node("C17_RampToe_R");
            unit.aft = Rigging.Node("C17_AftDoor");
            var hold = a.gameObject.AddComponent<Hold>();
            hold.aircraft = a;
            hold.door = unit;
            hold.HangLamps(a);
            return unit;
        }

        protected override void Awake()
        {
            enabled = false;
            contacts = aircraft ? aircraft.GetComponent<HullContacts>() : null;
            // Hulls of the leaves, when the art has them apart from the tail: tail.ramp, tail.toe.., tail.door.
            if (contacts) leaves = contacts.shapes.Where(s => s is MeshCollider m && m.sharedMesh && Leaf(m.sharedMesh.name)).ToArray();
        }
        static bool Leaf(string mesh)
        {
            int dot = mesh.IndexOf('.');
            if (dot < 0) return false;
            string part = mesh.Substring(dot + 1);
            return part.StartsWith("ramp", StringComparison.OrdinalIgnoreCase) || part.StartsWith("toe", StringComparison.OrdinalIgnoreCase) ||
                part.StartsWith("door", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Crew switch: opens and holds, or lets go. Null when it was obeyed, else the reason.</summary>
        internal string Toggle()
        {
            if (Lost) return "RAMP LOST";
            if (Latched || openTimer > 0f) { Latched = false; openTimer = 0f; enabled = true; return null; }
            if (!Grounded && aircraft.speed > AirLimit) return "TOO FAST";
            Latched = true;
            enabled = true;
            return null;
        }

        public override void OpenDoor(float duration)
        {
            if (Lost) return;
            openTimer = Mathf.Max(openTimer, duration);
            enabled = true;
        }
        public override bool IsOpen() => !Lost && openAmount >= .999f;

        public override void SetOpenInstant(bool open)
        {
            openTimer = 0f;
            Latched = false;
            enabled = false;
            Moving = false;
            openAmount = openAmountPrev = open ? 1f : 0f;
            slope = measured = 0f;
            Pose();
        }

        // Three rays from the end of the level toes. Their frame is the fixed hinge frame on the tail: x to port, y up, z aft.
        float Reach()
        {
            if (!aircraft || !aircraft.networked || !Grounded) return 0f;
            const float length = Rig.RampLength + Rig.RampToe;
            var hinge = ramp.parent;
            float room = float.MaxValue;
            for (int i = -1; i <= 1; i++)
            {
                var end = hinge.TransformPoint(new Vector3(i * 2.3f, 0f, length - .15f));
                if (Physics.Raycast(end, -hinge.up, out var hit, 6f, PhysicsLayers.StaticsMask | PhysicsLayers.ShipsMask, QueryTriggerInteraction.Ignore))
                    room = Mathf.Min(room, hit.distance);
            }
            if (room == float.MaxValue) return 0f;
            float gap = aircraft.speed > 1.5f ? RollGap : ToeGap;
            return Mathf.Asin(Mathf.Clamp((room - gap) / length, 0f, .27f)) * Mathf.Rad2Deg;
        }

        void Pose()
        {
            if (!ramp) return;
            var row = RigFrames.Row("C17_Ramp");
            ramp.localRotation = Quaternion.Euler(row.rest + (Rig.RampSlope + slope) * RampShare, 0f, 0f);
            var door = RigFrames.Row("C17_AftDoor");
            if (aft) aft.localRotation = Quaternion.Euler(door.rest + door.full * DoorShare, 0f, 0f);
            // On the ground the toes fold out in line with the ramp. In the air they lie flat on it, so that nothing stands in the way of a load.
            float share = Ease((openAmount - ToesLate) / (1f - ToesLate));
            var toe = RigFrames.Row("C17_RampToe_L");
            float angle = toe.full == 0f ? 0f : Mathf.Lerp(toe.full - 180f, toe.full, toesOut) * share;
            if (toeL) toeL.localRotation = Quaternion.Euler(toe.rest + angle, 0f, 0f);
            if (toeR) toeR.localRotation = Quaternion.Euler(toe.rest + angle, 0f, 0f);
        }
        float toesOut;

        protected override void FixedUpdate()
        {
            if (Lost) { Latched = false; openTimer = 0f; Moving = false; enabled = false; return; }
            float dt = Time.fixedDeltaTime;
            openTimer -= dt;
            if (Latched && (aircraft.disabled || !Grounded && aircraft.speed > AirShut || aircraft.radarAlt <= 5f && aircraft.speed > GroundRoll)) Latched = false;
            bool open = Latched || openTimer > 0f;
            if (Time.time >= lookAgain) { lookAgain = Time.time + .1f; measured = Reach(); }
            bool ground = Grounded;
            if (openAmount <= ToesLate) toesOut = ground ? 1f : 0f;      // never through the ramp from one side to the other while it is open
            slope = openAmount <= RampLate ? measured : Mathf.MoveTowards(slope, measured, 12f * dt);
            openAmountPrev = openAmount;
            openAmount = Mathf.MoveTowards(openAmount, open ? 1f : 0f, dt / Seconds);
            Moving = openAmount != openAmountPrev;
            Pose();
            Shells();
            if (openAmount <= 0f && !open) enabled = false;
        }

        // An open leaf has no contact hull: it would stand in the ground or in the way of the load. Both physics modes, and again when the
        // native code has switched the hulls on. Before a hull comes back, all contacts with the rest of the aircraft are taken off it.
        void Shells()
        {
            bool off = openAmount > .02f;
            foreach (var leaf in leaves)
            {
                if (!leaf) continue;
                if (off) { if (leaf.enabled) leaf.enabled = false; }
                else if (leavesOff) { leaf.enabled = true; if (contacts) contacts.Release(leaf); }
            }
            leavesOff = off;
        }
    }
}
