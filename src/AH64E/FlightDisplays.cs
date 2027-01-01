using System;
using UnityEngine;

namespace AH64E
{
    // The pilot's two displays: which page each one shows, its keys, and the hand-over to the drawing thread.
    // Reads the camera state after the game's HUD has chosen its page this frame.
    // Remote and AI aircraft allocate no displays.
    [DefaultExecutionOrder(10000)]
    public sealed class FlightDisplays : MonoBehaviour
    {
        public Renderer left, right;
        Aircraft aircraft;
        public RotorShaft[] shafts;
        public TurbineEngine[] turbines;
        public DuctedFan tail;
        public Material lettering;

        // One display. The page the pilot chose stays; auto lets the sensor picture come up by itself.
        sealed class Face
        {
            internal Renderer glass;
            internal Texture2D picture;
            internal Material material;
            internal Page page, first;
            internal bool auto = true;
            internal readonly InstrumentPanel.Soft[] softs = new InstrumentPanel.Soft[24];
            internal int softCount;
            // Each display has its own worker, canvas and copy of the readings: all of them can be drawn at the same time.
            internal InstrumentPanel panel;
            internal PagePress press;
            internal readonly Readings data = new Readings();
            internal Action<InstrumentPanel> draw;
            internal float next;
        }
        readonly Face[] faces = { new Face(), new Face() };
        CockpitCondition condition;
        CabinScreens senses;
        readonly Readings readings = new Readings();
        public bool LeftOnline => condition != null && condition.LeftOnline;
        public bool RightOnline => condition != null && condition.RightOnline;
        public string Annunciation { get; private set; } = "";
        internal float Minutes => senses?.Minutes ?? 0;
        const int Pixels = 800;
        const float Bright = .74f;
        // Seconds between two drawings of each page, in the order of Page: flight with every frame, map fast, lists ten times a second.
        static readonly float[] Period = { .015f,.05f,.03f,.05f,.1f,.1f,.1f,.05f };
        static readonly float[] Levels = { .22f, .45f, .7f, 1f };
        PylonCount pylons;
        int brightness = 3, feedWidth, feedHeight, hurried = -1;
        float checkAt, range = 10000;
        bool read;                          // the readings of this frame are in
        MeshRenderer video;
        Material videoMat;
        static readonly Action<InstrumentPanel> Dark = p => { p.Blank(); p.softCount = 0; };
        static readonly System.Reflection.FieldInfo NativeCamera = typeof(TargetCam).GetField("cam",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        // Only the weapon and the countermeasure line of the head-up display read this flag. The game sets it for the donor's
        // screen, which this aircraft does not have, and its own pages never show the countermeasures.
        static readonly System.Reflection.MethodInfo NativeScreen = typeof(Aircraft).GetProperty("HasTacScreen")?.GetSetMethod(true);

        void Start()
        {
            aircraft = GetComponent<Aircraft>();
            if (turbines == null || turbines.Length == 0)
                turbines = GetComponentsInChildren<TurbineEngine>(true);
        }

        void LateUpdate()
        {
            if (!GameManager.GetLocalAircraft(out var local) || local != aircraft ||
                CameraStateManager.cameraMode != CameraMode.cockpit)
            {
                HideVideo();
                aimed = -1; finger = Touch.None;
                return;
            }
            foreach (var f in faces)
                if (f.press != null && f.press.Collect())
                {
                    Array.Copy(f.panel.softs, f.softs, f.softs.Length);
                    f.softCount = f.panel.softCount;
                }
            if (condition != null) Keys();
            if (condition == null && !Begin()) return;
            float now = Time.unscaledTime;
            if (now >= checkAt)
            {
                checkAt = now + .03f;
                condition.Read();
                TakeOff();
                Annunciation = condition.Count > 0 ? condition.Legend(0) : "";
                Letters.Light(lettering, LeftOnline);
            }
            var video_ = Feed();
            Show(video_);
            // Every display that is due starts now. The one under the finger does not wait for its time. The values
            // are read here and drawn on a worker until the next collection.
            hurried = touched; touched = -1;
            read = false;
            for (int k = 0; k < faces.Length; k++)
            {
                var f = faces[k];
                if (!f.picture || !f.glass) continue;
                if (!f.press.Ready) { if (k == hurried) touched = k; continue; }
                if (k != hurried && now < f.next) continue;
                f.next = now + Period[(int)Shown(k)];
                f.press.Start(f.picture, Online(k) ? Compose(k) : Dark);
            }
        }

        bool Begin()
        {
            var parts = aircraft.GetAllParts();
            if (parts == null || parts.Count == 0) return false;
            condition = new CockpitCondition(aircraft, parts, shafts, turbines, tail);
            senses = new CabinScreens(aircraft, shafts, turbines, tail);
            pylons = new PylonCount(aircraft);
            NativeScreen?.Invoke(aircraft, new object[] { false });
            foreach (var f in faces)
            {
                f.press = new PagePress(f.panel = new InstrumentPanel(Pixels, Pixels));
                f.draw = p => p.Draw(f.data);
            }
            faces[0].glass = left; faces[1].glass = right;
            // On the ground the pilot starts with the engines, in the air with the flight page.
            faces[0].first = faces[0].page = aircraft.radarAlt < 5 && aircraft.speed < 5 ? Page.Engine : Page.Flight;
            faces[1].first = faces[1].page = Page.Map;
            for (int i = 0; i < 2; i++)
                if (faces[i].glass) faces[i].material = CabinScreens.Material(faces[i].glass, faces[i].picture = faces[i].press.Sheet(i == 0 ? "AH64E_Left" : "AH64E_Right"), Bright);
            return true;
        }

        bool Online(int i) => i == 0 ? LeftOnline : RightOnline;
        // The page a display shows now. The sensor picture takes the starboard one while the native camera runs.
        Page Shown(int i) => faces[i].auto && i == 1 && feedWidth > 0 ? Page.Video : faces[i].page;

        // The engine page is for starting up. Once the aircraft has left the ground the port display changes to the flight
        // page by itself, unless the pilot has chosen another one before.
        void TakeOff()
        {
            var face = faces[0];
            if (face.first != Page.Engine || aircraft.radarAlt < 8 && aircraft.speed < 12) return;
            face.first = Page.Flight;
            if (face.auto) face.page = Page.Flight;
        }

        Action<InstrumentPanel> Compose(int i)
        {
            if (!read)
            {
                read = true;
                condition.Survey(readings);
                senses.Read(readings, Time.unscaledTime);
                var r = readings;
                pylons.Read(ref r);
                float glow = Bright * Levels[brightness] * CabinScreens.Daylight(senses.Hour);
                for (int k = 0; k < 2; k++) CabinScreens.Glow(faces[k].material, glow);
                CabinScreens.Glow(videoMat, glow);
            }
            readings.page = Shown(i);
            readings.hot = aimed == i ? finger : Touch.None;
            readings.mapRange = range;
            readings.camW = feedWidth; readings.camH = feedHeight;
            Snapshot<Readings>.Copy(readings, faces[i].data);
            return faces[i].draw;
        }

        // Values for the up-front display. Called on the main thread by the instruments, which own its drawing.
        internal void Describe(InstrumentPanel.UpFront u)
        {
            if (condition == null) return;
            u.count = condition.Count;
            for (int i = 0; i < u.count && i < u.faults.Length; i++) { u.faults[i] = condition.Legend(i); u.severe[i] = condition.Critical(i); }
            u.missiles = readings.missiles; u.imperial = readings.imperial;
            u.fuel = Mathf.RoundToInt(readings.fuelKg * (u.imperial ? 2.204623f : 1)); u.low = readings.fuel < .2f;
            u.rotor = Mathf.RoundToInt(readings.nr * 100); u.heading = Mathf.RoundToInt(readings.heading) % 360;
            u.clock = readings.clock; u.weapon = readings.weapon; u.left = readings.weaponLeft; u.cm = 0;
            for (int i = 0; i < readings.counterCount; i++) if (readings.counters[i].active) u.cm = readings.counters[i].left;
        }

        // ---- keys ----
        // Hold Right Ctrl: the middle of the view (or the free mouse pointer) is the finger. The key under it lights up, the
        // middle mouse button presses it; on the bare glass it steps to the next page. Right Ctrl with 1 and 2 steps the pages of
        // the port display back and on, with 4 and 5 those of the starboard one, with 3 the brightness; 0 restores all.
        // The project does not reference the input module of the player, so its four calls are bound by name, once.
        static class Hand
        {
            static readonly Type Native = Type.GetType("UnityEngine.Input, UnityEngine.InputLegacyModule", true);
            static T Bind<T>(string name, params Type[] take) where T : Delegate => (T)Delegate.CreateDelegate(typeof(T), Native.GetMethod(name, take));
            internal static readonly Func<KeyCode, bool> Held = Bind<Func<KeyCode, bool>>("GetKey", typeof(KeyCode)), Down = Bind<Func<KeyCode, bool>>("GetKeyDown", typeof(KeyCode));
            internal static readonly Func<int, bool> Mouse = Bind<Func<int, bool>>("GetMouseButtonDown", typeof(int));
            internal static readonly Func<Vector3> Pointer = Bind<Func<Vector3>>("get_mousePosition");
        }

        int aimed = -1, touched = -1;
        Touch finger;
        void Keys()
        {
            bool armed = LeftOnline && Application.isFocused && Time.timeScale > 0 && Hand.Held(KeyCode.RightControl) &&
                !DynamicMap.mapMaximized && !RadialMenuMain.IsInUse();
            int face = -1; var touch = Touch.None;
            if (armed)
            {
                var state = SceneSingleton<CameraStateManager>.i;
                var eye = state && state.cockpitCamRender && state.cockpitCamRender.isActiveAndEnabled ? state.cockpitCamRender : Camera.main;
                if (eye)
                {
                    var pointer = Cursor.visible && Cursor.lockState != CursorLockMode.Locked ? Hand.Pointer() : new Vector3(Screen.width * .5f, Screen.height * .5f);
                    face = HitTest(eye.ScreenPointToRay(pointer), out touch);
                }
            }
            if (face != aimed || touch != finger)
            {
                touched = face >= 0 ? face : aimed;
                aimed = face; finger = touch;
            }
            if (!armed) return;
            if (Hand.Mouse(2) && face >= 0)
            {
                if (touch != Touch.None) Press(face, touch); else if (onGlass) Step(face, 1);
            }
            if (Hand.Down(KeyCode.Alpha1)) Step(0, -1);
            if (Hand.Down(KeyCode.Alpha2)) Step(0, 1);
            if (Hand.Down(KeyCode.Alpha4)) Step(1, -1);
            if (Hand.Down(KeyCode.Alpha5)) Step(1, 1);
            if (Hand.Down(KeyCode.Alpha3)) brightness = (brightness + Levels.Length - 1) % Levels.Length;
            if (Hand.Down(KeyCode.Alpha0)) Press(0, Touch.Reset);
        }

        bool onGlass;
        // Display under the ray and the key on it: a label on the glass, or a key of the frame beside it.
        internal int HitTest(Ray ray, out Touch touch)
        {
            touch = Touch.None; onGlass = false;
            int hit = -1; float nearest = 3f;                         // metres
            for (int i = 0; i < faces.Length; i++)
            {
                var glass = faces[i].glass;
                if (!glass || !Online(i)) continue;
                var body = glass.transform; var b = glass.localBounds;
                Vector3 o = body.InverseTransformPoint(ray.origin), d = body.InverseTransformDirection(ray.direction);
                if (d.z <= .05f) continue;                            // seen from behind or edge on
                float t = (b.center.z - o.z) / d.z;
                if (t <= 0 || t >= nearest) continue;
                float x = o.x + d.x * t - b.center.x, y = o.y + d.y * t - b.center.y, half = CabinDims.Glass * .5f;
                if (Mathf.Abs(x) < half && Mathf.Abs(y) < half)
                {
                    nearest = t; hit = i; onGlass = true;
                    touch = InstrumentPanel.Find(faces[i].softs, faces[i].softCount, (x / CabinDims.Glass + .5f) * InstrumentPanel.Side, (y / CabinDims.Glass + .5f) * InstrumentPanel.Side);
                    continue;
                }
                foreach (var k in CabinDims.Keys)
                {
                    if (Mathf.Abs(x - k.x) > CabinDims.KeyWidth * .5f || Mathf.Abs(y - k.y) > CabinDims.KeyHeight * .5f) continue;
                    var own = Printed(k.row, k.n);
                    if (own == Touch.None) own = InstrumentPanel.Find(faces[i].softs, faces[i].softCount, k.row, k.n);
                    if (own == Touch.None) break;
                    nearest = t; hit = i; onGlass = false; touch = own;
                    break;
                }
            }
            return hit;
        }

        // Page keys with their name on the cap, the same on every page.
        static Touch Printed(char row, int n)
        {
            switch (row)
            {
                case 'L': return n == 7 ? Touch.Radar : n == 8 ? Touch.Weapons : Touch.None;
                case 'R': return n == 7 ? Touch.Video : n == 8 ? Touch.Comm : n == 9 ? Touch.Reset : Touch.None;
                case 'B': return n == 7 ? Touch.Map : n == 8 ? Touch.Systems : Touch.None;
                default: return Touch.None;
            }
        }

        void Choose(int i, Page page) { faces[i].page = page; faces[i].auto = false; touched = i; }
        void Step(int i, int way) => Choose(i, (Page)(((int)Shown(i) + way + 8) % 8));

        // Weapon and countermeasure keys use the native calls behind the keys of the game.
        internal void Press(int i, Touch touch)
        {
            touched = i;
            if (touch >= Touch.Flight && touch <= Touch.Video) { Choose(i, (Page)(touch - Touch.Flight)); return; }
            switch (touch)
            {
                case Touch.Dimmer: brightness = Mathf.Max(0, brightness - 1); return;
                case Touch.Brighter: brightness = Mathf.Min(Levels.Length - 1, brightness + 1); return;
                case Touch.RangeDown: range = Mathf.Max(2500, range * .5f); return;
                case Touch.RangeUp: range = Mathf.Min(80000, range * 2); return;
                case Touch.Reset:
                    foreach (var f in faces) { f.page = f.first; f.auto = true; }
                    brightness = 3; range = 10000;
                    return;
            }
            if (!GameManager.flightControlsEnabled) return;
            var arms = aircraft.weaponManager;
            if (touch == Touch.WeaponPrev && arms) arms.PreviousWeaponStation();
            else if (touch == Touch.WeaponNext && arms) arms.NextWeaponStation();
            else if (touch == Touch.Counter && aircraft.countermeasureManager.GetActiveCountermeasure()) aircraft.countermeasureManager.NextCountermeasure();
        }

        // ---- sensor picture ----
        // The game owns this texture, the camera, and when it renders. Binding the
        // live texture directly keeps video at its native frame rate and resolution.
        RenderTexture Feed()
        {
            var source = aircraft.targetCam;
            var camera = LeftOnline && source ? NativeCamera?.GetValue(source) as Camera : null;
            var feed = camera && camera.isActiveAndEnabled ? camera.targetTexture : null;
            bool good = feed && feed.IsCreated() && feed.width > 0 && feed.height > 0;
            // The picture comes up by itself again with the next target.
            if (!good && feedWidth > 0) faces[1].auto = true;
            feedWidth = good ? feed.width : 0; feedHeight = good ? feed.height : 0;
            return good ? feed : null;
        }

        void Show(RenderTexture feed)
        {
            int at = !feed ? -1 : Online(1) && faces[1].glass && Shown(1) == Page.Video ? 1 : Online(0) && faces[0].glass && Shown(0) == Page.Video ? 0 : -1;
            if (at < 0) { HideVideo(); return; }
            var glass = faces[at].glass;
            if (!video)
            {
                // Reuse the authored glass geometry and UVs. The page behind it keeps the frame, the keys and the status line.
                video = new GameObject("AH64E_LiveVideo") { layer = glass.gameObject.layer }.AddComponent<MeshRenderer>();
                video.gameObject.AddComponent<MeshFilter>();
                video.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                video.receiveShadows = false;
                videoMat = new Material(faces[at].material) { name = "AH64E_LiveVideo" };
                video.sharedMaterial = videoMat;
            }
            if (video.transform.parent != glass.transform)
            {
                video.transform.SetParent(glass.transform, false);
                video.GetComponent<MeshFilter>().sharedMesh = glass.GetComponent<MeshFilter>().sharedMesh;
            }
            if (videoMat.mainTexture != feed)
            {
                videoMat.mainTexture = feed;
                if (videoMat.HasProperty("_BaseMap")) videoMat.SetTexture("_BaseMap", feed);
                if (videoMat.HasProperty("_EmissionMap")) videoMat.SetTexture("_EmissionMap", feed);
            }
            var b = glass.localBounds;
            InstrumentPanel.VideoRect(feedWidth, feedHeight, out float x, out float y, out float w, out float h);
            const float side = InstrumentPanel.Side;
            var scale = new Vector3(w / side, h / side, 1);
            var centre = b.center + new Vector3(b.size.x * ((x + .5f*w) / side - .5f), b.size.y * ((y + .5f*h) / side - .5f), -.0008f);
            video.transform.localScale = scale;
            video.transform.localPosition = centre - Vector3.Scale(scale, b.center);
            video.enabled = true;
        }

        void HideVideo()
        {
            if (video) video.enabled = false;
        }

        void OnDisable() => HideVideo();

        void OnDestroy()
        {
            if (video) Destroy(video.gameObject);
            if (videoMat) Destroy(videoMat);
            foreach (var f in faces) { if (f.picture) Destroy(f.picture); if (f.material) Destroy(f.material); }
        }
    }
}
