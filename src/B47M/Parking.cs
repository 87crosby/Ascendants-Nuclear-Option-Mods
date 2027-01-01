using System;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace B47M
{
    // The 8.53 m fin intersects a stock medium hangar. XL routing runs first.
    // Keep vanilla ownership, selection, door, supply and inventory processing.
    // Only a synchronous B-47M order on a stationary land building can use a pad.
    internal static class Parking
    {
        static int Solid => ~((1 << PhysicsLayers.IgnoreRaycast) | (1 << PhysicsLayers.Effects) |
            (1 << PhysicsLayers.ExclusionZones) | (1 << PhysicsLayers.IgnoreCollisions) | (1 << PhysicsLayers.UI));
        static readonly float[] forwardOffsets = {46,53,60,67,75,84};
        static readonly float[] sideOffsets = {0,-9,9,-18,18};
        static readonly Collider[] overlaps = new Collider[24];
        sealed class Pad
        {
            internal Hangar hangar;
            internal Vector3 position;
            internal Quaternion rotation;
        }
        [ThreadStatic] static Pad pending;

        internal static void Install(Harmony h)
        {
            HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(Parking),method){priority=Priority.Last};
            h.Patch(AccessTools.DeclaredMethod(typeof(Hangar),nameof(Hangar.TrySpawnAircraft)),
                prefix:Hook(nameof(Begin)),finalizer:Hook(nameof(End)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Spawner),nameof(Spawner.SpawnAircraft)),prefix:Hook(nameof(Place)));
        }

        static bool Paved(Vector3 p,out float y)
        {
            y=0;
            if(!Physics.Raycast(p+Vector3.up*19,Vector3.down,out var hit,40,Solid,QueryTriggerInteraction.Ignore) ||
               hit.normal.y<.996f || hit.collider.gameObject.layer==PhysicsLayers.Water ||
               hit.collider.sharedMaterial==GameAssets.i.terrainMaterial || hit.collider.GetComponentInParent<Unit>())return false;
            y=hit.point.y;
            return Mathf.Abs(p.y-y)<3;
        }

        static Pad Find(Hangar hangar)
        {
            var anchor=hangar.GetSpawnTransform();
            if(!anchor || !hangar.parentAirbase || !hangar.attachedUnit || hangar.attachedUnit.rb)return null;
            var f=Vector3.ProjectOnPlane(anchor.forward,Vector3.up).normalized;
            if(f.sqrMagnitude<.99f)return null;
            var r=Vector3.Cross(Vector3.up,f);
            var rot=Quaternion.LookRotation(f,Vector3.up);
            foreach(var across in sideOffsets)
            foreach(var ahead in forwardOffsets)
            {
                var p=anchor.position+f*ahead+r*across;
                // All four gear contacts and the next length of nose-wheel path
                // must be paved. Allow modest runway grades, never a step or wall.
                if(!Paved(p,out float y) || !Paved(p+f*7.05f,out float nose) ||
                   !Paved(p+f*2.65f-r*6.78f,out float left) || !Paved(p+f*2.65f+r*6.78f,out float right) ||
                   !Paved(p-f*3.95f,out float aft) || Mathf.Abs(aft-y)>.15f ||
                   !Paved(p+f*20,out float path) || Mathf.Abs(path-nose)>.45f ||
                   Mathf.Abs(nose-y)>.27f || Mathf.Abs(right-left)>.19f ||
                   Mathf.Abs(.5f*(right+left)-y)>.12f)continue;
                p.y=Mathf.Max(Mathf.Max(aft,Mathf.Max(y,nose)),Mathf.Max(left,right));
                // Include the tail, swept tips and 10 m of forward roll. No new
                // collision exceptions. A blocked pad is a failed native request.
                int count=Physics.OverlapBoxNonAlloc(p+Vector3.up*6.5f+f*3.6f,
                    new Vector3(19.2f,5.8f,24.5f),overlaps,rot,Solid,QueryTriggerInteraction.Ignore);
                if(count!=0)continue;
                return new Pad{hangar=hangar,position=p+Vector3.up*(Plugin.Definition.spawnOffset.y+.08f),rotation=rot};
            }
            return null;
        }
        static bool Begin(Hangar __instance, AircraftDefinition definition, bool ___waitForOpenBeforeSpawn,
                          ref Airbase.TrySpawnResult __result, out Pad __state)
        {
            __state=pending;
            pending=null;
            if(!Plugin.Definition || definition!=Plugin.Definition)return true;
            var unit=__instance.attachedUnit;
            if(unit && unit.definition && (unit.definition.jsonKey=="hangar_xl" || unit.definition.jsonKey==LargeHangar.Large))return true;
            if(!__instance.CanSpawnAircraft(definition))return true;
            if(!___waitForOpenBeforeSpawn)pending=Find(__instance);
            if(pending!=null)return true;
            __result=default;
            return false;
        }
        static void End(Pad __state) { pending=__state; }
        static void Place(GameObject prefab, ref GlobalPosition globalPosition, ref Quaternion rotation,ref Hangar spawningHangar)
        {
            var pad=pending;
            if(pad==null || !Plugin.Definition || prefab!=Plugin.Definition.unitPrefab ||
               !spawningHangar || spawningHangar!=pad.hangar)return;
            pending=null;
            // A non-null NetworkspawningHangar makes OnStartClient overwrite the
            // transmitted pose with the doorway. Keep spawnedObject on the host.
            globalPosition=pad.position.ToGlobalPosition();
            rotation=pad.rotation;
            spawningHangar=null;
            Debug.Log("B47M clear apron at "+pad.hangar.parentAirbase.name+
                ", distance from hangar "+Vector3.Distance(pad.position,pad.hangar.GetSpawnTransform().position).ToString("F1")+" m");
        }
    }
}
