using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace MH47
{
    /// <summary>
    /// Fewer triangles for a camera that cannot see them. The rooms of the aircraft (cockpit, cabin, hold) hold 40 % of its triangles, and Model.cs draws them
    /// in full out to half a kilometre. From Close metres on, their hardware and lettering show the second level, while skin, glass, doors and screens stay as they
    /// are. From there on the hardware of the cabin and hold casts no shadow either: the skin around it does. Works on the finished LOD groups of each spawned aircraft; the first level is
    /// untouched, so the view from the seats, the zoomed view and the triangle budget are the same as before.
    /// </summary>
    public sealed class Economy : MonoBehaviour
    {
        const float Close=22f;                                      // metres at 60 degrees of view and the LOD bias of 2 that the game runs with
        const float Shrink=.5f;                                     // size and heights of a group together: no distance changes, but Close stays under a height of 1
        static readonly string[] Rooms={"cockpit","cabin_F","floor","floor_R","wall_L","wall_R","gunbay_L","gunbay_R","fuselage_R","MH47","tail","ramp"},
            Unshadowed={"cabin_F","floor","floor_R","wall_L","wall_R","gunbay_L","gunbay_R","fuselage_R","MH47"};

        static bool Inner(Renderer r)=>r && (r.name.IndexOf("_Mech_",StringComparison.Ordinal)>=0 || r.name.IndexOf("_Palette_",StringComparison.Ordinal)>=0);

        void Awake()
        {
            var aircraft=GetComponent<Aircraft>();
            if(!aircraft)return;
            foreach(var part in aircraft.GetComponentsInChildren<UnitPart>(true))
            {
                if(Array.IndexOf(Rooms,part.name)<0)continue;
                foreach(Transform node in part.transform)
                    if(node.name=="MH47_LOD" && node.TryGetComponent<LODGroup>(out var group))Split(group,Array.IndexOf(Unshadowed,part.name)>=0);
            }
        }
        static void Split(LODGroup group,bool unshadowed)
        {
            var old=group.GetLODs();
            float size=group.size*Shrink,near=size*2f/(2f*Close*Mathf.Tan(30f*Mathf.Deg2Rad));
            if(old.Length<2 || !old[0].renderers.Any(Inner) || !old[1].renderers.Any(Inner) || near>=1f || near<=old[0].screenRelativeTransitionHeight*Shrink*1.02f)return;   // the last one also when it has run before
            var made=new List<LOD>{new LOD(near,old[0].renderers),
                new LOD(old[0].screenRelativeTransitionHeight*Shrink,old[0].renderers.Where(r=>!Inner(r)).Concat(old[1].renderers.Where(Inner)).ToArray())};
            for(int i=1;i<old.Length;i++)made.Add(new LOD(old[i].screenRelativeTransitionHeight*Shrink,old[i].renderers));
            group.SetLODs(made.ToArray());group.size=size;
            if(!unshadowed)return;
            foreach(var level in old.Skip(1))
                foreach(var r in level.renderers)if(Inner(r))r.shadowCastingMode=ShadowCastingMode.Off;
        }
    }
}
