using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace HC87
{
    // The game still chooses when to return, the field, direction, traffic
    // clearance and taxi route. Only steer the local AI on the assigned final.
    internal static class AiRecovery
    {
        static readonly MethodInfo Switch=AccessTools.DeclaredMethod(typeof(AIPilotLandingState),"SwitchMode");
        static object[] Mode(string name) => new[]{Enum.Parse(Switch.GetParameters()[0].ParameterType,name)};
        static readonly object[] Turning=Mode("Turning_to_Final"), Ground=Mode("Touched_Down"), Abort=Mode("Aborting_Landing");
        static readonly ConditionalWeakTable<Aircraft,MainWheels> Gears=new ConditionalWeakTable<Aircraft,MainWheels>();

        // Parts can be separate bodies outside the aircraft transform.
        sealed class MainWheels
        {
            readonly LandingGear left,right;
            internal MainWheels(Aircraft a)
            {
                foreach(var p in a.partLookup)
                {
                    if(!p || p.parentUnit!=a)continue;
                    if(p.name=="gearbay_L")left=p.GetComponentInChildren<LandingGear>(true);
                    if(p.name=="gearbay_R")right=p.GetComponentInChildren<LandingGear>(true);
                }
            }
            internal bool Loaded => (left && left.WeightOnWheel(.005f)) || (right && right.WeightOnWheel(.005f));
        }
        static MainWheels FindMains(Aircraft a) => new MainWheels(a);

        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.DeclaredMethod(typeof(AIPilotLandingState),"FixedUpdateState"),
                prefix:new HarmonyMethod(typeof(AiRecovery),nameof(Final)));
        }

        // Prefix only the per-tick flight commands. Leave LandingState_CheckMode,
        // including its suitability check, traffic conflicts and aborts, native.
        static bool Final(AIPilotLandingState __instance, Pilot pilot,
            Airbase.Runway.RunwayUsage ___runwayUsage, ref float ___adjustedLandingSpeed,
            ref float ___timeOnGround,ref Transform ___runwayExitPoint)
        {
            var a=pilot ? pilot.aircraft : null;
            if(!a || !Plugin.Definition || a.definition!=Plugin.Definition || a.Player!=null ||
               !a.LocalSim || a.disabled || !a.rb || pilot.currentState!=__instance)return true;
            var use=___runwayUsage;
            var strip=use.Runway;
            if(strip==null || !strip.airbase || strip.airbase.AttachedAirbase || strip.Arrestor ||
               !use.GetStart() || !use.GetEnd())return true;
            string mode=__instance.stateDisplayName;
            bool ground=mode=="Touched Down";
            if(!ground && mode!="Joining Pattern" && mode!="Turning to Final" && mode!="Stabilized Approach")return true;
            // Stock taxi and exit selection once safely below high-speed rollout.
            if(ground && a.speed<15f)return true;

            var tr=a.transform;
            var line=use.GetDirection();
            var axis=Vector3.ProjectOnPlane(line,Vector3.up);
            float length=axis.magnitude;
            if(length<500)return true;
            float gradient=line.y/length;
            axis/=length;
            var right=Vector3.Cross(Vector3.up,axis);
            var delta=tr.position-use.GetStart().position;
            float station=Vector3.Dot(delta,axis), cross=Vector3.Dot(delta,right);
            var v=a.rb.linearVelocity;
            float forward=Vector3.Dot(v,axis), side=Vector3.Dot(v,right);
            float height=delta.y-gradient*station-5.32f;
            float heading=Mathf.Atan2(Vector3.Dot(tr.forward,right),Vector3.Dot(tr.forward,axis))*Mathf.Rad2Deg;
            if(!ground)
            {
                bool aligned=station < -2400f && station > -10400f && Mathf.Abs(cross)<-.32f*station &&
                    Mathf.Abs(heading)<38 && forward>48 && height<-.16f*station && a.radarAlt>75;
                // Let the stock pattern handle turns outside the intercept corridor.
                if(mode!="Stabilized Approach" && !aligned)return true;
                // A wide arrival has to go around while there is still enough
                // height to climb. Do not chase the centreline in the flare.
                if(station>=-850f && station<=-340f && forward>45f &&
                   Mathf.Abs(cross)>22f && Mathf.Abs(cross+side*4f)>32f)
                {
                    Switch.Invoke(__instance,Abort);
                    return true;
                }
                if(mode=="Joining Pattern")Switch.Invoke(__instance,Turning);
                if(a.gearState==LandingGear.GearState.LockedRetracted && a.speed<146f && station>-8200)
                    a.SetGear(true);
                // At Maris main wheel contact can precede the native 0.1 m
                // radar-altitude switch. Do not wait for a nose wheel impact.
                if(station>=0 && a.radarAlt<.85f && a.gearState==LandingGear.GearState.LockedExtended &&
                    Gears.GetValue(a,FindMains).Loaded)
                {
                    Switch.Invoke(__instance,Ground);
                    ground=true;
                }
            }
            var rate=tr.InverseTransformDirection(a.rb.angularVelocity)*Mathf.Rad2Deg;
            float bank=Mathf.DeltaAngle(0,-tr.eulerAngles.z), pitch=Mathf.DeltaAngle(0,-tr.eulerAngles.x);
            var c=a.GetInputs();
            float targetBank=0;
            if(ground)
            {
                ___timeOnGround+=Time.fixedDeltaTime;
                ___runwayExitPoint=null;
                c.throttle=0;
                c.pitch=pitch>1 ? Mathf.Clamp(.07f*pitch-.025f*rate.x,0,.32f) : 0;
                c.yaw=Mathf.Clamp(-.013f*cross-.046f*heading-.018f*rate.y,-.18f,.18f);
                c.brake=Mathf.Clamp01((___timeOnGround-.4f)/1.45f);
                c.customAxis1=1;
            }
            else
            {
                // Track ground velocity instead of accumulating lateral error in
                // the stock glideslope integrator. Roll out before the flare.
                float desiredSide=Mathf.Clamp(-.075f*cross,-16,16);
                float limit=11f*Mathf.InverseLerp(6,95,height);
                // Anticipate 1.4 s of residual acceleration as the loaded
                // wing rolls level. The measured roll rate is ~2.5 deg/s.
                float predictedSide=side+1.4f*9.81f*Mathf.Tan(bank*Mathf.Deg2Rad);
                targetBank=Mathf.Clamp(1.5f*(desiredSide-predictedSide),-limit,limit);
                float aimYaw=Mathf.Atan2(desiredSide,Mathf.Max(46,forward))*Mathf.Rad2Deg;
                c.yaw=Mathf.Clamp(.009f*(aimYaw-heading)-.009f*rate.y,-.10f,.10f);
                c.brake=c.customAxis1=0;

                // Scale the calculated trim point with actual wing loading and
                // local air density. Throttle zero opens both split elevons.
                float loading=Mathf.Clamp(a.GetMass()/Flight.MaxKg,.27f,1.10f);
                float density=Mathf.Clamp(a.airDensity/1.225f,.62f,1.15f);
                float speed=(v-NetworkSceneSingleton<LevelInfo>.i.GetWind(a.GlobalPosition())).magnitude;
                float reference=Mathf.Max(49,87*Mathf.Sqrt(loading))/Mathf.Sqrt(density);
                ___adjustedLandingSpeed=reference;
                float goal=reference+Mathf.Clamp((-station-1500)*.004f,0,27);
                float flare=Mathf.SmoothStep(0,1,Mathf.InverseLerp(14,3,height));
                c.throttle=Mathf.Clamp(.068f+.066f*(goal-speed),0,.68f)*(1-flare);

                // Close the vertical-speed loop against the sloping pavement,
                // then settle on the mains. Never write pose, force or rates.
                float error=(165f-station)*(.045f+gradient)-height;
                float descent=Mathf.Clamp(-.045f*forward+.16f*error,-.128f*forward,5);
                float vertical=Mathf.Lerp(descent,gradient*forward-1.35f,flare);
                // Rigid trim gives 2.45 degrees at 87 m/s at max mass.
                // The central wing loses camber on the clean speed schedule.
                float alpha=6.31f*loading*7569/(density*Mathf.Max(1900,speed*speed))-3.86f
                    + Flight.FlapIncidence*Mathf.InverseLerp(93f,130f,speed);
                float path=Mathf.Atan2(vertical,Mathf.Max(46,forward))*Mathf.Rad2Deg;
                float target=Mathf.Clamp(alpha+path+.45f*(vertical-v.y),-8f,Mathf.Lerp(3.95f,9f,Mathf.InverseLerp(2f,20f,height)));
                c.pitch=Mathf.Clamp(.26f*(pitch-target)-.057f*rate.x,-.82f,.63f);
            }
            c.roll=ground ? Mathf.Clamp(-.043f*bank+.013f*rate.z,-.55f,.55f)
                          : Mathf.Clamp(.16f*(targetBank-bank)+.023f*rate.z,-.65f,.65f);
            a.FilterInputs();
            return false;
        }
    }
}

