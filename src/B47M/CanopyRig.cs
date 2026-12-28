using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace B47M
{
    // All references are stored on the cloned Multirole1, so the preview,
    // flight and debris keep separate renderers, pivots and collision state.
    public sealed class CanopyRig : MonoBehaviour
    {
        public Canopy lid;
        public Transform seat;
        public PilotControls controls;
        public Collider[] ownHull;
        public MeshCollider closedHood;
        public Mesh fixedCap;
        bool armed;
        float separation;
        Rigidbody released;
        readonly List<Collider> ignored=new List<Collider>();

        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Canopy),nameof(Canopy.Eject)),
                prefix:new HarmonyMethod(typeof(CanopyRig),nameof(Arm)));
            h.Patch(AccessTools.Method(typeof(Pilot),nameof(Pilot.SetEjected)),
                postfix:new HarmonyMethod(typeof(CanopyRig),nameof(Handoff)));
        }

        internal static CanopyRig Build(Aircraft a,Transform hinge,UnitPart cockpit)
        {
            var lid=a.GetComponentInChildren<Canopy>(true);
            if(lid.ejectionTransform!=lid.transform || lid.attachedPart!=cockpit ||
                !lid.transform.IsChildOf(hinge) || !(lid.ejectionCollider is MeshCollider))
                throw new InvalidOperationException("B47M canopy template changed");
            var rig=lid.gameObject.AddComponent<CanopyRig>();
            rig.lid=lid;
            rig.controls=a.GetComponent<PilotControls>();
            rig.enabled=false;
            // The selection menu animates the native joint about local X.
            // Put its axis through the top of the aft movable bow. The lid's
            // own transform is the point at which the game creates debris.
            var root=a.transform;
            hinge.SetPositionAndRotation(root.TransformPoint(new Vector3(0,1.733f,9.85f)),root.rotation);
            lid.transform.SetPositionAndRotation(root.TransformPoint(new Vector3(0,1.39f,11.47f)),root.rotation);
            bool bound=false;
            foreach(var joint in Fields.Get<Array>(lid,"canopyHinges"))
                if(Fields.Get<Transform>(joint,"transform")==hinge)
                {
                    Fields.Set(joint,"hingeAngle",-23f);
                    bound=true;
                }
            if(!bound)throw new InvalidOperationException("Missing B47M canopy hinge");
            Fields.Set(lid,"glassRenderers",Array.Empty<Renderer>());
            rig.seat=new GameObject("B47EjectSeat").transform;
            rig.seat.SetParent(cockpit.transform,false);
            a.pilots[0].gameObject.AddComponent<B47SeatLink>().bucket=rig.seat;
            return rig;
        }

        // A convex hull of the lower-detail moving glazing travels with the
        // native lid. It stays dormant while the cockpit owns the full hood.
        internal void BindShell(Vector3[] v,int[] t)
        {
            var shell=new Mesh{name="B47M_MovingGlazing",vertices=v,triangles=t};
            shell.RecalculateBounds();
            var c=(MeshCollider)lid.ejectionCollider;
            c.enabled=false;
            c.sharedMesh=null;
            c.convex=true;
            c.sharedMesh=shell;
        }

        internal void BindHood(MeshCollider source,Vector3[] v,int[] t)
        {
            closedHood=source;
            // After jettison the fixed aft fairing remains damageable.
            var aircraft=lid.attachedPart.GetComponentInParent<Aircraft>(true);
            // Intersect boundary triangles as well. The simplified hood may
            // have only one coplanar ring behind the bow, which by itself
            // cannot form a convex collider.
            float Distance(Vector3 p)=>aircraft.transform.InverseTransformPoint(source.transform.TransformPoint(p)).z-9.85f;
            var points=new List<Vector3>();
            var faces=new List<int>();
            for(int i=0;i<t.Length;i+=3)
            {
                int start=points.Count;
                for(int j=0;j<3;j++)
                {
                    var a=v[t[i+j]];var b=v[t[i+(j+1)%3]];
                    float da=Distance(a),db=Distance(b);
                    if(da<=0)points.Add(a);
                    if(da*db<0)points.Add(Vector3.Lerp(a,b,da/(da-db)));
                }
                for(int k=start+2;k<points.Count;k++)
                {
                    faces.Add(start);faces.Add(k-1);faces.Add(k);
                }
            }
            if(faces.Count<12)return;
            fixedCap=new Mesh{name="B47M_AftCap",vertices=points.ToArray(),triangles=faces.ToArray()};
            fixedCap.RecalculateBounds();
        }

        static void Handoff(Pilot __instance)
        {
            // This is the game's actual PilotDismounted creation, after the lid
            // has left. The new native seat replaces only the front bucket.
            if(!__instance.TryGetComponent<B47SeatLink>(out var link))return;
            if(link.bucket)link.bucket.gameObject.SetActive(false);
            __instance.TogglePilotVisibility(false);
        }

        static void Arm(Canopy __instance)
        {
            if(!__instance.TryGetComponent<CanopyRig>(out var rig) || rig.armed)return;
            rig.armed=true;
            if(rig.controls)rig.controls.Retract();
            rig.enabled=true;
            if(rig.closedHood)
            {
                if(rig.fixedCap)rig.closedHood.sharedMesh=rig.fixedCap;
                else rig.closedHood.enabled=false;
            }
        }

        void OnTransformParentChanged()
        {
            if(!armed || transform.parent || !lid)return;
            lid.ejectionCollider.enabled=true;
            ExcludeOwnSkin();
        }

        void ExcludeOwnSkin()
        {
            var shell=lid.ejectionCollider;
            if(!shell || !shell.enabled || ownHull==null)return;
            foreach(var part in ownHull)
                if(part && part.enabled && part!=shell && part.gameObject.activeInHierarchy &&
                    !Physics.GetIgnoreCollision(shell,part))
                {
                    Physics.IgnoreCollision(shell,part);
                    if(!ignored.Contains(part))ignored.Add(part);
                }
        }

        void FixedUpdate()
        {
            if(!armed || transform.parent || !lid)return;
            if(!released)
            {
                released=GetComponent<Rigidbody>();
                if(!released)return;
                // Native Canopy.FixedUpdate applies its force at this transform.
                // Keep the initial impulse centred on the moving hood.
                released.centerOfMass=Vector3.zero;
                ExcludeOwnSkin();
            }
            separation+=Time.fixedDeltaTime;
            if(separation<.40f)return;
            foreach(var p in ignored)
                if(p && p.enabled && p.gameObject.activeInHierarchy)
                    Physics.IgnoreCollision(lid.ejectionCollider,p,false);
            ignored.Clear();
            released.ResetCenterOfMass();
            enabled=false;
        }
    }

    public sealed class B47SeatLink : MonoBehaviour
    {
        public Transform bucket;
    }
}
