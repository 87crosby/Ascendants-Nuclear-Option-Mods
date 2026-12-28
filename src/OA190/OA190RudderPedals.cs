using System;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace OA190Runtime
{
    /// <summary>Read pilot yaw before flight assistance and trim, then animate only the cockpit rudder bar.</summary>
    public sealed class OA190RudderPedals : OA190Feature
    {
        static readonly bool LogEnv = Environment.GetEnvironmentVariable("OA190PEDALS_LOG") == "1";
        UnitPart cockpit;
        Transform pivot;
        Quaternion rest;
        float yaw, sampleTime, angle, nextBindTime, nextLogTime;

        public OA190RudderPedals(OA190AircraftController owner) : base(owner, "RudderPedals") { }
        public override bool Enabled => !Failed && owner.IsLocalSim;

        bool PilotAtControls()
        {
            var pilots = Aircraft.pilots;
            return pilots != null && pilots.Length > 0 && pilots[0] != null
                && pilots[0].currentState is PilotPlayerState && owner.IsLocalPlayer;
        }

        internal void Capture()
        {
            if (!Enabled) return;
            try
            {
                if (!PilotAtControls()) return;
                yaw = Aircraft.GetInputs()?.yaw ?? 0f;
                sampleTime = Time.time;
            }
            catch (Exception e) { Fail(e); }
        }

        protected override void FrameStep(float dt)
        {
            var part = Aircraft.cockpit;
            if (!PilotAtControls() || Aircraft.disabled || part == null || part.IsDetached() || part.hitPoints <= 0f)
            {
                if (cockpit != null || pivot != null || yaw != 0f) RestoreNative();
                return;
            }
            if (part != cockpit)
            {
                Unbind();
                cockpit = part;
            }

            float now = Time.time;
            if (pivot == null)
            {
                if (now < nextBindTime) return;
                var root = part.transform;
                // The exported motion frame uses the marker's goName. Only
                // the mesh JSON calls it Pedals_Pivot.
                const string name = OA190Names.GoPrefix + "Pedals_Pivot";
                pivot = root.Find(name) ?? OA190Instruments.FindRecursive(root, name);
                if (pivot == null)
                {
                    nextBindTime = now + 1f;
                    OA190Log.WarnOnce("pedals:missing", name + " missing from OA-190 cockpit, retrying.");
                    return;
                }
                rest = pivot.localRotation;
                angle = 0f;
            }

            float command = OA190PedalLogic.Command(yaw, now - sampleTime);
            angle = OA190PedalLogic.Step(angle, command, dt);
            pivot.localRotation = angle == 0f ? rest : rest * Quaternion.AngleAxis(angle, Vector3.up);

            if (LogEnv && now >= nextLogTime)
            {
                nextLogTime = now + 0.1f;
                float actual = Mathf.DeltaAngle(0f, (Quaternion.Inverse(rest) * pivot.localRotation).eulerAngles.y);
                OA190Log.Info(string.Format(CultureInfo.InvariantCulture,
                    "OA190PEDALS input={0:F3} angle={1:F3}", command, actual));
            }
        }

        void Unbind()
        {
            if (pivot != null) pivot.localRotation = rest;
            pivot = null;
            cockpit = null;
            nextBindTime = 0f;
        }

        protected override void RestoreNative()
        {
            Unbind();
            yaw = 0f;
        }

        protected internal override void OnModeChanged(OA190SimMode previous, OA190SimMode current) => RestoreNative();
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    static class OA190Patch_RudderPedals
    {
        // PilotPlayerState has applied the player's bindings and G-LOC. Read after other input providers.
        [HarmonyPriority(Priority.Last)]
        static void Prefix(Aircraft __instance) => OA190AircraftController.Get(__instance)?.RudderPedals?.Capture();
    }
}
