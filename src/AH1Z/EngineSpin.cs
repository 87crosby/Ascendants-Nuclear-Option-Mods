using System;
using UnityEngine;

namespace AH1Z
{
    // One visual spool per T700. Exhaust and intake fairings may be lost
    // independently, so both rotor faces remain on the actual engine carrier.
    // The engine pose is reset to the aircraft axes by Airframe.PlaceParts.
    public sealed class EngineSpin : MonoBehaviour
    {
        public TurbineEngine engine;
        public UnitPart carrier;
        public Transform spool;
        float phase;
        internal const int Blades = 17;  // SPOOL_BLADES in Art/nacelles.py
        const float StepShare = .42f, FullSpeed = 1500f;

        internal static void Install(Aircraft aircraft)
        {
            foreach (var side in new[] { "L", "R" })
            {
                string prefix = "Engine" + side + "_DriveSpool_";
                EngineSpin drive = null;
                bool foundNear = false;
                foreach (var renderer in aircraft.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!renderer.name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    var part = renderer.GetComponentInParent<UnitPart>(true);
                    if (!part || part.name != "engine_" + side)
                        throw new InvalidOperationException("AH-1Z spool attached to wrong part " + renderer.name);
                    if (!drive)
                    {
                        var engine = part.GetComponent<TurbineEngine>();
                        if (!engine) throw new InvalidOperationException("AH-1Z turbine missing on " + part.name);
                        drive = part.gameObject.AddComponent<EngineSpin>();
                        drive.carrier = part;
                        drive.engine = engine;
                        var pivot = new GameObject("AH1Z_Spool" + side);
                        pivot.layer = part.gameObject.layer;
                        drive.spool = pivot.transform;
                        drive.spool.SetParent(part.transform, false);
                    }
                    // Preserve the native LODGroup's renderer references. No mesh
                    // copying, resampling or searches while the aircraft flies.
                    renderer.transform.SetParent(drive.spool, true);
                    foundNear |= renderer.name.EndsWith("_0", StringComparison.Ordinal);
                }
                if (!foundNear) throw new InvalidOperationException("AH-1Z missing near spool " + side);
            }
        }

        void LateUpdate()
        {
            if (!engine || !engine.isActiveAndEnabled || !carrier || carrier.IsDetached() || !spool) return;
            float ratio = Mathf.Clamp01(engine.RPMRatio);
            if (!(ratio > 0f) || Time.deltaTime <= 0f) return;
            // Keep the 17-blade rear stage visually moving forward at low
            // frame rates. Both stages follow this engine through coast-down.
            phase = Mathf.Repeat(phase + ratio * Mathf.Min(FullSpeed * Time.deltaTime, StepShare * 360f / Blades), 360f);
            spool.localRotation = Quaternion.AngleAxis(phase, Vector3.forward);
        }
    }
}
