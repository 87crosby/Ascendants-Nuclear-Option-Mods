// J20Lettering: backlighting for the printed button and panel legends.
//
// Every legend is a small quad on the console mesh. Its UVs lie in one strip of the
// cockpit atlas, so those triangles can be moved to a second submesh with their own
// material. That material uses the atlas as its emission map as well. The paint glows
// and the dark plate around it stays dark. By day the emission is zero.
//
// The bundle mesh is never edited. All J-20s share one split copy.
using System;
using UnityEngine;

namespace J20Runtime
{
    internal sealed class J20Lettering
    {
        internal const string Row = "Consoles_Cockpit";
        static Mesh source, split;

        MeshFilter filter;
        MeshRenderer renderer;
        Mesh original;
        Material plain, lit;
        float shown = -1f;

        internal static J20Lettering Attach(Transform cockpit)
        {
            foreach (var f in cockpit.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!string.Equals(f.name, Row, StringComparison.Ordinal)) continue;
                var r = f.GetComponent<MeshRenderer>();
                var mesh = f.sharedMesh;
                if (!r || !mesh || !mesh.isReadable || mesh.subMeshCount != 1 || r.sharedMaterials.Length != 1 || !r.sharedMaterial) break;
                var part = Split(mesh);
                var ink = part ? Ink(r.sharedMaterial) : null;
                if (!ink) break;
                var l = new J20Lettering { filter = f, renderer = r, original = mesh, plain = r.sharedMaterial, lit = ink };
                l.Show(0f);
                f.sharedMesh = part;
                r.sharedMaterials = new[] { l.plain, ink };
                return l;
            }
            J20Log.Warn("cockpit lettering: console mesh not usable. The legends stay unlit.");
            return null;
        }

        static Mesh Split(Mesh mesh)
        {
            if (split && source == mesh) return split;
            var uv = mesh.uv;
            var u = new float[uv.Length];
            var v = new float[uv.Length];
            for (int i = 0; i < uv.Length; i++) { u[i] = uv[i].x; v[i] = uv[i].y; }
            if (!J20CockpitLogic.SplitLegends(mesh.triangles, u, v, out var rest, out var legends)) return null;
            var copy = UnityEngine.Object.Instantiate(mesh);
            copy.name = mesh.name + "_J20Lit";
            copy.hideFlags = HideFlags.DontUnloadUnusedAsset;
            copy.subMeshCount = 2;
            copy.SetTriangles(rest, 0, false);
            copy.SetTriangles(legends, 1, false);
            copy.bounds = mesh.bounds;
            if (split) UnityEngine.Object.Destroy(split);
            source = mesh;
            return split = copy;
        }

        static Material Ink(Material own)
        {
            var atlas = own.HasProperty("_BaseMap") ? own.GetTexture("_BaseMap") : null;
            if (!atlas || !own.HasProperty("_EmissionMap") || !own.HasProperty("_EmissionColor")) return null;
            var m = new Material(own) { name = own.name + "_Lettering" };
            m.SetTexture("_EmissionMap", atlas);
            foreach (var p in new[] { "_BumpMap", "_MetallicGlossMap", "_OcclusionMap" })
                if (m.HasProperty(p)) m.SetTexture(p, null);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", .2f);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            // The game only has a compiled emissive variant for exactly this pair.
            m.shaderKeywords = J20CockpitLogic.NativeTacKeywords();
            return m;
        }

        /// <summary>Follow the clock. A dead cockpit has no power for the lamps.</summary>
        internal void Tick(bool dead)
        {
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Show(dead || !level ? 0f : J20CockpitConfig.LetteringValue * J20CockpitLogic.Darkness(level.timeOfDay));
        }

        void Show(float value)
        {
            if (!lit || Mathf.Abs(value - shown) < .002f) return;
            shown = value;
            lit.SetColor("_EmissionColor", new Color(value, value, value, 1f));
        }

        internal void Restore()
        {
            if (filter && split && filter.sharedMesh == split) filter.sharedMesh = original;
            if (renderer && plain) renderer.sharedMaterials = new[] { plain };
            if (lit) UnityEngine.Object.Destroy(lit);
            lit = null;
        }
    }
}
