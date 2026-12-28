// HC-87 Manta. Positive x to starboard, station aft of the nose, h up from the design datum.
// All three holds load the common keel. Native CarriedUnit.Initialize and release update its mass.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HC87
{
    internal static partial class Flight
    {
        internal const float DryKg = 225000f, FuelKg = 125000f, MaxKg = 782000f;
        const float G = 2.5f, Corner = 129f;
        const float PlanArea = 3098f;    // effective aerodynamic area incl. both fins and control strips
        const float SplitAngle = 23f, SplitDrag = .46f, YawFactor = .94f;
        const string Centre = "HC87_MassFrame";
        // Rigid-body inertia about pitch, yaw and roll. A slim floor collider alone
        // cannot represent the three occupied lanes across the full centre wing.
        static readonly Vector3 HubInertia = new Vector3(5250000f, 7500000f, 2700000f);
        static readonly Vector3 WellInertia = new Vector3(270000f, 180000f, 334000f);
        static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 34f - station);
        static FieldInfo Field(object o, string k) => AccessTools.Field(o.GetType(), k)
            ?? throw new MissingFieldException(o.GetType().Name, k);
        static void Put(object o, string k, object value) => Field(o, k).SetValue(o, value);
        static T Read<T>(object o, string k) => (T)Field(o, k).GetValue(o);

        static Transform Frame(string name, Transform parent)
        {
            var t = new GameObject(name).transform;
            t.gameObject.layer = parent.gameObject.layer;
            t.SetParent(parent, false);
            return t;
        }

        // Move each simulation pivot without implicitly translating child equipment.
        // Save local world points while the prefab holder is still inactive.
        static void PlacePart(Transform t, Vector3 position)
        {
            var translation = position - t.position;
            t.position = position;
            for (int i = 0; i < t.childCount; ++i) t.GetChild(i).position -= translation;
        }

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "HC87")
                throw new InvalidOperationException("HC-87 setup requires the private inactive HC87 prefab.");
            FlightParts.Add(a,parts);
            var root = a.transform;
            var main = (AeroPart)parts["HC87"];
            float dry = 0, fuel = 0, totalArea = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Read<GameObject[]>(parts["intake_L"], "disintegrationEffects");
            var medium = Read<GameObject[]>(parts["fuselage_F"], "disintegrationEffects");

            foreach (var part in parts.Values)
                if (part != main) part.transform.SetParent(root,true);
            void Region(string key, string support, float x, float station, float h, float kg, float tankKg,
                        float area, float drag, float liftStation)
            {
                void Build(string name, int sign)
                {
                    var p = (AeroPart)parts[name];
                    if (p.parentUnit != a || !assigned.Add(p))
                        throw new InvalidOperationException("Unexpected attachment " + name);
                    var com = root.TransformPoint(Point(sign * x, station, h));
                    if (p != main) PlacePart(p.transform, com);
                    var center = Frame(Centre, p.transform);
                    center.position = com;
                    p.mass = kg;
                    dry += kg;
                    totalArea += area;
                    Put(p, "centerOfMass", center);
                    Put(p, "baseMass", 0f);
                    var cell = p.GetComponent<FuelTank>();
                    if ((cell != null) != (tankKg > 0))
                        throw new InvalidOperationException("Unexpected fuel cell " + name);
                    if (cell)
                    {
                        Put(cell, "part", p);
                        Put(cell, "fuelCapacity", tankKg);
                        cell.fuelMass = 0;
                        Put(cell, "leakThreshold", 60f);
                        Put(cell, "leakPerHP", 2f);
                        Put(cell, "maxLeakRate", 50f);
                        fuel += tankKg;
                    }
                    p.SetWingArea(area);
                    p.dragArea = drag;
                    // AeroJob applies forces at the rigidbody mass centre and adds the
                    // rotated offset as torque. The marker itself is not the lever arm.
                    var lift = Frame("HC87_Lift", p.transform);
                    var centreOfLift = root.TransformPoint(Point(sign * x, liftStation, h));
                    bool fin = key == "fin_";
                    bool control = key == "flap_" || key == "aileron_" || key == "elevator_";
                    bool fairing = key == "nozzle_" || key == "engine_" || key == "intake_";
                    float incidence = control || fin || fairing || key == "tail_" ? 0f : WingIncidence;
                    float bank = (fin ? 67.4f : key == "wingtip_" ? 7.83f :
                                  key.StartsWith("wing2") || key == "aileron_" ? 4.49f : 0f) * sign;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank,Vector3.forward) * Quaternion.AngleAxis(-incidence,Vector3.right);
                    Put(p, "airfoil", control || fin || fairing || key == "tail_" ? 1 : 0);
                    Put(p, "airflowChanneling", 0f);
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(centreOfLift - com));
                    // 0.35 adds the offset to this marker for an aircraft that flies as one body (AI away from the camera),
                    // so the marker belongs to the mass centre, as on the stock aircraft. Full physics uses only the offset.
                    lift.position = com;
                    if (support != null)
                    {
                        var parent = parts[support.EndsWith("_", StringComparison.Ordinal)
                            ? support + (sign < 0 ? "L" : "R") : support];
                        // Match native parent-detach propagation to the HC-87 assembly.
                        // The physical constraint goes straight to the hub. Loss of
                        // the local carrier breaks this link via the native tensor.
                        p.transform.SetParent(parent.transform, true);
                        if (p.Joints.Length == 0) throw new InvalidOperationException("No link on " + name);
                        var link = p.Joints[0];
                        link.connectedPart = main;
                        link.tensor = parent;
                        p.Joints = new[] { link };
                    }
                    SetStructure(p, key, area, tankKg, small, medium);
                }
                if (x > 0) { Build(key + "L", -1); Build(key + "R", 1); }
                else Build(key, 0);
            }

            // Owner, local carrier, x, station, height, dry kg, fuel kg, m2, drag, lift station.
            // All positions in the aircraft frame. Paired owner rows are per side.
            // The centre body carries lift. Areas are effective areas and include control authority
            // from circulation over the panels in front of the flaps, elevators and ailerons.
            // The two tip fins leave with their outer panels. Their top caps
            // are two metres farther outboard and 4.8 m higher than the tips.
            Region("nose", "cockpit", 0f, 2.4f, 0.5f, 2100f, 0f, 14f, 0.4f, 2.8f);
            Region("cockpit", "fuselage_F", 0f, 8.7f, 1.35f, 17000f, 0f, 80f, 0.75f, 9.8f);
            Region("fuselage_F", "HC87", 0f, 19.5f, 0.5f, 21100f, 23100f, 335f, 0.52f, 19.8f);
            Region("HC87", null, 0f, 34.4f, -0.94f, 28100f, 20000f, 140f, 0.36f, 32.8f);
            Region("fuselage_R", "HC87", 0f, 47f, 0.2f, 20900f, 9300f, 325f, 0.59f, 45.5f);
            Region("tail", "fuselage_R", 0f, 58f, 0.2f, 6200f, 0f, 78f, 0.45f, 56.5f);
            Region("cheek_", "wingRoot_", 15.3f, 20f, 0.35f, 5000f, 0f, 82f, 0.17f, 18.5f);
            Region("shoulder_", "HC87", 8.4f, 34f, 0.62f, 8600f, 0f, 127f, 0.12f, 31.2f);
            Region("wingRoot_", "shoulder_", 15.7f, 38f, 0.52f, 8700f, 17900f, 148f, 0.25f, 34.8f);
            Region("gearbay_", "wingRoot_", 14.6f, 38f, -1.8f, 10200f, 1000f, 20f, 0.23f, 38f);
            Region("engine_", "shoulder_", 9f, 38.9f, 8.7f, 9100f, 0f, 2f, 0.35f, 38.9f);
            Region("intake_", "engine_", 9f, 33.7f, 8.9f, 1750f, 0f, 1f, 0.52f, 33.7f);
            Region("nozzle_", "engine_", 9f, 44.5f, 8.9f, 2450f, 0f, 1f, 0.26f, 44.5f);
            Region("tail_", "wingRoot_", 15.85f, 54.7f, 1.47f, 2400f, 0f, 26f, 0.19f, 54.7f);
            Region("fin_", "wingtip_", 50.92f, 51.7f, 4.39f, 690f, 0f, 37f, 0.073f, 51.2f);
            Region("elevator_", "tail_", 18.85f, 59.1f, 1.25f, 1050f, 0f, 115f, 0.097f, 58.5f);
            Region("wing1_", "wingRoot_", 23.05f, 34.38f, 0.1f, 5660f, 9950f, 149f, 0.175f, 31.5f);
            Region("wing2_", "wing1_", 34.36f, 41.75f, 0.54f, 4310f, 7450f, 117f, 0.137f, 39.45f);
            Region("wingtip_", "wing2_", 45.65f, 48.8f, 1.58f, 1320f, 0f, 64f, 0.128f, 47.6f);
            Region("wing1_F", "wing1_", 23.16f, 25.45f, 0.04f, 670f, 0f, 28f, 0.092f, 25.05f);
            Region("wing2_F", "wing2_", 34.23f, 36.66f, 0.5f, 830f, 0f, 24f, 0.107f, 36.35f);
            Region("flap_", "wing1_", 23.28f, 47.5f, 0.02f, 960f, 0f, 57f, 0.081f, 44f);
            Region("aileron_", "wing2_", 34.6f, 49.16f, 0.51f, 1110f, 0f, 65f, 0.123f, 47f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg || Mathf.Abs(totalArea - PlanArea) > .001f)
                throw new InvalidOperationException($"HC-87 mass or area mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{totalArea})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 5.1f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 224f,
                maneuverability = G, maxSpeed = 862f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            foreach (var part in parts.Values)
            {
                // Remove inherited fighter lift schedules and inactive effectors.
                foreach (var device in part.GetComponents<HighLiftDevice>()) UnityEngine.Object.DestroyImmediate(device);
                if (!part.name.StartsWith("aileron_") && !part.name.StartsWith("flap_") && !part.name.StartsWith("elevator_"))
                    foreach (var surface in part.GetComponents<ControlSurface>()) UnityEngine.Object.DestroyImmediate(surface);
            }
            FlightRating.Install(a);
            // Split the low-speed circulation gain between the visible flap and the
            // rest of the lifting body. In the game neighbouring airfoils do not interact.
            foreach(var part in parts.Values)
            {
                var surface = (AeroPart)part;
                if (Read<int>(surface, "airfoil") != 0) continue;
                var lift = surface.LiftNormal;
                var tilt = Frame("HC87_Camber",part.transform);
                tilt.SetPositionAndRotation(lift.position, root.rotation);
                lift.SetParent(tilt,true);
                Schedule(surface, surface.name.StartsWith("wing1_") && !surface.name.StartsWith("wing1_F") ? ExtraLift("wing1_") : 0f,
                         tilt,-FlapIncidence);
            }

            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Propulsion(root, sign, side, parts);
                Surfaces(root, sign, side, parts);
            }
            foreach (var gear in a.GetComponentsInChildren<LandingGear>(true)) Gear(root, gear);
            PlaceTipTrails(a, parts);
        }

        static void SetStructure(AeroPart p, string key, float area, float fuel, GameObject[] small, GameObject[] medium)
        {
            bool engine = key == "engine_" || key == "nozzle_" || key == "intake_";
            bool core = key == "HC87" || key.StartsWith("fuselage") || key == "shoulder_";
            bool control = key == "aileron_" || key == "flap_" || key == "elevator_" || key=="wing1_F" || key=="wing2_F";
            bool gear = key == "gearbay_" || key == "cockpit";
            float inertial = (p.mass + fuel) * G * 9.81f;
            float lift = (area + ExtraLift(key)) / PlanArea * MaxKg * G * 9.81f;
            // Include a loaded tyre strike or the maximum moment from a fully split drag rudder.
            float reaction = key == "gearbay_" ? 7800000f : key == "cockpit" ? 3400000f : 0f;
            float drag = key == "aileron_" ? 1.225f * 252f * 252f * SplitAngle * SplitDrag : 0f;
            float load = Mathf.Max(inertial, lift) + reaction + (engine ? MaxThrust : 0f) + drag;
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                // 0.35: >=20 means a sprung hinge. Give the bodies their own iterations after assembly.
                j.solverIterations = 6;
                // Account for simultaneous full pitch and roll at maximum IAS.
                j.breakForce = Mathf.Max(38000f, load * ((key=="flap_" || key=="elevator_") ? .92f : .75f));
                j.breakTorque = j.breakForce * (gear ? 4.8f : engine ? 3.4f : 3.25f);
            }
            Put(p, "criticalPart", key == "HC87");
            Put(p, "structuralThreshold", key == "cockpit" ? -75f : core || gear ? -42f : 0f);
            Put(p, "integrityThreshold", key == "cockpit" ? -165f : core ? -100f : control ? -22f : -60f);
            Put(p, "impactDamage", new ImpactDamage { threshold = core ? 35f : gear || engine ? 24f : 0f, multiplier = 1f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 900 ? small : medium);
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = core ? 14f : 10f, pierceTolerance = core ? 14f : control ? 3f : 6f,
                blastArmor = engine ? 20f : control ? 32f : 60f,
                blastTolerance = engine ? 5f : control ? 2.5f : core ? 6f : 4.5f,
                fireArmor = 0f, fireTolerance = 1f, overpressureLimit = 5f
            });
        }

        // In simple mode PartMerger reads our per-part centre frames directly.
        // In full mode the central body's inertia and centre must be restored on every switch.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "HC87" || a.partLookup == null || a.simplePhysics) return;
            foreach (var p in a.partLookup)
            {
                if (!p || p.IsDetached() || !p.rb || p.rb.gameObject != p.gameObject || !p.CenterOfMass) continue;
                p.rb.centerOfMass = p.CenterOfMass.localPosition;
                p.rb.solverIterations = 80;
                p.rb.solverVelocityIterations = 6;
                if (p.name.StartsWith("gearbay_") || p.gameObject == a.gameObject)
                {
                    p.rb.inertiaTensorRotation = Quaternion.identity;
                    p.rb.inertiaTensor = p.gameObject == a.gameObject ? HubInertia : WellInertia;
                }
            }
        }

        internal const float WingIncidence = 2.20f, FlapIncidence = 1.75f;
        internal const float MaxThrust = 1390000f, ThrustKnee = 217f;

        // Native AeroJob samples a chart every 2.8125 degrees. Author the two
        // profiles at those nodes in radians using its velocity-angle convention.
        // The elevon profile has no camber bias and a softer stall than
        // the swept main wing. Reverse flow joins the common separated-flow law.
        static Airfoil Polar(bool wing)
        {
            var lift = new Keyframe[129];
            var drag = new Keyframe[129];
            float slope = wing ? 5.05f : 3.8f;
            float peak = wing ? 1.49f : 1.42f;
            for (int i = 0; i < lift.Length; i++)
            {
                float a = (i - 64) * .04908734f;
                float rise = slope * a / peak;
                float attached = peak * rise / Mathf.Pow(1f + Mathf.Pow(Mathf.Abs(rise), 6), 1f / 6f);
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(
                    wing ? .295f : .425f, wing ? .53f : .72f, Mathf.Abs(a)));
                float cd = (wing ? .0096f : .0135f) + .071f * attached * attached;
                lift[i] = new Keyframe(a, Mathf.Lerp(attached, 1.04f * Mathf.Sin(2f * a), blend));
                drag[i] = new Keyframe(a, Mathf.Lerp(cd, .018f + 1.28f * Mathf.Pow(Mathf.Sin(a), 2), blend));
            }
            return new Airfoil { name = wing ? "HC87_Wing" : "HC87_Control",
                                 liftCoef = new AnimationCurve(lift), dragCoef = new AnimationCurve(drag) };
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(true), Polar(false) };
            param.aircraftGLimit = G;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1850f;
            param.takeoffSpeed = 87f;
            param.approachSpeed = 87f;
            param.landingSpeed = 87f;
            param.shortLandingSpeed = 85f;
            param.turningRadius = 3250f;
            param.groundTurningRadius = 50f;
            param.cruiseThrottle = .59f;
            param.minimumRadarAlt = 265f;
            param.DefaultFuelLevel = .70f;
            param.maxSpeed = 240f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G - 1f);
            Put(fbw, "maxPitchAngularVel", .155f);
            Put(fbw, "maxRollAngularVel", .88f);
            Put(fbw, "takeoffSpeed", 58f);
            Put(fbw, "rollTightness", 2.4f);
            Put(fbw, "rollTrimRate", .014f);
            Put(fbw, "yawTightness", 1.7f);
            Put(fbw, "yawWeathervaning", .027f);
            Put(fbw, "alphaLimiter", 10.5f);
            Put(fbw, "alphaLimiterStrength", .2f);
            Put(fbw, "pFactorFast", 9.3f);
            Put(fbw, "dFactorFast", 2.15f);
            var auto = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(auto, "bankLimit", 135f);        // 0.34.6: preventInvertedFlight, which capped the bank at the same 135 degrees
            var controller = Read<object>(auto, "forwardFlightController");
            Put(controller, "referenceAirspeed", Corner);
            Put(controller, "yawFlightPID", new PIDFactors(.026f, .002f, 0f));
            Put(controller, "rollFlightPID", new PIDFactors(.028f, .001f, .012f));
        }

        internal static void InstallAiGuard(Harmony harmony)
        {
            var method = AccessTools.DeclaredMethod(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim));
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(Flight), nameof(LimitBank)));
            AiRecovery.Install(harmony);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Aircraft), nameof(Aircraft.FilterInputs)),
                prefix:new HarmonyMethod(typeof(Flight), nameof(GroundRotation)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.ApplyDamage)),
                prefix:new HarmonyMethod(typeof(Flight), nameof(RememberRelease)),
                postfix:new HarmonyMethod(typeof(Flight), nameof(PreserveRelease)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.CheckAttachment)),
                postfix:new HarmonyMethod(typeof(Flight), nameof(SeparatedNacelle)));
        }

        // A severed engine can travel straight off its mount without tumbling
        // through the native ten-degree angle check. Confirm actual separation
        // and a lost constraint before passing it to the normal break event.
        static void SeparatedNacelle(AeroPart __instance)
        {
            var p=__instance;
            if(!Plugin.Definition || p.hitPoints>0f || !(p.parentUnit is Aircraft a) ||
               a.definition!=Plugin.Definition || !a.LocalSim || a.simplePhysics || p.HasSimplePhysics() ||
               !p.rb || p.IsDetached() || p.Joints==null || p.Joints.Length!=1 || p.Joints[0].joint)return;
            if(p.name!="engine_L" && p.name!="engine_R")return;
            Vector3 rest=Point(p.name=="engine_L"?-9f:9f,38.9f,8.7f);
            Vector3 world=p.transform.position;
            if((a.transform.InverseTransformPoint(world)-rest).sqrMagnitude<1f)return;
            a.BreakPart(p.id,p.rb.linearVelocity,world-a.transform.position);
        }

        // At gross weight the aft sill can touch at just under five degrees on the
        // wheels. Taper a pull at the predicted limit, then restore it as the gear clears.
        static void GroundRotation(Aircraft __instance)
        {
            var a = __instance;
            if (!Plugin.Definition || a.definition != Plugin.Definition || !a.LocalSim ||
                !a.gearDeployed || a.radarAlt > 5f || a.speed < 20f || !a.rb) return;
            var c = a.GetInputs();
            if (c.pitch >= 0f) return;
            var tr = a.transform;
            float pitch = Mathf.Asin(Mathf.Clamp(tr.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float rate = -tr.InverseTransformDirection(a.rb.angularVelocity).x * Mathf.Rad2Deg;
            float stop = 4.15f + Mathf.Max(0f, a.radarAlt - .55f) * 2.3f;
            c.pitch = Mathf.Max(c.pitch,-Mathf.Clamp01((stop - pitch - .59f * rate) / 2.25f));
        }

        // Native damage can rescale a tensor that just released when its parent
        // broke in the same step. Preserve the release of that exact joint only.
        static void RememberRelease(AeroPart __instance, out Joint __state)
        {
            __state = null;
            if (!Plugin.Definition || !(__instance.parentUnit is Aircraft a) || a.definition != Plugin.Definition || !a.LocalSim) return;
            var links = __instance.Joints;
            if (links == null || links.Length != 1 || !links[0].tensor || links[0].tensor.parentUnit != a) return;
            var link = links[0].joint;
            if (link && link.breakForce == 0f && link.breakTorque == 0f) __state = link;
        }
        static void PreserveRelease(Joint __state)
        {
            if (!__state) return;
            __state.breakForce = __state.breakTorque = 0f;
        }

        static void LimitBank(AutopilotPlane __instance, ref float bankAllowed)
        {
            var a = __instance.aircraft;
            if (!a || !a.definition || a.definition.jsonKey != "HC87" || !a.LocalSim || a.Player != null) return;
            // Limit bank in the heavy transport pattern.
            // Keep any tighter limits
            // from the runway and landing states. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, 37f);
        }

        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var intake = parts["intake_" + side];
            var engine = parts["engine_" + side];
            var outlet = parts["nozzle_" + side];
            var jet = engine.GetComponent<Turbojet>();
            var nozzle = outlet.GetComponent<JetNozzle>();
            jet.maxThrust = MaxThrust;
            Put(jet, "maxSpeed", ThrustKnee);
            Put(jet, "throttleRemap", new Vector2(0f, 1f));
            Put(jet, "spoolRate", 540f);
            Put(jet, "fuelConsumptionMin", .62f);
            Put(jet, "fuelConsumptionMax", 14.5f);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", 55f);
            Put(jet, "criticalParts", new[] { engine, outlet, intake });
            Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .75f),
                 new Keyframe(11000, .47f), new Keyframe(14000, .22f), new Keyframe(17000, .01f)));
            var thrust = Read<Transform>(nozzle, "thrustTransform");
            thrust.SetPositionAndRotation(root.TransformPoint(Point(9f * sign, 47f, 8.9f)), root.rotation);
            // Leave the native haze, exhaust audio and engine failure system in place.
            // No burner stage, hidden thrust boost or secondary fuel consumption.
            foreach (var burner in Read<Array>(nozzle, "afterburners"))
            {
                Read<Renderer>(burner, "nozzleGlowRenderer").forceRenderingOff = true;
                Read<Renderer>(burner, "flameRenderer").forceRenderingOff = true;
            }
            Put(nozzle, "afterburners", Array.CreateInstance(Field(nozzle, "afterburners").FieldType.GetElementType(), 0));
            var haze = Read<object>(nozzle, "heatHaze");
            foreach (var field in new[] { "sizeMin", "sizeMax", "opacityMin", "opacityMax" })
                Put(haze, field, Read<float>(haze, field) * (field.StartsWith("size") ? 2.4f : .72f));
            Put(nozzle, "heatHaze", haze);

            Transform Axis(string label, UnitPart owner, Vector3 position)
            {
                var node = Frame("HC87_" + label + "_" + side, owner.transform);
                node.SetPositionAndRotation(root.TransformPoint(position), root.rotation);
                return node;
            }
            var fx = engine.gameObject.AddComponent<EngineVisuals>();
            fx.intake = intake; fx.engine = engine; fx.outlet = outlet;
            fx.jet = jet;
            fx.fan = Axis("Fan", intake, Point(9f * sign, 34.4f, 8.9f));
            fx.turbine = Axis("Turbine", outlet, Point(9f * sign, 43.1f, 8.9f));
        }
    }
}

