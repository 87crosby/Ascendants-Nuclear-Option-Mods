using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;
using C = Mi26.Mi26Constants;

namespace Mi26
{
    [DefaultExecutionOrder(-32000)]
    public sealed class OriginalRendererMask : MonoBehaviour
    {
        public Renderer[] originals;
        void Awake()
        {
            foreach (var render in originals)
                if (render) render.forceRenderingOff = true;
        }
    }

    // Mi-26T2 airframe on the AttackHelo1 donor (DESIGN.md 2-7). Every contract number comes from Mi26Constants.
    // Art coordinates in airframe.json are X starboard, Y forward, Z up; the .game/.hulls writers already map to
    // Unity order (x, z, y), so World() takes Unity-ordered art vectors and ArtWorld() takes airframe.json vectors.
    internal sealed class Airframe
    {
        internal const float RootHeight = C.Frame.RootHeight;
        internal const string TailRotorHubName = "MI26_TailRotorHub";
        internal const string SkidPivotName = "MI26_SkidPivot";
        const string Template = "shoulder_L";

        readonly Aircraft aircraft;
        readonly Transform root;
        readonly Dictionary<string, Transform> anchors = new Dictionary<string, Transform>(StringComparer.Ordinal);
        readonly Dictionary<string, Transform> wheels = new Dictionary<string, Transform>(StringComparer.Ordinal);
        readonly Dictionary<string, Transform[]> segments = new Dictionary<string, Transform[]>(StringComparer.Ordinal);
        readonly Dictionary<string, UnitPart> parts;                                   // by GameObject name
        readonly Dictionary<string, UnitPart> byArt = new Dictionary<string, UnitPart>(StringComparer.Ordinal);
        RotorShaft shaft;
        DuctedFan fan;
        Transform rotorHub;

        // Shaft tilts relative to the root: pitch + = shaft top forward (as mastTiltDegForward), roll + = shaft top to
        // starboard (art +X). Unity Euler(x, 0, z): +x tilts up toward +forward, -z tilts up toward +x.
        internal static Quaternion ArtShaftTilt => Quaternion.Euler(C.MainRotor.MastTiltDegForward, 0f, 0f);
        internal static Quaternion PhysicsShaftTilt =>
            Quaternion.Euler((float)C.MainRotor.PhysicsShaftTiltPitchDeg, 0f, -(float)C.MainRotor.PhysicsShaftTiltRollDeg);

        // Rotating main-rotor art owners (the hub rotator and everything under it: blade hinges, spans, segments).
        internal bool FollowsPhysicsShaft(Transform anchor) => rotorHub && anchor && (anchor == rotorHub || anchor.IsChildOf(rotorHub));

        // Art -> physics rotor frame: rotate a world point/direction drawn on the 4 deg art shaft about the hub centre onto
        // the physics shaft (identity when the physics tilt equals the art tilt).
        internal Quaternion ArtToPhysicsRotor => root.rotation * PhysicsShaftTilt * Quaternion.Inverse(ArtShaftTilt) * Quaternion.Inverse(root.rotation);
        internal Vector3 PhysicsRotorPoint(Vector3 world)
        {
            var hubWorld = ArtWorld(C.MainRotor.HubCentre);
            return hubWorld + ArtToPhysicsRotor * (world - hubWorld);
        }

        internal Airframe(Aircraft aircraft)
        {
            this.aircraft = aircraft;
            root = aircraft.transform;
            parts = aircraft.GetComponentsInChildren<UnitPart>(true).ToDictionary(p => p.name);
        }

        internal static Vector3 U(Vector3 art) => new Vector3(art.x, art.z, art.y);
        internal static Vector3 Local(Vector3 unityArt) => unityArt - RootHeight * Vector3.up;
        internal Vector3 World(Vector3 unityArt) => root.TransformPoint(Local(unityArt));
        internal Vector3 ArtWorld(Vector3 jsonArt) => World(U(jsonArt));
        internal Vector3 ArtDir(Vector3 jsonDir) => root.TransformDirection(U(jsonDir)).normalized;
        internal Transform Root => root;

        // Art/owner name -> UnitPart (art names from airframe.json parts[].name; native GameObject names also accepted).
        internal UnitPart PartByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (byArt.TryGetValue(name, out var p)) return p;
            return parts.TryGetValue(name, out p) ? p : null;
        }

        static string GameObjectName(C.Part row, Aircraft aircraft) =>
            row.Native == "root" ? aircraft.name :
            row.Native.StartsWith("clone:", StringComparison.Ordinal) ? row.Name : row.Native;

        internal Transform Owner(string owner, string motion)
        {
            if (motion == "Wheel" && wheels.TryGetValue(owner, out var wheel)) return wheel;
            if (motion == "Skid" && anchors.TryGetValue(SkidPivotName, out var skid)) return skid;
            if (motion != null && motion.StartsWith("TailRotor", StringComparison.Ordinal) && anchors.TryGetValue("TailRotorHub", out var tr)) return tr;
            if (anchors.TryGetValue(owner, out var anchor)) return anchor;
            throw new InvalidOperationException("Unknown mesh owner " + owner);
        }

        // Native damage and fire overlap queries call TryGetComponent<IDamageable>() directly
        // on the collider's GameObject, so every convex hull must live on its UnitPart.
        internal Transform ColliderOwner(string owner)
        {
            var part = PartByName(owner);
            if (part) return part.transform;
            throw new InvalidOperationException("Unknown hull owner " + owner);
        }

        internal Transform[] BladeSegments(string owner) => segments.TryGetValue(owner, out var s) ? s : null;

        internal static void ConfigureStatusDisplay(AircraftParameters parameters, GameObject holder)
        {
            if (!parameters || !parameters.StatusDisplay) return;
            var clone = Object.Instantiate(parameters.StatusDisplay, holder.transform, false);
            clone.name = "StatusDisplay_" + C.Identity.Key;
            // Native segments keep native GameObject names (DESIGN 2: code binds by name); only the root is renamed.
            foreach (var tf in clone.GetComponentsInChildren<Transform>(true))
                if (tf.name == C.Identity.Donor) tf.name = C.Identity.Key;
            parameters.StatusDisplay = clone;
            // statusDisplay.approach: one silhouette per airframe.json part from the art lane's atlas; on any failure the
            // native segments stay (statusDisplay fallback: native segments only + annunciators).
            Guard("Airframe.StatusSegments", () => BuildStatusSegments(clone));
        }

        // Mi26_status.png + Mi26_status.json (L4): atlas = x, y (rows down), w, h px; frame = x, y (from bottom-left), w, h
        // normalised in the plan frame (nose up). PartStatusDisplay binds partImage.gameObject.name == part GameObject name
        // (PartStatusDisplay.cs:31-41), so every image is named after its part's GameObject.
        static void BuildStatusSegments(GameObject display)
        {
            var status = display.GetComponent<StatusDisplay>();
            var atlasPath = System.IO.Path.Combine(Plugin.DirectoryPath, C.Identity.Files.StatusAtlas);
            var layoutPath = System.IO.Path.ChangeExtension(atlasPath, ".json");
            if (!status || !System.IO.File.Exists(atlasPath) || !System.IO.File.Exists(layoutPath))
            {
                Plugin.Log("MI26 status display: atlas missing, native segments kept (fallback)");
                return;
            }
            var layout = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(layoutPath));
            var atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "Mi26_status", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            if (!atlas.LoadImage(System.IO.File.ReadAllBytes(atlasPath), false)) throw new InvalidOperationException("bad " + atlasPath);
            atlas.hideFlags = HideFlags.DontUnloadUnusedAsset;
            var framePx = layout["framePixels"].Select(v => (int)v).ToArray();
            var jsonParts = (Newtonsoft.Json.Linq.JObject)layout["parts"];

            var old = Fields.Get<List<PartStatusDisplay>>(status, "statusDisplays") ?? new List<PartStatusDisplay>();
            var template = old.FirstOrDefault(d => d != null && d.partImage);
            var background = Fields.Get<UnityEngine.UI.Image>(status, "aircraftBackground");
            if (template == null || !background) throw new InvalidOperationException("donor status display has no segments");
            var thresholds = old.Where(d => d != null && d.partImage).GroupBy(d => d.partImage.gameObject.name)
                .ToDictionary(g => g.Key, g => g.First().redStatusThreshold, StringComparer.Ordinal);

            // Plan-frame box inside the donor background rect (aspect kept, centred).
            var bgRect = background.rectTransform.sizeDelta;
            float aspect = (float)framePx[0] / framePx[1];
            var box = bgRect.x / bgRect.y > aspect ? new Vector2(bgRect.y * aspect, bgRect.y) : new Vector2(bgRect.x, bgRect.x / aspect);
            var frame = new GameObject("MI26_StatusFrame", typeof(RectTransform)).GetComponent<RectTransform>();
            frame.SetParent(background.transform, false);
            frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 0.5f);
            frame.anchoredPosition = Vector2.zero;
            frame.sizeDelta = box;
            try { FillStatusFrame(status, background, frame, atlas, framePx, jsonParts, old, template, thresholds); }
            catch
            {
                Object.DestroyImmediate(frame.gameObject);   // never leave unbound (always lit) images behind
                throw;
            }
        }

        static void FillStatusFrame(StatusDisplay status, UnityEngine.UI.Image background, RectTransform frame, Texture2D atlas,
            int[] framePx, Newtonsoft.Json.Linq.JObject jsonParts, List<PartStatusDisplay> old, PartStatusDisplay template,
            Dictionary<string, float> thresholds)
        {
            int[] Ints(Newtonsoft.Json.Linq.JToken t) => t.Select(v => (int)v).ToArray();
            float[] Floats(Newtonsoft.Json.Linq.JToken t) => t.Select(v => (float)v).ToArray();
            // Outline background: union of the part silhouettes, edge pixels full, fill faint (additive donor material).
            var src = atlas.GetPixels32();
            var union = new byte[framePx[0] * framePx[1]];
            var fresh = new List<PartStatusDisplay>();
            int made = 0;
            foreach (var row in C.Parts)
            {
                if (!(jsonParts[row.Name] is Newtonsoft.Json.Linq.JObject entry)) continue;
                var a = Ints(entry["atlas"]);
                var f = Floats(entry["frame"]);
                var rect = new Rect(a[0], atlas.height - a[1] - a[3], a[2], a[3]);
                var sprite = Sprite.Create(atlas, rect, new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
                sprite.name = "Mi26_status_" + row.Name;
                sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
                string goName = row.Native == "root" ? C.Identity.Key : row.Native.StartsWith("clone:", StringComparison.Ordinal) ? row.Name : row.Native;
                var go = new GameObject(goName, typeof(RectTransform), typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
                var rt = go.GetComponent<RectTransform>();
                rt.SetParent(frame, false);
                rt.anchorMin = new Vector2(f[0], f[1]);
                rt.anchorMax = new Vector2(f[0] + f[2], f[1] + f[3]);
                rt.offsetMin = rt.offsetMax = Vector2.zero;
                var image = go.GetComponent<UnityEngine.UI.Image>();
                image.sprite = sprite;
                image.material = template.partImage.material;
                image.color = template.partImage.color;
                image.raycastTarget = false;
                fresh.Add(new PartStatusDisplay
                {
                    partImage = image,
                    redStatusThreshold = thresholds.TryGetValue(goName, out var thr) ? thr : template.redStatusThreshold,
                });
                made++;
                int x0 = Mathf.RoundToInt(f[0] * framePx[0]), y0 = Mathf.RoundToInt(f[1] * framePx[1]);
                for (int y = 0; y < a[3]; y++)
                    for (int x = 0; x < a[2]; x++)
                    {
                        int fx = x0 + x, fy = y0 + y;
                        if (fx < 0 || fy < 0 || fx >= framePx[0] || fy >= framePx[1]) continue;
                        byte alpha = src[((int)rect.y + y) * atlas.width + (int)rect.x + x].a;
                        if (alpha > union[fy * framePx[0] + fx]) union[fy * framePx[0] + fx] = alpha;
                    }
            }
            if (made == 0) throw new InvalidOperationException("atlas layout has no airframe.json part");
            var outline = new Texture2D(framePx[0], framePx[1], TextureFormat.RGBA32, false) { name = "Mi26_status_outline", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[union.Length];
            for (int y = 0; y < framePx[1]; y++)
                for (int x = 0; x < framePx[0]; x++)
                {
                    int i = y * framePx[0] + x;
                    if (union[i] < 128) continue;
                    bool edge = x == 0 || y == 0 || x == framePx[0] - 1 || y == framePx[1] - 1 ||
                                union[i - 1] < 128 || union[i + 1] < 128 || union[i - framePx[0]] < 128 || union[i + framePx[0]] < 128;
                    px[i] = new Color32(255, 255, 255, edge ? (byte)255 : (byte)48);
                }
            outline.SetPixels32(px);
            outline.Apply(false, true);
            outline.hideFlags = HideFlags.DontUnloadUnusedAsset;
            atlas.Apply(false, true);

            // Donor silhouettes off (annunciators stay); background shows the Mi-26 outline with the donor material/fade.
            foreach (var d in old) if (d != null && d.partImage) d.partImage.gameObject.SetActive(false);
            var bgSprite = Sprite.Create(outline, new Rect(0, 0, framePx[0], framePx[1]), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            bgSprite.name = "Mi26_status_outline";
            bgSprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
            // The donor picture is placed by its pivot, the lower right corner of the box, and the game puts that pivot on the screen anchor; the parts
            // sit in the middle. Draw the outline on a layer of its own in the middle too, below the parts and the fire marks.
            var layer = new GameObject("outline", typeof(RectTransform), typeof(CanvasRenderer), typeof(UnityEngine.UI.Image)).GetComponent<UnityEngine.UI.Image>();
            layer.gameObject.layer = background.gameObject.layer;
            var area = layer.rectTransform;
            area.SetParent(background.transform, false);
            area.anchorMin = Vector2.zero; area.anchorMax = Vector2.one; area.offsetMin = area.offsetMax = Vector2.zero;
            area.SetAsFirstSibling();
            layer.material = background.material; layer.color = background.color; layer.raycastTarget = false;
            background.enabled = false;
            Fields.Set(status, "aircraftBackground", layer);
            background = layer;
            background.sprite = bgSprite;
            background.preserveAspect = true;
            frame.SetAsLastSibling();
            EngineMarks.Add(status, null, framePx[0], framePx[1], 16f, 394f);      // 16 pixels per metre, the origin of the aircraft in row 394
            Fields.Set(status, "statusDisplays", fresh);
            Plugin.Log("MI26 status display: " + made + " atlas segments (" + C.Parts.Length + " parts), donor segments hidden");
        }

        static void Guard(string where, Action action)
        {
            try { action(); }
            catch (Exception ex) { Plugin.Error(where, ex); }
        }

        internal void Build(Encyclopedia encyclopedia)
        {
            // Clear only cloned donor skins. Particle renderers, crew, and colliders retain
            // their own resources. forceRenderingOff alone is not serialized into a spawned copy.
            var originals = aircraft.GetComponentsInChildren<Renderer>(true)
                .Where(r => r is MeshRenderer || r is SkinnedMeshRenderer && !r.GetComponentInParent<Pilot>(true)).ToArray();
            foreach (var render in originals)
            {
                render.enabled = false;
                if (render.TryGetComponent<MeshFilter>(out var filter)) filter.sharedMesh = null;
                if (render is SkinnedMeshRenderer skinned) skinned.sharedMesh = null;
            }
            aircraft.gameObject.AddComponent<OriginalRendererMask>().originals = originals;
            foreach (var group in aircraft.GetComponentsInChildren<LODGroup>(true)) group.enabled = false;
            Fields.Set(aircraft, "cockpitRenderers", Array.Empty<Renderer>());
            Fields.Set(aircraft, "exteriorRenderers", Array.Empty<Renderer>());

            CreateClones();          // before any step touches shoulder_L (partTemplate.when)
            PlaceParts();
            foreach (var row in C.Parts) anchors[row.Name] = byArt[row.Name].transform;
            anchors["Body"] = root;
            // Skid motion group pivot (art.pivots.Skid); Mi26CargoGuard (L5b) rotates it about its local X.
            var skid = new GameObject(SkidPivotName).transform;
            skid.SetParent(byArt["TailSkid"].transform, false);
            skid.position = ArtWorld(C.Art.Pivots.Skid.P);
            skid.rotation = root.rotation;
            anchors[SkidPivotName] = skid;

            ConfigureRotor();
            ConfigureTailRotor();
            ConfigureGear();
            ConfigureCrew();
            Guard("ConfigureFlares", ConfigureFlares);
            Guard("ConfigureSensors", ConfigureSensors);
            DisableLeftovers();
            ConfigureEngines();
            ConfigureFuel();
            ConfigureFlight();
            Tune();
            aircraft.weaponManager.hardpointSets = Array.Empty<HardpointSet>();
            Guard("Mi26DamageSystems", InstallDamageSystems);

            var art = new Model(this, aircraft);
            art.Attach();
            Guard("ConfigureLights", ConfigureLights); // the lamps share their owners' newly built LOD groups
            Guard("RotorExposure", () => RotorExposure.AddTo(aircraft, art.Glass));
            art.BindColliders();

            Guard("Mi26Cargo.Build", () => Mi26Cargo.Build(aircraft, PartByName));
            Guard("Mi26Cockpit.Attach", () => Mi26Cockpit.Attach(aircraft, root));
            CapturePartComs();
            var test = aircraft.gameObject.AddComponent<Mi26SelfTest>();
            test.aircraft = aircraft;
        }

        // B2 fix 5: tooling CoM (Part.ColliderCom) of every part in its own frame, read by the physics postfixes (Mi26ComPin).
        // Runs last, after ConfigureRotor moved and tilted the mast part and every carrier sits at its contract place.
        void CapturePartComs()
        {
            var rows = C.Parts.Where(r => byArt.ContainsKey(r.Name)).ToArray();
            var pin = aircraft.gameObject.AddComponent<Mi26ComPin>();
            pin.artNames = rows.Select(r => r.Name).ToArray();
            pin.parts = rows.Select(r => byArt[r.Name]).ToArray();
            pin.localCom = rows.Select(r => byArt[r.Name].transform.InverseTransformPoint(ArtWorld(r.ColliderCom))).ToArray();
        }

        // ---------------------------------------------------------------- parts (DESIGN 2, 4.1)
        void CreateClones()
        {
            var template = parts[Template];
            foreach (var row in C.Parts)
            {
                if (!row.Native.StartsWith("clone:", StringComparison.Ordinal)) continue;
                var go = Object.Instantiate(template.gameObject, root, true);
                go.name = row.Name;
                for (int i = go.transform.childCount - 1; i >= 0; i--)
                    Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
                foreach (var comp in go.GetComponents<Component>())
                    if (!(comp is Transform) && !(comp is AeroPart) && !(comp is MeshCollider))
                        Object.DestroyImmediate(comp);
                var ap = go.GetComponent<AeroPart>();
                ap.parentUnit = aircraft;
                ap.dragArea = C.PartTemplate.CloneDragArea;   // partTemplate.dragAreaRule: natives keep the donor dragArea
                Fields.Set(ap, "liftNormal", null);
                Fields.Set(ap, "centerOfMass", null);
                Fields.Set(ap, "disintegrateObjects", Array.Empty<GameObject>());
                (Fields.Get<System.Collections.IList>(ap, "damageEffects"))?.Clear();
                Fields.Set(ap, "damageMaterial", null);
                foreach (var mc in go.GetComponents<MeshCollider>()) mc.sharedMesh = null;
                parts[row.Name] = ap;
            }
            foreach (var row in C.Parts)
            {
                var name = GameObjectName(row, aircraft);
                var part = row.Native == "root" ? root.GetComponent<UnitPart>() : parts.TryGetValue(name, out var p) ? p : null;
                if (!part) throw new InvalidOperationException("MI26 part " + row.Name + " has no carrier " + name);
                byArt[row.Name] = part;
            }
        }

        void PlaceParts()
        {
            // Flatten first so moving a parent never drags an already placed child, then re-parent in any order.
            var rootPart = byArt.Values.First(p => p.transform == root);
            foreach (var row in C.Parts)
            {
                var part = byArt[row.Name];
                if (part == rootPart) continue;
                part.transform.SetParent(root, true);
            }
            foreach (var row in C.Parts)
            {
                var part = byArt[row.Name];
                if (part == rootPart) continue;
                var tf = part.transform;
                var keep = tf.rotation;
                // F1 F-PIVOT: a part whose native hinge has no anchor (CargoRamp: AeroPart.SetHingeJoint anchor 0 / axis right,
                // AeroPart.cs:391, 400-401) pivots about its own origin, so the contract gives it Part.origin on the hinge line;
                // every other part keeps its centroid. Art, hulls, CoM pin and markers are built later from world points.
                tf.position = ArtWorld(row.OriginSpecified ? row.Origin : row.Centroid);
                // Native control surfaces and lift normals keep their native orientation; everything else is level.
                tf.rotation = part.GetComponent<ControlSurface>() ? keep : root.rotation;
            }
            foreach (var row in C.Parts)
            {
                var part = byArt[row.Name];
                if (part == rootPart || string.IsNullOrEmpty(row.Parent)) continue;
                part.transform.SetParent(byArt[row.Parent].transform, true);
            }
        }

        static ArmorProperties Armour(string cls)
        {
            var f = typeof(C.ArmourClasses).GetNestedType(Pascal(cls), BindingFlags.Public);
            if (f == null) throw new InvalidOperationException("Unknown armour class " + cls);
            float Get(string n) => Convert.ToSingle(f.GetField(n).GetValue(null));
            return new ArmorProperties
            {
                pierceArmor = Get("Pierce"),
                blastArmor = Get("Blast"),
                fireArmor = Get("Fire"),
                pierceTolerance = Get("PierceTol"),
                blastTolerance = Get("BlastTol"),
                fireTolerance = Get("FireTol"),
            };
        }

        static string Pascal(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        void Tune()
        {
            var rootPart = (AeroPart)root.GetComponent<UnitPart>();
            AudioClip tear = null;
            var tailJoints = ((AeroPart)parts["tail_F"]).Joints;
            if (tailJoints != null && tailJoints.Length > 0) tear = tailJoints[0].breakSound;
            var small = Fields.Get<GameObject[]>(parts["engine_L"], "disintegrationEffects") ?? Array.Empty<GameObject>();
            var med = Fields.Get<GameObject[]>(parts["tail_F"], "disintegrationEffects") ?? small;
            var lifting = new HashSet<string>(StringComparer.Ordinal) { "tailfin", "elevator_L", "elevator_R" };

            foreach (var row in C.Parts)
            {
                var ap = (AeroPart)byArt[row.Name];
                ap.mass = row.Mass;
                Fields.Set(ap, "baseMass", 0f);
                // B2 fix 5: the game aims rb.centerOfMass at this transform when set (AeroPart.CreateRB); keep it null on every
                // part so nothing undoes the Mi26ComPin pin.
                Fields.Set(ap, "centerOfMass", null);
                Fields.Set(ap, "structuralThreshold", (float)row.StructuralThreshold);
                var armour = Armour(row.Armour);
                armour.overpressureLimit = Fields.Get<ArmorProperties>(ap, "armorProperties").overpressureLimit;
                Fields.Set(ap, "armorProperties", armour);
                Fields.Set(ap, "criticalPart", row.Critical);
                Fields.Set(ap, "disintegrationEffects", row.Debris == "small" ? small : med);
                if (!lifting.Contains(ap.name))
                {
                    ap.SetWingArea(0f);
                    Fields.Set(ap, "liftNormal", null);
                }
                // Ramp and ClamshellL/R: joints [] (hinge is their only link, DESIGN 4.3).
                if (!row.HasJoint || ap == rootPart)
                {
                    ap.Joints = ap == rootPart ? Array.Empty<PartJoint>() : FallbackClamshellJoint(row, tear) ?? Array.Empty<PartJoint>();
                    continue;
                }
                var parent = byArt[row.Parent];
                var anchor = new GameObject(row.AnchorName).transform;
                anchor.SetParent(ap.transform, false);
                anchor.position = ArtWorld(row.Anchor);
                anchor.rotation = root.rotation;
                ap.Joints = new[]
                {
                    new PartJoint
                    {
                        connectedPart = parent,
                        tensor = null,
                        solverIterations = C.JointRule.SolverIterations,
                        breakForce = row.BreakForce,
                        breakTorque = row.BreakTorque,
                        anchor = anchor,
                        breakSound = tear,
                    }
                };
            }
        }

        // cargo.clamshellMechanism fallback (L5b request): the BayDoor then swings a non-part hinge child, so the leaf
        // part needs an ordinary PartJoint to its parent or complex physics drops it. The contract gives hinged leaves
        // no rating; the parent's own joint rating stands in (the leaf never tears off first). Off unless UseFallback.
        PartJoint[] FallbackClamshellJoint(C.Part row, AudioClip tear)
        {
            if (!CargoContract.ClamUseFallback) return null;
            int index = Array.FindIndex(C.Cargo.Clamshells, c => c.Part == row.Name);
            if (index < 0 || string.IsNullOrEmpty(row.Parent)) return null;
            var parentRow = C.Parts.First(p => p.Name == row.Parent);
            var anchor = new GameObject("MI26_JointAnchor_" + row.Name).transform;
            anchor.SetParent(byArt[row.Name].transform, false);
            anchor.position = ArtWorld(C.Cargo.Clamshells[index].HingeLine.P);
            anchor.rotation = root.rotation;
            Plugin.Log("MI26 clamshell fallback: " + row.Name + " fixed to " + row.Parent + " with the parent's joint rating");
            return new[]
            {
                new PartJoint
                {
                    connectedPart = byArt[row.Parent],
                    tensor = null,
                    solverIterations = C.JointRule.SolverIterations,
                    breakForce = parentRow.BreakForce,
                    breakTorque = parentRow.BreakTorque,
                    anchor = anchor,
                    breakSound = tear,
                }
            };
        }

        // ---------------------------------------------------------------- main rotor (DESIGN 3.1, 5)
        void ConfigureRotor()
        {
            var mast = parts["rotorhub"];
            shaft = mast.GetComponent<RotorShaft>();
            var hub = Fields.Get<Transform>(shaft, "hubRotator");
            mast.transform.position = ArtWorld(C.MainRotor.HubCentre);
            // RULINGS-SMOKE C7: the PHYSICS shaft (RotorShaft.xform = thrust/reaction axis, hub, blades, blade colliders) takes
            // mainRotor.physicsShaftTiltPitchDeg/RollDeg; the static mast art keeps the real mastTiltDegForward (art is written
            // in the aircraft frame, Model.ReadMesh) and the rotating hub/blade art is re-aimed onto the physics shaft
            // (PhysicsRotorPoint in Model.ReadMesh) so the blades sweep the physics disc without wobble.
            mast.transform.rotation = root.rotation * PhysicsShaftTilt;
            hub.localPosition = Vector3.zero;
            hub.localRotation = Quaternion.identity;
            rotorHub = hub;
            Fields.Set(shaft, "unitPart", mast);

            var rs = typeof(C.MainRotor.RotorShaft);
            foreach (var name in new[] { "bladeLength", "bladeMass", "flapSpringUp", "flapSpringDown", "flapDamp", "liftNumber",
                "stallAngle", "dragBase", "dragExponent", "washout", "foldSpeed", "hubRadius", "cyclicTravel", "collectiveTravel",
                "collectiveMin", "phaseLag", "yawCollective", "torqueLimit", "shaftFriction", "nominalPower", "nominalRPM",
                "maxInputRate", "VRSThreshold", "VRSStrength", "volume", "pitch" })
                Fields.Set(shaft, name, Convert.ToSingle(rs.GetField(Pascal(name)).GetValue(null)));
            Fields.Set(shaft, "frameSamples", C.MainRotor.RotorShaft.FrameSamples);
            Fields.Set(shaft, "radialSamples", C.MainRotor.RotorShaft.RadialSamples);
            Fields.Set(shaft, "detachOnEject", C.MainRotor.RotorShaft.DetachOnEject);
            Fields.Set(shaft, "turnDirection", (RotorShaft.TurnDirection)C.MainRotor.RotorShaft.TurnDirection);
            var hinges = Fields.Get<Array>(shaft, "rotorHinges");
            Fields.Set(shaft, "rotorHinges", Array.CreateInstance(hinges.GetType().GetElementType(), 0));
            shaft.gameObject.AddComponent<Mi26Inflow>().shaft = shaft;

            var donor = hub.GetComponentsInChildren<SwashRotor>(true).OrderBy(b => b.name, StringComparer.Ordinal).ToArray();
            if (donor.Length == 0) throw new InvalidOperationException("Donor rotor has no blades");
            int n = C.MainRotor.Blades;
            var blades = new SwashRotor[n];
            var mask = aircraft.GetComponent<OriginalRendererMask>();
            for (int i = 0; i < n; i++)
            {
                if (i < donor.Length) { blades[i] = donor[i]; continue; }
                var copy = Object.Instantiate(donor[i % donor.Length].hinge.gameObject, hub, false);
                copy.name = "hinge" + (i + 1);
                blades[i] = copy.GetComponentInChildren<SwashRotor>(true);
                blades[i].name = "blade" + (i + 1);
                mask.originals = mask.originals.Concat(copy.GetComponentsInChildren<MeshRenderer>(true)).ToArray();
            }
            Fields.Set(shaft, "rotors", blades);
            anchors["RotorHub"] = hub;
            int segs = C.MainRotor.Segments;
            for (int i = 0; i < n; i++)
            {
                var blade = blades[i];
                var turn = Quaternion.AngleAxis(90f - C.MainRotor.AzimuthsDeg[i], Vector3.up);
                blade.hinge.localRotation = turn;
                blade.hinge.localPosition = turn * Vector3.forward * C.MainRotor.HingeOffset;
                blade.transform.localPosition = Vector3.zero;
                blade.transform.localRotation = Quaternion.identity;
                blade.transform.localScale = Vector3.one;
                var box = blade.GetComponent<BoxCollider>();
                if (box)
                {
                    box.center = C.MainRotor.BladeCollider.Center;   // span-local frame (z along the blade)
                    box.size = C.MainRotor.BladeCollider.Size;
                }
                var chain = Enumerable.Range(1, segs).Select(k => blade.GetComponentsInChildren<Transform>(true)
                    .Single(t => t.name == "segment" + k)).ToArray();
                chain[0].localPosition = Vector3.zero;
                for (int j = 1; j < segs; j++) chain[j].localPosition = Vector3.forward * C.MainRotor.SegmentLength;
                string key = "Blade" + (i + 1);
                anchors[key] = chain[0];
                for (int j = 0; j < segs; j++) anchors[key + "." + j] = chain[j];
                segments[key] = chain;
            }
            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter, "rotorShaft", shaft);
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.rotorShafts = new[] { shaft };
        }

        // ---------------------------------------------------------------- tail rotor (DESIGN 3.2): native DuctedFan kept
        void ConfigureTailRotor()
        {
            var part = parts["tailrotor"];
            fan = part.GetComponent<DuctedFan>();
            var df = typeof(C.TailRotor.DuctedFan);
            foreach (var name in new[] { "gearing", "maxRPM", "rpmThreshold", "area", "nominalPower", "maxPower", "yawCoef",
                "responseTime", "spoolRate", "bladeDrag", "minThrust", "criticalDamageThreshold" })
                Fields.Set(fan, name, Convert.ToSingle(df.GetField(Pascal(name)).GetValue(null)));
            Fields.Set(fan, "isHeatSource", C.TailRotor.DuctedFan.IsHeatSource);
            Fields.Set(fan, "rotorShaft", shaft);
            Fields.Set(fan, "unitPart", part);
            Fields.Set(fan, "criticalParts", C.TailRotor.DuctedFan.CriticalParts.Select(PartByName).Where(p => p).ToArray());
            var hubPos = ArtWorld(C.TailRotor.DuctedFan.ThrustVector.Pos);
            var thrust = Fields.Get<Transform>(fan, "thrustVector");
            if (!thrust)
            {
                thrust = new GameObject("tailRotorThrustVector").transform;
                Fields.Set(fan, "thrustVector", thrust);
            }
            thrust.SetParent(part.transform, true);
            thrust.position = hubPos;
            thrust.rotation = Quaternion.LookRotation(ArtDir(C.TailRotor.DuctedFan.ThrustVector.Forward), root.up);
            var ir = Fields.Get<Transform>(fan, "IRTransform");
            if (ir) { ir.SetParent(part.transform, true); ir.position = hubPos; }

            var tailHub = new GameObject(TailRotorHubName).transform;
            tailHub.SetParent(part.transform, false);
            tailHub.position = ArtWorld(C.Art.Pivots.TailRotorHub.P);
            tailHub.rotation = root.rotation;
            anchors["TailRotorHub"] = tailHub;
            var visual = tailHub.gameObject.AddComponent<TailRotorVisual>();
            visual.fan = fan;
            visual.axis = U(C.Art.Pivots.TailRotorHub.Axis);

            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter, "tailRotor", fan);
            Fields.Set(filter, "tailRotorDist", C.TailRotor.ControlsFilter.TailRotorDist);
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.tailRotor = fan;
        }

        // ---------------------------------------------------------------- fixed gear (DESIGN 6)
        void ConfigureGear()
        {
            foreach (var gear in aircraft.GetComponentsInChildren<LandingGear>(true))
            {
                var hinge = Fields.Get<Transform>(gear, "gearHinge");
                bool nose = hinge.IsChildOf(parts["tailrotor"].transform);
                bool left = !nose && hinge.IsChildOf(parts["shoulder_L"].transform);
                string key = nose ? "GearN" : left ? "GearL" : "GearR";
                // gear.nose / gear.mainL / gear.mainR (mainR is the generator's X-mirror of mainL).
                var parent = (AeroPart)PartByName(nose ? C.Gear.Nose.AttachedPart : left ? C.Gear.MainL.AttachedPart : C.Gear.MainR.AttachedPart);
                Vector3 hingeArt = nose ? C.Gear.Nose.Hinge : left ? C.Gear.MainL.Hinge : C.Gear.MainR.Hinge;
                Vector3 axleArt = nose ? C.Gear.Nose.AxleStatic : left ? C.Gear.MainL.AxleStatic : C.Gear.MainR.AxleStatic;
                float sc = nose ? C.Gear.Nose.StaticCompression : left ? C.Gear.MainL.StaticCompression : C.Gear.MainR.StaticCompression;
                float travel = nose ? C.Gear.Nose.Travel : left ? C.Gear.MainL.Travel : C.Gear.MainR.Travel;
                float radius = nose ? C.Gear.Nose.WheelRadius : left ? C.Gear.MainL.WheelRadius : C.Gear.MainR.WheelRadius;
                var extended = ArtWorld(axleArt) - root.up * sc;    // gear.rules[0]

                hinge.SetParent(parent.transform, true);
                hinge.position = ArtWorld(hingeArt);
                hinge.rotation = root.rotation;
                Fields.Set(gear, "attachedPart", parent);
                var wheel = Fields.Get<Transform[]>(gear, "wheels")[0];
                gear.transform.position += extended - wheel.position;
                Fields.Set(gear, "wheelRadius", radius);
                Fields.Set(gear, "suspensionTravel", travel);
                Fields.Set(gear, "springRate", nose ? C.Gear.Nose.Spring : left ? C.Gear.MainL.Spring : C.Gear.MainR.Spring);
                Fields.Set(gear, "dampingRate", nose ? C.Gear.Nose.Damp : left ? C.Gear.MainL.Damp : C.Gear.MainR.Damp);
                Fields.Set(gear, "contactArea", nose ? C.Gear.Nose.ContactArea : left ? C.Gear.MainL.ContactArea : C.Gear.MainR.ContactArea);
                Fields.Set(gear, "maxCompression", nose ? C.Gear.Nose.MaxCompression : left ? C.Gear.MainL.MaxCompression : C.Gear.MainR.MaxCompression);
                var bump = Fields.Get<GameObject>(gear, "bumpStop").transform;
                bump.position = extended + bump.up * (travel - radius);
                // foldDegrees stays non-zero (LandingGear.cs:403,406 divides by it); Mi26GearLock keeps it extended.
                if (Mathf.Abs(Fields.Get<float>(gear, "foldDegrees")) < 1e-3f) Fields.Set(gear, "foldDegrees", 1f);
                anchors[key] = hinge;
                wheels[key] = wheel;
            }
        }

        // ---------------------------------------------------------------- crew (DESIGN 7.1)
        void ConfigureCrew()
        {
            var deck = parts["cockpit_R"];
            var donor = aircraft.pilots.ToList();
            var pilot0 = donor.FirstOrDefault(p => p.name == "pilot") ?? donor[0];
            var gunner = donor.FirstOrDefault(p => p.name == "gunner") ?? donor.Last();
            var crew = new List<Pilot>();
            foreach (var station in C.Crew.Stations)
            {
                if (station.Source == null || station.Source.StartsWith("art", StringComparison.Ordinal)) continue;
                Pilot pilot;
                if (station.Source.StartsWith("clone", StringComparison.Ordinal))
                {
                    var copy = Object.Instantiate(gunner.gameObject, deck.transform, true);
                    copy.name = "MI26_" + station.Seat;
                    pilot = copy.GetComponent<Pilot>();
                }
                else pilot = station.Source.EndsWith("gunner", StringComparison.Ordinal) ? gunner : pilot0;
                pilot.transform.SetParent(deck.transform, true);
                Fields.Set(pilot, "unitPart", deck);
                Fields.Set(pilot, "ejectionSeat", false);
                var eye = pilot.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "helmetCamPoint");
                if (eye) pilot.transform.position += ArtWorld(station.Eye) - eye.position;
                if (station.Camera && aircraft.cockpitViewPoint && !aircraft.cockpitViewPoint.IsChildOf(pilot.transform))
                    aircraft.cockpitViewPoint.position = ArtWorld(station.Eye);
                crew.Add(pilot);
            }
            aircraft.pilots = crew.ToArray();
        }

        // ---------------------------------------------------------------- lights (DESIGN 7.3)
        void ConfigureLights()
        {
            var manager = aircraft.GetComponentInChildren<NavLights>(true);
            var rows = Fields.Get<Array>(manager, "navLights");
            var list = new List<object>();
            object tail = null, port = null;
            foreach (var row in rows)
            {
                list.Add(row);
                var name = Fields.Get<Renderer>(row, "renderer").name;
                if (name == "taillight") tail = row;
                if (name == "navlight_L") port = row;
            }
            foreach (var spec in C.Lights)
            {
                if (!string.IsNullOrEmpty(spec.Native))
                {
                    var row = list.FirstOrDefault(r => Fields.Get<Renderer>(r, "renderer").name == spec.Native);
                    if (row == null) { Plugin.Error("Airframe.ConfigureLights", "Missing", "native light " + spec.Native); continue; }
                    PlaceLight(row, spec);
                }
                else if (tail != null && !string.IsNullOrEmpty(spec.Clone))
                {
                    var src = Fields.Get<Renderer>(tail, "renderer");
                    var twin = Object.Instantiate(src.gameObject, root, false);
                    twin.name = spec.Name;
                    var other = Activator.CreateInstance(tail.GetType(), true);
                    Fields.Set(other, "renderer", twin.GetComponent<Renderer>());
                    Fields.Set(other, "objects", twin.transform.childCount > 0 ? new[] { twin.transform.GetChild(0).gameObject } : Array.Empty<GameObject>());
                    // The white tail sprite is emissive in the material itself. Use the native red
                    // material on both beacons without modifying any shared donor material.
                    var beacon = spec.Colour == "red" && port != null;
                    if (beacon)
                    {
                        var red = Fields.Get<Renderer>(port, "renderer").GetComponentInChildren<ParticleSystemRenderer>(true);
                        var glow = twin.GetComponentInChildren<ParticleSystemRenderer>(true);
                        if (glow && red) glow.sharedMaterial = red.sharedMaterial;
                    }
                    Fields.Set(other, "litMaterial", Fields.Get<Material>(beacon ? port : tail, "litMaterial"));
                    Fields.Set(other, "controlState", Fields.Get<object>(tail, "controlState"));
                    PlaceLight(other, spec);
                    list.Add(other);
                }
            }
            var arr = Array.CreateInstance(rows.GetType().GetElementType(), list.Count);
            for (int i = 0; i < list.Count; i++) arr.SetValue(list[i], i);
            Fields.Set(manager, "navLights", arr);
        }

        // In art coordinates, match the lens centres and outer faces built in exterior.py.
        // The contract's original markers predate the fin cap, belly cut and raised ramp arch.
        static Vector3 LightSocket(C.Light spec, out Vector3 normal)
        {
            var centre = spec.Pos;
            normal = Vector3.forward; // art Z is up
            if (spec.RampLight)
            {
                centre.z = (float)C.HullSpecs.AftBody_Arch.Z[0];
                normal = Vector3.back;
            }
            else if (spec.Part == "Belly")
            {
                centre.y = C.CutPlanes.P_HOLD_A.P.y + .09f;
                centre.z = .60f;
                normal = Vector3.back;
            }
            else if (spec.Part == "FinTip") centre.z = C.Dimensions.Datums.Tail.FinTop.Pos.z;
            // Local skin normal at the side light station (exterior.skin_normal).
            else if (spec.Part == "HoldFwd") normal = new Vector3(Mathf.Sign(centre.x), .0012f, -.0154f).normalized;
            else if (spec.Part == "NoseBay") normal = new Vector3(.1f * Mathf.Sign(centre.x), .15f, -1f).normalized;
            return centre;
        }

        void PlaceLight(object row, C.Light spec)
        {
            var part = PartByName(spec.Part);
            var lamp = Fields.Get<Renderer>(row, "renderer").transform;
            var centre = LightSocket(spec, out var normal);
            var face = ArtWorld(centre + normal * (spec.RampLight ? .04f : .07f));
            var aim = spec.AimSpecified ? spec.Aim : normal;
            var rotation = Quaternion.LookRotation(ArtDir(aim), Mathf.Abs(aim.z) > .99f ? root.forward : root.up);
            lamp.SetParent(part.transform, false);
            lamp.localScale = Vector3.one;
            lamp.SetPositionAndRotation(ArtWorld(centre), rotation);
            Fields.Set(row, "part", part);

            // AttackHelo1's mesh pivots are at the parent parts' origins. Its visible sprites
            // and light components sit on children up to 1.35 m away. Keep the native switch
            // and detach callbacks, but register every emitter to the actual lens.
            var group = part.transform.Find(C.Identity.LodNodeName)?.GetComponent<LODGroup>();
            foreach (var ps in lamp.GetComponentsInChildren<ParticleSystem>(true))
            {
                ps.transform.SetPositionAndRotation(face, rotation);
                var main = ps.main;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.startSize = spec.RampLight ? .12f : .18f;
                var glow = ps.GetComponent<ParticleSystemRenderer>();
                if (!glow) continue;
                glow.minParticleSize = 0f; // no fixed screen-space dot at long range
                if (!group) continue;
                var lods = group.GetLODs();
                for (int i = 0; i < lods.Length; i++)
                    lods[i].renderers = lods[i].renderers.Concat(new Renderer[] { glow }).ToArray();
                group.SetLODs(lods);
            }
            foreach (var light in lamp.GetComponentsInChildren<Light>(true))
                light.transform.SetPositionAndRotation(face, rotation);
        }

        // ---------------------------------------------------------------- flares (UV-26 on HoldAft)
        void ConfigureFlares()
        {
            var flare = aircraft.GetComponentInChildren<FlareEjector>(true);
            if (!flare) return;
            flare.ammo = C.Countermeasures.Flares.Ammo;
            Fields.Set(flare, "ejectionGrouping", C.Countermeasures.Flares.EjectionGrouping);
            Fields.Set(flare, "ejectionVelocity", (float)C.Countermeasures.Flares.EjectionVelocity);
            var pts = Fields.Get<FlareEjector.EjectionPoint[]>(flare, "ejectionPoints") ?? Array.Empty<FlareEjector.EjectionPoint>();
            foreach (var spec in C.Countermeasures.Flares.Points)
            {
                var tf = aircraft.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == spec.Donor);
                if (!tf) { Plugin.Error("Airframe.ConfigureFlares", "Missing", "flare point " + spec.Donor); continue; }
                var part = PartByName(spec.Part);
                tf.SetParent(part.transform, true);
                tf.position = ArtWorld(spec.Pos);
                tf.rotation = Quaternion.LookRotation(ArtDir(spec.Dir), root.up);
                foreach (var ep in pts) if (ep != null && ep.transform == tf) ep.part = part;
            }
        }

        // ---------------------------------------------------------------- EO turret, weather radar, landing camera
        void ConfigureSensors()
        {
            var detector = aircraft.GetComponentInChildren<TargetDetector>(true);
            if (detector)
            {
                var scan = new GameObject("MI26_WeatherRadarScanner").transform;
                scan.SetParent(PartByName(C.Markers.TargetDetectorScanner.Part).transform, false);
                scan.position = ArtWorld(C.Markers.TargetDetectorScanner.Pos);
                scan.rotation = root.rotation;
                Fields.Set(detector, "scanner", scan);
            }
            var eo = PartByName(C.Markers.EoScanner.Part);
            var cam = eo.GetComponent<TargetCam>();
            var camForward = eo.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "targetCamForward");
            if (cam && camForward)
            {
                // Shift the donor camera pair together so its forward/rear geometry is kept.
                var delta = ArtWorld(C.Markers.EoScanner.Pos) - camForward.position;
                foreach (var tf in eo.GetComponentsInChildren<Transform>(true))
                    if (tf.name.StartsWith("targetCam", StringComparison.Ordinal)) tf.position += delta;
                // Behind the hold the hull hides everything astern, so the rear view starts under the tail boom.
                var astern = Fields.Get<Transform>(cam, "camMountRear");
                if (astern) astern.position = root.TransformPoint(new Vector3(0f, -1.1f, -16.5f));
            }
            var landing = eo.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "landingCam");
            if (landing)
            {
                landing.position = ArtWorld(C.Markers.LandingCam.Pos);
                landing.rotation = Quaternion.LookRotation(ArtDir(C.Markers.LandingCam.Dir), root.up);
            }
        }

        void DisableLeftovers()
        {
            var turretMount = parts["turretMount"];
            foreach (var t in turretMount.GetComponentsInChildren<Turret>(true)) t.gameObject.SetActive(false);
            foreach (var d in aircraft.GetComponentsInChildren<LaserDesignator>(true)) d.enabled = false;
            foreach (var door in aircraft.GetComponentsInChildren<BayDoor>(true))
            {
                var top = door.transform.parent && door.transform.parent.name.StartsWith("weaponDoorHinge", StringComparison.Ordinal) ? door.transform.parent : door.transform;
                top.gameObject.SetActive(false);
            }
            var canopy = parts["canopyframe"].GetComponent<Canopy>();
            if (canopy)
            {
                canopy.attachedPart = (AeroPart)parts["canopyframe"];
                canopy.ejectionTransform = null;
                Fields.Set(canopy, "glassRenderers", Array.Empty<Renderer>());
                var hinges = Fields.Get<Array>(canopy, "canopyHinges");
                if (hinges != null) Fields.Set(canopy, "canopyHinges", Array.CreateInstance(hinges.GetType().GetElementType(), 0));
            }
        }

        // ---------------------------------------------------------------- engines and fuel (DESIGN 3.3, 4.2)
        void ConfigureEngines()
        {
            var te = typeof(C.Engines.TurbineEngine);
            foreach (var engine in aircraft.GetComponentsInChildren<TurbineEngine>(true))
            {
                bool left = engine.gameObject.name == "engine_L";
                foreach (var name in new[] { "maxPower", "maxRPM", "minRPM", "spoolUpTime", "startupTime", "maxFuelConsumption",
                    "IRMin", "IRMax", "criticalDamageThreshold" })
                    Fields.Set(engine, name, Convert.ToSingle(te.GetField(Pascal(name)).GetValue(null)));
                var fail = Fields.Get<Transform>(engine, "failureTransform");
                if (fail) { fail.SetParent(engine.transform, true); fail.position = ArtWorld(left ? C.Engines.Fx.FailureTransform.L : C.Engines.Fx.FailureTransform.R); }
                var irPos = ArtWorld(left ? C.Engines.Fx.IRSource.L : C.Engines.Fx.IRSource.R);
                // engines.fx.IRSource.dir is prose; aim from the engine centre through the IR source (outboard, aft).
                var irDir = ArtDir(left ? C.Engines.Fx.IRSource.L - C.Engines.Positions.EngineL : C.Engines.Fx.IRSource.R - C.Engines.Positions.EngineR);
                var ir = Fields.Get<Transform>(engine, "IRSourceTransform");
                if (ir) { ir.SetParent(PartByName(left ? "ExhaustL" : "ExhaustR").transform, true); ir.position = irPos; ir.rotation = Quaternion.LookRotation(irDir, root.up); }
                var hazes = Fields.Get<ParticleSystem[]>(engine, "heatHazeParticles");
                if (hazes != null)
                    foreach (var ps in hazes)
                        if (ps) { ps.transform.SetParent(PartByName(left ? "ExhaustL" : "ExhaustR").transform, true); ps.transform.position = irPos; ps.transform.rotation = Quaternion.LookRotation(irDir, root.up); }
            }
            var transmission = aircraft.GetComponentInChildren<Transmission>(true);
            if (transmission) Fields.Set(transmission, "governorSmoothing", C.Transmission.GovernorSmoothing);
        }

        void ConfigureFuel()
        {
            var rootTank = root.GetComponent<FuelTank>();
            var serialized = typeof(FuelTank).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(f => f.IsPublic || f.IsDefined(typeof(SerializeField), false)).ToArray();
            foreach (var spec in C.Fuel.Tanks)
            {
                var part = PartByName(spec.Part);
                var tank = part.GetComponent<FuelTank>();
                if (!tank)
                {
                    tank = part.gameObject.AddComponent<FuelTank>();
                    foreach (var f in serialized) f.SetValue(tank, f.GetValue(rootTank));
                }
                Fields.Set(tank, "part", part);
                Fields.Set(tank, "fuelCapacity", (float)spec.Kg);
                Fields.Set(tank, "leakThreshold", (float)C.Fuel.LeakThreshold);
                Fields.Set(tank, "ignitionPierceMin", (float)C.Fuel.IgnitionPierceMin);
                Fields.Set(tank, "ignitionBlastMin", (float)C.Fuel.IgnitionBlastMin);
            }
        }

        // ---------------------------------------------------------------- flight parameters (DESIGN 3.4)
        void ConfigureFlight()
        {
            var p = aircraft.definition.aircraftParameters;
            var ap = typeof(C.Flight.AircraftParameters);
            foreach (var name in new[] { "maxSpeed", "aircraftGLimit", "minimumRadarAlt", "hoverTiltFactor", "cruiseThrottle",
                "approachSpeed", "landingSpeed", "turningRadius" })
                Fields.Set(p, name, Convert.ToSingle(ap.GetField(Pascal(name)).GetValue(null)));
            p.verticalLanding = C.Flight.AircraftParameters.VerticalLanding;
            p.DefaultFuelLevel = C.Fuel.DefaultFuelLevel;

            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter, "minAlt", (float)C.Flight.HeloControlsFilter.MinAlt);
            var fbw = Fields.Get<object>(filter, "heloFlyByWire");
            if (fbw != null)
            {
                Fields.Set(fbw, "maxAngularVel", C.Flight.HeloControlsFilter.MaxAngularVel);
                Fields.Set(fbw, "gLimit", C.Flight.HeloControlsFilter.GLimit);
            }
            var hover = Fields.Get<object>(filter, "autoHover");
            if (hover != null)
            {
                Fields.Set(hover, "hoverBaseThrottle", C.Flight.HeloControlsFilter.AutoHover.HoverBaseThrottle);
                Fields.Set(hover, "maxSpeed", (float)C.Flight.HeloControlsFilter.AutoHover.MaxSpeed);
            }
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            Fields.Set(autopilot, "maxTilt", C.Flight.AutopilotHelo.MaxTilt);
            Fields.Set(autopilot, "compoundHelo", C.Flight.AutopilotHelo.CompoundHelo);
            var hc = Fields.Get<object>(autopilot, "hoverController");
            if (hc != null) Fields.Set(hc, "hoverThrottle", C.Flight.AutopilotHelo.HoverThrottle);
        }

        // ---------------------------------------------------------------- damage systems (DESIGN 4, 7.3)
        void InstallDamageSystems()
        {
            var sys = aircraft.gameObject.AddComponent<Mi26DamageSystems>();
            sys.aircraft = aircraft;
            sys.bodyPart = byArt["HoldMid"];
            sys.deckPart = byArt["FlightDeck"];
            sys.glazingPart = byArt["Glazing"];
            sys.noseBayPart = byArt["NoseBay"];
            sys.radomePart = byArt["Radome"];
            sys.eoPart = byArt["EOTurret"];
            sys.enginePartL = byArt["EngineL"];
            sys.enginePartR = byArt["EngineR"];
            sys.exhaustL = byArt["ExhaustL"];
            sys.exhaustR = byArt["ExhaustR"];
            sys.rotorMastPart = byArt["RotorMast"];
            sys.podL = byArt["VitebskL"];
            sys.podR = byArt["VitebskR"];
            sys.holdAft = byArt["HoldAft"];
            sys.boomMid = byArt["TailBoomMid"];
            sys.tailRotorPart = byArt["TailRotor"];
            sys.gearboxPart = byArt["GearboxFairing"];
            sys.engineL = parts["engine_L"].GetComponent<TurbineEngine>();
            sys.engineR = parts["engine_R"].GetComponent<TurbineEngine>();
            sys.shafts = new[] { shaft };
            sys.jammer = root.GetComponent<RadarJammer>();
            sys.targetDetector = aircraft.GetComponentInChildren<TargetDetector>(true);
            sys.flareEjector = aircraft.GetComponentInChildren<FlareEjector>(true);
        }
    }
}
