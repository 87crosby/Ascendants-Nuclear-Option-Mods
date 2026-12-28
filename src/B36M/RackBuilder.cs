using System;
using System.Collections.Generic;
using System.Linq;
using Mirage;
using UnityEngine;

namespace B36M
{
    // Synthesizes airframe-exclusive B36M_* WeaponMounts from BayLayouts.All,
    // cloning single MountedMissile children from stock or Armory West donors
    // while preserving exact WeaponInfo, flight prefabs, and Armory visuals.
    internal static class RackBuilder
    {
        static Material rackMaterial;
        static readonly Dictionary<string, WeaponMount> Built = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
        static object railDownEnum;

        internal static WeaponMount Find(string key) => Built.TryGetValue(key, out var m) ? m : null;

        internal static void BuildStock(Encyclopedia book, Transform holder)
        {
            BuildGroup(book, holder, west: false, postLoad: false);
        }

        internal static void BuildWest(Encyclopedia book, Transform holder)
        {
            BuildGroup(book, holder, west: true, postLoad: true);
        }

        static void BuildGroup(Encyclopedia book, Transform holder, bool west, bool postLoad)
        {
            if (!book || book.weaponMounts == null || !holder) return;
            var byKey = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            foreach (var m in book.weaponMounts)
                if (m && !string.IsNullOrEmpty(m.jsonKey) && !byKey.ContainsKey(m.jsonKey))
                    byKey[m.jsonKey] = m;

            int created = 0;
            foreach (var spec in BayLayouts.All)
            {
                if (spec.IsWest != west) continue;
                if (Built.ContainsKey(spec.Key) || byKey.ContainsKey(spec.Key)) continue;
                if (!byKey.TryGetValue(spec.DonorKey, out var donor) || !donor || !donor.prefab) continue;

                var mount = Synthesize(spec, donor, holder);
                if (!mount) continue;

                book.weaponMounts.Add(mount);
                Built[spec.Key] = mount;
                byKey[spec.Key] = mount;
                if (postLoad)
                {
                    mount.Initialize();
                    if (Encyclopedia.WeaponLookup != null && !Encyclopedia.WeaponLookup.ContainsKey(mount.jsonKey))
                        Encyclopedia.WeaponLookup.Add(mount.jsonKey, mount);
                    if (book.IndexLookup != null)
                    {
                        ((INetworkDefinition)mount).LookupIndex = book.IndexLookup.Count;
                        book.IndexLookup.Add(mount);
                    }
                }
                created++;
            }
            Debug.Log($"B36M RackBuilder ({(west ? "Armory West" : "Stock")}): synthesized {created} topology-optimized mounts.");
        }

        static WeaponMount Synthesize(RackSpec spec, WeaponMount donor, Transform holder)
        {
            var srcMissile = donor.prefab.GetComponentInChildren<MountedMissile>(true);
            if (!srcMissile) return null;
            var info = srcMissile.info ? srcMissile.info : donor.info;
            if (!info) return null;

            if (railDownEnum == null)
            {
                var field = HarmonyLib.AccessTools.Field(typeof(MountedMissile), "railDirection");
                railDownEnum = Enum.Parse(field.FieldType, "Down");
            }

            var root = new GameObject(spec.Key);
            root.transform.SetParent(holder, false);
            root.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            root.transform.localScale = Vector3.one;

            // Attach a lightweight single-mesh structural ejector rack / HSAB beam.
            AttachRackMesh(root.transform, spec);

            int count = spec.Slots.Length;
            float speed = spec.IsBay ? 12.0f : 6.0f;
            float delay = spec.IsBay ? 0.34f : 0.0f;
            var emptyDoors = Array.Empty<BayDoor>();

            for (int i = 0; i < count; i++)
            {
                var slot = spec.Slots[i];
                var clone = UnityEngine.Object.Instantiate(srcMissile.gameObject, root.transform, false);
                clone.name = $"{spec.Key}_{i}";
                clone.transform.localPosition = new Vector3(slot.X, slot.Y, slot.Z);
                clone.transform.localRotation = Quaternion.identity;
                // Preserve donor MountedMissile localScale (critical for scaled stock & Armory West visuals).
                clone.transform.localScale = srcMissile.transform.localScale;
                clone.SetActive(true);

                var mm = clone.GetComponent<MountedMissile>();
                mm.info = info;
                mm.ammo = 1;
                mm.priority = slot.Priority;
                Fields.Set(mm, "railDirection", railDownEnum);
                Fields.Set(mm, "railLength", slot.RailLength);
                Fields.Set(mm, "railSpeed", speed);
                Fields.Set(mm, "railDelay", delay);
                Fields.Set(mm, "doorOpenDuration", 1.6f);
                Fields.Set(mm, "bayDoors", emptyDoors);
                Fields.Set(mm, "rotaryTransform", null);
                Fields.Set(mm, "rotaryDegrees", 0f);
            }

            var mount = ScriptableObject.CreateInstance<WeaponMount>();
            mount.name = mount.jsonKey = spec.Key;
            mount.prefab = root;
            mount.info = info;
            mount.ammo = count;
            mount.mountName = spec.Label;
            mount.missileBay = spec.IsBay;
            mount.sortWeapons = true;
            mount.GearSafety = donor.GearSafety;
            mount.GroundSafety = donor.GroundSafety;
            mount.dontAutomaticallyAddToEncyclopedia = true;
            mount.emptyCost = 0f;

            if (spec.IsBay)
            {
                mount.emptyMass = Mathf.Min(650f, 35f + count * 3.5f);
                mount.drag = 0f;
                mount.emptyDrag = 0f;
                mount.RCS = 0f;
                mount.emptyRCS = 0f;
            }
            else
            {
                mount.emptyMass = Mathf.Min(420f, 45f + spec.RackWidth * 65f + count * 5.5f);
                float donorPerDrag = donor.ammo > 0 ? Mathf.Max(0.002f, (donor.drag - donor.emptyDrag) / donor.ammo) : 0.01f;
                float donorPerRcs = donor.ammo > 0 ? Mathf.Max(0.01f, (donor.RCS - donor.emptyRCS) / donor.ammo) : 0.03f;
                // Nested MER/HSAB clusters draft behind the leading adapter beam rather than adding raw isolated drag.
                mount.emptyDrag = 0.020f + spec.RackWidth * 0.010f;
                mount.drag = mount.emptyDrag + donorPerDrag * Mathf.Pow(count, 0.70f);
                mount.emptyRCS = 0.06f + spec.RackWidth * 0.02f;
                mount.RCS = mount.emptyRCS + donorPerRcs * Mathf.Sqrt(count);
            }
            mount.mass = mount.emptyMass + spec.UnitMass * count;
            return mount;
        }

        static Material RackMaterial()
        {
            if (rackMaterial) return rackMaterial;
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            rackMaterial = new Material(shader) { name = "B36M_RackSteel" };
            var col = new Color(0.27f, 0.30f, 0.34f, 1f).gamma;
            rackMaterial.color = col;
            if (rackMaterial.HasProperty("_BaseColor")) rackMaterial.SetColor("_BaseColor", col);
            rackMaterial.SetFloat("_Metallic", 0.58f);
            rackMaterial.SetFloat("_Smoothness", 0.42f);
            return rackMaterial;
        }

        // Build a single combined low-poly steel HSAB / MER / bay ejector frame mesh.
        static void AttachRackMesh(Transform parent, RackSpec spec)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();

            void AddBox(Vector3 center, Vector3 size)
            {
                Vector3 h = size * 0.5f;
                Vector3[] fn = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
                Vector3[,] fc =
                {
                    { new Vector3(-h.x, h.y,-h.z), new Vector3(-h.x, h.y, h.z), new Vector3( h.x, h.y, h.z), new Vector3( h.x, h.y,-h.z) },
                    { new Vector3(-h.x,-h.y, h.z), new Vector3(-h.x,-h.y,-h.z), new Vector3( h.x,-h.y,-h.z), new Vector3( h.x,-h.y, h.z) },
                    { new Vector3(-h.x,-h.y, h.z), new Vector3(-h.x, h.y, h.z), new Vector3(-h.x, h.y,-h.z), new Vector3(-h.x,-h.y,-h.z) },
                    { new Vector3( h.x,-h.y,-h.z), new Vector3( h.x, h.y,-h.z), new Vector3( h.x, h.y, h.z), new Vector3( h.x,-h.y, h.z) },
                    { new Vector3( h.x,-h.y, h.z), new Vector3( h.x, h.y, h.z), new Vector3(-h.x, h.y, h.z), new Vector3(-h.x,-h.y, h.z) },
                    { new Vector3(-h.x,-h.y,-h.z), new Vector3(-h.x, h.y,-h.z), new Vector3( h.x, h.y,-h.z), new Vector3( h.x,-h.y,-h.z) },
                };
                for (int f = 0; f < 6; f++)
                {
                    int b = verts.Count;
                    for (int k = 0; k < 4; k++) { verts.Add(center + fc[f, k]); norms.Add(fn[f]); }
                    tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
                    tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
                }
            }

            if (spec.Slots.Length == 0) return;
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            var cols = new SortedSet<int>();
            foreach (var s in spec.Slots)
            {
                if (s.X < minX) minX = s.X;
                if (s.X > maxX) maxX = s.X;
                if (s.Y < minY) minY = s.Y;
                if (s.Y > maxY) maxY = s.Y;
                if (s.Z < minZ) minZ = s.Z;
                if (s.Z > maxZ) maxZ = s.Z;
                cols.Add(Mathf.RoundToInt(s.X * 20f));
            }

            if (spec.IsBay)
            {
                // Overhead strongback crossbar + longitudinal ejector rails connecting columns to ceiling (+0.52 m).
                float zSpan = Mathf.Max(0.8f, (maxZ - minZ) + spec.WeaponLen * 0.55f);
                float zMid = 0.5f * (minZ + maxZ);
                float xSpan = Mathf.Max(0.45f, (maxX - minX) + 0.16f);
                AddBox(new Vector3(0f, 0.505f, zMid - zSpan * 0.35f), new Vector3(xSpan, 0.045f, 0.08f));
                AddBox(new Vector3(0f, 0.505f, zMid + zSpan * 0.35f), new Vector3(xSpan, 0.045f, 0.08f));
                int step = Mathf.Max(1, cols.Count / 6);
                int ci = 0;
                foreach (var cKey in cols)
                {
                    if ((ci++ % step) != 0 && cols.Count > 6) continue;
                    float x = cKey / 20f;
                    AddBox(new Vector3(x, 0.50f, zMid), new Vector3(0.036f, 0.042f, zSpan));
                    // Fore/aft vertical suspension guide channels
                    float hCol = Mathf.Max(0.15f, 0.50f - minY);
                    float yMid = 0.50f - hCol * 0.5f;
                    AddBox(new Vector3(x, yMid, zMid - zSpan * 0.42f), new Vector3(0.024f, hCol, 0.028f));
                    AddBox(new Vector3(x, yMid, zMid + zSpan * 0.42f), new Vector3(0.024f, hCol, 0.028f));
                }
            }
            else
            {
                // Heavy Stores Adapter Beam (HSAB) directly under the wing pylon foot (y = 0)
                // plus vertical ejector struts down to each weapon column.
                float beamW = Mathf.Max(0.24f, (maxX - minX) + 0.14f);
                float zMid = 0.5f * (minZ + maxZ);
                float beamL = Mathf.Clamp((maxZ - minZ) + spec.WeaponLen * 0.42f, 0.70f, 3.40f);
                // Main longitudinal adapter spine & transverse HSAB wing beam
                AddBox(new Vector3(0f, -0.022f, zMid), new Vector3(0.14f, 0.055f, beamL));
                if (beamW > 0.30f)
                {
                    AddBox(new Vector3(0f, -0.025f, zMid - beamL * 0.28f), new Vector3(beamW, 0.048f, 0.11f));
                    AddBox(new Vector3(0f, -0.025f, zMid + beamL * 0.28f), new Vector3(beamW, 0.048f, 0.11f));
                }
                // Vertical BRU/MER drop struts at each distinct column X (capped for clean geometry)
                foreach (var cKey in cols)
                {
                    float x = cKey / 20f;
                    float lowest = 0f;
                    foreach (var s in spec.Slots)
                        if (Mathf.RoundToInt(s.X * 20f) == cKey && s.Y < lowest) lowest = s.Y;
                    float drop = Mathf.Max(0.04f, -0.025f - (lowest + spec.WeaponHalfH * 0.65f));
                    if (drop > 0.05f)
                    {
                        float ym = -0.025f - drop * 0.5f;
                        AddBox(new Vector3(x, ym, zMid - beamL * 0.25f), new Vector3(0.032f, drop, 0.045f));
                        AddBox(new Vector3(x, ym, zMid + beamL * 0.25f), new Vector3(0.032f, drop, 0.045f));
                    }
                    AddBox(new Vector3(x, -0.040f, zMid), new Vector3(0.042f, 0.036f, beamL * 0.72f));
                }
            }

            var mesh = new Mesh { name = spec.Key + "_Rack" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);

            var go = new GameObject("RackFrame");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = RackMaterial();
        }
    }
}
