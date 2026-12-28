using System;
using System.Collections.Generic;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// Builds the moving nodes listed in Rig.g.cs on the inactive prefab. For every row there is a fixed
    /// frame MH47_Axis_[name] at the hinge whose local X is the hinge axis, and under it the moving node [name]
    /// at identity. Local X angle (degrees) and the slide are the only things that ever change.
    /// </summary>
    internal static class RigFrames
    {
        static readonly Dictionary<string,RigRow> index=new Dictionary<string,RigRow>();
        internal static RigRow Row(string name)
        {
            if(index.Count==0)foreach(var r in Rig.Rows)index.Add(r.name,r);
            return index.TryGetValue(name,out var row)?row:throw new KeyNotFoundException("MH-47 rig has no row "+name);
        }
        /// <summary>Creates one node. The aircraft must be in its build pose (part axes level).
        /// parent = the part transform, or the moving node named by row.parent.</summary>
        internal static Transform Build(Transform root,Transform parent,string name)
        {
            var r=Row(name);
            var up=Vector3.up-r.axis*Vector3.Dot(Vector3.up,r.axis);
            if(up.sqrMagnitude<.01f)up=Vector3.forward-r.axis*Vector3.Dot(Vector3.forward,r.axis);
            up.Normalize();
            var axis=new GameObject("MH47_Axis_"+name).transform;
            axis.gameObject.layer=parent.gameObject.layer;
            axis.SetParent(parent,false);
            axis.SetPositionAndRotation(root.TransformPoint(r.pivot),root.rotation*Quaternion.LookRotation(Vector3.Cross(r.axis,up),up));
            var node=new GameObject(name).transform;
            node.gameObject.layer=parent.gameObject.layer;
            node.SetParent(axis,false);
            if(r.rest!=0)node.localRotation=Quaternion.Euler(r.rest,0,0);
            return node;
        }
        /// <summary>Rest attitude of a part on the level aircraft: the masts lean forward (shape.TILT), so the two hub parts are turned as a whole. RotorShaft takes
        /// the up axis of its own part as the shaft, and the game looks for it on the part (Design/notes/donor.md). Every other part is level.</summary>
        internal static Quaternion Lean(string part)=>part=="hub_F" || part=="hub_A"?Quaternion.FromToRotation(Vector3.up,Row("MH47_Spin_"+part[4]).axis):Quaternion.identity;
        /// <summary>Slide vector of the row in the axis frame (metres at control 1).</summary>
        internal static Vector3 Slide(Transform root,Transform node,string name)=>
            node.parent.InverseTransformDirection(root.TransformDirection(Row(name).slide));
        /// <summary>Pose a node at control k (0..1 for most channels, -1..1 for pitch, roll, yaw).</summary>
        internal static void Set(Transform node,RigRow row,Vector3 localSlide,float k)
        {
            node.localRotation=Quaternion.Euler(row.rest+row.full*k,0,0);
            node.localPosition=localSlide*k;
        }
    }
}
