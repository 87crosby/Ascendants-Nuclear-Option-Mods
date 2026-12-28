// CI109CockpitDials (L92): makes all 7 CI-109 cockpit analog dials (11 independent needles), overhead magnetic whiskey compass,
// 2x2 advisory annunciators (GEAR / FLAP / FUEL / WARN), left windscreen AoA indexer pod, O2 FLOW blinker and rudder pedals
// live and functional from real-time Nuclear Option telemetry.
//
// Purely visual: read-only on Aircraft, TurbineEngine, ConstantSpeedProp, HighLiftDevice and LevelInfo; never modifies physics,
// thrust, fuel, controls, colliders or exterior renderers.
// Lazy-built on first cockpit view (Aircraft.SetCockpitRenderers(true)): zero CPU and zero memory overhead on AI or exterior-only aircraft.
// Strips only the 40 static needle triangles from Gauges_cockpit and 2 from Oxygen_cockpit into a cached static Mesh (restored cleanly
// on RestoreNative / switch off), then animates 11 tapered counterbalanced needles using the native CI109_InstrumentLit material.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace CI109Runtime
{
    public sealed class CI109CockpitDials : CI109Feature
    {
        public static ConfigEntry<bool> Switch;

        // Cached static stripped meshes (keyed by original prefab Mesh so respawns reuse them with zero leaks).
        static readonly Dictionary<Mesh, Mesh> StrippedMeshCache = new Dictionary<Mesh, Mesh>();
        static readonly MaterialPropertyBlock Mpb = new MaterialPropertyBlock();
        static readonly int IdBaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int IdMainTex = Shader.PropertyToID("_MainTex");
        static readonly int IdEmissionMap = Shader.PropertyToID("_EmissionMap");
        static readonly int IdBaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int IdColor = Shader.PropertyToID("_Color");
        static readonly int IdEmissionColor = Shader.PropertyToID("_EmissionColor");

        static readonly AccessTools.FieldRef<HighLiftDevice, float> RefFlapPos =
            CI109Reflect.Field<HighLiftDevice, float>("position");

        // Shared static procedural assets for the compass ribbon and live indicator overlays (built once per session).
        static bool sharedOverlayBuilt;
        static Texture2D compassBaseTex;
        static Texture2D compassEmitTex;
        static Texture2D indicatorBaseTex;
        static Texture2D indicatorEmitTex;
        static Material compassMat;
        static Material lubberMat;
        static Material indicatorMat;

        // Static shared procedural needle meshes (keyed by (lengthMm, primary)).
        static readonly Dictionary<int, Mesh> NeedleMeshCache = new Dictionary<int, Mesh>();
        static Mesh unitQuadMesh;

        // Dial indices
        const int D_Asi = 0;
        const int D_AltFine = 1;
        const int D_AltCoarse = 2;
        const int D_Rpm = 3;
        const int D_Boost = 4;
        const int D_Temp = 5;
        const int D_Fuel = 6;
        const int D_Oil = 7;
        const int D_ClkMin = 8;
        const int D_ClkHr = 9;
        const int D_O2 = 10;
        const int NeedleCount = 11;

        // Indicator indices
        const int I_Gear = 0;
        const int I_Flap = 1;
        const int I_Fuel = 2;
        const int I_Warn = 3;
        const int I_Flow = 4;
        const int I_AoaFast = 5;
        const int I_AoaOn = 6;
        const int I_AoaSlow = 7;
        const int IndicatorCount = 8;

        // Per-aircraft state (zero per-frame heap allocations after EnsureBuilt).
        CI109CockpitDialsLogic.State state;
        UnitPart cockpitPart;
        TurbineEngine engine;
        ConstantSpeedProp prop;
        HighLiftDevice[] flaps = Array.Empty<HighLiftDevice>();
        MeshFilter gaugesFilter;
        MeshRenderer gaugesRenderer;
        Mesh origGaugesMesh;
        MeshFilter oxygenFilter;
        Mesh origOxygenMesh;
        Transform pedalsPivot;
        Quaternion pedalsBaseRot = Quaternion.identity;
        bool hasPedals;

        GameObject rootGo;
        readonly Transform[] needleTf = new Transform[NeedleCount];
        readonly Quaternion[] needleBaseRot = new Quaternion[NeedleCount];
        readonly MeshRenderer[] indicatorRenderers = new MeshRenderer[IndicatorCount];
        Mesh compassQuadMesh;
        readonly Vector2[] compassUvs = new Vector2[4];

        bool built;
        bool initFailed;
        bool cockpitVisible;
        bool loggedActive;
        bool hasFixedYaw;
        float lastFixedYaw;
        float lastFixedThrottle;
        float fallbackClockSec;

        public CI109CockpitDials(CI109AircraftController owner) : base(owner, "CockpitDials")
        {
            EnsureConfig();
        }

        internal static void EnsureConfig()
        {
            if (Switch != null) return;
            Switch = CI109Plugin.BindSwitch("Features", "CockpitDials", true,
                "CI-109 visual effect (L92): functional cockpit analog dials (ASI, ALT, RPM/Boost, Temp/Fuel, Oil, Clock, O2), overhead compass, advisory annunciators, AoA indexer and rudder pedals. Off = static cockpit needles.");
        }

        public override bool Enabled =>
            CI109Plugin.On(Switch) && (owner.Mode == CI109SimMode.Local || owner.Mode == CI109SimMode.Remote);

        internal void ApplySwitch()
        {
            if (!CI109Plugin.On(Switch)) RestoreNative();
            else if (cockpitVisible) EnsureBuilt();
        }

        internal void OnCockpitViewChanged(bool visible)
        {
            cockpitVisible = visible;
            if (!Enabled || Failed) return;
            if (visible && !built && !initFailed) EnsureBuilt();
            if (rootGo != null && rootGo.activeSelf != visible) rootGo.SetActive(visible);
        }

        protected internal override void OnModeChanged(CI109SimMode previous, CI109SimMode current)
        {
            if (current == CI109SimMode.Preview || current == CI109SimMode.None)
            {
                if (rootGo != null) rootGo.SetActive(false);
                return;
            }
            // Check if cockpit view is already active (e.g. spawn directly in F1 cockpit).
            CacheBaseRefs();
            if (gaugesRenderer != null && gaugesRenderer.enabled)
            {
                cockpitVisible = true;
                if (Enabled) EnsureBuilt();
            }
        }

        protected override void FixedStep(float dt)
        {
            var a = Aircraft;
            if (a == null || owner.Mode != CI109SimMode.Local)
            {
                hasFixedYaw = false;
                return;
            }
            var inp = a.GetInputs();
            if (inp != null)
            {
                lastFixedYaw = inp.yaw;
                lastFixedThrottle = inp.throttle;
                hasFixedYaw = true;
            }
        }

        protected override void FrameStep(float dt)
        {
            var a = Aircraft;
            if (a == null) return;
            fallbackClockSec += dt;

            // Lazy check in case SetCockpitRenderers ran before controller initialization.
            if (gaugesRenderer == null && !initFailed) CacheBaseRefs();
            bool vis = cockpitVisible || (gaugesRenderer != null && gaugesRenderer.enabled);
            if (!built)
            {
                if (!vis || initFailed) return;
                EnsureBuilt();
                if (!built) return;
            }
            if (rootGo != null && rootGo.activeSelf != vis) rootGo.SetActive(vis);

            // While in exterior view on the player's own aircraft, keep thermal & O2 state ticking lightly so returning to F1 is seamless.
            if (!vis && !owner.IsLocalPlayer) return;

            var tel = SampleTelemetry(a);
            CI109CockpitDialsLogic.Step(ref state, in tel, dt);

            if (!vis) return;

            ApplyNeedles();
            ApplyCompass();
            ApplyIndicators();
            ApplyPedals();

            if (!loggedActive)
            {
                loggedActive = true;
                CI109Log.Verbose($"CockpitDials active on {owner.DisplayName}: kmh={state.ReadoutKmh:F1} alt={state.ReadoutAltM:F0}m rpm={state.ReadoutRpm:F0} boost={state.ReadoutBoostAta:F2}ATA temp={state.CoolantTempC:F1}C fuel={tel.FuelFrac * 100f:F0}% oil={state.ReadoutOilBar:F1}bar tod={tel.TimeOfDayHours:F2}h gear={tel.GearState} flap={tel.FlapPos:F2}");
            }
        }

        CI109CockpitDialsLogic.Telemetry SampleTelemetry(Aircraft a)
        {
            var tel = new CI109CockpitDialsLogic.Telemetry();
            tel.Alive = !a.disabled;
            tel.SpeedMps = a.speed;
            tel.AltitudeAslM = a.transform.position.GlobalY();
            tel.HeadingDeg = a.transform.eulerAngles.y;

            // Compute aerodynamic AoA from cockpit/root velocity in aircraft body frame.
            var rb = a.rb;
            if (rb != null && a.speed > 5f)
            {
                Vector3 vLoc = a.transform.InverseTransformDirection(rb.velocity);
                tel.AoaDeg = -Mathf.Atan2(vLoc.y, Mathf.Max(vLoc.z, 0.5f)) * Mathf.Rad2Deg;
            }

            if (engine != null)
            {
                tel.EngineOperable = engine.IsOperable();
                tel.EngineRpmRatio = engine.GetRPMRatio();
                tel.StartedAmount = engine.startedAmount;
                float maxP = engine.maxPower > 1f ? engine.maxPower : 2.2e6f;
                tel.PowerRatio = owner.Mode == CI109SimMode.Local
                    ? Mathf.Clamp01(engine.currentPower / maxP)
                    : Mathf.Sqrt(Mathf.Clamp01(engine.powerRatio));
            }
            if (prop != null)
            {
                tel.PropRpmRatio = prop.GetRPMRatio();
            }

            tel.FuelFrac = a.GetFuelLevel();
            tel.GearState = (int)a.gearState;

            float maxFlap = 0f;
            if (RefFlapPos != null && flaps != null)
            {
                for (int i = 0; i < flaps.Length; i++)
                {
                    var fl = flaps[i];
                    if (fl == null) continue;
                    float fp = RefFlapPos(fl);
                    if (fp > maxFlap) maxFlap = fp;
                }
            }
            tel.FlapPos = maxFlap;

            var li = NetworkSceneSingleton<LevelInfo>.i;
            tel.TimeOfDayHours = li != null ? li.timeOfDay : (12f + fallbackClockSec / 3600f);
            tel.YawInput = hasFixedYaw ? lastFixedYaw : 0f;
            tel.ThrottleInput = hasFixedYaw ? lastFixedThrottle : 0f;
            return tel;
        }

        void ApplyNeedles()
        {
            SetNeedleAngle(D_Asi, state.AngAsi);
            SetNeedleAngle(D_AltFine, state.AngAltFine);
            SetNeedleAngle(D_AltCoarse, state.AngAltCoarse);
            SetNeedleAngle(D_Rpm, state.AngRpm);
            SetNeedleAngle(D_Boost, state.AngBoost);
            SetNeedleAngle(D_Temp, state.AngTemp);
            SetNeedleAngle(D_Fuel, state.AngFuel);
            SetNeedleAngle(D_Oil, state.AngOil);
            SetNeedleAngle(D_ClkMin, state.AngClkMin);
            SetNeedleAngle(D_ClkHr, state.AngClkHr);
            SetNeedleAngle(D_O2, state.AngO2);
        }

        void SetNeedleAngle(int idx, float angleDegCW)
        {
            var tf = needleTf[idx];
            if (tf == null) return;
            // Looking along local +Z (into dial) with +Y = 12 o'clock and +X = 3 o'clock:
            // Unity's Quaternion.Euler(0, 0, -angle) rotates +Y clockwise toward +X.
            tf.localRotation = needleBaseRot[idx] * Quaternion.Euler(0f, 0f, -angleDegCW);
        }

        void ApplyCompass()
        {
            if (compassQuadMesh == null) return;
            // Visible span 90 deg (+/-45 deg around live magnetic heading). Higher headings sit to the right so turning right
            // slides higher numerals cleanly left-to-center behind the vertical red lubber line.
            float uCenter = state.SmoothHeadingDeg / 360f;
            const float HalfSpan = 0.125f;
            float u0 = uCenter - HalfSpan;
            float u1 = uCenter + HalfSpan;
            compassUvs[0] = new Vector2(u0, 0f);
            compassUvs[1] = new Vector2(u0, 1f);
            compassUvs[2] = new Vector2(u1, 1f);
            compassUvs[3] = new Vector2(u1, 0f);
            compassQuadMesh.uv = compassUvs;
        }

        void ApplyIndicators()
        {
            SetIndicator(I_Gear, state.GearLit, new Color(0.22f, 0.92f, 0.36f, 1f));
            SetIndicator(I_Flap, state.FlapLit, new Color(0.96f, 0.70f, 0.14f, 1f));
            SetIndicator(I_Fuel, state.FuelLit, new Color(0.96f, 0.66f, 0.12f, 1f));
            SetIndicator(I_Warn, state.WarnLit, new Color(0.98f, 0.22f, 0.16f, 1f));
            SetIndicator(I_Flow, state.FlowLit, new Color(0.26f, 0.94f, 0.44f, 1f));
            SetIndicator(I_AoaFast, state.AoaFastLit, new Color(0.96f, 0.72f, 0.14f, 1f));
            SetIndicator(I_AoaOn, state.AoaOnSpeedLit, new Color(0.24f, 0.96f, 0.44f, 1f));
            SetIndicator(I_AoaSlow, state.AoaSlowLit, new Color(0.98f, 0.24f, 0.18f, 1f));
        }

        void SetIndicator(int idx, float lit, Color litColor)
        {
            var r = indicatorRenderers[idx];
            if (r == null) return;
            // Off = dark smoked cockpit glass (subtle legible tint in daylight, 0 emission); On = crisp vivid backlit glow.
            Color offBase = new Color(0.14f + litColor.r * 0.20f, 0.15f + litColor.g * 0.20f, 0.16f + litColor.b * 0.20f, 1f);
            Color baseCol = Color.Lerp(offBase, litColor, lit);
            float em = lit * 1.15f;
            Color emCol = new Color(litColor.r * em, litColor.g * em, litColor.b * em, 1f);
            Mpb.Clear();
            Mpb.SetColor(IdBaseColor, baseCol);
            Mpb.SetColor(IdColor, baseCol);
            Mpb.SetColor(IdEmissionColor, emCol);
            r.SetPropertyBlock(Mpb);
        }

        void ApplyPedals()
        {
            if (!hasPedals || pedalsPivot == null) return;
            pedalsPivot.localRotation = pedalsBaseRot * Quaternion.Euler(0f, state.SmoothYaw * CI109Config.CockpitDials.RudderPedalMaxDeg, 0f);
        }

        void CacheBaseRefs()
        {
            if (cockpitPart == null && Aircraft != null) cockpitPart = Aircraft.cockpit ?? owner.Parts.Find(CI109Names.Parts[7]);
            if (engine == null) engine = owner.Parts.FindComponent<TurbineEngine>(CI109Names.EngineCore);
            if (prop == null) prop = owner.Parts.FindComponent<ConstantSpeedProp>(CI109Names.Prop);
            if (cockpitPart == null) return;

            if (gaugesRenderer == null || oxygenFilter == null || !hasPedals)
            {
                var trs = cockpitPart.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < trs.Length; i++)
                {
                    var t = trs[i];
                    if (t == null) continue;
                    string n = t.name;
                    if (gaugesRenderer == null && string.Equals(n, "Gauges_cockpit", StringComparison.Ordinal))
                    {
                        gaugesFilter = t.GetComponent<MeshFilter>();
                        gaugesRenderer = t.GetComponent<MeshRenderer>();
                    }
                    else if (oxygenFilter == null && string.Equals(n, "Oxygen_cockpit", StringComparison.Ordinal))
                    {
                        oxygenFilter = t.GetComponent<MeshFilter>();
                    }
                    else if (!hasPedals && n.EndsWith("Pedals_Pivot", StringComparison.Ordinal))
                    {
                        pedalsPivot = t;
                        pedalsBaseRot = t.localRotation;
                        hasPedals = true;
                    }
                }
            }
            if ((flaps == null || flaps.Length == 0) && Aircraft != null)
            {
                var found = new List<HighLiftDevice>(4);
                var onRoot = Aircraft.GetComponentsInChildren<HighLiftDevice>(true);
                for (int i = 0; i < onRoot.Length; i++)
                    if (onRoot[i] != null && !found.Contains(onRoot[i])) found.Add(onRoot[i]);
                var lookup = Aircraft.partLookup;
                if (lookup != null)
                {
                    for (int i = 0; i < lookup.Count; i++)
                    {
                        var part = lookup[i];
                        if (part == null) continue;
                        var inPart = part.GetComponentsInChildren<HighLiftDevice>(true);
                        for (int j = 0; j < inPart.Length; j++)
                            if (inPart[j] != null && !found.Contains(inPart[j])) found.Add(inPart[j]);
                    }
                }
                if (found.Count > 0) flaps = found.ToArray();
            }
        }

        void EnsureBuilt()
        {
            if (built || initFailed) return;
            CacheBaseRefs();
            if (cockpitPart == null || gaugesFilter == null || gaugesRenderer == null)
            {
                initFailed = true;
                CI109Log.WarnOnce("cockpitdials:nomesh", "CockpitDials: CI109_cockpit or Gauges_cockpit missing; dials stay static.");
                return;
            }

            var mats = gaugesRenderer.sharedMaterials;
            Material litMat = (mats != null && mats.Length > 1) ? mats[1] : gaugesRenderer.sharedMaterial;
            if (litMat == null)
            {
                initFailed = true;
                CI109Log.WarnOnce("cockpitdials:nomat", "CockpitDials: InstrumentLit material missing; dials stay static.");
                return;
            }

            // 1. Strip ONLY the static baked needle triangles from Gauges_cockpit and Oxygen_cockpit into cached meshes.
            origGaugesMesh = gaugesFilter.sharedMesh;
            if (origGaugesMesh != null && origGaugesMesh.isReadable)
            {
                var stripped = GetOrBuildStrippedMesh(origGaugesMesh);
                if (stripped != null) gaugesFilter.sharedMesh = stripped;
            }
            if (oxygenFilter != null)
            {
                origOxygenMesh = oxygenFilter.sharedMesh;
                if (origOxygenMesh != null && origOxygenMesh.isReadable)
                {
                    var strippedO2 = GetOrBuildStrippedMesh(origOxygenMesh);
                    if (strippedO2 != null) oxygenFilter.sharedMesh = strippedO2;
                }
            }

            EnsureSharedOverlays(litMat);

            Transform host = cockpitPart.transform;
            int layer = gaugesRenderer.gameObject.layer;

            rootGo = new GameObject("CockpitDialsRoot");
            rootGo.layer = layer;
            rootGo.transform.SetParent(host, false);
            rootGo.transform.localPosition = Vector3.zero;
            rootGo.transform.localRotation = Quaternion.identity;
            rootGo.transform.localScale = Vector3.one;

            // 2. Build all 11 animated needles (exact native CI109_InstrumentLit material + needle/needle_y swatch UVs).
            Vector3 pn = CI109Config.CockpitDials.PanelNormal.normalized;
            Vector3 pu = CI109Config.CockpitDials.PanelUp.normalized;
            float d1 = CI109Config.CockpitDials.NeedlePrimaryOffsetM;
            float d2 = CI109Config.CockpitDials.NeedleSecondaryOffsetM;

            BuildNeedle(D_Asi, "DialNeedle_ASI", CI109Config.CockpitDials.PosAsi, pn, pu, CI109Config.CockpitDials.RadiusAsi, d1, true, litMat, layer);
            BuildNeedle(D_AltFine, "DialNeedle_ALT_Fine", CI109Config.CockpitDials.PosAlt, pn, pu, CI109Config.CockpitDials.RadiusAlt, d1, true, litMat, layer);
            BuildNeedle(D_AltCoarse, "DialNeedle_ALT_Coarse", CI109Config.CockpitDials.PosAlt, pn, pu, CI109Config.CockpitDials.RadiusAlt, d2, false, litMat, layer);
            BuildNeedle(D_Rpm, "DialNeedle_RPM", CI109Config.CockpitDials.PosRpm, pn, pu, CI109Config.CockpitDials.RadiusRpm, d1, true, litMat, layer);
            BuildNeedle(D_Boost, "DialNeedle_Boost", CI109Config.CockpitDials.PosRpm, pn, pu, CI109Config.CockpitDials.RadiusRpm, d2, false, litMat, layer);
            BuildNeedle(D_Temp, "DialNeedle_Temp", CI109Config.CockpitDials.PosEng, pn, pu, CI109Config.CockpitDials.RadiusEng, d1, true, litMat, layer);
            BuildNeedle(D_Fuel, "DialNeedle_Fuel", CI109Config.CockpitDials.PosEng, pn, pu, CI109Config.CockpitDials.RadiusEng, d2, false, litMat, layer);
            BuildNeedle(D_Oil, "DialNeedle_Oil", CI109Config.CockpitDials.PosOil, pn, pu, CI109Config.CockpitDials.RadiusOil, d1, true, litMat, layer);
            BuildNeedle(D_ClkMin, "DialNeedle_ClkMin", CI109Config.CockpitDials.PosClk, pn, pu, CI109Config.CockpitDials.RadiusClk, d1, true, litMat, layer);
            BuildNeedle(D_ClkHr, "DialNeedle_ClkHr", CI109Config.CockpitDials.PosClk, pn, pu, CI109Config.CockpitDials.RadiusClk, d2, false, litMat, layer);
            BuildNeedle(D_O2, "DialNeedle_O2", CI109Config.CockpitDials.PosO2, Vector3.up, Vector3.forward, CI109Config.CockpitDials.RadiusO2, d1, true, litMat, layer);

            // 3. Build live scrolling overhead standby magnetic compass card + red vertical lubber line.
            if (compassMat != null && lubberMat != null)
            {
                BuildCompass(layer);
            }

            // 4. Build live 2x2 advisory annunciators (GEAR/FLAP/FUEL/WARN), O2 FLOW blinker & 3-zone AoA indexer pod.
            if (indicatorMat != null)
            {
                float aw = CI109Config.CockpitDials.AnnunW;
                float ah = CI109Config.CockpitDials.AnnunH;
                BuildIndicator(I_Gear, "Annun_GEAR", CI109Config.CockpitDials.PosAnnunGear + pn * 0.00025f, pn, pu, aw, ah, 0, layer);
                BuildIndicator(I_Flap, "Annun_FLAP", CI109Config.CockpitDials.PosAnnunFlap + pn * 0.00025f, pn, pu, aw, ah, 1, layer);
                BuildIndicator(I_Fuel, "Annun_FUEL", CI109Config.CockpitDials.PosAnnunFuel + pn * 0.00025f, pn, pu, aw, ah, 2, layer);
                BuildIndicator(I_Warn, "Annun_WARN", CI109Config.CockpitDials.PosAnnunWarn + pn * 0.00025f, pn, pu, aw, ah, 3, layer);
                BuildIndicator(I_Flow, "Annun_O2Flow", CI109Config.CockpitDials.PosO2Flow, Vector3.up, Vector3.forward,
                    CI109Config.CockpitDials.O2FlowW, CI109Config.CockpitDials.O2FlowH, 4, layer);

                Vector3 an = CI109Config.CockpitDials.AoaNormal.normalized;
                Vector3 au = CI109Config.CockpitDials.AoaUp.normalized;
                float aoaW = CI109Config.CockpitDials.AoaW;
                float aoaSubH = CI109Config.CockpitDials.AoaH / 3f;
                Vector3 aoaC = CI109Config.CockpitDials.PosAoaPod + an * 0.00025f;
                BuildIndicator(I_AoaFast, "AoaZone_Fast", aoaC + au * aoaSubH, an, au, aoaW, aoaSubH, 5, layer);
                BuildIndicator(I_AoaOn, "AoaZone_OnSpeed", aoaC, an, au, aoaW, aoaSubH, 6, layer);
                BuildIndicator(I_AoaSlow, "AoaZone_Slow", aoaC - au * aoaSubH, an, au, aoaW, aoaSubH, 7, layer);
            }

            bool vis = cockpitVisible || gaugesRenderer.enabled;
            rootGo.SetActive(vis);
            built = true;
            CI109Log.Verbose($"CockpitDials built on {owner.DisplayName} (11 needles, compass, 4 annunciators, AoA pod, O2 flow, flaps={flaps.Length}, pedals={hasPedals}).");
        }

        void BuildNeedle(int idx, string name, Vector3 faceCentre, Vector3 normal, Vector3 up, float faceRadius, float depthOffset, bool primary, Material litMat, int layer)
        {
            var go = new GameObject(name);
            go.layer = layer;
            var tf = go.transform;
            tf.SetParent(rootGo.transform, false);
            tf.localPosition = faceCentre + normal * depthOffset;
            Quaternion baseRot = Quaternion.LookRotation(-normal, up);
            tf.localRotation = baseRot;
            tf.localScale = Vector3.one;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = GetOrBuildNeedleMesh(faceRadius, primary);
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = litMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

            needleTf[idx] = tf;
            needleBaseRot[idx] = baseRot;
        }

        void BuildCompass(int layer)
        {
            Vector3 c = CI109Config.CockpitDials.PosCompass;
            float w = CI109Config.CockpitDials.CompassW;
            float h = CI109Config.CockpitDials.CompassH;
            Quaternion baseRot = Quaternion.LookRotation(Vector3.forward, Vector3.up); // -Z faces pilot, +Y up, +X right

            // Scrolling magnetic heading ribbon quad
            var go = new GameObject("CompassCard");
            go.layer = layer;
            go.transform.SetParent(rootGo.transform, false);
            go.transform.localPosition = c;
            go.transform.localRotation = baseRot;
            go.transform.localScale = new Vector3(w, h, 1f);

            compassQuadMesh = CreateQuadMesh("CompassCard_Mesh", 0f, 0f, 0.25f, 1f);
            go.AddComponent<MeshFilter>().sharedMesh = compassQuadMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = compassMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            // Crisp red vertical lubber bar sitting 0.35 mm in front of the scrolling card
            var lgo = new GameObject("CompassLubber");
            lgo.layer = layer;
            lgo.transform.SetParent(rootGo.transform, false);
            lgo.transform.localPosition = c + new Vector3(0f, 0f, -0.00035f);
            lgo.transform.localRotation = baseRot;
            lgo.transform.localScale = new Vector3(0.0014f, h * 0.96f, 1f);
            lgo.AddComponent<MeshFilter>().sharedMesh = GetUnitQuadMesh();
            var lmr = lgo.AddComponent<MeshRenderer>();
            lmr.sharedMaterial = lubberMat;
            lmr.shadowCastingMode = ShadowCastingMode.Off;
            lmr.receiveShadows = false;
            lmr.lightProbeUsage = LightProbeUsage.Off;
            lmr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        void BuildIndicator(int idx, string name, Vector3 pos, Vector3 normal, Vector3 up, float w, float h, int cellIndex, int layer)
        {
            // 4x2 atlas cell UVs with 2 px inset so neighboring cells never bleed under bilinear filtering
            int col = cellIndex & 3;
            int row = cellIndex >> 2;
            float u0 = col * 0.25f + (2f / 512f);
            float u1 = (col + 1) * 0.25f - (2f / 512f);
            float v0 = row * 0.50f + (2f / 256f);
            float v1 = (row + 1) * 0.50f - (2f / 256f);

            var go = new GameObject(name);
            go.layer = layer;
            go.transform.SetParent(rootGo.transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.LookRotation(-normal, up);
            go.transform.localScale = new Vector3(w, h, 1f);

            go.AddComponent<MeshFilter>().sharedMesh = GetOrBuildCellQuad(cellIndex, u0, v0, u1, v1);
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = indicatorMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

            indicatorRenderers[idx] = mr;
        }

        protected override void RestoreNative()
        {
            if (gaugesFilter != null && origGaugesMesh != null)
            {
                try { gaugesFilter.sharedMesh = origGaugesMesh; } catch { }
            }
            if (oxygenFilter != null && origOxygenMesh != null)
            {
                try { oxygenFilter.sharedMesh = origOxygenMesh; } catch { }
            }
            if (hasPedals && pedalsPivot != null)
            {
                try { pedalsPivot.localRotation = pedalsBaseRot; } catch { }
            }
            CleanupInstance(destroyFx: true);
        }

        protected override void ReleaseOnTeardown()
        {
            CleanupInstance(destroyFx: false);
        }

        void CleanupInstance(bool destroyFx)
        {
            if (destroyFx)
            {
                if (compassQuadMesh != null)
                {
                    try { UnityEngine.Object.Destroy(compassQuadMesh); } catch { }
                }
                if (rootGo != null)
                {
                    try { UnityEngine.Object.Destroy(rootGo); } catch { }
                }
            }
            compassQuadMesh = null;
            rootGo = null;
            for (int i = 0; i < NeedleCount; i++) needleTf[i] = null;
            for (int i = 0; i < IndicatorCount; i++) indicatorRenderers[i] = null;
            built = false;
            loggedActive = false;
        }

        // ---- Static mesh stripping (removes ONLY static needle triangles from Gauges_cockpit & Oxygen_cockpit) -------------

        static Mesh GetOrBuildStrippedMesh(Mesh src)
        {
            if (src == null) return null;
            if (StrippedMeshCache.TryGetValue(src, out var cached) && cached != null) return cached;

            var uv = src.uv;
            if (uv == null || uv.Length == 0) return null;

            var copy = UnityEngine.Object.Instantiate(src);
            copy.name = src.name + "_DynamicDialBase";
            copy.hideFlags = HideFlags.HideAndDontSave;

            int removed = 0;
            for (int sm = 0; sm < copy.subMeshCount; sm++)
            {
                var tris = copy.GetTriangles(sm);
                var kept = new List<int>(tris.Length);
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    int i0 = tris[i], i1 = tris[i + 1], i2 = tris[i + 2];
                    Vector2 c = (uv[i0] + uv[i1] + uv[i2]) * (1f / 3f);
                    if (IsNeedleSwatchUv(c))
                    {
                        removed++;
                        continue;
                    }
                    kept.Add(i0); kept.Add(i1); kept.Add(i2);
                }
                if (kept.Count != tris.Length)
                    copy.SetTriangles(kept, sm, calculateBounds: false);
            }
            if (removed == 0)
            {
                UnityEngine.Object.Destroy(copy);
                return null;
            }
            StrippedMeshCache[src] = copy;
            return copy;
        }

        static bool IsNeedleSwatchUv(Vector2 c)
        {
            const float Eps = 1e-4f;
            if (c.y < CI109Config.CockpitDials.SwatchNeedleV0 - Eps || c.y > CI109Config.CockpitDials.SwatchNeedleV1 + Eps)
                return false;
            return c.x >= CI109Config.CockpitDials.SwatchNeedleU0 - Eps && c.x <= CI109Config.CockpitDials.SwatchNeedleY1 + Eps;
        }

        // ---- Static procedural needle & overlay meshes / textures (created once per session) --------------------------------

        static Mesh GetOrBuildNeedleMesh(float faceRadius, bool primary)
        {
            int key = Mathf.RoundToInt(faceRadius * 10000f) * 2 + (primary ? 1 : 0);
            if (NeedleMeshCache.TryGetValue(key, out var m) && m != null) return m;

            // Exact silhouette matching mod_cockpit.py gauge(): tapered counterbalanced aviation needle pointing along +Y (12 o'clock).
            float len = faceRadius * (primary ? 0.84f : 0.60f);
            float tail = faceRadius * (primary ? 0.24f : 0.16f);
            float wd = len > 0.020f ? 0.0018f : 0.0014f;

            Vector2 uvCenter = primary
                ? new Vector2(0.5f * (CI109Config.CockpitDials.SwatchNeedleU0 + CI109Config.CockpitDials.SwatchNeedleU1),
                              0.5f * (CI109Config.CockpitDials.SwatchNeedleV0 + CI109Config.CockpitDials.SwatchNeedleV1))
                : new Vector2(0.5f * (CI109Config.CockpitDials.SwatchNeedleY0 + CI109Config.CockpitDials.SwatchNeedleY1),
                              0.5f * (CI109Config.CockpitDials.SwatchNeedleV0 + CI109Config.CockpitDials.SwatchNeedleV1));

            var verts = new Vector3[6]
            {
                new Vector3(-wd * 1.15f, -tail, 0f), // 0: tail-left
                new Vector3(-wd * 0.85f,  0f,   0f), // 1: hub-left
                new Vector3(-wd * 0.25f,  len,  0f), // 2: tip-left
                new Vector3( wd * 0.25f,  len,  0f), // 3: tip-right
                new Vector3( wd * 0.85f,  0f,   0f), // 4: hub-right
                new Vector3( wd * 1.15f, -tail, 0f), // 5: tail-right
            };
            var norms = new Vector3[6];
            var uvs = new Vector2[6];
            for (int i = 0; i < 6; i++) { norms[i] = Vector3.back; uvs[i] = uvCenter; }

            // Clockwise winding viewed from -Z (pilot side) -> front-facing normal = (0, 0, -1).
            var tris = new int[] { 1, 2, 3, 1, 3, 4, 0, 1, 4, 0, 4, 5 };

            m = new Mesh { name = "DialNeedle_Mesh_" + key, hideFlags = HideFlags.HideAndDontSave };
            m.vertices = verts;
            m.normals = norms;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateBounds();
            NeedleMeshCache[key] = m;
            return m;
        }

        static Mesh GetUnitQuadMesh()
        {
            if (unitQuadMesh != null) return unitQuadMesh;
            unitQuadMesh = CreateQuadMesh("DialUnitQuad", 0f, 0f, 1f, 1f);
            return unitQuadMesh;
        }

        static readonly Mesh[] CellQuadCache = new Mesh[8];
        static Mesh GetOrBuildCellQuad(int cellIndex, float u0, float v0, float u1, float v1)
        {
            if (CellQuadCache[cellIndex] != null) return CellQuadCache[cellIndex];
            var m = CreateQuadMesh("DialIndicatorQuad_" + cellIndex, u0, v0, u1, v1);
            CellQuadCache[cellIndex] = m;
            return m;
        }

        static Mesh CreateQuadMesh(string name, float u0, float v0, float u1, float v1)
        {
            var m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            m.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
            };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.uv = new[]
            {
                new Vector2(u0, v0),
                new Vector2(u0, v1),
                new Vector2(u1, v1),
                new Vector2(u1, v0),
            };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.RecalculateBounds();
            return m;
        }

        static void EnsureSharedOverlays(Material templateLit)
        {
            if (sharedOverlayBuilt) return;
            sharedOverlayBuilt = true;

            CreateCompassTextures(out compassBaseTex, out compassEmitTex);
            CreateIndicatorTextures(out indicatorBaseTex, out indicatorEmitTex);

            compassMat = new Material(templateLit) { name = "CockpitCompass_Mat", hideFlags = HideFlags.HideAndDontSave };
            SetTex(compassMat, compassBaseTex, compassEmitTex);
            if (compassMat.HasProperty(IdBaseColor)) compassMat.SetColor(IdBaseColor, Color.white);
            if (compassMat.HasProperty(IdColor)) compassMat.SetColor(IdColor, Color.white);
            if (compassMat.HasProperty(IdEmissionColor)) compassMat.SetColor(IdEmissionColor, new Color(0.74f, 0.72f, 0.64f, 1f));
            compassMat.enableInstancing = false;

            lubberMat = new Material(templateLit) { name = "CockpitLubber_Mat", hideFlags = HideFlags.HideAndDontSave };
            SetTex(lubberMat, Texture2D.whiteTexture, Texture2D.whiteTexture);
            var red = new Color(0.95f, 0.18f, 0.12f, 1f);
            if (lubberMat.HasProperty(IdBaseColor)) lubberMat.SetColor(IdBaseColor, red);
            if (lubberMat.HasProperty(IdColor)) lubberMat.SetColor(IdColor, red);
            if (lubberMat.HasProperty(IdEmissionColor)) lubberMat.SetColor(IdEmissionColor, new Color(0.95f, 0.14f, 0.10f, 1f));
            lubberMat.enableInstancing = false;

            indicatorMat = new Material(templateLit) { name = "CockpitIndicator_Mat", hideFlags = HideFlags.HideAndDontSave };
            SetTex(indicatorMat, indicatorBaseTex, indicatorEmitTex);
            if (indicatorMat.HasProperty(IdBaseColor)) indicatorMat.SetColor(IdBaseColor, Color.white);
            if (indicatorMat.HasProperty(IdColor)) indicatorMat.SetColor(IdColor, Color.white);
            if (indicatorMat.HasProperty(IdEmissionColor)) indicatorMat.SetColor(IdEmissionColor, Color.black);
            indicatorMat.enableInstancing = false;
        }

        static void SetTex(Material m, Texture2D baseTex, Texture2D emitTex)
        {
            if (m.HasProperty(IdBaseMap)) m.SetTexture(IdBaseMap, baseTex);
            if (m.HasProperty(IdMainTex)) m.SetTexture(IdMainTex, baseTex);
            if (m.HasProperty(IdEmissionMap)) m.SetTexture(IdEmissionMap, emitTex);
        }

        // ---- Procedural textures: 512x64 magnetic compass tape & 512x256 4x2 annunciator/AoA atlas -------------------------

        static void CreateCompassTextures(out Texture2D baseTex, out Texture2D emitTex)
        {
            const int W = 512, H = 64;
            baseTex = new Texture2D(W, H, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = "CockpitCompass_Base",
                wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            emitTex = new Texture2D(W, H, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = "CockpitCompass_Emit",
                wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var bpx = new Color[W * H];
            var epx = new Color[W * H];
            Color bg = new Color(0.05f, 0.06f, 0.07f, 1f);
            Color black = new Color(0f, 0f, 0f, 1f);
            Color fg = new Color(0.96f, 0.95f, 0.90f, 1f);
            Color tickDim = new Color(0.68f, 0.69f, 0.65f, 1f);
            for (int i = 0; i < bpx.Length; i++) { bpx[i] = bg; epx[i] = black; }

            // Graduation ticks every 10 deg (tall every 30 deg) along the bottom border of the tape
            for (int deg = 0; deg < 360; deg += 10)
            {
                int cx = Mathf.RoundToInt((deg / 360f) * W) % W;
                bool maj = (deg % 30) == 0;
                int th = maj ? 18 : 11;
                int halfW = maj ? 1 : 0;
                Color tc = maj ? fg : tickDim;
                for (int y = 4; y < 4 + th; y++)
                    for (int dx = -halfW; dx <= halfW; dx++)
                    {
                        int idx = y * W + ((cx + dx + W) % W);
                        bpx[idx] = tc;
                        epx[idx] = tc;
                    }
            }

            // Crisp cardinal & 30-degree headings across the top band: N, 3, 6, E, 12, 15, S, 21, 24, W, 30, 33
            string[] labels = { "N", "3", "6", "E", "12", "15", "S", "21", "24", "W", "30", "33" };
            for (int k = 0; k < 12; k++)
            {
                int cx = Mathf.RoundToInt((k / 12f) * W) % W;
                DrawTextCentered(bpx, W, H, cx, 42, labels[k], scaleX: 2, scaleY: 3, fg, wrapX: true);
                DrawTextCentered(epx, W, H, cx, 42, labels[k], scaleX: 2, scaleY: 3, fg, wrapX: true);
            }

            baseTex.SetPixels(bpx);
            baseTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            emitTex.SetPixels(epx);
            emitTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        }

        static void CreateIndicatorTextures(out Texture2D baseTex, out Texture2D emitTex)
        {
            const int W = 512, H = 256, CellW = 128, CellH = 128;
            baseTex = new Texture2D(W, H, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = "CockpitIndicator_Base",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            emitTex = new Texture2D(W, H, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = "CockpitIndicator_Emit",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var bpx = new Color[W * H];
            var epx = new Color[W * H];
            Color tileBg = new Color(0.10f, 0.11f, 0.12f, 1f);
            Color rimCol = new Color(0.26f, 0.28f, 0.30f, 1f);
            Color glowBg = new Color(0.14f, 0.14f, 0.14f, 1f);
            Color black = new Color(0f, 0f, 0f, 1f);

            for (int i = 0; i < bpx.Length; i++) { bpx[i] = tileBg; epx[i] = black; }

            // Subtle lens border + faint backlit diffuser on the 5 text annunciator cells (0..4)
            string[] words = { "GEAR", "FLAP", "FUEL", "WARN", "FLOW" };
            for (int cell = 0; cell < 5; cell++)
            {
                int ox = (cell & 3) * CellW;
                int oy = (cell >> 2) * CellH;
                for (int ly = 0; ly < CellH; ly++)
                {
                    for (int lx = 0; lx < CellW; lx++)
                    {
                        bool border = lx < 5 || lx >= CellW - 5 || ly < 5 || ly >= CellH - 5;
                        int idx = (oy + ly) * W + (ox + lx);
                        bpx[idx] = border ? rimCol : tileBg;
                        epx[idx] = border ? black : glowBg;
                    }
                }
                int cx = ox + CellW / 2;
                int cy = oy + CellH / 2;
                int sy = cell == 4 ? 10 : 12; // compensates for 2.9:1 / 3.6:1 physical annunciator tile aspect ratio
                DrawTextCentered(bpx, W, H, cx, cy, words[cell], scaleX: 4, scaleY: sy, Color.white, wrapX: false);
                DrawTextCentered(epx, W, H, cx, cy, words[cell], scaleX: 4, scaleY: sy, Color.white, wrapX: false);
            }

            // Cell 5 (col 1, row 1): AoA Fast downward chevron 'V'
            DrawAoaChevron(bpx, epx, W, 1 * CellW, 1 * CellH, CellW, CellH, downward: true);
            // Cell 6 (col 2, row 1): AoA On-Speed donut 'O'
            DrawAoaDonut(bpx, epx, W, 2 * CellW, 1 * CellH, CellW, CellH);
            // Cell 7 (col 3, row 1): AoA Slow upward chevron '^'
            DrawAoaChevron(bpx, epx, W, 3 * CellW, 1 * CellH, CellW, CellH, downward: false);

            baseTex.SetPixels(bpx);
            baseTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            emitTex.SetPixels(epx);
            emitTex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        }

        static void DrawAoaChevron(Color[] bpx, Color[] epx, int W, int ox, int oy, int cw, int ch, bool downward)
        {
            Color bg = new Color(0.06f, 0.07f, 0.08f, 1f);
            Color black = new Color(0f, 0f, 0f, 1f);
            float cx = cw * 0.5f, cy = ch * 0.5f;
            float ax = cw * 0.20f, bx = cw * 0.80f;
            float yTip = downward ? ch * 0.24f : ch * 0.76f;
            float yArm = downward ? ch * 0.74f : ch * 0.26f;
            for (int ly = 0; ly < ch; ly++)
            {
                for (int lx = 0; lx < cw; lx++)
                {
                    float d1 = DistToSegment(lx, ly, ax, yArm, cx, yTip);
                    float d2 = DistToSegment(lx, ly, cx, yTip, bx, yArm);
                    float d = Mathf.Min(d1, d2);
                    float mask = Mathf.Clamp01((9.5f - d) / 2.2f);
                    int idx = (oy + ly) * W + (ox + lx);
                    bpx[idx] = Color.Lerp(bg, Color.white, mask);
                    epx[idx] = Color.Lerp(black, Color.white, mask);
                }
            }
        }

        static void DrawAoaDonut(Color[] bpx, Color[] epx, int W, int ox, int oy, int cw, int ch)
        {
            Color bg = new Color(0.06f, 0.07f, 0.08f, 1f);
            Color black = new Color(0f, 0f, 0f, 1f);
            float cx = cw * 0.5f, cy = ch * 0.5f;
            float rMid = cw * 0.30f;
            for (int ly = 0; ly < ch; ly++)
            {
                for (int lx = 0; lx < cw; lx++)
                {
                    float r = Mathf.Sqrt((lx - cx) * (lx - cx) + (ly - cy) * (ly - cy));
                    float d = Mathf.Abs(r - rMid);
                    float mask = Mathf.Clamp01((9.0f - d) / 2.2f);
                    int idx = (oy + ly) * W + (ox + lx);
                    bpx[idx] = Color.Lerp(bg, Color.white, mask);
                    epx[idx] = Color.Lerp(black, Color.white, mask);
                }
            }
        }

        static float DistToSegment(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            float l2 = dx * dx + dy * dy;
            float t = l2 > 1e-5f ? Mathf.Clamp01(((px - ax) * dx + (py - ay) * dy) / l2) : 0f;
            float qx = ax + t * dx - px, qy = ay + t * dy - py;
            return Mathf.Sqrt(qx * qx + qy * qy);
        }

        // Crisp 5x7 uppercase + digit bitmap font (zero external font dependencies; Unity Texture2D y=0 is bottom!).
        static void DrawTextCentered(Color[] px, int W, int H, int cx, int cy, string text, int scaleX, int scaleY, Color col, bool wrapX)
        {
            if (string.IsNullOrEmpty(text)) return;
            int stepX = 6 * scaleX;
            int totalW = text.Length * stepX - scaleX;
            int totalH = 7 * scaleY;
            int x0 = cx - totalW / 2;
            int yTop = cy + totalH / 2 - 1;
            for (int i = 0; i < text.Length; i++)
            {
                var rows = Glyph5x7(text[i]);
                int gx = x0 + i * stepX;
                for (int r = 0; r < 7; r++)
                {
                    byte bits = rows[r];
                    for (int c = 0; c < 5; c++)
                    {
                        if ((bits & (1 << (4 - c))) == 0) continue;
                        for (int sy = 0; sy < scaleY; sy++)
                        {
                            int py = yTop - (r * scaleY + sy);
                            if (py < 0 || py >= H) continue;
                            for (int sx = 0; sx < scaleX; sx++)
                            {
                                int x = gx + c * scaleX + sx;
                                if (wrapX) x = ((x % W) + W) % W;
                                else if (x < 0 || x >= W) continue;
                                px[py * W + x] = col;
                            }
                        }
                    }
                }
            }
        }

        static byte[] Glyph5x7(char ch)
        {
            switch (ch)
            {
                case '0': return new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E };
                case '1': return new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E };
                case '2': return new byte[] { 0x0E, 0x11, 0x01, 0x06, 0x08, 0x10, 0x1F };
                case '3': return new byte[] { 0x0E, 0x11, 0x01, 0x06, 0x01, 0x11, 0x0E };
                case '4': return new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 };
                case '5': return new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E };
                case '6': return new byte[] { 0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E };
                case '7': return new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 };
                case '8': return new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E };
                case '9': return new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C };
                case 'A': return new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 };
                case 'E': return new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F };
                case 'F': return new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 };
                case 'G': return new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F };
                case 'L': return new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F };
                case 'N': return new byte[] { 0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11 };
                case 'O': return new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E };
                case 'P': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 };
                case 'R': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 };
                case 'S': return new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E };
                case 'U': return new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E };
                case 'W': return new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 };
                default:  return new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
            }
        }
    }

    /// <summary>Forwards native Aircraft.SetCockpitRenderers(bool) to CI109CockpitDials so dials build lazily on first cockpit view
    /// and toggle visibility on the exact same frame as native cockpit renderers with zero overhead on AI or exterior views.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetCockpitRenderers))]
    static class CI109Patch_CockpitRenderers
    {
        static void Postfix(Aircraft __instance, bool enabled)
        {
            if (!CI109Plugin.IsOwned(__instance)) return;
            CI109AircraftController.Get(__instance)?.OnCockpitViewChanged(enabled);
        }
    }
}
