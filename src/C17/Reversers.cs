using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace C17
{
    /// <summary>
    /// Thrust reversers of the four engines. The game has none, so each running engine gets a force against its own direction of flight on
    /// the ground. They open by themselves with the lift dump: power lever at idle, wheels on the runway, brakes on, and stow at walking
    /// pace. Player and AI use the same inputs. The engine page and the sleeves of the nacelles read Amount.
    /// </summary>
    public sealed class Reversers : MonoBehaviour
    {
        // Share of the rated thrust at the present speed that pushes backwards. A turbofan of this kind gives a third to a half of it.
        internal const float ReverseShare = .38f;
        internal const float ReverseRate = .55f, StowRate = .8f;       // per second: spool-up and sleeve together
        internal const float ReverseFrom = 26f, ReverseGone = 13f;     // m/s: fades out below, or the engines eat their own dust
        const float BrakeAsk = .3f;
        public Aircraft aircraft;
        public EngineVisuals[] engines;
        public Spoilers spoilers;
        public Transform[] sleeves;
        public Vector3[] slides;
        /// <summary>0 stowed .. 1 open.</summary>
        public float Amount { get; private set; }
        ControlInputs inputs;
        float shown;
        static readonly AccessTools.FieldRef<Turbojet, bool> Operable = AccessTools.FieldRefAccess<Turbojet, bool>("operable");

        internal static void Install(Aircraft a)
        {
            var unit = a.gameObject.AddComponent<Reversers>();
            unit.aircraft = a;
            unit.spoilers = a.GetComponent<Spoilers>();
            unit.engines = a.GetComponentsInChildren<EngineVisuals>(true).OrderBy(e => e.number).ToArray();
            if (unit.engines.Length != PowerPlant.Slots.Length) throw new InvalidOperationException("C-17 engines: " + unit.engines.Length);
            var rows = unit.engines.Select(e => "C17_Reverser_" + e.tailpipe.name).Where(Rigging.IsRow).ToArray();
            unit.sleeves = rows.Select(Rigging.Node).ToArray();
            unit.slides = rows.Select((r, i) => RigFrames.Slide(a.transform, unit.sleeves[i], r)).ToArray();
        }

        void Awake() => inputs = aircraft.GetInputs();

        void FixedUpdate()
        {
            bool open = spoilers && spoilers.Dumping && inputs.brake > BrakeAsk && aircraft.speed > ReverseGone;
            Amount = Mathf.MoveTowards(Amount, open ? 1f : 0f, (open ? ReverseRate : StowRate) * Time.fixedDeltaTime);
            if (Amount <= 0f || !aircraft.LocalSim) return;
            float push = ReverseShare * Amount * Mathf.InverseLerp(ReverseGone, ReverseFrom, aircraft.speed);
            if (push <= 0f) return;
            foreach (var e in engines)
            {
                if (!Running(e)) continue;
                var part = e.engine;
                // As one body the aircraft has a single Rigidbody; the place of the force is given in both cases.
                if (part.rb) part.rb.AddForceAtPosition(e.thrust.forward * (-push * e.jet.maxThrust), e.thrust.position);
            }
        }
        /// <summary>Still on the aircraft and not out for good: such an engine follows the throttle.</summary>
        internal static bool Answers(EngineVisuals e) => e && e.jet && e.engine && !e.engine.IsDetached() && Operable(e.jet);
        static bool Running(EngineVisuals e) => Answers(e) && e.tailpipe && !e.tailpipe.IsDetached()
            && e.thrust && e.jet.GetRPMRatio() > .1f;

        void LateUpdate()
        {
            if (Amount == shown) return;
            shown = Amount;
            for (int i = 0; i < sleeves.Length; i++) if (sleeves[i]) sleeves[i].localPosition = slides[i] * shown;
        }
    }
}
