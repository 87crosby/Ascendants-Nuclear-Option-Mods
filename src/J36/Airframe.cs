using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace J36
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
            if(motion.StartsWith("Cabin_")||motion.StartsWith("Engine_")||motion.StartsWith("gear_")||motion.StartsWith("wheel_")||motion.StartsWith("J36_"))return nodes[motion];
            if(nodes.TryGetValue("J36_Pivot_"+key,out var pivot))return pivot;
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
            CabinControls.Install(a,parts["cockpit"].transform);
            foreach(var d in new[]{-1,1})
            {
                foreach(var lateral in new[]{false,true})
                {
                    var label=lateral?"J36_Side_":"J36_Bay_";
                    var hinge=new GameObject(label+(d<0?"L":"R")).transform;
                    hinge.SetParent(parts["fuselage_F"].transform,false);
                    hinge.SetPositionAndRotation(World(Flight.Point(d*(lateral?2.11f:1.24f),lateral?13.1f:12.6f,-.976f)),a.transform.rotation);
                    var door=hinge.gameObject.AddComponent<BayDoor>();
                    Fields.Set(door,"hingeAngle",d*(lateral?95f:91f));
                    Fields.Set(door,"openSpeed",2.40f);
                    Fields.Set(door,"closeSpeed",1.55f);
                }
            }
            nodes=a.GetComponentsInChildren<Transform>(true).GroupBy(t=>t.name).ToDictionary(t=>t.Key,t=>t.First());
            // The native selection preview opens this hinge. The same lid travels
            // with the canopy transform if the pilot leaves the aircraft.
            var lid=a.GetComponentInChildren<Canopy>(true);
            var arm=nodes["canopyHinge"];
            arm.SetPositionAndRotation(World(Flight.Point(0,6.68f,1.40f)),a.transform.rotation);
            foreach(var joint in Fields.Get<Array>(lid,"canopyHinges"))
                if(Fields.Get<Transform>(joint,"transform")==arm)Fields.Set(joint,"hingeAngle",-25f);
            Fields.Set(lid,"glassRenderers",Array.Empty<Renderer>());
            // Keep the playable pilot, view point and seat together on the port side.
            // The starboard observer is a figure only: the game knows one pilot.
            var seat=a.pilots.First();
            seat.transform.position+=World(Flight.Point(-.56f,5.60f,.97f))-a.cockpitViewPoint.position;
            Observer.Install(a,seat,1.12f);
            foreach(var side in new[]{"L","R"})
            {
                float d=side=="L"?-1:1;
                if(nodes.TryGetValue("navlight_"+side,out var lamp))
                {
                    var glow=lamp.Find(lamp.name+"_effects");
                    lamp.position+=World(Flight.Point(12.26f*d,19.85f,.034f))-(glow?glow:lamp).position;
                }
            }
            if(nodes.TryGetValue("gearLight_F",out var landing))
            {
                landing.SetParent(nodes["gear_F_sprung"],true);
                var glow=landing.Find("gearLight_F_effects");
                var beam=glow?glow:landing;
                landing.position+=World(Flight.Point(-.104f,5.09f,-1.498f))-beam.position;
                // The original lamp was on a door that rotated when extended.
                // The J36's lamp is upright on the sprung leg with the gear down.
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
        public Material[] paint,farPaint,mech,palette,glass;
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
                Material[] m=r.name.Contains("_Paint_")?(r.name.EndsWith("_Paint_0")?paint:farPaint):r.name.Contains("_Mech_")?mech:r.name.Contains("_Palette_")?palette:r.name.Contains("_Amber_")?glass:null;
                if(m==null || m.Length==0)continue;
                var owner=regions[i];
                if(owner)panels.Add(new Patch{part=owner,renderer=r,materials=m});
            }
            InvokeRepeating(nameof(Refresh),.1f,.18f);
        }
        // Emission of the lettering by day and by night, as measured in game on the sibling aircraft. The crew turns the
        // panel lamps up as the light goes. One shared material set, so any seated J-36 may call it.
        internal const float Day=.3f,Night=1.6f;
        static Material lettered;static float shown;
        internal void Backlight(float hour)
        {
            float dark=Mathf.Max(Mathf.InverseLerp(7f,5.5f,hour),Mathf.InverseLerp(16.5f,18.2f,hour)),level=Mathf.Lerp(Day,Night,dark);
            if(palette==null || !palette[0] || lettered==palette[0] && Mathf.Abs(level-shown)<.004f)return;
            lettered=palette[0];shown=level;
            for(int i=0;i<palette.Length;i++)palette[i].SetColor("_EmissionColor",Color.white*(level*DamageFinishes.Backlight[i]));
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
