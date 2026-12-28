using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;
using C = Mi26.Mi26Constants;

namespace Mi26
{
    // airframe.json selfTest + Source/QA/LOGFORMAT.md: one "MI26_SELFTEST PASS|FAIL <json>" line per phase
    // (atSpawn once per spawned aircraft; afterAirStart 3 s after an air start) with every check in checks[], then MI26_CG.
    // B2 fix 2: complex physics unparents every part in OnStartClient (AeroPart.cs:334, Aircraft.cs:1348-1359) before this
    // runs, so every query goes through Unit.partLookup (Parts / Find<T>), never a tree walk from the root.
    // RULINGS-F5 F5-3 (FX-06): the tailRotorBound wiring predicate (pure; Tests prove it on synthetic poses).
    public static class TailRotorWiring
    {
        public const float LocalRotTolDeg = 0.5f;   // local rotation vs the prefab
        public const float PrefabDotMin = 0.999f;   // prefab thrust direction vs the contract, prefab root frame
        public const float FlexMaxDeg = 6f;         // live tail flex (root frame), MAJOR (RULINGS-F5 F5-3)
        public const float OldDotMin = 0.999f;      // the pre-F5 root-frame predicate (kept for the Tests' negative control)

        public static bool Ok(bool parentOk, float localRotDeg, float prefabDot, float flexDeg) =>
            parentOk && localRotDeg <= LocalRotTolDeg && prefabDot > PrefabDotMin && flexDeg <= FlexMaxDeg;

        public static bool OldOk(Vector3 liveForwardRoot, Vector3 wantRoot) => Vector3.Dot(liveForwardRoot.normalized, wantRoot.normalized) > OldDotMin;

        // RULINGS-F7 watch item (AI tailRotorBound flexDeg 4.46-5.10 deg vs MAJOR 6.0 at t+0.1 s; envelope in
        // A:/Mi26-work/f7/runtime/TOKENS.md): the AI's flex is sampled once the spawn yaw transient has settled, i.e. once
        // |heading rate| has stayed < AiFlexYawRateDps for AiFlexSettleWindowS in a row, at the latest AiFlexMaxWaitS after
        // the spawn-tick sample. A single slow step is not enough: the rate starts near 0 at the spawn tick and crosses 0
        // mid-transient when the swing reverses (F6 28: -31.7 -> -6.0 -> +23.2 deg/s at +1.0/+2.1/+2.6 s). F6 AI logs: the rate
        // peaks ~30 deg/s at +1.0-1.5 s and stays < 5 deg/s from +7.5-8.1 s on (same with a 2 s window), so the sample lands
        // at ~+8.3-9.1 s (mtests tail.aiFlexSamplePoint: 22 +8.26, 28 +8.70); cap 12 s = 9.1 s + ~3 s margin. The bound (FlexMaxDeg) and the player's sample are unchanged.
        public const float AiFlexYawRateDps = 5f;
        public const float AiFlexSettleWindowS = 1f;
        public const float AiFlexMaxWaitS = 12f;

        // Seconds the heading rate has been below AiFlexYawRateDps without a break (reset by any faster step).
        public static float AiFlexBelowS(float belowS, float yawRateDps, float dt) =>
            Mathf.Abs(yawRateDps) < AiFlexYawRateDps ? belowS + dt : 0f;

        public static bool AiFlexSettled(float belowS) => belowS >= AiFlexSettleWindowS;

        public static bool AiFlexSampleNow(float belowS, float waitedS) => AiFlexSettled(belowS) || waitedS >= AiFlexMaxWaitS;
    }

    [DefaultExecutionOrder(2000)]
    public sealed class Mi26SelfTest : MonoBehaviour
    {
        public Aircraft aircraft;
        readonly List<(string id, bool ok, string got, string want)> checks = new List<(string, bool, string, string)>();
        const float AirStartDelay = 3f;
        const float RestWaitMax = 10f;   // QA timing: longest wait for an at-rest CG sample on a ground start
        const float ShaftTiltTolDeg = 0.25f;   // QA tolerance: joint flex between the mast body and the root at spawn
        // F7 watch item: the tailRotorBound row's spawn-tick terms, so the AI's flex can be re-sampled after the yaw transient.
        int tailRow = -1;
        Transform tailTv;
        bool tailFanOk, tailParentOk, tailBound;
        float tailLocalRotDeg, tailPrefabDot, tailSpawnFlex;
        string tailParentName;

        IEnumerator Start()
        {
            if (!aircraft) aircraft = GetComponent<Aircraft>();
            yield return null;   // after every Start (Mi26Inflow, RotorShaft)
            // Same air-start rule as RotorShaft_OnSpawnedInPosition (RotorShaft.cs:384).
            bool airStart = aircraft.radarAlt > aircraft.definition.spawnOffset.y + 1f;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            RunAtSpawn();
            // F7 watch item: an AI instance re-samples the tail flex after its spawn yaw transient (rows sampled above stay
            // the spawn-tick values; the line is emitted after the re-sample). The player path is unchanged.
            if (tailRow >= 0 && Plugin.Who(aircraft) == "ai")
            {
                sw.Stop();
                yield return SettleAiTailFlex();
                if (!aircraft) yield break;
                sw.Start();
            }
            Emit("atSpawn");
            SpawnCost.Log("selfTestAtSpawn", sw, aircraft);
            yield return Cg("atSpawn", !airStart);
            if (!airStart) yield break;
            yield return new WaitForSeconds(AirStartDelay);
            checks.Clear();
            Check("gearLockedExtended", aircraft.gearState == LandingGear.GearState.LockedExtended, aircraft.gearState.ToString(), "LockedExtended");
            Emit("afterAirStart");
            yield return Cg("afterAirStart", false);
        }

        // Live parts of this aircraft (Unit.partLookup; the pattern of GroundContacts.cs:44 / Trial.cs:188).
        UnitPart[] Parts() => (aircraft.partLookup ?? new List<UnitPart>()).Where(p => p).ToArray();
        T[] Find<T>() where T : Component => Parts().SelectMany(p => p.GetComponentsInChildren<T>(true)).Distinct().ToArray();

        // B2 fix 6: sample after the physics step (rb poses, not interpolated transforms); ground starts wait for rest.
        IEnumerator Cg(string phase, bool waitForRest)
        {
            var step = new WaitForFixedUpdate();
            yield return step;
            float t0 = Time.time;
            while (waitForRest && aircraft && aircraft.rb && aircraft.rb.linearVelocity.magnitude >= ComPinMath.RestSpeed && Time.time - t0 < RestWaitMax)
                yield return step;
            if (aircraft) EmitCg(phase);
        }

        void Check(string id, bool ok, object got, object want)
        {
            checks.Add((id, ok, Convert.ToString(got, CultureInfo.InvariantCulture), Convert.ToString(want, CultureInfo.InvariantCulture)));
        }

        // airframe.json part name -> GameObject name (root = aircraft, clones keep the art name, natives the donor name).
        string GameObjectName(string art)
        {
            foreach (var r in C.Parts)
                if (r.Name == art)
                    return r.Native == "root" ? aircraft.name : r.Native.StartsWith("clone:", StringComparison.Ordinal) ? r.Name : r.Native;
            return art;
        }

        string ArtName(UnitPart part)
        {
            if (part.transform == aircraft.transform) return C.Parts.First(r => r.Native == "root").Name;
            foreach (var r in C.Parts)
                if (r.Native != "root" && GameObjectName(r.Name) == part.name) return r.Name;
            return part.name;
        }

        static string F(float v) => float.IsNaN(v) || float.IsInfinity(v) ? "null" : v.ToString("0.###", CultureInfo.InvariantCulture);
        static bool Near(float a, float b, float tol) => Mathf.Abs(a - b) <= tol;

        void RunAtSpawn()
        {
            var all = Parts();
            Check("partCount", all.Length == C.Parts.Length, all.Length, C.Parts.Length);
            Check("uniqueIds", all.Select(p => p.id).Distinct().Count() == all.Length, all.Select(p => p.id).Distinct().Count(), all.Length);
            var clones = C.Parts.Where(r => !r.IsNative).Select(r => r.Name).ToArray();
            int cloneOk = clones.Count(n => all.Any(p => p.name == n && p.parentUnit == aircraft));
            Check("clonesRegistered", cloneOk == clones.Length, cloneOk, clones.Length);

            float baseSum = all.Sum(p => Fields.Get<float>(p, "baseMass"));
            Check("baseMassSum", Near(baseSum, C.PartSummary.MassSum, 1f), F(baseSum), C.PartSummary.MassSum);
            // F1 F-LOG (RULINGS-F1 F1-2): both checks log what they compared and FAIL on a short count (no vacuous pass).
            // wingAreaZero: every live part except the native lifting surfaces has wingArea 0 (partsWingAreaRule, Airframe.Tune),
            // and every contract part with an explicit wingArea 0 resolves to a live part that has it.
            var lifting = new HashSet<string> { "tailfin", "elevator_L", "elevator_R" };
            var aero = all.OfType<AeroPart>().ToArray();
            var nonLifting = aero.Where(p => !lifting.Contains(p.name)).ToArray();
            var winged = nonLifting.Where(p => Fields.Get<float>(p, "wingArea") != 0f).Select(p => p.name).ToArray();
            int wantNonLifting = C.Parts.Count(r => !lifting.Contains(GameObjectName(r.Name)));
            var zeroRows = C.Parts.Where(r => r.WingAreaSpecified && r.WingArea == 0).Select(r => r.Name).ToArray();
            var zeroLive = zeroRows.Where(n => aero.Any(p => p.name == GameObjectName(n) && Fields.Get<float>(p, "wingArea") == 0f)).ToArray();
            var zeroMissing = zeroRows.Except(zeroLive).ToArray();
            Check("wingAreaZero", winged.Length == 0 && nonLifting.Length == wantNonLifting && zeroLive.Length == zeroRows.Length,
                "checked=" + zeroLive.Length + " nonLifting=" + nonLifting.Length + " winged=" + winged.Length +
                (winged.Length > 0 ? " wingedNames=" + string.Join("|", winged) : "") +
                (zeroMissing.Length > 0 ? " notZero=" + string.Join("|", zeroMissing) : ""),
                "checked=" + zeroRows.Length + " nonLifting=" + wantNonLifting + " winged=0");
            // hingedNoJoints: the hinged doors (cargo.hingedDoorDamage.appliesTo: Ramp, ClamshellL/R) have no PartJoint (the
            // CargoRamp / Mi26Clamshell hinge is their only link, DESIGN 4.3). In the clamshell fallback the leaves get a fixed
            // joint to their parent (Airframe.FallbackClamshellJoint), so they leave the hinged set. The contract parts without a
            // primary joint (HasJoint false, not the root) must be the same set.
            bool clamFallback = CargoContract.ClamUseFallback;
            var hingedRows = C.Cargo.HingedDoorDamage.AppliesTo
                .Where(n => !(clamFallback && C.Cargo.Clamshells.Any(c => c.Part == n))).ToArray();
            var noJointRows = C.Parts.Where(r => !r.HasJoint && r.Native != "root" &&
                    !(clamFallback && C.Cargo.Clamshells.Any(c => c.Part == r.Name))).Select(r => r.Name).ToArray();
            var rowDiff = hingedRows.Except(noJointRows).Concat(noJointRows.Except(hingedRows)).ToArray();
            var hingedLive = hingedRows.Select(n => aero.FirstOrDefault(p => p.name == GameObjectName(n))).Where(p => p).ToArray();
            var jointed = hingedLive.Where(p => p.Joints != null && p.Joints.Length > 0).Select(p => p.name).ToArray();
            var hingedMissing = hingedRows.Where(n => !aero.Any(p => p.name == GameObjectName(n))).ToArray();
            Check("hingedNoJoints", hingedRows.Length > 0 && jointed.Length == 0 && hingedLive.Length == hingedRows.Length && rowDiff.Length == 0,
                "checked=" + hingedLive.Length + " jointed=" + jointed.Length + " names=" + string.Join("|", hingedLive.Select(p => p.name)) +
                (jointed.Length > 0 ? " jointedNames=" + string.Join("|", jointed) : "") +
                (hingedMissing.Length > 0 ? " missing=" + string.Join("|", hingedMissing) : "") +
                (rowDiff.Length > 0 ? " contractDiff=" + string.Join("|", rowDiff) : ""),
                "checked=" + hingedRows.Length + " jointed=0 names=" + string.Join("|", hingedRows.Select(GameObjectName)));
            int jointCount = all.OfType<AeroPart>().Sum(p => p.Joints?.Length ?? 0);
            int wantJoints = C.Parts.Count(r => r.HasJoint) + (clamFallback ? C.Cargo.Clamshells.Length : 0);
            Check("joints", jointCount == wantJoints, jointCount, wantJoints);

            var shaft = Find<RotorShaft>().FirstOrDefault();
            var blades = shaft ? Fields.Get<SwashRotor[]>(shaft, "rotors") : Array.Empty<SwashRotor>();
            Check("blades", blades.Length == C.MainRotor.Blades, blades.Length, C.MainRotor.Blades);
            int segOk = blades.Count(b => b && b.GetComponentsInChildren<Transform>(true).Count(t => t.name.StartsWith("segment", StringComparison.Ordinal)) == C.MainRotor.Segments);
            Check("bladeSegments", segOk == C.MainRotor.Blades, segOk, C.MainRotor.Blades);
            int colOk = blades.Count(b => b && b.transform.localScale == Vector3.one && b.TryGetComponent<BoxCollider>(out var box)
                && (box.center - C.MainRotor.BladeCollider.Center).sqrMagnitude < 1e-6f && (box.size - C.MainRotor.BladeCollider.Size).sqrMagnitude < 1e-6f);
            Check("bladeColliders", colOk == C.MainRotor.Blades, colOk, C.MainRotor.Blades);
            // RULINGS-SMOKE C7: physics shaft (thrust axis) at mainRotor.physicsShaftTiltPitchDeg/RollDeg, art mast at 4 deg.
            var wantUp = aircraft.transform.rotation * Airframe.PhysicsShaftTilt * Vector3.up;
            float tiltErr = shaft ? Vector3.Angle(shaft.transform.up, wantUp) : 180f;
            Check("shaftTilt", tiltErr <= ShaftTiltTolDeg, F(tiltErr) + " deg (pitch " + F(C.MainRotor.PhysicsShaftTiltPitchDeg) +
                ", roll " + F(C.MainRotor.PhysicsShaftTiltRollDeg) + ")", "<= " + F(ShaftTiltTolDeg) + " deg");
            // RULINGS-SMOKE item 7: the stall-margin values (cyclicTravel, stallAngle, collectiveTravel) are live on the shaft and
            // on every blade (RotorShaft.Awake hands travels to SwashRotor.Setup; SetPitch reads the blade copies, SwashRotor.cs:307).
            float cyc = C.MainRotor.RotorShaft.CyclicTravel, col = C.MainRotor.RotorShaft.CollectiveTravel, stall = C.MainRotor.RotorShaft.StallAngle;
            bool shaftTravel = shaft && Near(Fields.Get<float>(shaft, "cyclicTravel"), cyc, 1e-4f) &&
                Near(Fields.Get<float>(shaft, "collectiveTravel"), col, 1e-4f) && Near(Fields.Get<float>(shaft, "stallAngle"), stall, 1e-4f);
            int bladeTravel = blades.Count(b => b && Near(Fields.Get<float>(b, "cyclicTravel"), cyc, 1e-4f) && Near(Fields.Get<float>(b, "collectiveTravel"), col, 1e-4f));
            Check("rotorTravel", shaftTravel && bladeTravel == blades.Length && blades.Length > 0,
                "shaft=" + shaftTravel + " blades=" + bladeTravel + "/" + blades.Length, "cyclic " + F(cyc) + " collective " + F(col) + " stall " + F(stall));
            float disk = shaft ? Fields.Get<float>(shaft, "rotorDiskArea") : 0f;
            Check("rotorDiskArea", Near(disk, Mi26Inflow.DiskArea, 0.1f), F(disk), F(Mi26Inflow.DiskArea));

            var fan = Find<DuctedFan>().FirstOrDefault();
            bool fanOk = fan && fan.enabled && Fields.Get<RotorShaft>(fan, "rotorShaft") == shaft
                && Near(Fields.Get<float>(fan, "gearing"), C.TailRotor.DuctedFan.Gearing, 1e-4f);
            var tv = fan ? Fields.Get<Transform>(fan, "thrustVector") : null;
            var wantDir = aircraft.transform.TransformDirection(Airframe.U(C.TailRotor.DuctedFan.ThrustVector.Forward)).normalized;
            var filter = Find<HeloControlsFilter>().FirstOrDefault();
            bool bound = filter && Fields.Get<DuctedFan>(filter, "tailRotor") == fan;
            // RULINGS-F5 F5-3 (FX-06): the wiring is checked in the part/prefab frame, not against the ROOT frame at t+0.1 s
            // (the AI's instant full pedal flexes the 7-joint tail 2.5-3.5 deg; the old dot > 0.999 = 2.56 deg failed R2/22/23/
            // 28/29). Native use: DuctedFan.FixedUpdate pushes along thrustVector.forward at thrustVector.position on
            // unitPart.rb (DuctedFan.cs:380), so the wiring is: thrustVector parented to the fan part (the tailrotor part that
            // carries the DuctedFan, Airframe.ConfigureTailRotor), its local rotation equal to the prefab's within 0.5 deg, and
            // the prefab direction in the prefab root frame = the contract thrust direction (dot > 0.999). The live root-frame
            // angle (tail flex) is logged as flexDeg and bounded (MAJOR <= 6 deg).
            var prefab = aircraft.definition ? aircraft.definition.unitPrefab : null;
            var pFan = prefab ? prefab.GetComponentsInChildren<DuctedFan>(true).FirstOrDefault() : null;
            var pTv = pFan ? Fields.Get<Transform>(pFan, "thrustVector") : null;
            bool parentOk = tv && fan && tv.parent == fan.transform && pTv && pFan && pTv.parent == pFan.transform;
            float localRotDeg = tv && pTv ? Quaternion.Angle(tv.localRotation, pTv.localRotation) : 180f;
            float prefabDot = pTv && prefab ? Vector3.Dot(prefab.transform.InverseTransformDirection(pTv.forward).normalized,
                Airframe.U(C.TailRotor.DuctedFan.ThrustVector.Forward).normalized) : -1f;
            float flexDeg = tv ? Vector3.Angle(tv.forward, wantDir) : 180f;
            bool wiringOk = TailRotorWiring.Ok(parentOk, localRotDeg, prefabDot, flexDeg);
            string parentName = tv && tv.parent ? tv.parent.name : "none";
            Check("tailRotorBound", fanOk && wiringOk && bound, TailGot(fanOk, parentName, parentOk, localRotDeg, prefabDot, flexDeg, bound), TailWant());
            tailRow = checks.Count - 1; tailTv = tv; tailFanOk = fanOk; tailParentOk = parentOk; tailBound = bound;
            tailLocalRotDeg = localRotDeg; tailPrefabDot = prefabDot; tailSpawnFlex = flexDeg; tailParentName = parentName;

            var gears = Find<LandingGear>();
            bool foldOk = gears.All(g => Fields.Get<float>(g, "foldDegrees") != 0f);
            var noseCarrier = all.FirstOrDefault(p => p.name == GameObjectName(C.Gear.Nose.AttachedPart));
            bool noseOk = gears.Any(g => Fields.Get<AeroPart>(g, "attachedPart") == noseCarrier);
            Check("gearFixed", gears.Length == 3 && foldOk && noseOk && aircraft.gearDeployed, "n=" + gears.Length + " fold=" + foldOk + " nose=" + noseOk + " deployed=" + aircraft.gearDeployed, "n=3");

            var pilots = aircraft.pilots ?? Array.Empty<Pilot>();
            int wantCrew = C.Crew.Stations.Count(s => s.Source != null && !s.Source.StartsWith("art", StringComparison.Ordinal));
            Check("crew", pilots.Length == wantCrew && pilots.All(p => !Fields.Get<bool>(p, "ejectionSeat")), pilots.Length, wantCrew);
            float minAlt = filter ? Fields.Get<float>(filter, "minAlt") : float.NaN;
            Check("minAlt", Near(minAlt, C.Flight.HeloControlsFilter.MinAlt, 1e-3f), F(minAlt), C.Flight.HeloControlsFilter.MinAlt);
            Check("spawnOffsetY", Near(aircraft.definition.spawnOffset.y, C.Frame.RootHeight, 1e-3f), F(aircraft.definition.spawnOffset.y), C.Frame.RootHeight);
            Check("missingFields", Fields.Misses.Count == 0, string.Join("|", Fields.Misses), "");
            CheckComPin();

            // F1 F-PRESET / F-LOG: the pinned 4-arg callback (id, ok, got, want) so every cargo row logs what it compared.
            try { Mi26Cargo.SelfTest(aircraft, (id, ok, got, want) => Check(id, ok, got, want)); }
            catch (Exception ex) { Check("cargoSelfTest", false, ex.GetType().Name + ": " + ex.Message, "no exception"); }
        }

        // B2 fix 5: every live body carries the pinned tooling CoM (Mi26ComPin.Apply ran in the physics postfix).
        void CheckComPin()
        {
            var pin = GetComponent<Mi26ComPin>();
            string mode = aircraft.simplePhysics ? "simple" : "complex";
            if (!pin) { Check("comPin", false, "no Mi26ComPin", mode); return; }
            float worst = 0f;
            var expected = pin.Expected(aircraft);
            foreach (var kv in expected) worst = Mathf.Max(worst, (kv.Key.centerOfMass - kv.Value).magnitude * 1000f);
            bool ok = pin.mode == mode && expected.Count > 0 && worst <= ComPinMath.ToleranceMm;
            Check("comPin", ok, "mode=" + (pin.mode ?? "none") + " bodies=" + expected.Count + " maxErrMm=" + F(worst) +
                " shiftMm=" + F(pin.maxShiftMm) + " worst=" + pin.worstBody, mode + " <= " + F(ComPinMath.ToleranceMm) + " mm");
        }

        static string TailGot(bool fanOk, string parentName, bool parentOk, float localRotDeg, float prefabDot, float flexDeg, bool bound) =>
            "fan=" + fanOk + " parent=" + parentName + " parentOk=" + parentOk +
            " localRotDeg=" + F(localRotDeg) + " dot=" + (prefabDot < 0f ? "null" : prefabDot.ToString("0.000000", CultureInfo.InvariantCulture)) +
            " flexDeg=" + F(flexDeg) + " filter=" + bound;

        static string TailWant() =>
            "fan=True parentOk=True localRotDeg<=" + F(TailRotorWiring.LocalRotTolDeg) + " dot>" + F(TailRotorWiring.PrefabDotMin) +
            " flexDeg<=" + F(TailRotorWiring.FlexMaxDeg) + " filter=True";

        // F7 watch item (AI only): wait physics steps until TailRotorWiring.AiFlexSampleNow (heading rate from the root rb's
        // world angular velocity), then re-sample flexDeg exactly as RunAtSpawn does and rewrite the tailRotorBound row: flexDeg
        // = the settled sample (gated <= FlexMaxDeg as before), plus informative tokens flexSpawnDeg (the old t+0.1 s sample),
        // flexAtS (seconds after the spawn-tick sample), yawRateDps and flexSample (settled / timeout / lost).
        IEnumerator SettleAiTailFlex()
        {
            var step = new WaitForFixedUpdate();
            float t0 = Time.time, rate = float.NaN, flex = tailSpawnFlex, below = 0f;
            string how = "lost";
            while (true)
            {
                yield return step;
                if (!aircraft || !aircraft.rb || !tailTv) break;
                rate = Vector3.Dot(aircraft.rb.angularVelocity, Vector3.up) * Mathf.Rad2Deg;
                below = TailRotorWiring.AiFlexBelowS(below, rate, Time.fixedDeltaTime);
                if (TailRotorWiring.AiFlexSampleNow(below, Time.time - t0))
                {
                    how = TailRotorWiring.AiFlexSettled(below) ? "settled" : "timeout";
                    break;
                }
            }
            if (!aircraft) yield break;
            if (how != "lost")
            {
                var wantDir = aircraft.transform.TransformDirection(Airframe.U(C.TailRotor.DuctedFan.ThrustVector.Forward)).normalized;
                flex = Vector3.Angle(tailTv.forward, wantDir);
            }
            bool ok = tailFanOk && TailRotorWiring.Ok(tailParentOk, tailLocalRotDeg, tailPrefabDot, flex) && tailBound;
            var row = checks[tailRow];
            checks[tailRow] = (row.id, ok,
                TailGot(tailFanOk, tailParentName, tailParentOk, tailLocalRotDeg, tailPrefabDot, flex, tailBound) +
                " flexSpawnDeg=" + F(tailSpawnFlex) + " flexAtS=" + F(Time.time - t0) + " yawRateDps=" + F(rate) + " flexSample=" + how,
                row.want);
        }

        void Emit(string phase)
        {
            var all = Parts();
            var fails = checks.Where(c => !c.ok).Select(c => c.id).ToArray();
            var sb = new StringBuilder();
            sb.Append("{\"t\":").Append(F(Time.time)).Append(",\"phase\":\"").Append(phase).Append("\",").Append(Plugin.WhoFields(aircraft));
            sb.Append(",\"passed\":").Append(checks.Count - fails.Length).Append(",\"total\":").Append(checks.Count);
            sb.Append(",\"checks\":[");
            for (int i = 0; i < checks.Count; i++)
            {
                var c = checks[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":\"").Append(c.id).Append("\",\"ok\":").Append(c.ok ? "true" : "false")
                  .Append(",\"got\":\"").Append(Esc(c.got)).Append("\",\"want\":\"").Append(Esc(c.want)).Append("\"}");
            }
            sb.Append("],\"fails\":[").Append(string.Join(",", fails.Select(f => "\"" + f + "\""))).Append(']');
            // L5b: Mi26Cargo collects its own reflection misses and unresolved mount keys (also rows cargo.fields / cargo.mounts).
            var missingFields = Fields.Misses.Concat(Mi26Cargo.MissingFields ?? (IReadOnlyList<string>)Array.Empty<string>()).Distinct();
            var missingMounts = Mi26Cargo.MissingMounts ?? (IReadOnlyList<string>)Array.Empty<string>();
            sb.Append(",\"missingFields\":[").Append(string.Join(",", missingFields.Select(m => "\"" + Esc(m) + "\""))).Append(']');
            sb.Append(",\"missingMounts\":[").Append(string.Join(",", missingMounts.Select(m => "\"" + Esc(m) + "\""))).Append(']');
            // The cargo hold adds its load to its hardpoint part's mass (UnitCargo); fuel does too (FuelTank.ModifyMass),
            // so each hardpoint part reports mass - baseMass - tank fuel.
            var hpParts = ((aircraft.weaponManager ? aircraft.weaponManager.hardpointSets : null) ?? Array.Empty<HardpointSet>())
                .Where(set => set != null && set.hardpoints != null).SelectMany(set => set.hardpoints).Select(h => h != null ? h.part : null)
                .Where(p => p).Distinct().ToArray();
            sb.Append(",\"mountedMass\":[").Append(string.Join(",", hpParts.Select(p =>
            {
                var tank = p.GetComponent<FuelTank>();
                float kg = p.mass - Fields.Get<float>(p, "baseMass") - (tank ? tank.fuelMass : 0f);
                return "{\"hardpoint\":\"" + ArtName(p) + "\",\"kg\":" + F(kg) + "}";
            }))).Append(']');
            sb.Append(",\"partCount\":").Append(all.Length);
            sb.Append(",\"baseMassSum\":").Append(F(all.Sum(p => Fields.Get<float>(p, "baseMass"))));
            sb.Append(",\"massSum\":").Append(F(all.Sum(p => p.mass)));
            sb.Append(",\"parts\":[").Append(string.Join(",", all.Select(p => "{\"id\":" + p.id + ",\"name\":\"" + p.name + "\",\"parent\":\"" +
                (p.transform.parent ? p.transform.parent.name : "") + "\",\"mass\":" + F(p.mass) + "}"))).Append("]}");
            Plugin.Log("MI26_SELFTEST " + (fails.Length == 0 ? "PASS " : "FAIL ") + sb);
        }

        // LOGFORMAT MI26_CG after each SELFTEST (B2 fix 6). measured = whole-aircraft CoM from every live body's
        // rb.worldCenterOfMass, weighted by the mass of the parts on that body, in the ROOT RB frame:
        // Quaternion.Inverse(rb.rotation) * (worldCoM - rb.position), sampled after WaitForFixedUpdate (physics poses; the
        // interpolated aircraft.transform of AeroPart.cs:347 is never mixed in). predicted = the same weights at the tooling
        // Part.ColliderCom (ruling B1-21). errMm (art Y), errVertMm (art Z), errLatMm (art X); gate fields atRest
        // (speed < 0.5 m/s) and cgOk (|err| <= mass.comPin.toleranceMm at rest). rootRbComLocal = root rb.centerOfMass
        // (Unity root-local, as MI26_QA_CG).
        void EmitCg(string phase)
        {
            var rb = aircraft.rb;
            if (!rb) return;
            var parts = Parts().Where(p => !p.IsDetached()).ToList();
            if (parts.Count == 0) return;
            var inv = Quaternion.Inverse(rb.rotation);
            var rbPos = rb.position;
            float mSum = 0f, structKg = 0f, partKg = 0f;
            var measPts = new List<Vector3>();
            var kg = new List<float>();
            var names = new List<string>();
            int unmatched = 0;
            var contrib = new List<KeyValuePair<string, float>>();
            foreach (var p in parts)
            {
                float m = p.mass;
                var prb = p.rb ? p.rb : rb;
                var a = ComPinMath.RootLocalToArt(inv * (prb.worldCenterOfMass - rbPos));
                string n = ArtName(p);
                int row = ComPinMath.Row(n);
                if (row < 0) unmatched++;
                measPts.Add(a); kg.Add(m); names.Add(n);
                mSum += m; partKg += m; structKg += Fields.Get<float>(p, "baseMass");
                if (row >= 0) contrib.Add(new KeyValuePair<string, float>(n, (a.y - C.Parts[row].ColliderCom.y) * m));
            }
            if (!ComPinMath.Weighted(measPts, kg, out var art, out _)) return;
            ComPinMath.Predict(names, kg, out var pred, out _);
            var local = ComPinMath.ArtToRootLocal(art);
            var rootLocal = rb.centerOfMass;
            float speed = rb.linearVelocity.magnitude;
            bool atRest = speed < ComPinMath.RestSpeed;
            float errY = (art.y - pred.y) * 1000f, errZ = (art.z - pred.z) * 1000f, errX = (art.x - pred.x) * 1000f;
            float tol = ComPinMath.ToleranceMm;
            bool cgOk = atRest && Mathf.Abs(errY) <= tol && Mathf.Abs(errZ) <= tol;
            float fuelRatio = aircraft.GetFuelLevel();
            float fuelKg = fuelRatio * C.Fuel.TotalKg;
            float payload = Mathf.Max(0f, partKg - structKg - fuelKg);
            float mainY = C.Gear.MainL.AxleStatic.y, noseY = C.Gear.Nose.AxleStatic.y;
            float noseShare = (art.y - mainY) / (noseY - mainY);
            string state = "custom";
            float? predY = null;
            foreach (var st in C.Mass.States)
                if (Mathf.Abs(st.FuelRatio - fuelRatio) < 0.02f && Mathf.Abs(st.Payload - payload) < 250f)
                {
                    state = st.Name;
                    var t = typeof(C.Mass.StatePredictions).GetNestedType(char.ToUpperInvariant(st.Name[0]) + st.Name.Substring(1));
                    var f = t?.GetField("CgY");
                    if (f != null) predY = Convert.ToSingle(f.GetValue(null));
                }
            var pin = GetComponent<Mi26ComPin>();
            string V(Vector3 v) => "[" + F(v.x) + "," + F(v.y) + "," + F(v.z) + "]";
            var worst = contrib.OrderByDescending(kv => Mathf.Abs(kv.Value)).Take(5)
                .Select(kv => "{\"part\":\"" + Esc(kv.Key) + "\",\"mmAtCg\":" + F(kv.Value / mSum * 1000f) + "}");
            Plugin.Log("MI26_CG {\"t\":" + F(Time.time) + ",\"phase\":\"" + phase + "\"," + Plugin.WhoFields(aircraft) +
                ",\"state\":\"" + state + "\",\"physics\":\"" + (aircraft.simplePhysics ? "simple" : "complex") +
                "\",\"frame\":\"rb\",\"pinned\":" + (pin && pin.mode != null ? "\"" + pin.mode + "\"" : "null") +
                ",\"parts\":" + parts.Count + ",\"unmatched\":" + unmatched +
                ",\"fuelRatio\":" + F(fuelRatio) + ",\"payloadKg\":" + F(payload) + ",\"massKg\":" + F(mSum) +
                ",\"speed\":" + F(speed) + ",\"atRest\":" + (atRest ? "true" : "false") +
                ",\"comLocal\":" + V(local) + ",\"comArt\":" + V(art) + ",\"rootRbComLocal\":" + V(rootLocal) +
                ",\"predictedArt\":" + V(pred) + ",\"errMm\":" + F(errY) + ",\"errVertMm\":" + F(errZ) + ",\"errLatMm\":" + F(errX) +
                ",\"tolMm\":" + F(tol) + ",\"cgOk\":" + (cgOk ? "true" : "false") +
                ",\"designCgY\":" + (predY.HasValue ? F(predY.Value) : "null") +
                ",\"designErrMm\":" + (predY.HasValue ? F((art.y - predY.Value) * 1000f) : "null") +
                ",\"noseShare\":" + F(noseShare) + ",\"worst\":[" + string.Join(",", worst) + "]}");
        }

        static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
