// Required companion for the owned MiG-31 rig. Keeps linked visual mechanisms
// and authored mass centers synchronized with the native aircraft lifecycle.
using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace MIG31.Runtime
{
    // IntakeLanding091 retains the 0.1.59 aircraft bundle.
    [BepInPlugin("mig31bm.runtime","MiG-31BM systems","0.2.1")]
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.HardDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        Harmony harmony;
        void Awake()
        {
            Log=Logger;
            // R083: bounds margin of the generic own-part contact exclusion (FINAL.md 6.1, Su-35 Runtime106: 0.1 m).
            // 0.5 m (the native CheckAttachment drift, the 0.1.52 radius) is the documented fallback; it needs no rebuild.
            AttachedContactExclusions.Margin=Mathf.Clamp(Config.Bind("Physics","AttachedContactMargin",0.1f,
                "Bounds gap in metres below which two hulls of different MiG-31BM parts are kept from colliding while both parts are attached "+
                "(0.1 = R083 default; 0.5 = the native 0.5 m detach drift; clamped to 0.01-0.5).").Value,0.01f,0.5f);
            if(float.IsNaN(AttachedContactExclusions.Margin))AttachedContactExclusions.Margin=0.1f;
            harmony=new Harmony("mig31bm.runtime");
            Joints035.Install(harmony, "MIG31BM"); Joints035.Passes(128, "MIG31BM");
            Fix035.Install(harmony, Logger);
            harmony.PatchAll(typeof(Plugin).Assembly);
            Log.LogInfo("MiG-31BM runtime 0.2.1 with auxiliary flight display, AI landing assist, spinning engine rotors, contact exclusions at "+AttachedContactExclusions.Margin.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+" m.");
        }
        void OnEnable(){HudCombiner.Enable(this);}
        void OnDisable(){HudCombiner.Disable(this);}
        void OnDestroy(){MIG31Intake.Dispose();HudCombiner.Dispose(this);TandemContacts.DisposeAll();AttachedContactExclusions.DisposeAll();harmony?.UnpatchSelf();}
        internal static void Attach(Component aircraft)
        {
            try
            {
                if(!(aircraft is Aircraft ac)||!ac.gameObject.scene.IsValid()||ac.GetComponent<VisualMechanisms>())return;
                if(ac.definition==null||ac.definition.jsonKey!="MIG31BM")return;
                var mechanism=ac.gameObject.AddComponent<VisualMechanisms>();
                if(!mechanism.Bind(ac)){Destroy(mechanism);Log.LogWarning("MiG-31 visual rig markers are absent or incomplete; this aircraft keeps its native gear-only visuals.");}
            }
            catch(Exception e){Log.LogError("MiG-31 visual mechanism attachment failed: "+e);}
        }
        [HarmonyPatch]
        static class AircraftAwake
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(Aircraft),"Awake")??throw new MissingMethodException("Current game Aircraft.Awake is missing");
            static void Postfix(Component __instance){Attach(__instance);}
        }
    }

    // Added by the plugin after an owned aircraft is instantiated. The bundle has
    // no serialized references to this assembly, so native content loads alone.
    public sealed class VisualMechanisms : MonoBehaviour
    {
        sealed class Door { public Transform visible,gear,air;public float maximum,lastAngle=float.NaN; }
        sealed class Link { public Transform a,c,pole,elbow,upper,lower,hinge;public float first,second;public bool reported,inheritHinge; }
        sealed class Jack { public Transform a,c,body,piston,hinge; }
        sealed class RestOrientation { public Quaternion rootRotation,carrierRotation;public Transform carrier; }
        sealed class OwnerState { public UnitPart part;public bool hidden; }
        readonly List<Door> doors=new List<Door>();readonly List<Link> links=new List<Link>();readonly List<Jack> jacks=new List<Jack>();
        readonly Dictionary<Transform,RestOrientation> restOrientations=new Dictionary<Transform,RestOrientation>();
        readonly Dictionary<Transform,OwnerState> owners=new Dictionary<Transform,OwnerState>();
        Aircraft ownerAircraft;
        bool ready,settledRetracted;
        public bool Bind(Component aircraft)
        {
            ownerAircraft=aircraft as Aircraft;
            if(!ownerAircraft)return false;
            var nodes=ownerAircraft.GetComponentsInChildren<Transform>(true);
            Func<string,Transform> find=name=>nodes.FirstOrDefault(t=>t.name==name);
            foreach(string side in new[]{"L","R"})
            {
                string stem="Main_"+side;var visible=find("GearDoor_"+stem+"_Airbrake_Pivot");var gear=find("MIG31_GearDoorRequest_"+stem);var air=find("MIG31_AirbrakeRequest_"+stem);var limit=find("MIG31_SharedDoorLimit_"+stem);
                if(!visible||!gear||!air||!limit)return false;
                doors.Add(new Door{visible=visible,gear=gear,air=air,maximum=limit.localScale.x});
                string tag="MIG31_Link_"+stem;var link=new Link{a=find(tag+"_A"),c=find(tag+"_C"),pole=find(tag+"_Pole"),elbow=find(tag+"_Elbow"),upper=find(tag+"_Upper"),lower=find(tag+"_Lower"),hinge=find("Gear_"+stem+"_RetractPivot")};var lengths=find(tag+"_Lengths");
                if(!link.a||!link.c||!link.pole||!link.elbow||!link.upper||!link.lower||!link.hinge||!lengths)return false;
                link.first=lengths.localScale.x;link.second=lengths.localScale.y;if(link.first<=0||link.second<=0)return false;links.Add(link);
            }
            const string nose="MIG31_Link_Nose";var jack=new Jack{a=find(nose+"_A"),c=find(nose+"_C"),body=find(nose+"_Body"),piston=find(nose+"_Piston"),hinge=find("Gear_Nose_RetractPivot")};
            if(!jack.a||!jack.c||!jack.body||!jack.piston||!jack.hinge)return false;jacks.Add(jack);
            foreach(var lengths in nodes.Where(t=>t.name.StartsWith("MIG31_Scissor_",StringComparison.Ordinal)&&t.name.EndsWith("_Lengths",StringComparison.Ordinal)))
            {
                string tag=lengths.name.Substring(0,lengths.name.Length-8);string key=tag.Substring("MIG31_Scissor_".Length);int separator=key.IndexOf("_Torque_",StringComparison.Ordinal);if(separator<0)return false;
                string stem=key.Substring(0,separator);var link=new Link{a=find(tag+"_A"),c=find(tag+"_C"),pole=find(tag+"_Pole"),elbow=find(tag+"_Elbow"),upper=find(tag+"_Upper"),lower=find(tag+"_Lower"),hinge=find("Gear_"+stem+"_RetractPivot"),first=lengths.localScale.x,second=lengths.localScale.y,inheritHinge=true};
                if(!link.a||!link.c||!link.pole||!link.elbow||!link.upper||!link.lower||!link.hinge||link.first<=0||link.second<=0)return false;links.Add(link);
            }
            if(links.Count!=8)return false;
            foreach(var link in links){Remember(link.upper,link.inheritHinge?link.hinge:null);Remember(link.lower,link.inheritHinge?link.hinge:null);}
            foreach(var item in jacks){Remember(item.body,null);Remember(item.piston,null);}
            foreach(var hinge in links.Select(l=>l.hinge).Concat(jacks.Select(j=>j.hinge)).Distinct())
            {
                var part=hinge.GetComponentInParent<AeroPart>(true);if(!part||part.parentUnit!=ownerAircraft)return false;
                owners.Add(hinge,new OwnerState{part=part});
            }
            ready=true;return true;
        }
        void LateUpdate()
        {
            if(!ready||!ownerAircraft)return;
            for(int i=0;i<doors.Count;i++)
            {
                var door=doors[i];
                if(!door.visible||!door.gear||!door.air)continue;
                float gear=Mathf.Clamp(Mathf.DeltaAngle(0,door.gear.localEulerAngles.x),0,door.maximum);
                float air=Mathf.Clamp(Mathf.DeltaAngle(0,door.air.localEulerAngles.x),0,door.maximum);
                float angle=Mathf.Max(gear,air);
                if(float.IsNaN(door.lastAngle)||Mathf.Abs(angle-door.lastAngle)>1e-4f)
                {
                    door.visible.localRotation=Quaternion.Euler(angle,0,0);
                    door.lastAngle=angle;
                }
            }
            bool retracted=ownerAircraft.gearState==LandingGear.GearState.LockedRetracted;
            if(retracted&&settledRetracted)
            {
                // Gear is locked stowed: only check cheaply if an owning part detached.
                bool allAttached=true;
                foreach(var kv in owners)
                {
                    if(!kv.Value.hidden&&!Attached(kv.Key,kv.Value)){allAttached=false;break;}
                }
                if(allAttached)return;
            }
            bool anyDetached=false;
            for(int i=0;i<links.Count;i++)
            {
                var link=links[i];
                if(!link.a||!link.c||!link.upper||!link.lower||!link.pole||!link.elbow)continue;
                if(!Attached(link.hinge,owners[link.hinge])){Hide(link.upper,link.lower);owners[link.hinge].hidden=true;anyDetached=true;continue;}
                Vector3 delta=link.c.position-link.a.position;float distance=delta.magnitude;
                if(distance<=Mathf.Abs(link.first-link.second)+.000001f||distance>=link.first+link.second-.000001f)
                {
                    if(!link.reported){Plugin.Log.LogWarning("MiG-31 visual linkage anchors exceed rigid-link reach; the last finite orientation is retained. Native gear physics continues.");link.reported=true;}continue;
                }
                Vector3 axis=delta/distance;var pole=Vector3.ProjectOnPlane(link.pole.position-link.a.position,axis);if(pole.sqrMagnitude<1e-10f)continue;
                float along=(link.first*link.first-link.second*link.second+distance*distance)/(2*distance);
                float height=Mathf.Sqrt(Mathf.Max(0,link.first*link.first-along*along));var elbow=link.a.position+axis*along+pole.normalized*height;
                link.elbow.position=elbow;Aim(link.upper,link.a.position,elbow);Aim(link.lower,link.c.position,elbow);
            }
            for(int i=0;i<jacks.Count;i++)
            {
                var jack=jacks[i];
                if(!jack.a||!jack.c||!jack.body||!jack.piston)continue;
                if(!Attached(jack.hinge,owners[jack.hinge])){Hide(jack.body,jack.piston);owners[jack.hinge].hidden=true;anyDetached=true;continue;}
                Aim(jack.body,jack.a.position,jack.c.position);Aim(jack.piston,jack.c.position,jack.a.position);
            }
            settledRetracted=retracted&&!anyDetached;
        }
        bool Attached(Transform hinge,OwnerState owner)
        {
            if(!hinge||owner==null||!owner.part||!hinge.IsChildOf(owner.part.transform))return false;
            return owner.part.parentUnit==ownerAircraft&&!owner.part.IsDetached();
        }
        static void Hide(Transform a,Transform b){if(a&&a.gameObject.activeSelf)a.gameObject.SetActive(false);if(b&&b.gameObject.activeSelf)b.gameObject.SetActive(false);}
        void Remember(Transform frame,Transform carrier)
        {
            var inverseRoot=Quaternion.Inverse(transform.rotation);restOrientations.Add(frame,new RestOrientation{rootRotation=inverseRoot*frame.rotation,carrier=carrier,carrierRotation=carrier?inverseRoot*carrier.rotation:Quaternion.identity});
        }
        void Aim(Transform frame,Vector3 position,Vector3 target)
        {
            var direction=target-position;if(direction.sqrMagnitude<1e-10f)return;
            var rest=restOrientations[frame];var reference=rest.rootRotation;
            if(rest.carrier)reference=(Quaternion.Inverse(transform.rotation)*rest.carrier.rotation)*Quaternion.Inverse(rest.carrierRotation)*reference;
            var localDirection=transform.InverseTransformDirection(direction.normalized);
            frame.SetPositionAndRotation(position,transform.rotation*Quaternion.FromToRotation(reference*Vector3.forward,localDirection)*reference);
        }
    }
}

namespace MIG31.Runtime
{
    // Native joints suppress contacts only between the two bodies of a live
    // joint. Never use a layer-wide exclusion. After a break, an ignored
    // overlapping interface waits for separation; later recontact uses its
    // original flag. World, weapon and other-unit pairs are unchanged.
    //
    // PolishPerf086 (0.1.56):
    // - O(1) static registry for non-MiG fast reject on global UnitPart hooks.
    // - Zero-reflection direct typed UnitPart/AeroPart/Aircraft accessors.
    // - Targeted O(deg(part)) owner refresh on OnJointBreak / Break /
    //   SpawnFragments / RemoveFromUnit with duplicate-break coalescing,
    //   eliminating the synchronous full-aircraft refresh storm during breakup.
    // - Sleep once aircraft is disabled and all separation cohorts have cleared.
    public sealed class AttachedContactExclusions : MonoBehaviour
    {
        internal static float Margin=0.1f;
        sealed class OwnerPair
        {
            public Component a,b;public Rigidbody ra,rb;
            public bool eligible,releaseAllowed,nativeParent,bodiesValid,intakeCohort;
            // 0: attached/unarmed; 1: frozen interface waiting for clearance;
            // 2: released or cancelled, never rearmed while still broken.
            public int cohortState,cohortSize;
            public readonly List<ContactPair> cohort=new List<ContactPair>();
            public readonly List<ContactPair> pairs=new List<ContactPair>();
            public bool initialized,lastBodiesValid,lastEligible,lastReleaseAllowed,dirty,transient;
        }
        sealed class ColliderSnapshot
        {
            public Collider collider;public Rigidbody body;public bool exists,active;
            public Rigidbody lastBody;public bool lastExists,lastActive;
            public readonly List<OwnerPair> owners=new List<OwnerPair>();
        }
        sealed class ContactPair
        {
            public Collider a,b;public ColliderSnapshot stateA,stateB;
            public OwnerPair owners;public bool captured,previous,applied,releasePending;
        }
        static readonly Dictionary<int,AttachedContactExclusions> byAircraftId=new Dictionary<int,AttachedContactExclusions>();
        static readonly AccessTools.FieldRef<AeroPart,PartJoint[]> AeroJointsRef=AccessTools.FieldRefAccess<AeroPart,PartJoint[]>("joints");
        static readonly AccessTools.FieldRef<AeroPart,bool> AeroSimplePhysicsRef=AccessTools.FieldRefAccess<AeroPart,bool>("simplePhysics");
        static readonly AccessTools.FieldRef<Pilot,UnitPart> PilotPartRef=AccessTools.FieldRefAccess<Pilot,UnitPart>("unitPart");
        static readonly FieldInfo AttachInfoField=AccessTools.Field(typeof(UnitPart),"attachInfo");
        // Game 0.35: attachInfo is a protected struct. A reflected value is a boxed copy that never changes again,
        // so its fields are read straight from the live part. "Broken" is the old detachedFromParentPart,
        // "Valid"==false the old null.
        static readonly Func<UnitPart,bool> AttachValid=AttachReader<bool>("Valid");
        static readonly Func<UnitPart,bool> AttachBroken=AttachReader<bool>("Broken");
        static readonly Func<UnitPart,UnitPart> AttachParent=AttachReader<UnitPart>("ParentPart");
        static Func<UnitPart,T> AttachReader<T>(string name)
        {
            var field=AttachInfoField!=null?AccessTools.Field(AttachInfoField.FieldType,name):null;
            if(field==null||field.FieldType!=typeof(T))throw new MissingFieldException("UnitPart.attachInfo."+name);
            var method=new DynamicMethod("MIG31_attachInfo_"+name,typeof(T),new[]{typeof(UnitPart)},typeof(UnitPart),true);
            var il=method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldflda,AttachInfoField);il.Emit(OpCodes.Ldfld,field);il.Emit(OpCodes.Ret);
            return (Func<UnitPart,T>)method.CreateDelegate(typeof(Func<UnitPart,T>));
        }

        readonly List<OwnerPair> owners=new List<OwnerPair>();
        readonly List<ContactPair> contacts=new List<ContactPair>();
        readonly Dictionary<Collider,ColliderSnapshot> colliderSnapshots=new Dictionary<Collider,ColliderSnapshot>();
        readonly List<ColliderSnapshot> snapshotList=new List<ColliderSnapshot>();
        readonly Dictionary<Component,List<OwnerPair>> ownersByPart=new Dictionary<Component,List<OwnerPair>>();
        readonly Dictionary<Component,List<Component>> childParts=new Dictionary<Component,List<Component>>();
        readonly Dictionary<UnitPart,UnitPart> attachParentCache=new Dictionary<UnitPart,UnitPart>();
        readonly HashSet<OwnerPair> pendingOwners=new HashSet<OwnerPair>();
        readonly HashSet<int> broken=new HashSet<int>();
        readonly HashSet<int> removed=new HashSet<int>();
        readonly HashSet<Component> repairRequests=new HashSet<Component>();
        readonly Dictionary<Component,HashSet<int>> brokenJointIdentities=new Dictionary<Component,HashSet<int>>();
        readonly Dictionary<Collider,Bounds> overlapBounds=new Dictionary<Collider,Bounds>();
        readonly Dictionary<Collider,Rigidbody> cohortColliderBodies=new Dictionary<Collider,Rigidbody>();
        // Reusable scratch buffers for zero-alloc targeted event refresh.
        readonly List<Component> scratchParts=new List<Component>(16);
        readonly HashSet<Component> scratchPartSet=new HashSet<Component>();
        readonly List<OwnerPair> scratchOwners=new List<OwnerPair>(32);
        readonly HashSet<OwnerPair> scratchOwnerSet=new HashSet<OwnerPair>();
        readonly HashSet<ColliderSnapshot> scratchSnapshots=new HashSet<ColliderSnapshot>();
        Aircraft aircraft;
        int registeredAircraftId;
        bool ready,reportedFailure,idle,allReleased;
        Action fixedStep;int verifyCursor;
        const int VerifyPerStep=64;

        public int PendingSeparationPairs=>contacts.Count(p=>p.releasePending);
        public int ArmedSeparationPairCount{get;private set;}
        public int SeparatedReleaseCount{get;private set;}
        public int OriginalIgnoredParentPairs=>contacts.Count(p=>p.owners.nativeParent&&p.captured&&p.previous);
        public int PendingReattachmentParts=>repairRequests.Count;
        public int VerifiedReattachmentCount{get;private set;}
        public int LastPenetrationQueryCount{get;private set;}
        public int LastBoundsRejectionCount{get;private set;}
        public int PendingIntakeInterfaces=>owners.Count(p=>p.intakeCohort&&p.cohortState==1);
        public int ArmedIntakeInterfaceCount{get;private set;}
        public int SeparatedIntakeInterfaceCount{get;private set;}
        public int CancelledIntakeInterfaceCount{get;private set;}
        public int RestoredDroppedPairs{get;private set;}

        internal static void DisposeAll()
        {
            foreach(var filter in byAircraftId.Values.ToArray())
            {
                if(!filter)continue;
                filter.Guarded(filter.RestoreAll);filter.ready=false;UnityEngine.Object.Destroy(filter);
            }
            byAircraftId.Clear();
        }
        static bool Owned(Component value)=>value is Aircraft ac&&ac&&ac.gameObject.scene.IsValid()
            &&ac.definition!=null&&ac.definition.jsonKey=="MIG31BM";
        static bool Local(Aircraft ac)=>ac&&ac.gameObject.scene.IsValid()&&ac.definition!=null
            &&ac.definition.jsonKey=="MIG31BM"&&ac.LocalSim;
        static bool Complex(Aircraft ac)=>ac&&!ac.simplePhysics;
        static Rigidbody Body(Component part)=>part is UnitPart unit?unit.rb:null;
        static Unit ParentUnit(Component part)=>part is UnitPart unit?unit.parentUnit:null;
        static PartJoint[] PartJoints(Component part)=>part is AeroPart ap&&AeroJointsRef!=null?AeroJointsRef(ap):null;
        static bool PartComplex(Component part)=>part is AeroPart ap&&AeroSimplePhysicsRef!=null?!AeroSimplePhysicsRef(ap):true;
        static long PartKey(Component a,Component b)
        {
            long x=a.GetInstanceID(),y=b.GetInstanceID();
            return x<y?(x<<32)^(y&0xffffffffL):(y<<32)^(x&0xffffffffL);
        }
        static AttachedContactExclusions Existing(Component part)
        {
            if(!part||byAircraftId.Count==0)return null;
            int uid=part is UnitPart up?(up.parentUnit?up.parentUnit.GetInstanceID():0)
                :(part is Aircraft?part.GetInstanceID():0);
            return uid!=0&&byAircraftId.TryGetValue(uid,out var filter)&&filter?filter:null;
        }
        static void Synchronize(Component unit)
        {
            if(!(unit is Aircraft ac)||!Local(ac)||!Complex(ac))return;
            var filter=ac.GetComponent<AttachedContactExclusions>();
            if(!filter)filter=ac.gameObject.AddComponent<AttachedContactExclusions>();
            filter.aircraft=ac;
            int id=ac.GetInstanceID();
            filter.registeredAircraftId=id;
            byAircraftId[id]=filter;
            filter.Guarded(filter.Rebuild);
        }
        bool TryReadAttach(UnitPart up,out bool detachedFromParent,out UnitPart parentPart)
        {
            detachedFromParent=true;parentPart=null;
            if(!up||!AttachValid(up))return false;
            detachedFromParent=AttachBroken(up);
            if(!attachParentCache.TryGetValue(up,out parentPart))
            {
                parentPart=AttachParent(up);
                attachParentCache[up]=parentPart;
            }
            return true;
        }

        readonly Dictionary<Component,int> attachedMemo=new Dictionary<Component,int>();
        readonly Dictionary<Component,int> releaseMemo=new Dictionary<Component,int>();
        void ClearChainMemo(){attachedMemo.Clear();releaseMemo.Clear();}
        bool Attached(Component part)=>AttachedAt(part,0);
        bool AttachedAt(Component part,int depth)
        {
            if(!part||depth>=24)return false;
            if(attachedMemo.TryGetValue(part,out int known))return known==2;
            bool value=AttachedStep(part,depth);
            attachedMemo[part]=value?2:1;
            return value;
        }
        bool AttachedStep(Component part,int depth)
        {
            if(!(part is UnitPart up)||up.parentUnit!=aircraft||broken.Contains(up.GetInstanceID())||removed.Contains(up.GetInstanceID()))return false;
            if(up.IsDetached())return false;
            if(up.gameObject==aircraft.gameObject)return true;
            if(!TryReadAttach(up,out bool fromParent,out var parent)||fromParent)return false;
            return AttachedAt(parent,depth+1);
        }
        bool ReleaseChain(Component part,out bool damaged)
        {
            int value=ReleaseAt(part,0);
            damaged=value==3;return value>=2;
        }
        int ReleaseAt(Component part,int depth)
        {
            if(!part||depth>=24)return 1;
            if(releaseMemo.TryGetValue(part,out int known))return known;
            int value=ReleaseStep(part,depth);
            releaseMemo[part]=value;
            return value;
        }
        int ReleaseStep(Component part,int depth)
        {
            if(!(part is UnitPart up)||up.parentUnit!=aircraft||removed.Contains(up.GetInstanceID()))return 1;
            bool damaged=up.IsDetached()||broken.Contains(up.GetInstanceID());
            if(up.gameObject==aircraft.gameObject)return damaged?3:2;
            if(!TryReadAttach(up,out bool fromParent,out var parent))return 1;
            damaged|=fromParent;
            int upState=ReleaseAt(parent,depth+1);
            if(upState==1)return 1;
            return damaged||upState==3?3:2;
        }
        bool PhysicallyAttachedChain(Component part,HashSet<UnitPart> registered)
        {
            for(int depth=0;part is UnitPart up&&up&&depth<24;depth++)
            {
                if(!registered.Contains(up)||up.parentUnit!=aircraft||up.IsDetached())return false;
                var body=up.rb;
                if(!body)return false;
                if(up.gameObject==aircraft.gameObject)return body==aircraft.rb;
                if(!TryReadAttach(up,out bool fromParent,out var parent)||fromParent||!parent)return false;
                if(!PartComplex(up)||body.gameObject!=up.gameObject||body==parent.rb)return false;
                var joints=PartJoints(up);
                if(joints==null)return false;
                bool parentLinked=false;
                for(int j=0;j<joints.Length;j++)
                {
                    var spec=joints[j];
                    var connected=spec.connectedPart;
                    var joint=spec.joint;
                    if(!connected||!registered.Contains(connected)||connected.parentUnit!=aircraft
                        ||!joint||joint.gameObject!=up.gameObject||joint.GetComponent<Rigidbody>()!=body
                        ||!joint.connectedBody||joint.connectedBody!=connected.rb||joint.enableCollision
                        ||!(joint.breakForce>0f)||!(joint.breakTorque>0f))return false;
                    if(brokenJointIdentities.TryGetValue(up,out var previous)&&previous.Contains(joint.GetInstanceID()))return false;
                    parentLinked|=connected==parent;
                }
                if(!parentLinked)return false;
                part=parent;
            }
            return false;
        }
        void ReconcileRepairs()
        {
            if(repairRequests.Count==0)return;
            var lookup=aircraft.partLookup;
            if(lookup==null)return;
            var registered=new HashSet<UnitPart>();
            for(int i=0;i<lookup.Count;i++)if(lookup[i])registered.Add(lookup[i]);
            foreach(var part in repairRequests.ToArray())
            {
                if(!part){repairRequests.Remove(part);continue;}
                if(!PhysicallyAttachedChain(part,registered))continue;
                int id=part.GetInstanceID();
                broken.Remove(id);removed.Remove(id);
                brokenJointIdentities.Remove(part);
                repairRequests.Remove(part);VerifiedReattachmentCount++;
                allReleased=false;
            }
        }
        static ulong PairKey(Collider a,Collider b)=>((ulong)(uint)a.GetInstanceID()<<32)|(uint)b.GetInstanceID();
        static Bounds TransformBounds(Collider collider)
        {
            if(!(collider is MeshCollider mesh)||!mesh.sharedMesh)return collider.bounds;
            var local=mesh.sharedMesh.bounds;var matrix=collider.transform.localToWorldMatrix;
            var x=matrix.MultiplyVector(new Vector3(local.extents.x,0f,0f));
            var y=matrix.MultiplyVector(new Vector3(0f,local.extents.y,0f));
            var z=matrix.MultiplyVector(new Vector3(0f,0f,local.extents.z));
            var extents=new Vector3(Mathf.Abs(x.x)+Mathf.Abs(y.x)+Mathf.Abs(z.x),
                Mathf.Abs(x.y)+Mathf.Abs(y.y)+Mathf.Abs(z.y),Mathf.Abs(x.z)+Mathf.Abs(y.z)+Mathf.Abs(z.z));
            return new Bounds(matrix.MultiplyPoint3x4(local.center),extents*2f);
        }
        static Bounds RootBounds(Collider collider,Matrix4x4 toRoot)
        {
            Bounds local;Matrix4x4 matrix;
            if(collider is MeshCollider mesh&&mesh.sharedMesh){local=mesh.sharedMesh.bounds;matrix=toRoot*collider.transform.localToWorldMatrix;}
            else{local=collider.bounds;matrix=toRoot;}
            var x=matrix.MultiplyVector(new Vector3(local.extents.x,0f,0f));
            var y=matrix.MultiplyVector(new Vector3(0f,local.extents.y,0f));
            var z=matrix.MultiplyVector(new Vector3(0f,0f,local.extents.z));
            var extents=new Vector3(Mathf.Abs(x.x)+Mathf.Abs(y.x)+Mathf.Abs(z.x),
                Mathf.Abs(x.y)+Mathf.Abs(y.y)+Mathf.Abs(z.y),Mathf.Abs(x.z)+Mathf.Abs(y.z)+Mathf.Abs(z.z));
            return new Bounds(matrix.MultiplyPoint3x4(local.center),extents*2f);
        }
        Bounds CurrentBounds(MeshCollider collider)
        {
            if(!overlapBounds.TryGetValue(collider,out var bounds))
            {
                bounds=TransformBounds(collider);overlapBounds.Add(collider,bounds);
            }
            return bounds;
        }
        bool TryOverlapConvex(ContactPair pair,out bool overlap)
        {
            overlap=false;
            if(!Active(pair.a)||!Active(pair.b)||!(pair.a is MeshCollider a)||!(pair.b is MeshCollider b)
                ||!a.convex||!b.convex||!a.sharedMesh||!b.sharedMesh)return false;
            if(!CurrentBounds(a).Intersects(CurrentBounds(b)))
            {
                LastBoundsRejectionCount++;return true;
            }
            LastPenetrationQueryCount++;
            overlap=Physics.ComputePenetration(a,a.transform.position,a.transform.rotation,
                b,b.transform.position,b.transform.rotation,out var direction,out var distance)&&distance>0f;
            return true;
        }
        static Collider[] PartColliders(UnitPart part,Rigidbody body)
        {
            return part.GetComponentsInChildren<Collider>(true).Where(c=>c&&!c.isTrigger&&c.attachedRigidbody==body&&
                (c.gameObject==part.gameObject||c.GetComponent<Pilot>() is Pilot pilot
                    &&PilotPartRef(pilot)==part&&!pilot.ejected)).ToArray();
        }
        ColliderSnapshot SnapshotFor(Collider collider)
        {
            if(!colliderSnapshots.TryGetValue(collider,out var state))
            {
                state=new ColliderSnapshot{collider=collider};
                colliderSnapshots.Add(collider,state);
                snapshotList.Add(state);
            }
            return state;
        }
        static void RefreshSingleSnapshot(ColliderSnapshot state)
        {
            var collider=state.collider;state.exists=collider;
            state.body=state.exists?collider.attachedRigidbody:null;
            state.active=state.exists&&collider.enabled&&collider.gameObject.activeInHierarchy;
            if(state.exists!=state.lastExists||state.body!=state.lastBody||state.active!=state.lastActive)
                for(int i=0;i<state.owners.Count;i++)state.owners[i].dirty=true;
            state.lastExists=state.exists;state.lastBody=state.body;state.lastActive=state.active;
        }
        void RefreshColliderSnapshots()
        {
            for(int i=0;i<snapshotList.Count;i++)RefreshSingleSnapshot(snapshotList[i]);
        }
        struct Candidate{public Collider collider;public Bounds bounds;public int part;public float key;public int order;}
        bool namesLogged;
        void Rebuild()
        {
            var watch=System.Diagnostics.Stopwatch.StartNew();
            var previousOwners=owners.ToArray();
            foreach(var owner in previousOwners)
                if(!owner.a||!owner.b||!owner.ra||!owner.rb||Body(owner.a)!=owner.ra||Body(owner.b)!=owner.rb)
                    CancelIntakeCohort(owner);
            var pending=contacts.Where(p=>p.releasePending&&p.a&&p.b)
                .ToDictionary(p=>PairKey(p.a,p.b));
            foreach(var contact in contacts)if(!contact.releasePending)Restore(contact);
            contacts.Clear();owners.Clear();colliderSnapshots.Clear();snapshotList.Clear();
            ownersByPart.Clear();childParts.Clear();attachParentCache.Clear();pendingOwners.Clear();
            ClearChainMemo();ready=false;allReleased=false;
            try
            {
                if(!Local(aircraft)||!Complex(aircraft))return;
                var lookup=aircraft.partLookup;
                if(lookup==null)throw new InvalidOperationException("Native part lookup missing");
                var parts=lookup.OfType<AeroPart>().Where(p=>p&&p.parentUnit==aircraft).Distinct()
                    .Where(p=>p.rb&&p.rb.gameObject==p.gameObject)
                    .OrderBy(p=>p.GetInstanceID()).ToArray();
                var bodies=parts.Select(p=>p.rb).ToArray();
                var index=new Dictionary<Component,int>(parts.Length);
                for(int i=0;i<parts.Length;i++)index[parts[i]]=i;
                // Cache attach parent-child graph for O(deg) targeted breakup refresh.
                for(int i=0;i<parts.Length;i++)
                {
                    if(TryReadAttach(parts[i],out _,out var parent)&&parent)
                    {
                        if(!childParts.TryGetValue(parent,out var kids))childParts.Add(parent,kids=new List<Component>(4));
                        kids.Add(parts[i]);
                    }
                }
                var jointed=new HashSet<long>();
                foreach(var part in parts)
                {
                    var specifications=PartJoints(part);
                    if(specifications==null)continue;
                    for(int j=0;j<specifications.Length;j++)
                    {
                        var connected=specifications[j].connectedPart;
                        if(connected&&connected!=part&&index.ContainsKey(connected))
                            jointed.Add(PartKey(part,connected));
                    }
                }
                var candidates=new List<Candidate>();
                var colliderPart=new Dictionary<Collider,int>();
                var toRoot=aircraft.transform.worldToLocalMatrix;
                for(int i=0;i<parts.Length;i++)
                    foreach(var collider in PartColliders(parts[i],bodies[i]))
                        if(!colliderPart.ContainsKey(collider))
                        {
                            if(!(collider is MeshCollider hull&&hull.sharedMesh)&&!Active(collider))continue;
                            var bounds=RootBounds(collider,toRoot);
                            if(!Finite(bounds.min)||!Finite(bounds.max))continue;
                            colliderPart.Add(collider,i);
                            candidates.Add(new Candidate{collider=collider,bounds=bounds,part=i,order=candidates.Count});
                        }
                int axis=SweepAxis(candidates);
                for(int i=0;i<candidates.Count;i++){var c=candidates[i];c.key=c.bounds.min[axis];candidates[i]=c;}
                candidates.Sort((x,y)=>x.key<y.key?-1:x.key>y.key?1:x.order.CompareTo(y.order));
                var byKey=new Dictionary<long,OwnerPair>();
                var previous=new Dictionary<long,OwnerPair>();
                foreach(var owner in previousOwners)if(owner.a&&owner.b)previous[PartKey(owner.a,owner.b)]=owner;
                for(int i=0;i<candidates.Count;i++)
                {
                    var x=candidates[i];
                    var near=x.bounds;near.Expand(2f*Margin);
                    float reach=near.max[axis];
                    for(int j=i+1;j<candidates.Count&&candidates[j].key<=reach;j++)
                    {
                        var y=candidates[j];
                        if(x.part==y.part||bodies[x.part]==bodies[y.part]||!near.Intersects(y.bounds))continue;
                        bool forward=x.part<y.part;
                        int pa=forward?x.part:y.part,pb=forward?y.part:x.part;
                        var owner=OwnerFor(parts[pa],parts[pb],bodies[pa],bodies[pb],jointed,byKey,previous);
                        AddContact(owner,forward?x.collider:y.collider,forward?y.collider:x.collider,pending);
                    }
                }
                foreach(var contact in pending.Values.ToArray())
                {
                    var old=contact.owners;
                    if(old==null||!old.a||!old.b||!index.TryGetValue(old.a,out int pa)||!index.TryGetValue(old.b,out int pb)||pa>=pb)continue;
                    if(!colliderPart.TryGetValue(contact.a,out int ca)||ca!=pa||!colliderPart.TryGetValue(contact.b,out int cb)||cb!=pb)continue;
                    AddContact(OwnerFor(parts[pa],parts[pb],bodies[pa],bodies[pb],jointed,byKey,previous),contact.a,contact.b,pending);
                }
                foreach(var owner in owners)
                {
                    if(owner.intakeCohort&&owner.cohortState==1&&owner.cohort.Count!=owner.cohortSize)CancelIntakeCohort(owner);
                    RegisterOwnerPart(owner.a,owner);
                    RegisterOwnerPart(owner.b,owner);
                }
                foreach(var contact in contacts)
                {
                    contact.owners.pairs.Add(contact);
                    if(!contact.stateA.owners.Contains(contact.owners))contact.stateA.owners.Add(contact.owners);
                    if(!contact.stateB.owners.Contains(contact.owners))contact.stateB.owners.Add(contact.owners);
                }
                verifyCursor=0;idle=false;
                ready=true;Refresh(true);
                Plugin.Log?.LogInfo("MiG-31 attached contact exclusions: "+owners.Count+" owner pairs ("+owners.Count(p=>p.nativeParent)+" jointed) across "
                    +parts.Length+" parts, "+contacts.Count+" collider pairs within "+Margin.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+" m of "+candidates.Count
                    +" hulls; native attachment and original flags retained ("+watch.ElapsedMilliseconds+" ms).");
                if(!namesLogged)
                {
                    namesLogged=true;
                    Plugin.Log?.LogInfo("MiG-31 attached contact owner pairs: "+string.Join(", ",owners.Select(p=>p.a.name+"/"+p.b.name+(p.nativeParent?"*":"")+" "+p.pairs.Count).OrderBy(s=>s,StringComparer.Ordinal))+" (* jointed).");
                }
            }
            finally{foreach(var contact in pending.Values)Restore(contact);}
        }
        void RegisterOwnerPart(Component part,OwnerPair owner)
        {
            if(!part)return;
            if(!ownersByPart.TryGetValue(part,out var list))ownersByPart.Add(part,list=new List<OwnerPair>(8));
            list.Add(owner);
        }
        static bool Finite(Vector3 v)=>!float.IsNaN(v.x)&&!float.IsNaN(v.y)&&!float.IsNaN(v.z)
            &&!float.IsInfinity(v.x)&&!float.IsInfinity(v.y)&&!float.IsInfinity(v.z);
        static int SweepAxis(List<Candidate> candidates)
        {
            if(candidates.Count==0)return 0;
            Vector3 low=candidates[0].bounds.center,high=low;
            foreach(var candidate in candidates){low=Vector3.Min(low,candidate.bounds.center);high=Vector3.Max(high,candidate.bounds.center);}
            var spread=high-low;
            return spread.x>=spread.y&&spread.x>=spread.z?0:spread.y>=spread.z?1:2;
        }
        OwnerPair OwnerFor(Component a,Component b,Rigidbody ra,Rigidbody rb,HashSet<long> jointed,Dictionary<long,OwnerPair> byKey,Dictionary<long,OwnerPair> previous)
        {
            long key=PartKey(a,b);
            if(byKey.TryGetValue(key,out var pair))return pair;
            if(!previous.TryGetValue(key,out pair)||pair.a!=a||pair.b!=b||pair.ra!=ra||pair.rb!=rb)
                pair=new OwnerPair{a=a,b=b,ra=ra,rb=rb,intakeCohort=true};
            pair.nativeParent=jointed.Contains(key);
            pair.cohort.Clear();pair.pairs.Clear();
            byKey.Add(key,pair);owners.Add(pair);
            return pair;
        }
        void AddContact(OwnerPair owner,Collider ca,Collider cb,Dictionary<ulong,ContactPair> pending)
        {
            ulong key=PairKey(ca,cb);
            if(pending.TryGetValue(key,out var contact)&&contact.a==ca&&contact.b==cb)
            {
                contact.owners=owner;contact.stateA=SnapshotFor(ca);contact.stateB=SnapshotFor(cb);
                contacts.Add(contact);pending.Remove(key);
                if(owner.intakeCohort&&owner.cohortState==1)owner.cohort.Add(contact);
            }
            else contacts.Add(new ContactPair{a=ca,b=cb,owners=owner,stateA=SnapshotFor(ca),stateB=SnapshotFor(cb)});
        }
        static bool Active(Collider value)=>value&&value.enabled&&value.gameObject.activeInHierarchy;
        static void Restore(ContactPair pair)
        {
            if(pair.applied&&pair.a&&pair.b)Physics.IgnoreCollision(pair.a,pair.b,pair.previous);
            pair.applied=false;pair.releasePending=false;
        }
        void CancelIntakeCohort(OwnerPair owner)
        {
            if(owner.cohortState==1)CancelledIntakeInterfaceCount++;
            for(int i=0;i<owner.cohort.Count;i++)Restore(owner.cohort[i]);
            owner.cohort.Clear();owner.cohortSize=0;owner.cohortState=2;
        }
        void RestoreAll()
        {
            for(int i=0;i<owners.Count;i++)if(owners[i].intakeCohort)CancelIntakeCohort(owners[i]);
            for(int i=0;i<contacts.Count;i++)Restore(contacts[i]);
            pendingOwners.Clear();
        }
        static bool ConvexHull(Collider value)=>value is MeshCollider mesh&&mesh.convex&&mesh.sharedMesh;
        bool ValidCohortCollider(Collider value,Rigidbody expected)
        {
            if(!value||!expected)return false;
            if(!cohortColliderBodies.TryGetValue(value,out var body))
            {
                body=Active(value)&&value is MeshCollider mesh&&mesh.convex&&mesh.sharedMesh?value.attachedRigidbody:null;
                cohortColliderBodies.Add(value,body);
            }
            return body&&body==expected;
        }
        void RefreshIntakeCohort(OwnerPair owner)
        {
            if(owner.eligible)
            {
                if(owner.cohortState==2)
                    for(int i=0;i<owner.pairs.Count;i++)if(!owner.pairs[i].applied)owner.pairs[i].captured=false;
                owner.cohort.Clear();owner.cohortSize=0;owner.cohortState=0;return;
            }
            if(!owner.bodiesValid||!owner.releaseAllowed){CancelIntakeCohort(owner);return;}
            if(owner.cohortState==2)return;
            if(owner.cohortState==0)
            {
                for(int i=0;i<owner.pairs.Count;i++)
                {
                    var p=owner.pairs[i];
                    if(p.applied&&p.captured&&!p.previous&&ConvexHull(p.a)&&ConvexHull(p.b))owner.cohort.Add(p);
                }
                if(owner.cohort.Count==0){owner.cohortState=2;return;}
                owner.cohortSize=owner.cohort.Count;owner.cohortState=1;
                for(int i=0;i<owner.cohort.Count;i++)owner.cohort[i].releasePending=true;
                ArmedIntakeInterfaceCount++;ArmedSeparationPairCount+=owner.cohortSize;
            }
            bool overlap=false;
            for(int i=0;i<owner.cohort.Count;i++)
            {
                var pair=owner.cohort[i];
                if(!ValidCohortCollider(pair.a,owner.ra)||!ValidCohortCollider(pair.b,owner.rb))
                {
                    CancelIntakeCohort(owner);return;
                }
                if(!overlap)
                {
                    if(!TryOverlapConvex(pair,out overlap)){CancelIntakeCohort(owner);return;}
                }
            }
            if(overlap)return;
            for(int i=0;i<owner.cohort.Count;i++)Restore(owner.cohort[i]);
            SeparatedReleaseCount+=owner.cohortSize;SeparatedIntakeInterfaceCount++;
            owner.cohort.Clear();owner.cohortSize=0;owner.cohortState=2;
        }
        void EvaluateOwnerState(OwnerPair owner,bool full)
        {
            owner.bodiesValid=owner.a&&owner.b&&owner.ra&&owner.rb
                &&Body(owner.a)==owner.ra&&Body(owner.b)==owner.rb;
            owner.eligible=owner.bodiesValid&&Attached(owner.a)&&Attached(owner.b);
            owner.releaseAllowed=!owner.eligible&&ReleaseChain(owner.a,out var aBroken)
                &&ReleaseChain(owner.b,out var bBroken)&&(aBroken||bBroken);
            if(full||!owner.initialized||owner.bodiesValid!=owner.lastBodiesValid||owner.eligible!=owner.lastEligible
                ||owner.releaseAllowed!=owner.lastReleaseAllowed)owner.dirty=true;
            owner.lastBodiesValid=owner.bodiesValid;owner.lastEligible=owner.eligible;
            owner.lastReleaseAllowed=owner.releaseAllowed;owner.initialized=true;
        }
        void RefreshAffectedPart(Component rootPart)
        {
            if(!ready)return;
            if(!Local(aircraft)||!Complex(aircraft)){if(!idle){RestoreAll();idle=true;}return;}
            if(idle){idle=false;Refresh(true);return;}
            scratchParts.Clear();scratchPartSet.Clear();
            scratchOwners.Clear();scratchOwnerSet.Clear();
            scratchSnapshots.Clear();
            scratchParts.Add(rootPart);scratchPartSet.Add(rootPart);
            for(int i=0;i<scratchParts.Count;i++)
            {
                if(childParts.TryGetValue(scratchParts[i],out var kids))
                {
                    for(int k=0;k<kids.Count;k++)
                        if(scratchPartSet.Add(kids[k]))scratchParts.Add(kids[k]);
                }
            }
            for(int i=0;i<scratchParts.Count;i++)
            {
                if(ownersByPart.TryGetValue(scratchParts[i],out var list))
                {
                    for(int k=0;k<list.Count;k++)
                        if(scratchOwnerSet.Add(list[k]))scratchOwners.Add(list[k]);
                }
            }
            if(scratchOwners.Count==0)return;
            overlapBounds.Clear();cohortColliderBodies.Clear();LastPenetrationQueryCount=0;LastBoundsRejectionCount=0;
            ClearChainMemo();
            for(int i=0;i<scratchOwners.Count;i++)
            {
                var owner=scratchOwners[i];
                EvaluateOwnerState(owner,true);
                for(int k=0;k<owner.pairs.Count;k++)
                {
                    var pair=owner.pairs[k];
                    if(scratchSnapshots.Add(pair.stateA))RefreshSingleSnapshot(pair.stateA);
                    if(scratchSnapshots.Add(pair.stateB))RefreshSingleSnapshot(pair.stateB);
                }
            }
            for(int i=0;i<scratchOwners.Count;i++)
            {
                var owner=scratchOwners[i];
                if(owner.intakeCohort)RefreshIntakeCohort(owner);
                if(owner.dirty||owner.transient)
                {
                    owner.dirty=false;owner.transient=false;
                    for(int k=0;k<owner.pairs.Count;k++)
                    {
                        var pair=owner.pairs[k];
                        RefreshPair(owner,pair);
                        if(!owner.eligible&&(pair.applied||pair.releasePending))owner.transient=true;
                    }
                }
                if(owner.transient||(owner.intakeCohort&&owner.cohortState==1))pendingOwners.Add(owner);
                else pendingOwners.Remove(owner);
            }
        }
        void Refresh()=>Refresh(true);
        void Refresh(bool full)
        {
            if(!ready)return;
            if(!Local(aircraft)||!Complex(aircraft)){if(!idle){RestoreAll();idle=true;}return;}
            if(idle){idle=false;full=true;}
            overlapBounds.Clear();cohortColliderBodies.Clear();LastPenetrationQueryCount=0;LastBoundsRejectionCount=0;
            ReconcileRepairs();
            ClearChainMemo();
            for(int i=0;i<owners.Count;i++)EvaluateOwnerState(owners[i],full);
            RefreshColliderSnapshots();
            bool anyEligible=false,anyPending=false;
            for(int i=0;i<owners.Count;i++)
            {
                var owner=owners[i];
                if(owner.intakeCohort&&(full||owner.dirty||owner.cohortState==1||(!owner.eligible&&owner.cohortState==0)))
                    RefreshIntakeCohort(owner);
            }
            for(int i=0;i<owners.Count;i++)
            {
                var owner=owners[i];
                if(owner.dirty||owner.transient)
                {
                    owner.dirty=false;owner.transient=false;
                    for(int k=0;k<owner.pairs.Count;k++)
                    {
                        var pair=owner.pairs[k];
                        RefreshPair(owner,pair);
                        if(!owner.eligible&&(pair.applied||pair.releasePending))owner.transient=true;
                    }
                }
                if(owner.eligible)anyEligible=true;
                bool isPending=owner.transient||(owner.intakeCohort&&owner.cohortState==1);
                if(isPending){pendingOwners.Add(owner);anyPending=true;}
                else pendingOwners.Remove(owner);
            }
            allReleased=!anyEligible&&!anyPending&&repairRequests.Count==0;
        }
        void RefreshPair(OwnerPair owner,ContactPair pair)
        {
            if(owner.intakeCohort&&!owner.eligible)
            {
                if(owner.cohortState==1&&pair.releasePending)
                {
                    if(!Physics.GetIgnoreCollision(pair.a,pair.b))Physics.IgnoreCollision(pair.a,pair.b,true);
                }
                else Restore(pair);
                return;
            }
            bool valid=pair.stateA.exists&&pair.stateB.exists&&owner.bodiesValid
                &&pair.stateA.body==owner.ra&&pair.stateB.body==owner.rb;
            if(!owner.eligible||!valid)
            {
                if(valid&&owner.releaseAllowed&&pair.applied&&pair.captured&&!pair.previous&&TryOverlapConvex(pair,out var overlap))
                {
                    if(overlap)
                    {
                        if(!pair.releasePending)ArmedSeparationPairCount++;
                        pair.releasePending=true;
                        if(!Physics.GetIgnoreCollision(pair.a,pair.b))Physics.IgnoreCollision(pair.a,pair.b,true);
                        return;
                    }
                    if(pair.releasePending)SeparatedReleaseCount++;
                }
                Restore(pair);return;
            }
            pair.releasePending=false;
            if(!pair.stateA.active||!pair.stateB.active)return;
            if(!pair.captured){pair.previous=Physics.GetIgnoreCollision(pair.a,pair.b);pair.captured=true;}
            if(!Physics.GetIgnoreCollision(pair.a,pair.b))Physics.IgnoreCollision(pair.a,pair.b,true);
            pair.applied=true;
        }
        void VerifyIgnored()
        {
            int n=Mathf.Min(VerifyPerStep,contacts.Count);
            for(int i=0;i<n;i++)
            {
                if(verifyCursor>=contacts.Count)verifyCursor=0;
                var pair=contacts[verifyCursor++];
                if(!pair.applied||!pair.owners.eligible||!pair.stateA.active||!pair.stateB.active||!pair.a||!pair.b)continue;
                if(!Physics.GetIgnoreCollision(pair.a,pair.b)){Physics.IgnoreCollision(pair.a,pair.b,true);RestoredDroppedPairs++;}
            }
        }
        void Guarded(Action action)
        {
            try{action();}
            catch(Exception error)
            {
                RestoreAll();ready=false;
                if(!reportedFailure){reportedFailure=true;Plugin.Log?.LogError("MiG-31 attached contact setup restored native collision flags: "+error);}
            }
        }
        void FixedUpdate()
        {
            if(!ready)return;
            if(fixedStep==null)fixedStep=FixedStep;
            Guarded(fixedStep);
        }
        void FixedStep()
        {
            if(!aircraft||!Local(aircraft)||!Complex(aircraft)){if(!idle){RestoreAll();idle=true;}return;}
            if(aircraft.disabled&&allReleased&&pendingOwners.Count==0&&repairRequests.Count==0)return;
            if(BodiesChanged()){Rebuild();return;}
            Refresh(false);
            if(!idle&&!allReleased)VerifyIgnored();
        }
        bool BodiesChanged()
        {
            for(int i=0;i<owners.Count;i++)
            {
                var p=owners[i];
                if(p.a&&p.b)
                {
                    var ba=Body(p.a);var bb=Body(p.b);
                    if((ba&&ba!=p.ra)||(bb&&bb!=p.rb))return true;
                }
            }
            return false;
        }
        void Break(Component part)
        {
            if(!part)return;
            repairRequests.Remove(part);
            if(!broken.Add(part.GetInstanceID()))return;
            Guarded(()=>RefreshAffectedPart(part));
        }
        void JointBreak(Component part)
        {
            if(!part)return;
            var joints=PartJoints(part);
            if(joints!=null&&SecondaryRelease(part,joints))return;
            int id=part.GetInstanceID();
            if(joints!=null&&!broken.Contains(id))
            {
                var set=new HashSet<int>();
                for(int i=0;i<joints.Length;i++)if(joints[i].joint)set.Add(joints[i].joint.GetInstanceID());
                brokenJointIdentities[part]=set;
            }
            Break(part);
        }
        bool SecondaryRelease(Component part,PartJoint[] joints)
        {
            UnitPart parent=null;
            if(part is UnitPart up)TryReadAttach(up,out _,out parent);
            bool released=false,parentHolds=false;
            for(int i=0;i<joints.Length;i++)
            {
                var spec=joints[i];
                var joint=spec.joint;if(!joint)continue;
                if(spec.tensor&&!(joint.breakForce>0f))released=true;
                if(parent&&spec.connectedPart==parent&&joint.breakForce>0f&&joint.breakTorque>0f)parentHolds=true;
            }
            return released&&parentHolds;
        }
        void Repair(Component part)
        {
            Guarded(()=>{
                if(part&&(broken.Contains(part.GetInstanceID())||removed.Contains(part.GetInstanceID())))
                {
                    repairRequests.Add(part);
                    allReleased=false;
                }
                Refresh(true);
            });
        }
        void Remove(Component part)
        {
            if(!part)return;
            repairRequests.Remove(part);
            int id=part.GetInstanceID();
            bool changed=removed.Add(id)|broken.Add(id);
            if(!changed)return;
            Guarded(()=>RefreshAffectedPart(part));
        }
        void OnDisable(){RestoreAll();}
        void OnDestroy()
        {
            if(registeredAircraftId!=0&&byAircraftId.TryGetValue(registeredAircraftId,out var cur)&&cur==this)
                byAircraftId.Remove(registeredAircraftId);
            RestoreAll();contacts.Clear();owners.Clear();colliderSnapshots.Clear();snapshotList.Clear();
            ownersByPart.Clear();childParts.Clear();attachParentCache.Clear();pendingOwners.Clear();
            repairRequests.Clear();brokenJointIdentities.Clear();overlapBounds.Clear();cohortColliderBodies.Clear();
        }

        [HarmonyPatch]
        static class AfterComplex
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(Aircraft),"SetComplexPhysics")??throw new MissingMethodException("Aircraft.SetComplexPhysics");
            static void Postfix(Component __instance)=>Synchronize(__instance);
        }
        [HarmonyPatch]
        static class AfterInitialization
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(Unit),"InitializeUnit")??throw new MissingMethodException("Unit.InitializeUnit");
            static void Postfix(Component __instance)=>Synchronize(__instance);
        }
        [HarmonyPatch]
        static class BeforeSimple
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(Aircraft),"SetSimplePhysics")??throw new MissingMethodException("Aircraft.SetSimplePhysics");
            static void Prefix(Component __instance){var filter=Existing(__instance);if(filter)filter.Guarded(filter.RestoreAll);}
        }
        [HarmonyPatch]
        static class OnNativeJointBreak
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(UnitPart),"OnJointBreak")??throw new MissingMethodException("UnitPart.OnJointBreak");
            static void Prefix(Component __instance)=>Existing(__instance)?.JointBreak(__instance);
        }
        [HarmonyPatch]
        static class OnNativeFragment
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(UnitPart),"SpawnFragments")??throw new MissingMethodException("UnitPart.SpawnFragments");
            static void Prefix(Component __instance)=>Existing(__instance)?.Break(__instance);
        }
        [HarmonyPatch]
        static class OnNativeDetach
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(UnitPart),"Break")??throw new MissingMethodException("UnitPart.Break");
            static void Prefix(Component __instance)=>Existing(__instance)?.Break(__instance);
        }
        [HarmonyPatch]
        static class OnNativeRemoval
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(UnitPart),"RemoveFromUnit")??throw new MissingMethodException("UnitPart.RemoveFromUnit");
            static void Prefix(Component __instance)=>Existing(__instance)?.Remove(__instance);
        }
        [HarmonyPatch]
        static class AfterNativeRepair
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(AeroPart),"Repair")??throw new MissingMethodException("AeroPart.Repair");
            static void Postfix(Component __instance)=>Existing(__instance)?.Repair(__instance);
        }
    }
}
