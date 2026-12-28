using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using CustomMaps;
using HarmonyLib;
using UnityEngine;

namespace TridentReach.Runtime
{
    [HarmonyPatch]
    internal static class CoastalFormations
    {
        private const string GroupName = "Trident Coastal Formations";
        private static MethodBase TargetMethod() => AccessTools.Method("CustomMaps.MapFixups:Prepare");

        private static void Postfix(object __0, MapSettings __result)
        {
            if (!__result || __result.transform.Find(GroupName)) return;
            var manifest = (MapManifest)AccessTools.Field(__0.GetType(), "Manifest").GetValue(__0);
            if (manifest.MapId != "tridentreach") return;
            using (var stream = typeof(CoastalFormations).Assembly.GetManifestResourceStream("TridentReach.CoastalFormations"))
            using (var reader = new BinaryReader(stream))
            {
                if (new string(reader.ReadChars(8)) != "TROCK03\0")
                    throw new InvalidDataException("Unrecognized Trident coastal geometry.");
                var root = new GameObject(GroupName).transform;
                root.SetParent(__result.transform, false);
                int count = reader.ReadInt32();
                var renderers = new List<MeshRenderer>(2 * count);
                for (int i = 0; i < count; i++) ReadOutcrop(reader, root, renderers,false);
                ApplySurface(reader,renderers,0);
                int headlands=reader.ReadInt32();
                for (int i=0;i<headlands;i++)
                {
                    renderers.Clear();
                    ReadOutcrop(reader,root,renderers,true);
                    ApplySurface(reader,renderers,i+1);
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Unread Trident coastal geometry");
                Debug.Log("[Trident Reach] Fitted "+headlands+" outer-island geological formations.");
            }
        }

        private static void ApplySurface(BinaryReader reader,List<MeshRenderer> renderers,int style)
        {
            var rock=new Texture2D(256,256,TextureFormat.RGB24,true) {
                name="Trident geological finish "+style,wrapMode=TextureWrapMode.Repeat,
                filterMode=FilterMode.Trilinear,anisoLevel=4
            };
            rock.LoadRawTextureData(reader.ReadBytes(262143));
            rock.Apply(false,true);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader || !shader.isSupported) shader = Shader.Find("Trident Reach/Gull masonry and rock");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("No supported rock shader.");
            Color32[] palette = {new Color32(165,175,172,255), new Color32(207,212,215,255),
                                 new Color32(203,208,196,255)};
            if (style==1) palette=new[]{new Color32(128,149,151,255), new Color32(204,200,198,255), new Color32(185,190,146,255)};
            else if (style==2) palette=new[]{new Color32(121,137,128,255),new Color32(174,173,160,255),new Color32(184,181,163,255)};
            else if (style==3) palette=new[]{new Color32(153,157,147,255),new Color32(227,215,203,255),new Color32(201,173,149,255)};
            var materials = new Material[palette.Length];
            for (int i = 0; i < materials.Length; i++)
            {
                var material = new Material(shader) {name = "Trident coastal rock " + i};
                if (material.HasProperty("_BaseMap"))
                {
                    material.SetTexture("_BaseMap", rock);
                    material.SetColor("_BaseColor", palette[i]);
                    material.SetFloat("_Smoothness", i == 0 ? .29f : .12f);
                    if (style==2)
                    {
                        material.SetFloat("_Smoothness",i==0?.13f:.075f);
                        material.SetFloat("_SpecularHighlights",0);
                        material.SetFloat("_EnvironmentReflections",0);
                        material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                        material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                    }
                }
                else
                {
                    material.SetColor("_Color", Color.Lerp(Color.black, palette[i], .52f));
                    material.SetFloat("_Rock", 1f);
                }
                materials[i] = material;
            }
            foreach (var renderer in renderers) renderer.sharedMaterials=materials;
        }

        private static void ReadOutcrop(BinaryReader reader, Transform parent, List<MeshRenderer> renderers,bool outer)
        {
            string name = new string(reader.ReadChars(reader.ReadByte()));
            float x = reader.ReadSingle(), z = reader.ReadSingle(), yaw = reader.ReadSingle();
            var site = new GameObject(name);
            if (outer) site.layer=PhysicsLayers.Statics;
            site.transform.SetParent(parent, false);
            site.transform.localPosition = new Vector3(x, 0, z);
            site.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            var levels = new LOD[2];
            for (int level = 0; level < levels.Length; level++)
            {
                var mesh = ReadMesh(reader, name + " LOD" + level);
                var surface = new GameObject(mesh.name);
                surface.transform.SetParent(site.transform, false);
                surface.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = surface.AddComponent<MeshRenderer>();
                renderers.Add(renderer);
                levels[level] = new LOD(level == 0 ? .12f : .006f, new Renderer[] { renderer });
                if (level == 0) site.AddComponent<MeshCollider>().sharedMesh = mesh;
            }
            var lod = site.AddComponent<LODGroup>();
            lod.SetLODs(levels);
            lod.RecalculateBounds();
        }

        internal static Mesh ReadMesh(BinaryReader reader, string name)
        {
            int count = reader.ReadInt32();
            var vertices = new Vector3[count];
            var normals = new Vector3[count];
            var uv = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                vertices[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                normals[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            }
            var mesh = new Mesh {name = name,
                indexFormat = count < 65535 ? UnityEngine.Rendering.IndexFormat.UInt16 : UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uv;
            mesh.subMeshCount = 3;
            for (int sub = 0; sub < 3; sub++)
            {
                int[] triangles = new int[reader.ReadInt32()];
                for (int j = 0; j < triangles.Length; j++) triangles[j] = reader.ReadInt32();
                mesh.SetTriangles(triangles, sub, false);
            }
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
