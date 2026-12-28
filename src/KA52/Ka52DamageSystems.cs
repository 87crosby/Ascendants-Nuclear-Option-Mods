using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Ka52
{
    // Couples real 3D Ka-52 structural damage directly to avionics, EO/radar range,
    // IR signature, coaxial gearbox torque, UV-26 flare pods, localized bay smoke/sparks,
    // and full UnitPart.Repair() restoration.
    public sealed class Ka52DamageSystems : MonoBehaviour
    {
        public Aircraft aircraft;
        public UnitPart bodyPart, cabinPart, canopyPart, noseBayPart, nosePart, cannonPart;
        public UnitPart fuelBayL, fuelBayR, enginePartL, enginePartR, intakeL, intakeR, exhaustL, exhaustR;
        public UnitPart rotorMastPart, wingL, wingR, wingTipL, wingTipR, tailF, tailR, tailFin, stabL, stabR;
        public TurbineEngine engineL, engineR;
        public RotorShaft[] shafts;
        public TargetDetector targetDetector;
        public FlareEjector flareEjector;

        float baseVisualRange = 10000f;
        float baseMagnification = 1.5f;
        float baseIRMaxL = 2f, baseIRMaxR = 2f;
        float nextFxTick;
        int smokeSystemId = -1;

        bool reportedNoseLost, reportedAvionicsLost, reportedCannonLost, reportedCmLost, reportedMastDmg;

        internal static void Patch(Harmony harmony)
        {
            // Patch AeroPart.Repair (runs AFTER detachedFromUnit is cleared!) + UnitPart.Repair fallback
            harmony.Patch(AccessTools.Method(typeof(AeroPart), nameof(AeroPart.Repair)),
                postfix: new HarmonyMethod(typeof(Ka52DamageSystems), nameof(AfterPartRepair)));
            harmony.Patch(AccessTools.Method(typeof(FlareEjector), nameof(FlareEjector.Fire)),
                prefix: new HarmonyMethod(typeof(Ka52DamageSystems), nameof(FilterDetachedFlarePods)));
            // Suppress donor AttackHelo1's unused TacScreen UI quad on KA52 (Ka-52 uses native FlightDisplays MFDs)
            harmony.Patch(AccessTools.Method(typeof(Cockpit), "Cockpit_OnAircraftInitialize"),
                prefix: new HarmonyMethod(typeof(Ka52DamageSystems), nameof(SkipDonorTacScreen)));
            // Exclude own-airframe flush break-plane hull pairs after SetComplexPhysics creates per-part Rigidbodies
            harmony.Patch(AccessTools.Method(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics)),
                postfix: new HarmonyMethod(typeof(Ka52DamageSystems), nameof(AfterSetComplexPhysics)));
        }

        static void AfterSetComplexPhysics(Aircraft __instance)
        {
            if (__instance && Plugin.Definition && __instance.definition == Plugin.Definition
                && __instance.TryGetComponent<Ka52DamageSystems>(out var sys))
            {
                sys.IgnoreOwnPartCollisions();
            }
        }

        static bool SkipDonorTacScreen(Cockpit __instance)
        {
            var ac = Fields.Get<Aircraft>(__instance, "aircraft");
            if (ac && Plugin.Definition && ac.definition == Plugin.Definition)
            {
                __instance.enabled = false;
                return false;
            }
            return true;
        }

        static void AfterPartRepair(AeroPart __instance)
        {
            if (!__instance) return;
            if (__instance.TryGetComponent<PartDamageVisual>(out var visual))
                visual.OnRepaired();
            var unit = __instance.parentUnit as Aircraft;
            if (unit && unit.TryGetComponent<Ka52DamageSystems>(out var sys))
                sys.OnPartRepaired(__instance);
        }

        // Prevent detached UV-26 wingtip countermeasure pods from launching flares in mid-air.
        static bool FilterDetachedFlarePods(FlareEjector __instance)
        {
            var ac = Fields.Get<Aircraft>(__instance, "aircraft");
            if (!ac || !Plugin.Definition || ac.definition != Plugin.Definition) return true;
            var points = Fields.Get<FlareEjector.EjectionPoint[]>(__instance, "ejectionPoints");
            if (points == null || points.Length == 0) return true;
            int active = 0;
            for (int i = 0; i < points.Length; i++)
            {
                var p = points[i];
                if (p == null) continue;
                bool alive = p.part != null && !p.part.IsDetached() && p.part.hitPoints > 0f;
                if (alive) active++;
            }
            if (active == 0)
            {
                if (ac.TryGetComponent<Ka52DamageSystems>(out var sys)) sys.NotifyCmPodsLost();
                return false;
            }
            // If only one wingtip pod survives, advance ejectionIndex past any detached pod
            // and cap grouping to 1 so every press launches cleanly from the surviving pod.
            if (active < points.Length)
            {
                int idx = Fields.Get<int>(__instance, "ejectionIndex");
                if (idx < 0 || idx >= points.Length) idx = 0;
                for (int tries = 0; tries < points.Length; tries++)
                {
                    var pt = points[idx];
                    if (pt != null && pt.part != null && !pt.part.IsDetached() && pt.part.hitPoints > 0f)
                        break;
                    idx = (idx + 1) % points.Length;
                }
                Fields.Set(__instance, "ejectionIndex", idx);
                Fields.Set(__instance, "ejectionGrouping", 1);
            }
            else
            {
                Fields.Set(__instance, "ejectionGrouping", 2);
            }
            return true;
        }

        void Start()
        {
            if (!aircraft) aircraft = GetComponent<Aircraft>();
            IgnoreOwnPartCollisions();
            if (shafts == null || shafts.Length == 0)
                shafts = rotorMastPart ? rotorMastPart.GetComponentsInChildren<RotorShaft>(true) : Array.Empty<RotorShaft>();
            if (targetDetector)
            {
                baseVisualRange = Fields.Get<float>(targetDetector, "visualRange");
                baseMagnification = Fields.Get<float>(targetDetector, "magnification");
            }
            if (engineL) baseIRMaxL = Fields.Get<float>(engineL, "IRMax");
            if (engineR) baseIRMaxR = Fields.Get<float>(engineR, "IRMax");

            Subscribe(nosePart, OnNoseChanged, OnNoseDetached);
            Subscribe(noseBayPart, OnNoseBayChanged, OnNoseBayDetached);
            Subscribe(exhaustL, OnExhaustChanged, OnExhaustDetached);
            Subscribe(exhaustR, OnExhaustChanged, OnExhaustDetached);
            Subscribe(rotorMastPart, OnMastChanged, OnMastDetached);
            Subscribe(cannonPart, OnCannonChanged, OnCannonDetached);
            Subscribe(wingTipL, null, OnWingTipDetached);
            Subscribe(wingTipR, null, OnWingTipDetached);
        }

        internal void IgnoreOwnPartCollisions()
        {
            if (!aircraft || aircraft.partLookup == null) return;
            var cols = new List<Collider>(32);
            foreach (var part in aircraft.partLookup)
            {
                if (!part) continue;
                foreach (var c in part.GetComponents<MeshCollider>())
                    if (c && c.enabled && !c.isTrigger) cols.Add(c);
            }
            for (int i = 0; i < cols.Count; i++)
                for (int j = i + 1; j < cols.Count; j++)
                    Physics.IgnoreCollision(cols[i], cols[j], true);
        }

        void OnDestroy()
        {
            Unsubscribe(nosePart, OnNoseChanged, OnNoseDetached);
            Unsubscribe(noseBayPart, OnNoseBayChanged, OnNoseBayDetached);
            Unsubscribe(exhaustL, OnExhaustChanged, OnExhaustDetached);
            Unsubscribe(exhaustR, OnExhaustChanged, OnExhaustDetached);
            Unsubscribe(rotorMastPart, OnMastChanged, OnMastDetached);
            Unsubscribe(cannonPart, OnCannonChanged, OnCannonDetached);
            Unsubscribe(wingTipL, null, OnWingTipDetached);
            Unsubscribe(wingTipR, null, OnWingTipDetached);
        }

        static void Subscribe(UnitPart part, Action<UnitPart.OnApplyDamage> onDmg, Action<UnitPart> onDetach)
        {
            if (!part) return;
            if (onDmg != null) part.onApplyDamage += onDmg;
            if (onDetach != null) part.OnDetach += onDetach;
        }

        static void Unsubscribe(UnitPart part, Action<UnitPart.OnApplyDamage> onDmg, Action<UnitPart> onDetach)
        {
            if (!part) return;
            if (onDmg != null) part.onApplyDamage -= onDmg;
            if (onDetach != null) part.OnDetach -= onDetach;
        }

        void ReportAlert(string text)
        {
            if (!aircraft || !GameManager.IsLocalAircraft(aircraft)) return;
            if (SceneSingleton<AircraftActionsReport>.i != null)
                SceneSingleton<AircraftActionsReport>.i.ReportText("<color=#ff5a47>" + text + "</color>", 5f);
        }

        void NotifyCmPodsLost()
        {
            if (reportedCmLost) return;
            reportedCmLost = true;
            ReportAlert("UV-26 COUNTERMEASURES OFFLINE");
        }

        void OnWingTipDetached(UnitPart part)
        {
            if (!Game035.Broke(part)) return;
            bool bothGone = (!wingTipL || wingTipL.IsDetached()) && (!wingTipR || wingTipR.IsDetached());
            if (bothGone) NotifyCmPodsLost();
        }

        void OnNoseChanged(UnitPart.OnApplyDamage e) => SyncSensors();
        void OnNoseDetached(UnitPart p)
        {
            if (!Game035.Broke(p)) return;
            if (!reportedNoseLost)
            {
                reportedNoseLost = true;
                ReportAlert("GOES-451 / ARBALET RADAR LOST");
            }
            SyncSensors();
        }

        void OnNoseBayChanged(UnitPart.OnApplyDamage e) => SyncSensors();
        void OnNoseBayDetached(UnitPart p)
        {
            if (!Game035.Broke(p)) return;
            if (!reportedAvionicsLost)
            {
                reportedAvionicsLost = true;
                ReportAlert("FORWARD AVIONICS BAY LOST");
            }
            SyncSensors();
        }

        void SyncSensors()
        {
            if (!targetDetector) return;
            bool noseGone = !nosePart || nosePart.IsDetached();
            bool bayGone = !noseBayPart || noseBayPart.IsDetached();
            float range = baseVisualRange;
            float mag = baseMagnification;
            if (bayGone)
            {
                range = Mathf.Min(baseVisualRange, 2800f);
                mag = 1.0f;
            }
            else if (noseGone)
            {
                range = Mathf.Min(baseVisualRange, 3500f);
                mag = 1.0f;
            }
            else
            {
                float noseRatio = Mathf.Clamp01(nosePart.hitPoints / 80f);
                float bayRatio = noseBayPart ? Mathf.Clamp01(noseBayPart.hitPoints / 80f) : 1f;
                float f = Mathf.Min(noseRatio, bayRatio);
                range = Mathf.Lerp(baseVisualRange * 0.50f, baseVisualRange, f);
                mag = Mathf.Lerp(1.10f, baseMagnification, f);
            }
            Fields.Set(targetDetector, "visualRange", range);
            Fields.Set(targetDetector, "magnification", mag);
            // Keep scanner transform valid even if GOES-451 chin turret breaks away so pilot visual fallback works cleanly.
            var scanner = Fields.Get<Transform>(targetDetector, "scanner");
            if (noseGone && aircraft && (!scanner || scanner.IsChildOf(nosePart.transform)))
                Fields.Set(targetDetector, "scanner", aircraft.transform);
        }

        void OnExhaustChanged(UnitPart.OnApplyDamage e) => SyncExhaustIR();
        void OnExhaustDetached(UnitPart p) => SyncExhaustIR();

        void SyncExhaustIR()
        {
            UpdateIR(engineL, exhaustL, baseIRMaxL);
            UpdateIR(engineR, exhaustR, baseIRMaxR);
        }

        static void UpdateIR(TurbineEngine eng, UnitPart exhaust, float baseIR)
        {
            if (!eng) return;
            bool shroudLost = !exhaust || exhaust.IsDetached() || exhaust.hitPoints < 35f;
            float mult = shroudLost ? 1.85f : Mathf.Lerp(1.45f, 1.0f, Mathf.Clamp01((exhaust.hitPoints - 35f) / 55f));
            Fields.Set(eng, "IRMax", baseIR * mult);
        }

        void OnMastChanged(UnitPart.OnApplyDamage e) => SyncRotorMast();
        void OnMastDetached(UnitPart p) => SyncRotorMast();

        void SyncRotorMast()
        {
            if (!rotorMastPart || shafts == null) return;
            bool gone = rotorMastPart.IsDetached();
            float cond = gone ? 0f : Mathf.Lerp(0.55f, 1.0f, Mathf.Clamp01(rotorMastPart.hitPoints / 75f));
            foreach (var shaft in shafts)
            {
                if (!shaft) continue;
                float existing = Fields.Get<float>(shaft, "condition");
                if (cond < existing) Fields.Set(shaft, "condition", cond);
                if (!reportedMastDmg && (gone || rotorMastPart.hitPoints <= 65f))
                {
                    reportedMastDmg = true;
                    shaft.ReportDamage();
                }
            }
        }

        void OnCannonChanged(UnitPart.OnApplyDamage e)
        {
            if (!reportedCannonLost && (e.detached || e.hitPoints <= 20f))
            {
                reportedCannonLost = true;
                ReportAlert("2A42 30MM CANNON OFFLINE");
            }
        }

        void OnCannonDetached(UnitPart p)
        {
            if (!Game035.Broke(p)) return;
            if (!reportedCannonLost)
            {
                reportedCannonLost = true;
                ReportAlert("2A42 30MM CANNON LOST");
            }
        }

        internal void OnPartRepaired(UnitPart part)
        {
            if (part == nosePart || part == noseBayPart)
            {
                reportedNoseLost = false;
                reportedAvionicsLost = false;
                SyncSensors();
            }
            if (part == exhaustL || part == exhaustR) SyncExhaustIR();
            if (part == cannonPart) reportedCannonLost = false;
            if (part == wingTipL || part == wingTipR) reportedCmLost = false;
            if (part == rotorMastPart && shafts != null)
            {
                reportedMastDmg = false;
                foreach (var shaft in shafts)
                {
                    if (!shaft) continue;
                    Fields.Set(shaft, "condition", 1f);
                    Fields.Set(shaft, "damageReported", false);
                }
            }
        }

        void Update()
        {
            if (!aircraft || aircraft.disabled || Time.timeScale <= 0f) return;
            if (Time.unscaledTime < nextFxTick) return;
            nextFxTick = Time.unscaledTime + 0.18f;

            // Gearbox vibration feedback when the exposed coaxial rotor mast is damaged
            if (rotorMastPart && !rotorMastPart.IsDetached() && rotorMastPart.hitPoints < 75f && shafts != null && shafts.Length > 0 && shafts[0] && shafts[0].GetRPMRatio() > 0.35f)
            {
                float severity = Mathf.Clamp01((75f - rotorMastPart.hitPoints) / 75f);
                if (GameManager.IsLocalAircraft(aircraft))
                    aircraft.ShakeAircraft(severity * 0.014f, 0f);
            }

            if (aircraft.displayDetail < 1f || aircraft.transform.position.y < Datum.LocalSeaY) return;
            if (smokeSystemId == -1 && SceneSingleton<ParticleEffectManager>.i != null)
                smokeSystemId = SceneSingleton<ParticleEffectManager>.i.GetSystemID("ContactSmoke");
            if (smokeSystemId < 0 || SceneSingleton<ParticleEffectManager>.i == null) return;

            // Emit localized dark smoke & occasional electrical/metal sparks directly from damaged 3D bays!
            EmitBaySmoke(enginePartL, 72f, new Vector3(-1.08f, 2.46f - Airframe.RootHeight, -0.40f), 1.4f, true);
            EmitBaySmoke(enginePartR, 72f, new Vector3( 1.08f, 2.46f - Airframe.RootHeight, -0.40f), 1.4f, true);
            EmitBaySmoke(rotorMastPart, 70f, new Vector3(0f, 3.18f - Airframe.RootHeight, 0f), 1.2f, false);
            EmitBaySmoke(cannonPart, 58f, new Vector3(1.16f, 1.38f - Airframe.RootHeight, 0.85f), 0.7f, true);
            // Exposed Arbalet-52 radar bay sparks/smoke if Nose blew off or NoseBay is heavily hit
            if (noseBayPart && !noseBayPart.IsDetached() && (noseBayPart.hitPoints < 65f || (nosePart && nosePart.IsDetached())))
                EmitPointSmoke(noseBayPart, new Vector3(0f, 1.54f - Airframe.RootHeight, 4.42f), 0.85f, true);
            // Exposed port/starboard fuel & ammo bay smoke if flank fairing is damaged or blown off
            if (bodyPart && !bodyPart.IsDetached())
            {
                if (fuelBayL && (fuelBayL.IsDetached() || fuelBayL.hitPoints < 52f))
                    EmitPointSmoke(bodyPart, new Vector3(-0.82f, 1.48f - Airframe.RootHeight, -0.55f), 1.15f, false);
                if (fuelBayR && (fuelBayR.IsDetached() || fuelBayR.hitPoints < 52f))
                    EmitPointSmoke(bodyPart, new Vector3( 0.82f, 1.48f - Airframe.RootHeight, -0.35f), 1.15f, true);
            }
        }

        void EmitBaySmoke(UnitPart part, float threshold, Vector3 aircraftLocalPos, float size, bool sparks)
        {
            if (!part || part.IsDetached() || part.hitPoints >= threshold) return;
            EmitPointSmoke(part, aircraftLocalPos, size, sparks && part.hitPoints < threshold * 0.65f);
        }

        void EmitPointSmoke(UnitPart sourcePart, Vector3 aircraftLocalPos, float size, bool sparks)
        {
            if (!aircraft || !sourcePart || !sourcePart.rb) return;
            Vector3 worldPos = aircraft.transform.TransformPoint(aircraftLocalPos);
            Vector3 vel = sourcePart.rb.velocity + Vector3.up * 0.8f;
            SceneSingleton<ParticleEffectManager>.i.EmitParticles(
                smokeSystemId, 1, worldPos.ToGlobalPosition(), vel,
                0f, 1.8f, 0.35f, size, 0.35f, 1.2f, 0.25f, 0.22f);
            if (sparks && UnityEngine.Random.value > 0.72f)
                aircraft.ThrowSparks(worldPos, vel * 0.25f);
        }
    }
}
