using System;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace HC87
{
    // Keep clearance around the long tips on a busy apron. XL routing runs first.
    // Keep vanilla ownership, selection, door, supply and inventory processing.
    // Only a synchronous HC-87 order on a stationary land building can use a pad.
    internal static class Parking
    {
        static int Solid => ~((1 << PhysicsLayers.IgnoreRaycast) | (1 << PhysicsLayers.Effects) |
            (1 << PhysicsLayers.ExclusionZones) | (1 << PhysicsLayers.IgnoreCollisions) | (1 << PhysicsLayers.UI));
        static readonly float[] forwardOffsets = {72,80,88,96,104,112};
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
            // Place needs to withhold the hangar only while the game initializes
            // the network pose. Return the original argument to Trident Reach's
            // issue tracker once the spawn has actually succeeded.
            var restore = new HarmonyMethod(typeof(Parking),nameof(RestoreIssuer))
            {
                priority=Priority.First,
                before=new[]{"local.tridentreach.runtime"}
            };
            h.Patch(AccessTools.DeclaredMethod(typeof(Spawner),nameof(Spawner.SpawnAircraft)),
                    prefix:Hook(nameof(Place)),postfix:restore);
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

        static Pad OnApron(Hangar hangar, Vector3 p,Vector3 f)
        {
            var r=Vector3.Cross(Vector3.up,f);
            var rot=Quaternion.LookRotation(f,Vector3.up);
            // All three gear contacts and the next length of nose-wheel path
            // must be paved. Allow modest runway grades, never a step or wall.
            if(!Paved(p,out float y) || !Paved(p+f*25f,out float nose) ||
               !Paved(p-f*4f-r*14.6f,out float left) || !Paved(p-f*4f+r*14.6f,out float right) ||
               !Paved(p+f*39,out float path) || Mathf.Abs(path-nose)>.45f ||
               Mathf.Abs(nose-y)>.32f || Mathf.Abs(right-left)>.23f ||
               Mathf.Abs(.5f*(right+left)-y)>.16f)return null;
            p.y=Mathf.Max(Mathf.Max(y,nose),Mathf.Max(left,right));
            foreach(var runway in hangar.parentAirbase.runways)
                if(runway!=null && runway.Start && runway.End &&
                   Vector3.Distance(p,runway.GetNearestPoint(p,false))<runway.GetWidth()*.5f+69f)return null;
            // Include the tail, swept tips and 10 m of forward roll.
            int count=Physics.OverlapBoxNonAlloc(p+Vector3.up*10f+f*3f,
                new Vector3(54f,9.4f,42f),overlaps,rot,Solid,QueryTriggerInteraction.Ignore);
            if(count!=0)return null;
            return new Pad{hangar=hangar,position=p+Vector3.up*(Plugin.Definition.spawnOffset.y+.08f),rotation=rot};
        }

        static Pad Find(Hangar hangar)
        {
            var anchor=hangar.GetSpawnTransform();
            if(!anchor || !hangar.parentAirbase || hangar.parentAirbase.AttachedAirbase ||
                !hangar.attachedUnit || hangar.parentAirbase.runways==null)return null;
            var f=Vector3.ProjectOnPlane(anchor.forward,Vector3.up).normalized;
            if(f.sqrMagnitude<.99f)return null;
            var r=Vector3.Cross(Vector3.up,f);
            foreach(var across in sideOffsets)
            foreach(var ahead in forwardOffsets)
            {
                var pad=OnApron(hangar,anchor.position+f*ahead+r*across,f);
                if(pad!=null)return pad;
            }
            // A stock doorway can face a narrow taxi lane. Look for a nearby
            // parallel paved apron, keeping the full aircraft off every strip.
            foreach(var strip in hangar.parentAirbase.runways)
            {
                if(strip==null || !strip.Start || !strip.End || strip.Length<1850f)continue;
                for(int end=0;end<2;end++)
                {
                    var origin=end==0?strip.Start.position:strip.End.position;
                    var dir=Vector3.ProjectOnPlane(strip.GetDirection(end!=0),Vector3.up).normalized;
                    var across=Vector3.Cross(Vector3.up,dir);
                    foreach(var x in new[]{107f,-107f,131f,-131f,155f,-155f,183f,-183f})
                    for(int i=0;i<11;i++)
                    {
                        var candidate=origin+dir*(104f+i*28f)+across*x;
                        if((anchor.position-candidate).sqrMagnitude>650f*650f)continue;
                        var pad=OnApron(hangar,candidate,dir);
                        if(pad!=null)return pad;
                    }
                }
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
            if(unit && unit.definition && unit.definition.jsonKey=="hangar_xl")return true;
            if(!__instance.CanSpawnAircraft(definition))return true;
            if(!___waitForOpenBeforeSpawn)pending=Find(__instance);
            if(pending!=null)return true;
            __result=default;
            return false;
        }
        static void End(Pad __state) { pending=__state; }
        static void Place(GameObject prefab, ref GlobalPosition globalPosition, ref Quaternion rotation,ref Hangar spawningHangar, out Hangar __state)
        {
            __state=null;
            var pad=pending;
            if(pad==null || !Plugin.Definition || prefab!=Plugin.Definition.unitPrefab ||
               !spawningHangar || spawningHangar!=pad.hangar)return;
            pending=null;
            // A non-null NetworkspawningHangar makes OnStartClient overwrite the
            // transmitted pose with the doorway. Keep spawnedObject on the host.
            globalPosition=pad.position.ToGlobalPosition();
            rotation=pad.rotation;
            __state=spawningHangar;
            spawningHangar=null;
            Debug.Log("HC87 clear apron at "+pad.hangar.parentAirbase.name+
                ", distance from hangar "+Vector3.Distance(pad.position,pad.hangar.GetSpawnTransform().position).ToString("F1")+" m");
        }

        static void RestoreIssuer(Hangar __state, Aircraft __result, ref Hangar spawningHangar)
        {
            if(!__state || spawningHangar || !__result || !Plugin.Definition ||
               __result.definition!=Plugin.Definition)return;
            // This argument is local to the spawn call. The aircraft's world
            // pose, spawning fields, ownership and inventory stay game-owned.
            spawningHangar=__state;
            Debug.Log("HC87 issuing hangar restored for "+__result.GetInstanceID());
        }
    }
}
