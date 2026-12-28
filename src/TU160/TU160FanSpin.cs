// TU160 0.7.3: front NK-32 intake fan rotor spin runtime (visual only, gated strictly to key "TU160").
//
// Modeled directly on HC-77 0.3.4 (`HC77FanSpinLogic` + `HC77Propulsion`):
//   - Drives the 4 centered 22-blade wide-chord titanium LP fan rotor frames built into the intake ducts:
//       engine1 (outer left)  -> TU160_Fan_L2 (under TU160_intake2_L)
//       engine2 (inner left)  -> TU160_Fan_L1 (under intake_L)
//       engine3 (inner right) -> TU160_Fan_R1 (under intake_R)
//       engine4 (outer right) -> TU160_Fan_R2 (under TU160_intake2_R)
//   - All 4 rotors share identical non-mirrored aerodynamic blade twist with leading edges oriented
//     toward Direction = -1f around Unity local +Z (CCW viewed from front, leading-edge-first).
//   - Nyquist-clamped per-frame step (`MaxBladeStepFraction = 0.42 < 0.50`) prevents wagon-wheel
//     reverse strobing at any framerate (30/60/120/144 Hz).
//   - Reads IEngine.GetRPMRatio() only; never mutates physics, thrust, fuel, or engine state.
//   - Collects intake UnitParts via both Aircraft.partLookup and hierarchy children (complex physics
//     unparents AeroParts in flight), and gracefully coasts a rotor down if its engine fails or its
//     intake part detaches.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    /// <summary>
    /// Pure, engine-independent fan rotor spin math for the Tu-160 22-blade Kuznetsov NK-32 LP fans.
    /// Safe to unit-test completely outside Unity.
    /// </summary>
    public static class TU160FanSpinLogic
    {
        public const int BladeCount = 22;
        public const float MaxDegPerSec = 450f;
        public const float MaxBladeStepFraction = 0.42f;
        public const float Direction = -1f;
        public const float RpmRatioDeadband = 0.002f;

        /// <summary>Maximum degrees per frame (&lt; half a blade pitch = 8.18 deg) to avoid reverse aliasing.</summary>
        public static float MaxStepDeg => (360f / BladeCount) * MaxBladeStepFraction;

        /// <summary>Compute signed angular step in degrees for one frame.</summary>
        public static float ComputeStepDeg(float rpmRatio, float dt)
        {
            if (float.IsNaN(rpmRatio) || float.IsInfinity(rpmRatio) ||
                float.IsNaN(dt) || float.IsInfinity(dt) ||
                dt <= 0f || rpmRatio <= RpmRatioDeadband)
                return 0f;

            float clampedRpm = rpmRatio < 0f ? 0f : (rpmRatio > 1.25f ? 1.25f : rpmRatio);
            float mag = clampedRpm * MaxDegPerSec * dt;
            float cap = MaxStepDeg;
            if (mag > cap) mag = cap;
            return Direction * mag;
        }

        /// <summary>Advance and wrap rotor angle cleanly into [0, 360).</summary>
        public static float Advance(float currentAngleDeg, float rpmRatio, float dt)
        {
            if (float.IsNaN(currentAngleDeg) || float.IsInfinity(currentAngleDeg))
                currentAngleDeg = 0f;
            float next = currentAngleDeg + ComputeStepDeg(rpmRatio, dt);
            next %= 360f;
            if (next < 0f) next += 360f;
            return next;
        }
    }

    [HarmonyPatch(typeof(Unit), "InitializeUnit")]
    static class TU160FanSpinInit
    {
        static void Postfix(Unit __instance)
        {
            try
            {
                if (!(__instance is Aircraft a) || !TU160RuntimePlugin.Owned(a) || a.GetComponent<TU160FanSpin>())
                    return;
                TU160FanSpin.Attach(a);
            }
            catch (Exception e)
            {
                if (TU160RuntimePlugin.Log != null)
                    TU160RuntimePlugin.Log.LogWarning("Tu-160 fan spin skipped: " + e.Message);
            }
        }
    }

    public sealed class TU160FanSpin : MonoBehaviour
    {
        static readonly List<TU160FanSpin> Active = new List<TU160FanSpin>();

        // Exact Tu-160 engine-to-intake mapping (TU160Systems.cs):
        //   engine1 -> outer left  (TU160_intake2_L / TU160_Fan_L2)
        //   engine2 -> inner left  (intake_L        / TU160_Fan_L1)
        //   engine3 -> inner right (intake_R        / TU160_Fan_R1)
        //   engine4 -> outer right (TU160_intake2_R / TU160_Fan_R2)
        static readonly string[] EngineNames = { "engine1", "engine2", "engine3", "engine4" };
        static readonly string[] IntakeNames = { "TU160_intake2_L", "intake_L", "intake_R", "TU160_intake2_R" };
        static readonly string[] FanNames    = { "TU160_Fan_L2",    "TU160_Fan_L1", "TU160_Fan_R1", "TU160_Fan_R2" };
        static readonly float[]  InitPhases  = { 0f, 41f, 83f, 127f };

        sealed class Slot
        {
            public IEngine engine;
            public UnitPart intakePart;
            public Transform fanTransform;
            public Quaternion baseLocalRotation;
            public float angleDeg;
            public float coastRpm;
            public bool failed;
            public Action onDisable;
        }

        Aircraft aircraft;
        readonly Slot[] slots = new Slot[4];
        int boundCount;

        internal static void Attach(Aircraft a)
        {
            var drv = a.gameObject.AddComponent<TU160FanSpin>();
            drv.Bind(a);
            if (drv.boundCount == 0)
            {
                Destroy(drv);
                return;
            }
            Active.Add(drv);
        }

        internal static void DisposeAll()
        {
            for (int i = Active.Count - 1; i >= 0; i--)
                if (Active[i]) Destroy(Active[i]);
            Active.Clear();
        }

        static Transform FindDeep(Transform root, string targetName)
        {
            if (!root) return null;
            if (root.name == targetName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = FindDeep(root.GetChild(i), targetName);
                if (found) return found;
            }
            return null;
        }

        void Bind(Aircraft a)
        {
            aircraft = a;
            var parts = new List<UnitPart>();
            if (a.partLookup != null)
            {
                for (int i = 0; i < a.partLookup.Count; i++)
                    if (a.partLookup[i]) parts.Add(a.partLookup[i]);
            }
            foreach (var p in a.GetComponentsInChildren<UnitPart>(true))
                if (p && !parts.Contains(p)) parts.Add(p);

            for (int i = 0; i < 4; i++)
            {
                IEngine eng = null;
                if (a.engineStates != null)
                {
                    foreach (var en in a.engineStates)
                    {
                        if (en is Component c && c && c.name == EngineNames[i])
                        {
                            eng = en;
                            break;
                        }
                    }
                }

                UnitPart intake = null;
                Transform fan = null;
                for (int j = 0; j < parts.Count; j++)
                {
                    var pt = parts[j];
                    if (pt.name == IntakeNames[i])
                    {
                        intake = pt;
                        fan = FindDeep(pt.transform, FanNames[i]);
                        break;
                    }
                }
                if (!fan)
                    fan = FindDeep(a.transform, FanNames[i]);

                if (eng == null || !fan) continue;

                var slot = new Slot
                {
                    engine = eng,
                    intakePart = intake,
                    fanTransform = fan,
                    baseLocalRotation = fan.localRotation,
                    angleDeg = InitPhases[i],
                };
                int idx = i;
                slot.onDisable = () => { if (slots[idx] != null) slots[idx].failed = true; };
                eng.OnEngineDisable += slot.onDisable;

                // Apply initial staggered visual phase immediately so twin spinners read distinctly from frame 0
                fan.localRotation = slot.baseLocalRotation * Quaternion.AngleAxis(slot.angleDeg, Vector3.forward);
                slots[i] = slot;
                boundCount++;
            }

            if (boundCount > 0 && TU160RuntimePlugin.Log != null)
                TU160RuntimePlugin.Log.LogInfo("Tu-160 front NK-32 intake fan spin bound (" + boundCount + "/4 rotors)");
        }

        void LateUpdate()
        {
            if (!aircraft) return;
            float dt = Time.deltaTime;
            if (dt <= 0f || Time.timeScale <= 0f) return;

            bool aircraftDead = aircraft.disabled;
            for (int i = 0; i < 4; i++)
            {
                var s = slots[i];
                if (s == null || !s.fanTransform) continue;

                bool detached = s.intakePart != null && s.intakePart.IsDetached();
                float rpm;
                if (aircraftDead || s.failed || detached)
                {
                    // Smooth natural spool-down coast when damaged, shut down, or detached
                    s.coastRpm = Mathf.MoveTowards(s.coastRpm, 0f, dt * 0.35f);
                    rpm = s.coastRpm;
                }
                else
                {
                    rpm = s.engine != null ? s.engine.GetRPMRatio() : 0f;
                    if (float.IsNaN(rpm) || float.IsInfinity(rpm)) rpm = 0f;
                    s.coastRpm = rpm;
                }

                float next = TU160FanSpinLogic.Advance(s.angleDeg, rpm, dt);
                if (next != s.angleDeg)
                {
                    s.angleDeg = next;
                    s.fanTransform.localRotation = s.baseLocalRotation * Quaternion.AngleAxis(next, Vector3.forward);
                }
            }
        }

        void OnDestroy()
        {
            Active.Remove(this);
            for (int i = 0; i < 4; i++)
            {
                var s = slots[i];
                if (s != null && s.engine != null && s.onDisable != null)
                {
                    try { s.engine.OnEngineDisable -= s.onDisable; } catch { }
                }
                slots[i] = null;
            }
        }
    }
}
