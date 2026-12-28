// PB-264 auto-feather, pure decision (runtime AutoFeather; r6 RT). No UnityEngine / game types in this file: it is compiled into
// PB264.Runtime AND into the offline unit test (tools/runtime-logic-test, `dotnet run`), so the test exercises the exact code the
// plugin runs. The Unity side (native reads, pitch-limit writes, ramps) is PB264Propulsion.FeatherStep.
//
// Native chain (Assembly-CSharp 0.34.6 via game_api): TurbineEngine.Update runs the engine while aircraft.Ignition && operable &&
// hasFuel && airDensity > 0.2 (TurbineEngine.cs:273). operable goes false for good in the private KillEngine (callers: OnDamage at
// condition <= 0 or a detached critical part, OnDetach of a critical part (core / nacelle), Update below the datum); hasFuel follows
// Aircraft.UseFuel. The prop stays operable after any of these: it keeps requesting power from its Transmission, which sends 0, so
// ConstantSpeedProp.featherMode = !operable_prop && featherIfPowerLost stays false and the governor windmills the blades at fine pitch
// (featherIfPowerLost only acts on a prop that is itself inoperable, and AutoPropPitch skips an inoperable prop: natively dead code).
//
// r6: the pass-1 engine-out run never cut an engine (its harness picked the outer-left ConstantSpeedProp out of
// Aircraft.engineStates, which has no KillEngine: "unsupported ConstantSpeedProp"), so the feather gate there was not evidence
// against this rule. The rule itself is unchanged; r6 adds the loss reason (telemetry) and treats a TurbineEngine that was bound at
// setup and is gone since (destroyed component) as a power loss instead of handing the prop back to native windmilling.
namespace PB264Runtime
{
    /// <summary>Why an engine gives no power (first match in this order); None while it runs.</summary>
    public enum PB264PowerLoss
    {
        None = 0,
        /// <summary>No TurbineEngine was bound at setup (bundle mismatch): the runtime cannot judge, the prop stays native.</summary>
        Unbound = 1,
        /// <summary>The TurbineEngine bound at setup has been destroyed since.</summary>
        TurbineLost = 2,
        /// <summary>Aircraft.Ignition off (the engine switch; all four engines).</summary>
        IgnitionOff = 3,
        /// <summary>TurbineEngine.operable false: KillEngine ran (damage, a detached core / nacelle, under the datum). Permanent.</summary>
        EngineDead = 4,
        /// <summary>TurbineEngine.hasFuel false (fuel starvation; recovers on refuel).</summary>
        NoFuel = 5,
        /// <summary>Air density at or below the native 0.2 floor.</summary>
        ThinAir = 6,
    }

    public static class PB264FeatherLogic
    {
        /// <summary>Power-loss reason in the native running condition's terms.</summary>
        public static PB264PowerLoss Classify(bool turbineBound, bool turbinePresent, bool ignition, bool engineOperable, bool hasFuel,
            float airDensity, float minAirDensity)
        {
            if (!turbineBound) return PB264PowerLoss.Unbound;
            if (!turbinePresent) return PB264PowerLoss.TurbineLost;
            if (!ignition) return PB264PowerLoss.IgnitionOff;
            if (!engineOperable) return PB264PowerLoss.EngineDead;
            if (!hasFuel) return PB264PowerLoss.NoFuel;
            if (!(airDensity > minAirDensity)) return PB264PowerLoss.ThinAir;
            return PB264PowerLoss.None;
        }

        /// <summary>True while the runtime should hold the prop feathered: switch on, a power loss the runtime can judge (not
        /// Unbound) lasting at least <paramref name="delay"/> s, and a prop that is still operable (an inoperable prop freezes its own
        /// pitch natively and is left alone).</summary>
        public static bool WantFeather(bool switchOn, PB264PowerLoss loss, float stoppedSeconds, float delay, bool propOperable)
            => switchOn && loss != PB264PowerLoss.None && loss != PB264PowerLoss.Unbound && stoppedSeconds >= delay && propOperable;

        /// <summary>Stopped-time accumulator: reset while the engine runs (or cannot be judged), else grows by dt.</summary>
        public static float StoppedSeconds(float previous, PB264PowerLoss loss, float dt)
            => loss == PB264PowerLoss.None || loss == PB264PowerLoss.Unbound ? 0f : previous + (dt > 0f ? dt : 0f);

        /// <summary>Blade pitch counted as feathered (deg): within <paramref name="tolerance"/> of the feather pitch.</summary>
        public static bool IsFeathered(float propPitch, float featherPitch, float tolerance) => propPitch >= featherPitch - tolerance;
    }
}
