using System;
using System.Linq;
using UnityEngine;

namespace Mi26
{
    // Spins the tail-rotor art hub at the real rate (fan rpm / gearing * ratioToMain) and swaps blades for the blur disc
    // when the per-frame advance exceeds tailRotor.visualSpin.blurShareOfSpacing x the blade spacing (DESIGN 3.2, BlurRule).
    public sealed class TailRotorVisual : MonoBehaviour
    {
        public DuctedFan fan;
        public Vector3 axis = Vector3.right;
        Renderer[] blades = Array.Empty<Renderer>(), blur = Array.Empty<Renderer>();
        float angle;
        bool? showingBlur;

        void Start()
        {
            var all = GetComponentsInChildren<Renderer>(true);
            blades = all.Where(r => r.name.Contains("_TailRotorBlades_")).ToArray();
            blur = all.Where(r => r.name.Contains("_TailRotorBlur_")).ToArray();
        }

        void Update()
        {
            if (!fan) return;
            float rpm = fan.GetRPM() / Mi26Constants.TailRotor.DuctedFan.Gearing * Mi26Constants.TailRotor.VisualSpin.RatioToMain;
            float step = rpm * 6f * Time.deltaTime;                       // rpm -> deg per frame
            angle = Mathf.Repeat(angle + step, 360f);
            // Art->Unity (x,z,y) flips handedness: a right-handed +X turn in the art frame is -angle here (top blade aft).
            transform.localRotation = Quaternion.AngleAxis(-angle, axis);
            bool fast = Mathf.Abs(step) > Mi26Constants.TailRotor.VisualSpin.BlurShareOfSpacing * 360f / Mi26Constants.TailRotor.Blades;
            if (showingBlur == fast) return;
            showingBlur = fast;
            foreach (var r in blades) if (r) r.forceRenderingOff = fast;
            foreach (var r in blur) if (r) r.forceRenderingOff = !fast;
        }
    }
}
