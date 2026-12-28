using System;
using UnityEngine;

namespace MV75
{
    /// <summary>
    /// Turns the blades that can be seen in the intakes (MV75_Fan_*) and in the exhausts (MV75_Turbine_*). A picture only: it reads the speed of its own
    /// engine and changes no force. The native speed runs up at the start, down slowly after shutdown and quickly after a failure, on remote aircraft too.
    /// </summary>
    public sealed class TurbineBlades : MonoBehaviour
    {
        internal const int Blades = 18;                    // BLADES in Source/Art/nacelle.py
        const float FullSpeed = 1500f;                     // degrees per second at 100 %
        const float StepShare = .42f;                      // of the gap between two blades, per frame: from .5 on they seem to stand still or to turn back

        // Left, right.
        public TurbineEngine[] engines = Array.Empty<TurbineEngine>();
        public Transform[] fans = Array.Empty<Transform>(), turbines = Array.Empty<Transform>();
        static readonly string[] Fans = { "MV75_Fan_L", "MV75_Fan_R" }, Turbines = { "MV75_Turbine_L", "MV75_Turbine_R" };
        readonly float[] turns = new float[2];

        /// <summary>Share of a turn in one frame. Proportional to the engine speed at every frame rate, never more than StepShare of a gap.</summary>
        internal static float Step(float ratio, float dt) => Mathf.Clamp01(ratio) * Mathf.Min(FullSpeed * dt / 360f, StepShare / Blades);

        internal static void Install(Aircraft a)
        {
            var c = a.gameObject.AddComponent<TurbineBlades>();
            c.engines = EngineVisuals.Engines(a);
            c.fans = Array.ConvertAll(Fans, Rigging.Node);
            c.turbines = Array.ConvertAll(Turbines, Rigging.Node);
        }

        void LateUpdate()
        {
            for (int i = 0; i < engines.Length; i++)
            {
                if (!engines[i]) continue;                 // engine gone with its part
                float step = Step(engines[i].RPMRatio, Time.deltaTime);
                if (step <= 0f) continue;
                turns[i] = Mathf.Repeat(turns[i] + step, 1f);
                if (fans[i]) RigFrames.Set(fans[i], RigFrames.Row(Fans[i]), Vector3.zero, turns[i]);
                if (turbines[i]) RigFrames.Set(turbines[i], RigFrames.Row(Turbines[i]), Vector3.zero, turns[i]);
            }
        }
    }
}
