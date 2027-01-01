// PB264PayloadBuilder: constructs certified PB264_* internal bomb-bay WeaponMounts from PB264PayloadCatalog.g.cs.
// Every round clones one clean MountedMissile from a Stock 0.35.4 or Armory 2.7.2 donor (zero mutation of shared assets),
// keeps the MountedMissile root at Quaternion.identity / Vector3.one so RailDirection.Down always ejects straight -Y
// and SpawnMissile spawns upright, and applies topological roll/centering on a dedicated visual child ("BayStoreCentre").
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace PB264Runtime
{
    internal static class PB264PayloadBuilder
    {
        internal const string MountPrefix = "PB264_";
        internal const string StoreCentreName = "BayStoreCentre";

        static readonly FieldInfo FDisabled = AccessTools.Field(typeof(WeaponMount), "disabled");
        static readonly FieldInfo FEventContent = AccessTools.Field(typeof(WeaponMount), "isEventContent");
        static readonly FieldInfo FRailDir = AccessTools.Field(typeof(MountedMissile), "railDirection");
        static readonly FieldInfo FRailLen = AccessTools.Field(typeof(MountedMissile), "railLength");
        static readonly FieldInfo FRailSpd = AccessTools.Field(typeof(MountedMissile), "railSpeed");
        static readonly FieldInfo FRailDel = AccessTools.Field(typeof(MountedMissile), "railDelay");
        static readonly FieldInfo FBayDoors = AccessTools.Field(typeof(MountedMissile), "bayDoors");
        static readonly FieldInfo FRotaryTf = AccessTools.Field(typeof(MountedMissile), "rotaryTransform");
        static readonly FieldInfo FRotaryDeg = AccessTools.Field(typeof(MountedMissile), "rotaryDegrees");
        static readonly FieldInfo FDeployPart = AccessTools.Field(typeof(MountedMissile), "deployParticles");

        static GameObject holder;
        static Transform mountRoot;
        static Material rackMaterial;

        // Cached reflection into ArmoryRuntime.DetailArt & ArtView (soft optional binding; zero compile dependency).
        static bool armoryArtChecked;
        static MethodInfo detailTryGet;
        static FieldInfo detailMeshField, detailStowedField, detailFinishField;
        static MethodInfo artViewWatch;

        internal static bool IsPackedKey(string jsonKey) =>
            !string.IsNullOrEmpty(jsonKey) &&
            (jsonKey.StartsWith(MountPrefix + "FULL_", StringComparison.Ordinal) ||
             jsonKey.StartsWith(MountPrefix + "HALF_", StringComparison.Ordinal));

        internal static Dictionary<string, WeaponMount> RegisterAll(Encyclopedia book, out int stockCount, out int armoryCount, out int skippedOptional)
        {
            stockCount = 0;
            armoryCount = 0;
            skippedOptional = 0;
            var built = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            if (book == null || book.weaponMounts == null) return built;

            EnsureHolder();
            var byKey = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            for (int i = 0; i < book.weaponMounts.Count; i++)
            {
                var m = book.weaponMounts[i];
                if (m != null && !string.IsNullOrEmpty(m.jsonKey) && !byKey.ContainsKey(m.jsonKey))
                    byKey[m.jsonKey] = m;
            }
            if (Encyclopedia.WeaponLookup != null)
            {
                foreach (var kv in Encyclopedia.WeaponLookup)
                    if (kv.Value != null && !string.IsNullOrEmpty(kv.Key) && !byKey.ContainsKey(kv.Key))
                        byKey[kv.Key] = kv.Value;
            }

            var specs = PB264PayloadCatalog.Mounts;
            for (int i = 0; i < specs.Length; i++)
            {
                var spec = specs[i];
                string key = spec.Key;
                if (byKey.TryGetValue(key, out var existing) && existing != null)
                {
                    built[key] = existing;
                    continue;
                }
                if (!byKey.TryGetValue(spec.Donor, out var donor) || donor == null || donor.prefab == null || donor.info == null)
                {
                    if (spec.Optional || spec.PackId != 0)
                        skippedOptional++;
                    else
                        PB264Log.WarnOnce("payload:missing:" + spec.Donor, $"stock donor '{spec.Donor}' missing for '{key}'.");
                    continue;
                }

                var donorRound = donor.prefab.GetComponentsInChildren<MountedMissile>(true).FirstOrDefault();
                if (donorRound == null)
                {
                    PB264Log.WarnOnce("payload:noround:" + spec.Donor, $"donor '{spec.Donor}' has no MountedMissile for '{key}'.");
                    continue;
                }

                try
                {
                    var mount = BuildMount(spec, donor, donorRound);
                    if (mount == null) continue;
                    book.weaponMounts.Add(mount);
                    if (Encyclopedia.WeaponLookup != null)
                        Encyclopedia.WeaponLookup[mount.jsonKey] = mount;
                    if (book.IndexLookup != null)
                    {
                        ((INetworkDefinition)mount).LookupIndex = book.IndexLookup.Count;
                        book.IndexLookup.Add(mount);
                    }
                    byKey[key] = mount;
                    built[key] = mount;
                    if (spec.PackId == 0) stockCount++; else armoryCount++;
                }
                catch (Exception e)
                {
                    PB264Log.WarnOnce("payload:build:" + key, $"failed building packed mount '{key}' from '{spec.Donor}': {e.Message}");
                }
            }
            return built;
        }

        static void EnsureHolder()
        {
            if (holder != null && mountRoot != null) return;
            holder = new GameObject("BayPayloadLibrary") { hideFlags = HideFlags.HideAndDontSave };
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            mountRoot = new GameObject("BayPayloadMounts").transform;
            mountRoot.SetParent(holder.transform, false);
        }

        static WeaponMount BuildMount(PB264PackedMount spec, WeaponMount donor, MountedMissile donorRound)
        {
            string key = spec.Key;
            var root = new GameObject(key).transform;
            root.SetParent(mountRoot, false);

            var template = CreateRoundTemplate(spec, donor, donorRound);
            var ctr = new Vector3(spec.Cx, spec.Cy, spec.Cz) * 0.001f;
            int count = spec.Count;

            for (int i = 0; i < count; i++)
            {
                int k = i * 6;
                var item = Object.Instantiate(template, root, false);
                item.name = "Round_" + (i + 1);
                item.transform.localPosition = new Vector3(spec.Slots[k], spec.Slots[k + 1], spec.Slots[k + 2]) * 0.001f;
                // Keep MountedMissile root upright at identity rotation so RailDirection.Down always drops straight -Y!
                item.transform.localRotation = Quaternion.identity;
                item.transform.localScale = Vector3.one;

                float rollDeg = spec.Slots[k + 3] * 0.1f;
                var centreTf = item.transform.Find(StoreCentreName);
                if (centreTf != null)
                {
                    var q = Quaternion.Euler(0f, 0f, rollDeg);
                    centreTf.localRotation = q;
                    centreTf.localPosition = -(q * ctr);
                }

                var mm = item.GetComponent<MountedMissile>();
                mm.info = donor.info;
                mm.priority = spec.Slots[k + 4];
                SetField(FRailDir, mm, MountedMissile.RailDirection.Down);
                SetField(FRailLen, mm, spec.Slots[k + 5] * 0.001f);
                SetField(FRailSpd, mm, 14f);
                SetField(FRailDel, mm, 0f);
                SetField(FBayDoors, mm, Array.Empty<BayDoor>());
                SetField(FRotaryTf, mm, null);
                SetField(FRotaryDeg, mm, 0f);
                SetField(FDeployPart, mm, null);

                var hold = item.GetComponent<PB264DoorHold>() ?? item.AddComponent<PB264DoorHold>();
                hold.enabled = false;
            }
            Object.DestroyImmediate(template);

            if (spec.Parts != null && spec.Parts.Length >= 6)
                AttachCassetteRack(root, spec.Parts);

            if (spec.Zone == 1)
                root.gameObject.AddComponent<PB264BayAlign>();

            var mount = ScriptableObject.CreateInstance<WeaponMount>();
            mount.name = mount.jsonKey = key;
            mount.prefab = root.gameObject;
            mount.info = donor.info;
            // Set ammo & emptyMass BEFORE Initialize() so WeaponMount.Initialize computes exact loaded mass!
            mount.ammo = count;
            mount.emptyMass = spec.EmptyKg;
            mount.missileBay = true;
            mount.sortWeapons = true;
            mount.GearSafety = true;
            mount.GroundSafety = true;
            mount.drag = 0f;
            mount.emptyDrag = 0f;
            mount.RCS = 0f;
            mount.emptyRCS = 0f;
            SetField(FDisabled, mount, false);
            SetField(FEventContent, mount, false);
            mount.Initialize();

            string baseName = !string.IsNullOrEmpty(donor.info.weaponName) ? donor.info.weaponName : donor.mountName;
            string suffix = string.IsNullOrEmpty(spec.LabelSuffix) ? string.Empty : spec.LabelSuffix;
            mount.mountName = (count > 1 ? $"{baseName} x{count}" : baseName) + suffix;
            return mount;
        }

        static GameObject CreateRoundTemplate(PB264PackedMount spec, WeaponMount donor, MountedMissile donorRound)
        {
            var round = Object.Instantiate(donorRound.gameObject, mountRoot, false);
            round.name = "BayRoundTemplate";
            round.SetActive(true);
            round.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            round.transform.localScale = Vector3.one;

            foreach (var col in round.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(col);

            var centre = new GameObject(StoreCentreName) { layer = round.layer }.transform;
            centre.SetParent(round.transform, false);
            centre.localPosition = Vector3.zero;
            centre.localRotation = Quaternion.identity;
            centre.localScale = Vector3.one;

            if (spec.ArtMode == 2 || spec.ArtMode == 3)
            {
                bool useNear = spec.ArtMode == 3;
                if (TryGetArmoryArt(spec.ArtKey, useNear, out var detailMesh, out var detailFinish))
                {
                    StripAllVisuals(round);
                    var artGo = new GameObject("ArmoryStoreArt") { layer = round.layer };
                    artGo.transform.SetParent(centre, false);
                    artGo.transform.localPosition = Vector3.zero;
                    artGo.transform.localRotation = Quaternion.identity;
                    artGo.transform.localScale = new Vector3(spec.Sx, spec.Sy, spec.Sz);
                    artGo.AddComponent<MeshFilter>().sharedMesh = detailMesh;
                    var mr = artGo.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = detailFinish;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                    TryWatchArtView(artGo, spec.ArtKey);
                }
                else
                {
                    // Fallback when Armory.Art.bin is absent: preserve embedded Armory visuals scaled to true size.
                    FallbackArmoryVisual(round, centre, spec, donor, useNear);
                }
            }
            else
            {
                // ArtMode 0 (Native Stock) & 1 (Core Bundle TU160_* already swapped by Armory BundleArt)
                HoistExistingVisuals(round, centre);
            }

            foreach (var mr in round.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr.enabled && mr.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh == null)
                    mr.enabled = false;
            }

            if (!round.GetComponentsInChildren<MeshRenderer>(true).Any(r => r != null && r.enabled))
                PB264Log.WarnOnce("payload:novis:" + spec.Key, $"packed mount '{spec.Key}' has no enabled MeshRenderer.");

            return round;
        }

        static void StripAllVisuals(GameObject round)
        {
            var rootMr = round.GetComponent<MeshRenderer>();
            if (rootMr != null) Object.DestroyImmediate(rootMr);
            var rootMf = round.GetComponent<MeshFilter>();
            if (rootMf != null) Object.DestroyImmediate(rootMf);

            var children = new List<GameObject>();
            foreach (Transform c in round.transform)
            {
                if (c.name == StoreCentreName) continue;
                children.Add(c.gameObject);
            }
            for (int i = 0; i < children.Count; i++)
                Object.DestroyImmediate(children[i]);
        }

        static void HoistExistingVisuals(GameObject round, Transform centre)
        {
            var children = new List<Transform>();
            foreach (Transform c in round.transform)
            {
                if (c == centre) continue;
                children.Add(c);
            }
            for (int i = 0; i < children.Count; i++)
                children[i].SetParent(centre, false);

            var mf = round.GetComponent<MeshFilter>();
            var mr = round.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                if (mf != null && mf.sharedMesh != null && mr.enabled && !mr.forceRenderingOff)
                {
                    centre.gameObject.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    var copy = centre.gameObject.AddComponent<MeshRenderer>();
                    copy.sharedMaterials = mr.sharedMaterials;
                    copy.shadowCastingMode = mr.shadowCastingMode;
                    copy.receiveShadows = mr.receiveShadows;
                }
                Object.DestroyImmediate(mr);
            }
            if (mf != null) Object.DestroyImmediate(mf);
        }

        static void FallbackArmoryVisual(GameObject round, Transform centre, PB264PackedMount spec, WeaponMount donor, bool useNear)
        {
            if (useNear && donor.info != null && donor.info.weaponPrefab != null)
            {
                StripAllVisuals(round);
                var flightMr = donor.info.weaponPrefab.GetComponentsInChildren<MeshRenderer>(true)
                    .FirstOrDefault(r => r != null && r.enabled && r.TryGetComponent<MeshFilter>(out var f) && f.sharedMesh != null);
                if (flightMr != null)
                {
                    var artGo = new GameObject("ArmoryFallbackArt") { layer = round.layer };
                    artGo.transform.SetParent(centre, false);
                    artGo.transform.localPosition = Vector3.zero;
                    artGo.transform.localRotation = Quaternion.identity;
                    artGo.transform.localScale = new Vector3(spec.Sx, spec.Sy, spec.Sz);
                    artGo.AddComponent<MeshFilter>().sharedMesh = flightMr.GetComponent<MeshFilter>().sharedMesh;
                    artGo.AddComponent<MeshRenderer>().sharedMaterials = flightMr.sharedMaterials;
                    return;
                }
            }
            HoistExistingVisuals(round, centre);
            foreach (Transform c in centre)
            {
                if (c.name.Contains("Art_"))
                {
                    c.localPosition = Vector3.zero;
                    c.localRotation = Quaternion.identity;
                    c.localScale = new Vector3(spec.Sx, spec.Sy, spec.Sz);
                }
            }
        }

        static bool TryGetArmoryArt(string artKey, bool useNear, out Mesh mesh, out Material finish)
        {
            mesh = null;
            finish = null;
            if (string.IsNullOrEmpty(artKey)) return false;
            EnsureArmoryArtReflection();
            if (detailTryGet == null || detailFinishField == null) return false;

            var args = new object[] { artKey, null };
            bool ok = (bool)detailTryGet.Invoke(null, args);
            if (!ok || args[1] == null) return false;

            var art = args[1];
            mesh = (useNear ? detailMeshField?.GetValue(art) : detailStowedField?.GetValue(art)) as Mesh;
            if (mesh == null) mesh = detailMeshField?.GetValue(art) as Mesh;
            finish = detailFinishField.GetValue(art) as Material;
            return mesh != null && finish != null;
        }

        static void TryWatchArtView(GameObject go, string artKey)
        {
            if (artViewWatch == null || string.IsNullOrEmpty(artKey)) return;
            try
            {
                // plain=true: still requests full PBR textures & carried LOD culling without spawning untracked Distant child renderers.
                artViewWatch.Invoke(null, new object[] { go, artKey, true, false, true, null });
            }
            catch { /* non-fatal: textures still load via DetailArt.RequestUnwatched */ }
        }

        static void EnsureArmoryArtReflection()
        {
            if (armoryArtChecked) return;
            armoryArtChecked = true;
            try
            {
                var detailType = AccessTools.TypeByName("ArmoryRuntime.DetailArt");
                if (detailType != null)
                {
                    detailTryGet = detailType.GetMethod("TryGet", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                    detailMeshField = detailType.GetField("Mesh", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    detailStowedField = detailType.GetField("Stowed", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    detailFinishField = detailType.GetField("Finish", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                }
                var viewType = AccessTools.TypeByName("ArmoryRuntime.ArtView");
                if (viewType != null)
                {
                    artViewWatch = viewType.GetMethod("Watch", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                }
            }
            catch (Exception e)
            {
                PB264Log.WarnOnce("payload:armoryart", "Armory DetailArt reflection unavailable; using fallback visuals: " + e.Message);
            }
        }

        static void AttachCassetteRack(Transform root, short[] parts)
        {
            int n = parts.Length / 6;
            if (n <= 0) return;

            var verts = new Vector3[n * 24];
            var norms = new Vector3[n * 24];
            var tris = new int[n * 36];

            for (int i = 0; i < n; i++)
            {
                int k = i * 6;
                var c = new Vector3(parts[k], parts[k + 1], parts[k + 2]) * 0.001f;
                var h = new Vector3(parts[k + 3], parts[k + 4], parts[k + 5]) * 0.0005f;
                WriteBox(verts, norms, tris, i * 24, i * 36, c, h);
            }

            var mesh = new Mesh { name = "BayCassetteRackMesh" };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;

            var go = new GameObject("BayCassetteRack") { layer = root.gameObject.layer };
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = GetRackMaterial();
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
        }

        static void WriteBox(Vector3[] v, Vector3[] n, int[] t, int vo, int to, Vector3 c, Vector3 h)
        {
            Vector3[] faceN =
            {
                Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down
            };
            Vector3[,] corners =
            {
                { new Vector3(-h.x,-h.y, h.z), new Vector3( h.x,-h.y, h.z), new Vector3( h.x, h.y, h.z), new Vector3(-h.x, h.y, h.z) },
                { new Vector3( h.x,-h.y,-h.z), new Vector3(-h.x,-h.y,-h.z), new Vector3(-h.x, h.y,-h.z), new Vector3( h.x, h.y,-h.z) },
                { new Vector3( h.x,-h.y, h.z), new Vector3( h.x,-h.y,-h.z), new Vector3( h.x, h.y,-h.z), new Vector3( h.x, h.y, h.z) },
                { new Vector3(-h.x,-h.y,-h.z), new Vector3(-h.x,-h.y, h.z), new Vector3(-h.x, h.y, h.z), new Vector3(-h.x, h.y,-h.z) },
                { new Vector3(-h.x, h.y, h.z), new Vector3( h.x, h.y, h.z), new Vector3( h.x, h.y,-h.z), new Vector3(-h.x, h.y,-h.z) },
                { new Vector3(-h.x,-h.y,-h.z), new Vector3( h.x,-h.y,-h.z), new Vector3( h.x,-h.y, h.z), new Vector3(-h.x,-h.y, h.z) },
            };
            for (int f = 0; f < 6; f++)
            {
                int bv = vo + f * 4;
                int bt = to + f * 6;
                for (int j = 0; j < 4; j++)
                {
                    v[bv + j] = c + corners[f, j];
                    n[bv + j] = faceN[f];
                }
                t[bt] = bv; t[bt + 1] = bv + 2; t[bt + 2] = bv + 1;
                t[bt + 3] = bv; t[bt + 4] = bv + 3; t[bt + 5] = bv + 2;
            }
        }

        static Material GetRackMaterial()
        {
            if (rackMaterial != null) return rackMaterial;
            var shader = Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                ?? Shader.Find("Standard");
            rackMaterial = new Material(shader) { name = "BayCassetteSteel", hideFlags = HideFlags.DontUnloadUnusedAsset };
            var gunmetal = new Color(0.20f, 0.22f, 0.24f, 1f);
            if (rackMaterial.HasProperty("_BaseColor")) rackMaterial.SetColor("_BaseColor", gunmetal);
            if (rackMaterial.HasProperty("_Color")) rackMaterial.SetColor("_Color", gunmetal);
            if (rackMaterial.HasProperty("_Metallic")) rackMaterial.SetFloat("_Metallic", 0.55f);
            if (rackMaterial.HasProperty("_Smoothness")) rackMaterial.SetFloat("_Smoothness", 0.32f);
            return rackMaterial;
        }

        static void SetField(FieldInfo fi, object obj, object val)
        {
            if (fi != null && obj != null) fi.SetValue(obj, val);
        }
    }
}
