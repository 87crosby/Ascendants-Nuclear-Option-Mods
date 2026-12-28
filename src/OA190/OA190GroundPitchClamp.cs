// OA190GroundPitchClamp (contract ruling D25; design.json gear.propClearance.runtimeGroundPitchClamp): while only the mains touch the
// ground, the nose may not be driven below -1 deg attitude (prop-strike margin: the -3 deg full-travel row leaves the blade tip
// -0.04 m from the ground).
//
// Native facts (decompiled Assembly-CSharp, game_api.py, read only):
//   * ControlsFilter.FlyByWire.Filter (ControlsFilter.cs:220-299) :254-265 on the ground below 1.5 x takeoffSpeed: only when a nose
//     gear is set and has weight on wheel (noseGear.WeightOnWheel(0.05f)) is targetPitchAngVel clamped to [-0.2, current x rate]
//     (:263). The OA-190 is a taildragger with flyByWire.noseGear = null (L8), so the native clamp never acts, and the stock AI aims
//     the cockpit forward vector at a runway point 50 m ahead on the roll (AutopilotPlane.cs:34, AIPilotTakeoffState.cs:150/185),
//     about -1 deg, from the 13 deg parked attitude.
//   * ControlsFilter.Filter (:954-973) skips the whole FBW below minSpeed (25 m/s), so a FlyByWire postfix would miss the slow roll.
//     Aircraft.FilterInputs (Aircraft.cs:1607-1618) is the single call site used by every pilot (PilotPlayerState.cs:68,
//     AutopilotPlane.AutoAim :122, ...), so the clamp is a postfix there, after the native filter wrote controlInputs.pitch.
//   * Sign: the FBW pitch loop (:266-273) raises inputs.pitch to raise localAngularVelocity.x (a stable negative-feedback loop), and a
//     Unity +x angular velocity is nose-down, so a positive pitch input is nose-down. Attitude = asin(transform.forward.y).
//   * LandingGear.WeightOnWheel(t) = compressionDistance > suspensionTravel x t (LandingGear.cs:455-458).
// Rule (OA190 only, any pilot, any physics mode where the controller exists; switch [Features] GroundPitchClamp, default on):
//   active = gear deployed and any main has weight on wheel (0.05) and the tailwheel has none; then
//   pitch = min(pitch, max(-1, 0.25/deg x (attitude + 1 deg - nose-down rate x 0.4 s)))  (OA190GroundClampLogic.Clamp).
// Gear lookup: LandingGear components of the aircraft's own attached parts, classified by the design names (OA190Names.MainGear /
// TailGear); when the names do not match, the most-aft gear in the root frame is the tailwheel and the rest are mains.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace OA190Runtime
{
    public sealed class OA190GroundPitchClamp : OA190Feature
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        readonly List<LandingGear> mains = new List<LandingGear>(2);
        LandingGear tail;
        bool resolved;
        float nextResolve;

        /// <summary>Steps on which the clamp lowered the pitch input (telemetry / QA).</summary>
        public int ClampedSteps { get; private set; }
        /// <summary>Lowest attitude (deg) seen while the clamp was active (telemetry / QA; +inf before the first active step).</summary>
        public float MinActiveAttitudeDeg { get; private set; } = float.PositiveInfinity;
        public bool Active { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = OA190Plugin.BindSwitch("Features", "GroundPitchClamp", true,
                "OA-190 only (D25): while only the main wheels touch the ground, the pitch input cannot drive the nose below -1 deg attitude " +
                "(prop clearance; mirrors the native nose-gear clamp ControlsFilter.cs:261-264). Off = native.");
        }

        public OA190GroundPitchClamp(OA190AircraftController owner) : base(owner, "GroundPitchClamp") { EnsureInitialized(); }

        public override bool Enabled => OA190Plugin.On(Switch) && owner.Mode != OA190SimMode.None;

        void Resolve()
        {
            mains.Clear();
            tail = null;
            var a = Aircraft;
            if (a == null || a.partLookup == null) return;
            var all = new List<LandingGear>(4);
            var tmp = new List<LandingGear>(4);
            foreach (var part in a.partLookup)
            {
                if (part == null || part.parentUnit != a) continue;
                tmp.Clear();
                part.GetComponentsInChildren(true, tmp);
                for (int i = 0; i < tmp.Count; i++) if (tmp[i] != null && !all.Contains(tmp[i])) all.Add(tmp[i]);
            }
            foreach (var g in all)
            {
                string n = g.gameObject.name;
                if (OA190Names.IsTailGear(n)) tail = g;
                else if (OA190Names.IsMainGear(n)) mains.Add(g);
            }
            if (tail == null || mains.Count == 0)
            {
                // names did not match: geometry fallback (most-aft gear in the root frame = tailwheel)
                mains.Clear(); tail = null;
                float minZ = float.PositiveInfinity;
                foreach (var g in all)
                {
                    float z = a.transform.InverseTransformPoint(g.transform.position).z;
                    if (z < minZ) { minZ = z; tail = g; }
                }
                foreach (var g in all) if (g != tail) mains.Add(g);
                if (all.Count > 0)
                    OA190Log.WarnOnce("groundclamp:names", $"ground pitch clamp: gear names do not match the design ({OA190Names.TailGear}, " +
                        $"{string.Join("/", OA190Names.MainGear)}); using the most-aft of {all.Count} gear as the tailwheel.");
            }
            resolved = all.Count >= 2 && tail != null && mains.Count > 0;
        }

        /// <summary>Called from the Aircraft.FilterInputs postfix after the native filter.</summary>
        internal void Apply()
        {
            if (Failed || !Enabled) return;
            var a = Aircraft;
            if (a == null) return;
            try
            {
                if (!resolved || tail == null)
                {
                    if (Time.time < nextResolve) return;
                    nextResolve = Time.time + 1f;
                    Resolve();
                    if (!resolved) return;
                }
                bool anyMain = false;
                float t = OA190Config.GroundPitchClamp.WeightOnWheelFraction;
                for (int i = 0; i < mains.Count; i++)
                {
                    var g = mains[i];
                    if (g == null) continue;
                    if (g.WeightOnWheel(t)) { anyMain = true; break; }
                }
                bool tailDown = tail != null && tail.WeightOnWheel(t);
                Active = OA190GroundClampLogic.Active(a.gearDeployed, anyMain, tailDown);
                if (!Active) return;
                var inputs = a.GetInputs();
                if (inputs == null) return;
                var tf = a.transform;
                float attitude = OA190GroundClampLogic.AttitudeDeg(tf.forward.y);
                float noseDownRate = a.rb != null ? tf.InverseTransformDirection(a.rb.angularVelocity).x : 0f;
                if (attitude < MinActiveAttitudeDeg) MinActiveAttitudeDeg = attitude;
                float before = inputs.pitch;
                float after = OA190GroundClampLogic.Clamp(before, attitude, noseDownRate, OA190Config.GroundPitchClamp.MinAttitudeDeg,
                    OA190Config.GroundPitchClamp.GainPerDeg, OA190Config.GroundPitchClamp.LookaheadSeconds);
                if (after < before)
                {
                    inputs.pitch = after;
                    ClampedSteps++;
                }
            }
            catch (Exception e) { Fail(e); }
        }

        protected override void RestoreNative() { mains.Clear(); tail = null; resolved = false; Active = false; }
        protected override void ReleaseOnTeardown() { mains.Clear(); tail = null; resolved = false; }
    }

    /// <summary>Aircraft.FilterInputs (public): ground pitch clamp after the native filter (OA190GroundPitchClamp).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    static class OA190Patch_GroundPitchClamp
    {
        static bool Prepare()
        {
            OA190GroundPitchClamp.EnsureInitialized();
            return true;
        }

        static void Postfix(Aircraft __instance)
        {
            if (__instance == null) return;
            var def = __instance.definition;
            if (def == null || !string.Equals(def.jsonKey, OA190Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { OA190AircraftController.Get(__instance)?.GroundClamp?.Apply(); }
            catch (Exception e) { OA190Log.WarnOnce("groundclamp:fail", "ground pitch clamp postfix failed; native controls kept: " + e.Message); }
        }
    }
}
