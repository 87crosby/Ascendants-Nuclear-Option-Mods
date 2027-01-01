using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace BSO1
{
    // One of four medium-bypass turbofans without afterburner. Static thrust and height curve come from Flight.cs, the effect of speed and the
    // fuel flow from EngineRating.cs, the speed knee from FlightLimits.cs.
    internal static class PowerPlant
    {
        // Engines 1 to 4 as the crew counts them, from the left wing tip. Parts are engine, intake and nozzle with this ending.
        internal static readonly string[] Slots = { "O_L", "_L", "_R", "O_R" };
        // Static start values. EngineRating replaces them within a tenth of a second.
        // Idle thrust is .15 x idle / (full - idle) = 3.75 %, so that a light aircraft can slow down on the glide path.
        internal const float StartIdleFlow = .11f, StartFullFlow = 2.40f;
        internal const float IdleRpm = 600f, FullRpm = 3000f, SpoolRate = 430f, StartRate = 110f;
        internal const float MinDensity = .045f;                // flame-out above about 23 km
        internal const float FlameHp = 55f;
        internal const float ExitInner = 47.30f, ExitOuter = 48.50f;    // station of the nozzle ends, on the drawn engine axes
        internal const float FanStep = 6.5f, TurbineStep = 2.3f;    // degrees a frame beyond whole pitches, under half a blade pitch
        internal const float FanBlades = 24f, TurbineBlades = 52f;
        internal const float FanTurn = 1700f, TurbineTurn = 2500f;  // degrees a second at full power, far slower than the real fan
        // Four engines sound together where the donor has two, and a wider fan is deeper than the one of a fighter.
        internal const float Loudness = .65f, Depth = .88f;
    }

    internal static partial class Flight
    {
        /// <summary>
        /// Four native engines. The donor has a Turbojet on engine_ and a JetNozzle on nozzle_ of each side: they stay the inner engines, and
        /// the outer ones are new components with the same settings. Each jet has one nozzle, because a jet gives its full thrust to every
        /// nozzle of its list. The thrust pushes the engine part, whose link is rated for it. Intake, engine and nozzle are all critical, so
        /// losing one of them stops this engine only.
        /// </summary>
        static void Propulsion(Transform root, Dictionary<string, UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                var jet = parts["engine_" + side].GetComponent<Turbojet>();
                var nozzle = parts["nozzle_" + side].GetComponent<JetNozzle>();
                if (!jet || !nozzle) throw new InvalidOperationException("The donor engine is missing on side " + side);
                Quench(nozzle);
                // The outer engine first: it copies what the donor engine still has.
                var outerJet = Twin(jet, parts["engineO_" + side].gameObject);
                var outerNozzle = Twin(nozzle, parts["nozzleO_" + side].gameObject);
                foreach (var name in new[] { "turbineSpoolAudio", "turbineIntakeAudio" })
                    Put(outerJet, name, Voice(Read<AudioSource>(jet, name), outerJet.gameObject));
                var marker = Read<Transform>(nozzle, "thrustTransform");
                var haze = Read<ParticleSystem>(Read<object>(nozzle, "heatHaze"), "system");
                // Haze that does not hang on the marker keeps its direction against it and comes along.
                if (haze && !haze.transform.IsChildOf(marker)) haze.transform.SetParent(marker, true);
                var twin = UnityEngine.Object.Instantiate(marker.gameObject, parts["nozzleO_" + side].transform, true).transform;
                int number = side == "L" ? 1 : 2;
                Engine(root, parts, number, jet, nozzle, marker);
                Engine(root, parts, side == "L" ? 0 : 3, outerJet, outerNozzle, twin);
            }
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
        internal static T Twin<T>(T basis, GameObject owner) where T : MonoBehaviour
        {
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
            s.loop = basis.loop; s.playOnAwake = basis.playOnAwake;
            s.spatialBlend = basis.spatialBlend; s.spread = basis.spread; s.dopplerLevel = basis.dopplerLevel;
            s.minDistance = basis.minDistance; s.maxDistance = basis.maxDistance; s.rolloffMode = basis.rolloffMode;
            if (s.rolloffMode == AudioRolloffMode.Custom)
                s.SetCustomCurve(AudioSourceCurveType.CustomRolloff, basis.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
            s.pitch = basis.pitch; s.volume = 0f;
            return s;
        }

        // number: 0 to 3 from the left wing tip.
        static void Engine(Transform root, Dictionary<string, UnitPart> parts, int number, Turbojet jet, JetNozzle nozzle, Transform thrust)
        {
            string slot = PowerPlant.Slots[number];
            var engine = parts["engine" + slot];
            var tailpipe = parts["nozzle" + slot];
            var inlet = parts["intake" + slot];
            var fan = Rotor("BSO1_Fan_engine" + slot);
            var turbine = Rotor("BSO1_Turbine_engine" + slot);
            var axis = root.InverseTransformPoint(fan ? fan.parent.position : engine.transform.position);
            // The exit lies on the axis of the fan, whichever way the engine is tilted.
            var along = fan ? RigFrames.Row(fan.name).axis : Vector3.back;
            float station = number == 0 || number == 3 ? PowerPlant.ExitOuter : PowerPlant.ExitInner;
            var exit = root.TransformPoint(axis + along * ((Rig.Datum - station - axis.z) / along.z));
            var heat = Read<object>(nozzle, "heatHaze");
            var haze = Read<ParticleSystem>(heat, "system");
            if (haze && !haze.transform.IsChildOf(thrust)) haze = thrust.GetComponentsInChildren<ParticleSystem>(true).FirstOrDefault(p => p.name == haze.name);
            thrust.SetParent(tailpipe.transform, false);
            thrust.localScale = Vector3.one;
            thrust.name = "BSO1_Thrust_" + (number + 1);
            thrust.SetPositionAndRotation(exit, root.rotation);
            if (haze) haze.transform.localPosition = Vector3.zero; else Rigging.Log("no heat haze on engine " + (number + 1));
            Put(heat, "system", haze);
            Put(nozzle, "heatHaze", heat);

            Put(jet, "failureMessage", "ENGINE " + (number + 1) + " FIRE");
            jet.maxThrust = DryThrust;
            jet.damageFactor = 1f;
            Put(jet, "minRPM", PowerPlant.IdleRpm);
            Put(jet, "maxRPM", PowerPlant.FullRpm);
            Put(jet, "spoolRate", PowerPlant.SpoolRate);
            Put(jet, "startupRate", PowerPlant.StartRate);
            Put(jet, "maxSpeed", ThrustKnee);
            Put(jet, "throttleRemap", new Vector2(0f, 1f));
            Put(jet, "fuelConsumptionMin", PowerPlant.StartIdleFlow);
            Put(jet, "fuelConsumptionMax", PowerPlant.StartFullFlow);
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

        static Transform Rotor(string name)
        {
            if (Rigging.IsRow(name)) return Rigging.Node(name);
            Rigging.Log("the rig has no " + name + ", it is drawn still");
            return null;
        }
    }

    // One per engine, on its engine part. Reads the native engine and turns the rotors. It never writes thrust or fuel.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbojet jet;
        public JetNozzle nozzle;
        public UnitPart engine, inlet, tailpipe;
        public Transform fan, turbine, thrust;
        public int number;                          // 0 to 3 from the left wing tip
        public float spool;                         // read by the tests
        float fanSpeed, turbineSpeed, fanPhase, turbinePhase;

        static readonly HarmonyLib.AccessTools.FieldRef<Turbojet, bool> Operable = HarmonyLib.AccessTools.FieldRefAccess<Turbojet, bool>("operable");
        /// <summary>Still on the aircraft and not out for good: such an engine follows the throttle. An engine that burns or is shot up does not.</summary>
        internal static bool Running(Turbojet j) { var p = j ? j.GetComponentInParent<UnitPart>() : null; return p && !p.IsDetached() && Operable(j); }
        /// <summary>The same, asked of this component.</summary>
        internal static bool Answers(EngineVisuals e) => e && e.jet && e.engine && !e.engine.IsDetached() && Operable(e.jet);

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
            // The air keeps the fan of a dead engine turning in flight.
            float wind = aircraft && engine && !engine.IsDetached() ? .18f * Mathf.Clamp01((aircraft.speed - 60f) / 240f) : 0f;
            fanSpeed = Coast(fanSpeed, inlet && !inlet.IsDetached() ? Mathf.Max(spool, wind) : 0f, dt);
            turbineSpeed = Coast(turbineSpeed, tailpipe && !tailpipe.IsDetached() ? Mathf.Max(spool, .5f * wind) : 0f, dt);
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
