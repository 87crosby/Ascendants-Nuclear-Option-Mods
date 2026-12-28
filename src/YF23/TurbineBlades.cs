using System;
using UnityEngine;

namespace YF23
{
    /// <summary>
    /// Turns the fan seen in each inlet (YF23_Fan_*) and the turbine seen in each exhaust (YF23_Turbine_*). A picture only: it reads the speed of its
    /// own engine and changes no force. The rotors run up with the engine and coast down by themselves after shutdown, flame-out or separation.
    /// </summary>
    public sealed class TurbineBlades : MonoBehaviour
    {
        internal const int FanBlades = 26, RotorBlades = 36;   // FAN_BLADES and TURBINE_BLADES in Source/Art/engines_rig.py
        const float FullSpeed = 1500f;                          // degrees per second at 100 %
        const float StepShare = .42f;                           // of the gap between two blades, per frame: from .5 on they seem to stand still or to turn back
        const float SpinUp = 2f, RunDown = .11f;                // share of full speed per second

        // Left, right.
        public Turbojet[] engines = Array.Empty<Turbojet>();
        public Transform[] fans = Array.Empty<Transform>(), rotors = Array.Empty<Transform>();
        internal static readonly string[] Fans = { "YF23_Fan_L", "YF23_Fan_R" }, Rotors = { "YF23_Turbine_L", "YF23_Turbine_R" };
        readonly float[] speed = new float[2], fanTurn = new float[2], rotorTurn = new float[2];

        /// <summary>Share of a turn in one frame. Proportional to the engine speed at every frame rate, never more than StepShare of a gap.</summary>
        internal static float Step(float ratio, float dt, int blades) => Mathf.Clamp01(ratio) * Mathf.Min(FullSpeed * dt / 360f, StepShare / blades);

        internal static void Install(GameObject on, Turbojet left, Turbojet right)
        {
            var c = on.AddComponent<TurbineBlades>();
            c.engines = new[] { left, right };
            c.fans = Array.ConvertAll(Fans, Rigging.Node);
            c.rotors = Array.ConvertAll(Rotors, Rigging.Node);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < 2; i++)
            {
                float drive = engines[i] && engines[i].isActiveAndEnabled ? Mathf.Clamp01(engines[i].GetRPMRatio()) : 0f;
                speed[i] = Mathf.MoveTowards(speed[i], drive, dt * (drive > speed[i] ? SpinUp : RunDown));
                if (speed[i] <= .001f) continue;
                Turn(fans[i], Fans[i], ref fanTurn[i], Step(speed[i], dt, FanBlades));
                Turn(rotors[i], Rotors[i], ref rotorTurn[i], Step(speed[i], dt, RotorBlades));
            }
        }
        static void Turn(Transform node, string name, ref float turn, float step)
        {
            if (!node) return;                                  // gone with its part
            turn = Mathf.Repeat(turn + step, 1f);
            RigFrames.Set(node, RigFrames.Row(name), Vector3.zero, turn);
        }
    }
}
