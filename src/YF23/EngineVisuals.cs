using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace YF23
{
    // One engine of the pair. Thrust, height curve, speed knee and fuel flows come from Flight.cs, which writes them once more in SetEngines.
    // The name is older than the aircraft: PilotControls.cs reads the throttle gate from here.
    internal static class F135
    {
        internal const float Dry = Flight.DryThrust, Reheat = Flight.ReheatThrust;
        // Same throttle gate as the stock fighters: dry power to .88, reheat from .90 to 1.
        internal const float Military = .88f, BurnerStart = .90f;
        // The jets leave over a cooled trough that hides them from below: colder than the stock KR-67 (2 / 5.8 / reheat on top).
        internal const float InfraredIdle = 1.5f, InfraredFull = 4.2f, InfraredBurner = 4.5f;
        // Metres (Source/Art/shape.py): engine axis, end of the round liner, rectangular throat at the front of the trough.
        internal const float AxisX = 1.19f, AxisH = .045f, RoundStation = 16.40f, ThroatStation = 16.95f;
    }

    internal static partial class Flight
    {
        static Mesh linerMesh, flapMesh, gasMesh;
        static Material linerMaterial, gasMaterial;

        // The donor has a Turbojet on each engine_ part and a JetNozzle on each nozzle_ part. All four stay, with their own sounds.
        static void Propulsion(Transform root, Dictionary<string, UnitPart> parts)
        {
            var left = Propulsion(root, -1, "L", parts);
            var right = Propulsion(root, 1, "R", parts);
            TurbineBlades.Install(root.gameObject, left, right);

            // The game shifts and mutes only the sources in this list (fly-by pitch, silence ahead of the Mach cone).
            // The list is serialized, so each spawned aircraft gets its own.
            var heard = Read<List<AudioSource>>(root.GetComponent<Aircraft>(), "dopplerSounds");
            heard.RemoveAll(s => !s);
            foreach (var key in new[] { "engine_L", "engine_R", "nozzle_L", "nozzle_R" })
                foreach (var source in parts[key].GetComponentsInChildren<AudioSource>(true))
                    if (source.GetComponentInParent<UnitPart>(true) == parts[key] && !heard.Contains(source)) heard.Add(source);
        }

        static Turbojet Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var core = parts["engine_" + side];
            var tail = parts["nozzle_" + side];
            var jet = core.GetComponent<Turbojet>();
            var nozzle = tail.GetComponent<JetNozzle>();
            if (!jet || !nozzle) throw new InvalidOperationException("The donor engine is not on engine_ and nozzle_" + side);
            foreach (var name in new[] { "turbineSpoolAudio", "turbineIntakeAudio" })
                if (!Read<AudioSource>(jet, name)) throw new InvalidOperationException("The donor engine " + side + " lost its " + name);
            var thrust = Read<Transform>(nozzle, "thrustTransform");
            var stages = Read<Array>(nozzle, "afterburners");
            if (stages.Length != 1) throw new InvalidOperationException("Expected one native reheat stage per nozzle, found " + stages.Length);
            var stage = stages.GetValue(0);         // stays as it is with its sounds, only pictures and numbers change
            var stockFlame = Read<Renderer>(stage, "flameRenderer");
            var stockGlow = Read<Renderer>(stage, "nozzleGlowRenderer");
            var flameMesh = stockFlame ? stockFlame.GetComponent<MeshFilter>().sharedMesh : null;
            if (!flameMesh || !stockFlame.sharedMaterial || !stockGlow || !stockGlow.sharedMaterial) throw new InvalidOperationException("Missing native reheat pictures");
            var flameMaterial = stockFlame.sharedMaterial;
            if (!linerMesh) { linerMesh = ExhaustShapes.Liner().Done("YF23_HotLiner"); flapMesh = ExhaustShapes.FlapGlow().Done("YF23_HotFlap"); gasMesh = ExhaustShapes.Gas().Done("YF23_Gas"); }
            if (!linerMaterial) { linerMaterial = Additive(stockGlow.sharedMaterial, "YF23_HotLiner", ExhaustShapes.HeatRamp(), CullMode.Off); gasMaterial = Additive(stockGlow.sharedMaterial, "YF23_Gas", ExhaustShapes.GasMap(), CullMode.Back); }
            // The donor flame sits on the thrust marker. The marker keeps its native haze; its flame is moved into the trough.
            foreach (var old in new[] { stockFlame, stockGlow })
            {
                old.forceRenderingOff = true;
                if (old.TryGetComponent<MeshFilter>(out var filter)) filter.sharedMesh = null;
            }

            Vector3 On(float station, float h) => root.TransformPoint(new Vector3(sign * F135.AxisX, h, Rig.Datum - station));
            Put(jet, "failureMessage", side == "L" ? "LEFT ENGINE FIRE" : "RIGHT ENGINE FIRE");     // donor voice of the same side
            jet.maxThrust = F135.Dry;
            Put(jet, "throttleRemap", new Vector2(0f, F135.Military));
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "nozzles", new[] { nozzle });

            thrust.SetParent(tail.transform, false);
            thrust.localScale = Vector3.one;
            thrust.name = "YF23_Thrust_" + side;
            thrust.SetPositionAndRotation(On(F135.ThroatStation, F135.AxisH), root.rotation);
            Put(nozzle, "turbojet", jet);
            Put(nozzle, "thrustProportion", 1f);
            Put(nozzle, "vectorTransforms", Array.Empty<Transform>());
            Put(nozzle, "IRMin", F135.InfraredIdle);
            Put(nozzle, "IRMax", F135.InfraredFull);
            var haze = Read<object>(nozzle, "heatHaze");
            var shimmer = Read<ParticleSystem>(haze, "system");
            if (!shimmer) throw new InvalidOperationException("Missing native heat haze " + side);
            // The haze has a sorting layer of its own above Default. It is drawn after every flame and glow and paints the opaque
            // scene over them, so at the stock opacity the many puffs behind a lit nozzle hide the glow. It starts over the end of the trough.
            Put(haze, "opacityMax", Read<float>(haze, "opacityMax") * .55f);
            Put(nozzle, "heatHaze", haze);
            shimmer.transform.position = On(EngineVisuals.HazeStation, .10f);

            MeshRenderer Surface(string label, Transform parent, Mesh mesh, Material material)
            {
                var node = Frame(label + side, parent);
                node.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = node.gameObject.AddComponent<MeshRenderer>();
                r.sharedMaterial = material;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                r.enabled = false;
                return r;
            }
            var exhaust = Frame("YF23_Exhaust_" + side, tail.transform);         // aircraft axes, origin on the throat plane at h 0
            exhaust.SetPositionAndRotation(On(F135.ThroatStation, 0f), root.rotation);
            var fx = core.gameObject.AddComponent<EngineVisuals>();
            fx.aircraft = root.GetComponent<Aircraft>();
            fx.engine = core;
            fx.outlet = tail;
            fx.jet = jet;
            fx.nozzle = nozzle;
            fx.phase = 1.32f + 2.1f * sign;
            fx.flaps = Nozzles.Install(tail, side);
            // The game writes the flame's own scale. The fit goes on this parent, tilted so that the jet leaves slightly upwards.
            fx.plume = exhaust;
            fx.fit = Frame("YF23_Fit_" + side, exhaust);
            fx.fit.localPosition = EngineVisuals.FlameSeat;
            fx.fit.localRotation = Quaternion.Euler(EngineVisuals.FlameRise, 0f, 0f);
            fx.flame = Surface("YF23_Flame_", fx.fit, flameMesh, flameMaterial);
            fx.gas = Surface("YF23_Gas_", exhaust, gasMesh, gasMaterial);
            fx.core = Surface("YF23_Liner_", exhaust, linerMesh, linerMaterial);
            fx.flapGlow = Surface("YF23_FlapGlow_", fx.flaps.lower, flapMesh, linerMaterial);
            InletDamage.Install(parts["intake_" + side], jet);

            Put(stage, "IRIntensity", F135.InfraredBurner);
            Put(stage, "thrustDirection", thrust);
            Put(stage, "throttleStart", F135.BurnerStart);
            Put(stage, "throttleEnd", 1f);
            Put(stage, "thrust", F135.Reheat);
            Put(stage, "fuelConsumption", ReheatFlow);
            Put(stage, "flameRenderer", fx.flame);
            Put(stage, "nozzleGlowRenderer", fx.core);
            // The game writes white times this into the liner on every physics step, EngineVisuals the final colour before the
            // picture. Both agree at full reheat, so a camera that renders in between never finds the glow black.
            Put(stage, "nozzleGlowBrightness", EngineVisuals.Glow);
            return jet;
        }

        // Added light only: the metal below stays visible through it, so nothing pops when the glow starts. A copy of the stock nozzle glow of
        // the donor: its four keywords are in the player build, highlights and reflections are off, and its queue 3045 lies behind the flame at
        // 3001. Changed: our map (its alpha weights the light), additive, a black base that takes no light.
        static Material Additive(Material stock, string name, Texture2D map, CullMode cull)
        {
            var mat = new Material(stock) { name = name };
            foreach (var key in new[] { "_BaseMap", "_BaseColor", "_EmissionMap", "_EmissionColor" })
                if (!mat.HasProperty(key)) throw new InvalidOperationException("Stock nozzle glow " + stock.shader.name + " has no " + key);
            mat.shaderKeywords = new[] { "_EMISSION", "_SURFACE_TYPE_TRANSPARENT", "_SPECULARHIGHLIGHTS_OFF", "_ENVIRONMENTREFLECTIONS_OFF" };
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)BlendMode.One);
            mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); mat.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", (float)cull);
            mat.renderQueue = stock.renderQueue;
            mat.SetShaderPassEnabled("ShadowCaster", false);
            mat.SetTexture("_BaseMap", map);
            mat.SetTextureScale("_BaseMap", Vector2.one); mat.SetTextureOffset("_BaseMap", Vector2.zero);
            mat.SetTexture("_EmissionMap", map);
            mat.SetColor("_BaseColor", new Color(0, 0, 0, 1));
            mat.SetColor("_EmissionColor", Color.black);
            return mat;
        }
    }

    // On engine_L and engine_R. Reads its own native engine, opens its two flaps, seats the flame in the trough and lights the hot parts.
    // It never writes thrust or fuel. All stations are art metres (aft of the nose tip), heights above the wing plane.
    public sealed class EngineVisuals : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbojet jet;
        public JetNozzle nozzle;
        public UnitPart engine, outlet;             // the engine and the nozzle part that carries flame, glow and flaps
        public Transform plume, fit;
        public Renderer core, flame, gas, flapGlow;
        public Nozzles flaps;
        public float phase, spool, reheat, aperture;
        float heat, smoke, before;
        bool settled;
        Material hot, burning;
        static int smokeId = -1;
        static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        // Light at full reheat: the ring behind the flame holders peaks at 5 / 2.1 / .6 (red, green, blue), the jet at about 2.5 in a shock diamond.
        internal const float Glow = 5f;
        const float GasLight = 3f;
        static readonly Color Ember = new Color(1f, .216f, .071f);      // share of the full colour that a barely warm liner shows
        // Stock KR-67 flame: 1.32 m wide, .68 m high, 6.78 m long from its origin backwards. Ours: .82 m wide inside the .87 m trough,
        // .34 m high, up to 6.1 m long. It starts just behind the throat, rests on the floor and leaves 3 degrees upwards.
        internal static readonly Vector3 FlameSeat = new Vector3(0f, .085f, -.06f);
        internal const float FlameRise = 3f, HazeStation = 19.2f;
        const float FlameWidth = .62f, FlameHeight = .50f;
        // Flaps: smallest throat at military power, wide in reheat, part open at low thrust and with the engine stopped.
        const float IdleOpen = .30f, ParkedOpen = .45f;
        // Faint grey exhaust at high dry power near the ground, none in reheat.
        const float SmokeOpacity = .045f, SmokeRate = 9f, StartRate = 5f, SmokeCeiling = 3000f;

        void Start()
        {
            // The private copies. The one of the liner is also what the game's burner writes to: one material, no property block above it.
            hot = core.material;
            flapGlow.sharedMaterial = hot;
            burning = gas.material;
        }
        void OnDestroy()
        {
            if (hot) Destroy(hot);
            if (burning) Destroy(burning);
        }

        void LateUpdate()
        {
            if (!fit || !core || !flame || !gas || !hot) return;
            float dt = Time.deltaTime;
            bool whole = aircraft && engine && !engine.IsDetached() && outlet && !outlet.IsDetached();
            bool live = whole && jet && nozzle && jet.isActiveAndEnabled;
            float rpm = live ? Mathf.Clamp01(jet.GetRPMRatio()) : 0f;
            spool = rpm;
            bool lit = live && aircraft.Ignition;
            reheat = lit ? Mathf.Clamp01(Burner() / F135.Reheat) : 0f;
            float idle = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, .85f, rpm));
            float target = Mathf.Max(reheat, (lit ? IdleOpen : ParkedOpen) * idle);
            if (dt > 0f && !settled) { settled = true; aperture = target; }      // no movement in the first picture
            if (whole) aperture = Mathf.MoveTowards(aperture, target, dt * (target > aperture ? 1.9f : 1.1f));
            if (flaps) flaps.Set(aperture);

            float ripple = Mathf.Sin(19f * Time.time + phase) * .6f + Mathf.Sin(31f * Time.time + 2.3f * phase) * .4f;
            // Dull red behind the flame holders at full dry power, bright in reheat. Hot metal cools within two seconds; a torn-off part is dark at once.
            float glow = reheat + (lit ? .035f * rpm * rpm : 0f);
            heat = whole ? Mathf.Lerp(heat, glow, 1f - Mathf.Exp(-dt * (glow > heat ? 9f : 1.6f))) : 0f;
            core.enabled = flapGlow.enabled = heat > .002f;
            if (core.enabled)
            {
                var tint = Color.Lerp(Ember, Color.white, Mathf.Sqrt(Mathf.Clamp01(heat)));
                hot.SetColor(Emission, tint * (heat * Glow * (1f + .055f * ripple)));
            }
            flame.forceRenderingOff = !lit;             // the game leaves the last picture on when the engine dies in reheat
            gas.enabled = reheat > .02f;
            if (reheat > .005f)
            {
                fit.localScale = new Vector3(FlameWidth, FlameHeight * (.85f + .15f * reheat), .52f + .38f * reheat);
                gas.transform.localScale = new Vector3(1f, 1f, (.70f + .30f * reheat) * (1f + .012f * ripple));
                burning.SetColor(Emission, Color.white * (GasLight * reheat * (1f + .09f * ripple)));
            }
            if (lit && rpm > .72f && reheat < .05f) Smoke(SmokeRate * Mathf.InverseLerp(.72f, 1f, rpm), rpm, dt);
            else if (lit && rpm > .06f && rpm < .30f && rpm > before) Smoke(StartRate, .8f, dt);      // light-up: a few pale puffs
            before = rpm;
        }

        // JetNozzle.GetTotalThrust sums the reheat stages only, without dry thrust and air density.
        float Burner() => nozzle.GetTotalThrust();

        void Smoke(float rate, float rpm, float dt)
        {
            smoke += dt * rate;
            if (smoke < 1f) return;
            smoke -= Mathf.Floor(smoke);
            var effects = SceneSingleton<ParticleEffectManager>.i;
            if (!effects || !engine.rb || plume.position.y - Datum.LocalSeaY > SmokeCeiling) return;
            if (smokeId < 0) smokeId = effects.GetSystemID("TireSmoke");
            effects.EmitParticles(smokeId, 1, (plume.position - plume.forward * 7f + plume.up * .4f).ToGlobalPosition(),
                engine.rb.velocity * .82f - plume.forward * 22f, .25f, 1.7f, .4f, 1.5f, .4f, 1.2f, SmokeOpacity * rpm, .3f);
        }
    }

    // Light shapes of one exhaust and their colours. Local frame: x right of the engine axis, y = height above the wing plane, z = throat station - station.
    internal static class ExhaustShapes
    {
        const float Half = .443f, Roof = .600f;                         // half width of throat and trough, height of the throat
        static readonly float[] At    = { 16.95f, 17.2f, 17.5f, 17.8f, 18.1f, 18.4f, 18.7f, 19.0f, 19.3f, 19.6f, 19.82f };
        static readonly float[] Bed   = { -.115f, -.109f, -.102f, -.094f, -.087f, -.080f, -.077f, -.082f, -.087f, -.093f, -.097f };      // trough floor
        static readonly float[] Rim   = { .656f, .607f, .526f, .445f, .360f, .270f, .181f, .102f, .036f, -.002f, -.102f };               // lower edge of the skin beside it
        static float Table(float[] y, float s)
        {
            for (int i = 1; i < At.Length; i++) if (s <= At[i]) return Mathf.Lerp(y[i - 1], y[i], Mathf.InverseLerp(At[i - 1], At[i], s));
            return y[y.Length - 1];
        }
        static float Edge(float x) => 19.45f + .838f * Mathf.Abs(x);    // saw-tooth rear edge of the floor
        const float Shock = .62f, FirstShock = 17.28f;                  // length of one shock cell, middle of the first bright diamond
        static float Diamond(float s, float f)
        {
            float q = Mathf.Repeat((s - FirstShock) / Shock + .5f, 1f);
            return Mathf.SmoothStep(0f, 1f, (1f - Mathf.Abs(2f * q - 1f) - .72f * f) * 1.9f);
        }

        internal sealed class Sheet
        {
            internal readonly List<Vector3> points = new List<Vector3>();
            internal readonly List<Vector2> uv = new List<Vector2>();
            internal readonly List<int> faces = new List<int>();
            /// <summary>rows x columns of (position, light 0..1).</summary>
            internal void Add(int rows, int columns, Func<int, int, Vector4> at)
            {
                int start = points.Count;
                for (int i = 0; i < rows; i++)
                    for (int j = 0; j < columns; j++)
                    {
                        var p = at(i, j);
                        points.Add(p);
                        uv.Add(new Vector2(.5f, Mathf.Clamp01(p.w)));
                        if (i == rows - 1 || j == columns - 1) continue;
                        int k = start + i * columns + j;
                        faces.AddRange(new[] { k, k + 1, k + columns, k + columns, k + 1, k + columns + 1 });
                    }
            }
            internal Mesh Done(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(points); mesh.SetUVs(0, uv); mesh.SetTriangles(faces, 0);
                mesh.RecalculateNormals(); mesh.RecalculateBounds();
                return mesh;
            }
        }
        static float Z(float station) => F135.ThroatStation - station;

        /// <summary>Light on everything the gas touches: ring behind the flame holders, corrugated liner, throat, floor and side walls of the trough.
        /// Lies 6 to 8 mm inside the drawn metal of engines.py.</summary>
        internal static Sheet Liner()
        {
            const int n = 40, m = n / 8;
            const float axis = F135.AxisH;
            var sheet = new Sheet();
            Vector4 Ring(float station, float r, int j, float light)
            {
                float a = 2f * Mathf.PI * j / n;
                return new Vector4(r * Mathf.Cos(a), axis + r * Mathf.Sin(a), Z(station), light);
            }
            // Ahead of the bars, so they stand dark in front of the fire, and a thin veil behind them.
            sheet.Add(3, n + 1, (i, j) => Ring(15.775f, new[] { .200f, .330f, .462f }[i], j, new[] { .45f, .85f, .60f }[i]));
            sheet.Add(2, n + 1, (i, j) => Ring(15.935f, new[] { .190f, .462f }[i], j, .20f));
            sheet.Add(3, n + 1, (i, j) => Ring(new[] { 15.95f, 16.18f, 16.40f }[i], new[] { .464f, .465f, .4714f }[i], j, new[] { .50f, .42f, .36f }[i]));
            // Round to rectangular, the same blend as throat() in engines.py.
            var corners = new[] { new Vector2(Half, Roof), new Vector2(-Half, Roof), new Vector2(-Half, Bed[0]), new Vector2(Half, Bed[0]) };
            Vector2 Box(int j)
            {
                j %= n;
                if (j < m) return Vector2.Lerp((corners[3] + corners[0]) * .5f, corners[0], (float)j / m);
                j -= m;
                if (j < 6 * m) return Vector2.Lerp(corners[j / (2 * m)], corners[j / (2 * m) + 1], (float)(j % (2 * m)) / (2 * m));
                return Vector2.Lerp(corners[3], (corners[3] + corners[0]) * .5f, (float)(j - 6 * m) / m);
            }
            sheet.Add(7, n + 1, (i, j) =>
            {
                float u = i / 6f, w = .6f * u * u * (3f - 2f * u) + .4f * u, a = 2f * Mathf.PI * j / n;
                var p = Vector2.Lerp(new Vector2(.480f * Mathf.Cos(a), axis + .480f * Mathf.Sin(a)), Box(j), w);
                var middle = new Vector2(0f, Mathf.Lerp(axis, (Roof + Bed[0]) * .5f, w));
                p = middle + (p - middle) * .982f;
                return new Vector4(p.x, p.y, Z(Mathf.Lerp(F135.RoundStation, F135.ThroatStation, u)), Mathf.Lerp(.36f, .31f, u));
            });
            // Floor: brightest in the middle and below the shock diamonds, out at the saw-tooth edge.
            sheet.Add(25, 7, (i, j) =>
            {
                float x = (j / 3f - 1f) * (Half - .012f), s = Mathf.Lerp(F135.ThroatStation + .01f, Edge(x) - .02f, i / 24f), far = (s - 16.95f) / 2.9f;
                float light = .36f * Mathf.Pow(Mathf.Clamp01(1f - far), 1.4f) * (1f - .40f * (x / Half) * (x / Half)) * (.72f + .42f * Diamond(s, .2f));
                return new Vector4(x, Table(Bed, s) + .008f, Z(s), light);
            });
            // Side walls up to 3 cm below the skin.
            foreach (int side in new[] { -1, 1 })
                sheet.Add(21, 4, (i, j) =>
                {
                    float s = Mathf.Lerp(F135.ThroatStation + .01f, 19.45f, i / 20f), low = Table(Bed, s) + .008f, high = Mathf.Max(low + .002f, Table(Rim, s) - .03f), up = j / 3f, y = Mathf.Lerp(low, high, up);
                    float light = .28f * Mathf.Pow(Mathf.Clamp01(1f - (s - 16.95f) / 2.6f), 1.4f) * Mathf.Exp(-3.2f * Mathf.Max(0f, y - .14f)) * (.75f + .35f * Diamond(s, .35f));
                    return new Vector4(side * (Half - .013f), y, Z(s), light);
                });
            return sheet;
        }

        /// <summary>Light on the lower face of the second flap. Frame of the moving node YF23_Nozzle_In_*: origin on its hinge (16.98, .58).</summary>
        internal static Sheet FlapGlow()
        {
            var sheet = new Sheet();
            sheet.Add(4, 7, (i, j) =>
            {
                float u = j / 3f - 1f, edge = 17.70f - .30f * Mathf.Abs(u), v = i / 3f * .98f;
                float s = Mathf.Lerp(16.995f, edge, v), front = .562f, rear = Mathf.Lerp(.425f, .300f, Mathf.InverseLerp(17.34f, 17.70f, edge)) - .014f;
                return new Vector4(u * (Half - .018f), Mathf.Lerp(front, rear, v) - .008f - .58f, 16.98f - s, Mathf.Lerp(.31f, .20f, v) * (1f - .3f * u * u));
            });
            return sheet;
        }

        internal static Color HeatColour(float v)
        {
            var c = Color.Lerp(new Color(1f, .27f, .045f), new Color(1f, .43f, .12f), v);        // linear, at full reheat
            c.a = v;
            return c;
        }
        /// <summary>u = 0.5, v = light: from a dull ember to pale orange. Half floats, because eight bits show as flecks in the dark end.</summary>
        internal static Texture2D HeatRamp()
        {
            const int h = 64;
            var map = new Texture2D(2, h, TextureFormat.RGBAHalf, false, true) { name = "YF23_HeatRamp", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < h; y++)
            {
                var c = HeatColour(y / (h - 1f));
                map.SetPixel(0, y, c); map.SetPixel(1, y, c);
            }
            map.Apply(false, true);
            return map;
        }

        // The jet itself: nested flat shells, each one adds a little light. Rests on the trough floor and rises aft of it.
        const float GasStart = 16.93f, GasEnd = 22.4f;
        const int GasLayers = 8;
        const float Reach = 1.5f;                                       // the map runs out to 1.5 shell radii
        internal static Sheet Gas()
        {
            const int steps = 26, n = 20;
            var sheet = new Sheet();
            var points = sheet.points; var uv = sheet.uv; var faces = sheet.faces;
            for (int k = 1; k <= GasLayers; k++)
            {
                float f = k / (float)GasLayers;
                for (int i = 0; i <= steps; i++)
                {
                    float v = i / (float)steps, s = Mathf.Lerp(GasStart, GasEnd, v), aft = Mathf.Max(0f, s - 19.5f);
                    float pinch = 1f - .03f * Mathf.Cos(2f * Mathf.PI * (s - FirstShock) / Shock) * Mathf.Clamp01(1.4f - v);
                    float wide = (.415f - .045f * aft) * pinch, high = Mathf.Lerp(.170f, .125f, Mathf.InverseLerp(17f, 19.5f, s)) + .012f * aft;
                    float middle = Table(Bed, s) + .020f + high + .075f * aft;
                    for (int j = 0; j < n; j++)
                    {
                        float a = 2f * Mathf.PI * j / n, c = Mathf.Cos(a), d = Mathf.Sin(a);
                        int p = points.Count;
                        // A flattened box with round corners near the throat, an ellipse at the far end.
                        float e = Mathf.Lerp(.55f, 1f, v);
                        points.Add(new Vector3(f * wide * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), e), middle + f * high * Mathf.Sign(d) * Mathf.Pow(Mathf.Abs(d), e), Z(s)));
                        // Weaker towards the side edges, or every shell would end in a visible step when seen from above.
                        float edge = Mathf.Lerp(.12f, 1f, Mathf.Abs(d));
                        uv.Add(new Vector2(Mathf.Sqrt(f * f - .5f * Mathf.Log(edge)) / Reach, v));
                        if (i == steps) continue;
                        int q = j == n - 1 ? p - n + 1 : p + 1;
                        faces.AddRange(new[] { p, p + n, q, q, p + n, q + n });
                    }
                }
            }
            return sheet;
        }

        /// <summary>u = distance from the axis in shell radii / Reach, v = way along the jet.</summary>
        internal static Texture2D GasMap()
        {
            const int w = 32, h = 256;
            var map = new Texture2D(w, h, TextureFormat.RGBAHalf, false, true) { name = "YF23_Gas", wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    map.SetPixel(x, y, GasColour((x + .5f) / w, (y + .5f) / h));
            map.Apply(false, true);
            return map;
        }
        internal static Color GasColour(float u, float v)
        {
            float f = u * Reach;
            float s = Mathf.Lerp(GasStart, GasEnd, v);
            float cell = Diamond(s, f) * Mathf.Pow(1f - v, 1.1f);
            var c = Color.Lerp(new Color(.42f, .40f, 1f), new Color(1f, .42f, .15f), Mathf.SmoothStep(0f, 1f, v * 1.7f));
            c = Color.Lerp(c, new Color(1f, .74f, .47f), cell);
            c.a = .13f * Mathf.Exp(-2.0f * f * f) * (.30f * Mathf.Pow(1f - v, 2f) + .95f * cell) * Mathf.SmoothStep(0f, 1f, v * 22f);
            return c;
        }
    }

    // On intake_L and intake_R. Each inlet feeds its own engine. Below half of its hit points the duct starts to starve it.
    // The game allows no reheat while thrust is lost this way, unless customAxis1 is above .3: Plugin.AnimateControls holds that axis at 0.
    // A torn-off inlet stops the engine: the part is on the engine's own list of critical parts.
    public sealed class InletDamage : MonoBehaviour, IReportDamage
    {
        const float SoundHp = 50f, First = .10f, Worst = .45f;
        public UnitPart part;
        public Turbojet jet;
        public float loss;                          // share of the dry thrust
        static readonly HarmonyLib.AccessTools.FieldRef<Turbojet, bool> Operable = HarmonyLib.AccessTools.FieldRefAccess<Turbojet, bool>("operable");
        public event Action<OnReportDamage> onReportDamage;

        internal static void Install(UnitPart part, Turbojet jet)
        {
            var c = part.gameObject.AddComponent<InletDamage>();
            c.part = part;
            c.jet = jet;
        }
        void Awake() => part.onApplyDamage += Hit;
        void OnDestroy() { if (part) part.onApplyDamage -= Hit; }
        void Hit(UnitPart.OnApplyDamage e)
        {
            if (e.hitPoints >= SoundHp || !jet) return;
            float share = Mathf.Lerp(Worst, First, Mathf.Clamp01(e.hitPoints / SoundHp));
            if (share <= loss) return;
            bool first = loss == 0f;
            loss = share;
            jet.SetParasiticLoss(F135.Dry * loss);
            if (first && Operable(jet)) onReportDamage?.Invoke(new OnReportDamage { failureMessage = "INTAKE DAMAGE", audioReport = null });
        }
    }
}
