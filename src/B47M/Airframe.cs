using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace B47M
{
    internal sealed class Airframe
    {
        readonly Aircraft a;
        internal CanopyRig rig;
        internal readonly Dictionary<string,UnitPart> parts;
        Dictionary<string,Transform> nodes;
        internal readonly StatusPanel panel=new StatusPanel();
        internal Airframe(Aircraft aircraft)
        {
            a=aircraft;
            parts=a.GetComponentsInChildren<UnitPart>(true).ToDictionary(p=>p.name);
        }
        internal Vector3 World(Vector3 p)=>a.transform.TransformPoint(p);
        internal Transform ColliderOwner(string key)=>parts[key].transform;
        internal Transform Owner(string key,string motion)
        {
            if(motion.StartsWith("B47Pedal") || motion=="B47Column" || motion=="B47Stick" || motion=="B47PowerL" || motion=="B47PowerR")return nodes[motion];
            if(motion=="Canopy")return rig.lid.ejectionTransform;
            if(motion=="B47EjectSeat")return rig.seat;
            if(motion=="Rudder")return nodes["B47M_Pivot_rudder"];
            if(motion.StartsWith("gear_")||motion.StartsWith("wheel_")||motion.StartsWith("B47M_"))return nodes[motion];
            if(nodes.TryGetValue("B47M_Pivot_"+key,out var pivot))return pivot;
            return ColliderOwner(key);
        }
        internal void Build(AircraftDefinition def)
        {
            foreach(var group in a.GetComponentsInChildren<LODGroup>(true))group.enabled=false;
            var preserve=new HashSet<string>{"navlight_L","navlight_R","gearLight_F"};
            foreach(var r in a.GetComponentsInChildren<Renderer>(true))
            {
                if(!(r is MeshRenderer || r is SkinnedMeshRenderer) || r.GetComponentInParent<Pilot>(true) || preserve.Contains(r.name))continue;
                r.forceRenderingOff=true;
                if(r.TryGetComponent<MeshFilter>(out var mf)) mf.sharedMesh=null;
                if(r is SkinnedMeshRenderer skin)skin.sharedMesh=null;
            }
            Fields.Set(a,"cockpitRenderers",Array.Empty<Renderer>());
            Fields.Set(a,"exteriorRenderers",Array.Empty<Renderer>());
            Flight.Configure(a,def,parts);
            PilotControls.Install(a,parts["cockpit"]);
            StoreBay.Install(a,parts["B47M"]);
            nodes=a.GetComponentsInChildren<Transform>(true).GroupBy(t=>t.name).ToDictionary(t=>t.Key,t=>t.First());
            rig=CanopyRig.Build(a,nodes["canopyHinge"],parts["cockpit"]);
            var seat=a.pilots.First();
            seat.transform.position+=World(new Vector3(0f,1.43f,11.63f))-a.cockpitViewPoint.position;
            foreach(var side in new[]{"L","R"})
            {
                float d=side=="L"?-1:1;
                if(nodes.TryGetValue("navlight_"+side,out var lamp))
                {
                    var glow=lamp.Find(lamp.name+"_effects");
                    lamp.position+=World(new Vector3(17.62f*d,.36f,-5.69f))-(glow?glow:lamp).position;
                }
            }
            if(nodes.TryGetValue("gearLight_F",out var landing))
            {
                landing.SetParent(nodes["gear_F_sprung"],true);
                var glow=landing.Find("gearLight_F_effects");
                var beam=glow?glow:landing;
                landing.position+=World(new Vector3(-.11f,-1.24f,7.22f))-beam.position;
                // The original lamp was on a door that rotated when extended.
                // The B47's lamp is upright on the sprung leg with the gear down.
                beam.rotation=a.transform.rotation*Quaternion.Euler(4.6f,0,0);
            }
            var model=new Model(this,a);
            model.Attach();
            model.BindColliders();
        }
    }

    // One shared finish per severity. A unit section moves with its own renderers
    // when it comes away. Restore the clean layer on native repair.
    public sealed class Weathering:MonoBehaviour
    {
        public Material[] paint,hardware,glass;
        sealed class Patch
        {
            internal UnitPart part;
            internal MeshRenderer renderer;
            internal Material[] materials;
            internal int old;
        }
        readonly List<Patch> panels=new List<Patch>();
        // Native physics can unlink parts before Start. Unity remaps the prefab
        // references on each clone, including panels on the tips and undercarriage.
        public MeshRenderer[] renderers;
        public UnitPart[] regions;
        void Start()
        {
            for(int i=0;i<renderers.Length;++i)
            {
                var r=renderers[i];
                if(!r)continue;
                Material[] m=r.name.Contains("_Paint_")?paint:r.name.Contains("_Palette_")?hardware:r.name.Contains("_Amber_")?glass:null;
                if(m==null || m.Length==0)continue;
                var owner=regions[i];
                if(owner)panels.Add(new Patch{part=owner,renderer=r,materials=m});
            }
            InvokeRepeating(nameof(Refresh),.1f,.18f);
        }
        void Refresh()
        {
            foreach(var p in panels)
            {
                if(!p.part || !p.renderer)continue;
                float hp=p.part.hitPoints;
                int index=Math.Min(p.materials.Length-1,p.part.IsDetached() || hp<24 ? 3 : hp<55 ? 2 : hp<82 ? 1 : 0);
                if(index==p.old)continue;
                p.renderer.sharedMaterial=p.materials[index];
                p.old=index;
            }
        }
    }
}
