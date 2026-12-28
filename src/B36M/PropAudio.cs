using System;
using System.Linq;
using UnityEngine;

namespace B36M
{
    // Installed once on the private inactive prefab. Only clip and mixer
    // references come from the stock aircraft. Never instantiate its systems.
    [DisallowMultipleComponent]
    public sealed class PropAudio : MonoBehaviour
    {
        [SerializeField] PropDrive[] drives;
        [SerializeField] AudioSource[] blades, cores;
        [SerializeField] AudioSource starter;
        [SerializeField] AudioClip exterior, interior;
        Aircraft aircraft;
        bool initialized, active, starting, cold;
        float startAge;

        internal static void Install(Encyclopedia catalog, Aircraft a)
        {
            if (a.GetComponent<PropAudio>()) return;
            // VL-49 has separate in-cabin and exterior prop recordings. COIN
            // carries the same native signal path if the heavy is unavailable.
            foreach (var key in new[] { "QuadVTOL1", "COIN" })
            {
                var donor = catalog.aircraft.FirstOrDefault(x => x && x.jsonKey == key && x.unitPrefab);
                if (!donor) continue;
                var prop = donor.unitPrefab.GetComponentInChildren<ConstantSpeedProp>(true);
                var turbine = donor.unitPrefab.GetComponentInChildren<TurbineEngine>(true);
                if (!prop || !turbine) continue;
                var source = Fields.Get<AudioSource>(prop, "propAudio");
                var outside = Fields.Get<AudioClip>(prop, "exteriorSound");
                var inside = Fields.Get<AudioClip>(prop, "interiorSound");
                var motor = turbine.GetComponent<AudioSource>();
                var start = Fields.Get<AudioSource>(turbine, "startupAudio");
                if (!source || !outside || !inside || !motor || !motor.clip) continue;

                var drives = a.GetComponentsInChildren<PropDrive>(true)
                    .OrderBy(d => d.handedness).ThenBy(d => d.name, StringComparer.Ordinal).ToArray();
                if (drives.Length != 6 || drives[2].handedness != -1 || drives[3].handedness != 1)
                    throw new InvalidOperationException("Expected three B-36M pushers per side");
                var rig = a.gameObject.AddComponent<PropAudio>();
                rig.exterior = outside;
                rig.interior = inside;
                rig.drives = drives;
                rig.blades = new AudioSource[rig.drives.Length];
                for (int i = 0; i < rig.drives.Length; ++i)
                {
                    var drive = rig.drives[i];
                    rig.blades[i] = Emitter(a, drive.transform, source, outside,
                        "B36M_PropAudio_" + drive.owner.name, true);
                }
                // One quieter turbine bed per side. Its level follows all three
                // live engines on that side, so no single broken mount mutes it.
                rig.cores = new AudioSource[2];
                for (int side = 0; side < 2; ++side)
                {
                    var core = Emitter(a, a.transform, motor, motor.clip,
                        side == 0 ? "B36M_CoreAudio_L" : "B36M_CoreAudio_R", true);
                    core.transform.localPosition = new Vector3(side == 0 ? -13.95f : 13.95f, .55f, -4f);
                    rig.cores[side] = core;
                }
                if (start && start.clip)
                    rig.starter = Emitter(a, a.transform, start, start.clip, "B36M_PropStart", false);
                Debug.Log($"B36M prop audio: {rig.drives.Length} propellers, {key} {outside.name} / {inside.name}, {motor.clip.name}");
                return;
            }
            Debug.LogWarning("B36M: no stock propeller sounds found. Only the jet pods will be audible.");
        }

        static AudioSource Emitter(Aircraft a, Transform parent, AudioSource reference, AudioClip clip, string name, bool loop)
        {
            var node = new GameObject(name);
            node.layer = parent.gameObject.layer;
            node.transform.SetParent(parent, false);
            var source = node.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.volume = 0f;
            source.loop = loop;
            source.clip = clip;
            source.outputAudioMixerGroup = reference.outputAudioMixerGroup;
            source.minDistance = reference.minDistance;
            source.maxDistance = reference.maxDistance;
            source.spatialBlend = reference.spatialBlend;
            source.spread = reference.spread;
            source.priority = reference.priority;
            source.dopplerLevel = reference.dopplerLevel;
            source.rolloffMode = reference.rolloffMode;
            if (reference.rolloffMode == AudioRolloffMode.Custom)
            {
                var curve = reference.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
                if (curve != null && curve.length > 0) source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, curve);
            }
            // The game owns follow-camera attenuation, Doppler and muting.
            a.RegisterDopplerSound(source);
            return source;
        }

        void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            foreach (var drive in drives)
                if (drive && !aircraft.engines.Contains(drive)) aircraft.engines.Add(drive);
            aircraft.onInitialize += Ready;
        }

        void Ready()
        {
            initialized = true;
            cold = aircraft.radarAlt <= aircraft.definition.spawnOffset.y + 1f;
        }

        void OnDestroy()
        {
            if (!aircraft) return;
            aircraft.onInitialize -= Ready;
            foreach (var drive in drives) aircraft.engines.Remove(drive);
        }

        static void Stop(AudioSource source)
        {
            if (!source) return;
            source.Stop();
            source.volume = 0f;
        }

        void OnDisable()
        {
            if (!active) return;
            active = starting = false;
            foreach (var source in blades) Stop(source);
            foreach (var core in cores) Stop(core);
            Stop(starter);
        }

        // One voice per shaft. Stagger the loop phases and slightly vary the
        // pitches so six copies of one recording don't sum in phase. Fade the
        // same channel down before replacing its clip on a camera transition.
        void Voice(AudioSource source, AudioClip clip, float gain, float pitch, int index, float dt)
        {
            if (!source || !source.isActiveAndEnabled) return;
            if (source.clip != clip)
            {
                source.volume = Mathf.MoveTowards(source.volume, 0f, dt * 16f);
                if (source.volume > 0f) return;
                source.Stop();
                source.clip = clip;
            }
            source.volume = Mathf.MoveTowards(source.volume, gain, dt * 6f);
            if (source.volume <= 0f)
            {
                if (source.isPlaying) source.Stop();
                return;
            }
            source.pitch = pitch;
            if (source.isPlaying) return;
            source.time = Mathf.Repeat(.173f * index + .037f * (aircraft.NetId % 37), 1f) * clip.length;
            source.Play();
        }

        void LateUpdate()
        {
            // Menu, encyclopedia and loadout previews also clone this prefab.
            // Require a registered simulation unit before starting any voice.
            if (!initialized || !aircraft || !aircraft.isActiveAndEnabled || aircraft.NetId == 0 ||
                (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer))
            {
                OnDisable();
                return;
            }
            float dt = Time.deltaTime;
            if (dt <= 0f || AudioListener.pause) return;
            // An airborne preview can have preset RPM, despite never having
            // run its engines. Start only on real power, then allow spin-down.
            if (!active)
            {
                foreach (var drive in drives)
                    if (drive && drive.Powered) { active = true; break; }
                if (!active) return;
            }
            bool powered = false;
            float fastest = 0f;
            for (int side = 0; side < 2; ++side)
            {
                float coreEnergy = 0f, peakRpm = 0f, peakLoad = 0f;
                for (int i = side * 3; i < side * 3 + 3; ++i)
                {
                    var drive = drives[i];
                    bool attached = drive && drive.isActiveAndEnabled && drive.owner && !drive.owner.IsDetached();
                    float rpm = attached ? Mathf.Clamp01(drive.GetRPMRatio()) : 0f;
                    float load = attached ? drive.AudioLoad : 0f;
                    bool cabin = attached && drive.InteriorAudio;
                    powered |= attached && drive.Powered;
                    // Pitch follows RPM. The last quarter of throttle adds
                    // blade loading, even once the governor has reached 710 rpm.
                    float pitch = (.31f + .61f * rpm + .082f * load) * (1f + (i - 2.5f) * .0024f);
                    float gain = Mathf.SmoothStep(0f, 1f, rpm / .34f) *
                                 (.174f + .235f * rpm + .255f * load);
                    Voice(blades[i], cabin ? interior : exterior, gain * (cabin ? 1.055f : 1f), pitch, i, dt);
                    float motor = .084f * rpm + .195f * load;
                    coreEnergy += motor * motor;
                    peakRpm = Mathf.Max(peakRpm, rpm);
                    peakLoad = Mathf.Max(peakLoad, load);
                }
                var core = cores[side];
                Voice(core, core.clip, Mathf.Sqrt(coreEnergy / 3f), .43f + .5f * peakRpm + .07f * peakLoad,
                      6 + side, dt);
                fastest = Mathf.Max(fastest, peakRpm);
            }
            // One starter, triggered once per cold ignition. Airborne spawns,
            // clip changes and engine repairs must never retrigger the starter.
            if (!starter) return;
            if (cold && powered && fastest < .2f)
            {
                starter.volume = 0f;
                starter.Play();
                starting = true;
                startAge = 0f;
            }
            if (powered) cold = false;
            else if (fastest <= .001f) cold = true;
            if (starting)
            {
                startAge += dt;
                float gain = powered ? .34f * (1f - Mathf.SmoothStep(0f, 1f, (startAge - 1.7f) / 2.4f)) : 0f;
                starter.volume = Mathf.MoveTowards(starter.volume, gain, dt * 3f);
                if (!starter.isPlaying || starter.volume <= 0f)
                {
                    Stop(starter);
                    starting = false;
                }
            }
        }
    }
}
