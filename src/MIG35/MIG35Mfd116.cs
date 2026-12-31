// Use the existing aircraft's TacScreen, camera, Canvas and URP/Lit material.
// Only this pilot's two mesh instances and their property blocks select the
// pages. There is no duplicated avionics simulation or global cursor capture.
using System;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using NuclearOption.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static MIG35.Runtime.MIG35MfdLayout116;
using Key = MIG35.Runtime.MIG35MfdLayout116.Key;

namespace MIG35.Runtime
{
    [DefaultExecutionOrder(100)]
    internal sealed class MIG35Mfd116 : MonoBehaviour
    {
        static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        static readonly int Atlas = Shader.PropertyToID("_EmissionMap");
        static readonly Vector3 Up = new Vector3(0f, .834251f, .551385f);
        static readonly Vector3 Normal = new Vector3(0f, .551385f, -.834251f);
        // Switch caps, in cockpit-local metres. Hit and its page definitions
        // stay in their reference frame, scaled equally along both axes.
        static readonly Vector3 ButtonPlane = new Vector3(0f, -.088f, .520f) + Normal * .012f;
        static MIG35Mfd116 active;
        static ConfigEntry<KeyCode> modifier, click, confirm;
        static ConfigEntry<bool> highResolution;
        readonly State state = new State();
        readonly Face[] faces = new Face[2];
        readonly TextMeshProUGUI[] labels = new TextMeshProUGUI[4];
        readonly string[] savedText = new string[4];
        Aircraft aircraft;
        Transform targetFeed, landingFeed;
        Camera uiCamera;
        CanvasScaler scaler;
        Canvas canvas;
        RenderTexture stock, high;
        Material sourceMaterial;
        float stockScale, refreshTime, deadline;
        bool ready, cursor, glass;
        Key underCursor;
        int side;
        Vector2 pointer;

        internal static void Configure(ConfigFile config)
        {
            modifier = config.Bind("MFD", "Hold", KeyCode.RightAlt,
                "Hold while in cockpit view to select MFD keys. LeftBracket and RightBracket cycle pages, Backspace resets both.");
            click = config.Bind("MFD", "Click", KeyCode.Mouse3,
                "First side button by default. Pick an unassigned mouse button (e.g. Mouse2 for middle), or None to use only the keyboard. Existing game bindings still operate.");
            confirm = config.Bind("MFD", "Confirm", KeyCode.Backslash,
                "Keyboard alternative to clicking the key under the reticle.");
            highResolution = config.Bind("MFD", "DoubleResolution", true,
                "Draw the local pilot's existing tactical UI at 2048 x 1024. Disable to retain the stock 1024 x 512 resolution.");
        }

        internal static void Bind(Aircraft a)
        {
            if (!Plugin.Owned(a) || !a.cockpit || a.disabled || a.HasEjected()) return;
            if (active && active.aircraft == a) return;
            // Camera entry can run before AttachToAircraft has propagated.
            // Only the followed cockpit can wait for local ownership, and no
            // UI is changed until GameManager confirms it belongs to us.
            if (!GameManager.GetLocalAircraft(out var local) || local != a)
            {
                var csm = SceneSingleton<CameraStateManager>.i;
                if (!csm || csm.followingUnit != a || active) return;
            }
            var panel = a.cockpit.transform.Find("MIG35_Visual_cockpit");
            if (!panel) return;
            Restore();
            var driver = panel.gameObject.AddComponent<MIG35Mfd116>();
            driver.aircraft = a;
            driver.deadline = Time.unscaledTime + 5;
            active = driver;
        }

        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetCockpitRenderers))]
        static class Reenter
        {
            static void Postfix(Aircraft __instance, bool __0)
            {
                if (!__0) return;
                try { Bind(__instance); }
                catch (Exception e) { Plugin.Log.LogWarning("MiG-35 MFD camera entry: " + e); }
            }
        }

        void Setup(TacScreen screen)
        {
            canvas = screen.GetComponentInChildren<Canvas>(true);
            if (!canvas || !canvas.worldCamera || !canvas.transform.Find("MIG35_LeftTacticalPage") ||
                !canvas.transform.Find("MIG35_RightSystemsPage"))
                throw new InvalidOperationException("Twin native pages unavailable");
            uiCamera = canvas.worldCamera;
            stock = uiCamera.targetTexture;
            if (!stock || stock.width != 1024 || stock.height != 512) throw new InvalidOperationException("Unexpected native atlas");
            sourceMaterial = AccessTools.Field(typeof(TacScreen), "screenMaterial")?.GetValue(screen) as Material;
            if (!sourceMaterial || !sourceMaterial.HasProperty(Emission) || sourceMaterial.GetTexture(Atlas) != stock)
                throw new InvalidOperationException("Native screen material is not bound to the camera");
            for (int i=0; i<2; i++)
                faces[i] = new Face(transform.Find("MFD_Display_" + (i+1)), i);
            SetupShortcuts(canvas.transform.Find("MIG35_LeftTacticalPage"));
            scaler = canvas.GetComponent<CanvasScaler>();
            if (highResolution != null && highResolution.Value && scaler && scaler.isActiveAndEnabled &&
                scaler.uiScaleMode == CanvasScaler.ScaleMode.ConstantPixelSize && SystemInfo.maxTextureSize >= 2048)
            {
                stockScale = scaler.scaleFactor;
                TryHighResolution();
            }
            UpdateFaces();
            ready = true;
            Plugin.Log.LogInfo("MiG-35 twin native displays online, " + uiCamera.targetTexture.width + " x " + uiCamera.targetTexture.height);
        }

        void SetupShortcuts(Transform nav)
        {
            targetFeed = nav.Find("TargetCam");
            // By day the display lights its page twice as bright as white: a sky picture would wash out.
            if (targetFeed) foreach (var picture in targetFeed.GetComponentsInChildren<RawImage>(true)) picture.color = new Color(.55f, .55f, .55f, 1f);
            landingFeed = nav.Find("LandingCam");
            if (!targetFeed || !landingFeed) return;
            for (int i=0; i<labels.Length; i++)
            {
                var t = nav.Find("leftButtons/button" + (i == 0 ? "" : " (" + i + ")") + "/text");
                if (!t || !t.TryGetComponent(out labels[i])) return;
                savedText[i] = labels[i].text;
            }
            glass = true;
            for (int i=0; i<labels.Length; i++)
                labels[i].text = Shortcuts[i].ToString().ToUpperInvariant();
        }

        void TryHighResolution()
        {
            try
            {
                if (!high)
                {
                    var desc = stock.descriptor;
                    desc.width = 2048;
                    desc.height = 1024;
                    high = new RenderTexture(desc) { name="MIG35_MFD116", filterMode=FilterMode.Bilinear, wrapMode=TextureWrapMode.Clamp };
                }
                if (high.Create())
                {
                    uiCamera.targetTexture = high;
                    scaler.scaleFactor = canvas.scaleFactor = stockScale * 2;
                    return;
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("MiG-35 MFD retaining native resolution. " + e); }
            ReleaseHigh();
        }

        void UpdateFaces()
        {
            Color native = sourceMaterial.GetColor(Emission);
            for (int i=0; i<2; i++)
                faces[i].Display(state.View[i], high ? high : stock, native * (state.Light[i] * .25f));
            refreshTime = Time.unscaledTime + .05f;
        }

        void LateUpdate()
        {
            if (active != this) return;
            try
            {
                cursor = false;
                if (!aircraft || !aircraft.cockpit || aircraft.disabled || aircraft.HasEjected())
                { Stop(null); return; }
                bool localOwner = GameManager.GetLocalAircraft(out var local) && local == aircraft;
                if (!ready)
                {
                    if (Time.unscaledTime >= deadline) { Stop(null); return; }
                    if (!localOwner || Time.unscaledTime < refreshTime) return;
                    refreshTime = Time.unscaledTime + .1f;
                    var screen = aircraft.cockpit.GetComponentInChildren<TacScreen>(true);
                    if (!screen) screen = aircraft.GetComponentInChildren<TacScreen>(true);
                    if (!screen) return;
                    Setup(screen);
                }
                if (!localOwner || !uiCamera || !sourceMaterial || !stock) { Stop(null); return; }
                var csm = SceneSingleton<CameraStateManager>.i;
                if (!csm || csm.followingUnit != aircraft || csm.currentState != csm.cockpitState) return;
                if (high && !high.IsCreated()) { TryHighResolution(); refreshTime = 0; }
                if (Time.unscaledTime >= refreshTime) UpdateFaces();
                if (modifier == null || modifier.Value == KeyCode.None || !Input.GetKey(modifier.Value) ||
                    !Application.isFocused || !GameManager.flightControlsEnabled || DynamicMap.mapMaximized ||
                    InputFieldChecker.InsideInputField || RadialMenuMain.IsInUse() || LeaderboardMenu.IsOpen() ||
                    CursorManager.GetFlags() != CursorFlags.None || Time.timeScale <= 0) return;
                var camera = csm.cockpitCamRender && csm.cockpitCamRender.enabled ? csm.cockpitCamRender : csm.mainCamera;
                if (!camera) return;
                // Use the existing mouse when unlocked. Free-look provides a
                // pointing direction when the game's cursor is locked.
                pointer = Cursor.lockState == CursorLockMode.Locked ? camera.pixelRect.center : (Vector2)Input.mousePosition;
                if (!camera.pixelRect.Contains(pointer)) return;
                cursor = true;
                underCursor = Pick(camera.ScreenPointToRay(pointer), out side);
                if (Input.GetKeyDown(KeyCode.Backspace)) Select(0, Key.Both);
                else if (Input.GetKeyDown(KeyCode.LeftBracket)) Select(0, Key.Next);
                else if (Input.GetKeyDown(KeyCode.RightBracket)) Select(1, Key.Next);
                else if (underCursor != Key.None &&
                    ((click.Value != KeyCode.None && Input.GetKeyDown(click.Value)) ||
                     (confirm.Value != KeyCode.None && Input.GetKeyDown(confirm.Value))))
                    Select(side, underCursor);
            }
            catch (Exception e) { Stop(e); }
        }

        Key Pick(Ray ray, out int index)
        {
            index = 0;
            var from = transform.InverseTransformPoint(ray.origin) - ButtonPlane;
            var dir = transform.InverseTransformDirection(ray.direction);
            float cos = Vector3.Dot(dir, Normal);
            if (cos > -.1f) return Key.None;
            float t = -Vector3.Dot(from, Normal) / cos;
            if (t <= 0 || t > 2) return Key.None;
            var point = from + t * dir;
            index = point.x > 0 ? 1 : 0;
            var key = Hit((point.x - (index == 0 ? -.286f : .286f))/.64f, Vector3.Dot(point, Up)/.64f);
            if (key != Key.None || !glass || state.View[index] != Page.Nav ||
                !targetFeed || !landingFeed || targetFeed.gameObject.activeInHierarchy || landingFeed.gameObject.activeInHierarchy)
                return key;
            return faces[index].PickGlass(ray);
        }

        void Select(int index, Key key)
        {
            state.Press(index, key);
            UpdateFaces();
        }

        // A small hollow pointer only while the modifier is down. All text,
        // symbols and pages stay on the native tactical display.
        void OnGUI()
        {
            if (!cursor || !ready || Event.current.type != EventType.Repaint) return;
            Color old = GUI.color;
            GUI.color = underCursor == Key.None ? Color.white : Color.green;
            float x = Mathf.Round(pointer.x), y = Mathf.Round(Screen.height-pointer.y);
            var tex = Texture2D.whiteTexture;
            GUI.DrawTexture(new Rect(x-5,y-5,10,1),tex);
            GUI.DrawTexture(new Rect(x-5,y+4,10,1),tex);
            GUI.DrawTexture(new Rect(x-5,y-4,1,8),tex);
            GUI.DrawTexture(new Rect(x+4,y-4,1,8),tex);
            GUI.color = old;
        }

        internal static void Restore() { if (active) active.Stop(null); }
        void OnDisable() { if (active == this) Stop(null); }
        void Stop(Exception error)
        {
            if (active == this) active = null;
            ready = cursor = false;
            if (glass)
                for (int i=0; i<labels.Length; i++)
                    if (labels[i]) labels[i].text = savedText[i];
            foreach (var face in faces) face?.Restore();
            ReleaseHigh();
            if (error != null) Plugin.Log.LogWarning("MiG-35 MFD control disabled, restoring native displays. " + error);
            Destroy(this);
        }
        void ReleaseHigh()
        {
            if (!high) return;
            if (uiCamera && uiCamera.targetTexture == high) uiCamera.targetTexture = stock;
            if (scaler) scaler.scaleFactor = stockScale;
            if (canvas) canvas.scaleFactor = stockScale;
            high.Release();
            Destroy(high);
            high = null;
        }

        sealed class Face
        {
            readonly MeshRenderer renderer;
            readonly MeshFilter filter;
            readonly Mesh source;
            readonly Mesh[] selections = new Mesh[(int)Page.Count];
            readonly MaterialPropertyBlock original = new MaterialPropertyBlock();
            readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
            readonly Vector3[] corners;

            internal Face(Transform t, int index)
            {
                if (!t || !t.TryGetComponent(out renderer) || !t.TryGetComponent(out filter))
                    throw new InvalidOperationException("Missing MFD " + index);
                source = filter.sharedMesh;
                if (!source || !source.isReadable || source.vertexCount != 4 || !renderer.sharedMaterial ||
                    !renderer.sharedMaterial.HasProperty(Atlas)) throw new InvalidOperationException("MFD source layout changed");
                var uv = source.uv;
                var v = source.vertices;
                corners = new Vector3[4];
                int mask = 0;
                for (int i=0; i<4; i++)
                {
                    float x = uv[i].x * 2 - index, y = (uv[i].y-.25f)/.75f;
                    int ix = Mathf.RoundToInt(x), iy = Mathf.RoundToInt(y);
                    if (ix<0 || ix>1 || iy<0 || iy>1 || Mathf.Abs(x-ix)>.001f || Mathf.Abs(y-iy)>.001f)
                        throw new InvalidOperationException("MFD UVs changed");
                    int k = iy*2 + ix;
                    corners[k] = v[i]; mask |= 1 << k;
                }
                if (mask != 15) throw new InvalidOperationException("Missing MFD corners");
                renderer.GetPropertyBlock(original);
                selections[index] = source;
            }

            internal void Display(Page page, Texture texture, Color color)
            {
                int i = (int)page;
                if (!selections[i]) selections[i] = Map(page);
                if (filter.sharedMesh != selections[i]) filter.sharedMesh = selections[i];
                renderer.GetPropertyBlock(block);
                block.SetTexture(Atlas, texture);
                block.SetColor(Emission, color);
                renderer.SetPropertyBlock(block);
            }

            // Follow the actual two triangles instead of treating the widened
            // bottom of the display as a perfect rectangle.
            internal Key PickGlass(Ray ray)
            {
                Transform t = filter.transform;
                var a = corners[0];
                var p = t.InverseTransformPoint(ray.origin) - a;
                var d = t.InverseTransformDirection(ray.direction);
                var up = corners[2] - a;
                var diagonal = corners[3] - a;
                var right = corners[1] - a;
                var n = Vector3.Cross(up, diagonal);
                float denominator = Vector3.Dot(n,d);
                if (Mathf.Abs(denominator) < 1e-10f) return Key.None;
                float distance = -Vector3.Dot(p,n) / denominator;
                if (distance <= 0) return Key.None;
                p += d * distance;
                // Barycentric UV on (bottom left, top left, top right)
                // or (bottom left, top right, bottom right).
                float Area(Vector3 b, Vector3 c) => Vector3.Dot(Vector3.Cross(b,c), n);
                float divider = Area(p, diagonal);
                if (divider >= 0)
                {
                    float scale = Area(up,diagonal);
                    float u = Area(up,p) / scale;
                    return Glass(u,u+divider/scale);
                }
                else
                {
                    float scale = Area(diagonal,right);
                    float v = Area(p,right) / scale;
                    return Glass(v-divider/scale,v);
                }
            }

            Mesh Map(Page page)
            {
                var cell = Crops[(int)page];
                bool full = page == Page.Nav || page == Page.Sys;
                var bl=corners[0]; var tl=corners[2]; var tr=corners[3]; var br=corners[1];
                var vertices = new Vector3[full ? 4 : 20];
                var uvs = new Vector2[vertices.Length];
                var indices = new int[full ? 6 : 30];
                void Quad(int n, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
                {
                    int j = n*4, k=n*6;
                    vertices[j]=a; vertices[j+1]=b; vertices[j+2]=c; vertices[j+3]=d;
                    indices[k]=j; indices[k+1]=j+1; indices[k+2]=j+2;
                    indices[k+3]=j; indices[k+4]=j+2; indices[k+5]=j+3;
                    for (int q=j;q<j+4;q++) uvs[q]=new Vector2(.5f,.1f);
                }
                if (full) Quad(0,bl,tl,tr,br);
                else
                {
                    // Inscribe an orthogonal, aspect-correct image in the
                    // trapezoid. The stock faces have a uniform 100x scale.
                    var x = (tr-tl).normalized;
                    float left = Mathf.Max(0,Vector3.Dot(bl-tl,x));
                    float right = Mathf.Min((tr-tl).magnitude,Vector3.Dot(br-tl,x));
                    var top = tl + x * ((left + right)*.5f);
                    var down = Vector3.ProjectOnPlane(bl-tl,x);
                    var center = top + down*.5f;
                    // Leave 0.1 mm on either side to avoid degenerate seams.
                    cell.Fit(right-left-.000002f, down.magnitude-.000002f, out float w, out float h);
                    var dx = x * (w*.5f);
                    var dy = down.normalized * (h*.5f);
                    var a=center-dx+dy; var b=center-dx-dy; var c=center+dx-dy; var d=center+dx+dy;
                    Quad(0,a,b,c,d);
                    // All four margins sample a black texel below both pages.
                    Quad(1,bl,tl,b,a);
                    Quad(2,b,tl,tr,c);
                    Quad(3,d,c,tr,br);
                    Quad(4,bl,a,d,br);
                }
                float u0=cell.X/1024, v0=1-(cell.Y+cell.H)/512, u1=(cell.X+cell.W)/1024, v1=1-cell.Y/512;
                uvs[0]=new Vector2(u0,v0); uvs[1]=new Vector2(u0,v1);
                uvs[2]=new Vector2(u1,v1); uvs[3]=new Vector2(u1,v0);
                var mesh = new Mesh { name="MIG35 Local " + page, vertices=vertices, uv=uvs, triangles=indices };
                mesh.RecalculateNormals();
                return mesh;
            }
            internal void Restore()
            {
                if (filter) filter.sharedMesh = source;
                if (renderer) renderer.SetPropertyBlock(original.isEmpty ? null : original);
                foreach (var mesh in selections) if (mesh && mesh != source) Destroy(mesh);
            }
        }
    }
}
