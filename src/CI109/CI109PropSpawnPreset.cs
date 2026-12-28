// CI109PropSpawnPreset: governed propeller state on the first physics frame of an air spawn, and the FBW pitch-trim preset (L65;
// design.json 1.5 propulsion.spawnPreset, propulsion.ConstantSpeedProp.PropPitch, flightControls.spawnTrim; constants CI109Config.SpawnPreset
// and CI109Config.SpawnTrim, generated from the design through CI109Names).
//
// Native facts (decompiled Assembly-CSharp via game_api.py: Aircraft.cs, ConstantSpeedProp.cs, ControlsFilter.cs, WeaponManager.cs, Unit.cs):
//   * Aircraft.OnStartClient on the simulating peer (Aircraft.cs:1152-1245): SetLocalSim -> SetComplexPhysics (CI109AircraftController
//     attaches, this feature subscribes) -> SpawnedInPosition :1214 (speed = rb.velocity.magnitude, radarAlt measured, onSpawnedInPosition
//     raised) -> air spawn when radarAlt > definition.spawnOffset.y + 1 (throttle 0.6, gear up) -> InitializeUnit :1240 -> Unit.onInitialize
//     (Unit.cs:742-745): WeaponManager_OnInitialize (subscribed in WeaponManager.Awake, so before this feature) spawns the loadout
//     (WeaponManager.cs:281-303); ConstantSpeedProp_OnInitialize sets RPM = 1.1 x rpmLimit (same air test). The first FixedUpdate follows.
//   * ConstantSpeedProp.FixedUpdate: propPitch = PropPitch (:700); AutoPropPitch() (:701); ...; blade.SetPitch((PropPitch - propPitch) x
//     (-turnDirection) x (-pitchDirection)) (:732). A PREFIX on the private AutoPropPitch therefore writes PropPitch after the cached copy
//     and the same FixedUpdate turns the blade transforms by exactly the preset change; the native PID step that follows adds at most
//     pitchRate x dt. Writing PropPitch anywhere else would desynchronise blade transforms and PropPitch. The blade law (:165-215) works at
//     0.75 x currentLength (= liftTransform local z) with rotationRate = RPM x 0.1047; zero blade AoA where the blade angle equals the
//     inflow angle atan2(V_axial, 0.75 R omega). Blade angle = PropPitch - bladeAngleOffset_deg (design; the 0.1.1 build authored the
//     lift frames flat at the serialized PropPitch 35; L65 convention: offset 0 and serialized 0, blade angle = PropPitch over the full
//     0-90 deg range, COIN / OA-27).
//   * ControlsFilter.FlyByWire (ControlsFilter.cs:74-300): private float pitchAdjuster, the pitch integrator the FBW outputs as inputs.pitch
//     (:271-273, clamped to [-1, 1]; + = push); Filter runs from the pilot state (PilotPlayerState.FixedUpdateState -> Aircraft.FilterInputs,
//     autopilots likewise) every physics step once speed >= minSpeed and radarAlt >= minAlt; it starts at 0 on a fresh aircraft. Public
//     access: Aircraft.GetControlsFilter().GetFlyByWire(); FlyByWire.Enabled is public.
//
// Trigger: the native air test at Aircraft.onSpawnedInPosition (once per aircraft; late attach: the first FixedUpdate). Skipped for an
// inoperable prop, a prop on a detached part and a non-simulating (remote / preview) aircraft. Writes:
//   prop (first AutoPropPitch after the air spawn, CI109Config.SpawnPreset.ApplyFrames calls):
//     RPM = RpmRatio x rpmLimit, angularVelocity = RPM x 2 pi / 60, rpmRatio = RpmRatio (PropAnimate derives it in Update, so a first
//     FixedUpdate would otherwise see 0);
//     blade angle (L65) = clamp(atan2(V_ax, 0.75 x R x omegaGov) + AoaOffsetDeg, bladeMinPitch, bladeMaxPitch) with V_ax = Dot(prop.forward,
//     spinner rb velocity - wind) (the native hubAirVelocity), omegaGov = the written RPM in rad/s, R = the live mean
//     PropBlade.GetCurrentLength (the native law's input; design LiftRadius as the fallback, a mismatch over 1 % is logged once);
//     PropPitch = blade angle + BladeAngleOffsetDeg (clamped). Design without the law (<= 1.4): PropPitch = SerializedPitchDeg (0.1.1);
//     Transmission.throttlePosition = clamp01(throttle x nominalPower / maxPower), throttleSmoothingVel = 0.
//   FBW (Unit.onInitialize after the air test, i.e. after the loadout spawned and before the first FixedUpdate; late attach: the first
//     controller step): pitchAdjuster = CI109SpawnPresetLogic.SpawnTrim(ammo state, TAS x sqrt(rho / rhoRef)) from the design table
//     (flightControls.spawnTrim.pitchAdjuster noAmmo / ammo in TAS at state.rhoRef, linear in speed, clamped at the ends and to [-1, 1];
//     TAS = |root rb velocity - wind|, rho = LevelInfo.GetAirDensity(altitude), the native FBW density source); ammo state = any weapon
//     station of a gun set (CI109Names.GunSets) holds ammo (or, when no gun station maps, a gun set has a loaded mount). FBW disabled or no
//     design table: no write (logged once).
// Switch [Features] PropSpawnPreset (prop and FBW presets together). Off: the native transient (blades at the serialized pitch with the
// native 1.1 x rpmLimit, FBW trim from 0). Per-step cost: one Dictionary.Count read per ConstantSpeedProp.AutoPropPitch while nothing is
// pending.
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace CI109Runtime
{
    public sealed class CI109PropSpawnPreset : CI109Feature
    {
        // ---- native members (CI109Reflect: null + one log line when missing; a missing member skips that write or the preset) -----
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> RpmLimit = CI109Reflect.Field<ConstantSpeedProp, float>("rpmLimit");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> AngularVelocity = CI109Reflect.Field<ConstantSpeedProp, float>("angularVelocity");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> RpmRatioField = CI109Reflect.Field<ConstantSpeedProp, float>("rpmRatio");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> BladeMinPitch = CI109Reflect.Field<ConstantSpeedProp, float>("bladeMinPitch");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> BladeMaxPitch = CI109Reflect.Field<ConstantSpeedProp, float>("bladeMaxPitch");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> NominalPower = CI109Reflect.Field<ConstantSpeedProp, float>("nominalPower");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, UnitPart> PropUnitPart = CI109Reflect.Field<ConstantSpeedProp, UnitPart>("unitPart");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, Transmission> PropTransmission = CI109Reflect.Field<ConstantSpeedProp, Transmission>("transmission");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, List<ConstantSpeedProp.PropBlade>> Blades =
            CI109Reflect.Field<ConstantSpeedProp, List<ConstantSpeedProp.PropBlade>>("blades");
        static readonly AccessTools.FieldRef<Transmission, float> ThrottlePosition = CI109Reflect.Field<Transmission, float>("throttlePosition");
        static readonly AccessTools.FieldRef<Transmission, float> ThrottleSmoothingVel = CI109Reflect.Field<Transmission, float>("throttleSmoothingVel");
        /// <summary>Aircraft.spawnedInPosition (private): set by SpawnedInPosition; read only when the controller attaches late.</summary>
        static readonly AccessTools.FieldRef<Aircraft, bool> SpawnedInPositionFlag = CI109Reflect.Field<Aircraft, bool>("spawnedInPosition");
        /// <summary>ControlsFilter.FlyByWire.pitchAdjuster (private float, ControlsFilter.cs:156): the FBW pitch integrator (L65 trim preset).</summary>
        static readonly AccessTools.FieldRef<ControlsFilter.FlyByWire, float> PitchAdjuster = CI109Reflect.Field<ControlsFilter.FlyByWire, float>("pitchAdjuster");
        // design switches read through static fields (the generated values are consts: no compile-time dead branch either way)
        static readonly bool SpeedLaw = CI109Config.SpawnPreset.SpeedLaw;
        static readonly bool TrimPresent = CI109Config.SpawnTrim.Present;

        /// <summary>One prop waiting for its preset.</summary>
        sealed class Pending
        {
            public CI109PropSpawnPreset feature;
            public int index;                 // engine index 0..3 (CI109Names.EngineProps)
            public UnitPart part;
            public int framesLeft;
        }

        /// <summary>Props of every aircraft that still wait for their preset (the prefix's fast path reads only Count).</summary>
        static readonly Dictionary<ConstantSpeedProp, Pending> pending = new Dictionary<ConstantSpeedProp, Pending>();
        internal static int PendingCount => pending.Count;

        bool subscribed, evaluated, evaluateLate, trimDone;
        int expected, applied, resolved;
        readonly float[] appliedPitch = new float[4];
        readonly float[] appliedVax = new float[4];
        readonly float[] appliedInflow = new float[4];
        readonly float[] appliedRadius = new float[4];
        float appliedThrottle, spawnRadarAlt;
        readonly List<WeaponStation> stationScratch = new List<WeaponStation>(2);

        public CI109PropSpawnPreset(CI109AircraftController owner) : base(owner, "PropSpawnPreset")
        {
            var a = owner.Aircraft;
            if (a == null) return;
            a.onSpawnedInPosition += HandleSpawnedInPosition;
            a.onInitialize += HandleInitialize;
            subscribed = true;
            // attached after SpawnedInPosition already ran (not the native OnStartClient order): evaluate on the first FixedUpdate
            if (SpawnedInPositionFlag != null && SpawnedInPositionFlag(a)) evaluateLate = true;
        }

        /// <summary>The preset acts only on the simulating peer of a networked aircraft (forces and governor state live there).</summary>
        public override bool Enabled => CI109Plugin.On(CI109Plugin.PropSpawnPreset) && (owner.Mode == CI109SimMode.Local || (owner.Aircraft != null && owner.Aircraft.networked && owner.Aircraft.LocalSim));   // 0.35: an AI aircraft is placed in simple physics

        // ---- QA reflection API ------------------------------------------------------------------------------------------------------
        /// <summary>True once the air-spawn test passed and props were queued for this aircraft.</summary>
        public bool AirSpawn { get; private set; }
        /// <summary>Props that received the preset on this aircraft (0..4).</summary>
        public int AppliedCount => applied;
        /// <summary>PropPitch written on the first prop (deg), its V_ax (m/s), the 0.75 R inflow angle (deg) and the R used (m).</summary>
        public float AppliedPitch => appliedPitch[0];
        public float AppliedVax => appliedVax[0];
        public float AppliedInflowDeg => appliedInflow[0];
        public float AppliedRadius => appliedRadius[0];
        /// <summary>FBW trim preset: written, value, value found before the write, state ("ammo" / "noAmmo"), spawn speed, gun rounds.</summary>
        public bool TrimApplied { get; private set; }
        public float TrimValue { get; private set; } = float.NaN;
        public float TrimBefore { get; private set; } = float.NaN;
        public string TrimState { get; private set; }
        public float TrimSpeed { get; private set; } = float.NaN;
        public int TrimGunRounds { get; private set; }
        public string TrimSkip { get; private set; } = "NotRunYet";

        void HandleSpawnedInPosition()
        {
            try { Evaluate("onSpawnedInPosition"); }
            catch (Exception e) { Fail(e); }
        }

        void HandleInitialize()
        {
            try { ApplyTrim("onInitialize"); }
            catch (Exception e) { Fail(e); }
        }

        protected override void FixedStep(float dt)
        {
            if (evaluateLate)
            {
                evaluateLate = false;
                Evaluate("late attach");
            }
            // fallback: onInitialize was missed (late attach) -> first controller step (after this step's FBW Filter)
            if (!trimDone && evaluated) ApplyTrim("first step");
        }

        void Evaluate(string source)
        {
            if (evaluated || Failed) return;
            evaluated = true;
            evaluateLate = false;
            var a = Aircraft;
            if (a == null || !Enabled || !a.LocalSim || a.definition == null) return;
            // native hot-start test (Aircraft.OnStartClient, ConstantSpeedProp_OnInitialize, TurbineEngine_OnInitialize)
            if (!(a.radarAlt > a.definition.spawnOffset.y + 1f)) return;
            if (RpmLimit == null || AngularVelocity == null || BladeMinPitch == null || BladeMaxPitch == null)
            {
                CI109Log.WarnOnce("spawnpreset:members", "air-spawn prop preset unavailable (ConstantSpeedProp members not accessible); props start natively.");
                return;
            }
            AirSpawn = true;
            spawnRadarAlt = a.radarAlt;
            var parts = owner.Parts;
            for (int i = 0; i < CI109Names.EngineProps.Length && i < 4; i++)
            {
                var prop = parts.FindComponent<ConstantSpeedProp>(CI109Names.EngineProps[i]);
                if (prop == null) continue;
                var part = PropUnitPart != null ? PropUnitPart(prop) : null;
                if (part == null) part = parts.Find(CI109Names.EngineProps[i]);
                if (!prop.IsOperable() || (part != null && part.IsDetached())) continue;
                pending[prop] = new Pending { feature = this, index = i, part = part, framesLeft = Mathf.Max(1, CI109Config.SpawnPreset.ApplyFrames) };
                expected++;
            }
            CI109Log.Verbose($"{owner.DisplayName}: air spawn ({source}, radarAlt {spawnRadarAlt:F0} m): {expected} props queued for the governed preset.");
        }

        // ---- FBW trim preset (L65) ----------------------------------------------------------------------------------------------------
        void ApplyTrim(string source)
        {
            if (trimDone || Failed) return;
            var a = Aircraft;
            if (a == null || !Enabled || !a.LocalSim) return;
            if (!evaluated) return;              // onSpawnedInPosition not seen yet (late attach): the FixedStep path evaluates first
            trimDone = true;
            if (!AirSpawn) { TrimSkip = "GroundSpawn"; return; }
            if (!TrimPresent)
            {
                TrimSkip = "NoDesignTable";
                CI109Log.InfoOnce("spawntrim:nodesign", "FBW spawn trim (L65) not applied: the design has no flightControls.spawnTrim table (design <= 1.4).");
                return;
            }
            var filter = a.GetControlsFilter();
            var fbw = filter != null ? filter.GetFlyByWire() : null;
            if (fbw == null || PitchAdjuster == null)
            {
                TrimSkip = "NoFlyByWire";
                CI109Log.WarnOnce("spawntrim:nofbw", "FBW spawn trim (L65) not applied on " + owner.DisplayName + ": " +
                    (fbw == null ? "no ControlsFilter / FlyByWire" : "ControlsFilter.FlyByWire.pitchAdjuster not accessible") + ".");
                return;
            }
            if (!fbw.Enabled)
            {
                TrimSkip = "FlyByWireDisabled";
                CI109Log.InfoOnce("spawntrim:fbwoff", "FBW spawn trim (L65) not applied on " + owner.DisplayName + ": FlyByWire.Enabled is false.");
                return;
            }
            bool ammo = GunAmmo(out int rounds, out int gunStations, out int loadedGunSets);
            // design speed basis: true airspeed at rhoRef -> look up TAS x sqrt(rho / rhoRef) (same dynamic pressure)
            float tas = a.speed;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            var body = a.rb;
            if (level != null && body != null) tas = (body.velocity - level.GetWind(a.transform.GlobalPosition())).magnitude;
            float rho = LevelInfo.GetAirDensity(a.transform.GlobalPosition().y);
            float speed = CI109SpawnPresetLogic.TrimLookupSpeed(tas, rho, CI109Config.SpawnTrim.RhoRef);
            float v = CI109SpawnPresetLogic.SpawnTrim(ammo, speed, CI109Config.SpawnTrim.NoAmmoSpeed, CI109Config.SpawnTrim.NoAmmoValue,
                CI109Config.SpawnTrim.AmmoSpeed, CI109Config.SpawnTrim.AmmoValue);
            if (float.IsNaN(v))
            {
                TrimSkip = "NonFinite";
                CI109Log.WarnOnce("spawntrim:nan", "FBW spawn trim (L65) not applied on " + owner.DisplayName + ": no table value for speed " +
                    speed.ToString("0.#", CultureInfo.InvariantCulture) + " m/s (" + (ammo ? "ammo" : "noAmmo") + ").");
                return;
            }
            float before = PitchAdjuster(fbw);
            PitchAdjuster(fbw) = v;
            TrimApplied = true; TrimValue = v; TrimBefore = before; TrimState = ammo ? "ammo" : "noAmmo"; TrimSpeed = speed; TrimGunRounds = rounds;
            TrimSkip = "None";
            CI109Log.Info("FBW spawn trim (L65) on " + owner.DisplayName + " (" + source + "): pitchAdjuster " + before.ToString("0.###", CultureInfo.InvariantCulture) +
                " -> " + v.ToString("0.###", CultureInfo.InvariantCulture) + " (design table '" + TrimState + "' at " + speed.ToString("0.#", CultureInfo.InvariantCulture) +
                " m/s = TAS " + tas.ToString("0.#", CultureInfo.InvariantCulture) + " x sqrt(rho " + rho.ToString("0.####", CultureInfo.InvariantCulture) + " / rhoRef " +
                CI109Config.SpawnTrim.RhoRef.ToString("0.####", CultureInfo.InvariantCulture) + "); gun rounds " + rounds + " on " + gunStations + " stations, loaded gun sets " + loadedGunSets + "/" + CI109Names.GunSets.Length + ").");
        }

        /// <summary>"ammo" state: a weapon station of a gun set holds ammo; when no gun station maps (unauthored indices), a loaded gun mount.</summary>
        bool GunAmmo(out int rounds, out int stations, out int loadedSets)
        {
            rounds = 0; stations = 0; loadedSets = 0;
            var st = owner.Stations;
            if (st == null) return false;
            st.Invalidate();
            for (int i = 0; i < CI109Names.GunSets.Length; i++)
            {
                int s = CI109Names.GunSets[i];
                if (st.GetLoadedMount(s) != null) loadedSets++;
                st.GetStations(s, stationScratch);
                for (int k = 0; k < stationScratch.Count; k++)
                {
                    var w = stationScratch[k];
                    if (w == null) continue;
                    stations++;
                    if (w.Ammo > 0) rounds += w.Ammo;
                }
            }
            stationScratch.Clear();
            return rounds > 0 || (stations == 0 && loadedSets > 0);
        }

        /// <summary>Called by the AutoPropPitch prefix for a prop that is pending. Returns normally when the prop is not pending.</summary>
        internal static void TryApply(ConstantSpeedProp prop)
        {
            if (prop == null || !pending.TryGetValue(prop, out var p)) return;
            var f = p.feature;
            bool done;
            try { done = !f.Apply(prop, p) || --p.framesLeft <= 0; }
            catch (Exception e)
            {
                pending.Remove(prop);
                f.Fail(e);
                return;
            }
            if (!done) return;
            pending.Remove(prop);
            f.OnResolved();
        }

        /// <summary>A queued prop got all its preset frames or was skipped; one summary line once every queued prop is resolved.</summary>
        void OnResolved()
        {
            if (++resolved == expected) LogSummary();
        }

        /// <summary>Write the governed state into one prop. False when the prop must be skipped (removed from the queue).</summary>
        bool Apply(ConstantSpeedProp prop, Pending p)
        {
            var a = Aircraft;
            if (Failed || a == null || !Enabled || !a.LocalSim) return false;
            if (!prop.IsOperable() || (p.part != null && p.part.IsDetached())) return false;
            // CI-109 lean fork: no runtime feathering (PB-264 Propulsion dropped); the native governor owns the single prop

            float rpmLimit = RpmLimit(prop);
            if (!(rpmLimit > 0f)) return false;
            float rpm = CI109SpawnPresetLogic.Rpm(CI109Config.SpawnPreset.RpmRatio, rpmLimit);
            float omega = CI109SpawnPresetLogic.Omega(rpm);

            // V_ax: the native hubAirVelocity (unitPart.rb.velocity - wind; zero without LevelInfo) along the prop axis
            Vector3 air = Vector3.zero;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            var rb = p.part != null && p.part.rb != null ? p.part.rb : a.rb;
            if (level != null && rb != null) air = rb.velocity - level.GetWind(prop.transform.GlobalPosition());
            float vAx = Vector3.Dot(prop.transform.forward, air);

            float throttle = a.GetInputs().throttle;
            float min = BladeMinPitch(prop), max = BladeMaxPitch(prop);
            float radius = MeanBladeLength(prop);
            float inflow = float.NaN, pitch;
            if (SpeedLaw)
            {
                // L65: blade angle = atan2(V_ax, 0.75 R omegaGov) + aoaOffset (small positive spawn thrust), PropPitch = angle + offset (0)
                inflow = CI109SpawnPresetLogic.LawPitch(vAx, radius, omega, 0f, -90f, 90f);
                float angle = CI109SpawnPresetLogic.LawPitch(vAx, radius, omega, CI109Config.SpawnPreset.AoaOffsetDeg,
                    min - CI109Config.SpawnPreset.BladeAngleOffsetDeg, max - CI109Config.SpawnPreset.BladeAngleOffsetDeg);
                pitch = CI109SpawnPresetLogic.PropPitchFor(angle, CI109Config.SpawnPreset.BladeAngleOffsetDeg, min, max);
            }
            else
            {
                // design <= 1.4 (no law): the 0.1.1 fixed spawn pitch
                pitch = CI109SpawnPresetLogic.Pitch(CI109Config.SpawnPreset.SerializedPitchDeg, min, max);
            }

            prop.RPM = rpm;
            AngularVelocity(prop) = omega;
            if (RpmRatioField != null) RpmRatioField(prop) = CI109Config.SpawnPreset.RpmRatio;
            prop.PropPitch = pitch;

            var transmission = PropTransmission != null ? PropTransmission(prop) : null;
            if (transmission != null && ThrottlePosition != null)
            {
                float maxPower = transmission.GetMaxPower();
                float nominal = NominalPower != null ? NominalPower(prop) : maxPower;
                ThrottlePosition(transmission) = CI109SpawnPresetLogic.ThrottlePosition(throttle, nominal, maxPower);
                if (ThrottleSmoothingVel != null) ThrottleSmoothingVel(transmission) = 0f;
            }

            if (p.index >= 0 && p.index < appliedPitch.Length)
            {
                appliedPitch[p.index] = pitch; appliedVax[p.index] = vAx; appliedInflow[p.index] = inflow; appliedRadius[p.index] = radius;
            }
            appliedThrottle = throttle;
            if (p.framesLeft == Mathf.Max(1, CI109Config.SpawnPreset.ApplyFrames)) applied++;   // first preset frame of this prop
            return true;
        }

        void LogSummary()
        {
            var inv = CultureInfo.InvariantCulture;
            string law = SpeedLaw
                ? "blade angle atan2(V_ax " + appliedVax[0].ToString("0.0", inv) + ", 0.75 x R " + appliedRadius[0].ToString("0.###", inv) + " x omegaGov) + " +
                  CI109Config.SpawnPreset.AoaOffsetDeg.ToString("0.##", inv) + " (inflow " + appliedInflow[0].ToString("0.0", inv) + ") -> PropPitch " +
                  appliedPitch[0].ToString("0.0", inv) + " deg (blade-angle offset " + CI109Config.SpawnPreset.BladeAngleOffsetDeg.ToString("0.#", inv) + ", L65)"
                : "PropPitch " + appliedPitch[0].ToString("0.0", inv) + " deg (design without the L65 law: serialized " +
                  CI109Config.SpawnPreset.SerializedPitchDeg.ToString("0.#", inv) + ")";
            CI109Log.Info($"air-spawn prop preset on {owner.DisplayName}: {applied}/{expected} props, radarAlt {spawnRadarAlt:F0} m, " +
                $"throttle {appliedThrottle:F2}, rpm {CI109Config.SpawnPreset.RpmRatio:F2} x rpmLimit, {law}.");
        }

        /// <summary>Mean current blade length (PropBlade.GetCurrentLength = liftTransform local z, shortened by blade damage: the R of the
        /// native blade law); the design LiftRadius when the blade list is unreadable. A live value off the design by more than 1 % is logged once.</summary>
        static float MeanBladeLength(ConstantSpeedProp prop)
        {
            var blades = Blades != null ? Blades(prop) : null;
            if (blades != null && blades.Count > 0)
            {
                float sum = 0f; int n = 0;
                for (int i = 0; i < blades.Count; i++)
                {
                    var b = blades[i];
                    if (b == null) continue;
                    float l = b.GetCurrentLength();
                    if (l > 0f) { sum += l; n++; }
                }
                if (n > 0)
                {
                    float mean = sum / n;
                    float design = CI109Config.SpawnPreset.LiftRadius;
                    if (design > 0f && Math.Abs(mean - design) > CI109Config.SpawnPreset.LiftRadiusWarnRel * design)
                        CI109Log.WarnOnce("spawnpreset:radius", "air-spawn preset: live blade lift radius " + mean.ToString("0.###", CultureInfo.InvariantCulture) +
                            " m differs from the design liftTransform_z_R " + design.ToString("0.###", CultureInfo.InvariantCulture) + " m (bundle / design mismatch; the live value is used).");
                    return mean;
                }
            }
            return CI109Config.SpawnPreset.LiftRadius;
        }

        void ClearPending()
        {
            if (pending.Count == 0) return;
            var remove = new List<ConstantSpeedProp>();
            foreach (var kv in pending) if (kv.Value.feature == this || kv.Key == null) remove.Add(kv.Key);
            for (int i = 0; i < remove.Count; i++) pending.Remove(remove[i]);
        }

        void Unsubscribe()
        {
            if (!subscribed) return;
            subscribed = false;
            var a = owner.Aircraft;
            if (!ReferenceEquals(a, null))
            {
                a.onSpawnedInPosition -= HandleSpawnedInPosition;   // managed events: safe on a destroyed shell
                a.onInitialize -= HandleInitialize;
            }
        }

        /// <summary>One-shot writes: nothing to hand back; drop this aircraft's queue (switch off, failure, plugin unload).</summary>
        protected override void RestoreNative()
        {
            ClearPending();
            Unsubscribe();
        }

        /// <summary>Aircraft destroyed: release the static queue entries and the event subscriptions.</summary>
        protected override void ReleaseOnTeardown()
        {
            ClearPending();
            Unsubscribe();
        }
    }

    /// <summary>ConstantSpeedProp.AutoPropPitch (private void, called from FixedUpdate after propPitch = PropPitch): the air-spawn
    /// preset is written here so the native blade.SetPitch of the same FixedUpdate follows it (CI109PropSpawnPreset).</summary>
    [HarmonyPatch(typeof(ConstantSpeedProp), "AutoPropPitch")]
    static class CI109Patch_PropAutoPitch
    {
        // Always applied: the PropSpawnPreset switch is read when an aircraft is queued and again when the preset is written.
        static bool Prepare() => true;

        static void Prefix(ConstantSpeedProp __instance)
        {
            if (CI109PropSpawnPreset.PendingCount == 0) return;   // every other prop, every other frame: one Count read
            try { CI109PropSpawnPreset.TryApply(__instance); }
            catch (Exception e) { CI109Log.WarnOnce("spawnpreset:prefix", "air-spawn prop preset prefix failed; the prop stays native: " + e); }
        }
    }
}
