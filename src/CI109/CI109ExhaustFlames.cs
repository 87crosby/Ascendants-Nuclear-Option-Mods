// CI109ExhaustFlames (L91): stochastic fire tongues, glowing sparks and warm cowl side flicker emerging from the 12 individual
// exhaust ejector stubs (Exhaust_L1..L6 and Exhaust_R1..R6 on CI109_engine_bay) strictly when the engine is at full power.
//
// Purely visual: read-only on TurbineEngine, Aircraft and UnitPart; never modifies thrust, fuel, IR, colliders or flight controls.
// Active in Local (player + AI) and Remote physics modes; off in Preview (hangar / encyclopedia).
// Built dynamically at runtime under CI109_engine_bay so the prefab stays at 139/140 LOD0 renderers with zero bundle asset bloat.
// Zero per-frame heap allocations (shared static texture, 4 mesh variants, additive materials and one reusable MaterialPropertyBlock).
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Rendering;

namespace CI109Runtime
{
    public sealed class CI109ExhaustFlames : CI109Feature
    {
        public static ConfigEntry<bool> Switch;

        static readonly List<CI109ExhaustFlames> ActiveInstances = new List<CI109ExhaustFlames>();
        static bool cameraHooked;

        static readonly MaterialPropertyBlock Mpb = new MaterialPropertyBlock();
        static readonly int IdBaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int IdColor = Shader.PropertyToID("_Color");
        static readonly int IdEmissionColor = Shader.PropertyToID("_EmissionColor");
        static readonly int IdBaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int IdEmissionMap = Shader.PropertyToID("_EmissionMap");
        static readonly int IdSoftParams = Shader.PropertyToID("_SoftParticleFadeParams");
        static readonly int IdCull = Shader.PropertyToID("_Cull");
        static readonly int IdSurface = Shader.PropertyToID("_Surface");
        static readonly int IdBlend = Shader.PropertyToID("_Blend");
        static readonly int IdSrcBlend = Shader.PropertyToID("_SrcBlend");
        static readonly int IdDstBlend = Shader.PropertyToID("_DstBlend");
        static readonly int IdZWrite = Shader.PropertyToID("_ZWrite");

        // Shared static visual assets (built once per game session; never destroyed per aircraft).
        static bool sharedTried;
        static Texture2D flameAtlas;
        static Texture2D sparkTex;
        static Material flameMat;
        static Material sparkMat;
        static Mesh[] flameMeshes;

        // Cached sun elevation for day/night HDR scaling (recomputed at most once per frame across all CI-109s).
        static int dayCacheFrame = -1;
        static float dayCacheValue = 1f;
        static float nextSunSearchTime;
        static Light cachedSun;

        // Per-aircraft state (zero allocations after EnsureBuilt).
        readonly CI109ExhaustFlamesLogic.PortState[] ports = new CI109ExhaustFlamesLogic.PortState[CI109Config.ExhaustFlames.TotalPorts];
        readonly Transform[] portTransforms = new Transform[CI109Config.ExhaustFlames.TotalPorts];
        readonly MeshFilter[] portFilters = new MeshFilter[CI109Config.ExhaustFlames.TotalPorts];
        readonly MeshRenderer[] portRenderers = new MeshRenderer[CI109Config.ExhaustFlames.TotalPorts];
        readonly Vector3[] portLocalPos = new Vector3[CI109Config.ExhaustFlames.TotalPorts];
        readonly Vector3[] portLocalDir = new Vector3[CI109Config.ExhaustFlames.TotalPorts];
        readonly Quaternion[] portBaseRot = new Quaternion[CI109Config.ExhaustFlames.TotalPorts];
        readonly bool[] portDesiredVisible = new bool[CI109Config.ExhaustFlames.TotalPorts];
        readonly float[] bankLightIntensity = new float[2];

        UnitPart enginePart;
        TurbineEngine engine;
        GameObject fxRoot;
        readonly ParticleSystem[] bankSparks = new ParticleSystem[2];
        readonly Light[] bankLights = new Light[2];
        ParticleSystem.EmitParams emitScratch;
        bool built;
        bool initFailed;
        bool engineDisabled;
        bool loggedFirstActive;
        bool hasFixedPilotThrottle;
        float lastFixedPilotThrottle;
        float nearestCamDistSq = 0f;
        int nearestCamFrame = -1;
        Action onEngineDisable;
        uint sparkRng;

        public CI109ExhaustFlames(CI109AircraftController owner) : base(owner, "ExhaustFlames")
        {
            EnsureConfig();
            int seed = owner.Aircraft != null ? owner.Aircraft.GetInstanceID() : 109;
            sparkRng = unchecked((uint)seed * 747796405u + 2891336453u);
            for (int i = 0; i < CI109Config.ExhaustFlames.TotalPorts; i++)
                CI109ExhaustFlamesLogic.InitPort(ref ports[i], seed, i);
        }

        internal static void EnsureConfig()
        {
            if (Switch != null) return;
            Switch = CI109Plugin.BindSwitch("Features", "ExhaustFlames", true,
                "CI-109 visual effect (L91): random flickering fire tongues, glowing embers and warm cowl light from the 12 engine exhaust ports at full power. Off = no exhaust flames.");
        }

        public override bool Enabled =>
            CI109Plugin.On(Switch) && (owner.Mode == CI109SimMode.Local || owner.Mode == CI109SimMode.Remote);

        internal void ApplySwitch()
        {
            if (!CI109Plugin.On(Switch)) HideAll();
        }

        protected internal override void OnModeChanged(CI109SimMode previous, CI109SimMode current)
        {
            if (current == CI109SimMode.Preview || current == CI109SimMode.None)
            {
                HideAll();
                return;
            }
            if (CI109Plugin.On(Switch)) EnsureBuilt();
        }

        protected override void FixedStep(float dt)
        {
            var a = Aircraft;
            if (a == null || owner.Mode != CI109SimMode.Local)
            {
                hasFixedPilotThrottle = false;
                return;
            }
            var inp = a.GetInputs();
            if (inp != null)
            {
                lastFixedPilotThrottle = inp.throttle;
                hasFixedPilotThrottle = true;
            }
        }

        protected override void FrameStep(float dt)
        {
            if (!built)
            {
                if (initFailed) return;
                EnsureBuilt();
                if (!built) return;
            }
            if (engine == null || enginePart == null || fxRoot == null)
            {
                HideAll();
                return;
            }

            var a = Aircraft;
            bool alive = a != null && !a.disabled && !engineDisabled && !enginePart.IsDetached();
            if (!alive)
            {
                HideAll();
                return;
            }

            bool isLocal = owner.Mode == CI109SimMode.Local;
            bool hasPilotThrottle = isLocal && hasFixedPilotThrottle;
            float pilotThrottle = hasPilotThrottle ? lastFixedPilotThrottle : 0f;
            float engThrottle = engine.throttle;
            if (!isLocal && engThrottle <= 0.01f && engine.powerRatio > 0f)
                engThrottle = Mathf.Sqrt(Mathf.Clamp01(engine.powerRatio));
            float powerW = isLocal ? engine.currentPower : (engine.powerRatio > 0f ? engine.maxPower * Mathf.Sqrt(engine.powerRatio) : engine.currentPower);

            float drive = CI109ExhaustFlamesLogic.ComputeDrive(
                alive,
                engine.IsOperable(),
                powerW,
                engine.startedAmount,
                engine.RPMRatio,
                engThrottle,
                hasPilotThrottle,
                pilotThrottle,
                CI109Config.ExhaustFlames.MinStartedAmount,
                CI109Config.ExhaustFlames.MinRpmRatio,
                CI109Config.ExhaustFlames.ThrottleStart,
                CI109Config.ExhaustFlames.ThrottleFull);

            float ias = a.speed;
            float day = DayFactor();
            float emGain = CI109Config.ExhaustFlames.DayBrightness * Mathf.Lerp(CI109Config.ExhaustFlames.NightScale, 1f, day);
            float sparkMaxSq = CI109Config.ExhaustFlames.MaxSparkDistanceM * CI109Config.ExhaustFlames.MaxSparkDistanceM;
            bool allowSparks = (Time.frameCount - nearestCamFrame > 2) || nearestCamDistSq <= sparkMaxSq;

            float sumL = 0f, sumR = 0f;
            float sumZL = 0f, sumZR = 0f;
            int activeCount = 0;
            for (int i = 0; i < CI109Config.ExhaustFlames.TotalPorts; i++)
            {
                CI109ExhaustFlamesLogic.StepPort(ref ports[i], drive, ias, dt);
                var r = portRenderers[i];
                if (r == null) continue;
                float inten = ports[i].Intensity;
                if (inten <= 0.004f)
                {
                    portDesiredVisible[i] = false;
                    if (r.enabled) r.enabled = false;
                    continue;
                }

                activeCount++;
                portDesiredVisible[i] = true;
                if (i < CI109Config.ExhaustFlames.PortsPerSide) { sumL += inten; sumZL += inten * portLocalPos[i].z; }
                else { sumR += inten; sumZR += inten * portLocalPos[i].z; }

                if (ports[i].JustIgnited && flameMeshes != null)
                {
                    var mf = portFilters[i];
                    if (mf != null) mf.sharedMesh = flameMeshes[ports[i].Variant & 3];
                    if (allowSparks && ports[i].PeakIntensity >= 0.50f)
                        EmitSparks(i, ias, ports[i].PeakIntensity);
                }

                var tf = portTransforms[i];
                float w = ports[i].WidthScale * (0.76f + 0.24f * inten);
                float len = ports[i].CurrentLengthM;
                tf.localScale = new Vector3(w, w, len);
                float wobble = Mathf.Sin(ports[i].FlickerPhase * 0.5f) * 7f;
                tf.localRotation = portBaseRot[i] * Quaternion.Euler(0f, 0f, ports[i].RollDeg + wobble);

                // L93 muted combustion palette: warm amber-orange exhaust licks, translucent and natural (no neon yellow blowout).
                float heat = ports[i].Heat;
                float cr = 1.0f;
                float cg = Mathf.Lerp(0.28f, 0.64f, heat);
                float cb = Mathf.Lerp(0.03f, 0.20f, heat * heat);
                float alpha = Mathf.Clamp01(inten * 0.78f);
                // Soft HDR additive emission (~1/3 of 0.1.10): crisp muted licks in daylight, natural subdued glow at dusk/night.
                float hdr = (1.15f + 2.85f * heat) * inten * emGain;

                Mpb.Clear();
                Mpb.SetColor(IdBaseColor, new Color(cr, cg, cb, alpha));
                Mpb.SetColor(IdColor, new Color(cr, cg, cb, alpha));
                Mpb.SetColor(IdEmissionColor, new Color(cr * hdr, cg * hdr * 0.68f, cb * hdr * 0.32f, 1f));
                r.SetPropertyBlock(Mpb);
                if (!r.enabled) r.enabled = true;
            }

            if (!loggedFirstActive && drive > 0.5f && activeCount > 0)
            {
                loggedFirstActive = true;
                CI109Log.Verbose($"ExhaustFlames active on {owner.DisplayName}: drive={drive:F2} engThr={engThrottle:F2} pilotThr={pilotThrottle:F2} started={engine.startedAmount:F2} rpm={engine.RPMRatio:F2} portsOn={activeCount}/12 day={day:F2}");
            }

            // L93 muted warm cowl shimmer: faint local glow around the exhaust manifold without flooding the wing root fillet.
            float dayLightScale = Mathf.Lerp(0.55f, 0.12f, day);
            bankLightIntensity[0] = sumL > 0.03f ? Mathf.Min(sumL, 1.8f) * 0.24f * dayLightScale : 0f;
            bankLightIntensity[1] = sumR > 0.03f ? Mathf.Min(sumR, 1.8f) * 0.24f * dayLightScale : 0f;
            if (sumL > 0.02f && bankLights[0] != null)
                bankLights[0].transform.localPosition = new Vector3(-0.66f, CI109Config.ExhaustFlames.PortY - 0.065f, sumZL / sumL - 0.08f);
            if (sumR > 0.02f && bankLights[1] != null)
                bankLights[1].transform.localPosition = new Vector3(0.66f, CI109Config.ExhaustFlames.PortY - 0.065f, sumZR / sumR - 0.08f);
            UpdateBankLight(0, bankLightIntensity[0], allow: true);
            UpdateBankLight(1, bankLightIntensity[1], allow: true);
        }

        void UpdateBankLight(int sideIdx, float intensity, bool allow)
        {
            var l = bankLights[sideIdx];
            if (l == null) return;
            if (!allow || intensity <= 0.01f)
            {
                if (l.enabled) l.enabled = false;
                return;
            }
            l.intensity = intensity;
            if (!l.enabled) l.enabled = true;
        }

        static void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam == null || ActiveInstances.Count == 0) return;
            Vector3 camPos = cam.transform.position;
            float fovScale = Mathf.Tan(Mathf.Clamp(cam.fieldOfView, 1f, 170f) * 0.5f * Mathf.Deg2Rad) / 0.57735027f; // tan(30 deg)
            int frame = Time.frameCount;
            for (int i = ActiveInstances.Count - 1; i >= 0; i--)
            {
                var inst = ActiveInstances[i];
                if (inst == null || !inst.built || inst.fxRoot == null)
                {
                    ActiveInstances.RemoveAt(i);
                    continue;
                }
                inst.ApplyCameraVisibility(camPos, fovScale, frame);
            }
        }

        void ApplyCameraVisibility(Vector3 camPos, float fovScale, int frame)
        {
            float rawDistSq = (fxRoot.transform.position - camPos).sqrMagnitude;
            if (nearestCamFrame != frame || rawDistSq < nearestCamDistSq)
            {
                nearestCamFrame = frame;
                nearestCamDistSq = rawDistSq;
            }
            float effDistSq = rawDistSq * fovScale * fovScale;
            float maxR = CI109Config.ExhaustFlames.MaxRenderDistanceM;
            float maxL = CI109Config.ExhaustFlames.MaxLightDistanceM;
            bool showFlames = effDistSq <= maxR * maxR;
            bool showLights = rawDistSq <= maxL * maxL;

            for (int i = 0; i < CI109Config.ExhaustFlames.TotalPorts; i++)
            {
                var r = portRenderers[i];
                if (r == null) continue;
                bool want = showFlames && portDesiredVisible[i];
                if (r.enabled != want) r.enabled = want;
            }
            UpdateBankLight(0, bankLightIntensity[0], showLights);
            UpdateBankLight(1, bankLightIntensity[1], showLights);
        }

        void EmitSparks(int portIndex, float ias, float peak)
        {
            int sideIdx = portIndex < CI109Config.ExhaustFlames.PortsPerSide ? 0 : 1;
            var ps = bankSparks[sideIdx];
            if (ps == null) return;
            float s = sideIdx == 0 ? -1f : 1f;
            int count = peak > 0.64f ? 2 : 1;
            Vector3 basePos = portLocalPos[portIndex];
            Vector3 dir = portLocalDir[portIndex];
            float speedBase = 15f + 0.11f * Mathf.Clamp(ias, 0f, 240f);
            for (int k = 0; k < count; k++)
            {
                float r1 = CI109ExhaustFlamesLogic.NextFloat(ref sparkRng);
                float r2 = CI109ExhaustFlamesLogic.NextFloat(ref sparkRng);
                float r3 = CI109ExhaustFlamesLogic.NextFloat(ref sparkRng);
                Vector3 jitter = new Vector3((r1 - 0.5f) * 0.020f, (r2 - 0.5f) * 0.020f, 0f);
                Vector3 spread = new Vector3(s * (0.3f + 1.4f * r2), (r3 - 0.5f) * 1.8f, 0f);
                emitScratch.position = basePos + dir * (0.03f + 0.05f * r1) + jitter;
                emitScratch.velocity = dir * (speedBase * (0.75f + 0.40f * r3)) + spread;
                emitScratch.startLifetime = 0.060f + 0.055f * r1;
                emitScratch.startSize = 0.008f + 0.006f * r2;
                emitScratch.startColor = new Color32(255, (byte)(118 + (int)(60f * r3)), (byte)(20 + (int)(28f * r3)), 170);
                ps.Emit(emitScratch, 1);
            }
        }

        void EnsureBuilt()
        {
            if (built || initFailed) return;
            enginePart = owner.Parts.Find(CI109Names.EngineCore);
            engine = owner.Parts.FindComponent<TurbineEngine>(CI109Names.EngineCore);
            if (enginePart == null || engine == null)
            {
                initFailed = true;
                CI109Log.WarnOnce("exhaustflames:noengine", "ExhaustFlames: CI109_engine_bay or TurbineEngine missing; visual effect disabled.");
                return;
            }

            EnsureSharedAssets();
            if (flameMat == null || flameMeshes == null)
            {
                initFailed = true;
                CI109Log.WarnOnce("exhaustflames:nomat", "ExhaustFlames: no URP particle shader available; visual effect disabled.");
                return;
            }

            Transform host = enginePart.transform;
            int layer = host.gameObject.layer;

            fxRoot = new GameObject("ExhaustFlamesRoot");
            fxRoot.layer = layer;
            fxRoot.transform.SetParent(host, false);
            fxRoot.transform.localPosition = Vector3.zero;
            fxRoot.transform.localRotation = Quaternion.identity;
            fxRoot.transform.localScale = Vector3.one;

            for (int sideIdx = 0; sideIdx < 2; sideIdx++)
            {
                float s = sideIdx == 0 ? -1f : 1f;
                string sd = sideIdx == 0 ? "L" : "R";
                Vector3 dir = new Vector3(
                    s * CI109Config.ExhaustFlames.DirXOutboard,
                    CI109Config.ExhaustFlames.DirYDown,
                    CI109Config.ExhaustFlames.DirZAft).normalized;
                Quaternion baseRot = Quaternion.LookRotation(dir, Vector3.up);

                for (int k = 0; k < CI109Config.ExhaustFlames.PortsPerSide; k++)
                {
                    int idx = sideIdx * CI109Config.ExhaustFlames.PortsPerSide + k;
                    float z = CI109Config.ExhaustFlames.PortZFirst - k * CI109Config.ExhaustFlames.PortZPitch;
                    Vector3 mouth = new Vector3(s * CI109Config.ExhaustFlames.PortXAbs, CI109Config.ExhaustFlames.PortY, z);
                    Vector3 rootPos = mouth - dir * CI109Config.ExhaustFlames.BoreInsetM;

                    portLocalPos[idx] = mouth;
                    portLocalDir[idx] = dir;
                    portBaseRot[idx] = baseRot;

                    var go = new GameObject("ExhaustFlame_" + sd + (k + 1));
                    go.layer = layer;
                    var tf = go.transform;
                    tf.SetParent(fxRoot.transform, false);
                    tf.localPosition = rootPos;
                    tf.localRotation = baseRot;
                    tf.localScale = new Vector3(1f, 1f, 0.25f);

                    var mf = go.AddComponent<MeshFilter>();
                    mf.sharedMesh = flameMeshes[idx & 3];
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = flameMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                    mr.allowOcclusionWhenDynamic = false;
                    mr.enabled = false;

                    portTransforms[idx] = tf;
                    portFilters[idx] = mf;
                    portRenderers[idx] = mr;
                }

                // Bank spark emitter (local space on engine_bay so sparks streak cleanly aft at any airspeed without floating-origin jitter).
                if (sparkMat != null)
                {
                    var sgo = new GameObject("ExhaustSparks_" + sd);
                    sgo.layer = layer;
                    sgo.transform.SetParent(fxRoot.transform, false);
                    sgo.transform.localPosition = Vector3.zero;
                    sgo.transform.localRotation = Quaternion.identity;

                    var ps = sgo.AddComponent<ParticleSystem>();
                    var main = ps.main;
                    main.playOnAwake = false;
                    main.loop = true;
                    main.duration = 1f;
                    main.maxParticles = 32;
                    main.simulationSpace = ParticleSystemSimulationSpace.Local;
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    main.startLifetime = 0.12f;
                    main.startSpeed = 0f;
                    main.startSize = 0.02f;
                    main.gravityModifier = 0f;

                    var em = ps.emission;
                    em.enabled = true;
                    em.rateOverTime = 0f;

                    var sh = ps.shape;
                    sh.enabled = false;

                    var col = ps.colorOverLifetime;
                    col.enabled = true;
                    var grad = new Gradient();
                    grad.SetKeys(
                        new[] { new GradientColorKey(new Color(1f, 0.92f, 0.55f), 0f), new GradientColorKey(new Color(1f, 0.38f, 0.04f), 0.55f), new GradientColorKey(new Color(0.6f, 0.08f, 0f), 1f) },
                        new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.75f, 0.45f), new GradientAlphaKey(0f, 1f) });
                    col.color = grad;

                    var sz = ps.sizeOverLifetime;
                    sz.enabled = true;
                    sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.15f));

                    var pr = sgo.GetComponent<ParticleSystemRenderer>();
                    pr.sharedMaterial = sparkMat;
                    pr.renderMode = ParticleSystemRenderMode.Stretch;
                    pr.velocityScale = 0.0032f;
                    pr.lengthScale = 1.15f;
                    pr.shadowCastingMode = ShadowCastingMode.Off;
                    pr.receiveShadows = false;
                    pr.lightProbeUsage = LightProbeUsage.Off;
                    pr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    pr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

                    ps.Play();
                    bankSparks[sideIdx] = ps;
                }

                // L93 localized muted cowl light (near camera only, shadows off; short range avoids bathing the wing root fillet).
                var lgo = new GameObject("ExhaustLight_" + sd);
                lgo.layer = layer;
                lgo.transform.SetParent(fxRoot.transform, false);
                lgo.transform.localPosition = new Vector3(s * 0.66f, CI109Config.ExhaustFlames.PortY - 0.065f, 0.63f);
                var light = lgo.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1.0f, 0.42f, 0.12f);
                light.range = 1.25f;
                light.intensity = 0f;
                light.shadows = LightShadows.None;
                light.renderMode = LightRenderMode.Auto;
                light.enabled = false;
                bankLights[sideIdx] = light;
            }

            onEngineDisable = HandleEngineDisable;
            engine.OnEngineDisable += onEngineDisable;
            built = true;
            if (!cameraHooked)
            {
                cameraHooked = true;
                RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            }
            if (!ActiveInstances.Contains(this)) ActiveInstances.Add(this);
            CI109Log.Verbose($"ExhaustFlames attached to {owner.DisplayName} (12 ports, shader {(flameMat.shader != null ? flameMat.shader.name : "null")}).");
        }

        void HandleEngineDisable()
        {
            engineDisabled = true;
            HideAll();
        }

        void HideAll()
        {
            for (int i = 0; i < CI109Config.ExhaustFlames.TotalPorts; i++)
            {
                CI109ExhaustFlamesLogic.ClearPort(ref ports[i]);
                portDesiredVisible[i] = false;
                if (portRenderers[i] != null && portRenderers[i].enabled) portRenderers[i].enabled = false;
            }
            bankLightIntensity[0] = 0f;
            bankLightIntensity[1] = 0f;
            for (int s = 0; s < 2; s++)
            {
                if (bankLights[s] != null && bankLights[s].enabled) bankLights[s].enabled = false;
            }
        }

        protected override void RestoreNative()
        {
            CleanupInstance(destroyFx: true);
        }

        protected override void ReleaseOnTeardown()
        {
            CleanupInstance(destroyFx: false);
        }

        void CleanupInstance(bool destroyFx)
        {
            ActiveInstances.Remove(this);
            if (engine != null && onEngineDisable != null)
            {
                try { engine.OnEngineDisable -= onEngineDisable; } catch { }
            }
            onEngineDisable = null;
            if (destroyFx)
            {
                HideAll();
                if (fxRoot != null)
                {
                    try { UnityEngine.Object.Destroy(fxRoot); } catch { }
                }
            }
            fxRoot = null;
            for (int i = 0; i < CI109Config.ExhaustFlames.TotalPorts; i++)
            {
                portTransforms[i] = null;
                portFilters[i] = null;
                portRenderers[i] = null;
            }
            bankSparks[0] = null; bankSparks[1] = null;
            bankLights[0] = null; bankLights[1] = null;
            built = false;
        }

        // ---- Shared static procedural textures, meshes & URP additive materials (created once per session) --------------------

        static void EnsureSharedAssets()
        {
            if (sharedTried) return;
            sharedTried = true;

            flameAtlas = CreateFlameAtlas();
            sparkTex = CreateSparkTexture();

            Material template = FindNativeAdditiveParticleMaterial();
            if (template != null)
            {
                flameMat = new Material(template) { name = "ExhaustFlame_Mat", hideFlags = HideFlags.HideAndDontSave };
                sparkMat = new Material(template) { name = "ExhaustSpark_Mat", hideFlags = HideFlags.HideAndDontSave };
            }
            else
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                if (sh == null) return;
                flameMat = new Material(sh) { name = "ExhaustFlame_Mat", hideFlags = HideFlags.HideAndDontSave };
                ConfigureFallbackAdditive(flameMat);
                sparkMat = new Material(sh) { name = "ExhaustSpark_Mat", hideFlags = HideFlags.HideAndDontSave };
                ConfigureFallbackAdditive(sparkMat);
            }

            // Configure additive flame material: double-sided, gentle 4 cm soft-particle contact fade (avoid 1 m native fade hiding small flames).
            ConfigureAdditiveInstance(flameMat, flameAtlas, cullMode: 0f, softFadeInvDist: 25f);
            // Configure additive spark material: subtle warm ember streaks (L93 muted).
            ConfigureAdditiveInstance(sparkMat, sparkTex, cullMode: 0f, softFadeInvDist: 0f);
            if (sparkMat.HasProperty(IdEmissionColor)) sparkMat.SetColor(IdEmissionColor, new Color(2.4f, 0.80f, 0.12f, 1f));

            flameMeshes = new Mesh[4];
            for (int v = 0; v < 4; v++) flameMeshes[v] = CreateFlameMesh(v);
        }

        static Material FindNativeAdditiveParticleMaterial()
        {
            Material fallback = null;
            var all = Resources.FindObjectsOfTypeAll<Material>();
            for (int i = 0; i < all.Length; i++)
            {
                var m = all[i];
                if (m == null || m.shader == null) continue;
                if (!string.Equals(m.shader.name, "Universal Render Pipeline/Particles/Unlit", StringComparison.Ordinal)) continue;
                string n = m.name;
                if (string.Equals(n, "rocketExhaust1", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "muzzleFlash2", StringComparison.OrdinalIgnoreCase))
                    return m;
                if (fallback == null && m.HasProperty(IdDstBlend) && Mathf.RoundToInt(m.GetFloat(IdDstBlend)) == 1 && m.IsKeywordEnabled("_EMISSION"))
                    fallback = m;
            }
            return fallback;
        }

        static void ConfigureFallbackAdditive(Material m)
        {
            if (m.HasProperty(IdSurface)) m.SetFloat(IdSurface, 1f);
            if (m.HasProperty(IdBlend)) m.SetFloat(IdBlend, 2f);
            if (m.HasProperty(IdSrcBlend)) m.SetFloat(IdSrcBlend, (float)BlendMode.SrcAlpha);
            if (m.HasProperty(IdDstBlend)) m.SetFloat(IdDstBlend, (float)BlendMode.One);
            if (m.HasProperty(IdZWrite)) m.SetFloat(IdZWrite, 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.EnableKeyword("_EMISSION");
            m.EnableKeyword("_FADING_ON");
            m.EnableKeyword("_SOFTPARTICLES_ON");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = 3048;
        }

        static void ConfigureAdditiveInstance(Material m, Texture2D tex, float cullMode, float softFadeInvDist)
        {
            if (m.HasProperty(IdBaseMap)) m.SetTexture(IdBaseMap, tex);
            if (m.HasProperty(IdEmissionMap)) m.SetTexture(IdEmissionMap, tex);
            if (m.HasProperty(IdBaseColor)) m.SetColor(IdBaseColor, Color.white);
            if (m.HasProperty(IdColor)) m.SetColor(IdColor, Color.white);
            if (m.HasProperty(IdEmissionColor)) m.SetColor(IdEmissionColor, Color.black);
            if (m.HasProperty(IdCull)) m.SetFloat(IdCull, cullMode);
            if (m.HasProperty(IdZWrite)) m.SetFloat(IdZWrite, 0f);
            if (m.HasProperty(IdSrcBlend)) m.SetFloat(IdSrcBlend, (float)BlendMode.SrcAlpha);
            if (m.HasProperty(IdDstBlend)) m.SetFloat(IdDstBlend, (float)BlendMode.One);
            if (m.HasProperty(IdSoftParams)) m.SetVector(IdSoftParams, new Vector4(0f, softFadeInvDist, 0f, 0f));
            m.renderQueue = 3048;
            m.enableInstancing = false;
        }

        // Smooth 2D value noise for organic procedural fire wisps (computed once at startup).
        static float Hash2(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0x00FFFFFFu) * (1f / 16777216f);
            }
        }

        static float Noise2(float x, float y, int seed)
        {
            int xi = Mathf.FloorToInt(x);
            int yi = Mathf.FloorToInt(y);
            float xf = x - xi;
            float yf = y - yi;
            float u = xf * xf * (3f - 2f * xf);
            float v = yf * yf * (3f - 2f * yf);
            float a = Hash2(xi, yi, seed);
            float b = Hash2(xi + 1, yi, seed);
            float c = Hash2(xi, yi + 1, seed);
            float d = Hash2(xi + 1, yi + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(c, d, u), v);
        }

        static float Fbm(float x, float y, int seed)
        {
            return 0.54f * Noise2(x, y, seed)
                 + 0.30f * Noise2(x * 2.1f + 3.7f, y * 2.2f + 1.3f, seed + 17)
                 + 0.16f * Noise2(x * 4.3f + 7.1f, y * 4.5f + 5.9f, seed + 43);
        }

        /// <summary>Builds a 256x256 4-strip turbulent combustion flame atlas (sRGB color + soft feathered alpha, zero gutter bleed).</summary>
        static Texture2D CreateFlameAtlas()
        {
            const int W = 256, H = 256, Strips = 4, StripW = W / Strips;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = "ExhaustFlame_Atlas",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color[W * H];
            for (int s = 0; s < Strips; s++)
            {
                int seed = 109 + s * 37;
                for (int y = 0; y < H; y++)
                {
                    float v = y / (float)(H - 1); // 0 = stub root, 1 = wispy flame tip
                    // Organic S-curve centerline bend + ragged licking profile (wider turbulent body, frayed fiery tips)
                    float bend = (Noise2(0.5f, v * 3.1f, seed + 5) - 0.5f) * 0.38f * v;
                    float halfW = Mathf.Lerp(0.50f, 0.88f, Mathf.Clamp01(v / 0.18f)) * Mathf.Pow(Mathf.Clamp01(1f - v), 0.62f);
                    for (int lx = 0; lx < StripW; lx++)
                    {
                        int gx = s * StripW + lx;
                        // 2-pixel zero-alpha border per strip prevents bilinear bleed across adjacent variants
                        if (lx < 2 || lx >= StripW - 2 || y < 1 || y >= H - 2)
                        {
                            px[y * W + gx] = new Color(0f, 0f, 0f, 0f);
                            continue;
                        }
                        float lu = ((lx - 2) / (float)(StripW - 5)) * 2f - 1f; // -1..+1 across card
                        float warp = (Fbm(lu * 2.8f + 4f, v * 5.8f, seed) - 0.5f) * (0.45f + 0.72f * v);
                        float dist = Mathf.Abs(lu - bend + warp * 0.52f);
                        float edgeNoise = (Fbm(lu * 4.4f + 11f, v * 8.5f, seed + 91) - 0.5f) * (0.40f + 0.62f * v);
                        float radial = dist / Mathf.Max(0.04f, halfW + edgeNoise * 0.42f);

                        // Root fade-in + tattered multi-tongue flame tip cut
                        float rootFade = Mathf.Clamp01(v / 0.05f);
                        float tipCut = Mathf.Clamp01((1.0f - v - 0.24f * (1f - Fbm(lu * 3.6f, v * 6.8f, seed + 13))) / 0.26f);
                        float coreMask = Mathf.Clamp01(1f - radial * radial);
                        float wisps = 0.65f + 0.55f * Fbm(lu * 5.0f, v * 9.5f, seed + 53);
                        float alpha = Mathf.Clamp01(coreMask * coreMask * rootFade * tipCut * wisps * 1.12f);
                        // Force smooth zero near strip edges
                        float edgeGuard = Mathf.Clamp01((1f - Mathf.Abs(lu)) / 0.14f);
                        alpha *= edgeGuard;

                        // L93 muted exhaust combustion gradient: faint lean-blue root -> warm peach-amber core -> burnt orange -> soft ember tip.
                        float temp = Mathf.Clamp01((1f - v * 0.96f) * 0.64f + coreMask * 0.42f + (wisps - 0.65f) * 0.20f);
                        Color c;
                        if (v < 0.20f && coreMask > 0.55f)
                        {
                            float bAmt = (1f - v / 0.20f) * ((coreMask - 0.55f) / 0.45f);
                            c = Color.Lerp(new Color(0.98f, 0.74f, 0.44f), new Color(0.66f, 0.78f, 0.96f), bAmt * 0.52f);
                        }
                        else if (temp > 0.66f)
                            c = Color.Lerp(new Color(0.98f, 0.48f, 0.10f), new Color(1.0f, 0.80f, 0.52f), (temp - 0.66f) / 0.34f);
                        else if (temp > 0.30f)
                            c = Color.Lerp(new Color(0.88f, 0.22f, 0.02f), new Color(0.98f, 0.48f, 0.10f), (temp - 0.30f) / 0.36f);
                        else
                            c = Color.Lerp(new Color(0.48f, 0.05f, 0.01f), new Color(0.88f, 0.22f, 0.02f), temp / 0.30f);

                        c.a = alpha;
                        px[y * W + gx] = c;
                    }
                }
            }
            tex.SetPixels(px);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        /// <summary>Builds a 64x64 soft glowing spark dot texture.</summary>
        static Texture2D CreateSparkTexture()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = "ExhaustSpark_Tex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color[S * S];
            for (int y = 0; y < S; y++)
            {
                float dy = (y / (float)(S - 1)) * 2f - 1f;
                for (int x = 0; x < S; x++)
                {
                    float dx = (x / (float)(S - 1)) * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 2.1f);
                    px[y * S + x] = new Color(1f, Mathf.Lerp(0.45f, 1f, a), Mathf.Lerp(0.08f, 0.75f, a * a), a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return tex;
        }

        /// <summary>Creates a unit-length (+Z = 0..1) volumetric flame mesh combining 3 crossed axial cards (0/60/120 deg)
        /// and a compact 6-sided inner combustion core cone, UV-mapped to strip <paramref name="variant"/> (0..3).</summary>
        static Mesh CreateFlameMesh(int variant)
        {
            const int Cards = 3;
            const int Segs = 6;
            const int ConeSides = 6;
            const float CardHalfW = 0.042f;
            float u0 = variant * 0.25f + (2.5f / 256f);
            float u1 = (variant + 1) * 0.25f - (2.5f / 256f);
            float uMid = 0.5f * (u0 + u1);

            int cardVerts = Cards * (Segs + 1) * 2;
            int coneVerts = (ConeSides + 1) * 2;
            var verts = new Vector3[cardVerts + coneVerts];
            var uvs = new Vector2[cardVerts + coneVerts];
            var cols = new Color[cardVerts + coneVerts];
            var tris = new int[Cards * Segs * 6 + ConeSides * 6];

            int vi = 0, ti = 0;
            for (int c = 0; c < Cards; c++)
            {
                float ang = (c * 60f + variant * 13f) * Mathf.Deg2Rad;
                float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                // Normal perpendicular to card for gentle organic wave bend
                float nx = -sa, ny = ca;
                float bendSign = ((c + variant) & 1) == 0 ? 1f : -1f;
                int baseV = vi;
                for (int s = 0; s <= Segs; s++)
                {
                    float t = s / (float)Segs;
                    float wave = bendSign * 0.008f * Mathf.Sin(t * Mathf.PI * 1.4f + c * 1.7f) * t;
                    float hw = CardHalfW * (0.72f + 0.42f * Mathf.Sin(Mathf.Clamp01(t * 1.5f) * Mathf.PI * 0.5f)) * (1f - 0.22f * t);
                    Color col = new Color(1f, 1f, 1f, 1f - 0.15f * t);
                    verts[vi] = new Vector3(-ca * hw + nx * wave, -sa * hw + ny * wave, t);
                    uvs[vi] = new Vector2(u0, t);
                    cols[vi] = col;
                    vi++;

                    verts[vi] = new Vector3(ca * hw + nx * wave, sa * hw + ny * wave, t);
                    uvs[vi] = new Vector2(u1, t);
                    cols[vi] = col;
                    vi++;
                }
                for (int s = 0; s < Segs; s++)
                {
                    int r0 = baseV + s * 2;
                    int r1 = r0 + 2;
                    tris[ti++] = r0; tris[ti++] = r1; tris[ti++] = r0 + 1;
                    tris[ti++] = r0 + 1; tris[ti++] = r1; tris[ti++] = r1 + 1;
                }
            }

            // Subtle compact inner core cone (z = 0.01..0.38, r = 0.017 -> 0.0035) for smooth volumetric presence without opaque spear look
            int coneBase = vi;
            for (int s = 0; s <= ConeSides; s++)
            {
                float a = (s / (float)ConeSides) * Mathf.PI * 2f;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                verts[vi] = new Vector3(ca * 0.017f, sa * 0.017f, 0.01f);
                uvs[vi] = new Vector2(uMid, 0.08f);
                cols[vi] = new Color(1f, 1f, 1f, 0.68f);
                vi++;

                verts[vi] = new Vector3(ca * 0.0035f, sa * 0.0035f, 0.38f);
                uvs[vi] = new Vector2(uMid, 0.52f);
                cols[vi] = new Color(1f, 1f, 1f, 0.38f);
                vi++;
            }
            for (int s = 0; s < ConeSides; s++)
            {
                int r0 = coneBase + s * 2;
                int r1 = r0 + 2;
                tris[ti++] = r0; tris[ti++] = r0 + 1; tris[ti++] = r1;
                tris[ti++] = r1; tris[ti++] = r0 + 1; tris[ti++] = r1 + 1;
            }

            var mesh = new Mesh { name = "ExhaustFlame_Mesh_" + variant, hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.colors = cols;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static float DayFactor()
        {
            if (dayCacheFrame == Time.frameCount) return dayCacheValue;
            dayCacheFrame = Time.frameCount;
            var sun = RenderSettings.sun != null ? RenderSettings.sun : cachedSun;
            if (sun == null && Time.unscaledTime >= nextSunSearchTime)
            {
                nextSunSearchTime = Time.unscaledTime + 10f;
                float best = 0f;
                var lights = UnityEngine.Object.FindObjectsOfType<Light>();
                for (int i = 0; i < lights.Length; i++)
                {
                    var l = lights[i];
                    if (l != null && l.type == LightType.Directional && l.intensity > best) { best = l.intensity; cachedSun = l; }
                }
                sun = cachedSun;
            }
            if (sun == null) { dayCacheValue = 1f; return 1f; }
            if (sun.intensity < 0.05f || !sun.isActiveAndEnabled) { dayCacheValue = 0f; return 0f; }
            float elev = -sun.transform.forward.y;
            float t = Mathf.Clamp01((elev - (-0.10f)) / 0.30f);
            dayCacheValue = t * t * (3f - 2f * t);
            return dayCacheValue;
        }
    }
}
