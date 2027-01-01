using System;
using HarmonyLib;
using UnityEngine;

namespace UH1Y
{
    /// <summary>
    /// Makes the native wheel component behave like a steel tube on the ground. A skid never rolls, so the brake of every
    /// contact stays on and the wheel speed stays near zero, which also gives the native scraping sound and no rolling
    /// sound. The two contacts of one tube break together.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public sealed class SkidContacts : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<LandingGear, float> Brake = AccessTools.FieldRefAccess<LandingGear, float>("brakeStrength");
        static readonly AccessTools.FieldRef<LandingGear, float> Wheel = AccessTools.FieldRefAccess<LandingGear, float>("wheelSpeed");
        static readonly AccessTools.FieldRef<LandingGear, float> Ground = AccessTools.FieldRefAccess<LandingGear, float>("groundSpeed");
        static readonly Action<LandingGear> Snap = AccessTools.MethodDelegate<Action<LandingGear>>(AccessTools.Method(typeof(LandingGear), "BreakWheel"));
        public LandingGear aftL, foreL, aftR, foreR, bumper;
        bool snapL, snapR;

        void Start()
        {
            foreach (var gear in new[] { aftL, foreL, aftR, foreR, bumper })
            {
                if (!gear) continue;
                Fields.Get<AudioSource>(gear, "tireNoiseSound").mute = true;
                gear.onGearBreak += Broken;
            }
        }

        void Broken(LandingGear gear)
        {
            if (gear == aftL || gear == foreL) snapL = true;
            if (gear == aftR || gear == foreR) snapR = true;
            // The forward contact carries no artwork, so nothing of it may stay behind.
            if (gear == foreL || gear == foreR) Destroy(Fields.Get<Transform>(gear, "gearHinge").gameObject, .05f);
        }

        void FixedUpdate()
        {
            if (snapL) { snapL = false; Break(aftL); Break(foreL); }
            if (snapR) { snapR = false; Break(aftR); Break(foreR); }
            Hold(aftL); Hold(foreL); Hold(aftR); Hold(foreR); Hold(bumper);
        }

        static void Break(LandingGear gear)
        {
            if (gear && gear.enabled) { gear.enabled = false; Snap(gear); }
        }

        static void Hold(LandingGear gear)
        {
            if (!gear) return;
            Brake(gear) = 1f;
            // Above walking pace a little apparent wheel speed raises the native dust. Slip stays under the tyre smoke limit.
            float slide = Ground(gear);
            Wheel(gear) = slide > 5f ? Mathf.Max(2.2f, slide - 19f) : 0f;
        }
    }
}
