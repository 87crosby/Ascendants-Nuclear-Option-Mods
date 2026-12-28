// OA190Instruments (0.1.9 / runtime 0.1.3): live driver for all 7 cockpit dials (11 articulated needles) of the OA-190.
//
// Each dial needle mesh in the bundle rides its own pivot Transform under OA190_cockpit (mod_cockpit.py):
//   DialPivot_ASI       Airspeed (0..800 km/h, -150..+150 deg)                <- aircraft.speed * 3.6
//   DialPivot_ALT_M     Altimeter 100 m white hand (1,000 m/rev, 0..360 deg)  <- MSL altitude (GlobalPosition.y)
//   DialPivot_ALT_KM    Altimeter 1 km amber hand (10,000 m/rev, 0..360 deg)  <- MSL altitude
//   DialPivot_RPM       Tachometer white hand (0..1600 RPM, -135..+135 deg)   <- ConstantSpeedProp.GetRPM()
//   DialPivot_ATA       Boost inner amber hand (-110..+110 deg)               <- TurbineEngine live power / boost
//   DialPivot_TEMP      Engine temp outer white hand (0..100 C, -120..+120)   <- thermal model (power, speed, alt, damage)
//   DialPivot_FUEL      Fuel quantity inner amber hand (-95..+95 deg)         <- aircraft.GetFuelLevel()
//   DialPivot_OIL       Oil pressure white hand (0..10 bar, -120..+120 deg)   <- RPM / power / engine health model
//   DialPivot_CLK_MIN   Clock minute hand (0..360 deg)                        <- LevelInfo.timeOfDay
//   DialPivot_CLK_HR    Clock hour hand (0..360 deg)                          <- LevelInfo.timeOfDay
//   DialPivot_O2        Oxygen regulator pressure (0..150 bar, -120..+120)    <- bottle pressure (altitude demand + breathing)
//
// Pure calibration & estimation arithmetic lives in OA190InstrumentLogic (OA190RuntimeLogic.cs, offline unit-tested).
// Zero new Harmony patches (runs from OA190AircraftController.LateUpdate via FrameStep), zero new BepInEx config switches,
// zero per-frame heap allocations. Optional QA telemetry log when environment variable OA190DIALS_LOG=1 is set.
using System;
using System.Globalization;
using UnityEngine;

namespace OA190Runtime
{
    public sealed class OA190Instruments : OA190Feature
    {
        const int IdAsi = 0;
        const int IdAltM = 1;
        const int IdAltKm = 2;
        const int IdRpm = 3;
        const int IdAta = 4;
        const int IdTemp = 5;
        const int IdFuel = 6;
        const int IdOil = 7;
        const int IdClkMin = 8;
        const int IdClkHr = 9;
        const int IdO2 = 10;
        const int NeedleCount = 11;

        static readonly string[] PivotNames =
        {
            "DialPivot_ASI",
            "DialPivot_ALT_M",
            "DialPivot_ALT_KM",
            "DialPivot_RPM",
            "DialPivot_ATA",
            "DialPivot_TEMP",
            "DialPivot_FUEL",
            "DialPivot_OIL",
            "DialPivot_CLK_MIN",
            "DialPivot_CLK_HR",
            "DialPivot_O2",
        };

        static readonly bool LogEnv = Environment.GetEnvironmentVariable("OA190DIALS_LOG") == "1";

        readonly Transform[] pivots = new Transform[NeedleCount];
        readonly Quaternion[] baseRots = new Quaternion[NeedleCount];
        readonly float[] lastAngles = new float[NeedleCount];

        ConstantSpeedProp prop;
        TurbineEngine engine;
        UnitPart enginePart;
        UnitPart cockpitPart;
        MeshRenderer probe;

        bool bindAttempted;
        bool bound;
        bool subscribed;
        bool seeded;
        int boundCount;

        // Smoothed instrument states
        float asiMs;
        float altM;
        float propRpm;
        float boostFrac;
        float tempC = 18f;
        float fuelFrac = 0.6f;
        float oilBar;
        float o2Bar = 140f;
        float breathPhase;
        float nextLogTime;

        public OA190Instruments(OA190AircraftController owner) : base(owner, "Instruments")
        {
            for (int i = 0; i < NeedleCount; i++) lastAngles[i] = float.NaN;
        }

        public override bool Enabled => !Failed && owner.Mode != OA190SimMode.None && (!bindAttempted || bound);

        protected internal override void OnModeChanged(OA190SimMode previous, OA190SimMode current)
        {
            if (current == OA190SimMode.None) return;
            if (!bindAttempted) TryBind();
            if (!bound) return;
            if (current == OA190SimMode.Preview)
            {
                ApplyPreviewPose();
            }
            else if (previous == OA190SimMode.None || previous == OA190SimMode.Preview)
            {
                seeded = false;
            }
        }

        void TryBind()
        {
            var a = Aircraft;
            if (a == null || a.cockpit == null) return;
            bindAttempted = true;
            cockpitPart = a.cockpit;
            Transform root = cockpitPart.transform;

            boundCount = 0;
            probe = null;
            for (int i = 0; i < NeedleCount; i++)
            {
                Transform t = root.Find(PivotNames[i]) ?? FindRecursive(root, PivotNames[i]);
                pivots[i] = t;
                if (t != null)
                {
                    baseRots[i] = t.localRotation;
                    boundCount++;
                    if (probe == null) probe = t.GetComponentInChildren<MeshRenderer>(true);
                }
                else
                {
                    baseRots[i] = Quaternion.identity;
                }
            }

            if (boundCount == 0)
            {
                OA190Log.InfoOnce("dials:none", "cockpit dial pivots not found on " + owner.DisplayName + "; static dials kept.");
                return;
            }

            prop = owner.Parts != null ? owner.Parts.FindComponent<ConstantSpeedProp>(OA190Names.Prop) : null;
            engine = owner.Parts != null ? owner.Parts.FindComponent<TurbineEngine>(OA190Names.EngineCore) : null;
            enginePart = owner.Parts != null ? owner.Parts.Find(OA190Names.EngineCore) : null;
            if (prop == null) prop = a.GetComponentInChildren<ConstantSpeedProp>(true);
            if (engine == null) engine = a.GetComponentInChildren<TurbineEngine>(true);

            if (!subscribed)
            {
                owner.LoadoutChanged += HandleRearm;
                subscribed = true;
            }

            bound = true;
            OA190Log.InfoOnce("dials:bound", "cockpit dials bound: " + boundCount + "/" + NeedleCount + " needles active.");
        }

        internal static Transform FindRecursive(Transform root, string name)
        {
            if (root == null) return null;
            int n = root.childCount;
            for (int i = 0; i < n; i++)
            {
                var c = root.GetChild(i);
                if (c.name == name) return c;
                var deeper = FindRecursive(c, name);
                if (deeper != null) return deeper;
            }
            return null;
        }

        void HandleRearm(OA190AircraftController _)
        {
            o2Bar = 140f;
        }

        void ApplyPreviewPose()
        {
            float tod = ReadTimeOfDayHours();
            float fuel = 0.6f;
            if (Aircraft != null)
            {
                float fl = Aircraft.GetFuelLevel();
                if (!float.IsNaN(fl) && !float.IsInfinity(fl) && fl > 0f) fuel = fl;
            }
            WriteNeedle(IdAsi, OA190InstrumentLogic.AsiDeg(0f));
            WriteNeedle(IdAltM, OA190InstrumentLogic.AltMetersDeg(0f));
            WriteNeedle(IdAltKm, OA190InstrumentLogic.AltKmDeg(0f));
            WriteNeedle(IdRpm, OA190InstrumentLogic.RpmDeg(0f));
            WriteNeedle(IdAta, OA190InstrumentLogic.BoostAtaDeg(0f));
            WriteNeedle(IdTemp, OA190InstrumentLogic.TempDeg(18f));
            WriteNeedle(IdFuel, OA190InstrumentLogic.FuelDeg(fuel));
            WriteNeedle(IdOil, OA190InstrumentLogic.OilDeg(0f));
            WriteNeedle(IdClkMin, OA190InstrumentLogic.ClockMinuteDeg(tod));
            WriteNeedle(IdClkHr, OA190InstrumentLogic.ClockHourDeg(tod));
            WriteNeedle(IdO2, OA190InstrumentLogic.O2Deg(140f));
        }

        protected override void FrameStep(float dt)
        {
            if (!bindAttempted) TryBind();
            if (!bound) return;
            if (owner.Mode == OA190SimMode.Preview) return;

            var a = Aircraft;
            if (a == null) return;
            if (dt < 0f || float.IsNaN(dt) || float.IsInfinity(dt)) dt = 0f;
            if (dt > 0.25f) dt = 0.25f;

            bool cockpitLost = cockpitPart == null || cockpitPart.IsDetached() || cockpitPart.hitPoints <= 0f || a.disabled;
            if (cockpitLost)
            {
                if (probe == null || probe.enabled || LogEnv)
                {
                    WriteNeedle(IdAsi, OA190InstrumentLogic.AsiDeg(0f));
                    WriteNeedle(IdAltM, OA190InstrumentLogic.AltMetersDeg(0f));
                    WriteNeedle(IdAltKm, OA190InstrumentLogic.AltKmDeg(0f));
                    WriteNeedle(IdRpm, OA190InstrumentLogic.RpmDeg(0f));
                    WriteNeedle(IdAta, OA190InstrumentLogic.BoostAtaDeg(0f));
                    WriteNeedle(IdTemp, OA190InstrumentLogic.TempDeg(0f));
                    WriteNeedle(IdFuel, OA190InstrumentLogic.FuelDeg(0f));
                    WriteNeedle(IdOil, OA190InstrumentLogic.OilDeg(0f));
                    WriteNeedle(IdO2, OA190InstrumentLogic.O2Deg(0f));
                }
                return;
            }

            // 1. Live aircraft telemetry (allocation-free)
            float rawSpeed = a.speed;
            if (float.IsNaN(rawSpeed) || float.IsInfinity(rawSpeed) || rawSpeed < 0f) rawSpeed = 0f;

            float rawAlt = a.transform.GlobalPosition().y;
            if (float.IsNaN(rawAlt) || float.IsInfinity(rawAlt)) rawAlt = 0f;
            if (rawAlt < 0f) rawAlt = 0f;

            float rawFuel = a.GetFuelLevel();
            if (float.IsNaN(rawFuel) || float.IsInfinity(rawFuel)) rawFuel = 0f;
            rawFuel = Mathf.Clamp01(rawFuel);

            float rawRpm = 0f;
            float rpmRatio = 0f;
            if (prop != null)
            {
                rawRpm = prop.GetRPM();
                rpmRatio = prop.GetRPMRatio();
            }
            else if (engine != null)
            {
                rpmRatio = engine.GetRPMRatio();
                rawRpm = rpmRatio * OA190Names.PropRpmLimit;
            }
            if (float.IsNaN(rawRpm) || float.IsInfinity(rawRpm) || rawRpm < 0f) rawRpm = 0f;
            if (float.IsNaN(rpmRatio) || float.IsInfinity(rpmRatio) || rpmRatio < 0f) rpmRatio = 0f;

            bool engRunning = false;
            float powerFrac = 0f;
            if (engine != null)
            {
                bool operable = engine.IsOperable();
                engRunning = a.Ignition && operable && a.airDensity > OA190Config.Supercharger.MinAirDensity;
                float maxP = engine.GetMaxPower();
                if (maxP > 1f) powerFrac = Mathf.Clamp01(engine.GetPower() / maxP);
                if (engRunning && powerFrac <= 0.001f && owner.Mode == OA190SimMode.Remote)
                {
                    var inp = a.GetInputs();
                    if (inp != null) powerFrac = Mathf.Clamp01(inp.throttle);
                }
            }
            else
            {
                engRunning = a.Ignition && rawRpm > 120f;
                var inp = a.GetInputs();
                powerFrac = engRunning && inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
            }

            float engHpFrac = 1f;
            if (enginePart != null)
            {
                if (enginePart.IsDetached()) engHpFrac = 0f;
                else engHpFrac = Mathf.Clamp01(enginePart.hitPoints * 0.01f);
            }

            float targetBoost = OA190InstrumentLogic.BoostFrac(engRunning, powerFrac, rawRpm);
            float targetTemp = OA190InstrumentLogic.TargetTempC(engRunning, powerFrac, rawSpeed, rawAlt, engHpFrac);
            float targetOil = OA190InstrumentLogic.TargetOilBar(engRunning, rpmRatio, powerFrac, engHpFrac);
            float tod = ReadTimeOfDayHours();

            // 2. Smooth physical instrument response (seed instantaneously on spawn; air-spawns start with a warm engine
            //    even before TurbineEngine's first Update tick raises currentPower from 0)
            if (!seeded)
            {
                seeded = true;
                bool airSpawn = rawSpeed > 25f;
                asiMs = rawSpeed;
                altM = rawAlt;
                propRpm = rawRpm;
                boostFrac = airSpawn && targetBoost < 0.05f ? 0.50f : targetBoost;
                tempC = airSpawn && targetTemp < 50f ? 68f : targetTemp;
                fuelFrac = rawFuel;
                oilBar = airSpawn && targetOil < 4f ? 6.5f : targetOil;
                o2Bar = 140f;
            }
            else
            {
                asiMs = OA190InstrumentLogic.SmoothApproach(asiMs, rawSpeed, 0.08f, dt);
                altM = OA190InstrumentLogic.SmoothApproach(altM, rawAlt, 0.05f, dt);
                propRpm = OA190InstrumentLogic.SmoothApproach(propRpm, rawRpm, 0.08f, dt);
                boostFrac = OA190InstrumentLogic.SmoothApproach(boostFrac, targetBoost, 0.12f, dt);
                tempC = OA190InstrumentLogic.SmoothApproach(tempC, targetTemp, 10.0f, dt);
                fuelFrac = OA190InstrumentLogic.SmoothApproach(fuelFrac, rawFuel, 0.15f, dt);
                oilBar = OA190InstrumentLogic.SmoothApproach(oilBar, targetOil, 0.70f, dt);
                o2Bar = Mathf.Max(0f, o2Bar - OA190InstrumentLogic.O2BurnRateBarPerSec(rawAlt) * dt);
                breathPhase += dt * 1.5707964f;   // ~0.25 Hz gentle pilot breathing cycle
                if (breathPhase > 6.2831853f) breathPhase -= 6.2831853f;
            }

            float o2Display = o2Bar > 5f ? Mathf.Clamp(o2Bar - 1.2f * (0.5f + 0.5f * Mathf.Sin(breathPhase)), 0f, 150f) : o2Bar;

            // 3. Only write transforms when cockpit is drawn (or QA log is enabled)
            bool logDue = LogEnv && owner.IsLocalPlayer && Time.time >= nextLogTime;
            bool drawn = probe == null || probe.enabled;
            if (!drawn && !logDue) return;

            float aAsi = OA190InstrumentLogic.AsiDeg(asiMs);
            float aAltM = OA190InstrumentLogic.AltMetersDeg(altM);
            float aAltKm = OA190InstrumentLogic.AltKmDeg(altM);
            float aRpm = OA190InstrumentLogic.RpmDeg(propRpm);
            float aAta = OA190InstrumentLogic.BoostAtaDeg(boostFrac);
            float aTemp = OA190InstrumentLogic.TempDeg(tempC);
            float aFuel = OA190InstrumentLogic.FuelDeg(fuelFrac);
            float aOil = OA190InstrumentLogic.OilDeg(oilBar);
            float aClkMin = OA190InstrumentLogic.ClockMinuteDeg(tod);
            float aClkHr = OA190InstrumentLogic.ClockHourDeg(tod);
            float aO2 = OA190InstrumentLogic.O2Deg(o2Display);

            WriteNeedle(IdAsi, aAsi);
            WriteNeedle(IdAltM, aAltM);
            WriteNeedle(IdAltKm, aAltKm);
            WriteNeedle(IdRpm, aRpm);
            WriteNeedle(IdAta, aAta);
            WriteNeedle(IdTemp, aTemp);
            WriteNeedle(IdFuel, aFuel);
            WriteNeedle(IdOil, aOil);
            WriteNeedle(IdClkMin, aClkMin);
            WriteNeedle(IdClkHr, aClkHr);
            WriteNeedle(IdO2, aO2);

            if (logDue)
            {
                nextLogTime = Time.time + 1.0f;
                LogTelemetry(tod, o2Display, aAsi, aAltM, aAltKm, aRpm, aAta, aTemp, aFuel, aOil, aClkMin, aClkHr, aO2);
            }
        }

        static float ReadTimeOfDayHours()
        {
            var level = NetworkSceneSingleton<LevelInfo>.i;
            if (level != null)
            {
                float t = level.timeOfDay;
                if (!float.IsNaN(t) && !float.IsInfinity(t)) return t;
            }
            return 12f + Time.timeSinceLevelLoad / 3600f;
        }

        void WriteNeedle(int idx, float angleDeg)
        {
            var p = pivots[idx];
            if (p == null) return;
            if (!float.IsNaN(lastAngles[idx]) && Mathf.Abs(lastAngles[idx] - angleDeg) < 0.02f) return;
            lastAngles[idx] = angleDeg;
            p.localRotation = baseRots[idx] * Quaternion.Euler(0f, 0f, -angleDeg);
        }

        void LogTelemetry(float tod, float o2Disp, float aAsi, float aAltM, float aAltKm, float aRpm, float aAta,
            float aTemp, float aFuel, float aOil, float aClkMin, float aClkHr, float aO2)
        {
            var ic = CultureInfo.InvariantCulture;
            OA190Log.Info("OA190DIALS " +
                "asi=" + (asiMs * 3.6f).ToString("F1", ic) + "kmh(" + aAsi.ToString("F1", ic) + "d) " +
                "alt=" + altM.ToString("F1", ic) + "m(m:" + aAltM.ToString("F1", ic) + "d,k:" + aAltKm.ToString("F1", ic) + "d) " +
                "rpm=" + propRpm.ToString("F0", ic) + "(" + aRpm.ToString("F1", ic) + "d) " +
                "ata=" + boostFrac.ToString("F2", ic) + "(" + aAta.ToString("F1", ic) + "d) " +
                "temp=" + tempC.ToString("F1", ic) + "C(" + aTemp.ToString("F1", ic) + "d) " +
                "fuel=" + (fuelFrac * 100f).ToString("F1", ic) + "%(" + aFuel.ToString("F1", ic) + "d) " +
                "oil=" + oilBar.ToString("F2", ic) + "b(" + aOil.ToString("F1", ic) + "d) " +
                "clk=" + tod.ToString("F2", ic) + "h(m:" + aClkMin.ToString("F1", ic) + "d,h:" + aClkHr.ToString("F1", ic) + "d) " +
                "o2=" + o2Disp.ToString("F1", ic) + "b(" + aO2.ToString("F1", ic) + "d)");
        }

        protected override void RestoreNative()
        {
            if (subscribed)
            {
                owner.LoadoutChanged -= HandleRearm;
                subscribed = false;
            }
            for (int i = 0; i < NeedleCount; i++)
            {
                if (pivots[i] != null) pivots[i].localRotation = baseRots[i];
                lastAngles[i] = float.NaN;
            }
            bound = false;
        }

        protected override void ReleaseOnTeardown()
        {
            if (subscribed)
            {
                owner.LoadoutChanged -= HandleRearm;
                subscribed = false;
            }
            bound = false;
        }
    }
}
