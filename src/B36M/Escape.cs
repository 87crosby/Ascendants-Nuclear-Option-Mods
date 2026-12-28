using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace B36M
{
    // The canopy, seats, occupants, sound, smoke and parachutes all use the game's
    // existing sequence. Nothing here moves a pilot or simulates a launch.
    [DisallowMultipleComponent]
    public sealed class Escape : MonoBehaviour
    {
        [SerializeField] Canopy cover;
        [SerializeField] HullContacts hull;
        [SerializeField] Pilot copilot;
        readonly List<Collider> moving = new List<Collider>(6);
        readonly List<(Collider moving, Collider fixedPart)> suppressed = new List<(Collider,Collider)>();
        float until;
        bool watching;

        internal static void Hooks(Harmony h)
        {
            h.Patch(AccessTools.DeclaredMethod(typeof(PilotDismounted),nameof(PilotDismounted.SetCollidable)),
                    postfix:new HarmonyMethod(typeof(Escape),nameof(RailExit)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Aircraft),nameof(Aircraft.SetCockpitRenderers)),
                    postfix:new HarmonyMethod(typeof(Escape),nameof(CabinView)));
        }

        internal static Escape Install(Aircraft plane,Transform hinge,Canopy lid)
        {
            Transform root=plane.transform;
            Transform frame=lid.ejectionTransform;
            if(!frame || frame!=lid.transform || !frame.IsChildOf(hinge) || plane.pilots.Length!=1)
                throw new InvalidOperationException("B36M canopy or crew layout changed");

            // The aft sill is the pivot for a parked exit. The loose roof's origin
            // is its center, since Canopy.Eject transfers that point's velocity.
            hinge.SetPositionAndRotation(root.TransformPoint(new Vector3(0,1.8f,16.707f)),root.rotation);
            frame.SetPositionAndRotation(root.TransformPoint(new Vector3(0,1.92f,18.43f)),root.rotation);
            foreach(var joint in Fields.Get<Array>(lid,"canopyHinges"))
                if(Fields.Get<Transform>(joint,"transform")==hinge)Fields.Set(joint,"hingeAngle",-36f);
            if(lid.ejectionCollider)lid.ejectionCollider.enabled=false;
            var roof=frame.gameObject.AddComponent<BoxCollider>();
            roof.enabled=false;
            roof.center=Vector3.zero;
            roof.size=new Vector3(2.27f,.43f,2.64f);
            lid.ejectionCollider=roof;
            Fields.Set(lid,"forcePosition",Vector3.zero);
            Fields.Set(lid,"glassRenderers",Array.Empty<Renderer>());

            // Keep the player's original armature and camera. The cloned native
            // pilot has its own skin, collider and seat and takes index 1.
            Pilot left=plane.pilots[0];
            left.transform.position+=root.TransformPoint(new Vector3(-.44f,1.88f,18.43f))-plane.cockpitViewPoint.position;
            Pilot right=Instantiate(left,left.transform.parent,false);
            right.name="B36M_Copilot";
            right.transform.position+=root.right*.88f;
            right.exitDirection=Pilot.ExitDirection.Right;
            if(right.aircraft!=plane || !right.pilotCollider || right.pilotCollider==left.pilotCollider ||
                !plane.cockpitViewPoint.IsChildOf(left.transform))
                throw new InvalidOperationException("B36M crew references did not remap");
            plane.pilots=new[]{left,right};
            var handler=plane.gameObject.AddComponent<Escape>();
            handler.cover=lid;
            handler.copilot=right;
            return handler;
        }
        internal void Bind(HullContacts assembly)=>hull=assembly;

        void Awake()
        {
            GetComponent<Aircraft>().onEject+=Release;
            enabled=false;
        }
        void OnDestroy()
        {
            var plane=GetComponent<Aircraft>();
            if(plane)plane.onEject-=Release;
            Restore();
        }
        static void CabinView(Aircraft __instance,bool __0)
        {
            if(!__0 || !Plugin.Definition || __instance.definition!=Plugin.Definition ||
                !__instance.TryGetComponent<Escape>(out var e))return;
            if(e.copilot && !e.copilot.ejected && !e.copilot.dead)e.copilot.TogglePilotVisibility(true);
        }
        void Release()
        {
            if(watching || !cover || !hull)return;
            watching=true;
            Track(cover.ejectionCollider);
        }
        // The released lid and the two seats start inside a convex cockpit
        // envelope. Limit temporary exclusions to the releasing plane's own
        // colliders. Native collisions with terrain and other objects stay on.
        static void RailExit(PilotDismounted __instance,bool __0)
        {
            if(!__0 || !Plugin.Definition || !__instance.cockpitPart)return;
            var a=__instance.cockpitPart.parentUnit as Aircraft;
            if(!a || a.definition!=Plugin.Definition || !a.TryGetComponent<Escape>(out var e) ||
               !e.watching || Time.time>e.until)return;
            foreach(var c in __instance.GetComponentsInChildren<Collider>(true))e.Track(c);
            var seat=Fields.Get<EjectionSeat>(__instance,"ejectionSeat");
            if(seat && !Fields.Get<bool>(__instance,"seatDetachedLocal"))
                foreach(var c in seat.GetComponentsInChildren<Collider>(true))e.Track(c);
        }
        void Track(Collider c)
        {
            if(!c || c.isTrigger || moving.Contains(c))return;
            moving.Add(c);
            until=Time.time+1.65f;
            enabled=true;
            Exclude(c);
        }
        void Exclude(Collider c)
        {
            if(!c || !c.enabled || !c.gameObject.activeInHierarchy || !hull)return;
            foreach(var other in hull.shapes)
            {
                if(!other || other==c || !other.enabled || !other.gameObject.activeInHierarchy ||
                   Physics.GetIgnoreCollision(c,other))continue;
                Physics.IgnoreCollision(c,other);
                suppressed.Add((c,other));
            }
        }
        void FixedUpdate()
        {
            if(Time.time>=until){Restore();enabled=false;return;}
            // Canopy.Eject enables the roof collider on the next simulation tick.
            foreach(var c in moving)Exclude(c);
        }
        void Restore()
        {
            foreach(var pair in suppressed)
                if(pair.moving && pair.fixedPart && pair.moving.enabled && pair.fixedPart.enabled)
                    Physics.IgnoreCollision(pair.moving,pair.fixedPart,false);
            suppressed.Clear();moving.Clear();watching=false;
        }
    }
}
