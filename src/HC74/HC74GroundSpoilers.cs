// HC74GroundSpoilers: ground lift dump on touchdown (DECISIONS S2-10; lane runtime-A2, R3; parameters.HC74GroundSpoilers; config
// "ground_spoilers").
//
// Effect (simulating peer only): AeroPart.SetWingArea(base x (1 - 0.50)) on the 12 hosts (AeroPart.cs:132) while deployed; the base is
// tracked per host so the native HighLiftDevice writes (HighLiftDevice.cs:98) and damage deltas (AeroPart.ModifyWingArea, :231) never
// compound (HC74GroundSpoilersLogic.HostArea). Arming / delay / retract decisions: HC74GroundSpoilersLogic.Step. Runs after the native
// FixedUpdates of the step ([DefaultExecutionOrder(1000)] controller) and after HC74HighLift, so its write is the last one.
// Remote copies (simple physics) only publish Deployed (visual sync is an R4 multiplayer item).
// Roll spoilers 3-6 (visual) are not in this lane. Switch: [Features] GroundSpoilers (default on); off / failure: areas restored.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    public sealed class HC74GroundSpoilers : HC74Feature
    {
        internal static readonly AccessTools.FieldRef<Airbrake, float> AirbrakeDragAmount =
            HC74Reflect.Field<Airbrake, float>("dragAmount");

        internal static ConfigEntry<bool> Switch;
        internal static ConfigEntry<bool> AirbrakeBoostSwitch;

        internal static void EnsureSwitch()
        {
            if (Switch == null)
                Switch = HC74Plugin.BindSwitch("Features", "GroundSpoilers", true,
                    "Ground lift dump (S2-10): 1 s after touchdown with throttle <= 0.1 the 12 wing / flap hosts lose 50 % wing area; retract at throttle >= 0.5. Off = native.");
            if (AirbrakeBoostSwitch == null)
                AirbrakeBoostSwitch = HC74Plugin.BindSwitch("Features", "AirbrakeBoost", true,
                    "Airbrake stopping power +15 %: scales native Airbrake.dragAmount x 1.15 on HC-74 wing panels. Off = native.");
        }

        sealed class Host
        {
            public string Name;
            public AeroPart Part;
            public HighLiftDevice Device;
            public HC74GroundSpoilersLogic.HostArea Area;
        }

        sealed class AirbrakeHost
        {
            public Airbrake Brake;
            public HC74AirbrakeLogic.Entry Entry;
        }

        readonly HC74GroundSpoilersLogic.Settings settings;
        HC74GroundSpoilersLogic.State state;
        Host[] hosts = Array.Empty<Host>();
        AirbrakeHost[] airbrakes = Array.Empty<AirbrakeHost>();
        bool setupDone;

        public HC74GroundSpoilers(HC74AircraftController owner) : base(owner, "GroundSpoilers")
        {
            EnsureSwitch();
            settings = HC74GroundSpoilersLogic.Settings.From(owner.Config);
        }

        public HC74GroundSpoilersLogic.Settings Settings => settings;
        /// <summary>Frozen API: lift dump deployed this step.</summary>
        public bool Deployed => state.Deployed;
        public int HostCount => hosts.Length;
        public int AirbrakeCount => airbrakes.Length;

        public override bool Enabled => owner.Mode == HC74SimMode.Local || owner.Mode == HC74SimMode.Remote;

        void Setup()
        {
            setupDone = true;
            var map = HC74HighLiftNative.ByAeroPart(Aircraft);
            var list = new List<Host>();
            foreach (var name in settings.Hosts)
            {
                var part = owner.Parts.FindAero(name);
                if (part == null) { HC74Log.WarnOnce("spoilers:missing:" + name, $"ground spoiler host '{name}' not found; it keeps its wing area."); continue; }
                map.TryGetValue(part, out var hld);
                list.Add(new Host { Name = name, Part = part, Device = hld });
            }
            hosts = list.ToArray();

            // Complex physics reparents UnitParts to scene roots (HC74PartMap), so walk partLookup first and fall back to root children.
            var abList = new List<AirbrakeHost>();
            var abSeen = new HashSet<Airbrake>();
            if (Aircraft != null)
            {
                var lookup = Aircraft.partLookup;
                if (lookup != null)
                {
                    foreach (var p in lookup)
                    {
                        if (p == null || p.parentUnit != Aircraft) continue;
                        foreach (var ab in p.GetComponentsInChildren<Airbrake>(true))
                            if (ab != null && abSeen.Add(ab)) abList.Add(new AirbrakeHost { Brake = ab });
                    }
                }
                foreach (var ab in Aircraft.GetComponentsInChildren<Airbrake>(true))
                    if (ab != null && abSeen.Add(ab)) abList.Add(new AirbrakeHost { Brake = ab });
            }
            airbrakes = abList.ToArray();
            if (airbrakes.Length == 0)
                HC74Log.WarnOnce("airbrake:none", $"no Airbrake components found on {owner.DisplayName}; airbrake boost inactive.");
            else
                HC74Log.Verbose($"airbrake boost bound {airbrakes.Length} Airbrake component(s) on {owner.DisplayName}.");
        }

        void StepAirbrakes(bool apply)
        {
            if (AirbrakeDragAmount == null) return;
            for (int i = 0; i < airbrakes.Length; i++)
            {
                var ah = airbrakes[i];
                if (ah.Brake == null) continue;
                ref float drag = ref AirbrakeDragAmount(ah.Brake);
                float? write = HC74AirbrakeLogic.Step(ref ah.Entry, drag, apply);
                if (write.HasValue) drag = write.Value;
            }
        }

        protected internal override void OnModeChanged(HC74SimMode previous, HC74SimMode current)
        {
            if (current != HC74SimMode.Local) RestoreNative();
        }

        protected override void FixedStep(float dt)
        {
            if (!setupDone) Setup();
            var a = Aircraft;
            if (a == null) return;
            var inputs = a.GetInputs();
            var input = new HC74GroundSpoilersLogic.Inputs
            {
                FeatureOn = HC74Plugin.On(Switch),
                GearDown = a.gearDeployed,
                WeightOnWheels = owner.Propulsion != null && owner.Propulsion.WeightOnWheels,
                Throttle = inputs != null ? inputs.throttle : 0f,
                Speed = a.speed,
            };
            bool deployed = HC74GroundSpoilersLogic.Step(settings, input, ref state, dt);
            if (owner.Mode != HC74SimMode.Local) return;
            StepAirbrakes(HC74Plugin.On(AirbrakeBoostSwitch));
            for (int i = 0; i < hosts.Length; i++)
            {
                var h = hosts[i];
                if (h.Part == null || h.Part.IsDetached()) continue;
                float current = h.Part.GetWingArea();
                float? write = HC74GroundSpoilersLogic.AreaStep(ref h.Area, current, deployed, settings.LiftDumpFraction, HC74HighLiftNative.NativeArea(h.Device));
                if (write.HasValue) h.Part.SetWingArea(write.Value);
            }
        }

        protected override void RestoreNative()
        {
            state = default;
            StepAirbrakes(false);
            for (int i = 0; i < hosts.Length; i++)
            {
                var h = hosts[i];
                if (h.Part == null) continue;
                float? write = HC74GroundSpoilersLogic.AreaStep(ref h.Area, h.Part.GetWingArea(), false, settings.LiftDumpFraction, HC74HighLiftNative.NativeArea(h.Device));
                if (write.HasValue) h.Part.SetWingArea(write.Value);
            }
        }
    }
}
