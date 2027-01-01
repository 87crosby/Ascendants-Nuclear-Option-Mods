using UnityEngine;

namespace UH1Y
{
    public sealed class EngineStage : MonoBehaviour
    {
        public TurbineEngine engine;
        public UnitPart carrier;
        public float sign;
        float rate;

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0) return;
            float rpm = engine && engine.isActiveAndEnabled && carrier && !carrier.IsDetached()
                ? Mathf.Clamp01(engine.GetRPMRatio()) : 0f;
            // Compress turbine RPM for display. Keep the blade pattern below
            // half a blade pitch per frame to avoid strobing backwards.
            rate = Mathf.MoveTowards(rate,rpm*448f,dt*270f);
            transform.Rotate(Vector3.forward,sign*Mathf.Min(8f,rate*dt),Space.Self);
        }
    }
}
