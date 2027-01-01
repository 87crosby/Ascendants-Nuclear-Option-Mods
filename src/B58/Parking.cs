using System;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace B58
{
    // 29.5 m long, 17.3 m span, 9.1 m high. hangar_xl and the stock hangar_large1 of 0.35 (door 80 x 20 m) take it as it is. The door of
    // hangar_med is 45.8 m wide but only 8.0 m high: the fin does not pass, so the aircraft gets a clear place in front of that one.
    // XL routing runs first. Keep vanilla ownership, selection, door, supply and inventory processing.
    // Only a synchronous B-58 order on a stationary land building can use a pad.
    internal static class Parking
    {
        static int Solid => ~((1 << PhysicsLayers.IgnoreRaycast) | (1 << PhysicsLayers.Effects) |
            (1 << PhysicsLayers.ExclusionZones) | (1 << PhysicsLayers.IgnoreCollisions) | (1 << PhysicsLayers.UI) | (1 << PhysicsLayers.MusicArea));
        static readonly float[] forwardOffsets = {46,52,58,65,73,82,92};
        static readonly float[] sideOffsets = {0,-9,9,-18,18};
        // Metres from the origin (station 15.10): nose wheel ahead, middle of the main wheels behind, half track.
        const float NoseWheel=11.34f, MainWheel=1.05f, HalfTrack=2.03f;
        static readonly Collider[] overlaps = new Collider[24];
        sealed class Pad
        {
            internal Hangar hangar;
            internal Vector3 position;
            internal Quaternion rotation;
        }
        internal const string Large="hangar_large1";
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
                // The main wheels, the nose wheel and the next length of its path must be paved.
                // Allow modest runway grades, never a step or wall.
                if(!Paved(p,out float y) || !Paved(p+f*NoseWheel,out float nose) ||
                   !Paved(p-f*MainWheel-r*HalfTrack,out float left) || !Paved(p-f*MainWheel+r*HalfTrack,out float right) ||
                   !Paved(p+f*21,out float path) || Mathf.Abs(path-nose)>.45f ||
                   Mathf.Abs(nose-y)>.25f || Mathf.Abs(right-left)>.15f ||
                   Mathf.Abs(.5f*(right+left)-y)>.12f)continue;
                p.y=Mathf.Max(Mathf.Max(y,nose),Mathf.Max(left,right));
                // 25.1 m ahead to 15.9 m behind the origin, 1.3 m past each wing tip, .5 to 9.7 m up: the whole aircraft
                // and 10 m of forward roll. No new collision exceptions. A blocked pad is a failed native request.
                int count=Physics.OverlapBoxNonAlloc(p+Vector3.up*5.10f+f*4.60f,
                    new Vector3(10.0f,4.60f,20.5f),overlaps,rot,Solid,QueryTriggerInteraction.Ignore);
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
            if(unit && unit.definition && (unit.definition.jsonKey=="hangar_xl" || unit.definition.jsonKey==Large))return true;
            if(!__instance.CanSpawnAircraft(definition))return true;
            if(!___waitForOpenBeforeSpawn)pending=Find(__instance);
            if(pending!=null)return true;
            __result=default;
            return false;
        }
        static void End(Pad __state) { pending=__state; }
        static void Place(GameObject prefab, ref GlobalPosition globalPosition, ref Quaternion rotation,
                          ref Hangar spawningHangar, out Hangar __state)
        {
            __state=null;
            var pad=pending;
            if(pad==null || !Plugin.Definition || prefab!=Plugin.Definition.unitPrefab ||
               !spawningHangar || spawningHangar!=pad.hangar)return;
            pending=null;
            __state=spawningHangar;
            // A non-null NetworkspawningHangar makes OnStartClient overwrite the
            // transmitted pose with the doorway. Keep spawnedObject on the host.
            globalPosition=pad.position.ToGlobalPosition();
            rotation=pad.rotation;
            spawningHangar=null;
            Log.Info("clear apron at "+pad.hangar.parentAirbase.name+
                ", distance from hangar "+Vector3.Distance(pad.position,pad.hangar.GetSpawnTransform().position).ToString("F1")+" m");
        }

        static void RestoreIssuer(Hangar __state, Aircraft __result, ref Hangar spawningHangar)
        {
            if(!__state || spawningHangar || !__result || !Plugin.Definition ||
               __result.definition!=Plugin.Definition)return;
            // This argument is local to the spawn call. The aircraft's world
            // pose, spawning fields, ownership and inventory stay game-owned.
            spawningHangar=__state;
            Log.Info("issuing hangar restored for "+__result.GetInstanceID());
        }
    }
}
