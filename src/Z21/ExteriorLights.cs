using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Z21
{
    internal static class ExteriorLights
    {
        // Called once on the inactive template. NavLights.Awake will bind gear,
        // light switch and part-detachment events to these five lens renderers.
        internal static void Configure(Airframe frame, Aircraft aircraft)
        {
            var manager = aircraft.GetComponentInChildren<NavLights>(true);
            var root = aircraft.transform;
            var port = Finish("Port", new Color(.46f, .032f, .028f), .78f);
            var starboard = Finish("Starboard", new Color(.06f, .58f, .24f), .78f);
            var clear = Finish("Glass", new Color(.022f, .052f, .065f), .9f);

            // Each dome covers the corresponding baked glass. The origin is
            // its outer face so the native billboard remains outside the shell.
            var duct = Dome("Side", .047f, .027f, .036f);
            var fin = Dome("Fin", .025f, .025f, .030f);
            var belly = Dome("Nose", .045f, .045f, .010f);

            foreach (var row in Fields.Get<Array>(manager, "navLights"))
            {
                string name = Fields.Get<Renderer>(row, "renderer").name;
                float side = name.EndsWith("_L", StringComparison.Ordinal) ? -1f : 1f;
                Transform owner;
                Vector3 point;
                Quaternion glass = Quaternion.LookRotation(Vector3.right * side);
                Quaternion beam;
                Material unlit;
                Mesh lens;
                switch (name)
                {
                    case "navlight_L":
                    case "navlight_R":
                        // Forward outer corner of the cooling duct below each nacelle.
                        owner = frame.Owner(side < 0 ? "EngineL" : "EngineR", "Fixed");
                        point = new Vector3(side * 1.342f, 1.985f, -1.265f);
                        beam = glass * Quaternion.Euler(18.5f, 0, 0);
                        lens = duct;
                        unlit = side < 0 ? port : starboard;
                        break;
                    case "taillight":
                        // White lamp in the trailing edge just below the fin tip, facing aft.
                        owner = frame.Owner("Fin", "Fixed");
                        point = new Vector3(0, 4.02f, -10.516f);
                        glass = beam = Quaternion.LookRotation(Vector3.back);
                        lens = fin;
                        unlit = clear;
                        break;
                    case "spotlight_L":
                    case "spotlight_R":
                        // Landing lamps in the flat belly ahead of the gun. The light keeps the
                        // native angle, forward and slightly down.
                        owner = frame.Owner("NoseBay", "Fixed");
                        point = new Vector3(side * .30f, .825f, 4.02f);
                        glass = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                        beam = Quaternion.Euler(5f, 0, 0);
                        lens = belly;
                        unlit = clear;
                        break;
                    default:
                        continue;
                }

                // OriginalRendererMask keeps every retired renderer disabled.
                // Give NavLights its own glass without scaling its child effects.
                var live = Surface(owner, "Z21_Lens_" + name, lens, unlit);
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
                    // Some lights sit a second offset down the effect tree.
                    foreach (var light in effect.GetComponentsInChildren<Light>(true))
                    {
                        light.transform.SetPositionAndRotation(pivot.position, t.rotation);
                        // The side lamps sit just above the wing. Full donor strength paints it red by day.
                        if (name.StartsWith("navlight", StringComparison.Ordinal)) light.intensity *= .07f;
                    }
                }

                var group = live.gameObject.AddComponent<LODGroup>();
                group.SetLODs(new[] { new LOD(.001f, new Renderer[] { live }) });
                group.localReferencePoint = Vector3.zero;
                group.size = .22f;
            }
        }

        static Material Finish(string name, Color tint, float smoothness)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"))
                { name = "Z21_Lamp_" + name, color = tint.gamma };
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
            var mesh = new Mesh { name = "Z21_Lamp_" + name, vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
