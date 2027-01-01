using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Mi26
{
    // Mi-26T2 glass cockpit MFDs (DESIGN 7.2, airframe.json cockpit): 5 LCD screens bound by material name
    // (Mi26_ScreenL1/L2/C/R1/R2), pages PFD / ND / EICAS / PFD / CARGO, drawn at cockpit.refreshHz for the local
    // player's cockpit view only. Remote and AI aircraft allocate nothing.
    // FlightDisplays (MonoBehaviour) only samples live components into an MfdData snapshot. InstrumentPanel (MfdPages.cs,
    // no Unity objects) draws the pages on a worker thread through PagePress; the snapshot is only written between drawings.
    public sealed class FlightDisplays : MonoBehaviour
    {
        [Serializable]
        public sealed class Screen
        {
            public string id, page;
            public Renderer[] renderers = Array.Empty<Renderer>();
            public int width, height;
            [NonSerialized] public Texture2D texture;
            [NonSerialized] public Material material;
            [NonSerialized] public int appliedMode = -1;
        }

        // RULINGS-F5 F5-7 (FX-14): Unity does not copy mod-defined [Serializable] classes of Mi26.Runtime MonoBehaviours on
        // Instantiate (fix pass case 4: prefab 5 screens, every spawned instance 0). The Screen[] table is therefore never
        // serialized: it is rebuilt lazily and idempotently (EnsureScreens) from Mi26Constants.Cockpit.Mfds plus the build-time
        // binding kept in Unity-serializable form (Object refs + an int array survive Instantiate, as AnalogInstruments.faces
        // did in the fix pass); fallback = rebind by material name over the live parts (Unit.partLookup, never a root walk).
        [NonSerialized] public Screen[] screens = Array.Empty<Screen>();
        public Renderer[] screenRenderers = Array.Empty<Renderer>();
        public int[] screenOf = Array.Empty<int>();          // screenRenderers[i] belongs to Mi26Constants.Cockpit.Mfds[screenOf[i]]
        public float refreshHz;
        [NonSerialized] public int Rebuilds;
        int cursor;
        float nextRetry;
        Aircraft aircraft;
        Mi26Cockpit.Binding bind;
        CockpitCondition condition;
        Mi26CargoGuard guard;
        float next, nextSlow;
        Mi26Cockpit.LightMode lastMode = Mi26Cockpit.LightMode.Day;
        readonly MfdData data = new MfdData();
        const int Detail = 3;                                // drawn pixels per contract pixel (192 x 256)
        PagePress[] press;                                   // one for each screen: all of them can be drawn at the same time
        float nextCheck, nextMass;
        // A selected target appears on the navigation display of either pilot's side that has one. The position data stay below it.
        readonly TargetWindow target = new TargetWindow();
        int feedWidth, feedHeight;
        bool framed, ordered;
        static readonly Action<InstrumentPanel> Dark = p => p.Blank();
        readonly HashSet<Rigidbody> seenRb = new HashSet<Rigidbody>();
        public bool LeftOnline => condition == null || condition.LeftOnline;
        public bool RightOnline => condition == null || condition.RightOnline;
        public string Annunciation { get; private set; } = "";
        public MfdData LastData => data;

        // ---- F5-7 binding (pure: fields + Mi26Constants only, so Tests run it after a simulated Instantiate) ----------

        public static int Wanted => Mi26Constants.Cockpit.Mfds.Length;
        public int BoundCount => screens == null ? 0 : screens.Count(s => s != null && s.renderers != null && s.renderers.Length > 0);

        // Contract table + build-time renderers (+ the material-name fallback for screens with none). Never touches Unity
        // natives (ReferenceEquals, not Object ==), so it is safe on the prefab, the instance and offline.
        public static Screen[] BuildScreens(Renderer[] renderers, int[] of, Func<string, Renderer[]> byMaterial)
        {
            var mfds = Mi26Constants.Cockpit.Mfds;
            var result = new Screen[mfds.Length];
            for (int i = 0; i < mfds.Length; i++)
            {
                var m = mfds[i];
                var list = new List<Renderer>();
                if (renderers != null && of != null)
                    for (int j = 0; j < renderers.Length && j < of.Length; j++)
                        if (of[j] == i && !ReferenceEquals(renderers[j], null)) list.Add(renderers[j]);
                if (list.Count == 0 && byMaterial != null)
                    foreach (var r in byMaterial(m.Material) ?? Array.Empty<Renderer>()) if (!ReferenceEquals(r, null)) list.Add(r);
                result[i] = new Screen
                {
                    id = m.Id,
                    page = m.PageDefault,
                    renderers = list.ToArray(),
                    width = m.Px != null && m.Px.Length > 0 ? m.Px[0] : 0,
                    height = m.Px != null && m.Px.Length > 1 ? m.Px[1] : 0,
                };
            }
            return result;
        }

        // Idempotent: a complete table (one entry per contract MFD, every one bound) is kept as is; otherwise it is rebuilt.
        // Returns true when a rebuild happened.
        public bool EnsureScreens(Func<string, Renderer[]> byMaterial)
        {
            int want = Wanted;
            bool complete = screens != null && screens.Length == want && BoundCount == want;
            if (complete) return false;
            bool shapeOk = screens != null && screens.Length == want && screens.All(s => s != null);
            if (shapeOk && byMaterial == null) return false;        // nothing new to bind with
            foreach (var s in screens ?? Array.Empty<Screen>()) DropGpu(s);
            screens = BuildScreens(screenRenderers, screenOf, byMaterial);
            if (refreshHz <= 0f) refreshHz = Mi26Constants.Cockpit.RefreshHz;
            cursor = 0;
            Rebuilds++;
            return true;
        }

        static void DropGpu(Screen s)
        {
            if (s == null) return;
            if (!ReferenceEquals(s.texture, null) && s.texture) Destroy(s.texture);
            if (!ReferenceEquals(s.material, null) && s.material) Destroy(s.material);
            s.texture = null; s.material = null;
        }

        Renderer[] PartRenderers(string material)
        {
            if (!aircraft) return Array.Empty<Renderer>();
            var parts = aircraft.partLookup;
            if (parts == null) return Array.Empty<Renderer>();
            return parts.Where(p => p).SelectMany(p => p.GetComponentsInChildren<Renderer>(true))
                .Where(r => r && r.sharedMaterial && Clean(r.sharedMaterial.name) == material).Distinct().ToArray();
        }

        static string Clean(string n) => n == null ? null : n.Replace(" (Instance)", "");

        void Start()
        {
            aircraft = GetComponent<Aircraft>();
            guard = GetComponent<Mi26CargoGuard>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            EnsureScreens(null);
            SpawnCost.Log("cockpitScreens", sw, aircraft);
        }

        void Update()
        {
            if (!aircraft) return;
            bool busy = false;
            for (int i = 0; press != null && i < press.Length; i++)
            {
                if (press[i] == null) continue;
                if (press[i].Collect() && screens[i].page == "ND") framed = ordered;
                busy |= !press[i].Ready;
            }
            Watch();
            if (Time.unscaledTime < next || busy || !GameManager.GetLocalAircraft(out var local) ||
                local != aircraft || CameraStateManager.cameraMode != CameraMode.cockpit) return;
            if ((screens == null || BoundCount < Wanted) && Time.unscaledTime >= nextRetry)
            {
                nextRetry = Time.unscaledTime + 1f;
                EnsureScreens(PartRenderers);
            }
            if (screens == null || screens.Length == 0) return;
            // The screens of one cycle are drawn side by side from one snapshot, which stays as it is until all of them are finished.
            // The flight pages follow every frame, the others every second one.
            int n = screens.Length;
            next = Time.unscaledTime + .015f;
            try
            {
                // Bound lazily from Unit.partLookup (B2-FIXLIST item 3): Start runs after OnStartClient flattened the tree.
                if (bind == null || bind.Empty) bind = Mi26Cockpit.Bind(aircraft);
                if (condition == null)
                {
                    var parts = aircraft.GetAllParts();
                    if (parts == null || parts.Count == 0) return;
                    condition = new CockpitCondition(aircraft, parts, bind.Shafts);
                }
                if (Time.unscaledTime >= nextCheck)
                {
                    nextCheck = Time.unscaledTime + .03f;
                    condition.Read();
                    Annunciation = condition.Count > 0 ? condition.Legend(0) : "";
                    lastMode = Mi26Cockpit.CurrentLightMode();
                    Mi26Cockpit.LightPlacards(lastMode, LeftOnline);
                }
                Collect();
                data.Nvg = lastMode == Mi26Cockpit.LightMode.Nvg;
                cursor = (cursor + 1) % 2;
                for (int k = 0; k < n; k++)
                    if (screens[k] != null && (screens[k].page == "PFD" || k % 2 == cursor || !screens[k].material)) Draw(screens[k], k, lastMode);
            }
            catch (Exception e) { CargoLog.Error("FlightDisplays.Update", e); enabled = false; }
        }

        // The game's own picture of the selected target, laid into the page once its frame is drawn.
        void Watch()
        {
            var nd = screens == null ? null : Array.Find(screens, s => s != null && s.page == "ND");
            if (nd == null || !nd.material) return;
            bool seen = CameraStateManager.cameraMode == CameraMode.cockpit && GameManager.GetLocalAircraft(out var local) && local == aircraft;
            var feed = seen && (nd.id.StartsWith("R") ? RightOnline : LeftOnline) ? target.Feed(aircraft) : null;
            feedWidth = feed ? feed.width : 0;
            feedHeight = feed ? feed.height : 0;
            if (feed && framed) target.Show(nd.material, nd.texture, feed, InstrumentPanel.TargetPixels(feedWidth, feedHeight, nd.texture.width));
            else target.Hide(nd.material, nd.texture);
        }

        // ---- live sample ------------------------------------------------------------------------------------------

        void Collect()
        {
            var t = aircraft.transform;
            var rb = aircraft.rb;
            var v = rb ? rb.linearVelocity : Vector3.zero;
            data.PitchDeg = -Mathf.DeltaAngle(0f, t.eulerAngles.x);           // Unity +X = nose down
            data.BankDeg = -Mathf.DeltaAngle(0f, t.eulerAngles.z);            // Unity +Z = left wing down
            data.HeadingDeg = Mathf.Repeat(t.eulerAngles.y, 360f);
            data.IasKmh = aircraft.speed * 3.6f;
            var flat = new Vector3(v.x, 0f, v.z);
            data.GsKmh = flat.magnitude * 3.6f;
            data.TrackDeg = flat.sqrMagnitude > .25f ? Mathf.Repeat(Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg, 360f) : data.HeadingDeg;
            data.VsMps = v.y;
            data.BaroAltM = aircraft.GlobalPosition().y;
            data.RadarAltM = Mathf.Max(0f, aircraft.radarAlt);

            float nominal = Mathf.Max(1f, Mi26Constants.MainRotor.NominalRPM);
            var shaft = bind.Shafts.FirstOrDefault(s => s);
            float rpm = shaft ? shaft.GetRPM() : 0f;
            data.RotorPct = rpm / nominal * 100f;
            var fan = bind.Fans.FirstOrDefault(f => f);
            data.TailPct = fan ? fan.GetRPMRatio() * 100f : 0f;
            float torqueLimit = Mathf.Max(1f, Mi26Constants.MainRotor.RotorShaft.TorqueLimit);
            data.TorquePct = shaft ? shaft.GetTorque() / torqueLimit * 100f : 0f;
            float omega = rpm * Mathf.PI / 30f;                                 // rad/s
            int n = Mathf.Min(bind.Turbines.Length, data.Engines.Length);
            data.EngineCount = n;
            for (int i = 0; i < n; i++)
            {
                var te = bind.Turbines[i];
                var e = data.Engines[i];
                e.Ok = te && te.IsOperable();
                float max = te ? te.GetMaxPower() : 0f;
                float p = te ? te.GetPower() : 0f;
                e.PowerPct = max > 0f ? p / max * 100f : 0f;
                e.N1Pct = te ? te.GetRPMRatio() * 100f : 0f;
                e.EgtC = Mi26Cockpit.EgtC(e.Ok && e.N1Pct > 5f, e.PowerPct);
                e.TorquePct = omega > .5f ? p / omega / (torqueLimit / Mathf.Max(1, n)) * 100f : 0f;
            }
            // Fuel: total + per-tank (Aircraft.fuelTanks, FuelTank.GetLevel = kg, GetCapacity).
            data.FuelKg = 0f; data.TankCount = 0;
            float cap = 0f;
            foreach (var tank in bind.Tanks)
            {
                if (!tank) continue;
                data.FuelKg += tank.GetLevel(); cap += tank.GetCapacity();
                if (data.TankCount < data.TankFraction.Length)
                    data.TankFraction[data.TankCount++] = tank.GetCapacity() > 0f ? tank.GetLevel() / tank.GetCapacity() : 0f;
            }
            data.FuelRatio = cap > 0f ? data.FuelKg / cap : aircraft.GetFuelLevel();
            data.FuelLow = data.FuelRatio < .15f;

            // Cargo.
            var ramp = guard ? guard.ramp : null;
            data.RampState = guard && !guard.Unlatched ? "closed" : Mi26CargoGuard.RampState(ramp);
            float hinge = CargoContract.RampHingeAngle;
            data.RampTravel = ramp && !Mathf.Approximately(hinge, 0f) ? Mathf.Clamp01(Mi26CargoGuard.RampAngle(ramp) / hinge) : 0f;
            data.RampOpenDeg = Mathf.Abs(hinge);
            data.RampClosedInclinationDeg = CargoContract.RampClosedInclinationDeg;
            int c = 0;
            if (guard && guard.clamshells != null)
                foreach (var cl in guard.clamshells)
                {
                    if (c >= data.Clam.Length) break;
                    data.Clam[c].Side = cl ? cl.side : "?";
                    data.Clam[c].Travel = cl ? cl.Travel : 0f;
                    data.Clam[c].Lost = !cl || cl.Detached;
                    c++;
                }
            data.ClamCount = c;
            data.ExitOccupied = guard ? guard.OccupiedCount : 0;
            data.StationCount = 0;
            data.HookState = null; data.HookKg = 0f;
            foreach (var st in aircraft.weaponStations)
            {
                if (st == null) continue;
                foreach (var w in st.Weapons)
                    if (w is SlingloadHook hook && hook)
                    {
                        data.HookState = Legend(hook.deployState.ToString(), 12);
                        data.HookKg = hook.loadForce / Mathf.Max(.1f, -Physics.gravity.y);
                    }
                if (!st.Cargo || data.StationCount >= data.Stations.Length) continue;
                var s = data.Stations[data.StationCount++];
                s.Number = st.Number;
                // the hold is one station for all its units: name the one at the ramp
                var next = st.Weapons.Count > 0 && st.Weapons[0] is UnitCargo hold && hold ? hold.shownDefinition : null;
                s.Label = next ? Legend(next.unitName, 26)
                    : st.WeaponInfo ? Legend(string.IsNullOrEmpty(st.WeaponInfo.shortName) ? st.WeaponInfo.weaponName : st.WeaponInfo.shortName, 26) : "-";
                s.Ammo = st.Ammo; s.Full = st.FullAmmo;
            }
            // Gross weight + CG (art Y, forward +) from the live rigidbodies of every attached part.
            if (Time.unscaledTime >= nextMass)
            {
                nextMass = Time.unscaledTime + .25f;
                float mass = 0f; Vector3 moment = Vector3.zero;
                seenRb.Clear();
                foreach (var part in aircraft.GetAllParts())
                {
                    if (!part || part.IsDetached() || !part.rb || !seenRb.Add(part.rb)) continue;
                    mass += part.rb.mass; moment += part.rb.worldCenterOfMass * part.rb.mass;
                }
                data.GrossKg = mass;
                data.CgY = mass > 0f ? CargoContract.Art(t.InverseTransformPoint(moment / mass)).y : 0f;
                var band = CargoContract.CgBand;
                data.CgMin = band.x; data.CgMax = band.y;
            }

            // ND: nearest friendly airbase as HOME (the game has no player nav waypoint; DynamicMap waypoints command units).
            if (Time.unscaledTime >= nextSlow)
            {
                nextSlow = Time.unscaledTime + 1f;
                data.HasHome = false;
                try
                {
                    var hq = aircraft.NetworkHQ;
                    if (hq != null && hq.TryGetNearestAirbase(t.position, out var ab) && ab && ab.center)
                    {
                        var d = ab.center.position - t.position; d.y = 0f;
                        data.HasHome = true;
                        data.HomeName = Legend(ab.name, 21);
                        data.HomeBearingDeg = Mathf.Repeat(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 360f);
                        data.HomeKm = d.magnitude / 1000f;
                    }
                }
                catch { data.HasHome = false; }
            }
            data.Annunciations.Clear(); data.AnnunciationCritical.Clear();
            if (condition != null)
                for (int i = 0; i < condition.Count; i++) { data.Annunciations.Add(condition.Legend(i)); data.AnnunciationCritical.Add(condition.Critical(i)); }
            data.TimeS = Time.unscaledTime;
        }

        // Names from the game in the letters the panel type has. Kept, because the same few names return every cycle.
        static readonly Dictionary<string, string> legends = new Dictionary<string, string>();
        static string Legend(string name, int longest)
        {
            if (string.IsNullOrEmpty(name)) return "-";
            if (legends.TryGetValue(name, out var known)) return known;
            var text = new System.Text.StringBuilder(name.Length);
            foreach (char c in name.Replace("(Clone)", "").ToUpperInvariant())
                text.Append(c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || "+-./:%(),".IndexOf(c) >= 0 ? c : ' ');
            string result = text.ToString().Trim();
            if (result.Length > longest) result = result.Substring(0, longest).TrimEnd();
            return legends[name] = result.Length == 0 ? "-" : result;
        }

        // ---- draw -------------------------------------------------------------------------------------------------

        void Draw(Screen s, int index, Mi26Cockpit.LightMode mode)
        {
            if (s == null || s.renderers == null || s.renderers.Length == 0 || !s.renderers[0]) return;
            if (!s.material) Init(s, index);
            if ((int)mode != s.appliedMode) { Mi26Cockpit.ApplyEmission(s.material, mode, Mi26Cockpit.Surface.Mfd); s.appliedMode = (int)mode; }
            bool online = s.id != null && s.id.StartsWith("R") ? RightOnline : LeftOnline;
            string page = s.page;
            if (page == "ND")
            {
                ordered = online && feedWidth > 0;
                if (ordered) { page = target.Landing ? "LANDING" : "TARGET"; data.CamW = feedWidth; data.CamH = feedHeight; }
            }
            press[index].Start(s.texture, online ? p => p.Page(page, data, index) : Dark);
        }

        void Init(Screen s, int index)
        {
            press ??= new PagePress[screens.Length];
            press[index] ??= new PagePress(new InstrumentPanel(Mathf.Max(16, s.width) * Detail, Mathf.Max(16, s.height) * Detail));
            s.texture = press[index].Sheet("Mi26_MFD_" + s.id);
            var initMode = Mi26Cockpit.CurrentLightMode();
            s.material = CabinScreens.Material(s.renderers[0], s.texture, Mi26Cockpit.EmissionFor(Mi26Cockpit.LightMode.Day, Mi26Cockpit.Surface.Mfd));
            s.material.name = "Mi26_MFD_" + s.id;
            foreach (var r in s.renderers) if (r) r.sharedMaterial = s.material;
            Mi26Cockpit.ApplyEmission(s.material, initMode, Mi26Cockpit.Surface.Mfd);
            s.appliedMode = (int)initMode;
        }

        void OnDestroy()
        {
            target.Release();
            if (screens == null) return;
            foreach (var s in screens) { if (s?.texture) Destroy(s.texture); if (s?.material) Destroy(s.material); }
        }
    }

    // Snapshot of everything the pages show. Conventions: PitchDeg nose-up +, BankDeg right-wing-down +, headings true deg.
    public sealed class MfdData
    {
        public int CamW, CamH;                               // size of the target picture on the navigation display
        public sealed class Engine { public bool Ok; public float PowerPct, N1Pct, EgtC, TorquePct; }
        public sealed class Station { public int Number; public string Label; public int Ammo, Full; }
        public struct Leaf { public string Side; public float Travel; public bool Lost; }

        public float PitchDeg, BankDeg, HeadingDeg, TrackDeg, IasKmh, GsKmh, VsMps, BaroAltM, RadarAltM;
        public float RotorPct, TailPct, TorquePct;
        public readonly Engine[] Engines = { new Engine(), new Engine() };
        public int EngineCount;
        public float FuelKg, FuelRatio;
        public bool FuelLow;
        public readonly float[] TankFraction = new float[8];
        public int TankCount;
        public string RampState = "closed";
        public float RampTravel, RampOpenDeg, RampClosedInclinationDeg;
        public readonly Leaf[] Clam = new Leaf[2];
        public int ClamCount;
        public int ExitOccupied;
        public readonly Station[] Stations = { new Station(), new Station(), new Station(), new Station(), new Station(), new Station() };
        public int StationCount;
        public string HookState;
        public float HookKg, GrossKg, CgY, CgMin, CgMax;
        public bool HasHome;
        public string HomeName;
        public float HomeBearingDeg, HomeKm;
        public readonly List<string> Annunciations = new List<string>();
        public readonly List<bool> AnnunciationCritical = new List<bool>();
        public bool Nvg;
        public float TimeS;
    }
}
