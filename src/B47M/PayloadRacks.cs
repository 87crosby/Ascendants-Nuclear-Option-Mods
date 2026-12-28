using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace B47M
{
    /// <summary>
    /// Constructs mathematically solved, exact-3D-verified high-density internal bomb-bay
    /// cassettes and external underwing HSAB/MER racks at runtime, cloning single native
    /// MountedMissile rounds from stock or Armory West donors and registering them natively
    /// in Encyclopedia so mission/HQ restrictions, rearming, cost, mass and drag all work.
    /// </summary>
    internal static class PayloadRacks
    {
        static readonly FieldInfo RailDirField = AccessTools.Field(typeof(MountedMissile), "railDirection");
        static readonly FieldInfo RailLenField = AccessTools.Field(typeof(MountedMissile), "railLength");
        static readonly FieldInfo RailSpdField = AccessTools.Field(typeof(MountedMissile), "railSpeed");
        static readonly FieldInfo RailDelField = AccessTools.Field(typeof(MountedMissile), "railDelay");
        static readonly FieldInfo DoorDurField = AccessTools.Field(typeof(MountedMissile), "doorOpenDuration");
        static readonly FieldInfo BayDoorsField = AccessTools.Field(typeof(MountedMissile), "bayDoors");
        static readonly FieldInfo RotaryTfField = AccessTools.Field(typeof(MountedMissile), "rotaryTransform");
        static readonly MethodInfo InitMountMethod = AccessTools.Method(typeof(WeaponMount), "Initialize");

        sealed class DonorTemplate
        {
            internal MountedMissile Missile;
            internal Vector3 Center;
            internal Vector3 Size;
            internal Material FallbackMat;
        }

        internal static readonly Dictionary<string, WeaponMount> Built = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);

        internal static void Register(Encyclopedia book, Transform holder, bool armoryPass, Material rackMaterial)
        {
            if (!book || !holder || book.weaponMounts == null) return;
            var byKey = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            foreach (var m in book.weaponMounts)
                if (m && !string.IsNullOrEmpty(m.jsonKey) && !byKey.ContainsKey(m.jsonKey))
                    byKey[m.jsonKey] = m;

            var donorCache = new Dictionary<string, DonorTemplate>(StringComparer.Ordinal);
            int created = 0;

            foreach (var spec in PayloadData.All)
            {
                if (spec.IsArmory != armoryPass) continue;
                if (byKey.TryGetValue(spec.Key, out var existing))
                {
                    Built[spec.Key] = existing;
                    continue;
                }
                if (!byKey.TryGetValue(spec.DonorKey, out var donor) || !donor.prefab || !donor.info)
                    continue;

                if (!donorCache.TryGetValue(spec.DonorKey, out var tmpl))
                {
                    tmpl = ExtractTemplate(donor);
                    donorCache[spec.DonorKey] = tmpl;
                }
                if (tmpl == null) continue;

                var mount = BuildMount(spec, donor, tmpl, holder, rackMaterial ?? tmpl.FallbackMat);
                if (!mount) continue;

                book.weaponMounts.Add(mount);
                byKey[spec.Key] = mount;
                Built[spec.Key] = mount;

                if (armoryPass)
                {
                    InitMountMethod?.Invoke(mount, null);
                    if (Encyclopedia.WeaponLookup != null)
                        Encyclopedia.WeaponLookup[mount.jsonKey] = mount;
                    if (book.IndexLookup != null && !book.IndexLookup.Contains(mount))
                    {
                        ((INetworkDefinition)mount).LookupIndex = book.IndexLookup.Count;
                        book.IndexLookup.Add(mount);
                    }
                }
                created++;
            }

            if (created > 0)
                Debug.Log($"B47M PayloadRacks: built {created} high-density {(armoryPass ? "Armory West" : "stock")} mounts ({Built.Count} total).");
        }

        static DonorTemplate ExtractTemplate(WeaponMount donor)
        {
            var mm = donor.prefab.GetComponentInChildren<MountedMissile>(true);
            if (!mm) return null;
            var (center, size) = MeasureLocalBounds(mm.transform);
            Material fallback = null;
            foreach (var mr in donor.prefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr && mr.sharedMaterial && !mr.GetComponentInParent<MountedMissile>(true))
                {
                    fallback = mr.sharedMaterial;
                    break;
                }
            }
            if (!fallback)
            {
                var anyMr = mm.GetComponentInChildren<MeshRenderer>(true);
                if (anyMr) fallback = anyMr.sharedMaterial;
            }
            return new DonorTemplate { Missile = mm, Center = center, Size = size, FallbackMat = fallback };
        }

        static (Vector3 center, Vector3 size) MeasureLocalBounds(Transform root)
        {
            bool any = false;
            var b = new Bounds(Vector3.zero, Vector3.zero);
            void Visit(Transform t, Matrix4x4 toRoot)
            {
                var mf = t.GetComponent<MeshFilter>();
                var mr = t.GetComponent<MeshRenderer>();
                if (mf && mf.sharedMesh && mr && mr.enabled)
                {
                    var mesh = mf.sharedMesh;
                    if (mesh.isReadable && mesh.vertexCount > 0 && mesh.vertexCount <= 4000)
                    {
                        var verts = mesh.vertices;
                        for (int i = 0; i < verts.Length; i++)
                        {
                            var pt = toRoot.MultiplyPoint3x4(verts[i]);
                            if (!any) { b = new Bounds(pt, Vector3.zero); any = true; }
                            else b.Encapsulate(pt);
                        }
                    }
                    else
                    {
                        var mb = mesh.bounds;
                        for (int i = 0; i < 8; i++)
                        {
                            var corner = mb.center + Vector3.Scale(mb.extents, new Vector3(
                                (i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                            var pt = toRoot.MultiplyPoint3x4(corner);
                            if (!any) { b = new Bounds(pt, Vector3.zero); any = true; }
                            else b.Encapsulate(pt);
                        }
                    }
                }
                for (int i = 0; i < t.childCount; i++)
                {
                    var ch = t.GetChild(i);
                    if (!ch.gameObject.activeSelf) continue;
                    var childMat = toRoot * Matrix4x4.TRS(ch.localPosition, ch.localRotation, ch.localScale);
                    Visit(ch, childMat);
                }
            }
            Visit(root, Matrix4x4.identity);
            return any ? (b.center, b.size) : (Vector3.zero, Vector3.one * 0.25f);
        }

        static WeaponMount BuildMount(PayloadData.RackSpec spec, WeaponMount donor, DonorTemplate tmpl, Transform holder, Material rackMat)
        {
            var root = new GameObject(spec.Key);
            root.transform.SetParent(holder, false);
            root.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one;

            // 1. Procedural lightweight structural rack/cassette/HSAB mesh bolted to y = 0.
            var frame = new GameObject("RackFrame");
            frame.transform.SetParent(root.transform, false);
            var mf = frame.AddComponent<MeshFilter>();
            mf.sharedMesh = BuildRackMesh(spec, tmpl.Size);
            var mr = frame.AddComponent<MeshRenderer>();
            if (rackMat) mr.sharedMaterial = rackMat;

            // 2. Instantiate N mathematically placed MountedMissile rounds in verified DAG priority order.
            int n = spec.Count;
            float minY = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
                minY = Mathf.Min(minY, spec.Slots[i * 4 + 1]);

            for (int i = 0; i < n; i++)
            {
                float bx = spec.Slots[i * 4 + 0];
                float by = spec.Slots[i * 4 + 1];
                float bz = spec.Slots[i * 4 + 2];
                float roll = spec.Slots[i * 4 + 3];

                var go = Object.Instantiate(tmpl.Missile.gameObject, root.transform, false);
                go.name = spec.WeaponId + "_" + i;
                go.SetActive(true);
                var tr = go.transform;
                // Keep MountedMissile transform strictly upright (Quaternion.identity) so
                // native RailLaunch Down/Forward vectors and SpawnMissile attitude stay exact!
                tr.localRotation = Quaternion.identity;
                tr.localScale = Vector3.one;

                if (Mathf.Abs(roll) > 0.1f)
                {
                    var rot = Quaternion.Euler(0f, 0f, roll);
                    var vis = new GameObject("Visual");
                    vis.transform.SetParent(tr, false);
                    vis.transform.localRotation = rot;
                    vis.transform.localScale = Vector3.one;
                    // Move existing visual children into Visual pivot
                    var kids = new List<Transform>(tr.childCount);
                    for (int c = 0; c < tr.childCount; c++)
                    {
                        var ch = tr.GetChild(c);
                        if (ch != vis.transform) kids.Add(ch);
                    }
                    foreach (var ch in kids)
                        ch.SetParent(vis.transform, false);
                    // If root itself carried a MeshFilter/MeshRenderer, move it onto Visual
                    var rootMf = go.GetComponent<MeshFilter>();
                    var rootMr = go.GetComponent<MeshRenderer>();
                    if (rootMf && rootMr && rootMf.sharedMesh)
                    {
                        var vmf = vis.AddComponent<MeshFilter>();
                        var vmr = vis.AddComponent<MeshRenderer>();
                        vmf.sharedMesh = rootMf.sharedMesh;
                        vmr.sharedMaterials = rootMr.sharedMaterials;
                        Object.DestroyImmediate(rootMr);
                        Object.DestroyImmediate(rootMf);
                    }
                    vis.transform.localPosition = -(rot * tmpl.Center);
                    tr.localPosition = new Vector3(bx, by, bz);
                }
                else
                {
                    tr.localPosition = new Vector3(bx, by, bz) - tmpl.Center;
                }

                var mm = go.GetComponent<MountedMissile>();
                if (mm)
                {
                    mm.priority = i;
                    // RailDirection.Down = 1: clean straight-down pneumatic ejection past belly/lower racks
                    if (RailDirField != null) RailDirField.SetValue(mm, Enum.ToObject(RailDirField.FieldType, 1));
                    if (RailLenField != null)
                    {
                        float dropLen = spec.IsBay
                            ? Mathf.Clamp(1.52f + by, 0.34f, 1.62f)
                            : Mathf.Clamp(0.28f + Mathf.Max(0f, by - minY) * 0.45f, 0.28f, 0.62f);
                        RailLenField.SetValue(mm, dropLen);
                    }
                    if (RailSpdField != null) RailSpdField.SetValue(mm, spec.IsBay ? 6.5f : 5.2f);
                    if (RailDelField != null) RailDelField.SetValue(mm, spec.IsBay ? 0.08f : 0.04f);
                    if (DoorDurField != null) DoorDurField.SetValue(mm, spec.IsBay ? 2.6f : 0f);
                    if (BayDoorsField != null) BayDoorsField.SetValue(mm, Array.Empty<BayDoor>());
                    if (RotaryTfField != null) RotaryTfField.SetValue(mm, null);
                }
            }

            // 3. Clone donor WeaponMount metadata and configure exact B-47M capacities & physics.
            var mount = Object.Instantiate(donor);
            mount.name = spec.Key;
            mount.jsonKey = spec.Key;
            mount.prefab = root;
            mount.ammo = n;
            mount.missileBay = spec.IsBay;
            mount.sortWeapons = false; // Respect our verified collision-free DAG bottom-to-top priorities!
            mount.emptyMass = spec.EmptyMass;
            mount.drag = spec.Drag;
            mount.emptyDrag = spec.EmptyDrag;
            mount.RCS = spec.Rcs;
            mount.emptyRCS = spec.EmptyRcs;
            Fields.Set(mount, "disabled", false);
            mount.dontAutomaticallyAddToEncyclopedia = false;
            return mount;
        }

        static Mesh BuildRackMesh(PayloadData.RackSpec spec, Vector3 roundSize)
        {
            var verts = new List<Vector3>(128);
            var norms = new List<Vector3>(128);
            var uvs = new List<Vector2>(128);
            var tris = new List<int>(192);
            // Dark metallic Gunmetal swatch UV in B47M_colors.png Palette atlas
            var uv = new Vector2(0.8125f, 0.8125f);

            void Box(Vector3 c, Vector3 s)
            {
                var h = s * 0.5f;
                Vector3[] fn = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
                Vector3[,] fv = {
                    { new Vector3( h.x,-h.y,-h.z), new Vector3( h.x, h.y,-h.z), new Vector3( h.x, h.y, h.z), new Vector3( h.x,-h.y, h.z) },
                    { new Vector3(-h.x,-h.y, h.z), new Vector3(-h.x, h.y, h.z), new Vector3(-h.x, h.y,-h.z), new Vector3(-h.x,-h.y,-h.z) },
                    { new Vector3(-h.x, h.y,-h.z), new Vector3(-h.x, h.y, h.z), new Vector3( h.x, h.y, h.z), new Vector3( h.x, h.y,-h.z) },
                    { new Vector3(-h.x,-h.y, h.z), new Vector3(-h.x,-h.y,-h.z), new Vector3( h.x,-h.y,-h.z), new Vector3( h.x,-h.y, h.z) },
                    { new Vector3( h.x,-h.y, h.z), new Vector3( h.x, h.y, h.z), new Vector3(-h.x, h.y, h.z), new Vector3(-h.x,-h.y, h.z) },
                    { new Vector3(-h.x,-h.y,-h.z), new Vector3(-h.x, h.y,-h.z), new Vector3( h.x, h.y,-h.z), new Vector3( h.x,-h.y,-h.z) }
                };
                for (int f = 0; f < 6; f++)
                {
                    int b = verts.Count;
                    for (int k = 0; k < 4; k++)
                    {
                        verts.Add(c + fv[f, k]);
                        norms.Add(fn[f]);
                        uvs.Add(uv);
                    }
                    tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                    tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
                }
            }

            int n = spec.Count;
            float minX = 0f, maxX = 0f, minZ = 0f, maxZ = 0f, minY = 0f, maxY = -0.05f;
            float minAbsX = float.MaxValue, maxAbsX = 0f;
            var topCols = new Dictionary<(int, int), float>();
            for (int i = 0; i < n; i++)
            {
                float x = spec.Slots[i * 4 + 0];
                float y = spec.Slots[i * 4 + 1];
                float z = spec.Slots[i * 4 + 2];
                float ax = Mathf.Abs(x);
                if (ax < minAbsX) minAbsX = ax;
                if (ax > maxAbsX) maxAbsX = ax;
                if (i == 0) { minX = maxX = x; minZ = maxZ = z; minY = maxY = y; }
                else
                {
                    minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                    minZ = Mathf.Min(minZ, z); maxZ = Mathf.Max(maxZ, z);
                    minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
                }
                var ck = (Mathf.RoundToInt(x * 20f), Mathf.RoundToInt(z * 4f));
                if (!topCols.TryGetValue(ck, out var cur) || y > cur) topCols[ck] = y;
            }
            float halfW = roundSize.x * 0.5f;
            float halfH = roundSize.y * 0.5f;

            if (spec.IsBay)
            {
                // Flush ceiling adapter plate bolted to the bay strongback at y = 0 (+0.45 m aircraft).
                float spanX = Mathf.Clamp(maxX - minX + 0.16f, 0.24f, 1.98f);
                float spanZ = Mathf.Clamp(maxZ - minZ + Mathf.Min(roundSize.z * 0.55f, 1.4f), 0.90f, 4.45f);
                float midZ = 0.5f * (minZ + maxZ);
                Box(new Vector3(0f, -0.012f, midZ), new Vector3(spanX, 0.026f, spanZ));
                // Compact overhead cassette lugs descending only to each top-tier round's upper surface.
                int drawn = 0;
                foreach (var kv in topCols)
                {
                    if (drawn++ >= 18) break;
                    float cx = kv.Key.Item1 / 20f;
                    float cz = kv.Key.Item2 / 4f;
                    float topY = -0.018f;
                    float botY = Mathf.Min(kv.Value + halfH * 0.85f, topY - 0.015f);
                    float h = topY - botY;
                    if (h > 0.02f)
                        Box(new Vector3(cx, 0.5f * (topY + botY), cz), new Vector3(0.022f, h, 0.14f));
                }
            }
            else
            {
                // External HSAB / MER adapter beam bolted cleanly into the wing pylon shoe at y = 0.
                bool multiTier = minY < maxY - 0.08f;
                bool singleColStack = multiTier && maxAbsX < 0.02f;
                bool centerClear = multiTier && minAbsX > halfW + 0.014f;
                float cheekX = halfW + 0.020f;
                float spanX = singleColStack
                    ? Mathf.Max(0.24f, 2f * (cheekX + 0.010f))
                    : Mathf.Max(0.14f, maxX - minX + 0.10f);
                float beamL = n == 1
                    ? Mathf.Clamp(roundSize.z * 0.35f, 0.65f, 1.45f)
                    : Mathf.Clamp(maxZ - minZ + Mathf.Min(roundSize.z * 0.55f, 1.25f), 1.10f, 4.25f);
                float midZ = 0.5f * (minZ + maxZ);
                float zOff = Mathf.Min(beamL * 0.32f, 1.15f);
                float[] yokeZs = beamL > 2.2f ? new[] { -zOff, 0f, zOff } : new[] { -zOff, zOff };

                // Main spine beam seated slightly into pylon shoe (+0.013) down to -0.069
                Box(new Vector3(0f, -0.028f, midZ), new Vector3(0.14f, 0.082f, beamL));
                if ((n > 1 && spanX > 0.22f) || singleColStack)
                {
                    foreach (float zo in yokeZs)
                        Box(new Vector3(0f, -0.048f, midZ + zo), new Vector3(spanX, 0.044f, 0.10f));
                }

                // Top-tier ejector lugs stop cleanly on the upper surface of the topmost round in each column.
                int drawn = 0;
                foreach (var kv in topCols)
                {
                    if (drawn++ >= 16) break;
                    float cx = kv.Key.Item1 / 20f;
                    float cz = kv.Key.Item2 / 4f;
                    float topY = -0.052f;
                    float botY = Mathf.Min(kv.Value + halfH * 0.85f, topY - 0.015f);
                    float h = topY - botY;
                    if (h > 0.02f)
                        Box(new Vector3(cx, 0.5f * (topY + botY), cz), new Vector3(0.024f, h, 0.12f));
                }

                // Non-intersecting lower-tier support hardware:
                if (centerClear)
                {
                    // Even-column HSAB: slim central vertical fin cleanly between left/right columns at x = 0.
                    float finTop = -0.055f;
                    float finBot = minY + halfH * 0.80f;
                    float finH = finTop - finBot;
                    if (finH > 0.04f)
                    {
                        foreach (float zo in yokeZs)
                            Box(new Vector3(0f, 0.5f * (finTop + finBot), midZ + zo), new Vector3(0.022f, finH, 0.12f));
                    }
                }
                else if (singleColStack)
                {
                    // Single-column tandem/vertical stack: twin outer cheek straps outside the upper round's span.
                    float strapTop = -0.052f;
                    float gapMid = 0.5f * ((maxY - halfH) + (minY + halfH));
                    float strapBot = Mathf.Min(minY + halfH + 0.008f, gapMid);
                    float strapH = strapTop - strapBot;
                    if (strapH > 0.04f)
                    {
                        foreach (float zo in new[] { -zOff, zOff })
                        {
                            Box(new Vector3(-cheekX, 0.5f * (strapTop + strapBot), midZ + zo), new Vector3(0.016f, strapH, 0.09f));
                            Box(new Vector3( cheekX, 0.5f * (strapTop + strapBot), midZ + zo), new Vector3(0.016f, strapH, 0.09f));
                            if ((maxY - halfH) - (minY + halfH) > 0.018f)
                                Box(new Vector3(0f, strapBot + 0.008f, midZ + zo), new Vector3(2f * (cheekX + 0.008f), 0.016f, 0.09f));
                        }
                    }
                }
            }

            var mesh = new Mesh { name = spec.Key + "_Rack" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
