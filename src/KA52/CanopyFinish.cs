using UnityEngine;
using UnityEngine.Rendering;

namespace Ka52
{
    // Keep the original two-sided materials for the distance model and rotor
    // material template. The near mesh has two mutually exclusive face passes.
    internal static class CanopyFinish
    {
        const int Stages = 3;

        internal static Material[] Create(Material original)
        {
            var cracked = DamageFinishes.BuildCrackedGlass(original);
            var stages = new[] { original, cracked[0], cracked[1] };
            var glass = new Material[Stages * 3];
            var unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (!unlit || !unlit.isSupported) unlit = original.shader;
            for (int i = 0; i < Stages; i++)
            {
                var source = stages[i];
                glass[i] = source;
                var outer = new Material(source) { name = source.name + "_Outside" };
                outer.SetInt("_Cull", (int)CullMode.Back);
                glass[Stages + i] = outer;

                // Reflections from the outward-facing, faceted shell do not
                // belong on the pilot side. Keep the physical view unobscured,
                // including at grazing angles, with a gentle transmission tint.
                var inner = new Material(unlit) { name = source.name + "_Inside" };
                inner.SetOverrideTag("RenderType","Transparent");
                inner.SetFloat("_Surface",1f);
                inner.SetInt("_SrcBlend",(int)BlendMode.SrcAlpha);
                inner.SetInt("_DstBlend",(int)BlendMode.OneMinusSrcAlpha);
                inner.SetInt("_ZWrite",0);
                inner.SetInt("_Cull",(int)CullMode.Front);
                inner.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                inner.EnableKeyword("_ALPHABLEND_ON");
                inner.renderQueue = (int)RenderQueue.Transparent;
                foreach (var pass in new[] {"ShadowCaster","DepthOnly","DepthNormals","DepthNormalsOnly"})
                    inner.SetShaderPassEnabled(pass,false);
                if (unlit == original.shader)
                {
                    inner.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                    inner.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                    inner.SetFloat("_Smoothness",0);
                    inner.SetFloat("_Metallic",0);
                    if (inner.HasProperty("_Mode")) inner.SetFloat("_Mode",3);
                }
                var color = i == 0 ? new Color(.19f,.27f,.31f,.045f) : Color.white;
                inner.color = color;
                if (inner.HasProperty("_BaseColor")) inner.SetColor("_BaseColor",color);
                if (i != 0)
                {
                    // Reuse the exact same UVs, impact texture and opacity.
                    var cracks = source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap") : source.mainTexture;
                    inner.mainTexture = cracks;
                    if (inner.HasProperty("_BaseMap")) inner.SetTexture("_BaseMap",cracks);
                }
                glass[2 * Stages + i] = inner;
            }
            return glass;
        }

        internal static void Set(Renderer pane, Material[] states, int stage)
        {
            // Only the high-detail panes have two submeshes. A stage change
            // updates both materials together, and never during steady flight.
            if (states.Length == 3 * Stages && pane.name.EndsWith("_0",System.StringComparison.Ordinal))
                pane.sharedMaterials = new[] {states[Stages + stage], states[2 * Stages + stage]};
            else
                pane.sharedMaterial = states[stage];
        }
    }
}
