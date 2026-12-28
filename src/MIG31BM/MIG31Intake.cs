// Reuse the six original front duct renderers. The LOD groups and native damage
// material references point to the same renderers before and after the swap.
using System;
using System.IO;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MIG31.Runtime
{
    [HarmonyPatch(typeof(Unit), "InitializeUnit")]
    internal static class MIG31Intake
    {
        static readonly Mesh[] liners = new Mesh[2];
        static Texture2D paint;
        static Material lining;
        static GameObject bound;
        static bool warned, logged;
        const string Prefix = "MIG31_Part_IntakeFront_";

        static Mesh Liner(int side)
        {
            if (liners[side]) return liners[side];
            using (var b = new BinaryReader(new MemoryStream(Convert.FromBase64String(MIG31IntakeData.Liner))))
            {
                int count = b.ReadInt32();
                var indices = new int[b.ReadInt32()];
                var v = new Vector3[count];
                var n = new Vector3[count];
                var uv = new Vector2[count];
                float sign = side == 0 ? -1f : 1f;
                for (int i = 0; i < count; i++)
                {
                    v[i] = new Vector3(sign*b.ReadSingle(), b.ReadSingle(), b.ReadSingle());
                    n[i] = new Vector3(sign*b.ReadSingle(), b.ReadSingle(), b.ReadSingle());
                    uv[i] = new Vector2(b.ReadSingle(), b.ReadSingle());
                }
                for (int i = 0; i < indices.Length; i++) indices[i] = b.ReadUInt16();
                if (side == 0) Array.Reverse(indices);
                var m = new Mesh {name="MIG31_InletLiner_"+side, hideFlags=HideFlags.DontSave};
                m.vertices = v;
                m.normals = n;
                m.uv = uv;
                m.triangles = indices;
                m.RecalculateTangents();
                m.RecalculateBounds();
                return liners[side] = m;
            }
        }

        static void Finish(Material material)
        {
            if (!paint)
            {
                var tex = new Texture2D(2,2,TextureFormat.RGBA32,true,false);
                if (!ImageConversion.LoadImage(tex,Convert.FromBase64String(MIG31IntakeData.Paint),true))
                {
                    Object.Destroy(tex);
                    throw new InvalidDataException("Inlet paint");
                }
                tex.name="MIG31_InletAlloy";
                tex.hideFlags=HideFlags.DontSave;
                tex.wrapMode=TextureWrapMode.Clamp;
                tex.filterMode=FilterMode.Trilinear;
                tex.anisoLevel=8;
                paint=tex;
            }
            material.SetTexture("_BaseMap",paint);
            material.SetColor("_BaseColor",Color.white);
            material.SetFloat("_UseLivery",0f);
            material.SetFloat("_UseSurfaceDetail",0f);
            material.SetFloat("_IndirectOcclusion",.66f);
            material.SetFloat("_Metallic",.06f);
            material.SetFloat("_Smoothness",.16f);
        }

        static int Bind(Transform part, bool prefab)
        {
            int side;
            if (part.name==Prefix+"L") side=0;
            else if (part.name==Prefix+"R") side=1;
            else return 0;
            var root=part.Find("MIG31_Visual_intake_"+(side==0?"L":"R"));
            if (!root) return 0;
            int found=0;
            foreach (Transform child in root)
            {
                if (!child.name.StartsWith("MIG31_Batch_",StringComparison.Ordinal)) continue;
                var renderer=child.GetComponent<MeshRenderer>();
                var filter=child.GetComponent<MeshFilter>();
                if (!renderer || !filter || !renderer.sharedMaterial) continue;
                if (!renderer.sharedMaterial.name.StartsWith("MIG31_Duct_retained",StringComparison.Ordinal)) continue;
                if (filter.sharedMesh!=Liner(side) || renderer.sharedMaterial.GetTexture("_BaseMap")!=paint)
                {
                    if (prefab)
                    {
                        if (!lining)
                        {
                            lining=new Material(renderer.sharedMaterial) {name="MIG31_Duct_retained_liner",hideFlags=HideFlags.DontSave};
                            Finish(lining);
                        }
                        renderer.sharedMaterial=lining;
                    }
                    // A spawn before encyclopedia registration uses its own UnitPart material.
                    else Finish(renderer.material);
                    filter.sharedMesh=Liner(side);
                }
                found++;
            }
            return found;
        }

        internal static void Register(GameObject prefab)
        {
            if (!prefab || bound==prefab) return;
            try
            {
                int count=0;
                foreach (var part in prefab.GetComponentsInChildren<UnitPart>(true)) count+=Bind(part.transform,true);
                if (count==6) bound=prefab;
            }
            catch (Exception e) { Warn(e.Message); }
        }

        static void Postfix(Unit __instance)
        {
            if (!(__instance is Aircraft a) || !a || !a.definition || a.definition.jsonKey!="MIG31BM" ||
                GameManager.IsHeadless || a.partLookup==null) return;
            try
            {
                int count=0;
                foreach (var part in a.partLookup) if (part) count+=Bind(part.transform,false);
                if (count!=6) Warn("expected six LOD renderers, found "+count);
                else if (!logged)
                {
                    logged=true;
                    Plugin.Log?.LogInfo("MiG-31 inlet liners active on both sides, 6 LOD renderers, "+paint.mipmapCount+" mips.");
                }
            }
            catch (Exception e) { Warn(e.Message); }
        }

        static void Warn(string why)
        {
            if (warned) return;
            warned=true;
            Plugin.Log?.LogWarning("MiG-31 inlet liner fallback: "+why);
        }

        internal static void Dispose()
        {
            foreach (var m in liners) if (m) Object.Destroy(m);
            if (lining) Object.Destroy(lining);
            if (paint) Object.Destroy(paint);
            bound=null;
        }
    }
}
