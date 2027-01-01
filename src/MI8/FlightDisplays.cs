using System;
using UnityEngine;

namespace Mi8
{
    // Render only the local player's cockpit, at instrument rate. Remote and AI aircraft allocate no displays.
    public sealed class FlightDisplays : MonoBehaviour
    {
        public Renderer left, right, leftMid, rightMid;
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
        PagePress press, second;            // one for each sheet: both are drawn at the same time
        Texture2D leftTex, rightTex;
        Material leftMat, rightMat;
        readonly byte[] zones = new byte[10], zonesRight = new byte[10];
        readonly float[] due = new float[2];
        float checkAt;
        readonly TargetWindow target = new TargetWindow();
        int feedWidth, feedHeight;
        bool framed, ordered;               // the right sheet has the frame of the target page; the drawing in work will have it
        static readonly Action<InstrumentPanel> Dark = p => p.Blank();

        void Start()
        {
            aircraft = GetComponent<Aircraft>();
            if (turbines == null || turbines.Length == 0)
                turbines = GetComponentsInChildren<TurbineEngine>(true);
        }

        void Update()
        {
            if (!GameManager.GetLocalAircraft(out var local) || local != aircraft ||
                CameraStateManager.cameraMode != CameraMode.cockpit)
            {
                target.Hide(rightMat, rightTex);
                return;
            }
            press?.Collect();
            if (second != null && second.Collect()) framed = ordered;
            var feed = RightOnline && right ? target.Feed(aircraft) : null;
            feedWidth = feed ? feed.width : 0;
            feedHeight = feed ? feed.height : 0;
            if (feed && framed) target.Show(rightMat, rightTex, feed, InstrumentPanel.VideoPixels(feedWidth, feedHeight, W, H, 0));
            else target.Hide(rightMat, rightTex);
            float now = Time.unscaledTime;
            bool one = now >= due[0] && (press == null || press.Ready), two = now >= due[1] && (second == null || second.Ready);
            if (!one && !two) return;
            if (condition == null)
            {
                var parts = aircraft.GetAllParts();
                if (parts == null || parts.Count == 0) return;
                condition = new CockpitCondition(aircraft, parts, shafts);
                press = new PagePress(new InstrumentPanel(W, H));
                second = new PagePress(new InstrumentPanel(W, H));
                if (left)
                {
                    leftMat = CabinScreens.Material(left, leftTex = press.Sheet("Mi8_Left"), .74f);
                    if (leftMid) leftMid.sharedMaterial = leftMat;
                }
                if (right)
                {
                    rightMat = CabinScreens.Material(right, rightTex = press.Sheet("Mi8_Right"), .74f);
                    if (rightMid) rightMid.sharedMaterial = rightMat;
                }
            }
            if (now >= checkAt)
            {
                checkAt = now + .03f;
                condition.Read();
                Annunciation = condition.Count > 0 ? condition.Legend(0) : "";
                Letters.Light(lettering, LeftOnline);
            }
            // The flight page follows every frame, the others thirty times a second. The values
            // are read here and drawn on a worker until the next collection.
            if (one && leftTex) { due[0] = now + .015f; press.Start(leftTex, Page(true)); }
            if (two && rightTex) { due[1] = now + .03f; second.Start(rightTex, Page(false)); }
        }

        Action<InstrumentPanel> Page(bool primary)
        {
            if (!primary) ordered = false;
            if (primary ? !LeftOnline : !RightOnline) return Dark;
            var a = new Readings { zones = primary ? zones : zonesRight, camW = feedWidth, camH = feedHeight };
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
            ordered = feedWidth > 0;
            bool landing = target.Landing;
            if (ordered) return p => p.Camera(a, landing);
            condition.Survey(ref a);
            return p => p.Systems(a);
        }

        void OnDestroy()
        {
            target.Release();
            if (leftTex) Destroy(leftTex); if (rightTex) Destroy(rightTex);
            if (leftMat) Destroy(leftMat); if (rightMat) Destroy(rightMat);
        }
    }
}
