using HarmonyLib;
using UnityEngine;

namespace HC87
{
    // The donor is a single-player aircraft. Keep its real pilot, dismount,
    // seat, sound, plume, parachute and network events. The right-seat
    // observer and both opening panels are local artwork on every client.
    public sealed class Ejection : MonoBehaviour
    {
        public Aircraft aircraft;
        public UnitPart cabin;
        public Pilot pilot;
        public Transform left, right, chair, observer;
        public Canopy[] covers;
        const float FreeAt=.195f;
        const float SecondAt=.53f;
        float start;
        bool fired, released, seated;
        Vector3 leftHome,rightHome,secondHome;
        Quaternion cabinFrame;

        internal static void Install(Aircraft a, UnitPart owner)
        {
            var rig=a.gameObject.AddComponent<Ejection>();
            rig.aircraft=a;
            rig.cabin=owner;
            rig.pilot=a.pilots[0];
            rig.covers=Fields.Get<Canopy[]>(a,"canopies");
            Transform Anchor(string name,Vector3 location)
            {
                var t=new GameObject(name).transform;
                t.SetParent(owner.transform,false);
                t.SetPositionAndRotation(a.transform.TransformPoint(location),a.transform.rotation);
                return t;
            }
            rig.left=Anchor("HC87_Hatch_L",new Vector3(-.70f,4.55f,26.91f));
            rig.right=Anchor("HC87_Hatch_R",new Vector3(.70f,4.55f,26.91f));
            rig.chair=Anchor("HC87_Seat_L",new Vector3(-.44f,3.81f,26.63f));
            rig.observer=Anchor("HC87_Seat_R",new Vector3(.44f,3.81f,26.63f));
            // The saved donor's own chair shell would duplicate the tailored
            // seat beneath the seated native pilot. The dismounted seat is
            // a separate game prefab with its original renderer.
            var stock=rig.pilot.transform.Find("EjectionSeat");
            if(stock && stock.TryGetComponent<MeshRenderer>(out var shell))
                shell.forceRenderingOff=true;
        }

        void Awake()
        {
            aircraft.onEject+=Open;
            enabled=false;
        }
        void OnDestroy()
        {
            if(aircraft)aircraft.onEject-=Open;
        }
        void Open()
        {
            // This event is airborne only. Parked walk-outs use OpenCanopies.
            if(fired || !cabin || !left || !right || !observer)return;
            fired=true;
            enabled=true;
            start=Time.time;
            leftHome=left.localPosition;
            rightHome=right.localPosition;
            secondHome=observer.localPosition;
            cabinFrame=left.localRotation;
        }
        void FixedUpdate()
        {
            // The donor still plays its native canopy sound. It has no
            // visible geometry here. Disarm its redundant collider after
            // native FixedUpdate activation and before the physics step.
            foreach(var cover in covers)
                if(cover && cover.ejectionCollider && cover.ejectionCollider.enabled &&
                    cover.ejectionTransform && !cover.ejectionTransform.parent)
                    cover.ejectionCollider.enabled=false;
        }

        static void Toss(Transform visual,Rigidbody hull,Vector3 speed,Vector3 spin,float life)
        {
            var velocity=(hull ? hull.GetPointVelocity(visual.position) : Vector3.zero)+speed;
            visual.SetParent(null,true);
            var body=visual.gameObject.AddComponent<Rigidbody>();
            body.interpolation=RigidbodyInterpolation.Interpolate;
            body.detectCollisions=false;
            body.linearVelocity=velocity;
            body.angularVelocity=spin;
            body.angularDamping=.10f;
            body.linearDamping=.14f;
            Destroy(visual.gameObject,life);
        }
        void Panel(Transform part,Vector3 home,float side,float age)
        {
            if(!part)return;
            // Raise vertically off the sill before peeling outboard. During
            // this short stroke follow the cockpit even with a rotating wing.
            float t=Mathf.Min(FreeAt,age);
            float outTime=Mathf.Max(0,t-.045f);
            float sweep=outTime*outTime;
            var up=new Vector3(side*90f*sweep,15f*t,-13f*t*t);
            var roll=Quaternion.Euler(-150*t*t,side*180*sweep,-side*820*sweep);
            part.SetLocalPositionAndRotation(home+cabinFrame*up,cabinFrame*roll);
            if(age<FreeAt)return;
            var frame=cabin.transform.rotation*cabinFrame;
            Toss(part,cabin.rb,frame*new Vector3(side*25f,15f,-5f),
                 frame*new Vector3(-1f,side*.9f,-side*4.3f),8f);
        }

        void LateUpdate()
        {
            if(!cabin){ enabled=false;return; }
            float elapsed=Mathf.Max(0,Time.time-start);
            if(!released)
            {
                Panel(left,leftHome,-1f,elapsed);
                Panel(right,rightHome,1f,elapsed);
                released=elapsed>=FreeAt;
            }
            // Wait for native Setup to transfer the occupant to the moving
            // seat. Never show our stationary chair beneath an empty opening.
            if(!seated && (!pilot || (pilot.ejected && !pilot.gameObject.activeInHierarchy)))
            {
                if(chair)chair.gameObject.SetActive(false);
                seated=true;
            }
            float second=elapsed-SecondAt;
            if(second>=0 && observer && observer.parent)
            {
                // The observer is a single rigid mesh with its own harness.
                // Stay vertical until the footrest clears the rear coaming.
                float t=Mathf.Min(second,.18f);
                observer.localPosition=secondHome+cabinFrame*(Vector3.up*(76f*t*t));
                if(second>=.18f)
                    Toss(observer,cabin.rb,(cabin.transform.rotation*cabinFrame)*new Vector3(4f,27f,-.8f),
                         Vector3.zero,4f);
            }
            if(second>.20f && (seated || elapsed>5))enabled=false;
        }

        internal static void Patch(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(PilotDismounted),nameof(PilotDismounted.SetCollidable)),
                    postfix:new HarmonyMethod(typeof(Ejection),nameof(ClearHull)));
        }

        // The native rail ends inside the cockpit's coarse convex damage hull.
        // Only exclude contacts with this same aircraft, leaving terrain,
        // other units and all other aircraft types entirely native.
        static void ClearHull(PilotDismounted __instance,bool __0)
        {
            if(!__0 || !Plugin.Definition ||
               !UnitRegistry.TryGetUnit((PersistentID?)__instance.NetworkparentUnit,out Aircraft a) ||
               !a || a.definition!=Plugin.Definition || !a.TryGetComponent<Ejection>(out var rig) ||
               !rig.fired || !a.TryGetComponent<HullContacts>(out var contacts))return;
            foreach(var c in __instance.GetComponentsInChildren<Collider>())
                if(c && c.enabled && !c.isTrigger)
                    foreach(var own in contacts.shapes)
                        if(own && own.enabled && own.gameObject.activeInHierarchy)
                            Physics.IgnoreCollision(c,own,true);
        }
    }
}
