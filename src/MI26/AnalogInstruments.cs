using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mi26
{
    // 10 live needles (DESIGN 7.2, cockpit.standby + cockpit.engineerPanel): standby ATT / IAS / RALT / dual tacho and
    // engineer N1 L/R, rotor %, fuel, EGT L/R. One combined face mesh, one atlas texture; the pointers are drawn into
    // the atlas (no moving transforms). Faces: the art quad with material "Mi26_Gauge_<Id>" when L3 provides it, else a
    // disc at the contract centre / normal / radius of the item (ruling B1-16, L3 cockpit_bindings.json).
    // Live sources are bound from Unit.partLookup on first use (B2-FIXLIST item 3), never by a root tree walk.
    // InstrumentPanel (DialFaces.cs, StandbyDials.cs) draws the sheet on a worker thread through PagePress.
    public sealed class AnalogInstruments : MonoBehaviour
    {
        const int Segments = 28;

        // RULINGS-F5 F5-7 (FX-14): NeedleGauge is a mod-defined class, which Unity drops on Instantiate (fix pass: prefab 10,
        // every instance 0, faces drawn empty). Never serialized; rebuilt lazily and idempotently from the contract
        // (ContractGauges: Mi26Constants.Cockpit.Standby/EngineerPanel, pure) by EnsureGauges. faces/flood are Object refs and
        // ArtFaces an int: those survive Instantiate (fix pass: faces bound on the instance).
        [NonSerialized] public NeedleGauge[] gauges = Array.Empty<NeedleGauge>();
        [NonSerialized] public int Rebuilds;
        public MeshRenderer faces;
        public Light flood;
        public int ArtFaces;
        Aircraft aircraft;
        Mi26Cockpit.Binding bind;
        Mi26Cockpit.LightMode appliedMode = (Mi26Cockpit.LightMode)(-1);
        RotorShaft[] shafts = Array.Empty<RotorShaft>();
        TurbineEngine[] turbines = Array.Empty<TurbineEngine>();
        Texture2D texture;
        Material faceMaterial;
        PagePress press;
        InstrumentPanel.Dial[] scales;
        float[] values;
        InstrumentPanel.DialReadings attitude;
        const int Cell = 256, Columns = InstrumentPanel.DialColumns, Slots = Columns * InstrumentPanel.DialRows;
        public const int Width = Columns * Cell, Height = InstrumentPanel.DialRows * Cell;
        public static Vector2 Uv(int g, float x, float y) =>
            new Vector2(((g % Columns + .5f) * Cell + x * (Cell - 1) * .5f) / Width, ((g / Columns + .5f) * Cell + y * (Cell - 1) * .5f) / Height);
        float nextUpdate, nextDraw;

        // One gauge per live cockpit.standby / cockpit.engineerPanel item, in contract order (pure; prefab, instance, Tests).
        public static NeedleGauge[] ContractGauges()
        {
            var list = new List<NeedleGauge>();
            foreach (var s in Mi26Constants.Cockpit.Standby) if (s.Live) list.Add(NeedleGauge.FromContract(s.Id, s.Type));
            foreach (var e in Mi26Constants.Cockpit.EngineerPanel) if (e.Live) list.Add(NeedleGauge.FromContract(e.Id, e.Type));
            return list.ToArray();
        }

        public static int Wanted => Mi26Constants.Cockpit.LiveCount.Needles;

        // Idempotent: a table with the contract count is kept; otherwise rebuilt (true = rebuilt). Needs no Unity native.
        public bool EnsureGauges()
        {
            if (gauges != null && gauges.Length == Wanted && gauges.All(g => g != null)) return false;
            gauges = ContractGauges();
            Rebuilds++;
            return true;
        }

        // Build time (prefab): one gauge per live cockpit.standby / cockpit.engineerPanel item.
        internal static AnalogInstruments Install(Aircraft plane, Transform anchor, Material template, Func<string, Renderer> artFace)
        {
            var list = new List<NeedleGauge>(ContractGauges());
            var place = new List<(Vector3 centre, Vector3 normal, float radius)>();
            foreach (var s in Mi26Constants.Cockpit.Standby) if (s.Live) place.Add((s.Centre, s.Normal, s.RadiusM));
            foreach (var e in Mi26Constants.Cockpit.EngineerPanel) if (e.Live) place.Add((e.Centre, e.Normal, e.RadiusM));
            var root = plane.transform;
            var verts = new List<Vector3>(); var uv = new List<Vector2>(); var tris = new List<int>();
            int artFaces = 0;
            for (int g = 0; g < list.Count && g < Slots; g++)
            {
                // Art face first (world-space centre/axes from the quad), else the contract disc (art frame -> root local).
                Vector3 c, right, up, toward; float radius;
                var face = artFace?.Invoke("Mi26_Gauge_" + list[g].id);
                if (face)
                {
                    artFaces++;
                    var b = face.bounds; c = b.center;
                    right = face.transform.right; up = face.transform.up;
                    toward = -Vector3.Cross(right, up);
                    radius = Mathf.Min(b.extents.x, Mathf.Max(b.extents.y, b.extents.z)) * .9f;
                }
                else
                {
                    var (centre, normal, rad) = place[g];
                    c = root.TransformPoint(CargoContract.Local(centre));
                    var nLocal = CargoContract.Local(normal) - CargoContract.Local(Vector3.zero);
                    toward = nLocal.sqrMagnitude > 1e-6f ? root.TransformDirection(nLocal.normalized) : -root.forward;   // toward the crew
                    var upRef = Mathf.Abs(Vector3.Dot(toward, root.up)) > .95f ? root.forward : root.up;
                    right = Vector3.Cross(toward, upRef).normalized;
                    up = Vector3.Cross(right, toward).normalized;
                    radius = rad;
                }
                int first = verts.Count;
                void Add(float x, float y)
                {
                    verts.Add(anchor.InverseTransformPoint(c + right * x * radius + up * y * radius + toward * .002f));
                    uv.Add(Uv(g, x, y));
                }
                Add(0, 0);
                for (int i = 0; i < Segments; i++)
                {
                    float a = i * 2 * Mathf.PI / Segments;
                    Add(Mathf.Cos(a), Mathf.Sin(a));
                    tris.Add(first); tris.Add(first + 1 + (i + 1) % Segments); tris.Add(first + 1 + i);
                }
            }
            var obj = new GameObject("Mi26_AnalogFaces");
            obj.transform.SetParent(anchor, false);
            obj.layer = plane.gameObject.layer;
            var mesh = new Mesh { name = "Mi26_InstrumentFaces" };
            mesh.SetVertices(verts); mesh.SetUVs(0, uv); mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = template;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            var ai = plane.gameObject.GetComponent<AnalogInstruments>() ?? plane.gameObject.AddComponent<AnalogInstruments>();
            ai.faces = renderer;
            ai.gauges = list.ToArray();
            ai.ArtFaces = artFaces;
            return ai;
        }

        void Start()
        {
            aircraft = GetComponent<Aircraft>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            EnsureGauges();
            SpawnCost.Log("cockpitGauges", sw, aircraft);
        }

        void Update()
        {
            if (!faces || !aircraft) return;
            bool drawn = press != null && press.Collect();
            if (!drawn && Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + 1f / Mathf.Max(1f, Mi26Constants.Cockpit.RefreshHz * 2f);
            bool visible = CameraStateManager.cameraMode == CameraMode.cockpit && GameManager.GetLocalAircraft(out var local) && local == aircraft;
            if (!visible) { faces.enabled = false; if (flood) flood.enabled = false; return; }
            if (drawn || (texture && nextDraw > 0f && press.Ready)) faces.enabled = true;     // shown with the first finished drawing
            try
            {
                if (bind == null || bind.Empty)
                {
                    bind = Mi26Cockpit.Bind(aircraft);
                    shafts = bind.Shafts; turbines = bind.Turbines;
                }
                if (EnsureGauges() && texture) { Destroy(texture); texture = null; }   // F5-7: faces follow the rebuilt table
                if (!texture)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    CreateAtlas();
                    SpawnCost.Log("cockpitAtlas", sw, aircraft);
                }
                var mode = Mi26Cockpit.CurrentLightMode();
                if (mode != appliedMode)
                {
                    appliedMode = mode;
                    Mi26Cockpit.ApplyEmission(faceMaterial, mode, Mi26Cockpit.Surface.Needles);
                    if (flood) flood.enabled = mode == Mi26Cockpit.LightMode.Night;
                }
                if (!press.Ready || Time.unscaledTime < nextDraw) return;
                nextDraw = Time.unscaledTime + 1f / Mathf.Max(1f, Mi26Constants.Cockpit.RefreshHz * 2f);
                var t = aircraft.transform;
                attitude.pitch = -Mathf.DeltaAngle(0f, t.eulerAngles.x);
                attitude.bank = -Mathf.DeltaAngle(0f, t.eulerAngles.z);
                attitude.second = (EnginePct(0) + EnginePct(1)) * .5f;
                for (int i = 0; i < values.Length; i++) values[i] = Reading(gauges[i].kind);
                var state = attitude;
                press.Start(texture, p => p.StandbyDials(scales, values, state));
            }
            catch (Exception e) { CargoLog.Error("AnalogInstruments.Update", e); enabled = false; }
        }

        float Reading(string kind)
        {
            switch (kind)
            {
                case "ias": return aircraft.speed * 3.6f;
                case "ralt": return Mathf.Max(0f, aircraft.radarAlt);
                case "nr":
                case "tacho": return shafts.Length > 0 && shafts[0] ? shafts[0].GetRPM() / Mathf.Max(1f, Mi26Constants.MainRotor.NominalRPM) * 100f : 0f;
                case "n1L": return EnginePct(0);
                case "n1R": return EnginePct(1);
                case "egtL": return Egt(0);
                case "egtR": return Egt(1);
                case "fuel": return FuelKg();
                default: return 0f;
            }
        }

        float FuelKg()
        {
            float kg = 0f; bool any = false;
            if (bind != null) foreach (var tank in bind.Tanks) if (tank) { kg += tank.GetLevel(); any = true; }
            return any ? kg : aircraft.GetFuelLevel() * Mi26Constants.Fuel.TotalKg;
        }

        float EnginePct(int i)
        {
            if (i >= turbines.Length || !turbines[i]) return 0f;
            float max = turbines[i].GetMaxPower();
            return max > 0f ? turbines[i].GetPower() / max * 100f : turbines[i].GetRPMRatio() * 100f;
        }

        // EGT approximation from the power ratio (cockpit.engineerPanel FE_EGT*), same law as the EICAS page.
        float Egt(int i)
        {
            bool running = i < turbines.Length && turbines[i] && turbines[i].IsOperable() && turbines[i].GetRPMRatio() > .05f;
            return Mi26Cockpit.EgtC(running, EnginePct(i));
        }

        void CreateAtlas()
        {
            int n = Mathf.Min(gauges.Length, Slots);
            scales = new InstrumentPanel.Dial[n]; values = new float[n];
            attitude.attitude = attitude.dual = -1;
            for (int i = 0; i < n; i++)
            {
                scales[i] = gauges[i].Scale();
                if (gauges[i].kind == "att") attitude.attitude = i;
                if (gauges[i].kind == "tacho") attitude.dual = i;
            }
            if (press == null) press = new PagePress(new InstrumentPanel(Width, Height));
            texture = press.Sheet("Mi26_AnalogAtlas");
            faceMaterial = CabinScreens.Material(faces, texture, Mi26Cockpit.EmissionFor(Mi26Cockpit.LightMode.Day, Mi26Cockpit.Surface.Needles));
            faceMaterial.name = "Mi26_AnalogLegends";
            Mi26Cockpit.ApplyEmission(faceMaterial, Mi26Cockpit.CurrentLightMode(), Mi26Cockpit.Surface.Needles);
            appliedMode = (Mi26Cockpit.LightMode)(-1);
        }

        void OnDestroy()
        {
            if (texture) Destroy(texture);
            if (faceMaterial) Destroy(faceMaterial);
        }
    }

    [Serializable]
    public sealed class NeedleGauge
    {
        public string id, kind, title;
        public float min, max;

        // Kind and scale from the contract item (id + type text, e.g. "airspeed 0-350 km/h", "radar altitude 0-750 m").
        public static NeedleGauge FromContract(string id, string type)
        {
            var g = new NeedleGauge { id = id, title = Title(id) };
            var m = Regex.Match(type ?? "", @"(\d+)\s*-\s*(\d+)");
            if (id == "SBY_ATT") g.kind = "att";
            else if (id.Contains("IAS")) g.kind = "ias";
            else if (id == "SBY_ALT") g.kind = "ralt";
            else if (id.Contains("RRPM")) g.kind = id.StartsWith("SBY") ? "tacho" : "nr";
            else if (id.Contains("N1")) g.kind = id.EndsWith("L") ? "n1L" : "n1R";
            else if (id.Contains("EGT")) g.kind = id.EndsWith("L") ? "egtL" : "egtR";
            else if (id.Contains("FUEL")) g.kind = "fuel";
            else g.kind = "nr";
            if (m.Success) { g.min = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); g.max = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture); }
            else if (g.kind == "fuel") { g.min = 0; g.max = Mi26Constants.Fuel.TotalKg; }
            else if (g.kind.StartsWith("egt")) { g.min = 0; g.max = 1000; }
            else { g.min = 0; g.max = 110; }
            return g;
        }

        // The printed face: numerals no longer than four digits, normal band and red line.
        internal InstrumentPanel.Dial Scale()
        {
            var d = new InstrumentPanel.Dial { title = title, unit = "%", min = min, max = max, small = false, compass = false };
            switch (kind)
            {
                case "att": d.title = "ATT"; d.unit = ""; d.max = Mathf.Max(1f, max); return d;
                case "ias": d.title = "SPEED"; d.unit = "km/h"; d.steps = Mathf.Clamp(Mathf.RoundToInt((max - min) / 50f), 4, 8); return d;
                case "ralt": d.title = "RAD ALT"; d.unit = "m"; d.steps = 5; return d;
                case "fuel": d.title = "FUEL"; d.unit = "X1000 kg"; d.per = 1000; d.max = Mathf.Ceil(max / 6000f) * 6000f; return d;
                case "egtL": case "egtR": d.title = "EGT " + kind.Substring(3); d.unit = "\u00b0C"; d.steps = 5; d.low = 350f; d.high = 850f; return d;
            }
            // Percent scales run to 120 so that every mark is a round number.
            d.max = Mathf.Max(120f, max); d.low = kind.StartsWith("n1") ? 60f : 95f; d.high = 105f;
            d.title = kind == "tacho" ? "NR / N1" : kind == "nr" ? "ROTOR" : "N1 " + kind.Substring(2);
            return d;
        }

        static string Title(string id)
        {
            int u = id.IndexOf('_');
            return u >= 0 ? id.Substring(u + 1) : id;
        }
    }
}
