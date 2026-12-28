using System;
using System.Collections.Generic;
using UnityEngine;

namespace XB70M
{
    // Integral lighting of the cockpit lettering. The player only carries the
    // lit shader for keyword sets its own materials use, and none of those
    // combines a finish map with emission. The legends therefore leave the
    // shared cockpit material for one on the native display set.
    internal static class Letters
    {
        // Toggles, levers and buckles share these swatches with the dial marks.
        static bool Shared(int weight) => weight==106 || weight>=200;
        const int Lamp=112;
        const float Night=1.6f, Day=.3f;

        static int Weight(Color32[] mask,Vector2 uv)
        {
            int side=Mathf.RoundToInt(Mathf.Sqrt(mask.Length));
            return mask[Mathf.Clamp((int)(uv.y*side),0,side-1)*side+Mathf.Clamp((int)(uv.x*side),0,side-1)].b;
        }

        // Takes lettering and flat dial marks out of a mesh. Every corner of a
        // solid fitting meets at least three triangles, a flat mark's at most two.
        internal static int[] Split(Color32[] mask,Vector3[] verts,Vector2[] uv,int[] indices,out int[] letters)
        {
            var corners=new Dictionary<Vector3Int,int>();
            Vector3Int Key(int i) => Vector3Int.RoundToInt(verts[i]*1e5f);
            for(int i=0;i<indices.Length;i++)
            {
                if(!Shared(Weight(mask,uv[indices[i-i%3]])))continue;
                var key=Key(indices[i]);
                corners.TryGetValue(key,out int n);
                corners[key]=n+1;
            }
            var body=new List<int>(indices.Length);var ink=new List<int>();
            for(int i=0;i<indices.Length;i+=3)
            {
                int weight=Weight(mask,uv[indices[i]]);
                bool lit=weight>0;
                if(lit && Shared(weight))
                    for(int k=0;k<3;k++)lit&=corners[Key(indices[i+k])]<=2;
                var list=lit?ink:body;
                for(int k=0;k<3;k++)list.Add(indices[i+k]);
            }
            letters=ink.ToArray();
            return body.ToArray();
        }

        internal static Material Ink(Shader shader,Texture2D colors,Texture2D surface,Color32[] mask)
        {
            var ink=colors.GetPixels32();
            for(int i=0;i<ink.Length;i++)
            {
                // One lamp feeds every legend, whatever its pigment.
                int weight=Mathf.Min(mask[i].b,Lamp);
                ink[i]=new Color32((byte)(ink[i].r*weight/255),(byte)(ink[i].g*weight/255),(byte)(ink[i].b*weight/255),255);
            }
            var light=new Texture2D(surface.width,surface.height,TextureFormat.RGBA32,false)
                { name="XB70M Legend lighting", filterMode=FilterMode.Point };
            light.SetPixels32(ink);light.Apply(false,true);
            var mat=new Material(shader){name="Lettering",color=Color.white,mainTexture=colors};
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",Color.white);
            if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",colors);
            mat.SetFloat("_Metallic",0);mat.SetFloat("_Smoothness",.2f);
            mat.SetFloat("_SpecularHighlights",0);
            mat.SetTexture("_EmissionMap",light);
            mat.SetColor("_EmissionColor",Color.white*Day);
            mat.shaderKeywords=new[]{"_EMISSION","_SPECULARHIGHLIGHTS_OFF"};
            return mat;
        }

        internal static Renderer Attach(GameObject body,Material material,Vector3[] verts,Vector3[] normals,Vector2[] uv,int[] letters)
        {
            var slots=new Dictionary<int,int>();
            var v=new List<Vector3>();var n=new List<Vector3>();var t=new List<Vector2>();
            for(int i=0;i<letters.Length;i++)
            {
                int old=letters[i];
                if(!slots.TryGetValue(old,out int slot))
                {
                    slots[old]=slot=v.Count;
                    v.Add(verts[old]);n.Add(normals[old]);t.Add(uv[old]);
                }
                letters[i]=slot;
            }
            var mesh=new Mesh{name=body.name+"_Lettering"};
            if(v.Count>65535)mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(v);mesh.SetNormals(n);mesh.SetUVs(0,t);mesh.SetTriangles(letters,0);
            mesh.RecalculateBounds();mesh.UploadMeshData(true);
            var go=new GameObject("cockpit_Lettering_0"){layer=body.layer};
            go.transform.SetParent(body.transform.parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            return renderer;
        }

        // The crew turns the panel lamps up as the light goes.
        internal static void Light(Material material)
        {
            var level=NetworkSceneSingleton<LevelInfo>.i;
            if(!material || !level)return;
            float hour=level.timeOfDay;
            float dark=Mathf.Max(Mathf.InverseLerp(7f,5.5f,hour),Mathf.InverseLerp(16.5f,18.2f,hour));
            material.SetColor("_EmissionColor",Color.white*Mathf.Lerp(Day,Night,dark));
        }
    }
}
