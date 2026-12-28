using System;
using System.Collections.Generic;
using UnityEngine;

namespace B1B
{
    /// <summary>
    /// Builds the moving nodes listed in Rig.g.cs on the inactive prefab. For every row there is a fixed
    /// frame B1B_Axis_[name] at the hinge whose local X is the hinge axis, and under it the moving node [name]
    /// at identity. Local X angle (degrees) and the slide are the only things that ever change.
    /// </summary>
    internal static class RigFrames
    {
        static readonly Dictionary<string,RigRow> index=new Dictionary<string,RigRow>();
        internal static RigRow Row(string name)
        {
            if(index.Count==0)foreach(var r in Rig.Rows)index.Add(r.name,r);
            return index.TryGetValue(name,out var row)?row:throw new KeyNotFoundException("B-1B rig has no row "+name);
        }
        /// <summary>Creates one node. The aircraft must be in its build pose (wings at Rig.SweepMin, part axes level).
        /// parent = the part transform, or the moving node named by row.parent.</summary>
        internal static Transform Build(Transform root,Transform parent,string name)
        {
            var r=Row(name);
            var up=Vector3.up-r.axis*Vector3.Dot(Vector3.up,r.axis);
            if(up.sqrMagnitude<.01f)up=Vector3.forward-r.axis*Vector3.Dot(Vector3.forward,r.axis);
            up.Normalize();
            var axis=new GameObject("B1B_Axis_"+name).transform;
            axis.gameObject.layer=parent.gameObject.layer;
            axis.SetParent(parent,false);
            axis.SetPositionAndRotation(root.TransformPoint(r.pivot),root.rotation*Quaternion.LookRotation(Vector3.Cross(r.axis,up),up));
            var node=new GameObject(name).transform;
            node.gameObject.layer=parent.gameObject.layer;
            node.SetParent(axis,false);
            if(r.rest!=0)node.localRotation=Quaternion.Euler(r.rest,0,0);
            return node;
        }
        /// <summary>Slide vector of the row in the axis frame (metres at control 1).</summary>
        internal static Vector3 Slide(Transform root,Transform node,string name)=>
            node.parent.InverseTransformDirection(root.TransformDirection(Row(name).slide));
        /// <summary>Pose a node at control k (0..1 for most channels, -1..1 for pitch, roll, yaw, vane).</summary>
        internal static void Set(Transform node,RigRow row,Vector3 localSlide,float k)
        {
            node.localRotation=Quaternion.Euler(row.rest+row.full*k,0,0);
            node.localPosition=localSlide*k;
        }
    }
}
