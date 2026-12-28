// Owned aircraft mass-center initialization. Native mass, fuel, stores, joint,
// simple-physics aggregation and inertia calculations are left in control.
using System;
using System.Linq;
using System.Reflection;
using System.Collections;
using HarmonyLib;
using UnityEngine;

namespace MIG31.Runtime
{
    internal static class MassProperties
    {
        static bool reported;
        static object Field(object instance,string name)=>instance==null?null:AccessTools.Field(instance.GetType(),name)?.GetValue(instance);
        static Component[] Parts(Component aircraft)
        {
            // CreateRB reparents connected AeroParts to scene root. The native
            // registration set, not Transform descendants, defines ownership.
            var lookup=Field(aircraft,"partLookup") as IEnumerable;
            return lookup==null?new Component[0]:lookup.OfType<Component>().Where(c=>c&&c.GetType().Name=="AeroPart"&&Field(c,"parentUnit") as Component==aircraft).ToArray();
        }
        static bool OwnedLocal(Component aircraft)
        {
            if(!aircraft||aircraft.GetType().Name!="Aircraft"||!aircraft.gameObject.scene.IsValid())return false;
            if(Field(Field(aircraft,"definition"),"jsonKey") as string!="MIG31BM")return false;
            // R081: the spawn-menu preview (AircraftSelectionMenu.SpawnPreview) is never
            // networked, so SetLocalSim never runs and LocalSim stays false although it
            // is simulated here. Without authored centers it rocked back on its mains.
            if(Field(aircraft,"networked") is bool networked&&!networked)return true;
            return AccessTools.Property(aircraft.GetType(),"LocalSim")?.GetValue(aircraft,null) is bool local&&local;
        }
        static void Warn(string reason)
        {
            if(reported)return;reported=true;
            Plugin.Log?.LogWarning("MiG-31 mass-center setup retained native defaults: "+reason);
        }
        // R083 (0.1.53, FINAL.md 6.5): every one of the 47 parts carries its own
        // MIG31_MassCenter_<key> frame (key = the GameObject name after
        // MIG31_Part_; the root keeps MIG31_MassCenter_body). The frame is found
        // on the part itself, never from a list, so any part count works. A
        // frame named for the part's own key wins; otherwise the part's single
        // MIG31_MassCenter_ child is used (the 0.1.52 rule, which took the first
        // such child, gives the same frame whenever there is only one). Several
        // candidates and none named for the part keep the native centre.
        const string Prefix="MIG31_MassCenter_";
        internal static Transform AuthoredCenter(Component part,out int candidates)
        {
            candidates=0;Transform exact=null,single=null;
            string key=part.name.StartsWith("MIG31_Part_",StringComparison.Ordinal)?part.name.Substring("MIG31_Part_".Length):null;
            foreach(Transform child in part.transform)
            {
                if(!child||!child.name.StartsWith(Prefix,StringComparison.Ordinal))continue;
                candidates++;if(!single)single=child;
                if(key!=null&&string.Equals(child.name,Prefix+key,StringComparison.Ordinal))exact=child;
            }
            return exact?exact:candidates==1?single:null;
        }
        internal static bool ApplyPart(Component part)
        {
            if(!part||part.GetType().Name!="AeroPart")return false;
            var aircraft=Field(part,"parentUnit") as Component;
            if(!OwnedLocal(aircraft))return false;
            // CreateRB runs inside SetComplexPhysics before simplePhysics is
            // cleared. Its own distinct-body check is sufficient here; the
            // post-SetComplexPhysics pass also restores the reset root COM.
            var body=Field(part,"rb") as Rigidbody;
            if(!body||body.gameObject!=part.gameObject)return false;
            var center=AuthoredCenter(part,out int candidates);
            if(!center&&candidates>1){Warn("ambiguous mass-center frames on "+part.name+" ("+candidates+")");return false;}
            if(!center||center.parent!=part.transform||!center.name.StartsWith(Prefix,StringComparison.Ordinal))return false;
            var value=body.transform.InverseTransformPoint(center.position);
            if(float.IsNaN(value.x)||float.IsNaN(value.y)||float.IsNaN(value.z)||float.IsInfinity(value.x)||float.IsInfinity(value.y)||float.IsInfinity(value.z)){Warn("nonfinite authored center");return false;}
            AccessTools.Field(part.GetType(),"centerOfMass").SetValue(part,center);
            body.centerOfMass=value;
            return true;
        }
        static readonly System.Collections.Generic.HashSet<int> counted=new System.Collections.Generic.HashSet<int>();
        internal static void ApplyAircraft(Component aircraft)
        {
            if(!OwnedLocal(aircraft))return;
            if(!(Field(aircraft,"simplePhysics") is bool simple))return;
            if(simple){BindCenters(aircraft);return;}
            var parts=Parts(aircraft);
            // Never write several part centers into a shared/fused body. A
            // partial transition keeps its native values until it completes.
            if(parts.Any(p=>!(Field(p,"rb") is Rigidbody rb)||rb.gameObject!=p.gameObject)){Warn("independent part bodies are not yet available");return;}
            int bound=0;
            foreach(var part in parts)if(ApplyPart(part))bound++;
            // R083: one line per aircraft for the in-game check (47 of 47 expected on 0.1.53).
            if(counted.Add(aircraft.GetInstanceID()))
                Plugin.Log?.LogInfo("MiG-31 authored mass centres bound on "+bound+" of "+parts.Length+" parts"
                    +(bound==parts.Length?".":"; without a frame: "+string.Join(", ",parts.Where(p=>!(Field(p,"centerOfMass") is Transform c&&c&&c.name.StartsWith(Prefix,StringComparison.Ordinal))).Select(p=>p.name))+"."));
        }
        // Game 0.35 merges the parts of a simple-physics aircraft itself (PartMerger: mass, centre and inertia
        // from UnitPart.CenterOfMass, or the part origin without one) and repeats that at the end of
        // InitializeUnit. Give it the authored frames; the merged body is written by the game alone.
        static void BindCenters(Component aircraft)
        {
            foreach(var part in Parts(aircraft))
            {
                var center=AuthoredCenter(part,out _);
                if(center)AccessTools.Field(part.GetType(),"centerOfMass").SetValue(part,center);
            }
        }
        [HarmonyPatch]
        static class AfterComplexPhysics
        {
            static MethodBase TargetMethod()=>AccessTools.Method(AccessTools.TypeByName("Aircraft"),"SetComplexPhysics")??throw new MissingMethodException("Aircraft.SetComplexPhysics");
            static void Postfix(Component __instance)=>ApplyAircraft(__instance);
        }
        [HarmonyPatch]
        static class AfterPartBody
        {
            static MethodBase TargetMethod()=>AccessTools.Method(AccessTools.TypeByName("AeroPart"),"CreateRB")??throw new MissingMethodException("AeroPart.CreateRB");
            static void Postfix(Component __instance)=>ApplyPart(__instance);
        }
        [HarmonyPatch]
        static class AfterInitialization
        {
            static MethodBase TargetMethod()=>AccessTools.Method(AccessTools.TypeByName("Unit"),"InitializeUnit")??throw new MissingMethodException("Unit.InitializeUnit");
            static void Postfix(Component __instance)=>ApplyAircraft(__instance);
        }
        [HarmonyPatch]
        static class BeforeSimplePhysics
        {
            static MethodBase TargetMethod()=>AccessTools.Method(AccessTools.TypeByName("Aircraft"),"SetSimplePhysics")??throw new MissingMethodException("Aircraft.SetSimplePhysics");
            // Until 0.34.6 the bindings were cleared here, because ModifyMass wrote a part's
            // centre into the fused body. 0.35 ModifyMass changes the mass only.
            static void Prefix(Component __instance){if(OwnedLocal(__instance))BindCenters(__instance);}
        }
    }
}
