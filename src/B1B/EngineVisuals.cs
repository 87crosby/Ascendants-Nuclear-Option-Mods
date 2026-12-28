using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace B1B
{
    // General Electric F101-GE-102, one engine. Thrust, height curve and speed knee come from Flight.cs.
    // SFC .562 dry and 2.46 lb/lbf/h in reheat give the flows in kg/s:
    // 77400 N x .562 / 3600 / 9.80665 and 136900 N x 2.46 / 3600 / 9.80665 less the dry flow.
    internal static class F101
    {
        internal const float Dry = Flight.DryThrust, Reheat = Flight.ReheatThrust;
        internal const float IdleFlow = .130f, DryFlow = 1.232f, ReheatFlow = 8.307f;
        // Same throttle gate as the stock Multirole1: dry power to .88, reheat from .90 to 1.
        internal const float Military = .88f, BurnerStart = .90f;
        internal const float IdleRpm = 1000f, FullRpm = 3000f, SpoolRate = 520f, StartRate = 180f;
        internal const float MinDensity = .05f;                 // flame-out above about 22 km
        internal const float FlameHp = 42f;
        // Nozzle, metres: hinge ring of the petals (engines_rig.HINGE_S), exit bore with the petals closed (BORE in engines.py).
        internal const float ExitStation = 33.75f, HingeStation = 32.66f, ExitBore = .510f;
    }

    internal static partial class Flight
    {
        static Mesh plumeMesh, linerMesh;
        static Material plumeMaterial, linerMaterial;
        static object plumeStage;

        // The private prefab starts with one native jet on each side. Keep those
        // components and construct the second pair, each on its own AeroPart: the inner
        // engine on engine_, the outer one on nozzle_. Every engine has its own nozzle,
        // sound, haze and critical part, so a hit stops exactly one of the four.
        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var inner = parts["engine_" + side];
            var outer = parts["nozzle_" + side];
            var donor = inner.GetComponent<Turbojet>();
            var outlet = outer.GetComponent<JetNozzle>();
            var exhaust = Read<Transform>(outlet, "thrustTransform");
            float turbineLevel = EngineSound035.Level(donor) * .55f;
            var afterburners = Read<Array>(outlet, "afterburners");
            if (afterburners.Length == 0) throw new InvalidOperationException("Missing native reheat template");
            // The donor nozzle is a flat slot, and so is its flame, which sits on the thrust
            // marker. The marker keeps its native sound, haze and failure effect.
            foreach (var burner in afterburners)
                foreach (var name in new[] { "nozzleGlowRenderer", "flameRenderer" })
                {
                    var flat = Read<Renderer>(burner, name);
                    flat.forceRenderingOff = true;
                    flat.GetComponent<MeshFilter>().sharedMesh = null;
                }
            var template = afterburners.GetValue(0);
            LoadPlume();

            void Install(UnitPart part, int index)
            {
                string id = "_" + index + "_" + side;
                var axis = RigFrames.Row("B1B_Fan" + id).pivot;
                var exit = root.TransformPoint(new Vector3(axis.x, axis.y, Rig.Datum - F101.ExitStation));
                var jet = part == inner ? donor : part.gameObject.AddComponent<Turbojet>();
                var nozzle = part == outer ? outlet : part.gameObject.AddComponent<JetNozzle>();
                EngineSound035.Turbine(jet, donor, turbineLevel);
                Put(jet, "failureMessageAudio", Read<object>(donor, "failureMessageAudio"));
                // Crew count from the left wing: 1 left outer, 2 left inner, 3 right inner, 4 right outer.
                Put(jet, "failureMessage", "ENGINE " + (sign < 0 ? 2 - index : 3 + index) + " FIRE");
                jet.maxThrust = F101.Dry;
                jet.damageFactor = 1f;
                Put(jet, "minRPM", F101.IdleRpm);
                Put(jet, "maxRPM", F101.FullRpm);
                Put(jet, "spoolRate", F101.SpoolRate);
                Put(jet, "startupRate", F101.StartRate);
                Put(jet, "maxSpeed", Flight.ThrustKnee);
                Put(jet, "throttleRemap", new Vector2(0f, F101.Military));
                Put(jet, "fuelConsumptionMin", F101.IdleFlow);
                Put(jet, "fuelConsumptionMax", F101.DryFlow);
                Put(jet, "thrustVectoring", Vector3.zero);
                Put(jet, "vectoringTransforms", Array.Empty<Transform>());
                Put(jet, "damageThreshold", F101.FlameHp);
                // The outer nacelle half hangs on the inner one, so the native detach
                // event already stops both when the inner half leaves the aircraft.
                Put(jet, "criticalParts", new[] { part });
                Put(jet, "minDensity", F101.MinDensity);
                Put(jet, "altitudeThrust", Flight.AltitudeThrust());
                Put(jet, "nozzles", new[] { nozzle });

                var thrust = part == outer ? exhaust : UnityEngine.Object.Instantiate(exhaust, part.transform, false);
                thrust.SetParent(part.transform, false);
                thrust.localScale = Vector3.one;
                thrust.name = "B1B_Thrust" + id;
                thrust.SetPositionAndRotation(exit, root.rotation);
                Put(nozzle, "part", part);
                Put(nozzle, "engine", null);
                Put(nozzle, "turbojet", jet);
                Put(nozzle, "thrustTransform", thrust);
                Put(nozzle, "thrustProportion", 1f);
                Put(nozzle, "vectorTransforms", Array.Empty<Transform>());
                foreach (var name in new[] {"failureEffect","IRMin","IRMax"})
                    Put(nozzle, name, Read<object>(outlet, name));
                var haze = Read<object>(outlet, "heatHaze");
                var shimmer = thrust.GetComponentInChildren<ParticleSystem>(true);
                if (!shimmer) throw new InvalidOperationException("Missing native heat haze");
                Put(haze, "system", shimmer);
                // The haze has a sorting layer of its own above Default. It is drawn after every flame and glow and paints the opaque
                // scene over them, so at the stock .35 the many puffs behind a lit nozzle hide the glow.
                Put(haze, "opacityMax", Read<float>(haze, "opacityMax") * .55f);
                Put(nozzle, "heatHaze", haze);

                Transform At(string label, float station)
                {
                    var node = Frame("B1B_" + label + id, part.transform);
                    node.SetPositionAndRotation(root.TransformPoint(new Vector3(axis.x, axis.y, Rig.Datum - station)), root.rotation);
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
                var fx = part.gameObject.AddComponent<EngineVisuals>();
                fx.aircraft = root.GetComponent<Aircraft>();
                fx.engine = part;
                fx.jet = jet;
                fx.nozzle = nozzle;
                fx.sign = sign;
                fx.phase = 1.32f * index + .71f * sign;
                fx.fan = Rigging.Node("B1B_Fan" + id);
                fx.turbine = Rigging.Node("B1B_Turbine" + id);
                fx.plume = At("Plume", F101.ExitStation);
                // The game writes the flame's own scale. The fit goes on this parent.
                fx.fit = Frame("B1B_Fit" + id, fx.plume);
                fx.flame = Surface(Frame("B1B_Flame" + id, fx.fit), plumeMesh, plumeMaterial);
                fx.flame.enabled = false;
                fx.core = Surface(At("Liner", F101.ExitStation), linerMesh, linerMaterial);
                fx.petals = Nozzles.Install(root, part, index, side, out fx.opening);

                var burners = Array.CreateInstance(afterburners.GetType().GetElementType(), 1);
                var burner = Activator.CreateInstance(template.GetType(), true);
                foreach (var field in new[] { "IRIntensity", "smoothing" }) Put(burner, field, Read<object>(template, field));
                // Flame brightness and temperature belong to the round Fighter1 mesh and material.
                foreach (var field in new[] { "flameBrightness", "temperature" }) Put(burner, field, Read<object>(plumeStage, field));
                Put(burner, "thrustDirection", thrust);
                Put(burner, "throttleStart", F101.BurnerStart);
                Put(burner, "throttleEnd", 1f);
                Put(burner, "thrust", F101.Reheat);
                Put(burner, "fuelConsumption", F101.ReheatFlow);
                EngineSound035.Reheat(burner, template, part == outer ? null : thrust.gameObject);
                Put(burner, "flameRenderer", fx.flame);
                Put(burner, "nozzleGlowRenderer", fx.core);
                // The game writes white times this into the liner on every physics step, EngineVisuals the final colour before the
                // picture. Both agree at full reheat, so a camera that renders in between never finds the glow black.
                Put(burner, "nozzleGlowBrightness", EngineVisuals.Glow);
                burners.SetValue(burner, 0);
                Put(nozzle, "afterburners", burners);
            }
            Install(inner, 0);
            Install(outer, 1);

            // The game shifts and mutes only the sources in this list (fly-by pitch, silence ahead of the Mach cone).
            // The list is serialized, so each spawned aircraft gets its own.
            var heard = Read<List<AudioSource>>(root.GetComponent<Aircraft>(), "dopplerSounds");
            heard.RemoveAll(s => !s);
            foreach (var part in new[] { inner, outer })
                foreach (var source in part.GetComponentsInChildren<AudioSource>(true))
                    if (source.GetComponentInParent<UnitPart>(true) == part && !heard.Contains(source)) heard.Add(source);
        }

        // The stock round reheat flame (Fighter1, radius .570 m, .81 to 7.94 m behind its
        // nozzle pivot) replaces the flat one of the donor. Mesh and material are the game's.
        static void LoadPlume()
        {
            if (plumeMesh) return;
            var source = Resources.FindObjectsOfTypeAll<AircraftDefinition>().FirstOrDefault(d => d && d.jsonKey == "Fighter1" && d.unitPrefab);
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
            var mat = new Material(stock) { name = "B1B_HotLiner" };
            foreach (var name in new[] { "_BaseMap", "_BaseColor", "_EmissionMap", "_EmissionColor" })
                if (!mat.HasProperty(name)) throw new InvalidOperationException("Stock nozzle glow " + stock.shader.name + " has no " + name);
            mat.shaderKeywords = new[] { "_EMISSION", "_SURFACE_TYPE_TRANSPARENT", "_SPECULARHIGHLIGHTS_OFF", "_ENVIRONMENTREFLECTIONS_OFF" };
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)BlendMode.One);
            mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); mat.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", (float)CullMode.Off);
            mat.renderQueue = stock.renderQueue;
            mat.SetShaderPassEnabled("ShadowCaster", false);
            const int w = 96, h = 128;
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "B1B_HotLiner", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float v = y / (h - 1f), turn = 2f * Mathf.PI * x / w;
                    // Flame-holder face, then a wall that cools towards the lips with cooling-slot bands.
                    float face = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.24f, .34f, v));
                    float gutter = .74f + .26f * Mathf.Pow(Mathf.Cos(6f * turn), 2) * Mathf.SmoothStep(0f, 1f, v * 5f);
                    float wall = Mathf.Lerp(.62f, .10f, Mathf.InverseLerp(.30f, 1f, v)) * (.86f + .14f * Mathf.Cos(64f * v)) * (.90f + .10f * Mathf.Cos(12f * turn));
                    var c = Color.Lerp(new Color(1f, .34f, .067f), new Color(1f, .42f, .11f), face);     // linear, at full reheat
                    c.a = Mathf.Max(face * gutter, wall);
                    texture.SetPixel(x, y, c);
                }
            texture.Apply(true, true);
            mat.SetTexture("_BaseMap", texture);            // its alpha weights the glow, the black base takes no light
            mat.SetTextureScale("_BaseMap", Vector2.one); mat.SetTextureOffset("_BaseMap", Vector2.zero);
            mat.SetTexture("_EmissionMap", texture);
            mat.SetColor("_BaseColor", new Color(0, 0, 0, 1));
            mat.SetColor("_EmissionColor", Color.black);
            return mat;
        }
    }

    // One per engine, on the part that carries it. Reads the native engine, turns the
    // rotors, opens the petals and seats the native flame. It never writes thrust or fuel.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbojet jet;
        public JetNozzle nozzle;
        public UnitPart engine;
        public Transform fan, turbine, plume, fit;
        public Renderer core, flame;
        public Nozzles petals;
        public int sign;
        public float phase, spool, reheat, aperture;
        public float opening;                       // growth of the exit radius at full aperture
        float coast, fanPhase, turbinePhase, heat, shaped = -1f, smoke;
        Mesh liner;
        Material hot;
        Vector3[] rest, pose;
        static int smokeId = -1;
        static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        // Emission at full reheat: the flame holder peaks at 5 / 2.1 / .55 (red, green, blue). The stock glow peaks at 1.2 to 1.6 with nearly
        // as much green as red, the FB-62 at 12 / 7.4 / 3.8. At 2.4 the haze and the daylight exposure would leave a dull brown (calculated).
        internal const float Glow = 5f;
        static readonly Color Ember = new Color(1f, .216f, .071f);      // share of the full colour that a barely warm liner shows
        // Stock flame mesh: first ring .814 m behind its origin, largest radius .570 m.
        const float FlameStart = .814f, FlameRadius = .570f, Inset = .12f;
        // Faint grey exhaust at high dry power near the ground, none in reheat.
        const float ParkedOpen = .92f;
        bool settled;
        const float SmokeOpacity = .045f, SmokeRate = 9f, SmokeCeiling = 3000f;

        void Start()
        {
            // The private copy that the game's burner writes to as well: one material, no property block above it.
            hot = core.material;
            var filter = core.GetComponent<MeshFilter>();
            liner = Instantiate(filter.sharedMesh);     // private copy, reshaped with the petals
            liner.MarkDynamic();
            rest = liner.vertices;
            pose = (Vector3[])rest.Clone();
            filter.sharedMesh = liner;
        }
        void OnDestroy()
        {
            if (liner) Destroy(liner);
            if (hot) Destroy(hot);
        }

        void LateUpdate()
        {
            if (!fan || !turbine || !fit || !core || !flame) return;
            float dt = Time.deltaTime;
            bool live = aircraft && engine && !engine.IsDetached() && jet && nozzle && jet.isActiveAndEnabled;
            float rpm = live ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            spool = rpm;
            // Rotors run down slowly by themselves after a flame-out or a separation. The visual
            // rate is compressed so that blades stay readable and never seem to turn backwards.
            coast = Mathf.MoveTowards(coast, rpm, dt * (rpm > coast ? 2f : .11f));
            if (coast > .001f)
            {
                fanPhase = Mathf.Repeat(fanPhase + coast * Mathf.Min(dt * 560f, 6.1f), 360f);
                turbinePhase = Mathf.Repeat(turbinePhase + coast * Mathf.Min(dt * 760f, 8.3f), 360f);
                fan.localRotation = Quaternion.Euler(fanPhase, 0f, 0f);
                turbine.localRotation = Quaternion.Euler(turbinePhase, 0f, 0f);
            }
            bool lit = live && aircraft.Ignition;
            reheat = lit ? Mathf.Clamp01(nozzle.GetTotalThrust() / F101.Reheat) : 0f;
            // F101 schedule: part open at flight idle for low thrust, smallest at military power, wide in reheat. Wide open too
            // with the engine stopped and at ground idle, as every parked aircraft shows (refs 57 and 59).
            float idle = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, .85f, rpm));
            bool parked = aircraft && aircraft.gearDeployed && aircraft.radarAlt < .6f;
            float target = Mathf.Max(reheat, (lit && !parked ? .30f : ParkedOpen) * idle);
            if (dt > 0f && !settled) { settled = true; aperture = target; }      // no movement in the first picture
            aperture = Mathf.MoveTowards(aperture, target, dt * (target > aperture ? 1.9f : 1.1f));
            if (petals) petals.Set(aperture);
            if (Mathf.Abs(shaped - aperture) > .004f) Shape();

            float ripple = Mathf.Sin(19f * Time.time + phase) * .6f + Mathf.Sin(31f * Time.time + 2.3f * phase) * .4f;
            float glow = reheat + (lit ? .045f * rpm * rpm : 0f);
            heat = Mathf.Lerp(heat, glow, 1f - Mathf.Exp(-dt * (glow > heat ? 9f : 1.6f)));
            core.enabled = heat > .002f;
            if (core.enabled)
            {
                var tint = Color.Lerp(Ember, Color.white, Mathf.Sqrt(Mathf.Clamp01(heat)));
                hot.SetColor(Emission, tint * (heat * Glow * (1f + .055f * ripple)));
            }
            if (reheat > .005f)
            {
                float length = .50f + .50f * reheat;
                float radius = (F101.ExitBore + opening * aperture) * .98f / FlameRadius;
                fit.localScale = new Vector3(radius, radius, length);
                fit.localPosition = new Vector3(0f, 0f, FlameStart * length + Inset);
            }
            if (lit && rpm > .72f && reheat < .05f) Smoke(rpm, dt);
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

        // Every ring moves out with the petals: nothing at the hinge ring, all of it at the lips.
        void Shape()
        {
            shaped = aperture;
            float grow = opening * aperture;
            const float reach = F101.ExitStation - F101.HingeStation;
            for (int i = 0; i < rest.Length; i++)
            {
                var p = rest[i];
                float r = Mathf.Sqrt(p.x * p.x + p.y * p.y), share = Mathf.Clamp01(1f - p.z / reach);
                float k = r > .3f ? 1f + grow * share / r : 1f;
                pose[i] = new Vector3(p.x * k, p.y * k, p.z);
            }
            liner.vertices = pose;
            liner.RecalculateBounds();
        }

        // (forward of the exit, radius): flame-holder face, augmentor wall to the hinge ring, petals with their throat. It stays
        // about 6 mm inside the drawn afterburner liner and the petals' gas side (BORE in Source/Art/engines.py).
        internal static Mesh Liner()
        {
            var rings = new[] { new Vector2(3.02f, .06f), new Vector2(3.00f, .30f), new Vector2(2.97f, .578f), new Vector2(2.70f, .596f),
                new Vector2(F101.ExitStation - F101.HingeStation, .620f), new Vector2(.95f, .589f), new Vector2(.83f, .539f), new Vector2(.71f, .497f),
                new Vector2(.61f, .486f), new Vector2(.37f, .490f), new Vector2(.03f, .504f) };
            var height = new[] { 0f, .14f, .26f, .33f, .60f, .65f, .70f, .74f, .78f, .87f, 1f };
            const int slices = 40, stride = slices + 1;
            var vertices = new Vector3[rings.Length * stride];
            var uv = new Vector2[vertices.Length];
            var triangles = new List<int>();
            for (int i = 0; i < rings.Length; i++)
                for (int j = 0; j <= slices; j++)
                {
                    float u = (float)j / slices, a = u * 2f * Mathf.PI;
                    int k = i * stride + j;
                    vertices[k] = new Vector3(rings[i].y * Mathf.Cos(a), rings[i].y * Mathf.Sin(a), rings[i].x);
                    uv[k] = new Vector2(u, height[i]);
                    if (j == slices || i == rings.Length - 1) continue;
                    triangles.AddRange(new[] { k, k + 1, k + stride, k + stride, k + 1, k + stride + 1 });
                }
            var mesh = new Mesh { name = "B1B_HotLiner", vertices = vertices, uv = uv, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;                                // stays readable, each engine reshapes a copy
        }
    }
}
