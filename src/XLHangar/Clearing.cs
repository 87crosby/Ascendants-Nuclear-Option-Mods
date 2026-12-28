using System.Collections;
using HarmonyLib;
using NuclearOption.Effects;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace XLHangar
{
    /// <summary>Takes away the trees where the hangar stands. The game's trees are only a list of positions on the graphics card, without anything to
    /// bump into, and no building removes them: at North Boscali a wood stood in the hall. Runs on every player's computer, whoever placed the hangar.</summary>
    internal sealed class Clearing : MonoBehaviour
    {
        const float Side = 78.5f, Back = -60.5f, Front = 61f, ApronSide = 65f, ApronEnd = 120f;                                         // metres from the centre of the hall
        static readonly AccessTools.FieldRef<DetailRenderer, TreeRenderer[]> Woods = AccessTools.FieldRefAccess<DetailRenderer, TreeRenderer[]>("treeRenderers");
        static readonly AccessTools.FieldRef<TreeRenderer, GraphicsBuffer> Trees = AccessTools.FieldRefAccess<TreeRenderer, GraphicsBuffer>("treePositionBuffer");
        static readonly AccessTools.FieldRef<TreeRenderer, Mesh> Look = AccessTools.FieldRefAccess<TreeRenderer, Mesh>("mesh");

        IEnumerator Start()
        {
            if (GameManager.IsHeadless || !DetailRenderer.IsSupported()) yield break;
            yield return null; yield return null;                                                   // by now the hangar has been moved to its place
            for (int tries = 0; !Ready(); tries++) { if (tries > 120) yield break; yield return new WaitForSecondsRealtime(.5f); }
            foreach (var wood in Woods(SceneSingleton<DetailRenderer>.i))
            {
                var list = wood ? Trees(wood) : null; if (list == null) continue;
                var size = Look(wood) ? Look(wood).bounds : default; float crown = Mathf.Clamp(Mathf.Max(size.max.x, size.max.z, -size.min.x, -size.min.z), 4f, 60f);     // one "tree" of the stock maps is a whole clump
                if (SystemInfo.supportsAsyncGPUReadback) AsyncGPUReadback.Request(list, answer => { if (this && !answer.hasError && list.IsValid()) Sink(list, answer.GetData<Vector3>(), crown); });
                else { var all = new Vector3[list.count]; list.GetData(all); using (var copy = new NativeArray<Vector3>(all, Allocator.Temp)) Sink(list, copy, crown); }
            }
        }

        static bool Ready()
        {
            var detail = SceneSingleton<DetailRenderer>.i; if (!detail || Woods(detail) == null) return false;
            foreach (var wood in Woods(detail)) if (wood && Trees(wood) == null) return false;
            return true;
        }

        void Sink(GraphicsBuffer list, NativeArray<Vector3> trees, float crown)
        {
            var at = transform.GlobalPosition(); Vector3 right = transform.right, ahead = transform.forward; var gone = new Vector3[1]; int count = 0;
            for (int i = 0; i < trees.Length; i++)
            {
                var t = trees[i]; float dx = t.x - at.x, dz = t.z - at.z; if (dx > 200f || dx < -200f || dz > 200f || dz < -200f || t.y < -1000f) continue;
                if (!Covers(dx * right.x + dz * right.z, dx * ahead.x + dz * ahead.z, crown)) continue;
                gone[0] = new Vector3(t.x, -100000f, t.z); list.SetData(gone, 0, i, 1); count++;     // the list keeps its length and order, the game relies on both
            }
            if (count > 0) Plugin.Log.LogInfo($"{count} trees or clumps of trees ({crown:F0} m) taken away at the XL hangar at {at.x:F0} / {at.z:F0}");
        }

        /// <summary>Does a tree reach into the hall or over the apron?</summary>
        internal static bool Covers(float x, float z, float crown) => Gap(x, z, Side, Back, Front) < crown || Gap(x, z, ApronSide, Front, ApronEnd) < crown;
        internal static float Gap(float x, float z, float side, float back, float front) { float a = Mathf.Max(0f, Mathf.Abs(x) - side), b = Mathf.Max(0f, back - z, z - front); return Mathf.Sqrt(a * a + b * b); }
    }
}
