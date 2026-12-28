using System;
using UnityEngine;

namespace Z9
{
    // Read the camera state after the game's HUD has chosen its page this frame.
    // Remote and AI aircraft allocate no displays.
    [DefaultExecutionOrder(10000)]
    public sealed class FlightDisplays : MonoBehaviour
    {
        public Renderer left, right, wheelLights;
        // The left seat's upper screen repeats the flight page. The centre screen and the left seat's lower one keep the
        // systems page, also while the right seat's lower screen shows the sight camera.
        public System.Collections.Generic.List<Renderer> leftRepeats = new System.Collections.Generic.List<Renderer>();
        public System.Collections.Generic.List<Renderer> rightRepeats = new System.Collections.Generic.List<Renderer>();
        Aircraft aircraft;
        public RotorShaft[] shafts;
        public TurbineEngine[] turbines;
        public DuctedFan tail;
        public Material lettering;
        CockpitCondition condition;
        public bool LeftOnline => condition != null && condition.LeftOnline;
        public bool RightOnline => condition != null && condition.RightOnline;
        public string Annunciation { get; private set; } = "";
        const int W = 960, H = 720;
        InstrumentPanel panel;
        PagePress press;
        Texture2D leftTex, rightTex, systemsTex;
        Material leftMat, rightMat, systemsMat, wheelMat;
        LandingGear.GearState wheelState = (LandingGear.GearState)(-1);
        bool wheelPower;
        readonly byte[] zones = new byte[10];
        int feedWidth, feedHeight;
        float next;
        int turn;
        MeshRenderer video;
        Material videoMat;
        static readonly Action<InstrumentPanel> Dark = p => p.Blank();
        static readonly System.Reflection.FieldInfo NativeCamera = typeof(TargetCam).GetField("cam",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        void Start()
        {
            aircraft = GetComponent<Aircraft>();
            if (turbines == null || turbines.Length == 0)
                turbines = GetComponentsInChildren<TurbineEngine>(true);
        }

        // Green with the wheels down and locked, amber on the way, dark with the wheels up or without power.
        void WheelLights()
        {
            if (!wheelLights || wheelMat && aircraft.gearState == wheelState && LeftOnline == wheelPower) return;
            if (!wheelMat) wheelMat = CabinScreens.Material(wheelLights, Texture2D.whiteTexture, 1f);
            wheelState = aircraft.gearState; wheelPower = LeftOnline;
            wheelMat.SetColor("_EmissionColor", !wheelPower || wheelState == LandingGear.GearState.LockedRetracted ? Color.black
                : wheelState == LandingGear.GearState.LockedExtended ? new Color(.02f, .85f, .10f) : new Color(1f, .42f, .02f));
            var glass = new Color(.10f, .16f, .11f);
            wheelMat.color = glass;
            if (wheelMat.HasProperty("_BaseColor")) wheelMat.SetColor("_BaseColor", glass);
        }

        void LateUpdate()
        {
            if (!GameManager.GetLocalAircraft(out var local) || local != aircraft ||
                CameraStateManager.cameraMode != CameraMode.cockpit)
            {
                HideVideo();
                return;
            }
            press?.Collect();
            if (Time.unscaledTime < next || press != null && !press.Ready) return;
            next = Time.unscaledTime + .025f;
            if (condition == null)
            {
                var parts = aircraft.GetAllParts();
                if (parts == null || parts.Count == 0) return;
                condition = new CockpitCondition(aircraft, parts, shafts);
                panel = new InstrumentPanel(W, H);
                press = new PagePress(panel);
                if (left) leftMat = CabinScreens.Material(left, leftTex = press.Sheet("Z9_Left"), .74f);
                foreach (var r in leftRepeats) if (r) r.sharedMaterial = leftMat;
                if (right) rightMat = CabinScreens.Material(right, rightTex = press.Sheet("Z9_Right"), .74f);
                foreach (var r in rightRepeats)
                    if (!r) continue;
                    else if (systemsMat) r.sharedMaterial = systemsMat;
                    else systemsMat = CabinScreens.Material(r, systemsTex = press.Sheet("Z9_Systems"), .74f);
            }
            condition.Read();
            Annunciation = condition.Count > 0 ? condition.Legend(0) : "";
            Letters.Light(lettering, LeftOnline);
            WheelLights();
            if (right) SyncVideo(); else HideVideo();
            // One page per tick, each about thirteen times a second. The values
            // are read here and drawn on a worker until the next collection.
            turn = (turn + 1) % 3;
            var texture = turn == 0 ? leftTex : turn == 1 ? rightTex : systemsTex;
            if (texture) press.Start(texture, Page(turn == 0, turn == 1));
        }

        Action<InstrumentPanel> Page(bool primary, bool camera)
        {
            if (primary ? !LeftOnline : !RightOnline) return Dark;
            var a = new Readings { zones = zones, camW = feedWidth, camH = feedHeight };
            CabinScreens.Read(aircraft, ref a);
            CabinScreens.Read(shafts, turbines, ref a);
            a.tail = tail ? tail.GetRPM() * Airframe.TailVisualRpm / Airframe.TailRpm : 0;
            int index = 0;
            if (!primary && LeftOnline && condition.Count > 1)
                index = 1 + Mathf.FloorToInt(Time.unscaledTime / 2.2f) % (condition.Count - 1);
            if (condition.Count > 0)
            {
                a.alert = condition.Legend(index);
                a.critical = condition.Critical(index);
                a.extra = condition.Count - 1;
            }
            if (primary) return p => p.Flight(a);
            if (camera && video && video.enabled) return p => p.Camera(a);
            condition.Survey(ref a);
            return p => p.Systems(a);
        }

        // The game owns this texture, the camera, and when it renders. Binding the
        // live texture directly keeps video at its native frame rate and resolution.
        // The slower instrument tick only updates the frame and power state.
        void SyncVideo()
        {
            var source = aircraft.targetCam;
            var camera = RightOnline && source ? NativeCamera?.GetValue(source) as Camera : null;
            var feed = camera && camera.isActiveAndEnabled ? camera.targetTexture : null;
            if (!feed || !feed.IsCreated() || feed.width < 1 || feed.height < 1)
            {
                HideVideo();
                return;
            }
            if (!video)
            {
                // Reuse the authored right LCD geometry and UVs. Its backing
                // remains visible for the frame and the engine or damage line.
                var face = new GameObject("Z9_RightVideo") { layer = right.gameObject.layer };
                face.transform.SetParent(right.transform, false);
                face.AddComponent<MeshFilter>().sharedMesh = right.GetComponent<MeshFilter>().sharedMesh;
                video = face.AddComponent<MeshRenderer>();
                video.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                video.receiveShadows = false;
                videoMat = new Material(rightMat) { name = "Z9_LiveVideo" };
                video.sharedMaterial = videoMat;
            }
            if (videoMat.mainTexture != feed)
            {
                videoMat.mainTexture = feed;
                if (videoMat.HasProperty("_BaseMap")) videoMat.SetTexture("_BaseMap", feed);
                if (videoMat.HasProperty("_EmissionMap")) videoMat.SetTexture("_EmissionMap", feed);
            }
            // Preserve the entire native image below the engine or damage line.
            var b = right.localBounds;
            feedWidth = feed.width;
            feedHeight = feed.height;
            panel.VideoRect(feedWidth, feedHeight, out float x, out float y, out float w, out float h);
            var scale = new Vector3(w / 720, h / 540, 1);
            var centre = b.center + new Vector3(b.size.x * ((x + .5f*w) / 720 - .5f),
                b.size.y * ((y + .5f*h) / 540 - .5f), -.0008f);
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
            if (leftTex) Destroy(leftTex); if (rightTex) Destroy(rightTex); if (systemsTex) Destroy(systemsTex);
            if (leftMat) Destroy(leftMat); if (rightMat) Destroy(rightMat); if (systemsMat) Destroy(systemsMat); if (wheelMat) Destroy(wheelMat);
        }
    }
}
