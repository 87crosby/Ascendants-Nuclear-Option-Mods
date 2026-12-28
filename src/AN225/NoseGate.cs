using UnityEngine;

namespace AN225
{
    /// <summary>
    /// The lifting nose and the folding ramp behind it. For loading and for show: units always leave over the rear ramp. It opens only on a parked
    /// aircraft, nose first, then the ramp unfolds panel by panel. When the aircraft rolls, both shut by themselves, faster than they opened.
    /// Only transforms move, so it works in both physics modes and far from the camera. The game has no message for it: other machines
    /// do not see a nose that somebody else opened.
    /// </summary>
    public sealed class NoseGate : MonoBehaviour, INoseDoor
    {
        const float NoseSeconds = 11f, RampSeconds = 11f, Hurry = 3f;      // s; the hurry factor counts while the aircraft rolls
        const float Parked = 1f, Rolling = 1.5f;                           // m/s
        const float Reach = 7.3f, Trim = 4f;                               // m from the ramp hinge to its tip; most degrees that the ramp follows the ground
        const float Hinge = -2.57f - Rig.Ground;                           // height of the ramp hinge over the ground that the art was drawn for

        public Aircraft aircraft;
        public UnitPart nose, cockpit;
        public Transform visor, panel0, panel1, panel2, jack;
        float lift, unfold, trim, wantedTrim, lookAgain;
        bool wanted, hurried;

        internal static NoseGate Install(Aircraft a)
        {
            var gate = a.gameObject.AddComponent<NoseGate>();
            gate.aircraft = a;
            gate.nose = Rigging.Part(RigFrames.Row("AN225_Visor").owner);
            gate.cockpit = Rigging.Part(RigFrames.Row("AN225_NoseRamp0").owner);
            gate.visor = Rigging.Node("AN225_Visor");
            gate.panel0 = Rigging.Node("AN225_NoseRamp0");
            gate.panel1 = Rigging.Node("AN225_NoseRamp1");
            gate.panel2 = Rigging.Node("AN225_NoseRamp2");
            gate.jack = Rigging.Node("AN225_NoseJack");
            return gate;
        }

        bool Lost => !nose || nose.IsDetached() || !cockpit || cockpit.IsDetached() || !visor;
        bool GearDown => aircraft.gearDeployed && aircraft.gearState == LandingGear.GearState.LockedExtended;
        bool OnGround => aircraft.radarAlt < 1.5f;

        public float Open => lift;
        public float Ramp => unfold;
        public string State => Lost ? "LOST" : lift <= 0f ? wanted ? "OPENING" : "LOCKED" : !wanted ? "CLOSING" : unfold >= 1f ? "OPEN" : "OPENING";
        public string Refusal
        {
            get
            {
                if (Lost) return "NOSE LOST";
                if (!aircraft || aircraft.disabled) return "NO POWER";
                if (wanted) return null;                        // shutting always works
                if (!OnGround || aircraft.speed > Parked) return "NOT PARKED";
                return GearDown ? null : "GEAR UP";
            }
        }
        public void Toggle()
        {
            string no = Refusal;
            if (no != null) { Hold.Of(aircraft)?.Tell("NOSE: " + no); return; }
            wanted = !wanted;
            hurried = false;
        }

        void Update()
        {
            if (!aircraft || !wanted && lift <= 0f) return;
            if (Lost) { wanted = false; return; }               // what is left stays as it was torn
            if (wanted && (aircraft.speed > Rolling || !OnGround || !GearDown || aircraft.disabled))
            {
                wanted = false;
                hurried = true;
                Hold.Of(aircraft)?.Tell("NOSE: CLOSING");
            }
            float dt = Time.deltaTime * (hurried ? Hurry : 1f);
            if (wanted)
            {
                if (lift < 1f) lift = Mathf.MoveTowards(lift, 1f, dt / NoseSeconds);
                else unfold = Mathf.MoveTowards(unfold, 1f, dt / RampSeconds);
            }
            else if (unfold > 0f) unfold = Mathf.MoveTowards(unfold, 0f, dt / RampSeconds);
            else lift = Mathf.MoveTowards(lift, 0f, dt / NoseSeconds);
            if (Time.time >= lookAgain) { lookAgain = Time.time + .25f; wantedTrim = Ground(); }
            trim = unfold <= 0f ? wantedTrim : Mathf.MoveTowards(trim, wantedTrim, 2f * Time.deltaTime);
            Pose();
        }

        static float Ease(float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));

        /// <summary>Turn of the three panels for a share of the travel: the stack comes down on its jack, then the second and the third panel turn over.</summary>
        internal static void Panels(float share, out float first, out float second, out float third)
        {
            first = Ease(share / .5f);
            second = Ease((share - .46f) / .32f);
            third = Ease((share - .76f) / .24f);
        }

        // The legs of the gear stand deeper or higher with the load, and the apron is not always flat.
        float Ground()
        {
            var hinge = panel0.parent;
            var root = aircraft.transform;
            var from = hinge.position + root.forward * Reach + root.up * .5f;
            if (!Physics.Raycast(from, -root.up, out var hit, 6f, PhysicsLayers.StaticsMask | PhysicsLayers.ShipsMask, QueryTriggerInteraction.Ignore)) return 0f;
            return Mathf.Clamp(Mathf.Asin(Mathf.Clamp((hit.distance - .5f - Hinge) / Reach, -.2f, .2f)) * Mathf.Rad2Deg, -Trim, Trim);
        }

        void Pose()
        {
            RigFrames.Set(visor, RigFrames.Row("AN225_Visor"), Vector3.zero, Ease(lift));
            Panels(unfold, out float first, out float second, out float third);
            if (panel0)
            {
                var row = RigFrames.Row("AN225_NoseRamp0");
                panel0.localRotation = Quaternion.Euler(row.rest + (row.full + trim) * first, 0f, 0f);
            }
            if (jack) RigFrames.Set(jack, RigFrames.Row("AN225_NoseJack"), Vector3.zero, first);
            if (panel1) RigFrames.Set(panel1, RigFrames.Row("AN225_NoseRamp1"), Vector3.zero, second);
            if (panel2) RigFrames.Set(panel2, RigFrames.Row("AN225_NoseRamp2"), Vector3.zero, third);
        }
    }
}
