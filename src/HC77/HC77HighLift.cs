// HC77HighLift: manual high-lift lever on Custom Axis 1 with detents, Auto / Manual modes and the S2-26 blowback clamp (lane
// runtime-A2, R3; functional.runtime.high_lift_manual, parameters.HC77HighLift; config "high_lift"; patch #11).
//
// The native HighLiftDevices (16 devices: wing_* slats / camber panels and flap_*; HighLiftDevice.cs) stay enabled and keep their
// own schedule in Auto (HighLiftDevice.cs:84). While this feature overrides (Manual on the simulating peer; remote copies follow the
// owner's synced customAxis1), the patch HC77Patch_P11_HighLiftFixedUpdate runs the native body (HighLiftDevice.cs:95-104: 1 /s
// position step, SetWingArea(Lerp(partAreaRetracted, partAreaDeployed, position)), MovingPart.Animate) with this feature's target
// instead of the speed schedule, and skips the original. Decisions: HC77HighLiftLogic (detents, blowback, mode machine).
// customAxis1: in Auto the simulating peer writes the schedule position into ControlInputs.customAxis1 (ControlInputs.cs:13) every
// step (controller [DefaultExecutionOrder(1000)] = last writer, after the AI's takeoff writes AIPilotTakeoffState.cs:97), so remote
// copies see the same value (MC-36 B8 fix form); in Manual the player's axis is left untouched.
// Switch: [Features] HighLift (default on). Off / failure: no override (native schedule), customAxis1 untouched.
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    /// <summary>Guarded access to the private HighLiftDevice members (HighLiftDevice.cs:44, :50, :53, :62, :65, :67, :69, :71, :73).</summary>
    internal static class HC77HighLiftNative
    {
        internal static readonly AccessTools.FieldRef<HighLiftDevice, AeroPart> AeroPartRef = HC77Reflect.Field<HighLiftDevice, AeroPart>("aeroPart");
        internal static readonly AccessTools.FieldRef<HighLiftDevice, float> Position = HC77Reflect.Field<HighLiftDevice, float>("position");
        internal static readonly AccessTools.FieldRef<HighLiftDevice, float> AreaRetracted = HC77Reflect.Field<HighLiftDevice, float>("partAreaRetracted");
        internal static readonly AccessTools.FieldRef<HighLiftDevice, float> AreaDeployed = HC77Reflect.Field<HighLiftDevice, float>("partAreaDeployed");
        internal static readonly AccessTools.FieldRef<HighLiftDevice, float> SpeedDeployed = HC77Reflect.Field<HighLiftDevice, float>("speedDeployed");
        internal static readonly AccessTools.FieldRef<HighLiftDevice, float> SpeedRetracted = HC77Reflect.Field<HighLiftDevice, float>("speedRetracted");
        internal static readonly FieldInfo MovingParts = HC77Reflect.FieldInfo(typeof(HighLiftDevice), "movingParts");
        static MethodInfo animate;
        static bool animateResolved;

        internal static bool AreaReadable => AeroPartRef != null && Position != null && AreaRetracted != null && AreaDeployed != null;
        internal static bool Writable => AreaReadable && MovingParts != null && Animate != null;

        /// <summary>HighLiftDevice.MovingPart.Animate(float) (private nested class, HighLiftDevice.cs:30).</summary>
        internal static MethodInfo Animate
        {
            get
            {
                if (animateResolved) return animate;
                animateResolved = true;
                var t = MovingParts?.FieldType.GetElementType();
                animate = t != null ? AccessTools.Method(t, "Animate", new[] { typeof(float) }) : null;
                if (animate == null) HC77Log.WarnOnce("reflect:HighLiftDevice.MovingPart.Animate", "native member HighLiftDevice.MovingPart.Animate(float) not found; manual high lift stays native.");
                return animate;
            }
        }

        /// <summary>The native area the device would hold now: Lerp(partAreaRetracted, partAreaDeployed, position) (HighLiftDevice.cs:98).</summary>
        internal static float? NativeArea(HighLiftDevice d)
        {
            if (d == null || !AreaReadable) return null;
            float r = AreaRetracted(d), dep = AreaDeployed(d);
            if (r <= 0f && dep <= 0f) return null;   // Start (HighLiftDevice.cs:75) not run yet
            return Mathf.Lerp(r, dep, Position(d));
        }

        /// <summary>Every HighLiftDevice on the aircraft's attached parts, keyed by the AeroPart it writes (its aeroPart field).</summary>
        internal static Dictionary<AeroPart, HighLiftDevice> ByAeroPart(Aircraft a)
        {
            var map = new Dictionary<AeroPart, HighLiftDevice>();
            if (a == null || a.partLookup == null || AeroPartRef == null) return map;
            foreach (var p in a.partLookup)
            {
                if (p == null || p.parentUnit != a) continue;
                foreach (var d in p.GetComponentsInChildren<HighLiftDevice>(true))
                {
                    var target = d != null ? AeroPartRef(d) : null;
                    if (target != null && !map.ContainsKey(target)) map.Add(target, d);
                }
            }
            return map;
        }

        /// <summary>The native body of HighLiftDevice.FixedUpdate (HighLiftDevice.cs:95-104) with <paramref name="target"/> instead of
        /// the schedule.</summary>
        internal static void RunBody(HighLiftDevice d, float target)
        {
            float pos = Position(d);
            if (!HC77HighLiftLogic.DevicePositionStep(ref pos, target, Time.fixedDeltaTime)) return;
            Position(d) = pos;
            var part = AeroPartRef(d);
            if (part != null) part.SetWingArea(Mathf.Lerp(AreaRetracted(d), AreaDeployed(d), pos));
            if (MovingParts.GetValue(d) is Array parts)
            {
                var args = new object[] { pos };
                foreach (var mp in parts) if (mp != null) Animate.Invoke(mp, args);
            }
        }
    }

    public sealed class HC77HighLift : HC77Feature
    {
        /// <summary>[Features] HighLift (bound by the patch Prepare; null counts as on).</summary>
        internal static ConfigEntry<bool> Switch;

        internal static void EnsureSwitch()
        {
            if (Switch != null) return;
            Switch = HC77Plugin.BindSwitch("Features", "HighLift", true,
                "Manual high lift on Custom Axis 1 (detents 0 / 10 / 25 / 40 deg, Auto / Manual, S2-26 blowback clamp above speedRetracted). Off = native flap schedule.");
        }

        /// <summary>Device -> owning feature (patch #11 lookup; only devices of overriding aircraft are acted on).</summary>
        static readonly Dictionary<HighLiftDevice, HC77HighLift> registry = new Dictionary<HighLiftDevice, HC77HighLift>();

        sealed class Device
        {
            public string Name;
            public bool IsFlap;
            public HighLiftDevice Native;
            public float SpeedDeployed, SpeedRetracted;
        }

        readonly HC77HighLiftLogic.Settings settings;
        HC77HighLiftLogic.Lever lever;
        Device[] devices = Array.Empty<Device>();
        bool setupDone;

        public HC77HighLift(HC77AircraftController owner) : base(owner, "HighLift")
        {
            EnsureSwitch();
            settings = HC77HighLiftLogic.Settings.From(owner.Config);
        }

        public HC77HighLiftLogic.Settings Settings => settings;
        /// <summary>Frozen API: Auto / Manual.</summary>
        public HC77HighLiftMode Mode => lever.Mode;
        /// <summary>Frozen API: detent index 0..3 of the lever (Manual) or of the schedule (Auto).</summary>
        public int Detent => lever.Detent;
        /// <summary>Frozen API: flap target fraction 0..1 this step (blowback applied).</summary>
        public float TargetFraction { get; private set; }
        /// <summary>True while patch #11 drives the devices instead of the schedule.</summary>
        public bool Overriding { get; private set; }
        public int DeviceCount => devices.Length;

        public override bool Enabled => HC77Plugin.On(Switch) && (owner.Mode == HC77SimMode.Local || owner.Mode == HC77SimMode.Remote);

        void Setup()
        {
            setupDone = true;
            if (!HC77HighLiftNative.Writable)
            {
                HC77Log.WarnOnce("highlift:native", "HighLiftDevice members not accessible; manual high lift stays native.");
                return;
            }
            var map = HC77HighLiftNative.ByAeroPart(Aircraft);
            var list = new List<Device>();
            foreach (var name in settings.Devices)
            {
                var part = owner.Parts.FindAero(name);
                if (part == null || !map.TryGetValue(part, out var hld))
                {
                    HC77Log.WarnOnce("highlift:missing:" + name, $"high-lift device '{name}': part or HighLiftDevice not found; it keeps the native schedule.");
                    continue;
                }
                var d = new Device
                {
                    Name = name, IsFlap = HC77HighLiftLogic.IsFlapDevice(name), Native = hld,
                    SpeedDeployed = HC77HighLiftNative.SpeedDeployed != null ? HC77HighLiftNative.SpeedDeployed(hld) : settings.SpeedDeployed,
                    SpeedRetracted = HC77HighLiftNative.SpeedRetracted != null ? HC77HighLiftNative.SpeedRetracted(hld) : settings.SpeedRetracted,
                };
                list.Add(d);
                registry[hld] = this;
            }
            devices = list.ToArray();
            HC77Log.Verbose($"{owner.DisplayName}: high lift bound {devices.Length}/{settings.Devices.Length} devices.");
        }

        protected internal override void OnModeChanged(HC77SimMode previous, HC77SimMode current)
        {
            if (current == HC77SimMode.Preview || current == HC77SimMode.None) RestoreNative();
        }

        protected override void FixedStep(float dt)
        {
            Evaluate();
            // last writer of customAxis1 in the step (controller [DefaultExecutionOrder(1000)], after AIPilotTakeoffState.cs:97)
            if (pendingAxisWrite.HasValue && owner.Mode == HC77SimMode.Local)
            {
                var inputs = Aircraft != null ? Aircraft.GetInputs() : null;
                if (inputs != null) inputs.customAxis1 = pendingAxisWrite.Value;
            }
        }

        // R4 runtime-B2 (R3-rt review minor, one-step lag vs HighLiftDevice.FixedUpdate HighLiftDevice.cs:82): the lever is evaluated
        // once per physics step by whichever runs first - the patch #11 prefix of the first device (native FixedUpdate) or this
        // feature's step - so the devices follow THIS step's lever (HC77HighLiftLogic.FirstInStep).
        float lastEvaluated = float.NaN;
        float? pendingAxisWrite;

        void Evaluate()
        {
            if (!HC77HighLiftLogic.FirstInStep(ref lastEvaluated, Time.fixedTime)) return;
            if (!setupDone) Setup();
            pendingAxisWrite = null;
            var a = Aircraft;
            if (a == null) return;
            var inputs = a.GetInputs();
            float speed = a.speed;
            if (owner.Mode == HC77SimMode.Local)
            {
                bool manualAllowed = !owner.IsAI && owner.IsLocalPlayer;
                float axis = inputs != null ? inputs.customAxis1 : 0f;
                pendingAxisWrite = HC77HighLiftLogic.StepLever(settings, ref lever, axis, speed, Time.time, manualAllowed, out float flap);
                TargetFraction = flap;
                Overriding = lever.Mode == HC77HighLiftMode.Manual && devices.Length > 0;
            }
            else
            {
                TargetFraction = HC77HighLiftLogic.RemoteFlapTarget(settings, inputs != null ? inputs.customAxis1 : 0f, speed);
                Overriding = devices.Length > 0;
            }
        }

        /// <summary>Patch #11 body for one device: true when this feature drove it (skip the original).</summary>
        internal bool TryDrive(HighLiftDevice d)
        {
            if (Failed || !Enabled) return false;
            Evaluate();                                   // this step's lever (no-op when the feature step already ran)
            if (!Overriding) return false;
            Device dev = null;
            for (int i = 0; i < devices.Length; i++) if (devices[i].Native == d) { dev = devices[i]; break; }
            if (dev == null) return false;
            float target = dev.IsFlap ? TargetFraction
                : HC77HighLiftLogic.SlatTarget(TargetFraction, HC77HighLiftLogic.Schedule(Aircraft.speed, dev.SpeedDeployed, dev.SpeedRetracted));
            HC77HighLiftNative.RunBody(d, target);
            return true;
        }

        internal static HC77HighLift For(HighLiftDevice d) => d != null && registry.TryGetValue(d, out var f) ? f : null;

        protected override void RestoreNative()
        {
            Overriding = false;
            pendingAxisWrite = null;
            lever = default;
            Unregister();
        }

        protected override void ReleaseOnTeardown()
        {
            Overriding = false;
            Unregister();
        }

        void Unregister()
        {
            for (int i = 0; i < devices.Length; i++) if (devices[i].Native != null) registry.Remove(devices[i].Native);
            // drop destroyed keys of any aircraft
            var dead = new List<HighLiftDevice>();
            foreach (var kv in registry) if (kv.Key == null) dead.Add(kv.Key);
            foreach (var k in dead) registry.Remove(k);
            devices = Array.Empty<Device>();
            setupDone = false;
        }
    }

    /// <summary>#11 HighLiftDevice.FixedUpdate() (private; HighLiftDevice.cs:82): Manual / remote-follow runs the native body with
    /// the lever target and skips the original; every other device (and Auto) stays native.</summary>
    [HarmonyPatch(typeof(HighLiftDevice), "FixedUpdate")]
    static class HC77Patch_P11_HighLiftFixedUpdate
    {
        static bool Prepare()
        {
            HC77HighLift.EnsureSwitch();
            return true;
        }

        static bool Prefix(HighLiftDevice __instance, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            try
            {
                var f = HC77HighLift.For(__instance);
                if (f == null || f.Failed) return true;
                return !f.TryDrive(__instance);
            }
            catch (Exception e)
            {
                HC77Log.WarnOnce("highlift:patch", "manual high-lift step failed; the native schedule runs: " + e);
                return true;
            }
        }
    }
}
