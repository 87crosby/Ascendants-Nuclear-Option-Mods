using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mi28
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
            var gasket = Finish("Socket", new Color(.023f, .028f, .034f), .4f);

            // Each dome covers the corresponding baked glass. The origin is
            // its outer face so the native billboard remains outside the shell.
            var tip = Dome("Wing", .083f, .045f, .050f);
            var fin = Dome("Fin", .060f, .090f, .052f);
            var cheek = Dome("Nose", .075f, .075f, .009f);
            var tipBase = Profile("WingSocket", .094f, .056f,
                (-.087f, 1f), (-.048f, 1f), (-.044f, .96f), (-.042f, .85f));
            // Bridge the 51 mm gap between the fin crown and the red lens.
            var finBase = Profile("FinSocket", .080f, .111f,
                (-.177f, 1f), (-.140f, 1f), (-.134f, .92f), (-.075f, .83f),
                (-.065f, .89f), (-.048f, .89f), (-.043f, .82f));

            foreach (var row in Fields.Get<Array>(manager, "navLights"))
            {
                string name = Fields.Get<Renderer>(row, "renderer").name;
                float side = name.EndsWith("_L", StringComparison.Ordinal) ? -1f : 1f;
                Transform owner;
                Vector3 point;
                Quaternion glass = Quaternion.LookRotation(Vector3.right * side);
                Quaternion beam;
                Material unlit;
                Mesh lens, socket = null;
                switch (name)
                {
                    case "navlight_L":
                    case "navlight_R":
                        owner = frame.Owner(side < 0 ? "WingLTip" : "WingRTip", "Fixed");
                        point = new Vector3(side * 3.646f, 1.820f, -.460f);
                        beam = glass * Quaternion.Euler(18.5f, 0, 0);
                        lens = tip;
                        socket = tipBase;
                        unlit = side < 0 ? port : starboard;
                        break;
                    case "taillight":
                        owner = frame.Owner("Fin", "Fixed");
                        point = new Vector3(0, 3.480f, -11.690f);
                        glass = Quaternion.LookRotation(Vector3.up, Vector3.back);
                        beam = Quaternion.LookRotation(Vector3.back);
                        lens = fin;
                        socket = finBase;
                        unlit = port;
                        break;
                    case "spotlight_L":
                    case "spotlight_R":
                        // The nose's lateral inspection glass sits at station
                        // 4.783 + .590. Keep the native forward/down beam angle.
                        owner = frame.Owner("Nose", "Fixed");
                        point = new Vector3(side * .681f, 1.724f, 5.373f);
                        beam = Quaternion.Euler(5f, 0, 0);
                        lens = cheek;
                        unlit = clear;
                        break;
                    default:
                        continue;
                }

                // OriginalRendererMask keeps every retired renderer disabled.
                // Give NavLights its own glass without scaling its child effects.
                var live = Surface(owner, "MI28_Lens_" + name, lens, unlit);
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
                    // Wingtip lights sit a second offset down the effect tree.
                    foreach (var light in effect.GetComponentsInChildren<Light>(true))
                        light.transform.SetPositionAndRotation(pivot.position, t.rotation);
                }

                var group = live.gameObject.AddComponent<LODGroup>();
                Renderer[] visible = socket
                    ? new Renderer[] { live, Surface(pivot, "MI28_Socket_" + name, socket, gasket) }
                    : new Renderer[] { live };
                group.SetLODs(new[] { new LOD(.001f, visible) });
                group.localReferencePoint = Vector3.zero;
                group.size = .22f;
            }
        }

        static Material Finish(string name, Color tint, float smoothness)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"))
                { name = "Mi28_Lamp_" + name, color = tint.gamma };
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
            var mesh = new Mesh { name = "Mi28_Lamp_" + name, vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
