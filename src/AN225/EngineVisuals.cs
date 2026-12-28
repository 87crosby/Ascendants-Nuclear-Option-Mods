using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace AN225
{
    // Progress D-18T, one of six. Static thrust and height curve come from Flight.cs, the loss with speed and the
    // fuel flow from EngineRating.cs, the speed knee from FlightLimits.cs.
    internal static class PowerPlant
    {
        // Static start values. EngineRating replaces them within a tenth of a second.
        // Idle thrust is .15 x idle / (full - idle) = 3.75 %, so that a light aircraft can slow down on the glide path.
        internal const float IdleFlow = .160f, FullFlow = 2.306f;
        internal const float IdleRpm = 600f, FullRpm = 3000f, SpoolRate = 320f, StartRate = 110f;       // idle to full in 7.5 s
        internal const float MinDensity = .05f;                 // flame-out above about 22 km
        internal const float FlameHp = 55f;
        internal const float FanToExit = 4.88f;                 // from the fan to the end of the core nozzle, along the drawn engine axis
        internal const float FanStep = 4.4f, TurbineStep = 3.4f;    // degrees a frame beyond whole pitches, under half a blade pitch
        internal const float FanBlades = 33f, TurbineBlades = 44f;
        internal const float FanTurn = 1300f, TurbineTurn = 2300f;  // degrees a second at full power: 217 rpm, a fifteenth of the real fan
        // Six engines sound together where the donor has two, and a wide slow fan is deeper than the one of a fighter.
        internal const float Loudness = .5f, Depth = .8f;
        /// <summary>Engine parts from the left wing tip to the right one: engine 1 to 6 of the crew.</summary>
        internal static readonly string[] Slots = { "3_L", "2_L", "_L", "_R", "2_R", "3_R" };
    }

    internal static partial class Flight
    {
        /// <summary>
        /// Six native engines. The donor has a Turbojet on engine_ and a JetNozzle on nozzle_ of each side: they stay the inner engines,
        /// and the middle and outer ones are new components with the same settings. Each jet has one nozzle, because a jet gives its full
        /// thrust to every nozzle of its list. The thrust pushes the engine part, whose link is rated for it. Intake, engine and nozzle
        /// are all critical, so losing one of them stops this engine only.
        /// </summary>
        static void Propulsion(Transform root, Dictionary<string, UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                var jet = parts["engine_" + side].GetComponent<Turbojet>();
                var nozzle = parts["nozzle_" + side].GetComponent<JetNozzle>();
                if (!jet || !nozzle) throw new InvalidOperationException("The donor engine is missing on side " + side);
                Quench(nozzle);
                var marker = Read<Transform>(nozzle, "thrustTransform");
                var haze = Read<ParticleSystem>(Read<object>(nozzle, "heatHaze"), "system");
                // Haze that does not hang on the marker keeps its direction against it and comes along.
                if (haze && !haze.transform.IsChildOf(marker)) haze.transform.SetParent(marker, true);
                // The new engines first: they copy what the donor engine still has.
                foreach (var slot in new[] { "2_", "3_" })
                {
                    var twinJet = Twin(jet, parts["engine" + slot + side].gameObject);
                    var twinNozzle = Twin(nozzle, parts["nozzle" + slot + side].gameObject);
                    // The game writes pitch and volume of these every step, so each engine needs two of its own.
                    foreach (var name in new[] { "turbineSpoolAudio", "turbineIntakeAudio" })
                        Put(twinJet, name, Voice(Read<AudioSource>(jet, name), twinJet.gameObject));
                    var twin = UnityEngine.Object.Instantiate(marker.gameObject, parts["nozzle" + slot + side].transform, true).transform;
                    Engine(root, parts, slot + side, twinJet, twinNozzle, twin);
                }
                Engine(root, parts, "_" + side, jet, nozzle, marker);
            }
            CockpitSources(root, parts);
        }

        // The flame of the donor sits on the thrust marker, which also carries its haze. Only the flame and its sound go: without a burner
        // nothing drives them any more.
        static void Quench(JetNozzle nozzle)
        {
            var burners = Read<Array>(nozzle, "afterburners");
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
            Put(nozzle, "afterburners", Array.CreateInstance(burners.GetType().GetElementType(), 0));
        }

        // A second component with the values and assets of the first. What points into the donor's own hierarchy is set by the caller.
        static T Twin<T>(T basis, GameObject owner) where T : MonoBehaviour
        {
            if (owner.GetComponent<T>()) throw new InvalidOperationException("Two engines on " + owner.name);
            var copy = owner.AddComponent<T>();
            foreach (var field in typeof(T).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.IsLiteral || field.IsInitOnly || typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                field.SetValue(copy, field.GetValue(basis));
            }
            return copy;
        }

        static AudioSource Voice(AudioSource basis, GameObject owner)
        {
            if (!basis) throw new InvalidOperationException("The donor engine has no turbine sound");
            var s = owner.AddComponent<AudioSource>();
            s.clip = basis.clip; s.outputAudioMixerGroup = basis.outputAudioMixerGroup;
            s.loop = basis.loop; s.playOnAwake = basis.playOnAwake; s.priority = basis.priority;
            s.spatialBlend = basis.spatialBlend; s.spread = basis.spread; s.dopplerLevel = basis.dopplerLevel;
            s.minDistance = basis.minDistance; s.maxDistance = basis.maxDistance; s.rolloffMode = basis.rolloffMode;
            if (s.rolloffMode == AudioRolloffMode.Custom)
                s.SetCustomCurve(AudioSourceCurveType.CustomRolloff, basis.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
            s.pitch = basis.pitch; s.volume = 0f;
            return s;
        }

        // slot: _L, 2_L, 3_L, _R, 2_R or 3_R.
        static void Engine(Transform root, Dictionary<string, UnitPart> parts, string slot, Turbojet jet, JetNozzle nozzle, Transform thrust)
        {
            int number = Array.IndexOf(PowerPlant.Slots, slot);
            var engine = parts["engine" + slot];
            var tailpipe = parts["nozzle" + slot];
            var inlet = parts["intake" + slot];
            var fan = Rotor("AN225_Fan_engine" + slot);
            var turbine = Rotor("AN225_Turbine_engine" + slot);
            // The engine is toed in and tilted, so the exit lies on the axis of the fan and not straight behind it.
            var axis = root.InverseTransformPoint(fan.parent.position);
            var exit = root.TransformPoint(axis + RigFrames.Row(fan.name).axis * PowerPlant.FanToExit);
            // heatHaze is a struct: this is a copy, written back below.
            var heat = Read<object>(nozzle, "heatHaze");
            var haze = Read<ParticleSystem>(heat, "system");
            if (haze && !haze.transform.IsChildOf(thrust)) haze = thrust.GetComponentsInChildren<ParticleSystem>(true).FirstOrDefault(p => p.name == haze.name);
            thrust.SetParent(tailpipe.transform, false);
            thrust.localScale = Vector3.one;
            thrust.name = "AN225_Thrust_" + (number + 1);
            thrust.SetPositionAndRotation(exit, root.rotation);
            if (haze) haze.transform.localPosition = Vector3.zero; else Rigging.Log("no heat haze on engine " + (number + 1));
            Put(heat, "system", haze);
            Put(nozzle, "heatHaze", heat);

            // Crew count from the left wing.
            Put(jet, "failureMessage", "ENGINE " + (number + 1) + " FIRE");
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
            Put(jet, "turbineAudioVolume", Read<float>(jet, "turbineAudioVolume") * PowerPlant.Loudness);
            Put(jet, "turbineAudioBasePitch", Read<float>(jet, "turbineAudioBasePitch") * PowerPlant.Depth);
            Put(nozzle, "part", engine);
            Put(nozzle, "engine", null);
            Put(nozzle, "turbojet", jet);
            Put(nozzle, "thrustTransform", thrust);
            Put(nozzle, "thrustProportion", 1f);
            Put(nozzle, "vectorTransforms", Array.Empty<Transform>());

            var fx = engine.gameObject.AddComponent<EngineVisuals>();
            fx.aircraft = root.GetComponent<Aircraft>();
            fx.engine = engine; fx.inlet = inlet; fx.tailpipe = tailpipe;
            fx.jet = jet;
            fx.nozzle = nozzle;
            fx.thrust = thrust;
            fx.number = number;
            fx.fan = fan;
            fx.turbine = turbine;
        }

        // The donor cockpit lists its two engines for the head-down screen. All six belong there, left to right.
        static void CockpitSources(Transform root, Dictionary<string, UnitPart> parts)
        {
            foreach (var cabin in root.GetComponentsInChildren<global::Cockpit>(true))
                Put(cabin, "engineSources", PowerPlant.Slots.Select(s => parts["engine" + s].gameObject).ToArray());
        }

        static Transform Rotor(string name) => Rigging.Node(name);
    }

    // One per engine, on engine_. Reads the native engine and turns the rotors. It never writes thrust or fuel.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbojet jet;
        public JetNozzle nozzle;
        public UnitPart engine, inlet, tailpipe;
        public Transform fan, turbine, thrust;
        public int number;                          // 0 to 5 from the left wing tip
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
