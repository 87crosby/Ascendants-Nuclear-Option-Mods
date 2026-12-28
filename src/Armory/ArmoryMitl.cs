using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace ArmoryRuntime
{
    // Man-in-the-Loop (MITL) guidance & EO/TV nose-camera controller for AGM-305 Lodestar (LMUR).
    // Supports three mid-flight retargeting methods:
    //   1. HUD / Target-List retarget hotkey (default LeftShift+T)
    //   2. Tactical Map right-click (when Lodestar selected on map or holding LeftShift + RMB)
    //   3. Live EO/TV nose camera (default Backslash) with zoom, gimbal slew (Arrow keys),
    //      manual point steering, and crosshair target lock (Enter).
    public sealed class ArmoryMitl : MonoBehaviour
    {
        internal enum MitlMode
        {
            AutoTrack,
            ManualSlew,
            PointLock,
            MapWaypoint,
        }

        internal sealed class Channel
        {
            internal Missile Missile;
            internal OpticalSeeker Seeker;
            internal ArmoryFlightSystem.FlightState Flight;
            internal MitlMode Mode = MitlMode.AutoTrack;
            internal float YawOffset;      // Gimbal yaw relative to missile nose (deg)
            internal float PitchOffset;    // Gimbal pitch relative to missile nose (deg)
            internal GlobalPosition ManualPoint;
            internal bool HasManualPoint;
            internal bool Impacted;
            internal float ImpactTime;
            internal string LastTargetName = "UNASSIGNED";
            internal int RetargetCount;
        }

        internal static ArmoryMitl Instance { get; private set; }
        static ManualLogSource log;
        static System.Reflection.FieldInfo insideInputField;

        static ConfigEntry<KeyboardShortcut> cfgCameraCycle;
        static ConfigEntry<KeyboardShortcut> cfgChannelNext;
        static ConfigEntry<KeyboardShortcut> cfgRetargetHud;
        static ConfigEntry<bool> cfgAutoOpenPip;

        readonly List<Channel> channels = new List<Channel>();
        int activeIndex = -1;
        int viewMode; // 0 = Off, 1 = Compact PiP, 2 = Expanded MITL
        int zoomIndex; // 0 = 1x (42 deg), 1 = 3x (15 deg), 2 = 8x (5.5 deg)
        static readonly float[] ZoomFovs = { 42f, 15f, 5.5f };
        static readonly string[] ZoomLabels = { "1X WIDE", "3X MED", "8X NARROW" };

        Camera eoCamera;
        RenderTexture eoRt;
        float nextRenderTime;
        string statusBanner = "";
        float statusUntil;

        Texture2D solidTex;
        GUIStyle headerStyle;
        GUIStyle monoStyle;
        GUIStyle bannerStyle;

        internal static void Install(GameObject host, ConfigFile config, Harmony harmony, ManualLogSource logger)
        {
            log = logger;
            cfgCameraCycle = config.Bind("LMUR_MITL", "CameraToggle", new KeyboardShortcut(KeyCode.Backslash),
                "Cycle AGM-305 Lodestar EO/TV nose camera: PiP -> Expanded -> Off.");
            cfgChannelNext = config.Bind("LMUR_MITL", "NextMissile", new KeyboardShortcut(KeyCode.RightBracket),
                "Cycle active AGM-305 Lodestar datalink channel when multiple missiles are in flight.");
            cfgRetargetHud = config.Bind("LMUR_MITL", "RetargetFromHUD", new KeyboardShortcut(KeyCode.T, KeyCode.LeftShift),
                "Retarget the active AGM-305 Lodestar mid-flight to your currently selected HUD/Map target.");
            cfgAutoOpenPip = config.Bind("LMUR_MITL", "AutoOpenPiPOnLaunch", true,
                "Automatically open the compact EO/TV corner feed when you launch an AGM-305 Lodestar.");

            Instance = host.AddComponent<ArmoryMitl>();
            var ifc = AccessTools.TypeByName("InputFieldChecker");
            insideInputField = ifc == null ? null : AccessTools.Field(ifc, "InsideInputField");

            // Hook DynamicMap.MapControls for right-click tactical map mid-flight retargeting
            var mapControls = AccessTools.Method(typeof(DynamicMap), "MapControls");
            if (mapControls != null)
                harmony.Patch(mapControls, postfix: new HarmonyMethod(typeof(ArmoryMitl), nameof(AfterMapControls)));
        }

        internal static void RegisterLaunch(Missile m, OpticalSeeker seeker, ArmoryFlightSystem.FlightState flight)
        {
            if (!Instance || !m || !seeker) return;
            // Only bind MITL UI channels to the local player's own aircraft missiles
            if (!GameManager.GetLocalAircraft(out var localAc) || !localAc || m.owner != localAc) return;

            Instance.channels.RemoveAll(c => c.Missile == m);
            var initialTarget = ArmoryFlightSystem.GetTarget(m);
            var ch = new Channel
            {
                Missile = m,
                Seeker = seeker,
                Flight = flight,
                LastTargetName = initialTarget ? initialTarget.unitName : "LOAL SEARCH",
            };
            Instance.channels.Add(ch);
            Instance.activeIndex = Instance.channels.Count - 1;
            if (cfgAutoOpenPip != null && cfgAutoOpenPip.Value && Instance.viewMode == 0)
                Instance.viewMode = 1;
            Instance.Banner($"{ShortTag(m)} CH{Instance.channels.Count} DATALINK ACTIVE -> {ch.LastTargetName}", 3.5f);
        }

        static string ShortTag(Missile m) =>
            m && m.definition && !string.IsNullOrEmpty(m.definition.code) ? m.definition.code : "MITL";

        internal static void NotifyTargetLost(Missile m)
        {
            if (!Instance) return;
            var ch = Instance.FindChannel(m);
            if (ch == null) return;
            ch.LastTargetName = "TARGET DESTROYED";
            Instance.Banner($"{ShortTag(m)} TARGET DESTROYED — RETARGET [Shift+T / Map / Enter] OR AUTO-SEARCH", 4.5f);
        }

        internal static bool TryGetGuidanceOverride(Missile m, OpticalSeeker seeker, out GlobalPosition aim, out Vector3 vel, out string phase)
        {
            aim = default;
            vel = Vector3.zero;
            phase = "";
            if (!Instance) return false;
            var ch = Instance.FindChannel(m);
            if (ch == null || ch.Impacted) return false;

            if (ch.Mode == MitlMode.ManualSlew || ch.Mode == MitlMode.PointLock)
            {
                if (!ch.HasManualPoint) return false;
                aim = ch.ManualPoint;
                vel = Vector3.zero;
                // Maintain mild terrain clearance while far from manual point, then dive straight in
                Vector3 delta = aim - m.GlobalPosition();
                float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
                if (ch.Mode == MitlMode.PointLock && flatDist > 1200f)
                {
                    float groundY = ArmoryFlightSystem.SampleGroundHeight(m.GlobalPosition() + new Vector3(delta.x, 0f, delta.z).normalized * Mathf.Min(650f, flatDist), aim.y);
                    aim.y = Mathf.Max(aim.y + Mathf.Min(260f, flatDist * 0.08f), groundY + 120f);
                }
                phase = ch.Mode == MitlMode.ManualSlew ? "mitl-manual" : "mitl-point";
                return true;
            }
            if (ch.Mode == MitlMode.MapWaypoint && ch.HasManualPoint)
            {
                Vector3 delta = ch.ManualPoint - m.GlobalPosition();
                float flatDist = new Vector3(delta.x, 0f, delta.z).magnitude;
                if (flatDist < 2200f)
                {
                    var found = ArmoryFlightSystem.FindNearestHostile(m, ch.ManualPoint, 2200f);
                    if (found != null)
                    {
                        ch.Mode = MitlMode.AutoTrack;
                        ch.LastTargetName = found.unitName;
                        ch.RetargetCount++;
                        ArmoryFlightSystem.ApplyRetarget(m, seeker, found, "waypoint-acquire");
                        Instance.Banner($"LMUR AUTO-LOCKED {found.unitName}", 3.5f);
                        return false;
                    }
                }
                Vector3 fwd = flatDist > 1f ? new Vector3(delta.x / flatDist, 0f, delta.z / flatDist) : m.transform.forward;
                float look = Mathf.Min(flatDist, Mathf.Clamp(m.speed * 3f, 250f, 1000f));
                aim = m.GlobalPosition() + fwd * look;
                float groundY = ArmoryFlightSystem.SampleGroundHeight(aim, ch.ManualPoint.y);
                aim.y = Mathf.Max(ch.ManualPoint.y + (flatDist > 900f ? 260f : 0f), groundY + (flatDist > 900f ? 140f : 0f));
                phase = "mitl-waypoint";
                return true;
            }
            return false;
        }

        // ---- Public programmatic / QA API ----
        public static int ActiveCount => Instance ? Instance.channels.Count(c => !c.Impacted && c.Missile && !c.Missile.disabled) : 0;
        public static RenderTexture ActiveEoTexture => Instance ? Instance.eoRt : null;
        public static void SetViewMode(int mode) { if (Instance) Instance.viewMode = Mathf.Clamp(mode, 0, 2); }
        public static bool RetargetActive(Unit newTarget, string source = "api")
        {
            if (!Instance || !newTarget || newTarget.disabled) return false;
            var ch = Instance.GetActiveChannel();
            if (ch == null || ch.Impacted || !ch.Missile || ch.Missile.disabled) return false;
            ch.Mode = MitlMode.AutoTrack;
            ch.YawOffset = 0f;
            ch.PitchOffset = 0f;
            ch.HasManualPoint = false;
            ch.LastTargetName = newTarget.unitName;
            ch.RetargetCount++;
            bool ok = ArmoryFlightSystem.ApplyRetarget(ch.Missile, ch.Seeker, newTarget, source);
            if (ok) Instance.Banner($"LMUR RETARGETED ({source.ToUpperInvariant()}) -> {newTarget.unitName}", 3.5f);
            return ok;
        }

        public static bool CommandManualPoint(GlobalPosition point, bool asWaypoint = false)
        {
            if (!Instance) return false;
            var ch = Instance.GetActiveChannel();
            if (ch == null || ch.Impacted || !ch.Missile || ch.Missile.disabled) return false;
            ch.ManualPoint = point;
            ch.HasManualPoint = true;
            ch.Mode = asWaypoint ? MitlMode.MapWaypoint : MitlMode.PointLock;
            ch.LastTargetName = asWaypoint ? "MAP WAYPOINT" : "MANUAL POINT";
            ch.RetargetCount++;
            ArmoryFlightSystem.ApplyWaypoint(ch.Missile, ch.Seeker, point);
            Instance.Banner(asWaypoint ? "LMUR MAP WAYPOINT SET" : "LMUR MANUAL POINT LOCKED", 3.0f);
            return true;
        }

        public static string Snapshot()
        {
            if (!Instance) return "{\"active\":0}";
            var ch = Instance.GetActiveChannel();
            if (ch == null) return "{\"active\":0,\"viewMode\":" + Instance.viewMode + "}";
            return "{" + string.Format(CultureInfo.InvariantCulture,
                "\"active\":{0},\"viewMode\":{1},\"mode\":\"{2}\",\"target\":\"{3}\",\"retargetCount\":{4},\"impacted\":{5},\"hasCamera\":{6}",
                ActiveCount, Instance.viewMode, ch.Mode, (ch.LastTargetName ?? "").Replace("\"", "'"),
                ch.RetargetCount, ch.Impacted ? "true" : "false", Instance.eoCamera != null ? "true" : "false") + "}";
        }

        // ---- Harmony postfix on DynamicMap.MapControls ----
        static void AfterMapControls(DynamicMap __instance)
        {
            if (!Instance || ActiveCount <= 0) return;
            if (!DynamicMap.mapMaximized || !Input.GetMouseButtonDown(1)) return;
            if (!__instance.IsCursorInMapRectangle()) return;

            var ch = Instance.GetActiveChannel();
            if (ch == null || ch.Impacted || !ch.Missile || ch.Missile.disabled) return;

            // Trigger if player selected our Lodestar on the map OR holds LeftShift while right-clicking
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool missileSelected = __instance.selectedIcons != null && __instance.selectedIcons.Any(ic => ic is UnitMapIcon ui && ui.unit == ch.Missile);
            if (!shift && !missileSelected) return;

            if (!__instance.TryGetCursorCoordinates(out GlobalPosition clickPos)) return;
            var nearHostile = ArmoryFlightSystem.FindNearestHostile(ch.Missile, clickPos, 950f);
            if (nearHostile != null)
                RetargetActive(nearHostile, "map");
            else
                CommandManualPoint(clickPos, asWaypoint: true);
        }

        Channel FindChannel(Missile m)
        {
            for (int i = 0; i < channels.Count; i++)
                if (channels[i].Missile == m) return channels[i];
            return null;
        }

        Channel GetActiveChannel()
        {
            if (channels.Count == 0) { activeIndex = -1; return null; }
            if (activeIndex < 0 || activeIndex >= channels.Count) activeIndex = channels.Count - 1;
            return channels[activeIndex];
        }

        void Banner(string msg, float seconds)
        {
            statusBanner = msg;
            statusUntil = Time.unscaledTime + seconds;
        }

        void Update()
        {
            // Prune dead / expired channels (keep impacted channel visible 1.8 s for realistic signal-loss cue)
            for (int i = channels.Count - 1; i >= 0; i--)
            {
                var c = channels[i];
                bool dead = !c.Missile || c.Missile.disabled;
                if (dead && !c.Impacted)
                {
                    c.Impacted = true;
                    c.ImpactTime = Time.unscaledTime;
                    if (i == activeIndex) Banner("LMUR SIGNAL LOST // IMPACT", 2.0f);
                }
                if (c.Impacted && Time.unscaledTime - c.ImpactTime > 1.8f)
                {
                    channels.RemoveAt(i);
                    if (activeIndex >= channels.Count) activeIndex = channels.Count - 1;
                }
            }

            if (channels.Count == 0)
            {
                if (viewMode != 0) viewMode = 0;
                ReleaseCamera();
                return;
            }

            // Keyboard inputs (skipped while typing in chat/search fields)
            if (insideInputField != null && insideInputField.GetValue(null) is bool typing && typing) return;

            if (cfgCameraCycle != null && cfgCameraCycle.Value.IsDown())
                viewMode = (viewMode + 1) % 3;

            if (cfgChannelNext != null && cfgChannelNext.Value.IsDown() && channels.Count > 1)
            {
                activeIndex = (activeIndex + 1) % channels.Count;
                var next = GetActiveChannel();
                Banner($"LMUR CH{activeIndex + 1}/{channels.Count} -> {next?.LastTargetName}", 2.5f);
            }

            if (cfgRetargetHud != null && cfgRetargetHud.Value.IsDown())
                TryRetargetFromHud();

            var ch = GetActiveChannel();
            if (ch == null || ch.Impacted || !ch.Missile) return;

            // Update EO nose camera & MITL steering when camera feed is open
            if (viewMode > 0)
            {
                if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus) || Input.GetKeyDown(KeyCode.PageUp))
                    zoomIndex = Mathf.Min(ZoomFovs.Length - 1, zoomIndex + 1);
                if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus) || Input.GetKeyDown(KeyCode.PageDown))
                    zoomIndex = Mathf.Max(0, zoomIndex - 1);

                // Arrow-key gimbal slew -> enters MITL MANUAL steering directly toward crosshair point!
                float slewRate = (zoomIndex == 2 ? 9f : zoomIndex == 1 ? 18f : 32f) * Time.unscaledDeltaTime;
                float dx = (Input.GetKey(KeyCode.RightArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f);
                float dy = (Input.GetKey(KeyCode.UpArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.DownArrow) ? 1f : 0f);
                if (Mathf.Abs(dx) > 0.01f || Mathf.Abs(dy) > 0.01f)
                {
                    ch.YawOffset = Mathf.Clamp(ch.YawOffset + dx * slewRate, -48f, 48f);
                    ch.PitchOffset = Mathf.Clamp(ch.PitchOffset + dy * slewRate, -55f, 30f);
                    ch.Mode = MitlMode.ManualSlew;
                    ch.LastTargetName = "MITL MANUAL STEER";
                }

                // Re-center to AutoTrack
                if ((viewMode == 2 && Input.GetKeyDown(KeyCode.R)) ||
                    (Input.GetKey(KeyCode.LeftShift) && Input.GetKeyDown(KeyCode.R)))
                {
                    ch.YawOffset = 0f;
                    ch.PitchOffset = 0f;
                    ch.Mode = MitlMode.AutoTrack;
                    ch.HasManualPoint = false;
                    var curTgt = ArmoryFlightSystem.GetTarget(ch.Missile);
                    ch.LastTargetName = curTgt ? curTgt.unitName : "LOAL SEARCH";
                    Banner("LMUR AUTO-TRACK RESUMED", 2.0f);
                }

                UpdateEoCamera(ch);

                // Crosshair target lock / ground point lock on Enter
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                    LockUnderCrosshair(ch);
            }
        }

        void TryRetargetFromHud()
        {
            var ch = GetActiveChannel();
            if (ch == null || ch.Impacted || !ch.Missile) return;
            var hud = SceneSingleton<CombatHUD>.i;
            if (!hud) return;
            var targets = hud.GetTargetList();
            if (targets == null || targets.Count == 0)
            {
                Banner("NO HUD TARGET SELECTED FOR LMUR RETARGET", 2.5f);
                return;
            }
            // Prefer the most recently selected hostile that isn't already locked; fallback to last hostile in list
            var curTarget = ArmoryFlightSystem.GetTarget(ch.Missile);
            Unit pick = null;
            for (int i = targets.Count - 1; i >= 0; i--)
            {
                var u = targets[i];
                if (!u || u.disabled || u == ch.Missile) continue;
                if (ch.Missile.NetworkHQ != null && u.NetworkHQ == ch.Missile.NetworkHQ) continue;
                if (u != curTarget) { pick = u; break; }
                if (pick == null) pick = u;
            }
            if (pick != null)
                RetargetActive(pick, "hud");
            else
                Banner("NO VALID HOSTILE IN HUD TARGET LIST", 2.5f);
        }

        void UpdateEoCamera(Channel ch)
        {
            EnsureCamera();
            if (!eoCamera || !ch.Missile) return;

            Transform mt = ch.Missile.transform;
            eoCamera.transform.position = mt.position + mt.forward * 1.15f;

            // Point camera at locked target when in AutoTrack; apply pilot gimbal offsets in ManualSlew
            var lockedTarget = ArmoryFlightSystem.GetTarget(ch.Missile);
            if (ch.Mode == MitlMode.AutoTrack && lockedTarget && !lockedTarget.disabled)
            {
                Vector3 toTarget = lockedTarget.transform.position - eoCamera.transform.position;
                if (toTarget.sqrMagnitude > 4f)
                    eoCamera.transform.rotation = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
                else
                    eoCamera.transform.rotation = mt.rotation;
            }
            else if (ch.Mode == MitlMode.PointLock && ch.HasManualPoint)
            {
                Vector3 toPt = ch.ManualPoint.ToLocalPosition() - eoCamera.transform.position;
                if (toPt.sqrMagnitude > 4f)
                    eoCamera.transform.rotation = Quaternion.LookRotation(toPt.normalized, Vector3.up);
                else
                    eoCamera.transform.rotation = mt.rotation;
            }
            else
            {
                Quaternion baseRot = Quaternion.LookRotation(mt.forward, Vector3.up);
                eoCamera.transform.rotation = baseRot * Quaternion.Euler(-ch.PitchOffset, ch.YawOffset, 0f);
            }

            eoCamera.fieldOfView = ZoomFovs[zoomIndex];

            // Compute live crosshair impact point in ManualSlew so the missile steers smoothly to the crosshair
            if (ch.Mode == MitlMode.ManualSlew)
            {
                Vector3 origin = eoCamera.transform.position;
                Vector3 dir = eoCamera.transform.forward;
                if (Physics.Raycast(origin + dir * 2.5f, dir, out RaycastHit hit, 25000f, ~0, QueryTriggerInteraction.Ignore))
                {
                    ch.ManualPoint = hit.point.ToGlobalPosition();
                    ch.HasManualPoint = true;
                }
                else
                {
                    ch.ManualPoint = (origin + dir * 3500f).ToGlobalPosition();
                    ch.HasManualPoint = true;
                }
            }

            // Render at authentic 20 Hz datalink frame rate to keep GPU overhead minimal
            if (Time.unscaledTime >= nextRenderTime)
            {
                nextRenderTime = Time.unscaledTime + 0.05f;
                eoCamera.Render();
            }
        }

        void LockUnderCrosshair(Channel ch)
        {
            if (!eoCamera || !ch.Missile) return;
            Vector3 camPos = eoCamera.transform.position;
            Vector3 camFwd = eoCamera.transform.forward;

            // Search for closest hostile unit within 10 deg of EO crosshair center
            Unit best = null;
            float bestAngle = 10f;
            int count = Math.Min(UnitRegistry.allUnits.Count, 4096);
            for (int i = 0; i < count; i++)
            {
                var u = UnitRegistry.allUnits[i];
                if (!u || u.disabled || u == ch.Missile || u is Missile) continue;
                if (ch.Missile.NetworkHQ != null && u.NetworkHQ == ch.Missile.NetworkHQ) continue;
                if (u.NetworkHQ == null) continue;
                Vector3 d = u.transform.position - camPos;
                float dist = d.magnitude;
                if (dist < 25f || dist > 22000f) continue;
                float ang = Vector3.Angle(camFwd, d);
                if (ang < bestAngle)
                {
                    bestAngle = ang;
                    best = u;
                }
            }

            if (best != null)
            {
                RetargetActive(best, "eo-cam");
                return;
            }

            // No enemy unit under crosshair -> lock exact terrain/building point under crosshair!
            if (Physics.Raycast(camPos + camFwd * 2.5f, camFwd, out RaycastHit hit, 25000f, ~0, QueryTriggerInteraction.Ignore))
                CommandManualPoint(hit.point.ToGlobalPosition(), asWaypoint: false);
        }

        void EnsureCamera()
        {
            if (eoCamera && eoRt) return;
            var go = new GameObject("Armory_LMUR_EOCamera");
            DontDestroyOnLoad(go);
            eoCamera = go.AddComponent<Camera>();
            eoCamera.enabled = false; // Manual 20 Hz Render() — zero interference with CameraStateManager
            eoCamera.nearClipPlane = 0.8f;
            eoCamera.farClipPlane = 35000f;
            eoCamera.depth = -20f;
            var main = Camera.main;
            if (main) eoCamera.cullingMask = main.cullingMask;
            eoRt = new RenderTexture(512, 384, 16, RenderTextureFormat.ARGB32) { name = "Armory_LMUR_EO" };
            eoRt.Create();
            eoCamera.targetTexture = eoRt;
        }

        void ReleaseCamera()
        {
            if (eoCamera)
            {
                eoCamera.targetTexture = null;
                Destroy(eoCamera.gameObject);
                eoCamera = null;
            }
            if (eoRt)
            {
                eoRt.Release();
                Destroy(eoRt);
                eoRt = null;
            }
        }

        void EnsureGui()
        {
            if (!solidTex)
            {
                solidTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                solidTex.SetPixel(0, 0, Color.white);
                solidTex.Apply();
            }
            if (headerStyle == null)
            {
                headerStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold };
                headerStyle.normal.textColor = new Color(0.68f, 1f, 0.72f, 1f);
                monoStyle = new GUIStyle(GUI.skin.label) { fontSize = 11 };
                monoStyle.normal.textColor = new Color(0.74f, 0.98f, 0.76f, 0.95f);
                bannerStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                bannerStyle.normal.textColor = new Color(1f, 0.88f, 0.42f, 1f);
            }
        }

        void DrawRect(Rect r, Color c)
        {
            var prev = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, solidTex);
            GUI.color = prev;
        }

        void OnGUI()
        {
            if (channels.Count == 0 && Time.unscaledTime > statusUntil) return;
            EnsureGui();

            // Status notification banner (always shown briefly on launch / retarget / target destroyed)
            if (Time.unscaledTime <= statusUntil && !string.IsNullOrEmpty(statusBanner))
            {
                var br = new Rect(Screen.width * 0.5f - 290f, 52f, 580f, 28f);
                DrawRect(br, new Color(0.05f, 0.09f, 0.08f, 0.78f));
                GUI.Label(br, statusBanner, bannerStyle);
            }

            var ch = GetActiveChannel();
            if (ch == null) return;

            // Compact unobtrusive datalink indicator when EO camera is closed
            if (viewMode == 0)
            {
                var sr = new Rect(Screen.width - 300f, Screen.height - 56f, 286f, 42f);
                DrawRect(sr, new Color(0.05f, 0.10f, 0.08f, 0.80f));
                GUI.Label(new Rect(sr.x + 8f, sr.y + 4f, sr.width - 16f, 18f),
                    $"LMUR CH{activeIndex + 1}/{channels.Count}: {ch.LastTargetName}", headerStyle);
                GUI.Label(new Rect(sr.x + 8f, sr.y + 21f, sr.width - 16f, 18f),
                    "[\\] EO Cam   [Shift+T] HUD Lock   [Shift+RMB Map]", monoStyle);
                return;
            }

            // EO/TV Nose Camera Window (PiP in bottom-right OR Expanded center)
            float w = viewMode == 2 ? Mathf.Min(768f, Screen.width * 0.62f) : 384f;
            float h = w * 0.75f;
            float x = viewMode == 2 ? (Screen.width - w) * 0.5f : Screen.width - w - 16f;
            float y = viewMode == 2 ? (Screen.height - h) * 0.5f : Screen.height - h - 16f;
            var frame = new Rect(x, y, w, h);

            DrawRect(new Rect(x - 3f, y - 24f, w + 6f, h + 46f), new Color(0.04f, 0.07f, 0.06f, 0.88f));
            DrawRect(new Rect(x - 1f, y - 1f, w + 2f, h + 2f), new Color(0.32f, 0.78f, 0.42f, 0.65f));

            if (ch.Impacted || !ch.Missile)
            {
                DrawRect(frame, new Color(0.06f, 0.08f, 0.07f, 1f));
                GUI.Label(frame, "SIGNAL LOST // IMPACT", bannerStyle);
            }
            else if (eoRt)
            {
                // Crisp slightly phosphor-tinted EO/TV video feed
                var prev = GUI.color;
                GUI.color = new Color(0.84f, 1.0f, 0.88f, 1f);
                GUI.DrawTexture(frame, eoRt, ScaleMode.StretchToFill, false);
                GUI.color = prev;
            }

            // Crosshair reticle
            float cx = x + w * 0.5f, cy = y + h * 0.5f;
            Color ret = ch.Mode == MitlMode.ManualSlew ? new Color(1f, 0.82f, 0.25f, 0.92f) : new Color(0.45f, 1f, 0.55f, 0.90f);
            DrawRect(new Rect(cx - 22f, cy - 1f, 14f, 2f), ret);
            DrawRect(new Rect(cx + 8f, cy - 1f, 14f, 2f), ret);
            DrawRect(new Rect(cx - 1f, cy - 22f, 2f, 14f), ret);
            DrawRect(new Rect(cx - 1f, cy + 8f, 2f, 14f), ret);

            // Project locked target designation box onto EO camera viewport
            var hudTarget = ch.Impacted ? null : ArmoryFlightSystem.GetTarget(ch.Missile);
            if (hudTarget && !hudTarget.disabled && eoCamera)
            {
                Vector3 vp = eoCamera.WorldToViewportPoint(hudTarget.transform.position);
                if (vp.z > 0f && vp.x >= 0.02f && vp.x <= 0.98f && vp.y >= 0.02f && vp.y <= 0.98f)
                {
                    float tx = x + vp.x * w;
                    float ty = y + (1f - vp.y) * h;
                    Color boxCol = new Color(1f, 0.35f, 0.25f, 0.92f);
                    DrawRect(new Rect(tx - 12f, ty - 12f, 24f, 2f), boxCol);
                    DrawRect(new Rect(tx - 12f, ty + 10f, 24f, 2f), boxCol);
                    DrawRect(new Rect(tx - 12f, ty - 12f, 2f, 24f), boxCol);
                    DrawRect(new Rect(tx + 10f, ty - 12f, 2f, 24f), boxCol);
                }
            }

            // Telemetry header & footer
            string distStr = "---";
            string etaStr = "--";
            string altStr = "---";
            string spdStr = "---";
            if (!ch.Impacted && ch.Missile)
            {
                altStr = Mathf.RoundToInt(ch.Missile.GlobalPosition().y) + "m";
                spdStr = Mathf.RoundToInt(ch.Missile.speed) + "m/s";
                GlobalPosition dest = ch.HasManualPoint
                    ? ch.ManualPoint
                    : (hudTarget ? hudTarget.GlobalPosition() : ch.Missile.GlobalPosition());
                float d = (dest - ch.Missile.GlobalPosition()).magnitude;
                distStr = (d / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + "km";
                if (ch.Missile.speed > 10f) etaStr = Mathf.RoundToInt(d / ch.Missile.speed) + "s";
            }
            string modeTag = ch.Mode == MitlMode.ManualSlew ? "MITL-MAN" :
                             ch.Mode == MitlMode.PointLock ? "PT-LOCK" :
                             ch.Mode == MitlMode.MapWaypoint ? "MAP-WPT" : "AUTO-EO";

            GUI.Label(new Rect(x + 4f, y - 22f, w - 8f, 20f),
                $"AGM-305 LMUR  CH{activeIndex + 1}/{channels.Count}  [{modeTag}]  {ZoomLabels[zoomIndex]}   RNG {distStr}  ETA {etaStr}", headerStyle);
            GUI.Label(new Rect(x + 6f, y + 4f, w - 12f, 18f),
                $"TGT: {ch.LastTargetName}   ALT {altStr}   SPD {spdStr}", monoStyle);
            GUI.Label(new Rect(x + 4f, y + h + 2f, w - 8f, 18f),
                "[\\] Size/Off  [Arrows] Slew  [Enter] Lock  [+/-] Zoom  [Shift+T] HUD  [Shift+R] Auto  []] Ch", monoStyle);
        }

        void OnDestroy()
        {
            ReleaseCamera();
            if (solidTex) Destroy(solidTex);
            if (Instance == this) Instance = null;
        }
    }
}
