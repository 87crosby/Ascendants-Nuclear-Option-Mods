using HarmonyLib;
using UnityEngine;

namespace UH1Y
{
    // The skid has no springs of its own. Its two legs bend, so the tube rises and moves outward under load. Each leg turns
    // here about its root in the belly and the tube follows both feet. Everything hangs from the breakaway hinge of
    // the aft contact, so a broken skid stays together.
    [DefaultExecutionOrder(-1000)]
    public sealed class GearVisuals : MonoBehaviour
    {
        internal static readonly AccessTools.FieldRef<LandingGear, float> Compression = AccessTools.FieldRefAccess<LandingGear, float>("compressionDistance");
        public Aircraft aircraft;
        public LandingGear aft, fore;
        public Transform frontLeg, aftLeg, tube;
        // Authored ground stance in hinge space.
        public Vector3 frontRoot, frontFoot, aftRoot, aftFoot;
        public float frontShare, aftShare;

        static Transform Child(Transform parent, Vector3 at, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = at;
            return t;
        }

        internal static void Bind(Airframe frame, Aircraft aircraft, string owner, Transform hinge, LandingGear aft, LandingGear fore)
        {
            var g = hinge.gameObject.AddComponent<GearVisuals>();
            g.aircraft = aircraft; g.aft = aft; g.fore = fore;
            float side = owner == "GearL" ? -1f : 1f;
            Vector3 Local(Vector3 art) => hinge.InverseTransformPoint(frame.World(Dims.Mirror(art, side)));
            g.frontRoot = Local(Dims.LegFrontRoot); g.frontFoot = Local(Dims.LegFrontEnd);
            g.aftRoot = Local(Dims.LegAftRoot); g.aftFoot = Local(Dims.LegAftEnd);
            g.frontShare = Mathf.InverseLerp(Dims.SkidAft, Dims.SkidFore, Dims.LegFrontEnd.z);
            g.aftShare = Mathf.InverseLerp(Dims.SkidAft, Dims.SkidFore, Dims.LegAftEnd.z);
            frame.links.Add(owner + ".Arm", g.frontLeg = Child(hinge, g.frontRoot, owner + "_Arm"));
            frame.links.Add(owner + ".Strut", g.aftLeg = Child(hinge, g.aftRoot, owner + "_Strut"));
            frame.links.Add(owner + ".Axle", g.tube = Child(hinge, g.aftFoot, owner + "_Axle"));
        }

        // Turn a leg until its foot has risen by the given height.
        static Vector3 Bend(Transform leg, Vector3 root, Vector3 foot, float rise)
        {
            var arm = foot - root;
            float turn = rise / arm.x;
            for (int i = 0; i < 2; i++)
                turn -= (arm.x * Mathf.Sin(turn) + arm.y * Mathf.Cos(turn) - arm.y - rise) / (arm.x * Mathf.Cos(turn) - arm.y * Mathf.Sin(turn));
            leg.localPosition = root;
            leg.localRotation = Quaternion.AngleAxis(turn * Mathf.Rad2Deg, Vector3.forward);
            return root + leg.localRotation * arm;
        }

        internal void Pose(float aftRise, float foreRise)
        {
            var front = Bend(frontLeg, frontRoot, frontFoot, Mathf.Lerp(aftRise, foreRise, frontShare));
            var back = Bend(aftLeg, aftRoot, aftFoot, Mathf.Lerp(aftRise, foreRise, aftShare));
            tube.localPosition = back;
            tube.localRotation = Quaternion.FromToRotation(frontFoot - aftFoot, front - back);
        }

        void Pose()
        {
            // Broken off: keep the last shape.
            if (!aft || !fore) return;
            // A contact of another player's aircraft does not step here.
            bool resting = aircraft && aircraft.radarAlt < Airframe.RootHeight + .15f;
            float Rise(LandingGear gear) => (gear.enabled ? Compression(gear) : resting ? Airframe.Settled : 0f) - Airframe.Settled;
            Pose(Rise(aft), Rise(fore));
        }

        // The native contacts step in FixedUpdate. Cover previews and spawning
        // too, before any late camera pass.
        void OnEnable() => Pose();
        void Update() => Pose();
        void LateUpdate() => Pose();
    }
}
