using UnityEngine;

namespace HC87
{
    // Each engine follows its own native spool, including the start-up ramp.
    // The impellers coast separately when a section leaves the airframe.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public UnitPart intake, engine, outlet;
        public Turbojet jet;
        public Transform fan, turbine;
        public float spool;
        float fanSpeed, turbineSpeed;

        void LateUpdate()
        {
            bool intact = jet && engine && !engine.IsDetached();
            spool = intact ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            float dt = Time.deltaTime;
            float front = intake && !intake.IsDetached() ? spool : 0f;
            float back = outlet && !outlet.IsDetached() ? spool : 0f;
            fanSpeed = Mathf.MoveTowards(fanSpeed, front, dt * (front > fanSpeed ? 1.5f : .3f));
            turbineSpeed = Mathf.MoveTowards(turbineSpeed, back, dt * (back > turbineSpeed ? 2f : .47f));
            // Bound apparent rotation per client frame to avoid blade aliasing.
            if (fan && fanSpeed > 0f) fan.Rotate(0, 0, fanSpeed * Mathf.Min(dt * 238f, 4.6f), Space.Self);
            if (turbine && turbineSpeed > 0f) turbine.Rotate(0, 0, turbineSpeed * Mathf.Min(dt * 302f, 3.9f), Space.Self);
        }
    }
}
