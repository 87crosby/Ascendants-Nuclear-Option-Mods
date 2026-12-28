// Decorative only. Read the native renderer after JetNozzle has published
// its current brightness. Never write engine state, throttle, audio or heat.
using UnityEngine;
using UnityEngine.Rendering;

namespace J20Runtime
{
    internal sealed class J20Plume
    {
        static readonly int Brightness = Shader.PropertyToID("_Brightness");
        readonly Transform rig, scale, glow;
        readonly UnitPart part;
        readonly Renderer flame;
        readonly Vector3 rest, restPosition, glowRest;
        readonly float phase;
        GameObject visual;
        Mesh mesh;
        Texture2D map;
        Material material;
        float retryShaderAt;
        bool litLogged;
        public J20Plume(Transform t, UnitPart owner, bool right)
        {
            rig=t;
            string side=right ? "_R" : "_L";
            var attached=t.GetComponentInParent<UnitPart>(true);
            part=attached ? attached : owner;
            glow=t.Find("afterburner_glow"+side);
            if(glow)glowRest=glow.localScale;
            scale=t.Find("AfterburnerFlameScale"+side);
            if (scale) {
                rest=scale.localScale;
                restPosition=scale.localPosition;
                var child=scale.Find("afterburner_flame"+side);
                if (child) flame=child.GetComponent<Renderer>();
            }
            phase=right ? 2.37f : .14f;
            if(!flame || !part)J20Log.WarnOnce("plume-frame"+side,"Missing exhaust visual binding on "+t.name);
            else J20Log.Verbose(t.name+" on "+part.name+" using "+flame.name);
        }

        // A recessed throat and soft volume share one small texture, one
        // material and one renderer per outlet. The native flame stays on.
        void Build()
        {
            // A scene can start updating before the player's shader bindings
            // are available. A failed lookup must not disable this plume.
            retryShaderAt=Time.unscaledTime+.5f;
            bool emissive=false;
            var shader=Shader.Find("Universal Render Pipeline/Unlit");
            if (!shader || !shader.isSupported) shader=Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (!shader || !shader.isSupported) shader=Shader.Find("Sprites/Default");
            if (!shader || !shader.isSupported) shader=Shader.Find("UI/Default");
            // A standalone player may strip the optional unlit shaders.
            // The aircraft's own URP/Lit shader supports a transparent emissive pass.
            if (!shader || !shader.isSupported) {
                shader=Shader.Find("Universal Render Pipeline/Lit");
                // An asset-bundle shader may only be reachable through its
                // material. The nozzle's own metal mesh uses URP/Lit.
                if(!shader || !shader.isSupported){
                    foreach(var r in part.GetComponentsInChildren<MeshRenderer>(true)){
                        var m=r.sharedMaterial;
                        if(!m || !m.shader || m.shader.name!="Universal Render Pipeline/Lit" || !m.shader.isSupported)continue;
                        shader=m.shader;
                        break;
                    }
                }
                if(!shader || !shader.isSupported){
                    J20Log.WarnOnce("plume-shader","Exhaust shader unavailable. Retrying every half second.");
                    return;
                }
                emissive=true;
            }
            const int around=24, rows=23, layers=7, w=192, h=32;
            var v=new Vector3[(around+1)*rows*layers];
            var uv=new Vector2[v.Length];
            var colors=new Color32[v.Length];
            var idx=new int[around*(rows-1)*6*layers];
            var pixels=new Color32[w*h*layers];
            int it=0;
            for(int k=0;k<layers;k++){
                for(int j=0;j<rows;j++){
                    float t=j/(rows-1f);
                    // Nested translucent contours approximate a soft radial
                    // falloff. The outer silhouette carries the least light.
                    float ring=k/(layers-1f);
                    float pulse=Mathf.Cos(2*Mathf.PI*(4.75f*t+.32f*t*t));
                    float waist=.942f+.055f*pulse*(1-t);
                    float r=k==0 ? .393f*t : .392f*ring*(1-.83f*t*t)*waist;
                    float z=k==0 ? .215f-.145f*t*t : .064f-4.46f*t;
                    for(int i=0;i<=around;i++){
                        float a=i*(2*Mathf.PI/around);
                        int n=(k*rows+j)*(around+1)+i;
                        v[n]=new Vector3(r*Mathf.Cos(a),r*Mathf.Sin(a),z);
                        // Particle, sprite and UI shaders multiply by vertex RGBA.
                        colors[n]=new Color32(255,255,255,255);
                        uv[n]=new Vector2((.5f+t*(w-1))/w,(k*h+.5f+(h-1)*i/(float)around)/(h*layers));
                        if(j==0 || i==0) continue;
                        idx[it++]=n-around-2;idx[it++]=n-1;idx[it++]=n;
                        idx[it++]=n;idx[it++]=n-around-1;idx[it++]=n-around-2;
                    }
                }
                for(int i=0;i<h;i++)for(int j=0;j<w;j++){
                    float t=j/(w-1f), a=2*Mathf.PI*i/(h-1f);
                    float ring=k/(layers-1f);
                    float grain=1+.052f*Mathf.Sin(7*a+15*t)+.038f*Mathf.Cos(13*a-5*t);
                    Color c;
                    if(k==0) {
                        // The native nozzle glow remains visible through the
                        // amber throat, with a soft cutoff before the rim.
                        c=Color.Lerp(new Color(1,.88f,.65f),new Color(1,.32f,.09f),t*t);
                        c.a=grain*(.57f-.27f*t*t)*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.78f,1,t)));
                    } else {
                        // Offset each compression highlight across the layers.
                        // This makes tapered diamonds rather than solid bands.
                        float wave=2*Mathf.PI*(4.75f*t+.32f*t*t-.18f*ring);
                        float cell=Mathf.Pow(.5f+.5f*Mathf.Cos(wave),3.5f)*(1-t);
                        float radial=1-.925f*ring*ring;
                        float warmth=Mathf.Exp(-5.8f*t)*(1-.50f*ring);
                        Color cool=Color.Lerp(new Color(.73f,.66f,1),new Color(.40f,.44f,1),t);
                        c=Color.Lerp(cool,new Color(1,.66f,.37f),warmth);
                        c=Color.Lerp(c,new Color(1,.86f,.84f),.58f*cell*(1-ring));
                        c.a=grain*.148f*radial*Mathf.Pow(1-t,1.44f)*(.65f+.72f*cell);
                    }
                    pixels[(k*h+i)*w+j]=c;
                }
            }
            mesh=new Mesh { name="J20 flame contours",vertices=v,uv=uv,colors32=colors,triangles=idx };
            mesh.RecalculateBounds();mesh.RecalculateNormals();
            map=new Texture2D(w,h*layers,TextureFormat.RGBA32,false) {name="J20 plume spectrum",wrapMode=TextureWrapMode.Clamp};
            map.SetPixels32(pixels);map.Apply(false,true);
            material=new Material(shader){name="J20 luminous flow",renderQueue=3010};
            material.SetOverrideTag("RenderType","Transparent");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            Set("_Surface",1);Set("_Blend",2);Set("_SrcBlend",(float)BlendMode.SrcAlpha);
            Set("_DstBlend",(float)BlendMode.One);Set("_ZWrite",0);Set("_Cull",0);
            Set("_SrcBlendAlpha",(float)BlendMode.One);
            Set("_DstBlendAlpha",(float)BlendMode.One);
            Set("_AlphaClip",0);
            if(emissive) {
                material.EnableKeyword("_EMISSION");
                material.SetTexture("_EmissionMap",map);
                material.SetColor("_EmissionColor",new Color(1.23f,1.14f,1.05f));
                Set("_Smoothness",0);
            }
            if(material.HasProperty("_RendererColor"))material.SetColor("_RendererColor",Color.white);
            if(material.HasProperty("_Flip"))material.SetVector("_Flip",Vector4.one);
            if(shader.name=="UI/Default")material.SetFloat("unity_GUIZTestMode",(float)CompareFunction.LessEqual);
            if(material.HasProperty("_BaseMap"))material.SetTexture("_BaseMap",map);
            if(material.HasProperty("_MainTex"))material.SetTexture("_MainTex",map);
            visual=new GameObject("J20_ExhaustLight") {layer=flame.gameObject.layer};
            visual.SetActive(false);
            visual.transform.SetParent(rig,false);
            visual.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=visual.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.lightProbeUsage=LightProbeUsage.Off;
            renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
        }
        void Set(string key,float value) {if(material.HasProperty(key))material.SetFloat(key,value);}
        public void Step(Aircraft a)
        {
            if(!rig || !flame || !part)return;
            bool on=flame.enabled && !flame.forceRenderingOff && flame.gameObject.activeInHierarchy
                     && !a.disabled && part.parentUnit==a && !part.IsDetached();
            if(!mesh && Time.unscaledTime>=retryShaderAt)Build();
            if(!on) {
                if(visual && visual.activeSelf)visual.SetActive(false);
                if(glow)glow.localScale=glowRest;
                if(scale){scale.localScale=rest;scale.localPosition=restPosition;}
                return;
            }
            var native=flame.sharedMaterial;
            float power=native && native.HasProperty(Brightness) ? Mathf.Clamp01(native.GetFloat(Brightness)/72f) : 1;
            // Same native round flame as the Su-35. The inherited rig was
            // fitted to a narrower opening. Scale the parent so the native
            // renderer can continue to animate its own child transform.
            float strength=Mathf.Sqrt(power);
            float flicker=1+.022f*Mathf.Sin(31*Time.time+phase)+.012f*Mathf.Sin(51*Time.time+phase*2);
            float length=Mathf.Lerp(.44f,1.115f,strength)*flicker;
            float width=Mathf.Lerp(1f,1.225f,strength);
            scale.localScale=new Vector3(rest.x*width,rest.y*width,rest.z*length);
            if(glow) {
                float glowWidth=Mathf.Lerp(1f,1.155f,strength);
                glow.localScale=new Vector3(glowRest.x*glowWidth,glowRest.y*glowWidth,glowRest.z);
            }
            // Scale the two layers about the same lip, keeping their exit plane fixed.
            const float lip=.06f;
            var anchor=restPosition;
            anchor.z=lip+(restPosition.z-lip)*length;
            scale.localPosition=anchor;
            if(!visual)return;
            if(visual.activeSelf!=(power>.008f))visual.SetActive(power>.008f);
            if(power<=.008f)return;
            if(!litLogged) {
                J20Log.InfoOnce("exhaust-"+rig.name,rig.name+" luminous layer active, "+material.shader.name+".");
                litLogged=true;
            }
            visual.transform.localScale=new Vector3(1,1,length);
            visual.transform.localPosition=Vector3.forward*(lip*(1-length));
            var c=new Color(1.02f,.99f,1.04f,Mathf.Clamp01(power*flicker));
            if(material.HasProperty("_BaseColor"))material.SetColor("_BaseColor",c);
            else material.SetColor("_Color",c);
        }
        public void Dispose()
        {
            if(scale){scale.localScale=rest;scale.localPosition=restPosition;}
            if(glow)glow.localScale=glowRest;
            if(visual)Object.Destroy(visual);
            if(mesh)Object.Destroy(mesh);
            if(material)Object.Destroy(material);
            if(map)Object.Destroy(map);
        }
    }
}
