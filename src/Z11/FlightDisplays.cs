using System;
using UnityEngine;

namespace Z11
{
    // Read the camera state after the game's HUD has chosen its page this frame.
    // Remote and AI aircraft allocate no displays.
    [DefaultExecutionOrder(10000)]
    public sealed class FlightDisplays : MonoBehaviour
    {
        // The flight page before the pilot, and the sight or systems page in the middle.
        public Renderer left, right;
        // The second seat and the distant mesh show the same two pages.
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
        InstrumentPanel panel;
        PagePress flight, centre;
        Texture2D leftTex, rightTex;
        Material leftMat, rightMat;
        readonly byte[] zones = new byte[10];
        int feedWidth, feedHeight;
        readonly float[] due = new float[2];
        float checkAt;
        MeshRenderer video;
        Material videoMat;
        static readonly Action<InstrumentPanel> Dark = p => p.Blank();
        static readonly System.Reflection.FieldInfo NativeCamera = typeof(TargetCam).GetField("cam",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        internal void Bind(Renderer face, char place, int level)
        {
            if (place == 'R')
            {
                if (level == 0) right = face; else rightRepeats.Add(face);
            }
            else if (level == 0 && place == 'L') left = face;
            else leftRepeats.Add(face);
        }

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
                return;
            }
            flight?.Collect(); centre?.Collect();
            float now = Time.unscaledTime;
            bool one = now >= due[0] && (flight == null || flight.Ready), two = now >= due[1] && (centre == null || centre.Ready);
            if (!one && !two) return;
            if (condition == null)
            {
                var parts = aircraft.GetAllParts();
                if (parts == null || parts.Count == 0) return;
                condition = new CockpitCondition(aircraft, parts, shafts);
                flight = new PagePress(new InstrumentPanel(720, 960));
                centre = new PagePress(panel = new InstrumentPanel(960, 720));
                if (left) leftMat = CabinScreens.Material(left, leftTex = flight.Sheet("Z11_Flight"), .74f);
                foreach (var r in leftRepeats) if (r) r.sharedMaterial = leftMat;
                if (right) rightMat = CabinScreens.Material(right, rightTex = centre.Sheet("Z11_Centre"), .74f);
                foreach (var r in rightRepeats) if (r) r.sharedMaterial = rightMat;
            }
            if (now >= checkAt)
            {
                checkAt = now + .03f;
                condition.Read();
                Annunciation = condition.Count > 0 ? condition.Legend(0) : "";
                Letters.Light(lettering, LeftOnline);
            }
            if (right) SyncVideo(); else HideVideo();
            // The flight page follows every frame, the others thirty times a second. The values
            // are read here and drawn on a worker until the next collection.
            if (one && leftTex) { due[0] = now + .015f; flight.Start(leftTex, Page(true)); }
            if (two && rightTex) { due[1] = now + .03f; centre.Start(rightTex, Page(false)); }
        }

        Action<InstrumentPanel> Page(bool primary)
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
            if (video && video.enabled) return p => p.Camera(a);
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
                // Reuse the authored centre screen geometry and UVs. Its backing
                // remains visible for the frame and the engine or damage line.
                var face = new GameObject("Z11_CentreVideo") { layer = right.gameObject.layer };
                face.transform.SetParent(right.transform, false);
                face.AddComponent<MeshFilter>().sharedMesh = right.GetComponent<MeshFilter>().sharedMesh;
                video = face.AddComponent<MeshRenderer>();
                video.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                video.receiveShadows = false;
                videoMat = new Material(rightMat) { name = "Z11_LiveVideo" };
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
            if (leftTex) Destroy(leftTex); if (rightTex) Destroy(rightTex);
            if (leftMat) Destroy(leftMat); if (rightMat) Destroy(rightMat);
        }
    }
}
