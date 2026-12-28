// J35CockpitData: the cockpit records the runtime drives (standby dials, owned screen pages).
namespace J35Runtime
{
    public static class J35CockpitData
    {
        // ---- standby dials (instruments[], MiG-31 Spec shape). Kind 0 = needle, 1 = attitude (roll pivot + pitch-shifted card).
        // FrameGo = the GameObject the builder makes for the pivot frame marker (its goName); MovingRow = the renderer on that frame.
        public static readonly string[] DialId = { "SBY_ASI", "SBY_ADI", "SBY_ALT" };
        public static readonly string[] DialSource = { "Speed", "Attitude", "Height" };
        public static readonly string[] DialFrameGo = { "J35_J35_Analog_SBY_ASI_NeedlePivot", "J35_J35_Analog_SBY_ADI_RollPivot", "J35_J35_Analog_SBY_ALT_NeedlePivot" };
        public static readonly string[] DialMovingRow = { "SbyAsiMoving_Cockpit", "SbyAdiMoving_Cockpit", "SbyAltMoving_Cockpit" };
        public static readonly int[] DialKind = { 0, 1, 0 };
        public static readonly float[] DialMin = { 0.0f, -45.0f, 0.0f };
        public static readonly float[] DialMax = { 2000.0f, 45.0f, 20.0f };
        public static readonly float[] DialStartDeg = { 225.0f, 0.0f, 225.0f };
        public static readonly float[] DialSweepDeg = { -270.0f, 0.0f, -270.0f };
        public static readonly float[] DialRestDeg = { 225.0f, 0.0f, 225.0f };
        public static readonly float[] DialPitchWindow = { 0.0f, 45.0f, 0.0f };
        public static readonly float[] DialRadius = { 0.0252f, 0.0252f, 0.0252f };
        public static readonly float[] DialAperture = { 0.00936f, 0.01512f, 0.00936f };
        public static readonly bool[] DialWrap = { false, false, false };

        // ---- owned screen pages: page id, renderer row (flat content quad, uv 0..1 over the page) and face size in mm
        public static readonly string[] PageId = { "UFD", "RWD" };
        public static readonly string[] PageRow = { "UfdPage_Cockpit", "RwdPage_Cockpit" };
        public static readonly float[] PageWidthMm = { 121.86f, 121.86f };
        public static readonly float[] PageHeightMm = { 84.96f, 84.96f };
    }
}
