using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FS72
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
            if(motion=="Canopy")return nodes["canopyFrame_R"];
            if(motion=="Rudder")return nodes["FS72_Pivot_rudder_"+key.Substring(key.Length-1)];
            if(motion.StartsWith("gear_")||motion.StartsWith("wheel_")||motion.StartsWith("FS72_"))return nodes[motion];
            if(nodes.TryGetValue("FS72_Pivot_"+key,out var pivot))return pivot;
            return ColliderOwner(key);
        }
        internal void Build(AircraftDefinition def)
        {
            foreach(var group in a.GetComponentsInChildren<LODGroup>(true))group.enabled=false;
            var preserve=new HashSet<string>{"navlight_L","navlight_R","gearLight_F","thrustTransform_L","thrustTransform_R","afterburner_glow_L","afterburner_glow_R"};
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
            foreach(var d in new[]{-1,1})
            {
                var hinge=new GameObject("FS72_Bay_"+(d<0?"L":"R")).transform;
                hinge.SetParent(parts["fuselage_F"].transform,false);
                hinge.SetPositionAndRotation(World(new Vector3(d*1.07f,-.834f,1.755f)),a.transform.rotation);
                var door=hinge.gameObject.AddComponent<BayDoor>();
                Fields.Set(door,"hingeAngle",d*101f);
                Fields.Set(door,"openSpeed",2.40f);
                Fields.Set(door,"closeSpeed",1.55f);
            }
            nodes=a.GetComponentsInChildren<Transform>(true).GroupBy(t=>t.name).ToDictionary(t=>t.Key,t=>t.First());
            // The native selection preview opens this hinge. The same lid travels
            // with the canopy transform if the pilot leaves the aircraft.
            var lid=a.GetComponentInChildren<Canopy>(true);
            var arm=nodes["canopyHinge"];
            arm.SetPositionAndRotation(World(new Vector3(0,.80f,3.98f)),a.transform.rotation);
            foreach(var joint in Fields.Get<Array>(lid,"canopyHinges"))
                if(Fields.Get<Transform>(joint,"transform")==arm)Fields.Set(joint,"hingeAngle",-25f);
            Fields.Set(lid,"glassRenderers",Array.Empty<Renderer>());
            var seat=a.pilots.First();
            seat.transform.position+=World(new Vector3(0,1.16f,6.08f))-a.cockpitViewPoint.position;
            foreach(var side in new[]{"L","R"})
            {
                float d=side=="L"?-1:1;
                if(nodes.TryGetValue("navlight_"+side,out var lamp))
                {
                    var glow=lamp.Find(lamp.name+"_effects");
                    lamp.position+=World(new Vector3(9.05f*d,.04f,-4.13f))-(glow?glow:lamp).position;
                }
            }
            if(nodes.TryGetValue("gearLight_F",out var landing))
            {
                landing.SetParent(nodes["gear_F_sprung"],true);
                var glow=landing.Find("gearLight_F_effects");
                var beam=glow?glow:landing;
                landing.position+=World(new Vector3(-.095f,-1.32f,7.029f))-beam.position;
                // The original lamp was on a door that rotated when extended.
                // The Gyrfalcon's lamp is upright on the sprung leg with the gear down.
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
        public Material[] paint,hardware,mech,glass;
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
                Material[] m=r.name.Contains("_Paint_")?paint:r.name.Contains("_Mech_")?mech:r.name.Contains("_Palette_")?hardware:r.name.Contains("_Amber_")?glass:null;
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
