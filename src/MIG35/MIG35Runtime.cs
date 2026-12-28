// MiG-35 0.1.5 + runtime 0.1.5. Dynamic instruments, cockpit control
// followers and local MFD selection are separate components. The remaining
// systems are preserved from FlankerPolish115.
// 1. Attached-part contact exclusion (ContactExclusions)
// 2. Vapour emit points re-seated to MIG35_WingMid_X / MIG35_WingAftOuter_X (VaporPoints)
// 3. Ejection clearance for ejected canopy and seat (EjectionClearance)
// 4. Authored lift points (LiftPoints)
// 5. Front compressor fan & spinner rotation (FanRotors)
// 6. Per-part multi-collider damage deduplication (DamageDedup)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.Jobs;
using UnityEngine;

namespace MIG35.Runtime
{
    [BepInPlugin("mig35.runtime","MiG-35 systems","0.2.0")]
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin:BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        Harmony harmony;
        void Awake()
        {
            Log=Logger;
            LiftPoints.Enabled=Config.Bind("Aerodynamics","AuthoredLiftPoints",true,
                "Apply each jointed MiG-35 part's lift at the point its builder authored (0.1.99). "+
                "false restores the 0.1.98 behaviour, where that point was offset a second time from the part's centre of mass "+
                "(about twice the lever arm on the cheeks, stabilators and wing sections; more pitch stability, much higher joint loads per g).").Value;
            FanRotors.Enabled=Config.Bind("Visuals","SpinningIntakeFans",true,
                "Spin the MiG-35 front compressor fan stages and nose spinners inside the intakes proportional to each engine's live RPM (0.1.211).").Value;
            DamageDedup.Enabled=Config.Bind("Survivability","MultiColliderDamageDedup",true,
                "Deduplicate bullet penetration, blast/frag, shockwave, and fuel-fire damage per MiG-35 UnitPart so compound convex hulls take 1x stock-parity damage (0.1.215).").Value;
            MIG35Mfd116.Configure(Config);
            harmony=new Harmony("mig35.runtime");
            Joints035.Install(harmony, "MIG35"); Joints035.Passes(128, "MIG35");
            Fix035.Install(harmony, Logger);
            harmony.PatchAll(typeof(Plugin).Assembly); global::MIG35Loadouts.Menu.Install(harmony,Logger);
            Log.LogInfo("MiG-35 runtime 0.2.0: cockpit instruments and MFD support, authored lift points "+(LiftPoints.Enabled?"on":"off (0.1.98 behaviour)")+", spinning intake fans "+(FanRotors.Enabled?"on":"off")+", multi-collider damage dedup "+(DamageDedup.Enabled?"on":"off")+".");
        }
        void OnDestroy(){MIG35Mfd116.Restore();DamageDedup.Reset();FanRotors.RestoreAll();ContactExclusions.RestoreAll();LiftPoints.RestoreAll();harmony?.UnpatchSelf();}
        internal static bool Owned(Unit unit)=>unit is Aircraft a&&a&&a.definition!=null&&a.definition.jsonKey=="MIG35"&&a.gameObject.scene.IsValid();
    }

    internal sealed class ContactExclusions:MonoBehaviour
    {
        // Runtime106 (plugin 0.1.4, MiG-35 0.1.202 Granular106): jointed pairs are excluded too. With the
        // tensored link network a joint can be zeroed while both parts stay attached through other links;
        // overlapping hulls of such a pair would then start contact impulses. Pairs are still restored when
        // either part detaches, so separated pieces collide normally.
        // Bounds gap below which two hulls of different parts are
        // treated as touching (PhysX default contact offset is 0.01 m; the
        // widest measured MiG-35 gap that produced contacts is under 0.02 m).
        const float Margin=0.1f;
        static readonly List<ContactExclusions> live=new List<ContactExclusions>();
        sealed class Pair{public Collider a,b;public UnitPart pa,pb;}
        Aircraft aircraft;
        readonly List<Pair> pairs=new List<Pair>();
        readonly HashSet<UnitPart> watched=new HashSet<UnitPart>();
        int partPairs;bool logged;readonly HashSet<long> jointedPairs=new HashSet<long>();

        internal static void For(Aircraft aircraft)
        {
            if(!Plugin.Owned(aircraft)||!aircraft.LocalSim)return;
            var c=aircraft.GetComponent<ContactExclusions>()??aircraft.gameObject.AddComponent<ContactExclusions>();
            c.aircraft=aircraft;
            try{c.Apply();}catch(Exception e){Plugin.Log.LogError("MiG-35 contact exclusion pass failed; native contacts kept: "+e);}
        }
        internal static void RestoreAll(){foreach(var c in live.ToArray())if(c)c.Restore(null);}
        void OnEnable(){live.Add(this);}
        void OnDisable(){live.Remove(this);}
        void OnDestroy(){foreach(var p in watched)if(p)p.OnDetach-=Detached;watched.Clear();}

        static bool Jointed(HashSet<long> set,UnitPart a,UnitPart b)
        {
            long x=a.GetInstanceID(),y=b.GetInstanceID();
            return set.Contains(x<y?(x<<32)^(y&0xffffffffL):(y<<32)^(x&0xffffffffL));
        }
        static void AddJoint(HashSet<long> set,UnitPart a,UnitPart b)
        {
            if(!a||!b)return;long x=a.GetInstanceID(),y=b.GetInstanceID();
            set.Add(x<y?(x<<32)^(y&0xffffffffL):(y<<32)^(x&0xffffffffL));
        }

        void Apply()
        {
            var watch=Stopwatch.StartNew();
            // Drop tracked pairs whose colliders are gone; re-assert the rest
            // (a disabled/re-enabled collider loses its ignore state).
            pairs.RemoveAll(p=>!p.a||!p.b);
            foreach(var p in pairs)if(!Physics.GetIgnoreCollision(p.a,p.b))Physics.IgnoreCollision(p.a,p.b,true);
            var parts=aircraft.partLookup.Where(p=>p&&p.parentUnit==aircraft&&!p.IsDetached()).Distinct().ToArray();
            var jointed=new HashSet<long>();
            foreach(var part in parts.OfType<AeroPart>())foreach(var j in part.Joints??Array.Empty<PartJoint>())if(j!=null)AddJoint(jointed,part,j.connectedPart);
            // Wheel colliders stay native (ground contact only); so do colliders of
            // other units carried on the airframe (stores are their own Units).
            var owned=parts.ToDictionary(p=>p,p=>p.GetComponentsInChildren<Collider>(true).Where(c=>c&&c.enabled&&!c.isTrigger&&!(c is WheelCollider)&&c.gameObject.activeInHierarchy&&c.GetComponentInParent<UnitPart>()==p&&!(c.GetComponentInParent<Unit>() is Unit u&&u&&u!=aircraft)).ToArray());
            var known=new HashSet<long>(pairs.Select(p=>Key(p.a,p.b)));
            int added=0;var touchingParts=new HashSet<long>();
            for(int i=0;i<parts.Length;i++)for(int k=i+1;k<parts.Length;k++)
            {
                var pa=parts[i];var pb=parts[k];
                bool isJointed=Jointed(jointed,pa,pb);
                foreach(var ca in owned[pa])
                {
                    var bounds=ca.bounds;bounds.Expand(2f*Margin);
                    foreach(var cb in owned[pb])
                    {
                        if(ca.attachedRigidbody&&ca.attachedRigidbody==cb.attachedRigidbody)continue;
                        if(!bounds.Intersects(cb.bounds))continue;
                        long key=Key(ca,cb);if(known.Contains(key))continue;
                        // Leave pairs someone else already ignores alone.
                        if(Physics.GetIgnoreCollision(ca,cb))continue;
                        Physics.IgnoreCollision(ca,cb,true);known.Add(key);
                        pairs.Add(new Pair{a=ca,b=cb,pa=pa,pb=pb});added++;
                        touchingParts.Add(((long)pa.GetInstanceID()<<32)^(pb.GetInstanceID()&0xffffffffL));
                        if(isJointed)jointedPairs.Add(((long)pa.GetInstanceID()<<32)^(pb.GetInstanceID()&0xffffffffL));
                        Watch(pa);Watch(pb);
                    }
                }
            }
            partPairs=Math.Max(partPairs,touchingParts.Count);
            if(!logged||added>0)
            {
                logged=true;
                var names=pairs.Select(p=>p.pa.name+"/"+p.pb.name).Distinct().OrderBy(s=>s).ToArray();
                Plugin.Log.LogInfo("MiG-35 attached contact exclusions: "+pairs.Count+" collider pairs across "+names.Length+" part pairs ("+jointedPairs.Count+" of them jointed; "+parts.Length+" parts, "+parts.OfType<AeroPart>().Sum(p=>(p.Joints??Array.Empty<PartJoint>()).Length)+" links; "+watch.ElapsedMilliseconds+" ms): "+string.Join(", ",names));
            }
        }
        static long Key(Collider a,Collider b)
        {
            long x=a.GetInstanceID(),y=b.GetInstanceID();
            return x<y?(x<<32)^(y&0xffffffffL):(y<<32)^(x&0xffffffffL);
        }
        void Watch(UnitPart p){if(p&&watched.Add(p))p.OnDetach+=Detached;}
        // 0.35: one event for a part that breaks and for the parts that go with it. As before, only the broken part itself is released.
        void Detached(UnitPart part){if(!Game035.Broke(part))return;try{Restore(part);}catch(Exception e){Plugin.Log.LogError("MiG-35 contact release failed: "+e);}}
        void Restore(UnitPart part)
        {
            int restored=0;
            for(int i=pairs.Count-1;i>=0;i--)
            {
                var p=pairs[i];
                if(part&&p.pa!=part&&p.pb!=part)continue;
                if(p.a&&p.b){Physics.IgnoreCollision(p.a,p.b,false);restored++;}
                pairs.RemoveAt(i);
            }
            if(part&&restored>0)Plugin.Log.LogInfo("MiG-35 contact exclusions released for detached "+part.name+": "+restored+" collider pairs.");
        }
    }

    internal sealed class EjectionClearance:MonoBehaviour
    {
        Aircraft aircraft;Canopy[] canopies;readonly HashSet<Canopy> cleared=new HashSet<Canopy>();float until;
        internal static void Arm(Aircraft aircraft)
        {
            if(!Plugin.Owned(aircraft))return;
            var c=aircraft.GetComponent<EjectionClearance>()??aircraft.gameObject.AddComponent<EjectionClearance>();
            c.aircraft=aircraft;c.until=Time.time+5f;c.enabled=true;
            c.canopies=Roots(aircraft).SelectMany(r=>r.GetComponentsInChildren<Canopy>(true)).Distinct().ToArray();
        }
        static IEnumerable<Transform> Roots(Aircraft a)=>new[]{a.transform}.Concat((a.partLookup??new List<UnitPart>()).Where(p=>p&&p.parentUnit==a).Select(p=>p.transform)).Distinct();
        internal static Collider[] Airframe(Aircraft a,ICollection<Collider> except)=>Roots(a).SelectMany(r=>r.GetComponentsInChildren<Collider>(true)).Distinct()
            .Where(c=>c&&!(c is WheelCollider)&&!except.Contains(c)&&!(c.GetComponentInParent<Unit>() is Unit u&&u&&u!=a)).ToArray();
        internal static int Ignore(Collider[] mine,Collider[] airframe)
        {
            int n=0;
            foreach(var m in mine)if(m&&m.enabled&&m.gameObject.activeInHierarchy)foreach(var c in airframe)if(c&&c.enabled&&c.gameObject.activeInHierarchy&&!Physics.GetIgnoreCollision(m,c)){Physics.IgnoreCollision(m,c,true);n++;}
            return n;
        }
        void FixedUpdate()
        {
            if(!aircraft||Time.time>until){enabled=false;return;}
            foreach(var canopy in canopies??new Canopy[0])
            {
                if(!canopy||cleared.Contains(canopy)||!canopy.ejectionCollider||!canopy.ejectionCollider.enabled)continue;
                cleared.Add(canopy);
                try
                {
                    var mine=new HashSet<Collider>(canopy.ejectionTransform?canopy.ejectionTransform.GetComponentsInChildren<Collider>(true):new Collider[0]){canopy.ejectionCollider};
                    int n=Ignore(mine.ToArray(),Airframe(aircraft,mine));
                    Plugin.Log.LogInfo("MiG-35 ejected canopy clears its airframe: "+n+" collider pairs ignored.");
                }
                catch(Exception e){Plugin.Log.LogError("MiG-35 canopy clearance failed; native collisions kept: "+e);}
            }
        }
    }

    [HarmonyPatch(typeof(Aircraft),"StartEjectionSequence")]
    internal static class ArmEjectionClearance
    {
        static void Prefix(Aircraft __instance){try{EjectionClearance.Arm(__instance);}catch(Exception e){Plugin.Log.LogError("MiG-35 ejection clearance not armed: "+e);}}
    }

    [HarmonyPatch(typeof(PilotDismounted),"SetCollidable")]
    internal static class SeatClearance
    {
        static readonly System.Reflection.FieldInfo seatField=AccessTools.Field(typeof(PilotDismounted),"ejectionSeat"),detachedField=AccessTools.Field(typeof(PilotDismounted),"seatDetachedLocal");
        static void Postfix(PilotDismounted __instance,bool enabled)
        {
            try
            {
                if(!enabled||!__instance||detachedField?.GetValue(__instance) is bool detached&&detached)return;
                if(!UnitRegistry.TryGetUnit<Aircraft>((PersistentID?)__instance.parentUnit,out var aircraft)||!Plugin.Owned(aircraft))return;
                var mine=new HashSet<Collider>(__instance.GetComponentsInChildren<Collider>(true));
                if(seatField?.GetValue(__instance) is Component seat&&seat)foreach(var c in seat.GetComponentsInChildren<Collider>(true))mine.Add(c);
                int n=EjectionClearance.Ignore(mine.ToArray(),EjectionClearance.Airframe(aircraft,mine));
                Plugin.Log.LogInfo("MiG-35 ejection seat clears its airframe: "+n+" collider pairs ignored.");
            }
            catch(Exception e){Plugin.Log.LogError("MiG-35 seat clearance failed; native collisions kept: "+e);}
        }
    }

    internal static class VaporPoints
    {
        sealed class Point{public string name,parent,preferred;public Vector3 local,rootPoint;}
        static readonly Point[] Points={
            new Point{name="wingtipvortex_L",parent="MIG35_WingAftOuter_L",local=new Vector3(-1.135f,-.032f,-1.033f)},
            new Point{name="wingtipvortex_R",parent="MIG35_WingAftOuter_R",local=new Vector3(1.135f,-.032f,-1.033f)},
            new Point{name="wingVapor_L",parent="wing1a_L",preferred="MIG35_WingMid_L",local=new Vector3(-1.10f,0.50f,0.50f),rootPoint=new Vector3(-2.53f,.366f,.02f)},
            new Point{name="wingVapor_R",parent="wing1a_R",preferred="MIG35_WingMid_R",local=new Vector3(1.10f,0.50f,0.50f),rootPoint=new Vector3(2.53f,.366f,.02f)},
        };
        static readonly HashSet<int> reported=new HashSet<int>();
        internal static void Apply(Aircraft aircraft)
        {
            if(!Plugin.Owned(aircraft))return;
            try
            {
                var roots=new[]{aircraft.transform}.Concat((aircraft.partLookup??new List<UnitPart>()).Where(p=>p).Select(p=>p.transform)).Distinct().ToArray();
                var all=roots.SelectMany(r=>r.GetComponentsInChildren<Transform>(true)).Distinct().ToArray();
                int moved=0;var missing=new List<string>();
                foreach(var point in Points)
                {
                    var t=all.Where(x=>x.name==point.name).ToArray();
                    string parentName=point.parent;Vector3 local=point.local;
                    if(point.preferred!=null)
                    {
                        var preferred=all.Where(x=>x.name==point.preferred&&x.GetComponent<AeroPart>() is AeroPart ap&&ap.parentUnit==aircraft).ToArray();
                        if(preferred.Length==1)
                        {
                            parentName=point.preferred;
                            if(t.Length==1&&t[0].parent==preferred[0])continue;
                            local=preferred[0].InverseTransformPoint(aircraft.transform.TransformPoint(point.rootPoint));
                        }
                    }
                    var parent=all.Where(x=>x.name==parentName).ToArray();
                    if(t.Length!=1||parent.Length!=1){missing.Add(point.name+"("+t.Length+")->"+parentName+"("+parent.Length+")");continue;}
                    if(t[0].parent==parent[0]&&(t[0].localPosition-local).sqrMagnitude<1e-6f)continue;
                    t[0].SetParent(parent[0],false);t[0].localPosition=local;t[0].localRotation=Quaternion.identity;moved++;
                }
                if(missing.Count>0)Plugin.Log.LogWarning("MiG-35 vapour points left native (transforms not found once): "+string.Join(", ",missing));
                if(moved>0&&reported.Add(aircraft.GetInstanceID()))Plugin.Log.LogInfo("MiG-35 vapour points re-seated: "+moved+" of "+Points.Length+" (wingtip vortices at the outboard trailing tip corners).");
            }
            catch(Exception e){Plugin.Log.LogError("MiG-35 vapour point setup failed; native points kept: "+e);}
        }
    }

    internal sealed class LiftPoints
    {
        internal static bool Enabled=true;
        static readonly AccessTools.FieldRef<AeroPart,PtrAllocation<AeroPartFields>> JobFields=AccessTools.FieldRefAccess<AeroPart,PtrAllocation<AeroPartFields>>("JobFields");
        sealed class Entry{public AeroPart part;public Vector3 authored;}
        static readonly List<LiftPoints> live=new List<LiftPoints>();
        static bool failed;static long ticks;static int steps;static bool perfLogged;
        Aircraft aircraft;Entry[] entries;bool reported;

        internal static void Complex(Aircraft aircraft)
        {
            if(!Enabled||failed||!Plugin.Owned(aircraft)||!aircraft.LocalSim)return;
            try
            {
                var record=live.FirstOrDefault(l=>l.aircraft==aircraft);
                if(record==null){record=new LiftPoints{aircraft=aircraft};live.Add(record);}
                record.entries=aircraft.partLookup.OfType<AeroPart>().Where(p=>p&&p.parentUnit==aircraft&&p.Joints!=null&&p.Joints.Length>0&&p.LiftNormal&&p.CenterOfLift!=Vector3.zero)
                    .Distinct().Select(p=>new Entry{part=p,authored=p.CenterOfLift}).ToArray();
                record.reported=false;
            }
            catch(Exception e){Plugin.Log.LogError("MiG-35 lift points not set up; native lift points kept: "+e);}
        }
        internal static void Simple(Aircraft aircraft)
        {
            for(int i=live.Count-1;i>=0;i--)if(live[i].aircraft==aircraft||!live[i].aircraft){live[i].Restore();live.RemoveAt(i);}
        }
        internal static void RestoreAll(){foreach(var l in live)l.Restore();live.Clear();}
        void Restore()
        {
            foreach(var e in entries??new Entry[0])
            {
                if(!e.part)continue;
                ref var fields=ref JobFields(e.part);
                if(fields.IsCreated)fields.Ref().centerOfLift=e.authored;
            }
        }

        internal static void Step()
        {
            if(live.Count==0||failed)return;
            long start=Stopwatch.GetTimestamp();
            try
            {
                for(int i=live.Count-1;i>=0;i--)
                {
                    var l=live[i];
                    if(!l.aircraft||l.aircraft.simplePhysics){l.Restore();live.RemoveAt(i);continue;}
                    l.Update();
                }
            }
            catch(Exception e)
            {
                failed=true;Plugin.Log.LogError("MiG-35 lift point update failed; native lift points restored: "+e);
                try{RestoreAll();}catch{}
                return;
            }
            ticks+=Stopwatch.GetTimestamp()-start;
            if(!perfLogged&&++steps==3000)
            {
                perfLogged=true;
                Plugin.Log.LogInfo("MiG-35 lift points: "+(ticks*1e6/Stopwatch.Frequency/steps).ToString("0.0")+" us per physics step (mean of 3000 steps).");
            }
        }

        void Update()
        {
            List<string> report=reported?null:new List<string>();
            foreach(var e in entries)
            {
                var part=e.part;if(!part)continue;
                var rb=part.rb;var frame=part.LiftNormal;
                if(!rb||!frame||rb==aircraft.rb)continue;
                ref var fields=ref JobFields(part);
                if(!fields.IsCreated)continue;
                var body=rb.transform;
                Vector3 com=frame.InverseTransformPoint(body.TransformPoint(rb.centerOfMass));
                Vector3 arm=e.authored-com;
                fields.Ref().centerOfLift=arm;
                if(report!=null)
                {
                    Vector3 comLocal=rb.centerOfMass;
                    Vector3 native=comLocal+body.InverseTransformDirection(frame.TransformDirection(e.authored));
                    Vector3 authored=body.InverseTransformPoint(frame.TransformPoint(e.authored));
                    report.Add(part.name+" "+native.magnitude.ToString("0.00")+"->"+authored.magnitude.ToString("0.00")+" m");
                }
            }
            if(report!=null)
            {
                reported=true;
                Plugin.Log.LogInfo("MiG-35 lift points at the authored point for "+report.Count+" jointed parts (lift lever from joint anchor, native -> authored): "+string.Join(", ",report));
            }
        }
    }

    // 5. Front Compressor Fan & Nose Spinner Rotation (FanSpin111, 0.1.211).
    //    Spins tail/MIG35_FanRotor_L and MIG35_Engine_R/MIG35_FanRotor_R coaxially around their
    //    local +Z engine shaft axes proportional to each engine's live Turbojet RPM.
    //    Visual-only LateUpdate with zero per-frame allocations; angular speed is capped at
    //    415 deg/s (6.92 deg/frame at 60 FPS < 7.5 deg Nyquist for 24 blades) so both the
    //    wide-chord titanium blades and white nose spinner spiral always sweep cleanly forward.
    internal sealed class FanRotors:MonoBehaviour
    {
        internal static bool Enabled=true;
        static readonly List<FanRotors> live=new List<FanRotors>();
        static readonly HashSet<int> loggedAircraft=new HashSet<int>();
        sealed class Rotor
        {
            public Transform tr;
            public Quaternion baseLocalRot;
            public UnitPart ownerPart;
            public Turbojet jet;
            public float angleDeg;
            public float degPerSec;
            public bool isRight;
        }
        Aircraft aircraft;
        Rotor[] rotors;

        internal static void For(Aircraft aircraft)
        {
            if(!Enabled||!Plugin.Owned(aircraft))return;
            var c=aircraft.GetComponent<FanRotors>()??aircraft.gameObject.AddComponent<FanRotors>();
            c.aircraft=aircraft;
            try{c.Bind();}catch(Exception e){Plugin.Log.LogError("MiG-35 intake fan rotor binding failed: "+e);}
        }
        internal static void RestoreAll(){foreach(var f in live.ToArray())if(f)f.Restore();}
        void OnEnable(){live.Add(this);}
        void OnDisable(){live.Remove(this);}
        void Restore()
        {
            if(rotors==null)return;
            foreach(var r in rotors)if(r!=null&&r.tr)r.tr.localRotation=r.baseLocalRot;
        }

        void Bind()
        {
            var roots=new[]{aircraft.transform}.Concat((aircraft.partLookup??new List<UnitPart>()).Where(p=>p&&p.parentUnit==aircraft).Select(p=>p.transform)).Distinct().ToArray();
            var allT=roots.SelectMany(r=>r.GetComponentsInChildren<Transform>(true)).Distinct().ToArray();
            var jets=roots.SelectMany(r=>r.GetComponentsInChildren<Turbojet>(true)).Distinct().ToArray();

            Transform rotorL=allT.FirstOrDefault(t=>t.name=="MIG35_FanRotor_L");
            Transform rotorR=allT.FirstOrDefault(t=>t.name=="MIG35_FanRotor_R");
            if(!rotorL&&!rotorR){rotors=null;return;}

            // Pair RIGHT Turbojet (on MIG35_Engine_R) with rotorR and LEFT Turbojet (on MIG35_Aircraft / tail) with rotorL.
            Turbojet jetR=jets.FirstOrDefault(j=>j&&j.gameObject.name=="MIG35_Engine_R");
            Turbojet jetL=jets.FirstOrDefault(j=>j&&j!=jetR);
            if(!jetR&&jets.Length>0)jetR=jets[jets.Length-1];
            if(!jetL&&jets.Length>0)jetL=jets[0];

            var list=new List<Rotor>(2);
            AddOrKeep(list,rotorL,jetL,false);
            AddOrKeep(list,rotorR,jetR,true);
            rotors=list.ToArray();

            if(rotors.Length>0&&loggedAircraft.Add(aircraft.GetInstanceID()))
            {
                Plugin.Log.LogInfo("MiG-35 spinning intake fans bound: "+rotors.Length+" rotor(s), "+jets.Length+" Turbojet(s) ("+
                    string.Join(", ",rotors.Select(r=>r.tr.name+"<-"+(r.jet?r.jet.gameObject.name:"none")))+").");
            }
        }

        void AddOrKeep(List<Rotor> list,Transform tr,Turbojet jet,bool isRight)
        {
            if(!tr)return;
            Rotor existing=rotors!=null?rotors.FirstOrDefault(r=>r!=null&&r.tr==tr):null;
            if(existing!=null)
            {
                existing.jet=jet;
                existing.ownerPart=tr.GetComponentInParent<UnitPart>();
                list.Add(existing);
                return;
            }
            list.Add(new Rotor
            {
                tr=tr,
                baseLocalRot=tr.localRotation,
                ownerPart=tr.GetComponentInParent<UnitPart>(),
                jet=jet,
                angleDeg=isRight?23f:0f, // slight natural L/R phase offset so twin fans don't look robotically phase-locked!
                degPerSec=0f,
                isRight=isRight
            });
        }

        void LateUpdate()
        {
            if(!Enabled||rotors==null||rotors.Length==0||!aircraft)return;
            float dt=Time.deltaTime;
            if(dt<=0f||dt>0.25f)return;
            for(int i=0;i<rotors.Length;i++)
            {
                var r=rotors[i];
                if(r==null||!r.tr)continue;
                float ratio=0f;
                bool detached=r.ownerPart&&r.ownerPart.IsDetached();
                if(!detached&&r.jet)
                {
                    ratio=Mathf.Clamp01(r.jet.GetRPMRatio());
                    float maxRpm=r.jet.GetMaxRPM();
                    if(maxRpm>1f)ratio=Mathf.Max(ratio,Mathf.Clamp01(r.jet.GetRPM()/maxRpm));
                    // Graceful remote-client visual fallback only if engine telemetry isn't simulated locally
                    if(ratio<=0.001f&&!aircraft.LocalSim&&!aircraft.disabled)
                    {
                        float tr=Mathf.Clamp01(r.jet.GetThrustRatio());
                        if(tr>0.01f)ratio=Mathf.Lerp(0.33f,1.0f,tr);
                        else if(aircraft.speed>15f)ratio=Mathf.Lerp(0.35f,0.90f,Mathf.Clamp01(aircraft.speed/240f));
                    }
                }
                float targetSpeed=ratio<=0.005f?0f:Mathf.Lerp(45f,415f,Mathf.Pow(ratio,0.65f));
                float accel=targetSpeed<r.degPerSec?140f:320f;
                r.degPerSec=Mathf.MoveTowards(r.degPerSec,targetSpeed,accel*dt);
                if(r.degPerSec>0.01f)
                {
                    r.angleDeg=(r.angleDeg+r.degPerSec*dt)%360f;
                    r.tr.localRotation=r.baseLocalRot*Quaternion.AngleAxis(r.angleDeg,Vector3.forward);
                }
            }
        }
    }

    internal static class DamageDedup
    {
        internal static bool Enabled = true;
        static int penetrateDepth;
        static int blastDepth;
        static int fireFrame = -1;
        static readonly HashSet<int> penetrateParts = new HashSet<int>();
        static readonly HashSet<int> blastDamageParts = new HashSet<int>();
        static readonly HashSet<int> blastShockParts = new HashSet<int>();
        static readonly HashSet<int> fireParts = new HashSet<int>();

        internal static void Reset()
        {
            penetrateDepth = 0;
            blastDepth = 0;
            fireFrame = -1;
            penetrateParts.Clear();
            blastDamageParts.Clear();
            blastShockParts.Clear();
            fireParts.Clear();
        }

        internal static void EnterPenetrate()
        {
            if (penetrateDepth++ == 0) penetrateParts.Clear();
        }

        internal static void ExitPenetrate()
        {
            if (--penetrateDepth <= 0) { penetrateDepth = 0; penetrateParts.Clear(); }
        }

        internal static void EnterBlast()
        {
            if (blastDepth++ == 0) { blastDamageParts.Clear(); blastShockParts.Clear(); }
        }

        internal static void ExitBlast()
        {
            if (--blastDepth <= 0) { blastDepth = 0; blastDamageParts.Clear(); blastShockParts.Clear(); }
        }

        internal static bool AllowTakeDamage(UnitPart part, float pierceDamage, float blastDamage, float fireDamage, float impactDamage)
        {
            if (!Enabled || part == null || !Plugin.Owned(part.parentUnit)) return true;
            if (blastDepth > 0 && blastDamage > 0f && pierceDamage == 0f)
                return blastDamageParts.Add(part.GetInstanceID());
            if (penetrateDepth > 0 && pierceDamage > 0f)
                return penetrateParts.Add(part.GetInstanceID());
            if (fireDamage > 0f && pierceDamage == 0f && blastDamage == 0f && impactDamage == 0f)
            {
                int f = Time.frameCount;
                if (f != fireFrame) { fireFrame = f; fireParts.Clear(); }
                return fireParts.Add(part.GetInstanceID());
            }
            return true;
        }

        internal static bool AllowTakeShockwave(UnitPart part)
        {
            if (!Enabled || blastDepth <= 0 || part == null || !Plugin.Owned(part.parentUnit)) return true;
            return blastShockParts.Add(part.GetInstanceID());
        }
    }

    [HarmonyPatch(typeof(DamageEffects), "ArmorPenetrate")]
    internal static class AroundArmorPenetrate
    {
        static void Prefix() { DamageDedup.EnterPenetrate(); }
        static void Finalizer() { DamageDedup.ExitPenetrate(); }
    }

    [HarmonyPatch(typeof(DamageEffects), "BlastFrag")]
    internal static class AroundBlastFrag
    {
        static void Prefix() { DamageDedup.EnterBlast(); }
        static void Finalizer() { DamageDedup.ExitBlast(); }
    }

    [HarmonyPatch(typeof(UnitPart), "TakeDamage")]
    internal static class GuardUnitPartTakeDamage
    {
        static bool Prefix(UnitPart __instance, float pierceDamage, float blastDamage, float fireDamage, float impactDamage)
        {
            return DamageDedup.AllowTakeDamage(__instance, pierceDamage, blastDamage, fireDamage, impactDamage);
        }
    }

    [HarmonyPatch(typeof(UnitPart), "TakeShockwave")]
    internal static class GuardUnitPartTakeShockwave
    {
        static bool Prefix(UnitPart __instance) { return DamageDedup.AllowTakeShockwave(__instance); }
    }

    [HarmonyPatch(typeof(AeroPart), "TakeShockwave")]
    internal static class GuardAeroPartTakeShockwave
    {
        static bool Prefix(AeroPart __instance) { return DamageDedup.AllowTakeShockwave(__instance); }
    }

    [HarmonyPatch(typeof(AeroJobSettings),"SetArgs_Update")]
    internal static class AfterAeroJobArgs
    {
        static void Postfix(){LiftPoints.Step();}
    }
    [HarmonyPatch(typeof(Aircraft),"SetSimplePhysics")]
    internal static class AfterSimplePhysics
    {
        static void Postfix(Aircraft __instance){try{LiftPoints.Simple(__instance);}catch(Exception e){Plugin.Log.LogError("MiG-35 lift point release failed: "+e);}}
    }

    [HarmonyPatch(typeof(Unit),"InitializeUnit")]
    internal static class AfterInitializeUnit
    {
        static void Postfix(Unit __instance){if(__instance is Aircraft a){VaporPoints.Apply(a);
            FanRotors.For(a);
            if (!Plugin.Owned(a)) return;
            // Keep a display failure local to its own instrument group.
            try { MIG35Controls116.Bind(a); } catch (Exception e) { Plugin.Log.LogError(e); }
            try { MIG35Instruments116.Bind(a); } catch (Exception e) { Plugin.Log.LogError(e); }
            try { MIG35Mfd116.Bind(a); } catch (Exception e) { Plugin.Log.LogError(e); }
            }}
    }
    [HarmonyPatch(typeof(Aircraft),"SetComplexPhysics")]
    internal static class AroundComplexPhysics
    {
        static void Prefix(Aircraft __instance){VaporPoints.Apply(__instance);}
        static void Postfix(Aircraft __instance){ContactExclusions.For(__instance);LiftPoints.Complex(__instance);FanRotors.For(__instance);}
    }
    [HarmonyPatch(typeof(AeroPart),"Repair")]
    internal static class AfterRepair
    {
        static void Postfix(AeroPart __instance)
        {
            var aircraft=__instance?__instance.parentUnit as Aircraft:null;
            if(aircraft&&aircraft.GetComponent<ContactExclusions>()&&!aircraft.simplePhysics)ContactExclusions.For(aircraft);
            if(aircraft)FanRotors.For(aircraft);
        }
    }
}

