using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace F35A
{
    // Pratt & Whitney F135-PW-100. Thrust, height curve and speed knee come from Flight.cs, flows from rulings F39.
    internal static class F135
    {
        internal const float Dry = Flight.DryThrust, Reheat = Flight.ReheatThrust;
        internal const float IdleFlow = .25f, DryFlow = 1.9f, ReheatFlow = 7.0f;        // kg/s
        // Same throttle gate as the stock fighters: dry power to .88, reheat from .90 to 1.
        internal const float Military = .88f, BurnerStart = .90f;
        internal const float IdleRpm = 1000f, FullRpm = 3000f, SpoolRate = 900f, StartRate = 200f;
        internal const float MinDensity = .15f;                 // flame-out height of the stock fighters
        internal const float FlameHp = 50f;                     // hit points of engine or nozzle at which it stops, as on the FS-20
        internal const float InfraredIdle = 2f, InfraredFull = 6f, InfraredBurner = 4.5f;
        // Nozzle, metres: hinge ring of the petals, outer radius of the lip with the petals closed (engines_rig.py).
        internal const float ExitStation = 14.08f, HingeStation = 13.46f, HingeRadius = .588f, ExitRadius = .350f;
    }

    internal static partial class Flight
    {
        static Mesh plumeMesh, linerMesh;
        static Material plumeMaterial, linerMaterial;
        static object plumeStage;

        // The donor has one Turbojet on engine and one JetNozzle on nozzle. Both stay and get the F-35A numbers.
        static void Propulsion(Transform root, Dictionary<string, UnitPart> parts)
        {
            var core = parts["engine"];
            var tail = parts["nozzle"];
            var jet = core.GetComponent<Turbojet>();
            var nozzle = tail.GetComponent<JetNozzle>();
            if (!jet || !nozzle) throw new InvalidOperationException("The donor engine is not on engine and nozzle");
            var thrust = Read<Transform>(nozzle, "thrustTransform");
            var afterburners = Read<Array>(nozzle, "afterburners");
            if (afterburners.Length == 0) throw new InvalidOperationException("Missing native reheat template");
            // The donor flame sits on the thrust marker. The marker keeps its native haze; flame and glow are ours.
            foreach (var stock in afterburners)
                foreach (var name in new[] { "nozzleGlowRenderer", "flameRenderer" })
                {
                    var old = Read<Renderer>(stock, name);
                    if (!old) continue;
                    old.forceRenderingOff = true;
                    if (old.TryGetComponent<MeshFilter>(out var mesh)) mesh.sharedMesh = null;
                }
            var template = afterburners.GetValue(0);
            LoadPlume();

            var axis = Rigging.Node("F35A_Fan").parent.position;
            Vector3 On(float station) => root.TransformPoint(new Vector3(root.InverseTransformPoint(axis).x, root.InverseTransformPoint(axis).y, Rig.Datum - station));
            Put(jet, "failureMessage", "ENGINE FIRE");
            jet.maxThrust = F135.Dry;
            jet.damageFactor = 1f;
            Put(jet, "minRPM", F135.IdleRpm);
            Put(jet, "maxRPM", F135.FullRpm);
            Put(jet, "spoolRate", F135.SpoolRate);
            Put(jet, "startupRate", F135.StartRate);
            Put(jet, "maxSpeed", Flight.ThrustKnee);
            Put(jet, "throttleRemap", new Vector2(0f, F135.Military));
            Put(jet, "fuelConsumptionMin", F135.IdleFlow);
            Put(jet, "fuelConsumptionMax", F135.DryFlow);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", F135.FlameHp);
            Put(jet, "criticalParts", new[] { core, tail });
            Put(jet, "minDensity", F135.MinDensity);
            Put(jet, "altitudeThrust", Flight.AltitudeThrust());
            Put(jet, "nozzles", new[] { nozzle });

            thrust.SetParent(tail.transform, false);
            thrust.localScale = Vector3.one;
            thrust.name = "F35A_Thrust";
            thrust.SetPositionAndRotation(On(F135.ExitStation), root.rotation);
            Put(nozzle, "part", tail);
            Put(nozzle, "engine", null);
            Put(nozzle, "turbojet", jet);
            Put(nozzle, "thrustProportion", 1f);
            Put(nozzle, "vectorTransforms", Array.Empty<Transform>());
            Put(nozzle, "IRMin", F135.InfraredIdle);
            Put(nozzle, "IRMax", F135.InfraredFull);
            var haze = Read<object>(nozzle, "heatHaze");
            var shimmer = thrust.GetComponentInChildren<ParticleSystem>(true) ?? throw new InvalidOperationException("Missing native heat haze");
            Put(haze, "system", shimmer);
            // The haze has a sorting layer of its own above Default. It is drawn after every flame and glow and paints the opaque
            // scene over them, so at the stock .35 the many puffs behind a lit nozzle hide the glow.
            Put(haze, "opacityMax", Read<float>(haze, "opacityMax") * .55f);
            Put(nozzle, "heatHaze", haze);

            Transform At(string label, float station)
            {
                var node = Frame("F35A_" + label, tail.transform);
                node.SetPositionAndRotation(On(station), root.rotation);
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
            var fx = core.gameObject.AddComponent<EngineVisuals>();
            fx.aircraft = root.GetComponent<Aircraft>();
            fx.engine = core;
            fx.outlet = tail;
            fx.jet = jet;
            fx.nozzle = nozzle;
            fx.phase = 1.32f;
            fx.fan = Rigging.Node("F35A_Fan");
            fx.turbine = Rigging.Node("F35A_Turbine");
            fx.plume = At("Plume", F135.ExitStation);
            // The game writes the flame's own scale. The fit goes on this parent.
            fx.fit = Frame("F35A_Fit", fx.plume);
            fx.flame = Surface(Frame("F35A_Flame", fx.fit), plumeMesh, plumeMaterial);
            fx.flame.enabled = false;
            fx.core = Surface(At("Liner", F135.ExitStation), linerMesh, linerMaterial);
            fx.petals = Nozzles.Install(root, tail, out fx.opening, out fx.swing);
            InletDamage.Install(parts, jet);

            var burners = Array.CreateInstance(afterburners.GetType().GetElementType(), 1);
            var burner = Activator.CreateInstance(template.GetType(), true);
            Put(burner, "smoothing", Read<object>(template, "smoothing"));
            Put(burner, "IRIntensity", F135.InfraredBurner);
            // Flame brightness and temperature belong to the round Fighter1 mesh and material.
            foreach (var field in new[] { "flameBrightness", "temperature" }) Put(burner, field, Read<object>(plumeStage, field));
            Put(burner, "thrustDirection", thrust);
            Put(burner, "throttleStart", F135.BurnerStart);
            Put(burner, "throttleEnd", 1f);
            Put(burner, "thrust", F135.Reheat);
            Put(burner, "fuelConsumption", F135.ReheatFlow);
            EngineSound035.Reheat(burner, template, null);
            Put(burner, "flameRenderer", fx.flame);
            Put(burner, "nozzleGlowRenderer", fx.core);
            // The game writes white times this into the liner on every physics step, EngineVisuals the final colour before the
            // picture. Both agree at full reheat, so a camera that renders in between never finds the glow black.
            Put(burner, "nozzleGlowBrightness", EngineVisuals.Glow);
            burners.SetValue(burner, 0);
            Put(nozzle, "afterburners", burners);

            // The game shifts and mutes only the sources in this list (fly-by pitch, silence ahead of the Mach cone).
            // The list is serialized, so each spawned aircraft gets its own.
            var heard = Read<List<AudioSource>>(root.GetComponent<Aircraft>(), "dopplerSounds");
            heard.RemoveAll(s => !s);
            foreach (var part in new[] { core, tail })
                foreach (var source in part.GetComponentsInChildren<AudioSource>(true))
                    if (source.GetComponentInParent<UnitPart>(true) == part && !heard.Contains(source)) heard.Add(source);
        }

        // The stock round reheat flame (Fighter1, radius .570 m, .81 to 7.94 m behind its
        // nozzle pivot) replaces the one of the donor. Mesh and material are the game's.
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
            var mat = new Material(stock) { name = "F35A_HotLiner" };
            foreach (var name in new[] { "_BaseMap", "_BaseColor", "_EmissionMap", "_EmissionColor" })
                if (!mat.HasProperty(name)) throw new InvalidOperationException("Stock nozzle glow " + stock.shader.name + " has no " + name);
            mat.shaderKeywords = new[] { "_EMISSION", "_SURFACE_TYPE_TRANSPARENT", "_SPECULARHIGHLIGHTS_OFF", "_ENVIRONMENTREFLECTIONS_OFF" };
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)BlendMode.One);
            mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); mat.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", (float)CullMode.Off);
            mat.renderQueue = stock.renderQueue;
            mat.SetShaderPassEnabled("ShadowCaster", false);
            const int w = 96, h = 128;
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "F35A_HotLiner", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp };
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

    // On engine. Reads the native engine, turns the
    // rotors, opens the petals and seats the native flame. It never writes thrust or fuel.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbojet jet;
        public JetNozzle nozzle;
        public UnitPart engine, outlet;             // the core and the nozzle part that carries flame, liner and petals
        public Transform fan, turbine, plume, fit;
        public Renderer core, flame;
        public Nozzles petals;
        public float phase, spool, reheat, aperture;
        public float opening, swing;                // growth of the exit radius and turn of the petals (degrees) at full aperture
        float coast, fanPhase, turbinePhase, heat, shaped = -1f, smoke, before;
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
        // Its first ring is .524 m wide, 92 % of the largest, so it starts inside the open petals.
        const float FlameStart = .814f, FlameRadius = .570f, Inset = .05f;
        // LOD1 draws the petals closed and fixed. The drawn petals, liner and flame close over the last third of the
        // distance to it, so nothing jumps. Height and size come from the LOD group of the nozzle (Model.cs).
        const float FadeFrom = 1.5f, FadeTo = 1.03f;
        LODGroup group;
        float farHeight, drawnSize;
        // Faint grey exhaust at high dry power near the ground, none in reheat.
        const float ParkedOpen = .92f;
        bool settled;
        const float SmokeOpacity = .045f, SmokeRate = 9f, StartRate = 5f, SmokeCeiling = 3000f;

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
            group = outlet.GetComponentsInChildren<LODGroup>(true).FirstOrDefault(g => g.transform.parent == outlet.transform);
            if (!group) { Log.Warn("The nozzle has no LOD group, its petals will not close before LOD1"); return; }
            farHeight = group.GetLODs()[0].screenRelativeTransitionHeight;
            drawnSize = group.size;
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
            bool live = aircraft && engine && !engine.IsDetached() && outlet && !outlet.IsDetached() && jet && nozzle && jet.isActiveAndEnabled;
            float rpm = live ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            spool = rpm;
            // Rotors run down slowly by themselves after a flame-out or a separation. The visual
            // rate is compressed: at most a third of a blade gap per frame (20 fan blades, 15 rear vanes), so they never seem to turn backwards.
            coast = Mathf.MoveTowards(coast, rpm, dt * (rpm > coast ? 2f : .11f));
            if (coast > .001f)
            {
                fanPhase = Mathf.Repeat(fanPhase + coast * Mathf.Min(dt * 560f, 6f), 360f);
                turbinePhase = Mathf.Repeat(turbinePhase + coast * Mathf.Min(dt * 760f, 8f), 360f);
                fan.localRotation = Quaternion.Euler(fanPhase, 0f, 0f);
                turbine.localRotation = Quaternion.Euler(turbinePhase, 0f, 0f);
            }
            bool lit = live && aircraft.Ignition;
            reheat = lit ? Mathf.Clamp01(nozzle.GetTotalThrust() / F135.Reheat) : 0f;
            // Schedule: part open at flight idle for low thrust, smallest at military power, wide in reheat. Wide open too
            // with the engine stopped and at ground idle.
            float idle = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, .85f, rpm));
            bool parked = aircraft && aircraft.gearDeployed && aircraft.radarAlt < .6f;
            float target = Mathf.Max(reheat, (lit && !parked ? .30f : ParkedOpen) * idle);
            if (dt > 0f && !settled) { settled = true; aperture = target; }      // no movement in the first picture
            aperture = Mathf.MoveTowards(aperture, target, dt * (target > aperture ? 1.9f : 1.1f));
            float shown = aperture * Nearness();
            if (petals) petals.Set(shown);
            if (Mathf.Abs(shaped - shown) > .004f) Shape(shown);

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
                float radius = (F135.ExitRadius + opening * shown) / FlameRadius;
                fit.localScale = new Vector3(radius, radius, length);
                fit.localPosition = new Vector3(0f, 0f, FlameStart * length + Inset);
            }
            if (lit && rpm > .72f && reheat < .05f) Smoke(SmokeRate * Mathf.InverseLerp(.72f, 1f, rpm), rpm, dt);
            else if (lit && rpm > .06f && rpm < .30f && rpm > before) Smoke(StartRate, .8f, dt);      // light-up: a few pale puffs
            before = rpm;
        }

        // 1 near the camera, 0 where LOD1 takes over. Same formula as Unity's LODGroup.
        float Nearness()
        {
            var view = SceneSingleton<CameraStateManager>.i;
            if (!group || !view || !view.mainCamera) return 1f;
            float away = (view.mainCamera.transform.position - group.transform.position).magnitude;
            float height = drawnSize * QualitySettings.lodBias / (2f * Mathf.Max(away, 1f) * Mathf.Tan(view.mainCamera.fieldOfView * .5f * Mathf.Deg2Rad));
            return Mathf.InverseLerp(FadeTo * farHeight, FadeFrom * farHeight, height);
        }

        void Smoke(float rate, float rpm, float dt)
        {
            smoke += dt * rate;
            if (smoke < 1f) return;
            smoke -= Mathf.Floor(smoke);
            var effects = SceneSingleton<ParticleEffectManager>.i;
            if (!effects || !engine.rb || plume.position.y - Datum.LocalSeaY > SmokeCeiling) return;
            if (smokeId < 0) smokeId = effects.GetSystemID("TireSmoke");
            effects.EmitParticles(smokeId, 1, (plume.position - plume.forward * 6f).ToGlobalPosition(),
                engine.rb.velocity * .82f - plume.forward * 22f, .25f, 1.7f, .4f, 1.5f, .4f, 1.2f, SmokeOpacity * rpm, .3f);
        }

        // Rings behind the front edge of the petals turn with them about the hinge ring, in the plane through the axis.
        void Shape(float open)
        {
            shaped = open;
            const float hinge = F135.ExitStation - F135.HingeStation;
            float turn = swing * open * Mathf.Deg2Rad, c = Mathf.Cos(turn), s = Mathf.Sin(turn);
            for (int i = 0; i < rest.Length; i++)
            {
                var p = rest[i];
                if (p.z > PetalFront) continue;
                float r = Mathf.Sqrt(p.x * p.x + p.y * p.y), aft = hinge - p.z, above = r - F135.HingeRadius;
                float k = (F135.HingeRadius + aft * s + above * c) / r;
                pose[i] = new Vector3(p.x * k, p.y * k, hinge - (aft * c - above * s));
            }
            liner.vertices = pose;
            liner.RecalculateBounds();
        }

        // (forward of the exit, radius): light behind the vanes and the tail cone, augmentor liner, bore of the petals with the
        // throat. 6 mm inside the drawn liner and bore of engines.py (rotors.py compares them).
        const float PetalFront = .745f;
        internal static Mesh Liner()
        {
            var rings = new[] { new Vector2(1.24f, 0f), new Vector2(1.23f, .28f), new Vector2(1.22f, .470f), new Vector2(1.10f, .480f),
                new Vector2(.79f, .480f), new Vector2(.745f, .480f), new Vector2(.62f, .455f), new Vector2(.48f, .379f),
                new Vector2(.38f, .322f), new Vector2(.32f, .308f), new Vector2(.18f, .312f), new Vector2(.03f, .322f) };
            var height = new[] { 0f, .14f, .26f, .33f, .56f, .60f, .66f, .74f, .80f, .84f, .92f, 1f };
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
            var mesh = new Mesh { name = "F35A_HotLiner", vertices = vertices, uv = uv, triangles = triangles.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;                                // stays readable, each engine reshapes a copy
        }
    }

    // On intake_L and intake_R. Each inlet feeds half of the engine. Below half of its hit points a duct starts to starve
    // the engine, a lost one costs .45 of the dry thrust. The game allows no reheat while thrust is lost this way,
    // unless customAxis1 is above .3: Plugin.AnimateControls holds that axis at 0.
    // Without both inlets (the forward fuselage takes them along) the engine stops like any other dead engine.
    public sealed class InletDamage : MonoBehaviour, IReportDamage
    {
        const float SoundHp = 50f, First = .05f, Worst = .25f, Lost = .45f;
        public UnitPart part;
        public Turbojet jet;
        public InletDamage other;
        public float loss;                          // share of the dry thrust
        bool gone;
        static readonly System.Reflection.MethodInfo Kill = HarmonyLib.AccessTools.Method(typeof(Turbojet), "KillEngine")
            ?? throw new MissingMethodException("Turbojet", "KillEngine");
        static readonly HarmonyLib.AccessTools.FieldRef<Turbojet, bool> Operable = HarmonyLib.AccessTools.FieldRefAccess<Turbojet, bool>("operable");
        public event Action<OnReportDamage> onReportDamage;

        internal static void Install(Dictionary<string, UnitPart> parts, Turbojet jet)
        {
            var pair = new InletDamage[2];
            for (int i = 0; i < 2; i++)
            {
                var part = parts[i == 0 ? "intake_L" : "intake_R"];
                pair[i] = part.gameObject.AddComponent<InletDamage>();
                pair[i].part = part;
                pair[i].jet = jet;
            }
            pair[0].other = pair[1];
            pair[1].other = pair[0];
        }
        void Awake()
        {
            part.onApplyDamage += Hit;
            part.OnDetach += Gone;
        }
        void OnDestroy()
        {
            if (!part) return;
            part.onApplyDamage -= Hit;
            part.OnDetach -= Gone;
        }
        void Hit(UnitPart.OnApplyDamage e)
        {
            if (!gone && e.hitPoints < SoundHp) Starve(Mathf.Lerp(Worst, First, Mathf.Clamp01(e.hitPoints / SoundHp)));
        }
        void Gone(UnitPart _)
        {
            if (gone) return;
            gone = true;
            Starve(Lost);
            if (other && other.gone && jet && Operable(jet)) Kill.Invoke(jet, null);
        }
        void Starve(float share)
        {
            if (share <= loss || !jet) return;
            bool first = loss == 0f;
            loss = share;
            jet.SetParasiticLoss(F135.Dry * (loss + (other ? other.loss : 0f)));
            if (first && Operable(jet)) onReportDamage?.Invoke(new OnReportDamage { failureMessage = "INTAKE DAMAGE", audioReport = null });
        }
    }
}
