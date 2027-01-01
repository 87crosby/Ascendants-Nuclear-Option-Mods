// J20Cockpit: drivers of the J-20 cockpit art (single-seat donor adaptation): the 3 standby dials (ASI, ADI, ALT) and the owned
// pages on the upfront (UFD) and right (RWD) displays. Patterns: MiG-31BM MIG31AnalogInstruments.cs (needles, ADI card) and the Tu-160
// 0.6.0 Screens (TU160Screens.cs / TU160ScreenPages.cs), all read-only references; skill cockpit-displays.md.
//
// Display and dial rows live under Aircraft.cockpit. Explicit side mapping for engines uses the staged transforms. Names come from
// J20CockpitData.cs:
//   * page rows UfdPage_Cockpit / RwdPage_Cockpit: MeshFilter + MeshRenderer, a flat quad with uv 0..1 over the page. The face frame
//     (centre, right = +u, up = +v) and its size are measured from the bundle mesh and must match the art within 1 mm;
//   * dial pivots: the frame marker GameObject (goName, e.g. J20_J20_Analog_SBY_ASI_NeedlePivot), else the parent of the moving row;
//     local Z points into the panel; rest pose captured at bind (baseRot). Needle: localRotation = baseRot x Euler(0, 0, angle - rest).
//     ADI: roll on the pivot, pitch by rebuilding an owned copy of the moving row's mesh (J20AdiCard; the bundle mesh is never edited).
// Reuse the two authored page faces verbatim. Each gets its own opaque full-face
// texture on a clone of the instrument material. The game's center screen, maps,
// atlas and other aircraft are untouched. Page updates are staggered at 10 Hz
// per face with an immediate two-page refresh on visibility changes or ejection.
// The previous grid is retained as a value/caution change key, never as graphics.
// Switches: [Features] CockpitInstruments (default on), [Screens] Material / Emission / UfdPage / RwdPage, [Debug] LogInstruments.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace J20Runtime
{
    internal static class J20CockpitConfig
    {
        internal static ConfigEntry<bool> Switch, LogInstruments;
        internal static ConfigEntry<string> MaterialMode, UfdPage, RwdPage;
        internal static ConfigEntry<float> Emission, Lettering;
        const float LetteringDefault = .55f;
        static bool initialized;

        internal static float LetteringValue
        {
            get
            {
                float e = Lettering != null ? Lettering.Value : LetteringDefault;
                return float.IsNaN(e) || float.IsInfinity(e) ? LetteringDefault : Mathf.Clamp(e, 0f, 2f);
            }
        }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = J20Plugin.BindSwitch("Features", "CockpitInstruments", true,
                "J-20 only: drive the standby dials (ASI, ADI, ALT) and draw the upfront / right display pages. Off = the art's rest pose and dark pages.");
            MaterialMode = J20Plugin.BindString("Screens", "Material", "Lit",
                "Lit = a copy of a bundle material with the native tac-screen keyword set {_EMISSION, _SPECULARHIGHLIGHTS_OFF} (falls back to Unlit " +
                "when none is found); Unlit = Sprites/Default (then UI/Default).");
            Emission = J20Plugin.BindFloat("Screens", "Emission", 0.75f,
                "Static page emission (linear, 0.1-2; NaN -> 0.75). The native tac screen runs 2.0 by day and 0.5 at night; 0.75 read well at day and dusk on PB-264.");
            Lettering = J20Plugin.BindFloat("Screens", "LetteringNight", LetteringDefault,
                "Backlight of the button and panel lettering at night (linear, 0-2; 0 = off; NaN -> 0.55). It fades in at dusk and out at dawn.");
            UfdPage = J20Plugin.BindString("Screens", "UfdPage", "NAV", "Page of the upfront display: NAV or SYS.");
            RwdPage = J20Plugin.BindString("Screens", "RwdPage", "SYS", "Page of the right display: NAV or SYS.");
            LogInstruments = J20Plugin.BindSwitch("Debug", "LogInstruments", false,
                "Every 10 s while the cockpit is drawn: one J20_COCKPIT line with native vs shown values, dial angles and the per-frame cost.");
        }

        internal static float EmissionValue
        {
            get
            {
                float e = Emission != null ? Emission.Value : .75f;
                return float.IsNaN(e) || float.IsInfinity(e) ? .75f : Mathf.Clamp(e, .1f, 2f);
            }
        }
    }

    public sealed class J20Cockpit : MonoBehaviour
    {
        sealed class Dial
        {
            public int i, source, kind; public Transform pivot; public Quaternion baseRot; public MeshRenderer moving;
            public J20AdiCard card; public MeshFilter filter; public Mesh original, live; public Matrix4x4 toRenderer;
            public float lastPitch = float.NaN, lastRoll = float.NaN, shown = float.NaN;
        }

        sealed class Screen
        {
            public string id; public int page; public MeshRenderer renderer;
            public Material originalMat, material; public Texture2D texture;
            // the page in work: its own canvas, its own copy of the readings and the smaller pictures for a slanting view
            public PageWorker press; public readonly J20GlassDisplay canvas = new J20GlassDisplay(); public readonly J20ScreenData seen = new J20ScreenData();
            public readonly uint[][] smaller = J20GlassDisplay.Levels();
            public bool everBuilt, dirty = true; public float due;
            public ShadowCastingMode shadows; public bool receive;
        }

        const float TickSeconds = .015f, LogSeconds = 10f;
        static Material litMat, unlitMat;
        static string litFrom;
        J20Lettering lettering;
        bool visibleLastTick;
        float retryAt;
        Aircraft aircraft; UnitPart cockpitPart;
        readonly List<Dial> dials = new List<Dial>();
        readonly List<Screen> screens = new List<Screen>();
        readonly List<Renderer> gate = new List<Renderer>();
        readonly J20ScreenData data = new J20ScreenData();
        readonly IEngine[] engines = new IEngine[2];
        readonly Action[] failHandlers = new Action[2];
        string[] partKeys = new string[0]; UnitPart[] parts = new UnitPart[0];
        float nextTick, nextLog, gMax; int ticks; bool wasDead, screensFailed, dialsFailed;
        // per-frame work buffers (no allocation after bind)
        Vector3[] av; Vector2[] auv; Vector3[] an; Vector4[] at;
        readonly Stopwatch watch = new Stopwatch(); double costMs, peakMs; int costFrames;

        // ------------------------------------------------------------------ bind
        internal static void Attach(Aircraft a)
        {
            J20CockpitConfig.EnsureInitialized();
            if (!J20Plugin.On(J20CockpitConfig.Switch) || !J20Plugin.IsOwned(a) || a.cockpit == null) return;
            if (a.GetComponent<J20Cockpit>()) return;
            var c = a.gameObject.AddComponent<J20Cockpit>();
            try { c.Bind(a); }
            catch (Exception e) { J20Log.Error("cockpit instruments did not bind; dials and pages stay as built: " + e); Destroy(c); }
        }

        void Bind(Aircraft a)
        {
            aircraft = a; cockpitPart = a.cockpit;
            var names = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var dup = new HashSet<string>(StringComparer.Ordinal);
            var want = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in J20CockpitData.DialFrameGo) want.Add(n);
            foreach (var n in J20CockpitData.DialMovingRow) want.Add(n);
            foreach (var n in J20CockpitData.PageRow) want.Add(n);
            foreach (var t in cockpitPart.GetComponentsInChildren<Transform>(true))
            {
                if (!want.Contains(t.name)) continue;
                if (names.ContainsKey(t.name)) dup.Add(t.name); else names.Add(t.name, t);
            }
            foreach (var d in dup) names.Remove(d);
            if (dup.Count > 0) J20Log.Warn("cockpit: names found more than once (not bound): " + string.Join(", ", dup));
            try { BindDials(names); } catch (Exception e) { dialsFailed = true; RestoreDials(); dials.Clear(); J20Log.Error("cockpit dials not bound; they stay at rest: " + e); }
            try { BindScreens(names); } catch (Exception e) { ScreensFail("not bound", e); }
            try { lettering = J20Lettering.Attach(cockpitPart.transform); } catch (Exception e) { J20Log.Error("cockpit lettering not lit: " + e); }
            BindDamage();
            failHandlers[0]=()=>data.EngFailL=true;
            failHandlers[1]=()=>data.EngFailR=true;
            BindEngines();
            J20Log.Info("cockpit: " + dials.Count + " of " + J20CockpitData.DialId.Length + " standby dials, " + screens.Count + " of " + J20CockpitData.PageRow.Length +
                " pages bound (material " + (screens.Count > 0 ? (litFrom ?? "unlit") : "-") + "), lettering " + (lettering != null ? "backlit" : "unlit") + ".");
        }

        // Turbojet.Awake adds itself to engineStates. The engines list used by
        // SetInteriorSounds may stay empty. Never infer left/right from list order.
        void BindEngines()
        {
            retryAt=Time.unscaledTime+.5f;
            for(int side=0;side<2;side++){
                if(engines[side] is UnityEngine.Object existing && existing)continue;
                engines[side]=null;
                string id=side==0?"engine_L":"engine_R";
                var node=aircraft.transform.Find(id);
                var jet=node?node.GetComponent<Turbojet>():null;
                if(!jet && aircraft.engineStates!=null){
                    foreach(var entry in aircraft.engineStates){
                        if(!(entry is Turbojet candidate)||!candidate)continue;
                        if(candidate.name==id){jet=candidate;break;}
                        float x=aircraft.transform.InverseTransformPoint(candidate.transform.position).x;
                        if((side==0?x<-.05f:x>.05f) && !ReferenceEquals(candidate,engines[1-side]))jet=candidate;
                    }
                }
                if(!jet || ReferenceEquals(jet,engines[1-side]))continue;
                engines[side]=jet;
                jet.OnEngineDisable+=failHandlers[side];
            }
        }

        void BindDamage()
        {
            var keys = new List<string>(); var list = new List<UnitPart>();
            if (aircraft.partLookup != null)
                foreach (var p in aircraft.partLookup)
                {
                    if (p == null || p.parentUnit != aircraft) continue;
                    var k = J20Names.KeyOf(p.gameObject.name); if (k == null) continue;
                    keys.Add(J20Names.DisplayPart(k)); list.Add(p);
                }
            partKeys = keys.ToArray(); parts = list.ToArray();
        }

        void BindDials(Dictionary<string, Transform> names)
        {
            for (int i = 0; i < J20CockpitData.DialId.Length; i++)
            {
                string id = J20CockpitData.DialId[i];
                names.TryGetValue(J20CockpitData.DialMovingRow[i], out var mt);
                names.TryGetValue(J20CockpitData.DialFrameGo[i], out var pivot);
                var moving = mt ? mt.GetComponent<MeshRenderer>() : null;
                if (!pivot && mt) pivot = mt.parent;
                if (!pivot || !moving || !moving.transform.IsChildOf(pivot)) { J20Log.Warn("cockpit dial " + id + ": pivot or moving row missing; stays at rest."); continue; }
                var d = new Dial { i = i, source = J20InstrumentMath.SourceOf(J20CockpitData.DialSource[i]), kind = J20CockpitData.DialKind[i], pivot = pivot, baseRot = pivot.localRotation, moving = moving };
                if (d.kind == 1)
                {
                    d.filter = moving.GetComponent<MeshFilter>(); d.original = d.filter ? d.filter.sharedMesh : null;
                    if (!d.original || !d.original.isReadable) { J20Log.Warn("cockpit dial " + id + ": ADI mesh missing or not readable; roll only."); }
                    else
                    {
                        var m = d.original; var v = m.vertices; var uv = m.uv; int n = v.Length;
                        var toPivot = pivot.worldToLocalMatrix * moving.transform.localToWorldMatrix;
                        d.toRenderer = toPivot.inverse;
                        float[] x = new float[n], y = new float[n], z = new float[n], u = new float[n], vv = new float[n];
                        for (int k = 0; k < n; k++)
                        {
                            var p = toPivot.MultiplyPoint3x4(v[k]); x[k] = p.x; y[k] = p.y; z[k] = p.z;
                            if (uv != null && uv.Length == n) { u[k] = uv[k].x; vv[k] = uv[k].y; }
                        }
                        var tris = new int[m.subMeshCount][];
                        for (int s = 0; s < tris.Length; s++) tris[s] = m.GetTriangles(s);
                        d.card = new J20AdiCard();
                        if (!d.card.Bind(x, y, z, u, vv, tris, J20CockpitData.DialAperture[i], out string why)) { J20Log.Warn("cockpit ADI card not bound (" + why + "); roll only."); d.card = null; }
                        else
                        {
                            d.live = new Mesh { name = m.name + "_J20Live" }; d.live.MarkDynamic(); d.live.subMeshCount = tris.Length;
                            if (av == null) { av = new Vector3[J20AdiCard.MaxVerts]; auv = new Vector2[J20AdiCard.MaxVerts]; an = new Vector3[J20AdiCard.MaxVerts]; at = new Vector4[J20AdiCard.MaxVerts]; }
                            d.filter.sharedMesh = d.live;
                        }
                    }
                }
                dials.Add(d); gate.Add(moving);
            }
        }

        void BindScreens(Dictionary<string, Transform> names)
        {
            for (int i = 0; i < J20CockpitData.PageRow.Length; i++)
            {
                string id = J20CockpitData.PageId[i];
                if (!names.TryGetValue(J20CockpitData.PageRow[i], out var t)) { J20Log.Warn("cockpit page " + id + ": row " + J20CockpitData.PageRow[i] + " missing; dark."); continue; }
                var f = t.GetComponent<MeshFilter>(); var r = t.GetComponent<MeshRenderer>();
                if (!f || !r || !f.sharedMesh || !f.sharedMesh.isReadable) { J20Log.Warn("cockpit page " + id + ": no readable content quad; dark."); continue; }
                var s = new Screen { id = id, renderer = r, originalMat = r.sharedMaterial,
                                     shadows = r.shadowCastingMode, receive = r.receiveShadows };
                if (!Face(f.sharedMesh, out float w, out float h))
                { J20Log.Warn("cockpit page " + id + ": content quad has no uv 0..1 corners; dark."); continue; }
                float dw = Mathf.Abs(w * 1000f - J20CockpitData.PageWidthMm[i]), dh = Mathf.Abs(h * 1000f - J20CockpitData.PageHeightMm[i]);
                if (dw > 1f || dh > 1f)
                { J20Log.Warn("cockpit page " + id + ": face " + (w * 1000f).ToString("F1", CultureInfo.InvariantCulture) + " x " + (h * 1000f).ToString("F1", CultureInfo.InvariantCulture) + " mm differs from the art; dark."); continue; }
                var cfg = i == 0 ? J20CockpitConfig.UfdPage : J20CockpitConfig.RwdPage;
                int pg = J20ScreenPages.PageOf(cfg != null ? cfg.Value : null); s.page = pg >= 0 ? pg : J20ScreenPages.DefaultPage(id);
                screens.Add(s);
            }
            if (screens.Count == 0) return;
            var mat = PageMaterial(cockpitPart.transform);
            if (!mat) { screens.Clear(); J20Log.Error("cockpit pages: no usable material (lit copy, Sprites/Default, UI/Default); pages stay dark."); return; }
            foreach (var s in screens)
            {
                s.material = new Material(mat) { name = "J20_" + s.id + "_Live" };
                s.material.shaderKeywords = mat.shaderKeywords;
                // Never flash the instrument atlas before the first cockpit tick.
                foreach(var key in new[]{ "_BaseMap", "_MainTex", "_EmissionMap" })
                    if(s.material.HasProperty(key))s.material.SetTexture(key,Texture2D.blackTexture);
                s.renderer.sharedMaterial = s.material;
                s.renderer.shadowCastingMode = ShadowCastingMode.Off;
                s.renderer.receiveShadows = false;
                gate.Add(s.renderer);
            }
        }

        static bool Face(Mesh m, out float w, out float h)
        {
            w=h=0;
            var v=m.vertices;
            var uv=m.uv;
            if (v==null || uv==null || uv.Length!=v.Length)return false;
            int o=-1, ux=-1, vy=-1;
            for(int i=0;i<uv.Length;i++){
                if(uv[i].sqrMagnitude<1e-6f)o=i;
                if((uv[i]-Vector2.right).sqrMagnitude<1e-6f)ux=i;
                if((uv[i]-Vector2.up).sqrMagnitude<1e-6f)vy=i;
            }
            if(o<0||ux<0||vy<0)return false;
            w=(v[ux]-v[o]).magnitude;
            h=(v[vy]-v[o]).magnitude;
            return true;
        }

        static Material PageMaterial(Transform own)
        {
            bool wantLit = !string.Equals(J20CockpitConfig.MaterialMode?.Value, "Unlit", StringComparison.OrdinalIgnoreCase);
            if (wantLit && litMat) return litMat;
            if (!wantLit && unlitMat) return unlitMat;
            if (wantLit)
            {
                litMat = LitCopy(own);
                if (litMat) return litMat;
                J20Log.Warn("cockpit pages: no bundle material with exactly {_EMISSION, _SPECULARHIGHLIGHTS_OFF}; unlit fallback.");
            }
            if (unlitMat) return unlitMat;
            foreach (var name in new[] { "Sprites/Default", "UI/Default" })
            {
                var sh = Shader.Find(name); if (!sh || !sh.isSupported) continue;
                unlitMat = new Material(sh) { name = "J20_ScreenPage_Unlit", color = Color.white, hideFlags = HideFlags.DontUnloadUnusedAsset };
                if (unlitMat.HasProperty("_RendererColor")) unlitMat.SetColor("_RendererColor", Color.white);
                if (unlitMat.HasProperty("_Flip")) unlitMat.SetVector("_Flip", Vector4.one);
                unlitMat.SetFloat("unity_GUIZTestMode", (float)CompareFunction.LessEqual);
                unlitMat.SetVector("_TextureSampleAdd", Vector4.zero);
                litFrom = "unlit " + name;
                return unlitMat;
            }
            return null;
        }

        /// <summary>Copy of the first loaded material whose keyword set is exactly the native tac-screen set (cockpit-displays.md).</summary>
        static Material LitCopy(Transform own)
        {
            // own cockpit renderers first (the builder's J20_InstrumentLit, the native tac screen), then any loaded material
            Material template = null;
            foreach (var r in own.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.sharedMaterials) if (Usable(m)) { template = m; break; }
                if (template) break;
            }
            if (!template) foreach (var m in Resources.FindObjectsOfTypeAll<Material>()) if (Usable(m)) { template = m; break; }
            if (!template) return null;
            var c = new Material(template) { name = "J20_ScreenPage_Lit", hideFlags = HideFlags.DontUnloadUnusedAsset };
            foreach (var p in new[] { "_BaseMap", "_MainTex", "_EmissionMap" })
                if (c.HasProperty(p)) { c.SetTexture(p, null); c.SetTextureScale(p, Vector2.one); c.SetTextureOffset(p, Vector2.zero); }
            foreach (var p in new[] { "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap", "_ParallaxMap", "_DetailAlbedoMap", "_DetailNormalMap" })
                if (c.HasProperty(p)) c.SetTexture(p, null);
            foreach (var p in new[] { "_BaseColor", "_Color" }) if (c.HasProperty(p)) c.SetColor(p, Color.black);
            foreach (var p in new[] { "_Smoothness", "_Glossiness", "_Metallic" }) if (c.HasProperty(p)) c.SetFloat(p, 0f);
            float e = J20CockpitConfig.EmissionValue;
            if (c.HasProperty("_EmissionColor")) c.SetColor("_EmissionColor", new Color(e, e, e, 1f));
            c.shaderKeywords = J20CockpitLogic.NativeTacKeywords();   // new Material(template) copies the template's keywords: assign exactly
            litFrom = "lit copy of " + template.name + " (" + template.shader.name + ", " + string.Join(" ", c.shaderKeywords) + ")";
            return c;
        }

        static bool Usable(Material m)
        {
            if (!m || !m.shader || !J20CockpitLogic.IsNativeTacKeywordSet(m.shaderKeywords)) return false;
            // the live tac screen is skipped (its emission map is the tac render texture); a copy needs a plain textured template
            return !(m.mainTexture is RenderTexture) && !(m.HasProperty("_EmissionMap") && m.GetTexture("_EmissionMap") is RenderTexture);
        }

        // ------------------------------------------------------------------ update
        void Update()
        {
            if (!aircraft) return;
            if (!screensFailed && screens.Count > 0)
                try { ShowScreens(); } catch (Exception e) { ScreensFail("stopped", e); }
            if (Time.time < nextTick) return;
            nextTick = Time.time + TickSeconds;
            if (!CockpitDrawn()) { visibleLastTick=false; return; }
            watch.Reset(); watch.Start();
            try
            {
                bool dead = Dead();
                Read(dead);
                if (!dialsFailed) UpdateDials(dead);
                lettering?.Tick(dead);
                if (!screensFailed && screens.Count > 0)
                {
                    foreach (var s in screens)
                    {
                        if (!visibleLastTick || dead != wasDead) s.dirty = true;
                        if (s.dirty || Time.time >= s.due) BuildScreen(s);
                    }
                }
                wasDead = dead; visibleLastTick = true; ticks++;
            }
            catch (Exception e) { ScreensFail("stopped", e); dialsFailed = true; }
            watch.Stop(); double ms = watch.Elapsed.TotalMilliseconds; costMs += ms; if (ms > peakMs) peakMs = ms;
            if (J20CockpitConfig.LogInstruments != null && J20CockpitConfig.LogInstruments.Value && Time.time >= nextLog) { nextLog = Time.time + LogSeconds; LogLine(); }
        }

        void LateUpdate() { costFrames++; }

        bool CockpitDrawn()
        {
            for (int i = 0; i < gate.Count; i++) if (gate[i] && gate[i].enabled && gate[i].gameObject.activeInHierarchy) return true;
            return false;
        }

        bool Dead() => !cockpitPart || cockpitPart.parentUnit != aircraft || cockpitPart.IsDetached() || cockpitPart.hitPoints <= 0f || aircraft.disabled || aircraft.HasEjected();

        void Read(bool dead)
        {
            var d = data; d.Valid = !dead;
            if (dead) return;
            d.Imperial = PlayerSettings.unitSystem != PlayerSettings.UnitSystem.Metric;
            if (Time.unscaledTime>=retryAt && (!EngineOk(0)||!EngineOk(1)))BindEngines();
            var tf = aircraft.transform; float alt = aircraft.GlobalPosition().y;
            d.SpeedKmh = aircraft.speed * 3.6f; d.AltM = alt; d.RadarAltM = aircraft.radarAlt;
            float a = LevelInfo.GetSpeedOfSound(alt); d.Mach = a > 1f ? aircraft.speed / a : float.NaN;
            var rb = aircraft.CockpitRB();
            Vector3 vel = rb ? rb.linearVelocity : tf.forward * aircraft.speed;
            var euler = tf.eulerAngles;
            d.ClimbMs = vel.y; d.HeadingDeg = euler.y;
            d.PitchDeg = -J20InstrumentMath.Signed(euler.x);
            d.BankDeg = -J20InstrumentMath.Signed(euler.z);
            d.G = Vector3.Dot(aircraft.accel + Vector3.up, tf.up); if (d.G > gMax) gMax = d.G; d.GMax = gMax;
            var lv = tf.InverseTransformDirection(vel); d.AoaDeg = lv.z > 5f ? Mathf.Atan2(-lv.y, lv.z) * Mathf.Rad2Deg : 0f;
            d.FuelKg = aircraft.GetFuelQuantity(); d.FuelFraction = aircraft.GetFuelLevel();
            float thr = 0f, max = 0f;
            for (int i = 0; i < engines.Length; i++) if (EngineOk(i)) { thr += engines[i].GetThrust(); max += engines[i].GetMaxThrust(); }
            d.Throttle = max > 0f ? thr / max : float.NaN;
            d.EngValidL = EngineOk(0); d.EngValidR = EngineOk(1);
            d.RpmL = d.EngValidL ? engines[0].GetRPMRatio() : 0f; d.RpmR = d.EngValidR ? engines[1].GetRPMRatio() : 0f;
            var gs = aircraft.gearState;
            d.Gear = gs == LandingGear.GearState.LockedExtended ? 1 : gs == LandingGear.GearState.Extending || gs == LandingGear.GearState.Retracting ? 2 : gs == LandingGear.GearState.LockedRetracted ? 0 : 3;
            int dmg = 0, crit = 0, gone = 0, worst = 0; string worstKey = null; float worstHp = 101f;
            for (int i = 0; i < parts.Length; i++)
            {
                var p = parts[i]; bool off = !p || p.parentUnit != aircraft || p.IsDetached(); float hp = off ? 0f : p.hitPoints;
                int state = J20CockpitLogic.PartState(off, hp);
                if (state == 1) dmg++; else if (state == 2) crit++; else if (state == 3) gone++;
                if (state > worst || (state == worst && state > 0 && hp < worstHp)) { worst = state; worstKey = partKeys[i]; worstHp = hp; }
            }
            d.PartsTotal = parts.Length; d.PartsDamaged = dmg; d.PartsCritical = crit; d.PartsGone = gone; d.WorstPartKey = worstKey; d.WorstPartState = worst;
        }

        bool EngineOk(int i)
        {
            if (i >= engines.Length || engines[i] == null) return false;
            var b = engines[i] as Behaviour; return b && b.enabled;
        }

        void UpdateDials(bool dead)
        {
            var tf = aircraft.transform; float alt = data.AltM;
            foreach (var d in dials)
            {
                if (!d.pivot) continue;
                int i = d.i;
                if (d.kind == 1)
                {
                    float pitch = dead ? 0f : tf.eulerAngles.x, roll = dead ? 0f : tf.eulerAngles.z;
                    if (!float.IsNaN(d.lastPitch) && Mathf.Abs(J20InstrumentMath.Signed(pitch - d.lastPitch)) < .05f && Mathf.Abs(J20InstrumentMath.Signed(roll - d.lastRoll)) < .05f) continue;
                    d.lastPitch = pitch; d.lastRoll = roll;
                    d.pivot.localRotation = d.baseRot * Quaternion.Euler(0f, 0f, J20InstrumentMath.Roll(roll));
                    if (d.card != null) BuildCard(d, J20InstrumentMath.Horizon(pitch, J20CockpitData.DialAperture[i], J20CockpitData.DialPitchWindow[i]));
                    d.shown = J20InstrumentMath.Signed(pitch);
                }
                else
                {
                    float v = dead ? J20CockpitData.DialMin[i] : J20InstrumentMath.Read(d.source, aircraft.speed, alt);
                    float ang = J20InstrumentMath.Needle(v, J20CockpitData.DialMin[i], J20CockpitData.DialMax[i], J20CockpitData.DialStartDeg[i], J20CockpitData.DialSweepDeg[i], J20CockpitData.DialWrap[i], out _);
                    if (float.IsNaN(ang)) continue;
                    d.pivot.localRotation = d.baseRot * Quaternion.Euler(0f, 0f, J20InstrumentMath.PivotTurn(ang, J20CockpitData.DialRestDeg[i]));
                    d.shown = v;
                }
            }
        }

        void BuildCard(Dial d, float shift)
        {
            var c = d.card; c.Build(shift);
            int n = c.VertexCount;
            for (int k = 0; k < n; k++)
            {
                av[k] = d.toRenderer.MultiplyPoint3x4(new Vector3(c.X[k], c.Y[k], c.Z[k]));
                auv[k] = new Vector2(c.U[k], c.V[k]);
                an[k] = d.toRenderer.MultiplyVector(Vector3.back).normalized;
                at[k] = new Vector4(1f, 0f, 0f, 1f);
            }
            var m = d.live; m.Clear(true);
            if (n == 0) return;
            m.SetVertices(av, 0, n); m.SetNormals(an, 0, n); m.SetTangents(at, 0, n); m.SetUVs(0, auv, 0, n);
            m.subMeshCount = c.SubCount;
            for (int s = 0; s < c.SubCount; s++) m.SetIndices(c.Tri[s], 0, c.TriCount[s], MeshTopology.Triangles, s, false, 0);
            m.RecalculateBounds();
        }

        void BuildScreen(Screen s)
        {
            if (!s.renderer || !s.material || s.press != null && !s.press.Ready) return;    // still in work, comes next
            if (!s.texture)
            {
                s.texture = new Texture2D(J20GlassDisplay.Width,J20GlassDisplay.Height,TextureFormat.RGBA32,true,false)
                { name="J20_" + s.id + "_Display", filterMode=FilterMode.Trilinear, anisoLevel=4, wrapMode=TextureWrapMode.Clamp };
                s.canvas.Draw(s.page, null); s.canvas.Shrink(s.smaller); Upload(s);      // dark until the first drawing is there
                foreach(var key in new[]{ "_BaseMap", "_MainTex", "_EmissionMap" })
                    if(s.material.HasProperty(key))s.material.SetTexture(key,s.texture);
                s.renderer.sharedMaterial=s.material;
            }
            if (s.press == null) s.press = new PageWorker(() => { s.canvas.Draw(s.page, s.seen); s.canvas.Shrink(s.smaller); });
            Snapshot<J20ScreenData>.Copy(data, s.seen);
            s.due = Time.time + (s.page == J20ScreenPages.Sys ? .05f : .015f);
            s.dirty = false;
            s.press.Start();
        }

        /// <summary>Puts the finished pages on their screens.</summary>
        void ShowScreens()
        {
            foreach (var s in screens)
            {
                if (s.press == null || !s.press.Finished() || !s.texture) continue;
                Upload(s);
                s.everBuilt = true;
            }
        }

        static void Upload(Screen s)
        {
            s.texture.SetPixelData(s.canvas.Pixels, 0);
            for (int i = 0; i < s.smaller.Length; i++) s.texture.SetPixelData(s.smaller[i], i + 1);
            s.texture.Apply(false, false);
        }

        // ------------------------------------------------------------------ failure, log, teardown
        void ScreensFail(string what, Exception e)
        {
            screensFailed = true;
            J20Log.Error("cockpit pages " + what + "; pages restored to the art quads: " + e);
            try { RestoreScreens(); } catch { }
            screens.Clear();
        }

        void RestoreScreens()
        {
            foreach (var s in screens)
            {
                if(s.renderer){
                    if(s.renderer.sharedMaterial==s.material)s.renderer.sharedMaterial=s.originalMat;
                    s.renderer.shadowCastingMode=s.shadows;
                    s.renderer.receiveShadows=s.receive;
                }
                if(s.material)Destroy(s.material);
                if(s.texture)Destroy(s.texture);
            }
        }

        void RestoreDials()
        {
            foreach (var d in dials)
            {
                if (d.pivot) d.pivot.localRotation = d.baseRot;
                if (d.filter && d.original && d.filter.sharedMesh == d.live) d.filter.sharedMesh = d.original;
                if (d.live) Destroy(d.live);
            }
        }

        void LogLine()
        {
            var ic = CultureInfo.InvariantCulture; var d = data;
            int frames = Math.Max(1, costFrames);
            string q = "";
            foreach (var s in screens) q += " " + s.id + ":" + J20ScreenPages.Names[s.page] + (s.everBuilt ? "/live" : "/idle");
            string dl = "";
            foreach (var x in dials) dl += " " + J20CockpitData.DialId[x.i] + "=" + x.shown.ToString("0.##", ic) + (x.kind == 1 ? "/roll " + J20InstrumentMath.Signed(x.lastRoll).ToString("0.#", ic) : "");
            J20Log.Info("J20_COCKPIT t=" + Time.time.ToString("F1", ic) + (d.Valid ? "" : " DEAD") + " cost=" + (costMs / frames).ToString("0.0000", ic) + "ms/frame peak=" + peakMs.ToString("0.0000", ic) +
                "ms ticks=" + ticks + " | native spd=" + d.SpeedKmh.ToString("0", ic) + "km/h alt=" + d.AltM.ToString("0", ic) + "m hdg=" + d.HeadingDeg.ToString("0", ic) +
                " mach=" + d.Mach.ToString("0.00", ic) + " g=" + d.G.ToString("0.0", ic) + " aoa=" + d.AoaDeg.ToString("0.0", ic) + " fuel=" + d.FuelKg.ToString("0", ic) + "kg/" +
                (d.FuelFraction * 100f).ToString("0", ic) + "% rpm=" + d.RpmL.ToString("0.00", ic) + "/" + d.RpmR.ToString("0.00", ic) + " dmg=" + d.PartsDamaged + "/" + d.PartsCritical + "/" + d.PartsGone +
                " | dials" + dl + " | pages" + q + " material=" + (litFrom ?? "-"));
            costMs = 0; peakMs = 0; costFrames = 0;
        }

        void OnDestroy()
        {
            try
            {
                for (int i = 0; i < engines.Length; i++) if (engines[i] is UnityEngine.Object o && o) engines[i].OnEngineDisable -= failHandlers[i];
                RestoreScreens(); RestoreDials(); lettering?.Restore();
            }
            catch (Exception e) { J20Log.Warn("cockpit teardown: " + e.Message); }
        }
    }

    /// <summary>Unit.InitializeUnit postfix: attach the cockpit drivers to an owned J-20 (key-gated in Attach).</summary>
    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class J20Patch_CockpitInit
    {
        static bool Prepare() { J20CockpitConfig.EnsureInitialized(); return true; }

        static void Postfix(Unit __instance)
        {
            try { if (__instance is Aircraft a) J20Cockpit.Attach(a); }
            catch (Exception e) { J20Log.WarnOnce("cockpit:init", "cockpit instruments (InitializeUnit) failed: " + e.Message); }
        }
    }
}
