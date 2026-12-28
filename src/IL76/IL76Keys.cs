// IL76Keys: binding facade of the Il-76 runtime. R1a (RV5): every part KEY table now comes from the generated IL76Names.cs (design.json
// propulsion.engines, cargoDoors); this file keeps only the child marker prefixes and the engine-set parser, so no hand-written runtime
// file names a part. Keys never carry the GameObject prefix (go = IL76Names.GoPrefix + key).
// A missing part or marker is logged once and that feature stays native (skill runtime-companion.md "Plugin shape").
using System;

namespace IL76Runtime
{
    public static class IL76Keys
    {
        // ---- engines: number 1..4 left to right (1 outer L, 2 inner L, 3 inner R, 4 outer R; harness engineKills index 0..3) -------------
        public const int EngineCount = IL76Names.EngineCount;
        /// <summary>Part that carries the native Turbofan + JetNozzle (first choice; design propulsion.engines[].part).</summary>
        public static readonly string[] EngineKeys = IL76Names.EngineKeys;
        /// <summary>Fallback host of the Turbofan / JetNozzle and host of the fan / reverser markers when the engine part lacks them.</summary>
        public static readonly string[] NacelleKeys = IL76Names.EngineNacelleKeys;
        public static readonly string[] EngineLabels = IL76Names.EngineLabels;
        /// <summary>Fan spin frame (pre-centred, identity rest, +Z = engine forward): FanFramePrefix + engine KEY, under the engine or
        /// nacelle part (HC-77 0.3.4 pattern). The art lane names it, e.g. IL76_Fan_EngineOut_L.</summary>
        public const string FanFramePrefix = "IL76_Fan_";
        /// <summary>Reverser sleeve / cascade marker: ReverserPrefix + engine number (1..4), slides aft LeafTravel x position.</summary>
        public const string ReverserPrefix = "IL76_Reverser_";

        // ---- rear cargo doors (U2: ramp + two outward clamshells + centre panel up) ----------------------------------------------------
        /// <summary>Part with the native CargoRamp (hinge pivot = part origin on the hinge axis).</summary>
        public const string CargoRamp = IL76Names.RampKey;
        /// <summary>Parts with a native BayDoor each (opened / closed with the ramp; no CargoRamp component; design cargoDoors.leaves).</summary>
        public static readonly string[] RearLeafKeys = IL76Names.RearLeafKeys;
        // High lift: IL76Names.HighLiftCamberKeys / HighLiftStabKeys (generated; R1a removed the hand-written copies).

        /// <summary>Engine index 0..n-1 of an engine / nacelle key, -1 otherwise.</summary>
        public static int EngineIndexOf(string key) => IL76Names.EngineIndexOf(key);

        /// <summary>Parse "1,4" (engine numbers) into a 4-flag mask; bad tokens are ignored. Empty or all bad -> outboard pair (1, 4).</summary>
        public static bool[] ParseEngineSet(string text)
        {
            var m = new bool[EngineCount];
            bool any = false;
            if (!string.IsNullOrEmpty(text))
                foreach (var tok in text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    if (int.TryParse(tok, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n)
                        && n >= 1 && n <= EngineCount) { m[n - 1] = true; any = true; }
            if (!any) { m[0] = true; m[EngineCount - 1] = true; }
            return m;
        }
    }
}
