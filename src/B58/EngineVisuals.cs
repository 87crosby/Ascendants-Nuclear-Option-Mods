using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace B58
{
    // General Electric J79-GE-5, one engine of four. Thrust, height curve and speed knee come from Flight.cs, the growth of reheat with speed from
    // ReheatBonus (FlightLimits.cs). Fuel flows in kg/s, dry as the real engine, reheat below its 3.8: 98 minutes at full dry thrust and 32 in full
    // reheat on 26 t.
    internal static class J79
    {
        internal const float Dry = Flight.DryThrust, Reheat = Flight.ReheatThrust;
        internal const float IdleFlow = .14f, DryFlow = 1.1f, ReheatFlow = 2.3f;         // the reheat flow comes on top of the dry one
        // Same throttle gate as the stock Multirole1: dry power to .88, reheat from .90 to 1.
        internal const float Military = .88f, BurnerStart = .90f;
        internal const float IdleRpm = 1000f, FullRpm = 3000f, SpoolRate = 420f, StartRate = 150f;
        internal const float MinDensity = .05f;                 // flame-out above about 22 km
        internal const float FlameHp = 42f;
        // Metres behind the intake lip, along the body: fan, exhaust exit (engines_rig.FAN_T, EXIT_T). Hinge ring of the petals; narrowest exit bore, petals closed and open.
        internal const float FanStation = 1.87f, ExitStation = 7.30f, HingeStation = 6.66f, ExitBore = .298f, ExitOpen = .392f;
    }

    internal static partial class Flight
    {
        static Mesh plumeMesh, linerMesh;
        internal static Material plumeMaterial;
        static Material linerMaterial;
        static object plumeStage;

        // The donor has one native jet a side: Turbojet on engineI_, JetNozzle on nozzleI_. The outer engine is a second pair of the same components on engineO_ and
        // nozzleO_. The loss of the engine, of its nozzle or of its intake stops this engine only.
        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var donor = parts["engineI_" + side].GetComponent<Turbojet>();
            var outlet = parts["nozzleI_" + side].GetComponent<JetNozzle>();
            if (!donor || !outlet) throw new InvalidOperationException("The donor has no native engine on side " + side);
            var exhaust = Read<Transform>(outlet, "thrustTransform");
            float turbineLevel = EngineSound035.Level(donor) * .55f;            // two jets of the donor became four
            var afterburners = Read<Array>(outlet, "afterburners");
            if (afterburners.Length != 1) throw new InvalidOperationException("One reheat stage expected on the donor nozzle, found " + afterburners.Length);
            // The donor nozzle is a flat slot, and so is its flame, which sits on the thrust
            // marker. The marker keeps its native sound, haze and failure effect.
            foreach (var stage in afterburners)
                foreach (var name in new[] { "nozzleGlowRenderer", "flameRenderer" })
                {
                    var flat = Read<Renderer>(stage, name);
                    flat.forceRenderingOff = true;
                    flat.GetComponent<MeshFilter>().sharedMesh = null;
                }
            var template = afterburners.GetValue(0);
            float hazeLevel = Read<float>(Read<object>(outlet, "heatHaze"), "opacityMax") * .55f;
            LoadPlume();

            // The outer pair is built first: it copies the outlet of the donor before the inner pair changes it.
            Install("O", sign < 0 ? 1 : 4);
            Install("I", sign < 0 ? 2 : 3);
            Heard();

            void Install(string pod, int number)
            {
                string id = "_" + pod + "_" + side, slot = pod + "_" + side;     // rig rows B58_Fan_O_L, parts engineO_L
                bool own = pod == "I";                          // this one keeps the components of the donor
                var core = parts["engine" + slot];
                var tail = parts["nozzle" + slot];
                var jet = own ? donor : core.gameObject.AddComponent<Turbojet>();
                var nozzle = own ? outlet : tail.gameObject.AddComponent<JetNozzle>();
                // The nacelles climb aft: the row of the fan points aft along the axis.
                var row = RigFrames.Row("B58_Fan" + id);
                var level = root.rotation * Quaternion.LookRotation(-row.axis);
                Vector3 On(float station) => root.TransformPoint(row.pivot + row.axis * ((station - J79.FanStation) / -row.axis.z));
                EngineSound035.Turbine(jet, donor, turbineLevel);
                Put(jet, "failureMessageAudio", Read<object>(donor, "failureMessageAudio"));
                // Crew count from the left: 1 left outer, 2 left inner, 3 right inner, 4 right outer.
                Put(jet, "failureMessage", "ENGINE " + number + " FIRE");
                jet.maxThrust = J79.Dry;
                jet.damageFactor = 1f;
                Put(jet, "minRPM", J79.IdleRpm);
                Put(jet, "maxRPM", J79.FullRpm);
                Put(jet, "spoolRate", J79.SpoolRate);
                Put(jet, "startupRate", J79.StartRate);
                Put(jet, "maxSpeed", Flight.ThrustKnee);
                Put(jet, "throttleRemap", new Vector2(0f, J79.Military));
                Put(jet, "fuelConsumptionMin", J79.IdleFlow);
                Put(jet, "fuelConsumptionMax", J79.DryFlow);
                Put(jet, "thrustVectoring", Vector3.zero);
                Put(jet, "vectoringTransforms", Array.Empty<Transform>());
                Put(jet, "damageThreshold", J79.FlameHp);
                Put(jet, "criticalParts", new[] { core, tail, parts["intake" + slot] });       // the first names the aircraft
                Put(jet, "minDensity", J79.MinDensity);
                Put(jet, "altitudeThrust", Flight.AltitudeThrust());
                Put(jet, "nozzles", new[] { nozzle });

                var thrust = own ? exhaust : UnityEngine.Object.Instantiate(exhaust, tail.transform, false);
                thrust.SetParent(tail.transform, false);
                thrust.localScale = Vector3.one;
                thrust.name = "B58_Thrust" + id;
                thrust.SetPositionAndRotation(On(J79.ExitStation), level);
                Put(nozzle, "part", tail);
                Put(nozzle, "engine", null);
                Put(nozzle, "turbojet", jet);
                Put(nozzle, "thrustTransform", thrust);
                Put(nozzle, "thrustProportion", 1f);
                Put(nozzle, "vectorTransforms", Array.Empty<Transform>());
                if (!own) foreach (var name in new[] { "failureEffect", "IRMin", "IRMax" }) Put(nozzle, name, Read<object>(outlet, name));
                var haze = Read<object>(outlet, "heatHaze");
                var shimmer = thrust.GetComponentInChildren<ParticleSystem>(true);
                if (!shimmer) throw new InvalidOperationException("Missing native heat haze");
                Put(haze, "system", shimmer);
                // The haze has a sorting layer of its own above Default. It is drawn after every flame and glow and paints the opaque
                // scene over them, so at the stock .35 the many puffs behind a lit nozzle hide the glow.
                Put(haze, "opacityMax", hazeLevel);
                Put(nozzle, "heatHaze", haze);

                Transform At(string label, float station)
                {
                    var node = Frame("B58_" + label + id, tail.transform);
                    node.SetPositionAndRotation(On(station), level);
                    return node;
                }
                MeshRenderer Surface(Transform node, Mesh mesh, Material material)
                {
                    node.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var r = node.gameObject.AddComponent<MeshRenderer>();
                    r.sharedMaterial = material;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    r.lightProbeUsage = LightProbeUsage.Off;
                    r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    return r;
                }
                var fx = tail.gameObject.AddComponent<EngineVisuals>();
                fx.aircraft = root.GetComponent<Aircraft>();
                fx.engine = core; fx.carrier = tail;
                fx.jet = jet;
                fx.nozzle = nozzle;
                fx.sign = sign; fx.number = number;
                fx.phase = 1.32f * number;
                fx.fan = Rigging.Node("B58_Fan" + id);
                fx.turbine = Rigging.Node("B58_Turbine" + id);
                fx.plume = At("Plume", J79.ExitStation);
                // The game writes the flame's own scale. The fit goes on this parent.
                fx.fit = Frame("B58_Fit" + id, fx.plume);
                fx.flame = Surface(Frame("B58_Flame" + id, fx.fit), plumeMesh, plumeMaterial);
                fx.flame.enabled = false;
                fx.core = Surface(At("Liner", J79.ExitStation), linerMesh, linerMaterial);
                // The haze paints the opaque scene over everything drawn before it (on the F-15EX lit nozzles looked like copper plates), so liner and flame follow it.
                var hz = shimmer.GetComponent<ParticleSystemRenderer>();
                fx.core.sortingLayerID = fx.flame.sortingLayerID = hz.sortingLayerID;
                fx.core.sortingOrder = hz.sortingOrder + 1; fx.flame.sortingOrder = hz.sortingOrder + 2;
                fx.petals = Nozzles.Install(root, tail, pod, side);
                if (!fx.petals) throw new InvalidOperationException("The rig has no nozzle petals for engine " + number);

                var burners = Array.CreateInstance(afterburners.GetType().GetElementType(), 1);
                var burner = Activator.CreateInstance(template.GetType(), true);
                foreach (var field in new[] { "IRIntensity", "smoothing" }) Put(burner, field, Read<object>(template, field));
                // Flame brightness and temperature belong to the round Fighter1 mesh and material.
                foreach (var field in new[] { "flameBrightness", "temperature" }) Put(burner, field, Read<object>(plumeStage, field));
                Put(burner, "thrustDirection", thrust);
                Put(burner, "throttleStart", J79.BurnerStart);
                Put(burner, "throttleEnd", 1f);
                Put(burner, "thrust", J79.Reheat);
                Put(burner, "fuelConsumption", J79.ReheatFlow);
                EngineSound035.Reheat(burner, template, own ? null : thrust.gameObject);
                Put(burner, "flameRenderer", fx.flame);
                Put(burner, "nozzleGlowRenderer", fx.core);
                // The game writes white times this into the liner on every physics step, EngineVisuals the final colour before the
                // picture. Both agree at full reheat, so a camera that renders in between never finds the glow black.
                Put(burner, "nozzleGlowBrightness", EngineVisuals.Glow);
                burners.SetValue(burner, 0);
                Put(nozzle, "afterburners", burners);
            }
            void Heard()
            {
                // The game shifts and mutes only the sources in this list (fly-by pitch, silence ahead of the Mach cone).
                // The list is serialized, so each spawned aircraft gets its own.
                var heard = Read<List<AudioSource>>(root.GetComponent<Aircraft>(), "dopplerSounds");
                heard.RemoveAll(s => !s);
                foreach (var part in new[] { parts["engineI_" + side], parts["nozzleI_" + side], parts["engineO_" + side], parts["nozzleO_" + side] })
                    foreach (var source in part.GetComponentsInChildren<AudioSource>(true))
                        if (source.GetComponentInParent<UnitPart>(true) == part && !heard.Contains(source)) heard.Add(source);
            }
        }

        // The stock round reheat flame (Fighter1, radius .570 m, .81 to 7.94 m behind its
        // nozzle pivot) replaces the flat one of the donor. Mesh and material are the game's.
        static void LoadPlume()
        {
            if (plumeMesh) return;
            var source = Plugin.Book.aircraft.FirstOrDefault(d => d && d.jsonKey == "Fighter1" && d.unitPrefab);
            if (!source) throw new InvalidOperationException("Stock Fighter1 is not loaded, no round reheat flame");
            plumeStage = source.unitPrefab.GetComponentsInChildren<JetNozzle>(true)
                .Select(n => Read<Array>(n, "afterburners")).First(s => s != null && s.Length > 0).GetValue(0);
            var native = Read<Renderer>(plumeStage, "flameRenderer");
            var lit = Read<Renderer>(plumeStage, "nozzleGlowRenderer");
            if (!lit || !lit.sharedMaterial) throw new InvalidOperationException("Stock Fighter1 nozzle glow has no material");
            plumeMaterial = native.sharedMaterial;
            linerMesh = EngineVisuals.Liner();
            linerMaterial = LinerMaterial(lit.sharedMaterial);
            plumeMesh = native.GetComponent<MeshFilter>().sharedMesh;
            if (!plumeMesh || !plumeMaterial) throw new InvalidOperationException("Stock Fighter1 flame has no mesh or material");
        }

        // Added light only: the metal below stays visible through it, so nothing pops when
        // the glow starts. v = 0 at the flame holder, 1 at the petal lips. A copy of the stock Fighter1_nozzle_glow: its four
        // keywords are in the player build, highlights and reflections are off (the liner shows its own light only), and its queue
        // 3045 lies behind the flame at 3001. Changed: our map, additive, seen from both sides.
        static Material LinerMaterial(Material stock)
        {
            var mat = new Material(stock) { name = "B58_HotLiner" };
            foreach (var name in new[] { "_BaseMap", "_BaseColor", "_EmissionMap", "_EmissionColor" })
                if (!mat.HasProperty(name)) throw new InvalidOperationException("Stock nozzle glow " + stock.shader.name + " has no " + name);
            mat.shaderKeywords = new[] { "_EMISSION", "_SURFACE_TYPE_TRANSPARENT", "_SPECULARHIGHLIGHTS_OFF", "_ENVIRONMENTREFLECTIONS_OFF" };
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)BlendMode.One);
            mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); mat.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", (float)CullMode.Off);
            mat.renderQueue = stock.renderQueue;
            mat.SetShaderPassEnabled("ShadowCaster", false);
            // One petal wide, twelve times round. x = 0 is a joint: the petals meet at every 30 degrees from outboard.
            const int w = 64, h = 256;
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "B58_HotLiner", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, anisoLevel = 4 };
            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = y / (h - 1f), face = 1f - Ramp(.25f, .36f, v), centre = 1f - Ramp(0f, .22f, v), cool = Mathf.InverseLerp(.30f, 1f, v);
                float radius = v < .14f ? Mathf.Lerp(0f, .25f, v / .14f) : Mathf.LerpUnclamped(.25f, .42f, (v - .14f) / .12f);
                // Flame holder: golden core, orange rim, its three gutter rings a shade darker.
                float rings = Mathf.Min(1f, Bell(radius - .130f, .020f) + Bell(radius - .245f, .020f) + Bell(radius - .360f, .022f));
                // Wall: louvre bands in the tailpipe only, then the petals. From the side only the petals are seen, and an even glow without
                // joints made them a copper lid on the nozzle of the F-15EX. Joint: a seal strip a step below the two flaps, as wide as the drawn one in reheat.
                float wall = (.083f + .57f * Mathf.Pow(1f - cool, 1.15f)) * (1f + .10f * Mathf.Cos(64f * v) * (1f - Ramp(.52f, .60f, v)));
                float petal = Ramp(.66f, .77f, v), strip = v < .81f ? Mathf.Lerp(.4f, 2.4f, Mathf.InverseLerp(.66f, .81f, v)) : Mathf.Lerp(2.4f, 3.7f, Mathf.InverseLerp(.81f, 1f, v));
                var tone = Color.Lerp(Color.Lerp(new Color(1f, .25f, .02f), new Color(1f, .18f, .02f), cool), Color.Lerp(new Color(1f, .20f, .02f), new Color(1f, .30f, .03f), centre), face);     // linear, at full reheat
                for (int x = 0; x < w; x++)
                {
                    float turn = 30f * x / w, off = Mathf.Min(turn, 30f - turn);        // degrees
                    float bright = (.36f + .62f * centre) * (1f - .20f * rings);
                    float seam = .36f * (1f - Ramp(0f, .8f, off - strip)) + .45f * Bell(off - strip, .6f);
                    float lit = wall * (1f - petal * Mathf.Min(.75f, seam)) * (1f + .07f * petal * Mathf.Cos(48f * turn * Mathf.Deg2Rad));
                    lit *= 1f - .45f * Bell(v - .785f, .010f);          // edge of the throat
                    tone.a = Mathf.Lerp(lit, bright, face);
                    pixels[y * w + x] = tone;
                }
            }
            texture.SetPixels(pixels);
            texture.Apply(true, true);
            mat.SetTexture("_BaseMap", texture);            // its alpha weights the glow, the black base takes no light
            mat.SetTextureScale("_BaseMap", new Vector2(12f, 1f)); mat.SetTextureOffset("_BaseMap", Vector2.zero);
            mat.SetTexture("_EmissionMap", texture);
            mat.SetColor("_BaseColor", new Color(0, 0, 0, 1));
            mat.SetColor("_EmissionColor", Color.black);
            return mat;
        }
        static float Ramp(float from, float to, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, x));
        static float Bell(float x, float width) => Mathf.Exp(-x * x / (width * width));
    }

    // One per engine, on its nozzle part. Reads the native engine, turns the
    // rotors, opens the petals and seats the native flame. It never writes thrust or fuel.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbojet jet;
        public JetNozzle nozzle;
        public UnitPart engine, carrier;            // engine and the nozzle this component sits on
        public Transform fan, turbine, plume, fit;
        public Renderer core, flame;
        public Nozzles petals;
        public int sign, number;                    // side; 1 left outer, 2 left inner, 3 right inner, 4 right outer
        public float phase, spool, reheat, aperture;
        float coast, fanPhase, turbinePhase, heat, shaped = -1f, smoke;
        Mesh liner;
        Material hot, burning;
        Vector3[] pose;
        static int smokeId = -1;
        static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        // Emission at full reheat: the flame holder peaks at 2.9 / .9 / .09 (red, green, blue), the lips keep .25 of red. The game's film curve pales
        // every colour as it gets brighter, by day and by night: 12 was a white disc from straight behind, 4.5 cream. Golden as in photo 54
        // takes little green and hardly any blue. The stock glow peaks at 1.2 to 1.6.
        internal const float Glow = 3f;
        static readonly Color Ember = new Color(1f, .216f, .071f);      // share of the full colour that a barely warm liner shows
        // Stock flame mesh with its shock diamonds: first ring .814 m behind its origin with radius .524, largest radius .570 at 1.23 m. As wide as
        // the exit at .570 it stands 15 mm off the drawn petals where it starts, Inset inside the lips.
        const float FlameStart = .814f, FlameRadius = .570f, Inset = .12f;
        // Petals: wide open with the engine stopped, and at idle while the gear is down; half open at idle in flight; closed in dry power; open in reheat.
        const float ParkedOpen = .92f, FlightIdleOpen = .50f;
        // Most degrees a rotor turns between two pictures: .42 of the pitch of its closest blades (fan 32 to 44, turbine 40), so that it never seems
        // to stand or to run backwards. Rates are compressed for the same reason.
        const float FanStep = 3.9f, TurbineStep = 3.7f, FanRate = 560f, TurbineRate = 500f;
        const float Windmill = .22f;                // share of full speed at which the air alone turns a dead engine, from 260 m/s up
        const float Near = .8f, Far = .15f;         // Unit.displayDetail = 1000 m / distance: nobody sees a blade beyond Near, or smoke beyond Far
        bool settled;
        // Faint grey exhaust at high dry power near the ground, none in reheat.
        const float SmokeOpacity = .060f, SmokeRate = 9f, SmokeCeiling = 3000f;

        void Start()
        {
            // The private copy that the game's burner writes to as well: one material, no property block above it.
            hot = core.material;
            hot.SetTextureScale("_BaseMap", new Vector2(12f * sign, 1f));       // the left engine is drawn as the mirror image of the right one
            var filter = core.GetComponent<MeshFilter>();
            liner = Instantiate(filter.sharedMesh);     // private copy, reshaped with the petals
            liner.MarkDynamic();
            pose = liner.vertices;
            filter.sharedMesh = liner;
        }
        void OnDestroy()
        {
            if (liner) Destroy(liner);
            if (hot) Destroy(hot);
            if (burning) Destroy(burning);
        }

        void LateUpdate()
        {
            if (!fan || !turbine || !fit || !core || !flame) return;
            float dt = Time.deltaTime;
            bool live = aircraft && engine && !engine.IsDetached() && !carrier.IsDetached() && jet && nozzle && jet.isActiveAndEnabled;
            float rpm = live ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            spool = rpm;
            // Rotors run down slowly by themselves after a flame-out or a separation. The visual
            // rate is compressed so that blades stay readable and never seem to turn backwards.
            float turning = rpm;
            if (aircraft && engine && !engine.IsDetached()) turning = Mathf.Max(rpm, Windmill * Mathf.InverseLerp(40f, 260f, aircraft.speed));
            coast = Mathf.MoveTowards(coast, turning, dt * (turning > coast ? 2f : .11f));
            if (coast > .001f && aircraft && aircraft.displayDetail > Near)
            {
                fanPhase = Mathf.Repeat(fanPhase + coast * Mathf.Min(dt * FanRate, FanStep), 360f);
                turbinePhase = Mathf.Repeat(turbinePhase + coast * Mathf.Min(dt * TurbineRate, TurbineStep), 360f);
                fan.localRotation = Quaternion.Euler(fanPhase, 0f, 0f);
                turbine.localRotation = Quaternion.Euler(turbinePhase, 0f, 0f);
            }
            bool lit = live && aircraft.Ignition;
            reheat = lit ? Mathf.Clamp01(nozzle.GetTotalThrust() / Mathf.Max(nozzle.GetMaxThrust(), 1f)) : 0f;    // both grow with ReheatBonus
            float idle = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, .85f, rpm));
            bool clean = lit && !aircraft.gearDeployed;
            float target = Mathf.Max(reheat, (clean ? FlightIdleOpen : ParkedOpen) * idle);
            if (dt > 0f && !settled) { settled = true; aperture = target; }      // no movement in the first picture
            aperture = Mathf.MoveTowards(aperture, target, dt * (target > aperture ? 1.9f : 1.1f));
            if (petals) petals.Set(aperture);
            if (Mathf.Abs(shaped - aperture) > .004f) Shape();

            float ripple = Mathf.Sin(19f * Time.time + phase) * .6f + Mathf.Sin(31f * Time.time + 2.3f * phase) * .4f;
            float glow = reheat + (lit ? .080f * rpm * rpm : 0f);
            heat = Mathf.Lerp(heat, glow, 1f - Mathf.Exp(-dt * (glow > heat ? 9f : 1.6f)));
            core.enabled = heat > .002f;
            if (core.enabled)
            {
                var tint = Color.Lerp(Ember, Color.white, Mathf.Sqrt(Mathf.Clamp01(heat)));
                hot.SetColor(Emission, tint * (heat * Glow * (1f + .055f * ripple)));
            }
            if (reheat > .005f)
            {
                // The game gives a lit flame a material of its own and never destroys it: one more for every aircraft that has flown.
                if (!burning && flame.sharedMaterial != Flight.plumeMaterial) burning = flame.sharedMaterial;
                float length = .50f + .50f * reheat;
                float radius = Mathf.Lerp(J79.ExitBore, J79.ExitOpen, aperture) / FlameRadius;
                fit.localScale = new Vector3(radius, radius, length);
                fit.localPosition = new Vector3(0f, 0f, FlameStart * length + Inset);
            }
            if (lit && rpm > .72f && reheat < .05f && aircraft.displayDetail > Far) Smoke(rpm, dt);
        }

        void Smoke(float rpm, float dt)
        {
            smoke += dt * SmokeRate * Mathf.InverseLerp(.72f, 1f, rpm);
            if (smoke < 1f) return;
            smoke -= Mathf.Floor(smoke);
            var effects = SceneSingleton<ParticleEffectManager>.i;
            if (!effects || !engine.rb || plume.position.y - Datum.LocalSeaY > SmokeCeiling) return;
            if (smokeId < 0) smokeId = effects.GetSystemID("TireSmoke");
            effects.EmitParticles(smokeId, 1, (plume.position - plume.forward * 6f).ToGlobalPosition(),
                engine.rb.velocity * .82f - plume.forward * 22f, .25f, 1.7f, .4f, 1.5f, .4f, 1.2f, SmokeOpacity * rpm, .3f);
        }

        void Shape()
        {
            shaped = aperture;
            Place(pose, aperture);
            liner.vertices = pose;
            liner.RecalculateBounds();
        }

        // Hot liner: metres forward of the exit, radius with the petals closed, radius with the petals open. Flame-holder face, afterburner wall, then
        // the gas side of the petals with their throat, 5 to 15 mm inside the narrowest drawn metal. QA/rotors.py reads this table and measures it
        // against the art at both ends and half way. The face lies 17 mm aft of the drawn gutters: with the light behind them they
        // would stand as a black web, so the map draws them instead.
        static readonly Vector3[] Rings =
        {
            new Vector3(1.445f, 0f, 0f), new Vector3(1.44f, .25f, .25f), new Vector3(1.43f, .42f, .42f), new Vector3(1.38f, .4225f, .4225f),
            new Vector3(.96f, .431f, .431f), new Vector3(.68f, .432f, .432f), new Vector3(.64f, .4185f, .4225f), new Vector3(.58f, .389f, .405f),
            new Vector3(.51f, .3535f, .3825f), new Vector3(.44f, .319f, .3605f), new Vector3(.38f, .2965f, .343f), new Vector3(.315f, .2855f, .3385f),
            new Vector3(.24f, .287f, .3415f), new Vector3(.12f, .2905f, .3635f), new Vector3(.015f, .2935f, .383f),
        };
        static readonly float[] Heat = { 0f, .14f, .26f, .33f, .48f, .58f, .61f, .65f, .69f, .73f, .77f, .81f, .87f, .94f, 1f };     // v of the map
        const int Slices = 40;

        static void Place(Vector3[] vertices, float open)
        {
            int k = 0;
            foreach (var ring in Rings)
            {
                float r = Mathf.Lerp(ring.y, ring.z, open);
                for (int j = 0; j <= Slices; j++)
                {
                    float a = j * 2f * Mathf.PI / Slices;
                    vertices[k++] = new Vector3(r * Mathf.Cos(a), r * Mathf.Sin(a), ring.x);
                }
            }
        }

        internal static Mesh Liner()
        {
            const int stride = Slices + 1;
            var vertices = new Vector3[Rings.Length * stride];
            var uv = new Vector2[vertices.Length];
            var triangles = new List<int>();
            Place(vertices, 0f);
            for (int i = 0; i < Rings.Length; i++)
                for (int j = 0; j <= Slices; j++)
                {
                    int k = i * stride + j;
                    uv[k] = new Vector2((float)j / Slices, Heat[i]);
                    if (j == Slices || i == Rings.Length - 1) continue;
                    triangles.AddRange(new[] { k, k + 1, k + stride, k + stride, k + 1, k + stride + 1 });
                }
            var mesh = new Mesh { name = "B58_HotLiner", vertices = vertices, uv = uv, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;                                // stays readable, each engine reshapes a copy
        }
    }
}
