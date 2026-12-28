using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using C = Mi26.Mi26Constants;

namespace Mi26
{
    // Damage -> systems coupling for the Mi-26T2 (DESIGN 4, 7.3): Vitebsk jammer on the two pods, UV-26 flare filter,
    // weather radar / EO degradation, exhaust IR, gearbox/mast condition, bay smoke from airframe.json markers.smoke.
    public sealed class Mi26DamageSystems : MonoBehaviour
    {
        public Aircraft aircraft;
        public UnitPart bodyPart, deckPart, glazingPart, noseBayPart, radomePart, eoPart;
        public UnitPart enginePartL, enginePartR, exhaustL, exhaustR, rotorMastPart, gearboxPart;
        public UnitPart podL, podR, holdAft, boomMid, tailRotorPart;
        public TurbineEngine engineL, engineR;
        public RotorShaft[] shafts;
        public RadarJammer jammer;
        public TargetDetector targetDetector;
        public FlareEjector flareEjector;

        const float ExposedCoreIRFactor = 1.5f;   // gameplay factor, not a contract value
        const float PodAliveHp = 25f;          // countermeasures.vitebsk.coupling ("below 25 HP")
        float baseJamming, baseVisualRange = 10000f, baseMagnification = 1.5f, baseIRMaxL = 2f, baseIRMaxR = 2f;
        float nextFxTick;
        int smokeSystemId = -1;
        bool reportedRadarLost, reportedCmLost, reportedJammerLost, reportedMastDmg;

        internal static void Patch(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(AeroPart), nameof(AeroPart.Repair)),
                postfix: new HarmonyMethod(typeof(Mi26DamageSystems), nameof(AfterPartRepair)));
            harmony.Patch(AccessTools.Method(typeof(FlareEjector), nameof(FlareEjector.Fire)),
                prefix: new HarmonyMethod(typeof(Mi26DamageSystems), nameof(FilterDetachedFlarePods)));
            // RULINGS-F5 F5-9 (FX-19): with both Vitebsk pods dead the jammer must neither emit nor draw power. The native
            // RadarJammer.Fire re-enables itself (base.enabled = true, RadarJammer.cs:65), draws power (powerSupply.DrawPower,
            // :67), adds ECM intensity (aircraft.AddECMIntensity, :69) and plays the discharge sound (:71-87), so the old
            // `jammer.enabled = false` write was overwritten on the next Fire. A prefix skips Fire for a silenced Mi-26 jammer;
            // RadarJammer.Update then removes the last contribution after 0.1 s (AddECMIntensity(-jamIntensityPrev),
            // RadarJammer.cs:92-96), refreshes the HUD (:97-100) and disables itself. F5 review G1: SyncJammer must NOT write
            // `enabled`: Update is the only code that removes jamIntensityPrev (RadarJammer.cs:94-95) and Unity runs it only while
            // the component is enabled, so disabling it while it jammed left the aircraft ECM (Aircraft.cs:1907-1914, read by
            // GetRadarReturn :752-760) at the last 1-pod value with no pods.
            harmony.Patch(AccessTools.Method(typeof(RadarJammer), nameof(RadarJammer.Fire)),
                prefix: new HarmonyMethod(typeof(Mi26DamageSystems), nameof(BlockDeadJammer)));
            // Ka-52 H10 fallback: keep the donor tac-screen quad off until Mi26Cockpit retargets it.
            harmony.Patch(AccessTools.Method(typeof(Cockpit), "Cockpit_OnAircraftInitialize"),
                prefix: new HarmonyMethod(typeof(Mi26DamageSystems), nameof(SkipDonorTacScreen)));
            // LOGFORMAT MI26_STATUS: status-display segment colour changes (PartStatusDisplay.cs:52-71).
            harmony.Patch(AccessTools.Method(typeof(PartStatusDisplay), "StatusDisplay_OnDamage"),
                postfix: new HarmonyMethod(typeof(Mi26DamageSystems), nameof(StatusChanged)));
            harmony.Patch(AccessTools.Method(typeof(PartStatusDisplay), "StatusDisplay_OnDetach"),
                postfix: new HarmonyMethod(typeof(Mi26DamageSystems), nameof(StatusDetached)));
        }

        // Jammers of Mi-26s with both pods dead (F5-9); written by SyncJammer, read by the RadarJammer.Fire prefix.
        static readonly System.Collections.Generic.HashSet<RadarJammer> silenced = new System.Collections.Generic.HashSet<RadarJammer>();
        static readonly System.Collections.Generic.HashSet<RadarJammer> blockLogged = new System.Collections.Generic.HashSet<RadarJammer>();
        internal static bool IsSilenced(RadarJammer j) => j != null && silenced.Contains(j);
        int lastPodsLogged = -1;

        static bool BlockDeadJammer(RadarJammer __instance)
        {
            try
            {
                if (__instance == null || !silenced.Contains(__instance)) return true;
                if (blockLogged.Add(__instance))
                {
                    var unit = __instance.GetComponentInParent<Unit>();
                    var sys = unit ? unit.GetComponent<Mi26DamageSystems>() : null;
                    if (sys && sys.aircraft) LogJammer(sys.aircraft, 0, false, "fireBlocked");
                }
                return false;   // no DrawPower, no AddECMIntensity, no sound (RadarJammer.cs:65-87)
            }
            catch { return true; }
        }

        static void LogJammer(Aircraft ac, int podsAlive, bool emitting, string why)
        {
            Plugin.Log("MI26_JAMMER {\"t\":" + Num(Time.time) + "," + Plugin.WhoFields(ac) + ",\"podsAlive\":" + podsAlive +
                ",\"emitting\":" + (emitting ? "true" : "false") + ",\"why\":\"" + why + "\",\"ecm\":" + Num(ac.GetECMIntensity()) + "}");   // Aircraft.cs:823-826
        }

        static readonly System.Collections.Generic.Dictionary<PartStatusDisplay, float> lastStatus =
            new System.Collections.Generic.Dictionary<PartStatusDisplay, float>();

        static void StatusChanged(PartStatusDisplay __instance, UnitPart ___unitPart) => LogStatus(__instance, ___unitPart, __instance.displayCondition, null);
        static void StatusDetached(PartStatusDisplay __instance, UnitPart ___unitPart) => LogStatus(__instance, ___unitPart, 0f, "detached");

        static void LogStatus(PartStatusDisplay display, UnitPart part, float level, string state)
        {
            if (!part || !Plugin.IsMi26(part.parentUnit)) return;
            float rounded = Mathf.Round(level * 20f) / 20f;
            if (state == null && lastStatus.TryGetValue(display, out var prev) && Mathf.Approximately(prev, rounded)) return;
            lastStatus[display] = rounded;
            var name = part.name; // FindPart binds partImage by this same GameObject name
            Plugin.Log("MI26_STATUS {\"t\":" + Num(Time.time) + "," + Plugin.WhoFields(part.parentUnit) + ",\"segment\":\"" + name + "\",\"level\":" +
                (state == null ? Num(rounded) : "\"" + state + "\"") + "}");
        }

        static string Num(float v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        // LOGFORMAT MI26_PART: every part detach (also proves the network-synced part death on each peer), with who/unitId
        // (B2 fix 15). Game 0.35: one event, UnitPart.OnDetach, for a part that breaks off itself (attachInfo.Broken) and, through
        // the parent chain, for every part that goes with it: the first logs "cascade":false, the others "cascade":true with
        // their parent.
        static readonly System.Reflection.FieldInfo AttachInfoField = AccessTools.Field(typeof(UnitPart), "attachInfo");
        readonly System.Collections.Generic.HashSet<UnitPart> loggedDetach = new System.Collections.Generic.HashSet<UnitPart>();

        static object AttachInfo(UnitPart part) => AttachInfoField != null && part ? AttachInfoField.GetValue(part) : null;
        static T AttachValue<T>(object info, string name)
        {
            var f = info == null ? null : AccessTools.Field(info.GetType(), name);
            return f == null ? default : (T)f.GetValue(info);
        }

        void PartDetached(UnitPart part) => LogPart(part, !Game035.Broke(part));

        void LogPart(UnitPart part, bool cascade)
        {
            if (!this || !part || !loggedDetach.Add(part)) return;
            var display = aircraft && aircraft.definition ? aircraft.definition.aircraftParameters.StatusDisplay : null;
            bool segment = display && display.GetComponentsInChildren<Transform>(true).Any(t => t.name == part.name);
            bool joint = part is AeroPart ap && ap.Joints != null && ap.Joints.Length > 0;
            var parent = AttachValue<UnitPart>(AttachInfo(part), "ParentPart");
            Plugin.Log("MI26_PART {\"t\":" + Num(Time.time) + "," + Plugin.WhoFields(aircraft ? aircraft : part.parentUnit) +
                ",\"part\":\"" + part.name + "\",\"id\":" + part.id +
                ",\"hp\":" + Num(part.hitPoints) + ",\"joint\":" + (joint ? "true" : "false") +
                ",\"cascade\":" + (cascade ? "true" : "false") + ",\"parent\":" + (parent ? "\"" + parent.name + "\"" : "null") +
                ",\"status\":" + (segment ? "\"" + part.name + "\"" : "null") + "}");
        }

        static bool SkipDonorTacScreen(Cockpit __instance)
        {
            var ac = Fields.Get<Aircraft>(__instance, "aircraft");
            if (!Plugin.IsMi26(ac) || Mi26CockpitOwnsTacScreen) return true;
            __instance.enabled = false;
            return false;
        }
        internal static bool Mi26CockpitOwnsTacScreen = false;   // L5b sets true once Mi26Cockpit retargets Cockpit.tacScreenRender (B2)

        static void AfterPartRepair(AeroPart __instance)
        {
            if (!__instance) return;
            if (__instance.TryGetComponent<PartDamageVisual>(out var visual)) visual.OnRepaired();
            var unit = __instance.parentUnit as Aircraft;
            if (unit && unit.TryGetComponent<Mi26DamageSystems>(out var sys)) sys.OnPartRepaired(__instance);
        }

        // Ka-52 H9 retargeted: a UV-26 point whose part (HoldAft) has detached does not fire.
        static bool FilterDetachedFlarePods(FlareEjector __instance)
        {
            var ac = Fields.Get<Aircraft>(__instance, "aircraft");
            if (!Plugin.IsMi26(ac)) return true;
            var points = Fields.Get<FlareEjector.EjectionPoint[]>(__instance, "ejectionPoints");
            if (points == null || points.Length == 0) return true;
            int active = 0;
            foreach (var p in points) if (p != null && p.part && !p.part.IsDetached()) active++;
            if (active == 0)
            {
                if (ac.TryGetComponent<Mi26DamageSystems>(out var sys)) sys.Alert(ref sys.reportedCmLost, "UV-26 COUNTERMEASURES OFFLINE");
                return false;
            }
            return true;
        }

        void Start()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (!aircraft) aircraft = GetComponent<Aircraft>();
            StartInner();
            SpawnCost.Log("damageSystems", sw, aircraft);
        }

        void StartInner()
        {
            if (jammer) baseJamming = Fields.Get<float>(jammer, "jammingIntensity");
            if (targetDetector)
            {
                baseVisualRange = Fields.Get<float>(targetDetector, "visualRange");
                baseMagnification = Fields.Get<float>(targetDetector, "magnification");
            }
            if (engineL) baseIRMaxL = Fields.Get<float>(engineL, "IRMax");
            if (engineR) baseIRMaxR = Fields.Get<float>(engineR, "IRMax");
            foreach (var part in new[] { podL, podR }) Subscribe(part, e => SyncJammer(), p => SyncJammer());
            foreach (var part in new[] { radomePart, eoPart, noseBayPart }) Subscribe(part, e => SyncSensors(), p => SyncSensors());
            foreach (var part in new[] { exhaustL, exhaustR }) Subscribe(part, e => SyncExhaustIR(), p => SyncExhaustIR());
            Subscribe(rotorMastPart, e => SyncRotorMast(), p => SyncRotorMast());
            // Unit.partLookup also holds parts that complex physics has already unparented (AeroPart.cs:336).
            var lookup = aircraft ? Fields.Get<System.Collections.IList>(aircraft, "partLookup") : null;
            var every = lookup != null && lookup.Count > 0 ? lookup.OfType<UnitPart>().ToArray() : GetComponentsInChildren<UnitPart>(true);
            foreach (var part in every)
                if (part) part.OnDetach += PartDetached;
            SyncJammer();
        }

        void OnDestroy()
        {
            if (jammer is RadarJammer j) { silenced.Remove(j); blockLogged.Remove(j); }
        }

        static void Subscribe(UnitPart part, Action<UnitPart.OnApplyDamage> onDmg, Action<UnitPart> onDetach)
        {
            if (!part) return;
            part.onApplyDamage += onDmg;
            part.OnDetach += onDetach;
        }

        static bool PodAlive(UnitPart pod) => pod && !pod.IsDetached() && pod.hitPoints >= PodAliveHp;

        // Vitebsk (countermeasures.vitebsk): one pod lost halves jammingIntensity; both lost (or < 25 HP) disables it.
        void SyncJammer()
        {
            if (!this) return;
            if (!jammer) return;
            int alive = (PodAlive(podL) ? 1 : 0) + (PodAlive(podR) ? 1 : 0);
            Fields.Set(jammer, "jammingIntensity", baseJamming * alive / 2f);
            // F5-9: the Fire prefix (BlockDeadJammer) is what stops emission and power draw with 0 pods. F5 review G1: `enabled`
            // is left to the native code (Fire sets it, RadarJammer.cs:65; Update clears it 0.1 s after the last Fire together
            // with the aircraft ECM contribution, :92-96). The pre-review `jammer.enabled = alive > 0` stopped that Update and
            // kept the 1-pod ECM on the aircraft with both pods dead.
            if (alive == 0) silenced.Add(jammer); else { silenced.Remove(jammer); blockLogged.Remove(jammer); }
            if (alive == 0)
            {
                var src = Fields.Get<AudioSource>(jammer, "dischargeSource");   // RadarJammer.cs:31
                if (src && src.isPlaying) src.Stop();
            }
            if (alive != lastPodsLogged && aircraft)
            {
                lastPodsLogged = alive;
                LogJammer(aircraft, alive, alive > 0, "pods");
            }
            if (alive == 0) Alert(ref reportedJammerLost, "VITEBSK JAMMER OFFLINE");
        }

        void SyncSensors()
        {
            if (!this) return;
            if (!targetDetector) return;
            bool bayGone = !noseBayPart || noseBayPart.IsDetached();
            bool radarGone = !radomePart || radomePart.IsDetached();
            float f = bayGone ? 0f : Mathf.Min(PartRatio(radomePart), PartRatio(eoPart));
            Fields.Set(targetDetector, "visualRange", Mathf.Lerp(baseVisualRange * 0.5f, baseVisualRange, f));
            Fields.Set(targetDetector, "magnification", Mathf.Lerp(1f, baseMagnification, f));
            var scanner = Fields.Get<Transform>(targetDetector, "scanner");
            if ((radarGone || bayGone) && aircraft && (!scanner || (radomePart && scanner.IsChildOf(radomePart.transform))))
                Fields.Set(targetDetector, "scanner", aircraft.transform);
            if (radarGone || bayGone) Alert(ref reportedRadarLost, "WEATHER RADAR / EO TURRET LOST");
        }

        static float PartRatio(UnitPart p) => !p || p.IsDetached() ? 0f : Mathf.Clamp01(p.hitPoints / 100f);

        void SyncExhaustIR()
        {
            UpdateIR(engineL, exhaustL, baseIRMaxL);
            UpdateIR(engineR, exhaustR, baseIRMaxR);
        }

        static void UpdateIR(TurbineEngine eng, UnitPart exhaust, float baseIR)
        {
            if (!eng) return;
            bool lost = !exhaust || exhaust.IsDetached();
            Fields.Set(eng, "IRMax", lost ? baseIR * ExposedCoreIRFactor : baseIR);
        }

        void SyncRotorMast()
        {
            if (!this) return;
            if (!rotorMastPart || shafts == null) return;
            bool gone = rotorMastPart.IsDetached();
            float cond = gone ? 0f : Mathf.Lerp(0.5f, 1f, Mathf.Clamp01(rotorMastPart.hitPoints / 75f));
            foreach (var shaft in shafts)
            {
                if (!shaft) continue;
                if (cond < Fields.Get<float>(shaft, "condition")) Fields.Set(shaft, "condition", cond);
                if (!reportedMastDmg && (gone || rotorMastPart.hitPoints <= 65f)) { reportedMastDmg = true; shaft.ReportDamage(); }
            }
        }

        void Alert(ref bool reported, string text)
        {
            if (reported) return;
            reported = true;
            if (!aircraft || !GameManager.IsLocalAircraft(aircraft)) return;
            if (SceneSingleton<AircraftActionsReport>.i != null)
                SceneSingleton<AircraftActionsReport>.i.ReportText("<color=#ff5a47>" + text + "</color>", 5f);
        }

        internal void OnPartRepaired(UnitPart part)
        {
            loggedDetach.Remove(part);
            if (part == podL || part == podR) { reportedJammerLost = false; SyncJammer(); }
            if (part == radomePart || part == eoPart || part == noseBayPart) { reportedRadarLost = false; SyncSensors(); }
            if (part == exhaustL || part == exhaustR) SyncExhaustIR();
            if (part == holdAft) reportedCmLost = false;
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
            if (rotorMastPart && !rotorMastPart.IsDetached() && rotorMastPart.hitPoints < 75f && shafts != null && shafts.Length > 0
                && shafts[0] && shafts[0].GetRPMRatio() > 0.35f && GameManager.IsLocalAircraft(aircraft))
                aircraft.ShakeAircraft(Mathf.Clamp01((75f - rotorMastPart.hitPoints) / 75f) * 0.014f, 0f);

            if (aircraft.displayDetail < 1f || aircraft.transform.position.y < Datum.LocalSeaY) return;
            if (smokeSystemId == -1 && SceneSingleton<ParticleEffectManager>.i != null)
                smokeSystemId = SceneSingleton<ParticleEffectManager>.i.GetSystemID("ContactSmoke");
            if (smokeSystemId < 0 || SceneSingleton<ParticleEffectManager>.i == null) return;
            EmitBaySmoke(enginePartL, 72f, C.Markers.Smoke.EngineL, 1.4f, true);
            EmitBaySmoke(enginePartR, 72f, C.Markers.Smoke.EngineR, 1.4f, true);
            EmitBaySmoke(gearboxPart ? gearboxPart : rotorMastPart, 70f, C.Markers.Smoke.Gearbox, 1.2f, false);
            EmitBaySmoke(tailRotorPart, 60f, C.Markers.Smoke.TailGearbox, 0.8f, true);
            EmitBaySmoke(boomMid, 55f, C.Markers.Smoke.BoomMid, 0.9f, false);
        }

        void EmitBaySmoke(UnitPart part, float threshold, Vector3 art, float size, bool sparks)
        {
            if (!part || part.IsDetached() || part.hitPoints >= threshold || !part.rb) return;
            Vector3 worldPos = aircraft.transform.TransformPoint(Airframe.Local(Airframe.U(art)));
            Vector3 vel = part.rb.linearVelocity + Vector3.up * 0.8f;
            SceneSingleton<ParticleEffectManager>.i.EmitParticles(smokeSystemId, 1, worldPos.ToGlobalPosition(), vel,
                0f, 1.8f, 0.35f, size, 0.35f, 1.2f, 0.25f, 0.22f);
            if (sparks && part.hitPoints < threshold * 0.65f && UnityEngine.Random.value > 0.72f)
                aircraft.ThrowSparks(worldPos, vel * 0.25f);
        }
    }
}
