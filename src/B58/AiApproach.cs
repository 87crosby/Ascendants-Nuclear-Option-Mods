using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Usage = Airbase.Runway.RunwayUsage;
using State = AIPilotLandingState;

namespace B58
{
    // Only the locally simulated AI pilot can use this controller. The native
    // state still owns airfield selection, traffic checks, aborts and taxi.
    // The take-off: from LiftSpeed on the AI turns the nose up at LiftRate and holds LiftPitch until it is 75 m up. The native aim follows the velocity as
    // soon as the aircraft stands on its main wheels only, and would pull the pod or the outer engines into the runway. The elevons sit at full travel
    // before the nose moves, so the turn has to be checked while it builds up: a stick by attitude alone let it reach 11 degrees a second and 18 degrees.
    internal static class AiApproach
    {
        // Source/QA/verify_approach.py reads these literals and flies them against the game's filter and force law.
        const float Pattern = 11000f, Offset = 4500f, Height = 500f;
        const float Gradient = .052f, Aim = 90f;            // 3 degrees, to a point this far past the threshold; the flare floats on from it
        // Air speed and angle of attack on final at the reference mass; the delta has no flaps. Alpha is only the first guess: the sink-rate loop trims it.
        const float ReferenceMass = 38000f, ReferenceSpeed = 90f, ReferenceAlpha = 10.8f, AlphaPerSpeed = .30f, AlphaMax = 12.6f;
        const float PathGain = .16f, ClimbLead = 1.2f, PitchGain = .40f, PitchDamp = .060f;
        // Take-off: share of the native rotation speed, attitude, wanted degrees a second per degree short of it, most of them, stick for one degree a second
        // (FlyByWire: full stick asks for 3.6 g at three quarters of the corner speed times .3), stick per degree a second too fast.
        const float LiftSpeed = .62f, LiftPitch = 12.3f, LiftGain = 1.6f, LiftRate = 2.6f, LiftFeed = .265f, LiftDamp = 2f;
        const float FlareTop = 17f, FlareEnd = 4f, FlareSink = 1.05f, FlareCut = .5f, Decrab = .2f;     // FlareCut = share of the power taken off by the end of the flare: a delta sinks at once without it
        const float IdleThrottle = .26f, LevelThrottle = .44f, SpeedGain = .065f, RollGain = .043f, RollDamp = .013f;
        const float Lead = 1.2f, LookNear = 430f, LookFar = 1100f, TrackGain = 1.75f;
        const float GearSpeed = 140f;                       // AI lowers the legs here, FlightLimits.GearSpeed is the placard
        const float Shoulder = 4f, Short = 60f;             // main wheels this far beside the pavement or before the threshold still count as a landing on the runway
        const float StopDecel = 3.2f, TooSlow = 18f;        // braked roll in m/s2, verify_approach.py reaches more; this much below reference speed no go-around
        const float Reach = 450f;                           // latest normal contact behind the threshold. A strip shorter than this plus the braked roll is too short for the weight: another circuit would not help, so land on it
        static float Wheels => -Rig.Ground;
        static readonly AccessTools.FieldRef<PilotBaseState,Aircraft> Plane =
            AccessTools.FieldRefAccess<PilotBaseState,Aircraft>("aircraft");
        static readonly AccessTools.FieldRef<State,Usage> Strip =
            AccessTools.FieldRefAccess<State,Usage>("runwayUsage");
        static readonly MethodInfo Switch = AccessTools.Method(typeof(State), "SwitchMode");
        static object[] Mode(string name) => new[] { Enum.Parse(Switch.GetParameters()[0].ParameterType, name) };
        static readonly object[] Turn=Mode("Turning_to_Final"), Final=Mode("Stabilized_Approach"),
            Abort=Mode("Aborting_Landing"), Touch=Mode("Touched_Down");

        sealed class ApproachData
        {
            readonly LandingGear left, right;
            float nextScan, groundASL;
            internal bool told;
            public ApproachData(Aircraft a)
            {
                foreach (var p in a.GetAllParts())
                {
                    if (!p) continue;
                    if (p.name == "gearbay_L") left = p.GetComponentInChildren<LandingGear>(true);
                    if (p.name == "gearbay_R") right = p.GetComponentInChildren<LandingGear>(true);
                }
            }
            // Cache only sea-relative elevation. Local scene coordinates move
            // with the game origin. Sample ahead of the current track and the
            // projected turn so a ridge is visible before the 5 s terrain alarm.
            internal float Clearance(Aircraft a, float bank)
            {
                float now=Time.time;
                var pos=a.transform.position;
                if (now>=nextScan)
                {
                    nextScan=now+.25f;
                    var v=Vector3.ProjectOnPlane(a.rb.velocity,Vector3.up);
                    float speed=Mathf.Max(65,v.magnitude);
                    var forward=v.normalized;
                    float rate=9.81f*Mathf.Tan(bank*Mathf.Deg2Rad)/speed;
                    float top=Mathf.Max(pos.y+2500,Datum.LocalSeaY+5500);
                    int mask=(int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ExclusionZonesMask;
                    groundASL=0;
                    void Probe(Vector3 point)
                    {
                        point.y=top;
                        if (Physics.Raycast(point,Vector3.down,out var hit,top-Datum.LocalSeaY+50,mask,
                            QueryTriggerInteraction.Ignore))
                            groundASL=Mathf.Max(groundASL,hit.point.y-Datum.LocalSeaY);
                    }
                    for (int i=0;i<=8;++i)
                    {
                        float d=400*i;
                        Probe(pos+d*forward);
                        if (i>1 && Mathf.Abs(bank)>4)
                        {
                            float turn=.5f*rate*d/speed*Mathf.Rad2Deg;
                            Probe(pos+d*(Quaternion.AngleAxis(turn,Vector3.up)*forward));
                        }
                    }
                }
                return pos.y-Datum.LocalSeaY-groundASL;
            }

            internal bool Loaded => (left && left.WeightOnWheel(.001f)) || (right && right.WeightOnWheel(.001f));
        }
        static readonly ConditionalWeakTable<Aircraft,ApproachData> Cache = new ConditionalWeakTable<Aircraft,ApproachData>();
        static readonly ConditionalWeakTable<Aircraft,ApproachData>.CreateValueCallback Discover = a => new ApproachData(a);

        internal static void Install(Harmony h)
        {
            void Patch(string name, string prefix) => h.Patch(AccessTools.DeclaredMethod(typeof(State),name),
                prefix:new HarmonyMethod(typeof(AiApproach),prefix));
            Patch("JoinPattern", nameof(Join));
            Patch("FinalTurn", nameof(Intercept));
            Patch("StabilizedApproach", nameof(Approach));
            Patch("TouchedDown", nameof(Rollout));
            h.Patch(AccessTools.DeclaredMethod(typeof(AutopilotPlane),"AutoAim"),prefix:new HarmonyMethod(typeof(AiApproach),nameof(LiftOff)));
        }
        enum Leg { Outbound, Base, Inbound }
        static bool Join(State __instance, bool checkMode) => Guide(__instance,checkMode,Leg.Outbound);
        static bool Intercept(State __instance, bool checkMode) => Guide(__instance,checkMode,Leg.Base);
        static bool Approach(State __instance, bool checkMode) => checkMode || Guide(__instance,false,Leg.Inbound);

        static bool Applies(Aircraft a) => a && Plugin.Definition && a.definition==Plugin.Definition &&
            a.LocalSim && a.Player==null && a.rb;

        // The take-off state calls AutoAim last in every step, with a point 300 m ahead along the runway.
        static bool LiftOff(AutopilotPlane __instance, GlobalPosition toDestination, Aircraft ___aircraft)
        {
            var a=___aircraft;
            if (!Applies(a) || !a.gearDeployed || a.pilots.Length==0 || !a.pilots[0] || !(a.pilots[0].currentState is AIPilotTakeoffState)) return true;
            float air=(a.rb.velocity-a.GetWindVelocity()).magnitude;
            if (air<LiftSpeed*a.GetAircraftParameters().takeoffSpeed && a.radarAlt<1f) return true;     // still rolling: the native state steers
            var tr=a.transform;
            var way=Vector3.ProjectOnPlane(toDestination-a.GlobalPosition(),Vector3.up).normalized;
            float bank=Mathf.DeltaAngle(0,-tr.eulerAngles.z), pitch=Mathf.DeltaAngle(0,-tr.eulerAngles.x);
            float heading=Mathf.Atan2(Vector3.Dot(tr.forward,Vector3.Cross(Vector3.up,way)),Vector3.Dot(tr.forward,way))*Mathf.Rad2Deg;
            var rates=tr.InverseTransformDirection(a.rb.angularVelocity)*Mathf.Rad2Deg;
            var c=a.GetInputs();
            c.throttle=1; c.brake=0;
            float up=-rates.x, want=Mathf.Clamp(LiftGain*(LiftPitch-pitch),-3f,LiftRate);
            c.pitch=Mathf.Clamp(LiftDamp*(up-want)-LiftFeed*want,-1,1);
            c.roll=Mathf.Clamp(-RollGain*bank+RollDamp*rates.z,-.5f,.5f);
            c.yaw=a.radarAlt<3f ? Mathf.Clamp(-.08f*heading-.03f*rates.y,-.5f,.5f) : 0;
            a.FilterInputs();
            return false;
        }

        static bool Beside(float cross, Usage runway) => Mathf.Abs(cross)>runway.Runway.GetWidth()*.5f+Shoulder;

        // The stock rollout aims up the runway with positive lift still on
        // the wing. Settle the nose before braking. Let the game select an
        // exit once the aircraft can actually slow down in time to reach it.
        // Beside the runway there is no way to an exit: brake to a stop, the stock state then ends the flight.
        static bool Rollout(State __instance, bool checkMode, ref float ___timeOnGround, Transform ___runwayExitPoint)
        {
            var a=Plane(__instance);
            if (!Applies(a) || a.speed<1 || a.radarAlt>1) return true;
            var runway=Strip(__instance);
            if (runway.Runway==null || runway.Runway.airbase.AttachedAirbase) return true;
            var tr=a.transform;
            var axis=Vector3.ProjectOnPlane(runway.GetDirection(),Vector3.up).normalized;
            var right=Vector3.Cross(Vector3.up,axis);
            float cross=Vector3.Dot(tr.position-runway.GetStart().position,right);
            bool beside=Beside(cross,runway);
            if (a.speed<23 && (!beside || ___runwayExitPoint)) return true;     // on its way to an exit it leaves the strip sideways
            if (checkMode) return false;
            ___timeOnGround+=Time.fixedDeltaTime;
            if (beside) cross=0;                            // hold the heading of the runway, no way back over soft ground
            float heading=Mathf.Atan2(Vector3.Dot(tr.forward,right),Vector3.Dot(tr.forward,axis))*Mathf.Rad2Deg;
            float bank=Mathf.DeltaAngle(0,-tr.eulerAngles.z);
            float pitch=Mathf.DeltaAngle(0,-tr.eulerAngles.x);
            var rates=tr.InverseTransformDirection(a.rb.angularVelocity)*Mathf.Rad2Deg;
            var c=a.GetInputs();
            c.throttle=0;
            c.pitch=pitch>1f ? Mathf.Clamp(.07f*pitch-.025f*rates.x,0,.32f) : 0;
            c.roll=Mathf.Clamp(-.043f*bank+.013f*rates.z,-.38f,.38f);
            float steering=Mathf.Lerp(.064f,.11f,Mathf.InverseLerp(55,80,a.speed));
            c.yaw=Mathf.Clamp(-.021f*cross-steering*heading-.025f*rates.y,-.42f,.42f);
            c.brake=Mathf.Clamp01((___timeOnGround-.45f)/1.6f);
            a.FilterInputs();
            return false;
        }

        // Position and track in the actual assigned runway direction. Recompute
        // each step so a floating origin or a reversed runway needs no special case.
        static bool Guide(State state, bool check, Leg leg)
        {
            var a=Plane(state);
            if (!Applies(a)) return true;
            var runway=Strip(state);
            if (runway.Runway==null || runway.Runway.airbase.AttachedAirbase) return true;
            var data=Cache.GetValue(a,Discover);
            if (!data.told) { data.told=true; Log.Info($"AI approach: {a.unitName} is guided to its runway, {a.GetMass()/1000:0.0} t, leg {leg}"); }
            var origin=runway.GetStart().position;
            var axis=runway.GetEnd().position-origin;
            float rise=axis.y;
            axis.y=0;
            float length=axis.magnitude;
            if (length<1) return true;
            axis/=length;
            float slope=rise/length;
            var right=Vector3.Cross(Vector3.up,axis);
            var tr=a.transform;
            var delta=tr.position-origin;
            var v=a.rb.velocity;
            float range=-Vector3.Dot(delta,axis), cross=Vector3.Dot(delta,right);
            float along=Vector3.Dot(v,axis), side=Vector3.Dot(v,right);
            float track=Mathf.Atan2(side,along)*Mathf.Rad2Deg;
            float bank=Mathf.DeltaAngle(0,-tr.eulerAngles.z);
            float height=delta.y-Wheels;
            float scale=Mathf.Sqrt(Mathf.Clamp(a.GetMass()/ReferenceMass, .60f, 2.1f)
                * Mathf.Clamp(1.21f/Mathf.Max(.7f,a.GetAirDensity()), .94f, 1.42f));
            float air=(v-a.GetWindVelocity()).magnitude;
            float reference=Mathf.Clamp(ReferenceSpeed*scale,72,122);
            bool outbound=leg==Leg.Outbound, inbound=leg==Leg.Inbound;
            bool lined=Mathf.Abs(track)<9 && Mathf.Abs(cross)<320 && Mathf.Abs(bank)<15;
            if (check)
            {
                // Start the turn well outside the threshold. A direct entry is
                // fine when there is enough distance left to lose excess speed.
                if (outbound)
                {
                    if ((range>=Pattern && (along<0 || air<145 || range>18000)) ||
                        (range>9500 && lined && air<reference+35 && height<range*.06f))
                        Switch.Invoke(state,Turn);
                }
                else if (range>6300 && lined && height<range*.07f && air<reference+40)
                    Switch.Invoke(state,Final);
                else if (range<6000 && along>0) Switch.Invoke(state,Abort);
                return false;
            }

            var c=a.GetInputs();
            var rates=tr.InverseTransformDirection(a.rb.angularVelocity)*Mathf.Rad2Deg;
            float pitch=Mathf.DeltaAngle(0,-tr.eulerAngles.x);
            float above=height+range*slope;
            // Any ground under the wheels used to count as a landing. Beside the runway or far before it the aircraft
            // goes around, unless it is already too slow for that.
            if (inbound && above<6 && a.gearState==LandingGear.GearState.LockedExtended &&
                (range<Short && range>-length && !Beside(cross,runway) || air<reference-TooSlow) &&
                (Cache.GetValue(a,Discover).Loaded || a.radarAlt<.08f))
            {
                Switch.Invoke(state,Touch);
                c.throttle=0;
                c.pitch=c.roll=c.yaw=0;
                a.FilterInputs();
                return false;
            }
            float stop=along*along/(2*StopDecel);
            if (inbound && range<850 && (Mathf.Abs(cross)>30 || Mathf.Abs(track)>10 ||
                    air>reference+22 || a.gearState!=LandingGear.GearState.LockedExtended ||
                    height>(range+Aim)*Gradient+32 || range < -length*.34f ||
                    range<0 && length+range<stop && length>stop+Reach))
            {
                Switch.Invoke(state,Abort);
                return false;
            }

            float aimTrack, goal, vertical;
            float flare=0;
            if (outbound)
            {
                // Keep a separate downwind leg on the current side. Leave room
                // for the aircraft to finish reversing direction before descent.
                float sign=Mathf.Sign(Mathf.Abs(cross)>300 ? cross : side);
                aimTrack=Mathf.Atan2(sign*Offset-cross,Mathf.Min(-900,range-Pattern))*Mathf.Rad2Deg;
                goal=Mathf.Max(Mathf.Lerp(132,160,Mathf.InverseLerp(3000,15000,Pattern-range)),reference+16);
                vertical=Mathf.Clamp((Height-height)*.076f,-11,10);
            }
            else
            {
                // Guide the ground track (including drift), not the nose. Lead
                // the turn by the lateral travel while the wings roll level.
                float lead=inbound?Lead:3f;
                float look=inbound ? Mathf.Lerp(LookNear,LookFar,Mathf.InverseLerp(0,4200,range)) : 1550f;
                aimTrack=Mathf.Atan2(-cross-side*lead,look)*Mathf.Rad2Deg;
                goal=inbound ? reference + Mathf.Lerp(0,21,Mathf.InverseLerp(450,10200,range))
                    : Mathf.Max(Mathf.Lerp(Mathf.Min(120,reference+28),130,Mathf.InverseLerp(10,95,Mathf.Abs(track))),reference+14);
                float path=(range+Aim)*Gradient+Aim*slope;
                if (inbound)
                {
                    vertical=Mathf.Clamp(-Gradient*along+PathGain*(path-height),-8f,6f);
                    if (range<600)
                    {
                        flare=Mathf.SmoothStep(0,1,Mathf.InverseLerp(FlareTop,FlareEnd,above));
                        vertical=Mathf.Lerp(vertical,slope*along-FlareSink,flare);
                    }
                }
                else vertical=Mathf.Clamp((Mathf.Clamp(path,380,Height)-height)*.1f,-9,7);
            }
            float cap=inbound ? Mathf.Lerp(4,23,Mathf.InverseLerp(12,160,height)) : 34;
            float request=Mathf.Clamp(Mathf.DeltaAngle(track,aimTrack)*TrackGain,-cap,cap);
            bool climbing=false;
            if (!inbound || range>3500)
            {
                var terrain=a.autopilot.GetTerrainWarningSystem();
                terrain.CheckTerrain(a, a.maxRadius);
                float clearance=Cache.GetValue(a,Discover).Clearance(a,bank);
                float margin=inbound ? Mathf.Lerp(65,155,Mathf.InverseLerp(3500,7200,range)) : 220;
                // A ridge on the outbound leg can rise faster than the stock
                // five-second lookahead. Spend excess speed on height early.
                float climbLimit=Mathf.Lerp(14,34,Mathf.InverseLerp(106,142,air));
                vertical=Mathf.Max(vertical,Mathf.Clamp((margin-clearance)*.15f,-12,climbLimit));
                if (terrain.Urgency>0 || a.radarAlt<110 || clearance<margin-40)
                {
                    request=Mathf.Clamp(request,-18,18);
                    vertical=Mathf.Max(vertical,12);
                    goal=Mathf.Max(goal,138);
                    climbing=true;
                }
            }
            if (!outbound && air<GearSpeed && a.gearState==LandingGear.GearState.LockedRetracted)
                a.SetGear(true);

            // The same control channels as the pilot, through the stock filter.
            // Use a trim estimate plus vertical speed feedback for varying mass.
            float equivalent=air/scale;
            float alpha=Mathf.Clamp(ReferenceAlpha+AlphaPerSpeed*(ReferenceSpeed-equivalent),1f,AlphaMax);
            alpha+=Mathf.Abs(bank)*.035f;
            float pitchGoal=Mathf.Clamp(alpha+Mathf.Atan2(vertical,Mathf.Max(60,air))*Mathf.Rad2Deg
                +ClimbLead*(vertical-v.y),-10,climbing?16f:flare>0?AlphaMax+1f:14f);
            c.pitch=Mathf.Clamp(-PitchGain*(pitchGoal-pitch)-PitchDamp*rates.x,-.8f,.7f);
            c.roll=Mathf.Clamp(RollGain*(request-bank)+RollDamp*rates.z,-.72f,.72f);
            c.yaw=0;
            if (inbound && range<1000)
            {
                float nose=Mathf.Atan2(Vector3.Dot(tr.forward,right),Vector3.Dot(tr.forward,axis))*Mathf.Rad2Deg;
                c.yaw=Mathf.Clamp(-.012f*cross-.025f*side-.045f*rates.y-Decrab*nose*flare,-.44f,.44f);
            }
            c.throttle=Mathf.Clamp((inbound?IdleThrottle:LevelThrottle)+SpeedGain*(goal-air),0,.85f)*(1-FlareCut*flare);
            if (climbing) c.throttle=Mathf.Max(c.throttle,Mathf.Lerp(1,.58f,Mathf.InverseLerp(143,165,air)));
            c.brake=0;
            a.FilterInputs();
            return false;
        }
    }
}
