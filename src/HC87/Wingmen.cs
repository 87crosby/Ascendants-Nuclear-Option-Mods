// HC-87 specific copies of the two native Mercator Q-4D mounts. No stock
// assets leave the game. Keep native registration, ammo, damage, netcode,
// rail movement, aircraft spawning, AI and the four-second flight lockout.
using System;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HC87
{
    internal static class Wingmen
    {
        internal const string Air="HC87_UCAV1_A2A", Ground="HC87_UCAV1_A2G";
        // The folded UCAV1 envelope relative to spawn is x +/-1.47,
        // y -0.64..1.58, z -4.52..4.53. Native Attach adds spawnOffset.y
        // (1.25). The belly sits 0.12 m above the HC87 roller deck.
        const float DeckOffset=-.49f;
        // Nose clears even the ends of the tail booms before controls unlock.
        // With the carrier origin at s34, s78 is 14 m behind the ramp lip.
        const float ReleaseZ=-44f, Speed=9f;
        static readonly AccessTools.FieldRef<Weapon,Hardpoint> Spot=
            AccessTools.FieldRefAccess<Weapon,Hardpoint>("hardpoint");
        static readonly AccessTools.FieldRef<Weapon,WeaponMount> Mount=
            AccessTools.FieldRefAccess<Weapon,WeaponMount>("mount");
        static readonly AccessTools.FieldRef<WeaponStation,int> Next=
            AccessTools.FieldRefAccess<WeaponStation,int>("weaponIndex");
        static readonly AccessTools.FieldRef<MountedUnit,bool> Lost=
            AccessTools.FieldRefAccess<MountedUnit,bool>("detached");
        static readonly Func<MountedUnit,Unit,Unit,UniTask> Rail=
            AccessTools.MethodDelegate<Func<MountedUnit,Unit,Unit,UniTask>>(AccessTools.Method(typeof(MountedUnit),"RailLaunch"));
        internal static void Install(Harmony h)
        {
            HarmonyMethod Patch(string s)=>new HarmonyMethod(typeof(Wingmen),s);
            h.Patch(AccessTools.DeclaredMethod(typeof(MountedUnit),"AttachToHardpoint"),postfix:Patch(nameof(Attached)));
            h.Patch(AccessTools.DeclaredMethod(typeof(WeaponStation),"LaunchMount"),prefix:Patch(nameof(Guard)));
            h.Patch(AccessTools.DeclaredMethod(typeof(MountedUnit),"RailLaunch"),prefix:Patch(nameof(WaitForRamp)));
        }
        internal static WeaponMount[] Register(Encyclopedia book,Transform holder)
        {
            if(!holder || holder.gameObject.activeInHierarchy)throw new InvalidOperationException("HC87 drone holder must be inactive");
            WeaponMount Copy(string from,string key)
            {
                if(Encyclopedia.WeaponLookup.TryGetValue(key,out var previous))return previous;
                if(!Encyclopedia.WeaponLookup.TryGetValue(from,out var native) || !native || !native.prefab)
                    throw new InvalidOperationException("Missing game mount "+from);
                var prefab=Object.Instantiate(native.prefab,holder,false);
                prefab.name=key;
                prefab.transform.SetLocalPositionAndRotation(Vector3.up*DeckOffset,Quaternion.identity);
                var drone=prefab.GetComponent<MountedUnit>();
                Fields.Set(drone,"railDirection",MountedUnit.RailDirection.Backward);
                Fields.Set(drone,"angle",Vector3.zero);
                Fields.Set(drone,"railSpeed",Speed);
                Fields.Set(drone,"railDelay",0f);
                prefab.SetActive(true);
                var copy=Object.Instantiate(native);
                copy.name=copy.jsonKey=key;
                copy.prefab=prefab;
                copy.ammo=1;
                copy.mass=drone.definition.mass;
                copy.sortWeapons=false;
                Encyclopedia.WeaponLookup.Add(key,copy);
                book.weaponMounts.Add(copy);
                ((INetworkDefinition)copy).LookupIndex=book.IndexLookup.Count;
                book.IndexLookup.Add(copy);
                return copy;
            }
            return new[]{Copy("UCAV1_internal_A2A",Air),Copy("UCAV1_internal_A2G",Ground)};
        }

        static bool Own(Aircraft a)=>a && a.definition && a.definition.jsonKey=="HC87";
        static bool Drone(Weapon w)
        {
            if(!w || !(w is MountedUnit))return false;
            var m=Mount(w);
            return m && (m.jsonKey==Air || m.jsonKey==Ground);
        }
        static void Attached(MountedUnit __instance,Aircraft aircraft,Hardpoint hardpoint)
        {
            if(!Own(aircraft) || !Drone(__instance))return;
            var p=aircraft.transform.InverseTransformPoint(hardpoint.transform.position);
            // Independent rows, aft first. Tie order centre, port, starboard.
            __instance.priority=Mathf.RoundToInt((p.z-ReleaseZ)*10f)+(p.x<-4f?1:p.x>4f?2:0);
            Fields.Set(__instance,"railLength",Mathf.Max(0f,p.z-ReleaseZ));
        }
        // A rail only blocks the path along that lane. Native Q-4Ds may follow
        // each other at a common speed. Mixed loads must wait until clear.
        internal static bool Blocked(Aircraft a,Weapon next)
        {
            if(!Own(a) || !next || !(next is MountedUnit || next is MountedMissile))return false;
            bool drone=Drone(next);
            var hp=Spot(next);
            if(hp==null || !hp.transform)return false;
            var p=a.transform.InverseTransformPoint(hp.transform.position);
            foreach(var st in a.weaponStations)
            {
                if(st==null || st.Weapons==null)continue;
                foreach(var w in st.Weapons)
                {
                    if(!w || w==next || !(w is MountedUnit || w is MountedMissile) || !w.gameObject.activeSelf || !w.IsAttached())continue;
                    bool otherDrone=Drone(w);
                    if(!drone && !otherDrone)continue;
                    var other=Spot(w);
                    if(other==null || !other.transform || other==hp)continue;
                    var z=a.transform.InverseTransformPoint(other.transform.position);
                    if(Mathf.Abs(z.x-p.x)>4.1f || z.z>=p.z-1f)continue;
                    // Native slides end by deactivating the weapon object. A fired
                    // drone in this lane cannot be caught by another Q-4D.
                    if(w.GetAmmoLoaded()>0 || !drone || !otherDrone)return true;
                }
            }
            return false;
        }

        static bool Guard(WeaponStation __instance,Unit owner)
        {
            if(!(owner is Aircraft a) || !Own(a) || __instance.Weapons==null)return true;
            int index=Next(__instance);
            if(index<0 || index>=__instance.Weapons.Count)return true;
            var w=__instance.Weapons[index];
            if(!Drone(w))return true;
            var hp=Spot(w);
            var door=hp?.GetCargoDoor();
            if(!Operable(door) || !hp.part || hp.part.IsDetached())return false;
            if(Blocked(a,w))return false;
            hp.SpringOpenBayDoors();
            return true;
        }
        internal static bool Operable(BayDoor door)
        {
            if(!door || !door.gameObject.activeInHierarchy)return false;
            var tail=door.GetComponentInParent<UnitPart>();
            return tail && !tail.IsDetached();
        }

        // MountedUnit.Fire has already consumed the round and sent its native
        // RPC. Wait at the tie-down until this lane, independently, is open.
        // After that the stock method moves the entire rail and spawns the AI.
        static bool WaitForRamp(MountedUnit __instance,Unit owner,Unit target,ref UniTask __result,bool __runOriginal)
        {
            if(!__runOriginal)return false;
            if(!(owner is Aircraft a) || !Own(a) || !Drone(__instance))return true;
            var hp=Spot(__instance);
            var door=hp?.GetCargoDoor();
            if(Operable(door) && door.IsOpen())return true;
            __result=WhenOpen(__instance,a,target,hp,door);
            return false;
        }
        static async UniTask WhenOpen(MountedUnit unit,Aircraft a,Unit target,Hardpoint hp,BayDoor door)
        {
            while(unit && a && !a.disabled && unit.gameObject.activeSelf && !Lost(unit) &&
                  Operable(door) && hp.part && !hp.part.IsDetached())
            {
                hp.SpringOpenBayDoors();
                if(door.IsOpen())
                {
                    await Rail(unit,a,target);
                    return;
                }
                await UniTask.Yield();
            }
        }
    }
}
