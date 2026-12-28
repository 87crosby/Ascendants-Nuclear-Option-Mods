// Owned visual telemetry only. No flight, physics, control, fuel or UI writes.
using System;
using System.Collections.Generic;
#if !MIG31_ANALOG_MATH_ONLY
using System.Linq;
using HarmonyLib;
using UnityEngine;
#endif

namespace MIG31.Runtime
{
    // Pure scalar/geometry code is also compiled verbatim by the private tests.
    public static class AnalogMath
    {
        public struct Point { public double x,y,z;public Point(double x,double y,double z=0){this.x=x;this.y=y;this.z=z;} }
        public struct Telemetry
        {
            public double speed,height,radarHeight,climb,heading,soundSpeed,rpmLeft,rpmRight,thrustLeft,thrustRight,fuel;
        }
        public static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
        public static double Wrap(double value,double extent)=>(value%extent+extent)%extent;
        public static double Signed(double degrees)=>Wrap(degrees+180,360)-180;
        public static double Read(string source,int engine,Telemetry t)
        {
            switch(source)
            {
                case "Mach":return t.soundSpeed>0?t.speed/t.soundSpeed:double.NaN;
                case "RadarHeight":return t.radarHeight/1000;
                case "Speed":return t.speed*3.6;
                case "Height":return t.height/1000;
                case "Climb":return t.climb;
                case "Heading":return t.heading;
                case "RPMMean":return (t.rpmLeft+t.rpmRight)*50;
                case "RPM":return engine==0?t.rpmLeft*100:engine==1?t.rpmRight*100:double.NaN;
                case "Thrust":return (t.thrustLeft+t.thrustRight)/1000;
                case "Fuel":return t.fuel*100;
                default:return double.NaN;
            }
        }
        public static double Needle(double value,double min,double max,double start,double sweep,bool wrap,out bool over)
        {
            over=false;if(!Finite(value)||!Finite(min)||!Finite(max)||max<=min)return double.NaN;
            if(wrap)value=min+Wrap(value-min,max-min);
            else {over=value<min||value>max;value=Math.Max(min,Math.Min(max,value));}
            return start+sweep*(value-min)/(max-min);
        }
        public static double Horizon(double nativePitch,double radius,double window)=>Signed(nativePitch)/window*radius;
        public static double Roll(double nativeRoll)=>-Signed(nativeRoll);
        public static List<Point> Disk(double radius,int sides=64)
        {
            var p=new List<Point>(sides);for(int i=0;i<sides;i++){double a=i*2*Math.PI/sides;p.Add(new Point(radius*Math.Cos(a),radius*Math.Sin(a)));}return p;
        }
        public static List<Point> ClipHalfPlane(IList<Point> p,double nx,double ny,double offset)
        {
            var q=new List<Point>();if(p.Count==0)return q;Point a=p[p.Count-1];double da=a.x*nx+a.y*ny-offset;
            foreach(var b in p)
            {
                double db=b.x*nx+b.y*ny-offset;bool ia=da>=0,ib=db>=0;
                if(ia!=ib){double t=da/(da-db);q.Add(new Point(a.x+(b.x-a.x)*t,a.y+(b.y-a.y)*t,a.z+(b.z-a.z)*t));}
                if(ib)q.Add(b);a=b;da=db;
            }
            return q;
        }
        public static List<Point> ClipDisk(IList<Point> p,double radius)
        {
            var q=new List<Point>(p);double inner=radius*Math.Cos(Math.PI/64);
            bool inside=true;foreach(var v in q)inside&=v.x*v.x+v.y*v.y<=inner*inner;
            if(inside)return q;
            var boundary=Disk(radius);
            for(int i=0;i<boundary.Count&&q.Count>0;i++)
            {
                var a=boundary[i];var b=boundary[(i+1)%boundary.Count];double nx=-(b.y-a.y),ny=b.x-a.x;
                q=ClipHalfPlane(q,nx,ny,nx*a.x+ny*a.y);
            }
            return q;
        }
    }

#if !MIG31_ANALOG_MATH_ONLY
    [HarmonyPatch(typeof(Unit),"InitializeUnit")]
    internal static class AnalogInitialize
    {
        static void Postfix(Unit __instance)
        {
            var a=__instance as Aircraft;
            if(!a||a.definition==null||a.definition.jsonKey!="MIG31BM"||!a.cockpit||!a.gameObject.scene.IsValid())return;
            var root=a.cockpit.transform.Find("MIG31_Analog_V1");
            if(!root||a.cockpit.GetComponent<AnalogInstruments>())return;
            var reader=a.cockpit.gameObject.AddComponent<AnalogInstruments>();
            try{reader.Bind(a,root);}
            catch(Exception e){Plugin.Log.LogError("MiG-31 analog contract did not bind; authored OFF flags retained: "+e);UnityEngine.Object.Destroy(reader);}
        }
    }

    public sealed class AnalogInstruments:MonoBehaviour
    {
        sealed class MovingMesh
        {
            public MeshRenderer renderer;public MeshFilter filter;public Mesh original,mesh;public Vector3[] rest;public int[] triangles;
            public readonly List<Vector3> vertices=new List<Vector3>();public readonly List<int> indices=new List<int>();public readonly List<Vector3> normals=new List<Vector3>();
            public string role;public float depth;
        }
        sealed class Instrument
        {
            public string id,source;public int engine;public float min,max,start,sweep,rest,radius,window;
            public bool wrap;public Transform pivot;public MeshRenderer off,over;public MeshRenderer[] moving;
            public MovingMesh[] clips;public double lastPitch=double.NaN,lastRoll=double.NaN;
        }
        static readonly AnalogMath.Point[] UnitDisk64=BuildUnitDisk64();
        static readonly double CosPiOver64=Math.Cos(Math.PI/64);
        static AnalogMath.Point[] BuildUnitDisk64()
        {
            var pts=new AnalogMath.Point[64];
            for(int i=0;i<64;i++){double a=i*2*Math.PI/64;pts[i]=new AnalogMath.Point(Math.Cos(a),Math.Sin(a));}
            return pts;
        }
        readonly List<Instrument> instruments=new List<Instrument>();
        readonly List<Mesh> ownedMeshes=new List<Mesh>();
        readonly List<MovingMesh> liveBindings=new List<MovingMesh>();
        // Zero-alloc reusable polygon clip buffers for Attitude indicators.
        readonly List<AnalogMath.Point> clipA=new List<AnalogMath.Point>(72);
        readonly List<AnalogMath.Point> clipB=new List<AnalogMath.Point>(72);
        Aircraft aircraft;UnitPart cockpitPart;IEngine[] engines;UnitPart[] engineParts;bool[] engineFailed={false,false};Action[] failureHandlers;
        bool ready,reported;float nextRefresh;

        internal void Bind(Aircraft a,Transform metadata)
        {
            aircraft=a;cockpitPart=a.cockpit;
            var nativeCockpits=a.GetComponentsInChildren<Cockpit>(true).Concat(a.partLookup.SelectMany(p=>p?p.GetComponentsInChildren<Cockpit>(true):Array.Empty<Cockpit>())).Distinct().ToArray();
            Need(nativeCockpits.Length==1,"Native Cockpit must be unique");
            engines=nativeCockpits[0].GetEngineStates().ToArray();
            Need(engines.Length==2&&engines[0]!=null&&engines[1]!=null&&engines[0]!=engines[1],"Two distinct native engine providers");
            Need(engines[0].transform==a.transform&&engines[1].transform.name=="MIG31_Part_engine_R","Authored left/right provider order changed");
            engineParts=new[]{"L","R"}.Select(side=>a.partLookup.Single(p=>p&&p.name=="MIG31_Part_engine_"+side)).ToArray();
            foreach(Transform frame in metadata)
            {
                Need(frame.name.StartsWith("MIG31_Analog_",StringComparison.Ordinal),"Unrecognized analog metadata");
                string id=frame.name.Substring("MIG31_Analog_".Length);var data=frame.Find("Data");Need(data,"Instrument data missing");
                var source=data.Cast<Transform>().Single(t=>t.name.StartsWith("Source_",StringComparison.Ordinal));var range=data.Find("Range");var angles=data.Find("Angles");var wrap=data.Find("Wrap");
                Need(range&&angles&&wrap,"Instrument calibration missing");
                var item=new Instrument{id=id,source=source.name.Substring(7),engine=(int)source.localPosition.x,radius=source.localPosition.y,window=source.localPosition.z,
                    min=range.localPosition.x,max=range.localPosition.y,start=angles.localPosition.x,sweep=angles.localPosition.y,rest=angles.localPosition.z,wrap=wrap.localPosition.x==1};
                Need(item.max>item.min&&item.radius>0,"Invalid calibration dimensions");
                item.pivot=frame.Find(frame.name+(item.source=="Attitude"?"_RollPivot":"_NeedlePivot"));Need(item.pivot,"Moving pivot missing");
                var renderers=frame.GetComponentsInChildren<MeshRenderer>(true);item.off=renderers.Single(r=>r.name==id+"_InvalidFlag");item.over=renderers.Single(r=>r.name==id+"_RangeFlag");
                item.moving=item.pivot.GetComponentsInChildren<MeshRenderer>(true);Need(item.moving.Length>0,"Instrument visual missing");
                if(item.source=="Attitude")
                {
                    Need(item.window==45&&item.moving.Length==11,"ADI contract changed");
                    item.clips=item.moving.Select(r=>
                    {
                        var mf=r.GetComponent<MeshFilter>();Need(mf&&mf.sharedMesh,"ADI mesh missing");
                        Need(r.transform.localPosition.sqrMagnitude<1e-12f&&Quaternion.Angle(r.transform.localRotation,Quaternion.identity)<.001f&&Vector3.Distance(r.transform.localScale,Vector3.one)<1e-6f,"ADI mesh was not baked into its pivot frame");
                        var original=mf.sharedMesh;var mesh=Instantiate(original);mesh.name=original.name+"_Live";mesh.MarkDynamic();mf.sharedMesh=mesh;ownedMeshes.Add(mesh);
                        var v=mesh.vertices;Need(v.Length>0&&v.All(p=>AnalogMath.Finite(p.x)&&AnalogMath.Finite(p.y)&&AnalogMath.Finite(p.z)),"Invalid ADI rest vertices");
                        var binding=new MovingMesh{renderer=r,filter=mf,original=original,mesh=mesh,rest=v,triangles=mesh.triangles,role=r.name.EndsWith("_Sky",StringComparison.Ordinal)?"sky":r.name.EndsWith("_Earth",StringComparison.Ordinal)?"earth":"line",depth=v[0].z};liveBindings.Add(binding);return binding;
                    }).ToArray();
                }
                else Need(item.moving.Length==1&&item.sweep<0&&AnalogMath.Finite(AnalogMath.Needle(item.min,item.min,item.max,item.start,item.sweep,item.wrap,out _)),"Needle calibration invalid");
                instruments.Add(item);
            }
            Need(instruments.Count==18&&instruments.Count(i=>i.source=="Attitude")==2,"Expected 16 needle gauges and two ADIs");
            failureHandlers=new Action[2];for(int i=0;i<2;i++){int index=i;failureHandlers[i]=()=>engineFailed[index]=true;engines[i].OnEngineDisable+=failureHandlers[i];}
            ready=true;Refresh();
        }
        bool CockpitObservable()
        {
            var camMgr=SceneSingleton<CameraStateManager>.i;
            if(!camMgr)return true;
            if(camMgr.followingUnit==aircraft&&camMgr.currentState==camMgr.cockpitState)return true;
            var cam=camMgr.mainCamera;
            if(cam&&cockpitPart&&(cam.transform.position-cockpitPart.transform.position).sqrMagnitude<=225f)return true;
            return false;
        }
        void LateUpdate()
        {
            if(!ready||Time.time<nextRefresh)return;
            // PolishPerf086: skip 20 Hz dynamic mesh rebuilds on distant AI MiG-31s.
            if(!CockpitObservable()){nextRefresh=Time.time+.25f;return;}
            nextRefresh=Time.time+.05f;Refresh();
        }
        bool EngineValid(int i)
        {
            var component=engines[i] as Behaviour;
            return component&&component.enabled&&!engineFailed[i]&&engineParts[i]&&engineParts[i].parentUnit==aircraft&&!engineParts[i].IsDetached()&&engineParts[i].hitPoints>0;
        }
        void Refresh()
        {
            try
            {
                if(!aircraft||!cockpitPart||cockpitPart.parentUnit!=aircraft||cockpitPart.IsDetached()||aircraft.disabled||aircraft.HasEjected()||!aircraft.CockpitRB())
                {for(int i=0;i<instruments.Count;i++)SetState(instruments[i],false,false);return;}
                double height=aircraft.GlobalPosition().y;var rb=aircraft.CockpitRB();bool left=EngineValid(0),right=EngineValid(1);
                var t=new AnalogMath.Telemetry{speed=aircraft.speed,height=height,radarHeight=aircraft.radarAlt,climb=Vector3.Dot(rb.linearVelocity,Vector3.up),heading=aircraft.transform.eulerAngles.y,
                    soundSpeed=LevelInfo.GetSpeedOfSound((float)height),fuel=aircraft.GetFuelLevel(),rpmLeft=left?engines[0].GetRPMRatio():double.NaN,rpmRight=right?engines[1].GetRPMRatio():double.NaN,
                    thrustLeft=left?engines[0].GetThrust():double.NaN,thrustRight=right?engines[1].GetThrust():double.NaN};
                double pitch=aircraft.transform.eulerAngles.x,roll=aircraft.transform.eulerAngles.z;
                for(int i=0;i<instruments.Count;i++)
                {
                    var item=instruments[i];
                    if(!item.pivot)continue;
                    if(item.source=="Attitude")
                    {
                        bool valid=AnalogMath.Finite(pitch)&&AnalogMath.Finite(roll);SetState(item,valid,valid&&Math.Abs(AnalogMath.Signed(pitch))>item.window);
                        if(valid&&(Math.Abs(AnalogMath.Signed(pitch-item.lastPitch))>.005||Math.Abs(AnalogMath.Signed(roll-item.lastRoll))>.005||double.IsNaN(item.lastPitch)))UpdateAttitude(item,pitch,roll);
                    }
                    else
                    {
                        double value=AnalogMath.Read(item.source,item.engine,t);double angle=AnalogMath.Needle(value,item.min,item.max,item.start,item.sweep,item.wrap,out bool over);
                        bool valid=AnalogMath.Finite(angle);SetState(item,valid,over);
                        if(valid)item.pivot.localRotation=Quaternion.Euler(0,0,(float)(angle-item.rest));
                    }
                }
            }
            catch(Exception e)
            {
                for(int i=0;i<instruments.Count;i++)SetState(instruments[i],false,false);
                if(!reported){reported=true;Plugin.Log.LogError("MiG-31 analog telemetry unavailable; OFF flags shown: "+e);}
            }
        }
        static void SetState(Instrument item,bool valid,bool over)
        {
            if(item.off&&item.off.enabled!=!valid)item.off.enabled=!valid;
            bool showOver=valid&&over;
            if(item.over&&item.over.enabled!=showOver)item.over.enabled=showOver;
            for(int i=0;i<item.moving.Length;i++){var r=item.moving[i];if(r&&r.enabled!=valid)r.enabled=valid;}
        }
        static void ClipHalfPlaneInto(List<AnalogMath.Point> src,List<AnalogMath.Point> dst,double nx,double ny,double offset)
        {
            dst.Clear();
            int n=src.Count;
            if(n==0)return;
            var a=src[n-1];
            double da=a.x*nx+a.y*ny-offset;
            for(int i=0;i<n;i++)
            {
                var b=src[i];
                double db=b.x*nx+b.y*ny-offset;
                bool ia=da>=0,ib=db>=0;
                if(ia!=ib){double t=da/(da-db);dst.Add(new AnalogMath.Point(a.x+(b.x-a.x)*t,a.y+(b.y-a.y)*t,a.z+(b.z-a.z)*t));}
                if(ib)dst.Add(b);
                a=b;da=db;
            }
        }
        List<AnalogMath.Point> ClipDiskZeroAlloc(List<AnalogMath.Point> src,double radius)
        {
            double inner=radius*CosPiOver64;
            double innerSq=inner*inner;
            bool inside=true;
            for(int i=0;i<src.Count;i++){var v=src[i];if(v.x*v.x+v.y*v.y>innerSq){inside=false;break;}}
            if(inside)return src;
            var cur=src;var next=ReferenceEquals(src,clipA)?clipB:clipA;
            for(int i=0;i<64&&cur.Count>0;i++)
            {
                var ua=UnitDisk64[i];var ub=UnitDisk64[(i+1)&63];
                double ax=ua.x*radius,ay=ua.y*radius,bx=ub.x*radius,by=ub.y*radius;
                double nx=-(by-ay),ny=bx-ax;
                ClipHalfPlaneInto(cur,next,nx,ny,nx*ax+ny*ay);
                var tmp=cur;cur=next;next=tmp;
            }
            return cur;
        }
        void UpdateAttitude(Instrument item,double pitch,double roll)
        {
            double shift=AnalogMath.Horizon(pitch,item.radius,item.window);
            double rad=item.radius;
            for(int pIdx=0;pIdx<item.clips.Length;pIdx++)
            {
                var part=item.clips[pIdx];
                if(!part.renderer||!part.mesh)continue;
                part.vertices.Clear();part.indices.Clear();part.normals.Clear();
                if(part.role=="sky"||part.role=="earth")
                {
                    clipA.Clear();
                    for(int i=0;i<64;i++)clipA.Add(new AnalogMath.Point(UnitDisk64[i].x*rad,UnitDisk64[i].y*rad));
                    ClipHalfPlaneInto(clipA,clipB,0,part.role=="sky"?1:-1,part.role=="sky"?shift:-shift);
                    Append(part,clipB,true,part.depth);
                }
                else
                {
                    for(int i=0;i<part.triangles.Length;i+=3)
                    {
                        var v0=part.rest[part.triangles[i]];
                        var v1=part.rest[part.triangles[i+1]];
                        var v2=part.rest[part.triangles[i+2]];
                        double y0=v0.y+shift,y1=v1.y+shift,y2=v2.y+shift;
                        if((y0>rad&&y1>rad&&y2>rad)||(y0<-rad&&y1<-rad&&y2<-rad))continue;
                        clipA.Clear();
                        clipA.Add(new AnalogMath.Point(v0.x,y0,v0.z));
                        clipA.Add(new AnalogMath.Point(v1.x,y1,v1.z));
                        clipA.Add(new AnalogMath.Point(v2.x,y2,v2.z));
                        Append(part,ClipDiskZeroAlloc(clipA,rad),false,null);
                    }
                }
                part.mesh.Clear();part.mesh.SetVertices(part.vertices);part.mesh.SetNormals(part.normals);part.mesh.SetTriangles(part.indices,0);part.mesh.RecalculateBounds();
            }
            item.pivot.localRotation=Quaternion.Euler(0,0,(float)AnalogMath.Roll(roll));item.lastPitch=pitch;item.lastRoll=roll;
        }
        static void Append(MovingMesh part,List<AnalogMath.Point> points,bool reverse,float? depth)
        {
            int count=points.Count;
            if(count<3)return;
            int offset=part.vertices.Count;
            for(int i=0;i<count;i++)
            {
                var p=points[i];
                part.vertices.Add(new Vector3((float)p.x,(float)p.y,depth??(float)p.z));
                part.normals.Add(Vector3.back);
            }
            for(int i=1;i<count-1;i++){part.indices.Add(offset);part.indices.Add(offset+(reverse?i+1:i));part.indices.Add(offset+(reverse?i:i+1));}
        }
        void OnDestroy()
        {
            for(int i=0;i<instruments.Count;i++)SetState(instruments[i],false,false);
            if(engines!=null&&failureHandlers!=null)for(int i=0;i<Math.Min(engines.Length,failureHandlers.Length);i++)if(engines[i] is UnityEngine.Object source&&source&&failureHandlers[i]!=null)engines[i].OnEngineDisable-=failureHandlers[i];
            for(int i=0;i<liveBindings.Count;i++){var item=liveBindings[i];if(item.filter&&item.filter.sharedMesh==item.mesh)item.filter.sharedMesh=item.original;}
            for(int i=0;i<ownedMeshes.Count;i++)if(ownedMeshes[i])Destroy(ownedMeshes[i]);
        }
        static void Need(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    }
#endif
}
