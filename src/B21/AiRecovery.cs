using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace B21
{
    // The game still chooses when to return, the field, direction, traffic
    // clearance and taxi route. Only steer the local AI on the assigned final.
    internal static class AiRecovery
    {
        static readonly MethodInfo Switch=AccessTools.DeclaredMethod(typeof(AIPilotLandingState),"SwitchMode");
        static object[] Mode(string name) => new[]{Enum.Parse(Switch.GetParameters()[0].ParameterType,name)};
        static readonly object[] Turning=Mode("Turning_to_Final"), Ground=Mode("Touched_Down");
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
            if(ground && a.speed<32f)return true;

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
            var v=a.rb.velocity;
            float forward=Vector3.Dot(v,axis), side=Vector3.Dot(v,right);
            float height=delta.y-gradient*station-3.38f;
            float heading=Mathf.Atan2(Vector3.Dot(tr.forward,right),Vector3.Dot(tr.forward,axis))*Mathf.Rad2Deg;
            if(!ground)
            {
                bool aligned=station < -2400f && station > -10400f && Mathf.Abs(cross)<-.32f*station &&
                    Mathf.Abs(heading)<38 && forward>60 && height<-.16f*station && a.radarAlt>75;
                // Let the stock pattern handle turns outside the intercept corridor.
                if(mode!="Stabilized Approach" && !aligned)return true;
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
                float desiredSide=Mathf.Clamp(-.115f*cross,-32,32);
                float limit=23f*Mathf.InverseLerp(6,95,height);
                targetBank=Mathf.Clamp(2f*(desiredSide-side),-limit,limit);
                float aimYaw=Mathf.Atan2(desiredSide,Mathf.Max(60,forward))*Mathf.Rad2Deg;
                c.yaw=Mathf.Clamp(.009f*(aimYaw-heading)-.009f*rate.y,-.10f,.10f);
                c.brake=c.customAxis1=0;

                // Scale the tested trim point with actual wing loading and
                // local air density. Throttle zero opens both split elevons.
                float loading=Mathf.Clamp(a.GetMass()/98748f,.65f,1.35f);
                float density=Mathf.Clamp(a.airDensity/1.225f,.62f,1.15f);
                float speed=(v-NetworkSceneSingleton<LevelInfo>.i.GetWind(a.GlobalPosition())).magnitude;
                float reference=Mathf.Max(74,83*Mathf.Sqrt(loading))/Mathf.Sqrt(density);
                ___adjustedLandingSpeed=reference;
                float goal=reference+Mathf.Clamp((-station-1500)*.004f,0,27);
                float flare=Mathf.SmoothStep(0,1,Mathf.InverseLerp(17,5,height));
                c.throttle=Mathf.Clamp(.112f+.058f*(goal-speed),0,.62f)*(1-flare);

                // Close the vertical-speed loop against the sloping pavement,
                // then settle on the mains. Never write pose, force or rates.
                float error=(165f-station)*(.045f+gradient)-height;
                float descent=Mathf.Clamp(-.045f*forward+.16f*error,-.128f*forward,5);
                float vertical=Mathf.Lerp(descent,gradient*forward-1.35f,flare);
                float alpha=6.8f*loading*6400/(density*Mathf.Max(3600,speed*speed))-1.45f;
                float path=Mathf.Atan2(vertical,Mathf.Max(60,forward))*Mathf.Rad2Deg;
                float target=Mathf.Clamp(alpha+path+.38f*(vertical-v.y),-8f,8.5f);
                c.pitch=Mathf.Clamp(.19f*(pitch-target)-.043f*rate.x,-.72f,.55f);
            }
            c.roll=Mathf.Clamp(.043f*(targetBank-bank)+.013f*rate.z,-.55f,.55f);
            a.FilterInputs();
            return false;
        }
    }
}
