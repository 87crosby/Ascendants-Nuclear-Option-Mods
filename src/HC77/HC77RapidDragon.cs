// HC77RapidDragon (lane runtime-B1, R4): the true Rapid Dragon sequence for HC-77 pallet stations (DESIGN.md section 4, DECISIONS
// D1 / S2-2 / S2-22). Decisions live in Logic/HC77RapidDragonLogic.cs (tested offline); this file gathers inputs and moves objects.
//
// Native facts [V GA = work/game-api/full-BABDD626]:
//   * WeaponStation.LaunchMount(Unit, Unit, GlobalPosition) WeaponStation.cs:486-521 fires Weapons[weaponIndex] and advances the index;
//     one press normally fires one round (WeaponManager.cs:584), several designated targets start SalvoFire (:578-582, :588-610).
//   * MountedMissile.Fire MountedMissile.cs:74-134: RemoveFromHardpoint, fired, ammo 0 (:81-83), RPC (:105-112), doors (:113-124),
//     then RailLaunch only while the part is attached (:125-127).
//   * MountedMissile.RailLaunch MountedMissile.cs:136-170: railDelay, slide, server-only Spawner.SpawnMissile (:161-164), SetActive(false)
//     (:165), server-only MunitionCost (:166-169).
//   * Spawner.SpawnMissile(GameObject, Vector3, Quaternion, Vector3, Unit target, Unit owner) Spawner.cs:586 ([Server]).
//   * LevelInfo.GetAirDensity(altitude) LevelInfo.cs:386; terrain = Linecast with PhysicsLayers.StaticsMask | ShipsMask (Aircraft.cs:1807).
// Press (P00 in HC77ReleaseGuard.cs) -> TryPress fires every round of the next pallet through native LaunchMount in the press frame
// (S2-2 press_rule pallet_all_rounds_at_press; salvo absorbed; round k gets targetList[k mod n]). P10 skips RailLaunch for rounds of
// a module-class mount (mount_key_prefix); P09 registers the round. The module = the mount's round_<rank>_<cell> + cradle_<rank>
// children (HC77ArmoryPallets builder) moves aft at rail_exit_speed_mps once the hatch is open and the ramp is at the air pose, flies
// past the lip (D1 drag model, canopy cloned from RapidDragon_CanopyTemplate) and releases one round every release_spacing_s after
// release_delay_after_lip_s. Owner-simulated peer only (Mode Local); spawns and MunitionCost only on the server as native.
// Without the runtime (switch off / feature failed): native RailLaunch slides and spawns at the rail end (S2-32 fallback).
// S2-60 (R4c runtime-fix): every abort before the lip (doors not ready within doors_wait_max_s, landing latch with the module in the
// hold, guard refusal at the rail start, owner lost, feature stopped) RESTORES the pallet: moved transforms go back to their mount
// with their original active state, each round gets the native MountedMissile.Rearm(1, station) (MountedMissile.cs:235-257: pose,
// SetActive(true), fired false, ammo 1, hardpoint mass / drag / RCS back), the station is re-indexed so its fired rounds stay
// Weapons[0, weaponIndex) (HC77RapidDragonLogic.StationOrderAfterRestore), AccountAmmo (:562) + Updated (:260), and the owner sees
// "Pallet release aborted - round restored (<reason>)". A round counts as expended only past the lip. Owner-local only (SP; MP replay
// of the restore is not modelled, as the rest of the module mover).
// FP-01 (R6, 0.5.0 final pass runs 11 / 16): the falling-pallet model (Fly) runs only past the lip (HC77RapidDragonLogic.SamplesFlight,
// checked at the call site and as Fly's first line); in the hold the module moves only by the rail step on the aircraft root. Build
// seeds m.Pos with the module's real position, Handover logs one Info line (root-local point, |Vel|), and the canopy is instantiated
// under the module body instead of the scene root.
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    /// <summary>Lane B1 feature switch ([Features] RapidDragon).</summary>
    public static class HC77B1Switches
    {
        public static BepInEx.Configuration.ConfigEntry<bool> RapidDragon;
        static bool initialized;

        public static void EnsureInitialized()
        {
            if (initialized || HC77Plugin.Instance == null) return;
            initialized = true;
            RapidDragon = HC77Plugin.BindSwitch("Features", "RapidDragon", true,
                "HC-77 Rapid Dragon: one press = one pallet, extraction on the rail, chute, rounds released from the falling pallet. Off = native rail launch at the lip.");
        }
    }

    public sealed class HC77RapidDragon : HC77Feature
    {
        /// <summary>Inactive canopy template under the aircraft root (I-art patch; token-free, no HC77 rename).</summary>
        public const string CanopyTemplateName = "RapidDragon_CanopyTemplate";
        /// <summary>Template children (DECISIONS S2-86, R7 RF-P4; builder names Source/Art/mod_rd_canopy.py:142 and HC77Topology.cs):
        /// the packed bag is shown until the inflation starts, then hidden; the canopy and the risers are hidden until then, then shown
        /// and scaled laterally by the inflation. 0.5.1 looked up "Bag" / "Canopy" (null), so the whole clone was scaled and the bag
        /// never hidden (run 11 capture-t048). T1 name-binding row: these three equal the builder's mesh names.</summary>
        public const string CanopyBagChild = "RapidDragon_Bag", CanopyBodyChild = "RapidDragon_Canopy", CanopyRisersChild = "RapidDragon_Risers";

        static readonly Dictionary<HC77RuntimeConfig, HC77RapidDragonSettings> settingsByConfig = new Dictionary<HC77RuntimeConfig, HC77RapidDragonSettings>();
        internal static readonly AccessTools.FieldRef<MountedMissile, bool> Fired = HC77Reflect.Field<MountedMissile, bool>("fired");          // MountedMissile.cs:60
        internal static readonly AccessTools.FieldRef<Weapon, Hardpoint> WeaponHardpoint = HC77Reflect.Field<Weapon, Hardpoint>("hardpoint"); // Weapon.cs:19
        internal static readonly AccessTools.FieldRef<Weapon, WeaponMount> WeaponMountOf = HC77Reflect.Field<Weapon, WeaponMount>("mount");   // Weapon.cs:21
        internal static readonly AccessTools.FieldRef<WeaponManager, List<Unit>> TargetList = HC77Reflect.Field<WeaponManager, List<Unit>>("targetList"); // WeaponManager.cs:28

        /// <summary>True while TryPress fires the rounds of one pallet (P01 does not re-check each round of an allowed press).</summary>
        internal static bool PressInProgress { get; private set; }

        sealed class Module
        {
            public readonly HC77RdModule State = new HC77RdModule();
            public HC77RdModuleClass Class;
            public string MountKey;
            public Hardpoint Hardpoint;
            public WeaponStation Station;
            public int Rank, Frame;
            public readonly List<MountedMissile> Rounds = new List<MountedMissile>();
            public readonly List<Unit> Targets = new List<Unit>();
            public Transform Cradle;
            public GameObject Body, Canopy;
            public Transform Bag, CanopyBody, Risers;
            /// <summary>Last measured distance lip -> pallet aft attach point (m; Fly), for the RF-P5 inflation-start log line.</summary>
            public float BehindLip;
            public object Token;
            public bool Built;
            public GlobalPosition Pos;
            public Vector3 Vel;
            public float RailLocalY;
            /// <summary>Release-guard reason of a commit-point refusal (S2-60), for the toast.</summary>
            public string GuardReason;
            /// <summary>Original parent, local pose and active state of each moved transform (rounds, then the cradle): restored at the
            /// end (inactive after a release / loss, as the native end state MountedMissile.cs:165; original state after a pre-lip
            /// abort) so the station's Weapons list never holds a destroyed round.</summary>
            public readonly List<(Transform t, Transform parent, Vector3 pos, Quaternion rot, bool active)> Moved = new List<(Transform, Transform, Vector3, Quaternion, bool)>();
        }

        readonly List<Module> modules = new List<Module>();
        readonly HashSet<MountedMissile> registered = new HashSet<MountedMissile>();
        readonly List<HC77RdModule> stateView = new List<HC77RdModule>();
        GameObject canopyTemplate;
        bool templateSearched, fallbacksLogged;

        public HC77RapidDragon(HC77AircraftController owner) : base(owner, "RapidDragon") { }

        public override bool Enabled => owner.Mode == HC77SimMode.Local && HC77Plugin.On(HC77B1Switches.RapidDragon);

        internal static HC77RapidDragonSettings SettingsFor(HC77RuntimeConfig cfg)
        {
            if (cfg == null) return null;
            if (!settingsByConfig.TryGetValue(cfg, out var s)) settingsByConfig[cfg] = s = HC77RapidDragonSettings.From(cfg);
            return s;
        }

        HC77RapidDragonSettings Settings
        {
            get
            {
                var s = SettingsFor(owner.Config);
                if (s != null && !fallbacksLogged)
                {
                    fallbacksLogged = true;
                    foreach (var p in s.Fallbacks) HC77Log.WarnOnce("rd:fallback:" + p, $"Rapid Dragon: config '{p}' absent, using the dc-1.7 / design literal");
                }
                return s;
            }
        }

        // ---- frozen API (R4-interfaces (c)) ----------------------------------------------------------------------------------

        /// <summary>The Rapid Dragon feature of an owned HC-77 when it runs (null = not owned, switch off, failed or not simulated here).</summary>
        public static HC77RapidDragon For(Aircraft aircraft)
        {
            var rd = HC77AircraftController.Get(aircraft)?.RapidDragon;
            return rd != null && !rd.Failed && rd.Enabled ? rd : null;
        }

        /// <summary>A module is in the hold or still has rounds to release.</summary>
        public bool Busy
        {
            get
            {
                foreach (var m in modules)
                    if (m.State.InHold || (m.State.State == HC77RdState.Flight && m.State.Released < m.State.Rounds)) return true;
                return false;
            }
        }

        /// <summary>Modules past the lip and not yet removed (falling, releasing or empty).</summary>
        public int ModulesInFlight
        {
            get { int n = 0; foreach (var m in modules) if (m.State.PastLip) n++; return n; }
        }

        public string StatusLine
        {
            get { stateView.Clear(); foreach (var m in modules) stateView.Add(m.State); return HC77RapidDragonLogic.StatusLine(stateView); }
        }

        /// <summary>Seconds from a press on this station to its pallet's last round (doors wait at the current fps + rail + release
        /// schedule); NaN when the next round is not a pallet round of an owned HC-77.</summary>
        public static float SecondsPressToLastRound(Aircraft aircraft, WeaponStation station)
        {
            var c = HC77AircraftController.Get(aircraft);
            var s = c != null ? SettingsFor(c.Config) : null;
            if (s == null) return float.NaN;
            var hp = HC77ReleaseGuard.NextHardpoint(station, out var weapon);
            var mount = hp != null ? hp.GetMount().WeaponMount : null;
            var cls = mount != null ? s.ClassFor(mount.jsonKey) : null;
            if (cls == null) return float.NaN;
            float row = RowStationOf(c, s, hp, mount.jsonKey, weapon, station);
            return HC77RapidDragonLogic.SecondsPressToLastRound(s, cls.Rounds, row, DoorsWait(c, s));
        }

        /// <summary>R8 (S2-88): the model inputs of the next pallet of a station for the AI release solution: settings, module class,
        /// row station, doors-ready wait and rail height (root-local y of the next hardpoint). False when the next round is not a
        /// pallet round of an owned HC-77 with the Rapid Dragon feature running.</summary>
        internal static bool PressModel(Aircraft aircraft, WeaponStation station, out HC77RapidDragonSettings s, out HC77RdModuleClass cls,
            out float rowStation, out float doorsWait, out float railY)
        {
            s = null; cls = null; rowStation = float.NaN; doorsWait = 0f; railY = 0f;
            var rd = For(aircraft);
            var c = rd != null ? HC77AircraftController.Get(aircraft) : null;
            if (c == null || station == null) return false;
            s = rd.Settings;
            var hp = HC77ReleaseGuard.NextHardpoint(station, out var weapon);
            var mount = hp != null ? hp.GetMount().WeaponMount : null;
            cls = mount != null && s != null ? s.ClassFor(mount.jsonKey) : null;
            if (cls == null) return false;
            rowStation = RowStationOf(c, s, hp, mount.jsonKey, weapon, station);
            doorsWait = DoorsWait(c, s);
            railY = c.Aircraft.transform.InverseTransformPoint(hp.transform.position).y;
            return true;
        }

        /// <summary>R8 (S2-87d): a module of this aircraft is still in the hold (pressed, not yet past the lip).</summary>
        public bool AnyInHold
        {
            get { foreach (var m in modules) if (m.State.InHold) return true; return false; }
        }

        // ---- shared helpers (also used by the release guard) -----------------------------------------------------------------

        /// <summary>Doors-ready wait: 0 when the rear pair is already open at the air pose, else the fps table row (dc-1.8) or the
        /// worst constant.</summary>
        internal static float DoorsWait(HC77AircraftController c, HC77RapidDragonSettings s)
        {
            if (c.Doors != null && c.Doors.IsOpenForRelease(HC77Door.RearRamp) && c.RampPose != null && c.RampPose.LastKind == HC77RampPoseKind.AirExtraction)
                return 0f;
            float dt = Time.smoothDeltaTime;
            return s.ExtractionReady(dt > 1e-4f ? 1f / dt : 0f);
        }

        /// <summary>Pallet CG station of the pallet a weapon (round) belongs to: config mount_rows (dc-1.8) by aft-first ordinal among
        /// the ranks of the station's rounds on this hardpoint (rounds already moved or flying still count), else the round's own
        /// root-local z (cell z offsets are 0, so the round sits on its row), else the hardpoint origin.</summary>
        internal static float RowStationOf(HC77AircraftController c, HC77RapidDragonSettings s, Hardpoint hp, string mountKey, Weapon weapon, WeaponStation station)
        {
            int rank = weapon != null ? HC77RapidDragonLogic.RankOfRound(weapon.transform.name) : -1;
            if (rank >= 0 && mountKey != null && s.MountRows.ContainsKey(mountKey) && station != null && WeaponHardpoint != null)
            {
                var ranks = new List<int>();
                foreach (var w in station.Weapons)
                    if (w != null && WeaponHardpoint(w) == hp) ranks.Add(HC77RapidDragonLogic.RankOfRound(w.transform.name));
                float cfg = s.RowStation(mountKey, HC77RapidDragonLogic.RankOrdinal(ranks, rank));
                if (!float.IsNaN(cfg)) return cfg;
            }
            var root = c.Aircraft.transform;
            var t = weapon != null ? weapon.transform : hp.transform;
            return HC77RapidDragonLogic.StationOfUnityZ(s, root.InverseTransformPoint(t.position).z);
        }

        // ---- press (called from P00 after the guard allowed it) ----------------------------------------------------------------

        /// <summary>Fire every round of the next pallet through native LaunchMount in this frame (S2-2). True = handled (the native
        /// press body must not run, which also absorbs native salvo fire).</summary>
        internal static bool TryPress(HC77AircraftController c, WeaponManager wm, WeaponStation station)
        {
            var rd = For(c.Aircraft);
            if (rd == null) return false;
            var s = rd.Settings;
            var hp = HC77ReleaseGuard.NextHardpoint(station, out var first);
            var mount = hp != null ? hp.GetMount().WeaponMount : null;
            var cls = mount != null && s != null ? s.ClassFor(mount.jsonKey) : null;
            if (cls == null || first == null) return false;
            int rank = HC77RapidDragonLogic.RankOfRound(first.transform.name);
            var targets = new List<Unit>();
            var tl = TargetList != null ? TargetList(wm) : null;
            if (tl != null) foreach (var u in tl) if (u != null && !u.disabled) targets.Add(u);
            var a = c.Aircraft;
            int k = 0;
            Weapon last = null;
            PressInProgress = true;
            try
            {
                while (k < 64)
                {
                    var hpNext = HC77ReleaseGuard.NextHardpoint(station, out var w);
                    if (w == null || w == last || hpNext != hp) break;
                    if (rank >= 0 ? HC77RapidDragonLogic.RankOfRound(w.transform.name) != rank : k >= cls.Rounds) break;
                    int ti = HC77RapidDragonLogic.TargetIndex(k, targets.Count);
                    Unit target = ti >= 0 ? targets[ti] : null;
                    // aimpoint as the native single press (WeaponManager.cs:584)
                    station.LaunchMount(a, target, a.GlobalPosition() + a.transform.forward * 50000f);
                    last = w;
                    k++;
                }
            }
            finally { PressInProgress = false; }
            HC77Log.Verbose($"{c.DisplayName}: Rapid Dragon press {mount.jsonKey} rank {rank}: {k} rounds, {targets.Count} targets");
            return k > 0;
        }

        /// <summary>P10 decision: this round belongs to a module-class mount of an aircraft whose Rapid Dragon runs here.</summary>
        internal static bool ShouldIntercept(MountedMissile round, Unit owner, out HC77RapidDragon rd, out string mountKey)
        {
            rd = null; mountKey = null;
            if (!(owner is Aircraft a) || !HC77Plugin.IsOwned(a)) return false;
            rd = For(a);
            if (rd == null || WeaponMountOf == null) return false;
            var mount = WeaponMountOf(round);
            mountKey = mount != null ? mount.jsonKey : null;
            var s = rd.Settings;
            return s != null && s.ClassFor(mountKey) != null;
        }

        /// <summary>P09: one fired round joins the module of its hardpoint and pallet rank (created on the first round).</summary>
        internal void RegisterRound(MountedMissile round, string mountKey, Unit target, WeaponStation station)
        {
            if (round == null || !registered.Add(round)) return;
            var s = Settings;
            var hp = WeaponHardpoint != null ? WeaponHardpoint(round) : null;
            int rank = HC77RapidDragonLogic.RankOfRound(round.transform.name);
            int frame = Time.frameCount;
            Module m = null;
            foreach (var x in modules)
                if (!x.Built && x.Hardpoint == hp && x.Rank == rank && x.Frame == frame && x.State.State == HC77RdState.WaitDoors) { m = x; break; }
            if (m == null)
            {
                m = new Module { Class = s.ClassFor(mountKey), MountKey = mountKey, Hardpoint = hp, Station = station, Rank = rank, Frame = frame };
                modules.Add(m);
                if (owner.Doors != null && owner.Doors.Enabled)
                {
                    m.Token = owner.Doors.AcquireKeepOpen(HC77Door.RearRamp, HC77KeepOpenReason.RapidDragonModule);
                    owner.RampPose?.RequestAirExtraction(m.Token);
                }
            }
            m.Rounds.Add(round);
            m.Targets.Add(target);
            m.State.Rounds = m.Rounds.Count;
        }

        // ---- per frame ------------------------------------------------------------------------------------------------------

        protected override void FrameStep(float dt)
        {
            if (modules.Count == 0) return;
            var s = Settings;
            bool alive = Aircraft != null && !Aircraft.disabled;
            bool latched = owner.Doors != null && owner.Doors.Enabled && owner.Doors.LandingLatched;
            for (int idx = 0; idx < modules.Count; idx++)
            {
                var m = modules[idx];
                if (!m.Built && !Build(m, s))
                {
                    // nothing to move (rounds gone / class unknown): still in the hold, so the rounds left are restored (S2-60)
                    HC77Log.WarnOnce("rd:build", "Rapid Dragon: a module could not be built (no rounds or no class); its rounds are restored");
                    Finish(m, HC77RapidDragonLogic.Stop(m.State));
                    continue;
                }
                var inputs = new HC77RdStepInputs { Dt = dt, OwnerAlive = alive, Latched = latched };
                if (m.State.InHold) inputs.DoorsReady = DoorsReady(m, s);
                if (m.State.State == HC77RdState.WaitDoors && inputs.DoorsReady && alive && !latched)
                {
                    // S2-60 commit point: the envelope is re-checked once, when the doors are ready and before the rail move
                    float toLip = m.State.RailDistance / Math.Max(0.1f, s.RailExitSpeed);
                    inputs.GuardRefused = !HC77ReleaseGuard.AllowsModule(owner, m.MountKey, toLip, out m.GuardReason);
                }
                else if (m.Body != null && HC77RapidDragonLogic.SamplesFlight(m.State)) Fly(m, s, dt, ref inputs);   // FP-01: past the lip only
                var o = HC77RapidDragonLogic.Step(s, m.State, inputs);
                Apply(m, s, o);
            }
            modules.RemoveAll(x => x.State.State == HC77RdState.Done);
        }

        bool DoorsReady(Module m, HC77RapidDragonSettings s)
        {
            var d = owner.Doors;
            if (d == null || !d.Enabled) return m.State.WaitTime >= DoorsWait(owner, s);       // no door feature: the fps table time
            bool ramp = d.IsOpenForRelease(HC77Door.RearRamp) && owner.RampPose != null && owner.RampPose.LastKind == HC77RampPoseKind.AirExtraction;
            bool hatch = d.Hatch == null || HC77DoorNative.Get(HC77DoorNative.OpenAmount, d.Hatch) >= 0.98f;   // BayDoor.cs:27 [I 0.98]
            return ramp && hatch;
        }

        /// <summary>First frame: group the rounds and the cradle of the pallet under one body on the aircraft root (the rail frame).</summary>
        bool Build(Module m, HC77RapidDragonSettings s)
        {
            m.Built = true;
            var root = Aircraft.transform;
            Vector3 c = Vector3.zero; int n = 0;
            foreach (var r in m.Rounds) if (r != null) { c += r.transform.position; n++; }
            if (n == 0 || m.Class == null) return false;
            c /= n;
            MountedMissile first = null;
            foreach (var r in m.Rounds) if (r != null) { first = r; break; }
            float row = m.Hardpoint != null ? RowStationOf(owner, s, m.Hardpoint, m.MountKey, first, m.Station)
                                            : HC77RapidDragonLogic.StationOfUnityZ(s, root.InverseTransformPoint(c).z);
            m.Body = new GameObject("RapidDragon_Module");
            m.Body.layer = first.gameObject.layer;
            m.Body.transform.SetParent(root, false);
            m.Body.transform.position = c;
            m.Body.transform.rotation = root.rotation;
            m.RailLocalY = m.Body.transform.localPosition.y;
            if (m.Hardpoint != null && m.Rank >= 0)
                foreach (var t in m.Hardpoint.transform.GetComponentsInChildren<Transform>(true))
                    if (HC77RapidDragonLogic.RankOfCradle(t.name) == m.Rank) { m.Cradle = t; break; }
            foreach (var r in m.Rounds) if (r != null) Move(m, r.transform);
            if (m.Cradle != null) Move(m, m.Cradle);
            m.State.RailDistance = HC77RapidDragonLogic.RailDistance(s, row);
            m.Pos = m.Body.transform.position.ToGlobalPosition();                // FP-01 defence in depth: never default (= map origin)
            return true;
        }

        static void Move(Module m, Transform t)
        {
            m.Moved.Add((t, t.parent, t.localPosition, t.localRotation, t.gameObject.activeSelf));
            t.SetParent(m.Body.transform, true);
        }

        /// <summary>End of a module: every moved transform goes back to its original parent and pose, inactive (the native end state
        /// of a launched round, MountedMissile.cs:165) or, after a pre-lip abort (<paramref name="restore"/>), in its original active
        /// state, so WeaponStation.Weapons never references a destroyed round.</summary>
        static void RestoreMoved(Module m, bool restore)
        {
            foreach (var (t, parent, pos, rot, active) in m.Moved)
            {
                if (t == null) continue;
                t.gameObject.SetActive(restore && active);
                if (parent == null) continue;                                     // mount instance gone (rearm): the body takes it along
                t.SetParent(parent, false);
                t.localPosition = pos; t.localRotation = rot;
            }
            m.Moved.Clear();
        }

        void Fly(Module m, HC77RapidDragonSettings s, float dt, ref HC77RdStepInputs i)
        {
            if (!HC77RapidDragonLogic.SamplesFlight(m.State)) return;            // FP-01: m.Pos / m.Vel are the flight state, set at Handover
            var a = Aircraft;
            Vector3 wind = a.GetWindVelocity();                                   // Aircraft.cs:1043 (the aircraft's wind at the drop [I])
            Vector3 prev = m.Pos.ToLocalPosition();
            float rho = LevelInfo.GetAirDensity(prev.GlobalY());                 // LevelInfo.cs:386
            if (m.Class != null)
                m.Vel = HC77RapidDragonLogic.Integrate(s, m.Class, m.Vel, wind, rho, m.State.Inflation, m.State.Released, dt);
            m.Pos = m.Pos + m.Vel * dt;
            Vector3 now = m.Pos.ToLocalPosition();
            var body = m.Body.transform;
            Vector3 air = m.Vel - wind;
            if (air.sqrMagnitude > 1f)
            {
                var target = Quaternion.LookRotation(air.normalized, Vector3.up);   // long axis along the relative wind, roll level
                body.rotation = Quaternion.Slerp(body.rotation, target, HC77RapidDragonLogic.AttitudeBlend(s, m.State.InflationStart >= 0f, dt));
            }
            body.position = now;
            float half = m.Class != null ? 0.5f * m.Class.H : 1f;
            i.TerrainHit = Physics.Linecast(prev, now - Vector3.up * half, (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask);
            float halfL = m.Class != null ? 0.5f * m.Class.L : 2f;
            Vector3 attach = now - body.forward * halfL;
            Vector3 lip = a.transform.TransformPoint(new Vector3(0f, m.RailLocalY, s.SAc - s.LipStation));   // lip at rail height [I]
            i.BehindLip = m.BehindLip = Vector3.Distance(lip, attach);
            if (m.Canopy != null)
            {
                m.Canopy.transform.position = attach;
                if (air.sqrMagnitude > 1f) m.Canopy.transform.rotation = Quaternion.LookRotation(-air.normalized, Vector3.up);
            }
        }

        void Apply(Module m, HC77RapidDragonSettings s, in HC77RdStepOutput o)
        {
            if (o.RailMove > 0f && m.Body != null) m.Body.transform.localPosition += Vector3.back * o.RailMove;   // aft along the root rail
            if (o.Handover && m.Body != null) Handover(m, s);
            if (o.InflationStarted)
            {
                if (m.Bag != null) m.Bag.gameObject.SetActive(false);
                // RF-P5 (R7): one Info line per module at the inflation start (the harness / review read the gate distance here)
                HC77Log.Info($"{owner.DisplayName}: Rapid Dragon {m.MountKey} rank {m.Rank}: inflation start, behind lip {m.BehindLip:F2} m " +
                    $"(gate {s.MinInflationDistance:F1} m)");
            }
            if (m.Canopy != null)
            {
                float k = HC77RapidDragonLogic.CanopyScale(s, m.State.Inflation);
                bool inflating = m.State.InflationStart >= 0f;
                if (m.CanopyBody != null || m.Risers != null)
                {
                    if (m.CanopyBody != null) { m.CanopyBody.gameObject.SetActive(inflating); m.CanopyBody.localScale = new Vector3(k, k, 1f); }
                    if (m.Risers != null) { m.Risers.gameObject.SetActive(inflating); m.Risers.localScale = new Vector3(k, k, 1f); }
                }
                else m.Canopy.transform.localScale = new Vector3(k, k, 1f);
            }
            for (int k = o.ReleaseFrom; k < o.ReleaseFrom + o.ReleaseCount && k < m.Rounds.Count; k++) Release(m, s, k);
            Finish(m, o);
        }

        /// <summary>End handling of a step / stop output: S2-60 restore (pre-lip abort), lost rounds (past the lip), removal.</summary>
        void Finish(Module m, in HC77RdStepOutput o)
        {
            if (o.RestoreCount > 0)
            {
                Remove(m, restore: true);
                int n = RestoreRounds(m, o.RestoreFrom, o.RestoreCount);
                string why = HC77RapidDragonLogic.AbortReason(m.State.End, m.GuardReason);
                owner.Toast($"{HC77RapidDragonLogic.RestoredToast} ({why})");
                HC77Log.Verbose($"{owner.DisplayName}: Rapid Dragon {m.MountKey} rank {m.Rank}: aborted before the lip ({m.State.End}), {n} / {o.RestoreCount} rounds restored");
                return;
            }
            for (int k = o.LostFrom; k < o.LostFrom + o.LostCount && k < m.Rounds.Count; k++)
                if (m.Rounds[k] != null) m.Rounds[k].gameObject.SetActive(false);
            if (o.LostCount > 0)
            {
                string why = HC77RapidDragonLogic.AbortReason(m.State.End);
                owner.Toast($"Rapid Dragon: {o.LostCount} rounds lost ({why})");
                HC77Log.Verbose($"{owner.DisplayName}: Rapid Dragon {m.MountKey} rank {m.Rank}: {o.LostCount} rounds lost ({m.State.End})");
            }
            if (o.Removed || m.State.State == HC77RdState.Done) Remove(m, restore: false);
        }

        /// <summary>S2-60: native MountedMissile.Rearm(1, station) on each fired round of [from, from + count) (MountedMissile.cs:235:
        /// mountedPosition, SetActive(true), fired false, ammo 1, hardpoint ModifyMass / Drag / RCS), then the station re-index
        /// (fired rounds stay Weapons[0, weaponIndex), WeaponStation.cs:47 / :486-521 / :269-304), AccountAmmo (:562) and Updated
        /// (:260). Returns the rounds re-armed.</summary>
        int RestoreRounds(Module m, int from, int count)
        {
            int n = 0;
            var station = m.Station;
            for (int k = from; k < from + count && k < m.Rounds.Count; k++)
            {
                var r = m.Rounds[k];
                if (r == null) continue;
                try
                {
                    if (Fired != null && !Fired(r)) continue;                         // already loaded (native rearm got there first)
                    r.Rearm(1, station);
                    n++;
                }
                catch (Exception e) { HC77Log.WarnOnce("rd:rearm", "Rapid Dragon: MountedMissile.Rearm failed; the round stays expended: " + e); }
            }
            if (station != null) Reindex(station);
            return n;
        }

        /// <summary>Stable partition of the station's weapons (fired first) and weaponIndex = fired count; AccountAmmo + Updated.</summary>
        internal static void Reindex(WeaponStation station)
        {
            var list = station.Weapons;
            if (list == null || list.Count == 0) return;
            var fired = new bool[list.Count];
            for (int j = 0; j < list.Count; j++) fired[j] = list[j] == null || list[j].GetAmmoLoaded() < 1;   // MountedMissile.cs:199
            var order = new int[list.Count];
            int index = HC77RapidDragonLogic.StationOrderAfterRestore(fired, order);
            bool identity = true;
            for (int j = 0; j < order.Length; j++) if (order[j] != j) { identity = false; break; }
            if (!identity)
            {
                var copy = new List<Weapon>(list);
                for (int j = 0; j < order.Length; j++) list[j] = copy[order[j]];
            }
            if (HC77ReleaseGuard.WeaponIndex != null) HC77ReleaseGuard.WeaponIndex(station) = index;
            if (station.Cargo && index < list.Count && list[index] != null) station.WeaponInfo = list[index].info;   // as LaunchMount :515-518
            station.AccountAmmo();
            station.Updated();
        }

        void Handover(Module m, HC77RapidDragonSettings s)
        {
            var a = Aircraft;
            var body = m.Body.transform;
            Vector3 p = body.position;
            // aircraft point velocity + rail velocity (as MountedMissile.cs:163 hands its rail vector to the spawn)
            m.Vel = (a.rb != null ? a.rb.GetPointVelocity(p) : Vector3.zero) - a.transform.forward * s.RailExitSpeed;
            body.SetParent(null, true);
            m.Pos = p.ToGlobalPosition();
            // FP-01: one Info line per module at the handover (root-local lip point and |Vel|); a far point or speed is visible in any log
            Vector3 rl = a.transform.InverseTransformPoint(p);
            HC77Log.Info($"{owner.DisplayName}: Rapid Dragon {m.MountKey} rank {m.Rank}: handover at root-local ({rl.x:0.00}, {rl.y:0.00}, {rl.z:0.00}) m, |Vel| {m.Vel.magnitude:0.0} m/s");
            ReleaseToken(m);
            var tpl = CanopyTemplate();
            if (tpl != null)
            {
                // FP-01: parented under the module body (was the scene root), so the canopy goes with the module and is found under it
                m.Canopy = UnityEngine.Object.Instantiate(tpl, p, body.rotation, body);
                m.Canopy.name = "RapidDragon_Canopy";
                m.Canopy.SetActive(true);
                m.Bag = m.Canopy.transform.Find(CanopyBagChild);
                m.CanopyBody = m.Canopy.transform.Find(CanopyBodyChild);
                m.Risers = m.Canopy.transform.Find(CanopyRisersChild);
                if (m.Bag == null || m.CanopyBody == null || m.Risers == null)
                    HC77Log.WarnOnce("rd:canopy-children", $"Rapid Dragon: canopy template children {CanopyBagChild} {(m.Bag != null)}, " +
                        $"{CanopyBodyChild} {(m.CanopyBody != null)}, {CanopyRisersChild} {(m.Risers != null)}; missing parts are not animated (S2-86).");
                if (m.Bag != null) m.Bag.gameObject.SetActive(true);
                if (m.CanopyBody != null) m.CanopyBody.gameObject.SetActive(false);
                if (m.Risers != null) m.Risers.gameObject.SetActive(false);
            }
        }

        GameObject CanopyTemplate()
        {
            if (templateSearched) return canopyTemplate;
            templateSearched = true;
            foreach (var t in Aircraft.transform.GetComponentsInChildren<Transform>(true))
                if (t.name == CanopyTemplateName) { canopyTemplate = t.gameObject; break; }
            if (canopyTemplate == null) HC77Log.WarnOnce("rd:canopy", "Rapid Dragon: " + CanopyTemplateName + " not found under the aircraft root; pallets fall without a visible canopy (drag model unchanged)");
            return canopyTemplate;
        }

        void Release(Module m, HC77RapidDragonSettings s, int k)
        {
            var round = m.Rounds[k];
            if (round == null) return;
            var a = Aircraft;
            var info = round.info;
            var body = m.Body != null ? m.Body.transform : round.transform;
            Vector3 pos = round.transform.position;                               // pallet pose x cell offset
            Quaternion rot = body.rotation;                                       // pallet attitude
            Vector3 vel = HC77RapidDragonLogic.SpawnVelocity(s, m.Vel, -body.up);
            Unit target = k < m.Targets.Count ? m.Targets[k] : null;
            if (target != null && target.disabled) target = null;
            if (a.IsServer && info != null && info.weaponPrefab != null && NetworkSceneSingleton<Spawner>.i != null)
                NetworkSceneSingleton<Spawner>.i.SpawnMissile(info.weaponPrefab, pos, rot, vel, target, a);   // Spawner.cs:586, server only as :161
            round.gameObject.SetActive(false);                                    // MountedMissile.cs:165
            if (info != null && a.NetworkHQ != null && a.IsServer)
                a.NetworkHQ.missionStatsTracker.MunitionCost(a, info.costPerRound);   // MountedMissile.cs:166-169
        }

        void ReleaseToken(Module m)
        {
            if (m.Token == null) return;
            try { owner.RampPose?.ReleasePose(m.Token); owner.Doors?.ReleaseKeepOpen(m.Token); }
            finally { m.Token = null; }
        }

        void Remove(Module m, bool restore)
        {
            ReleaseToken(m);
            if (m.Canopy != null) UnityEngine.Object.Destroy(m.Canopy);
            RestoreMoved(m, restore);
            if (m.Body != null) UnityEngine.Object.Destroy(m.Body);
            m.Canopy = null; m.Body = null;
            foreach (var r in m.Rounds) registered.Remove(r);
        }

        void AbortAll(bool teardown)
        {
            foreach (var m in modules)
            {
                if (teardown)
                {
                    m.State.State = HC77RdState.Done;
                    m.Token = null; if (m.Canopy != null) UnityEngine.Object.Destroy(m.Canopy); if (m.Body != null && m.Body.transform.parent == null) UnityEngine.Object.Destroy(m.Body);   // aircraft going: flown bodies only
                }
                else Finish(m, HC77RapidDragonLogic.Stop(m.State));   // in the hold: restored (S2-60); past the lip: the rest lost
            }
            modules.Clear();
            registered.Clear();
        }

        protected internal override void OnModeChanged(HC77SimMode previous, HC77SimMode current)
        {
            if (current != HC77SimMode.Local && modules.Count > 0) AbortAll(false);
        }

        protected override void RestoreNative() => AbortAll(false);

        protected override void ReleaseOnTeardown() => AbortAll(true);
    }

    /// <summary>#9 MountedMissile.Fire(Unit, Unit, Vector3, WeaponStation, GlobalPosition) MountedMissile.cs:74 (public override, void):
    /// register a fired pallet round with its module (target captured at the press).</summary>
    [HarmonyPatch(typeof(MountedMissile), nameof(MountedMissile.Fire), new[] { typeof(Unit), typeof(Unit), typeof(Vector3), typeof(WeaponStation), typeof(GlobalPosition) })]
    static class HC77Patch_P09_MountedMissileFire
    {
        static bool Prepare() { HC77B1Switches.EnsureInitialized(); return true; }

        static void Postfix(MountedMissile __instance, Unit owner, Unit target, WeaponStation weaponStation)
        {
            try
            {
                if (HC77RapidDragon.Fired == null || !HC77RapidDragon.Fired(__instance)) return;
                if (!HC77RapidDragon.ShouldIntercept(__instance, owner, out var rd, out string key)) return;
                var hp = HC77RapidDragon.WeaponHardpoint != null ? HC77RapidDragon.WeaponHardpoint(__instance) : null;
                if (hp != null && hp.part != null && hp.part.IsDetached()) return;    // native skips RailLaunch too (MountedMissile.cs:125)
                rd.RegisterRound(__instance, key, target, weaponStation);
            }
            catch (Exception e) { HC77Log.WarnOnce("p09", "MountedMissile.Fire postfix failed: " + e); }
        }
    }

    /// <summary>#10 MountedMissile.RailLaunch(Unit, Unit) MountedMissile.cs:136 (private async UniTask): skipped for Rapid Dragon
    /// pallet rounds (no native slide, no native spawn; the module mover owns them, S2-22 one mechanism).</summary>
    [HarmonyPatch(typeof(MountedMissile), "RailLaunch", new[] { typeof(Unit), typeof(Unit) })]
    static class HC77Patch_P10_RailLaunch
    {
        static bool Prefix(MountedMissile __instance, Unit owner, ref UniTask __result, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            try
            {
                if (!HC77RapidDragon.ShouldIntercept(__instance, owner, out _, out _)) return true;
                __result = default;                                               // completed UniTask: Fire's .Forget() is a no-op
                return false;
            }
            catch (Exception e) { HC77Log.WarnOnce("p10", "MountedMissile.RailLaunch prefix failed; native rail launch runs: " + e); return true; }
        }
    }
}
