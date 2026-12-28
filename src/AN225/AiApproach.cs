using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Usage = Airbase.Runway.RunwayUsage;
using State = AIPilotLandingState;

namespace AN225
{
    // Only the locally simulated AI pilot can use this controller. The native
    // state still owns airfield selection, traffic checks, aborts and taxi.
    internal static class AiApproach
    {
        // Long pattern: 400 t roll and slow down slowly. A turn at 110 m/s and 28 degrees has a radius of 2,320 m, the reversal needs
        // twice that and some room for the roll. On game 0.35 the same code flies far from the camera, where the aircraft is one body.
        const float Pattern = 14000f, Offset = 6000f, Height = 600f;
        const float Gradient = .050f, Aim = 130f;
        // Speed over the threshold at the reference mass with slats and flaps out (20 percent above the stall). From the approach table of verify_balance.py.
        const float ReferenceMass = 400000f, ReferenceSpeed = 71f;
        // Body angle in level flight = AlphaZero + AlphaPerLift x lift coefficient (905 m2) + AlphaPerFlap x share of the flap that is in.
        // Fit to the trim of 300 to 640 t between 62 and 130 m/s, within .7 degrees; verify_balance.py checks it.
        const float AlphaZero = -5.95f, AlphaPerLift = 6.92f, AlphaPerFlap = 5.77f, LiftArea = 905f;
        const float GearSpeed = 125f;
        // Let-down before the turn. An aircraft from its track comes in 5 km up at 180 m/s: it may leave the outbound leg only when it is
        // low and slow. Until then it comes closer when it is further out than CircleWithin, and circles down on the spot nearer than that.
        const float LowSlope = .05f, LowAbove = 300f, LowMost = 1200f, SlowEnough = 150f, CircleWithin = 24000f, CircleBank = 25f, FarSpeed = 145f;
        // Hills can keep it from getting low: a minute close above them is enough, and ten minutes are in any case.
        const float CloseAbove = 320f, CloseFor = 60f, LongEnough = 600f;
        // A lap of the circle takes three minutes and loses 2 km, so the ground of the next lap has to be known in advance: the whole circle is
        // probed, and it stays this much above the highest place on it. Beyond the near probes a ridge counts from the moment on at which a
        // climb of RidgeClimb would just clear it by RidgeOver.
        const float CircleOver = 300f, RidgeOver = 150f, RidgeClimb = 8f;
        static readonly float[] RidgeAt = { 4000f, 4800f, 5800f, 7000f, 8400f };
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
            internal int goneAround;
            float nextScan, groundASL;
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
            internal float Clearance(Aircraft a, float bank, float far)
            {
                float now=Time.time;
                var pos=a.transform.position;
                if (now>=nextScan)
                {
                    nextScan=now+.25f;
                    var v=Vector3.ProjectOnPlane(a.rb.linearVelocity,Vector3.up);
                    float speed=Mathf.Max(65,v.magnitude);
                    var forward=v.normalized;
                    float rate=9.81f*Mathf.Tan(bank*Mathf.Deg2Rad)/speed;
                    float top=Mathf.Max(pos.y+2500,Datum.LocalSeaY+5500);
                    int mask=(int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ExclusionZonesMask;
                    groundASL=0;
                    void Probe(Vector3 point)=>groundASL=Mathf.Max(groundASL,Ground(point,top,mask));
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
                    // In a turn the line ahead is not the way.
                    ridgeASL=float.NegativeInfinity;
                    if (Mathf.Abs(bank)<12)
                        foreach (float d in RidgeAt)
                            if (d<=far) ridgeASL=Mathf.Max(ridgeASL,Ground(pos+d*forward,top,mask)+RidgeOver-RidgeClimb*d/speed);
                }
                return over=pos.y-Datum.LocalSeaY-groundASL;
            }

            static float Ground(Vector3 point, float top, int mask)
            {
                point.y=top;
                return Physics.Raycast(point,Vector3.down,out var hit,top-Datum.LocalSeaY+50,mask,QueryTriggerInteraction.Ignore)
                    ? Mathf.Max(0,hit.point.y-Datum.LocalSeaY) : 0f;
            }
            float ridgeASL = float.NegativeInfinity;
            /// <summary>A ridge further ahead needs the climb now.</summary>
            internal bool Ridge(Aircraft a) => a.transform.position.y-Datum.LocalSeaY < ridgeASL;

            float side = 1f, floorASL, lastFloor, circled = -100f, nextLap, phase;
            /// <summary>+1 = circle to the right, -1 = to the left: the side with the lower ground at the start, then kept.
            /// room = height above the lowest place that the circle allows.</summary>
            internal float Circle(Aircraft a, out float room)
            {
                float now=Time.time;
                bool begin=now-circled>2f;
                circled=now;
                if (begin || now>=nextLap)
                {
                    nextLap=now+4f;
                    if (begin)
                    {
                        waited=close=0f;
                        float left=Lap(a,-1f), right=Lap(a,1f);
                        side=left<right ? -1f : 1f;
                        floorASL=lastFloor=Mathf.Min(left,right);
                    }
                    else
                    {
                        // The points move by half a step every time, so two probes make one of twice as many.
                        float next=Lap(a,side);
                        floorASL=Mathf.Max(next,lastFloor);lastFloor=next;
                    }
                }
                room=a.transform.position.y-Datum.LocalSeaY-floorASL-CircleOver;
                return side;
            }
            float Lap(Aircraft a, float turn)
            {
                const int n=32;
                var pos=a.transform.position;
                var v=Vector3.ProjectOnPlane(a.rb.linearVelocity,Vector3.up);
                float speed=Mathf.Max(65,v.magnitude), radius=speed*speed/(9.81f*Mathf.Tan(CircleBank*Mathf.Deg2Rad));
                var forward=v.normalized; var inward=Vector3.Cross(Vector3.up,forward)*turn;
                float top=Mathf.Max(pos.y+2500,Datum.LocalSeaY+5500), most=0f;
                int mask=(int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ExclusionZonesMask;
                phase=.5f-phase;
                for (int i=0;i<n;i++)
                {
                    float t=2*Mathf.PI*(i+phase)/n;
                    most=Mathf.Max(most,Ground(pos+radius*((1-Mathf.Cos(t))*inward+Mathf.Sin(t)*forward),top,mask));
                }
                return most;
            }

            float waited, close, over = float.PositiveInfinity;
            /// <summary>Low and slow enough for the turn to the runway, or as low as it gets.</summary>
            internal bool Low(float range, float height, float air) => waited > LongEnough ||
                air < SlowEnough && (height < Mathf.Min(LowSlope*range+LowAbove, LowMost) || close > CloseFor);
            internal void Wait(float dt, float room) { waited += dt; if (over < CloseAbove || room < 60f) close += dt; }
            internal void Arrived() { waited = close = 0f; }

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
        }
        enum Leg { Outbound, Base, Inbound }
        static bool Join(State __instance, bool checkMode) => Guide(__instance,checkMode,Leg.Outbound);
        static bool Intercept(State __instance, bool checkMode) => Guide(__instance,checkMode,Leg.Base);
        static bool Approach(State __instance, bool checkMode) => checkMode || Guide(__instance,false,Leg.Inbound);

        static bool Applies(Aircraft a) => a && Plugin.Definition && a.definition==Plugin.Definition &&
            a.LocalSim && a.Player==null && a.rb;

        // The stock rollout aims up the runway with positive lift still on
        // the wing. Settle the nose before braking. Let the game select an
        // exit once the aircraft can actually slow down in time to reach it.
        static bool Rollout(State __instance, bool checkMode, ref float ___timeOnGround)
        {
            var a=Plane(__instance);
            if (!Applies(a) || a.speed<18 || a.radarAlt>1) return true;
            var runway=Strip(__instance);
            if (runway.Runway==null || runway.Runway.airbase.AttachedAirbase) return true;
            if (checkMode) return false;
            ___timeOnGround+=Time.fixedDeltaTime;
            var tr=a.transform;
            var axis=Vector3.ProjectOnPlane(runway.GetDirection(),Vector3.up).normalized;
            var right=Vector3.Cross(Vector3.up,axis);
            float cross=Vector3.Dot(tr.position-runway.GetStart().position,right);
            float heading=Mathf.Atan2(Vector3.Dot(tr.forward,right),Vector3.Dot(tr.forward,axis))*Mathf.Rad2Deg;
            float bank=Mathf.DeltaAngle(0,-tr.eulerAngles.z);
            float pitch=Mathf.DeltaAngle(0,-tr.eulerAngles.x);
            var rates=tr.InverseTransformDirection(a.rb.angularVelocity)*Mathf.Rad2Deg;
            var c=a.GetInputs();
            c.throttle=0;
            c.pitch=pitch>1f ? Mathf.Clamp(.07f*pitch-.025f*rates.x,0,.32f) : 0;
            c.roll=Mathf.Clamp(-.043f*bank+.013f*rates.z,-.38f,.38f);
            float steering=Mathf.Lerp(.064f,.11f,Mathf.InverseLerp(44,66,a.speed));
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
            var v=a.rb.linearVelocity;
            float range=-Vector3.Dot(delta,axis), cross=Vector3.Dot(delta,right);
            float along=Vector3.Dot(v,axis), side=Vector3.Dot(v,right);
            float track=Mathf.Atan2(side,along)*Mathf.Rad2Deg;
            float bank=Mathf.DeltaAngle(0,-tr.eulerAngles.z);
            float height=delta.y-Wheels;
            float scale=Mathf.Sqrt(Mathf.Clamp(a.GetMass()/ReferenceMass, .68f, 1.65f)
                * Mathf.Clamp(1.21f/Mathf.Max(.7f,a.GetAirDensity()), .94f, 1.42f));
            float air=(v-a.GetWindVelocity()).magnitude;
            float reference=Mathf.Clamp(ReferenceSpeed*scale,56,100);
            bool outbound=leg==Leg.Outbound, inbound=leg==Leg.Inbound;
            bool lined=Mathf.Abs(track)<9 && Mathf.Abs(cross)<320 && Mathf.Abs(bank)<15;
            var data=Cache.GetValue(a,Discover);
            bool low=!outbound || data.Low(range,height,air);
            if (check)
            {
                // Start the turn well outside the threshold. A direct entry is
                // fine when there is enough distance left to lose excess speed.
                if (outbound)
                {
                    // Out of a circle it may fly away from the centre line. That turn goes round through the runway heading and costs its
                    // diameter in range. Speed above that of the pattern needs length too: at idle the aircraft
                    // slows down by about one m/s in 200 m. Height that is left to lose takes the same drag: 14 m of way for each metre.
                    float room=Mathf.Max(0,side*Mathf.Sign(cross))/Mathf.Max(60,air)*air*air/2.61f+200*Mathf.Max(0,air-112)+14*Mathf.Max(0,height-710);
                    if (low && (range>20000 || (range>=Pattern+room && (along<0 || air<118)) ||
                        (range>9500 && lined && air<reference+35 && height<range*.06f)))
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
            if (inbound && above<6 && a.gearState==LandingGear.GearState.LockedExtended &&
                (data.Loaded || a.radarAlt<.08f))
            {
                data.goneAround=0;
                Switch.Invoke(state,Touch);
                c.throttle=0;
                c.pitch=c.roll=c.yaw=0;
                a.FilterInputs();
                return false;
            }
            // After two go-arounds it takes a fast or a high arrival as well: the runway is longer than its roll.
            float patience=Mathf.Min(data.goneAround,2);
            if (inbound && range<850 && (Mathf.Abs(cross)>30 || Mathf.Abs(track)>10 ||
                    air>reference+18+6*patience || a.gearState!=LandingGear.GearState.LockedExtended ||
                    height>(range+Aim)*Gradient+32+12*patience || range < -length*(.34f+.08f*patience)))
            {
                data.goneAround++;
                Switch.Invoke(state,Abort);
                return false;
            }

            float aimTrack, goal, vertical;
            float flare=0;
            bool circling=false;
            float turn=1f, reach=0f;                // reach = how far ahead the line of flight is known
            if (!outbound) data.Arrived();
            if (outbound)
            {
                // Keep a separate downwind leg on the current side. Leave room
                // for the aircraft to finish reversing direction before descent.
                float sign=Mathf.Sign(Mathf.Abs(cross)>300 ? cross : side);
                aimTrack=Mathf.Atan2(sign*Offset-cross,Mathf.Min(-900,range-Pattern))*Mathf.Rad2Deg;
                goal=Mathf.Lerp(108,130,Mathf.InverseLerp(3000,15000,Pattern-range));
                vertical=Mathf.Clamp((Height-height)*.076f,-11,10);
                circling=!low && range>=Pattern && range<CircleWithin;
                if (circling)
                {
                    turn=data.Circle(a,out float room);
                    data.Wait(Time.fixedDeltaTime,room);
                    vertical=Mathf.Max(Mathf.Clamp((Height-height)*.076f,-12,10),Mathf.Clamp(-.1f*room,-12,8));
                }
                else
                {
                    if (!low && range>=Pattern)
                    {
                        aimTrack=Mathf.Atan2(sign*Offset-cross,range-Pattern)*Mathf.Rad2Deg;
                        goal=FarSpeed;
                        vertical=Mathf.Clamp((Height-height)*.076f,-12,10);
                    }
                    // Far from the pattern it is not yet down at pattern height: level until it meets a slope of LowSlope to the pattern, then along it.
                    float away=new Vector2(range-Pattern,cross-sign*Offset).magnitude;
                    vertical=Mathf.Max(vertical,Mathf.Min(0,(Height+LowSlope*away-height)*.1f));
                    reach=away+3000f;
                }
            }
            else
            {
                // Guide the ground track (including drift), not the nose. Lead
                // the turn by the lateral travel while the wings roll level.
                float lead=inbound?1.2f:3f;
                float look=inbound ? Mathf.Lerp(430,1100,Mathf.InverseLerp(0,4200,range)) : 1550f;
                aimTrack=Mathf.Atan2(-cross-side*lead,look)*Mathf.Rad2Deg;
                goal=inbound ? reference + Mathf.Lerp(0,17,Mathf.InverseLerp(450,10200,range))
                    : Mathf.Max(Mathf.Lerp(Mathf.Min(98,reference+20),106,Mathf.InverseLerp(10,95,Mathf.Abs(track))),   // a light one is slower on final
                        Mathf.Lerp(80,FarSpeed,Mathf.InverseLerp(18000,26000,range)));     // no 40 km at approach speed
                float path=(range+Aim)*Gradient+Aim*slope;
                if (inbound)
                {
                    vertical=Mathf.Clamp(-Gradient*along+.16f*(path-height),-8f,6f);
                    if (range<420)
                    {
                        flare=Mathf.SmoothStep(0,1,Mathf.InverseLerp(18f,5f,above));
                        vertical=Mathf.Lerp(vertical,slope*along-1.22f,flare);
                    }
                }
                else
                {
                    // From far out down the same slope as above. Hills behind the centre line or the runway are not on the way.
                    vertical=Mathf.Clamp((Mathf.Clamp(path,380,Height)-height)*.1f,-9,7);
                    if (range>Pattern) vertical=Mathf.Max(vertical,Mathf.Min(0,(Height+LowSlope*(range-Pattern)-height)*.1f));
                    reach=Mathf.Min(range-4000f,Mathf.Abs(cross)/Mathf.Max(.05f,Mathf.Abs(Mathf.Sin(track*Mathf.Deg2Rad))));
                }
            }
            float cap=inbound ? Mathf.Lerp(4,23,Mathf.InverseLerp(12,160,height)) : 30;
            float request=circling ? turn*CircleBank : Mathf.Clamp(Mathf.DeltaAngle(track,aimTrack)*1.75f,-cap,cap);
            bool climbing=false;
            if (!inbound || range>3500)
            {
                var terrain=a.autopilot.GetTerrainWarningSystem();
                terrain.CheckTerrain(a,0);              // the line of flight alone, no floor under it: on final the ground is near
                float clearance=data.Clearance(a,bank,reach);
                float margin=inbound ? Mathf.Lerp(65,155,Mathf.InverseLerp(3500,7200,range)) : 220;
                // A ridge on the outbound leg can rise faster than the stock
                // five-second lookahead. Spend excess speed on height early.
                float climbLimit=Mathf.Lerp(10,22,Mathf.InverseLerp(88,118,air));
                vertical=Mathf.Max(vertical,Mathf.Clamp((margin-clearance)*.15f,-12,climbLimit));
                if (terrain.Urgency>0 || a.radarAlt<110 || clearance<margin-40 || data.Ridge(a))
                {
                    request=Mathf.Clamp(request,-18,18);
                    vertical=Mathf.Max(vertical,12);
                    goal=Mathf.Max(goal,112);
                    climbing=true;
                }
            }
            if (!outbound && air<GearSpeed && a.gearState==LandingGear.GearState.LockedRetracted)
                a.SetGear(true);

            // The same control channels as the pilot, through the stock filter.
            // Use a trim estimate plus vertical speed feedback for varying mass.
            float brisk=Mathf.Max(air,55f), lift=2f*9.81f*a.GetMass()/(Mathf.Max(.2f,a.GetAirDensity())*brisk*brisk*LiftArea);
            float alpha=Mathf.Clamp(AlphaZero+AlphaPerLift*lift+AlphaPerFlap*Mathf.InverseLerp(Flight.FlapDeployed,Flight.FlapRetracted,air),-2f,9.5f);
            alpha+=Mathf.Abs(bank)*.035f;
            float pitchGoal=Mathf.Clamp(alpha+Mathf.Atan2(vertical,Mathf.Max(60,air))*Mathf.Rad2Deg
                +.38f*(vertical-v.y),-10,climbing?14f:flare>0?6.2f:12f);
            c.pitch=Mathf.Clamp(-.19f*(pitchGoal-pitch)-.043f*rates.x,-.8f,.7f);
            c.roll=Mathf.Clamp(.043f*(request-bank)+.013f*rates.z,-.72f,.72f);
            c.yaw=0;
            if (inbound && range<1000)
            {
                float nose=Mathf.Atan2(Vector3.Dot(tr.forward,right),Vector3.Dot(tr.forward,axis))*Mathf.Rad2Deg;
                c.yaw=Mathf.Clamp(-.012f*cross-.025f*side-.045f*rates.y-.105f*nose*flare,-.44f,.44f);
            }
            c.throttle=Mathf.Clamp((inbound?.095f:.18f)+.065f*(goal-air),0,.85f)*(1-flare);
            if (climbing) c.throttle=Mathf.Max(c.throttle,Mathf.Lerp(1,.58f,Mathf.InverseLerp(116,134,air)));
            c.brake=0;
            a.FilterInputs();
            return false;
        }
    }
}
