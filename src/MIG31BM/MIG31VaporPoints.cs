// R081: vapour emit points. The VaporEffect emit transforms are unchanged FS-12
// donor data: the builder moves part pivots while holding children in place, so
// the wingtip vortices started about 4.4 m inboard, low and forward of the
// MiG-31 tips (inside the outer wing) and the wing vapour under the intake.
// VaporEmitter.Emit uses only the emit transform's position, so each point is
// re-seated under the part that owns that piece of wing, at a fixed part-local
// position. Owner frames have identity rotation in the prefab root frame:
// MIG31_Part_wing_outer_L (-4.5953, 0.5446, -2.8520), MIG31_Part_wing_L
// (-1.55, 0.7289, -0.5738).
//   wingtipvortex_X: root (+-6.700, 0.357, -4.800), the outboard trailing corner
//                    of the fixed tip (Wing_FixedTip trailing edge), mid-thickness
//   wingVapor_X:     root (+-2.90, 0.95, 0.30), inner-wing leading edge just above
//                    the upper surface (cone emitter, streams aft over the wing)
// Missing names are logged and the native points kept.
//
// R083 (MiG-31BM 0.1.53, FINAL.md 6.3; port of Su-35 Runtime107): the outer wing
// is cut at |x| 5.66, so the vortex point (|x| 6.70) belongs to MIG31_Part_WingTip_X.
// When exactly one registered own part of that name exists (found through
// partLookup: CreateRB may already have unparented it), the point is seated under
// it at the same root-space position and root-relative orientation, converted to
// that part's local frame at the first seating (spawn, prefab pose); a point that
// already sits under it is left alone. With an older bundle the point falls back
// to wing_outer_X at the 0.1.52 local offset (the same root-space point).
// wingVapor_X stays on wing_X (|x| 2.90 < 3.37, the wing/WingMid cut; wing_X
// keeps its origin).
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MIG31.Runtime
{
    internal static class VaporPoints
    {
        sealed class Point{public string name,parent,preferred;public Vector3 local,rootPoint;}
        static readonly Point[] Points={
            new Point{name="wingtipvortex_L",parent="MIG31_Part_wing_outer_L",preferred="MIG31_Part_WingTip_L",local=new Vector3(-2.1047f,-0.1876f,-1.9480f),rootPoint=new Vector3(-6.700f,0.357f,-4.800f)},
            new Point{name="wingtipvortex_R",parent="MIG31_Part_wing_outer_R",preferred="MIG31_Part_WingTip_R",local=new Vector3(2.1047f,-0.1876f,-1.9480f),rootPoint=new Vector3(6.700f,0.357f,-4.800f)},
            new Point{name="wingVapor_L",parent="MIG31_Part_wing_L",local=new Vector3(-1.35f,0.2211f,0.8738f)},
            new Point{name="wingVapor_R",parent="MIG31_Part_wing_R",local=new Vector3(1.35f,0.2211f,0.8738f)},
        };
        static readonly HashSet<int> reported=new HashSet<int>();
        internal static void Apply(Aircraft aircraft)
        {
            if(!aircraft||aircraft.definition==null||aircraft.definition.jsonKey!="MIG31BM"||!aircraft.gameObject.scene.IsValid())return;
            try
            {
                var roots=new[]{aircraft.transform}.Concat((aircraft.partLookup??new List<UnitPart>()).Where(p=>p).Select(p=>p.transform)).Distinct().ToArray();
                var all=roots.SelectMany(r=>r.GetComponentsInChildren<Transform>(true)).Distinct().ToArray();
                int moved=0;var missing=new List<string>();var owners=new List<string>();
                foreach(var point in Points)
                {
                    var t=all.Where(x=>x.name==point.name).ToArray();
                    string parentName=point.parent;Vector3 local=point.local;Quaternion rotation=Quaternion.identity;
                    Transform[] parent=null;
                    if(point.preferred!=null)
                    {
                        var preferred=all.Where(x=>x.name==point.preferred&&x.GetComponent<UnitPart>() is UnitPart part&&part.parentUnit==aircraft).ToArray();
                        if(preferred.Length==1)
                        {
                            parentName=point.preferred;parent=preferred;
                            if(t.Length==1&&t[0].parent==preferred[0])continue;   // seated already (keeps the spawn-pose placement)
                            // First seating happens at spawn, with every part in its prefab pose relative to the aircraft.
                            local=preferred[0].InverseTransformPoint(aircraft.transform.TransformPoint(point.rootPoint));
                            rotation=Quaternion.Inverse(preferred[0].rotation)*aircraft.transform.rotation;
                        }
                    }
                    if(parent==null)parent=all.Where(x=>x.name==parentName).ToArray();
                    if(t.Length!=1||parent.Length!=1){missing.Add(point.name+"("+t.Length+")->"+parentName+"("+parent.Length+")");continue;}
                    if(t[0].parent==parent[0]&&(t[0].localPosition-local).sqrMagnitude<1e-8f)continue;
                    t[0].SetParent(parent[0],false);t[0].localPosition=local;t[0].localRotation=rotation;moved++;owners.Add(point.name+"->"+parentName);
                }
                if(missing.Count>0)Plugin.Log.LogWarning("MiG-31 vapour points left native (transforms not found once): "+string.Join(", ",missing));
                if(moved>0&&reported.Add(aircraft.GetInstanceID()))Plugin.Log.LogInfo("MiG-31 vapour points re-seated: "+moved+" of "+Points.Length+" (wingtip vortices at the outboard trailing tip corners): "+string.Join(", ",owners)+".");
            }
            catch(Exception e){Plugin.Log.LogError("MiG-31 vapour point setup failed; native points kept: "+e);}
        }
    }

    [HarmonyPatch(typeof(Unit),"InitializeUnit")]
    internal static class VaporPointsInitialize
    {
        static void Postfix(Unit __instance){if(__instance is Aircraft a)VaporPoints.Apply(a);}
    }

    // Before native CreateRB splits the connected AeroParts into scene roots.
    [HarmonyPatch(typeof(Aircraft),"SetComplexPhysics")]
    internal static class VaporPointsBeforeComplexPhysics
    {
        static void Prefix(Aircraft __instance){VaporPoints.Apply(__instance);}
    }
}
