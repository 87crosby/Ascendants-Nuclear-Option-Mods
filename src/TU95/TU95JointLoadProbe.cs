// Tu-95 joint-load probe (DECISIONS L31, r4-review M-2): read-only telemetry for the lean in-game pass. Off by default
// ([Features] JointLoadProbe). It answers DAMAGE-1.4 section 7 ("a limit-g pull with every primary and secondary <= 0.35 of break"):
// load shares in a closed loop of design-1.4 links are whatever the PhysX solver returns, so they are measured, not derived.
//
// What it reads (native, verified with game_api.py): Aircraft.SetComplexPhysics (Aircraft.cs:1348-1364) runs AeroPart.CreateJoints on
// every part of Unit.partLookup; CreateJoints (AeroPart.cs:355-375) adds one FixedJoint per PartJoint (AeroPart.Joints, public) with
// breakForce / breakTorque = PartJoint x 10 and stores it in PartJoint.joint. Each FixedStep of a locally simulated (complex physics)
// Tu-95 the probe reads Joint.currentForce / currentTorque (the previous physics step's solve), Joint.breakForce (0 = zeroed by a
// tensor break, AeroPart.cs:242-243) and whether PartJoint.joint still exists (a PhysX break destroys it; AeroPart.BreakAllJoints
// too). Peaks and ratios are kept per joint (TU95JointLoadLogic.cs, pure, unit-tested in tools/jointload-test).
// Hardpoint.SpawnMount creates joints only for radar mounts (Hardpoint.cs:102-111); the Tu-95 has none, so partLookup is complete.
// ControlSurfacePhysics hinge joints (AeroPart.movingJoints, private) are not PartJoints and are not probed.
//
// Window: opens when the aircraft becomes Local with the switch on. The hotkey ([JointLoadProbe] DumpKey) writes the open window
// and opens the next; WindowSeconds > 0 also closes it on a timer. Leaving Local, switching off, plugin unload and the aircraft's
// destruction write the open window too (from the probe's own copies: nothing native is touched at teardown, R-1).
// CSV: <BepInEx>/TU95-JointLoads/TU95-jointloads-<yyyyMMdd-HHmmss>-<aircraft id>-w<NN>.csv (beside LogOutput.log), one row per
// joint; plus one summary line in the BepInEx log.
//
// fixA link-ratio v2 (PRIVATE COPY): each step also reads the root's rb.position to detect a floating-origin shift (root displacement vs
// velocity x dt off by > 32 m; FloatingOrigin moves scene roots in 64 m steps from CameraStateManager.LateUpdate) and the signed normal load
// factor nz along the root's up axis; the ShiftHoldSteps steps from a shift are kept apart (peak_ratio_shift) from the clean steps, and only
// clean steps at nz >= 3.5 are scaled to 9 g (peak_ratio_9g). Still read-only.
// Never: a write to a joint, a rigidbody, a part, a weapon or any native value; no Harmony patch. Key-gated through the controller
// (owned Tu-95 only, TU95Plugin.IsOwned).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;

namespace TU95Runtime
{
    public sealed class TU95JointLoadProbe : TU95Feature
    {
        sealed class Link
        {
            public PartJoint pj; public TU95JointPeak peak;
            public bool seen;   // the live FixedJoint was seen since the probe last (re)scanned in Local mode
        }

        readonly List<Link> links = new List<Link>();
        readonly List<TU95JointPeak> rows = new List<TU95JointPeak>();
        bool open, dirty = true;
        float windowStart;
        int window;
        Vector3 vPrev; bool vPrevOk;
        float peakN = float.NaN;
        // v2: origin-shift detection and signed nz
        Vector3 pPrev; bool pPrevOk;
        int shiftHold;          // steps still classed "shift"
        int shiftsInWindow;
        float lastNz = float.NaN, peakNz = float.NaN;
        string stamp;
        readonly int aircraftId;

        public TU95JointLoadProbe(TU95AircraftController owner) : base(owner, "JointLoadProbe") { aircraftId = owner.Aircraft != null ? owner.Aircraft.GetInstanceID() : 0; }

        static bool SwitchOn => TU95Plugin.JointLoadProbe != null && TU95Plugin.JointLoadProbe.Value;   // default OFF

        /// <summary>Joints exist only where this peer runs complex physics (Local); the switch is read in the step so turning it off
        /// still writes the open window.</summary>
        public override bool Enabled => owner.Mode == TU95SimMode.Local;

        /// <summary>Joints tracked (0 until the first Local step with the switch on).</summary>
        public int JointCount => links.Count;
        public bool WindowOpen => open;

        /// <summary>Re-scan the joints on the next step (loadout change: Hardpoint.SpawnMount can add jointed mount parts).</summary>
        public void MarkDirty() => dirty = true;

        protected internal override void OnModeChanged(TU95SimMode previous, TU95SimMode current)
        {
            if (current != TU95SimMode.Local)
            {
                if (open) Close("left Local (" + current + ")");
                return;
            }
            // SetComplexPhysics re-created every FixedJoint: rescan, and a joint is only "gone" after it was seen again
            dirty = true; vPrevOk = false; pPrevOk = false; shiftHold = 0;
            for (int i = 0; i < links.Count; i++) links[i].seen = false;
        }

        protected override void FixedStep(float dt)
        {
            if (!SwitchOn) { if (open) Close("switch off"); return; }
            float now = Time.fixedTime;
            if (!open) Open(now);
            if (dirty) Scan();
            float t = now - windowStart;
            float n = SampleLoadFactor(dt);
            bool shift = SampleOriginShift(dt);
            float nz = lastNz;
            for (int i = 0; i < links.Count; i++)
            {
                var l = links[i];
                var j = l.pj.joint;
                if (j == null)
                {
                    if (l.seen) l.peak.MarkGone(t);
                    continue;
                }
                l.seen = true;
                if ((j.breakForce == 0f && l.peak.RatingForce > 0f) || (j.breakTorque == 0f && l.peak.RatingTorque > 0f)) l.peak.MarkZeroed(t);   // tensor broke (AeroPart.cs:242-243)
                var f = j.currentForce;
                var q = j.currentTorque;
                l.peak.Observe(f.x, f.y, f.z, q.x, q.y, q.z, t, n, nz, shift);
            }
            if (TU95JointLoadLogic.WindowDue(now, windowStart, TU95Plugin.JointLoadWindowSeconds != null ? TU95Plugin.JointLoadWindowSeconds.Value : 0f))
            {
                Close("timed window");
                Open(now);
            }
        }

        protected override void FrameStep(float dt)
        {
            if (!open || !SwitchOn || TU95Plugin.JointLoadDumpKey == null) return;
            if (!TU95Plugin.JointLoadDumpKey.Value.IsDown()) return;
            Close("hotkey");
            Open(Time.fixedTime);
        }

        float SampleLoadFactor(float dt)
        {
            var rb = Aircraft != null ? Aircraft.rb : null;
            if (rb == null) { vPrevOk = false; lastNz = float.NaN; return float.NaN; }
            var v = rb.linearVelocity;
            float n = float.NaN;
            lastNz = float.NaN;
            if (vPrevOk)
            {
                var g = Physics.gravity;
                var dv = v - vPrev;
                n = TU95JointLoadLogic.LoadFactor(dv.x, dv.y, dv.z, dt, g.x, g.y, g.z);
                var up = rb.rotation * Vector3.up;   // physics pose (not the interpolated transform)
                lastNz = TU95JointLoadLogic.NormalLoadFactor(dv.x, dv.y, dv.z, dt, g.x, g.y, g.z, up.x, up.y, up.z);
                peakNz = TU95JointLoadLogic.Max(peakNz, lastNz);
            }
            vPrev = v; vPrevOk = true;
            peakN = TU95JointLoadLogic.Max(peakN, n);
            return n;
        }

        /// <summary>v2: true while the step is within ShiftHoldSteps of a floating-origin shift (read-only: rb.position / rb.velocity).</summary>
        bool SampleOriginShift(float dt)
        {
            var rb = Aircraft != null ? Aircraft.rb : null;
            if (rb == null) { pPrevOk = false; return shiftHold > 0; }
            var p = rb.position; var v = rb.linearVelocity;
            if (pPrevOk)
            {
                var dp = p - pPrev;
                if (TU95JointLoadLogic.OriginShifted(dp.x, dp.y, dp.z, v.x, v.y, v.z, dt)) { shiftHold = TU95JointLoadLogic.ShiftHoldSteps; shiftsInWindow++; }
            }
            pPrev = p; pPrevOk = true;
            if (shiftHold > 0) { shiftHold--; return true; }
            return false;
        }

        void Scan()
        {
            dirty = false;
            var a = Aircraft;
            if (a == null || a.partLookup == null) return;
            var known = new HashSet<PartJoint>();
            for (int i = 0; i < links.Count; i++) known.Add(links[i].pj);
            int added = 0;
            foreach (var up in a.partLookup)
            {
                if (!(up is AeroPart part) || part == null || part.parentUnit != a) continue;
                var js = part.Joints;
                if (js == null) continue;
                for (int k = 0; k < js.Length; k++)
                {
                    var pj = js[k];
                    if (pj == null || known.Contains(pj)) continue;
                    known.Add(pj);
                    var peak = new TU95JointPeak(part.gameObject.name, NameOf(pj.connectedPart), NameOf(pj.tensor), k, pj.breakForce, pj.breakTorque);
                    links.Add(new Link { pj = pj, peak = peak });
                    rows.Add(peak);
                    added++;
                }
            }
            if (added > 0) TU95Log.Verbose($"{owner.DisplayName}: joint-load probe tracks {links.Count} joints (+{added}).");
            if (links.Count == 0) TU95Log.WarnOnce("jointload:none", "joint-load probe found no AeroPart joints on the Tu-95 (complex physics expected); nothing to record.");
        }

        static string NameOf(UnitPart p) => p != null ? p.gameObject.name : "";

        void Open(float now)
        {
            open = true;
            window++;
            windowStart = now;
            peakN = float.NaN; peakNz = float.NaN; shiftsInWindow = 0;
            if (stamp == null) stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            for (int i = 0; i < rows.Count; i++) rows[i].ResetWindow();
        }

        /// <summary>Write the open window (own data only) and log its summary line.</summary>
        void Close(string reason)
        {
            if (!open) return;
            open = false;
            float flag = TU95Plugin.JointLoadFlagRatio != null ? TU95Plugin.JointLoadFlagRatio.Value : TU95JointLoadLogic.DefaultFlagRatio;
            var s = TU95JointLoadLogic.Summarize(rows, flag);
            if (s.Sampled == 0) return;   // nothing measured (e.g. switched on and off within a step)
            string path = null;
            try
            {
                string dir = Path.Combine(Paths.BepInExRootPath, "TU95-JointLoads");
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, $"TU95-jointloads-{stamp}-{aircraftId}-w{window:00}.csv");
                File.WriteAllText(path, TU95JointLoadLogic.Csv(rows, window, flag), new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                TU95Log.WarnOnce("jointload:write:" + e.GetType().Name, "joint-load CSV not written: " + e.Message);
                path = null;
            }
            string max = s.MaxIndex >= 0
                ? $"max {TU95JointLoadLogic.Num(s.MaxRatio, "0.000")} on {rows[s.MaxIndex].Part} -> {rows[s.MaxIndex].Partner} ({rows[s.MaxIndex].Link} {rows[s.MaxIndex].Index}, t {TU95JointLoadLogic.Num(rows[s.MaxIndex].TimePeak, "0.00")} s, n {TU95JointLoadLogic.Num(rows[s.MaxIndex].LoadAtPeak, "0.00")})"
                : "no rated joint";
            TU95Log.Info($"joint loads {owner.DisplayName} window {window} ({reason}, {TU95JointLoadLogic.Num(Time.fixedTime - windowStart, "0.0")} s, peak n {TU95JointLoadLogic.Num(peakN, "0.00")}): " +
                $"{s.Joints} joints, {s.Sampled} sampled, {max}, {s.OverFlag} over {TU95JointLoadLogic.Num(flag, "0.00")}, {s.Zeroed} zeroed, {s.Gone} gone" +
                $", {shiftsInWindow} origin shifts, peak nz {TU95JointLoadLogic.Num(peakNz, "0.00")}" +
                (path != null ? " -> " + path : " (CSV not written)"));
        }

        protected override void RestoreNative() { if (open) Close("plugin unload / feature stop"); }

        protected override void ReleaseOnTeardown() { if (open) Close("aircraft destroyed"); }
    }
}
