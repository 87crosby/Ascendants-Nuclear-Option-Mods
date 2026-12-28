using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace XB70M
{
    // Constructs certified XB70M_BAY_* WeaponMounts at runtime from PayloadCatalog.g.cs.
    // Every round clones a single live MountedMissile from its stock or Armory West donor
    // without modifying any shared ScriptableObject, prefab or material in place.
    internal static class PayloadBuilder
    {
        static readonly FieldInfo
            F_RailDir = AccessTools.Field(typeof(MountedMissile), "railDirection"),
            F_RailLen = AccessTools.Field(typeof(MountedMissile), "railLength"),
            F_RailSpd = AccessTools.Field(typeof(MountedMissile), "railSpeed"),
            F_RailDel = AccessTools.Field(typeof(MountedMissile), "railDelay"),
            F_DoorDur = AccessTools.Field(typeof(MountedMissile), "doorOpenDuration"),
            F_BayDoors = AccessTools.Field(typeof(MountedMissile), "bayDoors"),
            F_RotaryTr = AccessTools.Field(typeof(MountedMissile), "rotaryTransform"),
            F_RotaryDeg = AccessTools.Field(typeof(MountedMissile), "rotaryDegrees"),
            F_Disabled = AccessTools.Field(typeof(WeaponMount), "disabled"),
            F_Event = AccessTools.Field(typeof(WeaponMount), "isEventContent");

        static Material rackMaterial;

        static Material RackMaterial()
        {
            if (rackMaterial) return rackMaterial;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            rackMaterial = new Material(shader) { name = "XB70M_RackSteel" };
            var tint = new Color(0.20f, 0.22f, 0.24f, 1f).gamma;
            rackMaterial.color = tint;
            if (rackMaterial.HasProperty("_BaseColor")) rackMaterial.SetColor("_BaseColor", tint);
            rackMaterial.SetFloat("_Metallic", 0.62f);
            rackMaterial.SetFloat("_Smoothness", 0.42f);
            rackMaterial.SetFloat("_Glossiness", 0.42f);
            return rackMaterial;
        }

        internal static void RegisterStock(Encyclopedia book, GameObject holder)
        {
            RegisterGroup(book, holder, armory: false, registerIndex: false);
        }

        internal static void RegisterArmory(Encyclopedia book, GameObject holder)
        {
            RegisterGroup(book, holder, armory: true, registerIndex: true);
        }

        static void RegisterGroup(Encyclopedia book, GameObject holder, bool armory, bool registerIndex)
        {
            if (!book || !holder) return;
            var byKey = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            foreach (var m in book.weaponMounts)
                if (m && !string.IsNullOrEmpty(m.jsonKey) && !byKey.ContainsKey(m.jsonKey))
                    byKey.Add(m.jsonKey, m);

            var mountsRoot = holder.transform.Find("XB70M_Mounts");
            if (!mountsRoot)
            {
                mountsRoot = new GameObject("XB70M_Mounts").transform;
                mountsRoot.SetParent(holder.transform, false);
            }

            int created = 0;
            foreach (var spec in PayloadCatalog.Mounts)
            {
                if (spec.IsArmory != armory) continue;
                if (byKey.ContainsKey(spec.Key)) continue;
                if (!byKey.TryGetValue(spec.Donor, out var donor) || !donor || !donor.prefab || !donor.info)
                    continue;
                if (!donor.IsAllowed(false)) continue;

                var donorMm = donor.prefab.GetComponentsInChildren<MountedMissile>(true).FirstOrDefault();
                if (!donorMm) continue;

                var mount = BuildMount(spec, donor, donorMm, mountsRoot);
                if (!mount) continue;

                book.weaponMounts.Add(mount);
                byKey[spec.Key] = mount;
                if (registerIndex)
                {
                    if (!Encyclopedia.WeaponLookup.ContainsKey(mount.jsonKey))
                        Encyclopedia.WeaponLookup.Add(mount.jsonKey, mount);
                    ((INetworkDefinition)mount).LookupIndex = book.IndexLookup.Count;
                    book.IndexLookup.Add(mount);
                }
                created++;
            }
            if (created > 0)
                Debug.Log($"XB70M built {created} certified {(armory ? "Armory West" : "stock")} packed WeaponMounts.");
        }

        static WeaponMount BuildMount(PackedMountSpec spec, WeaponMount donor, MountedMissile donorMm, Transform mountsRoot)
        {
            int count = spec.Slots.Length / 5;
            if (count <= 0) return null;

            var root = new GameObject(spec.Key);
            root.transform.SetParent(mountsRoot, false);
            root.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one;

            // Create clean single-round template from the donor MountedMissile.
            var template = Object.Instantiate(donorMm.gameObject);
            template.name = "XB70M_RoundTemplate";
            template.SetActive(true);
            template.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            template.transform.localScale = Vector3.one;

            foreach (var col in template.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(col);

            // Re-parent all visual geometry under XB70M_Roll -> XB70M_Center(-meshCenter) so
            // MountedMissile root stays at identity rotation (straight -Y rail drop & upright spawn)
            // while the stowed mesh reflects the exact certified (x, y, z, roll) topology pose.
            var existingChildren = new List<Transform>();
            for (int c = 0; c < template.transform.childCount; c++)
                existingChildren.Add(template.transform.GetChild(c));

            var rollNode = new GameObject("XB70M_Roll");
            rollNode.transform.SetParent(template.transform, false);
            rollNode.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            rollNode.transform.localScale = Vector3.one;

            var centerNode = new GameObject("XB70M_Center");
            centerNode.transform.SetParent(rollNode.transform, false);
            centerNode.transform.SetLocalPositionAndRotation(
                new Vector3(-spec.Cx * 0.001f, -spec.Cy * 0.001f, -spec.Cz * 0.001f),
                Quaternion.identity);
            centerNode.transform.localScale = Vector3.one;

            foreach (var ch in existingChildren)
                ch.SetParent(centerNode.transform, false);

            var rootMf = template.GetComponent<MeshFilter>();
            var rootMr = template.GetComponent<MeshRenderer>();
            if (rootMf && rootMr)
            {
                if (rootMr.enabled && !rootMr.forceRenderingOff && rootMf.sharedMesh)
                {
                    var cf = centerNode.AddComponent<MeshFilter>();
                    cf.sharedMesh = rootMf.sharedMesh;
                    var cr = centerNode.AddComponent<MeshRenderer>();
                    cr.sharedMaterials = rootMr.sharedMaterials;
                    cr.shadowCastingMode = rootMr.shadowCastingMode;
                    cr.receiveShadows = rootMr.receiveShadows;
                }
                Object.DestroyImmediate(rootMr);
                Object.DestroyImmediate(rootMf);
            }

            var tm = template.GetComponent<MountedMissile>();
            tm.info = donor.info;
            tm.ammo = 1;
            tm.Rearmable = true;
            F_RailDir.SetValue(tm, MountedMissile.RailDirection.Down);
            F_RailSpd.SetValue(tm, 6.0f);
            F_RailDel.SetValue(tm, 0f);
            F_DoorDur.SetValue(tm, 2.6f);
            F_BayDoors.SetValue(tm, Array.Empty<BayDoor>());
            F_RotaryTr.SetValue(tm, null);
            F_RotaryDeg.SetValue(tm, 0f);

            // Bay hardpoint sits at h = -1.442 m, bay door keel is at h = -2.550 m -> local keel y = -1.108 m.
            const float bayDoorLocalY = -1.108f;
            for (int i = 0; i < count; i++)
            {
                int k = i * 5;
                float x = spec.Slots[k] * 0.001f;
                float y = spec.Slots[k + 1] * 0.001f;
                float z = spec.Slots[k + 2] * 0.001f;
                float roll = spec.Slots[k + 3];
                int prio = spec.Slots[k + 4];

                var inst = Object.Instantiate(template, root.transform, false);
                inst.name = "R_" + i;
                inst.transform.SetLocalPositionAndRotation(new Vector3(x, y, z), Quaternion.identity);
                inst.transform.localScale = Vector3.one;
                if (roll != 0f)
                {
                    var rn = inst.transform.Find("XB70M_Roll");
                    if (rn) rn.localRotation = Quaternion.Euler(0f, 0f, roll);
                }

                var mm = inst.GetComponent<MountedMissile>();
                mm.priority = prio;
                float railLen = Mathf.Max(0.65f, (y - bayDoorLocalY) + 0.40f);
                F_RailLen.SetValue(mm, railLen);
            }
            Object.DestroyImmediate(template);

            // Attach procedural structural bay ceiling strongback and clip hangers strictly inside bay bounds.
            var rackGo = new GameObject("XB70M_Rack");
            rackGo.transform.SetParent(root.transform, false);
            rackGo.AddComponent<MeshFilter>().sharedMesh = BuildRackMesh(spec, count);
            rackGo.AddComponent<MeshRenderer>().sharedMaterial = RackMaterial();

            var mount = ScriptableObject.CreateInstance<WeaponMount>();
            mount.name = spec.Key;
            mount.jsonKey = spec.Key;
            mount.prefab = root;
            mount.info = donor.info;
            mount.ammo = count;
            string weaponName = donor.info && !string.IsNullOrEmpty(donor.info.weaponName) ? donor.info.weaponName : donor.mountName;
            mount.mountName = count > 1 ? $"{weaponName} x{count}" : weaponName;
            mount.missileBay = true;
            mount.sortWeapons = false; // Strictly obey DAG-certified bottom-to-top priority order.
            mount.GearSafety = donor.GearSafety;
            mount.GroundSafety = donor.GroundSafety;
            mount.emptyCost = 0f;
            mount.emptyMass = spec.EmptyKg;
            mount.emptyDrag = 0f;
            mount.drag = 0f;
            mount.emptyRCS = 0f;
            mount.RCS = 0f;
            F_Disabled.SetValue(mount, false);
            F_Event.SetValue(mount, false);
            mount.Initialize();
            return mount;
        }

        static Mesh BuildRackMesh(PackedMountSpec spec, int count)
        {
            var verts = new List<Vector3>(256);
            var norms = new List<Vector3>(256);
            var tris = new List<int>(512);

            void Box(Vector3 center, Vector3 size)
            {
                Vector3 h = size * 0.5f;
                Vector3[] n = {
                    Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back
                };
                Vector3[][] q = {
                    new[]{ new Vector3(h.x,-h.y,-h.z), new Vector3(h.x,h.y,-h.z), new Vector3(h.x,h.y,h.z), new Vector3(h.x,-h.y,h.z) },
                    new[]{ new Vector3(-h.x,-h.y,h.z), new Vector3(-h.x,h.y,h.z), new Vector3(-h.x,h.y,-h.z), new Vector3(-h.x,-h.y,-h.z) },
                    new[]{ new Vector3(-h.x,h.y,-h.z), new Vector3(-h.x,h.y,h.z), new Vector3(h.x,h.y,h.z), new Vector3(h.x,h.y,-h.z) },
                    new[]{ new Vector3(-h.x,-h.y,h.z), new Vector3(-h.x,-h.y,-h.z), new Vector3(h.x,-h.y,-h.z), new Vector3(h.x,-h.y,h.z) },
                    new[]{ new Vector3(h.x,-h.y,h.z), new Vector3(h.x,h.y,h.z), new Vector3(-h.x,h.y,h.z), new Vector3(-h.x,-h.y,h.z) },
                    new[]{ new Vector3(-h.x,-h.y,-h.z), new Vector3(-h.x,h.y,-h.z), new Vector3(h.x,h.y,-h.z), new Vector3(h.x,-h.y,-h.z) }
                };
                for (int f = 0; f < 6; f++)
                {
                    int b = verts.Count;
                    for (int i = 0; i < 4; i++) { verts.Add(center + q[f][i]); norms.Add(n[f]); }
                    tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                    tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
                }
            }

            float hw = spec.RackHw * 0.001f;
            float hl = spec.RackHl * 0.001f;
            // topY = +0.938 m -> world y = -0.504 m (strictly < -0.50 m and clear of ceiling ribs at -0.4855 m)
            float topY = spec.RackTopY * 0.001f;

            var cols = new Dictionary<(int, int), (float x, float z, float yMin, float yMax)>();
            var uniqueZ = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                int k = i * 5;
                float x = spec.Slots[k] * 0.001f;
                float y = spec.Slots[k + 1] * 0.001f;
                float z = spec.Slots[k + 2] * 0.001f;
                int qx = Mathf.RoundToInt(x * 20f);
                int qz = Mathf.RoundToInt(z * 10f);
                uniqueZ.Add(qz);
                if (cols.TryGetValue((qx, qz), out var cur))
                    cols[(qx, qz)] = (cur.x, cur.z, Mathf.Min(cur.yMin, y), Mathf.Max(cur.yMax, y));
                else
                    cols[(qx, qz)] = (x, z, y, y);
            }

            // Twin longitudinal ceiling strongback I-beams strictly inside |x|<=0.92, z in [-4.22, +4.22], y in [-0.522,-0.504] world.
            float beamX = Mathf.Min(0.66f, Mathf.Max(0.22f, hw * 0.72f));
            float len = Mathf.Min(8.38f, 2f * hl);
            Box(new Vector3(-beamX, topY - 0.009f, 0f), new Vector3(0.065f, 0.018f, len));
            Box(new Vector3(+beamX, topY - 0.009f, 0f), new Vector3(0.065f, 0.018f, len));

            // Transverse crossbars at each weapon row station
            float crossW = Mathf.Min(1.82f, Mathf.Max(0.45f, 2f * hw));
            foreach (int qz in uniqueZ)
            {
                float z = Mathf.Clamp(qz * 0.1f, -4.18f, 4.18f);
                Box(new Vector3(0f, topY - 0.010f, z), new Vector3(crossW, 0.018f, 0.065f));
            }

            // Vertical bomb-clip columns descending cleanly to each column's lowest round center
            foreach (var c in cols.Values)
            {
                float railTop = topY - 0.016f;
                float railBot = Mathf.Max(-0.88f, Mathf.Min(railTop - 0.06f, c.yMin + 0.03f));
                float h = railTop - railBot;
                if (h > 0.04f)
                    Box(new Vector3(Mathf.Clamp(c.x, -0.89f, 0.89f), 0.5f * (railTop + railBot), Mathf.Clamp(c.z, -4.18f, 4.18f)),
                        new Vector3(0.030f, h, 0.046f));
            }

            var mesh = new Mesh { name = spec.Key + "_Rack" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, new Vector2[verts.Count]);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
