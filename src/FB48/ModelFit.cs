using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace FB48
{
    // Visual clearance for Skua preview & player instances. These are half-width,
    // height and length limits in the local coordinates of each model socket.
    // Adjacent horizontal intervals are disjoint even with both full-width models.
    internal static class ModelFit
    {
        static readonly Vector3[] room={
            Vector3.zero,new Vector3(.935f,1.45f,8.10f),new Vector3(.712f,1.35f,7.6f),
            new Vector3(.610f,1.27f,5.5f),new Vector3(.414f,1.06f,4.9f),
            new Vector3(.205f,.88f,7.60f)
        };
        static readonly Dictionary<GameObject, Bounds> bounds = new Dictionary<GameObject, Bounds>();
        static readonly Dictionary<GameObject,float> variantGaps = new Dictionary<GameObject,float>();
        static Mesh shoe;
        // Props from other aircraft use different pivot offsets. Accumulate
        // all renderer boxes, including inactive variants, in socket space.
        static Bounds Measure(GameObject template)
        {
            if(bounds.TryGetValue(template,out var result))return result;
            var root=template.transform;
            var inv=root.parent?root.parent.worldToLocalMatrix:Matrix4x4.identity;
            bool found=false;
            float skin=float.NegativeInfinity;
            foreach(var renderer in template.GetComponentsInChildren<MeshRenderer>(true))
            {
                var b=renderer.localBounds;
                if(b.size.sqrMagnitude<=.00001f)continue;
                var m=inv*renderer.localToWorldMatrix;
                var half=b.extents;
                float Radius(int i)=>Mathf.Abs(m[i,0])*half.x+Mathf.Abs(m[i,1])*half.y+Mathf.Abs(m[i,2])*half.z;
                var box=new Bounds(m.MultiplyPoint3x4(b.center),2*new Vector3(Radius(0),Radius(1),Radius(2)));
                if(renderer.enabled && !renderer.forceRenderingOff)skin=Mathf.Max(skin,box.max.y);
                if(!found) result=box;
                else result.Encapsulate(box);
                found=true;
            }
            bounds[template]=result;
            if(found && !float.IsNegativeInfinity(skin) && result.max.y-skin>.01f)
                variantGaps[template]=result.max.y-skin;
            return result;
        }
        internal static bool CanShow(WeaponMount option,int i)
        {
            if(!option)return true;
            if(option==Plugin.RangeTank)return i==1;
            if(!option.prefab)return false;
            var b=Measure(option.prefab);
            var limit=room[i];
            return b.size.sqrMagnitude>.00001f && Mathf.Abs(b.center.x)+b.extents.x<=limit.x &&
                b.size.y<=limit.y && b.size.z<=limit.z;
        }
        static string Label(WeaponMount m)
        {
            string name=string.IsNullOrWhiteSpace(m.mountName)?m.jsonKey:m.mountName;
            var normalized=string.Concat(name.Where(c=>!char.IsWhiteSpace(c))).Replace('×','x').ToUpperInvariant();
            // Third-party labels can describe a donor aircraft's position.
            // Keep names for distinct game variants and count differences.
            if(normalized.EndsWith("(BAY)",StringComparison.Ordinal))return normalized.Substring(0,normalized.Length-5);
            if(normalized.EndsWith("(SIDE)",StringComparison.Ordinal))return normalized.Substring(0,normalized.Length-6);
            return normalized;
        }

        internal static void Consolidate(HardpointSet[] sets,AircraftParameters data)
        {
            for(int i=1;i<sets.Length;i++)
            {
                var list=sets[i].weaponOptions;
                // Retain the exact keys referenced by named presets. Select one
                // native variant for each other display name / piece count.
                var pinned=new HashSet<WeaponMount>(data.StandardLoadouts.Select(row=>row.loadout.Weapons()[i]));
                var winners=list.Where(m=>m && CanShow(m,i))
                    .GroupBy(m=>(Label(m),m.ammo))
                    .Select(g=>g.OrderByDescending(m=>pinned.Contains(m))
                        .ThenByDescending(m=>m.jsonKey.EndsWith("_single",StringComparison.Ordinal))
                        .ThenBy(m=>m.jsonKey.Length)
                        .ThenBy(m=>m.jsonKey,StringComparer.Ordinal).First()).ToArray();
                list.Clear();
                list.Add(null);
                list.AddRange(winners);
            }
        }
        // When the simplified LOD projects above the displayed surface, continue
        // the Skua's own upper fairing to that surface with a small tapered insert.
        // Its lifetime follows the preview item. It has no physics components.
        static void FillGap(Transform at,Transform item,float gap,MeshRenderer finish)
        {
            const string id="FB48_Fairing";
            if(!finish || item.Find(id))return;
            if(!shoe)
            {
                var p=new List<Vector3>();var triangles=new List<int>();
                for(int i=0;i<2;i++)
                {
                    float w=i==0?.069f:.049f;
                    float l=i==0?.27f:.20f;
                    p.Add(new Vector3(-w,-i,-l)); p.Add(new Vector3(w,-i,-l));
                    p.Add(new Vector3(w,-i,l)); p.Add(new Vector3(-w,-i,l));
                }
                for(int i=0;i<4;i++)
                {
                    int j=(i+1)%4;
                    triangles.AddRange(new[]{i,j,j+4,i,j+4,i+4});
                }
                triangles.AddRange(new[]{0,2,1,0,3,2,4,5,6,4,6,7});
                shoe=new Mesh{name=id,vertices=p.ToArray(),triangles=triangles.ToArray(),
                    uv=Enumerable.Repeat(new Vector2(.8125f,.8125f),8).ToArray()};
                shoe.RecalculateNormals();
            }
            var pad=new GameObject(id){layer=finish.gameObject.layer};
            pad.transform.SetParent(at,false);
            pad.transform.localPosition=Vector3.up*.002f;
            pad.transform.localScale=new Vector3(1,gap+.012f,1);
            pad.transform.SetParent(item,true);
            pad.AddComponent<MeshFilter>().sharedMesh=shoe;
            pad.AddComponent<MeshRenderer>().sharedMaterial=finish.sharedMaterial;
        }
        internal static void SeatModels(HardpointSet[] sets,MeshRenderer finish)
        {
            for(int i=1;i<sets.Length;i++)
            {
                var selected=sets[i].mount.WeaponMount;
                if(!selected || !selected.prefab || selected==Plugin.RangeTank)continue;
                var b=Measure(selected.prefab);
                var rest=selected.prefab.transform.localPosition;
                // The top edge meets the visible shoe. Recompute from the prefab
                // each time so preview changes and rearming never compound offsets.
                var offset=new Vector3(0f,.002f-b.max.y,-b.center.z);
                foreach(var slot in sets[i].hardpoints)
                {
                    var item=Fields.Get<GameObject>(slot,"spawnedPrefab");
                    if(item && item.transform.parent==slot.transform)
                    {
                        item.transform.localPosition=rest+offset;
                        if(i<5 && variantGaps.TryGetValue(selected.prefab,out var gap))
                            FillGap(slot.transform,item.transform,gap,finish);
                    }
                }
            }
        }
    }
}
