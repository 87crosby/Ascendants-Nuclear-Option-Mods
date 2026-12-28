using System;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace J10C
{
    // Cosmetic underside trim. One visible renderer per station lets the game's
    // normal visibility changes hide the entire mesh on an empty wing.
    internal static class StationArt
    {
        internal static void Install(Aircraft a)
        {
            var field = AccessTools.Field(typeof(Hardpoint), "pylonOptions");
            var type = field.FieldType.GetElementType();
            var visual = AccessTools.Field(type, "renderer");
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material Tint(string name, Color color)
            {
                var m = new Material(shader) {name = "J10C_" + name, color = color};
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
                m.SetFloat("_Metallic", .16f);
                m.SetFloat("_Smoothness", .35f);
                return m;
            }
            var palette = new[]{Tint("Cloud",new Color(.59f,.63f,.68f)), Tint("Trim",new Color(.275f,.302f,.33f))};
            var parts = new Dictionary<int,Mesh>();
            int row = 0;
            foreach (var group in a.weaponManager.hardpointSets.Skip(1))
            {
                ++row;
                foreach (var point in group.hardpoints)
                {
                    var parent = point.transform;
                    bool port = a.transform.InverseTransformPoint(parent.position).x < 0;
                    int key = row == 1 && port ? -1 : row;
                    if (!parts.TryGetValue(key, out var mesh)) parts[key] = mesh = MakeTrim(key);
                    var go = new GameObject("J10C_Fairing") {layer = parent.parent.gameObject.layer};
                    go.transform.SetParent(parent,false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.enabled = false;
                    renderer.sharedMaterials = palette;
                    var element = Activator.CreateInstance(type,true);
                    visual.SetValue(element, renderer);
                    var entries = Array.CreateInstance(type,1);
                    entries.SetValue(element,0);
                    field.SetValue(point,entries);
                }
            }
        }

        // The optional catalog's Escort preset has a deeper visual silhouette
        // under the wing tip. Let the native visibility selector choose one
        // of two trim meshes. This only touches renderers on our own prefab.
        internal static void ApplyStyles(Aircraft a)
        {
            var outer = a.weaponManager.hardpointSets[4];
            var style = outer.weaponOptions.FirstOrDefault(m=>m && m.jsonKey=="J35_Kite_single");
            if (!style) return;
            var field = AccessTools.Field(typeof(Hardpoint), "pylonOptions");
            var type = field.FieldType.GetElementType();
            var visual = AccessTools.Field(type,"renderer");
            Mesh alternate = null;
            foreach (var point in outer.hardpoints)
            {
                var current = (Array)field.GetValue(point);
                if (current.Length != 1) continue;
                var basic = current.GetValue(0);
                var source = (Renderer)visual.GetValue(basic);
                if (!alternate) alternate = MakeTrim(4,true);
                var go = new GameObject("J10C_Fairing_Deep") {layer=source.gameObject.layer};
                go.transform.SetParent(point.transform,false);
                go.AddComponent<MeshFilter>().sharedMesh = alternate;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.enabled = false;
                renderer.sharedMaterials = source.sharedMaterials;
                var element = Activator.CreateInstance(type,true);
                Fields.Set(element,"mount",style);
                visual.SetValue(element,renderer);
                var options = Array.CreateInstance(type,2);
                options.SetValue(element,0);
                options.SetValue(basic,1);
                field.SetValue(point,options);
            }
        }

        static Mesh MakeTrim(int key,bool deep=false)
        {
            var vertices = new List<Vector3>();
            var indices = new[]{new List<int>(), new List<int>()};
            int row = Math.Abs(key);
            float Roof(float x,float z) => row == 1 ? .205f + key*.82f*x + z*.044f :
                row == 2 ? .159f : row == 3 ? .166f : .137f;
            // Loft chamfered sections fore to aft. Split vertices along the creases.
            void Shell(int color, float floor, float ceiling, params (float z,float width,float lift)[] slices)
            {
                var list = indices[color];
                Vector3[] last = null;
                foreach (var s in slices)
                {
                    var w = s.width;
                    float y = floor + (float.IsNaN(ceiling) ? (Roof(0,s.z)-floor)*s.lift : s.lift);
                    float High(float x) => float.IsNaN(ceiling) ? Roof(x,s.z) : ceiling;
                    Vector3 P(float x, float h) => new Vector3(x,h,s.z);
                    var ring = new[]{
                        P(-w*.69f,y), P(w*.69f,y), P(w*.94f,y+.012f),
                        P(w, High(w)-.015f), P(w*.78f,High(.78f*w)),
                        P(-w*.78f,High(-.78f*w)), P(-w,High(-w)-.015f), P(-w*.94f,y+.012f)
                    };

                    if (last == null)
                    {
                        int start = vertices.Count;
                        vertices.AddRange(ring);
                        for(int j=2;j<ring.Length;j++)list.AddRange(new[]{start,start+j,start+j-1});
                    }
                    else
                    {
                        for(int i=0;i<ring.Length;i++)
                        {
                            int j=(i+1)%ring.Length, n=vertices.Count;
                            vertices.AddRange(new[]{last[i],last[j],ring[j],ring[i]});
                            list.AddRange(new[]{n,n+1,n+2,n,n+2,n+3});
                        }
                    }
                    last = ring;
                }
                int end = vertices.Count;
                vertices.AddRange(last);
                for(int j=2;j<last.Length;j++)list.AddRange(new[]{end,end+j-1,end+j});
            }
            Shell(0,-.045f,float.NaN,(-.374f,.018f,.72f),(-.345f,.031f,.51f),(-.304f,.05f,.21f),
                (-.258f,.059f,.05f),(-.208f,.064f,0),(.165f,.064f,0),
                (.227f,.062f,.022f),(.278f,.055f,.10f),(.357f,.044f,.43f),(.404f,.032f,.64f),(.436f,.018f,.75f));
            Shell(1,-.069f,-.023f,(-.295f,.038f,.009f),(-.252f,.054f,0),(.248f,.054f,0),(.311f,.037f,.011f));
            // A narrow panel break at either end of the flat section.
            foreach(float z in new[]{-.166f,.132f})
                Shell(1,-.036f,.094f,(z-.002f,.065f,0),(z+.002f,.065f,0));
            // Flush inspection plate on both faces, with a recessed dark rim.
            foreach(float side in new[]{-1f,1f})
            {
                void Plate(int tint,float x,float y,float z,float h,float w,float r)
                {
                    int n = vertices.Count;
                    Vector3 V(float u,float v) => new Vector3(side*(x+v*.021f),y+v,z+u);
                    vertices.AddRange(new[]{V(-w+r,-h),V(-w,-h+r),V(-w,h-r),V(-w+r,h),
                                            V(w-r,h),V(w,h-r),V(w,-h+r),V(w-r,-h)});
                    for(int j=2;j<8;j++)
                        indices[tint].AddRange(side>0 ? new[]{n,n+j-1,n+j} : new[]{n,n+j,n+j-1});
                }
                Plate(1,.063f,.035f,-.015f,.034f,.096f,.011f);
                Plate(0,.064f,.035f,-.015f,.031f,.093f,.010f);
                foreach(float u in new[]{-.092f,.062f})
                    foreach(float v in new[]{.017f,.053f}) Plate(1,.065f,v,u,.0035f,.0035f,.002f);
            }
            foreach(float z in new[]{-.205f,.205f})
                Shell(1,deep ? -.318f : -.241f,-.05f,(z-.063f,.019f,.026f),(z-.042f,.029f,0),
                    (z+.042f,.029f,0),(z+.063f,.019f,.026f));
            var mesh = new Mesh {name = "J10C_Fairing_"+key+(deep?"_Deep":"")};
            mesh.SetVertices(vertices);
            mesh.subMeshCount = 2;
            for (int i=0;i<2;i++) mesh.SetTriangles(indices[i],i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
