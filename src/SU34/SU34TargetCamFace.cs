// SU34TargetCamFace (R8, D166 / R8-PLAN C7): binds the TargetCam picture to the Su-34 TargetCam face at runtime, gated to key SU34.
//
// Why: Blueprinter's PatchRunner cannot patch a material texture slot. rf-3 run 20261203-075221 player.log: "[PatchRunner] (su34) Could not set
// m_SavedProperties.m_TexEnvs[5].second.m_Texture patch TargetWindowRender ... location SU34_TargetCamFace", "Su-34 719/720 locations applied":
// the built face kept URP Lit's default white emission map x 2 and rendered solid white. The builder now saves SU34_TargetCamFace with NO
// RenderTexture and _EmissionColor (0, 0, 0, 1) (Source/Editor/SU34StatusUiTacScreen.cs BindNativeFaces): black at rest and without this DLL.
//
// What this does (decompiled game code, full-BABDD626):
//   * Harmony postfix on TargetCam.Initialize (TargetCam.cs:119-146; it creates the private `cam` only on the authority aircraft). On an owned
//     Su-34 with a live `cam` whose private `targetScreenRenderer` shows the built SU34_TargetCamFace: an instance named exactly
//     SU34_TargetCamFace_Live (recorded in the swap ledger) with _EmissionMap = cam.targetTexture (TargetWindowRender; scale 1, offset 0) and
//     _EMISSION on goes into the renderer's first material slot (a letterbox face keeps its bars material in slot 1); TargetCam.onCamToggle is
//     subscribed so a toggle repaints at once.
//   * A driver (this MonoBehaviour, on the TargetCam's GameObject) every 0.05 s (native TacScreen.Update cadence): camera on (cam.enabled) ->
//     _EmissionColor = the aircraft TacScreen.screenMaterial _EmissionColor (the value native TacScreen.Update drives, TacScreen.cs:268-284;
//     reached through the aircraft's Cockpit private `tacScreen`, which exists only for the player's aircraft); when that material cannot be
//     read, the same native rule: white x 2 by day, x 0.5 when timeOfDay < 6 or > 18, / 5 without post-processing (SU34TargetCamFaceLogic);
//     camera off -> black (the RenderTexture keeps its last frame when the camera stops).
//   * Stop rule (SU34TargetCamFaceLogic.KeepDriving): the TargetCam is destroyed (unit disabled / detached) or the renderer no longer carries
//     the Live material (native TargetCam_OnDetach puts GameAssets.BSOD on it, TargetCam.cs:176-185): unsubscribe, put the built face back only
//     where ours is still shown (ledger), free the instance and drop every reference.
// Every Harmony method and every Unity callback is wrapped in try / catch: an error logs once and leaves the face black (the built material).
// QA contract (Validation/QA/src/SU34QA.R8.cs, D166): material "SU34_TargetCamFace_Live" on TargetCam.targetScreenRenderer, its _EmissionMap
// texture named "TargetWindowRender", its _EmissionColor = TacScreen.screenMaterial _EmissionColor while cam.enabled, black otherwise.
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SU34Runtime
{
    [HarmonyPatch(typeof(TargetCam), nameof(TargetCam.Initialize))]
    static class SU34Patch_TargetCamFaceInit
    {
        static void Postfix(TargetCam __instance)
        {
            try { SU34TargetCamFace.Attach(__instance); }
            catch (Exception e) { SU34Log.WarnOnce("targetcam:init", "TargetCam face not bound (the face stays black): " + e.Message); }
        }
    }

    public sealed class SU34TargetCamFace : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<TargetCam, Camera> CamOf = SU34Reflect.Field<TargetCam, Camera>("cam");
        static readonly AccessTools.FieldRef<TargetCam, Renderer> ScreenOf = SU34Reflect.Field<TargetCam, Renderer>("targetScreenRenderer");
        static readonly AccessTools.FieldRef<TargetCam, UnitPart> PartOf = SU34Reflect.Field<TargetCam, UnitPart>("attachedPart");
        static readonly AccessTools.FieldRef<Cockpit, TacScreen> TacOf = SU34Reflect.Field<Cockpit, TacScreen>("tacScreen");
        static readonly AccessTools.FieldRef<TacScreen, Material> TacMatOf = SU34Reflect.Field<TacScreen, Material>("screenMaterial");
        static FieldInfo postProcessingField; static bool postProcessingLooked;
        static readonly Color Black = new Color(0f, 0f, 0f, 1f);
        const string EmissionMap = "_EmissionMap", EmissionColor = "_EmissionColor", EmissionKeyword = "_EMISSION";

        TargetCam tc; Camera cam; Renderer face; Material live; Aircraft aircraft; Cockpit cockpit;
        Action<TargetCam.OnCamToggle> toggle;
        /// <summary>The renderer's original first material (the built face), restored where ours is still shown when the driver stops.</summary>
        readonly SU34SwapLedger<Renderer, Material> matLedger = new SU34SwapLedger<Renderer, Material>();
        float last = float.NaN; bool stopped, destroying; SU34FaceSource lastSource = (SU34FaceSource)(-1);

        static Material Slot0(Renderer r)
        {
            if (r == null) return null;
            var ms = r.sharedMaterials;
            return ms != null && ms.Length > 0 ? ms[0] : null;
        }
        static void SetSlot0(Renderer r, Material m)
        {
            if (r == null) return;
            var ms = r.sharedMaterials;
            if (ms == null || ms.Length == 0) { r.sharedMaterial = m; return; }
            ms[0] = m; r.sharedMaterials = ms;
        }
        bool Ours(Material m) => m != null && live != null && m == live;

        /// <summary>Called by the TargetCam.Initialize postfix: binds the face of an owned, authority Su-34 once.</summary>
        internal static void Attach(TargetCam t)
        {
            if (t == null || CamOf == null || ScreenOf == null || PartOf == null) return;
            var part = PartOf(t);
            var a = part != null ? part.parentUnit as Aircraft : null;
            if (a == null || !SU34Plugin.IsOwned(a)) return;
            if (a.Identity == null || !a.Identity.HasAuthority) return;          // native: cam exists only on the authority aircraft
            var c = CamOf(t); var r = ScreenOf(t);
            if (c == null || r == null) return;
            var built = Slot0(r);
            if (!SU34TargetCamFaceLogic.IsBuiltFace(built != null ? built.name : null))
            {
                SU34Log.InfoOnce("targetcam:notbuilt", "TargetCam face: the screen renderer shows " + (built != null ? built.name : "no material") + ", not "
                                 + SU34TargetCamFaceLogic.BuiltMaterial + "; left native.");
                return;
            }
            if (t.GetComponent<SU34TargetCamFace>() != null) return;
            var d = t.gameObject.AddComponent<SU34TargetCamFace>();
            try { d.Bind(a, t, c, r, built); }
            catch (Exception e)
            {
                SU34Log.WarnOnce("targetcam:bind", "TargetCam face did not bind (the face stays black): " + e.Message);
                d.Stop("bind failed");             // also destroys the driver
            }
        }

        void Bind(Aircraft a, TargetCam t, Camera c, Renderer r, Material built)
        {
            var rt = c.targetTexture;
            if (rt == null) throw new InvalidOperationException("the TargetCam camera has no targetTexture");
            if (!built.HasProperty(EmissionMap) || !built.HasProperty(EmissionColor)) throw new InvalidOperationException(built.name + " has no _EmissionMap / _EmissionColor");
            aircraft = a; tc = t; cam = c; face = r;
            cockpit = a.GetComponentInChildren<Cockpit>(true);
            var m = new Material(built) { name = SU34TargetCamFaceLogic.LiveMaterial };
            m.SetTexture(EmissionMap, rt); m.SetTextureScale(EmissionMap, Vector2.one); m.SetTextureOffset(EmissionMap, Vector2.zero);
            m.EnableKeyword(EmissionKeyword); m.SetColor(EmissionColor, Black);
            live = m;
            matLedger.Record(r, built);           // the built face back on stop / destroy (only where ours is still shown)
            SetSlot0(r, m);
            toggle = OnCamToggle;
            t.onCamToggle += toggle;
            Tick(true);
            SU34Log.InfoOnce("targetcam:bound", "TargetCam face bound: " + r.name + " -> " + m.name + " (emission map " + rt.name + "), emission = TacScreen while the camera is on, black off.");
        }

        void OnCamToggle(TargetCam.OnCamToggle e)
        {
            try { Tick(true); }
            catch (Exception ex) { SU34Log.WarnOnce("targetcam:toggle", "TargetCam face toggle failed: " + ex.Message); Stop("toggle error"); }
        }

        void Update()
        {
            try { Tick(false); }
            catch (Exception e) { SU34Log.WarnOnce("targetcam:tick", "TargetCam face driver stopped: " + e.Message); Stop("tick error"); }
        }

        void Tick(bool force)
        {
            if (stopped) return;
            float now = Time.timeSinceLevelLoad;
            if (!force && !SU34TargetCamFaceLogic.Due(now, last, SU34TargetCamFaceLogic.Period)) return;
            last = now;
            bool tcAlive = tc != null, rAlive = face != null;
            if (!SU34TargetCamFaceLogic.KeepDriving(tcAlive, rAlive, rAlive && Ours(Slot0(face))))
            {
                Stop(!tcAlive ? "TargetCam destroyed" : !rAlive ? "renderer gone" : "renderer shows " + (Slot0(face) != null ? Slot0(face).name : "null") + " (native BSOD on detach)");
                return;
            }
            bool on = cam != null && cam.enabled;
            Color col = Black;
            var tm = on ? TacMaterial() : null;
            var src = SU34TargetCamFaceLogic.Source(on, tm != null);
            if (src == SU34FaceSource.TacScreen) col = tm.GetColor(EmissionColor);
            else if (src == SU34FaceSource.Rule)
            {
                RuleInputs(out float tod, out bool pp);
                col = Color.white * SU34TargetCamFaceLogic.RuleFactor(tod, pp);
            }
            live.SetColor(EmissionColor, col);
            if (src != lastSource) { lastSource = src; SU34Log.Verbose("TargetCam face: camera " + (on ? "on" : "off") + ", emission from " + src + " (r " + col.r + ")."); }
        }

        /// <summary>The aircraft's TacScreen.screenMaterial (the native page the player's cockpit drew; null for an AI aircraft or before the page exists).</summary>
        Material TacMaterial()
        {
            if (cockpit == null || TacOf == null || TacMatOf == null) return null;
            var ts = TacOf(cockpit);
            if (ts == null) return null;
            var m = TacMatOf(ts);
            return m != null && m.HasProperty(EmissionColor) ? m : null;
        }

        /// <summary>Fallback inputs of the native rule: LevelInfo.timeOfDay and LevelInfo.PostProcessing (a Volume, read as a Behaviour).</summary>
        static void RuleInputs(out float timeOfDay, out bool postProcessing)
        {
            timeOfDay = 12f; postProcessing = true;
            var li = NetworkSceneSingleton<LevelInfo>.i;
            if (li == null) return;
            timeOfDay = li.timeOfDay;
            if (!postProcessingLooked) { postProcessingLooked = true; postProcessingField = SU34Reflect.FieldInfo(typeof(LevelInfo), "PostProcessing"); }
            if (postProcessingField != null && postProcessingField.GetValue(li) is Behaviour b && b != null) postProcessing = b.enabled;
        }

        /// <summary>Stop and drop: unsubscribe, built face back where ours is still shown, free the instance (never while it is shown).</summary>
        void Stop(string why)
        {
            if (stopped) return;
            stopped = true;
            try { if (tc != null && toggle != null) tc.onCamToggle -= toggle; } catch (Exception) { }
            try { matLedger.RestoreAll(Slot0, SetSlot0, Ours, out _); } catch (Exception) { }
            try { if (live != null && (face == null || Slot0(face) != live)) UnityEngine.Object.Destroy(live); } catch (Exception) { }
            SU34Log.Verbose("TargetCam face driver stopped: " + why + ".");
            tc = null; cam = null; face = null; live = null; aircraft = null; cockpit = null; toggle = null;
            try { enabled = false; if (!destroying) UnityEngine.Object.Destroy(this); } catch (Exception) { }
        }

        void OnDestroy()
        {
            destroying = true;
            try { Stop("destroyed"); } catch (Exception) { }
        }
    }
}
