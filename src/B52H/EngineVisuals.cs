using System;
using System.Collections.Generic;
using UnityEngine;

namespace B52H
{
    // Each engine follows its own native spool, including the start-up ramp.
    // The impellers coast separately when a section leaves the airframe.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public UnitPart intake, engine, outlet;
        public Turbojet jet;
        public Transform fan, turbine;
        public float spool;
        float fanSpeed, turbineSpeed;

        void LateUpdate()
        {
            bool intact = jet && engine && !engine.IsDetached();
            spool = intact ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            float dt = Time.deltaTime;
            float front = intake && !intake.IsDetached() ? spool : 0f;
            float back = outlet && !outlet.IsDetached() ? spool : 0f;
            fanSpeed = Mathf.MoveTowards(fanSpeed, front, dt * (front > fanSpeed ? 1.5f : .3f));
            turbineSpeed = Mathf.MoveTowards(turbineSpeed, back, dt * (back > turbineSpeed ? 2f : .47f));
            // Bound apparent rotation per client frame to avoid blade aliasing.
            if (fan && fanSpeed > 0f) fan.Rotate(0, 0, fanSpeed * Mathf.Min(dt * 238f, 4.6f), Space.Self);
            if (turbine && turbineSpeed > 0f) turbine.Rotate(0, 0, turbineSpeed * Mathf.Min(dt * 302f, 3.9f), Space.Self);
        }
    }

    internal static partial class Flight
    {
        // Build two paired nacelles on each side. One native turbine feeds exactly
        // one native outlet. A Turbojet supplies its full thrust to every nozzle
        // in its array, so a shared two-outlet array would double the force.
        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var source = parts["engine_" + side].GetComponent<Turbojet>();
            var sourceOutlet = parts["nozzle_" + side].GetComponent<JetNozzle>();
            var sourceHaze = Read<ParticleSystem>(Read<object>(sourceOutlet, "heatHaze"), "system");
            var thrustTransform = Read<Transform>(sourceOutlet, "thrustTransform");
            foreach (var burner in Read<Array>(sourceOutlet, "afterburners"))
            {
                Read<Renderer>(burner, "nozzleGlowRenderer").forceRenderingOff = true;
                Read<Renderer>(burner, "flameRenderer").forceRenderingOff = true;
            }

            for (int i = 0; i < 4; i++)
            {
                bool inner = i < 2;
                string suffix = i + "_" + side;
                var intake = parts[(inner ? "intake_" : "gearbay_") + side];
                var engine = parts[(inner ? "engine_" : "gearbay_") + side];
                var outlet = parts[(inner ? "nozzle_" : "gearbay_") + side];
                float x = sign * ((inner ? 10.33f : 18.16f) + (i % 2 == 0 ? -.734f : .734f));
                float station = inner ? 13.05f : 18.92f;
                float height = inner ? -.46f : -.69f;
                Vector3 At(float offset) => root.TransformPoint(Point(x, station + offset, height));
                Transform Mount(string label, UnitPart owner, float offset)
                {
                    var t = Frame("B52H_" + label + "_" + suffix, owner.transform);
                    t.SetPositionAndRotation(At(offset), root.rotation);
                    return t;
                }
                var jet = i == 0 ? source : Mount("Engine", engine, 2.55f).gameObject.AddComponent<Turbojet>();
                var nozzle = i == 0 ? sourceOutlet : Mount("Outlet", outlet, 4.17f).gameObject.AddComponent<JetNozzle>();
                var thrust = i == 0 ? thrustTransform : Mount("Thrust", outlet, 4.75f);
                thrust.SetPositionAndRotation(At(4.75f), root.rotation);
                thrust.localScale = Vector3.one;
                if (i != 0)
                {
                    Put(jet, "failureMessageAudio", Read<AudioClip>(source, "failureMessageAudio"));
                    Put(nozzle, "failureEffect", Read<GameObject>(sourceOutlet, "failureEffect"));
                    Put(nozzle, "IRMin", Read<float>(sourceOutlet, "IRMin"));
                    Put(nozzle, "IRMax", Read<float>(sourceOutlet, "IRMax"));
                }

                jet.maxThrust = MaxThrust;
                jet.damageFactor = 1f;
                Put(jet, "nozzles", new[] { nozzle });
                Put(jet, "minRPM", 1000f);
                Put(jet, "maxRPM", 3000f);
                // Match turbine loudness to the two-channel cockpit mix.
                EngineSound035.Turbine(jet, source, .095f);
                Put(jet, "startupRate", 200f);
                Put(jet, "minDensity", .12f);
                Put(jet, "maxSpeed", ThrustKnee);
                Put(jet, "throttleRemap", new Vector2(0f, 1f));
                Put(jet, "spoolRate", 420f);
                Put(jet, "fuelConsumptionMin", .071f);
                Put(jet, "fuelConsumptionMax", 1.31f);
                Put(jet, "thrustVectoring", Vector3.zero);
                Put(jet, "vectoringTransforms", Array.Empty<Transform>());
                Put(jet, "damageThreshold", 52f);
                Put(jet, "criticalParts", inner ? new[] { engine, outlet, intake } : new[] { engine });
                Put(jet, "failureMessage", "ENGINE " + (sign < 0 ? 4 - i : 5 + i) + " FAILURE");
                Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .75f),
                    new Keyframe(11000, .47f), new Keyframe(14000, .22f), new Keyframe(17000, .01f)));
                Put(nozzle, "part", outlet);
                Put(nozzle, "turbojet", jet);
                Put(nozzle, "thrustProportion", 1f);
                Put(nozzle, "thrustTransform", thrust);
                Put(nozzle, "afterburners", Array.CreateInstance(Field(nozzle, "afterburners").FieldType.GetElementType(), 0));
                Put(nozzle, "vectorTransforms", Array.Empty<Transform>());
                var haze = Read<object>(sourceOutlet, "heatHaze");
                if (sourceHaze)
                {
                    var system = i == 0 ? sourceHaze : UnityEngine.Object.Instantiate(sourceHaze, thrust, false);
                    system.name = "B52H_Haze_" + suffix;
                    system.transform.localPosition = Vector3.zero;
                    Put(haze, "system", system);
                }
                Put(haze, "sizeMin", .78f);
                Put(haze, "sizeMax", 1.24f);
                Put(haze, "opacityMin", .28f);
                Put(haze, "opacityMax", .20f);
                Put(nozzle, "heatHaze", haze);

                var fx = jet.gameObject.AddComponent<EngineVisuals>();
                fx.intake = intake; fx.engine = engine; fx.outlet = outlet;
                fx.jet = jet;
                fx.fan = Mount("Fan", intake, .72f);
                fx.turbine = Mount("Turbine", outlet, 3.98f);
            }
        }
    }
}

