using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AerialRefuel
{
    /// <summary>Receptacle points: table by definition.jsonKey (ignore case), then a search on the aircraft's own colliders. Never throws.</summary>
    public static class ReceiverCatalog
    {
        public const string NoReceptacle="No refueling receptacle on this aircraft",Rotor="Refueling not possible: rotor blades in the boom path",Searching="Looking for the receptacle, ask again in a moment";
        const int CastsPerTick=16;
        static readonly Dictionary<string,ReceiverSpec> table=new Dictionary<string,ReceiverSpec>(128,StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string,string> owners=new Dictionary<string,string>(64,StringComparer.OrdinalIgnoreCase);   // key -> name of the part under the point
        static readonly List<Job> jobs=new List<Job>(4);
        static bool loaded;

        /// <summary>Adds or replaces one type.</summary>
        public static void Register(ReceiverSpec spec){ if(spec==null||string.IsNullOrEmpty(spec.Key)) return; Load(); table[spec.Key]=spec; owners.Remove(spec.Key); }
        public static int Count { get { Load(); return table.Count; } }

        /// <summary>True with a usable spec. False: spec carries the refusal (Refused, Reason), or is null while the search still runs or there is nothing to look at.</summary>
        public static bool TryGet(Aircraft aircraft,out ReceiverSpec spec)
        {
            spec=null;
            try
            {
                string key=Key(aircraft); if(key==null) return false; Load();
                if(table.TryGetValue(key,out spec)) return !spec.Refused;
                Prepare(aircraft); return table.TryGetValue(key,out spec)&&!spec.Refused;
            }
            catch(Exception e){ AarLog.Once("receiver lookup",e); spec=null; return false; }
        }
        /// <summary>One line for the player when TryGet said no.</summary>
        public static string Refusal(Aircraft aircraft)
        {
            string key=null; try{ key=Key(aircraft); }catch(Exception e){ AarLog.Once("receiver key",e); }
            if(key==null) return NoReceptacle; Load();
            return table.TryGetValue(key,out var s)?string.IsNullOrEmpty(s.Reason)?NoReceptacle:s.Reason:Searching;
        }
        static string Key(Aircraft a){ if(a==null) return null; var d=a.definition; return d==null||string.IsNullOrEmpty(d.jsonKey)?null:d.jsonKey; }

        // ---- table ----
        static void Load()
        {
            if(loaded) return; loaded=true;
            try
            {
                using(var s=typeof(ReceiverCatalog).Assembly.GetManifestResourceStream("AerialRefuel.receivers.json"))
                {
                    if(s==null){ AarLog.Warn("receivers.json is missing"); return; }
                    using(var r=new StreamReader(s)) foreach(var spec in Parse(r.ReadToEnd())) if(!table.ContainsKey(spec.Key)) table[spec.Key]=spec;
                }
            }
            catch(Exception e){ AarLog.Once("receivers.json",e); }
        }
        /// <summary>Rows of receivers.json. A broken row is skipped, the others count.</summary>
        public static List<ReceiverSpec> Parse(string json)
        {
            var list=new List<ReceiverSpec>(96); var rows=JObject.Parse(json)["receivers"] as JArray; if(rows==null) return list;
            foreach(var row in rows) try
            {
                var s=new ReceiverSpec{Key=(string)row["key"],Name=(string)row["name"]}; if(string.IsNullOrEmpty(s.Key)) continue;
                if((bool?)row["refused"]==true){ s.Refused=true; s.Reason=(string)row["reason"]??Rotor; s.RealSystem="none"; list.Add(s); continue; }
                var p=row["point"]; var n=row["normal"]; s.Point=new Vector3((float)p[0],(float)p[1],(float)p[2]);
                if(n!=null){ var v=new Vector3((float)n[0],(float)n[1],(float)n[2]); if(v.magnitude>.1f) s.Normal=v/v.magnitude; }
                s.Part=(string)row["part"]; s.RealSystem=(string)row["real"]??"boom"; s.Confidence=(string)row["confidence"]??"med"; s.MinSpeed=(float?)row["min"]??0f; s.MaxSpeed=(float?)row["max"]??0f;
                list.Add(s);
            }
            catch(Exception e){ AarLog.Warn("receivers.json row skipped: "+e.Message); }
            return list;
        }

        // ---- part under the point ----
        /// <summary>Part that owns the skin at the point: named, else hit from above, else nearest. Found once per type. null = root body.</summary>
        internal static UnitPart Owner(Aircraft a,ReceiverSpec spec)
        {
            string name=spec.Part; if(string.IsNullOrEmpty(name)) owners.TryGetValue(spec.Key??"",out name);
            var part=ReceptaclePoint.FindPart(a,name); if(part!=null||a.partLookup==null) return part;
            var root=new BodyPose(a); var world=root.Position+root.Rotation*spec.Point; var up=root.Rotation*Vector3.up; var ray=new Ray(world+up*1.5f,-up); float best=float.MaxValue;
            foreach(var c in Hull(a)) if(c.Raycast(ray,out var hit,4f)&&Mathf.Abs(hit.distance-1.5f)<best){ var o=c.GetComponentInParent<UnitPart>(); if(o!=null&&!Moving(o)){ best=Mathf.Abs(hit.distance-1.5f); part=o; } }
            if(part==null||best>1.5f)
            {
                float near=float.MaxValue; UnitPart close=null;
                foreach(var c in Hull(a)){ var o=c.GetComponentInParent<UnitPart>(); if(o==null||Moving(o)) continue; float d=c.bounds.SqrDistance(world); if(d<near){ near=d; close=o; } }
                if(close!=null&&(part==null||near<best*best)) part=close;
            }
            if(part!=null&&spec.Key!=null) owners[spec.Key]=part.name;
            return part;
        }
        static bool Moving(UnitPart p)=>p.IsDetached()||p.GetComponent<ControlSurface>()!=null;

        // Own solid colliders. Parts of a simulated aircraft are not children of it, so go through partLookup.
        static readonly Regex skip=new Regex(@"blade|rotor|gear_|_sprung|wheel|strut|pilot|seat|bogie",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static List<Collider> Hull(Aircraft a)
        {
            var list=new List<Collider>(48); var seen=new HashSet<Collider>(); var parts=a.partLookup; if(parts==null) return list;
            for(int i=0;i<parts.Count;i++)
            {
                var p=parts[i]; if(p==null||p.IsDetached()||skip.IsMatch(p.name)) continue;
                foreach(var c in p.GetComponentsInChildren<Collider>(false))
                    if(c!=null&&c.enabled&&!c.isTrigger&&seen.Add(c)&&!skip.IsMatch(c.name)&&c.GetComponentInParent<Weapon>()==null&&c.GetComponentInParent<LandingGear>()==null&&c.GetComponentInParent<Pilot>()==null&&c.GetComponentInParent<SwashRotor>()==null) list.Add(c);
            }
            return list;
        }
        static bool HasRotor(Aircraft a)
        {
            if(a.GetComponentInChildren<RotorShaft>(true)!=null) return true; var l=a.partLookup;
            if(l!=null) for(int i=0;i<l.Count;i++) if(l[i]!=null&&l[i].GetComponentInChildren<RotorShaft>(true)!=null) return true;
            return false;
        }

        // ---- search ----
        /// <summary>Starts the search for an unknown type. Cheap for known ones.</summary>
        internal static void Prepare(Aircraft a)
        {
            string key=Key(a); if(key==null) return; Load(); if(table.ContainsKey(key)) return;
            for(int i=0;i<jobs.Count;i++) if(string.Equals(jobs[i].Key,key,StringComparison.OrdinalIgnoreCase)) return;
            if(HasRotor(a)){ table[key]=new ReceiverSpec{Key=key,Name=a.definition.unitName,Refused=true,Reason=Rotor,RealSystem="none"}; return; }
            if(a.partLookup==null||a.partLookup.Count==0) return;
            jobs.Add(new Job(key,a));
        }
        internal static void Tick()
        {
            if(jobs.Count==0) return; var j=jobs[0]; bool done;
            try{ done=j.Step(CastsPerTick); }catch(Exception e){ AarLog.Once("receptacle search "+j.Key,e); table[j.Key]=new ReceiverSpec{Key=j.Key,Refused=true,Reason=NoReceptacle}; jobs.RemoveAt(0); return; }
            if(!done) return; jobs.RemoveAt(0); if(j.Result!=null) table[j.Key]=j.Result;                                   // null: the aircraft died first, the next one of this type starts again
        }
        internal static void Clear()=>jobs.Clear();

        sealed class Job : IHullProbe
        {
            public readonly string Key; public ReceiverSpec Result; readonly Aircraft a; readonly List<Collider> hull; readonly bool[] glass; readonly SpineSearch search; BodyPose root; float above;
            public Job(string key,Aircraft aircraft)
            {
                Key=key; a=aircraft; hull=Hull(a); glass=new bool[hull.Count]; root=new BodyPose(a); float nose=float.MinValue,tail=float.MaxValue; above=float.MinValue; var inv=Quaternion.Inverse(root.Rotation);
                for(int i=0;i<hull.Count;i++)
                {
                    glass[i]=hull[i].GetComponentInParent<Canopy>()!=null; var b=hull[i].bounds;
                    for(int k=0;k<8;k++){ var q=inv*(b.center+Vector3.Scale(b.extents,new Vector3((k&1)==0?-1f:1f,(k&2)==0?-1f:1f,(k&4)==0?-1f:1f))-root.Position); nose=Mathf.Max(nose,q.z); tail=Mathf.Min(tail,q.z); above=Mathf.Max(above,q.y); }
                }
                float length=a.definition.length>1f?a.definition.length:Mathf.Max(1f,nose-tail); Vector3 eye;
                if(a.cockpitViewPoint!=null) eye=Local(a.cockpitViewPoint); else { var p=FirstPilot(); eye=p!=null?Local(p):new Vector3(0f,above-1f,nose-.3f*length); }
                float rear=eye.z; if(a.pilots!=null) foreach(var p in a.pilots) if(p!=null){ float z=Local(p.transform).z; if(Mathf.Abs(z-eye.z)<6f) rear=Mathf.Min(rear,z); }
                search=new SpineSearch(this,eye.y,rear,Mathf.Min(nose,eye.z+.6f*length),Mathf.Max(tail,eye.z-1.2f*length),length);
            }
            Vector3 Local(Transform t)=>Quaternion.Inverse(a.transform.rotation)*(t.position-a.transform.position);
            Transform FirstPilot(){ if(a.pilots!=null) foreach(var p in a.pilots) if(p!=null) return p.transform; return null; }
            public bool Step(int casts)
            {
                if(a==null||a.disabled) return true;
                root=new BodyPose(a); if(!search.Step(casts)) return false;
                Result=search.Found?new ReceiverSpec{Key=Key,Name=a.definition.unitName,Point=search.Point,Normal=search.Normal,Confidence=search.Weak?"weak":"search"}:new ReceiverSpec{Key=Key,Name=a.definition.unitName,Refused=true,Reason=NoReceptacle};
                AarLog.Info($"receptacle search {Key}: "+(search.Found?$"{search.Point.x:0.00} {search.Point.y:0.00} {search.Point.z:0.00} penalty {search.Penalty:0.0}":"nothing found")); return true;
            }
            public bool Down(float x,float z,out float y,out bool bad)
            {
                y=float.MinValue; bad=false; var ray=new Ray(root.Position+root.Rotation*new Vector3(x,above+1f,z),root.Rotation*Vector3.down); float best=float.MaxValue;
                for(int i=0;i<hull.Count;i++) if(hull[i]!=null&&hull[i].Raycast(ray,out var hit,above+60f)&&hit.distance<best){ best=hit.distance; bad=glass[i]; }
                if(best==float.MaxValue) return false; y=above+1f-best; return true;
            }
            public bool Blocked(Vector3 from,Vector3 direction,float length)
            {
                var ray=new Ray(root.Position+root.Rotation*from,root.Rotation*direction);
                for(int i=0;i<hull.Count;i++) if(hull[i]!=null&&hull[i].Raycast(ray,out _,length)) return true; return false;
            }
        }
    }
}
