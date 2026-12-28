using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace B52H
{
    // Constructs certified B52H_* WeaponMounts at runtime from PayloadCatalog.g.cs.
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
            rackMaterial = new Material(shader) { name = "B52H_RackSteel" };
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

            var mountsRoot = holder.transform.Find("B52H_Mounts");
            if (!mountsRoot)
            {
                mountsRoot = new GameObject("B52H_Mounts").transform;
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
                Debug.Log($"B52H built {created} certified {(armory ? "Armory West" : "stock")} packed WeaponMounts.");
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
            template.name = "B52H_RoundTemplate";
            template.SetActive(true);
            template.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            template.transform.localScale = Vector3.one;

            // Remove any stray colliders on the stowed visual round.
            foreach (var col in template.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(col);

            // Re-parent all visual geometry under B52H_Roll -> B52H_Center(-meshCenter) so
            // MountedMissile root stays at identity rotation (straight -Y rail drop & upright spawn)
            // while the stowed mesh reflects the exact certified (x, y, z, roll) topology pose.
            var existingChildren = new List<Transform>();
            for (int c = 0; c < template.transform.childCount; c++)
                existingChildren.Add(template.transform.GetChild(c));

            var rollNode = new GameObject("B52H_Roll");
            rollNode.transform.SetParent(template.transform, false);
            rollNode.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            rollNode.transform.localScale = Vector3.one;

            var centerNode = new GameObject("B52H_Center");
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

            // Configure common MountedMissile fields on the template once.
            var tm = template.GetComponent<MountedMissile>();
            tm.info = donor.info;
            tm.Rearmable = true;
            F_RailDir.SetValue(tm, MountedMissile.RailDirection.Down);
            F_RailSpd.SetValue(tm, spec.Station == 0 ? 5.5f : 3.5f);
            F_RailDel.SetValue(tm, 0f);
            F_DoorDur.SetValue(tm, spec.Station == 0 ? 3.0f : 0.5f);
            F_BayDoors.SetValue(tm, Array.Empty<BayDoor>());
            F_RotaryTr.SetValue(tm, null);
            F_RotaryDeg.SetValue(tm, 0f);

            // Place all certified rounds.
            // Bay hardpoint sits at h = -0.6915m, bay door bottom is -1.86m -> local door clearance y = -1.1685m.
            float bayDoorLocalY = -1.17f;
            float wingFloorLocalY = spec.RackBotY * 0.001f;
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
                    var rn = inst.transform.Find("B52H_Roll");
                    if (rn) rn.localRotation = Quaternion.Euler(0f, 0f, roll);
                }

                var mm = inst.GetComponent<MountedMissile>();
                mm.priority = prio;
                float railLen = spec.Station == 0
                    ? Mathf.Max(0.65f, (y - bayDoorLocalY) + 0.38f)
                    : Mathf.Max(0.45f, (y - wingFloorLocalY) + 0.35f);
                F_RailLen.SetValue(mm, railLen);
            }
            Object.DestroyImmediate(template);

            // Attach procedural structural bay clip rack or streamlined external HSAB/pylon mesh.
            var rackGo = new GameObject("B52H_Rack");
            rackGo.transform.SetParent(root.transform, false);
            rackGo.AddComponent<MeshFilter>().sharedMesh = BuildRackMesh(spec, count);
            rackGo.AddComponent<MeshRenderer>().sharedMaterial = RackMaterial();

            // Create and initialize WeaponMount ScriptableObject.
            var mount = ScriptableObject.CreateInstance<WeaponMount>();
            mount.name = spec.Key;
            mount.jsonKey = spec.Key;
            mount.prefab = root;
            mount.info = donor.info;
            mount.ammo = count;
            mount.missileBay = spec.Station == 0;
            mount.sortWeapons = false; // Strictly obey DAG-certified bottom-to-top priority order!
            mount.GearSafety = donor.GearSafety;
            mount.GroundSafety = donor.GroundSafety;
            mount.emptyCost = 0f;
            mount.emptyMass = spec.EmptyKg;
            if (spec.Station == 0)
            {
                mount.emptyDrag = 0f;
                mount.drag = 0f;
                mount.emptyRCS = 0f;
                mount.RCS = 0f;
            }
            else
            {
                mount.emptyDrag = spec.Station == 2 ? 0.06f : 0.08f;
                mount.drag = mount.emptyDrag + Mathf.Min(0.36f, 0.015f + count * 0.003f);
                mount.emptyRCS = 0.08f;
                mount.RCS = mount.emptyRCS + Mathf.Min(0.50f, count * 0.012f);
            }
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
            float topY = spec.RackTopY * 0.001f;
            float pylonTop = spec.PylonTopY * 0.001f;

            // Collect unique (x, z) weapon columns (quantized to 50mm) and their lowest round y.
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

            if (spec.Station == 0)
            {
                // Internal Bomb Bay: twin ceiling strongback I-beams + transverse bulkheads + vertical bomb-clip columns
                float beamX = Mathf.Min(0.68f, Mathf.Max(0.22f, hw * 0.72f));
                float len = Mathf.Min(7.95f, 2f * hl);
                Box(new Vector3(-beamX, topY - 0.03f, 0f), new Vector3(0.07f, 0.06f, len));
                Box(new Vector3(+beamX, topY - 0.03f, 0f), new Vector3(0.07f, 0.06f, len));
                float crossW = Mathf.Min(1.90f, Mathf.Max(0.45f, 2f * hw));
                foreach (int qz in uniqueZ)
                {
                    float z = qz * 0.1f;
                    Box(new Vector3(0f, topY - 0.04f, z), new Vector3(crossW, 0.055f, 0.07f));
                }
                foreach (var c in cols.Values)
                {
                    float railTop = topY - 0.03f;
                    float railBot = Mathf.Min(railTop - 0.08f, c.yMin + 0.03f);
                    float h = railTop - railBot;
                    if (h > 0.04f)
                        Box(new Vector3(c.x, 0.5f * (railTop + railBot), c.z), new Vector3(0.032f, h, 0.048f));
                }
            }
            else
            {
                // External Underwing HSAB / Pylon assembly
                float beamLen = Mathf.Min(7.50f, Mathf.Max(1.80f, 2f * hl * 0.88f));
                float pylonLen = Mathf.Min(4.10f, Mathf.Max(1.60f, beamLen * 0.65f));
                // Vertical swept pylon strut embedding cleanly into wing underside (or adapter saddle on Inboard)
                if (pylonTop > 0.08f)
                {
                    float ph = pylonTop + 0.02f;
                    Box(new Vector3(0f, 0.5f * pylonTop - 0.01f, 0f), new Vector3(0.22f, ph, pylonLen));
                    // Tapered aerodynamic nose & tail fairings on pylon
                    Box(new Vector3(0f, 0.5f * pylonTop - 0.01f, 0.5f * pylonLen + 0.16f), new Vector3(0.11f, ph * 0.85f, 0.34f));
                    Box(new Vector3(0f, 0.5f * pylonTop - 0.01f, -0.5f * pylonLen - 0.16f), new Vector3(0.11f, ph * 0.85f, 0.34f));
                }
                else
                {
                    // Inboard Wing: heavy adapter collar bolting directly onto modeled wingRoot_ Pylon bottom (-0.39m)
                    Box(new Vector3(0f, 0.03f, 0f), new Vector3(1.60f, 0.08f, Mathf.Min(3.90f, beamLen)));
                }
                // Main longitudinal Heavy Stores Adapter Beam (HSAB) spine
                Box(new Vector3(0f, -0.02f, 0f), new Vector3(0.24f, 0.08f, beamLen));
                Box(new Vector3(0f, -0.02f, 0.5f * beamLen + 0.18f), new Vector3(0.12f, 0.06f, 0.36f));
                Box(new Vector3(0f, -0.02f, -0.5f * beamLen - 0.18f), new Vector3(0.12f, 0.06f, 0.36f));

                // Transverse MER/HSAB crossbeams across the weapon rows
                float crossW = Mathf.Max(0.32f, 2f * hw * 0.92f);
                foreach (int qz in uniqueZ)
                {
                    float z = qz * 0.1f;
                    Box(new Vector3(0f, -0.03f, z), new Vector3(crossW, 0.065f, 0.09f));
                }
                // Vertical ejector stanchions down to each weapon column (supports upper & lower tier)
                foreach (var c in cols.Values)
                {
                    float railTop = -0.01f;
                    float railBot = Mathf.Min(railTop - 0.06f, c.yMin + 0.03f);
                    float h = railTop - railBot;
                    if (h > 0.04f)
                        Box(new Vector3(c.x, 0.5f * (railTop + railBot), c.z), new Vector3(0.038f, h, 0.065f));
                }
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
