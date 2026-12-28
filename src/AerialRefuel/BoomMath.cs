using UnityEngine;

// Boom geometry. Pure: struct maths only, no native call, runs in console tests.
// Order of the two hinges: azimuth turns about the root's up axis, elevation about the turned lateral axis.
namespace AerialRefuel
{
    public struct BoomPose
    {
        public float Elevation,Azimuth,Extension;
        public BoomPose(float elevation,float azimuth,float extension){ Elevation=elevation; Azimuth=azimuth; Extension=extension; }
        public static BoomPose Lerp(in BoomPose a,in BoomPose b,float t)=>new BoomPose(a.Elevation+(b.Elevation-a.Elevation)*t,a.Azimuth+(b.Azimuth-a.Azimuth)*t,a.Extension+(b.Extension-a.Extension)*t);
        public override string ToString()=>$"el {Elevation:0.00} az {Azimuth:0.00} ext {Extension:0.00}";
    }

    /// <summary>Limits of a boom pose.</summary>
    public struct BoomBox { public float MinElevation,MaxElevation,MaxAzimuth,MinExtension,MaxExtension; }

    public static class BoomMath
    {
        const float Deg=57.29578f,Rad=.01745329252f;
        // Capture box about the nominal pose at BoxScale 1 (L40).
        public const float BoxElevation=8f,BoxAzimuth=12f,BoxForward=1.4f,BoxAft=2.2f,MinBoxScale=.6f,MaxBoxScale=1.4f;

        /// <summary>Unit vector from the hinge to the tip, root frame.</summary>
        public static Vector3 Direction(float elevation,float azimuth)
        {
            double e=elevation*(System.Math.PI/180),a=azimuth*(System.Math.PI/180),c=System.Math.Cos(e);
            return new Vector3((float)(c*System.Math.Sin(a)),(float)-System.Math.Sin(e),(float)(-c*System.Math.Cos(a)));
        }
        /// <summary>Nozzle tip, root frame.</summary>
        public static Vector3 Tip(TankerSpec s,in BoomPose p)=>s.Pivot+Direction(p.Elevation,p.Azimuth)*(s.Retracted+p.Extension);
        /// <summary>Pose that puts the tip on a point of the root frame. Not limited: check with Inside. Extension is negative when the point is nearer than the retracted boom.</summary>
        public static BoomPose Solve(TankerSpec s,Vector3 point)
        {
            double x=point.x-s.Pivot.x,y=point.y-s.Pivot.y,z=point.z-s.Pivot.z,flat=System.Math.Sqrt(x*x+z*z),r=System.Math.Sqrt(flat*flat+y*y);
            if(!(r>1e-4)) return new BoomPose(s.TrailElevation,0f,-s.Retracted);
            return new BoomPose((float)(System.Math.Atan2(-y,flat)*180/System.Math.PI),flat<1e-6?0f:(float)(System.Math.Atan2(x,-z)*180/System.Math.PI),(float)(r-s.Retracted));
        }
        /// <summary>Tip in the trail pose = contact point the receiver is asked to hold.</summary>
        public static Vector3 Nominal(TankerSpec s)=>Tip(s,Trail(s));
        public static BoomPose Trail(TankerSpec s)=>new BoomPose(s.TrailElevation,0f,s.TrailExtension);
        public static BoomPose Stow(TankerSpec s)=>new BoomPose(s.StowElevation,0f,0f);
        /// <summary>Disconnect limits.</summary>
        public static BoomBox Hard(TankerSpec s)=>new BoomBox{MinElevation=s.MinElevation,MaxElevation=s.MaxElevation,MaxAzimuth=s.MaxAzimuth,MinExtension=s.MinExtension,MaxExtension=Mathf.Min(s.MaxExtension,s.Travel)};
        /// <summary>Box in which the boom latches on, scaled by the config and clipped by the hard limits.</summary>
        public static BoomBox Capture(TankerSpec s,float boxScale)
        {
            float k=float.IsNaN(boxScale)?1f:Mathf.Clamp(boxScale,MinBoxScale,MaxBoxScale); var h=Hard(s);
            return new BoomBox{MinElevation=Mathf.Max(h.MinElevation,s.TrailElevation-BoxElevation*k),MaxElevation=Mathf.Min(h.MaxElevation,s.TrailElevation+BoxElevation*k),
                MaxAzimuth=Mathf.Min(h.MaxAzimuth,BoxAzimuth*k),MinExtension=Mathf.Max(h.MinExtension,s.TrailExtension-BoxForward*k),MaxExtension=Mathf.Min(h.MaxExtension,s.TrailExtension+BoxAft*k)};
        }
        public static bool Inside(in BoomBox b,in BoomPose p)=>p.Elevation>=b.MinElevation&&p.Elevation<=b.MaxElevation&&p.Azimuth>=-b.MaxAzimuth&&p.Azimuth<=b.MaxAzimuth&&p.Extension>=b.MinExtension&&p.Extension<=b.MaxExtension;
        /// <summary>Elevation up to which the boom may only stand in the middle: the H-tail passes the hump and the tail cone there.</summary>
        public const float AzimuthFrom=4f;
        /// <summary>Largest azimuth to either side at an elevation: 0 up to AzimuthFrom, then opening smoothly to the full angle at the upper working limit.</summary>
        public static float AzimuthLimit(TankerSpec s,float elevation)
        {
            float t=Mathf.Clamp01((elevation-AzimuthFrom)/Mathf.Max(.001f,s.MinElevation-AzimuthFrom));
            return s.MaxAzimuth*t*t*(3f-2f*t);
        }
        /// <summary>The other way round: smallest elevation at which the boom may stand at this azimuth.</summary>
        public static float ElevationFor(TankerSpec s,float azimuth)
        {
            double y=System.Math.Min(1.0,System.Math.Abs(azimuth)/System.Math.Max(.001,s.MaxAzimuth)),t=.5-System.Math.Sin(System.Math.Asin(1-2*y)/3);
            return AzimuthFrom+(float)t*Mathf.Max(0f,s.MinElevation-AzimuthFrom);
        }
        /// <summary>One rate-limited step of all three axes.</summary>
        public static BoomPose Slew(in BoomPose from,in BoomPose to,float degPerSecond,float metresPerSecond,float dt)
            =>new BoomPose(Mathf.MoveTowards(from.Elevation,to.Elevation,degPerSecond*dt),Mathf.MoveTowards(from.Azimuth,to.Azimuth,degPerSecond*dt),Mathf.MoveTowards(from.Extension,to.Extension,metresPerSecond*dt));
        /// <summary>-1..1 place of a value between two limits, 0 at the centre value.</summary>
        public static float Span(float value,float low,float centre,float high)=>value>=centre?Mathf.Clamp01((value-centre)/Mathf.Max(.001f,high-centre)):-Mathf.Clamp01((centre-value)/Mathf.Max(.001f,centre-low));
        /// <summary>Boom tail surfaces for the eye only. x = elevator, + = trailing edge down (lifts the boom); y = rudders, + = trailing edge to the tanker's right (pushes the boom left).
        /// Follows the turn rates, plus the small steady angle that holds the boom off its trail line.</summary>
        public static Vector2 Fins(in BoomPose pose,float trailElevation,float elevationRate,float azimuthRate)
            =>new Vector2(Mathf.Clamp(-2.2f*elevationRate-.35f*(pose.Elevation-trailElevation),-20f,20f),Mathf.Clamp(-2.2f*azimuthRate-.45f*pose.Azimuth,-20f,20f));
    }
}
