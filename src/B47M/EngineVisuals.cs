using System;
using System.Collections.Generic;
using UnityEngine;

namespace B47M
{
    internal static partial class Flight
    {
        // The private prefab starts with one native jet on each side. Keep those
        // components and construct four additional jets, each on its own AeroPart.
        // Each outlet, sound and haze belongs to just one engine after the split.
        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var inner = parts["engine_" + side];
            var outer = parts["nozzle_" + side];
            var common = parts["intake_" + side];
            var donor = inner.GetComponent<Turbojet>();
            var outlet = outer.GetComponent<JetNozzle>();
            var exhaust = Read<Transform>(outlet, "thrustTransform");
            float turbineLevel = EngineSound035.Level(donor) * .43f;
            var afterburners = Read<Array>(outlet, "afterburners");
            foreach (var burner in afterburners)
            {
                Read<Renderer>(burner, "nozzleGlowRenderer").forceRenderingOff = true;
                Read<Renderer>(burner, "flameRenderer").forceRenderingOff = true;
            }
            if (exhaust.TryGetComponent<MeshRenderer>(out var glow)) glow.forceRenderingOff = true;
            if (exhaust.TryGetComponent<MeshFilter>(out var shell)) shell.sharedMesh = null;

            void Install(UnitPart part, int index, float offset, float inlet, float aft, float h)
            {
                float x = offset * sign;
                var jet = part == inner ? donor : part.gameObject.AddComponent<Turbojet>();
                var nozzle = part == outer ? outlet : part.gameObject.AddComponent<JetNozzle>();
                EngineSound035.Turbine(jet, donor, turbineLevel);
                foreach (var name in new[] {"minDensity","minRPM","maxRPM","startupRate","failureMessageAudio"})
                    Put(jet, name, Read<object>(donor, name));
                Put(jet, "failureMessage", (sign < 0 ? "LEFT " : "RIGHT ") + "ENGINE " + (sign < 0 ? 4 - index : 3 + index) + " FIRE");
                jet.maxThrust = MaxThrust;
                jet.damageFactor = 1f;
                Put(jet, "maxSpeed", ThrustKnee);
                Put(jet, "throttleRemap", new Vector2(0f, 1f));
                Put(jet, "spoolRate", 520f);
                Put(jet, "fuelConsumptionMin", .036f);
                Put(jet, "fuelConsumptionMax", .655f);
                Put(jet, "thrustVectoring", Vector3.zero);
                Put(jet, "vectoringTransforms", Array.Empty<Transform>());
                Put(jet, "damageThreshold", 48f);
                Put(jet, "criticalParts", part == outer ? new[] { part } : new[] { part, common });
                Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .75f),
                    new Keyframe(11000, .47f), new Keyframe(14000, .22f), new Keyframe(17000, .01f)));
                Put(jet, "nozzles", new[] { nozzle });

                var thrust = part == outer ? exhaust : UnityEngine.Object.Instantiate(exhaust, part.transform, false);
                thrust.name = "B47M_Thrust" + index + "_" + side;
                thrust.SetPositionAndRotation(root.TransformPoint(Point(x, aft, h)), root.rotation);
                Put(nozzle, "part", part);
                Put(nozzle, "turbojet", jet);
                Put(nozzle, "thrustTransform", thrust);
                Put(nozzle, "thrustProportion", 1f);
                Put(nozzle, "vectorTransforms", Array.Empty<Transform>());
                Put(nozzle, "afterburners", Array.CreateInstance(afterburners.GetType().GetElementType(), 0));
                foreach (var name in new[] {"failureEffect","IRMin","IRMax"})
                    Put(nozzle, name, Read<object>(outlet, name));
                var haze = Read<object>(outlet, "heatHaze");
                Put(haze, "system", thrust.GetComponentInChildren<ParticleSystem>(true));
                foreach (var name in new[] { "sizeMin", "sizeMax", "opacityMin", "opacityMax" })
                    Put(haze, name, Read<float>(haze, name) * (name.StartsWith("size") ? .71f : .62f));
                Put(nozzle, "heatHaze", haze);

                Transform Axis(string label, float station)
                {
                    var node = Frame("B47M_" + label + index + "_" + side, part.transform);
                    node.SetPositionAndRotation(root.TransformPoint(Point(x, station, h)), root.rotation);
                    return node;
                }
                var fx = part.gameObject.AddComponent<EngineVisuals>();
                fx.engine = part;
                fx.jet = jet;
                fx.fan = Axis("Fan", inlet + .58f);
                fx.turbine = Axis("Turbine", aft - .78f);
            }
            // The original nozzle is the last one configured, keeping its native
            // settings intact as the source for the other two independent copies.
            Install(inner, 1, 6.18f, 9.55f, 14.84f, -.56f);
            Install(parts["gearbay_" + side], 2, 7.38f, 9.55f, 14.84f, -.56f);
            Install(outer, 3, 14.14f, 17.36f, 22.56f, -.33f);
        }
    }

    // Each engine follows its own native spool, including the start-up ramp.
    // The impellers coast separately when a section leaves the airframe.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public UnitPart engine;
        public Turbojet jet;
        public Transform fan, turbine;
        public float spool;
        float fanSpeed, turbineSpeed;

        void LateUpdate()
        {
            bool intact = jet && engine && !engine.IsDetached();
            spool = intact ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            float dt = Time.deltaTime;
            float front = spool;
            float back = spool;
            fanSpeed = Mathf.MoveTowards(fanSpeed, front, dt * (front > fanSpeed ? 1.5f : .3f));
            turbineSpeed = Mathf.MoveTowards(turbineSpeed, back, dt * (back > turbineSpeed ? 2f : .47f));
            // Bound apparent rotation per client frame to avoid blade aliasing.
            if (fan && fanSpeed > 0f) fan.Rotate(0, 0, fanSpeed * Mathf.Min(dt * 238f, 4.6f), Space.Self);
            if (turbine && turbineSpeed > 0f) turbine.Rotate(0, 0, turbineSpeed * Mathf.Min(dt * 302f, 3.9f), Space.Self);
        }
    }
}
