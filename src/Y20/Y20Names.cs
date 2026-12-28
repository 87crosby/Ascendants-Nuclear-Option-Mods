// Y20Names: identity strings, the part-key rule, engine / door / hold / hatch bindings and the root inertia tensor of the Y-20 runtime.
// Y20 role bindings and schedules. See Source/physics.py for the game-side specification.
// Rule (skill damage-ready-aircraft.md "Runtime companion"): the runtime binds by part KEY and role only. The only key lists are the
// role tables below (engines, doors, high lift, fuel), all read from the design; features find parts through Aircraft.partLookup.
using System;

namespace Y20Runtime
{
    public static class Y20Names
    {
        public const string DesignSha256 = "d69f5291279f6b9a0078ac55f52255bc13fb9b1597dcbd34a1b2c0a003376c89";

        /// <summary>UnitDefinition.jsonKey (identity.key). Every runtime feature is gated on it.</summary>
        public const string DefinitionKey = "Y20";
        public const string DisplayName = "Y-20";
        /// <summary>Unit root GameObject (identity.rootGo); its part key is RootKey (identity.rootKey).</summary>
        public const string Root = "Y20";
        public const string RootKey = "CentreBody";
        /// <summary>GameObject prefix of every non-root part: go = GoPrefix + key (identity.goPrefix).</summary>
        public const string GoPrefix = "Y20_";
        /// <summary>Mass-centre child frame of each part: MassCenterPrefix + key (parts[].mass.massCenter.name).</summary>
        public const string MassCenterPrefix = "Y20_MassCenter_";
        /// <summary>Parts whose GameObject keeps a donor name (identity.engineGoNames): AliasGo[i] has the key AliasKey[i].</summary>
        public static readonly string[] AliasGo = {  };
        public static readonly string[] AliasKey = {  };

        // ---- engines (R1a RV5; design.json propulsion.engines[]): number 1..n left to right (1 outer L, 2 inner L, 3 inner R, 4 outer R).
        // EngineKeys carry the native Turbofan + JetNozzle (EngineNativeNames / EngineNozzleNames); EngineNacelleKeys = fallback host + markers.
        public const int EngineCount = 4;
        public static readonly string[] EngineKeys = { "EngineOut_L", "EngineIn_L", "EngineIn_R", "EngineOut_R" };
        public static readonly string[] EngineNacelleKeys = { "NacelleOut_L", "NacelleIn_L", "NacelleIn_R", "NacelleOut_R" };
        public static readonly string[] EngineNativeNames = { "engine1", "engine2", "engine3", "engine4" };
        public static readonly string[] EngineNozzleNames = { "nozzle1", "nozzle2", "nozzle3", "nozzle4" };
        /// <summary>Short cockpit / telemetry label of each engine (its design number).</summary>
        public static readonly string[] EngineLabels = { "1", "2", "3", "4" };
        /// <summary>Engine index 0..n-1 of an engine or nacelle part key, -1 for any other key.</summary>
        public static int EngineIndexOf(string key)
        {
            if (key == null) return -1;
            for (int i = 0; i < EngineCount; i++)
                if (string.Equals(key, EngineKeys[i], StringComparison.Ordinal) || string.Equals(key, EngineNacelleKeys[i], StringComparison.Ordinal)) return i;
            return -1;
        }

        // ---- rear cargo doors (design.json cargoDoors): native CargoRamp on RampKey, one native BayDoor on each RearLeafKeys part.
        public const string RampKey = "CargoRamp";
        public static readonly string[] RearLeafKeys = { "Clamshell_L", "Clamshell_R", "CentreDoor" };
        // D34 (RV9) door gates, design.json runtime.doors (m/s, m, deg); source per value: air_open_min_ms design, air_open_max_ms design, auto_close_ms design, ground_max_ms default, air_min_radar_alt_m default, air_max_aoa_deg default.
        public const bool DoorGatesFromDesign = true;
        public const float DoorAirOpenMinMs = 60.0f;
        public const float DoorAirOpenMaxMs = 111.0f;
        public const float DoorAutoCloseMs = 121.0f;
        public const float DoorGroundMaxMs = 20.0f;
        public const float DoorAirMinRadarAltM = 100.0f;
        public const float DoorAirMaxAoaDeg = 8.0f;
        // Hold / ramp volume (D26; dimensions.hold + dimensions.ramp.length, else ramp hinge -> rampLatch), metres in the root frame.
        public const float HoldHalfWidthM = 1.725f;
        public const float HoldHeightM = 3.4f;
        public const float HoldFloorLengthM = 20.0f;
        public const float HoldRampLengthM = 5.697f;

        // ---- bail-out hatch (L23 / RV19; crew.hatch.x_fit, source default): centre / half length along root z, lowest part box bottom.
        public const float BailOutHatchZ = 14.53f;
        public const float BailOutHatchHalfLengthM = 0.43f;
        public const float BailOutHatchKeelY = -2.66f;

        // ---- fuel tank groups (R3 cockpit B SYS page; design.json fuel.tanks, grouping rule in make_names.fuel_groups):
        // FUS = fuselage tanks, W-IN = wing root + inner, W-MID = wing mid, W-OUT = wing outer (left + right summed).
        // The runtime finds tanks with Aircraft.GetFuelTanks() and maps each tank GameObject through KeyOf() -> FuelGroupOf().
        public static readonly string[] FuelGroupNames = { "FUS", "W-IN", "W-MID", "W-OUT" };
        public static readonly string[] FuelTankKeys = { "WingInner_L", "WingMid_L", "WingOuter_L", "WingInner_R", "WingMid_R", "WingOuter_R" };
        public static readonly int[] FuelTankGroup = { 1, 2, 3, 1, 2, 3 };
        public static readonly float[] FuelGroupCapacityKg = { 0.0f, 28000.0f, 22000.0f, 16000.0f };
        public const float FuelCapacityKg = 66000.0f;
        /// <summary>Fuel group 0..3 of a tank part key, -1 for a key that carries no design tank.</summary>
        public static int FuelGroupOf(string key)
        {
            if (key == null) return -1;
            for (int i = 0; i < FuelTankKeys.Length; i++) if (string.Equals(key, FuelTankKeys[i], StringComparison.Ordinal)) return FuelTankGroup[i];
            return -1;
        }

        // ---- root inertia tensor (design.json mass.rootInertiaTensor; Unity root frame x = pitch, y = yaw, z = roll; kg m2) ----
        public const string RootInertiaMode = "explicit";
        public const bool RootInertiaExplicit = true;
        public const float RootInertiaPitch = 369058.4f;
        public const float RootInertiaYaw = 355461.1f;
        public const float RootInertiaRoll = 123871.9f;
        public const float RootInertiaRotX = 0.0f;
        public const float RootInertiaRotY = 0.0f;
        public const float RootInertiaRotZ = 0.0f;
        public const float RootInertiaRotW = 1.0f;
        public const bool RootInertiaProvisional = true;

        // ---- r6 high-lift configuration (design.json highLift; Y20HighLift.cs): flap camber on the flapped wing panels (take-off,
        // landing, climb-out; airspeed fade) and the trimmable stabilizer (ground / landing setting). Angles in deg on the liftNormal
        // incidence: camber + = leading edge up; stab - = leading edge down (nose-up trim). HighLiftInDesign false = feature stays native.
        public const bool HighLiftInDesign = true;
        public const float HighLiftCamberDeg = 0.0f;
        /// <summary>r6b: camber once the gear went down in flight (landing) and on the climb-out after gear up (armed after lift-off).</summary>
        public const float HighLiftCamberAirDeg = 0.0f;
        /// <summary>Camber panels: highLift.flapCamber.panels, else the wing panels hosting a flap (make_names.high_lift_keys).</summary>
        public static readonly string[] HighLiftCamberKeys = {  };
        public const float HighLiftFlapRatePerS = 0.0f;
        /// <summary>Camber airspeed fade (m/s, wind-corrected): full at or below IasFull, none at or above IasZero.</summary>
        public const float HighLiftCamberIasFull = 110.0f;
        public const float HighLiftCamberIasZero = 130.0f;
        public static readonly string[] HighLiftStabKeys = { "Elevator_L", "Elevator_R", "Stab_L", "Stab_R" };
        /// <summary>R1a integrator (L13): stab ground setting linear in CG % MAC (design physics.runtime.stabSchedule), landing = ground +
        /// HighLiftStabLandingDeltaDeg, clamped to HighLiftStabClampMin..Max; CG % MAC = (fit x of the aircraft CG - MAC_x_LE_fit) / MAC;
        /// fit x = HighLiftRootOriginFitX - root-local z. False = the fixed HighLiftStabGroundDeg / LandingDeg.</summary>
        public const bool HighLiftStabCgSchedule = true;
        public const float HighLiftStabCgFwdPct = 28.4f;
        public const float HighLiftStabCgAftPct = 36.1f;
        public const float HighLiftStabGroundFwdDeg = -1.5f;
        public const float HighLiftStabGroundAftDeg = 1.0f;
        public const float HighLiftStabLandingDeltaDeg = -2.0f;
        public const float HighLiftStabClampMinDeg = -8.0f;
        public const float HighLiftStabClampMaxDeg = 2.0f;
        public const float HighLiftMacM = 6.4661f;
        public const float HighLiftMacLeFitX = 18.1124f;
        public const float HighLiftRootOriginFitX = 19.46f;
        public const float HighLiftStabGroundDeg = -1.5f;
        public const float HighLiftStabLandingDeg = -3.5f;
        public const float HighLiftStabSlewDegPerS = 1.0f;
        public const float HighLiftAirRadarAlt = 15.0f;
        public const float HighLiftGroundRadarAlt = 1.0f;
        public const float HighLiftGroundResetS = 2.0f;

        /// <summary>Part key of a part GameObject name: the root GameObject gives RootKey, GoPrefix + key gives key, anything
        /// else gives the identity.engineGoNames alias key or null. Unit.Awake renames the unit root to the prefab name, which is Root.</summary>
        public static string KeyOf(string goName)
        {
            if (goName == null) return null;
            if (string.Equals(goName, Root, StringComparison.Ordinal)) return RootKey;
            if (goName.Length > GoPrefix.Length && goName.StartsWith(GoPrefix, StringComparison.Ordinal)) return goName.Substring(GoPrefix.Length);
            for (int i = 0; i < AliasGo.Length; i++) if (string.Equals(goName, AliasGo[i], StringComparison.Ordinal)) return AliasKey[i];
            return null;
        }
    }
}
