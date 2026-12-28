using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MIG31.Runtime
{
    [HarmonyPatch(typeof(Unit),"InitializeUnit")]
    internal static class WingMechanismInitialize
    {
        static void Postfix(Unit __instance)
        {
            Attach(__instance as Aircraft);
        }
        internal static void Attach(Aircraft a)
        {
            if(!a||a.definition==null||a.definition.jsonKey!="MIG31BM"||!a.gameObject.scene.IsValid()||a.GetComponent<WingMechanisms>())return;
            var m=a.gameObject.AddComponent<WingMechanisms>();
            try{m.Bind(a);}catch(Exception e){Plugin.Log.LogError("MiG-31 wing mechanism did not bind: "+e);UnityEngine.Object.Destroy(m);}
        }
    }

    [HarmonyPatch(typeof(Aircraft),"SetComplexPhysics")]
    internal static class WingMechanismBeforeComplexPhysics
    {
        static void Prefix(Aircraft __instance){WingMechanismInitialize.Attach(__instance);}
    }

    public sealed class WingMechanisms:MonoBehaviour
    {
        sealed class Fragment{public Transform frame;public UnitPart owner;public int panel;}
        sealed class Side
        {
            public UnitPart flap,aileron;
            public Transform flapNative,flapMix,aileronMix;
            public Fragment[] leading;
            public bool coupledPanels;
        }
        static readonly System.Text.RegularExpressions.Regex FragmentName=
            new System.Text.RegularExpressions.Regex(@"^MIG31_LE_([LR])_([0-9]+)(_Outer)?$",System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        Aircraft aircraft;Side[] sides;float fraction,lastApplied=float.NaN;bool ready,reported;
        public float CruiseFraction=>fraction;
        internal void Bind(Aircraft a)
        {
            aircraft=a;
            Func<string,UnitPart> part=name=>a.partLookup.Single(p=>p&&p.parentUnit==a&&p.name=="MIG31_Part_"+name);
            Func<UnitPart,string,Transform> frame=(owner,name)=>
            {
                var value=owner.GetComponentsInChildren<Transform>(true).Single(t=>t.name==name);
                if(value.GetComponentInParent<UnitPart>()!=owner)throw new InvalidOperationException("Wrong native frame owner "+name);
                return value;
            };
            var owned=a.partLookup.Where(p=>p&&p.parentUnit==a).Distinct().ToArray();
            var nodes=new[]{a.transform}.Concat(owned.Select(p=>p.transform)).Distinct()
                .SelectMany(r=>r.GetComponentsInChildren<Transform>(true))
                .Where(t=>t.name.StartsWith("MIG31_LE_",StringComparison.Ordinal)).Distinct().ToArray();
            sides=new[]{"L","R"}.Select(side=>
            {
                var s=new Side{flap=part("flap_"+side),aileron=part("aileron_"+side)};
                s.flapNative=frame(s.flap,"MIG31_Visual_flap_"+side);
                s.flapMix=frame(s.flap,"MIG31_Cruise_flap_"+side);s.aileronMix=frame(s.aileron,"MIG31_Cruise_aileron_"+side);
                var frames=nodes.Where(t=>FragmentName.Match(t.name) is var m&&m.Success&&m.Groups[1].Value==side)
                    .OrderBy(t=>t.name,StringComparer.Ordinal).ToArray();
                if(frames.Length==0)throw new InvalidOperationException("No LE fragments "+side);
                if(frames.Select(t=>t.name).Distinct(StringComparer.Ordinal).Count()!=frames.Length)
                    throw new InvalidOperationException("Duplicate LE fragment names "+side);
                s.leading=frames.Select(t=>
                {
                    var owner=t.GetComponentInParent<UnitPart>();
                    if(!owner||owner.parentUnit!=a||!owned.Contains(owner))throw new InvalidOperationException("LE fragment without an owned part "+t.name);
                    return new Fragment{frame=t,owner=owner,panel=int.Parse(FragmentName.Match(t.name).Groups[2].Value,System.Globalization.CultureInfo.InvariantCulture)};
                }).ToArray();
                foreach(var leading in s.leading.Select(f=>f.frame))
                    if(!leading.parent||leading.parent.name!=leading.name+"_HingeCarrier"||
                        leading.localPosition!=Vector3.zero||Quaternion.Angle(leading.localRotation,Quaternion.identity)>.0001f)
                        throw new InvalidOperationException("Nonneutral authored LE fragment "+leading.name);
                s.coupledPanels=s.leading.All(f=>f.owner.name=="MIG31_Part_wing_"+side||f.owner.name=="MIG31_Part_wing_outer_"+side);
                if(s.flapNative.parent!=s.flapMix)throw new InvalidOperationException("Additive flap frame contract");
                return s;
            }).ToArray();
            ready=true;
            Plugin.Log.LogInfo("MiG-31 wing mechanism bound: "+string.Join("; ",sides.Select((s,i)=>(i==0?"L ":"R ")+s.leading.Length+" LE fragments on "
                +string.Join(", ",s.leading.GroupBy(f=>f.owner).Select(g=>g.Key.name+" ["+string.Join(" ",g.Select(f=>f.frame.name))+"]"))
                +(s.coupledPanels?" (0.1.52 layout, split panels jam together)":"")))+"; jam below "+JamHitPoints+" HP of the owning part.");
        }
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
        bool Attached(UnitPart p)=>p&&p.parentUnit==aircraft&&!p.IsDetached();
        const float JamHitPoints=30f;
        bool Operable(UnitPart p)=>Attached(p)&&p.hitPoints>=JamHitPoints;
        void LateUpdate()
        {
            if(!ready||!aircraft||aircraft.disabled)return;
            try
            {
                float sound=LevelInfo.GetSpeedOfSound((float)aircraft.GlobalPosition().y);
                float mach=sound>0?aircraft.speed/sound:float.NaN;
                if(!Finite(mach))return;
                float landing=0;
                for(int si=0;si<sides.Length;si++)
                {
                    var s=sides[si];
                    if(Attached(s.flap)&&s.flapNative)
                        landing=Mathf.Max(landing,Mathf.Clamp01(-Mathf.DeltaAngle(0,s.flapNative.localEulerAngles.x)/30f));
                }
                float target=aircraft.gearState==LandingGear.GearState.LockedRetracted?
                    (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.85f,.95f,mach)))*(1-landing):0;
                fraction=Mathf.Min(1-landing,Mathf.MoveTowards(fraction,target,.5f*Time.deltaTime));
                if(!float.IsNaN(lastApplied)&&Mathf.Abs(fraction-lastApplied)<1e-5f)return;
                lastApplied=fraction;
                var aftRot=Quaternion.AngleAxis(-5*fraction,Vector3.right);
                var leRot=Quaternion.AngleAxis(13*fraction,Vector3.right);
                for(int si=0;si<sides.Length;si++)
                {
                    var s=sides[si];
                    if(Operable(s.flap)&&s.flapMix)s.flapMix.localRotation=aftRot;
                    if(Operable(s.aileron)&&s.aileronMix)s.aileronMix.localRotation=aftRot;
                    for(int i=0;i<s.leading.Length;i++)
                    {
                        var leading=s.leading[i].frame;var owner=s.leading[i].owner;
                        bool panelOperable=Operable(owner);
                        if(s.coupledPanels&&panelOperable)
                            for(int k=0;k<s.leading.Length;k++)if(s.leading[k].panel==s.leading[i].panel&&!Operable(s.leading[k].owner)){panelOperable=false;break;}
                        if(panelOperable&&leading&&leading.IsChildOf(owner.transform))
                            leading.localRotation=leRot;
                    }
                }
            }
            catch(Exception e){if(!reported){reported=true;Plugin.Log.LogError("MiG-31 wing animation stopped: "+e);}ready=false;}
        }
    }
}
