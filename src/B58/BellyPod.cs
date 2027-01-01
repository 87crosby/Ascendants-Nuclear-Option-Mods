// The belly pod of the B-58M: drawn only while a pod load hangs on the aircraft, two long doors, two arms, and the release of the Q-6.
// Everything that makes the drone real stays with the game (MountedUnit): mass and drag, the network launch, the spawn on the side of the carrier.
//   * WeaponStation.LaunchMount counts the weapon as used whether or not it left, and the rail does not wait for a door. So the press is held here, before that
//     call, on the peer that flies the aircraft (Aircraft.LocalSim: the player's machine, the server for the AI, near and far from the camera). Peers and the
//     server of a remote player see the launch itself and open the doors quickly during the rail delay.
//   * The rail runs in world axes of the hardpoint, straight down past the open doors; the drone is tilted nose down on the way.
using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace B58
{
    public sealed class BellyPod : MonoBehaviour
    {
        // Release window, also checked by Source/QA/pod_release.py.
        internal const float LowestM = 60f, Slowest = 130f, Fastest = 340f, LeastG = .2f, MostG = 2f, MostBank = 50f, MostPitch = 35f;
        const float WaitS = 8f, KeepOpenS = 1f, AfterS = 2.2f, ArmTravel = .5f;
        internal const float TiltDegrees = 3f;                 // nose down at the end of the rail
        const int StationIndex = 8;                            // HardpointIndex of the pod; the wing pylons and bays use lower ones
        const float AiReach = 60000f, AiNearest = 8000f, AiRetryS = 3f;
        const float EaseMs = 25f, EaseS = 60f, PauseS = 180f;          // computer pilots: from 315 m/s up they ease off, in a fight for one minute in three
        float wantedFrom = -PauseS, wantedUntil;

        public Aircraft aircraft;
        public GameObject pod, hull;
        public PodDoor[] doors;
        public Transform[] arms;
        public float[] armDegrees;

        PodRack rack;
        WeaponStation held;
        Unit target;
        float until, nextLook;
        bool launching;
        string said;
        float saidAt;

        // ---- set up on the inactive prefab ------------------------------------------------------------------------------------------------------------

        /// <summary>Draw the pod under the hub and hang the doors. Call after the art and the damage look of the aircraft are in place. False = no pod.</summary>
        internal static bool Install(Aircraft a, UnitPart hub)
        {
            GameObject made = null;
            try
            {
                var rig = new NodeSet(a.transform, PodRig.Rows, name => hub.transform);
                var node = rig.Node("B58_Pod");
                made = node.parent.gameObject;
                rig.Complete();
                DroneModel.Prepare(null, a.gameObject);
                var skin = DroneModel.AttachPod(a.transform, rig);
                var look = Fields.Get<DamageMaterial>(hub, "damageMaterial");
                look?.renderers.AddRange(skin);
                var b = a.gameObject.AddComponent<BellyPod>();
                b.aircraft = a; b.pod = made;
                var voice = node.gameObject.AddComponent<AudioSource>();
                voice.playOnAwake = false; voice.spatialBlend = 1f; voice.dopplerLevel = 0f; voice.minDistance = 8f; voice.maxDistance = 150f; voice.volume = .7f; voice.pitch = .6f;
                b.doors = new PodDoor[2];
                for (int i = 0; i < 2; i++)
                {
                    string name = "B58_PodDoor_" + (i == 0 ? "L" : "R");
                    var d = b.doors[i] = rig.Node(name).gameObject.AddComponent<PodDoor>();
                    d.Setup(a, rig.Row(name).full, i == 0 ? voice : null);
                }
                b.arms = new[] { rig.Node("B58_PodArm_F"), rig.Node("B58_PodArm_R") };
                b.armDegrees = new[] { rig.Row("B58_PodArm_F").full, rig.Row("B58_PodArm_R").full };
                made.SetActive(false);
                return true;
            }
            catch (Exception ex)
            {
                if (made) Object.DestroyImmediate(made);
                Log.Error("the belly pod could not be made", ex);
                return false;
            }
        }

        /// <summary>Hardpoint set "Belly pod" with all loads that exist now. Null without pod or drone. The caller fills the precluding sets of both sides.</summary>
        internal static HardpointSet Set(Aircraft a, UnitPart hub)
        {
            var b = a.GetComponent<BellyPod>();
            var loads = DroneSets.PodMounts();
            if (!b || !DroneUnit.Ready || loads.Count == 0) return null;
            var options = AccessTools.Field(typeof(Hardpoint), "pylonOptions") ?? throw new MissingFieldException("Hardpoint", "pylonOptions");
            // A mount hangs spawnOffset.y under the place of the drone.
            var t = new GameObject("B58_Station_Pod") { layer = hub.gameObject.layer }.transform;
            t.SetParent(hub.transform, false);
            t.SetPositionAndRotation(a.transform.TransformPoint(PodRig.Hardpoint + Vector3.down * DroneUnit.Definition.spawnOffset.y), a.transform.rotation);
            var h = new Hardpoint { part = hub, transform = t, HardpointIndex = StationIndex, bayDoors = Array.ConvertAll(b.doors, d => (BayDoor)d), doorOpenDuration = AfterS,
                BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
            options.SetValue(h, Array.CreateInstance(options.FieldType.GetElementType(), 0));
            b.hull = DroneModel.PodHull(a.transform, t, hub);
            b.hull.SetActive(false);
            loads.Insert(0, null);
            return new HardpointSet { name = "Belly pod", SymmetryName = "Belly pod", hardpoints = new List<Hardpoint> { h }, weaponOptions = loads, precludingHardpointSets = new List<byte>() };
        }

        internal static void Patches(Harmony h)
        {
            HarmonyMethod Patch(string name) => new HarmonyMethod(typeof(BellyPod), name);
            h.Patch(AccessTools.Method(typeof(WeaponStation), nameof(WeaponStation.LaunchMount)) ?? throw new MissingMethodException("WeaponStation", "LaunchMount"), prefix: Patch(nameof(Press)));
            h.Patch(AccessTools.Method(typeof(MountedUnit), nameof(MountedUnit.AttachToHardpoint)), postfix: Patch(nameof(Attached)));
            h.Patch(AccessTools.Method(typeof(AIPilotCombatModes), "AssessHQTargets") ?? throw new MissingMethodException("AIPilotCombatModes", "AssessHQTargets"),
                prefix: Patch(nameof(BeforeSearch)), finalizer: Patch(nameof(AfterSearch)));
            h.Patch(AccessTools.DeclaredMethod(typeof(AIPilotTransportState), "FixedUpdateState") ?? throw new MissingMethodException("AIPilotTransportState", "FixedUpdateState"), postfix: Patch(nameof(EaseOff)));
            h.Patch(AccessTools.DeclaredMethod(typeof(AIPilotCombatModes), "FixedUpdateState") ?? throw new MissingMethodException("AIPilotCombatModes", "FixedUpdateState"), postfix: Patch(nameof(EaseOff)));
            h.Patch(AccessTools.DeclaredMethod(typeof(AIPilotLandingState), "FixedUpdateState") ?? throw new MissingMethodException("AIPilotLandingState", "FixedUpdateState"), postfix: Patch(nameof(EaseOff)));
            if (HomeLeg == null) throw new MissingFieldException("AIPilotLandingState", "landingMode");
        }

        // ---- the load ---------------------------------------------------------------------------------------------------------------------------------

        internal void Load(PodRack r) { rack = r; Draw(true); }
        void Draw(bool on) { if (pod) pod.SetActive(on); if (hull) hull.SetActive(on); }
        internal void Unload(PodRack r)
        {
            if (rack != r) return;
            rack = null; held = null;
            Draw(false);
        }
        internal bool Seen => doors[0] && doors[0].Opening > 0f;
        bool Clear => doors[0] && doors[1] && doors[0].IsOpen() && doors[1].IsOpen();

        /// <summary>The game copies the renderers of the unit prefab into the mount, with legs and spread wings. Ours brings its own picture.</summary>
        static void Attached(MountedUnit __instance)
        {
            if (!DroneUnit.Ready || __instance.definition != DroneUnit.Definition) return;
            foreach (Transform t in __instance.transform)
                if (t.name != DroneModel.Stowed && t.GetComponent<MeshRenderer>()) Object.Destroy(t.gameObject);
        }

        // ---- the press --------------------------------------------------------------------------------------------------------------------------------

        static bool Press(WeaponStation __instance, Unit owner, Unit target)
        {
            if (!DroneUnit.Ready || !DroneSets.IsPod(__instance.WeaponInfo) || !owner || !owner.LocalSim) return true;
            var b = owner.GetComponent<BellyPod>();
            if (!b || b.launching) return true;
            b.Hold(__instance, target);
            return false;
        }

        /// <summary>Takes a press. It ends in FixedUpdate: with the launch, or with a message and everything as before, so that the next press works.</summary>
        void Hold(WeaponStation station, Unit at)
        {
            if (held != null) { Say(Opening); return; }          // pressed again, or the button held down: the first press still counts
            if (station.Ammo <= 0) return;                       // gone; the game shows the empty station
            string no = Hanging ? Refusal() : Lost;
            if (no != null) { Say(no); return; }
            held = station; target = at; until = Time.timeSinceLevelLoad + WaitS;
            Say(Opening);
        }
        const string Opening = "Q-6: pod doors opening", Lost = "Q-6: the pod can not release the drone";
        bool Hanging => rack && rack.unit && rack.unit.IsAttached();

        /// <summary>Why the drone may not leave now; null = it may, once the doors are open.</summary>
        string Refusal()
        {
            var a = aircraft;
            if (a.gearDeployed || a.radarAlt < LowestM) return "Q-6: too low for a release";
            if (a.speed > Fastest) return "Q-6: too fast for a release";
            if (a.speed < Slowest) return "Q-6: too slow for a release";
            var up = a.transform.up;
            if (up.y < Mathf.Cos(MostBank * Mathf.Deg2Rad) || Mathf.Abs(a.transform.forward.y) > Mathf.Sin(MostPitch * Mathf.Deg2Rad)) return "Q-6: level the wings for a release";
            return null;
        }
        /// <summary>Load along the lift axis, 1 in level flight. Aircraft.gForce is the bare change of speed without gravity and stands near 0 there.</summary>
        float LoadFactor => Vector3.Dot(aircraft.accel + Vector3.up, aircraft.transform.up);
        bool Steady { get { float g = LoadFactor; return g > LeastG && g < MostG; } }

        void Say(string text)
        {
            if (!GameManager.IsLocalAircraft(aircraft) || ReferenceEquals(text, said) && Time.timeSinceLevelLoad < saidAt + 1f) return;      // a held button asks on every step
            said = text; saidAt = Time.timeSinceLevelLoad;
            SceneSingleton<AircraftActionsReport>.i.ReportText(text, 3f);
        }

        void FixedUpdate()
        {
            if (!rack) return;
            if (held == null)
            {
                if (aircraft.LocalSim && !aircraft.Player && Time.timeSinceLevelLoad > nextLook) { nextLook = Time.timeSinceLevelLoad + 1f; Look(); }
                return;
            }
            foreach (var d in doors) if (d) d.OpenDoor(KeepOpenS);
            string no = Hanging ? Refusal() : Lost;
            bool ready = Clear && Steady;
            if (no == null && !ready && Time.timeSinceLevelLoad < until) return;
            var station = held; var at = target;
            held = null; target = null;
            if (no == null && !ready) no = Clear ? "Q-6: release broken off, hold her steady" : "Q-6: release broken off, the pod doors are not open";
            if (no != null) { Say(no); nextLook = Time.timeSinceLevelLoad + AiRetryS; return; }
            launching = true;
            try { station.LaunchMount(aircraft, at, aircraft.GlobalPosition() + aircraft.transform.forward * 50000f); }     // as WeaponManager.Fire does it
            finally { launching = false; }
        }

        void LateUpdate()
        {
            if (!rack || !pod.activeSelf) return;
            // The arms let go as the drone starts to fall and stay up over the empty place.
            float k = Mathf.Clamp01(rack.Fallen / ArmTravel);
            for (int i = 0; i < arms.Length; i++) if (arms[i]) arms[i].localRotation = Quaternion.Euler(armDegrees[i] * k, 0f, 0f);
        }

        // ---- computer pilots --------------------------------------------------------------------------------------------------------------------------

        static readonly System.Reflection.FieldInfo HomeLeg = AccessTools.Field(typeof(AIPilotLandingState), "landingMode");

        /// <summary>
        /// Once a second, near and far from the camera: the drone goes to the nearest known enemy it can fight, 8 to 60 km away, in a fight, on the way to an objective
        /// and on the way home until the turn to the runway. Without weapons against the ground an objective of the mission within 60 km is enough too: the drone
        /// finds its own way there. Nothing in reach: nothing happens, and the bomber lands with it.
        /// </summary>
        void Look()
        {
            var state = aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] ? aircraft.pilots[0].currentState : null;
            bool home = state is AIPilotLandingState && Convert.ToInt32(HomeLeg.GetValue(state)) == 0;          // Joining_Pattern
            if (!home && !(state is AIPilotCombatModes) && !(state is AIPilotTransportState)) return;
            var hq = aircraft.NetworkHQ;
            var station = Station(aircraft);
            if (hq == null || station == null || station.Ammo <= 0 || station.SafetyIsOn(aircraft)) return;
            var here = aircraft.GlobalPosition();
            bool air = DroneSets.AgainstAircraft(station.WeaponInfo);
            Unit best = null; float least = AiReach;
            foreach (var known in hq.trackingDatabase)
            {
                float far = FastMath.Distance(known.Value.lastKnownPosition, here);
                if (far >= least || far <= AiNearest) continue;
                if (!UnitRegistry.TryGetUnit(known.Key, out Unit unit) || !unit || unit.disabled || unit is Missile || !unit.definition || unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;
                if (air ? unit.definition.typeIdentity.air <= 0f || unit.radarAlt < 10f : unit.definition.typeIdentity.surface <= 0f) continue;
                best = unit; least = far;
            }
            // The transport state brings the drone to within 20 km of the objective by itself; a bomber with an air target fights that first.
            if (!best && !(home && MissionPosition.TryGetClosestObjectivePosition(aircraft, out var goal) && goal.Distance < AiReach)) return;
            float now = Time.timeSinceLevelLoad;
            if (now > wantedFrom + PauseS) wantedFrom = now;
            wantedUntil = now + 2f;
            if (Refusal() == null) Hold(station, best);
        }
        /// <summary>
        /// All three states can hold the bomber above the release speed. With a drone to let go it eases off: all the way to the objective in the transport state,
        /// for a minute at a time in a fight, on the way home as long as Look has something in reach. Runs after the state has set its throttle.
        /// </summary>
        static void EaseOff(PilotBaseState __instance, Aircraft ___aircraft)
        {
            if (!DroneUnit.Ready || !___aircraft || ___aircraft.definition != Plugin.Definition || !___aircraft.LocalSim || ___aircraft.speed < Fastest - EaseMs) return;
            var b = ___aircraft.GetComponent<BellyPod>();
            if (!b || !b.rack || !(Station(___aircraft)?.Ammo > 0)) return;
            float now = Time.timeSinceLevelLoad;
            if (!(__instance is AIPilotTransportState) && b.held == null && (now > b.wantedUntil || __instance is AIPilotCombatModes && now > b.wantedFrom + EaseS)) return;
            if (___aircraft.GetMissileWarningSystem()?.IsWarning() ?? false) return;          // it runs from a missile first
            var inputs = ___aircraft.GetInputs();
            inputs.throttle = Mathf.Min(inputs.throttle, Mathf.Clamp01(.5f - (___aircraft.speed - (Fastest - EaseMs)) * .05f));
        }
        static WeaponStation Station(Aircraft a)
        {
            foreach (var s in a.weaponStations) if (DroneSets.IsPod(s.WeaponInfo)) return s;
            return null;
        }

        /// <summary>
        /// A computer pilot with a drone on board turns transport pilot: it flies to the next objective at 500 m, or lands when there is none, and never uses its
        /// other weapons. While our bomber still has those, the search for targets must not see the pod. With the pod alone the way of the game stays: fly to the
        /// objective, let go within 20 km. A bomber that carries only air-to-air missiles beside the pod goes that way as soon as its search finds no aircraft.
        /// </summary>
        static void BeforeSearch(Aircraft ___aircraft, out (WeaponStation station, int at) __state)
        {
            __state = (null, -1);
            if (!DroneUnit.Ready || !___aircraft || ___aircraft.definition != Plugin.Definition || !___aircraft.LocalSim) return;
            var pod = Station(___aircraft);
            if (pod == null) return;
            if (!Armed(___aircraft, pod, false) && pod.Ammo > 0 && MissionPosition.TryGetClosestObjectivePosition(___aircraft, out _)) return;
            __state = (pod, ___aircraft.weaponStations.IndexOf(pod));
            ___aircraft.weaponStations.RemoveAt(__state.at);
        }
        static void AfterSearch(AIPilotCombatModes __instance, Aircraft ___aircraft, Pilot ___pilot, Unit ___currentTarget, (WeaponStation station, int at) __state)
        {
            var pod = __state.station;
            if (pod == null) return;
            ___aircraft.weaponStations.Insert(__state.at, pod);
            if (___currentTarget || pod.Ammo <= 0 || !___pilot || ___pilot.currentState != __instance || Armed(___aircraft, pod, true)
                || !MissionPosition.TryGetClosestObjectivePosition(___aircraft, out _)) return;
            if (___pilot.AITransportState == null) ___pilot.AITransportState = new AIPilotTransportState(___aircraft);
            ___pilot.SwitchState(___pilot.AITransportState);                // as AssessHQTargets does it
        }
        /// <summary>Weapons left beside the pod: any at all, or only those against targets on the ground.</summary>
        static bool Armed(Aircraft a, WeaponStation pod, bool ground)
        {
            foreach (var s in a.weaponStations)
                if (s != pod && s.Ammo > 0 && s.WeaponInfo && !s.WeaponInfo.jammer && (!ground || s.WeaponInfo.effectiveness.antiSurface > 0f || s.WeaponInfo.effectiveness.antiRadar > 0f)) return true;
            return false;
        }
    }

    /// <summary>One leaf of the pod. Slow on the machine that flies the bomber, where the release waits for it; quick where only the launch is seen.</summary>
    public sealed class PodDoor : BayDoor
    {
        const float OpenS = 2.2f, QuickS = .45f, CloseS = 2.8f;
        public Aircraft aircraft;
        internal float Opening => openAmount;

        internal void Setup(Aircraft a, float degrees, AudioSource voice)
        {
            aircraft = a; hingeAngle = degrees; openSpeed = 1f / OpenS; closeSpeed = 1f / CloseS; doorAudioSource = voice;
            if (!voice) return;
            foreach (var d in DroneUnit.Definition ? DroneUnit.Definition.unitPrefab.GetComponentsInChildren<BayDoor>(true) : Array.Empty<BayDoor>())
            {
                var clip = Fields.Get<AudioClip>(d, "openStartSound");
                if (clip) { openStartSound = clip; closeStartSound = Fields.Get<AudioClip>(d, "closeStartSound"); break; }
            }
        }
        protected override void Awake()
        {
            base.Awake();
            if (doorAudioSource && SoundManager.i) doorAudioSource.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        }
        public override bool IsOpen() => openAmount > .985f;
        public override void SetOpenInstant(bool open) { openAmount = openAmountPrev = open ? 1f : 0f; Pose(); }
        protected override void FixedUpdate()
        {
            openTimer -= Time.fixedDeltaTime;
            bool open = openTimer > 0f;
            float speed = open ? aircraft && aircraft.LocalSim ? openSpeed : 1f / QuickS : -closeSpeed;
            openAmount = Mathf.Clamp01(openAmount + speed * Time.fixedDeltaTime);
            if (doorAudioSource && openAmount != openAmountPrev)
            {
                var clip = open ? openStartSound : closeStartSound;
                if (clip && doorAudioSource.clip != clip) { doorAudioSource.Stop(); doorAudioSource.clip = clip; doorAudioSource.Play(); }
            }
            if (openAmount == openAmountPrev) { if (openAmount <= 0f && !open) enabled = false; return; }
            openAmountPrev = openAmount;
            Pose();
        }
        void Pose() => transform.localRotation = Quaternion.Euler(0f, 0f, hingeAngle * openAmount * openAmount * (3f - 2f * openAmount));
    }

    /// <summary>Shots and fire that meet the shell of the pod go to the hub it hangs on. Blast and shock reach the hub by its own hull.</summary>
    public sealed class PodHull : MonoBehaviour, IDamageable
    {
        public UnitPart hub;
        public void TakeDamage(float pierceDamage, float blastDamage, float amountAffected, float fireDamage, float impactDamage, PersistentID dealerID) =>
            hub.TakeDamage(pierceDamage, 0f, amountAffected, fireDamage, impactDamage, dealerID);
        public void ApplyDamage(float pierceDamage, float blastDamage, float fireDamage, float impactDamage) { }
        public void TakeShockwave(Vector3 origin, float overpressure, float blastPower) { }
        public void Break(Vector3 velocity, Vector3 relativePos) { }
        public ArmorProperties GetArmorProperties() => hub.GetArmorProperties();
        public Unit GetUnit() => hub.parentUnit;
        public float GetMass() => hub.GetMass();
        public Transform GetTransform() => hub.transform;
    }

    /// <summary>On the mount itself: tells the pod that it is loaded, shows the hanging drone while the doors are open, tilts it on the way down.</summary>
    public sealed class PodRack : MonoBehaviour
    {
        public MountedUnit unit;
        public GameObject drawn;
        BellyPod pod;
        float height;
        /// <summary>Metres below the hanging place; the drone is gone = the whole rail.</summary>
        internal float Fallen => gameObject.activeSelf ? height - transform.localPosition.y : DroneSets.RailLength;

        void Awake()
        {
            height = transform.localPosition.y;
            pod = GetComponentInParent<BellyPod>(true);
            if (pod) pod.Load(this);
        }
        void OnDestroy() { if (pod) pod.Unload(this); }
        void Update()
        {
            bool show = !pod || pod.Seen;
            if (drawn.activeSelf != show) drawn.SetActive(show);
            if (!show) return;
            float k = Mathf.Clamp01(Fallen / DroneSets.RailLength);
            transform.localRotation = Quaternion.Euler(BellyPod.TiltDegrees * k * k * (3f - 2f * k), 0f, 0f);
        }
    }
}
