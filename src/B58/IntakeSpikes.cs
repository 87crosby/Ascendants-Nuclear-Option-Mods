using System;
using System.Collections.Generic;
using UnityEngine;

namespace B58
{
    /// <summary>
    /// The four intake spikes, looks only: they change no force and no thrust. Rig rows B58_Spike_[I|O]_[L|R] (control spike): 0 back as drawn, 1 forward.
    /// Back below Mach 1.2, forward in proportion to the Mach number, at the front stop at Mach 2: the cone keeps its shock on the lip.
    /// The spike of a dead engine stays where it is.
    /// </summary>
    public sealed class IntakeSpikes : MonoBehaviour
    {
        internal const float FirstMach = 1.2f, LastMach = 2.0f;
        const float Rate = .20f;                        // share of the travel in a second
        const float PumpSpeed = .28f;                   // share of full engine speed at which the actuator has pressure
        const float Near = 1f, Slow = .25f;             // displayDetail = 1000 m / distance; beyond Near one step in Slow seconds
        // Engines 1 left outer, 2 left inner, 3 right inner, 4 right outer.
        static readonly string[] Pods = { "_O_L", "_I_L", "_I_R", "_O_R" };
        public Aircraft aircraft;
        public Turbojet[] jets;
        public UnitPart[] owners;
        public Transform[] nodes;
        public Vector3[] slides;
        readonly float[] at = new float[4];
        float last = -1f;
        /// <summary>Position now, 0 back to 1 forward. Engine 1 to 4 from the left.</summary>
        public float Of(int engine) => at[engine - 1];
        /// <summary>Pure.</summary>
        internal static float For(float mach) => Mathf.InverseLerp(FirstMach, LastMach, mach);

        internal static void Install(Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var spikes = a.gameObject.AddComponent<IntakeSpikes>();
            spikes.aircraft = a;
            spikes.jets = Array.ConvertAll(Pods, id => parts["engine" + id.Substring(1)].GetComponent<Turbojet>());
            if (Array.Exists(spikes.jets, j => !j)) throw new InvalidOperationException("The spikes need all four engines");
            spikes.owners = Array.ConvertAll(Pods, id => parts["intake" + id.Substring(1)]);
            spikes.nodes = Array.ConvertAll(Pods, id => Rigging.Node("B58_Spike" + id));
            spikes.slides = Array.ConvertAll(Pods, id => RigFrames.Slide(a.transform, Rigging.Node("B58_Spike" + id), "B58_Spike" + id));
            if (Array.Exists(spikes.slides, s => s.magnitude < .1f)) throw new InvalidOperationException("A spike has no travel in the rig");
        }

        void LateUpdate()
        {
            if (!aircraft) return;
            float now = Time.time;
            if (last < 0f) last = now;
            float dt = now - last;
            if (dt <= 0f || aircraft.displayDetail < Near && dt < Slow) return;
            last = now;
            float want = For(aircraft.speed / Mathf.Max(LevelInfo.GetSpeedOfSound(transform.position.y - Datum.LocalSeaY), 1f));
            for (int i = 0; i < 4; i++)
            {
                if (at[i] == want || !jets[i] || jets[i].GetRPMRatio() < PumpSpeed || !nodes[i] || !owners[i] || owners[i].IsDetached()) continue;
                at[i] = Mathf.MoveTowards(at[i], want, Rate * dt);
                nodes[i].localPosition = slides[i] * at[i];
            }
        }
    }
}
