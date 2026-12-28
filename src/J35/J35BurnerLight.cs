// Adapted from the workspace Su-57 mod for the two J-35 exhausts.
using UnityEngine;
using UnityEngine.Rendering;
using static J35Runtime.J35BurnerShape;

namespace J35Runtime
{
    // One set of immutable resources for both engines. No shader imports and no
    // changes to the game-owned flame material that JetNozzle updates each step.
    internal sealed class J35BurnerLight
    {
        Mesh mesh;
        Material material;
        Texture2D map;
        float retryAt;
        int intensity;
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        bool Prepare(Renderer glow)
        {
            if (material && mesh) return true;
            if (Time.unscaledTime < retryAt || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return false;
            retryAt = Time.unscaledTime + 1f;
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (!shader || !shader.isSupported) shader = Shader.Find("Universal Render Pipeline/Unlit");
            bool lit = !shader || !shader.isSupported;
            if (lit)
            {
                var native = glow ? glow.sharedMaterial : null;
                shader = native ? native.shader : null;
                if (!shader || !shader.isSupported || shader.name != "Universal Render Pipeline/Lit")
                {
                    J35Log.WarnOnce("burner-shader", "Waiting for a compatible burner shader. Keeping the native flame.");
                    return false;
                }
            }
            var xyz = new Vector3[Vertices];
            var uv = new Vector2[Vertices];
            var colors = new Color32[Vertices];
            var triangles = new int[Indices];
            Build((i,x,y,z,u,v) => {
                xyz[i] = new Vector3(x,y,z);
                uv[i] = new Vector2(u,v);
                colors[i] = new Color32(255,255,255,255);
            }, triangles);
            mesh = new Mesh { name = "J-35 burner bowl and flow", vertices = xyz, uv = uv, colors32 = colors, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            var pixels = new Color32[Width*Rows];
            for (int row = 0; row < Rows; row++)
            for (int i = 0; i < Width; i++)
            {
                Sample(row, i / (Width - 1f), out float r, out float g, out float b, out float a);
                pixels[row*Width + i] = new Color(r,g,b,a);
            }
            map = new Texture2D(Width, Rows, TextureFormat.RGBA32, false, true) {
                name = "J-35 burner gradients", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            map.SetPixels32(pixels);
            map.Apply(false, true);
            material = new Material(shader) { name = "J-35 burner light", renderQueue = 3010 };
            material.SetOverrideTag("RenderType", "Transparent");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            Set("_Surface", 1); Set("_Blend", 2); Set("_ZWrite", 0); Set("_Cull", 0); Set("_AlphaClip", 0);
            Set("_SrcBlend", (float)BlendMode.SrcAlpha); Set("_DstBlend", (float)BlendMode.One);
            Set("_SrcBlendAlpha", (float)BlendMode.Zero); Set("_DstBlendAlpha", (float)BlendMode.One);
            material.SetTexture("_BaseMap", map);
            if (lit)
            {
                material.EnableKeyword("_EMISSION");
                material.SetTexture("_EmissionMap", map);
                material.SetColor("_BaseColor", Color.black);
                Set("_Smoothness", 0);
            }
            intensity = Shader.PropertyToID(lit ? "_EmissionColor" : "_BaseColor");
            return true;
        }

        void Set(string key, float value)
        {
            if (material.HasProperty(key)) material.SetFloat(key, value);
        }

        public void Show(ref MeshRenderer light, Transform rig, Renderer flame, Renderer glow, float power, float length, float wave)
        {
            if (!light)
            {
                if (!rig || !Prepare(glow)) return;
                var go = new GameObject("J35_BurnerLight") { layer = flame.gameObject.layer };
                go.transform.SetParent(rig, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                light = go.AddComponent<MeshRenderer>();
                light.sharedMaterial = material;
                light.shadowCastingMode = ShadowCastingMode.Off;
                light.receiveShadows = false;
                light.lightProbeUsage = LightProbeUsage.Off;
                light.reflectionProbeUsage = ReflectionProbeUsage.Off;
                J35Log.InfoOnce("burner-lit-" + rig.name, rig.name + " rear light active, " + material.shader.name + ", native fraction " + power.ToString("F3"));
            }
            // Scale about the lip. Nozzle vectoring is inherited from the same rig as the native effect.
            light.transform.localScale = new Vector3(1f,1f,length);
            light.transform.localPosition = new Vector3(0,0,Lip * (1f - length));
            float gain = Gain(power, wave);
            block.SetVector(intensity, new Vector4(gain,gain,gain,1));
            light.SetPropertyBlock(block);
            if (!light.enabled) light.enabled = true;
        }

        public void Dispose()
        {
            if (mesh) Object.Destroy(mesh);
            if (map) Object.Destroy(map);
            if (material) Object.Destroy(material);
        }
    }
}
