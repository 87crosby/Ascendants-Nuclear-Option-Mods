using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AH1Z
{
    internal static class ExteriorLights
    {
        // Called once on the inactive template. NavLights.Awake binds gear state, light switch and part-detachment events
        // to these lens renderers. The five native rows become port, starboard, tail and two landing lamps. Two red
        // anti-collision lamps behind the mast and under the belly are added as copies of the port row.
        internal static void Configure(Airframe frame, Aircraft aircraft)
        {
            var manager = aircraft.GetComponentInChildren<NavLights>(true);
            var root = aircraft.transform;
            var port = Finish("Port", new Color(.46f, .032f, .028f), .78f);
            var starboard = Finish("Starboard", new Color(.06f, .58f, .24f), .78f);
            var clear = Finish("Glass", new Color(.022f, .052f, .065f), .9f);

            // The art draws every lamp with its housing. Each lens here is a thin shell over the drawn glass, tip to tip.
            // The rings follow the drawn glass (wings.py, tail.py, pylon.py, exterior.py) 2 to 4 mm outside it.
            var tip = Profile("Wing", .0275f, .0275f, (-.0115f, 1f), (-.0050f, .92f), (-.0012f, .60f), (0f, .12f));
            var tail = Profile("Tail", .031f, .031f, (-.036f, 1f), (-.018f, .93f), (-.005f, .60f), (-.001f, .24f), (0f, .08f));
            var mast = Profile("Mast", .049f, .049f, (-.060f, 1f), (-.028f, .96f), (-.009f, .72f), (-.0015f, .32f), (0f, .08f));
            var belly = Profile("Belly", .053f, .053f, (-.061f, 1f), (-.028f, .97f), (-.010f, .70f), (-.0015f, .27f), (0f, .08f));
            var lamp = Profile("Landing", .079f, .098f, (-.0025f, 1f), (-.0012f, .9f), (-.0003f, .5f), (0f, .10f));
            var second = Dome("Search", .060f, .085f, .006f);

            var native = Fields.Get<Array>(manager, "navLights");
            var rows = Array.CreateInstance(native.GetType().GetElementType(), native.Length + 2);
            native.CopyTo(rows, 0);
            var down = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            var markers = new List<GameObject>();
            object red = null;
            foreach (var row in native)
                if (Fields.Get<Renderer>(row, "renderer").name == "navlight_L") red = row;
            if (red == null) throw new InvalidOperationException("Unexpected Chicane light layout");
            for (int i = 0; i < 2; i++) rows.SetValue(Copy(red, i == 0 ? "beacon" : "belly"), native.Length + i);
            Fields.Set(manager, "navLights", rows);

            foreach (var row in rows)
            {
                string name = Fields.Get<Renderer>(row, "renderer").name;
                float side = name.EndsWith("_L", StringComparison.Ordinal) ? -1f : 1f;
                switch (name)
                {
                    case "navlight_L":
                    case "navlight_R":
                        var level = Quaternion.LookRotation(Vector3.right * side);
                        // The lamp sits in the outer face of the station body on the wing tip. The light stands outboard of its lens and
                        // nearly level, so it clears the tip launcher. A third of the native strength keeps the colour off the main rotor.
                        var end = (side < 0 ? Dims.LightNavL : Dims.LightNavR) + new Vector3(side * .0015f, 0, 0);
                        Fit(row, side < 0 ? "WingLTip" : "WingRTip", end, level, tip, side < 0 ? port : starboard,
                            end + new Vector3(side * .24f, .14f, .01f), level * Quaternion.Euler(6f, 0, 0), 2.5f);
                        break;
                    case "taillight":
                        var aft = Quaternion.LookRotation(Vector3.back);
                        var stern = Stations.LampTail + new Vector3(0, 0, -.0125f);
                        Fit(row, "Fin", stern, aft, tail, clear, stern, aft, 1f);
                        break;
                    case "beacon":
                        var up = Quaternion.LookRotation(Vector3.up, Vector3.back);
                        // The main rotor turns .4 m above this lamp: a glow at night, no colour by day.
                        Fit(row, "RotorMast", Stations.LampMast, up, mast, port, Stations.LampMast, up, .05f);
                        break;
                    case "belly":
                        var low = Stations.LampBelly + Vector3.down * .002f;
                        Fit(row, "Body", low, down, belly, port, low, down, .02f);
                        break;
                    case "spotlight_L":
                    case "spotlight_R":
                        // One landing lamp under the cabin holds both native lights and their glow. The beams start ahead of the
                        // sensor turret, so gun, turret and sensor stay out of them, and 2 m up: the higher the start, the weaker
                        // the pool of the parked aircraft (7.5, Chicane 9.7, sun 5.5) for the same light on the ground from 30 m.
                        Fit(row, "Cabin", Stations.LampLanding + (side < 0 ? Vector3.zero : Vector3.up * .003f), Quaternion.LookRotation(Stations.LandingAim, Vector3.forward),
                            side < 0 ? lamp : second, clear, new Vector3(side * .5f, 2f, Stations.AimForward.z + .1f),
                            Quaternion.Euler(side < 0 ? 20f : 10f, side * 4f, 0), 350f);
                        break;
                    default:
                        throw new InvalidOperationException("Unexpected Chicane light " + name);
                }
            }

            // The copies carried their names on empty objects until each got its own lens.
            foreach (var marker in markers) Object.DestroyImmediate(marker);

            object Copy(object row, string name)
            {
                var copy = Activator.CreateInstance(row.GetType(), true);
                foreach (string field in new[] { "litMaterial", "controlState" })
                    Fields.Set(copy, field, Fields.Get<object>(row, field));
                var marker = new GameObject(name);
                markers.Add(marker);
                marker.transform.SetParent(root, false);
                Fields.Set(copy, "renderer", marker.AddComponent<MeshRenderer>());
                Fields.Set(copy, "gear", null);
                var source = Fields.Get<GameObject[]>(row, "objects");
                var effects = new GameObject[source.Length];
                for (int i = 0; i < source.Length; i++)
                {
                    effects[i] = Object.Instantiate(source[i], marker.transform, false);
                    effects[i].name = name + "_effects";
                }
                Fields.Set(copy, "objects", effects);
                return copy;
            }

            // point and glass place the lens and its glow, source, beam and strength the light that falls on other surfaces.
            void Fit(object row, string part, Vector3 point, Quaternion glass, Mesh lens, Material unlit, Vector3 source, Quaternion beam, float strength)
            {
                // OriginalRendererMask keeps every retired renderer disabled.
                // Give NavLights its own glass without scaling its child effects.
                var owner = frame.Owner(part, "Fixed");
                string name = Fields.Get<Renderer>(row, "renderer").name;
                var live = Surface(owner, "AH1Z_Lens_" + name, lens, unlit);
                var pivot = live.transform;
                pivot.SetPositionAndRotation(frame.World(point), root.rotation * glass);
                Fields.Set(row, "renderer", live);
                Fields.Set(row, "part", owner.GetComponent<UnitPart>());
                foreach (var effect in Fields.Get<GameObject[]>(row, "objects"))
                {
                    if (!effect) continue;
                    var t = effect.transform;
                    t.SetParent(pivot, false);
                    t.localPosition = Vector3.zero;
                    t.localRotation = Quaternion.Inverse(glass) * beam;
                    foreach (var stock in effect.GetComponentsInChildren<Light>(true))
                    {
                        var light = stock.transform == t ? Apart(stock) : stock;
                        light.transform.SetPositionAndRotation(frame.World(source), root.rotation * beam);
                        light.intensity = strength;
                    }
                }

                var group = live.gameObject.AddComponent<LODGroup>();
                group.SetLODs(new[] { new LOD(.001f, new Renderer[] { live }) });
                group.localReferencePoint = Vector3.zero;
                group.size = .22f;
            }

            // The native landing lights share one object with their glow. The glow has to stay on the lens.
            Light Apart(Light light)
            {
                var own = new GameObject(light.name + "_beam") { layer = light.gameObject.layer };
                own.transform.SetParent(light.transform, false);
                var copy = own.AddComponent<Light>();
                copy.type = light.type; copy.color = light.color; copy.range = light.range;
                copy.spotAngle = light.spotAngle; copy.innerSpotAngle = light.innerSpotAngle;
                copy.shadows = LightShadows.None;
                light.enabled = false;
                return copy;
            }
        }

        static Material Finish(string name, Color tint, float smoothness)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"))
                { name = "AH1Z_Lamp_" + name, color = tint.gamma };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint.gamma);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
            return mat;
        }

        static MeshRenderer Surface(Transform owner, string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name) { layer = owner.gameObject.layer };
            go.transform.SetParent(owner, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return renderer;
        }

        static Mesh Dome(string name, float x, float y, float depth) =>
            Profile(name, x, y, (-depth, 1f), (-depth * .69f, .951f), (-depth * .412f, .809f),
                (-depth * .191f, .588f), (-depth * .049f, .309f), (0f, .095f));

        // Elliptical rings ordered from the seat toward the front of the lamp.
        static Mesh Profile(string name, float x, float y, params (float z, float r)[] rings)
        {
            const int count = 20;
            int last = (rings.Length - 1) * count;
            var vertices = new Vector3[last + count];
            var triangles = new int[(last + count - 2) * 6];
            int at = 0;
            for (int k = 0; k < rings.Length; k++)
                for (int i = 0; i < count; i++)
                {
                    int a = k * count + i, b = k * count + (i + 1) % count;
                    float angle = i * (Mathf.PI * 2f / count);
                    vertices[a] = new Vector3(x * rings[k].r * Mathf.Cos(angle),
                        y * rings[k].r * Mathf.Sin(angle), rings[k].z);
                    if (k == 0) continue;
                    triangles[at++] = a - count; triangles[at++] = b - count; triangles[at++] = a;
                    triangles[at++] = b - count; triangles[at++] = b; triangles[at++] = a;
                }
            for (int i = 1; i < count - 1; i++)
            {
                triangles[at++] = 0; triangles[at++] = i + 1; triangles[at++] = i;
                triangles[at++] = last; triangles[at++] = last + i; triangles[at++] = last + i + 1;
            }
            var mesh = new Mesh { name = "AH1Z_Lamp_" + name, vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
