using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KC46
{
    /// <summary>
    /// Names of the inactive prefab while it is being built: donor transforms, rows of Rig.g.cs, nodes made by a lane.
    /// Node(name) returns the existing transform or creates the rig row (its parents first), so the order of the
    /// lanes does not matter. Valid only inside Airframe.Build. Components keep their own public references for the clones.
    /// </summary>
    internal static class Rigging
    {
        static Aircraft plane;
        static Dictionary<string,UnitPart> regions;
        static readonly Dictionary<string,Transform> nodes=new Dictionary<string,Transform>();
        internal static void Begin(Aircraft a,Dictionary<string,UnitPart> parts)
        {
            plane=a;regions=parts;nodes.Clear();Scan();
        }
        static void Scan()
        {
            foreach(var t in plane.GetComponentsInChildren<Transform>(true))
                if(!nodes.TryGetValue(t.name,out var known) || !known)nodes[t.name]=t;
        }
        internal static Transform Root=>plane.transform;
        internal static void Log(string text)=>Debug.Log("[KC-46] "+text);
        internal static Dictionary<string,Transform> All{get{Scan();return nodes;}}
        /// <summary>Part by name. Without the extra parts fin, rudder and boom are nodes on the tail cone.</summary>
        internal static UnitPart Part(string name)=>regions.TryGetValue(name,out var p) || !ExtraParts.Enabled && (name=="fin" || name=="rudder" || name=="boom") && regions.TryGetValue("tail",out p)
            ?p:throw new KeyNotFoundException("KC-46 has no part "+name);
        internal static bool IsRow(string name)=>Array.Exists(Rig.Rows,r=>r.name==name);
        /// <summary>Existing transform or null. Never creates.</summary>
        internal static Transform Find(string name)
        {
            if(nodes.TryGetValue(name,out var t) && t)return t;
            Scan();
            return nodes.TryGetValue(name,out t) && t?t:null;
        }
        /// <summary>Existing transform, else the rig row of that name built on its parent node or owner part.</summary>
        internal static Transform Node(string name)
        {
            var t=Find(name);
            if(t)return t;
            var row=RigFrames.Row(name);
            t=RigFrames.Build(Root,string.IsNullOrEmpty(row.parent)?Part(row.owner).transform:Node(row.parent),name);
            nodes[name]=t;nodes[t.parent.name]=t.parent;
            return t;
        }
        /// <summary>Rows whose name starts with the prefix, in table order. Use it where the count can change.</summary>
        internal static IEnumerable<RigRow> Rows(string prefix)=>Rig.Rows.Where(r=>r.name.StartsWith(prefix,StringComparison.Ordinal));
        /// <summary>Make a hand-built or cloned transform the one that art and other lanes get under this name.</summary>
        internal static Transform Adopt(string name,Transform t){t.name=name;nodes[name]=t;return t;}
        /// <summary>Create every row that no lane asked for.</summary>
        internal static void Complete(){foreach(var row in Rig.Rows)Node(row.name);}
    }

    internal sealed class Airframe
    {
        readonly Aircraft a;
        internal readonly Dictionary<string,UnitPart> parts;
        internal readonly StatusPanel panel=new StatusPanel();
        internal Airframe(Aircraft aircraft)
        {
            a=aircraft;
            parts=a.GetComponentsInChildren<UnitPart>(true).ToDictionary(p=>p.name);
        }
        internal Vector3 World(Vector3 p)=>a.transform.TransformPoint(p);
        internal Transform ColliderOwner(string key)=>Rigging.Part(key).transform;
        /// <summary>Interior art that stays with its part and is not drawn from afar (L34). These names have no rig row.</summary>
        internal static bool Interior(string motion)=>motion.StartsWith("KC46In",StringComparison.Ordinal) && !Rigging.IsRow(motion);
        // A mesh rides its rig node, else the hinge of its part, else the part. An unknown motion name is an art error.
        internal Transform Owner(string key,string motion)=>
            Interior(motion) ? ColliderOwner(key) : motion!="Fixed" ? Rigging.Node(motion) :
            Rigging.Find("KC46_Pivot_"+key) is Transform pivot && pivot ? pivot : ColliderOwner(key);
        internal void Build(AircraftDefinition def)
        {
            Rigging.Begin(a,parts);
            var donorSkin=Paintwork.FindDonorSkin(a);
            foreach(var group in a.GetComponentsInChildren<LODGroup>(true))group.enabled=false;
            foreach(var r in a.GetComponentsInChildren<Renderer>(true))
            {
                if(!(r is MeshRenderer || r is SkinnedMeshRenderer) || r.GetComponentInParent<Pilot>(true) || Native.Contains(r.name))continue;
                r.forceRenderingOff=true;
                if(r.TryGetComponent<MeshFilter>(out var mf)) mf.sharedMesh=null;
                if(r is SkinnedMeshRenderer skin)skin.sharedMesh=null;
            }
            Fields.Set(a,"cockpitRenderers",Array.Empty<Renderer>());
            Fields.Set(a,"exteriorRenderers",Array.Empty<Renderer>());
            Flight.Configure(a,def,parts);
            PilotControls.Install(a,parts["cockpit"]);
            StandbyInstruments.Install(a,parts["cockpit"]);
            CrewEscape.Configure(a,Rigging.Part("cockpit"));
            Rigging.Complete();
            BoomVisual.Install(a);
            CargoDoor.Install(a);
            Lamps.Mount(a,parts,Rigging.All);
            var model=new Model(this,a,donorSkin);
            model.Attach(a.pilots.Take(2).SelectMany(Figure),a.pilots.Skip(2).SelectMany(Figure));
            model.BindColliders();
            ExtraParts.ReadBack(a);
        }
        static IEnumerable<Renderer> Figure(Pilot p)=>p.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        // Lamps and exhaust renderers that the systems lane moves instead of replacing.
        static readonly HashSet<string> Native=new HashSet<string>{"navlight_L","navlight_R","gearLight_F",
            "thrustTransform_L","thrustTransform_R"};
    }
}
