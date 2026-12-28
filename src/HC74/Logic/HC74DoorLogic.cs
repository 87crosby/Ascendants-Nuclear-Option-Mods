// HC74DoorLogic: pure decisions of HC74DoorController (lane runtime-A1, R3). No Unity or game types: compiled into the DLL and
// into the T1 tests (R3-rt-interfaces (c)). Values from the data config (functional.runtime.config door_keybind / doors) [V
// Config/HC74.runtime.json]; rules from functional.runtime.door_keybind (rear / front / semantics) and functional.doors.sequence
// [V design.json dc-1.7]; DECISIONS S2-6 (front in slow flight, [Doors] FrontInFlight), S2-15 (doorOpenDuration 40), S2-33
// (rear landing close: < 30 m radarAlt with the gear LockedExtended or vz < -1.0 m/s, latched until > 40 m or on the ground
// below the ground-open speed; overrides every keep-open token and the native holds).
// R7 (2026-11-29; extends S2-83): HC74RampFrame (hold / ramp volume, the "clear" rule and the way to the lip, in the aircraft frame; shared
// with HC74CargoPush), the unit hold past the 8 s on-ramp timeout, HC74RearOverride (second close press), scaled time base. Constants in
// code only (no config key).
using System;
using System.Collections.Generic;

namespace HC74Runtime
{
    /// <summary>The four runtime-managed doors (frozen cross-lane API, R3-rt-interfaces (a)).</summary>
    public enum HC74Door { RearRamp, FrontRamp, UpperHatch, NoseVisor }

    /// <summary>Why a pair is held open (DESIGN.md section 7, HC74DoorController row).</summary>
    public enum HC74KeepOpenReason { Player, CargoRail, PalletRail, RapidDragonModule, OwnUnitOnRamp }
}

namespace HC74Runtime.Logic
{
    /// <summary>Door pairs: a keep-open token holds both doors of its pair (door_keybind.semantics.keep_open_pairs).</summary>
    public enum HC74DoorPair { Rear = 0, Front = 1 }

    public sealed class HC74DoorSettings
    {
        public float DoorOpenDuration = 40f, AfterReleaseClose = 5f;
        public bool FrontInFlightDefault = true;
        public float RearGroundSpeedMax = 15f, RearGroundAutoClose = 20f;
        public float RearAirIasMax = 125f, RearAirRadarAltMin = 15f, RearAirAutoCloseIas = 135f;
        public float LandingCloseRadarAlt = 30f, LandingCloseVz = -1f, LandingReopenRadarAlt = 40f;
        public float FrontGroundSpeedMax = 2.5f, FrontGroundAutoClose = 5f;
        public float FrontAirIasMax = 80f, FrontAirRadarAltMin = 30f;
        public float OnGroundRadarAltMax = 2f;
        public float VisorClearFraction = 0.9714f, LeafTime = 1.5f;
        public string RearKey = "RightBracket", FrontKey = "LeftBracket";
        /// <summary>S2-83 keep-open tokens on native rear cargo releases (doors.cargo_keep_open, dc-1.11; RUNTIME-KEYS R7 provisional):
        /// CargoRail timeout = release-latency estimate + margin; OwnUnitOnRamp released when the unit's front is this far aft of
        /// the lip, or after the on-ramp timeout.</summary>
        public float CargoRailTimeoutMarginS = 6f, CargoClearAftOfLipM = 5f, CargoOnRampTimeoutS = 8f;
        /// <summary>Lip root-local z = frame.S_AC - rapid_dragon.lip_station_s (33.0042 - 63.88 = -30.876 m, the Rapid Dragon lip).</summary>
        public float LipZ = 33.0042f - 63.88f;
        /// <summary>doors.cargo_keep_open keys absent from the config (built-in value used; the controller warns once).</summary>
        public readonly List<string> Missing = new List<string>();

        /// <summary>Map the data config (doors.*, door_keybind.*); a missing key keeps the dc-1.7 value above.</summary>
        public static HC74DoorSettings From(HC74RuntimeConfig config)
        {
            var s = new HC74DoorSettings();
            var raw = config?.Raw;
            if (raw == null) return s;
            s.DoorOpenDuration = HC74Json.Float(raw, "doors.doorOpenDuration_s", s.DoorOpenDuration);
            s.AfterReleaseClose = HC74Json.Float(raw, "doors.after_release_close_s", s.AfterReleaseClose);
            s.VisorClearFraction = HC74Json.Float(raw, "doors.front_ramp.visor_clear_fraction", s.VisorClearFraction);
            s.LeafTime = HC74Json.Float(raw, "doors.front_ramp.leaf_time_s", s.LeafTime);
            s.RearKey = HC74Json.Str(raw, "door_keybind.rear_key") ?? s.RearKey;
            s.FrontKey = HC74Json.Str(raw, "door_keybind.front_key") ?? s.FrontKey;
            s.FrontInFlightDefault = HC74Json.Bool(raw, "door_keybind.front_in_flight", s.FrontInFlightDefault);
            s.RearGroundSpeedMax = HC74Json.Float(raw, "door_keybind.rear_ground_speed_max_mps", s.RearGroundSpeedMax);
            s.RearGroundAutoClose = HC74Json.Float(raw, "door_keybind.rear_ground_auto_close_mps", s.RearGroundAutoClose);
            s.RearAirIasMax = HC74Json.Float(raw, "door_keybind.rear_air_ias_max_mps", s.RearAirIasMax);
            s.RearAirRadarAltMin = HC74Json.Float(raw, "door_keybind.rear_air_radarAlt_min_m", s.RearAirRadarAltMin);
            s.RearAirAutoCloseIas = HC74Json.Float(raw, "door_keybind.rear_air_auto_close_ias_mps", s.RearAirAutoCloseIas);
            s.LandingCloseRadarAlt = HC74Json.Float(raw, "door_keybind.rear_landing_close_radarAlt_m", s.LandingCloseRadarAlt);
            s.LandingCloseVz = HC74Json.Float(raw, "door_keybind.rear_landing_close_vz_mps", s.LandingCloseVz);
            s.LandingReopenRadarAlt = HC74Json.Float(raw, "door_keybind.rear_landing_reopen_radarAlt_m", s.LandingReopenRadarAlt);
            s.FrontGroundSpeedMax = HC74Json.Float(raw, "door_keybind.front_ground_speed_max_mps", s.FrontGroundSpeedMax);
            s.FrontGroundAutoClose = HC74Json.Float(raw, "door_keybind.front_ground_auto_close_mps", s.FrontGroundAutoClose);
            s.FrontAirIasMax = HC74Json.Float(raw, "door_keybind.front_air_ias_max_mps", s.FrontAirIasMax);
            s.FrontAirRadarAltMin = HC74Json.Float(raw, "door_keybind.front_air_radarAlt_min_m", s.FrontAirRadarAltMin);
            s.OnGroundRadarAltMax = HC74Json.Float(raw, "door_keybind.on_ground_radarAlt_max_m", s.OnGroundRadarAltMax);
            // S2-83 (R7, dc-1.11 keys; literal paths for the export_config read coverage)
            if (HC74Json.At(raw, "doors.cargo_keep_open.rail_timeout_margin_s") is double rm) s.CargoRailTimeoutMarginS = (float)rm; else s.Missing.Add("doors.cargo_keep_open.rail_timeout_margin_s");
            if (HC74Json.At(raw, "doors.cargo_keep_open.clear_aft_of_lip_m") is double cl) s.CargoClearAftOfLipM = (float)cl; else s.Missing.Add("doors.cargo_keep_open.clear_aft_of_lip_m");
            if (HC74Json.At(raw, "doors.cargo_keep_open.on_ramp_timeout_s") is double ot) s.CargoOnRampTimeoutS = (float)ot; else s.Missing.Add("doors.cargo_keep_open.on_ramp_timeout_s");
            if (HC74Json.At(raw, "frame.S_AC") is double sac && HC74Json.At(raw, "rapid_dragon.lip_station_s") is double lip) s.LipZ = (float)(sac - lip);
            return s;
        }
    }

    /// <summary>Flight state the gates read (door_keybind.definitions: IAS = |v - wind| sqrt(rho / 1.225), height = radarAlt,
    /// on_ground = any main WeightOnWheel(0) or radarAlt &lt;= 2.0 m).</summary>
    public struct HC74DoorInputs
    {
        public bool WeightOnWheels;
        public float RadarAlt, GroundSpeed, Ias, VerticalSpeed;
        public bool GearLockedExtended;
        public bool FrontInFlight;

        public bool OnGround(HC74DoorSettings s) => WeightOnWheels || RadarAlt <= s.OnGroundRadarAltMax;
    }

    public struct HC74Gate
    {
        public bool Ok;
        public string Reason;
        public static HC74Gate Pass => new HC74Gate { Ok = true };
        public static HC74Gate Refuse(string why) => new HC74Gate { Ok = false, Reason = why };
    }

    /// <summary>Open gates, auto-close rules and the S2-33 landing latch.</summary>
    public static class HC74DoorGates
    {
        public const string ToastRearOpen = "Rear doors: OPEN", ToastRearClosed = "Rear doors: CLOSED";
        public const string ToastFrontOpen = "Front doors: OPEN", ToastFrontClosed = "Front doors: CLOSED";
        public const string ToastLanding = "Rear doors: closing for landing";
        public const string ToastWaiting = "Doors: waiting for cargo";
        /// <summary>First close press while only units on the ramp hold: says what the second one does (R7-27, R7-34: only when it can close).</summary>
        public const string ToastWaitingPress = "Doors: waiting for cargo (press again within 10 s to close on a vehicle)";
        /// <summary>Second close press while only units on the ramp defer the close (R7-19; another text than the first press's).</summary>
        public const string ToastOverride = "Rear doors: CLOSING on cargo (override)";

        public static string FrontRule(HC74DoorSettings s, bool frontInFlight) => frontInFlight
            ? $"Front doors: gear down, <= {s.FrontAirIasMax:0} m/s, >= {s.FrontAirRadarAltMin:0} m AGL"
            : "Front doors: ground only";

        public static HC74Gate CanOpenRear(HC74DoorSettings s, in HC74DoorInputs i, bool landingLatched)
        {
            if (landingLatched) return HC74Gate.Refuse(ToastLanding);
            if (i.OnGround(s))
                return i.GroundSpeed <= s.RearGroundSpeedMax ? HC74Gate.Pass
                    : HC74Gate.Refuse($"Rear doors: too fast (ground speed > {s.RearGroundSpeedMax:0} m/s)");
            if (i.Ias > s.RearAirIasMax) return HC74Gate.Refuse($"Rear doors: too fast (IAS > {s.RearAirIasMax:0} m/s)");
            if (i.RadarAlt < s.RearAirRadarAltMin) return HC74Gate.Refuse($"Rear doors: too low (< {s.RearAirRadarAltMin:0} m AGL)");
            return HC74Gate.Pass;
        }

        /// <summary>Rear auto-close (excluding the landing latch): ground above 20 m/s, air above 135 m/s IAS.</summary>
        public static bool RearAutoClose(HC74DoorSettings s, in HC74DoorInputs i) =>
            i.OnGround(s) ? i.GroundSpeed > s.RearGroundAutoClose : i.Ias > s.RearAirAutoCloseIas;

        public static HC74Gate CanOpenFront(HC74DoorSettings s, in HC74DoorInputs i)
        {
            if (!i.GearLockedExtended) return HC74Gate.Refuse(FrontRule(s, i.FrontInFlight));
            if (i.OnGround(s))
                return i.GroundSpeed <= s.FrontGroundSpeedMax ? HC74Gate.Pass : HC74Gate.Refuse(FrontRule(s, i.FrontInFlight));
            if (!i.FrontInFlight) return HC74Gate.Refuse(FrontRule(s, false));
            if (i.Ias > s.FrontAirIasMax || i.RadarAlt < s.FrontAirRadarAltMin) return HC74Gate.Refuse(FrontRule(s, true));
            return HC74Gate.Pass;
        }

        /// <summary>Front auto-close: ground above 5 m/s; airborne below 30 m AGL, above 80 m/s IAS, gear not LockedExtended,
        /// or FrontInFlight off.</summary>
        public static bool FrontAutoClose(HC74DoorSettings s, in HC74DoorInputs i)
        {
            if (i.OnGround(s)) return i.GroundSpeed > s.FrontGroundAutoClose || !i.GearLockedExtended;
            return !i.FrontInFlight || !i.GearLockedExtended || i.Ias > s.FrontAirIasMax || i.RadarAlt < s.FrontAirRadarAltMin;
        }

        /// <summary>R7-18: on the ground above the auto-close speed the open toe would strike on rotation, so no unit holds the ramp open.</summary>
        public static bool GroundTooFast(HC74DoorSettings s, in HC74DoorInputs i) => i.OnGround(s) && i.GroundSpeed > s.RearGroundAutoClose;

        /// <summary>S2-33 latch: set airborne below 30 m with the gear LockedExtended or vz &lt; -1.0 m/s; cleared above 40 m
        /// (airborne) or on the ground at &lt;= the ground-open speed. Returns the new latch state.</summary>
        public static bool UpdateLandingLatch(HC74DoorSettings s, in HC74DoorInputs i, bool latched)
        {
            bool onGround = i.OnGround(s);
            if (!latched)
                return !onGround && i.RadarAlt < s.LandingCloseRadarAlt && (i.GearLockedExtended || i.VerticalSpeed < s.LandingCloseVz);
            if (onGround) return i.GroundSpeed > s.RearGroundSpeedMax;
            return !(i.RadarAlt > s.LandingReopenRadarAlt);
        }
    }

    /// <summary>Keep-open tokens per pair. Opaque token objects (frozen API: object AcquireKeepOpen / ReleaseKeepOpen(object)).</summary>
    public sealed class HC74KeepOpenSet
    {
        public sealed class Token
        {
            internal Token(HC74DoorPair pair, HC74KeepOpenReason reason, int id) { Pair = pair; Reason = reason; Id = id; }
            public HC74DoorPair Pair { get; }
            public HC74KeepOpenReason Reason { get; }
            public int Id { get; }
            public bool Released { get; internal set; }
        }

        readonly List<Token>[] held = { new List<Token>(), new List<Token>() };
        int nextId = 1;

        public static HC74DoorPair PairOf(HC74Door door) =>
            door == HC74Door.RearRamp || door == HC74Door.UpperHatch ? HC74DoorPair.Rear : HC74DoorPair.Front;

        public Token Acquire(HC74DoorPair pair, HC74KeepOpenReason reason)
        {
            var t = new Token(pair, reason, nextId++);
            held[(int)pair].Add(t);
            return t;
        }

        /// <summary>Release a token; returns true when it was held (a second release or a foreign object is a no-op).</summary>
        public bool Release(object token)
        {
            if (!(token is Token t) || t.Released) return false;
            t.Released = true;
            return held[(int)t.Pair].Remove(t);
        }

        public int Count(HC74DoorPair pair) => held[(int)pair].Count;
        public bool IsHeld(HC74DoorPair pair) => held[(int)pair].Count > 0;

        public bool HeldBy(HC74DoorPair pair, HC74KeepOpenReason reason)
        {
            foreach (var t in held[(int)pair]) if (t.Reason == reason) return true;
            return false;
        }

        /// <summary>Held by any token other than the player's (cargo / pallet rail, module in the hold, own unit on the ramp).</summary>
        public bool HeldByNonPlayer(HC74DoorPair pair)
        {
            foreach (var t in held[(int)pair]) if (t.Reason != HC74KeepOpenReason.Player) return true;
            return false;
        }

        /// <summary>Held by at least one OwnUnitOnRamp token and by no other non-player token: the only holds a second close press
        /// (R7-19) and the ground-speed auto-close (R7-18) override. A cargo rail, pallet rail or Rapid Dragon module keeps deferring.</summary>
        public bool HeldByUnitsOnly(HC74DoorPair pair)
        {
            bool unit = false;
            foreach (var t in held[(int)pair])
            {
                if (t.Reason == HC74KeepOpenReason.OwnUnitOnRamp) unit = true;
                else if (t.Reason != HC74KeepOpenReason.Player) return false;
            }
            return unit;
        }

        /// <summary>Drop every player token of the pair (close press, auto-close, landing latch); returns how many.</summary>
        public int ReleasePlayer(HC74DoorPair pair)
        {
            int n = 0;
            var l = held[(int)pair];
            for (int k = l.Count - 1; k >= 0; k--)
                if (l[k].Reason == HC74KeepOpenReason.Player) { l[k].Released = true; l.RemoveAt(k); n++; }
            return n;
        }

        public string Describe(HC74DoorPair pair)
        {
            var l = held[(int)pair];
            if (l.Count == 0) return "";
            var names = new List<string>();
            foreach (var t in l) { string n = t.Reason.ToString(); if (!names.Contains(n)) names.Add(n); }
            return string.Join("+", names);
        }
    }

    /// <summary>The 5 s close after the last rail token of a pair clears (door_keybind.semantics.after_release; real time).</summary>
    public sealed class HC74AfterReleaseTimer
    {
        readonly double[] closeAt = { double.NaN, double.NaN };
        readonly bool[] wasRailHeld = new bool[2];

        /// <summary>Step one pair: returns true exactly once when the pair should close now.</summary>
        public bool Step(HC74DoorSettings s, HC74KeepOpenSet set, HC74DoorPair pair, double now)
        {
            int p = (int)pair;
            bool rail = set.HeldByNonPlayer(pair);
            if (rail) { closeAt[p] = double.NaN; wasRailHeld[p] = true; return false; }
            if (wasRailHeld[p]) { wasRailHeld[p] = false; if (!set.IsHeld(pair)) closeAt[p] = now + s.AfterReleaseClose; }
            if (set.IsHeld(pair)) { closeAt[p] = double.NaN; return false; }
            if (!double.IsNaN(closeAt[p]) && now >= closeAt[p]) { closeAt[p] = double.NaN; return true; }
            return false;
        }

        public bool Pending(HC74DoorPair pair) => !double.IsNaN(closeAt[(int)pair]);
        public void Cancel(HC74DoorPair pair) => closeAt[(int)pair] = double.NaN;
    }

    /// <summary>Why the rear pair is closed this frame (HC74RearCloser).</summary>
    public enum HC74RearClose { None, AutoClose, AfterRelease }

    /// <summary>The rear-pair close decision of one HC74DoorController frame (excluding the S2-33 landing latch, which the controller
    /// applies first and which overrides every token): auto-close (ground above 20 m/s, air above 135 m/s IAS) drops the player
    /// token and closes only when no other token holds (cargo / pallet rail, module, own unit on the ramp: S2-83; on the ground a unit
    /// on the ramp does not hold it: R7-18); then the 5 s after-release close. Shared by the controller and the T1 run-18 replay.</summary>
    public static class HC74RearCloser
    {
        public static HC74RearClose Step(HC74DoorSettings s, HC74KeepOpenSet keep, HC74AfterReleaseTimer after, in HC74DoorInputs i,
            bool rampOpenOrOpening, bool landingLatched, double now)
        {
            var r = HC74RearClose.None;
            if (!landingLatched && rampOpenOrOpening && HC74DoorGates.RearAutoClose(s, i))
            {
                keep.ReleasePlayer(HC74DoorPair.Rear);
                if (!keep.IsHeld(HC74DoorPair.Rear) || (i.OnGround(s) && keep.HeldByUnitsOnly(HC74DoorPair.Rear))) r = HC74RearClose.AutoClose;
            }
            if (after.Step(s, keep, HC74DoorPair.Rear, now) && !keep.IsHeld(HC74DoorPair.Rear) && r == HC74RearClose.None) r = HC74RearClose.AfterRelease;
            return r;
        }

        /// <summary>R7-4 / R7-21: a close that started without a token (after a rail timeout, the native timer) must not continue on a tracked
        /// unit inside the volume: open again, unless the landing latch, the pilot's override or the ground-speed close (closeWins).</summary>
        public static bool MustReopen(bool unitInside, bool rampClosing, bool landingLatched, bool closeWins) =>
            unitInside && rampClosing && !landingLatched && !closeWins;
    }

    /// <summary>R7-19 / R7-27 / R7-35 (press): a close press while a non-player token holds the rear pair is deferred (as S2-83). It counts as
    /// the first press only while OwnUnitOnRamp tokens are the only non-player tokens and no item is on its rail (an item that never leaves
    /// it counts for HC74CargoKeepOpen.RailStuckS only); a second press within 10 s
    /// (each counted press starts the window again; later it is a first press) under the same conditions closes at once and acts as the
    /// pilot's own latch (a native spring is refused) until the next open press, the next release, or the ramp is latched closed with nothing
    /// left on a rail. A cargo rail, pallet rail or module token is never dropped: the press stays deferred and does not count. The deferral
    /// also ends with the last token, the landing latch, an open press or a new release.</summary>
    public sealed class HC74RearOverride
    {
        /// <summary>Real seconds after a deferred press in which the next press overrides.</summary>
        public const double WindowS = 10;

        /// <summary>A close press is waiting for cargo: the next press overrides (if only units on the ramp hold).</summary>
        public bool Pending { get; private set; }
        double pendingUntil;
        /// <summary>The next press overrides at this time.</summary>
        public bool Armed(double now) => Pending && now < pendingUntil;
        /// <summary>The override closes: native re-opening is refused and the closing state re-asserted.</summary>
        public bool Active { get; private set; }
        /// <summary>The last close came from the landing latch, the override or the ground-speed close: it is never undone for a unit inside
        /// (MustReopen).</summary>
        public bool CloseWins { get; private set; }

        /// <summary>A close press that counts was answered CloseDeferred (now = real time).</summary>
        public void Deferred(double now) { Pending = true; pendingUntil = now + WindowS; }
        public void Begin() { Pending = false; Active = true; CloseWins = true; }
        /// <summary>The ground-speed auto-close closes although a unit is on the ramp (R7-18).</summary>
        public void GroundClose() { Pending = false; CloseWins = true; }
        /// <summary>Open press, or a new release (a new CargoRail / module token): the pilot wants the pair open again.</summary>
        public void Cancel() { Pending = false; Active = false; }
        /// <summary>The rear ramp was commanded open (key, native spring, runtime): the last close no longer decides.</summary>
        public void Opened() { CloseWins = false; }
        public void Reset() { Pending = false; Active = false; CloseWins = false; }

        /// <summary>Once per frame after the cargo tokens were stepped. held = a non-player token holds the rear pair; rampLatched = latched
        /// closed; onRail = an item is still on its rail (it would spring the ramp open again); now = real time.</summary>
        public void Step(bool held, bool landingLatched, bool rampLatched, bool onRail, double now)
        {
            if (landingLatched) { Pending = false; CloseWins = true; }
            if (!held || now >= pendingUntil) Pending = false;
            if (Active && rampLatched && !onRail) Active = false;
        }
    }

    /// <summary>The rear ramp as a line in the aircraft frame (root-local y / z of the centre plane): hinge axis to the underside free edge
    /// (toe: doors.rear_ramp.toe_radius_m / toe_angle_closed_deg / mesh_pre_rotation_deg), extended aft without end; the hold floor forward
    /// of the hinge. The underside edge lies 0.3 m below the walking surface, so "below" is measured on the safe side.</summary>
    public struct HC74RampLine
    {
        public float HingeY, HingeZ, ToeY, ToeZ;

        /// <summary>The toe in the ramp part's own frame (pivot on the hinge axis; part identity = drawn closed + pre-rotation open).</summary>
        public static void ToeLocal(HC74RampPoseSettings p, out float y, out float z)
        {
            double a = (p.ToeAngleClosed - p.MeshPreRotation) * Math.PI / 180.0;
            y = (float)(p.ToeRadius * Math.Sin(a)); z = (float)(-p.ToeRadius * Math.Cos(a));
        }

        /// <summary>The rigid ramp at a ramp angle (0 = part identity, negative opens): tests and replays; the controller reads the live
        /// ramp transform instead.</summary>
        public static HC74RampLine At(HC74RampPoseSettings p, float hingeY, float hingeZ, float currentAngleDeg)
        {
            double a = (p.ToeAngleClosed - p.MeshPreRotation + currentAngleDeg) * Math.PI / 180.0;
            return new HC74RampLine { HingeY = hingeY, HingeZ = hingeZ,
                ToeY = (float)(hingeY + p.ToeRadius * Math.Sin(a)), ToeZ = (float)(hingeZ - p.ToeRadius * Math.Cos(a)) };
        }

        /// <summary>Distance (m) of a point below the floor / ramp line, square to it; negative = above.</summary>
        public float BelowBy(float y, float z)
        {
            if (z >= HingeZ) return HingeY - y;
            float dy = ToeY - HingeY, dz = ToeZ - HingeZ;                  // aft along the ramp, dz < 0
            float len = (float)Math.Sqrt(dy * dy + dz * dz);
            if (!(len > 1e-3f)) return HingeY - y;
            return ((y - HingeY) * dz - (z - HingeZ) * dy) / len;          // minus the dot product with the up normal (-dz, dy)
        }
    }

    /// <summary>R7-3 / R7-4 / R7-22: the live hold / ramp volume in the aircraft frame. A unit is its centre and Unit.maxRadius (the same
    /// sphere as the S2-83 lip rule). Every test is false for a non-finite position, so a broken pose neither holds the ramp nor frees a
    /// unit.</summary>
    public struct HC74RampFrame
    {
        /// <summary>The "+ 1 m" of R7-3 (below the ramp line), also the aft, front, side and top margin of the volume (the closing ramp's
        /// free edge reaches 0.17 m aft of the lip station).</summary>
        public const float MarginM = 1f;
        /// <summary>Half width of the ramp hinge axis [V design.json doors.rear_ramp.part.hinge_axis_sxz +/-3.6812].</summary>
        public const float HalfWidthM = 3.6812f;
        /// <summary>Highest hold ceiling above the floor [V design.json cargo.envelope.collision_envelope, s 40.9-54.0: 5.0].</summary>
        public const float HoldHeightM = 5f;

        public HC74RampLine Line;
        /// <summary>Lip root-local z (settings.LipZ) and the front end of the hold (front ramp hinge; +inf when unknown).</summary>
        public float LipZ, FrontZ;

        /// <summary>Way from a point at root-local z to the lip (m, positive forward of it; the cargo push's ramp run).</summary>
        public static float RunToLip(float z, float lipZ) => z - lipZ;
        /// <summary>S2-83 rule: the unit's front, metres aft of the lip.</summary>
        public float FrontAftOfLip(float z, float radius) => -RunToLip(z, LipZ) - radius;
        /// <summary>The unit's top, metres below the ramp line (centre depth minus radius); forward of the hinge below the hold floor.</summary>
        public float TopBelowLine(float y, float z, float radius) => Line.BelowBy(y, z) - radius;
        /// <summary>R7-3 rule: centre more than radius + MarginM below the ramp line. Never for a unit forward of the hinge (R7-22).</summary>
        public bool ClearBelow(float y, float z, float radius) => z < Line.HingeZ && TopBelowLine(y, z, radius) >= MarginM;

        /// <summary>The unit may touch the hold or the ramp at any pose between here and closed.</summary>
        public bool Inside(float x, float y, float z, float radius) =>
            FrontAftOfLip(z, radius) < MarginM && z - radius < FrontZ + MarginM && Math.Abs(x) - radius < HalfWidthM + MarginM
            && TopBelowLine(y, z, radius) < MarginM && y - radius < Line.HingeY + HoldHeightM + MarginM;
    }

    /// <summary>Exit phase of one native rear cargo item (S2-83): Rail = fired and still on its rail (MountedCargo active), OnRamp =
    /// spawned and not yet clear of the lip, Done = cleared / timed out / gone.</summary>
    public enum HC74CargoExitPhase { None, Rail, OnRamp, Done }

    /// <summary>Per-frame observation of one rear-exit MountedCargo item and the unit it spawned.</summary>
    public struct HC74CargoExitInputs
    {
        /// <summary>MountedCargo.GetAmmoLoaded() == 0 (native Fire set fired; Rearm clears it, MountedCargo.cs:84-92, :160-176).</summary>
        public bool Fired;
        /// <summary>The item's GameObject is active: on the rail until RailLaunch deactivates it at the spawn (MountedCargo.cs:355).</summary>
        public bool Active;
        /// <summary>The spawned unit's body is known (PushCargoOut hook) and alive.</summary>
        public bool UnitTracked;
        /// <summary>The spawned unit was destroyed / disabled after being tracked.</summary>
        public bool UnitGone;
        /// <summary>Distance (m) of the unit's FRONT (centre aft distance minus its radius) aft of the lip; positive = aft.</summary>
        public float UnitFrontAftOfLipM;
        /// <summary>Distance (m) of the unit's TOP (centre depth minus its radius) below the ramp line (HC74RampFrame.TopBelowLine; log).</summary>
        public float UnitTopBelowRampM;
        /// <summary>The unit is aft of the hinge and below the ramp line by the margin (HC74RampFrame.ClearBelow).</summary>
        public bool UnitClearBelow;
        /// <summary>The unit is inside the hold / ramp volume (HC74RampFrame.Inside).</summary>
        public bool UnitInside;
        /// <summary>HC74Stations.EstimateReleaseLatency of the item at the first observation (s); NaN / inf -> margin only.</summary>
        public float LatencyEstimateS;
    }

    /// <summary>S2-83 keep-open tokens for native rear cargo releases (player and AI): CargoRail from MountedCargo.Fire until the
    /// unit is spawned (timeout = latency estimate + rail_timeout_margin_s), then OwnUnitOnRamp until the unit's front is
    /// clear_aft_of_lip_m aft of the lip or its top is 1 m below the ramp line (R7-3), the unit is gone, or on_ramp_timeout_s has passed
    /// and the unit is not inside the hold / ramp volume (R7-4: a live tracked unit inside keeps the token; only the landing latch, the
    /// pilot's second press, the ground-speed auto-close, the unit's end or the aircraft's end closes on it). The tokens live in the controller's keep-open set, so the
    /// existing auto-close defers while either is held and the 5 s after-release close runs when the last one clears. An item that spawns
    /// after its rail timeout gets its OwnUnitOnRamp token too. <c>now</c> = scaled game time (R7-11: pause / slow motion).</summary>
    public sealed class HC74CargoKeepOpen
    {
        sealed class Entry
        {
            public HC74CargoExitPhase Phase;
            public double Deadline;
            public object Token;
            public bool Seen;
            /// <summary>The unit was inside the hold / ramp volume at the last observation; the hold past the timeout was reported.</summary>
            public bool Inside, Held;
            /// <summary>The rail token timed out while the item was still on its rail, or a unit spawned from a finished entry (Spawned): a
            /// later spawn is still protected. Done: Deadline = game time after which an item that is still "on its rail" no longer counts
            /// as OnRail.</summary>
            public bool LateSpawn;
            /// <summary>Fired and still on its rail at the last observation (also after a rail timeout, at most RailStuckS longer).</summary>
            public bool OnRail;
        }

        /// <summary>Game seconds after its rail timeout in which a fired, still active item counts as on its rail. Longer = it never leaves (cargo
        /// that was shot up on board runs its rail and is not spawned: MountedCargo.cs:197-235, RailLaunch `if (!detached)`), and it must
        /// not take the pilot's second press away for ever (R7-4, R7-29).</summary>
        public const double RailStuckS = 30;

        readonly Dictionary<int, Entry> items = new Dictionary<int, Entry>();
        readonly List<int> drop = new List<int>();

        public int Tracked => items.Count;

        public int Count(HC74CargoExitPhase p)
        {
            int n = 0;
            foreach (var e in items.Values) if (e.Phase == p) n++;
            return n;
        }

        public HC74CargoExitPhase PhaseOf(int id) => items.TryGetValue(id, out var e) ? e.Phase : HC74CargoExitPhase.None;

        /// <summary>P21: a unit of this item spawns now. A finished entry (rearmed and fired again without a step in between: one frame, or the
        /// feature did not run) follows it too; every other entry acquires its OwnUnitOnRamp token in the next step anyway.</summary>
        public void Spawned(int id) { if (items.TryGetValue(id, out var e) && e.Phase == HC74CargoExitPhase.Done) e.LateSpawn = true; }

        /// <summary>The entry was stepped this frame (before EndFrame).</summary>
        public bool SeenThisFrame(int id) => items.TryGetValue(id, out var e) && e.Seen;

        /// <summary>A live tracked unit is inside the hold / ramp volume.</summary>
        public bool AnyInside { get { foreach (var e in items.Values) if (e.Phase == HC74CargoExitPhase.OnRamp && e.Inside) return true; return false; } }

        /// <summary>A fired item is still on its rail (native RailLaunch would spring the doors); not an item stuck there (RailStuckS).</summary>
        public bool AnyOnRail { get { foreach (var e in items.Values) if (e.OnRail) return true; return false; } }

        /// <summary>The unit outlives its item (rearmed, removed with a loadout change, fired again, faulted): its entry - token, deadline,
        /// hold - goes on under the unit's own id, stepped with Fired = true, Active = false; the item itself is done.</summary>
        public bool Detach(int itemId, int unitId)
        {
            if (!items.TryGetValue(itemId, out var e) || e.Phase != HC74CargoExitPhase.OnRamp || items.ContainsKey(unitId)) return false;
            items[itemId] = new Entry { Phase = HC74CargoExitPhase.Done, Seen = e.Seen };
            e.OnRail = false;
            items.Add(unitId, e);
            return true;
        }

        /// <summary>Advance one item; evt = "rail", "on ramp", "clear", "unit gone", "held", "rail timeout", "ramp timeout", "rearmed" or
        /// null. "held" = once, when the on-ramp timeout passes with the unit inside the volume (the token stays).</summary>
        public HC74CargoExitPhase Step(HC74DoorSettings s, HC74KeepOpenSet keep, int id, in HC74CargoExitInputs i, double now, out string evt)
        {
            evt = null;
            if (!items.TryGetValue(id, out var e)) { e = new Entry(); items.Add(id, e); }
            e.Seen = true;
            e.OnRail = i.Fired && i.Active && !Stuck(e, now);
            if (!i.Fired)
            {
                if (e.Phase != HC74CargoExitPhase.None) { Set(keep, e, HC74CargoExitPhase.None, 0); evt = "rearmed"; }
                return e.Phase;
            }
            switch (e.Phase)
            {
                case HC74CargoExitPhase.None:
                    if (i.Active)
                    {
                        float l = float.IsNaN(i.LatencyEstimateS) || float.IsInfinity(i.LatencyEstimateS) ? 0f : Math.Max(0f, i.LatencyEstimateS);
                        Set(keep, e, HC74CargoExitPhase.Rail, now + l + s.CargoRailTimeoutMarginS); evt = "rail";
                    }
                    else { Set(keep, e, HC74CargoExitPhase.OnRamp, now + s.CargoOnRampTimeoutS); evt = "on ramp"; }
                    goto case HC74CargoExitPhase.OnRamp;
                case HC74CargoExitPhase.Rail:
                    if (e.Phase == HC74CargoExitPhase.Rail)
                    {
                        if (!i.Active) { Set(keep, e, HC74CargoExitPhase.OnRamp, now + s.CargoOnRampTimeoutS); evt = "on ramp"; }
                        else if (now >= e.Deadline) { RailTimeout(keep, e, now); evt = "rail timeout"; return e.Phase; }
                        else return e.Phase;
                    }
                    goto case HC74CargoExitPhase.OnRamp;
                case HC74CargoExitPhase.OnRamp:
                    if (e.Phase != HC74CargoExitPhase.OnRamp) return e.Phase;
                    e.Inside = i.UnitTracked && !i.UnitGone && i.UnitInside;
                    if (i.UnitGone) { Set(keep, e, HC74CargoExitPhase.Done, 0); evt = "unit gone"; }
                    else if (i.UnitTracked && Clear(s, i)) { Set(keep, e, HC74CargoExitPhase.Done, 0); evt = "clear"; }
                    else if (now >= e.Deadline)
                    {
                        if (!e.Inside) { Set(keep, e, HC74CargoExitPhase.Done, 0); evt = "ramp timeout"; }
                        else if (!e.Held) { e.Held = true; evt = "held"; }
                    }
                    return e.Phase;
                default:
                    if (!e.LateSpawn || i.Active) return e.Phase;
                    Set(keep, e, HC74CargoExitPhase.OnRamp, now + s.CargoOnRampTimeoutS); evt = "on ramp";
                    goto case HC74CargoExitPhase.OnRamp;
            }
        }

        /// <summary>R7-3: the unit's front is clear_aft_of_lip_m aft of the lip, or it is below the ramp line (HC74RampFrame.ClearBelow).</summary>
        public static bool Clear(HC74DoorSettings s, in HC74CargoExitInputs i) =>
            i.UnitFrontAftOfLipM >= s.CargoClearAftOfLipM || i.UnitClearBelow;

        /// <summary>The frame step threw (R7-4): nothing is released early; a token goes at its deadline unless its unit was inside the
        /// volume at the last good observation (then the landing latch, the second press or the unit's / aircraft's end decides).</summary>
        public void Fault(HC74KeepOpenSet keep, double now)
        {
            foreach (var e in items.Values)
            {
                e.Seen = false;
                if (Stuck(e, now)) e.OnRail = false;
                if (e.Token == null || now < e.Deadline) continue;
                if (e.Phase == HC74CargoExitPhase.OnRamp) { if (!e.Inside) Set(keep, e, HC74CargoExitPhase.Done, 0); }
                else RailTimeout(keep, e, now);
            }
        }

        /// <summary>Call once per frame after stepping every item: items not seen this frame (destroyed, loadout changed) lose their
        /// token. Returns how many were dropped.</summary>
        public int EndFrame(HC74KeepOpenSet keep)
        {
            drop.Clear();
            foreach (var kv in items) { if (!kv.Value.Seen) drop.Add(kv.Key); kv.Value.Seen = false; }
            foreach (var id in drop) { var e = items[id]; if (e.Token != null) keep.Release(e.Token); items.Remove(id); }
            return drop.Count;
        }

        /// <summary>Release every token (feature off / teardown).</summary>
        public void ReleaseAll(HC74KeepOpenSet keep)
        {
            foreach (var e in items.Values) if (e.Token != null) keep.Release(e.Token);
            items.Clear();
        }

        static bool Stuck(Entry e, double now) => e.Phase == HC74CargoExitPhase.Done && e.LateSpawn && now >= e.Deadline;

        /// <summary>The rail token goes; the item is watched on for a late spawn.</summary>
        static void RailTimeout(HC74KeepOpenSet keep, Entry e, double now)
        {
            Set(keep, e, HC74CargoExitPhase.Done, now + RailStuckS);
            e.LateSpawn = true;
        }

        static void Set(HC74KeepOpenSet keep, Entry e, HC74CargoExitPhase p, double deadline)
        {
            if (e.Token != null) { keep.Release(e.Token); e.Token = null; }
            e.Phase = p;
            e.Deadline = deadline;
            e.Inside = e.Held = e.LateSpawn = false;
            if (p == HC74CargoExitPhase.Rail) e.Token = keep.Acquire(HC74DoorPair.Rear, HC74KeepOpenReason.CargoRail);
            else if (p == HC74CargoExitPhase.OnRamp) e.Token = keep.Acquire(HC74DoorPair.Rear, HC74KeepOpenReason.OwnUnitOnRamp);
        }
    }

    /// <summary>Front sequencer states (functional.doors.sequence front_open_runtime / front_close_runtime).</summary>
    public enum HC74FrontState { Closed, VisorOpening, Section1Opening, LeavesOpening, Open, LeavesClosing, Section1Closing, VisorClosing }

    /// <summary>Commands the sequencer asks the feature to apply on the native doors this step.</summary>
    [Flags]
    public enum HC74FrontCommand { None = 0, OpenVisor = 1, CloseVisor = 2, OpenSection1 = 4, CloseSection1 = 8 }

    /// <summary>
    /// Front sequencer: open = visor, section 1 when the visor passes visor_clear_fraction (102 of 105 deg), then leaf 2, leaf 3
    /// (leaf_time_s each, real time); IsOpen (cargo start) only when Open. Close = leaf 3, leaf 2 fold, section 1 closes and
    /// latches, then the visor. A request in the middle reverses from the current stage.
    /// </summary>
    public sealed class HC74FrontSequencer
    {
        public HC74FrontState State { get; private set; } = HC74FrontState.Closed;
        /// <summary>Leaf unfold fractions 0 (folded) .. 1 (deployed).</summary>
        public float Leaf2 { get; private set; }
        public float Leaf3 { get; private set; }
        /// <summary>Native hold of a hardpoint-commanded open (MountedCargo): seconds left once Open; NaN = none.</summary>
        public double NativeHoldLeft { get; private set; } = double.NaN;
        double pendingNativeHold = double.NaN;

        public bool IsOpen => State == HC74FrontState.Open;
        public bool IsClosed => State == HC74FrontState.Closed;
        public bool Opening => State == HC74FrontState.VisorOpening || State == HC74FrontState.Section1Opening || State == HC74FrontState.LeavesOpening;
        public bool Closing => State == HC74FrontState.LeavesClosing || State == HC74FrontState.Section1Closing || State == HC74FrontState.VisorClosing;
        public bool LeavesDown => Leaf2 >= 1f && Leaf3 >= 1f;
        /// <summary>Visor openTimer refreshed every frame (BayDoor.Update prefix) while section 1 or a leaf is out.</summary>
        public bool HoldVisor => State != HC74FrontState.Closed && State != HC74FrontState.VisorClosing;
        /// <summary>Section-1 native close blocked (CargoRamp.Update prefix) until the leaves are folded.</summary>
        public bool HoldSection1 => State == HC74FrontState.Section1Opening || State == HC74FrontState.LeavesOpening ||
                                    State == HC74FrontState.Open || State == HC74FrontState.LeavesClosing;

        /// <summary>Clamp to [0, 1] and snap within 1e-4 of an end (float accumulation of dt / leaf_time).</summary>
        static float Snap(float v) => v >= 1f - 1e-4f ? 1f : v <= 1e-4f ? 0f : v;

        public HC74FrontCommand RequestOpen()
        {
            switch (State)
            {
                case HC74FrontState.Closed:
                case HC74FrontState.VisorClosing:
                    State = HC74FrontState.VisorOpening; return HC74FrontCommand.OpenVisor;
                case HC74FrontState.Section1Closing:
                    State = HC74FrontState.Section1Opening; return HC74FrontCommand.OpenVisor | HC74FrontCommand.OpenSection1;
                case HC74FrontState.LeavesClosing:
                    State = HC74FrontState.LeavesOpening; return HC74FrontCommand.None;
                default: return HC74FrontCommand.None;
            }
        }

        /// <summary>A native OpenDoor(duration) on the front ramp (hardpoint spring): open through the sequencer and hold
        /// <paramref name="duration"/> s after Open, then close (unless a token holds).</summary>
        public HC74FrontCommand RequestNativeOpen(float duration)
        {
            if (State == HC74FrontState.Open) NativeHoldLeft = Math.Max(double.IsNaN(NativeHoldLeft) ? 0 : NativeHoldLeft, duration);
            else pendingNativeHold = Math.Max(double.IsNaN(pendingNativeHold) ? 0 : pendingNativeHold, duration);
            return RequestOpen();
        }

        public HC74FrontCommand RequestClose()
        {
            pendingNativeHold = double.NaN; NativeHoldLeft = double.NaN;
            switch (State)
            {
                case HC74FrontState.Open:
                case HC74FrontState.LeavesOpening:
                    State = HC74FrontState.LeavesClosing; return HC74FrontCommand.None;
                case HC74FrontState.Section1Opening:
                    State = HC74FrontState.Section1Closing; return HC74FrontCommand.CloseSection1;
                case HC74FrontState.VisorOpening:
                    State = HC74FrontState.VisorClosing; return HC74FrontCommand.CloseVisor;
                default: return HC74FrontCommand.None;
            }
        }

        /// <summary>Advance one step. visorFraction = BayDoor openAmount (0..1); section1Open = CargoRamp reached its open pose;
        /// section1Latched = CargoRamp latched closed (disabled after Closing); tokenHeld = a keep-open token holds the pair.</summary>
        public HC74FrontCommand Step(HC74DoorSettings s, float dt, float visorFraction, bool section1Open, bool section1Latched, bool tokenHeld)
        {
            float rate = s.LeafTime > 0f ? dt / s.LeafTime : 1f;
            switch (State)
            {
                case HC74FrontState.VisorOpening:
                    if (visorFraction >= s.VisorClearFraction) { State = HC74FrontState.Section1Opening; return HC74FrontCommand.OpenSection1; }
                    return HC74FrontCommand.None;
                case HC74FrontState.Section1Opening:
                    if (section1Open) State = HC74FrontState.LeavesOpening;
                    return HC74FrontCommand.None;
                case HC74FrontState.LeavesOpening:
                    if (Leaf2 < 1f) Leaf2 = Snap(Leaf2 + rate);
                    else Leaf3 = Snap(Leaf3 + rate);
                    if (LeavesDown)
                    {
                        State = HC74FrontState.Open;
                        if (!double.IsNaN(pendingNativeHold)) { NativeHoldLeft = pendingNativeHold; pendingNativeHold = double.NaN; }
                    }
                    return HC74FrontCommand.None;
                case HC74FrontState.Open:
                    if (!double.IsNaN(NativeHoldLeft))
                    {
                        NativeHoldLeft -= dt;
                        if (NativeHoldLeft <= 0) { NativeHoldLeft = double.NaN; if (!tokenHeld) return RequestClose(); }
                    }
                    return HC74FrontCommand.None;
                case HC74FrontState.LeavesClosing:
                    if (Leaf3 > 0f) Leaf3 = Snap(Leaf3 - rate);
                    else Leaf2 = Snap(Leaf2 - rate);
                    if (Leaf2 <= 0f && Leaf3 <= 0f) { State = HC74FrontState.Section1Closing; return HC74FrontCommand.CloseSection1; }
                    return HC74FrontCommand.None;
                case HC74FrontState.Section1Closing:
                    if (section1Latched) { State = HC74FrontState.VisorClosing; return HC74FrontCommand.CloseVisor; }
                    return HC74FrontCommand.None;
                case HC74FrontState.VisorClosing:
                    if (visorFraction <= 0f) State = HC74FrontState.Closed;
                    return HC74FrontCommand.None;
                default: return HC74FrontCommand.None;
            }
        }
    }

    /// <summary>What a toggle press does (door_keybind.semantics open / close).</summary>
    public enum HC74ToggleAction { Refused, Open, Close, CloseDeferred, CloseOverride }

    public static class HC74DoorToggle
    {
        /// <summary>Decide a toggle press. playerHeld = a player token holds the pair; pairOpen = the pair is open or opening
        /// (natively or by the runtime); gate = the open gate for this pair now; overrideArmed (R7-19) = an earlier close press is still
        /// deferred and only units on the ramp hold, so this press closes at once.</summary>
        public static HC74ToggleAction Decide(bool playerHeld, bool pairOpen, bool otherTokens, HC74Gate gate, bool overrideArmed = false)
        {
            if (playerHeld || pairOpen)
                return !otherTokens ? HC74ToggleAction.Close : overrideArmed ? HC74ToggleAction.CloseOverride : HC74ToggleAction.CloseDeferred;
            return gate.Ok ? HC74ToggleAction.Open : HC74ToggleAction.Refused;
        }
    }

    /// <summary>HUD door status line (DESIGN.md section 7: HUD door status).</summary>
    public static class HC74DoorStatus
    {
        public static string Line(string rear, bool rearLatched, string rearHeld, HC74FrontState front, string frontHeld)
        {
            string r = rearLatched ? "LANDING" : rear;
            if (!string.IsNullOrEmpty(rearHeld)) r += " [" + rearHeld + "]";
            string f = front == HC74FrontState.Open ? "OPEN" : front == HC74FrontState.Closed ? "CLOSED"
                : (front == HC74FrontState.VisorOpening || front == HC74FrontState.Section1Opening || front == HC74FrontState.LeavesOpening) ? "OPENING" : "CLOSING";
            if (!string.IsNullOrEmpty(frontHeld)) f += " [" + frontHeld + "]";
            return "DOORS R " + r + " | F " + f;
        }
    }
}
