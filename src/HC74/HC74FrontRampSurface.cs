// HC74FrontRampSurface (lane runtime-A1, R3): kinematic Rigidbody + 2 BoxColliders on the deployed front-ramp sections 2-3 while
// parked with the leaves down; removed before the leaves fold (any close request leaves the sequencer Open state first, and this
// feature runs right after the door controller in the same frame). Ignores the own airframe colliders. Geometry and the
// "wanted" rule in Logic/HC74FrontRampSurfaceLogic.cs (config doors.front_ramp.leaves_surface_sz, width_m, leaf3_trim_max_deg).
// The body is a scene root (not under a part: complex physics makes every part a scene root with its own Rigidbody,
// HC74AircraftController.HC74PartMap note) that follows the aircraft root with MovePosition / MoveRotation in FixedUpdate.
using System;
using System.Collections.Generic;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    public sealed class HC74FrontRampSurface : HC74Feature
    {
        readonly HC74FrontSurfaceSettings settings;
        GameObject body;
        Rigidbody rb;
        readonly List<Collider> boxes = new List<Collider>();

        /// <summary>Section-3 toe trim (deg, positive = toe down), within leaf3_trim_max_deg. R3: 0 [I: the ground raycast trim
        /// is a final-pass item; the leaves are posed at the drawn deployed line].</summary>
        public float Leaf3TrimDeg { get; private set; }
        public bool Present => body != null;

        public HC74FrontRampSurface(HC74AircraftController owner) : base(owner, "FrontRampSurface")
        {
            settings = HC74FrontSurfaceSettings.From(owner.Config);
        }

        public override bool Enabled => owner.Mode == HC74SimMode.Local && HC74Plugin.On(HC74A1Switches.FrontRampSurface);

        protected override void FrameStep(float dt) => Sync();

        /// <summary>Evaluate now (also called by the door controller right before its sequencer step, so a close request removes
        /// the surface before any leaf moves).</summary>
        internal void Sync()
        {
            if (Failed || !Enabled) return;
            var doors = owner.Doors;
            bool wanted = doors != null && !doors.Failed && doors.Enabled &&
                          HC74FrontRampSurfaceLogic.Wanted(Aircraft.IsLanded(), doors.Front.State, doors.Front.Leaf2, doors.Front.Leaf3);
            if (wanted && body == null) Create();
            else if (!wanted && body != null) Remove();
        }

        protected override void FixedStep(float dt)
        {
            if (rb == null) return;
            var root = Aircraft.transform;
            rb.MovePosition(root.position);
            rb.MoveRotation(root.rotation);
        }

        void Create()
        {
            var root = Aircraft.transform;
            var specs = HC74FrontRampSurfaceLogic.Boxes(settings, Leaf3TrimDeg);
            body = new GameObject((owner.Config?.AircraftKey ?? HC74Names.DefinitionKey) + "_FrontRampSurface");
            body.transform.SetPositionAndRotation(root.position, root.rotation);
            var frontPart = owner.Parts.Find(owner.Config?.Names?.FrontRamp ?? HC74Names.FrontRamp);
            int layer = frontPart != null ? frontPart.gameObject.layer : Aircraft.gameObject.layer;   // same layer as section 1 [I]
            body.layer = layer;
            rb = body.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            for (int k = 0; k < specs.Length; k++)
            {
                var s = specs[k];
                var go = new GameObject(body.name + "_S" + (k + 2));
                go.layer = layer;
                go.transform.SetParent(body.transform, false);
                go.transform.localPosition = new Vector3(s.Cx, s.Cy, s.Cz);
                go.transform.localRotation = Quaternion.Euler(s.PitchDeg, 0f, 0f);
                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(s.Sx, s.Sy, s.Sz);
                boxes.Add(box);
            }
            // never collide with the own airframe (the surface overlaps section 1 and the keel at the hinge)
            foreach (var p in Aircraft.partLookup)
            {
                if (p == null) continue;
                foreach (var c in p.GetComponentsInChildren<Collider>(true))
                    foreach (var b in boxes) Physics.IgnoreCollision(c, b, true);
            }
            HC74Log.Verbose($"{owner.DisplayName}: front ramp walking surface on ({specs.Length} boxes).");
        }

        void Remove()
        {
            boxes.Clear();
            rb = null;
            if (body != null) UnityEngine.Object.Destroy(body);
            body = null;
        }

        protected override void RestoreNative() => Remove();
        protected override void ReleaseOnTeardown() => Remove();
    }
}
