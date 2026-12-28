using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace J10C
{
    internal sealed class Airframe
    {
        readonly Aircraft a;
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
            if(motion=="Canopy")return nodes["canopyFrame"];
            if(motion.StartsWith("gear_")||motion.StartsWith("wheel_")||motion.StartsWith("J10C_"))return nodes[motion];
            if(nodes.TryGetValue("J10C_Pivot_"+key,out var pivot))return pivot;
            return ColliderOwner(key);
        }
        internal void Build(AircraftDefinition def)
        {
            foreach(var group in a.GetComponentsInChildren<LODGroup>(true))group.enabled=false;
            var preserve=new HashSet<string>{"navlight_L","navlight_R","afterburner_flame","afterburner_nozzle_glow"};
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
            var crew=a.pilots.First();
            crew.transform.position+=World(new Vector3(0,.948f,5.53f))-a.cockpitViewPoint.position;
            PilotControls.Install(a,parts["cockpit"]);
            Rotor.Install(a,parts);
            nodes=a.GetComponentsInChildren<Transform>(true).GroupBy(t=>t.name).ToDictionary(t=>t.Key,t=>t.First());
            var lid=a.GetComponentInChildren<Canopy>(true);
            var arm=nodes["canopyHingeb"];
            arm.SetPositionAndRotation(World(new Vector3(0,.85f,4.27f)),a.transform.rotation);
            foreach(var joint in Fields.Get<Array>(lid,"canopyHinges"))
                Fields.Set(joint,"hingeAngle",Fields.Get<Transform>(joint,"transform")==arm?-32f:0f);
            Fields.Set(lid,"glassRenderers",Array.Empty<Renderer>());
            foreach(var side in new[]{"L","R"})
            {
                float d=side=="L"?-1:1;
                var lamp=nodes["navlight_"+side];
                lamp.position+=World(new Vector3(4.72f*d,-.492f,-2.92f))-nodes["navlight_effects_"+side].position;
                nodes["wingtipvortex_"+side].position=World(new Vector3(d*4.79f,-.51f,-3.62f));
            }
            var light=nodes["gearlight_F"];
            light.SetParent(nodes["gear_F"],true);
            light.SetPositionAndRotation(World(new Vector3(0,-1.215f,3.99f)),a.transform.rotation*Quaternion.Euler(5,0,0));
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
