// MIG31EngineRotors (Polish087, MiG-31BM 0.1.57):
// Drives spinning Soloviev D-30F6 rear LPT turbine rotors (Engine087_LPT_Rotor_L/R)
// and front LPC fan + spinner cone rotors (Engine087_LPC_Rotor_L/R) from live
// Turbojet.GetRPMRatio() on each engine independently.
// Zero per-frame allocations; distance-culled beyond 280 m from active camera;
// coasts down smoothly to a halt if the engine shuts down or detaches in combat.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MIG31.Runtime
{
    [HarmonyPatch(typeof(Unit), "InitializeUnit")]
    internal static class EngineRotorsInitialize
    {
        static void Postfix(Unit __instance)
        {
            Attach(__instance as Aircraft);
        }

        internal static void Attach(Aircraft a)
        {
            if (!a || a.definition == null || a.definition.jsonKey != "MIG31BM" || !a.gameObject.scene.IsValid()) return;
            if (a.GetComponent<EngineRotors>()) return;
            var comp = a.gameObject.AddComponent<EngineRotors>();
            if (!comp.Bind(a)) UnityEngine.Object.Destroy(comp);
        }
    }

    public sealed class EngineRotors : MonoBehaviour
    {
        sealed class RotorSlot
        {
            public Transform pivot;
            public Turbojet turbojet;
            public UnitPart ownerPart;
            public float spinSign;
            public float angleDeg;
            public float omegaDegPerSec;
        }

        const float MaxVisDistSqr = 450f * 450f;
        // At idle (~0.33 rpmRatio): ~420 deg/s (crisp visible rotation);
        // At full mil/AB (1.0 rpmRatio): ~1530 deg/s (25.5 deg/frame at 60 fps -> 2.55 blade pitches/frame on 36-blade LPT, zero stroboscopic freeze!).
        const float MaxOmegaDegPerSec = 1530f;

        Aircraft aircraft;
        readonly List<RotorSlot> slots = new List<RotorSlot>(4);
        bool ready;

        internal bool Bind(Aircraft a)
        {
            aircraft = a;
            if (!aircraft) return false;

            // IMPORTANT: In Nuclear Option, jointed UnitParts (MIG31_Part_engine_L/R, etc.) are unparented
            // from aircraft.transform into Datum.origin at spawn! Always search a.partLookup, NOT just a.transform!
            UnitPart engL = null, engR = null;
            var tjList = new List<Turbojet>(2);
            var seenTj = new HashSet<Turbojet>();
            void CollectTurbojets(GameObject go)
            {
                if (!go) return;
                var arr = go.GetComponentsInChildren<Turbojet>(true);
                for (int j = 0; j < arr.Length; j++)
                    if (arr[j] && seenTj.Add(arr[j])) tjList.Add(arr[j]);
            }

            CollectTurbojets(a.gameObject);
            if (a.partLookup != null)
            {
                for (int i = 0; i < a.partLookup.Count; i++)
                {
                    var p = a.partLookup[i];
                    if (!p) continue;
                    if (p.name == "MIG31_Part_engine_L") engL = p;
                    else if (p.name == "MIG31_Part_engine_R") engR = p;
                    CollectTurbojets(p.gameObject);
                }
            }

            // Identify Left vs Right Turbojet: Right sits on MIG31_Part_engine_R, Left sits on MIG31BM_Aircraft root!
            Turbojet tjL = null, tjR = null;
            for (int i = 0; i < tjList.Count; i++)
            {
                var tj = tjList[i];
                if (engR && (tj.gameObject == engR.gameObject || tj.transform.IsChildOf(engR.transform))) tjR = tj;
                else if (engL && (tj.gameObject == engL.gameObject || tj.transform.IsChildOf(engL.transform))) tjL = tj;
                else if (tj.gameObject == a.gameObject) tjL = tjL ?? tj;
            }
            if (tjL == null && tjList.Count > 0) tjL = tjList[0];
            if (tjR == null && tjList.Count > 1) tjR = tjList[1];

            var seenTr = new HashSet<Transform>();
            void CollectRotors(Transform root)
            {
                if (!root) return;
                var allTfs = root.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < allTfs.Length; i++)
                {
                    var tr = allTfs[i];
                    if (!tr || !seenTr.Add(tr)) continue;
                    string nm = tr.name;
                    if (nm == "Engine087_LPT_Rotor_L" || nm == "Engine087_LPC_Rotor_L")
                        slots.Add(new RotorSlot { pivot = tr, turbojet = tjL, ownerPart = engL, spinSign = 1f });
                    else if (nm == "Engine087_LPT_Rotor_R" || nm == "Engine087_LPC_Rotor_R")
                        slots.Add(new RotorSlot { pivot = tr, turbojet = tjR, ownerPart = engR, spinSign = -1f });
                }
            }

            CollectRotors(a.transform);
            if (engL) CollectRotors(engL.transform);
            if (engR) CollectRotors(engR.transform);

            if (slots.Count == 0) return false;
            ready = true;
            Plugin.Log?.LogInfo("MiG-31 engine rotors bound: " + slots.Count + " spinning rotor pivots (L=" + (tjL ? tjL.name : "null") + ", R=" + (tjR ? tjR.name : "null") + ").");
            return true;
        }

        void LateUpdate()
        {
            if (!ready || !aircraft) return;
            float dt = Time.deltaTime;
            if (dt <= 0f || dt > 0.25f) return;

            var cam = Camera.main;
            if (cam)
            {
                Vector3 d = aircraft.transform.position - cam.transform.position;
                if (d.sqrMagnitude > MaxVisDistSqr) return;
            }

            bool anySpinning = false;
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                if (!s.pivot) continue;

                bool attached = s.ownerPart != null && s.ownerPart.parentUnit == aircraft && !s.ownerPart.IsDetached();
                float targetOmega = 0f;
                if (attached && s.turbojet != null && !aircraft.disabled)
                {
                    float ratio = Mathf.Clamp01(s.turbojet.GetRPMRatio());
                    if (ratio > 0.005f)
                    {
                        // Smooth curve: lively idle rotation (~420 deg/s at 0.33) scaling cleanly to 1530 deg/s at 1.0
                        targetOmega = MaxOmegaDegPerSec * Mathf.Pow(ratio, 0.85f);
                    }
                }

                if (targetOmega > 0.5f)
                {
                    s.omegaDegPerSec = Mathf.MoveTowards(s.omegaDegPerSec, targetOmega, 900f * dt);
                }
                else if (s.omegaDegPerSec > 0.5f)
                {
                    // Realistic inertial coast-down on shutdown or combat detach
                    s.omegaDegPerSec *= Mathf.Exp(-0.75f * dt);
                    if (s.omegaDegPerSec < 1.0f) s.omegaDegPerSec = 0f;
                }

                if (s.omegaDegPerSec > 0.1f)
                {
                    anySpinning = true;
                    s.angleDeg = (s.angleDeg + s.spinSign * s.omegaDegPerSec * dt) % 360f;
                    s.pivot.localRotation = Quaternion.Euler(0f, 0f, s.angleDeg);
                }
            }

            if (!anySpinning && aircraft.disabled)
                enabled = false;
        }
    }
}
