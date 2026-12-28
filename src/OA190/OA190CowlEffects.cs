using System;
using System.Collections.Generic;
using UnityEngine;

namespace OA190Runtime
{
    // Two particle systems share a transform hierarchy with native gameplay.
    // Move only the emission shapes on these aircraft instances. The transforms
    // and their parent frames must retain their original local poses.
    public sealed class OA190CowlEffects : OA190Feature
    {
        readonly Dictionary<ParticleSystem, Vector3> original = new Dictionary<ParticleSystem, Vector3>(4);
        float next;
        bool bound;

        public OA190CowlEffects(OA190AircraftController owner) : base(owner, "CowlEffects")
        {
            owner.LoadoutChanged += Rebind;
        }

        public override bool Enabled => owner.Mode == OA190SimMode.Local || owner.Mode == OA190SimMode.Remote;

        void Rebind(OA190AircraftController controller)
        {
            RestoreNative();
            next = 0f;
        }

        protected override void FrameStep(float dt)
        {
            if (bound || Time.time < next) return;
            next = Time.time + 1f;
            var wm = Aircraft.weaponManager;
            if (wm == null || wm.hardpointSets == null) return;
            RestoreNative();
            foreach (var set in wm.hardpointSets)
            {
                if (set == null || set.hardpoints == null) continue;
                foreach (var hp in set.hardpoints)
                {
                    if (hp == null || hp.transform == null) continue;
                    var frame = hp.transform;
                    if (frame.name != "OA190_HP_MG_L" && frame.name != "OA190_HP_MG_R") continue;
                    // mod_fuselage.troughs tip at (+/-0.138, 0.927, 2.520),
                    // relative to the exported marker at (+/-0.138, 1.055, 1.970).
                    var end = frame.TransformPoint(new Vector3(0f, -.128f, .550f));
                    foreach (var ps in frame.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        if (ps == null || (ps.name != "muzzleFlash" && ps.name != "muzzle")) continue;
                        var shape = ps.shape;
                        if (!shape.enabled || original.ContainsKey(ps)) continue;
                        original.Add(ps, shape.position);
                        shape.position = ps.transform.InverseTransformPoint(end);
                    }
                }
            }
            bound = original.Count == 4;
        }

        protected override void RestoreNative()
        {
            foreach (var pair in original)
            {
                if (pair.Key == null) continue;
                var shape = pair.Key.shape;
                shape.position = pair.Value;
            }
            original.Clear();
            bound = false;
        }
    }
}
