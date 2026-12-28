// Local propeller governor for B-36M. Each pusher registers with the game's
// engine list and puts its own force into its own AeroPart. A detached nacelle
// neither drives the parent nor silently disables a jet pod.
using System;
using UnityEngine;

namespace B36M
{
    public sealed class PropDrive : MonoBehaviour, IEngine, IThrustSource
    {
        internal const float ShaftPower = 4500000f, Efficiency = .83f, StaticEfficiency = .54f, Radius = 2.895f;
        internal const float MaxRpm = 710f;
        public UnitPart owner;
        public int handedness;
        public event Action OnEngineDisable;
        public event Action OnEngineDamage;
        Aircraft aircraft;
        ControlInputs controls;
        float rpm, power, thrust, fuelDebit;
        bool fueled, running;
        float nextFuel;

        public float GetThrust() => thrust;
        public float GetMaxThrust() => DiskThrust(0f, 1.225f, ShaftPower);
        public float GetRPM() => rpm * MaxRpm;
        public float GetRPMRatio() => rpm;
        // Aircraft.SetCockpitRenderers notifies the IEngine sound list separately
        // from engineStates. PropAudio binds this drive to both camera modes.
        internal bool InteriorAudio { get; private set; }
        internal bool Powered => running;
        internal float AudioLoad => running ? Mathf.Min(power, rpm * rpm * rpm) * Flight.Health(owner) : 0f;
        public void SetInteriorSounds(bool interior) => InteriorAudio = interior;
        public void SetCockpitSounds(bool useInteriorSound) => InteriorAudio = useInteriorSound;     // the name in 0.35

        void Awake()
        {
            aircraft = (Aircraft)owner.parentUnit;
            controls = aircraft.GetInputs();
            aircraft.engineStates.Add(this);
            aircraft.onInitialize += Initialize;
            owner.onApplyDamage += Damaged;
            owner.OnDetach += Detached;
        }

        void Initialize()
        {
            fueled = aircraft.GetFuelQuantity() > 0f;
            if (aircraft.radarAlt > aircraft.definition.spawnOffset.y + 1f)
            {
                rpm = 1f;
                power = Mathf.Clamp01(controls.throttle);
            }
        }

        void Damaged(UnitPart.OnApplyDamage hit) => OnEngineDamage?.Invoke();
        void Detached(UnitPart part)
        {
            thrust = 0f;
            if (running) OnEngineDisable?.Invoke();
            running = false;
        }

        void OnDestroy()
        {
            if (aircraft)
            {
                aircraft.onInitialize -= Initialize;
                aircraft.engineStates.Remove(this);
            }
            if (owner)
            {
                owner.onApplyDamage -= Damaged;
                owner.OnDetach -= Detached;
            }
        }

        // Actuator disk approximation. Solve u²(u-v)=P/(2 rho A), where u
        // is the axial flow through the disk. This has finite static thrust
        // and approaches available propulsive power / airspeed in cruise.
        internal static float DiskThrust(float v, float rho, float watts)
        {
            if (watts <= 0f || rho <= 0f) return 0f;
            v = Mathf.Max(0f, v);
            float useful = watts * Mathf.Lerp(StaticEfficiency, Efficiency, v / 80f);
            float c = useful / (2f * rho * Mathf.PI * Radius * Radius);
            float u = v + Mathf.Pow(c, 1f / 3f);
            for (int i = 0; i < 5; ++i)
                u -= (u * u * (u - v) - c) / (u * (3f * u - 2f * v));
            return useful / u;
        }

        void FixedUpdate()
        {
            if (!aircraft || !owner) { thrust = 0f; enabled = false; return; }
            float dt = Time.fixedDeltaTime;
            float health = Flight.Health(owner);
            if (aircraft.LocalSim && Time.time >= nextFuel && health > 0f)
            {
                fueled = aircraft.UseFuel(fuelDebit);
                fuelDebit = 0f;
                nextFuel = Time.time + 1f;
            }
            bool live = health > 0f && aircraft.Ignition && aircraft.airDensity > .12f &&
                        (aircraft.LocalSim ? fueled : aircraft.GetFuelQuantity() > 0f);
            if (running && !live && health <= 0f) OnEngineDisable?.Invoke();
            running = live;
            float command = live ? Mathf.Clamp01(controls.throttle) : 0f;
            float target = live ? Mathf.Lerp(.36f, 1f, Mathf.Clamp01(command * 1.3f)) : 0f;
            rpm = Mathf.MoveTowards(rpm, target * (.65f + .35f * health), dt * (live ? .32f : .21f));
            power = Mathf.MoveTowards(power, command, dt * .44f);
            thrust = 0f;
            if (!live || !owner.rb) return;

            float load = Mathf.Min(power, rpm * rpm * rpm) * health;
            float density = aircraft.airDensity;
            float watts = ShaftPower * load * Mathf.Min(1f, density / .92f);
            var axis = transform.forward;
            var hub = transform.position;
            float airspeed = Vector3.Dot(owner.rb.GetPointVelocity(hub), axis);
            thrust = DiskThrust(airspeed, density, watts);
            if (!aircraft.LocalSim) return;
            fuelDebit += dt * (.026f + watts * 6.6e-8f);
            owner.rb.AddForceAtPosition(axis * thrust, hub);
            // Counter-rotating banks cancel at equal output. A large imbalance
            // also produces a rolling moment independent of offset thrust.
            float omega = Mathf.Max(rpm, .3f) * (MaxRpm * 2f * Mathf.PI / 60f);
            owner.rb.AddTorque(axis * (handedness * watts / omega));
        }
    }
}
