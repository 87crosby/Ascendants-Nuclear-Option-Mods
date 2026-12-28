using System;
using System.Collections.Generic;
using UnityEngine;

namespace KC46
{
    // Pratt & Whitney PW4062, one engine. Static thrust and height curve come from Flight.cs, the loss with speed and the
    // fuel flow from EngineRating.cs, the speed knee from FlightLimits.cs.
    internal static class PowerPlant
    {
        // Static start values. EngineRating replaces them within a tenth of a second.
        // Idle thrust is .15 x idle / (full - idle) = 3.75 %, so that a light aircraft can slow down on the glide path.
        internal const float IdleFlow = .180f, FullFlow = 2.833f;
        internal const float IdleRpm = 600f, FullRpm = 3000f, SpoolRate = 400f, StartRate = 110f;
        internal const float MinDensity = .05f;                 // flame-out above about 22 km
        internal const float FlameHp = 55f;
        internal const float ExitStation = 21.87f;              // end of the core nozzle, on the drawn engine axis
        internal const float FanStep = 4.4f, TurbineStep = 3.4f;    // degrees a frame beyond whole pitches, under half a blade pitch
        internal const float FanBlades = 38f, TurbineBlades = 48f;
        internal const float FanTurn = 1400f, TurbineTurn = 2500f;  // degrees a second at full power: 233 rpm, a fifteenth of the real fan
    }

    internal static partial class Flight
    {
        // One native engine per side: the Turbojet of the donor on engine_, its JetNozzle on nozzle_. The thrust pushes engine_,
        // whose link is rated for it. Inlet, engine and nozzle are all critical, so losing one of them stops this engine only.
        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var engine = parts["engine_" + side];
            var tailpipe = parts["nozzle_" + side];
            var inlet = parts["intake_" + side];
            var jet = engine.GetComponent<Turbojet>();
            var nozzle = tailpipe.GetComponent<JetNozzle>();
            if (!jet || !nozzle) throw new InvalidOperationException("The donor engine is missing on side " + side);
            var thrust = Read<Transform>(nozzle, "thrustTransform");
            var burners = Read<Array>(nozzle, "afterburners");
            // The donor's flame sits on the thrust marker, which also carries its haze and failure effect. Only the flame and its sound go:
            // without a burner nothing drives them any more. The other engine sounds are on engine_, intake_ and the root.
            foreach (var burner in burners)
            {
                foreach (var name in new[] { "nozzleGlowRenderer", "flameRenderer" })
                {
                    var flat = Read<Renderer>(burner, name);
                    if (!flat) continue;
                    flat.forceRenderingOff = true;
                    if (flat.TryGetComponent<MeshFilter>(out var filter)) filter.sharedMesh = null;
                }
                foreach (var name in new[] { "source", "distantSource" })
                {
                    var sound = Read<AudioSource>(burner, name);
                    if (sound) { sound.playOnAwake = false; sound.volume = 0f; sound.enabled = false; }
                }
            }

            var fan = Rotor("Fan", side);
            var turbine = Rotor("Turbine", side);
            var axis = engine.transform.position;
            axis = root.InverseTransformPoint(fan ? fan.parent.position : axis);
            // The engine is toed in and tilted, so the exit lies on the axis of the fan and not straight behind it.
            var along = fan ? RigFrames.Row(fan.name).axis : Vector3.back;
            var exit = root.TransformPoint(axis + along * ((Rig.Datum - PowerPlant.ExitStation - axis.z) / along.z));
            string outletRow = "KC46_Exhaust_" + side;
            if (Rigging.IsRow(outletRow)) exit = Rigging.Node(outletRow).position;
            // Haze that does not hang on the marker keeps its direction against it and comes along.
            var haze = Haze(nozzle);
            var hazeTurn = haze ? Quaternion.Inverse(thrust.rotation) * haze.rotation : Quaternion.identity;
            thrust.SetParent(tailpipe.transform, false);
            thrust.localScale = Vector3.one;
            thrust.name = "KC46_Thrust_" + side;
            thrust.SetPositionAndRotation(exit, root.rotation);
            if (haze) { haze.SetParent(thrust, true); haze.localPosition = Vector3.zero; haze.localRotation = hazeTurn; }

            // Crew count from the left wing.
            Put(jet, "failureMessage", "ENGINE " + (sign < 0 ? 1 : 2) + " FIRE");
            jet.maxThrust = DryThrust;
            jet.damageFactor = 1f;
            Put(jet, "minRPM", PowerPlant.IdleRpm);
            Put(jet, "maxRPM", PowerPlant.FullRpm);
            Put(jet, "spoolRate", PowerPlant.SpoolRate);
            Put(jet, "startupRate", PowerPlant.StartRate);
            Put(jet, "maxSpeed", ThrustKnee);
            Put(jet, "throttleRemap", new Vector2(0f, 1f));
            Put(jet, "fuelConsumptionMin", PowerPlant.IdleFlow);
            Put(jet, "fuelConsumptionMax", PowerPlant.FullFlow);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", PowerPlant.FlameHp);
            Put(jet, "criticalParts", new[] { engine, tailpipe, inlet });
            Put(jet, "minDensity", PowerPlant.MinDensity);
            Put(jet, "altitudeThrust", AltitudeThrust());
            Put(jet, "nozzles", new[] { nozzle });
            Put(nozzle, "part", engine);
            Put(nozzle, "engine", null);
            Put(nozzle, "turbojet", jet);
            Put(nozzle, "thrustTransform", thrust);
            Put(nozzle, "thrustProportion", 1f);
            Put(nozzle, "vectorTransforms", Array.Empty<Transform>());
            Put(nozzle, "afterburners", Array.CreateInstance(burners.GetType().GetElementType(), 0));

            var fx = engine.gameObject.AddComponent<EngineVisuals>();
            fx.aircraft = root.GetComponent<Aircraft>();
            fx.engine = engine; fx.inlet = inlet; fx.tailpipe = tailpipe;
            fx.jet = jet;
            fx.nozzle = nozzle;
            fx.sign = sign;
            fx.fan = fan;
            fx.turbine = turbine;
        }

        static Transform Haze(JetNozzle nozzle)
        {
            try { var part = Read<ParticleSystem>(Read<object>(nozzle, "heatHaze"), "system"); return part ? part.transform : null; }
            catch (Exception e) { Rigging.Log("engine haze: " + e.Message); return null; }
        }

        static Transform Rotor(string kind, string side)
        {
            foreach (var name in new[] { "KC46_" + kind + "_" + side, "KC46_" + kind + "_0_" + side })
                if (Rigging.IsRow(name)) return Rigging.Node(name);
            Rigging.Log("the rig has no " + kind + " on side " + side + ", it is drawn still");
            return null;
        }
    }

    // One per engine, on engine_. Reads the native engine and turns the rotors. It never writes thrust or fuel.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbojet jet;
        public JetNozzle nozzle;
        public UnitPart engine, inlet, tailpipe;
        public Transform fan, turbine;
        public int sign;
        public float spool;                         // read by the tests
        float fanSpeed, turbineSpeed, fanPhase, turbinePhase;

        // Blades that move on by more than half a pitch between two frames seem to turn backwards. Whole pitches do not show, so only
        // what is left of them is limited: the spiral on the spinner keeps its speed at any frame rate.
        static float Step(float want, float pitch, float most) => want - Mathf.Max(0f, Mathf.Repeat(want, pitch) - most);

        static float Coast(float now, float target, float dt) => Mathf.MoveTowards(now, target, dt * (target > now ? 2f : .11f));

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            bool live = aircraft && engine && !engine.IsDetached() && jet && nozzle && jet.isActiveAndEnabled;
            spool = live ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            // Rotors run down slowly by themselves after a flame-out or a separation. The visual rate is compressed so that
            // blades stay readable.
            // The air keeps the big fan of a dead engine turning in flight.
            float wind = aircraft && engine && !engine.IsDetached() ? .16f * Mathf.Clamp01((aircraft.speed - 40f) / 160f) : 0f;
            fanSpeed = Coast(fanSpeed, inlet && !inlet.IsDetached() ? Mathf.Max(spool, wind) : 0f, dt);
            turbineSpeed = Coast(turbineSpeed, tailpipe && !tailpipe.IsDetached() ? spool : 0f, dt);
            if (fan && fanSpeed > .001f)
            {
                fanPhase = Mathf.Repeat(fanPhase + Step(fanSpeed * dt * PowerPlant.FanTurn, 360f / PowerPlant.FanBlades, PowerPlant.FanStep), 360f);
                fan.localRotation = Quaternion.Euler(fanPhase, 0f, 0f);
            }
            if (turbine && turbineSpeed > .001f)
            {
                turbinePhase = Mathf.Repeat(turbinePhase + Step(turbineSpeed * dt * PowerPlant.TurbineTurn, 360f / PowerPlant.TurbineBlades, PowerPlant.TurbineStep), 360f);
                turbine.localRotation = Quaternion.Euler(turbinePhase, 0f, 0f);
            }
        }
    }
}
