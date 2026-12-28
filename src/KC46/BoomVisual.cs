using UnityEngine;
#if AERIALREFUEL
using AerialRefuel;
#endif

namespace KC46
{
    /// <summary>
    /// Draws the flying boom, its hoist cable and the operator's camera mount from the rig rows. All rows are drawn stowed (elevation
    /// StowElevation, azimuth 0, tube in) with rest 0. Row axes: KC46_BoomAzimuth along +-Y, KC46_BoomElevation along +-X as a child of
    /// it, KC46_BoomTube with the slide of one metre towards the nozzle, KC46_BoomElevator (the whole H-tail) along +-X and
    /// KC46_BoomRudder_L/_R square to it. A row that the rig does not have is reported once and left out.
    /// Lane test of these numbers: nozzle and tail against BoomMath.
    /// </summary>
    public sealed partial class BoomVisual : MonoBehaviour
    {
        // Same values as TankerSpec: elevation positive down, hinge in the aircraft frame (x, h, Datum - station of L39).
        internal const float StowElevation = -11.2f, Travel = 6.40f, StowedLength = 10.85f;
        internal static readonly Vector3 Pivot = new Vector3(0f, -1.00f, -17.60f);
        // Boom metres of the art: r from the hinge along the stowed tube, up square to it. Axle of the H-tail (boom.py FIN, TAIL_U, the
        // pivot of its rig row) and eye of the hoist cable (boom_rig.py EYE); drawn length of the cable below its fairlead (boom_rig.py drawn()).
        internal const float TailR = 8.00f, TailUp = .36f, EyeR = 4.30f, EyeUp = .292f, CableDrawn = .1165f;
        // The boom stays in the middle until its H-tail is clear of the tail cone, then the way to the side opens smoothly up to the full
        // angle at the upper working limit (BoomMath.AzimuthLimit, compared by the lane test).
        internal const float AzimuthFrom = 4f, AzimuthFull = 20f, AzimuthMost = 19f;
        // The H-tail lies along the stowed boom and stays level with the aircraft once the boom hangs below it.
        internal const float LevelBlend = 6f;                       // degrees about 0 over which it changes from one to the other
        internal const float FinsFree = 10f;                        // degrees below the stowed place at which the fins have full throw
        const float LooseLength = 1.60f;                            // m of cable left when the boom has gone

        static readonly string[] Names = { "KC46_BoomAzimuth", "KC46_BoomElevation", "KC46_BoomTube", "KC46_BoomElevator", "KC46_BoomRudder_L", "KC46_BoomRudder_R", "KC46_BoomCamera",
            "KC46_BoomCableAim", "KC46_BoomCable", "KC46_BoomCableUp" };
        const int Azimuth = 0, Elevation = 1, Tube = 2, Elevator = 3, RudderL = 4, RudderR = 5, Eye = 6, CableAim = 7, Cable = 8, CableUp = 9;

        public Aircraft aircraft;
        public UnitPart boom;                                       // null in the fallback without extra parts
        public UnitPart carrier;
        public Transform hinge;                                     // tanker axes at the pivot, on the carrier
        public Transform[] nodes;
        public float[] sense;                                       // sign of the row axis against +X, +Y (azimuth) or -Y (rudders)
        public Vector3[] slides;
        public Vector3 gimbalAt, cableEye;                          // gimbal frame in the hinge, eye in the elevation node
        public Quaternion gimbalTurn = Quaternion.identity;
        public BoomHit hit;
        public DirectorLights director;                             // set by Lamps.Mount
        /// <summary>Drawn pose, read by the displays and the tests.</summary>
        public float ElevationNow { get; private set; } = StowElevation;
        public float AzimuthNow { get; private set; }
        public float ExtensionNow { get; private set; }
        /// <summary>The boom is out of its stowed place or on its way: floods and nozzle lights are on.</summary>
        public bool Refuelling { get; private set; }
        public bool Complete => nodes[Azimuth] && nodes[Elevation] && nodes[Tube];
        /// <summary>Looks aft and down at the contact point. The rig node itself has the axes of the aircraft.</summary>
        public Transform CameraMount => eye;
        public Transform eye;

        internal static BoomVisual Install(Aircraft a)
        {
            var root = a.transform;
            var v = a.gameObject.AddComponent<BoomVisual>();
            v.aircraft = a;
            v.boom = ExtraParts.Enabled ? Rigging.Part("boom") : null;
            v.carrier = Rigging.Part("tail");
            v.hinge = new GameObject("KC46_BoomHinge").transform;
            v.hinge.SetParent(v.carrier.transform, false);
            v.hinge.SetPositionAndRotation(root.TransformPoint(Pivot), root.rotation);
            v.nodes = new Transform[Names.Length];
            v.sense = new float[Names.Length];
            v.slides = new Vector3[Names.Length];
            string missing = "";
            for (int i = 0; i < Names.Length; i++)
            {
                if (!Rigging.IsRow(Names[i])) { missing += " " + Names[i]; continue; }
                var row = RigFrames.Row(Names[i]);
                v.nodes[i] = Rigging.Node(Names[i]);
                v.slides[i] = RigFrames.Slide(root, v.nodes[i], Names[i]);
                v.sense[i] = Sense(i, row.axis);
            }
            if (v.nodes[Azimuth])
            {
                var gimbal = v.nodes[Azimuth].parent;
                v.gimbalAt = v.hinge.InverseTransformPoint(gimbal.position);
                v.gimbalTurn = Quaternion.Inverse(v.hinge.rotation) * gimbal.rotation;
            }
            if (v.nodes[Elevation]) v.cableEye = v.nodes[Elevation].InverseTransformPoint(root.TransformPoint(Along(EyeR, EyeUp)));
            if (v.nodes[Eye])
            {
                v.eye = new GameObject("KC46_BoomEye").transform;
                v.eye.SetParent(v.nodes[Eye], false);
                v.eye.rotation = root.rotation * VideoDisplay.AftLook;
            }
            if (missing.Length > 0) Rigging.Log("boom rows not in the rig:" + missing);
            if (v.boom && v.nodes[Elevation]) v.hit = BoomHit.Install(a, v.boom, v.nodes[Elevation], Axis, StowedLength);
            return v;
        }

        // ---- pure arithmetic, used by the console test ----
        /// <summary>Direction of the stowed boom and the one square to it, aircraft frame.</summary>
        static Vector3 Axis { get { double e = -StowElevation * System.Math.PI / 180; return new Vector3(0f, (float)System.Math.Sin(e), (float)-System.Math.Cos(e)); } }
        /// <summary>Point r metres along the stowed boom and up metres above its axis, aircraft frame.</summary>
        internal static Vector3 Along(float r, float up) { var d = Axis; return new Vector3(0f, Pivot.y + r * d.y - up * d.z, Pivot.z + r * d.z + up * d.y); }
        static float Sense(int i, Vector3 axis) => (i == Azimuth ? axis.y : i == RudderL || i == RudderR ? -axis.y : axis.x) < 0f ? -1f : 1f;
        /// <summary>Turn of a node about its own row axis, degrees. The boom points aft, so down is a negative turn about +X and right a
        /// negative turn about +Y; a surface has its trailing edge up with a positive turn about +X and to the right with one about -Y.
        /// deflect as in ITankerVisual: x elevator, + = trailing edge down; y rudders, + = trailing edge to the right.</summary>
        internal static float Turn(int i, float sense, float elevation, float azimuth, Vector2 deflect)
        {
            float free = Ease((elevation - StowElevation) / FinsFree);
            return sense * (i == Azimuth ? -azimuth : i == Elevation ? StowElevation - elevation : i == Elevator ? Level(elevation) - deflect.x * free : deflect.y * free);
        }
        /// <summary>Trailing edge up against the tube that keeps the H-tail level.</summary>
        internal static float Level(float elevation)
        {
            float x = elevation + LevelBlend;
            return x <= 0f ? 0f : x >= 2f * LevelBlend ? elevation : x * x / (4f * LevelBlend);
        }
        /// <summary>Largest azimuth to either side at an elevation, degrees.</summary>
        internal static float AzimuthLimit(float elevation) => AzimuthMost * Ease((elevation - AzimuthFrom) / (AzimuthFull - AzimuthFrom));
        static float Ease(float t) { t = t < 0f ? 0f : t > 1f ? 1f : t; return t * t * (3f - 2f * t); }

        /// <summary>The drawn boom can still be moved: hinge and part are on the aircraft.</summary>
        internal bool Whole => carrier && !carrier.IsDetached() && (!boom || !boom.IsDetached());

        internal void Set(float elevation, float azimuth, float extension, Vector2 deflect)
        {
            if (!Whole || !Complete) return;
            float side = AzimuthLimit(elevation);
            if (elevation < AzimuthFull) azimuth = Mathf.Clamp(azimuth, -side, side);
            ElevationNow = elevation; AzimuthNow = azimuth; ExtensionNow = extension;
            // The pose is given at the hinge on the tail cone. The boom is a body of its own and gives a little in its link, so its gimbal is put there.
            nodes[Azimuth].parent.SetPositionAndRotation(hinge.TransformPoint(gimbalAt), hinge.rotation * gimbalTurn);
            for (int i = Azimuth; i <= RudderR; i++)
                if (i != Tube && nodes[i]) nodes[i].localRotation = Quaternion.Euler(Turn(i, sense[i], elevation, azimuth, deflect), 0f, 0f);
            nodes[Tube].localPosition = slides[Tube] * Mathf.Clamp(extension, 0f, Travel);
            if (nodes[CableAim])
            {
                var to = nodes[CableAim].parent.InverseTransformPoint(nodes[Elevation].TransformPoint(cableEye));
                float length = to.magnitude;
                if (length > .01f) Line(to / length, length);
            }
            if (hit) hit.Pose(elevation);
        }

        // ---- hoist cable ----
        Vector3 run = Vector3.zero;                                 // cable direction in the fairlead frame
        float paid = CableDrawn;
        /// <summary>Cable from the fairlead along a unit direction of the fairlead frame. The lower piece pays out in full, the one above by half.</summary>
        void Line(Vector3 direction, float length)
        {
            run = direction; paid = length;
            var drawn = slides[Cable].normalized;
            if (drawn == Vector3.zero) return;
            nodes[CableAim].localRotation = Quaternion.FromToRotation(drawn, direction);
            float more = length - CableDrawn;
            if (nodes[Cable]) nodes[Cable].localPosition = drawn * more;
            if (nodes[CableUp]) nodes[CableUp].localPosition = drawn * (more * .5f);
        }
        // The boom has gone: the end that is left hangs from the fairlead and trails in the wind.
        void Loose(float dt)
        {
            var body = aircraft ? aircraft.rb : null;
            var wind = body ? -body.linearVelocity : Vector3.zero;
            float speed = wind.magnitude;
            var way = Vector3.down + (speed > 1f ? wind / speed * Mathf.Min(speed * speed / 484f, 30f) : Vector3.zero);
            way += carrier.transform.right * (.05f * Mathf.Min(1f, speed / 60f) * way.magnitude * Mathf.Sin(Time.time * 11f));
            var target = nodes[CableAim].parent.InverseTransformDirection(way).normalized;
            if (run == Vector3.zero) run = slides[Cable].normalized;
            float k = 1f - Mathf.Exp(-dt * 4f);
            Line(Vector3.Slerp(run, target, k).normalized, Mathf.Lerp(paid, LooseLength, k));
        }

        // Landing and rolling out change the live collider without a new boom pose.
        float next;
        void LateUpdate()
        {
            if (boom && boom.IsDetached())
            {
                Refuelling = false;
                if (nodes[CableAim] && carrier && !carrier.IsDetached()) Loose(Time.deltaTime);
                return;
            }
            if (BoomHit.MeasureReceiver && hit) hit.Measure(ExtensionNow);
            if (!hit || Time.time < next) return;
            next = Time.time + .5f;
            hit.Pose(ElevationNow);
        }
    }

#if AERIALREFUEL
    public sealed partial class BoomVisual : ITankerVisual
    {
        const float LightsFrom = 600f;                              // m from the contact point; farther off no receiver is near
        Transform ITankerVisual.Hinge => hinge;
        Transform ITankerVisual.Camera => CameraMount;
        void ITankerVisual.Draw(float elevation, float azimuth, float extension, Vector2 finDeflect, BoomState state)
        {
            Refuelling = state != BoomState.Stowed && state != BoomState.Broken && Whole;
            if (state != BoomState.Broken) Set(elevation, azimuth, extension, finDeflect);
        }
        void ITankerVisual.Lights(DirectorCue cue, BoomState state)
        {
            if (!director) return;
            bool work = state == BoomState.Trail || state == BoomState.Track || state == BoomState.Contact || state == BoomState.Release;
            // The breakaway call ends the session, so its cue is no longer valid while the lights still have to flash.
            director.Show(cue.UpDown, cue.ForeAft, work && cue.Valid && cue.Range < LightsFrom, Refuelling && cue.Flash);
        }
    }
#endif
}
